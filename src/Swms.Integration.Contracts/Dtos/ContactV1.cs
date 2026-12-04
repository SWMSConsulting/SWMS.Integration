namespace Swms.Integration.Contracts;

/// <summary>Canonical contact person of a customer.</summary>
public sealed record ContactV1
{
    /// <summary>Global id of the customer the contact belongs to.</summary>
    public Guid? CustomerId { get; init; }
    public string? Salutation { get; init; }
    public string? FirstName { get; init; }
    public string? LastName { get; init; }
    public string? Email { get; init; }
    public string? Phone { get; init; }
    public string? Mobile { get; init; }
    public string? JobTitle { get; init; }
    public string? Department { get; init; }
    public bool? IsActive { get; init; }

    public static class Fields
    {
        public const string CustomerId = "customerId";
        public const string Salutation = "salutation";
        public const string FirstName = "firstName";
        public const string LastName = "lastName";
        public const string Email = "email";
        public const string Phone = "phone";
        public const string Mobile = "mobile";
        public const string JobTitle = "jobTitle";
        public const string Department = "department";
        public const string IsActive = "isActive";
    }
}
