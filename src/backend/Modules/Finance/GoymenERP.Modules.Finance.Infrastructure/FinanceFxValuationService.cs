using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FX-B (FNS-D158, FNS-D161): the unrealized exchange difference report over Finance's one open-item sub-ledger, read
/// from the tenant-filtered <see cref="FinanceDbContext"/> only (the context company's rows; no raw SQL, no filter bypass,
/// no write). Each open non-TRY item is valued by <see cref="FxValuationCalculatorV1"/> at the TCMB forex selling rate of
/// the valuation day (FNS-D160, through <see cref="IFinanceTryRateSourceV1"/>); its TL base is its open amount at its own
/// stored invoice rate (YOL-D105).
/// <list type="bullet">
/// <item><b>Current</b> (no day, or today's business day): today's open amounts.</item>
/// <item><b>Historical</b> (a past day; SINAN-CEVAP 2026-12-09, "istenince yeniden hesapla", nothing stored): the open
/// amounts as of that day from the open-item owner's dated read (YOL-D45, <see cref="IFinanceOpenItemReadServiceV1"/>
/// <c>ListPositionsAsOfAuthorizedAsync</c>), which replays the dated allocations, releases, cancellations, credits and
/// transfers and refuses rather than guess when a date is unknown.</item>
/// </list>
/// Authority is the party ledger's, measured before and again after the reads (the dated read measures its own too); a
/// stored row that breaks an invariant withholds the report as unavailable.
/// </summary>
public sealed class FinanceFxValuationService(
    FinanceDbContext dbContext,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IFinancePermissionPort permissions,
    IFinanceTryRateSourceV1? tryRates = null,
    TimeProvider? timeProvider = null,
    IFinanceOpenItemReadServiceV1? openItems = null) : IFinanceFxValuationServiceV1
{
    /// <summary>The ids one row lookup asks for at a time (a technical bound of the IN list, not business policy).</summary>
    private const int RowLookupChunk = 500;

    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;

    public async Task<FxValuationResultV1> ValueAuthorizedAsync(FinanceContext context, DateOnly? valuationDay,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        if (!SameContext(context))
        {
            return Refused(FxValuationOutcome.Denied);
        }

        var refusal = await AuthorizeAsync(context, cancellationToken);
        if (refusal is not null)
        {
            return Refused(refusal.Value);
        }

        // Without the business day or the TRY identity no line can be valued; nothing is guessed (unavailable).
        if (tryRates is null || !FinanceBusinessDay.TryToday(clock, out var today))
        {
            return Refused(FxValuationOutcome.Unavailable);
        }

        var day = valuationDay ?? today;
        if (day == default || day > today)
        {
            return Refused(FxValuationOutcome.Invalid);
        }

        var basis = day == today ? FxValuationBasis.Current : FxValuationBasis.Historical;
        var local = tryRates.TryCurrencyId;
        var read = basis == FxValuationBasis.Current
            ? await CurrentAsync(local, cancellationToken)
            : await HistoricalAsync(context, day, local, cancellationToken);
        if (read.Refusal is { } readRefusal)
        {
            return Refused(readRefusal);
        }

        var candidates = read.Candidates!;
        var rates = new Dictionary<Guid, decimal?>();
        foreach (var currency in candidates.Select(candidate => candidate.CurrencyId).Distinct())
        {
            rates[currency] = await RateAsync(day, currency, cancellationToken);
        }

        // Both authorities are measured afresh after the reads: a revoked actor never receives what was read.
        refusal = await AuthorizeAsync(context, cancellationToken);
        if (refusal is not null)
        {
            return Refused(refusal.Value);
        }

        var lines = new List<FxValuationLineV1>(candidates.Count);
        decimal gain = 0m, loss = 0m;
        int rateUnavailable = 0, baseUnknown = 0;
        foreach (var candidate in candidates
            .OrderBy(x => x.PartyId).ThenBy(x => x.CompanyAccountId).ThenBy(x => x.OpenItemId))
        {
            decimal? invoiceRate = null;
            if (candidate.ExchangeRateText is { } rateText)
            {
                if (!FinanceExactDecimalText.TryParsePositive(rateText, out _))
                {
                    return Refused(FxValuationOutcome.Unavailable);
                }

                // A valid exact rate that does not fit the calculator leaves the line's base unknown, never a guess.
                invoiceRate = TryDecimal(rateText, out var parsed) ? parsed : null;
            }

            var figures = TryDecimal(candidate.Outstanding.Text, out var outstanding)
                ? FxValuationCalculatorV1.Calculate(
                    new FxValuationInputV1(candidate.Direction, outstanding, invoiceRate, rates[candidate.CurrencyId]))
                : new FxValuationFiguresV1(FxValuationLineState.BaseUnknown, null, null, null);
            switch (figures.State)
            {
                case FxValuationLineState.Calculated when figures.SignedEffect is { } effect:
                    try
                    {
                        if (effect > 0m) gain = checked(gain + effect);
                        else loss = checked(loss - effect);
                    }
                    catch (OverflowException)
                    {
                        // Totals that do not fit are not cut or guessed: the report is unavailable, like a line's overflow.
                        return Refused(FxValuationOutcome.Unavailable);
                    }

                    break;
                case FxValuationLineState.RateUnavailable:
                    rateUnavailable++;
                    break;
                default:
                    baseUnknown++;
                    break;
            }

            var calculated = figures.State == FxValuationLineState.Calculated;
            lines.Add(new FxValuationLineV1(
                candidate.OpenItemId, candidate.PartyId, candidate.CompanyAccountId, candidate.Direction, candidate.SourceId,
                candidate.DueOn, new MoneyText(candidate.Outstanding.Text, candidate.CurrencyId), figures.State,
                figures.BaseTry is null ? null : candidate.ExchangeRateText,
                figures.BaseTry is { } baseTry ? FxValuationCalculatorV1.Try(baseTry, local) : null,
                calculated && rates[candidate.CurrencyId] is { } dayRate ? dayRate.ToString(CultureInfo.InvariantCulture) : null,
                calculated && figures.ValuedTry is { } valued ? FxValuationCalculatorV1.Try(valued, local) : null,
                calculated && figures.SignedEffect is { } signed ? FxValuationCalculatorV1.Difference(signed, local) : null));
        }

        return new FxValuationResultV1(FxValuationOutcome.Found, new FxValuationReportV1(
            context.CompanyId, day, basis, lines, FxValuationCalculatorV1.Try(gain, local),
            FxValuationCalculatorV1.Try(loss, local), FxValuationCalculatorV1.Difference(gain - loss, local),
            rateUnavailable, baseUnknown));
    }

    /// <summary>Today's open non-TRY items, with the party account each open amount currently belongs to.</summary>
    private async Task<CandidateRead> CurrentAsync(Guid local, CancellationToken cancellationToken)
    {
        var open = FinanceOpenItemStatuses.Open;
        var originals = await dbContext.OpenItems.AsNoTracking()
            .Where(row => row.Status == open && row.CurrencyId != local)
            .OrderBy(row => row.PartyId).ThenBy(row => row.CompanyAccountId).ThenBy(row => row.Id)
            .Take(FxValuationRules.MaximumOpenItems + 1).ToListAsync(cancellationToken);
        if (originals.Count > FxValuationRules.MaximumOpenItems)
        {
            return CandidateRead.Refused(FxValuationOutcome.TooManyOpenItems);
        }

        IReadOnlyList<FinanceOpenItemPosition> positions;
        try { positions = await FinancePartyBalanceAssignment.OpenPositionsAsync(dbContext, originals, cancellationToken); }
        catch (InvalidOperationException) { return CandidateRead.Refused(FxValuationOutcome.Unavailable); }
        if (positions.Count > FxValuationRules.MaximumOpenItems)
        {
            return CandidateRead.Refused(FxValuationOutcome.TooManyOpenItems);
        }

        var candidates = new List<Candidate>(positions.Count);
        foreach (var position in positions)
        {
            var row = position.Source;
            if (Direction(row.Direction) is not { } direction
                || !FinanceExactDecimalText.TryParseNonNegative(position.Balance.AvailableAmount, out var outstanding))
            {
                return CandidateRead.Refused(FxValuationOutcome.Unavailable);
            }

            candidates.Add(new Candidate(row.Id, position.Balance.PartyId, position.Balance.CompanyAccountId, direction,
                row.SourceId, row.DueOn, row.CurrencyId, outstanding, row.ExchangeRateText));
        }

        return new CandidateRead(candidates, null);
    }

    /// <summary>The open amounts of <paramref name="day"/> from the owner's dated read, joined to each item's invoice rate.</summary>
    private async Task<CandidateRead> HistoricalAsync(FinanceContext context, DateOnly day, Guid local,
        CancellationToken cancellationToken)
    {
        if (openItems is null)
        {
            return CandidateRead.Refused(FxValuationOutcome.Unavailable);
        }

        var dated = new List<(FinanceOpenItemViewV1 View, Guid PartyId, Guid CompanyAccountId, FinanceExactDecimalText Open)>();
        var scanned = 0;
        foreach (var direction in new[] { FinanceOpenItemDirectionV1.Receivable, FinanceOpenItemDirectionV1.Payable })
        {
            string? cursor = null;
            var cursors = new HashSet<string>(StringComparer.Ordinal);
            do
            {
                var page = await openItems.ListPositionsAsOfAuthorizedAsync(context, day, direction,
                    new SourceListRequest(cursor), cancellationToken);
                if (page.Outcome != ReadOutcome.Found || page.Resource is null)
                {
                    return CandidateRead.Refused(page.Outcome == ReadOutcome.Denied
                        ? FxValuationOutcome.Denied
                        : FxValuationOutcome.Unavailable);
                }

                // Every listed item counts toward the scan bound, open or not: the walk is bounded, never cut.
                scanned += page.Resource.Items.Count;
                if (scanned > FxValuationRules.MaximumHistoricalScannedItems)
                {
                    return CandidateRead.Refused(FxValuationOutcome.TooManyOpenItems);
                }

                foreach (var view in page.Resource.Items)
                {
                    if (view.CompanyId != context.CompanyId || view.Direction != direction)
                    {
                        return CandidateRead.Refused(FxValuationOutcome.Unavailable);
                    }

                    if (view.CurrencyId == local)
                    {
                        continue;
                    }

                    var positions = view.HistoricalPositions
                        ?? [new FinanceOpenItemHistoricalPositionV1(view.PartyId, view.CompanyAccountId, view.OutstandingAmount)];
                    foreach (var position in positions)
                    {
                        // The report exists only to show amounts: a withheld dated amount is the owner's refusal.
                        if (position.OutstandingAmount is not { Disclosure: AmountDisclosure.Visible, Money: { } money })
                        {
                            return CandidateRead.Refused(position.OutstandingAmount.Disclosure == AmountDisclosure.Redacted
                                ? FxValuationOutcome.Denied
                                : FxValuationOutcome.Unavailable);
                        }

                        if (money.CurrencyId != view.CurrencyId
                            || !FinanceExactDecimalText.TryParseNonNegative(money.Amount, out var open))
                        {
                            return CandidateRead.Refused(FxValuationOutcome.Unavailable);
                        }

                        if (!open.IsZero)
                        {
                            dated.Add((view, position.PartyId, position.CompanyAccountId, open));
                        }
                    }
                }

                if (dated.Count > FxValuationRules.MaximumOpenItems)
                {
                    return CandidateRead.Refused(FxValuationOutcome.TooManyOpenItems);
                }

                cursor = page.Resource.NextCursor;
                // A page that answers no item, or a cursor seen before, would never end: unavailable, not a loop.
                if (cursor is not null && (page.Resource.Items.Count == 0 || !cursors.Add(cursor)))
                {
                    return CandidateRead.Refused(FxValuationOutcome.Unavailable);
                }
            }
            while (cursor is not null);
        }

        // The dated view carries no invoice rate; it is the item's stored rate, read from the same tenant-filtered rows.
        var currencies = new Dictionary<Guid, Guid>();
        foreach (var item in dated) currencies[item.View.Id] = item.View.CurrencyId;
        var ids = currencies.Keys.ToList();
        var rates = new Dictionary<Guid, string?>(ids.Count);
        foreach (var chunk in ids.Chunk(RowLookupChunk))
        {
            var rows = await dbContext.OpenItems.AsNoTracking().Where(row => chunk.Contains(row.Id))
                .Select(row => new { row.Id, row.CurrencyId, row.ExchangeRateText }).ToListAsync(cancellationToken);
            foreach (var row in rows)
            {
                rates[row.Id] = row.ExchangeRateText;
            }

            if (rows.Count != chunk.Length || rows.Any(row => currencies[row.Id] != row.CurrencyId))
            {
                return CandidateRead.Refused(FxValuationOutcome.Unavailable);
            }
        }

        return new CandidateRead(dated.Select(item => new Candidate(item.View.Id, item.PartyId, item.CompanyAccountId,
            item.View.Direction, item.View.SourceId, item.View.DueOn, item.View.CurrencyId, item.Open,
            rates[item.View.Id])).ToList(), null);
    }

    private async Task<FxValuationOutcome?> AuthorizeAsync(FinanceContext context, CancellationToken cancellationToken)
    {
        foreach (var action in new[] { FinanceAction.ReadPartyLedger, FinanceAction.ReadPartyLedgerAmount })
        {
            var decision = await permissions.CheckAsync(context, action, null, cancellationToken);
            if (decision != PermissionDecision.Allowed || !SameContext(context))
            {
                return decision == PermissionDecision.Unavailable ? FxValuationOutcome.Unavailable : FxValuationOutcome.Denied;
            }
        }

        return null;
    }

    /// <summary>The day's rate, or null: any owner failure (an inner timeout included) is only a missing rate.</summary>
    private async Task<decimal?> RateAsync(DateOnly day, Guid currency, CancellationToken cancellationToken)
    {
        try
        {
            var answer = await tryRates!.ReadAsync(day, currency, cancellationToken);
            return answer is { Outcome: FinanceTryRateOutcomeV1.Resolved, SellingRate: { } rate } && rate > 0m ? rate : null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static FinanceOpenItemDirectionV1? Direction(int code) => code switch
    {
        FinanceOpenItemDirectionCodes.Receivable => FinanceOpenItemDirectionV1.Receivable,
        FinanceOpenItemDirectionCodes.Payable => FinanceOpenItemDirectionV1.Payable,
        _ => null,
    };

    private static bool TryDecimal(string text, out decimal value) =>
        decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);

    private bool SameContext(FinanceContext context) =>
        currentUser.IsAuthenticated && !string.IsNullOrWhiteSpace(currentUser.UserId)
        && string.Equals(currentUser.UserId, context.ActorId, StringComparison.Ordinal)
        && companyContext.IsResolved && companyContext.CompanyId != Guid.Empty
        && companyContext.CompanyId == context.CompanyId && currentUser.CanAccessCompany(context.CompanyId);

    private static FxValuationResultV1 Refused(FxValuationOutcome outcome) => new FxValuationResultV1(outcome, null);

    /// <summary>One open amount to value: the item, the party account it belongs to (on the day) and its invoice rate.</summary>
    private sealed record Candidate(Guid OpenItemId, Guid PartyId, Guid CompanyAccountId,
        FinanceOpenItemDirectionV1 Direction, Guid SourceId, DateOnly? DueOn, Guid CurrencyId,
        FinanceExactDecimalText Outstanding, string? ExchangeRateText);

    private sealed record CandidateRead(IReadOnlyList<Candidate>? Candidates, FxValuationOutcome? Refusal)
    {
        public static CandidateRead Refused(FxValuationOutcome outcome) => new CandidateRead(null, outcome);
    }
}
