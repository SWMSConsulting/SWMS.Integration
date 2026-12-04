using Swms.Integration.Contracts;

namespace Swms.Integration;

/// <summary>Configuration section <c>Integration</c> (environment: <c>Integration__Url</c> etc.).</summary>
public sealed class IntegrationOptions
{
    public const string SectionName = "Integration";

    /// <summary>Connect to NATS at all (publish the outbox, consume). Off: changes still go into the outbox when
    /// <see cref="Capture"/> is on, and are sent later.</summary>
    public bool Enabled { get; set; }

    /// <summary>Record local changes in the outbox.</summary>
    public bool Capture { get; set; }

    /// <summary>Take over changes from other systems (consumers run).</summary>
    public bool Apply { get; set; }

    /// <summary>Name of this system on the bus, e.g. <c>crm</c> or <c>inv</c> (lower case, no dots).</summary>
    public string System { get; set; } = "";

    public string Enterprise { get; set; } = Subjects.DefaultEnterprise;

    public string Url { get; set; } = "nats://localhost:4222";
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string? CredsFile { get; set; }

    /// <summary>Create streams, KV bucket and consumers at startup if missing.</summary>
    public bool EnsureTopology { get; set; } = true;

    /// <summary>Replicas of streams and KV bucket (1 locally, 3 in the cluster).</summary>
    public int Replicas { get; set; } = 1;

    public TimeSpan PublishInterval { get; set; } = TimeSpan.FromSeconds(2);
    public int PublishBatchSize { get; set; } = 100;
    public TimeSpan EventsMaxAge { get; set; } = TimeSpan.FromDays(90);
    public TimeSpan SnapshotMaxAge { get; set; } = TimeSpan.FromDays(30);
    public TimeSpan DeadLetterMaxAge { get; set; } = TimeSpan.FromDays(90);
    public TimeSpan DuplicateWindow { get; set; } = TimeSpan.FromHours(2);
    public int StateHistory { get; set; } = 5;

    /// <summary><c>/swms/crm</c></summary>
    public string SourceValue => Headers.SourceValue(System, Enterprise);

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(System) || System.Contains('.') || System.Any(char.IsUpper))
            throw new InvalidOperationException("Integration:System must be a lower-case name without dots, e.g. 'crm'.");
    }
}
