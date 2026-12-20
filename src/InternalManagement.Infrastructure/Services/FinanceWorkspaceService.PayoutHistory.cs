using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Finance.DTOs;
using InternalManagement.Application.Features.Integration.Models;
using InternalManagement.Domain.Entities.Finance;
using InternalManagement.Domain.Entities.Identity;
using Microsoft.EntityFrameworkCore;

namespace InternalManagement.Infrastructure.Services;

public sealed partial class FinanceWorkspaceService
{
    private static readonly string[] SupportedProofContentTypes = ["image/", "application/pdf"];

    private async Task<List<TeacherPayoutHistoryDto>> BuildPayoutHistoryItemsAsync(
        Guid companyId,
        IReadOnlyList<TeacherCostWorkspaceDto> teachers,
        CancellationToken ct)
    {
        var paymentRows = await Scope(db.TeacherPayments.AsNoTracking(), companyId)
            .OrderByDescending(x => x.PaidAt)
            .ThenByDescending(x => x.CreatedAt)
            .ToListAsync(ct);
        var advanceRows = await Scope(db.TeacherAdvances.AsNoTracking(), companyId)
            .Where(x => x.Status != "Cancelled")
            .OrderByDescending(x => x.IssuedAt)
            .ThenByDescending(x => x.CreatedAt)
            .ToListAsync(ct);
        if (paymentRows.Count == 0 && advanceRows.Count == 0)
            return [];

        var employeeIds = paymentRows.Select(x => x.EmployeeId)
            .Concat(advanceRows.Select(x => x.EmployeeId))
            .Distinct()
            .ToList();
        var employees = await db.Employees.AsNoTracking()
            .Where(x => x.CompanyId == companyId && employeeIds.Contains(x.Id))
            .Select(x => new TeacherEmployeeSummary(
                x.Id,
                x.FullName,
                x.EmployeeCode,
                x.Email,
                x.Phone,
                x.Position,
                x.BankName,
                x.BankAccountNumber,
                x.BankAccountHolder,
                x.PartTimeUnitRate))
            .ToDictionaryAsync(x => x.Id, ct);

        return BuildPayoutHistoryItemsFromData(paymentRows, advanceRows, employees, teachers);
    }

