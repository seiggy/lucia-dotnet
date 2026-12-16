namespace lucia.AgentHost.Automations;

/// <summary>Checks for due automations every 30 seconds and runs them one at a time.</summary>
public sealed partial class AutomationScheduler(
    AutomationService automations,
    AutomationRunner runner,
    TimeProvider time,
    ILogger<AutomationScheduler> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, time);
        do
        {
            try
            {
                foreach (var automation in await automations.ListDueAsync(stoppingToken).ConfigureAwait(false))
                {
                    await runner.RunAsync(automation, stoppingToken).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                LogTickFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Checking for due automations failed")]
    private static partial void LogTickFailed(ILogger logger, Exception exception);
}
