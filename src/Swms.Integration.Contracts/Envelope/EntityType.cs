namespace Swms.Integration.Contracts;

/// <summary>
/// A business object type on the bus: its domain and entity name, as used in subjects
/// (<c>evt.v1.swms.&lt;domain&gt;.&lt;entity&gt;…</c>) and in the unified namespace.
/// </summary>
public sealed record EntityType(string Domain, string Entity)
{
    /// <summary>Customer (company account). Master data, changeable in every system that keeps customers.</summary>
    public static readonly EntityType Customer = new("party", "customer");

    /// <summary>Contact person of a customer. Master data.</summary>
    public static readonly EntityType Contact = new("party", "contact");

    /// <summary>Product or service. Master data.</summary>
    public static readonly EntityType Product = new("catalog", "product");

    /// <summary>Quotation. Owned by the CRM.</summary>
    public static readonly EntityType Quotation = new("sales", "quotation");

    /// <summary>Sales order. Owned by invoicing (INV).</summary>
    public static readonly EntityType SalesOrder = new("sales", "order");

    /// <summary>Invoice. Owned by invoicing (INV).</summary>
    public static readonly EntityType Invoice = new("billing", "invoice");

    /// <summary>All known types, e.g. for parsing a subject.</summary>
    public static IReadOnlyList<EntityType> All { get; } = [Customer, Contact, Product, Quotation, SalesOrder, Invoice];

    /// <summary><c>party.customer</c>.</summary>
    public string Name => $"{Domain}.{Entity}";

    public override string ToString() => Name;

    /// <summary>Finds a type by its name (<c>party.customer</c>), or null.</summary>
    public static EntityType? FromName(string name) => All.FirstOrDefault(t => t.Name == name);
}
