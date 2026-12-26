using System.Text.RegularExpressions;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Purchasing.UnitTests;

public sealed class PurchaseReceiptCostClassMigrationTests
{
    [Fact]
    public void The_column_is_empty_for_older_labels_and_the_check_lists_exactly_the_receipt_classes()
    {
        var migration = new AddPurchaseReceiptCostClass();
        var column = Assert.IsType<AddColumnOperation>(migration.UpOperations[0]);
        Assert.Equal(("PurchaseGoodsReceiptBatchLabels", "CostClass", true, PurchaseReceiptCostClassV1.MaxLength),
            (column.Table, column.Name, column.IsNullable, column.MaxLength));
        var check = Assert.IsType<AddCheckConstraintOperation>(migration.UpOperations[1]);
        Assert.Equal(PurchasingDbContext.ReceiptCostClassCheck, check.Sql);
        Assert.Equal(PurchaseReceiptCostClassV1.All, Regex.Matches(check.Sql, "N'([^']*)'").Select(match => match.Groups[1].Value));
        Assert.All(PurchaseReceiptCostClassV1.All, code => Assert.True(code.Length <= PurchaseReceiptCostClassV1.MaxLength));
        Assert.Equal(2, migration.UpOperations.Count);
    }

    [Fact]
    public void The_migrations_Down_refuses_first_while_a_label_or_an_orderless_receipt_has_a_class()
    {
        var migration = new AddPurchaseReceiptCostClass();
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52774", guard, StringComparison.Ordinal);
        Assert.Contains("[PurchaseGoodsReceiptBatchLabels] WITH (UPDLOCK, HOLDLOCK) WHERE [CostClass] IS NOT NULL", guard, StringComparison.Ordinal);
        Assert.Contains("[UnorderedPhysicalReceipts] WITH (UPDLOCK, HOLDLOCK) WHERE [RecordJson] LIKE", guard, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
    }
}
