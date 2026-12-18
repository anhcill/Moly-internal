using System.Globalization;
using System.Net.Http;
using System.Net.Http.Json;

namespace InternalManagement.Desktop.Services;

public sealed partial class ApiClient
{
    public sealed record SaasPlanItem(
        Guid Id,
        string Code,
        string Name,
        string? Description,
        decimal MonthlyPrice,
        decimal YearlyPrice,
        int MaxUsers,
        int MaxEmployees,
        int MaxClasses,
        int MaxStorageMb,
        IReadOnlyList<string> IncludedModules,
        bool IsCurrent);

    public sealed record TenantUsageItem(
        int UsersUsed,
        int UsersLimit,
        int EmployeesUsed,
        int EmployeesLimit,
        int ClassesUsed,
        int ClassesLimit,
        int StorageUsedMb,
        int StorageLimitMb);

    public sealed record TenantSubscriptionItem(
        Guid Id,
        Guid PlanId,
        string PlanCode,
        string PlanName,
        string BillingCycle,
        string Status,
        DateTime? TrialEndsAt,
        DateTime CurrentPeriodStart,
        DateTime CurrentPeriodEnd,
        bool AutoRenew,
        bool IsReadOnlyMode,
        int DaysRemaining,
        string? Notes)
    {
        public string StatusLabel => Status.ToUpperInvariant() switch
        {
            "ACTIVE" => "Đang hoạt động",
            "TRIALING" => "Đang dùng thử",
            "PASTDUE" => "Quá hạn thanh toán",
            "SUSPENDED" => "Tạm khóa (Chỉ xem)",
            "CANCELLED" => "Đã hủy",
            _ => Status
        };
        public string StatusToneKey => Status.ToUpperInvariant() switch
        {
            "ACTIVE" => "ACTIVE",
            "TRIALING" => "INFO",
            "PASTDUE" => "PENDING",
            _ => "FAILED"
        };
        public string PeriodEndDisplay => CurrentPeriodEnd.AddHours(7).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
    }

    public sealed record SePayBillingConfigItem(
        string SePayTier,
        bool WebhookConfigured,
        string BankCode,
        string AccountNumber,
        string AccountName,
        string ModeDescription,
        string UpgradeHint);

