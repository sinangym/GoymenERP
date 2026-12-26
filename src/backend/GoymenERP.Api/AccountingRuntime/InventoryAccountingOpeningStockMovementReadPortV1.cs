using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Api.AccountingRuntime;

/// <summary>
/// Q-19 host adapter: answers Accounting's <see cref="IAccountingOpeningStockMovementReadPortV1"/> through Inventory's own
/// contract (<see cref="IInventoryNonOpeningMovementReadPortV1"/>); no Inventory table is read or written here. A denied,
/// foreign or malformed owner answer is Unavailable, never "none".
/// </summary>
public sealed class InventoryAccountingOpeningStockMovementReadPortV1(IInventoryNonOpeningMovementReadPortV1 inventory)
    : IAccountingOpeningStockMovementReadPortV1
{
    public async Task<AccountingOpeningStockMovementAnswerV1> ReadAsync(Guid companyId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (companyId == Guid.Empty)
        {
            return AccountingOpeningStockMovementAnswerV1.Unavailable();
        }

        var answer = await inventory.ReadAsync(cancellationToken);
        if (answer is not { Outcome: InventoryNonOpeningMovementOutcomeV1.Found } || answer.CompanyId != companyId
            || answer.MovementCount < 0 || (answer.MovementCount == 0) != (answer.FirstOccurredAtUtc is null))
        {
            return AccountingOpeningStockMovementAnswerV1.Unavailable();
        }

        return new AccountingOpeningStockMovementAnswerV1(
            answer.MovementCount == 0 ? AccountingOpeningStockMovementStatusesV1.None : AccountingOpeningStockMovementStatusesV1.Exists,
            answer.MovementCount, answer.FirstOccurredAtUtc, answer.FirstSourceKind);
    }
}
