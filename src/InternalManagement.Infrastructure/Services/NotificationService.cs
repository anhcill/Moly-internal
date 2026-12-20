using System.Globalization;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Notifications.DTOs;
using InternalManagement.Application.Features.Notifications.Services;
using InternalManagement.Domain.Entities.Notifications;
using InternalManagement.Domain.Enums;

namespace InternalManagement.Infrastructure.Services;

public sealed class NotificationService : INotificationService
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUserService;
    private readonly IConfiguration _configuration;
    private readonly ILogger<NotificationService> _logger;
    private readonly IHttpClientFactory? _httpClientFactory;

    public NotificationService(
        IApplicationDbContext context,
        ICurrentUserService currentUserService,
        IConfiguration configuration,
        ILogger<NotificationService> logger,
        IHttpClientFactory? httpClientFactory = null)
    {
        _context = context;
        _currentUserService = currentUserService;
        _configuration = configuration;
        _logger = logger;
        _httpClientFactory = httpClientFactory;
    }

    public async Task<Result<NotificationFeedDto>> GetNotificationsAsync(
        bool unreadOnly = false,
        string? category = null,
        int limit = 60,
        CancellationToken ct = default)
    {
        var companyId = _currentUserService.CompanyId;
        var userId = _currentUserService.UserId;
        if (!companyId.HasValue)
            return Result<NotificationFeedDto>.Failure("Không xác định được doanh nghiệp hiện tại.");

        limit = Math.Clamp(limit, 1, 200);

        var baseQuery = _context.AppNotifications
            .AsNoTracking()
            .Where(n => n.CompanyId == companyId.Value && (n.UserId == null || n.UserId == userId));

        var unreadCount = await baseQuery.CountAsync(n => !n.IsRead, ct);

        if (unreadOnly)
            baseQuery = baseQuery.Where(n => !n.IsRead);

        if (!string.IsNullOrWhiteSpace(category))
        {
            var cat = category.Trim();
            baseQuery = baseQuery.Where(n => n.Category == cat);
        }

        var items = await baseQuery
            .OrderByDescending(n => n.CreatedAt)
            .Take(limit)
            .Select(n => new AppNotificationDto(
                n.Id,
                n.Category,
                n.Severity,
                n.Title,
                n.Message,
                n.TargetType,
                n.TargetId,
                n.IsRead,
                n.ReadAt,
                n.CreatedAt))
            .ToListAsync(ct);

        return Result<NotificationFeedDto>.Success(new NotificationFeedDto(unreadCount, items));
    }

    public async Task<Result> MarkAsReadAsync(Guid id, CancellationToken ct = default)
    {
        var companyId = _currentUserService.CompanyId;
        if (!companyId.HasValue)
            return Result.Failure("Không xác định được doanh nghiệp hiện tại.");

        var item = await _context.AppNotifications
            .FirstOrDefaultAsync(n => n.Id == id && n.CompanyId == companyId.Value, ct);
        if (item is null)
            return Result.Failure("Không tìm thấy thông báo.");

        if (!item.IsRead)
        {
            item.IsRead = true;
            item.ReadAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(ct);
        }

        return Result.Success();
    }

    public async Task<Result<int>> MarkAllAsReadAsync(CancellationToken ct = default)
    {
        var companyId = _currentUserService.CompanyId;
        var userId = _currentUserService.UserId;
        if (!companyId.HasValue)
            return Result<int>.Failure("Không xác định được doanh nghiệp hiện tại.");

        var unread = await _context.AppNotifications
            .Where(n => n.CompanyId == companyId.Value && !n.IsRead && (n.UserId == null || n.UserId == userId))
            .ToListAsync(ct);

        var now = DateTime.UtcNow;
        foreach (var n in unread)
        {
            n.IsRead = true;
            n.ReadAt = now;
        }

        if (unread.Count > 0)
            await _context.SaveChangesAsync(ct);

        return Result<int>.Success(unread.Count);
    }

    public async Task<Result<AlertsScanResultDto>> RunOperationalAlertsScanAsync(Guid? companyId = null, CancellationToken ct = default)
    {
        var previousBypass = _context.BypassTenantFilter;
        _context.BypassTenantFilter = true;
        try
        {
            var targetCompanies = companyId.HasValue && companyId.Value != Guid.Empty
                ? [companyId.Value]
                : await _context.Companies.Where(c => !c.IsDeleted && c.IsActive).Select(c => c.Id).ToListAsync(ct);

            var todayVn = DateTime.UtcNow.AddHours(7).Date;
            var dayTag = todayVn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var debtThresholdUtc = DateTime.UtcNow.AddDays(3);
            var payrollStaleCutoff = DateTime.UtcNow.AddHours(-24);

            int totalCreated = 0, debtCount = 0, invCount = 0, payrollCount = 0, dlqCount = 0;
            var telegramLines = new List<string>();

            foreach (var cid in targetCompanies)
            {
                var existingKeys = new HashSet<string>(
                    await _context.AppNotifications
                        .Where(n => n.CompanyId == cid && n.DedupKey != null && n.DedupKey.StartsWith(dayTag))
                        .Select(n => n.DedupKey!)
                        .ToListAsync(ct),
                    StringComparer.OrdinalIgnoreCase);

                // 1. Overdue or upcoming CSCA student tuition debt (due within 3 days)
                var dueStudents = await _context.CscaClassStudents
                    .AsNoTracking()
                    .Where(s => s.Class.CompanyId == cid
                        && !s.Class.IsDeleted
                        && !s.Class.IsTrial
                        && s.Class.TuitionFee > 0
                        && s.PaymentStatus != PaymentStatus.Paid
                        && s.DebtDueDate != null
                        && s.DebtDueDate <= debtThresholdUtc)
                    .Select(s => new { s.Class.TuitionFee, s.DiscountAmount, s.PaidAmount })
                    .ToListAsync(ct);

                var overdueList = dueStudents
                    .Select(s => Math.Max(0m, s.TuitionFee - s.DiscountAmount - s.PaidAmount))
                    .Where(debt => debt > 0m)
                    .ToList();

                if (overdueList.Count > 0)
                {
                    var key = $"{dayTag}:debt:summary";
                    if (existingKeys.Add(key))
                    {
                        var totalDebt = overdueList.Sum();
                        var vi = CultureInfo.GetCultureInfo("vi-VN");
                        var msg = $"Có {overdueList.Count} học viên CSCA đến hạn / quá hạn đóng học phí với tổng công nợ {totalDebt.ToString("N0", vi)} đ.";
                        _context.AppNotifications.Add(new AppNotification
                        {
                            CompanyId = cid,
                            Category = "Debt",
                            Severity = "Warning",
                            Title = $"Nhắc công nợ học viên ({overdueList.Count} HV)",
                            Message = msg,
                            TargetType = "Debt",
                            DedupKey = key
                        });
                        totalCreated++;
                        debtCount++;
                        telegramLines.Add($"• [Công nợ] {msg}");
                    }
                }

                // 2. Low inventory stock (<= 5 units on hand)
                var lowStockItems = await _context.InventoryBalances
                    .AsNoTracking()
                    .Where(b => b.CompanyId == cid && !b.ProductVariant.Product.IsDeleted && b.OnHandQuantity <= 5)
                    .Select(b => new { b.ProductVariant.Sku, b.OnHandQuantity })
                    .Take(50)
                    .ToListAsync(ct);

                if (lowStockItems.Count > 0)
                {
                    var key = $"{dayTag}:inventory:lowstock";
                    if (existingKeys.Add(key))
                    {
                        var sampleSkus = string.Join(", ", lowStockItems.Take(3).Select(x => $"{x.Sku} ({x.OnHandQuantity})"));
                        var msg = $"Phát hiện {lowStockItems.Count} SKU tồn kho thấp (≤ 5): {sampleSkus}" + (lowStockItems.Count > 3 ? "…" : ".");
                        _context.AppNotifications.Add(new AppNotification
                        {
                            CompanyId = cid,
                            Category = "Inventory",
                            Severity = "Warning",
                            Title = $"Cảnh báo tồn kho thấp ({lowStockItems.Count} SKU)",
                            Message = msg,
                            TargetType = "Stock",
                            DedupKey = key
                        });
                        totalCreated++;
                        invCount++;
                        telegramLines.Add($"• [Tồn kho] {msg}");
                    }
                }

                // 3. Pending payroll periods waiting for approval > 24h
                var pendingPayrolls = await _context.PayrollPeriods
                    .AsNoTracking()
                    .Where(p => p.CompanyId == cid
                        && (p.Status == PayrollStatus.Reviewing || p.Status == PayrollStatus.Calculated)
                        && (p.UpdatedAt ?? p.CreatedAt) <= payrollStaleCutoff)
                    .ToListAsync(ct);

                if (pendingPayrolls.Count > 0)
                {
                    var key = $"{dayTag}:payroll:pending";
                    if (existingKeys.Add(key))
                    {
                        var names = string.Join(", ", pendingPayrolls.Take(3).Select(p =>
                            string.IsNullOrWhiteSpace(p.Name) ? $"{p.StartDate.Month:00}/{p.StartDate.Year}" : p.Name));
                        var msg = $"Có {pendingPayrolls.Count} kỳ lương đang chờ duyệt quá 24 giờ ({names}).";
                        _context.AppNotifications.Add(new AppNotification
                        {
                            CompanyId = cid,
                            Category = "Payroll",
                            Severity = "Info",
                            Title = $"Kỳ lương chờ duyệt ({pendingPayrolls.Count})",
                            Message = msg,
                            TargetType = "Payroll",
                            DedupKey = key
                        });
                        totalCreated++;
                        payrollCount++;
                        telegramLines.Add($"• [Bảng lương] {msg}");
                    }
                }

                // 4. Unresolved Dead-Letters
                var unresolvedDlq = await _context.IntegrationDeadLetters
                    .AsNoTracking()
                    .CountAsync(d => !d.Resolved, ct);

                if (unresolvedDlq > 0)
                {
                    var key = $"{dayTag}:dlq:unresolved";
                    if (existingKeys.Add(key))
                    {
                        var msg = $"Đang có {unresolvedDlq} bản ghi lỗi đồng bộ (Dead-Letter) cần rà soát & retry.";
                        _context.AppNotifications.Add(new AppNotification
                        {
                            CompanyId = cid,
                            Category = "DeadLetter",
                            Severity = "Critical",
                            Title = $"Lỗi đồng bộ cần xử lý ({unresolvedDlq})",
                            Message = msg,
                            TargetType = "Sync",
                            DedupKey = key
                        });
                        totalCreated++;
                        dlqCount++;
                        telegramLines.Add($"• [Đồng bộ] {msg}");
                    }
                }

                // 5. Employee contracts expiring within 30 days
                var todayDateOnly = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
                var contractThreshold = todayDateOnly.AddDays(30);
                var expiringContracts = await _context.EmployeeContracts
                    .AsNoTracking()
                    .Where(c => c.CompanyId == cid
                        && !c.IsDeleted
                        && c.Status == "Active"
                        && c.EndDate != null
                        && c.EndDate <= contractThreshold)
                    .Select(c => new { EmployeeFullName = c.Employee.FullName, c.EndDate })
                    .ToListAsync(ct);

                if (expiringContracts.Count > 0)
                {
                    var key = $"{dayTag}:hr:contracts-expiring";
                    if (existingKeys.Add(key))
                    {
                        var sampleNames = string.Join(", ", expiringContracts.Take(3).Select(c => $"{c.EmployeeFullName} ({c.EndDate:dd/MM})"));
                        var msg = $"Có {expiringContracts.Count} hợp đồng lao động sắp hết hạn (≤ 30 ngày): {sampleNames}" + (expiringContracts.Count > 3 ? "…" : ".");
                        _context.AppNotifications.Add(new AppNotification
                        {
                            CompanyId = cid,
                            Category = "HR",
                            Severity = "Warning",
                            Title = $"Hợp đồng sắp hết hạn ({expiringContracts.Count} HĐ)",
                            Message = msg,
                            TargetType = "People",
                            DedupKey = key
                        });
                        totalCreated++;
                        telegramLines.Add($"• [Nhân sự] {msg}");
                    }
                }
            }

            if (totalCreated > 0)
            {
                await _context.SaveChangesAsync(ct);
                await TrySendTelegramDigestAsync(telegramLines, ct);
            }

            return Result<AlertsScanResultDto>.Success(new AlertsScanResultDto(
                totalCreated,
                debtCount,
                invCount,
                payrollCount,
                dlqCount,
                DateTime.UtcNow));
        }
        finally
        {
            _context.BypassTenantFilter = previousBypass;
        }
    }

    private async Task TrySendTelegramDigestAsync(List<string> lines, CancellationToken ct)
    {
        if (lines.Count == 0 || _httpClientFactory is null) return;

        var botToken = _configuration["Integrations:Telegram:BotToken"] ?? _configuration["TELEGRAM_BOT_TOKEN"];
        var chatId = _configuration["Integrations:Telegram:ChatId"] ?? _configuration["TELEGRAM_CHAT_ID"];
        if (string.IsNullOrWhiteSpace(botToken) || string.IsNullOrWhiteSpace(chatId))
            return;

        try
        {
            var client = _httpClientFactory.CreateClient();
            var text = $"🔔 MOLY ERP — Nhắc việc vận hành ({DateTime.UtcNow.AddHours(7):dd/MM/yyyy HH:mm})\n\n" + string.Join("\n", lines);
            await client.PostAsJsonAsync(
                $"https://api.telegram.org/bot{botToken.Trim()}/sendMessage",
                new { chat_id = chatId.Trim(), text },
                ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send Telegram operational alert digest.");
        }
    }
}
