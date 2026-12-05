using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Swms.Integration.Messaging;

namespace Swms.Integration.Nats;

/// <summary>Sends the outbox every <see cref="IntegrationOptions.PublishInterval"/> while the integration is enabled.
/// Starts once the host has started and connects right away (creating the topology), so the health check shows a
/// connection problem before the first message is due.</summary>
public sealed class OutboxPublisherService(
    IServiceScopeFactory scopes, OutboxPublisher publisher, NatsBus bus, IHostApplicationLifetime lifetime,
    IOptions<IntegrationOptions> options, ILogger<OutboxPublisherService> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var opts = options.Value;
        if (!opts.Enabled)
        {
            logger.LogInformation("Integration disabled: the outbox is not sent");
            return;
        }
        try
        {
            await HostStart.WaitAsync(lifetime, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        try
        {
            await bus.ConnectionAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Integration bus not reachable yet; the outbox is sent once it is");
        }
        using var timer = new PeriodicTimer(opts.PublishInterval);
        do
        {
            try
            {
                int sent;
                do
                {
                    using var scope = scopes.CreateScope();
                    var store = scope.ServiceProvider.GetRequiredService<IOutboxStore>();
                    sent = await publisher.PublishPendingAsync(store, opts.PublishBatchSize, stoppingToken);
                } while (sent == opts.PublishBatchSize && !stoppingToken.IsCancellationRequested);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Sending the outbox failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }
}
