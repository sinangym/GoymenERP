using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FX-E (FNS-D158, FNS-D162; SINAN-CEVAP FX-B "İstenince yeniden hesapla", FX-C "kur gelince tamamlansın", Issue #1189):
/// the realized exchange differences of a settlement-day range, computed on request from the immutable facts — nothing is
/// stored or recalculated here; the figures are the ones the one calculator wrote. Per allocation the standing measurement
/// is its completing fact when there is one, else its recorded fact; a reversed measurement (the allocation was released)
/// is listed apart with the day of its reversal and counted in no total. Measured lines and the ones still pending (no rate yet, no invoice rate) are listed apart; the measured
/// ones are also summed per party account as invoice candidates. Read-only, company-filtered, behind the party ledger and
/// ledger amount authorities measured before the read and again after it.
/// </summary>
public sealed class FinanceRealizedExchangeDifferenceReportService(
    FinanceDbContext dbContext,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IFinancePermissionPort permissions) : IFinanceRealizedExchangeDifferenceReportServiceV1
{
    public async Task<RealizedExchangeDifferenceReportResultV1> ReadAuthorizedAsync(FinanceContext context, DateOnly from,
        DateOnly to, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        if (await AuthorizeAsync(context, cancellationToken) is { } refused)
        {
            return Refused(refused);
        }

        if (from == default || to == default || to < from
            || to.DayNumber - from.DayNumber + 1 > RealizedExchangeDifferenceReportRules.MaximumRangeDays)
        {
            return Refused(RealizedExchangeDifferenceReportOutcome.Invalid);
        }

        var facts = await dbContext.RealizedExchangeDifferences.AsNoTracking()
            .Where(x => x.SettlementDay >= from && x.SettlementDay <= to)
            .OrderBy(x => x.SettlementDay).ThenBy(x => x.AllocationId).ThenBy(x => x.EventKind)
            .Take(RealizedExchangeDifferenceReportRules.MaximumFacts + 1)
            .ToListAsync(cancellationToken);
        if (facts.Count > RealizedExchangeDifferenceReportRules.MaximumFacts)
        {
            return Refused(RealizedExchangeDifferenceReportOutcome.TooManyFacts);
        }

        var lines = new List<RealizedExchangeDifferenceLineV1>();
        var pending = new List<RealizedExchangeDifferenceLineV1>();
        var reversed = new List<RealizedExchangeDifferenceLineV1>();
        foreach (var allocation in facts.GroupBy(x => (x.SourceKind, x.AllocationId)))
        {
            var recorded = allocation.Where(x => x.EventKind == FinanceRealizedExchangeDifferenceEvents.Recorded).ToList();
            var completing = allocation.Where(x => x.EventKind == FinanceRealizedExchangeDifferenceEvents.Completed).ToList();
            var reversal = allocation.Where(x => x.EventKind == FinanceRealizedExchangeDifferenceEvents.Reversed).ToList();
            // One recorded fact, at most one completing and one reversing fact; anything else is a broken stored chain.
            if (recorded.Count != 1 || completing.Count > 1 || reversal.Count > 1
                || recorded.Count + completing.Count + reversal.Count != allocation.Count()
                || Line(completing.SingleOrDefault() ?? recorded[0], completing.Count == 1) is not { } line)
            {
                return Refused(RealizedExchangeDifferenceReportOutcome.Unavailable);
            }

            if (reversal.Count == 1)
            {
                var row = reversal[0];
                reversed.Add(line with { ReversedOn = row.EconomicDate ?? DateOnly.FromDateTime(row.CreatedAtUtc.UtcDateTime) });
                continue;
            }

            (line.Status is RealizedExchangeDifferenceStatusV1.Pending or RealizedExchangeDifferenceStatusV1.BaseUnknown
                ? pending : lines).Add(line);
        }

        if (!Totals(lines, out var gain, out var loss) || Candidates(lines) is not { } candidates)
        {
            return Refused(RealizedExchangeDifferenceReportOutcome.Unavailable);
        }

        if (await AuthorizeAsync(context, cancellationToken) is { } revoked)
        {
            return Refused(revoked);
        }

        return new RealizedExchangeDifferenceReportResultV1(RealizedExchangeDifferenceReportOutcome.Found,
            new RealizedExchangeDifferenceReportV1(context.CompanyId, from, to, lines, pending, reversed, candidates,
                Try(gain), Try(loss)));
    }

    private static RealizedExchangeDifferenceLineV1? Line(FinanceRealizedExchangeDifferenceRow row, bool completed)
    {
        RealizedExchangeDifferenceStatusV1? status = row.State switch
        {
            FinanceRealizedExchangeDifferenceStates.Calculated => RealizedExchangeDifferenceStatusV1.Calculated,
            FinanceRealizedExchangeDifferenceStates.RateUnavailable => RealizedExchangeDifferenceStatusV1.Pending,
            FinanceRealizedExchangeDifferenceStates.BaseUnknown => RealizedExchangeDifferenceStatusV1.BaseUnknown,
            FinanceRealizedExchangeDifferenceStates.Rounding => RealizedExchangeDifferenceStatusV1.Rounding,
            _ => null,
        };
        RealizedExchangeDifferenceSourceV1? source = row.SourceKind switch
        {
            FinanceRealizedExchangeDifferenceSources.ReceiptAllocation => RealizedExchangeDifferenceSourceV1.Receipt,
            FinanceRealizedExchangeDifferenceSources.PaymentAllocation => RealizedExchangeDifferenceSourceV1.Payment,
            FinanceRealizedExchangeDifferenceSources.OffsetReceivable => RealizedExchangeDifferenceSourceV1.OffsetReceivable,
            FinanceRealizedExchangeDifferenceSources.OffsetPayable => RealizedExchangeDifferenceSourceV1.OffsetPayable,
            FinanceRealizedExchangeDifferenceSources.EndorsementAllocation => RealizedExchangeDifferenceSourceV1.Endorsement,
            FinanceRealizedExchangeDifferenceSources.CompanyCardPayable => RealizedExchangeDifferenceSourceV1.CompanyCardPayable,
            _ => null,
        };
        FxDifferenceEffect? effect = row.Effect switch
        {
            null => null,
            FinanceRealizedExchangeDifferenceEffects.Zero => FxDifferenceEffect.Zero,
            FinanceRealizedExchangeDifferenceEffects.Gain => FxDifferenceEffect.Gain,
            FinanceRealizedExchangeDifferenceEffects.Loss => FxDifferenceEffect.Loss,
            _ => (FxDifferenceEffect)(-1),
        };
        if (status is null || source is null || effect == (FxDifferenceEffect)(-1))
        {
            return null;
        }

        return new RealizedExchangeDifferenceLineV1(row.AllocationId, source.Value, row.OpenItemId, row.PartyId,
            row.CompanyAccountId, row.CurrencyId, row.AmountText, status.Value, row.SettlementDay, row.InvoiceRateText,
            row.SettlementRateText, row.BaseTryText, row.SettledTryText, effect, row.DifferenceText, completed);
    }

    private static bool Totals(IEnumerable<RealizedExchangeDifferenceLineV1> lines, out decimal gain, out decimal loss)
    {
        gain = 0m;
        loss = 0m;
        try
        {
            foreach (var line in lines)
            {
                if (!Parse(line.Difference, out var amount))
                {
                    return false;
                }

                if (line.Effect == FxDifferenceEffect.Gain)
                {
                    gain = checked(gain + amount);
                }
                else if (line.Effect == FxDifferenceEffect.Loss)
                {
                    loss = checked(loss + amount);
                }
            }

            return true;
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    private static IReadOnlyList<RealizedExchangeDifferenceCandidateV1>? Candidates(
        IEnumerable<RealizedExchangeDifferenceLineV1> lines)
    {
        var candidates = new List<RealizedExchangeDifferenceCandidateV1>();
        foreach (var account in lines.GroupBy(x => (x.PartyId, x.CompanyAccountId, x.Source))
                     .OrderBy(x => x.Key.PartyId).ThenBy(x => x.Key.CompanyAccountId).ThenBy(x => x.Key.Source))
        {
            if (!Totals(account, out var gain, out var loss))
            {
                return null;
            }

            if (gain == 0m && loss == 0m)
            {
                continue;
            }

            var net = gain - loss;
            candidates.Add(new RealizedExchangeDifferenceCandidateV1(account.Key.PartyId, account.Key.CompanyAccountId,
                account.Key.Source, Try(gain), Try(loss), net switch { > 0m => FxDifferenceEffect.Gain, < 0m => FxDifferenceEffect.Loss,
                    _ => FxDifferenceEffect.Zero }, Try(Math.Abs(net)), account.Count()));
        }

        return candidates;
    }

    private static bool Parse(string? text, out decimal value)
    {
        value = 0m;
        return text is not null
            && decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
    }

    private static string Try(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    private async Task<RealizedExchangeDifferenceReportOutcome?> AuthorizeAsync(FinanceContext context,
        CancellationToken cancellationToken)
    {
        if (!SameContext(context))
        {
            return RealizedExchangeDifferenceReportOutcome.Denied;
        }

        foreach (var action in new[] { FinanceAction.ReadPartyLedger, FinanceAction.ReadPartyLedgerAmount })
        {
            var decision = await permissions.CheckAsync(context, action, null, cancellationToken);
            if (decision != PermissionDecision.Allowed || !SameContext(context))
            {
                return decision == PermissionDecision.Unavailable
                    ? RealizedExchangeDifferenceReportOutcome.Unavailable
                    : RealizedExchangeDifferenceReportOutcome.Denied;
            }
        }

        return null;
    }

    private bool SameContext(FinanceContext context) =>
        currentUser.IsAuthenticated && !string.IsNullOrWhiteSpace(currentUser.UserId)
        && string.Equals(currentUser.UserId, context.ActorId, StringComparison.Ordinal)
        && companyContext.IsResolved && companyContext.CompanyId != Guid.Empty
        && companyContext.CompanyId == context.CompanyId && currentUser.CanAccessCompany(context.CompanyId);

    private static RealizedExchangeDifferenceReportResultV1 Refused(RealizedExchangeDifferenceReportOutcome outcome) =>
        new RealizedExchangeDifferenceReportResultV1(outcome, null);
}
