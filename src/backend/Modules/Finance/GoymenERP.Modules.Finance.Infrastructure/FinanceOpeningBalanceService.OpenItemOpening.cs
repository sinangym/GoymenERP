using GoymenERP.Modules.Finance.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

public sealed partial class FinanceOpeningBalanceService
{
    internal const string OpeningOpenItemsExist = "opening_open_items_exist";

    private static readonly string[] OpeningOpenItemSourceKinds =
    [
        FinanceOpenItemSourceKinds.OpeningReceivableInvoice, FinanceOpenItemSourceKinds.OpeningPayableInvoice,
        FinanceOpenItemSourceKinds.OpeningCustomerAdvance, FinanceOpenItemSourceKinds.OpeningCustomerOverpayment,
        FinanceOpenItemSourceKinds.OpeningSupplierAdvance, FinanceOpenItemSourceKinds.OpeningSupplierOverpayment,
        FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable,
    ];

    /// <summary>
    /// FNS-D23/YOL-D52 and P2-e: a party account's opening in one currency is recorded once, either as one balance or as open
    /// items, never both. The open item opening batch refuses a line while a proposed or approved party balance exists; this is
    /// the reverse: a party balance is refused while a live (not released) open item opening batch line or a recorded opening
    /// open item holds that account and currency.
    /// <para>
    /// No lock is needed between the two paths because each side's claim is durable before the other side's final write: a
    /// batch line exists from the batch's submit until it is released, and an opening open item is only written from such a
    /// line; a party balance is proposed (committed) before it can be approved. The approval reads here under
    /// FinanceTreasuryTransaction's SERIALIZABLE transaction and the batch re-checks proposed balances in each line's own
    /// transaction, so whichever final write comes second sees the other side's earlier claim and refuses.
    /// </para>
    /// </summary>
    private async Task<bool> OpenItemOpeningHoldsAsync(Guid companyAccountId, Guid currencyId, CancellationToken cancellationToken) =>
        await dbContext.OpenItemOpeningBatchLines.AsNoTracking()
            .AnyAsync(line => !line.Released && line.CompanyAccountId == companyAccountId && line.CurrencyId == currencyId,
                cancellationToken)
        || await dbContext.OpenItems.AsNoTracking()
            .AnyAsync(item => item.CompanyAccountId == companyAccountId && item.CurrencyId == currencyId
                && OpeningOpenItemSourceKinds.Contains(item.SourceKind), cancellationToken);
}
