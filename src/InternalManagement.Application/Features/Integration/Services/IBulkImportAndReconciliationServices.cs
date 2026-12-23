using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Integration.DTOs;

namespace InternalManagement.Application.Features.Integration.Services;

public interface IBulkImportService
{
    Task<Result<(byte[] Content, string FileName)>> GenerateTemplateXlsxAsync(string importType, CancellationToken ct = default);

    Task<Result<BulkImportPreviewResultDto>> ImportAsync(
        string importType,
        Stream fileStream,
        string fileName,
        bool dryRun = true,
        CancellationToken ct = default);
}

public interface IBankReconciliationService
{
    Task<Result<BankReconciliationOverviewDto>> GetReconciliationOverviewAsync(int limit = 100, CancellationToken ct = default);

    Task<Result<BankReconciliationApplyResultDto>> ApplyMatchAsync(
        Guid bankTransactionId,
        ApplyBankMatchRequest request,
        CancellationToken ct = default);

    Task<Result<SePayIntegrationStatusDto>> GetSePayStatusAsync(CancellationToken ct = default);

    Task<Result<SePaySyncResultDto>> SyncFromSePayApiAsync(int limit = 100, CancellationToken ct = default);
}
