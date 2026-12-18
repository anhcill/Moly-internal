using System.Security.Claims;
using InternalManagement.Application.Features.Saas.Services;

namespace InternalManagement.Api.Middlewares;

/// <summary>
/// Enforces read-only mode when a tenant's SaaS subscription is Suspended/Cancelled
/// or PastDue beyond the 7-day grace period. Read operations, authentication, and
/// billing renewal routes always remain accessible.
/// </summary>
public sealed class SubscriptionEnforcementMiddleware
{
    private readonly RequestDelegate _next;

    public SubscriptionEnforcementMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, ITenantQuotaService quotaService)
    {
        if (context.User.Identity?.IsAuthenticated == true && IsWriteMethod(context.Request.Method))
        {
            var path = context.Request.Path.Value ?? string.Empty;
            if (!IsExemptRoute(path))
            {
                var companyClaim = context.User.FindFirstValue("company_id");
                if (Guid.TryParse(companyClaim, out var companyId) && companyId != Guid.Empty)
                {
                    var isReadOnly = await quotaService.IsCompanyReadOnlyAsync(companyId, context.RequestAborted);
                    if (isReadOnly)
                    {
                        context.Response.StatusCode = StatusCodes.Status402PaymentRequired;
                        await context.Response.WriteAsJsonAsync(new
                        {
                            success = false,
                            errorCode = "SUBSCRIPTION_READ_ONLY",
                            message = "Gói dịch vụ của doanh nghiệp đang ở chế độ Chỉ Xem (Read-Only) do tạm khóa hoặc quá hạn thanh toán > 7 ngày. Bạn vẫn có thể xem/xuất dữ liệu và gia hạn gói tại mục Cài đặt công ty → Gói dịch vụ."
                        });
                        return;
                    }
                }
            }
        }

        await _next(context);
    }

    private static bool IsWriteMethod(string method) =>
        HttpMethods.IsPost(method) ||
        HttpMethods.IsPut(method) ||
        HttpMethods.IsPatch(method) ||
        HttpMethods.IsDelete(method);

    private static bool IsExemptRoute(string path) =>
        path.StartsWith("/api/v1/auth", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith("/api/v1/billing", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith("/api/v1/admin/tenants", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith("/api/v1/tenants", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith("/api/v1/integrations/sepay", StringComparison.OrdinalIgnoreCase);
}
