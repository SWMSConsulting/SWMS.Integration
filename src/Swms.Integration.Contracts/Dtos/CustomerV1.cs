namespace Swms.Integration.Contracts;

/// <summary>
/// Canonical customer (company account). The union of the fields of all systems; every system keeps a subset and
/// ignores the rest. Field names (<see cref="Fields"/>) are used in <see cref="EntityChangeV1.Fields"/>.
/// </summary>
public sealed record CustomerV1
{
    public string? Name { get; init; }
    public string? Street { get; init; }
    public string? PostalCode { get; init; }
    public string? City { get; init; }
    public string? State { get; init; }
    /// <summary>ISO 3166-1 alpha-2, e.g. <c>DE</c>.</summary>
    public string? Country { get; init; }
    /// <summary>German country name, e.g. <c>Deutschland</c>. Always sent together with <see cref="Country"/>: senders
    /// may set either one, the library completes the other (the code wins when they contradict).</summary>
    public string? CountryName { get; init; }
    public string? Email { get; init; }
    public string? Phone { get; init; }
    public string? Website { get; init; }
    /// <summary>VAT identification number (USt-IdNr.).</summary>
    public string? VatId { get; init; }
    /// <summary>Tax number (Steuernummer).</summary>
    public string? TaxNumber { get; init; }
    /// <summary>Customer number; assigned by invoicing.</summary>
    public string? CustomerNumber { get; init; }
    /// <summary>Leitweg-ID for e-invoices to public authorities.</summary>
    public string? LeitwegId { get; init; }
    public string? Iban { get; init; }
    public string? Bic { get; init; }
    public string? BankName { get; init; }
    public int? PaymentTermDays { get; init; }
    public string? Industry { get; init; }
    public bool? IsActive { get; init; }

    public static class Fields
    {
        public const string Name = "name";
        public const string Street = "street";
        public const string PostalCode = "postalCode";
        public const string City = "city";
        public const string State = "state";
        public const string Country = "country";
        public const string CountryName = "countryName";
        public const string Email = "email";
        public const string Phone = "phone";
        public const string Website = "website";
        public const string VatId = "vatId";
        public const string TaxNumber = "taxNumber";
        public const string CustomerNumber = "customerNumber";
        public const string LeitwegId = "leitwegId";
        public const string Iban = "iban";
        public const string Bic = "bic";
        public const string BankName = "bankName";
        public const string PaymentTermDays = "paymentTermDays";
        public const string Industry = "industry";
        public const string IsActive = "isActive";
    }
}
