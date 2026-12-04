namespace Swms.Integration.Contracts;

/// <summary>Canonical product or service.</summary>
public sealed record ProductV1
{
    /// <summary>Article number; assigned by invoicing when empty.</summary>
    public string? ArticleNumber { get; init; }
    public string? Name { get; init; }
    public string? Description { get; init; }
    /// <summary>Net list price per unit.</summary>
    public decimal? Price { get; init; }
    /// <summary>ISO 4217, e.g. <c>EUR</c>.</summary>
    public string? Currency { get; init; }
    /// <summary>Unit as UN/ECE Recommendation 20 code (as in ZUGFeRD/XRechnung): C62 piece, HUR hour, DAY day,
    /// MON month, ANN year, LS lump sum, KGM kilogram, MTR metre, …</summary>
    public string? Unit { get; init; }
    /// <summary>VAT rate in percent, e.g. 19.</summary>
    public decimal? TaxRate { get; init; }
    /// <summary>VAT category (<see cref="VatCategories"/>).</summary>
    public string? VatCategory { get; init; }
    public string? Category { get; init; }
    /// <summary><c>service</c> or <c>goods</c>.</summary>
    public string? ProductType { get; init; }
    public bool? IsActive { get; init; }

    public static class Fields
    {
        public const string ArticleNumber = "articleNumber";
        public const string Name = "name";
        public const string Description = "description";
        public const string Price = "price";
        public const string Currency = "currency";
        public const string Unit = "unit";
        public const string TaxRate = "taxRate";
        public const string VatCategory = "vatCategory";
        public const string Category = "category";
        public const string ProductType = "productType";
        public const string IsActive = "isActive";
    }
}

/// <summary>VAT categories (EN 16931 terms).</summary>
public static class VatCategories
{
    public const string Standard = "standard";
    public const string ZeroRated = "zeroRated";
    public const string Exempt = "exempt";
    public const string ReverseCharge = "reverseCharge";
    public const string IntraCommunitySupply = "intraCommunitySupply";
    public const string Export = "export";
}
