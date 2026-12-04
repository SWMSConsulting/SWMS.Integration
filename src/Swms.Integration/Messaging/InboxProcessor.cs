using Microsoft.Extensions.Logging;
using Swms.Integration.Contracts;

namespace Swms.Integration.Messaging;

/// <summary>What to tell the bus about a received message.</summary>
public abstract record InboxOutcome
{
    public sealed record Ack : InboxOutcome;
    public sealed record Skip(string Reason) : InboxOutcome;
    public sealed record Retry(TimeSpan Delay, string Error) : InboxOutcome;
    public sealed record DeadLetter(string Error) : InboxOutcome;
}

/// <summary>Runs the application's handler for a message and decides between ack, retry and dead letter.</summary>
public sealed class InboxProcessor(IntegrationOptions options, ILogger<InboxProcessor> logger)
{
    public async Task<InboxOutcome> ProcessAsync(ConsumerDefinition consumer, IncomingMessage message, IInboxHandler handler,
        CancellationToken cancellationToken)
    {
        if (consumer.IgnoreOwnMessages && message.Source == options.System)
            return new InboxOutcome.Skip("own message");
        try
        {
            await handler.HandleAsync(message, cancellationToken);
            return new InboxOutcome.Ack();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            var error = Describe(ex);
            if (message.DeliveryCount >= (ulong)consumer.MaxDeliver)
            {
                logger.LogError(ex, "{Consumer}: {Subject} ({MessageId}) failed {Count} times, moved to the dead letter stream",
                    consumer.Name, message.Subject, message.MessageId, message.DeliveryCount);
                return new InboxOutcome.DeadLetter(error);
            }
            var delay = consumer.DelayFor(Math.Max(1, message.DeliveryCount));
            logger.LogWarning(ex, "{Consumer}: {Subject} ({MessageId}) failed (delivery {Count}), retry in {Delay}",
                consumer.Name, message.Subject, message.MessageId, message.DeliveryCount, delay);
            return new InboxOutcome.Retry(delay, error);
        }
    }

    /// <summary>Message of the exception and its inner exceptions (e.g. the database error behind an EF exception).</summary>
    public static string Describe(Exception ex)
    {
        var parts = new List<string>();
        for (var e = ex; e is not null; e = e.InnerException)
            parts.Add(e.Message);
        var text = string.Join(" → ", parts.Distinct());
        return text.Length > 2000 ? text[..2000] : text;
    }

    /// <summary>Builds an <see cref="IncomingMessage"/> from raw message data.</summary>
    public static IncomingMessage Read(string consumer, string subject, byte[] data, IReadOnlyDictionary<string, string> headers,
        ulong deliveryCount, ulong streamSequence)
    {
        headers.TryGetValue(Headers.Id, out var id);
        headers.TryGetValue(Headers.Type, out var type);
        headers.TryGetValue(Headers.Source, out var source);
        headers.TryGetValue(Headers.Time, out var time);
        headers.TryGetValue(Headers.CorrelationId, out var correlation);
        return new IncomingMessage
        {
            Consumer = consumer,
            Subject = subject,
            MessageId = string.IsNullOrEmpty(id) ? $"seq-{streamSequence}" : id,
            Type = type ?? "",
            Source = string.IsNullOrEmpty(source) ? "" : Headers.SystemFromSource(source),
            Time = DateTimeOffset.TryParse(time, out var t) ? t : DateTimeOffset.MinValue,
            CorrelationId = correlation,
            Data = data,
            Headers = headers,
            DeliveryCount = deliveryCount,
            StreamSequence = streamSequence,
        };
    }
}
