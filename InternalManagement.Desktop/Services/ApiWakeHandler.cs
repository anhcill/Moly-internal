using System.Net;
using System.Net.Http;

namespace InternalManagement.Desktop.Services;

/// <summary>Only probe requests can be retried. A user operation is sent at most once here.</summary>
internal sealed class ApiWakeHandler(HttpMessageHandler inner, TimeProvider clock) : DelegatingHandler(inner)
{
    // Cold start on Railway (.NET boot + MigrateAsync) typically takes 5-15s.
    // Fast 502/connection-refused responses retry up to 8 attempts (~18.5s total backoff),
    // capped by a 22s wake budget so the real API call still fits within the 30s HttpClient timeout.
    private static readonly int[] RetryBackoffMs = [500, 1000, 1500, 2500, 3500, 4500, 5000];
    private static readonly TimeSpan MaxWakeDuration = TimeSpan.FromSeconds(22);

    private readonly SemaphoreSlim _probe = new(1,1);
    private long _lastSuccess = long.MinValue;
    private bool NeedsWake
    {
        get
        {
            var last = Interlocked.Read(ref _lastSuccess);
            return last == long.MinValue || clock.GetElapsedTime(last) >= TimeSpan.FromMinutes(4);
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var uri = request.RequestUri!;
        if (!uri.AbsolutePath.TrimEnd('/').EndsWith("/health",StringComparison.OrdinalIgnoreCase) && NeedsWake)
        {
            await _probe.WaitAsync(ct);
            try
            {
                if (NeedsWake)
                {
                    var wakeStart = clock.GetTimestamp();
                    for (var attempt = 0; ; attempt++)
                    {
                        var canRetry = attempt < RetryBackoffMs.Length && clock.GetElapsedTime(wakeStart) < MaxWakeDuration;
                        try
                        {
                            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                            timeout.CancelAfter(TimeSpan.FromSeconds(4));
                            using var probe = new HttpRequestMessage(HttpMethod.Get, new Uri(uri,"/health/ready"));
                            using var response = await base.SendAsync(probe,timeout.Token);
                            if (response.Headers.Contains("X-Maintenance-Mode"))
                                throw new HttpRequestException("Máy chủ đang bảo trì.",null,HttpStatusCode.ServiceUnavailable);
                            if (response.IsSuccessStatusCode)
                            {
                                Interlocked.Exchange(ref _lastSuccess,clock.GetTimestamp());
                                break;
                            }
                            if ((int)response.StatusCode is not (502 or 503 or 504) || !canRetry)
                                response.EnsureSuccessStatusCode();
                        }
                        catch (HttpRequestException ex) when (ex.StatusCode==null && canRetry) { }
                        catch (OperationCanceledException) when (!ct.IsCancellationRequested && canRetry) { }
                        var remaining = MaxWakeDuration - clock.GetElapsedTime(wakeStart);
                        if (remaining <= TimeSpan.Zero)
                            throw new HttpRequestException("Máy chủ đang khởi động hoặc tạm thời chưa sẵn sàng.",null,HttpStatusCode.ServiceUnavailable);
                        var delay = TimeSpan.FromMilliseconds(RetryBackoffMs[attempt]);
                        await Task.Delay(delay < remaining ? delay : remaining,clock,ct);
                    }
                }
            }
            finally { _probe.Release(); }
        }
        var result = await base.SendAsync(request,ct);
        if (result.IsSuccessStatusCode && !result.Headers.Contains("X-Maintenance-Mode"))
            Interlocked.Exchange(ref _lastSuccess,clock.GetTimestamp());
        else if ((int)result.StatusCode is 502 or 503 or 504 || result.Headers.Contains("X-Maintenance-Mode"))
            Interlocked.Exchange(ref _lastSuccess,long.MinValue);
        return result;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _probe.Dispose();
        base.Dispose(disposing);
    }
}