    public sealed record TenantInvoiceItem(
        Guid Id,
        string InvoiceNumber,
        string TargetPlanCode,
        string TargetPlanName,
        string BillingCycle,
        decimal Amount,
        string Status,
        string PaymentReference,
        string PaymentChannel,
        string? CustomerTransferNote,
        DateTime? SubmittedProofAt,
        DateTime? PaidAt,
        long? SePayTransactionId,
        string? SePayReferenceCode,
        DateTime CreatedAt,
        string VietQrUrl)
    {
        public string CycleLabel => string.Equals(BillingCycle, "Yearly", StringComparison.OrdinalIgnoreCase) ? "Theo năm" : "Theo tháng";
        public string AmountDisplay => Amount <= 0m ? "Miễn phí" : $"{Amount.ToString("N0", CultureInfo.GetCultureInfo("vi-VN"))} đ";
        public string ChannelLabel => PaymentChannel switch
        {
            "SePayWebhook" => "SePay Auto",
            "ManualBankTransfer" => "CK thủ công",
            "AdminManualConfirm" => "Admin xác nhận",
            "SePayHybrid" => "SePay VietQR",
            "FreeTier" => "Miễn phí",
            _ => PaymentChannel
        };
        public string StatusLabel => Status switch
        {
            "Paid" => "Đã thanh toán",
            "PendingVerification" => "Chờ duyệt CK",
            "Pending" => "Chờ thanh toán",
            "Void" => "Đã hủy",
            _ => Status
        };
        public string StatusToneKey => Status switch
        {
            "Paid" => "ACTIVE",
            "PendingVerification" => "INFO",
            "Pending" => "PENDING",
            _ => "FAILED"
        };
        public bool CanOpenQr => !string.Equals(Status, "Paid", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(Status, "Void", StringComparison.OrdinalIgnoreCase)
            && Amount > 0m;
    }

    public sealed record BillingOverviewItem(
        TenantSubscriptionItem Subscription,
        TenantUsageItem Usage,
        SePayBillingConfigItem SePayConfig,
        IReadOnlyList<SaasPlanItem> AvailablePlans,
        IReadOnlyList<TenantInvoiceItem> Invoices);

    public sealed record AdminTenantOverviewItem(
        Guid CompanyId,
        string CompanyCode,
        string CompanyName,
        string PlanCode,
        string PlanName,
        string SubscriptionStatus,
        string BillingCycle,
        DateTime CurrentPeriodEnd,
        int UsersUsed,
        int EmployeesUsed,
        int ClassesUsed,
        int PendingInvoicesCount,
        decimal TotalPaidRevenue,
        bool IsReadOnlyMode)
    {
        public string UsageSummary => $"{UsersUsed} TK · {EmployeesUsed} NV · {ClassesUsed} lớp";
        public string PeriodEndDisplay => CurrentPeriodEnd.AddHours(7).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        public string RevenueDisplay => $"{TotalPaidRevenue.ToString("N0", CultureInfo.GetCultureInfo("vi-VN"))} đ";
        public string StatusLabel => SubscriptionStatus switch
        {
            "Active" => "Hoạt động",
            "Trialing" => "Dùng thử",
            "PastDue" => "Quá hạn",
            "Suspended" => "Tạm khóa",
            _ => SubscriptionStatus
        };
        public string StatusToneKey => SubscriptionStatus switch
        {
            "Active" => "ACTIVE",
            "Trialing" => "INFO",
            "PastDue" => "PENDING",
            _ => "FAILED"
        };
    }

    public sealed record AdminPendingInvoiceItem(
        Guid InvoiceId,
        Guid CompanyId,
        string CompanyCode,
        string CompanyName,
        string InvoiceNumber,
        string TargetPlanCode,
        string BillingCycle,
        decimal Amount,
        string Status,
        string PaymentReference,
        string? CustomerTransferNote,
        DateTime? SubmittedProofAt,
        DateTime CreatedAt)
    {
        public string AmountDisplay => $"{Amount.ToString("N0", CultureInfo.GetCultureInfo("vi-VN"))} đ";
        public string StatusLabel => Status == "PendingVerification" ? "KH đã báo CK" : "Chờ thanh toán";
        public string StatusToneKey => Status == "PendingVerification" ? "INFO" : "PENDING";
    }

    public sealed record AdminControlPlaneSummaryItem(
        int TotalTenants,
        int ActiveTenants,
        int TrialingTenants,
        int SuspendedOrPastDueTenants,
        decimal TotalRevenueVnd,
        int PendingVerificationCount,
        IReadOnlyList<AdminTenantOverviewItem> Tenants,
        IReadOnlyList<AdminPendingInvoiceItem> PendingInvoices);

    public async Task<BillingOverviewItem?> GetBillingOverviewAsync(CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync("api/v1/billing/overview", ct), ct);
        if (!await CheckManagementResponseAsync(response, "Tải thông tin gói dịch vụ & hóa đơn", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<BillingOverviewItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<TenantInvoiceItem?> CreateBillingInvoiceAsync(string planCode, string billingCycle, CancellationToken ct = default)
    {
        var req = new { PlanCode = planCode, BillingCycle = billingCycle };
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync("api/v1/billing/invoices", req, _jsonOptions, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Tạo hóa đơn nâng cấp/gia hạn", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<TenantInvoiceItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<TenantInvoiceItem?> SubmitBillingTransferProofAsync(Guid invoiceId, string? transferNote, CancellationToken ct = default)
    {
        var req = new { TransferNote = transferNote };
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync($"api/v1/billing/invoices/{invoiceId:D}/submit-transfer-proof", req, _jsonOptions, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Gửi xác nhận chuyển khoản", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<TenantInvoiceItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<AdminControlPlaneSummaryItem?> GetAdminTenantsOverviewAsync(CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync("api/v1/admin/tenants", ct), ct);
        if (!response.IsSuccessStatusCode) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<AdminControlPlaneSummaryItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<TenantSubscriptionItem?> AdminChangeTenantPlanAsync(Guid companyId, string planCode, string billingCycle, int? durationDays = null, string? notes = null, CancellationToken ct = default)
    {
        var req = new { PlanCode = planCode, BillingCycle = billingCycle, Status = "Active", DurationDays = durationDays, Notes = notes };
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync($"api/v1/admin/tenants/{companyId:D}/change-plan", req, _jsonOptions, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Đổi gói cho doanh nghiệp", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<TenantSubscriptionItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<TenantSubscriptionItem?> AdminExtendSubscriptionAsync(Guid companyId, int additionalDays, string? notes = null, CancellationToken ct = default)
    {
        var req = new { AdditionalDays = additionalDays, Notes = notes };
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync($"api/v1/admin/tenants/{companyId:D}/extend-subscription", req, _jsonOptions, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Gia hạn gói dịch vụ", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<TenantSubscriptionItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<TenantSubscriptionItem?> AdminSuspendTenantAsync(Guid companyId, bool suspend, string? reason = null, CancellationToken ct = default)
    {
        var req = new { Suspend = suspend, Reason = reason };
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync($"api/v1/admin/tenants/{companyId:D}/suspend", req, _jsonOptions, ct), ct);
        if (!await CheckManagementResponseAsync(response, suspend ? "Tạm khóa doanh nghiệp" : "Kích hoạt lại doanh nghiệp", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<TenantSubscriptionItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<TenantInvoiceItem?> AdminMarkInvoicePaidAsync(Guid invoiceId, string? note = null, string? referenceCode = null, CancellationToken ct = default)
    {
        var req = new { Note = note, ReferenceCode = referenceCode };
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync($"api/v1/admin/tenants/invoices/{invoiceId:D}/mark-paid", req, _jsonOptions, ct), ct);
        if (!await CheckManagementResponseAsync(response, "Xác nhận thanh toán hóa đơn", ct)) return null;
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<TenantInvoiceItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }
}
