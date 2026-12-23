using System.Net.Http;
using System.Net.Http.Json;

namespace InternalManagement.Desktop.Services;

public sealed partial class ApiClient
{
    public sealed record TeacherSettlementLink(Guid PaymentId, Guid SnapshotId, decimal Amount);
    public sealed record TuitionReview(Guid CompanyId, Guid? UserId, DateTime AsOfUtc,
        IReadOnlyList<TuitionEnrollment> Enrollments, IReadOnlyList<TuitionClass> Classes);
    public sealed record TuitionClass(Guid Id, string Code, string Name, DateTime? EndDate,
        int RemainingLessons, bool HasSchedule);
    public sealed record TuitionEnrollment(Guid ProfileId, bool Linked, bool NeedsReview, string? StudentCode,
        decimal ListedFee, decimal Discount, FinanceReceivableItem Balance, IReadOnlyList<TuitionEntry> Entries);
    public sealed record TuitionEntry(Guid? TransactionId, DateTime? AtUtc, string Description, decimal Amount)
    {
        public string When => AtUtc?.AddHours(7).ToString("dd/MM/yyyy HH:mm") ?? "Đầu kỳ";
        public string Value => Amount.ToString("+#,##0;-#,##0;0", ViCulture) + " đ";
    }

    public async Task<TuitionReview?> GetTuitionReviewAsync(CancellationToken ct = default)
    {
        using var response = await SendFinanceWorkspaceAsync(
            HttpMethod.Get, "api/v1/finance/workspace/tuition-review", null, ct);
        await EnsureFinanceWorkspaceSuccessAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<ApiEnvelope<TuitionReview>>(_jsonOptions, ct))?.Data;
    }
}
