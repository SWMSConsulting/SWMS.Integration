using Swms.Integration.Contracts;

namespace Swms.Integration.Reconciliation;

/// <summary>How sure a match is.</summary>
public enum MatchQuality
{
    /// <summary>Already linked: both systems use the same global id.</summary>
    Linked,
    /// <summary>Same VAT ID, article number or e-mail address: linked when the reconciliation is applied.</summary>
    Sure,
    /// <summary>Same normalized name and postal code (contacts: same name): a proposal to confirm.</summary>
    Likely,
    /// <summary>Weaker evidence (same name only, same company e-mail domain and city): a proposal to check.</summary>
    Possible,
}

/// <summary>What differs between the two records of a match.</summary>
public enum DifferenceKind
{
    /// <summary>Both have a value, and the values differ.</summary>
    Conflict,
    /// <summary>Only <see cref="MatchPair.A"/> has a value: it fills the empty field of B.</summary>
    OnlyA,
    /// <summary>Only <see cref="MatchPair.B"/> has a value: it fills the empty field of A.</summary>
    OnlyB,
}

/// <summary>One field that differs, with the proposed value. <c>Proposed</c> is the system whose value is proposed:
/// the later change, the non-empty value, or the preferred system when the times are unknown or equal
/// (<c>NeedsReview</c> is then true).</summary>
public sealed record FieldDifference(
    string Field, DifferenceKind Kind, string? ValueA, string? ValueB, DateTimeOffset? TimeA, DateTimeOffset? TimeB,
    string Proposed, bool NeedsReview);

/// <summary>Two records that stand for the same object. <c>KeepId</c> is the global id both systems use after the
/// reconciliation.</summary>
public sealed record MatchPair(
    EntityType Type, SnapshotEntry A, SnapshotEntry B, MatchQuality Quality, string Rule, Guid KeepId,
    IReadOnlyList<FieldDifference> Differences);

/// <summary>A record with several candidates for the same rule: not matched, to be decided by hand.</summary>
public sealed record Ambiguity(EntityType Type, SnapshotEntry Entry, string Rule, IReadOnlyList<SnapshotEntry> Candidates);

/// <summary>Result of the dry run: what the reconciliation would link, create and change. Changes nothing.</summary>
public sealed class MatchReport
{
    public required string SystemA { get; init; }
    public required string SystemB { get; init; }
    public required string PreferredSystem { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public List<MatchPair> Pairs { get; } = [];
    /// <summary>Records only system A has: created in B when the reconciliation is applied.</summary>
    public List<SnapshotEntry> OnlyA { get; } = [];
    /// <summary>Records only system B has: created in A when the reconciliation is applied.</summary>
    public List<SnapshotEntry> OnlyB { get; } = [];
    public List<Ambiguity> Ambiguities { get; } = [];
    /// <summary>Snapshots of other systems or types the dry run does not compare.</summary>
    public int Ignored { get; set; }

    public IEnumerable<MatchPair> PairsOf(EntityType type) => Pairs.Where(p => p.Type == type);
}
