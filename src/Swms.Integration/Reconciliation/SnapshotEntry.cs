using System.Text.Json;
using Swms.Integration.Contracts;
using Swms.Integration.Sync;

namespace Swms.Integration.Reconciliation;

/// <summary>The full state of one object as one system published it (a <c>snapshot</c> message).</summary>
public sealed record SnapshotEntry(
    string System,
    EntityType Type,
    Guid Id,
    IReadOnlyDictionary<string, JsonElement> Fields,
    DateTimeOffset ChangedAt,
    IReadOnlyDictionary<string, DateTimeOffset>? FieldTimes)
{
    /// <summary>A snapshot message as an entry; null when it is not a snapshot.</summary>
    public static SnapshotEntry? From(EntityChangeV1 change)
    {
        if (change.Kind != EventNames.Snapshot || EntityType.FromName(change.EntityType) is not { } type)
            return null;
        return new SnapshotEntry(change.Source, type, change.Id, change.Fields, change.ChangedAt, change.FieldTimes);
    }

    /// <summary>Whether this system keeps the field at all (it sends every field it keeps, empty ones as null).</summary>
    public bool Has(string field) => Fields.ContainsKey(field);

    /// <summary>The field as text (null when missing or empty).</summary>
    public string? Text(string field)
    {
        if (!Fields.TryGetValue(field, out var value) || FieldCodec.IsNull(value))
            return null;
        var text = value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText();
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    /// <summary>When the field got its value, if the system knows it.</summary>
    public DateTimeOffset? TimeOf(string field) =>
        FieldTimes is not null && FieldTimes.TryGetValue(field, out var time) ? time : null;

    /// <summary>A short label for reports (name or article number).</summary>
    public string Label =>
        Type == EntityType.Contact
            ? string.Join(" ", new[] { Text(ContactV1.Fields.FirstName), Text(ContactV1.Fields.LastName) }.Where(s => s is not null))
            : Type == EntityType.Product
                ? string.Join(" · ", new[] { Text(ProductV1.Fields.ArticleNumber), Text(ProductV1.Fields.Name) }.Where(s => s is not null))
                : Text(CustomerV1.Fields.Name) ?? Id.ToString("N");
}
