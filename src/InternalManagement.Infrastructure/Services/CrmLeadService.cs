using System.Globalization;
using Microsoft.EntityFrameworkCore;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Crm.DTOs;
using InternalManagement.Application.Features.Crm.Services;
using InternalManagement.Application.Features.CscaInterview.DTOs;
using InternalManagement.Application.Features.CscaInterview.Services;
using InternalManagement.Application.Features.MasterData.Services;
using InternalManagement.Domain.Entities.Crm;
using InternalManagement.Domain.Entities.HrPayroll;
using InternalManagement.Domain.Entities.InternalData;
using InternalManagement.Domain.Entities.MasterData;
using InternalManagement.Domain.Enums;

namespace InternalManagement.Infrastructure.Services;

public sealed class CrmLeadService : ICrmLeadService
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUserService;
    private readonly ICscaService _cscaService;
    private readonly IPartyResolver _partyResolver;

    public CrmLeadService(
        IApplicationDbContext context,
        ICurrentUserService currentUserService,
        ICscaService cscaService,
        IPartyResolver partyResolver)
    {
        _context = context;
        _currentUserService = currentUserService;
        _cscaService = cscaService;
        _partyResolver = partyResolver;
    }

    public async Task<Result<PaginatedResult<CrmLeadDto>>> GetLeadsAsync(
        string? businessSegment = null,
        string? stage = null,
        string? source = null,
        Guid? assignedEmployeeId = null,
        bool followUpTodayOnly = false,
        string? search = null,
        int pageIndex = 1,
        int pageSize = 80,
        CancellationToken ct = default)
    {
        var companyId = _currentUserService.CompanyId;
        if (!companyId.HasValue)
            return Result<PaginatedResult<CrmLeadDto>>.Failure("Không xác định được doanh nghiệp hiện tại.");

        pageIndex = Math.Max(1, pageIndex);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var query = _context.CrmLeads
            .AsNoTracking()
            .Where(l => l.CompanyId == companyId.Value);

        if (TryParseSegment(businessSegment, out var seg))
            query = query.Where(l => l.BusinessSegment == seg);

        if (!string.IsNullOrWhiteSpace(stage))
        {
            var normalizedStage = CrmLeadStages.Normalize(stage);
            query = query.Where(l => l.Stage == normalizedStage);
        }

        if (!string.IsNullOrWhiteSpace(source))
        {
            var src = source.Trim().ToLowerInvariant();
            query = query.Where(l => l.Source.ToLower() == src);
        }

        if (assignedEmployeeId.HasValue && assignedEmployeeId.Value != Guid.Empty)
            query = query.Where(l => l.AssignedEmployeeId == assignedEmployeeId.Value);

        if (followUpTodayOnly)
        {
            var vnTodayEndUtc = DateTime.UtcNow.AddHours(7).Date.AddDays(1).AddTicks(-1).AddHours(-7);
            query = query.Where(l =>
                l.Stage != CrmLeadStages.Won
                && l.Stage != CrmLeadStages.Lost
                && l.NextFollowUpAt != null
                && l.NextFollowUpAt <= vnTodayEndUtc);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLowerInvariant();
            query = query.Where(l =>
                l.FullName.ToLower().Contains(s)
                || l.LeadCode.ToLower().Contains(s)
                || (l.Phone != null && l.Phone.ToLower().Contains(s))
                || (l.Email != null && l.Email.ToLower().Contains(s))
                || (l.Notes != null && l.Notes.ToLower().Contains(s))
                || (l.InterestedSubjectCode != null && l.InterestedSubjectCode.ToLower().Contains(s)));
        }

        var total = await query.CountAsync(ct);
        var dtos = await query
            .OrderByDescending(l => l.CreatedAt)
            .Skip((pageIndex - 1) * pageSize)
            .Take(pageSize)
            .Select(l => new CrmLeadDto(
                l.Id,
                l.LeadCode,
                l.BusinessSegment,
                l.PartyId,
                l.FullName,
                l.Phone,
                l.Email,
                l.Source,
                l.InterestType,
                l.InterestedSubjectCode,
                l.Stage,
                l.AssignedEmployeeId,
                l.AssignedEmployee != null ? l.AssignedEmployee.FullName : null,
                l.EstimatedValue,
                l.NextFollowUpAt,
                l.LostReason,
                l.Notes,
                l.ConvertedEntityType,
                l.ConvertedEntityId,
                l.ConvertedAt,
                l.CommissionAmount,
                l.CommissionWorkEntryId,
                l.Activities.Count,
                l.CreatedAt,
                l.UpdatedAt))
            .ToListAsync(ct);

        return Result<PaginatedResult<CrmLeadDto>>.Success(
            new PaginatedResult<CrmLeadDto>(dtos, total, pageIndex, pageSize));
    }

    public async Task<Result<CrmLeadDetailDto>> GetLeadByIdAsync(Guid id, CancellationToken ct = default)
    {
        var lead = await _context.CrmLeads
            .AsNoTracking()
            .Include(l => l.AssignedEmployee)
            .Include(l => l.Activities)
            .FirstOrDefaultAsync(l => l.Id == id, ct);

        if (lead is null)
            return Result<CrmLeadDetailDto>.Failure("Không tìm thấy khách hàng tiềm năng (Lead).");

        var activities = lead.Activities
            .OrderByDescending(a => a.CreatedAt)
            .Select(MapActivityDto)
            .ToList();

        return Result<CrmLeadDetailDto>.Success(new CrmLeadDetailDto(MapToDto(lead), activities));
    }

    public async Task<Result<CrmLeadDto>> CreateLeadAsync(CreateCrmLeadRequest request, CancellationToken ct = default)
    {
        var companyId = _currentUserService.CompanyId;
        if (!companyId.HasValue)
            return Result<CrmLeadDto>.Failure("Không xác định được doanh nghiệp hiện tại.");

        var fullName = request.FullName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(fullName))
            return Result<CrmLeadDto>.Failure("Vui lòng nhập họ tên khách hàng tiềm năng.");

        var segment = TryParseSegment(request.BusinessSegment, out var parsedSeg)
            ? parsedSeg
            : (string.Equals(request.InterestType, CrmInterestTypes.FashionOrder, StringComparison.OrdinalIgnoreCase)
                ? BusinessSegment.FASHION
                : BusinessSegment.TECHNOLOGY_EDUCATION);

        var leadCode = await GenerateNextLeadCodeAsync(companyId.Value, ct);
        var stage = CrmLeadStages.Normalize(request.Stage);

        var party = await _partyResolver.ResolveAsync(new PartyResolutionRequest(
            CompanyId: companyId.Value,
            BusinessUnitId: _currentUserService.BusinessUnitId,
            Type: PartyType.Individual,
            Role: segment == BusinessSegment.FASHION ? PartyRole.Customer : PartyRole.Student,
            DisplayName: fullName,
            Email: request.Email?.Trim(),
            Phone: request.Phone?.Trim()), ct);

        var now = DateTime.UtcNow;
        var actor = _currentUserService.Username ?? "System";

        var lead = new CrmLead
        {
            CompanyId = companyId.Value,
            BusinessUnitId = _currentUserService.BusinessUnitId,
            BusinessSegment = segment,
            PartyId = party.Id,
            LeadCode = leadCode,
            FullName = fullName,
            Phone = TrimOrNull(request.Phone),
            Email = TrimOrNull(request.Email),
            Source = string.IsNullOrWhiteSpace(request.Source) ? CrmLeadSources.Facebook : request.Source.Trim(),
            InterestType = string.IsNullOrWhiteSpace(request.InterestType)
                ? (segment == BusinessSegment.FASHION ? CrmInterestTypes.FashionOrder : CrmInterestTypes.CscaClass)
                : request.InterestType.Trim().ToUpperInvariant(),
            InterestedSubjectCode = TrimOrNull(request.InterestedSubjectCode),
            Stage = stage,
            AssignedEmployeeId = request.AssignedEmployeeId,
            EstimatedValue = Math.Max(0m, request.EstimatedValue),
            NextFollowUpAt = NormalizeUtc(request.NextFollowUpAt),
            Notes = TrimOrNull(request.Notes),
            CreatedAt = now,
            CreatedBy = actor
        };

        lead.Activities.Add(new CrmLeadActivity
        {
            CompanyId = companyId.Value,
            LeadId = lead.Id,
            ActivityType = "Note",
            Content = $"Tạo Lead mới từ nguồn {lead.Source} (Giai đoạn: {stage}).",
            NextFollowUpAt = lead.NextFollowUpAt,
            CreatedBy = actor,
            CreatedAt = now
        });

        _context.CrmLeads.Add(lead);
        await _context.SaveChangesAsync(ct);

        var loaded = await _context.CrmLeads
            .AsNoTracking()
            .Include(l => l.AssignedEmployee)
            .Include(l => l.Activities)
            .FirstAsync(l => l.Id == lead.Id, ct);

        return Result<CrmLeadDto>.Success(MapToDto(loaded));
    }

    public async Task<Result<CrmLeadDto>> UpdateLeadAsync(Guid id, UpdateCrmLeadRequest request, CancellationToken ct = default)
    {
        var lead = await _context.CrmLeads
            .Include(l => l.AssignedEmployee)
            .Include(l => l.Activities)
            .FirstOrDefaultAsync(l => l.Id == id, ct);

        if (lead is null)
            return Result<CrmLeadDto>.Failure("Không tìm thấy Lead.");

        var fullName = request.FullName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(fullName))
            return Result<CrmLeadDto>.Failure("Họ tên khách hàng không được để trống.");

        var oldStage = lead.Stage;
        var newStage = CrmLeadStages.Normalize(request.Stage);
        var now = DateTime.UtcNow;
        var actor = _currentUserService.Username ?? "System";

        lead.FullName = fullName;
        lead.Phone = TrimOrNull(request.Phone);
        lead.Email = TrimOrNull(request.Email);
        lead.Source = string.IsNullOrWhiteSpace(request.Source) ? lead.Source : request.Source.Trim();
        lead.InterestType = string.IsNullOrWhiteSpace(request.InterestType) ? lead.InterestType : request.InterestType.Trim().ToUpperInvariant();
        lead.InterestedSubjectCode = TrimOrNull(request.InterestedSubjectCode);
        lead.Stage = newStage;
        lead.AssignedEmployeeId = request.AssignedEmployeeId;
        lead.EstimatedValue = Math.Max(0m, request.EstimatedValue);
        lead.NextFollowUpAt = NormalizeUtc(request.NextFollowUpAt);
        lead.LostReason = newStage == CrmLeadStages.Lost ? TrimOrNull(request.LostReason) : null;
        lead.Notes = TrimOrNull(request.Notes);
        lead.UpdatedAt = now;
        lead.UpdatedBy = actor;

        if (!string.Equals(oldStage, newStage, StringComparison.OrdinalIgnoreCase))
        {
            _context.CrmLeadActivities.Add(new CrmLeadActivity
            {
                CompanyId = lead.CompanyId,
                LeadId = lead.Id,
                ActivityType = "StageChanged",
                Content = $"Chuyển giai đoạn từ {oldStage} → {newStage}" +
                          (!string.IsNullOrWhiteSpace(lead.LostReason) ? $" (Lý do: {lead.LostReason})" : string.Empty),
                NextFollowUpAt = lead.NextFollowUpAt,
                CreatedBy = actor,
                CreatedAt = now
            });
        }

        await _context.SaveChangesAsync(ct);

        var loaded = await _context.CrmLeads
            .AsNoTracking()
            .Include(l => l.AssignedEmployee)
            .Include(l => l.Activities)
            .FirstAsync(l => l.Id == lead.Id, ct);

        return Result<CrmLeadDto>.Success(MapToDto(loaded));
    }

    public async Task<Result<CrmLeadDto>> UpdateLeadStageAsync(Guid id, UpdateCrmLeadStageRequest request, CancellationToken ct = default)
    {
        var lead = await _context.CrmLeads
            .Include(l => l.AssignedEmployee)
            .Include(l => l.Activities)
            .FirstOrDefaultAsync(l => l.Id == id, ct);

        if (lead is null)
            return Result<CrmLeadDto>.Failure("Không tìm thấy Lead.");

        if (!CrmLeadStages.IsValid(request.Stage))
            return Result<CrmLeadDto>.Failure($"Giai đoạn '{request.Stage}' không hợp lệ.");

        var oldStage = lead.Stage;
        var newStage = CrmLeadStages.Normalize(request.Stage);
        var now = DateTime.UtcNow;
        var actor = _currentUserService.Username ?? "System";

        lead.Stage = newStage;
        if (newStage == CrmLeadStages.Lost && !string.IsNullOrWhiteSpace(request.LostReason))
            lead.LostReason = request.LostReason.Trim();
        if (request.NextFollowUpAt.HasValue)
            lead.NextFollowUpAt = NormalizeUtc(request.NextFollowUpAt);
        lead.UpdatedAt = now;
        lead.UpdatedBy = actor;

        var content = $"Chuyển giai đoạn: {oldStage} → {newStage}";
        if (!string.IsNullOrWhiteSpace(request.Note))
            content += $" · {request.Note.Trim()}";
        if (!string.IsNullOrWhiteSpace(request.LostReason))
            content += $" (Lý do: {request.LostReason.Trim()})";

        _context.CrmLeadActivities.Add(new CrmLeadActivity
        {
            CompanyId = lead.CompanyId,
            LeadId = lead.Id,
            ActivityType = "StageChanged",
            Content = content,
            NextFollowUpAt = lead.NextFollowUpAt,
            CreatedBy = actor,
            CreatedAt = now
        });

        await _context.SaveChangesAsync(ct);
        return Result<CrmLeadDto>.Success(MapToDto(lead));
    }

    public async Task<Result<bool>> DeleteLeadAsync(Guid id, CancellationToken ct = default)
    {
        var lead = await _context.CrmLeads.FirstOrDefaultAsync(l => l.Id == id, ct);
        if (lead is null)
            return Result<bool>.Failure("Không tìm thấy Lead để xóa.");

        lead.IsDeleted = true;
        lead.DeletedAt = DateTime.UtcNow;
        lead.DeletedBy = _currentUserService.Username ?? "System";
        await _context.SaveChangesAsync(ct);
        return Result<bool>.Success(true);
    }

    public async Task<Result<CrmLeadActivityDto>> AddActivityAsync(Guid leadId, AddCrmLeadActivityRequest request, CancellationToken ct = default)
    {
        var lead = await _context.CrmLeads.FirstOrDefaultAsync(l => l.Id == leadId, ct);
        if (lead is null)
            return Result<CrmLeadActivityDto>.Failure("Không tìm thấy Lead.");

        var content = request.Content?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(content))
            return Result<CrmLeadActivityDto>.Failure("Nội dung chăm sóc không được để trống.");

        var now = DateTime.UtcNow;
        var actor = _currentUserService.Username ?? "System";
        var nextFollowUp = NormalizeUtc(request.NextFollowUpAt);

        var activity = new CrmLeadActivity
        {
            CompanyId = lead.CompanyId,
            LeadId = lead.Id,
            ActivityType = string.IsNullOrWhiteSpace(request.ActivityType) ? "Note" : request.ActivityType.Trim(),
            Content = content,
            NextFollowUpAt = nextFollowUp,
            CreatedBy = actor,
            CreatedAt = now
        };

        _context.CrmLeadActivities.Add(activity);

        if (lead.Stage == CrmLeadStages.New)
            lead.Stage = CrmLeadStages.Contacted;

        if (nextFollowUp.HasValue)
            lead.NextFollowUpAt = nextFollowUp;

        lead.UpdatedAt = now;
        lead.UpdatedBy = actor;

        await _context.SaveChangesAsync(ct);
        return Result<CrmLeadActivityDto>.Success(MapActivityDto(activity));
    }

    public async Task<Result<CrmConvertResultDto>> ConvertToCscaStudentAsync(
        Guid leadId,
        ConvertLeadToCscaStudentRequest request,
        CancellationToken ct = default)
    {
        var lead = await _context.CrmLeads
            .Include(l => l.AssignedEmployee)
            .Include(l => l.Activities)
            .FirstOrDefaultAsync(l => l.Id == leadId, ct);

        if (lead is null)
            return Result<CrmConvertResultDto>.Failure("Không tìm thấy Lead.");

        if (lead.Stage == CrmLeadStages.Won && lead.ConvertedEntityId.HasValue)
            return Result<CrmConvertResultDto>.Failure("Lead này đã được chốt và chuyển đổi trước đó.");

        var enrollReq = new EnrollStudentRequest(
            StudentName: lead.FullName,
            Email: lead.Email,
            PhoneNumber: lead.Phone,
            PaidAmount: Math.Max(0m, request.PaidAmount),
            PaymentStatus: request.PaymentStatus,
            Notes: string.IsNullOrWhiteSpace(request.Notes)
                ? $"Chuyển từ CRM Lead {lead.LeadCode} ({lead.Source})"
                : request.Notes.Trim(),
            Age: request.Age,
            Hometown: request.Hometown,
            DebtDueDate: request.DebtDueDate,
            DiscountAmount: Math.Max(0m, request.DiscountAmount),
            DiscountNote: request.DiscountNote);

        var enrollResult = await _cscaService.EnrollStudentAsync(request.ClassId, enrollReq, ct);
        if (!enrollResult.Succeeded || enrollResult.Value is null)
            return Result<CrmConvertResultDto>.Failure(enrollResult.Errors.FirstOrDefault() ?? "Không thể ghi danh học viên vào lớp CSCA.");

        var enrolledStudent = enrollResult.Value;
        var now = DateTime.UtcNow;
        var actor = _currentUserService.Username ?? "System";

        var party = await _partyResolver.ResolveAsync(new PartyResolutionRequest(
            CompanyId: lead.CompanyId,
            BusinessUnitId: lead.BusinessUnitId,
            Type: PartyType.Individual,
            Role: PartyRole.Student,
            DisplayName: lead.FullName,
            Email: lead.Email,
            Phone: lead.Phone), ct);

        lead.PartyId = party.Id;
        lead.Stage = CrmLeadStages.Won;
        lead.ConvertedEntityType = "CscaClassStudent";
        lead.ConvertedEntityId = enrolledStudent.Id;
        lead.ConvertedAt = now;
        if (enrolledStudent.PayableAmount > 0 && lead.EstimatedValue <= 0)
            lead.EstimatedValue = enrolledStudent.PayableAmount;
        lead.NextFollowUpAt = null;
        lead.UpdatedAt = now;
        lead.UpdatedBy = actor;

        var commissionBase = request.PaidAmount > 0 ? request.PaidAmount : enrolledStudent.PayableAmount;
        var (commissionAmount, workEntryId) = await TryCreateSaleCommissionEntryAsync(
            lead,
            commissionBase,
            request.CommissionAmount,
            request.CommissionRatePercent,
            $"Hoa hồng chốt học viên CSCA · {lead.FullName} ({lead.LeadCode})",
            ct);

        lead.CommissionAmount = commissionAmount;
        lead.CommissionWorkEntryId = workEntryId;

        _context.CrmLeadActivities.Add(new CrmLeadActivity
        {
            CompanyId = lead.CompanyId,
            LeadId = lead.Id,
            ActivityType = "Converted",
            Content = $"Chốt thành công sang Học viên CSCA (ID: {enrolledStudent.Id:D}, Đã thu: {enrolledStudent.PaidAmount:N0} đ)" +
                      (commissionAmount > 0 ? $" · Hoa hồng Sale: {commissionAmount:N0} đ" : string.Empty),
            CreatedBy = actor,
            CreatedAt = now
        });

        await _context.SaveChangesAsync(ct);

        var loaded = await _context.CrmLeads
            .AsNoTracking()
            .Include(l => l.AssignedEmployee)
            .Include(l => l.Activities)
            .FirstAsync(l => l.Id == lead.Id, ct);

        return Result<CrmConvertResultDto>.Success(new CrmConvertResultDto(
            MapToDto(loaded),
            "CscaClassStudent",
            enrolledStudent.Id,
            commissionAmount,
            workEntryId));
    }

    public async Task<Result<CrmConvertResultDto>> ConvertToSalesOrderAsync(
        Guid leadId,
        ConvertLeadToSalesOrderRequest request,
        CancellationToken ct = default)
    {
        var lead = await _context.CrmLeads
            .Include(l => l.AssignedEmployee)
            .Include(l => l.Activities)
            .FirstOrDefaultAsync(l => l.Id == leadId, ct);

        if (lead is null)
            return Result<CrmConvertResultDto>.Failure("Không tìm thấy Lead.");

        if (lead.Stage == CrmLeadStages.Won && lead.ConvertedEntityId.HasValue)
            return Result<CrmConvertResultDto>.Failure("Lead này đã được chốt đơn hàng trước đó.");

        Guid targetOrderId;
        decimal actualValue = Math.Max(0m, request.ActualOrderValue);
        string orderLabel;

        if (request.SalesOrderId.HasValue && request.SalesOrderId.Value != Guid.Empty)
        {
            var order = await _context.SalesOrders
                .AsNoTracking()
                .FirstOrDefaultAsync(o => o.Id == request.SalesOrderId.Value && o.CompanyId == lead.CompanyId, ct);

            if (order is null)
                return Result<CrmConvertResultDto>.Failure("Không tìm thấy đơn hàng Thời trang tương ứng.");

            targetOrderId = order.Id;
            if (actualValue <= 0) actualValue = order.TotalAmount;
            orderLabel = order.OrderNumber;
        }
        else
        {
            targetOrderId = Guid.NewGuid();
            if (actualValue <= 0) actualValue = lead.EstimatedValue;
            orderLabel = string.IsNullOrWhiteSpace(request.OrderNumber) ? $"SO-{lead.LeadCode}" : request.OrderNumber.Trim();
        }

        var now = DateTime.UtcNow;
        var actor = _currentUserService.Username ?? "System";

        lead.Stage = CrmLeadStages.Won;
        lead.ConvertedEntityType = "SalesOrder";
        lead.ConvertedEntityId = targetOrderId;
        lead.ConvertedAt = now;
        if (actualValue > 0) lead.EstimatedValue = actualValue;
        lead.NextFollowUpAt = null;
        lead.UpdatedAt = now;
        lead.UpdatedBy = actor;

        var (commissionAmount, workEntryId) = await TryCreateSaleCommissionEntryAsync(
            lead,
            actualValue,
            request.CommissionAmount,
            request.CommissionRatePercent,
            $"Hoa hồng chốt đơn Thời trang {orderLabel} · {lead.FullName} ({lead.LeadCode})",
            ct);

        lead.CommissionAmount = commissionAmount;
        lead.CommissionWorkEntryId = workEntryId;

        _context.CrmLeadActivities.Add(new CrmLeadActivity
        {
            CompanyId = lead.CompanyId,
            LeadId = lead.Id,
            ActivityType = "Converted",
            Content = $"Chốt thành công đơn hàng {orderLabel} (Giá trị: {actualValue:N0} đ)" +
                      (!string.IsNullOrWhiteSpace(request.Notes) ? $" · {request.Notes.Trim()}" : string.Empty) +
                      (commissionAmount > 0 ? $" · Hoa hồng Sale: {commissionAmount:N0} đ" : string.Empty),
            CreatedBy = actor,
            CreatedAt = now
        });

        await _context.SaveChangesAsync(ct);

        var loaded = await _context.CrmLeads
            .AsNoTracking()
            .Include(l => l.AssignedEmployee)
            .Include(l => l.Activities)
            .FirstAsync(l => l.Id == lead.Id, ct);

        return Result<CrmConvertResultDto>.Success(new CrmConvertResultDto(
            MapToDto(loaded),
            "SalesOrder",
            targetOrderId,
            commissionAmount,
            workEntryId));
    }

    public async Task<Result<CrmAnalyticsDto>> GetAnalyticsAsync(
        string? businessSegment = null,
        int? year = null,
        CancellationToken ct = default)
    {
        var companyId = _currentUserService.CompanyId;
        if (!companyId.HasValue)
            return Result<CrmAnalyticsDto>.Failure("Không xác định được doanh nghiệp hiện tại.");

        var activeYear = year is >= 2020 and <= 2100 ? year.Value : DateTime.UtcNow.AddHours(7).Year;
        var vnTodayEndUtc = DateTime.UtcNow.AddHours(7).Date.AddDays(1).AddTicks(-1).AddHours(-7);

        var query = _context.CrmLeads
            .AsNoTracking()
            .Where(l => l.CompanyId == companyId.Value);

        if (TryParseSegment(businessSegment, out var seg))
            query = query.Where(l => l.BusinessSegment == seg);

        var leads = await query
            .Select(l => new
            {
                l.Stage,
                l.Source,
                l.AssignedEmployeeId,
                AssignedEmployeeName = l.AssignedEmployee != null ? l.AssignedEmployee.FullName : null,
                l.EstimatedValue,
                l.CommissionAmount,
                l.NextFollowUpAt,
                l.ConvertedAt,
                l.UpdatedAt,
                l.CreatedAt
            })
            .ToListAsync(ct);

        var totalLeads = leads.Count;
        var wonLeads = leads.Count(l => l.Stage == CrmLeadStages.Won);
        var lostLeads = leads.Count(l => l.Stage == CrmLeadStages.Lost);
        var dueToday = leads.Count(l =>
            l.Stage != CrmLeadStages.Won
            && l.Stage != CrmLeadStages.Lost
            && l.NextFollowUpAt != null
            && l.NextFollowUpAt <= vnTodayEndUtc);

        var conversionRate = totalLeads > 0 ? Math.Round((decimal)wonLeads * 100m / totalLeads, 1) : 0m;
        var totalPipelineValue = leads
            .Where(l => l.Stage != CrmLeadStages.Lost)
            .Sum(l => l.EstimatedValue);
        var totalWonValue = leads
            .Where(l => l.Stage == CrmLeadStages.Won)
            .Sum(l => l.EstimatedValue);

        var byStage = CrmLeadStages.All.Select(st =>
        {
            var list = leads.Where(l => l.Stage == st).ToList();
            return new CrmStageCountDto(st, list.Count, list.Sum(x => x.EstimatedValue));
        }).ToList();

        var bySource = leads
            .GroupBy(l => string.IsNullOrWhiteSpace(l.Source) ? "Khác" : l.Source)
            .Select(g =>
            {
                var t = g.Count();
                var w = g.Count(x => x.Stage == CrmLeadStages.Won);
                return new CrmSourceAnalyticsDto(
                    g.Key,
                    t,
                    w,
                    t > 0 ? Math.Round((decimal)w * 100m / t, 1) : 0m,
                    g.Where(x => x.Stage == CrmLeadStages.Won).Sum(x => x.EstimatedValue));
            })
            .OrderByDescending(x => x.WonValue)
            .ThenByDescending(x => x.TotalLeads)
            .ToList();

        var bySale = leads
            .GroupBy(l => new
            {
                l.AssignedEmployeeId,
                Name = l.AssignedEmployeeName ?? "Chưa phân công"
            })
            .Select(g =>
            {
                var t = g.Count();
                var w = g.Count(x => x.Stage == CrmLeadStages.Won);
                return new CrmSaleLeaderboardItemDto(
                    g.Key.AssignedEmployeeId,
                    g.Key.Name,
                    t,
                    w,
                    t > 0 ? Math.Round((decimal)w * 100m / t, 1) : 0m,
                    g.Where(x => x.Stage == CrmLeadStages.Won).Sum(x => x.EstimatedValue),
                    g.Sum(x => x.CommissionAmount));
            })
            .OrderByDescending(x => x.WonValue)
            .ThenByDescending(x => x.WonLeads)
            .ToList();

        var monthlyWon = Enumerable.Range(1, 12).Select(m =>
        {
            var matched = leads.Where(l =>
                l.Stage == CrmLeadStages.Won
                && ((l.ConvertedAt ?? l.UpdatedAt ?? l.CreatedAt).AddHours(7).Year == activeYear)
                && ((l.ConvertedAt ?? l.UpdatedAt ?? l.CreatedAt).AddHours(7).Month == m)).ToList();
            return new CrmMonthlyWonDto(m, matched.Count, matched.Sum(x => x.EstimatedValue));
        }).ToList();

        return Result<CrmAnalyticsDto>.Success(new CrmAnalyticsDto(
            activeYear,
            totalLeads,
            dueToday,
            wonLeads,
            lostLeads,
            conversionRate,
            totalPipelineValue,
            totalWonValue,
            byStage,
            bySource,
            bySale,
            monthlyWon));
    }

    private async Task<(decimal CommissionAmount, Guid? WorkEntryId)> TryCreateSaleCommissionEntryAsync(
        CrmLead lead,
        decimal baseValue,
        decimal? explicitAmount,
        decimal? ratePercent,
        string title,
        CancellationToken ct)
    {
        var amount = explicitAmount.HasValue && explicitAmount.Value > 0
            ? Math.Round(explicitAmount.Value, 0, MidpointRounding.AwayFromZero)
            : (ratePercent.HasValue && ratePercent.Value > 0 && baseValue > 0
                ? Math.Round(baseValue * ratePercent.Value / 100m, 0, MidpointRounding.AwayFromZero)
                : 0m);

        if (amount <= 0 || !lead.AssignedEmployeeId.HasValue)
            return (amount, null);

        var vnToday = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        var activePeriod = await _context.PayrollPeriods
            .Where(p => p.CompanyId == lead.CompanyId
                && (p.Status == PayrollStatus.Draft || p.Status == PayrollStatus.Calculated)
                && p.StartDate <= vnToday
                && p.EndDate >= vnToday)
            .OrderByDescending(p => p.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (activePeriod is null)
        {
            // Fallback to most recent open Draft/Calculated period of the company
            activePeriod = await _context.PayrollPeriods
                .Where(p => p.CompanyId == lead.CompanyId
                    && (p.Status == PayrollStatus.Draft || p.Status == PayrollStatus.Calculated))
                .OrderByDescending(p => p.EndDate)
                .FirstOrDefaultAsync(ct);
        }

        if (activePeriod is null)
            return (amount, null);

        var entry = new PayrollWorkEntry
        {
            CompanyId = lead.CompanyId,
            BusinessUnitId = lead.BusinessUnitId,
            PayrollPeriodId = activePeriod.Id,
            EmployeeId = lead.AssignedEmployeeId.Value,
            WorkType = "SALE_COMMISSION",
            ReferenceCode = lead.LeadCode,
            Title = title.Length > 200 ? title[..200] : title,
            WorkDate = vnToday,
            Quantity = 1m,
            UnitRate = amount,
            Amount = amount,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = _currentUserService.Username ?? "System"
        };

        _context.PayrollWorkEntries.Add(entry);
        return (amount, entry.Id);
    }

    private async Task<string> GenerateNextLeadCodeAsync(Guid companyId, CancellationToken ct)
    {
        var yearSuffix = DateTime.UtcNow.AddHours(7).ToString("yyMM", CultureInfo.InvariantCulture);
        var prefix = $"LD-{yearSuffix}-";
        var existingCount = await _context.CrmLeads
            .IgnoreQueryFilters()
            .CountAsync(l => l.CompanyId == companyId && l.LeadCode.StartsWith(prefix), ct);

        return $"{prefix}{(existingCount + 1):0000}";
    }

    private static CrmLeadDto MapToDto(CrmLead l) => new(
        l.Id,
        l.LeadCode,
        l.BusinessSegment,
        l.PartyId,
        l.FullName,
        l.Phone,
        l.Email,
        l.Source,
        l.InterestType,
        l.InterestedSubjectCode,
        l.Stage,
        l.AssignedEmployeeId,
        l.AssignedEmployee?.FullName,
        l.EstimatedValue,
        l.NextFollowUpAt,
        l.LostReason,
        l.Notes,
        l.ConvertedEntityType,
        l.ConvertedEntityId,
        l.ConvertedAt,
        l.CommissionAmount,
        l.CommissionWorkEntryId,
        l.Activities?.Count ?? 0,
        l.CreatedAt,
        l.UpdatedAt);

    private static CrmLeadActivityDto MapActivityDto(CrmLeadActivity a) => new(
        a.Id,
        a.LeadId,
        a.ActivityType,
        a.Content,
        a.NextFollowUpAt,
        a.CreatedBy,
        a.CreatedAt);

    private static bool TryParseSegment(string? raw, out BusinessSegment segment)
    {
        segment = BusinessSegment.TECHNOLOGY_EDUCATION;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        var norm = raw.Trim().ToUpperInvariant();
        if (norm is "FASHION" or "THOI_TRANG")
        {
            segment = BusinessSegment.FASHION;
            return true;
        }
        if (norm is "TECHNOLOGY_EDUCATION" or "EDTECH" or "TECH" or "CSCA")
        {
            segment = BusinessSegment.TECHNOLOGY_EDUCATION;
            return true;
        }

        return Enum.TryParse(raw, ignoreCase: true, out segment);
    }

    private static string? TrimOrNull(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    private static DateTime? NormalizeUtc(DateTime? dt)
    {
        if (!dt.HasValue) return null;
        return dt.Value.Kind switch
        {
            DateTimeKind.Utc => dt.Value,
            DateTimeKind.Local => dt.Value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(dt.Value, DateTimeKind.Utc)
        };
    }
}
