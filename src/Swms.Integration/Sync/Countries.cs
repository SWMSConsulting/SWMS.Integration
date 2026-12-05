namespace Swms.Integration.Sync;

/// <summary>
/// Countries on the bus are ISO 3166-1 alpha-2 codes (<c>DE</c>). Systems that keep country names (the CRM:
/// "Deutschland") convert with these helpers: <see cref="ToCode"/> when publishing, <see cref="GermanName"/> when
/// taking a code over. The table covers Europe and the usual trading partners; anything else passes unchanged.
/// </summary>
public static class Countries
{
    private static readonly (string Code, string German, string English)[] Table =
    [
        ("DE", "Deutschland", "Germany"), ("AT", "Österreich", "Austria"), ("CH", "Schweiz", "Switzerland"),
        ("LI", "Liechtenstein", "Liechtenstein"), ("LU", "Luxemburg", "Luxembourg"), ("NL", "Niederlande", "Netherlands"),
        ("BE", "Belgien", "Belgium"), ("FR", "Frankreich", "France"), ("IT", "Italien", "Italy"), ("ES", "Spanien", "Spain"),
        ("PT", "Portugal", "Portugal"), ("DK", "Dänemark", "Denmark"), ("SE", "Schweden", "Sweden"), ("NO", "Norwegen", "Norway"),
        ("FI", "Finnland", "Finland"), ("IS", "Island", "Iceland"), ("IE", "Irland", "Ireland"),
        ("GB", "Vereinigtes Königreich", "United Kingdom"), ("PL", "Polen", "Poland"), ("CZ", "Tschechien", "Czechia"),
        ("SK", "Slowakei", "Slovakia"), ("HU", "Ungarn", "Hungary"), ("SI", "Slowenien", "Slovenia"), ("HR", "Kroatien", "Croatia"),
        ("RO", "Rumänien", "Romania"), ("BG", "Bulgarien", "Bulgaria"), ("GR", "Griechenland", "Greece"), ("CY", "Zypern", "Cyprus"),
        ("MT", "Malta", "Malta"), ("EE", "Estland", "Estonia"), ("LV", "Lettland", "Latvia"), ("LT", "Litauen", "Lithuania"),
        ("TR", "Türkei", "Turkey"), ("UA", "Ukraine", "Ukraine"), ("RS", "Serbien", "Serbia"), ("US", "Vereinigte Staaten", "United States"),
        ("CA", "Kanada", "Canada"), ("CN", "China", "China"), ("JP", "Japan", "Japan"), ("IN", "Indien", "India"),
        ("AE", "Vereinigte Arabische Emirate", "United Arab Emirates"), ("AU", "Australien", "Australia"), ("BR", "Brasilien", "Brazil"),
    ];

    private static readonly Dictionary<string, string> ByName = BuildByName();

    private static Dictionary<string, string> BuildByName()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (code, german, english) in Table)
        {
            map[german] = code;
            map[english] = code;
        }
        // common other spellings
        foreach (var (name, code) in new[]
                 {
                     ("BRD", "DE"), ("Bundesrepublik Deutschland", "DE"), ("Holland", "NL"), ("The Netherlands", "NL"),
                     ("Tschechische Republik", "CZ"), ("Czech Republic", "CZ"), ("Großbritannien", "GB"), ("England", "GB"),
                     ("UK", "GB"), ("USA", "US"), ("Vereinigte Staaten von Amerika", "US"), ("United States of America", "US"),
                 })
            map[name] = code;
        return map;
    }

    /// <summary>The ISO code for a country name or code (<c>Deutschland</c>, <c>Germany</c>, <c>de</c> → <c>DE</c>);
    /// an unknown name is returned trimmed, so nothing is lost.</summary>
    public static string? ToCode(string? nameOrCode)
    {
        if (string.IsNullOrWhiteSpace(nameOrCode))
            return null;
        var value = nameOrCode.Trim();
        if (ByName.TryGetValue(value, out var code))
            return code;
        return value.Length == 2 && value.All(char.IsLetter) ? value.ToUpperInvariant() : value;
    }

    /// <summary>Whether the table knows this ISO code.</summary>
    public static bool IsKnown(string? code) =>
        code is not null && Table.Any(e => string.Equals(e.Code, code.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The German name for an ISO code (<c>AT</c> → <c>Österreich</c>); anything else is returned trimmed.</summary>
    public static string? GermanName(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return null;
        var value = code.Trim();
        foreach (var entry in Table)
            if (string.Equals(entry.Code, value, StringComparison.OrdinalIgnoreCase))
                return entry.German;
        return value;
    }
}
