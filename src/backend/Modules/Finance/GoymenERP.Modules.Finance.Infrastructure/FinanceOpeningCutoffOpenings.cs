using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// YOL-D259 / ASSUMPTION-YOLD259-2: recognises the rows that an approved two-person opening produces, by their own stored
/// link (never by a flag a caller sets):
/// <list type="bullet">
/// <item>an open item whose source kind is an opening kind, named by its open-item opening batch (<c>SourceId</c>);</item>
/// <item>a customer or given instrument with an opening date, and its movement on the line's as-of date, named by the
/// instrument opening batch line that carries the instrument id (the movement from no status is the opening, any other
/// one is the opening's reversal);</item>
/// <item>an opening balance movement, named by its opening balance (kind 1) or by that balance's reversal (kind 2).</item>
/// </list>
/// The producing record must be approved and decided by someone other than its preparer. The record is read from this
/// unit of work first (an approval saving now), else from the database inside the same transaction.
/// </summary>
internal static class FinanceOpeningCutoffOpenings
{
    internal enum Kind
    {
        /// <summary>An open-item or instrument opening batch: the late-transfer exception may apply after the release.</summary>
        LateEligibleBatch = 1,

        /// <summary>An opening balance, or the reversal of any opening: never after the release.</summary>
        BeforeReleaseOnly = 2,
    }

    /// <param name="Approved">The producing record is approved by a second person.</param>
    /// <param name="Batch">The opening batch (its late-ledger kind, id and content) and line for a late-eligible row; else null.</param>
    internal sealed record Link(Kind Kind, Guid CurrencyId, bool Approved, DateTimeOffset? DecidedAtUtc,
        (int Kind, Guid Id, string ContentSha256, int LineNumber)? Batch = null);

    /// <summary>
    /// FNS-D310: the line's own latest late-day decision, approved for the batch's present content by a person who neither proposed
    /// it nor prepared the batch. The last day for late documents is pinned on it as evidence and ends nothing: after that day
    /// the approved opening is still never changed, and every late document still needs its own decision.
    /// </summary>
    internal static async Task<bool> HasApprovedLateDayAsync(FinanceDbContext database, Link link, CancellationToken cancellationToken) =>
        link.Batch is { } batch
        && await FinanceOpeningLedgerDay.LatestDecisionAsync(database, batch.Kind, batch.Id, batch.LineNumber, cancellationToken)
            is { } decision && decision.IsApprovedFor(batch.ContentSha256)
        && SecondPerson(decision.ProposedBy, decision.DecidedBy) && SecondPerson(decision.BatchPreparedBy, decision.DecidedBy);

    private const int BatchApproved = 2;
    private const int OpeningApproved = 2;
    private const string OpeningSourceKindPrefix = "opening.";

