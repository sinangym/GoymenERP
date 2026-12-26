using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FNS-D253 / FNS-D289: what a supplier still has to give back — the one reading for every new advance.
/// <list type="bullet">
/// <item><b>Returns:</b> the part of accepted supplier returns their invoice no longer held (due from the supplier), less the
/// receipts marked as paying them (FNS-D312, <see cref="FinanceSupplierReturnRefunds"/>).</item>
/// <item><b>Cancelled orders:</b> what is left of the advances linked to a cancelled order, less their marked refunds.</item>
/// </list>
/// Gross and counted once (10,000.00 + 5,000.00 = 15,000.00): never netted against what the company owes. The advance of an order
/// that goes on, or was closed without being cancelled, is separate information, no debt. Per currency, never converted; the supplier is judged over all its accounts
/// and currencies. Unreadable amounts and an order whose state is unknown make the whole answer unknown (null), never zero.
/// <para>
/// <b>What a new advance is</b> (ASSUMPTION-FNSD253-2, reversible): the part of a payment above the supplier's open invoice debt in
/// its currency, after everything that already uses that debt (<see cref="FinancePassivePartyGate.RoomAsync"/>). Paying a real debt
/// is never stopped. Finance holds no "disputed" or "cancellation pending" mark on an invoice; such an invoice counts while open.
/// </para>
/// </summary>
internal static class FinanceSupplierRefundDebt
{
    /// <summary>One currency's figures; the open and closed orders' advances are information only.</summary>
    internal sealed record Debt(Guid CurrencyId, FinanceExactDecimalText Returns, FinanceExactDecimalText CancelledOrders,
        FinanceExactDecimalText OpenOrders, FinanceExactDecimalText ClosedOrders)
    {
        internal FinanceExactDecimalText Total => Returns.Add(CancelledOrders);
    }

    internal static FinanceSupplierRefundDebtViewV1 View(IReadOnlyList<Debt>? debts) => debts is null ? new(false, [])
        : new(true, [.. debts.Select(x => new FinanceSupplierRefundDebtLineV1(x.CurrencyId, x.Total.Text, x.Returns.Text,
            x.CancelledOrders.Text, x.OpenOrders.Text, x.ClosedOrders.Text))]);

