using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// H-4: the portfolio list's server-side filters and footer, and the two portfolio slips ("Çek Giriş / Çıkış Bordrosu").
/// Read-only under <c>ReadCustomerInstruments</c>, fenced before and after the read like every portfolio read; every
/// amount, the footer's included, only with a fresh <c>ReadCustomerInstrumentAmount</c>. Every query names the company
/// explicitly on top of the tenant query filter.
/// </summary>
public sealed partial class CustomerInstrumentService
{
    public Task<ReadResult<CustomerInstrumentPage>> ListAuthorizedAsync(FinanceContext context,
        CustomerInstrumentListFilter filter, string? cursor, CancellationToken cancellationToken) =>
        ListCoreAsync(context, filter, cursor, includeTotals: true, cancellationToken);

    public Task<ReadResult<CustomerInstrumentPage>> ListPageAuthorizedAsync(FinanceContext context,
        CustomerInstrumentListFilter filter, string? cursor, CancellationToken cancellationToken) =>
        ListCoreAsync(context, filter, cursor, includeTotals: false, cancellationToken);

    /// <summary>
    /// #1377 review P2-1: the footer is read only when asked for (the HTTP list); an internal page walker (the AI tool) reads the
    /// page alone, and its <see cref="CustomerInstrumentPage.Totals"/> is empty.
    /// </summary>
    private async Task<ReadResult<CustomerInstrumentPage>> ListCoreAsync(FinanceContext context,
        CustomerInstrumentListFilter filter, string? cursor, bool includeTotals, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(filter);
        cancellationToken.ThrowIfCancellationRequested();
        if (!SameContext(context))
        {
            return new ReadResult<CustomerInstrumentPage>(ReadOutcome.Denied, null);
        }

        var read = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstruments, null, cancellationToken);
        if (read != PermissionDecision.Allowed || !SameContext(context))
        {
            return new ReadResult<CustomerInstrumentPage>(ReadRefusal(read), null);
        }

        if (!CustomerInstrumentListRules.IsValid(filter))
        {
            return new ReadResult<CustomerInstrumentPage>(ReadOutcome.NotFound, null);
        }

        var companyId = context.CompanyId;
        var matching = Filtered(dbContext.CustomerInstruments.AsNoTracking().Where(row => row.CompanyId == companyId), filter);
        // The cursor is bound to the company, the ordering AND the filter: a cursor of another filter reads nothing.
        var ordering = ListOrdering(filter);
        var query = matching;
        if (cursor is not null)
        {
            if (DraftListCursor.Decode(cursor, companyId, ordering) is not { } after)
            {
                return new ReadResult<CustomerInstrumentPage>(ReadOutcome.NotFound, null);
            }

            var afterReceivedAtUtc = after.CreatedAtUtc;
            var afterId = after.Id;
            query = query.Where(row => row.ReceivedAtUtc < afterReceivedAtUtc
                || (row.ReceivedAtUtc == afterReceivedAtUtc && row.Id.CompareTo(afterId) < 0));
        }

