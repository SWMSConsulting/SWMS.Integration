namespace Swms.Integration.Messaging;

/// <summary>How a message changes the object's state in the unified namespace when it is published.</summary>
public enum StateMode
{
    /// <summary>No state (snapshots, pure process events).</summary>
    None = 0,
    /// <summary>The payload is an <c>EntityChangeV1</c> that is merged field by field (master data).</summary>
    Merge = 1,
    /// <summary>The payload is the complete state of an object with a single owner (orders, invoices).</summary>
    Replace = 2,
}

/// <summary>A message waiting in the outbox. The application stores it in the same transaction as the change.</summary>
public sealed record OutboxMessageData
{
    public required Guid Id { get; init; }
    public required string Subject { get; init; }
    /// <summary>CloudEvents id and NATS deduplication id.</summary>
    public required string MessageId { get; init; }
    public required string Type { get; init; }
    public required byte[] Payload { get; init; }
    public required IReadOnlyDictionary<string, string> Headers { get; init; }
    public StateMode StateMode { get; init; }
    /// <summary>Key in the state bucket, when <see cref="StateMode"/> is not None.</summary>
    public string? StateKey { get; init; }
    public int Attempts { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}
