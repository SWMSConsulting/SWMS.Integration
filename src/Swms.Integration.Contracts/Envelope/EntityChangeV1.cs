using System.Text.Json;

namespace Swms.Integration.Contracts;

/// <summary>
/// Payload of every master data event (<c>created</c>, <c>changed</c>, <c>deleted</c>, <c>restored</c>,
/// <c>erased</c>, <c>snapshot</c>) for customers, contacts and products.
/// </summary>
/// <remarks>
/// <para>Master data can be changed in every system that keeps it. A change carries only the fields that changed
/// (<see cref="Fields"/>, names from the canonical DTOs such as <see cref="CustomerV1.Fields"/>); a JSON
/// <c>null</c> means the field was cleared. Receivers apply the fields they know and ignore the others.</para>
/// <para>Conflicts are resolved per field: the later <see cref="ChangedAt"/> wins, equal times are decided by the
/// ordinal order of <see cref="Source"/>. <see cref="FieldTimes"/> can give a field its own time (snapshots, merges).</para>
/// <para>References to other objects (e.g. a contact's customer) are fields holding the other object's global id.</para>
/// </remarks>
public sealed record EntityChangeV1
{
    /// <summary>Type name, e.g. <c>party.customer</c> (<see cref="Contracts.EntityType.Name"/>).</summary>
    public required string EntityType { get; init; }

    /// <summary>Global id of the object: the id it got in the system that created it first.</summary>
    public required Guid Id { get; init; }

    /// <summary>The event (<see cref="EventNames"/>).</summary>
    public required string Kind { get; init; }

    /// <summary>System that made the change, e.g. <c>crm</c> or <c>inv</c>.</summary>
    public required string Source { get; init; }

    /// <summary>When the change was made (UTC).</summary>
    public required DateTimeOffset ChangedAt { get; init; }

    /// <summary>Changed fields (all known fields for created, restored and snapshot).</summary>
    public IReadOnlyDictionary<string, JsonElement> Fields { get; init; } = new Dictionary<string, JsonElement>();

    /// <summary>Optional per-field change times that differ from <see cref="ChangedAt"/>.</summary>
    public IReadOnlyDictionary<string, DateTimeOffset>? FieldTimes { get; init; }

    /// <summary>The type of this change.</summary>
    public EntityType Type => Contracts.EntityType.FromName(EntityType)
        ?? throw new InvalidOperationException($"Unknown entity type '{EntityType}'.");

    /// <summary>The change time of a field.</summary>
    public DateTimeOffset TimeOf(string field) =>
        FieldTimes is not null && FieldTimes.TryGetValue(field, out var time) ? time : ChangedAt;
}
