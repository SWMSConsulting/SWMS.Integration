using System.Text.Json;
using Swms.Integration.Contracts;
using Swms.Integration.Sync;

namespace Swms.Integration.Tests;

public class FieldMediatorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);

    private sealed class Party
    {
        public string? Name { get; set; }
        /// <summary>A system that keeps country names (like the CRM).</summary>
        public string? Country { get; set; }
    }

    private sealed class Partner
    {
        public string? Name { get; set; }
        /// <summary>A system that keeps ISO codes (like INV).</summary>
        public string? Country { get; set; }
    }

    private static SyncFieldMap<Party> NameMap() => new SyncFieldMap<Party>(EntityType.Customer)
        .Add(CustomerV1.Fields.Name, p => p.Name, (p, v) => p.Name = v.AsString())
        .Add(CustomerV1.Fields.CountryName, p => p.Country, (p, v) => p.Country = v.AsString());

    private static SyncFieldMap<Partner> CodeMap() => new SyncFieldMap<Partner>(EntityType.Customer)
        .Add(CustomerV1.Fields.Name, p => p.Name, (p, v) => p.Name = v.AsString())
        .Add(CustomerV1.Fields.Country, p => p.Country, (p, v) => p.Country = v.AsString());

    private static EntityChangeV1 Change(DateTimeOffset at, string source, params (string Field, object? Value)[] fields) => new()
    {
        EntityType = EntityType.Customer.Name, Id = Guid.Empty, Kind = EventNames.Changed, Source = source, ChangedAt = at,
        Fields = fields.ToDictionary(f => f.Field, f => IntegrationJson.ToElement(f.Value)),
    };

    private static string? Text(IReadOnlyDictionary<string, JsonElement> fields, string name) => fields[name].AsString();

    [Theory]
    [InlineData("Deutschland", "DE", "Deutschland")]
    [InlineData("Germany", "DE", "Deutschland")]
    [InlineData("österreich", "AT", "Österreich")]
    [InlineData("Kosovo", "Kosovo", "Kosovo")]
    public void ASystemWithNamesPublishesCodeAndName(string stored, string code, string name)
    {
        var fields = NameMap().Read(new Party { Name = "ACME", Country = stored });

        Assert.Equal(code, Text(fields, CustomerV1.Fields.Country));
        Assert.Equal(name, Text(fields, CustomerV1.Fields.CountryName));
    }

    [Fact]
    public void ASystemWithCodesPublishesCodeAndName()
    {
        var fields = CodeMap().Read(new Partner { Name = "ACME", Country = "ch" });

        Assert.Equal("CH", Text(fields, CustomerV1.Fields.Country));
        Assert.Equal("Schweiz", Text(fields, CustomerV1.Fields.CountryName));
    }

    [Fact]
    public void BothFormsChangeTogetherWithTheSameTime()
    {
        var party = new Party { Name = "ACME", Country = "Deutschland" };
        var state = new SyncState();
        SyncEngine.Detect(NameMap().Read(party), state, T0, "crm");

        party.Country = "Frankreich";
        var changed = SyncEngine.Detect(NameMap().Read(party), state, T0.AddMinutes(1), "crm");

        Assert.Equal(["country", "countryName"], changed.Keys.Order());
        Assert.Equal("FR", Text(changed, CustomerV1.Fields.Country));
        Assert.Equal(state.Fields[CustomerV1.Fields.Country].ChangedAt, state.Fields[CustomerV1.Fields.CountryName].ChangedAt);
    }

    [Fact]
    public void TheCodeWinsWhenBothFormsContradict()
    {
        var fields = new Dictionary<string, JsonElement>
        {
            [CustomerV1.Fields.Country] = IntegrationJson.ToElement("AT"),
            [CustomerV1.Fields.CountryName] = IntegrationJson.ToElement("Deutschland"),
        };

        FieldMediator.Complete(EntityType.Customer, fields);

        Assert.Equal("AT", Text(fields, CustomerV1.Fields.Country));
        Assert.Equal("Österreich", Text(fields, CustomerV1.Fields.CountryName));
    }

    [Fact]
    public void AnEmptyCodeLetsTheNameDecide()
    {
        var fields = new Dictionary<string, JsonElement>
        {
            [CustomerV1.Fields.Country] = FieldCodec.Null,
            [CustomerV1.Fields.CountryName] = IntegrationJson.ToElement("Italien"),
        };
        var times = new Dictionary<string, DateTimeOffset> { [CustomerV1.Fields.CountryName] = T0 };

        FieldMediator.Complete(EntityType.Customer, fields, times);

        Assert.Equal("IT", Text(fields, CustomerV1.Fields.Country));
        Assert.Equal(T0, times[CustomerV1.Fields.Country]);
    }

    [Fact]
    public void ClearingTheCountryClearsBothForms()
    {
        var fields = NameMap().Read(new Party { Name = "ACME", Country = " " });

        Assert.Null(Text(fields, CustomerV1.Fields.Country));
        Assert.Null(Text(fields, CustomerV1.Fields.CountryName));
    }

    [Fact]
    public void OtherTypesAreNotTouched()
    {
        var fields = new Dictionary<string, JsonElement> { ["country"] = IntegrationJson.ToElement("Deutschland") };

        FieldMediator.Complete(EntityType.Product, fields);

        Assert.Single(fields);
        Assert.Equal("Deutschland", Text(fields, "country"));
    }

    [Fact]
    public void ACodeFromAnotherSystemArrivesAsNameAndCausesNoEcho()
    {
        var party = new Party { Name = "ACME", Country = "Deutschland" };
        var state = new SyncState();
        SyncEngine.Detect(NameMap().Read(party), state, T0, "crm");

        // a third system sends only the code
        var result = SyncEngine.Apply(party, NameMap(), Change(T0.AddMinutes(5), "erp3", (CustomerV1.Fields.Country, "AT")), state);
        var echo = SyncEngine.Detect(NameMap().Read(party), state, T0.AddMinutes(6), "crm");

        Assert.Equal([CustomerV1.Fields.CountryName], result.AppliedFields);
        Assert.Equal("Österreich", party.Country);
        Assert.Empty(echo);
        Assert.Equal(T0.AddMinutes(5), state.Fields[CustomerV1.Fields.Country].ChangedAt);
        Assert.Equal(T0.AddMinutes(5), state.Fields[CustomerV1.Fields.CountryName].ChangedAt);
    }

    [Fact]
    public void ANameFromAnotherSystemArrivesAsCodeAndCausesNoEcho()
    {
        var partner = new Partner { Name = "ACME", Country = "DE" };
        var state = new SyncState();
        SyncEngine.Detect(CodeMap().Read(partner), state, T0, "inv");

        var result = SyncEngine.Apply(partner, CodeMap(), Change(T0.AddMinutes(5), "crm", (CustomerV1.Fields.CountryName, "Polen")), state);
        var echo = SyncEngine.Detect(CodeMap().Read(partner), state, T0.AddMinutes(6), "inv");

        Assert.Equal([CustomerV1.Fields.Country], result.AppliedFields);
        Assert.Equal("PL", partner.Country);
        Assert.Empty(echo);
    }

    [Fact]
    public void AnOlderCountryDoesNotOverwriteANewerOne()
    {
        var partner = new Partner { Name = "ACME", Country = "DE" };
        var state = new SyncState();
        SyncEngine.Detect(CodeMap().Read(partner), state, T0, "inv");

        var result = SyncEngine.Apply(partner, CodeMap(), Change(T0.AddMinutes(-5), "crm", (CustomerV1.Fields.CountryName, "Polen")), state);

        Assert.Empty(result.AppliedFields);
        Assert.Equal("DE", partner.Country);
        Assert.Equal(T0, state.Fields[CustomerV1.Fields.CountryName].ChangedAt);
    }
}
