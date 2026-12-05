using System.Net;
using System.Text;
using Swms.Integration.Contracts;
using Swms.Integration.Reconciliation;

namespace Swms.Integration.Cli;

/// <summary>The dry-run report as a self-contained HTML page (German, for review before the reconciliation is applied).</summary>
internal static class ReportHtml
{
    private static readonly Dictionary<string, string> TypeNames = new()
    {
        [EntityType.Customer.Name] = "Kunden", [EntityType.Contact.Name] = "Ansprechpartner", [EntityType.Product.Name] = "Produkte",
    };

    private static readonly Dictionary<string, string> FieldNames = new(StringComparer.Ordinal)
    {
        ["name"] = "Name", ["street"] = "Straße", ["postalCode"] = "PLZ", ["city"] = "Ort", ["state"] = "Bundesland",
        ["country"] = "Land", ["email"] = "E-Mail", ["phone"] = "Telefon", ["mobile"] = "Mobil", ["website"] = "Website",
        ["vatId"] = "USt-IdNr.", ["taxNumber"] = "Steuernummer", ["customerNumber"] = "Kundennummer", ["leitwegId"] = "Leitweg-ID",
        ["iban"] = "IBAN", ["bic"] = "BIC", ["bankName"] = "Bank", ["paymentTermDays"] = "Zahlungsziel (Tage)",
        ["industry"] = "Branche", ["isActive"] = "Aktiv", ["salutation"] = "Anrede", ["firstName"] = "Vorname",
        ["lastName"] = "Nachname", ["jobTitle"] = "Funktion", ["department"] = "Abteilung", ["articleNumber"] = "Artikelnummer",
        ["description"] = "Beschreibung", ["price"] = "Preis", ["currency"] = "Währung", ["unit"] = "Einheit",
        ["taxRate"] = "Steuersatz", ["vatCategory"] = "Steuerkategorie", ["category"] = "Kategorie", ["productType"] = "Produkttyp",
    };

    private static readonly Dictionary<MatchQuality, (string Text, string Css)> Qualities = new()
    {
        [MatchQuality.Linked] = ("verknüpft", "linked"), [MatchQuality.Sure] = ("sicher", "sure"),
        [MatchQuality.Likely] = ("wahrscheinlich", "likely"), [MatchQuality.Possible] = ("möglich", "possible"),
    };

    private static readonly EntityType[] Types = [EntityType.Customer, EntityType.Contact, EntityType.Product];

    public static IEnumerable<string> Summary(MatchReport report)
    {
        foreach (var type in Types)
        {
            var pairs = report.PairsOf(type).ToList();
            yield return $"{TypeNames[type.Name],-16} " +
                         string.Join("  ", Qualities.Select(q => $"{q.Value.Text}={pairs.Count(p => p.Quality == q.Key)}")) +
                         $"  mehrdeutig={report.Ambiguities.Count(a => a.Type == type)}" +
                         $"  nur {report.SystemA}={report.OnlyA.Count(e => e.Type == type)}" +
                         $"  nur {report.SystemB}={report.OnlyB.Count(e => e.Type == type)}" +
                         $"  Feldkonflikte={pairs.Sum(p => p.Differences.Count(d => d.Kind == DifferenceKind.Conflict))}";
        }
    }

