using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Swms.Integration.Contracts;

namespace Swms.Integration.Sync;

/// <summary>
/// Canonical form and hash of field values, so the same value compares equal in every system: strings are trimmed
/// and an empty string is the same as null (EF and XPO store "no value" differently), numbers lose trailing zeros.
/// </summary>
public static class FieldCodec
{
    private static readonly JsonElement NullElement = JsonDocument.Parse("null").RootElement.Clone();

    /// <summary>A JSON null.</summary>
    public static JsonElement Null => NullElement;

    /// <summary>A CLR value in canonical form.</summary>
    public static JsonElement FromValue(object? value) => Normalize(IntegrationJson.ToElement(value));

    /// <summary>The canonical form of a JSON value.</summary>
    public static JsonElement Normalize(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Undefined:
            case JsonValueKind.Null:
                return NullElement;
            case JsonValueKind.String:
                var text = value.GetString()?.Trim();
                return string.IsNullOrEmpty(text) ? NullElement : IntegrationJson.ToElement(text);
            case JsonValueKind.Number when value.TryGetDecimal(out var number):
                return JsonDocument.Parse(Canonical(number)).RootElement.Clone();
            default:
                return value.Clone();
        }
    }

    /// <summary>SHA-256 (hex, first 32 chars) of the canonical value.</summary>
    public static string Hash(JsonElement value)
    {
        var text = Normalize(value).GetRawText();
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..32];
    }

    public static bool IsNull(JsonElement value) => Normalize(value).ValueKind == JsonValueKind.Null;

    private static string Canonical(decimal number) =>
        (number / 1.000000000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);
}

/// <summary>Reading canonical JSON field values into CLR values, for the setters of a <see cref="SyncFieldMap{TEntity}"/>.</summary>
public static class FieldValue
{
    public static string? AsString(this JsonElement value) => FieldCodec.Normalize(value) is { ValueKind: JsonValueKind.String } s
        ? s.GetString()
        : FieldCodec.IsNull(value) ? null : value.GetRawText();

    /// <summary>The string, or <paramref name="empty"/> when cleared (for non-nullable columns).</summary>
    public static string AsString(this JsonElement value, string empty) => value.AsString() ?? empty;

    public static decimal? AsDecimal(this JsonElement value) => FieldCodec.Normalize(value) switch
    {
        { ValueKind: JsonValueKind.Number } n => n.GetDecimal(),
        { ValueKind: JsonValueKind.String } s when decimal.TryParse(s.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) => d,
        _ => null,
    };

    public static int? AsInt(this JsonElement value) => value.AsDecimal() is { } d ? (int)Math.Round(d) : null;

    public static bool? AsBool(this JsonElement value) => FieldCodec.Normalize(value) switch
    {
        { ValueKind: JsonValueKind.True } => true,
        { ValueKind: JsonValueKind.False } => false,
        _ => null,
    };

    public static Guid? AsGuid(this JsonElement value) => Guid.TryParse(value.AsString(), out var id) ? id : null;
}
