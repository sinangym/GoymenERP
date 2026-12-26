using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FNS-D150/D166: the advance amounts and the outgoing purpose are nullable columns added by pure DDL; the migration's Down
/// refuses (THROW 52689) while any is set — its first and only SQL step.
/// </summary>
public sealed class FinanceAdvanceAmountsPersistenceModelTests
{
    [Fact]
    public void The_advance_amount_migration_adds_nullable_columns_and_the_invoice_orders_table_and_its_Down_is_one_THROW_52689_guard_first()
    {
        var migration = new AddAdvanceAmountsAndOutgoingPurpose();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var added = migration.UpOperations.OfType<AddColumnOperation>().ToList();
        Assert.All(added, column => Assert.True(column.IsNullable));
        Assert.Equal(
            ["Allocations.AdvanceAmountText", "CustomerInstrumentMovements.AdvanceAmountText", "CustomerInstrumentMovements.Purpose",
             "GivenInstruments.AdvanceAmountText", "GivenInstruments.Purpose", "ManualBankPayments.AdvanceAmountText",
             "PaymentAllocations.AdvanceAmountText", "ReceiptDrafts.AdvanceAmountText"],
            added.Select(x => $"{x.Table}.{x.Name}").Order(StringComparer.Ordinal));
        Assert.Equal("InvoicePurchaseOrders",
            Assert.Single(migration.UpOperations.OfType<CreateTableOperation>()).Name);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("[InvoicePurchaseOrders]", guard);
        Assert.Contains("THROW 52689", guard);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        // inceleme: every EXISTS of the guard holds what it read until the drops; the purpose checks come and go here.
        Assert.Equal(7, guard.Split("WITH (UPDLOCK, HOLDLOCK)").Length - 1);
        Assert.Equal(["CustomerInstrumentMovements.CK_CustomerInstrumentMovements_Purpose", "GivenInstruments.CK_GivenInstruments_Purpose"],
            migration.UpOperations.OfType<AddCheckConstraintOperation>().Select(x => $"{x.Table}.{x.Name}").Order(StringComparer.Ordinal));
        Assert.All(migration.UpOperations.OfType<AddCheckConstraintOperation>(),
            check => Assert.Equal(FinanceDbContext.OutgoingPurposeCheck, check.Sql));
        Assert.Equal(2, migration.DownOperations.OfType<DropCheckConstraintOperation>().Count());
    }

    [Fact]
    public void The_model_limits_the_outgoing_purpose_to_the_three_contract_values_on_given_instruments_and_instrument_steps()
    {
        Assert.Equal("[Purpose] IS NULL OR [Purpose] IN (1,2,3)", FinanceDbContext.OutgoingPurposeCheck);
        Assert.Equal([1, 2, 3], Enum.GetValues<GoymenERP.Modules.Finance.Contracts.FinanceOutgoingPurposeV1>().Select(x => (int)x));
        var company = new CompanyContext();
        company.Set(Guid.Parse("c1500000-0000-4000-8000-000000000009"));
        using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;").Options, company);
        foreach (var (row, name) in new[]
                 {
                     (typeof(GivenInstrumentRow), "CK_GivenInstruments_Purpose"),
                     (typeof(CustomerInstrumentMovementRow), "CK_CustomerInstrumentMovements_Purpose"),
                 })
        {
            var check = Assert.Single(db.GetService<Microsoft.EntityFrameworkCore.Metadata.IDesignTimeModel>().Model.FindEntityType(row)!
                .GetCheckConstraints(), x => x.Name == name);
            Assert.Equal(FinanceDbContext.OutgoingPurposeCheck, check.Sql);
        }
    }
}
