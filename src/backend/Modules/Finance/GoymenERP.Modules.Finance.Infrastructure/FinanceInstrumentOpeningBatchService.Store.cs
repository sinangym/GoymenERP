using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// P2-f2 batch rows. Submit writes the batch, its lines, the command record and one audit event in one transaction; the
/// decision changes only the batch's status under its version (a rejection releases the lines); each line's application
/// writes one instrument (customer or given, with the line's derived id, so at most once) and its opening movement with its
/// own audit event in its own transaction, fenced on the batch version so an exclusion or a reversal and an application
/// never cross. A reversal turns untouched instruments <c>OpeningReversed</c> with one movement each and releases their
/// lines. The same Idempotency-Key and payload replays the first answer (ADR-011); another payload or actor is
/// <c>idempotency_conflict</c>. Nothing is deleted.
/// </summary>
public sealed partial class FinanceInstrumentOpeningBatchService
{
    internal const string SubmitCommand = "finance.instrument-opening-batch.submit";
    internal const string DecideCommand = "finance.instrument-opening-batch.decide";
    internal const string ExcludeCommand = "finance.instrument-opening-batch.exclude-lines";
    internal const string ReverseCommand = "finance.instrument-opening-batch.reverse-lines";

    private const string BatchEntityType = "Finance.InstrumentOpeningBatch";
    private const string CustomerInstrumentEntityType = "Finance.CustomerInstrument";
    private const string GivenInstrumentEntityType = "Finance.GivenInstrument";
    private const int BatchSubmitted = 1, BatchApproved = 2, BatchRejected = 3, BatchAwaitingPeriod = 4;
    private const int CustomerReversed = (int)CustomerInstrumentStatus.OpeningReversed;
    private const int GivenReversed = (int)GivenInstrumentStatus.OpeningReversed;

    /// <summary>How many times one line is offered again after a concurrent change of its batch.</summary>
    private const int LineAttempts = 3;

    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();
    private static readonly JsonSerializerOptions AuditJson = new(JsonSerializerDefaults.Web);

