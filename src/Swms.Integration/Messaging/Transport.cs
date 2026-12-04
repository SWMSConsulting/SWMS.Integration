namespace Swms.Integration.Messaging;

/// <summary>Publishing to the bus (JetStream): returns only once the stream has stored the message.</summary>
public interface IBusTransport
{
    Task PublishAsync(string subject, byte[] payload, IReadOnlyDictionary<string, string> headers, string messageId,
        CancellationToken cancellationToken);
}

/// <summary>The state bucket of the unified namespace.</summary>
public interface IStateStore
{
    /// <summary>Reads, transforms and writes a key with optimistic concurrency, retrying on conflicts.
    /// <paramref name="update"/> gets the current value (null: none) and returns the new one (null: no change).</summary>
    Task UpdateAsync(string key, Func<byte[]?, byte[]?> update, CancellationToken cancellationToken);

    Task<byte[]?> GetAsync(string key, CancellationToken cancellationToken);

    /// <summary>Removes a key and its history (GDPR erasure).</summary>
    Task PurgeAsync(string key, CancellationToken cancellationToken);
}
