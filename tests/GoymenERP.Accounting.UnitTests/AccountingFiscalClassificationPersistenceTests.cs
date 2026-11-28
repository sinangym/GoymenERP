using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace GoymenERP.Accounting.UnitTests;

public sealed class AccountingFiscalClassificationPersistenceTests
{
    [Fact]
    public void Fiscal_revision_migration_is_additive_and_protects_quantity_and_consumed_voucher_provenance_first()
    {
        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddAccountingFiscalClassificationRevisions();
        Assert.Equal("FiscalClassificationRevisions", Assert.Single(migration.UpOperations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.CreateTableOperation>()).Name);
        var provenance = Assert.Single(migration.UpOperations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.AddColumnOperation>());
        Assert.Equal(("SourceDocumentVoucherDrafts", "FiscalClassificationVersionsJson", true), (provenance.Table, provenance.Name, provenance.IsNullable));
        Assert.Empty(migration.UpOperations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>());
        var first = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 52367", first.Sql, StringComparison.Ordinal);
        Assert.Contains("[accounting].[FiscalClassificationRevisions] WITH (UPDLOCK, HOLDLOCK)", first.Sql, StringComparison.Ordinal);
        Assert.Contains("[accounting].[SourceDocumentVoucherDrafts] WITH (UPDLOCK, HOLDLOCK)", first.Sql, StringComparison.Ordinal);
        Assert.Contains("[FiscalClassificationVersionsJson] IS NOT NULL", first.Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.DropTableOperation>());
        Assert.Single(migration.DownOperations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.DropColumnOperation>());
    }

    [Fact]
    public void Company_scoped_revisions_are_append_only_and_bound_to_the_native_admission()
    {
        var company = new CompanyContext(); company.Set(Guid.NewGuid());
        using var db = new AccountingDbContext(new DbContextOptionsBuilder<AccountingDbContext>()
            .UseSqlServer("Server=synthetic.invalid;Database=SYNTHETIC;Integrated Security=true;TrustServerCertificate=true").Options, company);
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AccountingFiscalClassificationRevisionRow))!;
        Assert.Equal(new[] { "CompanyId", "SourceDocumentId", "SourceLineId", "Version" }, entity.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.Single(entity.GetDeclaredQueryFilters());
        Assert.Contains(entity.GetForeignKeys(), fk => fk.PrincipalEntityType.ClrType == typeof(AccountingSourceDocumentAdmissionRow)
            && fk.Properties.Select(x => x.Name).SequenceEqual(["CompanyId", "SourceDocumentId"]));
        Assert.DoesNotContain(entity.GetProperties(), property => property.Name.Contains("AccountId", StringComparison.Ordinal)
            || property.Name.Contains("Stock", StringComparison.Ordinal) || property.Name.Contains("Amount", StringComparison.Ordinal));
    }
    [Theory]
    [InlineData("quantity")] [InlineData("profile")] [InlineData("company")] [InlineData("posted")]
    [InlineData("duplicate-purpose")] [InlineData("hash")]
    public void Retained_revision_cannot_lose_quantity_or_mix_another_source_or_posted_state(string fault)
    {
        var company = Guid.NewGuid(); var document = Guid.NewGuid(); var invoice = Guid.NewGuid(); var line = Guid.NewGuid();
        var proof = new AccountingSourceDocumentQuantityProofV1(line, Guid.NewGuid(), Guid.NewGuid(), 10m, Guid.NewGuid(), 1, 3);
        var state = new AccountingFiscalClassificationPostingStateV1(company, invoice, 5, document, 2, "AdmissionWaiting", null, null, null);
        var source = new AccountingFiscalClassificationSourceV1(company, invoice, line, "6", proof.UnitId, proof.UnitProfileId, 1, 3,
            10m, new DateOnly(2026, 11, 28), "goods", "production-input", document, 5, state, proof);
        var record = new AccountingFiscalClassificationRevisionV1(source, 1, [new("production-input", 7m), new("resale", 3m)],
            "SENTETIK-classifier", DateTimeOffset.Parse("2026-11-28T08:00:00+00:00"), "SENTETIK-correlation");
        Assert.True(AccountingFiscalClassificationSharesStoreV1.ValidShares(source, record.Shares));
        record = fault switch
        {
            "quantity" => record with { Shares = [new("production-input", 6m), new("resale", 3m)] },
            "profile" => record with { Source = source with { UnitProfileVersion = 2 } },
            "company" => record with { Source = source with { CompanyId = Guid.NewGuid() } },
            "posted" => record with { Source = source with { PostingState = state with { State = "Posted" } } },
            "duplicate-purpose" => record with { Shares = [new("resale", 7m), new("resale", 3m)] },
            _ => record,
        };
        var json = JsonSerializer.Serialize(record, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var row = new AccountingFiscalClassificationRevisionRow { CompanyId = company, SourceDocumentId = document, SourceLineId = line,
            Version = 1, RecordJson = json, RecordHash = fault == "hash" ? new string('0', 64) : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant() };
        Assert.Throws<AccountingStoreException>(() => AccountingFiscalClassificationSharesStoreV1.Restore(row));
    }
}
