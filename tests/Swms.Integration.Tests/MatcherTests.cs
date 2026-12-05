using System.Text.Json;
using Swms.Integration.Contracts;
using Swms.Integration.Reconciliation;
using Swms.Integration.Sync;

namespace Swms.Integration.Tests;

public class MatcherTests
{
    private static readonly DateTimeOffset Old = new(2026, 11, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset New = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);

    private static SnapshotEntry Entry(string system, EntityType type, object fields, Guid? id = null,
        Dictionary<string, DateTimeOffset>? times = null)
    {
        var values = JsonSerializer.SerializeToElement(fields).EnumerateObject()
            .ToDictionary(p => p.Name, p => FieldCodec.Normalize(p.Value), StringComparer.Ordinal);
        return new SnapshotEntry(system, type, id ?? Guid.NewGuid(), values, New, times);
    }

    private static SnapshotEntry Customer(string system, string name, string? vatId = null, string? postalCode = null,
        string? city = null, string? email = null, Guid? id = null, Dictionary<string, DateTimeOffset>? times = null) =>
        Entry(system, EntityType.Customer, new { name, vatId, postalCode, city, email }, id, times);

    [Fact]
    public void CustomersWithTheSameVatIdAreSureMatchesEvenWhenFormattedDifferently()
    {
        var crm = Customer("crm", "Muster AG", vatId: "DE 123 456 789", city: "Bremen",
            times: new() { ["city"] = New });
        var inv = Customer("inv", "Muster Aktiengesellschaft", vatId: "de123456789", city: "Oldenburg",
            times: new() { ["city"] = Old });

        var report = Matcher.Match([crm, inv], "crm", "inv");

        var pair = Assert.Single(report.Pairs);
        Assert.Equal(MatchQuality.Sure, pair.Quality);
        Assert.Equal(inv.Id, pair.KeepId); // id of the preferred system (B by default)
        var city = Assert.Single(pair.Differences, d => d.Field == "city");
        Assert.Equal(DifferenceKind.Conflict, city.Kind);
        Assert.Equal("crm", city.Proposed); // the later change wins
        Assert.False(city.NeedsReview);
        Assert.Empty(report.OnlyA);
        Assert.Empty(report.OnlyB);
    }

    [Fact]
    public void LegalFormsAndUmlautsDoNotPreventAMatchByNameAndPostalCode()
    {
        var crm = Customer("crm", "Müller Metallbau GmbH & Co. KG", postalCode: "26121");
        var inv = Customer("inv", "MUELLER METALLBAU GMBH", postalCode: "26121 ");

        var pair = Assert.Single(Matcher.Match([crm, inv], "crm", "inv").Pairs);

        Assert.Equal(MatchQuality.Likely, pair.Quality);
        Assert.Equal("Name + PLZ", pair.Rule);
    }

    [Fact]
    public void NameAndCityIsLikelyWhenThePostalCodeIsMissing()
    {
        var pair = Assert.Single(Matcher.Match([Customer("crm", "Hafen GmbH", postalCode: "97070", city: "Würzburg"),
            Customer("inv", "Hafen GmbH", city: "wuerzburg")], "crm", "inv").Pairs);
        Assert.Equal(MatchQuality.Likely, pair.Quality);
        Assert.Equal("Name + Ort", pair.Rule);
    }

    [Fact]
    public void SameIdMeansAlreadyLinked()
    {
        var id = Guid.NewGuid();
        var pair = Assert.Single(Matcher.Match([Customer("crm", "A", id: id), Customer("inv", "B", id: id)], "crm", "inv").Pairs);
        Assert.Equal(MatchQuality.Linked, pair.Quality);
        Assert.Equal("name", Assert.Single(pair.Differences).Field);
    }

    [Fact]
    public void SeveralCandidatesAreListedAsAmbiguousAndNotMatched()
    {
        var crm = Customer("crm", "Stadtwerke");
        var inv1 = Customer("inv", "Stadtwerke", postalCode: "26121");
        var inv2 = Customer("inv", "Stadtwerke", postalCode: "28195");

        var report = Matcher.Match([crm, inv1, inv2], "crm", "inv");

        Assert.Empty(report.Pairs);
        Assert.Equal(3, report.Ambiguities.Count);
        Assert.Equal(2, report.Ambiguities.Single(a => a.Entry == crm).Candidates.Count);
        Assert.Empty(report.OnlyA);
        Assert.Empty(report.OnlyB);
    }

    [Fact]
    public void FreeMailDomainsAreNoEvidence()
    {
        var crm = Customer("crm", "Alpha", email: "info@gmail.com", city: "Bremen");
        var inv = Customer("inv", "Beta", email: "kontakt@gmail.com", city: "Bremen");

        var report = Matcher.Match([crm, inv], "crm", "inv");

        Assert.Empty(report.Pairs);
        Assert.Single(report.OnlyA);
        Assert.Single(report.OnlyB);
    }

