namespace InternalManagement.Application.Features.Integration.DTOs;

public sealed record BulkImportRowErrorDto(
    int RowNumber,
    string Column,
    string ErrorMessage,
    string? RawValue);

public sealed record BulkImportPreviewResultDto(
    string ImportType,
    bool DryRun,
    int TotalRows,
    int ValidRows,
    int ErrorRows,
    int ImportedCount,
    int SkippedDuplicateCount,
    IReadOnlyList<BulkImportRowErrorDto> Errors,
    IReadOnlyList<Dictionary<string, string>> SampleValidRows);

public sealed record BankReconciliationItemDto(
    Guid BankTransactionId,
    long SePayId,
    DateTime TransactionDateUtc,
    string TransferType,
    decimal TransferAmount,
    string Gateway,
    string AccountNumber,
    string ReferenceCode,
    string Content,
    string MatchStatus,          // Matched, SuggestedMatch, Unmatched
    string? MatchedEntityType,   // CscaClassStudent, TeacherPayment, FinanceTransaction
    Guid? MatchedEntityId,
    string? SuggestedLabel,
    int ConfidenceScore);

public sealed record BankReconciliationOverviewDto(
    int TotalCount,
    int MatchedCount,
    int SuggestedCount,
    int UnmatchedCount,
    decimal TotalIncomingAmount,
    decimal TotalOutgoingAmount,
    IReadOnlyList<BankReconciliationItemDto> Items);

public sealed record ApplyBankMatchRequest(
    string TargetEntityType,     // CscaClassStudent, TeacherPayment, FinanceTransaction
    Guid? TargetEntityId = null,
    string? Notes = null);

public sealed record BankReconciliationApplyResultDto(
    Guid BankTransactionId,
    string TargetEntityType,
    Guid TargetEntityId,
    string Message);

public sealed record SePayBankAccountSummaryDto(
    string Id,
    string BankBrandName,
    string AccountNumber,
    string AccountHolderName,
    decimal Accumulated,
    bool Active);

public sealed record SePayIntegrationStatusDto(
    bool WebhookConfigured,
    bool UserApiConfigured,
    string WebhookEndpointPath,
    int ConnectedBankCount,
    IReadOnlyList<SePayBankAccountSummaryDto> ConnectedBanks,
    int StoredTransactionCount,
    DateTime? LastTransactionReceivedAtUtc,
    string SummaryMessage);

public sealed record SePaySyncResultDto(
    int FetchedCount,
    int InsertedCount,
    int SkippedCount,
    int ConnectedBankCount,
    string Message);
