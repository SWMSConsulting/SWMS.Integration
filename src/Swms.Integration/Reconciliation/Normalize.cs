using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Swms.Integration.Reconciliation;

/// <summary>Normalized keys for matching records that were entered separately in two systems.</summary>
public static partial class Normalize
{
    private static readonly HashSet<string> LegalForms = new(StringComparer.Ordinal)
    {
        "gmbh", "mbh", "ag", "kg", "kgaa", "ohg", "gbr", "ug", "ek", "ev", "eg", "se", "co", "cokg", "haftungsbeschraenkt",
        "inc", "ltd", "llc", "limited", "corp", "plc", "sa", "sarl", "bv", "nv", "srl", "spa", "ab", "as", "oy", "gesellschaft",
        "mit", "beschraenkter", "haftung", "und", "the",
    };

    private static readonly HashSet<string> FreeMailDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "gmail.com", "googlemail.com", "web.de", "gmx.de", "gmx.net", "t-online.de", "outlook.com", "outlook.de", "hotmail.com",
        "hotmail.de", "live.de", "live.com", "yahoo.com", "yahoo.de", "icloud.com", "me.com", "aol.com", "freenet.de", "posteo.de",
        "mailbox.org", "proton.me", "protonmail.com",
    };

    /// <summary>VAT ID without spaces, dots and dashes, upper case (<c>DE 123.456.789</c> → <c>DE123456789</c>).</summary>
    public static string? VatId(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var key = new string(value.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        return key.Length < 5 ? null : key;
    }

    /// <summary>Company name without legal form, punctuation and case; umlauts spelled out.</summary>
    public static string? CompanyName(string? value)
    {
        var words = Words(value).Where(w => !LegalForms.Contains(w)).ToList();
        return words.Count == 0 ? null : string.Join(" ", words);
    }

    /// <summary>A person's or product's name: lower case, umlauts spelled out, punctuation removed.</summary>
    public static string? Name(string? value)
    {
        var words = Words(value).ToList();
        return words.Count == 0 ? null : string.Join(" ", words);
    }

    /// <summary>Postal code without spaces.</summary>
    public static string? PostalCode(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : new string(value.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    /// <summary>E-mail address in lower case.</summary>
    public static string? Email(string? value) =>
        string.IsNullOrWhiteSpace(value) || !value.Contains('@') ? null : value.Trim().ToLowerInvariant();

    /// <summary>Domain of a company e-mail address; null for free mail providers.</summary>
    public static string? CompanyDomain(string? email)
    {
        var address = Email(email);
        if (address is null)
            return null;
        var domain = address[(address.IndexOf('@') + 1)..];
        return FreeMailDomains.Contains(domain) ? null : domain;
    }

    /// <summary>Article number: trimmed, upper case.</summary>
    public static string? ArticleNumber(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToUpperInvariant();

    private static IEnumerable<string> Words(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            yield break;
        var text = value.ToLowerInvariant()
            .Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue").Replace("ß", "ss")
            .Replace("&", " und ").Replace("+", " und ");
        // other accents: é → e
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                builder.Append(c);
        // "Co. KG", "e.K.", "GmbH & Co. KG": drop the dots so the legal form reads as one word
        var cleaned = NonWord().Replace(builder.ToString().Replace(".", ""), " ");
        foreach (var word in cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            yield return word;
    }

    [GeneratedRegex(@"[^a-z0-9]+")]
    private static partial Regex NonWord();
}
