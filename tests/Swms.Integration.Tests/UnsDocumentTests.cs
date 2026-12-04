using Swms.Integration.Contracts;
using Swms.Integration.Sync;

namespace Swms.Integration.Tests;

public class UnsDocumentTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid Id = Guid.NewGuid();

    private static EntityChangeV1 Change(string kind, DateTimeOffset at, string source, params (string Field, object? Value)[] fields) => new()
    {
        EntityType = EntityType.Customer.Name, Id = Id, Kind = kind, Source = source, ChangedAt = at,
        Fields = fields.ToDictionary(f => f.Field, f => IntegrationJson.ToElement(f.Value)),
    };

    [Fact]
    public void MergesFieldsOfAllSystemsByTheirLastChange()
    {
        var doc = UnsDocument.Merge(null, Change(EventNames.Created, T0, "crm", ("name", "ACME"), ("email", "a@acme.de")));
        doc = UnsDocument.Merge(doc, Change(EventNames.Changed, T0.AddMinutes(2), "inv", ("iban", "DE02"), ("email", "rechnung@acme.de")));
        var stale = UnsDocument.Merge(doc, Change(EventNames.Changed, T0.AddMinutes(1), "crm", ("email", "alt@acme.de")));

        Assert.Null(stale);
        Assert.Equal("ACME", doc!.Fields["name"].Value.GetString());
        Assert.Equal("rechnung@acme.de", doc.Fields["email"].Value.GetString());
        Assert.Equal("inv", doc.Fields["iban"].Source);
        Assert.Equal(T0.AddMinutes(2), doc.UpdatedAt);
    }

    [Fact]
    public void DeletionMarksTheDocumentAndARestoreClearsIt()
    {
        var doc = UnsDocument.Merge(null, Change(EventNames.Created, T0, "crm", ("name", "ACME")));
        doc = UnsDocument.Merge(doc, Change(EventNames.Deleted, T0.AddMinutes(1), "inv"));
        var ignored = UnsDocument.Merge(doc, Change(EventNames.Changed, T0.AddMinutes(2), "crm", ("name", "X")));
        var restored = UnsDocument.Merge(doc, Change(EventNames.Restored, T0.AddMinutes(3), "crm", ("name", "ACME 2")));

        Assert.Equal(T0.AddMinutes(1), doc!.DeletedAt);
        Assert.Null(ignored);
        Assert.Null(restored!.DeletedAt);
        Assert.Equal("ACME 2", restored.Fields["name"].Value.GetString());
    }

    [Fact]
    public void DocumentBootstrapsASystemWithItsFieldTimes()
    {
        var doc = UnsDocument.Merge(null, Change(EventNames.Created, T0, "crm", ("name", "ACME")));
        doc = UnsDocument.Merge(doc, Change(EventNames.Changed, T0.AddHours(1), "inv", ("vatId", "DE1")));

        var change = doc!.ToChange();

        Assert.Equal(EventNames.Snapshot, change.Kind);
        Assert.Equal(T0, change.TimeOf("name"));
        Assert.Equal(T0.AddHours(1), change.TimeOf("vatId"));
    }
}
