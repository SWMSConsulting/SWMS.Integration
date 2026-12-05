using Swms.Integration.Contracts;
using System.Text.Json;

namespace Swms.Integration.Sync;

/// <summary>One synchronized field: its canonical name, how to read it from the entity and how to write it.</summary>
/// <param name="Name">Canonical field name (e.g. <c>CustomerV1.Fields.VatId</c>).</param>
/// <param name="Get">Reads the value (any JSON-serializable CLR value).</param>
/// <param name="Set">Writes a canonical value. Null for a field this system publishes but never takes over from
/// others (e.g. a computed value).</param>
public sealed record SyncField<TEntity>(string Name, Func<TEntity, object?> Get, Action<TEntity, JsonElement>? Set);

/// <summary>The fields of an entity type this system synchronizes. Fields not listed are ignored when received.</summary>
/// <remarks>With the entity type given, <see cref="Read"/> also returns the fields <see cref="FieldMediator"/> derives
/// (e.g. the country code for a system that keeps country names), so every system publishes both forms.</remarks>
public sealed class SyncFieldMap<TEntity>(EntityType? type = null)
{
    private readonly List<SyncField<TEntity>> fields = [];

    public IReadOnlyList<SyncField<TEntity>> Fields => fields;

    /// <summary>The entity type, if given: enables <see cref="FieldMediator"/>.</summary>
    public EntityType? Type => type;

    public SyncFieldMap<TEntity> Add(string name, Func<TEntity, object?> get, Action<TEntity, JsonElement>? set)
    {
        if (fields.Any(f => f.Name == name))
            throw new ArgumentException($"Field '{name}' is mapped twice.", nameof(name));
        fields.Add(new SyncField<TEntity>(name, get, set));
        return this;
    }

    public bool Contains(string name) => fields.Any(f => f.Name == name);

    /// <summary>The canonical values of all mapped fields, completed by <see cref="FieldMediator"/>.</summary>
    public Dictionary<string, JsonElement> Read(TEntity entity)
    {
        var values = fields.ToDictionary(f => f.Name, f => FieldCodec.FromValue(f.Get(entity)), StringComparer.Ordinal);
        FieldMediator.Complete(type, values);
        return values;
    }

    /// <summary>Whether <see cref="Read"/> returns this field without the map keeping it (a derived field).</summary>
    public bool Derives(string name) => !Contains(name) && FieldMediator.Derived(type, fields.Select(f => f.Name)).Contains(name);

    internal SyncField<TEntity>? Find(string name) => fields.FirstOrDefault(f => f.Name == name);
}
