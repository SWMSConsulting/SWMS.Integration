using System.Text.Json;
using Swms.Integration.Contracts;

namespace Swms.Integration.Sync;

/// <summary>
/// Completes fields that describe the same fact in two forms, so every system receives the form it keeps, no matter
/// which form the sender keeps. Today: a customer's country as ISO code (<see cref="CustomerV1.Fields.Country"/>) and
/// as German name (<see cref="CustomerV1.Fields.CountryName"/>).
/// <list type="bullet">
/// <item>When one form is present, the other is derived; both carry the same change time and source.</item>
/// <item>When both are present and contradict each other, the code wins (the name is derived from it).</item>
/// <item>A known name or code is written in its canonical form (<c>Germany</c> → <c>DE</c> / <c>Deutschland</c>).</item>
/// </list>
/// Applied when a system reads its entity (<see cref="SyncFieldMap{TEntity}.Read"/>) and when it receives a change
/// (<see cref="SyncEngine.Apply{TEntity}"/>), so senders outside this library may send either form.
/// </summary>
public static class FieldMediator
{
    private static readonly string[] CountryPair = [CustomerV1.Fields.Country, CustomerV1.Fields.CountryName];

    /// <summary>The fields derived from the given mapped fields that the map does not keep itself.</summary>
    public static IReadOnlyCollection<string> Derived(EntityType? type, IEnumerable<string> mapped)
    {
        if (type != EntityType.Customer)
            return [];
        var names = mapped.ToHashSet(StringComparer.Ordinal);
        return names.Overlaps(CountryPair) ? CountryPair.Where(f => !names.Contains(f)).ToArray() : [];
    }

    /// <summary>Completes <paramref name="fields"/> in place; derived fields get the time of their source in
    /// <paramref name="times"/> (when given).</summary>
    public static void Complete(EntityType? type, IDictionary<string, JsonElement> fields, IDictionary<string, DateTimeOffset>? times = null)
    {
        if (type != EntityType.Customer)
            return;
        var hasCode = fields.TryGetValue(CustomerV1.Fields.Country, out var codeValue);
        var hasName = fields.TryGetValue(CustomerV1.Fields.CountryName, out var nameValue);
        if (!hasCode && !hasName)
            return;

        var fromCode = hasCode ? Countries.ToCode(codeValue.AsString()) : null;
        var fromName = hasName ? Countries.ToCode(nameValue.AsString()) : null;
        // the code wins; the name only counts when the code is missing or empty
        var source = fromCode is not null || !hasName || fromName is null ? CustomerV1.Fields.Country : CustomerV1.Fields.CountryName;
        var code = source == CustomerV1.Fields.Country ? fromCode : fromName;
        var name = code is null ? null : Countries.IsKnown(code) ? Countries.GermanName(code) : nameValue.AsString() ?? code;

        fields[CustomerV1.Fields.Country] = FieldCodec.FromValue(code);
        fields[CustomerV1.Fields.CountryName] = FieldCodec.FromValue(name);
        if (times is not null && times.TryGetValue(source, out var time))
            foreach (var field in CountryPair)
                times[field] = time;
    }

    /// <summary>A received change with its derived fields completed (the change itself if nothing is derived).</summary>
    public static EntityChangeV1 Complete(EntityChangeV1 change)
    {
        var type = Contracts.EntityType.FromName(change.EntityType);
        if (type != EntityType.Customer || !change.Fields.Keys.Any(CountryPair.Contains))
            return change;
        var fields = new Dictionary<string, JsonElement>(change.Fields, StringComparer.Ordinal);
        var times = change.FieldTimes is null ? null : new Dictionary<string, DateTimeOffset>(change.FieldTimes, StringComparer.Ordinal);
        Complete(type, fields, times);
        return change with { Fields = fields, FieldTimes = times };
    }
}
