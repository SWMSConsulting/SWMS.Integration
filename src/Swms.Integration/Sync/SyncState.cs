using System.Text.Json;
using Swms.Integration.Contracts;

namespace Swms.Integration.Sync;

/// <summary>When and by whom a field got its current value, and a hash of that value.</summary>
public sealed record FieldStamp(string Hash, DateTimeOffset ChangedAt, string Source)
{
    /// <summary>Whether a change made at <paramref name="time"/> by <paramref name="source"/> is newer than this stamp
    /// (last writer wins; equal times are decided by the ordinal order of the source names).</summary>
    public bool IsOlderThan(DateTimeOffset time, string source) =>
        time > ChangedAt || (time == ChangedAt && string.CompareOrdinal(source, Source) > 0);
}

/// <summary>
/// Synchronization state of one object in one system: its global id, a stamp per synchronized field and the
/// tombstone if it was deleted. Stored by the application next to the object (table IntegrationLink).
/// </summary>
public sealed class SyncState
{
    public Guid GlobalId { get; set; }
    public Dictionary<string, FieldStamp> Fields { get; set; } = new(StringComparer.Ordinal);
    public DateTimeOffset? DeletedAt { get; set; }
    public string? DeletedBy { get; set; }

    public bool IsDeleted => DeletedAt is not null;

    public string ToJson() => JsonSerializer.Serialize(this, IntegrationJson.Options);

    public static SyncState FromJson(string? json, Guid globalId)
    {
        var state = string.IsNullOrWhiteSpace(json) ? new SyncState() : JsonSerializer.Deserialize<SyncState>(json, IntegrationJson.Options) ?? new SyncState();
        state.GlobalId = globalId;
        state.Fields = new Dictionary<string, FieldStamp>(state.Fields, StringComparer.Ordinal);
        return state;
    }
}
