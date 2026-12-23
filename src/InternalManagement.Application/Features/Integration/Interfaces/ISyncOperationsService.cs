namespace InternalManagement.Application.Features.Integration.Interfaces;

public sealed record SyncDiscrepancy(string Source, Guid Id, string Reason, decimal Expected, decimal Recorded);
public sealed record SyncOperationsReport(DateTime GeneratedAt, DateTime? LastSync, int Unresolved, int Pending,
    int BankMatched, int BankTotal, int Unclassified, int Reviewed, int Exceptions,
    int ReportsProcessed, int? LagSeconds, IReadOnlyList<SyncDiscrepancy> Rows);

public interface ISyncOperationsService
{
    Task<SyncOperationsReport> GetAsync(CancellationToken ct);
}
