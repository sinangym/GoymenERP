namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// H-2 (FNS-D204: "Hazine masası, kasa listesi, as-of bakiye"): the HTTP answer of
/// <c>GET /api/v1/finance/treasury-balances/{kind}/{accountId}</c>. It carries the authorized read
/// (<see cref="IFinanceTreasuryBalanceReadV1"/>, <c>finance.treasury-balance.read</c>) unchanged: <see cref="Balance"/> is the
/// internal treasury ledger's exact decimal text in the account's own currency (<see cref="CurrencyId"/>), never rounded,
/// converted or summed across accounts (FNS-D6); <see cref="ThroughDate"/> is the inclusive business date it was read
/// through, or null for every recorded fact. A ledger that cannot be told is a 503, never a zero balance.
/// </summary>
public sealed record FinanceTreasuryBalanceResponseV1(
    Guid CompanyId,
    FinanceTreasuryAccountKindV1 Kind,
    Guid AccountId,
    Guid CurrencyId,
    DateOnly? ThroughDate,
    string Balance)
{
    public static FinanceTreasuryBalanceResponseV1 From(FinanceTreasuryBalanceViewV1 view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return new(view.CompanyId, view.Kind, view.AccountId, view.CurrencyId, view.ThroughDate, view.Balance);
    }
}
