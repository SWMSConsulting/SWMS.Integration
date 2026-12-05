using Swms.Integration.Contracts;
using Swms.Integration.Sync;

namespace Swms.Integration.Reconciliation;

/// <summary>
/// Matches the snapshots of two systems (dry run of the initial reconciliation, changes nothing). Rules, in order;
/// a rule matches only when the key is unique on both sides, otherwise the record is listed as ambiguous:
/// <list type="bullet">
/// <item>Customers: same global id (already linked); same VAT ID (sure); same normalized name and postal code, or
/// name and city (likely); same normalized name, or same company e-mail domain and city (possible).</item>
/// <item>Contacts, within matched customers: same id; same e-mail address (sure); same first and last name (likely).
/// Contacts of customers without a match go with their customer.</item>
/// <item>Products: same id; same article number (sure); same normalized name (likely).</item>
/// </list>
/// </summary>
public static class Matcher
{
    private sealed record Rule(string Name, MatchQuality Quality, Func<SnapshotEntry, string?> Key);

    private static readonly Rule[] CustomerRules =
    [
        new("USt-IdNr.", MatchQuality.Sure, e => Normalize.VatId(e.Text(CustomerV1.Fields.VatId))),
        new("Name + PLZ", MatchQuality.Likely, e =>
            Normalize.CompanyName(e.Text(CustomerV1.Fields.Name)) is { } name && Normalize.PostalCode(e.Text(CustomerV1.Fields.PostalCode)) is { } zip
                ? $"{name}|{zip}" : null),
        new("Name + Ort", MatchQuality.Likely, e =>
            Normalize.CompanyName(e.Text(CustomerV1.Fields.Name)) is { } name && Normalize.Name(e.Text(CustomerV1.Fields.City)) is { } city
                ? $"{name}|{city}" : null),
        new("Name", MatchQuality.Possible, e => Normalize.CompanyName(e.Text(CustomerV1.Fields.Name))),
        new("E-Mail-Domain + Ort", MatchQuality.Possible, e =>
            Normalize.CompanyDomain(e.Text(CustomerV1.Fields.Email)) is { } domain && Normalize.Name(e.Text(CustomerV1.Fields.City)) is { } city
                ? $"{domain}|{city}" : null),
    ];

    private static readonly Rule[] ContactRules =
    [
        new("E-Mail", MatchQuality.Sure, e => Normalize.Email(e.Text(ContactV1.Fields.Email))),
        new("Vor- und Nachname", MatchQuality.Likely, e =>
            Normalize.Name(e.Text(ContactV1.Fields.LastName)) is { } last
                ? $"{Normalize.Name(e.Text(ContactV1.Fields.FirstName))}|{last}" : null),
    ];

    private static readonly Rule[] ProductRules =
    [
        new("Artikelnummer", MatchQuality.Sure, e => Normalize.ArticleNumber(e.Text(ProductV1.Fields.ArticleNumber))),
        new("Name", MatchQuality.Likely, e => Normalize.Name(e.Text(ProductV1.Fields.Name))),
    ];

    /// <summary>Fields compared per type; references (a contact's customer) are compared through the match itself.</summary>
    // the country name follows from the code (FieldMediator); comparing both would show one difference twice
    private static readonly HashSet<string> NotCompared = new(StringComparer.Ordinal) { ContactV1.Fields.CustomerId, CustomerV1.Fields.CountryName };

    /// <summary>Matches the snapshots of <paramref name="systemA"/> and <paramref name="systemB"/> in
    /// <paramref name="snapshots"/>; <paramref name="preferred"/> (default: B) is the system whose value is proposed
    /// when change times do not decide, and whose id is kept.</summary>
    public static MatchReport Match(IEnumerable<SnapshotEntry> snapshots, string systemA, string systemB, string? preferred = null)
    {
        var report = new MatchReport { SystemA = systemA, SystemB = systemB, PreferredSystem = preferred ?? systemB };
        var all = snapshots.ToList();
        List<SnapshotEntry> Of(string system, EntityType type) =>
            all.Where(e => e.System == system && e.Type == type).GroupBy(e => e.Id).Select(g => g.Last()).ToList();
        report.Ignored = all.Count(e => (e.System != systemA && e.System != systemB)
                                        || (e.Type != EntityType.Customer && e.Type != EntityType.Contact && e.Type != EntityType.Product));

        // customers
        var customersA = Of(systemA, EntityType.Customer);
        var customersB = Of(systemB, EntityType.Customer);
        MatchSet(report, EntityType.Customer, customersA, customersB, CustomerRules);

        // contacts: within matched customers; contacts of unmatched customers are created with them
        var contactsA = Of(systemA, EntityType.Contact);
        var contactsB = Of(systemB, EntityType.Contact);
        var customerPairs = report.PairsOf(EntityType.Customer).ToList();
        var pairedA = new HashSet<Guid>();
        var pairedB = new HashSet<Guid>();
        foreach (var customer in customerPairs)
        {
            var a = contactsA.Where(c => CustomerOf(c) == customer.A.Id).ToList();
            var b = contactsB.Where(c => CustomerOf(c) == customer.B.Id).ToList();
            MatchSet(report, EntityType.Contact, a, b, ContactRules);
            pairedA.UnionWith(a.Select(c => c.Id));
            pairedB.UnionWith(b.Select(c => c.Id));
        }
        report.OnlyA.AddRange(contactsA.Where(c => !pairedA.Contains(c.Id)));
        report.OnlyB.AddRange(contactsB.Where(c => !pairedB.Contains(c.Id)));

        // products
        MatchSet(report, EntityType.Product, Of(systemA, EntityType.Product), Of(systemB, EntityType.Product), ProductRules);
        return report;
    }