    [Fact]
    public void ContactsAreMatchedWithinMatchedCustomersOnly()
    {
        var crmCustomer = Customer("crm", "Muster AG", vatId: "DE123456789");
        var invCustomer = Customer("inv", "Muster AG", vatId: "DE123456789");
        var lone = Customer("crm", "Nur im CRM GmbH");
        var crmAnna = Entry("crm", EntityType.Contact, new { customerId = crmCustomer.Id, firstName = "Anna", lastName = "Schmidt", email = "A.Schmidt@muster.de" });
        var invAnna = Entry("inv", EntityType.Contact, new { customerId = invCustomer.Id, firstName = "Anna", lastName = "Schmidt-Meyer", email = "a.schmidt@muster.de" });
        var crmBen = Entry("crm", EntityType.Contact, new { customerId = crmCustomer.Id, firstName = "Ben", lastName = "Wolf" });
        var invBen = Entry("inv", EntityType.Contact, new { customerId = invCustomer.Id, firstName = "ben", lastName = "Wolf" });
        var loneContact = Entry("crm", EntityType.Contact, new { customerId = lone.Id, firstName = "Ben", lastName = "Wolf" });

        var report = Matcher.Match([crmCustomer, invCustomer, lone, crmAnna, invAnna, crmBen, invBen, loneContact], "crm", "inv");

        var contacts = report.PairsOf(EntityType.Contact).ToList();
        Assert.Equal(2, contacts.Count);
        Assert.Equal(MatchQuality.Sure, contacts.Single(p => p.A == crmAnna).Quality);
        Assert.Equal(MatchQuality.Likely, contacts.Single(p => p.A == crmBen).Quality);
        // the customer reference is not a difference: it is matched through the customers
        Assert.DoesNotContain(contacts.SelectMany(p => p.Differences), d => d.Field == "customerId");
        Assert.Contains(loneContact, report.OnlyA);
        Assert.Contains(lone, report.OnlyA);
    }

    [Fact]
    public void ProductsMatchByArticleNumberThenByName()
    {
        var crm1 = Entry("crm", EntityType.Product, new { articleNumber = "dien-001", name = "Beratung", price = 120m });
        var inv1 = Entry("inv", EntityType.Product, new { articleNumber = "DIEN-001", name = "Beratung Senior", price = 140m });
        var crm2 = Entry("crm", EntityType.Product, new { articleNumber = (string?)null, name = "Wartung pro Stunde" });
        var inv2 = Entry("inv", EntityType.Product, new { articleNumber = "DIEN-002", name = "Wartung pro Stunde" });

        var report = Matcher.Match([crm1, inv1, crm2, inv2], "crm", "inv");

        Assert.Equal(MatchQuality.Sure, report.Pairs.Single(p => p.A == crm1).Quality);
        var byName = report.Pairs.Single(p => p.A == crm2);
        Assert.Equal(MatchQuality.Likely, byName.Quality);
        var number = Assert.Single(byName.Differences, d => d.Field == "articleNumber");
        Assert.Equal(DifferenceKind.OnlyB, number.Kind);
        Assert.Equal("inv", number.Proposed);
    }

    [Fact]
    public void WithoutChangeTimesThePreferredSystemIsProposedAndMarkedForReview()
    {
        var epoch = new Dictionary<string, DateTimeOffset> { ["phone"] = DateTimeOffset.UnixEpoch };
        var crm = Entry("crm", EntityType.Customer, new { name = "X", vatId = "DE111111111", phone = "0441 1" }, times: epoch);
        var inv = Entry("inv", EntityType.Customer, new { name = "X", vatId = "DE111111111", phone = "0441 2" }, times: epoch);

        var phone = Assert.Single(Assert.Single(Matcher.Match([crm, inv], "crm", "inv", preferred: "inv").Pairs).Differences);

        Assert.Equal("inv", phone.Proposed);
        Assert.True(phone.NeedsReview);
    }

    [Fact]
    public void FieldsOnlyOneSystemKeepsAreNotDifferences()
    {
        var crm = Entry("crm", EntityType.Customer, new { name = "X", vatId = "DE111111111", industry = "IT" });
        var inv = Entry("inv", EntityType.Customer, new { name = "X", vatId = "DE111111111", iban = "DE02120300000000202051" });

        Assert.Empty(Assert.Single(Matcher.Match([crm, inv], "crm", "inv").Pairs).Differences);
    }

    [Theory]
    [InlineData("Müller & Söhne GmbH & Co. KG", "mueller soehne")]
    [InlineData("SWMS Consulting GmbH", "swms consulting")]
    [InlineData("Café Ébène e.K.", "cafe ebene")]
    public void CompanyNamesAreNormalized(string name, string expected) => Assert.Equal(expected, Normalize.CompanyName(name));

    [Fact]
    public void SnapshotSubjectsCarryTheSystem()
    {
        var id = Guid.NewGuid();
        Assert.Equal($"snap.v1.swms.party.customer.{id:N}.inv", Subjects.Snapshot(EntityType.Customer, id, "inv"));
        Assert.Equal("snap.v1.swms.party.customer.*.*", Subjects.SnapshotFilter(EntityType.Customer));
    }
}

public class CountriesTests
{
    [Theory]
    [InlineData("Deutschland", "DE")]
    [InlineData(" österreich ", "AT")]
    [InlineData("Niederlande", "NL")]
    [InlineData("Germany", "DE")]
    [InlineData("de", "DE")]
    [InlineData("USA", "US")]
    [InlineData("Atlantis", "Atlantis")]
    [InlineData(null, null)]
    public void NamesBecomeCodes(string? name, string? code) => Assert.Equal(code, Sync.Countries.ToCode(name));

    [Theory]
    [InlineData("DE", "Deutschland")]
    [InlineData("at", "Österreich")]
    [InlineData("XX", "XX")]
    public void CodesBecomeGermanNames(string code, string name) => Assert.Equal(name, Sync.Countries.GermanName(code));
}
