using Microsoft.Extensions.Logging;
using Swms.Integration.Contracts;
using Swms.Integration.Sync;

namespace Swms.Integration.Messaging;

/// <summary>
/// Sends due outbox messages in order: publish to JetStream (deduplicated by message id, so a retry after a crash
/// between publishing and marking does no harm), update the unified namespace, mark as sent.
/// </summary>
public sealed class OutboxPublisher(IBusTransport transport, IStateStore state, ILogger<OutboxPublisher> logger, TimeProvider? clock = null)
{
    private readonly TimeProvider time = clock ?? TimeProvider.System;

    /// <summary>Publishes up to <paramref name="batchSize"/> messages; returns how many were sent.</summary>
    public async Task<int> PublishPendingAsync(IOutboxStore store, int batchSize, CancellationToken cancellationToken)
    {
        var pending = await store.GetPendingAsync(batchSize, time.GetUtcNow(), cancellationToken);
        var sent = 0;
        foreach (var message in pending)
        {
            try
            {
                await transport.PublishAsync(message.Subject, message.Payload, message.Headers, message.MessageId, cancellationToken);
                await UpdateStateAsync(message, cancellationToken);
                await store.MarkSentAsync(message.Id, time.GetUtcNow(), cancellationToken);
                sent++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                var retryAt = time.GetUtcNow() + Backoff(message.Attempts + 1);
                logger.LogWarning(ex, "Outbox message {Id} ({Subject}) failed, attempt {Attempt}; retry at {RetryAt}",
                    message.Id, message.Subject, message.Attempts + 1, retryAt);
                await store.MarkFailedAsync(message.Id, ex.Message, retryAt, cancellationToken);
                // keep the order: later messages of the batch wait for this one
                break;
            }
        }
        return sent;
    }

    internal static TimeSpan Backoff(int attempt) =>
        TimeSpan.FromSeconds(Math.Min(600, 5 * Math.Pow(2, Math.Max(0, attempt - 1))));

    private async Task UpdateStateAsync(OutboxMessageData message, CancellationToken cancellationToken)
    {
        if (message.StateKey is null || message.StateMode == StateMode.None)
            return;
        if (message.StateMode == StateMode.Replace)
        {
            await state.UpdateAsync(message.StateKey, _ => message.Payload, cancellationToken);
            return;
        }

        var change = IntegrationJson.Deserialize<EntityChangeV1>(message.Payload);
        if (change.Kind == EventNames.Erased)
            await state.PurgeAsync(message.StateKey, cancellationToken);
        await state.UpdateAsync(message.StateKey, current =>
        {
            var doc = current is null ? null : IntegrationJson.Deserialize<UnsDocument>(current);
            var merged = UnsDocument.Merge(doc, change);
            return merged is null ? null : IntegrationJson.Serialize(merged);
        }, cancellationToken);
    }
}
