using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using Swms.Integration.Contracts;
using Swms.Integration.Messaging;

namespace Swms.Integration.Nats;

/// <summary>Runs the registered durable consumers while the integration is enabled and <see cref="IntegrationOptions.Apply"/> is on.</summary>
public sealed class InboxConsumerService(
    NatsBus bus, IServiceScopeFactory scopes, InboxProcessor processor, IEnumerable<ConsumerDefinition> consumers,
    IHostApplicationLifetime lifetime, IOptions<IntegrationOptions> options, ILogger<InboxConsumerService> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var opts = options.Value;
        if (!opts.Enabled || !opts.Apply)
        {
            logger.LogInformation("Integration apply is off: no consumers run");
            return Task.CompletedTask;
        }
        return Task.WhenAll(consumers.Select(c => RunAsync(c, stoppingToken)));
    }

    private async Task RunAsync(ConsumerDefinition definition, CancellationToken stoppingToken)
    {
        try
        {
            await HostStart.WaitAsync(lifetime, stoppingToken); // the handlers use the application's object spaces
        }
        catch (OperationCanceledException)
        {
            return;
        }
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var js = await bus.JetStreamAsync(stoppingToken);
                var consumer = await js.CreateOrUpdateConsumerAsync(definition.Stream, new ConsumerConfig(definition.Name)
                {
                    DurableName = definition.Name,
                    AckPolicy = ConsumerConfigAckPolicy.Explicit,
                    DeliverPolicy = ConsumerConfigDeliverPolicy.All,
                    FilterSubjects = definition.FilterSubjects.ToList(),
                    MaxDeliver = definition.MaxDeliver,
                    AckWait = definition.AckWait,
                }, stoppingToken);
                logger.LogInformation("Consumer {Consumer} started on {Stream} ({Subjects})",
                    definition.Name, definition.Stream, string.Join(", ", definition.FilterSubjects));

                await foreach (var msg in consumer.ConsumeAsync<byte[]>(cancellationToken: stoppingToken))
                    await HandleAsync(js, definition, msg, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Consumer {Consumer} stopped; restarting in 10 s", definition.Name);
                await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
            }
        }
    }

    private async Task HandleAsync(INatsJSContext js, ConsumerDefinition definition, INatsJSMsg<byte[]> msg, CancellationToken stoppingToken)
    {
        var headers = ReadHeaders(msg);
        var metadata = msg.Metadata;
        var incoming = InboxProcessor.Read(definition.Name, msg.Subject, msg.Data ?? [], headers,
            metadata?.NumDelivered ?? 1, metadata?.Sequence.Stream ?? 0);

        InboxOutcome outcome;
        using (var scope = scopes.CreateScope())
        {
            var handler = scope.ServiceProvider.GetRequiredService<IInboxHandler>();
            outcome = await processor.ProcessAsync(definition, incoming, handler, stoppingToken);
        }

        switch (outcome)
        {
            case InboxOutcome.Retry retry:
                await msg.NakAsync(delay: retry.Delay, cancellationToken: stoppingToken);
                break;
            case InboxOutcome.DeadLetter dead:
                var dlqHeaders = new NatsHeaders();
                foreach (var (key, value) in headers)
                    dlqHeaders[key] = value;
                dlqHeaders[Headers.Error] = dead.Error;
                dlqHeaders["swms-original-subject"] = msg.Subject;
                await js.PublishAsync(Subjects.DeadLetter(definition.Name), msg.Data ?? [], headers: dlqHeaders,
                    cancellationToken: stoppingToken);
                await msg.AckTerminateAsync(cancellationToken: stoppingToken);
                break;
            default:
                await msg.AckAsync(cancellationToken: stoppingToken);
                break;
        }
    }

    private static Dictionary<string, string> ReadHeaders(INatsJSMsg<byte[]> msg)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (msg is NatsJSMsg<byte[]> { Headers: { } headers })
            foreach (var (key, value) in headers)
                result[key] = value.ToString();
        return result;
    }
}