        var rows = await query
            .OrderByDescending(row => row.ReceivedAtUtc).ThenByDescending(row => row.Id)
            .Take(ListPageSize + 1)
            .ToListAsync(cancellationToken);
        var amount = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstrumentAmount, null, cancellationToken);
        IReadOnlyList<CustomerInstrumentListTotal> totals = [];
        if (includeTotals)
        {
            // The footer: every matching instrument, not only this page (summed exactly in memory). #1377 review P2-2
            // (SINAN-CEVAP 7704604342 md.2, read with its question 7704488260): an opening reversal is in none of the footer's
            // figures unless the reader asked for exactly those (status filter OpeningReversed: their count and face value are
            // shown, and nothing of them remains). The rows stay in the list either way.
            var openingReversed = (int)CustomerInstrumentStatus.OpeningReversed;
            var footerQuery = filter.Status == CustomerInstrumentStatus.OpeningReversed
                ? matching
                : matching.Where(row => row.Status != openingReversed);
            var footerRows = await footerQuery
                .Select(row => new { row.Id, row.PartyId, row.CompanyAccountId, row.Status, row.CurrencyId, row.AmountText })
                .ToListAsync(cancellationToken);
            var facts = footerRows.Select(row => new CustomerInstrumentAmountFact(row.CurrencyId, row.AmountText)).ToList();
            // md.2: the remaining sum, by the one documentary-risk rule (called, never re-written); null = Unavailable.
            // #1377 review P2-1 (a): not read at all when no amount may be shown.
            var remaining = Disclosure(amount) != AmountDisclosure.Visible
                ? null
                : await RemainingAsync(companyId,
                    footerRows.Where(row => RemainingStatuses.Contains(row.Status))
                        .Select(row => new RemainingFact(row.Id, row.PartyId, row.CompanyAccountId, row.CurrencyId)).ToList(),
                    cancellationToken);
            if (CustomerInstrumentListTotals.Build(facts, remaining, Disclosure(amount)) is not { } built)
            {
                return new ReadResult<CustomerInstrumentPage>(ReadOutcome.Unavailable, null);
            }

            totals = built;
        }

        var again = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstruments, null, cancellationToken);
        if (again != PermissionDecision.Allowed || !SameContext(context))
        {
            return new ReadResult<CustomerInstrumentPage>(ReadRefusal(again), null);
        }

        var page = rows.Take(ListPageSize).ToList();
        var next = rows.Count > ListPageSize
            ? DraftListCursor.Encode(companyId, page[^1].ReceivedAtUtc, page[^1].Id, ordering)
            : null;
        return new ReadResult<CustomerInstrumentPage>(ReadOutcome.Found, new CustomerInstrumentPage(companyId,
            [.. page.Select(row => View(row, Disclosure(amount)))], next, totals));
    }

    public async Task<CustomerInstrumentSlipResult> SlipAuthorizedAsync(FinanceContext context,
        CustomerInstrumentSlipRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (!SameContext(context))
        {
            return new CustomerInstrumentSlipResult(CustomerInstrumentSlipOutcome.Denied, null);
        }

        var read = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstruments, null, cancellationToken);
        if (read != PermissionDecision.Allowed || !SameContext(context))
        {
            return new CustomerInstrumentSlipResult(SlipRefusal(read), null);
        }

        if (!CustomerInstrumentListRules.IsValid(request))
        {
            return new CustomerInstrumentSlipResult(CustomerInstrumentSlipOutcome.Invalid, null);
        }

        var companyId = context.CompanyId;
        var (from, to) = (request.From, request.To);
        const int inPortfolio = (int)CustomerInstrumentStatus.InPortfolio;
        const int atBank = (int)CustomerInstrumentStatus.AtBankForCollection;
        const int endorsed = (int)CustomerInstrumentStatus.Endorsed;
        const int returned = (int)CustomerInstrumentStatus.ReturnedToCustomer;
        const int bounced = (int)CustomerInstrumentStatus.Bounced;
        const int protestedStatus = (int)CustomerInstrumentStatus.Protested;
        var movements = dbContext.CustomerInstrumentMovements.AsNoTracking()
            .Where(movement => movement.CompanyId == companyId && movement.OccurredOn >= from && movement.OccurredOn <= to);
        var instruments = dbContext.CustomerInstruments.AsNoTracking().Where(row => row.CompanyId == companyId);
        var joined = from movement in movements
            join instrument in instruments on movement.InstrumentId equals instrument.Id
            select new { movement, instrument };
        // The same rule as CustomerInstrumentListRules.MovementOf, in SQL; the rule is applied again to every row read.
        joined = request.Direction == CustomerInstrumentSlipDirection.Entry
            ? joined.Where(pair => (pair.movement.FromStatus == null && pair.instrument.OpeningStatus == null)
                || (pair.movement.FromStatus == atBank && pair.movement.ToStatus == inPortfolio))
            : joined.Where(pair => (pair.movement.FromStatus == inPortfolio
                    && (pair.movement.ToStatus == endorsed || pair.movement.ToStatus == atBank || pair.movement.ToStatus == returned))
                || ((pair.movement.FromStatus == bounced || pair.movement.FromStatus == protestedStatus)
                    && pair.movement.ToStatus == returned));
        var rows = await joined
            .OrderBy(pair => pair.movement.OccurredOn).ThenBy(pair => pair.movement.RecordedAtUtc)
            .ThenBy(pair => pair.instrument.SerialNumber).ThenBy(pair => pair.movement.Id)
            .Take(CustomerInstrumentListRules.SlipLineWindow + 1)
            .Select(pair => new
            {
                pair.instrument.Id, pair.instrument.Kind, pair.instrument.SerialNumber, pair.instrument.Drawer,
                pair.instrument.BankName, pair.instrument.BranchName, pair.instrument.DueOn, pair.instrument.PartyId,
                pair.instrument.CompanyAccountId, pair.instrument.CurrencyId, pair.instrument.AmountText,
                pair.instrument.OpeningStatus, pair.movement.FromStatus, pair.movement.ToStatus, pair.movement.OccurredOn,
                pair.movement.TreasuryAccountId, pair.movement.EndorseePartyId, pair.movement.EndorseeCompanyAccountId,
            })
            .ToListAsync(cancellationToken);
        if (rows.Count > CustomerInstrumentListRules.SlipLineWindow)
        {
            return new CustomerInstrumentSlipResult(CustomerInstrumentSlipOutcome.TooManyLines, null);
        }

        // Owner display names, each read once and only as the owner discloses it to this actor (null otherwise).
        var partyNames = new Dictionary<(Guid, Guid), string?>();
        async Task<string?> PartyNameAsync(Guid partyId, Guid accountId)
        {
            if (!partyNames.TryGetValue((partyId, accountId), out var name))
            {
                var answer = await parties.GetAuthorizedAsync(context, partyId, accountId, cancellationToken);
                name = answer.Outcome == ReadOutcome.Found && answer.Resource is { Label: { } label } party
                    && party.CompanyId == companyId && party.PartyId == partyId && party.CompanyAccountId == accountId
                    ? PartyLabelText(label)
                    : null;
                partyNames[(partyId, accountId)] = name;
            }

            return name;
        }

        var bankNames = new Dictionary<Guid, string?>();
        async Task<string?> BankNameAsync(Guid bankId)
        {
            if (!bankNames.TryGetValue(bankId, out var name))
            {
                var answer = await banks.GetAuthorizedAsync(context, bankId, cancellationToken);
                name = answer.Outcome == ReadOutcome.Found && answer.Resource is { } bank && bank.CompanyId == companyId
                    && bank.Id == bankId && !string.IsNullOrWhiteSpace(bank.DisplayName)
                    ? bank.DisplayName
                    : null;
                bankNames[bankId] = name;
            }

            return name;
        }

        var lines = new List<(CustomerInstrumentSlipMovement Movement, string? Customer, string? Counterparty)>(rows.Count);
        foreach (var row in rows)
        {
            var movement = CustomerInstrumentListRules.MovementOf(
                row.FromStatus is { } fromStatus ? (CustomerInstrumentStatus)fromStatus : null,
                (CustomerInstrumentStatus)row.ToStatus, row.OpeningStatus is not null);
            if (movement is not { } kind || CustomerInstrumentListRules.DirectionOf(kind) != request.Direction)
            {
                // The SQL filter and the pure rule disagree: never print a line the rule does not place on this slip.
                return new CustomerInstrumentSlipResult(CustomerInstrumentSlipOutcome.Unavailable, null);
            }

            var customer = await PartyNameAsync(row.PartyId, row.CompanyAccountId);
            var counterparty = kind switch
            {
                CustomerInstrumentSlipMovement.Endorsed when row.EndorseePartyId is { } endorseeParty
                    && row.EndorseeCompanyAccountId is { } endorseeAccount => await PartyNameAsync(endorseeParty, endorseeAccount),
                CustomerInstrumentSlipMovement.DepositedForCollection or CustomerInstrumentSlipMovement.WithdrawnFromBank
                    when row.TreasuryAccountId is { } bankId => await BankNameAsync(bankId),
                CustomerInstrumentSlipMovement.ReturnedToCustomer or CustomerInstrumentSlipMovement.Received => customer,
                _ => null,
            };
            lines.Add((kind, customer, counterparty));
        }

        var amount = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstrumentAmount, null, cancellationToken);
        var again = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstruments, null, cancellationToken);
        if (again != PermissionDecision.Allowed || !SameContext(context))
        {
            return new CustomerInstrumentSlipResult(SlipRefusal(again), null);
        }

        var disclosure = Disclosure(amount);
        if (CustomerInstrumentListTotals.BuildSlip(
                rows.Select(row => new CustomerInstrumentAmountFact(row.CurrencyId, row.AmountText)), disclosure) is not { } totals)
        {
            return new CustomerInstrumentSlipResult(CustomerInstrumentSlipOutcome.Unavailable, null);
        }

        var slipLines = rows.Select((row, index) => new CustomerInstrumentSlipLine(row.Id, (CustomerInstrumentKind)row.Kind,
            row.SerialNumber, row.Drawer, row.BankName, row.BranchName, row.DueOn, row.OccurredOn, lines[index].Movement,
            row.PartyId, row.CompanyAccountId, lines[index].Customer, lines[index].Counterparty, row.CurrencyId,
            disclosure == AmountDisclosure.Visible
                ? new AmountView(AmountDisclosure.Visible, new MoneyText(row.AmountText, row.CurrencyId))
                : new AmountView(disclosure, null))).ToList();
        return new CustomerInstrumentSlipResult(CustomerInstrumentSlipOutcome.Found, new CustomerInstrumentSlipView(companyId,
            request.Direction, from, to, slipLines, totals));
    }

    /// <summary>The statuses in the remaining sum: not yet collected (md.2). An opening reversal (9) is never one of them.</summary>
    private static readonly int[] RemainingStatuses =
    [
        (int)CustomerInstrumentStatus.InPortfolio, (int)CustomerInstrumentStatus.AtBankForCollection,
        (int)CustomerInstrumentStatus.Bounced, (int)CustomerInstrumentStatus.Protested, (int)CustomerInstrumentStatus.Endorsed,
    ];

    /// <summary>
    /// md.2: per currency, the sum of what the documentary-risk rule counts for each given instrument, exactly as the Sales risk
    /// reads it for each customer account (party + company account). #1377 review P2-1 (c): the accounts' instruments are read
    /// in ONE query and handed to the rule's row overload (<see cref="FinanceSalesPartyRiskReadPortV1.DocumentaryRow"/>) per
    /// account — every in-risk instrument of that party and account, not only the filtered ones, because the rule's cap pool
    /// depends on all of them. The rule's own reads (linked items, the receivable pool) stay per account inside the rule; they
    /// are not batched here, so the formula is not written twice. Null when the rule cannot answer for an account, or does not
    /// count an instrument it should (the footer then shows the remaining sum as Unavailable; nothing is estimated).
    /// </summary>
    private async Task<IReadOnlyDictionary<Guid, FinanceExactDecimalText>?> RemainingAsync(Guid companyId,
        IReadOnlyList<RemainingFact> facts, CancellationToken cancellationToken)
    {
        var accounts = facts.Select(fact => (fact.PartyId, fact.CompanyAccountId)).ToHashSet();
        var accountIds = accounts.Select(account => account.CompanyAccountId).Distinct().ToList();
        var counted = new Dictionary<Guid, FinanceSalesPartyRiskReadPortV1.DocumentaryInstrument>();
        if (accountIds.Count > 0)
        {
            var statuses = RemainingStatuses;
            var read = await dbContext.CustomerInstruments.AsNoTracking()
                .Where(row => row.CompanyId == companyId && accountIds.Contains(row.CompanyAccountId)
                    && statuses.Contains(row.Status))
                .Select(row => new
                {
                    row.CompanyAccountId,
                    Row = new FinanceSalesPartyRiskReadPortV1.DocumentaryRow(row.Id, row.PartyId, row.Status, row.CurrencyId,
                        row.AmountText, row.OpeningStatus, row.DueOn, row.StatusChangedOn),
                })
                .ToListAsync(cancellationToken);
            var byAccount = read.ToLookup(item => (item.Row.PartyId, item.CompanyAccountId), item => item.Row);
            foreach (var account in accounts)
            {
                if (await FinanceSalesPartyRiskReadPortV1.DocumentaryInstrumentsAsync(dbContext, companyId,
                        account.CompanyAccountId, [.. byAccount[account]], cancellationToken) is not { } rows)
                {
                    return null;
                }

                foreach (var row in rows) counted[row.Id] = row;
            }
        }

        var sums = new Dictionary<Guid, FinanceExactDecimalText>();
        foreach (var fact in facts)
        {
            if (!counted.TryGetValue(fact.Id, out var row) || row.CurrencyId != fact.CurrencyId)
            {
                return null;
            }

            sums[fact.CurrencyId] = sums.TryGetValue(fact.CurrencyId, out var sum) ? sum.Add(row.Amount) : row.Amount;
        }

        return sums;
    }

    private sealed record RemainingFact(Guid Id, Guid PartyId, Guid CompanyAccountId, Guid CurrencyId);

    private static IQueryable<CustomerInstrumentRow> Filtered(IQueryable<CustomerInstrumentRow> query,
        CustomerInstrumentListFilter filter)
    {
        if (filter.DueFrom is { } dueFrom)
        {
            query = query.Where(row => row.DueOn >= dueFrom);
        }

        if (filter.DueTo is { } dueTo)
        {
            query = query.Where(row => row.DueOn <= dueTo);
        }

        if (filter.Status is { } status)
        {
            var stored = (int)status;
            query = query.Where(row => row.Status == stored);
        }

        if (filter.BankName is { } bankName)
        {
            query = query.Where(row => row.BankName != null && row.BankName.Contains(bankName));
        }

        return query;
    }

    /// <summary>
    /// The unfiltered list keeps the portfolio's ordering (its cursors stay valid); a filtered list binds its cursor to a
    /// digest of the filter, so a cursor is never read under another filter and the filter text never travels in it.
    /// </summary>
    internal static string ListOrdering(CustomerInstrumentListFilter filter)
    {
        if (filter == CustomerInstrumentListFilter.None)
        {
            return DraftListCursor.InstrumentOrdering;
        }

        var canonical = string.Join("\n",
            filter.DueFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty,
            filter.DueTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty,
            filter.Status is { } status ? ((int)status).ToString(CultureInfo.InvariantCulture) : string.Empty,
            filter.BankName ?? string.Empty);
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
        return DraftListCursor.InstrumentOrdering + "; filter " + digest;
    }

    private static string PartyLabelText(DraftPartyLabel label) =>
        $"{label.Code} · {(string.IsNullOrWhiteSpace(label.TradeName) ? label.LegalName : label.TradeName)}";

    private static CustomerInstrumentSlipOutcome SlipRefusal(PermissionDecision decision) =>
        decision == PermissionDecision.Unavailable ? CustomerInstrumentSlipOutcome.Unavailable : CustomerInstrumentSlipOutcome.Denied;
}

