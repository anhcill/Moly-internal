using System.Text.Json;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Domain.Entities.Finance;
using InternalManagement.Domain.Entities.Integration;
using InternalManagement.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace InternalManagement.Infrastructure.Integration;

// Only opaque identifiers cross this queue. The consumer reads the current ledger, never re-posts cash.
public sealed class FinanceReportQueue(IApplicationDbContext db, IDateTimeProvider clock)
{
    public const string Source = "MOLY_FINANCE";
    public static void Stage(IApplicationDbContext context, FinanceTransaction tx)
    {
        var key = Guid.NewGuid().ToString("N");
        context.IntegrationOutboxes.Add(new IntegrationOutbox
        {
            CompanyId = tx.CompanyId, BusinessUnitId = tx.BusinessUnitId, SourceSystem = Source,
            EventId = key, IdempotencyKey = key, EventType = "ledger.changed",
            AggregateId = tx.Id.ToString("N"), AggregateType = nameof(FinanceTransaction),
            PayloadJson = JsonSerializer.Serialize(new { transactionId = tx.Id })
        });
    }

    public async Task<int> ProcessAsync(CancellationToken ct)
    {
        var batch = await db.IntegrationOutboxes.Where(x => x.SourceSystem == Source &&
                x.Status == IntegrationStatus.Pending).OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
            .Take(200).ToListAsync(ct);
        if (batch.Count == 0) return 0;
        var keys = batch.Select(x => x.EventId).ToArray();
        var done = (await db.IntegrationInboxes.AsNoTracking().Where(x => x.SourceSystem == Source
            && keys.Contains(x.EventId)).Select(x => x.EventId).ToArrayAsync(ct)).ToHashSet();
        var ids = batch.Select(x => Guid.ParseExact(x.AggregateId, "N")).Distinct().ToArray();
        var current = await db.FinanceTransactions.AsNoTracking().Where(x => ids.Contains(x.Id))
            .Select(x => new { x.Id, x.CompanyId, x.Amount, x.TransactionDate, x.TransactionType })
            .ToDictionaryAsync(x => x.Id, ct);
        var now = clock.UtcNow;
        foreach (var evt in batch)
        {
            var id = Guid.ParseExact(evt.AggregateId, "N");
            var exists = current.TryGetValue(id, out var row) && row.CompanyId == evt.CompanyId;
            if (!done.Contains(evt.EventId))
                db.IntegrationInboxes.Add(new IntegrationInbox
                {
                    SourceSystem = Source, EventId = evt.EventId, EventType = "ledger.reported",
                    ReceivedAt = evt.CreatedAt, ProcessedAt = now, Status = IntegrationStatus.Success,
                    PayloadJson = JsonSerializer.Serialize(new { evt.CompanyId, transactionId = id, ledger = exists ? row : null })
                });
            evt.Status = IntegrationStatus.Success;
            evt.PublishedAt = now;
            evt.AttemptCount++;
        }
        // Inbox uniqueness protects concurrent dispatchers. Receipt and acknowledgement commit together.
        await db.SaveChangesAsync(ct);
        return batch.Count;
    }

    public async Task TrimAsync(CancellationToken ct)
    {
        var cutoff = clock.UtcNow.AddDays(-90);
        var resolved = await db.IntegrationDeadLetters.Where(x => x.Resolved && x.ResolvedAt < cutoff
            && x.PayloadJson != "{}" && x.EntityType != "" &&
            (x.SourceSystem == "CSCA_MOLI_STUDIO" || x.SourceSystem == "WEBSITE_INTERVIEW" || x.SourceSystem == "WEBSITE_EDTECH"))
            .OrderBy(x => x.ResolvedAt).Take(200).ToListAsync(ct);
        foreach (var item in resolved)
        {
            item.PayloadJson = "{}";
            item.SourceId = "***";
            item.ErrorMessage = "Đã ẩn thông tin sau 90 ngày.";
        }
        var old = await db.IntegrationOutboxes.Where(x => x.SourceSystem == Source &&
                x.Status == IntegrationStatus.Success && x.PublishedAt < cutoff)
            .OrderBy(x => x.PublishedAt).Take(1000).ToListAsync(ct);
        if (old.Count != 0)
        {
            var keys = old.Select(x => x.EventId).ToArray();
            db.IntegrationInboxes.RemoveRange(await db.IntegrationInboxes.Where(x => x.SourceSystem == Source &&
                keys.Contains(x.EventId) && x.Status == IntegrationStatus.Success).ToListAsync(ct));
            db.IntegrationOutboxes.RemoveRange(old);
        }
        await db.SaveChangesAsync(ct);
    }
}

public sealed class FinanceReportWorker(IServiceScopeFactory scopes, ILogger<FinanceReportWorker> log, IConfiguration config)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var nextTrim = DateTime.MinValue;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var queue = scope.ServiceProvider.GetRequiredService<FinanceReportQueue>();
                var count = await queue.ProcessAsync(stoppingToken);
                if (DateTime.UtcNow >= nextTrim && config.GetValue<bool>("Operations:TrimAfter90Days"))
                {
                    await queue.TrimAsync(stoppingToken);
                    nextTrim = DateTime.UtcNow.AddHours(1);
                }
                if (count == 200) continue;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                log.LogWarning("Không thể cập nhật báo cáo tài chính ({Failure}). Sẽ thử lại.", ex.GetType().Name);
            }
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
        }
    }
}