    private static List<TeacherPayoutHistoryDto> BuildPayoutHistoryItemsFromData(
        IReadOnlyList<TeacherPayment> allPayments,
        IReadOnlyList<TeacherAdvance> allAdvances,
        Dictionary<Guid, TeacherEmployeeSummary> employees,
        IReadOnlyList<TeacherCostWorkspaceDto> teachers)
    {
        var paymentRows = allPayments
            .OrderByDescending(x => x.PaidAt)
            .ThenByDescending(x => x.CreatedAt)
            .ToList();
        var advanceRows = allAdvances
            .Where(x => x.Status != "Cancelled")
            .OrderByDescending(x => x.IssuedAt)
            .ThenByDescending(x => x.CreatedAt)
            .ToList();
        if (paymentRows.Count == 0 && advanceRows.Count == 0)
            return [];

        var teacherById = teachers.ToDictionary(x => x.EmployeeId);

        var items = paymentRows.Select(row =>
        {
            teacherById.TryGetValue(row.EmployeeId, out var workspace);
            employees.TryGetValue(row.EmployeeId, out var emp);
            var localPaid = row.PaidAt.AddHours(7);
            var code = !string.IsNullOrWhiteSpace(row.ReceiptCode)
                ? row.ReceiptCode!
                : $"CL-{localPaid:yyyyMMdd}-{row.Id.ToString("N")[..6].ToUpperInvariant()}";
            var periodLabel = !string.IsNullOrWhiteSpace(row.PeriodLabel)
                ? row.PeriodLabel
                : $"T{localPaid:MM/yyyy}";
            return new TeacherPayoutHistoryDto(
                Id: row.Id,
                ReceiptCode: code,
                EmployeeId: row.EmployeeId,
                TeacherName: emp?.FullName ?? workspace?.TeacherName ?? "Giáo viên",
                EmployeeCode: emp?.EmployeeCode ?? workspace?.EmployeeCode,
                Email: emp?.Email ?? workspace?.Email,
                Phone: emp?.Phone ?? workspace?.Phone,
                BankName: row.BankNameSnapshot ?? emp?.BankName ?? workspace?.BankName,
                BankAccountNumber: row.BankAccountNumberSnapshot ?? emp?.BankAccountNumber ?? workspace?.BankAccountNumber,
                BankAccountHolder: row.BankAccountHolderSnapshot ?? emp?.BankAccountHolder ?? workspace?.BankAccountHolder,
                TeacherLmsId: workspace?.TeacherLmsId,
                PeriodLabel: periodLabel,
                GrossEarnedAmount: row.GrossEarnedSnapshot > 0 ? row.GrossEarnedSnapshot : (workspace?.GrossEarnedAmount ?? 0m),
                BonusAmount: row.BonusSnapshot,
                DeductionAmount: row.DeductionSnapshot,
                NetPayableAmount: row.NetPayableSnapshot > 0 ? row.NetPayableSnapshot : (row.Amount + row.AdvanceAppliedAmount + row.RemainingAfterThis),
                SettledBeforeThis: row.SettledBeforeThis,
                CashAmount: row.Amount,
                AdvanceAppliedAmount: row.AdvanceAppliedAmount,
                RemainingAfterThis: row.RemainingAfterThis,
                SettlementStatusAfter: string.IsNullOrWhiteSpace(row.SettlementStatusAfter)
                    ? (row.RemainingAfterThis == 0 ? "paid" : "partial")
                    : row.SettlementStatusAfter,
                PaymentMethod: string.IsNullOrWhiteSpace(row.PaymentMethod)
                    ? (row.Amount == 0 && row.AdvanceAppliedAmount > 0 ? "AdvanceOffset" : "BankTransfer")
                    : row.PaymentMethod,
                TransferReference: row.TransferReference,
                PaidAt: row.PaidAt,
                Description: row.Description,
                ProofDocumentId: row.ProofDocumentId,
                ProofUrl: row.ProofUrl,
                ProofFileName: row.ProofFileName,
                LmsSyncStatus: string.IsNullOrWhiteSpace(row.LmsSyncStatus)
                    ? (workspace?.TeacherLmsId is > 0 ? "Pending" : "NotLinked")
                    : row.LmsSyncStatus,
                LmsSyncError: row.LmsSyncError,
                LmsSyncedAt: row.LmsSyncedAt,
                CreatedBy: row.CreatedBy);
        }).ToList();

        foreach (var adv in advanceRows)
        {
            teacherById.TryGetValue(adv.EmployeeId, out var workspace);
            employees.TryGetValue(adv.EmployeeId, out var emp);
            var localIssued = adv.IssuedAt.AddHours(7);
            var code = $"TU-{localIssued:yyyyMMdd}-{adv.Id.ToString("N")[..6].ToUpperInvariant()}";
            var effectiveAdvanceRow = workspace?.Advances?.FirstOrDefault(a => a.Id == adv.Id);
            var remainingAdvance = effectiveAdvanceRow?.RemainingAmount
                ?? Math.Max(0m, adv.Amount - adv.ReturnedAmount - adv.AppliedAmount);
            var appliedOrAuto = effectiveAdvanceRow?.AppliedAmount ?? adv.AppliedAmount;
            items.Add(new TeacherPayoutHistoryDto(
                Id: adv.Id,
                ReceiptCode: code,
                EmployeeId: adv.EmployeeId,
                TeacherName: emp?.FullName ?? workspace?.TeacherName ?? "Giáo viên",
                EmployeeCode: emp?.EmployeeCode ?? workspace?.EmployeeCode,
                Email: emp?.Email ?? workspace?.Email,
                Phone: emp?.Phone ?? workspace?.Phone,
                BankName: emp?.BankName ?? workspace?.BankName,
                BankAccountNumber: emp?.BankAccountNumber ?? workspace?.BankAccountNumber,
                BankAccountHolder: emp?.BankAccountHolder ?? workspace?.BankAccountHolder,
                TeacherLmsId: workspace?.TeacherLmsId,
                PeriodLabel: $"T{localIssued:MM/yyyy}",
                GrossEarnedAmount: 0m,
                BonusAmount: 0m,
                DeductionAmount: 0m,
                NetPayableAmount: adv.Amount,
                SettledBeforeThis: 0m,
                CashAmount: adv.Amount,
                AdvanceAppliedAmount: appliedOrAuto,
                RemainingAfterThis: remainingAdvance,
                SettlementStatusAfter: "advance",
                PaymentMethod: "Advance",
                TransferReference: null,
                PaidAt: adv.IssuedAt,
                Description: string.IsNullOrWhiteSpace(adv.Description) ? "Ứng trước giáo viên" : adv.Description,
                ProofDocumentId: null,
                ProofUrl: null,
                ProofFileName: null,
                LmsSyncStatus: "NotApplicable",
                LmsSyncError: null,
                LmsSyncedAt: null,
                CreatedBy: adv.CreatedBy));
        }

        return items
            .OrderByDescending(x => x.PaidAt)
            .ToList();
    }

