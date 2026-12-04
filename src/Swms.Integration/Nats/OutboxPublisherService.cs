using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Swms.Integration.Messaging;

namespace Swms.Integration.Nats;

/// <summary>Sends the outbox every <see cref="IntegrationOptions.PublishInterval"/> while the integration is enabled.</summary>
public sealed class OutboxPublisherService(
    IServiceScopeFactory scopes, OutboxPublisher publisher, IOptions<IntegrationOptions> options, ILogger<OutboxPublisherService> logger)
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
