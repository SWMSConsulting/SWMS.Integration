namespace Swms.Integration.Contracts;

/// <summary>
/// Message headers: CloudEvents 1.0 in binary mode (attributes as <c>ce-</c> headers, data as the message body) plus
/// NATS deduplication. Every message carries them, so a consumer without the .NET contracts still knows what it got.
/// </summary>
public static class Headers
{
    public const string SpecVersion = "ce-specversion";
    public const string Id = "ce-id";
    public const string Type = "ce-type";
    public const string Source = "ce-source";
    public const string Time = "ce-time";
    public const string Subject = "ce-subject";
    public const string DataSchema = "ce-dataschema";
    public const string DataContentType = "content-type";

    /// <summary>Correlates follow-up events with their trigger, e.g. the order created for an accepted quotation.</summary>
    public const string CorrelationId = "swms-correlation-id";

    /// <summary>Set on dead letters: why processing failed.</summary>
    public const string Error = "swms-error";

    /// <summary>NATS JetStream deduplication id; equals <see cref="Id"/>.</summary>
    public const string NatsMsgId = "Nats-Msg-Id";

    public const string SpecVersionValue = "1.0";
    public const string JsonContentType = "application/json";

    /// <summary><c>swms.party.customer.changed.v1</c></summary>
    public static string TypeValue(EntityType type, string eventName) => $"swms.{type.Domain}.{type.Entity}.{eventName}.v1";

    /// <summary><c>/swms/crm</c></summary>
    public static string SourceValue(string system, string enterprise = Subjects.DefaultEnterprise) => $"/{enterprise}/{system}";

    /// <summary>The system name from a source value (<c>/swms/crm</c> → <c>crm</c>).</summary>
    public static string SystemFromSource(string source) => source.TrimEnd('/').Split('/').Last();
}
