using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FX-B (FNS-D158, FNS-D161): the "bugünün kuruyla" unrealized exchange difference report over Finance's one open-item
/// sub-ledger, read from the tenant-filtered <see cref="FinanceDbContext"/> only (the context company's rows; no raw SQL,
/// no filter bypass, no write). Each open non-TRY item is valued by <see cref="FxValuationCalculatorV1"/> at the TCMB
/// forex selling rate of today's business day (FNS-D160, through <see cref="IFinanceTryRateSourceV1"/>); its TL base is
/// its outstanding amount at its own stored invoice rate (YOL-D105). Authority is the party ledger's, measured before and
/// again after the reads; a stored row that breaks an invariant withholds the report as unavailable.
/// </summary>
public sealed class FinanceFxValuationService(
    FinanceDbContext dbContext,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IFinancePermissionPort permissions,
    IFinanceTryRateSourceV1? tryRates = null,
    TimeProvider? timeProvider = null) : IFinanceFxValuationServiceV1
{
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;

    public async Task<FxValuationResultV1> ValueAuthorizedAsync(FinanceContext context, CancellationToken cancellationToken)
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

        var local = tryRates.TryCurrencyId;
        var open = FinanceOpenItemStatuses.Open;
        var originals = await dbContext.OpenItems.AsNoTracking()
            .Where(row => row.Status == open && row.CurrencyId != local)
            .OrderBy(row => row.PartyId).ThenBy(row => row.CompanyAccountId).ThenBy(row => row.Id)
            .Take(FxValuationRules.MaximumOpenItems + 1).ToListAsync(cancellationToken);
        IReadOnlyList<FinanceOpenItemPosition> positions;
        try { positions = await FinancePartyBalanceAssignment.OpenPositionsAsync(dbContext, originals, cancellationToken); }
        catch (InvalidOperationException) { return Refused(FxValuationOutcome.Unavailable); }

        var rates = new Dictionary<Guid, decimal?>();
        foreach (var currency in positions.Select(position => position.Source.CurrencyId).Distinct())
        {
            rates[currency] = await RateAsync(today, currency, cancellationToken);
        }

        // Both authorities are measured afresh after the reads: a revoked actor never receives what was read.
        refusal = await AuthorizeAsync(context, cancellationToken);
        if (refusal is not null)
        {
            return Refused(refusal.Value);
        }

        if (originals.Count > FxValuationRules.MaximumOpenItems || positions.Count > FxValuationRules.MaximumOpenItems)
        {
            return Refused(FxValuationOutcome.TooManyOpenItems);
        }

        var lines = new List<FxValuationLineV1>(positions.Count);
        decimal gain = 0m, loss = 0m;
        int rateUnavailable = 0, baseUnknown = 0;
        foreach (var position in positions
            .OrderBy(x => x.Balance.PartyId).ThenBy(x => x.Balance.CompanyAccountId).ThenBy(x => x.Source.Id))
        {
            var row = position.Source;
            var direction = row.Direction switch
            {
                FinanceOpenItemDirectionCodes.Receivable => FinanceOpenItemDirectionV1.Receivable,
                FinanceOpenItemDirectionCodes.Payable => FinanceOpenItemDirectionV1.Payable,
                _ => (FinanceOpenItemDirectionV1?)null,
            };
            if (direction is null
                || !FinanceExactDecimalText.TryParseNonNegative(position.Balance.AvailableAmount, out var outstandingText)
                || !TryDecimal(outstandingText.Text, out var outstanding))
            {
                return Refused(FxValuationOutcome.Unavailable);
            }

            decimal? invoiceRate = null;
            if (row.ExchangeRateText is { } rateText)
            {
                if (!TryDecimal(rateText, out var parsed) || parsed <= 0m)
                {
                    return Refused(FxValuationOutcome.Unavailable);
                }

                invoiceRate = parsed;
            }

            var dayRate = rates[row.CurrencyId];
            var figures = FxValuationCalculatorV1.Calculate(
                new FxValuationInputV1(direction.Value, outstanding, invoiceRate, dayRate));
            switch (figures.State)
            {
                case FxValuationLineState.Calculated when figures.SignedEffect is { } effect:
                    if (effect > 0m) gain += effect;
                    else loss -= effect;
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
                row.Id, position.Balance.PartyId, position.Balance.CompanyAccountId, direction.Value, row.SourceId,
                row.DueOn, new MoneyText(outstandingText.Text, row.CurrencyId), figures.State,
                invoiceRate is null || figures.BaseTry is null ? null : row.ExchangeRateText,
                figures.BaseTry is { } baseTry ? FxValuationCalculatorV1.Try(baseTry, local) : null,
                calculated && dayRate is { } day ? Text(day) : null,
                calculated && figures.ValuedTry is { } valued ? FxValuationCalculatorV1.Try(valued, local) : null,
                calculated && figures.SignedEffect is { } signed ? FxValuationCalculatorV1.Difference(signed, local) : null));
        }

        return new FxValuationResultV1(FxValuationOutcome.Found, new FxValuationReportV1(
            context.CompanyId, today, lines, FxValuationCalculatorV1.Try(gain, local),
            FxValuationCalculatorV1.Try(loss, local), FxValuationCalculatorV1.Difference(gain - loss, local),
            rateUnavailable, baseUnknown));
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

    /// <summary>The day's rate, or null: a failed owner read is only a missing rate; cancellation is not swallowed.</summary>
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
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }

    private static bool TryDecimal(string text, out decimal value) =>
        decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);

    private static string Text(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private bool SameContext(FinanceContext context) =>
        currentUser.IsAuthenticated && !string.IsNullOrWhiteSpace(currentUser.UserId)
        && string.Equals(currentUser.UserId, context.ActorId, StringComparison.Ordinal)
        && companyContext.IsResolved && companyContext.CompanyId != Guid.Empty
        && companyContext.CompanyId == context.CompanyId && currentUser.CanAccessCompany(context.CompanyId);

    private static FxValuationResultV1 Refused(FxValuationOutcome outcome) => new FxValuationResultV1(outcome, null);
}
