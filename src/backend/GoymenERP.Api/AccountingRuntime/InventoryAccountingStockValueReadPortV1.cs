using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Api.AccountingRuntime;

/// <summary>
/// İP-08 / M1b host adapter: answers Accounting's <see cref="IAccountingStockValueReadPortV1"/> through Inventory's own
/// contract (<see cref="IInventoryCompanyStockValueReadPortV1"/>; no Inventory table is read here and nothing is valued
/// here). Inventory measures its own cost-disclosure permission for the server's actor and reads only the server-resolved
/// company. Only the company-base-currency valuation is the stock's book figure: the other cost-currency valuations are
/// parallel valuations of the SAME stock, so adding them as further sub-ledger currencies would report stock that the
/// ledger never carries in that currency (they are left out, never converted). An unreadable base valuation is
/// Unavailable, never a zero.
/// </summary>
public sealed class InventoryAccountingStockValueReadPortV1(IInventoryCompanyStockValueReadPortV1 inventory)
    : IAccountingStockValueReadPortV1
{
    public async Task<AccountingSubledgerReadAnswerV1> ReadCurrentAsync(Guid companyId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (companyId == Guid.Empty)
        {
            return AccountingSubledgerReadAnswerV1.Denied();
        }

        var answer = await inventory.ReadCurrentAsync(cancellationToken);
        if (answer is null)
        {
            return AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable);
        }

        if (answer.Outcome == InventoryCompanyStockValueOutcomeV1.Denied)
        {
            return AccountingSubledgerReadAnswerV1.Denied();
        }

        if (answer.Outcome != InventoryCompanyStockValueOutcomeV1.Found || answer.CompanyId != companyId
            || answer.ReadAtUtc is not { } readAt
            || answer.Valuations.Where(valuation => valuation.IsCompanyBaseCurrency).ToArray() is not [var book]
            || book.Status != InventoryCompanyStockValuationStatusV1.Value || book.Amount is not { } amount || amount < 0m)
        {
            return AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable);
        }

        return AccountingSubledgerReadAnswerV1.Found([new AccountingSubledgerBalanceV1(book.CurrencyId, amount)], readAt);
    }
}