    internal static async Task<IReadOnlyList<Debt>?> MeasureAsync(FinanceDbContext database, IFinancePurchaseOrderReadPortV1? orders,
        Guid companyId, Guid partyId, CancellationToken cancellationToken)
    {
        if (await FinanceSupplierReturnRefunds.OfPartyAsync(database, companyId, partyId, cancellationToken) is not { } returns) return null;
        var totals = new SortedDictionary<Guid, Debt>();
        Debt Of(Guid currency) => totals.TryGetValue(currency, out var value) ? value : new(currency, Zero(), Zero(), Zero(), Zero());
        foreach (var row in returns)
        {
            if (row.Left.IsZero) continue;
            var sum = Of(row.CurrencyId);
            totals[row.CurrencyId] = sum with { Returns = sum.Returns.Add(row.Left) };
        }

        var links = await database.SupplierAdvanceLinks.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.PartyId == partyId)
            .Select(x => new { x.PaymentId, x.PurchaseOrderId, x.CompanyAccountId, x.CurrencyId }).ToListAsync(cancellationToken);
        var states = new Dictionary<Guid, FinancePurchaseOrderStateV1>();
        foreach (var account in links.GroupBy(x => (x.CompanyAccountId, x.CurrencyId)))
        {
            if (await FinanceAdvanceRefundsV1.OpenAdvancesAsync(database, companyId, account.Key.CompanyAccountId, account.Key.CurrencyId,
                    cancellationToken) is not { } advances)
                return null;
            var left = advances.ToDictionary(x => x.PaymentId, x => x.Left);
            foreach (var link in account)
            {
                // Not recorded yet, reversed, transferred or used up: nothing of it is out.
                if (!left.TryGetValue(link.PaymentId, out var rest) || rest.IsZero) continue;
                if (!states.TryGetValue(link.PurchaseOrderId, out var state))
                {
                    if (await StateAsync(orders, companyId, link.PurchaseOrderId, cancellationToken) is not { } read) return null;
                    states[link.PurchaseOrderId] = state = read;
                }
                var sum = Of(link.CurrencyId);
                totals[link.CurrencyId] = state switch
                {
                    FinancePurchaseOrderStateV1.Cancelled => sum with { CancelledOrders = sum.CancelledOrders.Add(rest) },
                    FinancePurchaseOrderStateV1.Closed or FinancePurchaseOrderStateV1.FullyInvoiced =>
                        sum with { ClosedOrders = sum.ClosedOrders.Add(rest) },
                    _ => sum with { OpenOrders = sum.OpenOrders.Add(rest) },
                };
            }
        }
        return [.. totals.Values];
    }

    /// <summary>Whether the supplier has any return credit or linked advance at all: without one it owes nothing back.</summary>
    internal static async Task<bool> MayOweAsync(FinanceDbContext database, Guid companyId, Guid partyId, CancellationToken cancellationToken) =>
        await database.CustomerReturnCredits.AsNoTracking().AnyAsync(x => x.CompanyId == companyId && x.PartyId == partyId
            && x.SourceKind == FinanceCustomerReturnCreditRules.SupplierSourceKind, cancellationToken)
        || await database.SupplierAdvanceLinks.AsNoTracking().AnyAsync(x => x.CompanyId == companyId && x.PartyId == partyId, cancellationToken);

    /// <summary>
    /// A manual supplier payment, measured at its approval and again at its record under the account lock: while the supplier owes
    /// a refund (in any currency), what passes its open invoice debt needs a link to an open order. Returns what was measured, so
    /// the approval can keep it.
    /// </summary>
    internal static async Task<((CommandOutcome Outcome, ValidationIssue Issue)? Refusal, IReadOnlyList<Debt> Debts)> PaymentRefusalAsync(
        FinanceDbContext database, IFinancePurchaseOrderReadPortV1? orders, ManualBankPaymentRow payment, bool recording,
        CancellationToken cancellationToken)
    {
        if (payment.Purpose == (int)ManualBankPaymentPurpose.CustomerAdvanceRefund) return (null, []);
        var debts = await MeasureAsync(database, orders, payment.CompanyId, payment.PartyId, cancellationToken);
        if (debts is not null && debts.All(x => x.Total.IsZero)) return (null, debts);
        var unavailable = (CommandOutcome.Unavailable, new ValidationIssue("money.amount", FinanceSupplierRefundDebtCodesV1.Unavailable));
        switch (await AdvanceAsync(database, payment.CompanyId, payment.PartyId, payment.CompanyAccountId, payment.CurrencyId,
                    payment.AmountText, payment.Id, countApproved: !recording, cancellationToken))
        {
            case false: return (null, debts ?? []);
            case null: return (unavailable, debts ?? []);
        }
        if (debts is null) return (unavailable, []);
        var order = await database.SupplierAdvanceLinks.AsNoTracking()
            .Where(x => x.CompanyId == payment.CompanyId && x.PaymentId == payment.Id).Select(x => (Guid?)x.PurchaseOrderId)
            .SingleOrDefaultAsync(cancellationToken);
        if (order is { } id)
        {
            if (await StateAsync(orders, payment.CompanyId, id, cancellationToken) is not { } state) return (unavailable, debts);
            if (state == FinancePurchaseOrderStateV1.Open) return (null, debts);
        }
        return ((CommandOutcome.ValidationFailed, new ValidationIssue("money.amount", FinanceSupplierRefundDebtCodesV1.OrderRequired)), debts);
    }

    /// <summary>
    /// A cheque, note or endorsement: while the supplier owes a refund, none is given as an advance, nor for more than the open
    /// invoice debt (it cannot be bound to an order before FNS-D288). Null: go on.
    /// </summary>
    internal static async Task<(CommandOutcome Outcome, ValidationIssue Issue)?> InstrumentRefusalAsync(FinanceDbContext database,
        IFinancePurchaseOrderReadPortV1? orders, Guid companyId, Guid partyId, Guid companyAccountId, MoneyText money,
        FinanceOutgoingPurposeV1? purpose, CancellationToken cancellationToken)
    {
        if (purpose == FinanceOutgoingPurposeV1.CustomerAdvanceRefund) return null;
        var debts = await MeasureAsync(database, orders, companyId, partyId, cancellationToken);
        if (debts is not null && debts.All(x => x.Total.IsZero)) return null;
        bool? advance = purpose == FinanceOutgoingPurposeV1.SupplierAdvance ? true
            : await AdvanceAsync(database, companyId, partyId, companyAccountId, money.CurrencyId, money.Amount, null, countApproved: true,
                cancellationToken);
        if (advance == false) return null;
        return debts is null || advance is null
            ? (CommandOutcome.Unavailable, new ValidationIssue("purpose", FinanceSupplierRefundDebtCodesV1.Unavailable))
            : (CommandOutcome.ValidationFailed, new ValidationIssue("purpose", FinanceSupplierRefundDebtCodesV1.InstrumentAdvance));
    }

    /// <summary>Whether the amount passes the supplier's open invoice debt still free in its currency; null when that is unreadable.</summary>
    private static async Task<bool?> AdvanceAsync(FinanceDbContext database, Guid companyId, Guid partyId, Guid companyAccountId,
        Guid currencyId, string amountText, Guid? exceptPaymentId, bool countApproved, CancellationToken cancellationToken)
    {
        var (_, room) = await FinancePassivePartyGate.RoomAsync(database, companyId, partyId, companyAccountId, currencyId,
            FinancePassivePartyGate.Direction.Outgoing, exceptPaymentId, cancellationToken, countApproved);
        return room is { } usable && FinanceExactDecimalText.TryParsePositive(amountText, out var amount) ? amount.CompareTo(usable) > 0 : null;
    }

    private static async Task<FinancePurchaseOrderStateV1?> StateAsync(IFinancePurchaseOrderReadPortV1? orders, Guid companyId,
        Guid orderId, CancellationToken cancellationToken)
    {
        if (orders is null) return null;
        try
        {
            var answer = await orders.ReadAsync(companyId, orderId, cancellationToken);
            return answer is { Outcome: FinancePurchaseOrderReadOutcomeV1.Found, Order: { } order }
                && order.CompanyId == companyId && order.PurchaseOrderId == orderId && Enum.IsDefined(order.State) ? order.State : null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }

    private static FinanceExactDecimalText Zero() => new(0, 0);
}
