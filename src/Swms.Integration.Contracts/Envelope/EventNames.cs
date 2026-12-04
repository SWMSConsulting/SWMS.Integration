namespace Swms.Integration.Contracts;

/// <summary>The last subject token of an event: what happened to the object.</summary>
public static class EventNames
{
    /// <summary>Master data object created; the payload carries all fields the source knows.</summary>
    public const string Created = "created";

    /// <summary>Master data object changed; the payload carries only the changed fields (patch).</summary>
    public const string Changed = "changed";

    /// <summary>Object deleted in the source (tombstone).</summary>
    public const string Deleted = "deleted";

    /// <summary>A deleted object was restored; the payload carries all fields.</summary>
    public const string Restored = "restored";

    /// <summary>Personal data must be erased (GDPR art. 17); systems anonymize the personal fields.</summary>
    public const string Erased = "erased";

    /// <summary>Full state of an object, sent during the initial reconciliation (stream SNAPSHOT).</summary>
    public const string Snapshot = "snapshot";

    /// <summary>Quotation accepted by the customer.</summary>
    public const string Accepted = "accepted";

    /// <summary>Order or invoice released / issued.</summary>
    public const string Released = "released";

    /// <summary>Invoice issued.</summary>
    public const string Issued = "issued";

    /// <summary>Order billed (partially or fully), see the payload.</summary>
    public const string Billed = "billed";

    /// <summary>Order closed.</summary>
    public const string Closed = "closed";

    /// <summary>Order or invoice cancelled.</summary>
    public const string Cancelled = "cancelled";

    /// <summary>Invoice paid (partially or fully), see the payload.</summary>
    public const string Paid = "paid";
}
