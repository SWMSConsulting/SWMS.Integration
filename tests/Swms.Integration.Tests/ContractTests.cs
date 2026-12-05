using System.Reflection;
using System.Text.Json;
using Swms.Integration.Contracts;

namespace Swms.Integration.Tests;

public class ContractTests
{
    public static TheoryData<Type> Dtos => new() { typeof(CustomerV1), typeof(ContactV1), typeof(ProductV1) };

    [Theory]
    [MemberData(nameof(Dtos))]
    public void FieldConstantsAreTheJsonNamesOfTheDtoProperties(Type dto)
    {
        var constants = dto.GetNestedType("Fields")!.GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => (string)f.GetValue(null)!).OrderBy(n => n).ToList();
        var properties = dto.GetProperties().Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name)).OrderBy(n => n).ToList();

        Assert.Equal(properties, constants);
    }

    [Fact]
    public void EventSubjectRoundTrips()
    {
        var id = Guid.NewGuid();

        var subject = Subjects.Event(EntityType.Customer, id, EventNames.Changed);
        var parsed = Subjects.ParseEvent(subject);

        Assert.Equal($"evt.v1.swms.party.customer.{id:N}.changed", subject);
        Assert.Equal(new ParsedSubject("swms", EntityType.Customer, id, EventNames.Changed), parsed);
        Assert.Null(Subjects.ParseEvent("evt.v1.swms.party.unknown.x.changed"));
        Assert.Null(Subjects.ParseEvent("dms.ocr.enqueue"));
    }

    [Fact]
    public void StateKeyAndFiltersFollowTheNamespace()
    {
        var id = Guid.Parse("0193b0a4-1f4e-7c2a-9d55-2f6a1b3c4d5e");

        Assert.Equal("v1.swms.catalog.product.0193b0a41f4e7c2a9d552f6a1b3c4d5e", Subjects.StateKey(EntityType.Product, id));
        Assert.Equal("evt.v1.swms.sales.quotation.*.accepted", Subjects.EventFilter(EntityType.Quotation, EventNames.Accepted));
        Assert.Equal("snap.v1.swms.party.contact.*.*", Subjects.SnapshotFilter(EntityType.Contact));
        Assert.Equal("swms.party.customer.changed.v1", Headers.TypeValue(EntityType.Customer, EventNames.Changed));
        Assert.Equal("crm", Headers.SystemFromSource(Headers.SourceValue("crm")));
    }

    [Fact]
    public void ChangePayloadKeepsExplicitNulls()
    {
        var change = new EntityChangeV1
        {
            EntityType = EntityType.Customer.Name, Id = Guid.NewGuid(), Kind = EventNames.Changed, Source = "crm",
            ChangedAt = DateTimeOffset.UtcNow,
            Fields = new Dictionary<string, JsonElement> { ["vatId"] = IntegrationJson.ToElement(null), ["name"] = IntegrationJson.ToElement("ACME") },
        };

        var json = System.Text.Encoding.UTF8.GetString(IntegrationJson.Serialize(change));
        var back = IntegrationJson.Deserialize<EntityChangeV1>(IntegrationJson.Serialize(change));

        Assert.Contains("\"vatId\":null", json);
        Assert.Equal(JsonValueKind.Null, back.Fields["vatId"].ValueKind);
        Assert.Equal("ACME", back.Fields["name"].GetString());
        Assert.Equal(EntityType.Customer, back.Type);
    }
}
