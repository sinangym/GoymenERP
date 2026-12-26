using System.Data;
using System.Data.Common;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FNS-D310: the ONE place that gives an opening batch line its ledger day, read in the line's own
/// SERIALIZABLE transaction, last before it is written (cut-off, document, row, then period).
/// <list type="bullet">
/// <item>The opening voucher of the currency is not released and the cut-off month is open: the cut-off day.</item>
/// <item>Otherwise the LATEST late-day decision of this line decides: it must be approved for the batch's
/// present content, its day after the cut-off and not after
/// today (Europe/Istanbul), and that month open now. Anything else leaves the line waiting with a stable code; a closed
/// month never moves the day by itself.</item>
/// <item>A cut-off, gate or period that cannot be read is <see cref="Outcome.Unavailable"/>: nothing is written.</item>
/// </list>
/// The release gate's and the period's shared locks are held until the transaction ends, so neither the voucher's approval
/// nor the closing of the month can pass between this read and the commit.
/// </summary>
internal static class FinanceOpeningLedgerDay
{
    private const int ReadAttempts = 3;

    /// <summary>A day with its cut-off (and the approved decision that gave it), a waiting code, or neither (unavailable).</summary>
    internal sealed record Outcome(DateOnly? LedgerOn, DateOnly? CutoffOn, string? Waiting, FinanceOpeningLateLedgerDecisionRow? Decision = null)
    {
        internal static readonly Outcome Unavailable = new(null, null, null);
        internal static Outcome Wait(string code) => new(null, null, code);
        internal static Outcome On(DateOnly day, DateOnly cutoff, FinanceOpeningLateLedgerDecisionRow? decision = null) => new(day, cutoff, null, decision);
    }

    internal static async Task<Outcome> ForLineAsync(FinanceDbContext database, FinanceContext context, int batchKind, Guid batchId,
        string contentSha256, int lineNumber, Guid currencyId, IFinanceOpeningCutoffDateReadPortV1? cutoffs, IFinanceOpeningReleaseReadPortV1? releases,
        IFinanceOpeningLedgerPeriodPortV1? periods, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (await CutoffAsync(cutoffs, context.CompanyId, cancellationToken) is not { } cutoff) return Outcome.Unavailable;
        var release = await ReleaseAsync(database, releases, context.CompanyId, currencyId, cancellationToken);
        if (release == FinanceOpeningReleaseStateV1.Unavailable) return Outcome.Unavailable;
        if (release == FinanceOpeningReleaseStateV1.NotReleased)
        {
            switch (await PeriodAsync(periods, context, cutoff, cancellationToken))
            {
                case RecordPeriodOutcome.Open: return Outcome.On(cutoff, cutoff);
                case RecordPeriodOutcome.NotOpen: break;
                default: return Outcome.Unavailable;
            }
        }

        var decision = await LatestDecisionAsync(database, batchKind, batchId, lineNumber, cancellationToken);
        if (decision is null || !decision.IsApprovedFor(contentSha256))
            return Outcome.Wait(release == FinanceOpeningReleaseStateV1.NotReleased && decision is null
                ? FinanceOpeningLedgerDayCodesV1.PeriodNotOpen
                : FinanceOpeningLedgerDayCodesV1.DecisionRequired);
        if (!FinanceBusinessDay.TryToday(timeProvider, out var today)) return Outcome.Unavailable;
        if (decision.LedgerOn <= cutoff || decision.LedgerOn > today)
            return Outcome.Wait(FinanceOpeningLedgerDayCodesV1.DayNotAfterCutoff);
        return await PeriodAsync(periods, context, decision.LedgerOn, cancellationToken) switch
        {
            RecordPeriodOutcome.Open => Outcome.On(decision.LedgerOn, cutoff, decision),
            RecordPeriodOutcome.NotOpen => Outcome.Wait(FinanceOpeningLedgerDayCodesV1.PeriodNotOpen),
            _ => Outcome.Unavailable,
        };
    }

    /// <summary>
    /// Those of a batch's pending lines that wait for a ledger day, with their code: judged by <see cref="ForLineAsync"/>, once
    /// per currency and per equal decision, in the caller's SERIALIZABLE transaction. Null when it could not be read.
    /// </summary>
    internal static async Task<IReadOnlyDictionary<int, string>?> WaitingAsync(FinanceDbContext database, FinanceContext context,
        int batchKind, Guid batchId, string contentSha256, IReadOnlyCollection<(int LineNumber, Guid CurrencyId)> lines,
        IFinanceOpeningCutoffDateReadPortV1? cutoffs, IFinanceOpeningReleaseReadPortV1? releases,
        IFinanceOpeningLedgerPeriodPortV1? periods, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var waiting = new Dictionary<int, string>();
        if (lines.Count == 0) return waiting;
        var decisions = (await database.OpeningLateLedgerDecisions.AsNoTracking()
                .Where(row => row.BatchKind == batchKind && row.BatchId == batchId).OrderBy(row => row.Sequence).ToListAsync(cancellationToken))
            .GroupBy(row => row.LineNumber).ToDictionary(group => group.Key, group => group.Last());
        // What the rule reads of a decision: whether there is one, whether it is approved for this content, and its day.
        var known = new Dictionary<(Guid, bool, DateOnly?), string?>();
        foreach (var (lineNumber, currencyId) in lines)
        {
            var decision = decisions.GetValueOrDefault(lineNumber);
            var key = (currencyId, decision is not null,
                decision is not null && decision.IsApprovedFor(contentSha256) ? decision.LedgerOn : (DateOnly?)null);
            if (!known.TryGetValue(key, out var code))
            {
                var day = await ForLineAsync(database, context, batchKind, batchId, contentSha256, lineNumber, currencyId, cutoffs,
                    releases, periods, timeProvider, cancellationToken);
                if (day.Waiting is null && day.LedgerOn is null) return null;
                known[key] = code = day.Waiting;
            }

            if (code is not null) waiting.Add(lineNumber, code);
        }

        return waiting;
    }

