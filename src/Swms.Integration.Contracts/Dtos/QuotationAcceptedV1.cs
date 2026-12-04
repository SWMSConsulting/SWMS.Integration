namespace Swms.Integration.Contracts;

/// <summary>
/// Payload of <c>evt.v1.swms.sales.quotation.{id}.accepted</c>: the complete quotation as the customer accepted it.
/// Invoicing creates an order from it (at most one per quotation).
/// </summary>
public sealed record QuotationAcceptedV1
{
    public required Guid QuotationId { get; init; }
    public required string QuotationNumber { get; init; }
    public string? Title { get; init; }
    public required DateTimeOffset AcceptedAt { get; init; }

    /// <summary>Global id of the customer, plus its current data so the receiver can create it if needed.</summary>
    public required Guid CustomerId { get; init; }
    public required CustomerV1 Customer { get; init; }
    public Guid? ContactId { get; init; }
    public ContactV1? Contact { get; init; }

    /// <summary>The customer's reference (e.g. purchase order number).</summary>
    public string? CustomerReference { get; init; }
    public string Currency { get; init; } = "EUR";
    public int? PaymentTermDays { get; init; }
    public string? PaymentTerms { get; init; }

    /// <summary>Discount on the whole quotation, in percent or as amount (net).</summary>
    public decimal HeaderDiscountPercent { get; init; }
    public decimal HeaderDiscountAmount { get; init; }

    /// <summary>Totals as calculated by the CRM (non-optional item lines only).</summary>
    public decimal Subtotal { get; init; }
    public decimal NetTotal { get; init; }
    public decimal TaxTotal { get; init; }
    public decimal Total { get; init; }

    public string? SalespersonName { get; init; }
    public string? SalespersonEmail { get; init; }
    public string? Notes { get; init; }

    public IReadOnlyList<QuotationLineV1> Lines { get; init; } = [];
}

/// <summary>A quotation line.</summary>
public sealed record QuotationLineV1
{
    public int LineNumber { get; init; }
    /// <summary><c>item</c>, <c>section</c> or <c>note</c>.</summary>
    public string LineType { get; init; } = QuotationLineTypes.Item;
    /// <summary>Global id of the product, if the line refers to one.</summary>
    public Guid? ProductId { get; init; }
    public string? ArticleNumber { get; init; }
    public string? Name { get; init; }
    public string? Description { get; init; }
    public decimal Quantity { get; init; }
    /// <summary>UN/ECE Rec. 20 unit code, see <see cref="ProductV1.Unit"/>.</summary>
    public string? Unit { get; init; }
    public decimal UnitPrice { get; init; }
    public decimal DiscountPercent { get; init; }
    public decimal DiscountAmount { get; init; }
    public decimal TaxPercent { get; init; }
    /// <summary>Quantity × unit price − line discount.</summary>
    public decimal NetAmount { get; init; }
    /// <summary>Optional lines are not part of the accepted scope.</summary>
    public bool IsOptional { get; init; }
}

public static class QuotationLineTypes
{
    public const string Item = "item";
    public const string Section = "section";
    public const string Note = "note";
}
