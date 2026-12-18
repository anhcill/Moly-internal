using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Notifications.DTOs;
using InternalManagement.Application.Features.Notifications.Services;

namespace InternalManagement.Infrastructure.Services;

public sealed class AuditLogQueryService : IAuditLogQueryService
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUserService;

    public AuditLogQueryService(IApplicationDbContext context, ICurrentUserService currentUserService)
    {
        _context = context;
        _currentUserService = currentUserService;
    }

    public async Task<Result<PaginatedResult<AuditLogItemDto>>> GetAuditLogsAsync(
        string? entityName = null,
        string? action = null,
        Guid? userId = null,
        string? search = null,
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        int pageIndex = 1,
        int pageSize = 50,
        CancellationToken ct = default)
    {
        var companyId = _currentUserService.CompanyId;
        if (!companyId.HasValue)
            return Result<PaginatedResult<AuditLogItemDto>>.Failure("Không xác định được doanh nghiệp hiện tại.");

        pageIndex = Math.Max(1, pageIndex);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var query = BuildFilteredQuery(companyId.Value, entityName, action, userId, search, fromUtc, toUtc);
        var total = await query.CountAsync(ct);

        var logs = await query
            .OrderByDescending(a => a.CreatedAt)
            .Skip((pageIndex - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var userIds = logs.Where(a => a.UserId.HasValue).Select(a => a.UserId!.Value).Distinct().ToList();
        var userMap = userIds.Count > 0
            ? await _context.Users.IgnoreQueryFilters()
                .AsNoTracking()
                .Where(u => userIds.Contains(u.Id))
                .Select(u => new { u.Id, u.Username, u.FullName })
                .ToDictionaryAsync(u => u.Id, ct)
            : [];

        var items = logs.Select(a =>
        {
            var hasUser = a.UserId.HasValue && userMap.TryGetValue(a.UserId.Value, out var u);
            return new AuditLogItemDto(
                a.Id,
                a.UserId,
                hasUser ? userMap[a.UserId!.Value].Username : "System",
                hasUser ? userMap[a.UserId!.Value].FullName : "Hệ thống tự động",
                a.Action,
                a.EntityName,
                a.EntityId,
                a.OldValues,
                a.NewValues,
                a.IpAddress,
                a.CreatedAt);
        }).ToList();

        return Result<PaginatedResult<AuditLogItemDto>>.Success(
            new PaginatedResult<AuditLogItemDto>(items, total, pageIndex, pageSize));
    }

    public async Task<Result<byte[]>> ExportAuditLogsCsvAsync(
        string? entityName = null,
        string? action = null,
        string? search = null,
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        CancellationToken ct = default)
    {
        var page = await GetAuditLogsAsync(entityName, action, null, search, fromUtc, toUtc, 1, 200, ct);
        if (!page.Succeeded || page.Value is null)
            return Result<byte[]>.Failure(page.Errors.FirstOrDefault() ?? "Xuất CSV thất bại.");

        var sb = new StringBuilder();
        sb.AppendLine("ThoiGianVN,TaiKhoan,HoTen,HanhDong,DoiTuong,MaBanGhi,GiaTriCu,GiaTriMoi,IP");
        foreach (var item in page.Value.Items)
        {
            var vnTime = item.CreatedAt.AddHours(7).ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture);
            sb.AppendLine(string.Join(",",
                Csv(vnTime),
                Csv(item.Username),
                Csv(item.UserFullName),
                Csv(item.Action),
                Csv(item.EntityName),
                Csv(item.EntityId),
                Csv(item.OldValues),
                Csv(item.NewValues),
                Csv(item.IpAddress)));
        }

        var preamble = Encoding.UTF8.GetPreamble();
        var body = Encoding.UTF8.GetBytes(sb.ToString());
        var result = new byte[preamble.Length + body.Length];
        Buffer.BlockCopy(preamble, 0, result, 0, preamble.Length);
        Buffer.BlockCopy(body, 0, result, preamble.Length, body.Length);
        return Result<byte[]>.Success(result);
    }

    private IQueryable<Domain.Entities.Identity.AuditLog> BuildFilteredQuery(
        Guid companyId,
        string? entityName,
        string? action,
        Guid? userId,
        string? search,
        DateTime? fromUtc,
        DateTime? toUtc)
    {
        var query = _context.AuditLogs
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId);

        if (!string.IsNullOrWhiteSpace(entityName))
        {
            var e = entityName.Trim();
            query = query.Where(a => a.EntityName == e);
        }

        if (!string.IsNullOrWhiteSpace(action))
        {
            var act = action.Trim().ToLowerInvariant();
            query = query.Where(a => a.Action.ToLower() == act);
        }

        if (userId.HasValue && userId.Value != Guid.Empty)
            query = query.Where(a => a.UserId == userId.Value);

        if (fromUtc.HasValue)
            query = query.Where(a => a.CreatedAt >= fromUtc.Value);

        if (toUtc.HasValue)
            query = query.Where(a => a.CreatedAt <= toUtc.Value);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLowerInvariant();
            query = query.Where(a =>
                a.EntityName.ToLower().Contains(s)
                || a.EntityId.ToLower().Contains(s)
                || a.Action.ToLower().Contains(s)
                || (a.OldValues != null && a.OldValues.ToLower().Contains(s))
                || (a.NewValues != null && a.NewValues.ToLower().Contains(s)));
        }

        return query;
    }

    private static string Csv(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "\"\"";
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
