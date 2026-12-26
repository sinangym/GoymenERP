using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// YOL-D259: the admission receipt's document date and normalised document number are two nullable columns added by pure
/// DDL with a non-unique lookup index; the migration's Down refuses (THROW 52752) while either is set — its first and only
/// SQL step. SENTETIK values only.
/// </summary>
public sealed class FinanceInvoiceAdmissionDocumentIdentityPersistenceModelTests
{
    [Fact]
    public void The_document_identity_migration_adds_two_nullable_receipt_columns_a_non_unique_index_and_a_THROW_52752_Down_guard_first()
    {
        var migration = new AddInvoiceAdmissionDocumentIdentity();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var added = migration.UpOperations.OfType<AddColumnOperation>().ToList();
        Assert.All(added, column => Assert.True(column.IsNullable));
        Assert.Equal(["OpenItemSourceBatches.DocumentDate:date", "OpenItemSourceBatches.SourceDocumentNo:nvarchar(64)"],
            added.Select(x => $"{x.Table}.{x.Name}:{x.ColumnType}").Order(StringComparer.Ordinal));
        var index = Assert.Single(migration.UpOperations.OfType<CreateIndexOperation>());
        Assert.False(index.IsUnique);
        Assert.Equal(["CompanyId", "SourceDocumentNo"], index.Columns);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("[OpenItemSourceBatches]", guard);
        Assert.Contains("THROW 52752", guard);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
    }

    // FNS-D293: the stored form keeps the dash as recorded; the comparison form drops it, as Purchasing's duplicate rule does.
    [Theory]
    [InlineData(" snt 2026 000000001 ", "SNT2026000000001", "SNT2026000000001")]
    [InlineData("SNT2026000000001", "SNT2026000000001", "SNT2026000000001")]
    [InlineData("ab-\t12\u00a0x", "AB-12X", "AB12X")]
    [InlineData("007/1.2", "007/1.2", "007/1.2")]
    [InlineData(" - ", "-", null)]
    [InlineData("   ", null, null)]
    [InlineData(null, null, null)]
    public void A_document_number_is_stored_and_compared_without_whitespace_in_upper_case_and_compared_without_dashes(string? value,
        string? stored, string? compared)
    {
        Assert.Equal(stored, FinanceInvoiceDocumentNumber.Stored(value));
        Assert.Equal(compared, FinanceInvoiceDocumentNumber.Normalize(value));
        // A stored number compares equal to the number it was stored from.
        Assert.Equal(compared, FinanceInvoiceDocumentNumber.Normalize(stored));
    }

    [Fact]
    public void A_payable_document_is_its_suppliers_a_receivable_one_the_companys_and_each_has_its_own_lock()
    {
        Guid company = Guid.NewGuid(), first = Guid.NewGuid(), second = Guid.NewGuid();
        FinanceInvoiceDocumentIdentity Of(bool receivable, Guid party, string number, Guid? owner = null) =>
            FinanceInvoiceDocumentIdentity.Of(owner ?? company, receivable, party, number)!.Value;

        Assert.Equal(Of(false, first, "snt-1"), Of(false, first, "SNT 1"));
        Assert.Equal(Of(false, first, "snt-1").LockResource, Of(false, first, "SNT 1").LockResource);
        Assert.Equal(Of(true, first, "SNT1"), Of(true, second, "SNT1"));
        var distinct = new[]
        {
            Of(false, first, "SNT1"), Of(false, second, "SNT1"), Of(true, first, "SNT1"), Of(false, first, "SNT01"),
            Of(false, first, "SNT1", owner: Guid.NewGuid()),
        };
        Assert.Equal(distinct.Length, distinct.Select(document => document.LockResource).Distinct(StringComparer.Ordinal).Count());
        Assert.All(distinct, document => Assert.True(document.LockResource.Length <= 255));
        Assert.Null(FinanceInvoiceDocumentIdentity.Of(company, true, first, " - "));
    }
}
