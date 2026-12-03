using System.Text.RegularExpressions;
using GoymenERP.Modules.Counterparty.Domain.Accounts;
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
    private static readonly Guid OpeningCompany = Guid.Parse("0f3c2a10-5d2e-4c55-9a51-7b1d3e2c9a01");
    private static readonly Guid OtherOpeningCompany = Guid.Parse("0f3c2a10-5d2e-4c55-9a51-7b1d3e2c9a02");

    [Fact]
    public void Opening_batch_tables_are_company_keyed_append_only_and_hold_a_source_record_once_while_it_is_not_released()
    {
        using var dbContext = CreateContext();
        var model = dbContext.GetService<IDesignTimeModel>().Model;

        var batch = model.FindEntityType(typeof(CounterpartyOpeningBatchRow))!;
        Assert.Equal("counterparty", batch.GetSchema());
        Assert.Equal("OpeningBatches", batch.GetTableName());
        Assert.Equal(["CompanyId", "Id"], batch.FindPrimaryKey()!.Properties.Select(property => property.Name));
        Assert.NotEmpty(batch.GetDeclaredQueryFilters());
        Assert.True(batch.FindProperty(nameof(CounterpartyOpeningBatchRow.Version))!.IsConcurrencyToken);
        var state = Assert.Single(batch.GetCheckConstraints(), check => check.Name == "CK_OpeningBatches_State");
        Assert.Equal(CounterpartyDbContext.OpeningBatchStateCheck, state.Sql);
        // Maker-checker on the stored row: the decider is never the submitter, compared as binary text.
        Assert.Contains("[DecidedBy] COLLATE Latin1_General_100_BIN2 <> [SubmittedBy] COLLATE Latin1_General_100_BIN2", state.Sql,
            StringComparison.Ordinal);
        Assert.Contains("[CreateCount] + [LinkCount] + [MapCount] = [GroupCount]", state.Sql, StringComparison.Ordinal);
        Assert.All(batch.GetForeignKeys(), key => Assert.Equal(DeleteBehavior.Restrict, key.DeleteBehavior));

        var line = model.FindEntityType(typeof(CounterpartyOpeningBatchLineRow))!;
        Assert.Equal("OpeningBatchLines", line.GetTableName());
        Assert.Equal(["CompanyId", "BatchId", "LineNumber"], line.FindPrimaryKey()!.Properties.Select(property => property.Name));
        Assert.NotEmpty(line.GetDeclaredQueryFilters());
        var active = Assert.Single(line.GetIndexes(), index => index.GetDatabaseName() == "UX_OpeningBatchLines_ActiveSource");
        Assert.True(active.IsUnique);
        Assert.Equal("[Released] = 0", active.GetFilter());
        Assert.Equal(["CompanyId", "SourceSystem", "SourceId"], active.Properties.Select(property => property.Name));
        Assert.Equal("Latin1_General_100_BIN2", line.FindProperty(nameof(CounterpartyOpeningBatchLineRow.SourceId))!.GetCollation());
        var text = Assert.Single(line.GetCheckConstraints(), check => check.Name == "CK_OpeningBatchLines_Text");
        Assert.Equal(CounterpartyDbContext.OpeningBatchLineTextCheck, text.Sql);
        Assert.Contains("([TaxOffice] IS NULL OR [TaxIdentityNumber] IS NOT NULL)", text.Sql, StringComparison.Ordinal);
        // KIM-D77: a line may carry the foreign country alone, never a number without it.
        Assert.Contains("([ForeignTaxNumber] IS NULL OR [ForeignTaxCountryCode] IS NOT NULL)", text.Sql, StringComparison.Ordinal);
        Assert.Contains(line.GetCheckConstraints(), check => check.Name == "CK_OpeningBatchLines_TaxIdentityNumber");
        Assert.All(line.GetForeignKeys(), key => Assert.Equal(DeleteBehavior.Restrict, key.DeleteBehavior));

        var source = model.FindEntityType(typeof(CounterpartyPartySourceIdentityRow))!;
        Assert.Equal("PartySourceIdentities", source.GetTableName());
        Assert.Equal(["CompanyId", "SourceSystem", "SourceId"], source.FindPrimaryKey()!.Properties.Select(property => property.Name));
        Assert.NotEmpty(source.GetDeclaredQueryFilters());
        var account = Assert.Single(source.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(CompanyPartyAccount));
        Assert.Equal(["CompanyId", "CompanyPartyAccountId"], account.Properties.Select(property => property.Name));
        Assert.All(source.GetForeignKeys(), key => Assert.Equal(DeleteBehavior.Restrict, key.DeleteBehavior));
    }

    [Fact]
    public void A_party_keeps_a_non_blank_tax_office_and_a_foreign_identity_other_than_TR_and_an_account_code_is_unique_per_company()
    {
        using var dbContext = CreateContext();
        var model = dbContext.GetService<IDesignTimeModel>().Model;
        var party = model.FindEntityType(typeof(Party))!;
        Assert.True(party.FindProperty(nameof(Party.TaxOffice))!.IsNullable);
        Assert.Equal(Party.TaxOfficeMaximumLength, party.FindProperty(nameof(Party.TaxOffice))!.GetMaxLength());
        Assert.Equal(2, party.FindProperty(nameof(Party.ForeignTaxCountryCode))!.GetMaxLength());
        Assert.Equal(CounterpartyDbContext.PartyTaxOfficeCheck,
            Assert.Single(party.GetCheckConstraints(), check => check.Name == "CK_Parties_TaxOffice").Sql);
        var foreign = Assert.Single(party.GetCheckConstraints(), check => check.Name == "CK_Parties_ForeignTaxIdentity").Sql;
        Assert.Equal(CounterpartyDbContext.PartyForeignTaxIdentityCheck, foreign);
        Assert.Contains("<> N'TR'", foreign, StringComparison.Ordinal);
        // KIM-D65: the foreign lookup only warns about duplicates; like the VKN it is not unique.
        var lookup = Assert.Single(party.GetIndexes(), index => index.GetDatabaseName() == "IX_Parties_ForeignTaxIdentity");
        Assert.False(lookup.IsUnique);
        Assert.Equal("[ForeignTaxCountryCode] IS NOT NULL", lookup.GetFilter());

        var companyAccount = model.FindEntityType(typeof(CompanyPartyAccount))!;
        var code = Assert.Single(companyAccount.GetIndexes(),
            index => index.GetDatabaseName() == "UX_CompanyPartyAccounts_ExternalIntegrationCode");
        Assert.True(code.IsUnique);
        Assert.Equal("[ExternalIntegrationCode] IS NOT NULL", code.GetFilter());
        Assert.Equal(["CompanyId", "ExternalIntegrationCode"], code.Properties.Select(property => property.Name));
    }

    [Fact]
    public void Opening_batch_migration_is_DDL_and_Down_first_refuses_with_THROW_52541_while_batch_or_new_party_facts_exist()
    {
        var migration = new AddCounterpartyOpeningBatches();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52541", guard, StringComparison.Ordinal);
        Assert.Contains("[counterparty].[OpeningBatches]", guard, StringComparison.Ordinal);
        Assert.Contains("[counterparty].[PartySourceIdentities]", guard, StringComparison.Ordinal);
        Assert.Contains("[TaxOffice] IS NOT NULL OR [ForeignTaxCountryCode] IS NOT NULL OR [ForeignTaxNumber] IS NOT NULL", guard,
            StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        // The guard precedes every drop.
        Assert.All(migration.DownOperations.Skip(1), operation => Assert.IsNotType<SqlOperation>(operation));
    }

    [Fact]
    public void Foreign_country_migration_relaxes_the_two_checks_and_Down_first_refuses_with_THROW_52542_while_a_country_stands_alone()
    {
        var migration = new AllowForeignTaxCountryWithoutNumber();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        var added = migration.UpOperations.OfType<AddCheckConstraintOperation>().ToDictionary(operation => operation.Name);
        Assert.Equal(2, added.Count);
        Assert.Equal(CounterpartyDbContext.PartyForeignTaxIdentityCheck, added["CK_Parties_ForeignTaxIdentity"].Sql);
        Assert.Equal(CounterpartyDbContext.OpeningBatchLineTextCheck, added["CK_OpeningBatchLines_Text"].Sql);

        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52542", guard, StringComparison.Ordinal);
        Assert.Contains("[counterparty].[Parties]", guard, StringComparison.Ordinal);
        Assert.Contains("[counterparty].[OpeningBatchLines]", guard, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Matches(guard, @"\[ForeignTaxCountryCode\] IS NOT NULL AND \[ForeignTaxNumber\] IS NULL").Count);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.All(migration.DownOperations.Skip(1), operation => Assert.IsNotType<SqlOperation>(operation));
        // Down restores the pair rules exactly as they stood.
        var restored = migration.DownOperations.OfType<AddCheckConstraintOperation>().ToDictionary(operation => operation.Name);
        Assert.Equal(CounterpartyDbContext.PartyForeignTaxIdentityPairCheck, restored["CK_Parties_ForeignTaxIdentity"].Sql);
        Assert.Equal(CounterpartyDbContext.OpeningBatchLineTextPairCheck, restored["CK_OpeningBatchLines_Text"].Sql);
        Assert.Contains("[ForeignTaxNumber] IS NOT NULL AND LEN(", CounterpartyDbContext.PartyForeignTaxIdentityPairCheck,
            StringComparison.Ordinal);
    }

    [Fact]
    public void SaveChanges_refuses_an_opening_batch_delete_an_edited_file_fact_and_another_company_before_the_database_call()
    {
        using (var dbContext = CreateContext(ResolvedCompanyContext(OpeningCompany)))
        {
            dbContext.Attach(OpeningBatch(OpeningCompany)).State = EntityState.Deleted;
            Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        }

        using (var dbContext = CreateContext(ResolvedCompanyContext(OpeningCompany)))
        {
            var entry = dbContext.Attach(OpeningBatch(OpeningCompany));
            entry.Entity.ContentSha256 = new string('b', 64);
            Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        }

        using (var dbContext = CreateContext(ResolvedCompanyContext(OpeningCompany)))
        {
            dbContext.Add(OpeningBatch(OtherOpeningCompany));
            Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        }

        using (var dbContext = CreateContext(ResolvedCompanyContext(OpeningCompany)))
        {
            var approved = OpeningBatch(OpeningCompany);
            approved.Status = 2;
            dbContext.Add(approved);
            Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        }

        using (var dbContext = CreateContext())
        {
            dbContext.Add(OpeningBatch(OpeningCompany));
            Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        }
    }

    [Fact]
    public void SaveChanges_lets_a_line_be_released_once_and_refuses_any_other_line_or_source_identity_change()
    {
        using (var dbContext = CreateContext(ResolvedCompanyContext(OpeningCompany)))
        {
            var entry = dbContext.Attach(OpeningLine(OpeningCompany));
            entry.Entity.LegalName = "SENTETIK DEGISMIS UNVAN";
            Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        }

        using (var dbContext = CreateContext(ResolvedCompanyContext(OpeningCompany)))
        {
            var released = OpeningLine(OpeningCompany);
            released.Released = true;
            var entry = dbContext.Attach(released);
            entry.Entity.Released = false;
            Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        }

        using (var dbContext = CreateContext(ResolvedCompanyContext(OpeningCompany)))
        {
            var entry = dbContext.Attach(OpeningLine(OpeningCompany));
            entry.Entity.Released = true;
            entry.Entity.Action = 3;
            Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        }

        using (var dbContext = CreateContext(ResolvedCompanyContext(OpeningCompany)))
        {
            dbContext.Attach(OpeningLine(OpeningCompany)).State = EntityState.Deleted;
            Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        }

        using (var dbContext = CreateContext(ResolvedCompanyContext(OpeningCompany)))
        {
            dbContext.Attach(SourceIdentity(OpeningCompany)).State = EntityState.Deleted;
            Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        }

        using (var dbContext = CreateContext(ResolvedCompanyContext(OpeningCompany)))
        {
            var entry = dbContext.Attach(SourceIdentity(OpeningCompany));
            entry.Entity.IntegrationCode = "SENTETIK-YENI";
            Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        }

        using (var dbContext = CreateContext(ResolvedCompanyContext(OpeningCompany)))
        {
            dbContext.Add(SourceIdentity(OtherOpeningCompany));
            Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        }
    }

    private static CounterpartyOpeningBatchRow OpeningBatch(Guid companyId) => new()
    {
        CompanyId = companyId, Id = Guid.Parse("4b2d7a33-1c0e-4f9a-8e61-2a5c9d0b7e11"), Status = 1,
        FileName = "SENTETIK-cariler.csv", ContentSha256 = new string('a', 64), LineCount = 1, GroupCount = 1, CreateCount = 1,
        SubmittedBy = "SENTETIK-hazirlayan", SubmittedAtUtc = DateTimeOffset.Parse("2026-12-03T08:00:00Z"), Version = 1,
        CorrelationId = "SENTETIK-correlation",
    };

    private static CounterpartyOpeningBatchLineRow OpeningLine(Guid companyId) => new()
    {
        CompanyId = companyId, BatchId = Guid.Parse("4b2d7a33-1c0e-4f9a-8e61-2a5c9d0b7e11"), LineNumber = 2,
        SourceSystem = "MIKRO", SourceId = "SENTETIK-1", PartyKind = 1, LegalName = "SENTETIK UNVAN",
        Roles = PartyRole.Customer, GroupNumber = 2, Action = 1, PartyId = Guid.Parse("6a1e5c22-9b3d-4d7e-a2f0-3c8b1e4d5f21"),
        AccountId = Guid.Parse("6a1e5c22-9b3d-4d7e-a2f0-3c8b1e4d5f22"),
    };

    private static CounterpartyPartySourceIdentityRow SourceIdentity(Guid companyId) => new()
    {
        CompanyId = companyId, SourceSystem = "MIKRO", SourceId = "SENTETIK-1",
        PartyId = Guid.Parse("6a1e5c22-9b3d-4d7e-a2f0-3c8b1e4d5f21"),
        CompanyPartyAccountId = Guid.Parse("6a1e5c22-9b3d-4d7e-a2f0-3c8b1e4d5f22"),
        BatchId = Guid.Parse("4b2d7a33-1c0e-4f9a-8e61-2a5c9d0b7e11"), LineNumber = 2, RecordedBy = "SENTETIK-onayci",
        RecordedAtUtc = DateTimeOffset.Parse("2026-12-03T09:00:00Z"), CorrelationId = "SENTETIK-correlation",
    };
}
