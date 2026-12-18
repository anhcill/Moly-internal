using Microsoft.Extensions.Configuration;
using Npgsql;

namespace InternalManagement.Infrastructure.Integration;

/// <summary>Requests open a short work window. Waiting workers keep no DB scope or network timer.</summary>
public sealed class WorkerActivity
{
    private readonly object _sync = new();
    private readonly TimeProvider _clock;
    private readonly TimeSpan _idle;
    private long? _lastActivity;
    private TaskCompletionSource _nextWake = NewSignal();

    public bool Enabled { get; }
    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    public WorkerActivity(IConfiguration config, TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        Enabled = config.GetValue<bool>("PowerSaving:Enabled");
        _idle = TimeSpan.FromSeconds(Math.Clamp(config.GetValue<int?>("PowerSaving:IdleSeconds") ?? 120, 60, 600));
    }

    private TimeSpan Remaining(long now) => _lastActivity is long last
        ? _idle - _clock.GetElapsedTime(last, now) : TimeSpan.Zero;

    public void Signal()
    {
        if (!Enabled) return;
        lock (_sync)
        {
            var now = _clock.GetTimestamp();
            if (Remaining(now) <= TimeSpan.Zero)
            {
                _nextWake.TrySetResult();
                _nextWake = NewSignal();
            }
            _lastActivity = now;
        }
    }

    // Preserve the normal cadence during a session. A new session interrupts even a 30-minute delay.
    public async Task WaitForTurnAsync(TimeSpan interval, CancellationToken token)
    {
        if (!Enabled)
        {
            await Task.Delay(interval, _clock, token);
            return;
        }

        var started = _clock.GetTimestamp();
        while (true)
        {
            token.ThrowIfCancellationRequested();
            Task wake;
            TimeSpan wait;
            lock (_sync)
            {
                var now = _clock.GetTimestamp();
                var activeFor = Remaining(now);
                var dueIn = interval - _clock.GetElapsedTime(started, now);
                if (activeFor > TimeSpan.Zero && dueIn <= TimeSpan.Zero) return;
                wait = activeFor <= TimeSpan.Zero ? Timeout.InfiniteTimeSpan :
                    activeFor < dueIn ? activeFor : dueIn;
                wake = _nextWake.Task;
            }

            try
            {
                await wake.WaitAsync(wait, _clock, token);
                return;
            }
            catch (TimeoutException)
            {
                // Recheck the deadline. Activity may have extended the window during this wait.
            }
        }
    }

    public static string ConnectionString(string value, IConfiguration config)
    {
        if (!config.GetValue<bool>("PowerSaving:Enabled")) return value;
        // Release idle connections after 5 minutes (well under Railway's 10-minute App Sleeping idle window)
        // so active users do not incur ~1.5s TLS + auth reconnect handshakes every 30 seconds.
        var builder = new NpgsqlConnectionStringBuilder(value)
        {
            MinPoolSize = 0,
            KeepAlive = 0,
            TcpKeepAliveTime = 0,
            TcpKeepAliveInterval = 0,
            TcpKeepAlive = false,
            ConnectionIdleLifetime = 300,
            ConnectionPruningInterval = 30,
            MaxAutoPrepare = 64,
            AutoPrepareMinUsages = 2
        };
        return builder.ConnectionString;
    }
}
