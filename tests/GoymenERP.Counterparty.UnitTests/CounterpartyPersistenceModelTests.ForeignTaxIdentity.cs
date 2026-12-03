using GoymenERP.Modules.Counterparty.Domain.Parties;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Counterparty.UnitTests;

public sealed partial class CounterpartyPersistenceModelTests
{
    [Fact]
    public void A_foreign_tax_identity_is_entered_once_as_a_normalized_pair_and_a_stored_one_is_never_replaced_here()
    {
        var party = new Party(Guid.NewGuid(), PartyCode.Parse("CAR-000041"), PartyKind.LegalEntity, "SENTETIK Yurt Disi Cari");
        Assert.Throws<ArgumentException>(() => party.EnterForeignTaxIdentity("DE", null, DateTimeOffset.UtcNow));
        Assert.Throws<ArgumentException>(() => party.EnterForeignTaxIdentity(null, "DE123456789", DateTimeOffset.UtcNow));
        Assert.Throws<ArgumentException>(() => party.EnterForeignTaxIdentity("  ", "  ", DateTimeOffset.UtcNow));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            party.EnterForeignTaxIdentity("TR", "1234567890", DateTimeOffset.UtcNow));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            party.EnterForeignTaxIdentity("D1", "DE123456789", DateTimeOffset.UtcNow));
        Assert.Throws<ArgumentOutOfRangeException>(() => party.EnterForeignTaxIdentity(
            "DE", new string('9', Party.ForeignTaxNumberMaximumLength + 1), DateTimeOffset.UtcNow));
        Assert.Throws<ArgumentException>(() => party.EnterForeignTaxIdentity("DE", "DE12\t3456", DateTimeOffset.UtcNow));
        Assert.Null(party.ForeignTaxCountryCode);
        Assert.Null(party.ForeignTaxNumber);
        var version = party.Version;

        party.EnterForeignTaxIdentity(" de ", "  DE123456789 ", DateTimeOffset.UtcNow);
        Assert.Equal("DE", party.ForeignTaxCountryCode);
        Assert.Equal("DE123456789", party.ForeignTaxNumber);
        Assert.Equal(version + 1, party.Version);

        // KIM-D73: a stored foreign identity changes only with a second person's approval, never through this entry.
        var replaced = Assert.Throws<InvalidOperationException>(() =>
            party.EnterForeignTaxIdentity("FR", "FR12345678901", DateTimeOffset.UtcNow));
        Assert.Contains("ikinci kişi onayı", replaced.Message, StringComparison.Ordinal);
        Assert.Equal("DE", party.ForeignTaxCountryCode);
        Assert.Equal("DE123456789", party.ForeignTaxNumber);
        Assert.Equal(version + 1, party.Version);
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

        // Only one side written is not a first entry.
        dbContext.ChangeTracker.Clear();
        var oneSide = new Party(Guid.NewGuid(), PartyCode.Parse("CAR-000045"), PartyKind.LegalEntity, "SENTETIK Tek Taraf Cari");
        dbContext.Parties.Attach(oneSide);
        dbContext.Entry(oneSide).Property(value => value.ForeignTaxCountryCode).CurrentValue = "DE";
        var single = Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        Assert.Contains("doğrudan değiştirilemez", single.Message, StringComparison.Ordinal);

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
