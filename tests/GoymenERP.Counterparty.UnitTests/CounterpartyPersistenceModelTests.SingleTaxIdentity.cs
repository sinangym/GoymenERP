using GoymenERP.Modules.Counterparty.Domain.Parties;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Counterparty.UnitTests;

public sealed partial class CounterpartyPersistenceModelTests
{
    [Fact]
    public void A_party_carries_one_kind_of_tax_identity_and_the_other_kind_is_never_entered_beside_it()
    {
        // KIM-D79: a VKN/TCKN party gets no foreign identity, and a foreign party gets no VKN/TCKN, as a first entry.
        var domestic = new Party(Guid.NewGuid(), PartyCode.Parse("CAR-000061"), PartyKind.LegalEntity, "SENTETIK Yurt Ici Cari");
        domestic.EnterTaxIdentityNumber(TaxIdentityNumber.Parse("1234567890"), DateTimeOffset.UtcNow);
        var version = domestic.Version;
        var foreignRefused = Assert.Throws<InvalidOperationException>(() =>
            domestic.EnterForeignTaxIdentity("DE", "DE123456789", DateTimeOffset.UtcNow));
        Assert.Contains("tek tür vergi kimliği", foreignRefused.Message, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => domestic.EnterForeignTaxIdentity("DE", null, DateTimeOffset.UtcNow));
        Assert.Null(domestic.ForeignTaxCountryCode);
        Assert.Equal(version, domestic.Version);

        var foreign = new Party(Guid.NewGuid(), PartyCode.Parse("CAR-000062"), PartyKind.LegalEntity, "SENTETIK Yurt Disi Cari",
            foreignTaxCountryCode: "DE");
        version = foreign.Version;
        var vknRefused = Assert.Throws<InvalidOperationException>(() =>
            foreign.EnterTaxIdentityNumber(TaxIdentityNumber.Parse("1234567890"), DateTimeOffset.UtcNow));
        Assert.Contains("tek tür vergi kimliği", vknRefused.Message, StringComparison.Ordinal);
        // An approved VKN/TCKN change never lands on a foreign party either.
        Assert.Throws<InvalidOperationException>(() =>
            foreign.ApplyApprovedTaxIdentityChange(null, TaxIdentityNumber.Parse("1234567890"), DateTimeOffset.UtcNow));
        Assert.Null(foreign.TaxIdentityNumber);
        Assert.Equal(version, foreign.Version);

        // The model carries the same rule as a check.
        using var dbContext = CreateContext(ResolvedCompanyContext(Guid.NewGuid()));
        var model = dbContext.GetService<IDesignTimeModel>().Model;
        var check = Assert.Single(model.FindEntityType(typeof(Party))!.GetCheckConstraints(),
            constraint => constraint.Name == "CK_Parties_SingleTaxIdentity");
        Assert.Equal(CounterpartyDbContext.PartySingleTaxIdentityCheck, check.Sql);
        Assert.Equal("[TaxIdentityNumber] IS NULL OR [ForeignTaxCountryCode] IS NULL", check.Sql);
    }

    [Fact]
    public void Single_tax_identity_migration_first_refuses_with_THROW_52543_while_a_party_has_both_and_Down_only_drops_the_check()
    {
        var migration = new RequireSingleTaxIdentityKind();
        // Up: the guard first, then the check; which identity stays is never chosen by the migration.
        Assert.Equal(2, migration.UpOperations.Count);
        var guard = Assert.IsType<SqlOperation>(migration.UpOperations[0]).Sql;
        Assert.Contains("THROW 52543", guard, StringComparison.Ordinal);
        Assert.Contains("[counterparty].[Parties]", guard, StringComparison.Ordinal);
        Assert.Contains("[TaxIdentityNumber] IS NOT NULL AND [ForeignTaxCountryCode] IS NOT NULL", guard, StringComparison.Ordinal);
        Assert.DoesNotContain("UPDATE", guard, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DELETE", guard, StringComparison.OrdinalIgnoreCase);
        var added = Assert.IsType<AddCheckConstraintOperation>(migration.UpOperations[1]);
        Assert.Equal(("CK_Parties_SingleTaxIdentity", "counterparty", "Parties"), (added.Name, added.Schema, added.Table));
        Assert.Equal(CounterpartyDbContext.PartySingleTaxIdentityCheck, added.Sql);

        // Down: dropping the check loses no stored value, so it rolls back freely.
        var dropped = Assert.IsType<DropCheckConstraintOperation>(Assert.Single(migration.DownOperations));
        Assert.Equal(("CK_Parties_SingleTaxIdentity", "counterparty", "Parties"), (dropped.Name, dropped.Schema, dropped.Table));
    }
}
