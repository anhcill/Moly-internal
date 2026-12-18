using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using InternalManagement.Domain.Enums;
using InternalManagement.Infrastructure.Persistence;

namespace InternalManagement.Api.Health;

/// <summary>
/// Kiểm tra độ trễ hàng đợi IntegrationOutbox. Nếu có tin nhắn Pending/Failed
/// bị kẹt lâu hơn 15 phút, trả trạng thái Degraded để Uptime Monitor cảnh báo ngay.
/// </summary>
public sealed class OutboxLagHealthCheck : IHealthCheck
{
    private readonly IServiceScopeFactory _scopeFactory;

    public OutboxLagHealthCheck(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.BypassTenantFilter = true;

            var cutoff = DateTime.UtcNow.AddMinutes(-15);
            var stuckCount = await db.IntegrationOutboxes
                .AsNoTracking()
                .CountAsync(o =>
                    (o.Status == IntegrationStatus.Pending || o.Status == IntegrationStatus.Failed)
                    && o.CreatedAt <= cutoff,
                    cancellationToken);

            var unresolvedDlqCount = await db.IntegrationDeadLetters
                .AsNoTracking()
                .CountAsync(d => !d.Resolved, cancellationToken);

            var data = new Dictionary<string, object>
            {
                ["stuckOutboxCount"] = stuckCount,
                ["unresolvedDeadLetterCount"] = unresolvedDlqCount,
                ["thresholdMinutes"] = 15
            };

            if (stuckCount > 0)
            {
                return HealthCheckResult.Degraded(
                    $"Phát hiện {stuckCount} bản ghi IntegrationOutbox kẹt quá 15 phút (DLQ: {unresolvedDlqCount}).",
                    data: data);
            }

            return HealthCheckResult.Healthy(
                $"IntegrationOutbox thông suốt (DLQ chưa xử lý: {unresolvedDlqCount}).",
                data: data);
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("Không thể kiểm tra độ trễ IntegrationOutbox.", ex);
        }
    }
}
