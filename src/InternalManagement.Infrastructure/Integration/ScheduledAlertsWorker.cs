using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using InternalManagement.Application.Features.Notifications.Services;

namespace InternalManagement.Infrastructure.Integration;

/// <summary>
/// Runs daily at ~08:00 Vietnam time (UTC+7) to generate operational reminders
/// (overdue CSCA debt, low inventory stock, stale payroll approvals, unresolved dead-letters).
/// </summary>
public sealed class ScheduledAlertsWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ScheduledAlertsWorker> _logger;
    private DateOnly _lastScannedVnDate = DateOnly.MinValue;

    private readonly WorkerActivity _activity;

    public ScheduledAlertsWorker(IServiceScopeFactory scopeFactory, ILogger<ScheduledAlertsWorker> logger, WorkerActivity activity)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _activity = activity;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await _activity.WaitForTurnAsync(TimeSpan.FromSeconds(25), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var vnNow = DateTime.UtcNow.AddHours(7);
                var today = DateOnly.FromDateTime(vnNow);

                if (vnNow.Hour >= 8 && _lastScannedVnDate != today)
                {
                    using var scope = _scopeFactory.CreateScope();
                    var service = scope.ServiceProvider.GetRequiredService<INotificationService>();
                    var result = await service.RunOperationalAlertsScanAsync(null, stoppingToken);
                    if (result.Succeeded && result.Value is not null)
                    {
                        _lastScannedVnDate = today;
                        _logger.LogInformation(
                            "ScheduledAlertsWorker completed daily scan for {Date}: {Count} notifications created.",
                            today,
                            result.Value.CreatedCount);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "ScheduledAlertsWorker encountered an error during daily alert scan.");
            }

            var local = DateTime.UtcNow.AddHours(7);
            var delay = _activity.Enabled && local.Hour < 8
                ? local.Date.AddHours(8) - local : TimeSpan.FromMinutes(30);
            await _activity.WaitForTurnAsync(delay, stoppingToken);
        }
    }
}
