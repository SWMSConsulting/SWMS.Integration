namespace Swms.Integration.Contracts;

/// <summary>
/// Payload of the order events (<c>evt.v1.swms.sales.order.{id}.created|released|billed|closed|cancelled</c>) and
/// the order's state in the unified namespace.
/// </summary>
public sealed record SalesOrderV1
{
    public required Guid OrderId { get; init; }
    public required string OrderNumber { get; init; }
    /// <summary>pending, confirmed, processing, partiallyFulfilled, fulfilled, completed, cancelled.</summary>
    public required string Status { get; init; }
    public Guid? QuotationId { get; init; }
    public string? QuotationNumber { get; init; }
    public Guid? CustomerId { get; init; }
    public string Currency { get; init; } = "EUR";
    public decimal NetAmount { get; init; }
    public decimal GrossAmount { get; init; }
    /// <summary>Net amount billed so far (issued, not cancelled invoices).</summary>
    public decimal InvoicedNetAmount { get; init; }
    public DateTimeOffset ChangedAt { get; init; }
    /// <summary>Notes for the receiver, e.g. deviations found when the order was created from a quotation.</summary>
    public IReadOnlyList<string> Remarks { get; init; } = [];
}
