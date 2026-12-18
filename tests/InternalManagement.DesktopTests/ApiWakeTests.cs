using System.Net;
using System.Net.Http;
using InternalManagement.Desktop.Services;

namespace InternalManagement.DesktopTests;

public sealed class ApiWakeTests
{
    private sealed class Clock : TimeProvider
    {
        public override long TimestampFrequency => 1000;
        public long Now { get; set; }
        public override long GetTimestamp() => Now;
    }

    private sealed class Handler : HttpMessageHandler
    {
        public int Probes, Posts;
        public bool Maintenance, FirstProbeFails;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Method==HttpMethod.Get)
            {
                Assert.Equal("/health/ready",request.RequestUri!.AbsolutePath);
                var n=Interlocked.Increment(ref Probes);
                await Task.Yield();
                var response = new HttpResponseMessage(FirstProbeFails && n==1 ? HttpStatusCode.BadGateway : HttpStatusCode.OK);
                if (Maintenance) response.Headers.Add("X-Maintenance-Mode","1");
                return response;
            }
            Interlocked.Increment(ref Posts);
            return new HttpResponseMessage(HttpStatusCode.BadGateway);
        }
    }

    [Fact]
    public async Task RetriesOnlyProbeNotMutation()
    {
        var fake=new Handler {FirstProbeFails=true};
        using var http=new HttpClient(new ApiWakeHandler(fake,TimeProvider.System));
        using var response=await http.PostAsync("http://localhost/api/v1/pay",null);
        Assert.Equal(HttpStatusCode.BadGateway,response.StatusCode);
        Assert.Equal(2,fake.Probes);
        Assert.Equal(1,fake.Posts);
    }

    [Fact]
    public async Task MaintenanceDoesNotSubmitLogin()
    {
        var fake=new Handler {Maintenance=true};
        using var http=new HttpClient(new ApiWakeHandler(fake,TimeProvider.System));
        await Assert.ThrowsAsync<HttpRequestException>(()=>http.PostAsync("http://localhost/api/v1/auth/login",null));
        Assert.Equal(1,fake.Probes);
        Assert.Equal(0,fake.Posts);
    }

    [Fact]
    public async Task ConcurrentReadsShareOneProbeAndProbeAgainAfterIdle()
    {
        var clock=new Clock();
        int probes=0;
        using var http=new HttpClient(new ApiWakeHandler(new ReadHandler(()=>Interlocked.Increment(ref probes)),clock));
        await Task.WhenAll(Enumerable.Range(0,5).Select(_=>http.GetStringAsync("http://localhost/api/items")));
        Assert.Equal(1,probes);
        clock.Now=240_001;
        await http.GetStringAsync("http://localhost/api/items");
        Assert.Equal(2,probes);
    }

    private sealed class FakeTimeProvider : TimeProvider
    {
        public override long TimestampFrequency => 1000;
        public long Now { get; set; }
        public override long GetTimestamp() => Now;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Now += (long)Math.Max(0, dueTime.TotalMilliseconds);
            ThreadPool.QueueUserWorkItem(_ => callback(state));
            return new NoopTimer();
        }
        private sealed class NoopTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => false;
            public void Dispose() { }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task ColdStartFast502RetriesBeyondFourAttemptsThenSucceeds()
    {
        var clock = new FakeTimeProvider();
        int probes = 0, posts = 0;
        using var http = new HttpClient(new ApiWakeHandler(new ColdStartHandler(
            failCount: 5,
            onProbe: () => Interlocked.Increment(ref probes),
            onPost: () => Interlocked.Increment(ref posts)), clock));
        using var response = await http.PostAsync("http://localhost/api/v1/pay", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(6, probes);
        Assert.Equal(1, posts);
    }

    [Fact]
    public async Task Persistent502StopsAtBoundedRetryBudgetWithoutSendingMutation()
    {
        var clock = new FakeTimeProvider();
        int probes = 0, posts = 0;
        using var http = new HttpClient(new ApiWakeHandler(new ColdStartHandler(
            failCount: 99,
            onProbe: () => Interlocked.Increment(ref probes),
            onPost: () => Interlocked.Increment(ref posts)), clock));
        await Assert.ThrowsAsync<HttpRequestException>(() => http.PostAsync("http://localhost/api/v1/pay", null));
        Assert.Equal(8, probes);
        Assert.Equal(0, posts);
    }

    private sealed class ColdStartHandler(int failCount, Action onProbe, Action onPost) : HttpMessageHandler
    {
        private int _probeCount;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Yield();
            if (request.RequestUri!.AbsolutePath == "/health/ready")
            {
                onProbe();
                var n = Interlocked.Increment(ref _probeCount);
                return new HttpResponseMessage(n <= failCount ? HttpStatusCode.BadGateway : HttpStatusCode.OK);
            }
            onPost();
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class ReadHandler(Action onProbe) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            if(request.RequestUri!.AbsolutePath=="/health/ready") onProbe();
            await Task.Yield();
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("ok")};
        }
    }
}
