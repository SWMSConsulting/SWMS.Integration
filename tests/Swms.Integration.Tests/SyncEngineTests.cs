using System.Text.Json;
using Swms.Integration.Contracts;
using Swms.Integration.Sync;

namespace Swms.Integration.Tests;

public class SyncEngineTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);

    private sealed class Customer
    {
        public string? Name { get; set; }
        public string? VatId { get; set; }
        public string Unit { get; set; } = "";
        public decimal Price { get; set; }
    }

    private static SyncFieldMap<Customer> Map() => new SyncFieldMap<Customer>()
        .Add("name", c => c.Name, (c, v) => c.Name = v.AsString())
        .Add("vatId", c => c.VatId, (c, v) => c.VatId = v.AsString())
        // stored in a column of 3 characters: "Stunde" becomes "Stu"
        .Add("unit", c => c.Unit, (c, v) => c.Unit = (v.AsString() ?? "")[..Math.Min(3, (v.AsString() ?? "").Length)])
        .Add("price", c => c.Price, (c, v) => c.Price = v.AsDecimal() ?? 0m);

    private static EntityChangeV1 Change(string kind, DateTimeOffset at, string source, params (string Field, object? Value)[] fields) => new()
    {
        EntityType = EntityType.Customer.Name, Id = Guid.Empty, Kind = kind, Source = source, ChangedAt = at,
        Fields = fields.ToDictionary(f => f.Field, f => IntegrationJson.ToElement(f.Value)),
    };

    [Fact]
    public void DetectReportsOnlyChangedFieldsAndEmptyNewFieldsAreNoChange()
    {
        var customer = new Customer { Name = "ACME GmbH", Price = 10.50m };
        var state = new SyncState();

        var first = SyncEngine.Detect(Map().Read(customer), state, T0, "crm");
        var second = SyncEngine.Detect(Map().Read(customer), state, T0.AddMinutes(1), "crm");
        customer.VatId = "DE123";
        customer.Price = 10.5000m; // same value, other scale
        var third = SyncEngine.Detect(Map().Read(customer), state, T0.AddMinutes(2), "crm");

        Assert.Equal(["name", "price"], first.Keys.Order());
        Assert.Empty(second);
        Assert.Equal(["vatId"], third.Keys);
        Assert.Equal(T0.AddMinutes(2), state.Fields["vatId"].ChangedAt);
        Assert.Equal(T0, state.Fields["name"].ChangedAt);
    }

    [Fact]
    public void BlankStringIsTheSameAsNull()
    {
        var state = new SyncState();
        SyncEngine.Detect(Map().Read(new Customer { VatId = null }), state, T0, "inv");

        var changed = SyncEngine.Detect(Map().Read(new Customer { VatId = "  " }), state, T0.AddMinutes(1), "inv");

        Assert.Empty(changed);
    }

    [Fact]
    public void NewerChangeWinsOlderChangeLoses()
    {
        var customer = new Customer { Name = "Alt" };
        var state = new SyncState();
        SyncEngine.Detect(Map().Read(customer), state, T0, "inv");

        var newer = SyncEngine.Apply(customer, Map(), Change(EventNames.Changed, T0.AddMinutes(5), "crm", ("name", "Neu")), state);
        var older = SyncEngine.Apply(customer, Map(), Change(EventNames.Changed, T0.AddMinutes(1), "erp3", ("name", "Veraltet")), state);

        Assert.Equal(["name"], newer.AppliedFields);
        Assert.Empty(older.AppliedFields);
        Assert.Equal("Neu", customer.Name);
        Assert.Equal("crm", state.Fields["name"].Source);
    }

    [Fact]
    public void EqualTimesAreDecidedByTheSourceName()
    {
        var customer = new Customer { Name = "von inv" };
        var state = new SyncState();
        SyncEngine.Detect(Map().Read(customer), state, T0, "inv");

        var crm = SyncEngine.Apply(customer, Map(), Change(EventNames.Changed, T0, "crm", ("name", "von crm")), state);
        var zzz = SyncEngine.Apply(customer, Map(), Change(EventNames.Changed, T0, "zzz", ("name", "von zzz")), state);

        Assert.Empty(crm.AppliedFields); // "crm" < "inv"
        Assert.Equal(["name"], zzz.AppliedFields);
        Assert.Equal("von zzz", customer.Name);
    }

    [Fact]
    public void FieldsTheSystemDoesNotKeepAreIgnored()
    {
        var customer = new Customer();

        var result = SyncEngine.Apply(customer, Map(), Change(EventNames.Changed, T0, "inv", ("iban", "DE02..."), ("vatId", "DE1")), new SyncState());

        Assert.Equal(["vatId"], result.AppliedFields);
    }

    [Fact]
    public void AppliedChangesAreNotPublishedBackEvenIfStoredDifferently()
    {
        var customer = new Customer();
        var state = new SyncState();

        SyncEngine.Apply(customer, Map(), Change(EventNames.Changed, T0, "inv", ("unit", "Stunde"), ("name", "ACME")), state);
        var echo = SyncEngine.Detect(Map().Read(customer), state, T0.AddSeconds(1), "crm");

        Assert.Equal("Stu", customer.Unit);
        Assert.DoesNotContain("unit", echo.Keys);
        Assert.DoesNotContain("name", echo.Keys);
        // the price was not part of the change: 0 is this system's own new value and is published
        Assert.Equal(["price"], echo.Keys);
    }

    [Fact]
    public void DeletionIsATombstoneThatOnlyARestoreUndoes()
    {
        var customer = new Customer { Name = "ACME" };
        var state = new SyncState();

        var deleted = SyncEngine.Apply(customer, Map(), Change(EventNames.Deleted, T0, "crm"), state);
        var lateChange = SyncEngine.Apply(customer, Map(), Change(EventNames.Changed, T0.AddMinutes(1), "inv", ("name", "Neu")), state);
        var oldRestore = SyncEngine.Apply(customer, Map(), Change(EventNames.Restored, T0.AddMinutes(-1), "inv", ("name", "Alt")), state);
        var restore = SyncEngine.Apply(customer, Map(), Change(EventNames.Restored, T0.AddMinutes(2), "crm", ("name", "Wieder da")), state);

        Assert.Equal(ApplyAction.Delete, deleted.Action);
        Assert.Equal(ApplyAction.Ignore, lateChange.Action);
        Assert.Equal(ApplyAction.Ignore, oldRestore.Action);
        Assert.Equal(ApplyAction.Restore, restore.Action);
        Assert.Equal("Wieder da", customer.Name);
        Assert.False(state.IsDeleted);
    }

    [Fact]
    public void ErasureAppliesTheAnonymizedFields()
    {
        var customer = new Customer { Name = "Max Mustermann", VatId = "DE1" };
        var state = new SyncState();
        SyncEngine.Detect(Map().Read(customer), state, T0, "crm");

        var result = SyncEngine.Apply(customer, Map(), Change(EventNames.Erased, T0.AddDays(1), "crm", ("name", null)), state);

        Assert.Equal(ApplyAction.Erase, result.Action);
        Assert.Null(customer.Name);
        Assert.Equal("DE1", customer.VatId);
    }

    [Fact]
    public void StateSurvivesJson()
    {
        var state = new SyncState { GlobalId = Guid.NewGuid() };
        SyncEngine.Detect(Map().Read(new Customer { Name = "A" }), state, T0, "crm");
        state.DeletedAt = T0;

        var back = SyncState.FromJson(state.ToJson(), state.GlobalId);

        Assert.Equal(state.Fields["name"], back.Fields["name"]);
        Assert.Equal(T0, back.DeletedAt);
    }

    [Fact]
    public void PerFieldTimesOfASnapshotAreRespected()
    {
        var customer = new Customer { Name = "lokal neu", VatId = "DE-alt" };
        var state = new SyncState();
        SyncEngine.Detect(Map().Read(customer), state, T0, "inv");
        var snapshot = Change(EventNames.Snapshot, T0.AddHours(1), "uns", ("name", "uns alt"), ("vatId", "DE-neu")) with
        {
            FieldTimes = new Dictionary<string, DateTimeOffset> { ["name"] = T0.AddHours(-1) },
        };

        SyncEngine.Apply(customer, Map(), snapshot, state);

        Assert.Equal("lokal neu", customer.Name);
        Assert.Equal("DE-neu", customer.VatId);
    }
}
