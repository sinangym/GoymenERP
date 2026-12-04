using GoymenERP.Modules.Counterparty.Domain.Parties;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Counterparty.UnitTests;

public sealed partial class CounterpartyPersistenceModelTests
{
    [Fact]
    public void A_foreign_tax_identity_needs_a_country_takes_an_optional_number_and_a_stored_one_is_never_replaced_here()
    {
        var party = new Party(Guid.NewGuid(), PartyCode.Parse("CAR-000041"), PartyKind.LegalEntity, "SENTETIK Yurt Disi Cari");
        Assert.Throws<ArgumentException>(() => party.EnterForeignTaxIdentity(null, "DE123456789", DateTimeOffset.UtcNow));
        Assert.Throws<ArgumentException>(() => party.EnterForeignTaxIdentity("  ", "  ", DateTimeOffset.UtcNow));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            party.EnterForeignTaxIdentity("TR", "1234567890", DateTimeOffset.UtcNow));
        Assert.Throws<ArgumentOutOfRangeException>(() => party.EnterForeignTaxIdentity("TR", null, DateTimeOffset.UtcNow));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            party.EnterForeignTaxIdentity("D1", "DE123456789", DateTimeOffset.UtcNow));
        Assert.Throws<ArgumentOutOfRangeException>(() => party.EnterForeignTaxIdentity(
            "DE", new string('9', Party.ForeignTaxNumberMaximumLength + 1), DateTimeOffset.UtcNow));
        Assert.Throws<ArgumentException>(() => party.EnterForeignTaxIdentity("DE", "DE12\t3456", DateTimeOffset.UtcNow));
        // KIM-D77: a placeholder is never a foreign tax number; an unknown number stays empty.
        foreach (var placeholder in Party.TaxIdentityPlaceholders)
        {
            var refused = Assert.Throws<ArgumentException>(() =>
                party.EnterForeignTaxIdentity("GB", $" {placeholder} ", DateTimeOffset.UtcNow));
            Assert.Contains("Yer tutucu", refused.Message, StringComparison.Ordinal);
        }

        Assert.Null(party.ForeignTaxCountryCode);
        Assert.Null(party.ForeignTaxNumber);
        var version = party.Version;

        // The country alone is a first entry.
        Assert.True(party.EnterForeignTaxIdentity(" de ", "   ", DateTimeOffset.UtcNow));
        Assert.Equal("DE", party.ForeignTaxCountryCode);
        Assert.Null(party.ForeignTaxNumber);
        Assert.Equal(version + 1, party.Version);

        // The same country again without a number changes nothing.
        Assert.False(party.EnterForeignTaxIdentity("DE", null, DateTimeOffset.UtcNow));
        Assert.Equal(version + 1, party.Version);

        // Another country replaces a stored one: never here.
        Assert.False(party.CanEnterForeignTaxIdentity("FR"));
        Assert.Throws<InvalidOperationException>(() =>
            party.EnterForeignTaxIdentity("FR", "FR12345678901", DateTimeOffset.UtcNow));
        Assert.Equal("DE", party.ForeignTaxCountryCode);

        // The number added to the stored country replaces nothing.
        Assert.True(party.CanEnterForeignTaxIdentity("DE"));
        Assert.True(party.EnterForeignTaxIdentity("de", "  DE123456789 ", DateTimeOffset.UtcNow));
        Assert.Equal("DE", party.ForeignTaxCountryCode);
        Assert.Equal("DE123456789", party.ForeignTaxNumber);
        Assert.Equal(version + 2, party.Version);

        // KIM-D73: a stored number changes only with a second person's approval, never through this entry.
        Assert.False(party.CanEnterForeignTaxIdentity("DE"));
        var replaced = Assert.Throws<InvalidOperationException>(() =>
            party.EnterForeignTaxIdentity("DE", "DE999999999", DateTimeOffset.UtcNow));
        Assert.Contains("ikinci kişi onayı", replaced.Message, StringComparison.Ordinal);
        Assert.Equal("DE123456789", party.ForeignTaxNumber);
        Assert.Equal(version + 2, party.Version);
    }

    [Fact]
    public void Normalizing_a_foreign_identity_keeps_the_country_alone_and_refuses_a_number_without_a_country_or_a_placeholder()
    {
        Assert.Equal(((string?)null, (string?)null), Party.NormalizeForeignTaxIdentity(" ", " "));
        Assert.Equal(("GB", (string?)null), Party.NormalizeForeignTaxIdentity(" gb ", " "));
        Assert.Equal(("GB", (string?)"GB123"), Party.NormalizeForeignTaxIdentity("GB", " GB123 "));
        var orphan = Assert.Throws<ArgumentException>(() => Party.NormalizeForeignTaxIdentity(null, "GB123"));
        Assert.Equal("countryCode", orphan.ParamName);
        var placeholder = Assert.Throws<ArgumentException>(() => Party.NormalizeForeignTaxIdentity("GB", "2222222222"));
        Assert.Equal("number", placeholder.ParamName);
        // A party built from an opening batch line takes the country alone, never a placeholder.
        var lone = new Party(Guid.NewGuid(), PartyCode.Parse("CAR-000047"), PartyKind.LegalEntity, "SENTETIK Ulke Cari",
            foreignTaxCountryCode: "gb");
        Assert.Equal("GB", lone.ForeignTaxCountryCode);
        Assert.Null(lone.ForeignTaxNumber);
        Assert.Throws<ArgumentException>(() => new Party(Guid.NewGuid(), PartyCode.Parse("CAR-000048"),
            PartyKind.LegalEntity, "SENTETIK Yer Tutucu Cari", foreignTaxCountryCode: "GB", foreignTaxNumber: "1111111111"));
    }

    [Fact]
    public void SaveChanges_lets_only_a_first_foreign_tax_identity_entry_through_and_never_a_replacement_or_another_column()
    {
        using var dbContext = CreateContext(ResolvedCompanyContext(Guid.NewGuid()));

        // The first entry passes the guard; the (absent) database is what fails next.
        var blank = new Party(Guid.NewGuid(), PartyCode.Parse("CAR-000042"), PartyKind.LegalEntity, "SENTETIK Bos Cari");
        dbContext.Parties.Attach(blank);
        blank.EnterForeignTaxIdentity("DE", "DE123456789", DateTimeOffset.UtcNow);
        var entered = Assert.ThrowsAny<Exception>(() => dbContext.SaveChanges());
        Assert.DoesNotContain("doğrudan değiştirilemez", entered.Message, StringComparison.Ordinal);

        // A stored pair rewritten behind the domain method is refused before the database call.
        dbContext.ChangeTracker.Clear();
        var stored = new Party(Guid.NewGuid(), PartyCode.Parse("CAR-000043"), PartyKind.LegalEntity, "SENTETIK Kayitli Cari",
            foreignTaxCountryCode: "DE", foreignTaxNumber: "DE123456789");
        dbContext.Parties.Attach(stored);
        dbContext.Entry(stored).Property(value => value.ForeignTaxCountryCode).CurrentValue = "FR";
        dbContext.Entry(stored).Property(value => value.ForeignTaxNumber).CurrentValue = "FR12345678901";
        var replaced = Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        Assert.Contains("doğrudan değiştirilemez", replaced.Message, StringComparison.Ordinal);

        // Clearing a stored pair is not a first entry either.
        dbContext.ChangeTracker.Clear();
        var cleared = new Party(Guid.NewGuid(), PartyCode.Parse("CAR-000044"), PartyKind.LegalEntity, "SENTETIK Silinen Cari",
            foreignTaxCountryCode: "DE", foreignTaxNumber: "DE123456789");
        dbContext.Parties.Attach(cleared);
        dbContext.Entry(cleared).Property(value => value.ForeignTaxCountryCode).CurrentValue = null;
        dbContext.Entry(cleared).Property(value => value.ForeignTaxNumber).CurrentValue = null;
        var clearing = Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        Assert.Contains("doğrudan değiştirilemez", clearing.Message, StringComparison.Ordinal);

        // KIM-D77: the country alone is a first entry; a number without a country is not.
        dbContext.ChangeTracker.Clear();
        var countryOnly = new Party(Guid.NewGuid(), PartyCode.Parse("CAR-000045"), PartyKind.LegalEntity, "SENTETIK Tek Ulke Cari");
        dbContext.Parties.Attach(countryOnly);
        countryOnly.EnterForeignTaxIdentity("DE", null, DateTimeOffset.UtcNow);
        var alone = Assert.ThrowsAny<Exception>(() => dbContext.SaveChanges());
        Assert.DoesNotContain("doğrudan değiştirilemez", alone.Message, StringComparison.Ordinal);

        dbContext.ChangeTracker.Clear();
        var oneSide = new Party(Guid.NewGuid(), PartyCode.Parse("CAR-000049"), PartyKind.LegalEntity, "SENTETIK Tek Taraf Cari");
        dbContext.Parties.Attach(oneSide);
        dbContext.Entry(oneSide).Property(value => value.ForeignTaxNumber).CurrentValue = "DE123456789";
        var single = Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        Assert.Contains("doğrudan değiştirilemez", single.Message, StringComparison.Ordinal);

        // The number added to a stored lone country passes; another country with it does not.
        dbContext.ChangeTracker.Clear();
        var addNumber = new Party(Guid.NewGuid(), PartyCode.Parse("CAR-000050"), PartyKind.LegalEntity, "SENTETIK Numara Cari",
            foreignTaxCountryCode: "DE");
        dbContext.Parties.Attach(addNumber);
        addNumber.EnterForeignTaxIdentity("DE", "DE123456789", DateTimeOffset.UtcNow);
        var numberAdded = Assert.ThrowsAny<Exception>(() => dbContext.SaveChanges());
        Assert.DoesNotContain("doğrudan değiştirilemez", numberAdded.Message, StringComparison.Ordinal);

        dbContext.ChangeTracker.Clear();
        var moved = new Party(Guid.NewGuid(), PartyCode.Parse("CAR-000051"), PartyKind.LegalEntity, "SENTETIK Ulke Degisen Cari",
            foreignTaxCountryCode: "DE");
        dbContext.Parties.Attach(moved);
        dbContext.Entry(moved).Property(value => value.ForeignTaxCountryCode).CurrentValue = "FR";
        dbContext.Entry(moved).Property(value => value.ForeignTaxNumber).CurrentValue = "FR12345678901";
        var movedCountry = Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        Assert.Contains("doğrudan değiştirilemez", movedCountry.Message, StringComparison.Ordinal);

        // No other party column rides along with a first entry.
        dbContext.ChangeTracker.Clear();
        var mixed = new Party(Guid.NewGuid(), PartyCode.Parse("CAR-000046"), PartyKind.LegalEntity, "SENTETIK Karisik Cari");
        dbContext.Parties.Attach(mixed);
        mixed.EnterForeignTaxIdentity("DE", "DE123456789", DateTimeOffset.UtcNow);
        dbContext.Entry(mixed).Property(value => value.LegalName).CurrentValue = "SENTETIK Gizli Unvan";
        var riding = Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        Assert.Contains("doğrudan değiştirilemez", riding.Message, StringComparison.Ordinal);
    }
}
