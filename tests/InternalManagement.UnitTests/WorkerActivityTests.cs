using InternalManagement.Infrastructure.Integration;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace InternalManagement.UnitTests;

public sealed class WorkerActivityTests
{
    private sealed class Clock : TimeProvider
    {
        public override long TimestampFrequency => 1000;
        public long Now { get; set; }
        public override long GetTimestamp() => Now;
    }

    private static IConfiguration Config(bool enabled) => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string,string?> {
            ["PowerSaving:Enabled"]=enabled.ToString(), ["PowerSaving:IdleSeconds"]="120"
        }).Build();

    [Fact]
    public async Task IdleBlocksAllWorkersAndNewSessionInterruptsPreviousCadence()
    {
        var clock = new Clock();
        var activity = new WorkerActivity(Config(true), clock);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var parked = Enumerable.Range(0,4).Select(_ => activity.WaitForTurnAsync(TimeSpan.Zero,cts.Token)).ToArray();
        Assert.All(parked, task => Assert.False(task.IsCompleted));
        activity.Signal();
        await Task.WhenAll(parked);
        var nextAlert = activity.WaitForTurnAsync(TimeSpan.FromMinutes(30),cts.Token);
        clock.Now = 100_000;
        activity.Signal();
        Assert.False(nextAlert.IsCompleted);
        clock.Now = 219_000;
        await activity.WaitForTurnAsync(TimeSpan.Zero,cts.Token);
        clock.Now = 221_000;
        var outbox = activity.WaitForTurnAsync(TimeSpan.Zero,cts.Token);
        Assert.False(outbox.IsCompleted);
        activity.Signal();
        await Task.WhenAll(outbox,nextAlert);
    }

    [Fact]
    public async Task ShutdownCancelsParkedWorker()
    {
        using var cts=new CancellationTokenSource();
        var parked=new WorkerActivity(Config(true)).WaitForTurnAsync(TimeSpan.Zero,cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>parked);
    }

    [Fact]
    public async Task DefaultDoesNotGateWorkersOrChangeConnectionString()
    {
        var config=new ConfigurationBuilder().Build();
        var activity=new WorkerActivity(config);
        Assert.False(activity.Enabled);
        await activity.WaitForTurnAsync(TimeSpan.Zero,default).WaitAsync(TimeSpan.FromSeconds(2));
        const string value="Host=localhost;Minimum Pool Size=5;Keepalive=15;Maximum Pool Size=50";
        Assert.Equal(value,WorkerActivity.ConnectionString(value,config));
        var pool=new NpgsqlConnectionStringBuilder(WorkerActivity.ConnectionString(value,Config(true)));
        Assert.Equal(0,pool.MinPoolSize);
        Assert.Equal(0,pool.KeepAlive);
        Assert.Equal(50,pool.MaxPoolSize);
        Assert.Equal(300,pool.ConnectionIdleLifetime);
        Assert.Equal(64,pool.MaxAutoPrepare);
    }
}
