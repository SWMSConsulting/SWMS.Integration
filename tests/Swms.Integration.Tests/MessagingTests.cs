using Microsoft.Extensions.Logging.Abstractions;
using Swms.Integration.Contracts;
using Swms.Integration.Messaging;
using Swms.Integration.Sync;

namespace Swms.Integration.Tests;

public class MessagingTests
{
    private static readonly IntegrationOptions Options = new() { System = "crm", Enabled = true, Capture = true, Apply = true };

    internal sealed class FakeTransport : IBusTransport
    {
        public List<(string Subject, string MessageId)> Published { get; } = [];
        public Func<string, bool> FailOn { get; set; } = _ => false;

        public Task PublishAsync(string subject, byte[] payload, IReadOnlyDictionary<string, string> headers, string messageId, CancellationToken cancellationToken)
        {
            if (FailOn(subject))
                throw new InvalidOperationException("no responders");
            Published.Add((subject, messageId));
            return Task.CompletedTask;
        }
    }

    internal sealed class FakeState : IStateStore
    {
        public Dictionary<string, byte[]> Values { get; } = [];
        public List<string> Purged { get; } = [];

        public Task UpdateAsync(string key, Func<byte[]?, byte[]?> update, CancellationToken cancellationToken)
        {
            var next = update(Values.GetValueOrDefault(key));
            if (next is not null)
                Values[key] = next;
            return Task.CompletedTask;
        }

        public Task<byte[]?> GetAsync(string key, CancellationToken cancellationToken) => Task.FromResult(Values.GetValueOrDefault(key));

        public Task PurgeAsync(string key, CancellationToken cancellationToken)
        {
            Purged.Add(key);
            Values.Remove(key);
            return Task.CompletedTask;
        }
    }

    internal sealed class FakeOutbox(IEnumerable<OutboxMessageData> messages) : IOutboxStore
    {
        public List<OutboxMessageData> Pending { get; } = messages.ToList();
        public List<Guid> Sent { get; } = [];
        public List<(Guid Id, string Error)> Failed { get; } = [];

        public Task<IReadOnlyList<OutboxMessageData>> GetPendingAsync(int max, DateTimeOffset now, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<OutboxMessageData>>(Pending.Where(p => !Sent.Contains(p.Id)).Take(max).ToList());

        public Task MarkSentAsync(Guid id, DateTimeOffset sentAt, CancellationToken cancellationToken)
        {
            Sent.Add(id);
            return Task.CompletedTask;
        }

        public Task MarkFailedAsync(Guid id, string error, DateTimeOffset retryAt, CancellationToken cancellationToken)
        {
            Failed.Add((id, error));
            return Task.CompletedTask;
        }
    }

    private sealed class Product
    {
        public string? Name { get; set; }
        public decimal Price { get; set; }
    }

    private static readonly SyncFieldMap<Product> Map = new SyncFieldMap<Product>()
        .Add(ProductV1.Fields.Name, p => p.Name, (p, v) => p.Name = v.AsString())
        .Add(ProductV1.Fields.Price, p => p.Price, (p, v) => p.Price = v.AsDecimal() ?? 0);

    [Fact]
    public void ChangeMessagesCarrySubjectHeadersAndStateKey()
    {
        var messages = new IntegrationMessages(Options);
        var state = new SyncState { GlobalId = Guid.NewGuid() };
        var product = new Product { Name = "Beratung", Price = 120 };

        var created = messages.Changes(EntityType.Product, product, Map, state, isNew: true)!;
        var nothing = messages.Changes(EntityType.Product, product, Map, state, isNew: false);
        product.Price = 130;
        var changed = messages.Changes(EntityType.Product, product, Map, state, isNew: false)!;

        Assert.Null(nothing);
        Assert.Equal(Subjects.Event(EntityType.Product, state.GlobalId, EventNames.Created), created.Subject);
        Assert.Equal(StateMode.Merge, created.StateMode);
        Assert.Equal(Subjects.StateKey(EntityType.Product, state.GlobalId), created.StateKey);
        Assert.Equal("/swms/crm", created.Headers[Headers.Source]);
        Assert.Equal("swms.catalog.product.created.v1", created.Headers[Headers.Type]);
        Assert.Equal(created.MessageId, created.Headers[Headers.Id]);
        var patch = IntegrationJson.Deserialize<EntityChangeV1>(changed.Payload);
        Assert.Equal(["price"], patch.Fields.Keys);
        Assert.Equal(130m, patch.Fields["price"].GetDecimal());
    }

    [Fact]
    public void SnapshotsGoToTheSnapshotStreamOfTheirSystemAndSeedTheState()
    {
        var messages = new IntegrationMessages(Options);
        var state = new SyncState { GlobalId = Guid.NewGuid() };

        var snapshot = messages.Change(messages.FullState(EntityType.Product, new Product { Name = "X" }, Map, state, EventNames.Snapshot));

        Assert.Equal($"snap.v1.swms.catalog.product.{state.GlobalId:N}.crm", snapshot.Subject);
        Assert.Equal(Subjects.Snapshot(EntityType.Product, state.GlobalId, "crm"), snapshot.Subject);
        Assert.Equal(StateMode.Merge, snapshot.StateMode);
        Assert.Equal(Subjects.StateKey(EntityType.Product, state.GlobalId), snapshot.StateKey);
    }

