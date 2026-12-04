using System.Collections.Concurrent;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NATS.Client.JetStream;
using Swms.Integration.Contracts;
using Swms.Integration.Messaging;
using Swms.Integration.Nats;
using Swms.Integration.Sync;

namespace Swms.Integration.Tests;

/// <summary>Runs only against a real NATS server with JetStream, e.g. <c>nats-server -js</c> and
/// <c>SWMS_NATS_URL=nats://localhost:4222</c>. Every test uses its own enterprise, so runs do not interfere.</summary>
public sealed class NatsFactAttribute : FactAttribute
{
    public NatsFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SWMS_NATS_URL")))
            Skip = "SWMS_NATS_URL not set (needs nats-server -js)";
    }
}

public class NatsIntegrationTests
{
    private static IntegrationOptions Options(string system, string enterprise) => new()
    {
        System = system, Enterprise = enterprise, Enabled = true, Capture = true, Apply = true,
        Url = Environment.GetEnvironmentVariable("SWMS_NATS_URL") ?? "", PublishInterval = TimeSpan.FromMilliseconds(100),
    };

    private sealed class RecordingHandler : IInboxHandler
    {
        public static ConcurrentQueue<IncomingMessage> Received { get; } = new();
        public static int FailuresLeft;

        public Task HandleAsync(IncomingMessage message, CancellationToken cancellationToken)
        {
            if (Interlocked.Decrement(ref FailuresLeft) >= 0)
                throw new InvalidOperationException("temporary failure");
            Received.Enqueue(message);
            return Task.CompletedTask;
        }
    }

    [NatsFact]
    public async Task OutboxMessagesReachTheConsumerOfTheOtherSystemOnceAndUpdateTheState()
    {
        var enterprise = "t" + Guid.NewGuid().ToString("N")[..8];
        var crm = Options("crm", enterprise);
        await using var crmBus = new NatsBus(Microsoft.Extensions.Options.Options.Create(crm), NullLoggerFactory.Instance);
        var messages = new IntegrationMessages(crm);
        var state = new SyncState { GlobalId = Guid.NewGuid() };
        var map = new SyncFieldMap<Dictionary<string, string?>>()
            .Add(CustomerV1.Fields.Name, d => d.GetValueOrDefault("name"), (d, v) => d["name"] = v.AsString());
        var created = messages.Changes(EntityType.Customer, new Dictionary<string, string?> { ["name"] = "ACME" }, map, state, true)!;
        var outbox = new MessagingTests.FakeOutbox([created, created with { Id = Guid.NewGuid() }]); // same message id twice
        var stateStore = new NatsStateStore(crmBus);

        await new OutboxPublisher(new NatsTransport(crmBus), stateStore, NullLogger<OutboxPublisher>.Instance)
            .PublishPendingAsync(outbox, 10, CancellationToken.None);

        RecordingHandler.FailuresLeft = 1; // first delivery fails, the retry succeeds
        using var host = InvHost(enterprise, $"inv-{enterprise}", [Subjects.EventFilter(EntityType.Customer, "*", enterprise)]);
        await host.StartAsync();
        await WaitUntil(() => RecordingHandler.Received.Any(m => m.MessageId == created.MessageId), TimeSpan.FromSeconds(20));
        await host.StopAsync();

        Assert.Single(RecordingHandler.Received, m => m.MessageId == created.MessageId);
        var js = await crmBus.JetStreamAsync(CancellationToken.None);
        var stream = await js.GetStreamAsync(Subjects.EventsStream);
        Assert.Equal(1ul, await CountAsync(js, created.Subject));
        var doc = IntegrationJson.Deserialize<UnsDocument>((await stateStore.GetAsync(created.StateKey!, CancellationToken.None))!);
        Assert.Equal("ACME", doc.Fields["name"].Value.GetString());
        Assert.NotNull(stream);
    }

    [NatsFact]
    public async Task ConcurrentMergesIntoTheStateLoseNoField()
    {
        var enterprise = "t" + Guid.NewGuid().ToString("N")[..8];
        await using var bus = new NatsBus(Microsoft.Extensions.Options.Options.Create(Options("crm", enterprise)), NullLoggerFactory.Instance);
        var store = new NatsStateStore(bus);
        var id = Guid.NewGuid();
        var key = Subjects.StateKey(EntityType.Customer, id, enterprise);
        var now = DateTimeOffset.UtcNow;

        await Task.WhenAll(Enumerable.Range(0, 20).Select(i => store.UpdateAsync(key, current =>
        {
            var doc = current is null ? null : IntegrationJson.Deserialize<UnsDocument>(current);
            var merged = UnsDocument.Merge(doc, new EntityChangeV1
            {
                EntityType = EntityType.Customer.Name, Id = id, Kind = EventNames.Changed, Source = "s" + i, ChangedAt = now,
                Fields = new Dictionary<string, System.Text.Json.JsonElement> { ["f" + i] = IntegrationJson.ToElement(i) },
            });
            return merged is null ? null : IntegrationJson.Serialize(merged);
        }, CancellationToken.None)));

        var result = IntegrationJson.Deserialize<UnsDocument>((await store.GetAsync(key, CancellationToken.None))!);
        Assert.Equal(20, result.Fields.Count);
    }

    private static IHost InvHost(string enterprise, string consumer, IReadOnlyList<string> filters)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Integration:System"] = "inv", ["Integration:Enterprise"] = enterprise, ["Integration:Enabled"] = "true",
            ["Integration:Apply"] = "true", ["Integration:Url"] = Environment.GetEnvironmentVariable("SWMS_NATS_URL"),
        });
        builder.Services.AddSwmsIntegration(builder.Configuration);
        builder.Services.AddScoped<IOutboxStore>(_ => new MessagingTests.FakeOutbox([]));
        builder.Services.AddScoped<IInboxHandler, RecordingHandler>();
        builder.Services.AddIntegrationConsumer(new ConsumerDefinition(consumer, Subjects.EventsStream, filters)
        {
            Backoff = [TimeSpan.FromMilliseconds(200)],
        });
        return builder.Build();
    }

    private static async Task<ulong> CountAsync(INatsJSContext js, string subject)
    {
        var info = await js.GetStreamAsync(Subjects.EventsStream, new NATS.Client.JetStream.Models.StreamInfoRequest { SubjectsFilter = subject });
        return info.Info.State.Subjects is { } subjects && subjects.TryGetValue(subject, out var count) ? (ulong)count : 0;
    }

    private static async Task WaitUntil(Func<bool> condition, TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (!condition() && DateTime.UtcNow < until)
            await Task.Delay(100);
    }
}