    /// <summary>Null when the row is not an opening row (it is then judged as a dated fact).</summary>
    internal static async Task<Link?> ResolveAsync(FinanceDbContext database, EntityEntry entry, CancellationToken cancellationToken)
    {
        if (entry.State != EntityState.Added) return null;
        switch (entry.Entity)
        {
            case FinanceOpenItemRow item when item.SourceKind.StartsWith(OpeningSourceKindPrefix, StringComparison.Ordinal):
            {
                var batch = await FindAsync<FinanceOpenItemOpeningBatchRow>(database, row => row.Id == item.SourceId, cancellationToken);
                var line = await FindAsync<FinanceOpenItemOpeningBatchLineRow>(database,
                    row => row.BatchId == item.SourceId && row.OpenItemId == item.Id, cancellationToken);
                return BatchLink(item.CurrencyId, batch?.Status, batch?.SubmittedBy, batch?.DecidedBy, batch?.DecidedAtUtc)
                    with { Batch = line is null || batch is null ? null
                        : (FinanceOpeningLateLedgerDecisionRow.OpenItemBatch, item.SourceId, batch.ContentSha256, line.LineNumber) };
            }
            case CustomerInstrumentRow instrument when instrument.OpeningOn is not null:
                return await InstrumentLinkAsync(database, instrument.Id, instrument.CurrencyId, movementOn: null, fromStatus: null,
                    cancellationToken);
            case GivenInstrumentRow instrument when instrument.OpeningOn is not null:
                return await InstrumentLinkAsync(database, instrument.Id, instrument.CurrencyId, movementOn: null, fromStatus: null,
                    cancellationToken);
            case CustomerInstrumentMovementRow movement:
            {
                var currency = (await FindAsync<CustomerInstrumentRow>(database, row => row.Id == movement.InstrumentId, cancellationToken))
                    ?.CurrencyId;
                return currency is { } id
                    ? await InstrumentLinkAsync(database, movement.InstrumentId, id, movement.OccurredOn, movement.FromStatus,
                        cancellationToken)
                    : null;
            }
            case GivenInstrumentMovementRow movement:
                return await InstrumentLinkAsync(database, movement.InstrumentId, movement.CurrencyId, movement.OccurredOn,
                    movement.FromStatus, cancellationToken);
            case OpeningBalanceMovementRow movement when movement.Kind == FinanceOpeningBalanceService.OpeningMovement:
            {
                var opening = await FindAsync<OpeningBalanceRow>(database, row => row.Id == movement.OpeningBalanceId, cancellationToken);
                return new Link(Kind.BeforeReleaseOnly, movement.CurrencyId,
                    opening is { Status: OpeningApproved } && SecondPerson(opening.ProposedBy, opening.DecidedBy),
                    opening?.DecidedAtUtc);
            }
            case OpeningBalanceMovementRow movement:
            {
                var reversal = await FindAsync<OpeningBalanceReversalRow>(database,
                    row => row.OpeningBalanceId == movement.OpeningBalanceId && row.Status == OpeningApproved, cancellationToken);
                return new Link(Kind.BeforeReleaseOnly, movement.CurrencyId,
                    reversal is not null && SecondPerson(reversal.ProposedBy, reversal.DecidedBy), reversal?.DecidedAtUtc);
            }
            default:
                return null;
        }
    }

    /// <summary>
    /// An instrument is an opening instrument when an instrument opening batch line carries its id. Its own row and its
    /// movement on the line's as-of date are the batch's; the movement from no status opens it, any other one reverses it.
    /// A later movement of the instrument (a collection, an endorsement…) is a normal dated fact.
    /// </summary>
    private static async Task<Link?> InstrumentLinkAsync(FinanceDbContext database, Guid instrumentId, Guid currencyId,
        DateOnly? movementOn, int? fromStatus, CancellationToken cancellationToken)
    {
        var line = await FindAsync<FinanceInstrumentOpeningBatchLineRow>(database, row => row.InstrumentId == instrumentId,
            cancellationToken);
        if (line is null) return null;
        if (movementOn is { } on && on != line.AsOfDate) return null;
        var batch = await FindAsync<FinanceInstrumentOpeningBatchRow>(database, row => row.Id == line.BatchId, cancellationToken);
        var link = BatchLink(currencyId, batch?.Status, batch?.SubmittedBy, batch?.DecidedBy, batch?.DecidedAtUtc)
            with { Batch = batch is null ? null
                : (FinanceOpeningLateLedgerDecisionRow.InstrumentBatch, line.BatchId, batch.ContentSha256, line.LineNumber) };
        return movementOn is not null && fromStatus is not null ? link with { Kind = Kind.BeforeReleaseOnly } : link;
    }

    private static Link BatchLink(Guid currencyId, int? status, string? submittedBy, string? decidedBy, DateTimeOffset? decidedAtUtc) =>
        new(Kind.LateEligibleBatch, currencyId, status == BatchApproved && SecondPerson(submittedBy, decidedBy), decidedAtUtc);

    private static bool SecondPerson(string? preparedBy, string? decidedBy) =>
        !string.IsNullOrWhiteSpace(preparedBy) && !string.IsNullOrWhiteSpace(decidedBy)
        && !string.Equals(preparedBy, decidedBy, StringComparison.Ordinal);

    /// <summary>The row as this unit of work holds it, else as the database holds it in the current transaction.</summary>
    private static async Task<T?> FindAsync<T>(FinanceDbContext database, System.Linq.Expressions.Expression<Func<T, bool>> match,
        CancellationToken cancellationToken) where T : class
    {
        var compiled = match.Compile();
        foreach (var tracked in database.ChangeTracker.Entries<T>())
        {
            if (tracked.State != EntityState.Deleted && compiled(tracked.Entity)) return tracked.Entity;
        }

        return await database.Set<T>().AsNoTracking().FirstOrDefaultAsync(match, cancellationToken);
    }
}
