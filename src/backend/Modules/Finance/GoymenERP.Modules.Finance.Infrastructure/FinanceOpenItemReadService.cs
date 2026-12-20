using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FI04 list/detail over admitted open items. The fixed keyset ordering is <c>CreatedAtUtc desc, Id desc</c>;
/// the opaque cursor is bound to that ordering, the all-items query, company and actor. The technical page bound
/// limits response size only: there is no amount filter, amount ordering, total, difference or other monetary
/// derivative. Reads are no-tracking and never call <c>SaveChanges</c>.
/// <para>
/// Metadata and amount authorities share one fresh owner image before and after the database await. Loss of metadata
/// read refuses the whole response. Loss of amount authority preserves the metadata response but returns both stored
/// amounts redacted; an unavailable amount authority returns both amounts unavailable. Visibility requires Allowed at
/// both measurements, so a stale earlier grant never releases money.
/// </para>
/// </summary>
public sealed partial class FinanceOpenItemReadService(
    FinanceDbContext dbContext,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IFinancePermissionPort permissions) : IFinanceOpenItemReadServiceV1
{
    internal const int PageSize = 50;

    public Task<ReadResult<FinanceOpenItemPageV1>> ListAuthorizedAsync(
        FinanceContext context,
        SourceListRequest request,
        CancellationToken cancellationToken)
        => ListCoreAsync(context, request, null, null, cancellationToken);

    public Task<ReadResult<FinanceOpenItemPageV1>> ListAsOfAuthorizedAsync(FinanceContext context, DateOnly asOf,
        FinanceOpenItemDirectionV1 direction, SourceListRequest request, CancellationToken cancellationToken) =>
        asOf == default || !Enum.IsDefined(direction)
            ? Task.FromResult(Refused<FinanceOpenItemPageV1>(ReadOutcome.Unavailable))
            : ListCoreAsync(context, request, asOf, direction, cancellationToken);

    public Task<ReadResult<FinanceOpenItemPageV1>> ListPositionsAsOfAuthorizedAsync(FinanceContext context, DateOnly asOf,
        FinanceOpenItemDirectionV1 direction, SourceListRequest request, CancellationToken cancellationToken) =>
        asOf == default || !Enum.IsDefined(direction)
            ? Task.FromResult(Refused<FinanceOpenItemPageV1>(ReadOutcome.Unavailable))
            : ListCoreAsync(context, request, asOf, direction, cancellationToken, includePositions: true);

    private async Task<ReadResult<FinanceOpenItemPageV1>> ListCoreAsync(FinanceContext context, SourceListRequest request,
        DateOnly? asOf, FinanceOpenItemDirectionV1? direction, CancellationToken cancellationToken, bool includePositions = false)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (!SameContext(context))
        {
            return Refused<FinanceOpenItemPageV1>(ReadOutcome.Denied);
        }

        var before = await ReadAuthorityAsync(context, null, cancellationToken);
        if (before.Read != PermissionDecision.Allowed || !SameContext(context))
            return Refused<FinanceOpenItemPageV1>(ReadRefusal(before.Read));
        var cursorQuery = asOf is { } date
            ? $"open-items:as-of:v1:{date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}:{(int)direction!.Value}"
            : FinanceOpenItemReadCursor.ListQuery;
        (DateTimeOffset CreatedAtUtc, Guid Id)? after = null;
        if (request.Cursor is not null)
        {
            after = FinanceOpenItemReadCursor.Decode(request.Cursor, context.CompanyId, context.ActorId, cursorQuery);
            if (after is null)
            {
                return Refused<FinanceOpenItemPageV1>(ReadOutcome.NotFound);
            }
        }

        var query = dbContext.OpenItems.AsNoTracking()
            .Where(row => row.CompanyId == context.CompanyId);
        if (direction is { } selectedDirection) query = query.Where(row => row.Direction == (int)selectedDirection);
        if (asOf is { } includedThrough)
            query = query.Where(row => row.EconomicDate == null || row.EconomicDate <= includedThrough);
        if (after is { } key)
        {
            var afterCreatedAtUtc = key.CreatedAtUtc;
            var afterId = key.Id;
            query = query.Where(row => row.CreatedAtUtc < afterCreatedAtUtc
                || (row.CreatedAtUtc == afterCreatedAtUtc && row.Id.CompareTo(afterId) < 0));
        }

        var ordered = query.OrderByDescending(row => row.CreatedAtUtc).ThenByDescending(row => row.Id).Take(PageSize + 1);
        IReadOnlyList<HistoricalRow>? history = null;
        List<FinanceOpenItemRow> rows;
        if (asOf is not null)
        {
            // One owner SQL statement observes both the current projection and its immutable dated reductions.
            var coherent = dbContext.Database.IsRelational() ? ordered.AsSingleQuery() : ordered;
            history = await coherent.Select(row => new HistoricalRow(row,
                (from reduction in dbContext.CustomerReturnCreditItems.AsNoTracking()
                 join credit in dbContext.CustomerReturnCredits.AsNoTracking()
                     on new { reduction.CompanyId, Id = reduction.CreditId } equals new { credit.CompanyId, credit.Id }
                 where reduction.CompanyId == context.CompanyId && reduction.OpenItemId == row.Id
                 select new HistoricalCredit(credit.Id, credit.CompanyId, credit.OriginalInvoiceId, credit.OriginalInvoiceVersion,
                     credit.PartyId, credit.CompanyAccountId, credit.CurrencyId, credit.SourceKind, credit.BusinessDate,
                     reduction.ReducedAmountText)).ToList(),
                dbContext.Allocations.AsNoTracking()
                    .Where(value => value.CompanyId == context.CompanyId && value.OpenItemId == row.Id)
                    .Select(value => new HistoricalAllocation(value.Id, value.CompanyId, value.ItemCurrencyId ?? value.CurrencyId,
                        value.ItemAmountText ?? value.AmountText,
                        value.Status, value.Version, value.EconomicDate, value.ReleaseEconomicDate, value.ReleaseCancellationId,
                        value.AllocationPartyId, value.AllocationAccountId,
                        dbContext.ReceiptDrafts.Any(source => source.CompanyId == value.CompanyId && source.Id == value.SourceId
                            && source.CurrencyId == value.CurrencyId && source.Stage == ReceiptStages.Recorded))).ToList(),
                dbContext.PaymentAllocations.AsNoTracking()
                    .Where(value => value.CompanyId == context.CompanyId && value.OpenItemId == row.Id)
                    .Select(value => new HistoricalAllocation(value.Id, value.CompanyId, value.ItemCurrencyId ?? value.CurrencyId,
                        value.ItemAmountText ?? value.AmountText,
                        value.Status, value.Version, value.EconomicDate, value.ReleaseEconomicDate, value.ReleaseCancellationId,
                        value.AllocationPartyId, value.AllocationAccountId,
                        dbContext.ManualBankPayments.Any(source => source.CompanyId == value.CompanyId && source.Id == value.PaymentId
                            && source.CurrencyId == value.CurrencyId && source.Status == ManualBankPaymentStatuses.Recorded)
                        && dbContext.OutgoingMoneyEvents.Any(source => source.CompanyId == value.CompanyId && source.PaymentId == value.PaymentId))).ToList(),
                // P2-f1c: an endorsed customer instrument's F-03 allocations (receivable items only). P2-f1d: the item's side
                // of a cross-currency one (as for a receipt) and the beneficiary that allocated a transferred credit.
                dbContext.CustomerInstrumentAllocations.AsNoTracking()
                    .Where(value => value.CompanyId == context.CompanyId && value.OpenItemId == row.Id)
                    .Select(value => new HistoricalAllocation(value.Id, value.CompanyId, value.ItemCurrencyId ?? value.CurrencyId,
                        value.ItemAmountText ?? value.AmountText,
                        value.Status, value.Version, value.EconomicDate, value.ReleaseEconomicDate, value.ReleaseCancellationId,
                        value.AllocationPartyId, value.AllocationAccountId,
                        dbContext.CustomerInstruments.Any(source => source.CompanyId == value.CompanyId
                            && source.Id == value.InstrumentId && source.CurrencyId == value.CurrencyId
                            && source.EndorseePartyId != null))).ToList(),
                (from reversal in dbContext.InvoiceCancellationItems.AsNoTracking()
                 join cancellation in dbContext.InvoiceCancellations.AsNoTracking()
                     on new { reversal.CompanyId, Id = reversal.CancellationId } equals new { cancellation.CompanyId, cancellation.Id }
                 where reversal.CompanyId == context.CompanyId && reversal.OpenItemId == row.Id
                 select new HistoricalCancellation(cancellation, reversal.OpenItemId, reversal.ReversedAmountText)).ToList(),
                (from assignment in dbContext.PartyBalanceAssignments.AsNoTracking()
                 from transfer in dbContext.PartyBalanceTransfers.AsNoTracking()
                 where assignment.CompanyId == context.CompanyId && assignment.Kind == FinanceBalanceAssignmentKinds.OpenItem
                     && assignment.SourceId == row.Id && transfer.CompanyId == assignment.CompanyId
                     && (transfer.Id == assignment.LastTransferId
                         || transfer.PredecessorAccountId == assignment.CurrentAccountId && transfer.PredecessorPartyId == assignment.CurrentPartyId
                         || transfer.SuccessorAccountId == assignment.CurrentAccountId && transfer.SuccessorPartyId == assignment.CurrentPartyId)
                 select new HistoricalTransfer(assignment, transfer)).ToList(),
                dbContext.PartyOffsets.AsNoTracking()
                    .Where(offset => offset.CompanyId == context.CompanyId && offset.Status == FinancePartyOffsetStatuses.Approved
                        && (offset.ReceivableOpenItemId == row.Id || offset.PayableOpenItemId == row.Id))
                    .Select(offset => new HistoricalOffset(offset.Id, offset.CompanyId, offset.PartyId, offset.CompanyAccountId,
                        offset.CurrencyId, offset.ReceivableOpenItemId, offset.PayableOpenItemId, offset.AmountText,
                        offset.OccurredOn, dbContext.PartyOffsetReversals
                            .Where(reversal => reversal.CompanyId == offset.CompanyId && reversal.OffsetId == offset.Id
                                && reversal.Status == FinancePartyOffsetStatuses.Approved)
                            .Select(reversal => (DateOnly?)reversal.OccurredOn).SingleOrDefault())).ToList(),
                // KK-1b: a supplier invoice paid by the company card (recorded or cancelled with its own day).
                (from spend in dbContext.CompanyCardSpends.AsNoTracking()
                 join card in dbContext.CompanyCards.AsNoTracking() on new { spend.CompanyId, Id = spend.CardId }
                     equals new { card.CompanyId, card.Id }
                 where spend.CompanyId == context.CompanyId && spend.PayableOpenItemId == row.Id
                 select new HistoricalCardCharge(spend.Id, spend.CompanyId, card.CurrencyId, spend.AmountText, spend.SpentOn,
                     spend.Status, spend.CancelledOn)).ToList()))
                .ToListAsync(cancellationToken);
            rows = history.Select(item => item.Row).ToList();
        }
        else rows = await ordered.ToListAsync(cancellationToken);

        var authorityAfter = await ReadAuthorityAsync(context, null, cancellationToken);
        if (authorityAfter.Read != PermissionDecision.Allowed || !SameContext(context))
            return Refused<FinanceOpenItemPageV1>(ReadRefusal(authorityAfter.Read));

        var disclosure = Disclosure(before.Amount, authorityAfter.Amount);
        var pageRows = rows.Take(PageSize).ToArray();
        var views = new List<FinanceOpenItemViewV1>();
        foreach (var row in pageRows)
        {
            if (!TryView(row, disclosure, out var view))
                return Refused<FinanceOpenItemPageV1>(ReadOutcome.Unavailable);
            if (asOf is { } historicalDate)
            {
                var evidence = history!.Single(item => item.Row.Id == row.Id);
                if (!TryHistoricalView(evidence, historicalDate, disclosure, view, out view, includePositions))
                    return Refused<FinanceOpenItemPageV1>(ReadOutcome.Unavailable);
            }
            views.Add(view);
        }

        var nextCursor = rows.Count > PageSize
            ? FinanceOpenItemReadCursor.Encode(
                context.CompanyId, context.ActorId, pageRows[^1].CreatedAtUtc, pageRows[^1].Id, cursorQuery)
            : null;
        return new(ReadOutcome.Found, new FinanceOpenItemPageV1(context.CompanyId, views, nextCursor));
    }

    public async Task<ReadResult<FinanceOpenItemViewV1>> DetailAuthorizedAsync(
        FinanceContext context,
        Guid openItemId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        if (!SameContext(context))
        {
            return Refused<FinanceOpenItemViewV1>(ReadOutcome.Denied);
        }

        var before = await ReadAuthorityAsync(context, openItemId, cancellationToken);
        if (before.Read != PermissionDecision.Allowed || !SameContext(context))
            return Refused<FinanceOpenItemViewV1>(ReadRefusal(before.Read));
        if (openItemId == Guid.Empty) return Refused<FinanceOpenItemViewV1>(ReadOutcome.NotFound);

        var row = await dbContext.OpenItems.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.CompanyId == context.CompanyId
                && candidate.Id == openItemId, cancellationToken);

        var after = await ReadAuthorityAsync(context, openItemId, cancellationToken);
        if (after.Read != PermissionDecision.Allowed || !SameContext(context))
            return Refused<FinanceOpenItemViewV1>(ReadRefusal(after.Read));

        if (row is null)
        {
            return Refused<FinanceOpenItemViewV1>(ReadOutcome.NotFound);
        }
        return TryView(row, Disclosure(before.Amount, after.Amount), out var view)
            ? new(ReadOutcome.Found, view)
            : Refused<FinanceOpenItemViewV1>(ReadOutcome.Unavailable);
    }

    private async Task<FinanceOpenItemReadAuthorityV1> ReadAuthorityAsync(FinanceContext context, Guid? sourceId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var image = await permissions.CheckOpenItemReadAsync(context, sourceId, token);
        token.ThrowIfCancellationRequested();
        if (!SameContext(context)) return new(context.CompanyId, context.ActorId, PermissionDecision.Denied, PermissionDecision.Denied);
        return image is not null && image.CompanyId == context.CompanyId && image.ActorId == context.ActorId
            && Enum.IsDefined(image.Read) && Enum.IsDefined(image.Amount)
            ? image : new(context.CompanyId, context.ActorId, PermissionDecision.Unavailable, PermissionDecision.Unavailable);
    }

    private bool SameContext(FinanceContext context) =>
        currentUser.IsAuthenticated
        && !string.IsNullOrWhiteSpace(currentUser.UserId)
        && string.Equals(currentUser.UserId, context.ActorId, StringComparison.Ordinal)
        && companyContext.IsResolved
        && companyContext.CompanyId != Guid.Empty
        && companyContext.CompanyId == context.CompanyId
        && currentUser.CanAccessCompany(context.CompanyId);

    private static bool TryView(
        FinanceOpenItemRow row,
        AmountDisclosure disclosure,
        out FinanceOpenItemViewV1 view)
    {
        view = null!;
        if (row.Id == Guid.Empty || row.CompanyId == Guid.Empty || row.SourceId == Guid.Empty
            || row.SourceLineId == Guid.Empty || row.PartyId == Guid.Empty || row.CompanyAccountId == Guid.Empty
            || row.CurrencyId == Guid.Empty || row.Version <= 0 || row.CreatedAtUtc == default
            || row.CreatedAtUtc.Offset != TimeSpan.Zero || !Canonical(row.SourceKind) || !Canonical(row.SourceVersion)
            || !FinanceExactDecimalText.TryParsePositive(row.OriginalAmountText, out var initial)
            || !FinanceExactDecimalText.TryParseNonNegative(row.OutstandingAmountText, out var outstanding)
            || outstanding.CompareTo(initial) > 0
            || !TryStatus(row.Status, out var status)
            || !TryDirection(row.Direction, out var direction))
        {
            return false;
        }

        view = new FinanceOpenItemViewV1(
            row.Id,
            row.CompanyId,
            row.SourceKind,
            row.SourceId,
            row.SourceLineId,
            row.SourceVersion,
            row.PartyId,
            row.CompanyAccountId,
            row.CurrencyId,
            row.Version.ToString(CultureInfo.InvariantCulture),
            row.DueOn,
            disclosure == AmountDisclosure.Visible ? status : null,
            row.CreatedAtUtc,
            Amount(disclosure, row.OriginalAmountText, row.CurrencyId),
            Amount(disclosure, row.OutstandingAmountText, row.CurrencyId),
            direction);
        return true;
    }

    private static bool TryDirection(int value, out FinanceOpenItemDirectionV1 direction)
    {
        direction = (FinanceOpenItemDirectionV1)value;
        return value is FinanceOpenItemDirectionCodes.Receivable or FinanceOpenItemDirectionCodes.Payable;
    }

    private static bool TryStatus(int stored, out FinanceOpenItemStatusV1 status)
    {
        status = stored switch
        {
            FinanceOpenItemStatuses.Open => FinanceOpenItemStatusV1.Open,
            FinanceOpenItemStatuses.Closed => FinanceOpenItemStatusV1.Closed,
            FinanceOpenItemStatuses.Cancelled => FinanceOpenItemStatusV1.Cancelled,
            _ => default,
        };
        return status != default;
    }

    private static bool Canonical(string? value) =>
        !string.IsNullOrWhiteSpace(value) && string.Equals(value, value.Trim(), StringComparison.Ordinal);

    private static AmountView Amount(AmountDisclosure disclosure, string text, Guid currencyId) =>
        new(disclosure, disclosure == AmountDisclosure.Visible ? new MoneyText(text, currencyId) : null);

    private static AmountDisclosure Disclosure(PermissionDecision before, PermissionDecision after) =>
        before == PermissionDecision.Allowed && after == PermissionDecision.Allowed
            ? AmountDisclosure.Visible
            : before == PermissionDecision.Unavailable || after == PermissionDecision.Unavailable
                ? AmountDisclosure.Unavailable
                : AmountDisclosure.Redacted;

    private static ReadOutcome ReadRefusal(PermissionDecision decision) =>
        decision == PermissionDecision.Unavailable ? ReadOutcome.Unavailable : ReadOutcome.Denied;

    private static ReadResult<T> Refused<T>(ReadOutcome outcome) where T : class => new(outcome, null);
}