    private static Guid? CustomerOf(SnapshotEntry contact) =>
        Guid.TryParse(contact.Text(ContactV1.Fields.CustomerId), out var id) ? id : null;

    private static void MatchSet(MatchReport report, EntityType type, List<SnapshotEntry> a, List<SnapshotEntry> b, Rule[] rules)
    {
        var openA = a.ToList();
        var openB = b.ToList();

        // already linked
        foreach (var left in openA.ToList())
        {
            if (openB.FirstOrDefault(r => r.Id == left.Id) is not { } right)
                continue;
            report.Pairs.Add(Pair(report, type, left, right, MatchQuality.Linked, "gleiche ID"));
            openA.Remove(left);
            openB.Remove(right);
        }

        var ambiguous = new HashSet<SnapshotEntry>();
        foreach (var rule in rules)
        {
            var keysA = openA.Select(e => (Entry: e, Key: rule.Key(e))).Where(x => x.Key is not null).GroupBy(x => x.Key!)
                .ToDictionary(g => g.Key, g => g.Select(x => x.Entry).ToList(), StringComparer.Ordinal);
            var keysB = openB.Select(e => (Entry: e, Key: rule.Key(e))).Where(x => x.Key is not null).GroupBy(x => x.Key!)
                .ToDictionary(g => g.Key, g => g.Select(x => x.Entry).ToList(), StringComparer.Ordinal);
            foreach (var (key, left) in keysA)
            {
                if (!keysB.TryGetValue(key, out var right))
                    continue;
                if (left.Count == 1 && right.Count == 1)
                {
                    report.Pairs.Add(Pair(report, type, left[0], right[0], rule.Quality, rule.Name));
                    openA.Remove(left[0]);
                    openB.Remove(right[0]);
                    ambiguous.Remove(left[0]);
                    ambiguous.Remove(right[0]);
                    continue;
                }
                // several candidates: list each record once, with the first rule that found them
                foreach (var entry in left.Where(ambiguous.Add))
                    report.Ambiguities.Add(new Ambiguity(type, entry, rule.Name, right));
                foreach (var entry in right.Where(ambiguous.Add))
                    report.Ambiguities.Add(new Ambiguity(type, entry, rule.Name, left));
            }
        }

        report.OnlyA.AddRange(openA.Where(e => !ambiguous.Contains(e)));
        report.OnlyB.AddRange(openB.Where(e => !ambiguous.Contains(e)));
        // ambiguous records stay unmatched until decided; they are listed under Ambiguities only
        report.Ambiguities.RemoveAll(x => x.Type == type && !openA.Contains(x.Entry) && !openB.Contains(x.Entry));
    }

    private static MatchPair Pair(MatchReport report, EntityType type, SnapshotEntry a, SnapshotEntry b, MatchQuality quality, string rule)
    {
        var keep = report.PreferredSystem == a.System ? a.Id : b.Id;
        return new MatchPair(type, a, b, quality, rule, keep, Differences(report, a, b));
    }

    /// <summary>The fields both systems keep whose values differ, with the proposed value.</summary>
    public static IReadOnlyList<FieldDifference> Differences(MatchReport report, SnapshotEntry a, SnapshotEntry b)
    {
        var result = new List<FieldDifference>();
        foreach (var field in a.Fields.Keys.Where(b.Has).Where(f => !NotCompared.Contains(f)).OrderBy(f => f, StringComparer.Ordinal))
        {
            var valueA = a.Fields[field];
            var valueB = b.Fields[field];
            if (FieldCodec.Hash(valueA) == FieldCodec.Hash(valueB))
                continue;
            var textA = a.Text(field);
            var textB = b.Text(field);
            var timeA = Known(a.TimeOf(field));
            var timeB = Known(b.TimeOf(field));
            DifferenceKind kind;
            string proposed;
            var review = false;
            if (textA is null)
            {
                kind = DifferenceKind.OnlyB;
                proposed = b.System;
            }
            else if (textB is null)
            {
                kind = DifferenceKind.OnlyA;
                proposed = a.System;
            }
            else
            {
                kind = DifferenceKind.Conflict;
                if (timeA is not null && timeB is not null && timeA != timeB)
                    proposed = timeA > timeB ? a.System : b.System;
                else if (timeA is not null && timeB is null)
                    proposed = a.System;
                else if (timeB is not null && timeA is null)
                    proposed = b.System;
                else
                {
                    proposed = report.PreferredSystem;
                    review = true;
                }
            }
            result.Add(new FieldDifference(field, kind, textA, textB, timeA, timeB, proposed, review));
        }
        return result;
    }

    /// <summary>Stamps of the initial snapshot carry no real change time (Unix epoch): treat them as unknown.</summary>
    private static DateTimeOffset? Known(DateTimeOffset? time) => time is { } t && t > DateTimeOffset.UnixEpoch ? t : null;
}
