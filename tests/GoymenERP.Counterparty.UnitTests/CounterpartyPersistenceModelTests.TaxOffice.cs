using GoymenERP.Modules.Counterparty.Domain.Parties;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Counterparty.UnitTests;

public sealed partial class CounterpartyPersistenceModelTests
{
    [Fact]
    public void A_tax_office_needs_the_party_number_and_a_save_of_the_stored_value_is_no_change()
    {
        var party = new Party(Guid.NewGuid(), PartyCode.Parse("CAR-000031"), PartyKind.LegalEntity, "SENTETIK Vergi Dairesi Cari");
        Assert.Throws<InvalidOperationException>(() => party.ChangeTaxOffice("SENTETIK VD", DateTimeOffset.UtcNow));
        Assert.Null(party.TaxOffice);
        Assert.False(party.ChangeTaxOffice("   ", DateTimeOffset.UtcNow));

        party.EnterTaxIdentityNumber(TaxIdentityNumber.Parse("1234567890"), DateTimeOffset.UtcNow);
        var version = party.Version;
        Assert.True(party.ChangeTaxOffice("  SENTETIK VD  ", DateTimeOffset.UtcNow));
        Assert.Equal("SENTETIK VD", party.TaxOffice);
        Assert.Equal(version + 1, party.Version);
        Assert.False(party.ChangeTaxOffice("SENTETIK VD", DateTimeOffset.UtcNow));
        Assert.Equal(version + 1, party.Version);
        Assert.Throws<ArgumentException>(() => party.ChangeTaxOffice("SENTETIK\tVD", DateTimeOffset.UtcNow));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            party.ChangeTaxOffice(new string('V', Party.TaxOfficeMaximumLength + 1), DateTimeOffset.UtcNow));
        Assert.True(party.ChangeTaxOffice(null, DateTimeOffset.UtcNow));
        Assert.Null(party.TaxOffice);
    }

    [Fact]
    public void SaveChanges_replaces_a_stored_tax_office_only_inside_the_edit_permit_and_never_with_another_column()
    {
        using var dbContext = CreateContext(ResolvedCompanyContext(Guid.NewGuid()));

        // An opening batch fills a blank tax office (P2-c); that path needs no permit.
        var blank = StoredParty("CAR-000032", taxOffice: null);
        dbContext.Parties.Attach(blank);
        Assert.True(blank.FillBlankTaxOffice("SENTETIK VD", DateTimeOffset.UtcNow));
        var filled = Assert.ThrowsAny<Exception>(() => dbContext.SaveChanges());
        Assert.DoesNotContain("doğrudan değiştirilemez", filled.Message, StringComparison.Ordinal);

        // Replacing a stored tax office outside the edit command is refused before the database call.
        dbContext.ChangeTracker.Clear();
        var stored = StoredParty("CAR-000033", taxOffice: "SENTETIK ESKI VD");
        dbContext.Parties.Attach(stored);
        Assert.True(stored.ChangeTaxOffice("SENTETIK YENI VD", DateTimeOffset.UtcNow));
        var refused = Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        Assert.Contains("doğrudan değiştirilemez", refused.Message, StringComparison.Ordinal);

        // Inside the permit the guard lets the replacement through; the (absent) database is what fails next.
        using (dbContext.PermitTaxOfficeEdit())
        {
            var passed = Assert.ThrowsAny<Exception>(() => dbContext.SaveChanges());
            Assert.DoesNotContain("doğrudan değiştirilemez", passed.Message, StringComparison.Ordinal);
        }

        // The permit ends with its scope.
        var after = Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        Assert.Contains("doğrudan değiştirilemez", after.Message, StringComparison.Ordinal);

        // Even inside the permit no other party column rides along.
        dbContext.ChangeTracker.Clear();
        var mixed = StoredParty("CAR-000034", taxOffice: "SENTETIK ESKI VD");
        dbContext.Parties.Attach(mixed);
        mixed.ChangeTaxOffice(null, DateTimeOffset.UtcNow);
        dbContext.Entry(mixed).Property(value => value.LegalName).CurrentValue = "SENTETIK Gizli Unvan";
        using (dbContext.PermitTaxOfficeEdit())
        {
            var riding = Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
            Assert.Contains("doğrudan değiştirilemez", riding.Message, StringComparison.Ordinal);
        }
    }

    private static Party StoredParty(string code, string? taxOffice)
    {
        var party = new Party(Guid.NewGuid(), PartyCode.Parse(code), PartyKind.LegalEntity, "SENTETIK Kayitli Cari",
            taxOffice: taxOffice);
        party.EnterTaxIdentityNumber(TaxIdentityNumber.Parse("1234567890"), DateTimeOffset.UtcNow);
        return party;
    }
}
