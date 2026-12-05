using System.Text.Json;
using Swms.Integration.Contracts;

namespace Swms.Integration.Sync;

/// <summary>
/// Last-writer-wins synchronization of master data, independent of the ORM.
/// <list type="bullet">
/// <item><see cref="Detect"/> runs when the application saves: it compares the entity with the stamps and returns the
/// fields that changed locally (the patch to publish).</item>
/// <item><see cref="Apply{TEntity}"/> runs when a change arrives: it writes the fields that are newer than the local
/// stamps and stamps them with the value read back from the entity, so the next <see cref="Detect"/> finds no change
/// (no echo), even if the system stores the value differently (shorter column, other unit name).</item>
/// </list>
/// </summary>
public static class SyncEngine
{
    /// <summary>The locally changed fields of <paramref name="current"/>; updates the stamps in <paramref name="state"/>.</summary>
    public static Dictionary<string, JsonElement> Detect(
        IReadOnlyDictionary<string, JsonElement> current, SyncState state, DateTimeOffset now, string source)
    {
        var changed = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var (name, value) in current)
        {
            var hash = FieldCodec.Hash(value);
            if (state.Fields.TryGetValue(name, out var stamp) && stamp.Hash == hash)
                continue;
            // a field seen for the first time that is empty is not a change worth sending
            if (stamp is null && FieldCodec.IsNull(value))
            {
                state.Fields[name] = new FieldStamp(hash, now, source);
                continue;
            }
            state.Fields[name] = new FieldStamp(hash, now, source);
            changed[name] = FieldCodec.Normalize(value);
        }
        return changed;
    }

    /// <summary>
    /// Applies a received change to <paramref name="entity"/>. Does not touch the database: the caller saves the
    /// entity and the state in one transaction, and deletes, restores or anonymizes as the result says.
    /// </summary>
    public static ApplyResult Apply<TEntity>(TEntity entity, SyncFieldMap<TEntity> map, EntityChangeV1 change, SyncState state)
    {
        switch (change.Kind)
        {
            case EventNames.Deleted:
                if (state.DeletedAt is { } deletedAt && change.ChangedAt <= deletedAt)
                    return ApplyResult.Ignored("already deleted");
                state.DeletedAt = change.ChangedAt;
                state.DeletedBy = change.Source;
                return new ApplyResult(ApplyAction.Delete, []);
            case EventNames.Restored:
                if (state.DeletedAt is { } removedAt)
                {
                    if (change.ChangedAt <= removedAt)
                        return ApplyResult.Ignored("restore is older than the deletion");
                    state.DeletedAt = null;
                    state.DeletedBy = null;
                    return new ApplyResult(ApplyAction.Restore, ApplyFields(entity, map, change, state));
                }
                break;
            default:
                if (state.IsDeleted)
                    return ApplyResult.Ignored($"deleted at {state.DeletedAt:O} by {state.DeletedBy}; only 'restored' brings it back");
                break;
        }

        var applied = ApplyFields(entity, map, change, state);
        var action = change.Kind == EventNames.Erased ? ApplyAction.Erase : ApplyAction.Update;
        return new ApplyResult(action, applied);
    }

    private static List<string> ApplyFields<TEntity>(TEntity entity, SyncFieldMap<TEntity> map, EntityChangeV1 change, SyncState state)
    {
        change = FieldMediator.Complete(change);
        var applied = new List<string>();
        var taken = new List<(string Name, DateTimeOffset Time)>();
        foreach (var (name, value) in change.Fields)
        {
            var field = map.Find(name);
            if (field is null && !map.Derives(name))
                continue; // a field this system does not keep
            var time = change.TimeOf(name);
            if (state.Fields.TryGetValue(name, out var stamp) && !stamp.IsOlderThan(time, change.Source))
                continue; // the local value is newer
            if (field?.Set is not null && FieldCodec.Hash(FieldCodec.FromValue(field.Get(entity))) != FieldCodec.Hash(value))
            {
                field.Set(entity, FieldCodec.Normalize(value));
                applied.Add(name);
            }
            taken.Add((name, time));
        }
        // stamp what the entity now holds (derived fields included), so saving it is not seen as a local change
        var stored = map.Read(entity);
        foreach (var (name, time) in taken)
            state.Fields[name] = new FieldStamp(FieldCodec.Hash(stored.TryGetValue(name, out var v) ? v : FieldCodec.Null), time, change.Source);
        return applied;
    }
}

/// <summary>What the receiver has to do with the object after <see cref="SyncEngine.Apply{TEntity}"/>.</summary>
public enum ApplyAction
{
    /// <summary>Nothing (see <see cref="ApplyResult.Reason"/>).</summary>
    Ignore,
    /// <summary>Save the changed fields.</summary>
    Update,
    /// <summary>Delete the object if it is unused here, otherwise deactivate it and note the deletion.</summary>
    Delete,
    /// <summary>Undo a deletion or deactivation, then save.</summary>
    Restore,
    /// <summary>Anonymize the personal fields (GDPR), then save.</summary>
    Erase,
}

public sealed record ApplyResult(ApplyAction Action, IReadOnlyList<string> AppliedFields, string? Reason = null)
{
    public static ApplyResult Ignored(string reason) => new(ApplyAction.Ignore, [], reason);
}
