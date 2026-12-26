using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Api.AccountingRuntime;

/// <summary>
/// Q-19 küçük paket (a) host adapter: answers Accounting's <see cref="IAccountingOpeningCountDatesPortV1"/> through
/// Inventory's own <see cref="IInventoryApprovedOpeningCountDatesReadPortV1"/>; no Inventory table is read here. A denied,
/// foreign or failed answer is Unknown (the state then lists Inventory as Unavailable).
/// </summary>
public sealed class InventoryAccountingOpeningCountDatesPortV1(IInventoryApprovedOpeningCountDatesReadPortV1 inventory)
    : IAccountingOpeningCountDatesPortV1
{
    public async Task<AccountingOpeningCountDatesAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (companyId == Guid.Empty)
        {
            return AccountingOpeningCountDatesAnswerV1.Unknown;
        }

        InventoryApprovedOpeningCountDatesAnswerV1 answer;
        try
        {
            answer = await inventory.ReadAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return AccountingOpeningCountDatesAnswerV1.Unknown;
        }

        return answer is { Outcome: InventoryApprovedOpeningCountDatesOutcomeV1.Found } && answer.CompanyId == companyId
            ? new AccountingOpeningCountDatesAnswerV1(true,
                [.. answer.Batches.Select(batch => new AccountingOpeningCountDateV1(batch.BatchId, batch.CountedOn))])
            : AccountingOpeningCountDatesAnswerV1.Unknown;
    }
}
