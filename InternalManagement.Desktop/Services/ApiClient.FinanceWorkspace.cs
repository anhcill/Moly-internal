using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace InternalManagement.Desktop.Services;

public sealed partial class ApiClient
{
    public async Task<FinanceWorkspaceReportItem?> GetFinanceWorkspaceAsync(
        DateTime fromMonth, int horizonMonths = 6, decimal collectionPercent = 85m,
        decimal costFactor = 1m, decimal openingCash = 0m, CancellationToken ct = default)
    {
        var query = FormattableString.Invariant($"from={fromMonth:yyyy-MM-dd}&horizonMonths={horizonMonths}&collectionPercent={collectionPercent}&costFactor={costFactor}&openingCash={openingCash}");
        using var response = await SendFinanceWorkspaceAsync(HttpMethod.Get, $"api/v1/finance/workspace?{query}", null, ct);
        await EnsureFinanceWorkspaceSuccessAsync(response, ct);
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<FinanceWorkspaceReportItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    private async Task<bool> FinanceWorkspacePostAsync(string path, object body, CancellationToken ct)
    {
        using var response = await SendFinanceWorkspaceAsync(HttpMethod.Post, path, body, ct);
        await EnsureFinanceWorkspaceSuccessAsync(response, ct);
        return true;
    }

    private Task<System.Net.Http.HttpResponseMessage> SendFinanceWorkspaceAsync(
        HttpMethod method, string path, object? body, CancellationToken ct)
    {
        return SendWithRefreshAsync(async () =>
        {
            using var request = new HttpRequestMessage(method, path);
            if (body is not null)
            {
                request.Content = JsonContent.Create(body, options: _jsonOptions);
            }

            var cscaBusinessUnitId = CurrentSession?.User.AccessibleBusinessUnits?
                .FirstOrDefault(unit => string.Equals(unit.Code, "CSCA", StringComparison.OrdinalIgnoreCase))?.Id;
            if (cscaBusinessUnitId.HasValue)
            {
                request.Headers.Add("X-Business-Unit-ID", cscaBusinessUnitId.Value.ToString("D"));
            }

            return await _httpClient.SendAsync(request, ct);
        }, ct);
    }

    private async Task EnsureFinanceWorkspaceSuccessAsync(System.Net.Http.HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        var detail = await TryExtractErrorMessageAsync(response, ct);
        throw new InvalidOperationException(detail ?? $"Không thể thực hiện thao tác tài chính (HTTP {(int)response.StatusCode}).");
    }

    public Task<bool> ReceiveStudentDebtAsync(Guid receivableId, decimal amount, DateTime occurredAt, string? notes, string idempotencyKey, CancellationToken ct = default)
        => FinanceWorkspacePostAsync($"api/v1/finance/workspace/receivables/{receivableId:D}/receipts", new { Amount = amount, ReceivedAt = occurredAt, Description = notes, IdempotencyKey = idempotencyKey }, ct);

    public Task<bool> RefundStudentDebtAsync(Guid receivableId, decimal amount, DateTime occurredAt, string? notes, string idempotencyKey, CancellationToken ct = default)
        => FinanceWorkspacePostAsync($"api/v1/finance/workspace/receivables/{receivableId:D}/refunds", new { Amount = amount, RefundedAt = occurredAt, Description = notes, IdempotencyKey = idempotencyKey }, ct);

    public async Task<bool> UpdateStudentReceivableAsync(Guid receivableId, DateTime? dueDate, bool cancelled = false, CancellationToken ct = default)
    {
        using var response = await SendFinanceWorkspaceAsync(
            HttpMethod.Put,
            $"api/v1/finance/workspace/receivables/{receivableId:D}",
            new { DueDate = dueDate, Cancelled = cancelled },
            ct);
        await EnsureFinanceWorkspaceSuccessAsync(response, ct);
        return true;
    }

    public Task<bool> IssueTeacherAdvanceAsync(Guid employeeId, decimal amount, DateTime occurredAt, string? notes, string idempotencyKey, CancellationToken ct = default)
        => FinanceWorkspacePostAsync("api/v1/finance/workspace/teacher-advances", new { EmployeeId = employeeId, Amount = amount, IssuedAt = occurredAt, Description = notes, IdempotencyKey = idempotencyKey }, ct);

    public Task<bool> ReturnTeacherAdvanceAsync(Guid advanceId, decimal amount, DateTime occurredAt, string? notes, string idempotencyKey, CancellationToken ct = default)
        => FinanceWorkspacePostAsync($"api/v1/finance/workspace/teacher-advances/{advanceId:D}/returns", new { Amount = amount, ReturnedAt = occurredAt, Description = notes, IdempotencyKey = idempotencyKey }, ct);

    public async Task<FinanceTeacherCostItem?> PayTeacherAsync(
        Guid employeeId,
        decimal amount,
        DateTime occurredAt,
        string? notes,
        string idempotencyKey,
        decimal applyAdvanceAmount = 0,
        string? paymentMethod = null,
        string? transferReference = null,
        string? periodLabel = null,
        decimal? bonusAmount = null,
        decimal? deductionAmount = null,
        IReadOnlyList<long>? targetClassLmsIds = null,
        CancellationToken ct = default)
    {
        var body = new
        {
            EmployeeId = employeeId,
            Amount = amount,
            PaidAt = occurredAt,
            Description = notes,
            IdempotencyKey = idempotencyKey,
            ApplyAdvanceAmount = applyAdvanceAmount,
            PaymentMethod = paymentMethod,
            TransferReference = transferReference,
            PeriodLabel = periodLabel,
            BonusAmount = bonusAmount,
            DeductionAmount = deductionAmount,
            TargetClassLmsIds = targetClassLmsIds is { Count: > 0 } ? targetClassLmsIds : null
        };
        using var response = await SendFinanceWorkspaceAsync(HttpMethod.Post, "api/v1/finance/workspace/teacher-payments", body, ct);
        await EnsureFinanceWorkspaceSuccessAsync(response, ct);
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<FinanceTeacherCostItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<FinanceTeacherPaymentProofItem?> UploadTeacherPaymentProofAsync(
        Guid paymentId,
        string filePath,
        CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(async () =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"api/v1/finance/workspace/teacher-payments/{paymentId:D}/proof");
            var cscaBusinessUnitId = CurrentSession?.User.AccessibleBusinessUnits?
                .FirstOrDefault(unit => string.Equals(unit.Code, "CSCA", StringComparison.OrdinalIgnoreCase))?.Id;
            if (cscaBusinessUnitId.HasValue)
                request.Headers.Add("X-Business-Unit-ID", cscaBusinessUnitId.Value.ToString("D"));

            using var form = new MultipartFormDataContent();
            await using var fileStream = File.OpenRead(filePath);
            using var streamContent = new StreamContent(fileStream);
            streamContent.Headers.ContentType = new MediaTypeHeaderValue(GetContentType(filePath));
            form.Add(streamContent, "file", Path.GetFileName(filePath));
            request.Content = form;
            return await _httpClient.SendAsync(request, ct);
        }, ct);

        await EnsureFinanceWorkspaceSuccessAsync(response, ct);
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<FinanceTeacherPaymentProofItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<FinanceTeacherPayoutHistoryItem?> RetryTeacherPaymentLmsSyncAsync(
        Guid paymentId,
        CancellationToken ct = default)
    {
        using var response = await SendFinanceWorkspaceAsync(
            HttpMethod.Post,
            $"api/v1/finance/workspace/teacher-payments/{paymentId:D}/retry-lms-sync",
            new { },
            ct);
        await EnsureFinanceWorkspaceSuccessAsync(response, ct);
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<FinanceTeacherPayoutHistoryItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<TeacherPayrollFullEditResultItem?> CreateTeacherPayrollAsync(
        CreateTeacherPayrollPayload payload,
        CancellationToken ct = default)
    {
        using var response = await SendFinanceWorkspaceAsync(
            HttpMethod.Post,
            "api/v1/finance/workspace/teacher-payroll",
            payload,
            ct);
        await EnsureFinanceWorkspaceSuccessAsync(response, ct);
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<TeacherPayrollFullEditResultItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<TeacherPayrollFullEditResultItem?> UpdateTeacherPayrollFullAsync(
        Guid employeeId,
        UpdateTeacherPayrollFullPayload payload,
        CancellationToken ct = default)
    {
        using var response = await SendFinanceWorkspaceAsync(
            HttpMethod.Put,
            $"api/v1/finance/workspace/teacher-payroll/{employeeId:D}",
            payload,
            ct);
        await EnsureFinanceWorkspaceSuccessAsync(response, ct);
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<TeacherPayrollFullEditResultItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<DeleteTeacherPayrollResultItem?> DeleteTeacherPayrollAsync(
        Guid employeeId,
        bool manualOnly = false,
        CancellationToken ct = default)
    {
        var query = manualOnly ? "?manualOnly=true" : string.Empty;
        using var response = await SendFinanceWorkspaceAsync(
            HttpMethod.Delete,
            $"api/v1/finance/workspace/teacher-payroll/{employeeId:D}{query}",
            null,
            ct);
        await EnsureFinanceWorkspaceSuccessAsync(response, ct);
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<DeleteTeacherPayrollResultItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public Task<bool> CreateFinancePlanAsync(DateTime plannedDate, string type, string title, decimal amount, string recurrence, string? notes, string idempotencyKey, int recurrenceCount = 1, CancellationToken ct = default)
        => FinanceWorkspacePostAsync("api/v1/finance/workspace/planned-movements", new { PlannedDate = plannedDate, TransactionType = type, Title = title, Amount = amount, Recurrence = recurrence, Notes = notes, IdempotencyKey = idempotencyKey, RecurrenceCount = recurrenceCount }, ct);

    public Task<bool> SettleFinancePlanAsync(Guid planId, CancellationToken ct = default)
        => FinanceWorkspacePostAsync($"api/v1/finance/workspace/planned-movements/{planId:D}/settle", new { }, ct);

    public Task<bool> CancelFinancePlanAsync(Guid planId, CancellationToken ct = default)
        => FinanceWorkspacePostAsync($"api/v1/finance/workspace/planned-movements/{planId:D}/cancel", new { }, ct);

    public sealed record SePayOutgoingTransactionItem(
        long SePayId,
        string Gateway,
        string AccountNumber,
        string ReferenceCode,
        decimal TransferAmount,
        string Content,
        string? Code,
        DateTime TransactionDateUtc,
        DateTime ReceivedAtUtc);

    public sealed record SePayOutgoingMatchItem(
        bool WebhookConfigured,
        bool Matched,
        SePayOutgoingTransactionItem? Transaction);

    public async Task<SePayOutgoingMatchItem?> CheckSePayOutgoingMatchAsync(
        string trackingCode,
        decimal? expectedAmount = null,
        bool refreshFromApi = false,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(trackingCode)) return null;
        var query = $"trackingCode={Uri.EscapeDataString(trackingCode.Trim())}";
        if (expectedAmount.HasValue && expectedAmount.Value > 0m)
            query += FormattableString.Invariant($"&expectedAmount={Math.Round(expectedAmount.Value, 0)}");
        if (refreshFromApi)
            query += "&refreshFromApi=true";

        using var response = await SendFinanceWorkspaceAsync(HttpMethod.Get, $"api/v1/finance/workspace/sepay-outgoing-match?{query}", null, ct);
        if (!response.IsSuccessStatusCode) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<SePayOutgoingMatchItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public Task<bool> CreateFinanceLedgerTransactionAsync(
        string transactionType,
        decimal amount,
        DateTime transactionDateUtc,
        string description,
        string? referenceType = "Manual",
        CancellationToken ct = default)
        => FinanceWorkspacePostAsync("api/v1/finance/transactions", new
        {
            TransactionType = transactionType,
            Amount = amount,
            TransactionDate = transactionDateUtc,
            CategoryId = (Guid?)null,
            BusinessUnitId = (Guid?)null,
            ReferenceType = referenceType,
            ReferenceId = (Guid?)null,
            Description = description
        }, ct);
}