/// <summary>One instrument's currency and stored face value, the footer's only inputs.</summary>
internal sealed record CustomerInstrumentAmountFact(Guid CurrencyId, string AmountText);

/// <summary>
/// H-4's footer, pure: per currency (ordered by id), the count and the exact sum of the stored face values — exact decimal
/// text, no floating point, no rounding, amounts of different currencies never added. The sum is written at the widest
/// scale of the summed values (a stored face value carries its currency's scale), so it never has fewer digits than a row.
/// The list footer adds the remaining sum the caller read by the documentary-risk rule (md.2).
/// </summary>
internal static class CustomerInstrumentListTotals
{
    /// <param name="remaining">Per currency, the rule's remaining sum; null when the rule could not answer (Unavailable).</param>
    /// <returns>The totals, or null when a stored face value is not an exact positive decimal (a broken invariant).</returns>
    public static IReadOnlyList<CustomerInstrumentListTotal>? Build(IEnumerable<CustomerInstrumentAmountFact> facts,
        IReadOnlyDictionary<Guid, FinanceExactDecimalText>? remaining, AmountDisclosure disclosure)
    {
        if (Sums(facts) is not { } sums)
        {
            return null;
        }

        return [.. sums.Select(pair =>
        {
            AmountView left;
            if (disclosure != AmountDisclosure.Visible)
            {
                left = new AmountView(disclosure, null);
            }
            else if (remaining is null)
            {
                left = new AmountView(AmountDisclosure.Unavailable, null);
            }
            else
            {
                // No matching instrument still uncollected in this currency: a real zero, at the face value sum's scale.
                var zero = new FinanceExactDecimalText(0, pair.Value.Amount.Scale);
                var value = remaining.TryGetValue(pair.Key, out var sum) ? zero.Add(sum) : zero;
                left = new AmountView(AmountDisclosure.Visible, new MoneyText(value.Text, pair.Key));
            }

            return new CustomerInstrumentListTotal(pair.Key, pair.Value.Count, Shown(pair.Key, pair.Value.Amount, disclosure), left);
        })];
    }

