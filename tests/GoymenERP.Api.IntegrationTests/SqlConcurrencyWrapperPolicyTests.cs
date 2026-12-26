using System.Reflection;
using GoymenERP.Api.ManufacturingRuntime;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Manufacturing.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Work.Infrastructure.Delegations;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>Pure owner-local exception policies, not SQL rollback or endpoint acceptance evidence.</summary>
public sealed class SqlConcurrencyWrapperPolicyTests
{
    [Theory]
    [InlineData(1205, 0)]
    [InlineData(1205, 1)]
    [InlineData(1205, 2)]
    [InlineData(1205, 3)]
    [InlineData(1222, 0)]
    [InlineData(1222, 1)]
    [InlineData(1222, 2)]
    [InlineData(1222, 3)]
    [InlineData(2601, 0)]
    [InlineData(2601, 1)]
    [InlineData(2601, 2)]
    [InlineData(2601, 3)]
    [InlineData(547, 0)]
    [InlineData(547, 1)]
    [InlineData(547, 2)]
    [InlineData(547, 3)]
    [InlineData(-2, 0)]
    [InlineData(-2, 1)]
    [InlineData(-2, 2)]
    [InlineData(-2, 3)]
    public void Reviewed_query_and_save_wrappers_keep_each_owners_existing_sql_number_policy(int number, int shape)
    {
        var sql = SqlFailure(number);
        Exception error = shape switch
        {
            0 => sql,
            1 => new DbUpdateException("SENTETIK save", sql),
            2 => new InvalidOperationException("SENTETIK query wrapper", sql),
            3 => new InvalidOperationException("SENTETIK save wrapper", new DbUpdateException("SENTETIK save", sql)),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
        // Finance has always treated direct DbException/DbUpdateException as nonterminal unavailable.
        Assert.Equal(shape is 0 or 1 || number is 1205 or 1222,
            FinanceTreasuryTransaction.IsTreasuryDatabaseFailure(error));
        Assert.Equal(number == 1205, AccountingStore.IsPeriodTransactionDeadlock(error));
        Assert.Equal(number == 1205, AccountingFiscalCorrectionStoreV1.IsFiscalCorrectionDeadlock(error));
        Assert.Equal(number is 1205 or 1222, ManufacturingCostGenerationHost.IsCostGenerationSqlConcurrencyFailure(error));
        Assert.Equal(number == 1205, InventorySubcontractAllocationReleaseStoreV1.IsSubcontractReleaseDeadlock(error));
        // A bounded native lease wait (1222) is the same retryable concurrent change as a deadlock victim for Work delegation.
        Assert.Equal(number is 1205 or 1222, WorkDelegationServiceV1.IsDelegationDeadlock(error));
        Assert.Equal(number, SalesStore.SqlNumber(error));
        Assert.Equal(number == 1205, InventoryPurchaseInvoiceCostStoreV1.IsUnorderedBaseUnitDeadlock(error));
        // Purchasing asks Inventory to take a cancelled invoice out: a lost race is told in all four shapes, a duplicate only in the save's.
        Assert.Equal(number == 1205 || (number == 2601 && shape == 1), InventoryPurchaseInvoiceCancellationParticipant.IsConcurrentChange(error));
        Assert.Equal(number == 1205, FinanceCashAccountService.IsCashDecisionDeadlock(error));
        Assert.Equal(number == 1205, FinanceBankAccountService.IsBankApprovalDeadlock(error));
        Assert.Equal(number == 1205, FinanceTreasuryTransaction.IsDeadlockVictim(error));
        Assert.Equal(number == 1205, PurchasingStore.MixedDeadlock(error));
        // The manual queue owner refuses a raw bounded lock wait (1222) like a deadlock victim; its wrappers follow.
        Assert.Equal(number is 1205 or 1222, ManufacturingStore.IsQueueSqlConcurrencyFailure(error));
    }

    [Fact]
    public void Unrelated_exceptions_cancellation_and_unreviewed_wrapper_depth_are_not_sql_concurrency()
    {
        var sql = SqlFailure(1205);
        Exception[] errors =
        [
            new InvalidOperationException("SENTETIK domain invariant"),
            new OperationCanceledException("SENTETIK cancellation", sql),
            new UnauthorizedAccessException("SENTETIK authority", sql),
            new AggregateException(sql),
            new InvalidOperationException("SENTETIK wrong wrapper", new UnauthorizedAccessException("SENTETIK authority", sql)),
            new InvalidOperationException("SENTETIK extra depth", new InvalidOperationException("SENTETIK nested", sql)),
        ];
        Assert.All(errors, error =>
        {
            Assert.False(FinanceTreasuryTransaction.IsTreasuryDatabaseFailure(error));
            Assert.False(AccountingStore.IsPeriodTransactionDeadlock(error));
            Assert.False(AccountingFiscalCorrectionStoreV1.IsFiscalCorrectionDeadlock(error));
            Assert.False(ManufacturingCostGenerationHost.IsCostGenerationSqlConcurrencyFailure(error));
            Assert.False(InventorySubcontractAllocationReleaseStoreV1.IsSubcontractReleaseDeadlock(error));
            Assert.False(WorkDelegationServiceV1.IsDelegationDeadlock(error));
            Assert.Null(SalesStore.SqlNumber(error));
            Assert.False(InventoryPurchaseInvoiceCostStoreV1.IsUnorderedBaseUnitDeadlock(error));
            Assert.False(FinanceCashAccountService.IsCashDecisionDeadlock(error));
            Assert.False(FinanceBankAccountService.IsBankApprovalDeadlock(error));
            Assert.False(FinanceTreasuryTransaction.IsDeadlockVictim(error));
            Assert.False(PurchasingStore.MixedDeadlock(error));
            Assert.False(ManufacturingStore.IsQueueSqlConcurrencyFailure(error));
        });
        var ordinarySave = new DbUpdateException("SENTETIK non-SQL save");
        Assert.True(FinanceTreasuryTransaction.IsTreasuryDatabaseFailure(ordinarySave));
        Assert.False(AccountingStore.IsPeriodTransactionDeadlock(ordinarySave));
        Assert.False(AccountingFiscalCorrectionStoreV1.IsFiscalCorrectionDeadlock(ordinarySave));
        Assert.False(ManufacturingCostGenerationHost.IsCostGenerationSqlConcurrencyFailure(ordinarySave));
        Assert.False(InventorySubcontractAllocationReleaseStoreV1.IsSubcontractReleaseDeadlock(ordinarySave));
        Assert.False(WorkDelegationServiceV1.IsDelegationDeadlock(ordinarySave));
        Assert.Null(SalesStore.SqlNumber(ordinarySave));
        Assert.False(InventoryPurchaseInvoiceCostStoreV1.IsUnorderedBaseUnitDeadlock(ordinarySave));
        Assert.False(FinanceCashAccountService.IsCashDecisionDeadlock(ordinarySave));
        Assert.False(FinanceBankAccountService.IsBankApprovalDeadlock(ordinarySave));
        Assert.False(FinanceTreasuryTransaction.IsDeadlockVictim(ordinarySave));
        Assert.False(PurchasingStore.MixedDeadlock(ordinarySave));
        Assert.False(ManufacturingStore.IsQueueSqlConcurrencyFailure(ordinarySave));
    }

    // Same installed-SqlClient construction pattern as the existing deterministic Logistics deadlock fixture.
    internal static SqlException SqlFailure(int number)
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var error = typeof(SqlError).GetConstructor(hidden,
                [typeof(int), typeof(byte), typeof(byte), typeof(string), typeof(string), typeof(string), typeof(int), typeof(Exception)])
            ?.Invoke([number, (byte)51, (byte)13, "SENTETIK", "SENTETIK SQL failure", string.Empty, 0, null])
            ?? throw new InvalidOperationException("SqlError constructor is not available.");
        var errors = typeof(SqlErrorCollection).GetConstructor(hidden, Type.EmptyTypes)?.Invoke(null)
            ?? throw new InvalidOperationException("SqlErrorCollection constructor is not available.");
        (typeof(SqlErrorCollection).GetMethod("Add", hidden, [typeof(SqlError)])
            ?? throw new InvalidOperationException("SqlErrorCollection.Add is not available.")).Invoke(errors, [error]);
        return typeof(SqlException).GetMethod("CreateException", BindingFlags.Static | BindingFlags.NonPublic,
                [typeof(SqlErrorCollection), typeof(string)])?.Invoke(null, [errors, "16.00.0000"]) as SqlException
            ?? throw new InvalidOperationException("SqlException.CreateException is not available.");
    }
}
