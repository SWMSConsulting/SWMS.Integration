using System.Text.Json;

namespace Swms.Integration.Sync;

/// <summary>One synchronized field: its canonical name, how to read it from the entity and how to write it.</summary>
/// <param name="Name">Canonical field name (e.g. <c>CustomerV1.Fields.VatId</c>).</param>
/// <param name="Get">Reads the value (any JSON-serializable CLR value).</param>
/// <param name="Set">Writes a canonical value. Null for a field this system publishes but never takes over from
/// others (e.g. a computed value).</param>
public sealed record SyncField<TEntity>(string Name, Func<TEntity, object?> Get, Action<TEntity, JsonElement>? Set);

/// <summary>The fields of an entity type this system synchronizes. Fields not listed are ignored when received.</summary>
public sealed class SyncFieldMap<TEntity>
{
    private readonly List<SyncField<TEntity>> fields = [];

    public IReadOnlyList<SyncField<TEntity>> Fields => fields;

    public SyncFieldMap<TEntity> Add(string name, Func<TEntity, object?> get, Action<TEntity, JsonElement>? set)
    {
        if (fields.Any(f => f.Name == name))
            throw new ArgumentException($"Field '{name}' is mapped twice.", nameof(name));
        fields.Add(new SyncField<TEntity>(name, get, set));
        return this;
    }

    public bool Contains(string name) => fields.Any(f => f.Name == name);

    /// <summary>The canonical values of all mapped fields.</summary>
    public Dictionary<string, JsonElement> Read(TEntity entity) =>
        fields.ToDictionary(f => f.Name, f => FieldCodec.FromValue(f.Get(entity)), StringComparer.Ordinal);

    internal SyncField<TEntity>? Find(string name) => fields.FirstOrDefault(f => f.Name == name);
}