    /// <summary><see cref="WaitingAsync"/> in a SERIALIZABLE transaction of its own; a deadlock victim reads again.</summary>
    internal static async Task<IReadOnlyDictionary<int, string>?> ReadWaitingAsync(FinanceDbContext database, FinanceContext context,
        int batchKind, Guid batchId, string contentSha256, IReadOnlyCollection<(int LineNumber, Guid CurrencyId)> lines,
        IFinanceOpeningCutoffDateReadPortV1? cutoffs, IFinanceOpeningReleaseReadPortV1? releases,
        IFinanceOpeningLedgerPeriodPortV1? periods, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            try
            {
                return await WaitingAsync(database, context, batchKind, batchId, contentSha256, lines, cutoffs, releases, periods,
                    timeProvider, cancellationToken);
            }
            catch (Exception exception) when (IsDeadlock(exception))
            {
                await RollbackVictimAsync(transaction);
                if (attempt >= ReadAttempts) return null;
            }
        }
    }

    /// <summary>
    /// The approved late days of these lines. An exclusion reads them before it judges a line as waiting and again under the
    /// batch's lock, which no approval passes: a day approved in between means the line may not wait any more.
    /// </summary>
    internal static async Task<IReadOnlySet<Guid>> ApprovedDecisionsAsync(FinanceDbContext database, int batchKind, Guid batchId,
        IReadOnlyCollection<int> lineNumbers, CancellationToken cancellationToken) =>
        (await database.OpeningLateLedgerDecisions.AsNoTracking()
            .Where(row => row.BatchKind == batchKind && row.BatchId == batchId && lineNumbers.Contains(row.LineNumber)
                && row.Status == FinanceOpeningLateLedgerDecisionRow.Approved)
            .Select(row => row.Id).ToListAsync(cancellationToken)).ToHashSet();

    internal static Task<FinanceOpeningLateLedgerDecisionRow?> LatestDecisionAsync(FinanceDbContext database, int batchKind,
        Guid batchId, int lineNumber, CancellationToken cancellationToken) =>
        database.OpeningLateLedgerDecisions.AsNoTracking()
            .Where(row => row.BatchKind == batchKind && row.BatchId == batchId && row.LineNumber == lineNumber)
            .OrderByDescending(row => row.Sequence).FirstOrDefaultAsync(cancellationToken);

    /// <summary>The approved cut-off, or null when it is not configured or could not be read.</summary>
    internal static async Task<DateOnly?> CutoffAsync(IFinanceOpeningCutoffDateReadPortV1? cutoffs, Guid companyId,
        CancellationToken cancellationToken)
    {
        if (cutoffs is null) return null;
        try
        {
            return await cutoffs.ReadAsync(companyId, cancellationToken) is
                { Status: FinanceOpeningCutoffDateStatusV1.Found, CutoffDate: { } cutoff } ? cutoff : null;
        }
        catch (Exception exception) when (IsPortFailure(exception))
        {
            return null;
        }
    }

    internal static async Task<FinanceOpeningReleaseStateV1> ReleaseAsync(FinanceDbContext database,
        IFinanceOpeningReleaseReadPortV1? releases, Guid companyId, Guid currencyId, CancellationToken cancellationToken)
    {
        if (releases is null || database.Database.CurrentTransaction is not { } current) return FinanceOpeningReleaseStateV1.Unavailable;
        var transaction = current.GetDbTransaction();
        if (transaction.Connection is not DbConnection connection) return FinanceOpeningReleaseStateV1.Unavailable;
        try
        {
            var answer = await releases.ReadAsync(connection, transaction, companyId, currencyId, cancellationToken);
            return Enum.IsDefined(answer) ? answer : FinanceOpeningReleaseStateV1.Unavailable;
        }
        catch (Exception exception) when (IsPortFailure(exception))
        {
            return FinanceOpeningReleaseStateV1.Unavailable;
        }
    }

    internal static async Task<RecordPeriodOutcome> PeriodAsync(IFinanceOpeningLedgerPeriodPortV1? periods, FinanceContext context,
        DateOnly day, CancellationToken cancellationToken)
    {
        if (periods is null) return RecordPeriodOutcome.Unavailable;
        try
        {
            return (await periods.ReadAsync(context, day, cancellationToken)).Outcome;
        }
        catch (Exception exception) when (IsPortFailure(exception))
        {
            return RecordPeriodOutcome.Unavailable;
        }
    }

    /// <summary>What the line shows of its exclusion; null when it was not taken out, or was before the reason was kept on it.</summary>
    internal static FinanceOpeningLineExclusionV1? Exclusion(string? reason, string? by, DateTimeOffset? at) =>
        reason is not null && by is not null && at is { } instant ? new FinanceOpeningLineExclusionV1(reason, by, instant) : null;

    /// <summary>A deadlock victim's transaction is already gone; the caller runs the whole line again.</summary>
    internal static bool IsDeadlock(Exception? error)
    {
        for (Exception? current = error; current is not null; current = current.InnerException)
            if (current is SqlException { Number: 1205 }) return true;
        return false;
    }

    internal static async Task RollbackVictimAsync(IDbContextTransaction transaction)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
        catch (Exception exception) when (exception is InvalidOperationException or SqlException)
        {
            // The server ended the transaction with the deadlock.
        }
    }

    private static bool IsPortFailure(Exception exception) => exception is not OperationCanceledException && !IsDeadlock(exception);
}