    private async Task<StoredAnswer> StoreSubmissionAsync(Scope scope, FinanceContext context, CommandMetadata metadata,
        string payloadHash, Guid batchId, Analysis analysis, CancellationToken cancellationToken)
    {
        var keyHash = KeyHash(metadata.IdempotencyKey.Trim());
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var row = new FinanceInstrumentOpeningBatchRow
            {
                CompanyId = scope.CompanyId, Id = batchId, Status = BatchSubmitted, FileName = analysis.Preview.FileName,
                ContentSha256 = analysis.Preview.ContentSha256, LineCount = analysis.Lines.Count,
                WarningCount = analysis.Preview.Warnings.Count, SubmittedBy = scope.ActorId, SubmittedAtUtc = timeProvider.GetUtcNow(),
                Version = 1, CorrelationId = context.CorrelationId.Trim(),
            };
            dbContext.InstrumentOpeningBatches.Add(row);
            dbContext.InstrumentOpeningBatchLines.AddRange(analysis.Lines);
            var view = View(row, analysis.Lines, new Progress(0, 0, 0));
            AddCommand(scope, context, SubmitCommand, keyHash, payloadHash, row.Id, view);
            AuditBatch(scope, context, metadata, row.Id, "finance.instrument-opening-batch.submitted.v1", "Submit", null, 1, "{}",
                view, $"Çek/senet açılış dosyası {row.FileName} ({row.LineCount} çek/senet)");
            await dbContext.SaveChangesAsync(cancellationToken);
            await RequireStillAsync(scope, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            return new StoredAnswer(view, false, null);
        }
        catch (DbUpdateException exception) when (IsConflict(exception))
        {
            await transaction.RollbackAsync(CancellationToken.None);
            dbContext.ChangeTracker.Clear();
            if (await FindReplayAsync(SubmitCommand, keyHash, payloadHash, scope, cancellationToken) is { } winner) return winner;
            throw new FinanceInstrumentOpeningBatchException(409, FinanceInstrumentOpeningBatchCodesV1.SourceAlreadyLoaded,
                innerException: exception);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<StoredAnswer> StoreDecisionAsync(Scope scope, FinanceContext context, CommandMetadata metadata,
        string keyHash, string payloadHash, Guid batchId, DecideFinanceInstrumentOpeningBatchV1 request, string? reason,
        bool awaitingPeriod, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var row = await dbContext.InstrumentOpeningBatches.SingleOrDefaultAsync(batch => batch.Id == batchId, cancellationToken)
                ?? throw new FinanceInstrumentOpeningBatchException(404, FinanceInstrumentOpeningBatchCodesV1.NotFound);
            // An approved batch whose application stopped is continued by an approve decision at its approved version.
            var continues = row.Status == BatchApproved && request.Approve;
            if (row.Status != BatchSubmitted && row.Status != BatchAwaitingPeriod && !continues)
                throw new FinanceInstrumentOpeningBatchException(409, FinanceInstrumentOpeningBatchCodesV1.AlreadyDecided);
            if (row.Version != request.ExpectedVersion)
                throw new FinanceInstrumentOpeningBatchException(409, FinanceInstrumentOpeningBatchCodesV1.VersionConflict);
            if (!string.Equals(row.ContentSha256, request.ContentSha256, StringComparison.Ordinal))
                throw new FinanceInstrumentOpeningBatchException(409, FinanceInstrumentOpeningBatchCodesV1.HashMismatch);
            // YOL-D51: the preparer never decides their own file (the schema enforces it too).
            if (string.Equals(row.SubmittedBy, scope.ActorId, StringComparison.Ordinal))
                throw new FinanceInstrumentOpeningBatchException(409, FinanceInstrumentOpeningBatchCodesV1.SelfDecision);
            if (request.Approve && awaitingPeriod && row.Status == BatchAwaitingPeriod)
                throw new FinanceInstrumentOpeningBatchException(409, FinanceInstrumentOpeningBatchCodesV1.PeriodDecisionPending);
            var lines = await LinesAsync(batchId, cancellationToken);
            var progress = await ProgressAsync(row, cancellationToken);
            var before = View(row, lines, progress);
            if (request.Approve && awaitingPeriod)
            {
                // YOL-D264 item 4: nothing is recorded and no journal is suggested; the lines keep their serials and wait.
                var waitingVersion = row.Version;
                row.Status = BatchAwaitingPeriod;
                row.DecidedBy = scope.ActorId;
                row.DecidedAtUtc = timeProvider.GetUtcNow();
                row.DecisionReason = reason;
                row.Version = checked(row.Version + 1);
                var waiting = View(row, lines, new Progress(0, 0, 0));
                AddCommand(scope, context, DecideCommand, keyHash, payloadHash, row.Id, waiting);
                AuditBatch(scope, context, metadata, row.Id, "finance.instrument-opening-batch.awaiting-period-decision.v1", "Approve",
                    waitingVersion, row.Version, Serialize(before), waiting,
                    reason ?? throw new FinanceInstrumentOpeningBatchException(400, FinanceInstrumentOpeningBatchCodesV1.LateReasonRequired));
                before = waiting;
            }
            else if (continues)
            {
                // ASSUMPTION-GECDEVIR-6: a late batch without a reason gets it here, once; its lines are then recorded.
                if (row.DecisionReason is null && reason is not null)
                {
                    row.DecisionReason = reason;
                    row.Version = checked(row.Version + 1);
                    before = View(row, lines, progress);
                }

                AddCommand(scope, context, DecideCommand, keyHash, payloadHash, row.Id, before);
                AuditBatch(scope, context, metadata, row.Id, "finance.instrument-opening-batch.apply-continued.v1", "Approve",
                    request.ExpectedVersion, row.Version, Serialize(before), before,
                    $"Çek/senet açılış dosyasının uygulaması sürdürüldü ({progress.Applied}/{row.LineCount - progress.Excluded} kayıtlı)");
            }
            else
            {
                row.Status = request.Approve ? BatchApproved : BatchRejected;
                row.DecidedBy = scope.ActorId;
                row.DecidedAtUtc = timeProvider.GetUtcNow();
                row.DecisionReason = reason;
                row.Version = checked(row.Version + 1);
                if (!request.Approve)
                {
                    foreach (var line in await dbContext.InstrumentOpeningBatchLines.Where(line => line.BatchId == batchId)
                                 .ToListAsync(cancellationToken))
                        line.Released = true;
                }

                var after = View(row, lines, new Progress(0, 0, 0));
                AddCommand(scope, context, DecideCommand, keyHash, payloadHash, row.Id, after);
                AuditBatch(scope, context, metadata, row.Id,
                    request.Approve ? "finance.instrument-opening-batch.approved.v1" : "finance.instrument-opening-batch.rejected.v1",
                    request.Approve ? "Approve" : "Reject", request.ExpectedVersion, row.Version, Serialize(before), after,
                    reason ?? $"Çek/senet açılış dosyası onaylandı ({row.LineCount} çek/senet)");
                before = after;
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            await RequireStillAsync(scope, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            return new StoredAnswer(before, false, null);
        }
        catch (DbUpdateException exception) when (IsConflict(exception))
        {
            await transaction.RollbackAsync(CancellationToken.None);
            dbContext.ChangeTracker.Clear();
            if (await FindReplayAsync(DecideCommand, keyHash, payloadHash, scope, cancellationToken) is { } winner) return winner;
            throw new FinanceInstrumentOpeningBatchException(409, FinanceInstrumentOpeningBatchCodesV1.VersionConflict,
                innerException: exception);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<StoredAnswer> StoreExclusionAsync(Scope scope, FinanceContext context, CommandMetadata metadata,
        string keyHash, string payloadHash, Guid batchId, long expectedVersion, string contentSha256, int[] ordered,
        string reason, IReadOnlySet<int> blocked, IReadOnlySet<Guid> approvedDays, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var row = await LockApprovedAsync(scope, batchId, expectedVersion, contentSha256, cancellationToken);
            // A late day approved since the lines were judged: they are read again, not taken out.
            if (!(await FinanceOpeningLedgerDay.ApprovedDecisionsAsync(dbContext, FinanceOpeningLateLedgerDecisionRow.InstrumentBatch, batchId,
                    ordered, cancellationToken)).IsSubsetOf(approvedDays))
                throw new FinanceInstrumentOpeningBatchException(409, FinanceInstrumentOpeningBatchCodesV1.VersionConflict);
            var progress = await ProgressAsync(row, cancellationToken);
            var lines = await LinesAsync(batchId, cancellationToken);
            if (progress.Applied + progress.Excluded + progress.Reversed >= row.LineCount)
                throw new FinanceInstrumentOpeningBatchException(409, FinanceInstrumentOpeningBatchCodesV1.NotIncomplete);
            var pending = (await PendingLinesTrackedAsync(batchId, cancellationToken)).ToDictionary(line => line.LineNumber);
            var invalid = ordered.Select(number => (number, code: !pending.ContainsKey(number)
                    ? FinanceInstrumentOpeningBatchCodesV1.LineNotPending
                    : !blocked.Contains(number) ? FinanceInstrumentOpeningBatchCodesV1.LineNotBlocked : null))
                .Where(item => item.code is not null).ToArray();
            if (invalid.Length > 0)
                throw new FinanceInstrumentOpeningBatchException(422, FinanceInstrumentOpeningBatchCodesV1.LinesInvalid,
                    [.. invalid.Select(item => new FinanceInstrumentOpeningIssueV1(item.number, "lineNumbers", item.code!))]);
            var before = Serialize(View(row, lines, progress) with { Version = expectedVersion });
            var excludedAt = timeProvider.GetUtcNow();
            foreach (var line in ordered.Select(number => pending[number]))
            {
                line.Released = true;
                line.ExcludedReason = reason;
                line.ExcludedBy = scope.ActorId;
                line.ExcludedAtUtc = excludedAt;
            }

            var view = View(row, lines, progress with { Excluded = progress.Excluded + ordered.Length });
            AddCommand(scope, context, ExcludeCommand, keyHash, payloadHash, row.Id, view);
            var text = $"Çek/senet açılış dosyasından {ordered.Length} satır çıkarıldı ({string.Join(", ", ordered)}): {reason}";
            AuditBatch(scope, context, metadata, row.Id, "finance.instrument-opening-batch.lines-excluded.v1", "Exclude",
                expectedVersion, row.Version, before, view, Truncate(text, ReasonMaximumLength));
            await dbContext.SaveChangesAsync(cancellationToken);
            await RequireStillAsync(scope, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            return new StoredAnswer(view, false, null);
        }
        catch (DbUpdateException exception) when (IsConflict(exception))
        {
            await transaction.RollbackAsync(CancellationToken.None);
            dbContext.ChangeTracker.Clear();
            if (await FindReplayAsync(ExcludeCommand, keyHash, payloadHash, scope, cancellationToken) is { } winner) return winner;
            throw new FinanceInstrumentOpeningBatchException(409, FinanceInstrumentOpeningBatchCodesV1.VersionConflict,
                innerException: exception);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>
    /// The reversal of recorded opening instruments entered by mistake, in one transaction: the batch's lock first (an
    /// application of the same batch commits before or fails on the moved version), then every named line must hold a
    /// recorded instrument that is untouched since the opening (version 1, still in its opening status: a later step is a
    /// fact of its own and is undone by its own reverse flow). Each instrument turns <c>OpeningReversed</c> with one movement
    /// on its opening date and its audit event; its line is released so a corrected file can carry it again. Its party
    /// rows (the opening pair, or a given instrument's issue and opening debt) cancel out, so nothing is written to the
    /// party ledger; it leaves the risk and its serial is free.
    /// </summary>
    private async Task<StoredAnswer> StoreReversalAsync(Scope scope, FinanceContext context, CommandMetadata metadata,
        string keyHash, string payloadHash, Guid batchId, long expectedVersion, string contentSha256, int[] ordered, string reason,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            var row = await LockApprovedAsync(scope, batchId, expectedVersion, contentSha256, cancellationToken);
            var lines = await dbContext.InstrumentOpeningBatchLines.Where(line => line.BatchId == batchId && ordered.Contains(line.LineNumber))
                .ToDictionaryAsync(line => line.LineNumber, cancellationToken);
            var ids = lines.Values.Select(line => line.InstrumentId).ToArray();
            var customers = await dbContext.CustomerInstruments.Where(item => ids.Contains(item.Id)).ToDictionaryAsync(item => item.Id, cancellationToken);
            var given = await dbContext.GivenInstruments.Where(item => ids.Contains(item.Id)).ToDictionaryAsync(item => item.Id, cancellationToken);
            var invalid = new List<FinanceInstrumentOpeningIssueV1>();
            foreach (var number in ordered)
            {
                string? code = null;
                if (!lines.TryGetValue(number, out var line) || line.Released)
                    code = FinanceInstrumentOpeningBatchCodesV1.LineNotApplied;
                else if (customers.TryGetValue(line.InstrumentId, out var customer))
                    code = customer.Version != 1 || customer.Status != customer.OpeningStatus ? FinanceInstrumentOpeningBatchCodesV1.InstrumentMoved : null;
                else if (given.TryGetValue(line.InstrumentId, out var own))
                    code = own.Version != 1 || own.Status != (int)GivenInstrumentStatus.Issued ? FinanceInstrumentOpeningBatchCodesV1.InstrumentMoved : null;
                else code = FinanceInstrumentOpeningBatchCodesV1.LineNotApplied;
                if (code is not null) invalid.Add(new FinanceInstrumentOpeningIssueV1(number, "lineNumbers", code));
            }

            // FNS-D310: an instrument recorded on an approved late day is reversed on that day, so its month must still be open.
            // One recorded on the cut-off day is judged by the opening cut-off guard, as before.
            foreach (var late in ordered.Where(number => lines.ContainsKey(number) && OpeningDayOf(lines[number]) != lines[number].AsOfDate)
                         .GroupBy(number => OpeningDayOf(lines[number])).ToArray())
                switch (await FinanceOpeningLedgerDay.PeriodAsync(recordPeriods, context, late.Key, cancellationToken))
                {
                    case RecordPeriodOutcome.Open: break;
                    case RecordPeriodOutcome.NotOpen:
                        invalid.AddRange(late.Select(number => new FinanceInstrumentOpeningIssueV1(number, "lineNumbers",
                            FinanceOpeningLedgerDayCodesV1.PeriodNotOpen)));
                        break;
                    default:
                        throw new FinanceInstrumentOpeningBatchException(503, FinanceInstrumentOpeningBatchCodesV1.OwnerUnavailable);
                }

            if (invalid.Count > 0)
                throw new FinanceInstrumentOpeningBatchException(422, FinanceInstrumentOpeningBatchCodesV1.LinesInvalid,
                    [.. invalid.OrderBy(issue => issue.LineNumber)]);
            var progress = await ProgressAsync(row, cancellationToken);
            var allLines = await LinesAsync(batchId, cancellationToken);
            var before = Serialize(View(row, allLines, progress) with { Version = expectedVersion });
            var now = timeProvider.GetUtcNow();
            var note = Truncate(reason, CustomerInstrumentRules.NoteMaximumLength);
            foreach (var number in ordered)
            {
                var line = lines[number];
                line.Released = true;
                if (customers.TryGetValue(line.InstrumentId, out var customer))
                {
                    var auditBefore = CustomerAudit(customer);
                    var from = customer.Status;
                    customer.Status = CustomerReversed;
                    customer.Version = 2;
                    customer.UpdatedBy = scope.ActorId;
                    customer.UpdatedAtUtc = now;
                    dbContext.CustomerInstrumentMovements.Add(new CustomerInstrumentMovementRow
                    {
                        Id = Derive(customer.Id, "reversal-movement", 2), CompanyId = scope.CompanyId, InstrumentId = customer.Id,
                        Version = 2, FromStatus = from, ToStatus = CustomerReversed, OccurredOn = OpeningDayOf(line),
                        TreasuryAccountId = customer.TreasuryAccountId, Note = note, RecordedBy = scope.ActorId, RecordedAtUtc = now,
                        CorrelationId = context.CorrelationId.Trim(),
                    });
                    Audit(scope, context, metadata, CustomerInstrumentEntityType, customer.Id,
                        "finance.customer-instrument.opening-reversed.v1", "Reverse", 1, 2, auditBefore, CustomerAudit(customer),
                        ApprovalJson(row, number, line), Truncate($"Açılış çeki/senedi ters kaydedildi (satır {number}): {reason}", ReasonMaximumLength));
                }
                else
                {
                    var own = given[line.InstrumentId];
                    var auditBefore = GivenAudit(own);
                    own.Status = GivenReversed;
                    own.Version = 2;
                    own.UpdatedBy = scope.ActorId;
                    own.UpdatedAtUtc = now;
                    dbContext.GivenInstrumentMovements.Add(new GivenInstrumentMovementRow
                    {
                        Id = Derive(own.Id, "reversal-movement", 2), CompanyId = scope.CompanyId, InstrumentId = own.Id, Version = 2,
                        FromStatus = (int)GivenInstrumentStatus.Issued, ToStatus = GivenReversed, PartyId = own.PartyId,
                        CompanyAccountId = own.CompanyAccountId, BankAccountId = own.BankAccountId, CurrencyId = own.CurrencyId,
                        AmountText = own.AmountText, OccurredOn = OpeningDayOf(line), Note = note, RecordedBy = scope.ActorId,
                        RecordedAtUtc = now, CorrelationId = context.CorrelationId.Trim(),
                    });
                    Audit(scope, context, metadata, GivenInstrumentEntityType, own.Id, "finance.given-instrument.opening-reversed.v1",
                        "Reverse", 1, 2, auditBefore, GivenAudit(own), ApprovalJson(row, number, line),
                        Truncate($"Açılış verilen çeki/senedi ters kaydedildi (satır {number}): {reason}", ReasonMaximumLength));
                }
            }

            DateOnly OpeningDayOf(FinanceInstrumentOpeningBatchLineRow line) =>
                customers.TryGetValue(line.InstrumentId, out var received) ? received.OpeningOn ?? line.AsOfDate
                : given.TryGetValue(line.InstrumentId, out var issued) ? issued.OpeningOn ?? line.AsOfDate : line.AsOfDate;

            var view = View(row, allLines, progress with
            {
                Applied = progress.Applied - ordered.Length, Reversed = progress.Reversed + ordered.Length,
            });
            AddCommand(scope, context, ReverseCommand, keyHash, payloadHash, row.Id, view);
            AuditBatch(scope, context, metadata, row.Id, "finance.instrument-opening-batch.lines-reversed.v1", "Reverse",
                expectedVersion, row.Version, before, view,
                Truncate($"Çek/senet açılış dosyasından {ordered.Length} çek/senet ters kaydedildi ({string.Join(", ", ordered)}): {reason}",
                    ReasonMaximumLength));
            await dbContext.SaveChangesAsync(cancellationToken);
            await RequireStillAsync(scope, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            return new StoredAnswer(view, false, null);
        }
        catch (DbUpdateException exception) when (IsConflict(exception))
        {
            await transaction.RollbackAsync(CancellationToken.None);
            dbContext.ChangeTracker.Clear();
            if (await FindReplayAsync(ReverseCommand, keyHash, payloadHash, scope, cancellationToken) is { } winner) return winner;
            throw new FinanceInstrumentOpeningBatchException(409, FinanceInstrumentOpeningBatchCodesV1.VersionConflict,
                innerException: exception);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>The approved batch at the version and hash seen, by an approver other than the preparer, its version moved first.</summary>
    private async Task<FinanceInstrumentOpeningBatchRow> LockApprovedAsync(Scope scope, Guid batchId, long expectedVersion,
        string contentSha256, CancellationToken cancellationToken)
    {
        var row = await dbContext.InstrumentOpeningBatches.SingleOrDefaultAsync(batch => batch.Id == batchId, cancellationToken)
            ?? throw new FinanceInstrumentOpeningBatchException(404, FinanceInstrumentOpeningBatchCodesV1.NotFound);
        if (row.Status != BatchApproved)
            throw new FinanceInstrumentOpeningBatchException(409, FinanceInstrumentOpeningBatchCodesV1.NotIncomplete);
        if (row.Version != expectedVersion)
            throw new FinanceInstrumentOpeningBatchException(409, FinanceInstrumentOpeningBatchCodesV1.VersionConflict);
        if (!string.Equals(row.ContentSha256, contentSha256, StringComparison.Ordinal))
            throw new FinanceInstrumentOpeningBatchException(409, FinanceInstrumentOpeningBatchCodesV1.HashMismatch);
        if (string.Equals(row.SubmittedBy, scope.ActorId, StringComparison.Ordinal))
            throw new FinanceInstrumentOpeningBatchException(409, FinanceInstrumentOpeningBatchCodesV1.SelfDecision);
        // The batch's lock first: a line application of this batch commits before (and reads as applied) or fails on the
        // moved version and records nothing.
        row.Version = checked(row.Version + 1);
        await dbContext.SaveChangesAsync(cancellationToken);
        return row;
    }

    /// <summary>
    /// Records one line's instrument: in one transaction the batch row joins the save unchanged under its version (an
    /// exclusion or a reversal that moved it makes the save fail and the line is read again), the line must still be
    /// pending, and then one customer or given instrument with the line's derived id is inserted with its opening movement
    /// (the opening date as its business date) and its audit event. The identity indexes decide a race with an instrument
    /// recorded meanwhile in the ERP (serial_in_use). Answers null when recorded (or already recorded), or the block code.
    /// </summary>
    private async Task<string?> RecordLineAsync(Scope scope, FinanceContext context, CommandMetadata metadata, Guid batchId,
        int lineNumber, CancellationToken cancellationToken)
    {
        for (var round = 1; ; round++)
        {
            dbContext.ChangeTracker.Clear();
            // SERIALIZABLE: Accounting's period answer is held until this line commits (FNS-D310).
            await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            try
            {
                var batch = await dbContext.InstrumentOpeningBatches.SingleOrDefaultAsync(row => row.Id == batchId, cancellationToken);
                var line = await dbContext.InstrumentOpeningBatchLines.AsNoTracking()
                    .SingleOrDefaultAsync(row => row.BatchId == batchId && row.LineNumber == lineNumber, cancellationToken);
                if (batch is not { Status: BatchApproved } || line is null || line.Released
                    || await RecordedAsync(line, cancellationToken))
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    return null;
                }

                // FNS-D310: the opening day of the instrument: the cut-off day, or its batch's approved late day.
                var day = await FinanceOpeningLedgerDay.ForLineAsync(dbContext, context, FinanceOpeningLateLedgerDecisionRow.InstrumentBatch,
                    batchId, batch.ContentSha256, lineNumber, line.CurrencyId, openingCutoff, openingRelease, recordPeriods, timeProvider, cancellationToken);
                if (day.Waiting is { } waiting)
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    return waiting;
                }

                if (day is not { LedgerOn: { } ledgerOn, CutoffOn: { } cutoffOn })
                    throw new FinanceInstrumentOpeningBatchException(503, FinanceInstrumentOpeningBatchCodesV1.OwnerUnavailable);
                if (line.AsOfDate != cutoffOn)
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    return FinanceInstrumentOpeningBatchCodesV1.AsOfDateNotCutoff;
                }

                if (day.Decision is { } late)
                {
                    // kural: the line keeps who let it in, when and why; written once, with the record itself.
                    dbContext.Attach(line);
                    line.LateAcceptedBy = late.DecidedBy;
                    line.LateAcceptedAtUtc = late.DecidedAtUtc;
                    line.LateAcceptanceReason = late.DecisionReason ?? late.Reason;
                }

                var now = timeProvider.GetUtcNow();
                var approval = ApprovalJson(batch, lineNumber, line);
                if (line.Direction == ReceivedDirection) AddCustomerInstrument(scope, context, metadata, batch, line, ledgerOn, approval, now);
                else AddGivenInstrument(scope, context, metadata, batch, line, ledgerOn, approval, now);
                dbContext.Entry(batch).Property(row => row.Version).IsModified = true;
                await dbContext.SaveChangesAsync(cancellationToken);
                await RequireStillAsync(scope, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                dbContext.ChangeTracker.Clear();
                return null;
            }
            catch (DbUpdateException exception) when (IsSerialClash(exception))
            {
                await transaction.RollbackAsync(CancellationToken.None);
                dbContext.ChangeTracker.Clear();
                return FinanceInstrumentOpeningBatchCodesV1.SerialInUse;
            }
            catch (DbUpdateException exception) when (IsConflict(exception))
            {
                await transaction.RollbackAsync(CancellationToken.None);
                dbContext.ChangeTracker.Clear();
                if (round < LineAttempts) continue;
                return FinanceInstrumentOpeningBatchCodesV1.VersionConflict;
            }
            catch (Exception exception) when (round < LineAttempts && FinanceOpeningLedgerDay.IsDeadlock(exception))
            {
                // SQL Server already rolled the victim back: nothing of this line was written, so it is read again.
                await FinanceOpeningLedgerDay.RollbackVictimAsync(transaction);
                dbContext.ChangeTracker.Clear();
            }
            catch
            {
                await transaction.RollbackAsync(CancellationToken.None);
                dbContext.ChangeTracker.Clear();
                throw;
            }
        }
    }

    /// <summary>
    /// SINAN-CEVAP 7545199574 item 1 / 7555933914 items 5-6: the customer instrument in its opening status on the opening
    /// date. The opening movement names no endorsee (it is not a party step): an endorsed instrument's endorsement happened
    /// in Mikro, so neither balance moves now; its later dishonour is the party step that re-opens both.
    /// </summary>
    private void AddCustomerInstrument(Scope scope, FinanceContext context, CommandMetadata metadata,
        FinanceInstrumentOpeningBatchRow batch, FinanceInstrumentOpeningBatchLineRow line, DateOnly openingOn,
        string approval, DateTimeOffset now)
    {
        var status = (int)FinanceInstrumentOpeningBatchFormatV1.ReceivedStatusOf(line.StatusText);
        var atBank = status == (int)CustomerInstrumentStatus.AtBankForCollection;
        var endorsed = status == (int)CustomerInstrumentStatus.Endorsed;
        var row = new CustomerInstrumentRow
        {
            Id = line.InstrumentId, CompanyId = scope.CompanyId, Version = 1, Kind = line.Kind, Status = status,
            PartyId = line.PartyId, CompanyAccountId = line.CompanyAccountId, SerialNumber = line.SerialNumber,
            Drawer = line.Drawer!, BankName = line.BankName, BranchName = line.BranchName, DueOn = line.DueOn,
            ReceivedOn = line.IssuedOrReceivedOn, CurrencyId = line.CurrencyId, AmountText = line.AmountText,
            ProfileId = line.ProfileId, ProfileVersion = line.ProfileVersion,
            TreasuryAccountId = atBank ? line.BankAccountId : null, StatusChangedOn = openingOn,
            EndorseePartyId = endorsed ? line.EndorseePartyId : null,
            EndorseeCompanyAccountId = endorsed ? line.EndorseeCompanyAccountId : null,
            OpeningOn = openingOn, OpeningStatus = status,
            ReceivedBy = scope.ActorId, ReceivedAtUtc = now, UpdatedBy = scope.ActorId, UpdatedAtUtc = now,
        };
        dbContext.CustomerInstruments.Add(row);
        dbContext.CustomerInstrumentMovements.Add(new CustomerInstrumentMovementRow
        {
            Id = Derive(row.Id, "opening-movement", 1), CompanyId = scope.CompanyId, InstrumentId = row.Id, Version = 1,
            FromStatus = null, ToStatus = status, OccurredOn = openingOn, TreasuryAccountId = row.TreasuryAccountId,
            Note = Truncate($"Açılış ({batch.FileName}, satır {line.LineNumber})", CustomerInstrumentRules.NoteMaximumLength),
            RecordedBy = scope.ActorId, RecordedAtUtc = now, CorrelationId = context.CorrelationId.Trim(),
        });
        Audit(scope, context, metadata, CustomerInstrumentEntityType, row.Id, "finance.customer-instrument.opening-recorded.v1",
            "Create", null, 1, "{}", CustomerAudit(row), approval,
            $"Açılış müşteri çeki/senedi ({batch.FileName}, satır {line.LineNumber}): {line.StatusText} {line.SerialNumber}");
    }

    /// <summary>
    /// SINAN-CEVAP 7555933914 item 4: the own given instrument issued on the opening date; its party ledger reads the issue
    /// (the supplier's debit) and the opening debt (credit) together, so the balance does not move; paying it at maturity
    /// is a bank outflow only.
    /// </summary>
    private void AddGivenInstrument(Scope scope, FinanceContext context, CommandMetadata metadata,
        FinanceInstrumentOpeningBatchRow batch, FinanceInstrumentOpeningBatchLineRow line, DateOnly openingOn,
        string approval, DateTimeOffset now)
    {
        var row = new GivenInstrumentRow
        {
            Id = line.InstrumentId, CompanyId = scope.CompanyId, Version = 1, Kind = line.Kind,
            Status = (int)GivenInstrumentStatus.Issued, PartyId = line.PartyId, CompanyAccountId = line.CompanyAccountId,
            BankAccountId = line.BankAccountId!.Value, SerialNumber = line.SerialNumber, DueOn = line.DueOn,
            IssuedOn = line.IssuedOrReceivedOn, CurrencyId = line.CurrencyId, AmountText = line.AmountText,
            ProfileId = line.ProfileId, ProfileVersion = line.ProfileVersion, StatusChangedOn = openingOn,
            OpeningOn = openingOn, IssuedBy = scope.ActorId, IssuedAtUtc = now, UpdatedBy = scope.ActorId, UpdatedAtUtc = now,
        };
        dbContext.GivenInstruments.Add(row);
        dbContext.GivenInstrumentMovements.Add(new GivenInstrumentMovementRow
        {
            Id = Derive(row.Id, "opening-movement", 1), CompanyId = scope.CompanyId, InstrumentId = row.Id, Version = 1,
            FromStatus = null, ToStatus = (int)GivenInstrumentStatus.Issued, PartyId = row.PartyId,
            CompanyAccountId = row.CompanyAccountId, BankAccountId = row.BankAccountId, CurrencyId = row.CurrencyId,
            AmountText = row.AmountText, OccurredOn = openingOn,
            Note = Truncate($"Açılış ({batch.FileName}, satır {line.LineNumber})", GivenInstrumentRules.NoteMaximumLength),
            RecordedBy = scope.ActorId, RecordedAtUtc = now, CorrelationId = context.CorrelationId.Trim(),
        });
        Audit(scope, context, metadata, GivenInstrumentEntityType, row.Id, "finance.given-instrument.opening-recorded.v1",
            "Create", null, 1, "{}", GivenAudit(row), approval,
            $"Açılış verilen çeki/senedi ({batch.FileName}, satır {line.LineNumber}): {line.SerialNumber}");
    }

    private static string ApprovalJson(FinanceInstrumentOpeningBatchRow batch, int lineNumber, FinanceInstrumentOpeningBatchLineRow line) =>
        JsonSerializer.Serialize(new
        {
            rule = "YOL-D53", approvedBy = batch.DecidedBy, preparedBy = batch.SubmittedBy, batchId = batch.Id, lineNumber,
            sourceSystem = line.SourceSystem, sourceId = line.SourceId, partyCodeAsWritten = line.PartyCodeAsWritten,
            status = line.StatusText, exchangeRate = line.ExchangeRateText, functionalAmount = line.FunctionalAmountText,
            mikroFunctionalAmount = line.MikroFunctionalAmountText, contentSha256 = batch.ContentSha256,
        }, AuditJson);

    /// <summary>The instrument's identities, dates and status; the face value is never copied into audit JSON.</summary>
    private static string CustomerAudit(CustomerInstrumentRow row) => JsonSerializer.Serialize(new
    {
        id = row.Id, kind = row.Kind, status = row.Status, partyId = row.PartyId, companyAccountId = row.CompanyAccountId,
        serialNumber = row.SerialNumber, dueOn = row.DueOn, receivedOn = row.ReceivedOn, currencyId = row.CurrencyId,
        treasuryAccountId = row.TreasuryAccountId, endorseePartyId = row.EndorseePartyId,
        endorseeCompanyAccountId = row.EndorseeCompanyAccountId, openingOn = row.OpeningOn, openingStatus = row.OpeningStatus,
        version = row.Version,
    }, AuditJson);

    private static string GivenAudit(GivenInstrumentRow row) => JsonSerializer.Serialize(new
    {
        id = row.Id, kind = row.Kind, status = row.Status, partyId = row.PartyId, companyAccountId = row.CompanyAccountId,
        bankAccountId = row.BankAccountId, serialNumber = row.SerialNumber, dueOn = row.DueOn, issuedOn = row.IssuedOn,
        currencyId = row.CurrencyId, openingOn = row.OpeningOn, version = row.Version,
    }, AuditJson);

    /// <summary>Whether the line's instrument was recorded (in either register, by its derived id).</summary>
    private async Task<bool> RecordedAsync(FinanceInstrumentOpeningBatchLineRow line, CancellationToken cancellationToken) =>
        line.Direction == ReceivedDirection
            ? await dbContext.CustomerInstruments.AsNoTracking().AnyAsync(item => item.Id == line.InstrumentId, cancellationToken)
            : await dbContext.GivenInstruments.AsNoTracking().AnyAsync(item => item.Id == line.InstrumentId, cancellationToken);

    private async Task RecordApplyOutcomeAsync(Scope scope, FinanceContext context, CommandMetadata metadata, Guid batchId,
        string? failureCode, CancellationToken cancellationToken)
    {
        dbContext.ChangeTracker.Clear();
        var row = await dbContext.InstrumentOpeningBatches.SingleOrDefaultAsync(batch => batch.Id == batchId, cancellationToken);
        if (row is not { Status: BatchApproved } || string.Equals(row.ApplyFailureCode, failureCode, StringComparison.Ordinal))
        {
            dbContext.ChangeTracker.Clear();
            return;
        }

        var lines = await LinesAsync(batchId, cancellationToken);
        var progress = await ProgressAsync(row, cancellationToken);
        var before = Serialize(View(row, lines, progress));
        row.ApplyFailureCode = failureCode;
        AuditBatch(scope, context, metadata, row.Id,
            failureCode is null ? "finance.instrument-opening-batch.apply-completed.v1" : "finance.instrument-opening-batch.apply-stopped.v1",
            "Apply", row.Version, row.Version, before, View(row, lines, progress),
            failureCode is null
                ? $"Çek/senet açılış dosyasının uygulaması ilerledi ({progress.Applied}/{row.LineCount - progress.Excluded} kayıtlı)"
                : $"Çek/senet açılış dosyasının uygulaması durdu: {failureCode} ({progress.Applied}/{row.LineCount - progress.Excluded} kayıtlı)");
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // An exclusion or a reversal moved the batch after this read; its own run records the outcome.
        }
        finally
        {
            dbContext.ChangeTracker.Clear();
        }
    }

    private async Task<StoredAnswer?> FindReplayAsync(string command, string keyHash, string payloadHash, Scope scope,
        CancellationToken cancellationToken)
    {
        var stored = await dbContext.InstrumentOpeningBatchCommands.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == command && row.IdempotencyKeyHash == keyHash, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        if (stored is null) return null;
        if (!string.Equals(stored.PayloadHash, payloadHash, StringComparison.Ordinal)
            || !string.Equals(stored.ActorId, scope.ActorId, StringComparison.Ordinal))
            throw new FinanceInstrumentOpeningBatchException(409, FinanceInstrumentOpeningBatchCodesV1.IdempotencyConflict);
        var view = JsonSerializer.Deserialize<FinanceInstrumentOpeningBatchViewV1>(stored.ResultJson, Json)
            ?? throw new FinanceInstrumentOpeningBatchException(503, FinanceInstrumentOpeningBatchCodesV1.OwnerUnavailable);
        return new StoredAnswer(view, true, stored.CorrelationId);
    }

    private Task<FinanceInstrumentOpeningBatchRow?> ReadBatchAsync(Guid batchId, CancellationToken cancellationToken) =>
        dbContext.InstrumentOpeningBatches.AsNoTracking().SingleOrDefaultAsync(batch => batch.Id == batchId, cancellationToken);

    private async Task<IReadOnlyList<FinanceInstrumentOpeningBatchLineRow>> LinesAsync(Guid batchId, CancellationToken cancellationToken) =>
        await dbContext.InstrumentOpeningBatchLines.AsNoTracking().Where(line => line.BatchId == batchId)
            .OrderBy(line => line.LineNumber).ToListAsync(cancellationToken);

    private IQueryable<FinanceInstrumentOpeningBatchLineRow> PendingQuery(Guid batchId) =>
        dbContext.InstrumentOpeningBatchLines.Where(line => line.BatchId == batchId && !line.Released
            && !dbContext.CustomerInstruments.Any(item => item.Id == line.InstrumentId)
            && !dbContext.GivenInstruments.Any(item => item.Id == line.InstrumentId));

    /// <summary>The pending lines of a batch (not released, their instrument not recorded), in line order, at most <paramref name="take"/>.</summary>
    private async Task<IReadOnlyList<FinanceInstrumentOpeningBatchLineRow>> PendingLinesAsync(Guid batchId, int take,
        CancellationToken cancellationToken) =>
        await PendingQuery(batchId).AsNoTracking().OrderBy(line => line.LineNumber).Take(take).ToListAsync(cancellationToken);

    private async Task<IReadOnlyList<FinanceInstrumentOpeningBatchLineRow>> PendingLinesTrackedAsync(Guid batchId,
        CancellationToken cancellationToken) =>
        await PendingQuery(batchId).OrderBy(line => line.LineNumber).ToListAsync(cancellationToken);

    private async Task<FinanceInstrumentOpeningBatchViewV1> ViewAsync(Guid batchId, CancellationToken cancellationToken)
    {
        var row = await ReadBatchAsync(batchId, cancellationToken)
            ?? throw new FinanceInstrumentOpeningBatchException(404, FinanceInstrumentOpeningBatchCodesV1.NotFound);
        return View(row, await LinesAsync(batchId, cancellationToken), await ProgressAsync(row, cancellationToken));
    }

    private async Task<FinanceInstrumentOpeningLinesV1> LinePageAsync(Guid batchId, int offset, int limit,
        CancellationToken cancellationToken)
    {
        var row = await ReadBatchAsync(batchId, cancellationToken)
            ?? throw new FinanceInstrumentOpeningBatchException(404, FinanceInstrumentOpeningBatchCodesV1.NotFound);
        var query = dbContext.InstrumentOpeningBatchLines.AsNoTracking().Where(line => line.BatchId == batchId);
        var total = await query.CountAsync(cancellationToken);
        var page = await query.OrderBy(line => line.LineNumber).Skip(offset).Take(limit)
            .Select(line => new
            {
                Line = line,
                Customer = dbContext.CustomerInstruments.Where(item => item.Id == line.InstrumentId).Select(item => (int?)item.Status).FirstOrDefault(),
                Given = dbContext.GivenInstruments.Where(item => item.Id == line.InstrumentId).Select(item => (int?)item.Status).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
        return new FinanceInstrumentOpeningLinesV1(batchId, row.Version, total, offset, [.. page.Select(entry =>
        {
            var line = entry.Line;
            var recorded = entry.Customer ?? entry.Given;
            var state = recorded is null
                ? line.Released && row.Status == BatchApproved ? FinanceInstrumentOpeningLineStatesV1.Excluded
                    : line.Released ? FinanceInstrumentOpeningLineStatesV1.Released
                    : row.Status == BatchAwaitingPeriod ? FinanceInstrumentOpeningLineStatesV1.AwaitingPeriodDecision
                    : FinanceInstrumentOpeningLineStatesV1.Pending
                : entry.Customer == CustomerReversed || entry.Given == GivenReversed ? FinanceInstrumentOpeningLineStatesV1.Reversed
                : FinanceInstrumentOpeningLineStatesV1.Applied;
            return new FinanceInstrumentOpeningLineV1(line.LineNumber, line.SourceSystem, line.SourceId, DirectionName(line.Direction),
                line.Kind == ChequeKind ? FinanceInstrumentOpeningBatchFormatV1.Cheque : FinanceInstrumentOpeningBatchFormatV1.Note,
                line.StatusText, line.SerialNumber, line.Drawer, line.BankName, line.BranchName, line.PartyCodeAsWritten, line.PartyCode,
                line.LegalName, line.PartyId, line.CompanyAccountId, line.IssuedOrReceivedOn, line.AsOfDate, line.DueOn,
                line.CurrencyCode, line.AmountText, line.ExchangeRateText, line.FunctionalAmountText, line.MikroFunctionalAmountText,
                line.BankAccountName, line.BankAccountId, line.EndorseePartyCode, line.EndorseeLegalName, line.InstrumentId, state,
                line.Warnings.Length == 0 ? [] : line.Warnings.Split(','),
                FinanceOpeningLedgerDay.Exclusion(line.ExcludedReason, line.ExcludedBy, line.ExcludedAtUtc));
        })]);
    }

    /// <summary>The approver's list: every batch that is not rejected (submitted, applying or applied: a reversal starts from it), newest first.</summary>
    private async Task<IReadOnlyList<FinanceInstrumentOpeningBatchViewV1>> ListOpenAsync(int take, CancellationToken cancellationToken)
    {
        var rows = await dbContext.InstrumentOpeningBatches.AsNoTracking()
            .Where(batch => batch.Status == BatchSubmitted || batch.Status == BatchApproved || batch.Status == BatchAwaitingPeriod)
            .OrderByDescending(batch => batch.SubmittedAtUtc).ThenBy(batch => batch.Id).Take(take).ToListAsync(cancellationToken);
        var open = new List<FinanceInstrumentOpeningBatchViewV1>(rows.Count);
        foreach (var row in rows)
            open.Add(View(row, await LinesAsync(row.Id, cancellationToken), await ProgressAsync(row, cancellationToken)));
        return open;
    }

    /// <summary>The source records a live line of any batch already holds (DEC-MIG-001).</summary>
    private async Task<IReadOnlySet<(string SourceSystem, string SourceId)>> LoadedSourcesAsync(IReadOnlyCollection<string> sourceIds,
        CancellationToken cancellationToken)
    {
        var loaded = new HashSet<(string, string)>();
        foreach (var chunk in sourceIds.Chunk(1000))
            foreach (var row in await dbContext.InstrumentOpeningBatchLines.AsNoTracking()
                         .Where(line => !line.Released && chunk.Contains(line.SourceId))
                         .Select(line => new { line.SourceSystem, line.SourceId }).ToListAsync(cancellationToken))
                loaded.Add((row.SourceSystem, row.SourceId));
        return loaded;
    }

    /// <summary>Item 8: the (direction, serial key) pairs a live line of any batch already holds.</summary>
    private async Task<IReadOnlySet<(int Direction, string SerialKey)>> HeldSerialsAsync(
        IReadOnlyCollection<(int Direction, string SerialKey)> probes, CancellationToken cancellationToken)
    {
        var held = new HashSet<(int, string)>();
        foreach (var chunk in probes.Select(probe => probe.SerialKey).Distinct(StringComparer.Ordinal).Chunk(1000))
            foreach (var row in await dbContext.InstrumentOpeningBatchLines.AsNoTracking()
                         .Where(line => !line.Released && chunk.Contains(line.SerialKey))
                         .Select(line => new { line.Direction, line.SerialKey }).ToListAsync(cancellationToken))
                held.Add((row.Direction, row.SerialKey));
        return held;
    }

    /// <summary>
    /// Item 8: the serial keys of the instruments already recorded in the ERP with one of these serials — a received one in
    /// any status but an opening reversal (the ERP's identity index), a given one issued or paid (its live serial index).
    /// </summary>
    private async Task<IReadOnlySet<(int Direction, string SerialKey)>> SerialsInUseAsync(
        IReadOnlyCollection<(int Direction, string SerialNumber)> probes, CancellationToken cancellationToken)
    {
        var used = new HashSet<(int, string)>();
        var received = probes.Where(probe => probe.Direction == ReceivedDirection).Select(probe => probe.SerialNumber)
            .Distinct(StringComparer.Ordinal).ToArray();
        foreach (var chunk in received.Chunk(1000))
            foreach (var row in await dbContext.CustomerInstruments.AsNoTracking()
                         .Where(item => chunk.Contains(item.SerialNumber) && item.Status != CustomerReversed)
                         .Select(item => new { item.Kind, item.SerialNumber, item.Drawer, item.BankName }).ToListAsync(cancellationToken))
                used.Add((ReceivedDirection, SerialKey(ReceivedDirection, row.Kind, row.SerialNumber, row.Drawer, row.BankName, null)));
        var given = probes.Where(probe => probe.Direction == GivenDirection).Select(probe => probe.SerialNumber)
            .Distinct(StringComparer.Ordinal).ToArray();
        const int issued = (int)GivenInstrumentStatus.Issued;
        const int paid = (int)GivenInstrumentStatus.Paid;
        foreach (var chunk in given.Chunk(1000))
            foreach (var row in await dbContext.GivenInstruments.AsNoTracking()
                         .Where(item => chunk.Contains(item.SerialNumber) && (item.Status == issued || item.Status == paid))
                         .Select(item => new { item.Kind, item.SerialNumber, item.BankAccountId }).ToListAsync(cancellationToken))
                used.Add((GivenDirection, SerialKey(GivenDirection, row.Kind, row.SerialNumber, null, null, row.BankAccountId)));
        return used;
    }

    /// <summary>
    /// YOL-D118: the approved Finance bank accounts carrying one of these normalised codes (eligibility is judged per
    /// line). The code is unique per company, so a code names at most one account.
    /// </summary>
    private async Task<IReadOnlyList<BankAccountRow>> BankAccountsAsync(IReadOnlyCollection<string> codes,
        CancellationToken cancellationToken)
    {
        if (codes.Count == 0) return [];
        var found = new List<BankAccountRow>();
        foreach (var chunk in codes.Chunk(1000))
            found.AddRange(await dbContext.BankAccounts.AsNoTracking()
                .Where(account => account.Code != null && chunk.Contains(account.Code) && account.Status == FinanceBankAccountService.Approved)
                .ToListAsync(cancellationToken));
        return found;
    }

    /// <summary>The approved Finance bank accounts a staged batch already resolved, re-read by id before approval.</summary>
    private async Task<IReadOnlyList<BankAccountRow>> BankAccountsByIdAsync(IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken)
    {
        if (ids.Count == 0) return [];
        var found = new List<BankAccountRow>();
        foreach (var chunk in ids.Chunk(1000))
            found.AddRange(await dbContext.BankAccounts.AsNoTracking()
                .Where(account => chunk.Contains(account.Id) && account.Status == FinanceBankAccountService.Approved)
                .ToListAsync(cancellationToken));
        return found;
    }

    /// <summary>
    /// The batch's progress, derived and never stored: recorded lines still held (applied), released lines without an
    /// instrument of an approved batch (excluded), and released lines whose instrument was reversed (reversed).
    /// </summary>
    private async Task<Progress> ProgressAsync(FinanceInstrumentOpeningBatchRow row, CancellationToken cancellationToken)
    {
        var lines = dbContext.InstrumentOpeningBatchLines.AsNoTracking().Where(line => line.BatchId == row.Id);
        var recorded = lines.Where(line => dbContext.CustomerInstruments.Any(item => item.Id == line.InstrumentId)
            || dbContext.GivenInstruments.Any(item => item.Id == line.InstrumentId));
        var applied = await recorded.CountAsync(line => !line.Released, cancellationToken);
        if (row.Status != BatchApproved) return new Progress(applied, 0, 0);
        var reversed = await recorded.CountAsync(line => line.Released, cancellationToken);
        var excluded = await lines.CountAsync(line => line.Released, cancellationToken) - reversed;
        return new Progress(applied, excluded, reversed);
    }

    private static FinanceInstrumentOpeningBatchViewV1 View(FinanceInstrumentOpeningBatchRow row,
        IReadOnlyList<FinanceInstrumentOpeningBatchLineRow> lines, Progress progress) => new FinanceInstrumentOpeningBatchViewV1(row.Id,
        row.Status switch
        {
            BatchSubmitted => FinanceInstrumentOpeningBatchStatusesV1.Submitted,
            BatchApproved => FinanceInstrumentOpeningBatchStatusesV1.Approved,
            BatchRejected => FinanceInstrumentOpeningBatchStatusesV1.Rejected,
            BatchAwaitingPeriod => FinanceInstrumentOpeningBatchStatusesV1.AwaitingPeriodDecision,
            _ => throw new FinanceInstrumentOpeningBatchException(503, FinanceInstrumentOpeningBatchCodesV1.OwnerUnavailable),
        },
        row.FileName, row.ContentSha256, row.LineCount, row.WarningCount,
        Totals(lines.Select(line => (DirectionName(line.Direction), line.StatusText, line.CurrencyCode, line.AmountText))),
        row.SubmittedBy, row.SubmittedAtUtc, row.DecidedBy, row.DecidedAtUtc, row.DecisionReason, row.Version, progress.Applied,
        progress.Excluded, progress.Reversed, row.ApplyFailureCode);

    private void AddCommand(Scope scope, FinanceContext context, string command, string keyHash, string payloadHash, Guid batchId,
        FinanceInstrumentOpeningBatchViewV1 view) =>
        dbContext.InstrumentOpeningBatchCommands.Add(new FinanceInstrumentOpeningBatchCommandRow
        {
            CompanyId = scope.CompanyId, CommandName = command, IdempotencyKeyHash = keyHash, ActorId = scope.ActorId,
            PayloadHash = payloadHash, BatchId = batchId, ResultJson = Serialize(view), CorrelationId = context.CorrelationId.Trim(),
            RecordedAtUtc = timeProvider.GetUtcNow(),
        });

    private void AuditBatch(Scope scope, FinanceContext context, CommandMetadata metadata, Guid batchId, string eventType,
        string operation, long? versionBefore, long? versionAfter, string before, FinanceInstrumentOpeningBatchViewV1 after,
        string reason) =>
        Audit(scope, context, metadata, BatchEntityType, batchId, eventType, operation, versionBefore, versionAfter, before,
            Serialize(after), null, reason);

    private void Audit(Scope scope, FinanceContext context, CommandMetadata metadata, string entityType, Guid recordId,
        string eventType, string operation, long? versionBefore, long? versionAfter, string before, string after,
        string? approvalContextJson, string reason) =>
        auditEvents.Enqueue(new AuditEventDraft(
            scope.CompanyId,
            eventType,
            entityType,
            recordId.ToString("D"),
            operation,
            versionBefore,
            versionAfter,
            AuditActorTypes.User,
            scope.ActorId,
            scope.Permission,
            scope.RoleCodes,
            before,
            after,
            reason,
            approvalContextJson,
            AuditAiInvolvement.None,
            AiContextJson: null,
            correlation.SourceChannel,
            correlation.ClientIpAddress,
            correlation.UserAgent,
            context.CorrelationId,
            context.CausationId,
            metadata.IdempotencyKey));

    private static string Serialize(FinanceInstrumentOpeningBatchViewV1 view) => JsonSerializer.Serialize(view, Json);

    private static string KeyHash(string key) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    private static string PayloadHash<T>(T payload) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, Json))));

    private static bool IsConflict(DbUpdateException exception) =>
        exception is DbUpdateConcurrencyException || exception.InnerException is SqlException { Number: 2601 or 2627 };

    /// <summary>An instrument recorded meanwhile in the ERP took the serial (the ERP's identity indexes decide it).</summary>
    private static bool IsSerialClash(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 } sql
        && (sql.Message.Contains("UX_CustomerInstruments_Identity", StringComparison.Ordinal)
            || sql.Message.Contains("UX_GivenInstruments_LiveSerial", StringComparison.Ordinal));

    private sealed record StoredAnswer(FinanceInstrumentOpeningBatchViewV1 View, bool Replayed, string? CorrelationId);

    private sealed record Progress(int Applied, int Excluded, int Reversed);
}