    public static string Render(MatchReport report)
    {
        var a = report.SystemA.ToUpperInvariant();
        var b = report.SystemB.ToUpperInvariant();
        var html = new StringBuilder();
        html.Append($$"""
            <!DOCTYPE html>
            <html lang="de"><head><meta charset="utf-8"><title>Abgleich-Probelauf {{a}} ↔ {{b}}</title>
            <style>
            body{font-family:-apple-system,Segoe UI,Roboto,sans-serif;margin:2rem;color:#1d1d1f;max-width:1400px}
            h1{font-size:1.5rem}h2{font-size:1.2rem;margin-top:2.5rem;border-bottom:1px solid #ddd;padding-bottom:.3rem}
            h3{font-size:1rem;margin-top:1.5rem}
            table{border-collapse:collapse;width:100%;font-size:.85rem;margin:.5rem 0}
            th,td{border:1px solid #e0e0e0;padding:.35rem .5rem;text-align:left;vertical-align:top}
            th{background:#f5f5f7}td.n{text-align:right}
            .badge{display:inline-block;padding:.05rem .45rem;border-radius:.6rem;font-size:.75rem;white-space:nowrap}
            .linked{background:#e8eefc}.sure{background:#dff3e3}.likely{background:#fff1cc}.possible{background:#fde2d8}
            .diff{margin:0;padding-left:1rem}.diff li{margin:.1rem 0}
            .win{font-weight:600}.review{color:#b3261e}.muted{color:#6e6e73}
            .note{background:#f5f5f7;padding:.75rem 1rem;border-radius:.4rem;font-size:.9rem}
            </style></head><body>
            <h1>Abgleich-Probelauf {{a}} ↔ {{b}}</h1>
            <p class="muted">Erstellt {{report.CreatedAt.ToLocalTime():dd.MM.yyyy HH:mm}} · ändert nichts · bevorzugtes System bei unbekannter Änderungszeit: {{report.PreferredSystem.ToUpperInvariant()}}</p>
            <div class="note">
            <b>So liest du den Bericht:</b> <b>verknüpft</b> = beide Systeme kennen den Datensatz schon unter derselben ID.
            <b>sicher</b> (gleiche USt-IdNr., Artikelnummer oder E-Mail) wird beim Anwenden verknüpft.
            <b>wahrscheinlich</b> und <b>möglich</b> sind Vorschläge, die du bestätigst oder ablehnst.
            „Nur in …“ wird im jeweils anderen System angelegt. Bei Feldunterschieden ist der vorgeschlagene Wert <b>fett</b>;
            <span class="review">rot</span> heißt: keine Änderungszeit bekannt, bitte prüfen.
            </div>
            """);

        html.Append("<h2>Übersicht</h2><table><tr><th></th>");
        foreach (var q in Qualities.Values)
            html.Append($"<th><span class=\"badge {q.Css}\">{q.Text}</span></th>");
        html.Append($"<th>mehrdeutig</th><th>nur in {a}</th><th>nur in {b}</th><th>Feldkonflikte</th><th>leere Felder gefüllt</th></tr>");
        foreach (var type in Types)
        {
            var pairs = report.PairsOf(type).ToList();
            html.Append($"<tr><th>{TypeNames[type.Name]}</th>");
            foreach (var q in Qualities.Keys)
                html.Append($"<td class=\"n\">{pairs.Count(p => p.Quality == q)}</td>");
            html.Append($"<td class=\"n\">{report.Ambiguities.Count(x => x.Type == type)}</td>")
                .Append($"<td class=\"n\">{report.OnlyA.Count(e => e.Type == type)}</td>")
                .Append($"<td class=\"n\">{report.OnlyB.Count(e => e.Type == type)}</td>")
                .Append($"<td class=\"n\">{pairs.Sum(p => p.Differences.Count(d => d.Kind == DifferenceKind.Conflict))}</td>")
                .Append($"<td class=\"n\">{pairs.Sum(p => p.Differences.Count(d => d.Kind != DifferenceKind.Conflict))}</td></tr>");
        }
        html.Append("</table>");

        foreach (var type in Types)
        {
            html.Append($"<h2>{TypeNames[type.Name]}</h2>");
            var pairs = report.PairsOf(type).OrderBy(p => p.Quality).ThenBy(p => p.A.Label, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (pairs.Count > 0)
            {
                html.Append($"<h3>Zuordnungen ({pairs.Count})</h3><table><tr><th>Stufe</th><th>Regel</th><th>{a}</th><th>{b}</th><th>Unterschiede ({a} | {b})</th></tr>");
                foreach (var pair in pairs)
                {
                    var q = Qualities[pair.Quality];
                    html.Append($"<tr><td><span class=\"badge {q.Css}\">{q.Text}</span></td><td>{E(pair.Rule)}</td>")
                        .Append($"<td>{Describe(pair.A)}</td><td>{Describe(pair.B)}</td><td>");
                    if (pair.Differences.Count == 0)
                        html.Append("<span class=\"muted\">keine</span>");
                    else
                    {
                        html.Append("<ul class=\"diff\">");
                        foreach (var d in pair.Differences)
                        {
                            var winA = d.Proposed == pair.A.System;
                            var cls = d.NeedsReview ? " review" : "";
                            html.Append($"<li class=\"{cls.Trim()}\">{E(Field(d.Field))}: ")
                                .Append($"<span class=\"{(winA ? "win" : "")}\">{Value(d.ValueA)}</span> | ")
                                .Append($"<span class=\"{(winA ? "" : "win")}\">{Value(d.ValueB)}</span></li>");
                        }
                        html.Append("</ul>");
                    }
                    html.Append("</td></tr>");
                }
                html.Append("</table>");
            }

            var ambiguities = report.Ambiguities.Where(x => x.Type == type).ToList();
            if (ambiguities.Count > 0)
            {
                html.Append($"<h3>Mehrdeutig ({ambiguities.Count}): nicht zugeordnet, bitte entscheiden</h3><table><tr><th>System</th><th>Datensatz</th><th>Regel</th><th>Kandidaten im anderen System</th></tr>");
                foreach (var x in ambiguities)
                    html.Append($"<tr><td>{x.Entry.System.ToUpperInvariant()}</td><td>{Describe(x.Entry)}</td><td>{E(x.Rule)}</td><td>")
                        .Append(string.Join("<br>", x.Candidates.Select(Describe))).Append("</td></tr>");
                html.Append("</table>");
            }

            Only(html, report.OnlyA.Where(e => e.Type == type).ToList(), a, b);
            Only(html, report.OnlyB.Where(e => e.Type == type).ToList(), b, a);
        }

        if (report.Ignored > 0)
            html.Append($"<p class=\"muted\">{report.Ignored} Snapshots anderer Systeme oder Typen nicht verglichen.</p>");
        html.Append("</body></html>");
        return html.ToString();
    }

    private static void Only(StringBuilder html, List<SnapshotEntry> entries, string system, string other)
    {
        if (entries.Count == 0)
            return;
        html.Append($"<h3>Nur in {system} ({entries.Count}): wird in {other} angelegt</h3><table><tr><th>Datensatz</th></tr>");
        foreach (var e in entries.OrderBy(e => e.Label, StringComparer.CurrentCultureIgnoreCase))
            html.Append($"<tr><td>{Describe(e)}</td></tr>");
        html.Append("</table>");
    }

    private static string Describe(SnapshotEntry e)
    {
        var details = new List<string>();
        void Add(string field)
        {
            if (e.Text(field) is { } value)
                details.Add(E(value));
        }
        if (e.Type == EntityType.Customer)
        {
            Add(CustomerV1.Fields.CustomerNumber);
            Add(CustomerV1.Fields.VatId);
            var place = string.Join(" ", new[] { e.Text(CustomerV1.Fields.PostalCode), e.Text(CustomerV1.Fields.City) }.Where(s => s is not null));
            if (place.Length > 0)
                details.Add(E(place));
            Add(CustomerV1.Fields.Email);
        }
        else if (e.Type == EntityType.Contact)
        {
            Add(ContactV1.Fields.Email);
            Add(ContactV1.Fields.JobTitle);
        }
        else
        {
            Add(ProductV1.Fields.Price);
            Add(ProductV1.Fields.Unit);
        }
        if (e.Text("isActive") == "false")
            details.Add("inaktiv");
        return $"<b>{E(e.Label)}</b>" + (details.Count > 0 ? $"<br><span class=\"muted\">{string.Join(" · ", details)}</span>" : "");
    }

    private static string Field(string name) => FieldNames.TryGetValue(name, out var caption) ? caption : name;

    private static string Value(string? value) => value is null ? "<span class=\"muted\">(leer)</span>" : E(value);

    private static string E(string value) => WebUtility.HtmlEncode(value);
}
