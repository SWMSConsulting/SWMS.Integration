using System.Text.Json;
using Swms.Integration.Contracts;

namespace Swms.Integration.Sync;

/// <summary>
/// The current state of an object in the unified namespace (KV bucket <c>uns</c>): every field with the time and
/// source of its last change, merged from the changes of all systems with the same last-writer-wins rule.
/// New modules and third parties read it instead of asking each system.
/// </summary>
public sealed record UnsDocument
{
    public required string EntityType { get; init; }
    public required Guid Id { get; init; }
    public Dictionary<string, UnsField> Fields { get; init; } = new(StringComparer.Ordinal);
    public DateTimeOffset? DeletedAt { get; init; }
    public string? DeletedBy { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }

    /// <summary>Merges a change into a document (null: none yet). Returns null when nothing changes.</summary>
    public static UnsDocument? Merge(UnsDocument? current, EntityChangeV1 change)
    {
        var doc = current ?? new UnsDocument { EntityType = change.EntityType, Id = change.Id };
        var fields = new Dictionary<string, UnsField>(doc.Fields, StringComparer.Ordinal);
        var deletedAt = doc.DeletedAt;
        var deletedBy = doc.DeletedBy;
        var changed = current is null;

        switch (change.Kind)
        {
            case EventNames.Deleted:
                if (deletedAt is null || change.ChangedAt > deletedAt)
                {
                    deletedAt = change.ChangedAt;
                    deletedBy = change.Source;
                    changed = true;
                }
                break;
            case EventNames.Restored when deletedAt is not null && change.ChangedAt > deletedAt:
                deletedAt = null;
                deletedBy = null;
                changed = true;
                break;
        }

        if (change.Kind != EventNames.Deleted && (deletedAt is null || change.Kind == EventNames.Erased))
        {
            foreach (var (name, value) in change.Fields)
            {
                var time = change.TimeOf(name);
                if (fields.TryGetValue(name, out var existing) &&
                    !new FieldStamp("", existing.ChangedAt, existing.Source).IsOlderThan(time, change.Source))
                    continue;
                fields[name] = new UnsField(FieldCodec.Normalize(value), time, change.Source);
                changed = true;
            }
        }

        if (!changed)
            return null;
        return doc with
        {
            Fields = fields,
            DeletedAt = deletedAt,
            DeletedBy = deletedBy,
            UpdatedAt = change.ChangedAt > doc.UpdatedAt ? change.ChangedAt : doc.UpdatedAt,
        };
    }

    /// <summary>The fields as an <see cref="EntityChangeV1"/> snapshot with their own times (to bootstrap a system).</summary>
    public EntityChangeV1 ToChange(string kind = EventNames.Snapshot) => new()
    {
        EntityType = EntityType,
        Id = Id,
        Kind = kind,
        Source = "uns",
        ChangedAt = UpdatedAt,
        Fields = Fields.ToDictionary(f => f.Key, f => f.Value.Value, StringComparer.Ordinal),
        FieldTimes = Fields.ToDictionary(f => f.Key, f => f.Value.ChangedAt, StringComparer.Ordinal),
    };
}

/// <summary>A field in the unified namespace.</summary>
public sealed record UnsField(JsonElement Value, DateTimeOffset ChangedAt, string Source);
