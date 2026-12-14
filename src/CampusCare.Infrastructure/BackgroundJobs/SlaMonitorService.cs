using CampusCare.Application.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CampusCare.Infrastructure.BackgroundJobs;

/// <summary>
/// Runs the SLA monitor and the email dispatcher once a minute, independently of HTTP requests.
/// For multi-instance deployments swap this for Hangfire (recurring jobs with a shared MySQL store)
/// so only one node runs each job.
/// </summary>
public class SlaMonitorService(IServiceScopeFactory scopes, ILogger<SlaMonitorService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Give the app (and the seeder) a moment to start.
        await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);

        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var result = await scope.ServiceProvider.GetRequiredService<IEscalationService>().RunAsync(stoppingToken);
                var emails = await scope.ServiceProvider.GetRequiredService<INotificationService>().DispatchPendingEmailsAsync(stoppingToken);

                if (result.Reminders + result.ResolutionBreaches + result.ResponseBreaches + result.Escalations + result.AutoClosed + emails > 0)
                    logger.LogInformation("SLA monitor: {Result}, emails sent: {Emails}", result, emails);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "SLA monitor run failed; it will try again next minute.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
