namespace Swms.Integration.Messaging;

/// <summary>The application's outbox table (scoped service).</summary>
public interface IOutboxStore
{
    /// <summary>Unsent messages that are due, oldest first.</summary>
    Task<IReadOnlyList<OutboxMessageData>> GetPendingAsync(int max, DateTimeOffset now, CancellationToken cancellationToken);

    Task MarkSentAsync(Guid id, DateTimeOffset sentAt, CancellationToken cancellationToken);

    Task MarkFailedAsync(Guid id, string error, DateTimeOffset retryAt, CancellationToken cancellationToken);
}

/// <summary>
/// Processes a received message in the application (scoped service). It must be idempotent: record the message id
/// in the inbox table and make the change in one transaction, and return without doing anything for a message id
/// it has seen. Throwing makes the bus deliver the message again later (and finally to the dead letter stream).
/// </summary>
public interface IInboxHandler
{
    Task HandleAsync(IncomingMessage message, CancellationToken cancellationToken);
}

/// <summary>A received message.</summary>
public sealed record IncomingMessage
{
    public required string Consumer { get; init; }
    public required string Subject { get; init; }
    public required string MessageId { get; init; }
    public required string Type { get; init; }
    /// <summary>The sending system (<c>crm</c>).</summary>
    public required string Source { get; init; }
    public DateTimeOffset Time { get; init; }
    public string? CorrelationId { get; init; }
    public required byte[] Data { get; init; }
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();
    public ulong DeliveryCount { get; init; }
    public ulong StreamSequence { get; init; }
}

/// <summary>A durable consumer of this system.</summary>
/// <param name="Name">Durable name, unique on the bus, e.g. <c>inv-customers</c>.</param>
/// <param name="Stream">Stream to read (<c>EVENTS</c> or <c>SNAPSHOT</c>).</param>
/// <param name="FilterSubjects">Subjects to receive.</param>
public sealed record ConsumerDefinition(string Name, string Stream, IReadOnlyList<string> FilterSubjects)
{
    /// <summary>Deliveries before the message goes to the dead letter stream.</summary>
    public int MaxDeliver { get; init; } = 10;

    /// <summary>Waits before the next delivery after a failure (the last value repeats).</summary>
    public IReadOnlyList<TimeSpan> Backoff { get; init; } =
        [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10)];

    public TimeSpan AckWait { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>Skip messages this system published itself.</summary>
    public bool IgnoreOwnMessages { get; init; } = true;

    public TimeSpan DelayFor(ulong deliveryCount) =>
        Backoff.Count == 0 ? TimeSpan.FromSeconds(30) : Backoff[(int)Math.Min(deliveryCount - 1, (ulong)Backoff.Count - 1)];
}
