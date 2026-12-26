using System.Data;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// Q-19 v2.4: the opening approval's stock fence. It opens ONE SERIALIZABLE transaction on Inventory's own context and runs,
/// inside it, the two owner reads the opening gate uses (<see cref="InventoryNonOpeningMovementReadPort"/> and
/// <see cref="InventoryCompanyStockValueReadPort"/>). Under SERIALIZABLE every row and key range those reads touched keeps its
/// shared (range) lock until the transaction ends (RCSI does not apply to it), so no write that would change what they read
/// can commit meanwhile: a new movement row of the company (its key range is locked), a balance, pool, ledger, cost stamp or
/// transfer row of the company (their rows and ranges are locked). The stock write paths therefore wait (they take their
/// normal exclusive locks; nothing changes there) only while the fence is held, i.e. during the opening approval's save. The
/// fence writes nothing; disposing it rolls the empty transaction back, which releases every lock. A read that fails (a
/// deadlock victim included) leaves nothing held and answers not held (the approval answers 503).
/// </summary>
internal sealed class InventoryOpeningApprovalStockFencePort(
    InventoryDbContext dbContext,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IErpAuthorityRevalidationService authority,
    TimeProvider timeProvider) : IInventoryOpeningApprovalStockFencePortV1
{
    public async Task<IInventoryOpeningApprovalStockFenceV1> EnterAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || dbContext.Database.CurrentTransaction is not null)
        {
            return Fence.NotHeld;
        }

        IDbContextTransaction? transaction = null;
        try
        {
            transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            var movements = await new InventoryNonOpeningMovementReadPort(dbContext, companyContext).ReadAsync(cancellationToken);
            var value = await new InventoryCompanyStockValueReadPort(dbContext, companyContext, currentUser, authority, timeProvider)
                .ReadCurrentAsync(cancellationToken);
            return new Fence(transaction, movements, value);
        }
        catch (Exception failure)
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync(CancellationToken.None);
                await transaction.DisposeAsync();
            }

            if (failure is OperationCanceledException)
            {
                throw;
            }

            return Fence.NotHeld;
        }
    }

    private sealed class Fence(
        IDbContextTransaction? transaction,
        InventoryNonOpeningMovementAnswerV1 movements,
        InventoryCompanyStockValueAnswerV1 stockValue) : IInventoryOpeningApprovalStockFenceV1
    {
        public static Fence NotHeld => new Fence(null, InventoryNonOpeningMovementAnswerV1.Denied(), InventoryCompanyStockValueAnswerV1.Denied());

        private IDbContextTransaction? transaction = transaction;

        public bool Held => transaction is not null;

        public InventoryNonOpeningMovementAnswerV1 Movements { get; } = movements;

        public InventoryCompanyStockValueAnswerV1 StockValue { get; } = stockValue;

        public async ValueTask DisposeAsync()
        {
            if (transaction is { } held)
            {
                transaction = null;
                try
                {
                    await held.RollbackAsync(CancellationToken.None);
                }
                finally
                {
                    await held.DisposeAsync();
                }
            }
        }
    }
}