    public async Task<Result<TeacherPaymentProofDto>> UploadTeacherPaymentProofAsync(
        Guid paymentId,
        Stream content,
        string fileName,
        string? contentType,
        long length,
        CancellationToken ct)
    {
        var company = await CompanyAsync(ct);
        if (company is null)
            return Result<TeacherPaymentProofDto>.Failure("Không xác định được công ty hiện tại.");

        var payment = await Scope(db.TeacherPayments, company.Value)
            .FirstOrDefaultAsync(x => x.Id == paymentId, ct);
        if (payment is null)
            return Result<TeacherPaymentProofDto>.Failure("Không tìm thấy giao dịch chuyển lương trong phạm vi được phép.");

        if (fileStorage is null)
            return Result<TeacherPaymentProofDto>.Failure("Dịch vụ lưu trữ Cloudinary chưa được bật trên API.");

        var upload = await fileStorage.UploadAsync(
            content,
            fileName,
            contentType,
            length,
            $"teacher-payroll-proofs/{company.Value:N}",
            ct);
        if (!upload.Succeeded || upload.Value is null)
            return Result<TeacherPaymentProofDto>.Failure(upload.Errors);

        var stored = upload.Value;
        var resolvedContentType = string.IsNullOrWhiteSpace(contentType)
            || !SupportedProofContentTypes.Any(prefix => contentType.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            ? (string.Equals(stored.Format, "pdf", StringComparison.OrdinalIgnoreCase) ? "application/pdf" : $"image/{stored.Format ?? "jpeg"}")
            : contentType;

        var document = new Document
        {
            Id = Guid.NewGuid(),
            CompanyId = company.Value,
            BusinessUnitId = payment.BusinessUnitId,
            FileName = Path.GetFileName(fileName),
            StoragePath = stored.SecureUrl,
            ContentType = resolvedContentType,
            FileSizeBytes = stored.Bytes,
            Category = "SalaryTransferProof",
            EntityType = nameof(TeacherPayment),
            EntityId = payment.Id,
            StorageProvider = "Cloudinary",
            StoragePublicId = stored.PublicId,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = currentUser?.UserId?.ToString() ?? currentUser?.Username
        };
        db.Documents.Add(document);

        payment.ProofDocumentId = document.Id;
        payment.ProofUrl = stored.SecureUrl;
        payment.ProofFileName = document.FileName;
        payment.UpdatedAt = DateTime.UtcNow;
        payment.UpdatedBy = currentUser?.Username;
        await db.SaveChangesAsync(ct);

        var workspace = (await GetTeacherCostsForCompany(company.Value, ct))
            .FirstOrDefault(x => x.EmployeeId == payment.EmployeeId);
        if (workspace is not null)
            await TryPushPaymentSettlementToLmsAsync(payment, workspace, ct);

        return Result<TeacherPaymentProofDto>.Success(new TeacherPaymentProofDto(
            payment.Id,
            document.Id,
            document.FileName,
            document.ContentType,
            document.FileSizeBytes,
            stored.SecureUrl,
            payment.LmsSyncStatus,
            payment.LmsSyncError));
    }

    public async Task<Result<TeacherPayoutHistoryDto>> RetryTeacherPaymentLmsSyncAsync(Guid paymentId, CancellationToken ct)
    {
        var company = await CompanyAsync(ct);
        if (company is null)
            return Result<TeacherPayoutHistoryDto>.Failure("Không xác định được công ty hiện tại.");

        var payment = await Scope(db.TeacherPayments, company.Value)
            .FirstOrDefaultAsync(x => x.Id == paymentId, ct);
        if (payment is null)
            return Result<TeacherPayoutHistoryDto>.Failure("Không tìm thấy giao dịch chuyển lương cần đồng bộ.");

        var teachers = await GetTeacherCostsForCompany(company.Value, ct);
        var workspace = teachers.FirstOrDefault(x => x.EmployeeId == payment.EmployeeId);
        if (workspace is null || workspace.TeacherLmsId is not > 0)
            return Result<TeacherPayoutHistoryDto>.Failure("Giáo viên này chưa liên kết tài khoản CSCA Course LMS.");

        await TryPushPaymentSettlementToLmsAsync(payment, workspace, ct);
        if (string.Equals(payment.LmsSyncStatus, "Failed", StringComparison.OrdinalIgnoreCase))
            return Result<TeacherPayoutHistoryDto>.Failure($"Đồng bộ sang CSCA Course thất bại: {payment.LmsSyncError}");

        var history = (await BuildPayoutHistoryItemsAsync(company.Value, teachers, ct))
            .FirstOrDefault(x => x.Id == payment.Id);
        return history is not null
            ? Result<TeacherPayoutHistoryDto>.Success(history)
            : Result<TeacherPayoutHistoryDto>.Failure("Không đọc lại được bản ghi lịch sử chuyển lương.");
    }

    private async Task TryPushPaymentSettlementToLmsAsync(
        TeacherPayment payment,
        TeacherCostWorkspaceDto workspace,
        CancellationToken ct)
    {
        if (lmsClient is null || workspace.TeacherLmsId is not { } teacherLmsId || teacherLmsId <= 0)
        {
            payment.LmsSyncStatus = "NotLinked";
            payment.LmsSyncError = null;
            await db.SaveChangesAsync(ct);
            return;
        }

        var settlementStatus = workspace.UnpaidEarned == 0 ? "paid" : "partial";
        var correlationId = Guid.NewGuid().ToString("N");
        var referenceCode = payment.TransferReference ?? payment.ReceiptCode;
        var periodTag = !string.IsNullOrWhiteSpace(payment.PeriodLabel)
            ? payment.PeriodLabel
            : $"{payment.PaidAt.AddHours(7):yyyy-MM}";

        try
        {
            await lmsClient.UpdateTeacherSettlementAsync(
                new LmsTeacherSettlementUpdate(
                    TeacherLmsId: teacherLmsId,
                    BonusAmount: workspace.BonusAmount,
                    DeductionAmount: workspace.DeductionAmount,
                    PaymentStatus: settlementStatus,
                    Notes: payment.Description,
                    PaidAt: payment.PaidAt,
                    Period: "all",
                    PaidAmount: workspace.SettledAmount,
                    AdvanceAppliedAmount: workspace.AdvancesApplied,
                    RemainingAmount: workspace.UnpaidEarned,
                    ProofUrl: payment.ProofUrl,
                    ProofFileName: payment.ProofFileName,
                    LastPaymentReference: referenceCode,
                    SourceSystem: "internal_management",
                    SourceUpdatedAt: DateTime.UtcNow,
                    PaymentEvent: new LmsTeacherSettlementPaymentEvent(
                        ExternalPaymentId: payment.Id.ToString("N"),
                        Period: periodTag,
                        CashAmount: payment.Amount,
                        AdvanceAppliedAmount: payment.AdvanceAppliedAmount,
                        TotalSettledAmount: payment.Amount + payment.AdvanceAppliedAmount,
                        BonusAmount: payment.BonusSnapshot,
                        DeductionAmount: payment.DeductionSnapshot,
                        RemainingAfter: workspace.UnpaidEarned,
                        PaymentStatus: settlementStatus,
                        PaymentMethod: payment.PaymentMethod,
                        TransferReference: payment.TransferReference,
                        ReceiptCode: payment.ReceiptCode,
                        Notes: payment.Description,
                        ProofUrl: payment.ProofUrl,
                        ProofFileName: payment.ProofFileName,
                        PaidAt: payment.PaidAt)),
                new LmsOutboundRequestContext($"finance-pay:{payment.Id:N}:{DateTime.UtcNow:yyyyMMddHHmmss}", correlationId),
                ct);

            payment.LmsSyncStatus = "Synced";
            payment.LmsSyncError = null;
            payment.LmsSyncedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            payment.LmsSyncStatus = "Failed";
            payment.LmsSyncError = ex.Message.Length > 480 ? ex.Message[..480] : ex.Message;
            await db.SaveChangesAsync(ct);
            System.Diagnostics.Debug.WriteLine($"Unable to push teacher payment status to LMS: {ex.Message}");
        }
    }
}