    public static IReadOnlyList<CustomerInstrumentSlipTotal>? BuildSlip(IEnumerable<CustomerInstrumentAmountFact> facts,
        AmountDisclosure disclosure) => Sums(facts) is { } sums
        ? [.. sums.Select(pair => new CustomerInstrumentSlipTotal(pair.Key, pair.Value.Count,
            Shown(pair.Key, pair.Value.Amount, disclosure)))]
        : null;

    private static SortedDictionary<Guid, (int Count, FinanceExactDecimalText Amount)>? Sums(
        IEnumerable<CustomerInstrumentAmountFact> facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var sums = new SortedDictionary<Guid, (int Count, FinanceExactDecimalText Amount)>();
        foreach (var fact in facts)
        {
            if (!FinanceExactDecimalText.TryParsePositive(fact.AmountText, out var amount))
            {
                return null;
            }

            sums[fact.CurrencyId] = sums.TryGetValue(fact.CurrencyId, out var sum)
                ? (checked(sum.Count + 1), sum.Amount.Add(amount))
                : (1, amount);
        }

        return sums;
    }

    private static AmountView Shown(Guid currencyId, FinanceExactDecimalText amount, AmountDisclosure disclosure) =>
        disclosure == AmountDisclosure.Visible
            ? new AmountView(AmountDisclosure.Visible, new MoneyText(amount.Text, currencyId))
            : new AmountView(disclosure, null);
}
