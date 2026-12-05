namespace Swms.Integration.Contracts;

/// <summary>
/// Subject scheme of the bus (unified namespace). Subjects are named after the business domain, never after an
/// application, so a module can be replaced without its consumers noticing.
/// <code>
/// evt.v1.&lt;enterprise&gt;.&lt;domain&gt;.&lt;entity&gt;.&lt;id&gt;.&lt;event&gt;   events            (stream EVENTS)
/// snap.v1.&lt;enterprise&gt;.&lt;domain&gt;.&lt;entity&gt;.&lt;id&gt;.&lt;system&gt;   snapshots         (stream SNAPSHOT)
/// dlq.v1.&lt;consumer&gt;                                     dead letters      (stream DLQ)
/// KV bucket "uns", key v1.&lt;enterprise&gt;.&lt;domain&gt;.&lt;entity&gt;.&lt;id&gt;  current state
/// </code>
/// </summary>
public static class Subjects
{
    /// <summary>Default enterprise (ISA-95 level "enterprise").</summary>
    public const string DefaultEnterprise = "swms";

    public const string EventsStream = "EVENTS";
    public const string SnapshotStream = "SNAPSHOT";
    public const string DeadLetterStream = "DLQ";
    public const string StateBucket = "uns";

    public const string EventsPrefix = "evt.v1";
    public const string SnapshotPrefix = "snap.v1";
    public const string DeadLetterPrefix = "dlq.v1";

    /// <summary><c>evt.v1.swms.party.customer.{id}.changed</c></summary>
    public static string Event(EntityType type, Guid id, string eventName, string enterprise = DefaultEnterprise) =>
        $"{EventsPrefix}.{enterprise}.{type.Domain}.{type.Entity}.{Id(id)}.{eventName}";

    /// <summary>Filter for all events of a type, e.g. <c>evt.v1.swms.party.customer.*.*</c>.</summary>
    public static string EventFilter(EntityType type, string eventName = "*", string enterprise = DefaultEnterprise) =>
        $"{EventsPrefix}.{enterprise}.{type.Domain}.{type.Entity}.*.{eventName}";

    /// <summary><c>snap.v1.swms.party.customer.{id}.{system}</c>: the full state of an object as one system holds it.
    /// The stream keeps the last snapshot per subject, so every system has its own subject: an object linked in two
    /// systems (same global id) keeps both snapshots.</summary>
    public static string Snapshot(EntityType type, Guid id, string system, string enterprise = DefaultEnterprise) =>
        $"{SnapshotPrefix}.{enterprise}.{type.Domain}.{type.Entity}.{Id(id)}.{system}";

    /// <summary>Filter for all snapshots of a type (all systems).</summary>
    public static string SnapshotFilter(EntityType type, string enterprise = DefaultEnterprise) =>
        $"{SnapshotPrefix}.{enterprise}.{type.Domain}.{type.Entity}.*.*";

    /// <summary>Filter for all snapshots of an enterprise.</summary>
    public static string AllSnapshots(string enterprise = DefaultEnterprise) => $"{SnapshotPrefix}.{enterprise}.>";

    /// <summary>Key in the state bucket: <c>v1.swms.party.customer.{id}</c>.</summary>
    public static string StateKey(EntityType type, Guid id, string enterprise = DefaultEnterprise) =>
        $"v1.{enterprise}.{type.Domain}.{type.Entity}.{Id(id)}";

    /// <summary><c>dlq.v1.{consumer}</c></summary>
    public static string DeadLetter(string consumer) => $"{DeadLetterPrefix}.{consumer}";

    /// <summary>Ids are written as 32 lower-case hex digits ("N" format): no dashes, safe in every token.</summary>
    public static string Id(Guid id) => id.ToString("N");

    /// <summary>Parses an event subject; null when it is not one.</summary>
    public static ParsedSubject? ParseEvent(string subject)
    {
        var parts = subject.Split('.');
        if (parts.Length != 7 || $"{parts[0]}.{parts[1]}" != EventsPrefix)
            return null;
        var type = EntityType.FromName($"{parts[3]}.{parts[4]}");
        if (type is null || !Guid.TryParseExact(parts[5], "N", out var id))
            return null;
        return new ParsedSubject(parts[2], type, id, parts[6]);
    }
}

/// <summary>The parts of an event subject.</summary>
public sealed record ParsedSubject(string Enterprise, EntityType Type, Guid Id, string EventName);