    [Fact]
    public async Task PublisherSendsInOrderMergesStateAndStopsAtTheFirstFailure()
    {
        var messages = new IntegrationMessages(Options);
        var a = new SyncState { GlobalId = Guid.NewGuid() };
        var b = new SyncState { GlobalId = Guid.NewGuid() };
        var first = messages.Changes(EntityType.Product, new Product { Name = "A" }, Map, a, true)!;
        var failing = messages.Changes(EntityType.Product, new Product { Name = "B" }, Map, b, true)!;
        var third = messages.Changes(EntityType.Product, new Product { Name = "A2" }, Map, a, false)!;
        var outbox = new FakeOutbox([first, failing, third]);
        var transport = new FakeTransport { FailOn = s => s == failing.Subject };
        var state = new FakeState();

        var sent = await new OutboxPublisher(transport, state, NullLogger<OutboxPublisher>.Instance)
            .PublishPendingAsync(outbox, 10, CancellationToken.None);

        Assert.Equal(1, sent);
        Assert.Equal([first.Id], outbox.Sent);
        Assert.Equal(failing.Id, Assert.Single(outbox.Failed).Id);
        var doc = IntegrationJson.Deserialize<UnsDocument>(state.Values[first.StateKey!]);
        Assert.Equal("A", doc.Fields["name"].Value.GetString());
    }

    [Fact]
    public async Task ErasurePurgesTheStateHistoryBeforeWritingTheAnonymizedState()
    {
        var messages = new IntegrationMessages(Options);
        var id = Guid.NewGuid();
        var erased = messages.Change(new EntityChangeV1
        {
            EntityType = EntityType.Contact.Name, Id = id, Kind = EventNames.Erased, Source = "crm", ChangedAt = DateTimeOffset.UtcNow,
            Fields = new Dictionary<string, System.Text.Json.JsonElement> { ["lastName"] = FieldCodec.Null },
        });
        var state = new FakeState();

        await new OutboxPublisher(new FakeTransport(), state, NullLogger<OutboxPublisher>.Instance)
            .PublishPendingAsync(new FakeOutbox([erased]), 10, CancellationToken.None);

        Assert.Equal([erased.StateKey!], state.Purged);
        Assert.True(state.Values.ContainsKey(erased.StateKey!));
    }

    [Fact]
    public async Task ReplaceModeStoresThePayloadAsState()
    {
        var messages = new IntegrationMessages(Options);
        var order = new SalesOrderV1 { OrderId = Guid.NewGuid(), OrderNumber = "AU-2026-00001", Status = "pending" };
        var message = messages.Event(EntityType.SalesOrder, order.OrderId, "created", order, stateMode: StateMode.Replace);
        var state = new FakeState();

        await new OutboxPublisher(new FakeTransport(), state, NullLogger<OutboxPublisher>.Instance)
            .PublishPendingAsync(new FakeOutbox([message]), 10, CancellationToken.None);

        Assert.Equal("AU-2026-00001", IntegrationJson.Deserialize<SalesOrderV1>(state.Values[message.StateKey!]).OrderNumber);
    }

    [Fact]
    public void PublisherBackoffGrowsAndIsCapped()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), OutboxPublisher.Backoff(1));
        Assert.Equal(TimeSpan.FromSeconds(20), OutboxPublisher.Backoff(3));
        Assert.Equal(TimeSpan.FromMinutes(10), OutboxPublisher.Backoff(20));
    }

    private sealed class Handler(Exception? error = null) : IInboxHandler
    {
        public int Calls { get; private set; }

        public Task HandleAsync(IncomingMessage message, CancellationToken cancellationToken)
        {
            Calls++;
            return error is null ? Task.CompletedTask : Task.FromException(error);
        }
    }

    private static IncomingMessage Incoming(string source, ulong deliveries) => InboxProcessor.Read("inv-customers", "evt.v1.x",
        [], new Dictionary<string, string> { [Headers.Source] = $"/swms/{source}", [Headers.Id] = "m1" }, deliveries, 7);

    [Fact]
    public async Task InboxSkipsOwnMessagesAcksSuccessRetriesAndFinallyDeadLetters()
    {
        var processor = new InboxProcessor(new IntegrationOptions { System = "inv" }, NullLogger<InboxProcessor>.Instance);
        var consumer = new ConsumerDefinition("inv-customers", Subjects.EventsStream, ["evt.v1.swms.party.>"]) { MaxDeliver = 3 };
        var ok = new Handler();
        var failing = new Handler(new InvalidOperationException("outer", new Exception("duplicate key")));

        var own = await processor.ProcessAsync(consumer, Incoming("inv", 1), ok, CancellationToken.None);
        var acked = await processor.ProcessAsync(consumer, Incoming("crm", 1), ok, CancellationToken.None);
        var retry = await processor.ProcessAsync(consumer, Incoming("crm", 2), failing, CancellationToken.None);
        var dead = await processor.ProcessAsync(consumer, Incoming("crm", 3), failing, CancellationToken.None);

        Assert.IsType<InboxOutcome.Skip>(own);
        Assert.IsType<InboxOutcome.Ack>(acked);
        Assert.Equal(1, ok.Calls);
        Assert.Equal(TimeSpan.FromSeconds(30), Assert.IsType<InboxOutcome.Retry>(retry).Delay);
        Assert.Equal("outer → duplicate key", Assert.IsType<InboxOutcome.DeadLetter>(dead).Error);
    }

    [Fact]
    public void IncomingMessageReadsTheCloudEventsHeaders()
    {
        var message = Incoming("crm", 1);

        Assert.Equal("crm", message.Source);
        Assert.Equal("m1", message.MessageId);
        Assert.Equal(7ul, message.StreamSequence);
    }
}
