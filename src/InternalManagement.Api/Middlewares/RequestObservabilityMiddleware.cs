using System.Diagnostics;
using System.Security.Claims;

namespace InternalManagement.Api.Middlewares;

/// <summary>
/// Gắn CorrelationId, CompanyId, UserId vào Log Scope cho mọi request HTTP,
/// đo thời gian xử lý và cảnh báo structured log với request chậm (>1500ms) hoặc lỗi 5xx.
/// </summary>
public sealed class RequestObservabilityMiddleware
{
    private const string CorrelationHeader = "X-Correlation-ID";
    private readonly RequestDelegate _next;
    private readonly ILogger<RequestObservabilityMiddleware> _logger;

    public RequestObservabilityMiddleware(
        RequestDelegate next,
        ILogger<RequestObservabilityMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = context.Request.Headers[CorrelationHeader].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(correlationId))
            correlationId = context.TraceIdentifier;
        else
            context.TraceIdentifier = correlationId;

        context.Response.OnStarting(() =>
        {
            context.Response.Headers[CorrelationHeader] = correlationId;
            return Task.CompletedTask;
        });

        var sw = Stopwatch.StartNew();
        var companyId = context.User.FindFirst("company_id")?.Value ?? "anonymous";
        var userId = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "anonymous";

        using (_logger.BeginScope(new Dictionary<string, object>
        {
            ["CorrelationId"] = correlationId,
            ["CompanyId"] = companyId,
            ["UserId"] = userId,
            ["RequestMethod"] = context.Request.Method,
            ["RequestPath"] = context.Request.Path.ToString()
        }))
        {
            await _next(context);
            sw.Stop();

            if (context.Response.StatusCode >= 500)
            {
                _logger.LogError(
                    "HTTP {StatusCode} {Method} {Path} failed in {ElapsedMs}ms (CorrelationId={CorrelationId}, CompanyId={CompanyId})",
                    context.Response.StatusCode,
                    context.Request.Method,
                    context.Request.Path,
                    sw.ElapsedMilliseconds,
                    correlationId,
                    companyId);
            }
            else if (sw.ElapsedMilliseconds >= 1500)
            {
                _logger.LogWarning(
                    "Slow HTTP {StatusCode} {Method} {Path} took {ElapsedMs}ms (CorrelationId={CorrelationId}, CompanyId={CompanyId})",
                    context.Response.StatusCode,
                    context.Request.Method,
                    context.Request.Path,
                    sw.ElapsedMilliseconds,
                    correlationId,
                    companyId);
            }
        }
    }
}
