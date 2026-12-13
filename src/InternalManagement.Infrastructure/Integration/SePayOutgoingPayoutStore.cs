using System.Collections.Concurrent;

namespace InternalManagement.Infrastructure.Integration;

public sealed record SePayOutgoingTransactionRecord(
    long SePayId,
    string Gateway,
    string AccountNumber,
    string ReferenceCode,
    decimal TransferAmount,
    string Content,
    string? Code,
    DateTime TransactionDateUtc,
    DateTime ReceivedAtUtc);

/// <summary>
/// Thread-safe in-memory buffer for recent outgoing SePay bank transfer webhooks
/// so the payroll payout dialog can automatically detect and prefill the bank transaction
/// reference once money leaves the company account.
/// </summary>
public sealed class SePayOutgoingPayoutStore
{
    private const int MaxEntries = 500;
    private static readonly TimeSpan Retention = TimeSpan.FromHours(24);
    private readonly ConcurrentDictionary<string, SePayOutgoingTransactionRecord> _records = new(StringComparer.OrdinalIgnoreCase);

    public void Record(SePayOutgoingTransactionRecord record)
    {
        var key = record.SePayId > 0
            ? $"id:{record.SePayId}"
            : $"ref:{record.ReferenceCode}:{record.TransferAmount:0}:{record.TransactionDateUtc.Ticks}";
        _records[key] = record;
        PruneExpired();
    }

    public SePayOutgoingTransactionRecord? FindMatch(string trackingCode, decimal? expectedAmount = null)
    {
        if (string.IsNullOrWhiteSpace(trackingCode)) return null;
        PruneExpired();
        var needle = trackingCode.Trim();

        return _records.Values
            .Where(r =>
                (!string.IsNullOrWhiteSpace(r.Content) && r.Content.Contains(needle, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(r.Code) && r.Code.Contains(needle, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(r.ReferenceCode) && r.ReferenceCode.Equals(needle, StringComparison.OrdinalIgnoreCase)))
            .Where(r => !expectedAmount.HasValue || expectedAmount.Value <= 0m || Math.Abs(r.TransferAmount - expectedAmount.Value) <= 1m)
            .OrderByDescending(r => r.ReceivedAtUtc)
            .FirstOrDefault();
    }

    private void PruneExpired()
    {
        var cutoff = DateTime.UtcNow - Retention;
        foreach (var pair in _records)
        {
            if (pair.Value.ReceivedAtUtc < cutoff)
                _records.TryRemove(pair.Key, out _);
        }

        if (_records.Count <= MaxEntries) return;
        foreach (var pair in _records.OrderBy(x => x.Value.ReceivedAtUtc).Take(_records.Count - MaxEntries))
        {
            _records.TryRemove(pair.Key, out _);
        }
    }
}
