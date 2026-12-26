using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Api.AccountingRuntime;

/// <summary>
/// Q-19 v2.4 host adapter: answers Accounting's <see cref="IAccountingOpeningStockFencePortV1"/> through Inventory's own
/// fence (<see cref="IInventoryOpeningApprovalStockFencePortV1"/>); no Inventory table is read or written here. The movement
/// answer is checked like <see cref="InventoryAccountingOpeningStockMovementReadPortV1"/> and the stock value is mapped by
/// <see cref="InventoryAccountingStockValueReadPortV1.MapAsync"/>, the same rule the gate's stock row used. A fence that is
/// not held, a denied, foreign or malformed answer, or a stock value that is not Found is Unavailable; the Inventory hold is
/// released at once then. Otherwise the hold is released when Accounting disposes the returned fence.
/// </summary>
public sealed class InventoryAccountingOpeningStockFencePortV1(
    IInventoryOpeningApprovalStockFencePortV1 inventory,
    AccountingAmountScaleVerifier scales) : IAccountingOpeningStockFencePortV1
{
    public async Task<IAccountingOpeningStockFenceV1> EnterAsync(Guid companyId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (companyId == Guid.Empty)
        {
            return new Fence(null, AccountingOpeningStockFenceAnswerV1.Unavailable());
        }

        var held = await inventory.EnterAsync(cancellationToken);
        try
        {
            var movements = held.Movements;
            if (!held.Held || movements is not { Outcome: InventoryNonOpeningMovementOutcomeV1.Found } || movements.CompanyId != companyId
                || movements.MovementCount < 0 || (movements.MovementCount == 0) != (movements.FirstOccurredAtUtc is null))
            {
                await held.DisposeAsync();
                return new Fence(null, AccountingOpeningStockFenceAnswerV1.Unavailable());
            }

            var value = await InventoryAccountingStockValueReadPortV1.MapAsync(companyId, held.StockValue, scales, cancellationToken);
            if (value.Outcome != AccountingSubledgerReadOutcomeV1.Found)
            {
                await held.DisposeAsync();
                return new Fence(null, AccountingOpeningStockFenceAnswerV1.Unavailable());
            }

            return new Fence(held, new AccountingOpeningStockFenceAnswerV1(AccountingOpeningStockFenceStatusesV1.Held,
                movements.MovementCount, value.Balances));
        }
        catch
        {
            await held.DisposeAsync();
            throw;
        }
    }

    private sealed class Fence(IInventoryOpeningApprovalStockFenceV1? held, AccountingOpeningStockFenceAnswerV1 answer)
        : IAccountingOpeningStockFenceV1
    {
        public AccountingOpeningStockFenceAnswerV1 Answer { get; } = answer;

        public ValueTask DisposeAsync() => held?.DisposeAsync() ?? ValueTask.CompletedTask;
    }
}
