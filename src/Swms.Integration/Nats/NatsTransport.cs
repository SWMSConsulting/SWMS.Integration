using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.KeyValueStore;
using Swms.Integration.Messaging;

namespace Swms.Integration.Nats;

/// <summary>Publishes to JetStream and waits for the stream's acknowledgement.</summary>
public sealed class NatsTransport(NatsBus bus) : IBusTransport
{
    public async Task PublishAsync(string subject, byte[] payload, IReadOnlyDictionary<string, string> headers, string messageId,
        CancellationToken cancellationToken)
    {
        var js = await bus.JetStreamAsync(cancellationToken);
        var natsHeaders = new NatsHeaders();
        foreach (var (key, value) in headers)
            natsHeaders[key] = value;
        var ack = await js.PublishAsync(subject, payload, headers: natsHeaders, opts: new NatsJSPubOpts { MsgId = messageId },
            cancellationToken: cancellationToken);
        ack.EnsureSuccess();
    }
}

/// <summary>The state bucket with compare-and-set updates.</summary>
public sealed class NatsStateStore(NatsBus bus) : IStateStore
{
    private const int MaxAttempts = 10;

    public async Task UpdateAsync(string key, Func<byte[]?, byte[]?> update, CancellationToken cancellationToken)
    {
        var kv = await bus.StateAsync(cancellationToken);
        for (var attempt = 1; ; attempt++)
        {
            var current = await kv.TryGetEntryAsync<byte[]>(key, cancellationToken: cancellationToken);
            var exists = current.Success;
            var next = update(exists ? current.Value.Value : null);
            if (next is null)
                return;
            var result = exists
                ? await kv.TryUpdateAsync(key, next, current.Value.Revision, cancellationToken: cancellationToken)
                : await kv.TryCreateAsync(key, next, cancellationToken: cancellationToken);
            if (result.Success)
                return;
            if (attempt >= MaxAttempts || result.Error is not (NatsKVWrongLastRevisionException or NatsKVCreateException))
                throw result.Error;
            await Task.Delay(TimeSpan.FromMilliseconds(20 * attempt), cancellationToken);
        }
    }

    public async Task<byte[]?> GetAsync(string key, CancellationToken cancellationToken)
    {
        var kv = await bus.StateAsync(cancellationToken);
        var entry = await kv.TryGetEntryAsync<byte[]>(key, cancellationToken: cancellationToken);
        return entry.Success ? entry.Value.Value : null;
    }

    public async Task PurgeAsync(string key, CancellationToken cancellationToken)
    {
        var kv = await bus.StateAsync(cancellationToken);
        await kv.TryPurgeAsync(key, cancellationToken: cancellationToken);
    }
}
