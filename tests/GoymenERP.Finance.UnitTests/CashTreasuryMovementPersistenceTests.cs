using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// E-35 (FNS-D206, FNS-D207): every manual payment, receipt and their money events carry a required treasury kind (Bank 0 is
/// the default of older rows), checked to Bank or Cash; a cash row carries no bank reference or POS fact; only a recorded cash
/// receipt has an approval state. The migration is pure DDL up and its Down refuses (52587) while cash data exists.
/// </summary>
public sealed class CashTreasuryMovementPersistenceTests
{
    [Fact]
    public void Each_movement_table_carries_a_required_checked_treasury_kind_and_the_receipt_its_approval_state()
    {
        using var context = Context();
        var model = context.GetService<IDesignTimeModel>().Model;
        foreach (var (type, check, sql) in new[]
                 {
                     (typeof(ManualBankPaymentRow), "CK_ManualBankPayments_TreasuryKind", FinanceDbContext.ManualBankPaymentTreasuryKindCheck),
                     (typeof(OutgoingMoneyEventRow), "CK_OutgoingMoneyEvents_TreasuryKind", FinanceDbContext.TreasuryKindCheck),
                     (typeof(OutgoingMoneyEventReversalRow), "CK_OutgoingMoneyEventReversals_TreasuryKind", FinanceDbContext.TreasuryKindCheck),
                     (typeof(ReceiptDraftRow), "CK_ReceiptDrafts_TreasuryKind", FinanceDbContext.ReceiptTreasuryKindCheck),
                     (typeof(MoneyEventRow), "CK_MoneyEvents_TreasuryKind", FinanceDbContext.MoneyEventTreasuryKindCheck),
                 })
        {
            var entity = model.FindEntityType(type)!;
            var property = entity.FindProperty("TreasuryKind")!;
            Assert.False(property.IsNullable);
            Assert.Equal(typeof(int), property.ClrType);
            Assert.Equal(sql, Assert.Single(entity.GetCheckConstraints(), constraint => constraint.Name == check).Sql);
        }

        var receipt = model.FindEntityType(typeof(ReceiptDraftRow))!;
        Assert.True(receipt.FindProperty(nameof(ReceiptDraftRow.ApprovalStatus))!.IsNullable);
        Assert.Equal(FinanceDbContext.IdentityCollation, receipt.FindProperty(nameof(ReceiptDraftRow.ApprovedBy))!.GetCollation());
        Assert.Equal(FinanceDbContext.ReceiptApprovalCheck,
            Assert.Single(receipt.GetCheckConstraints(), constraint => constraint.Name == "CK_ReceiptDrafts_Approval").Sql);
        Assert.Contains("[ApprovedBy] COLLATE Latin1_General_100_BIN2 <> [RecordedBy] COLLATE Latin1_General_100_BIN2",
            FinanceDbContext.ReceiptApprovalCheck, StringComparison.Ordinal);
        var pending = Assert.Single(receipt.GetIndexes(), index => index.GetDatabaseName() == "IX_ReceiptDrafts_PendingCashApproval");
        Assert.Equal("[ApprovalStatus] = 1", pending.GetFilter());
    }

    [Fact]
    public void The_cash_treasury_migration_is_pure_ddl_up_and_its_Down_refuses_first_while_cash_data_exists()
    {
        var migration = new AddCashTreasuryMovements();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        Assert.All(migration.UpOperations.OfType<AddColumnOperation>().Where(column => column.Name == "TreasuryKind"),
            column => Assert.Equal((false, (object?)0), (column.IsNullable, column.DefaultValue)));
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
        Assert.Contains("THROW 52587", guard.Sql, StringComparison.Ordinal);
        foreach (var table in new[] { "ManualBankPayments", "OutgoingMoneyEvents", "OutgoingMoneyEventReversals", "ReceiptDrafts", "MoneyEvents" })
            Assert.Contains($"[finance].[{table}] WHERE [TreasuryKind] <> 0", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[ApprovalStatus] IS NOT NULL", guard.Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void A_cash_receipt_rejection_is_its_own_unique_checked_record_and_its_migration_refuses_Down_first_while_one_exists()
    {
        using var context = Context();
        var entity = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(ReceiptRejectionRow))!;
        Assert.Equal(("finance", "ReceiptRejections"), (entity.GetSchema(), entity.GetTableName()));
        Assert.Equal(FinanceDbContext.ReceiptRejectionCheck,
            Assert.Single(entity.GetCheckConstraints(), constraint => constraint.Name == "CK_ReceiptRejections_Shape").Sql);
        Assert.Contains("[RejectedBy] COLLATE Latin1_General_100_BIN2 <> [RecordedBy] COLLATE Latin1_General_100_BIN2",
            FinanceDbContext.ReceiptRejectionCheck, StringComparison.Ordinal);
        foreach (var name in new[] { "UX_ReceiptRejections_Original", "UX_ReceiptRejections_Reversal" })
            Assert.True(Assert.Single(entity.GetIndexes(), index => index.GetDatabaseName() == name).IsUnique);
        Assert.Equal(FinanceDbContext.IdentityCollation, entity.FindProperty(nameof(ReceiptRejectionRow.RejectedBy))!.GetCollation());

        var migration = new AddCashReceiptRejections();
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 52589", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[finance].[ReceiptRejections]", guard.Sql, StringComparison.Ordinal);
    }

    private static FinanceDbContext Context()
    {
        var company = new CompanyContext();
        company.Set(Guid.Parse("11111111-1111-1111-1111-111111111111"));
        return new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=SENTETIK;Database=SENTETIK;Trusted_Connection=True;TrustServerCertificate=True").Options, company);
    }
}
