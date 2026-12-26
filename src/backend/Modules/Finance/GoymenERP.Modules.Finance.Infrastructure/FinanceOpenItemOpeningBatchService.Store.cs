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
/// P2-e batch rows. Submit writes the batch, its lines, the command record and one audit event in one transaction; the
/// decision changes only the batch's status under its version (an approval also writes the open item admission receipt, a
/// rejection releases the lines); each line's application writes one open item with its own audit event in its own
/// transaction, fenced on the batch version so an exclusion and an application never cross. The same Idempotency-Key and
/// payload replays the first answer (ADR-011); another payload or actor is <c>idempotency_conflict</c>. Nothing is deleted.
/// </summary>
public sealed partial class FinanceOpenItemOpeningBatchService
{
    internal const string SubmitCommand = "finance.open-item-opening-batch.submit";
    internal const string DecideCommand = "finance.open-item-opening-batch.decide";
    internal const string ExcludeCommand = "finance.open-item-opening-batch.exclude-lines";

    /// <summary>The admission receipt's source kind and version (one receipt per approved batch).</summary>
    internal const string ReceiptSourceKind = "opening.open-item-batch.v1";

    internal const string SourceVersion = "1";
    private const string BatchEntityType = "Finance.OpenItemOpeningBatch";
    private const string OpenItemEntityType = "Finance.OpenItem";
    private const int BatchSubmitted = 1, BatchApproved = 2, BatchRejected = 3, BatchAwaitingPeriod = 4;
    private const int PartyOpeningTarget = 3, OpeningProposed = 1, OpeningApproved = 2;

    /// <summary>How many times one line is offered again after a concurrent change of its batch.</summary>
    private const int LineAttempts = 3;

    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();

    private async Task<StoredAnswer> StoreSubmissionAsync(Scope scope, FinanceContext context, CommandMetadata metadata,
        string payloadHash, Guid batchId, int template, Analysis analysis, CancellationToken cancellationToken)
    {
        var keyHash = KeyHash(metadata.IdempotencyKey.Trim());
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await LockOpeningDocumentsAsync(scope, cancellationToken);
            // The other submission this one waited for may have been the same command.
            if (await FindReplayAsync(SubmitCommand, keyHash, payloadHash, scope, cancellationToken) is { } earlier)
            {
                await transaction.RollbackAsync(CancellationToken.None);
                return earlier;
            }

            var (issues, completions, _) = await HeldDocumentsAsync([.. analysis.Lines.Select(line => new DocumentProbe(line.LineNumber,
                line.CompanyAccountId, string.Empty, DocumentKey(line.OpenItemSourceKind, line.CompanyAccountId, line.DocumentNumber),
                line.CurrencyId, line.OriginalAmountText, line.OutstandingAmountText, line.CompletesBatchId is not null,
                line.PaidBeforeCutoffText ?? string.Empty, line.PaidEvidence ?? string.Empty))], cancellationToken);
            // A completion still names the opening line the analysis found.
            FinanceOpenItemOpeningIssueV1[] taken = [.. issues, .. analysis.Lines
                .Where(line => line.CompletesBatchId is { } completed && issues.All(issue => issue.LineNumber != line.LineNumber)
                    && !(completions.TryGetValue(line.LineNumber, out var found) && found.Held.BatchId == completed && found.Held.LineNumber == line.CompletesLineNumber))
                .Select(line => new FinanceOpenItemOpeningIssueV1(line.LineNumber, "documentNumber", FinanceOpenItemOpeningBatchCodesV1.DocumentInOpenBatch))];
            if (taken.Length > 0)
                throw new FinanceOpenItemOpeningBatchException(409, FinanceOpenItemOpeningBatchCodesV1.SourceAlreadyLoaded, taken);
            var row = new FinanceOpenItemOpeningBatchRow
            {
                CompanyId = scope.CompanyId, Id = batchId, TemplateKind = template, Status = BatchSubmitted,
                FileName = analysis.Preview.FileName, ContentSha256 = analysis.Preview.ContentSha256, LineCount = analysis.Lines.Count,
                WarningCount = analysis.Preview.Warnings.Count, SubmittedBy = scope.ActorId, SubmittedAtUtc = timeProvider.GetUtcNow(),
                Version = 1, CorrelationId = context.CorrelationId.Trim(),
            };
            dbContext.OpenItemOpeningBatches.Add(row);
            dbContext.OpenItemOpeningBatchLines.AddRange(analysis.Lines);
            var view = View(row, analysis.Lines, applied: 0, excluded: 0);
            AddCommand(scope, context, SubmitCommand, keyHash, payloadHash, row.Id, view);
            AuditBatch(scope, context, metadata, row.Id, "finance.open-item-opening-batch.submitted.v1", "Submit", null, 1, "{}",
                view, $"Açık kalem açılış dosyası {row.FileName} ({TemplateName(template)}, {row.LineCount} kalem)");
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
            throw new FinanceOpenItemOpeningBatchException(409, FinanceOpenItemOpeningBatchCodesV1.SourceAlreadyLoaded,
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
        string keyHash, string payloadHash, Guid batchId, DecideFinanceOpenItemOpeningBatchV1 request, string? reason,
        bool awaitingPeriod, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var row = await dbContext.OpenItemOpeningBatches.SingleOrDefaultAsync(batch => batch.Id == batchId, cancellationToken)
                ?? throw new FinanceOpenItemOpeningBatchException(404, FinanceOpenItemOpeningBatchCodesV1.NotFound);
            // An approved batch whose application stopped is continued by an approve decision at its approved version.
            var continues = row.Status == BatchApproved && request.Approve;
            // kural, YOL-D264 item 4: a batch waiting for a period decision is approved again (the period open) or rejected.
            if (row.Status != BatchSubmitted && row.Status != BatchAwaitingPeriod && !continues)
                throw new FinanceOpenItemOpeningBatchException(409, FinanceOpenItemOpeningBatchCodesV1.AlreadyDecided);
            if (row.Version != request.ExpectedVersion)
                throw new FinanceOpenItemOpeningBatchException(409, FinanceOpenItemOpeningBatchCodesV1.VersionConflict);
            if (!string.Equals(row.ContentSha256, request.ContentSha256, StringComparison.Ordinal))
                throw new FinanceOpenItemOpeningBatchException(409, FinanceOpenItemOpeningBatchCodesV1.HashMismatch);
            // YOL-D51: the preparer never decides their own file (the schema enforces it too).
            if (string.Equals(row.SubmittedBy, scope.ActorId, StringComparison.Ordinal))
                throw new FinanceOpenItemOpeningBatchException(409, FinanceOpenItemOpeningBatchCodesV1.SelfDecision);
            if (request.Approve && awaitingPeriod && row.Status == BatchAwaitingPeriod)
                throw new FinanceOpenItemOpeningBatchException(409, FinanceOpenItemOpeningBatchCodesV1.PeriodDecisionPending);
            var lines = await LinesAsync(batchId, cancellationToken);
            var (applied, excluded) = await ProgressAsync(row, cancellationToken);
            var before = View(row, lines, applied, excluded);
            if (request.Approve && awaitingPeriod)
            {
                // YOL-D264 item 4: the closed month and the approved opening stay as they are: no receipt, no open item, no
                // journal; the lines keep their documents and the batch waits with its reason.
                var waitingVersion = row.Version;
                row.Status = BatchAwaitingPeriod;
                row.DecidedBy = scope.ActorId;
                row.DecidedAtUtc = timeProvider.GetUtcNow();
                row.DecisionReason = reason;
                row.Version = checked(row.Version + 1);
                var waiting = View(row, lines, 0, 0);
                AddCommand(scope, context, DecideCommand, keyHash, payloadHash, row.Id, waiting);
                AuditBatch(scope, context, metadata, row.Id, "finance.open-item-opening-batch.awaiting-period-decision.v1", "Approve",
                    waitingVersion, row.Version, Serialize(before), waiting,
                    reason ?? throw new FinanceOpenItemOpeningBatchException(400, FinanceOpenItemOpeningBatchCodesV1.LateReasonRequired));
                before = waiting;
            }
            else if (continues)
            {
                // ASSUMPTION-GECDEVIR-6: a batch that counts as late at apply time without a reason gets it here, once (the
                // continuation by an approver other than the preparer); its lines are then recorded.
                if (row.DecisionReason is null && reason is not null)
                {
                    row.DecisionReason = reason;
                    row.Version = checked(row.Version + 1);
                    before = View(row, lines, applied, excluded);
                }

                AddCommand(scope, context, DecideCommand, keyHash, payloadHash, row.Id, before);
                AuditBatch(scope, context, metadata, row.Id, "finance.open-item-opening-batch.apply-continued.v1", "Approve",
                    request.ExpectedVersion, row.Version, Serialize(before), before,
                    $"Açık kalem açılış dosyasının uygulaması sürdürüldü ({applied}/{row.LineCount - excluded} kayıtlı)");
            }
            else
            {
                var now = timeProvider.GetUtcNow();
                row.Status = request.Approve ? BatchApproved : BatchRejected;
                row.DecidedBy = scope.ActorId;
                row.DecidedAtUtc = now;
                row.DecisionReason = reason;
                row.Version = checked(row.Version + 1);
                if (request.Approve)
                {
                    // One admission receipt per approved batch: every open item of the batch names it (FK).
                    var receipt = new FinanceOpenItemSourceBatchRow
                    {
                        Id = Derive(batchId, "receipt", row.ContentSha256), CompanyId = scope.CompanyId, SourceKind = ReceiptSourceKind,
                        SourceVersion = SourceVersion, SourceChecksum = row.ContentSha256,
                        IdempotencyKeyHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
                            $"goymenerp.open-item-opening-batch.v1|receipt|{batchId:N}"))),
                        PayloadHash = row.ContentSha256, ActorId = scope.ActorId,
                        ResultJson = JsonSerializer.Serialize(new
                        {
                            batchId, templateKind = TemplateName(row.TemplateKind), lineCount = row.LineCount,
                            preparedBy = row.SubmittedBy, approvedBy = scope.ActorId,
                        }, Json),
                        CorrelationId = context.CorrelationId.Trim(), CausationId = context.CausationId, AdmittedAtUtc = now,
                    };
                    dbContext.OpenItemSourceBatches.Add(receipt);
                    row.ReceiptId = receipt.Id;
                }
                else
                {
                    foreach (var line in await dbContext.OpenItemOpeningBatchLines.Where(line => line.BatchId == batchId)
                                 .ToListAsync(cancellationToken))
                        line.Released = true;
                }

                var after = View(row, lines, 0, 0);
                AddCommand(scope, context, DecideCommand, keyHash, payloadHash, row.Id, after);
                AuditBatch(scope, context, metadata, row.Id,
                    request.Approve ? "finance.open-item-opening-batch.approved.v1" : "finance.open-item-opening-batch.rejected.v1",
                    request.Approve ? "Approve" : "Reject", request.ExpectedVersion, row.Version, Serialize(before), after,
                    reason ?? $"Açık kalem açılış dosyası onaylandı ({row.LineCount} kalem)");
                if (request.Approve && lines.Any(line => line.CompletesBatchId is not null))
                {
                    // kural (rule B): who acknowledged which completion lines, when, with the five numbers — in this transaction.
                    var completionFacts = await CompletionsOfAsync(lines, cancellationToken);
                    var acknowledged = (request.AcknowledgedCompletionLines ?? []).Order().ToArray();
                    Audit(scope, context, metadata, BatchEntityType, row.Id, "finance.open-item-opening-batch.completions-acknowledged.v1",
                        "AcknowledgeCompletions", request.ExpectedVersion, row.Version, "{}", Serialize(after),
                        JsonSerializer.Serialize(new
                        {
                            rule = "kural", acknowledgedBy = scope.ActorId, acknowledgedAtUtc = now, lines = acknowledged,
                            completions = acknowledged.Select(number => completionFacts.GetValueOrDefault(number)).ToArray(),
                        }, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
                        $"Geç devir tamamlama satırlarındaki beyan çelişkisi onaylayan tarafından ayrıca kabul edildi ({string.Join(", ", acknowledged)})");
                }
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
            throw new FinanceOpenItemOpeningBatchException(409, FinanceOpenItemOpeningBatchCodesV1.VersionConflict,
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
        string keyHash, string payloadHash, Guid batchId, ExcludeFinanceOpenItemOpeningLinesV1 request, int[] ordered,
        string reason, IReadOnlySet<int> blocked, IReadOnlySet<Guid> approvedDays, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var row = await dbContext.OpenItemOpeningBatches.SingleOrDefaultAsync(batch => batch.Id == batchId, cancellationToken)
                ?? throw new FinanceOpenItemOpeningBatchException(404, FinanceOpenItemOpeningBatchCodesV1.NotFound);
            if (row.Status != BatchApproved)
                throw new FinanceOpenItemOpeningBatchException(409, FinanceOpenItemOpeningBatchCodesV1.NotIncomplete);
            if (row.Version != request.ExpectedVersion)
                throw new FinanceOpenItemOpeningBatchException(409, FinanceOpenItemOpeningBatchCodesV1.VersionConflict);
            if (!string.Equals(row.ContentSha256, request.ContentSha256, StringComparison.Ordinal))
                throw new FinanceOpenItemOpeningBatchException(409, FinanceOpenItemOpeningBatchCodesV1.HashMismatch);
            if (string.Equals(row.SubmittedBy, scope.ActorId, StringComparison.Ordinal))
                throw new FinanceOpenItemOpeningBatchException(409, FinanceOpenItemOpeningBatchCodesV1.SelfDecision);
            // The batch's lock first: a line application of this batch commits before (and reads as applied) or fails on the
            // moved version and records nothing.
            row.Version = checked(row.Version + 1);
            await dbContext.SaveChangesAsync(cancellationToken);
            // A late day approved since the lines were judged: they are read again, not taken out.
            if (!(await FinanceOpeningLedgerDay.ApprovedDecisionsAsync(dbContext, FinanceOpeningLateLedgerDecisionRow.OpenItemBatch, batchId,
                    ordered, cancellationToken)).IsSubsetOf(approvedDays))
                throw new FinanceOpenItemOpeningBatchException(409, FinanceOpenItemOpeningBatchCodesV1.VersionConflict);
            var (applied, excluded) = await ProgressAsync(row, cancellationToken);
            var lines = await LinesAsync(batchId, cancellationToken);
            if (applied + excluded >= row.LineCount)
                throw new FinanceOpenItemOpeningBatchException(409, FinanceOpenItemOpeningBatchCodesV1.NotIncomplete);
            var pending = await dbContext.OpenItemOpeningBatchLines
                .Where(line => line.BatchId == batchId && !line.Released && !dbContext.OpenItems.Any(item => item.Id == line.OpenItemId))
                .ToDictionaryAsync(line => line.LineNumber, cancellationToken);
            var invalid = ordered.Select(number => (number, code: !pending.ContainsKey(number)
                    ? FinanceOpenItemOpeningBatchCodesV1.LineNotPending
                    : !blocked.Contains(number) ? FinanceOpenItemOpeningBatchCodesV1.LineNotBlocked : null))
                .Where(item => item.code is not null).ToArray();
            if (invalid.Length > 0)
                throw new FinanceOpenItemOpeningBatchException(422, FinanceOpenItemOpeningBatchCodesV1.LinesInvalid,
                    [.. invalid.Select(item => new FinanceOpenItemOpeningIssueV1(item.number, "lineNumbers", item.code!))]);
            var before = Serialize(View(row, lines, applied, excluded) with { Version = request.ExpectedVersion });
            var excludedAt = timeProvider.GetUtcNow();
            foreach (var line in ordered.Select(number => pending[number]))
            {
                line.Released = true;
                line.ExcludedReason = reason;
                line.ExcludedBy = scope.ActorId;
                line.ExcludedAtUtc = excludedAt;
            }

            var view = View(row, lines, applied, excluded + ordered.Length);
            AddCommand(scope, context, ExcludeCommand, keyHash, payloadHash, row.Id, view);
            var text = $"Açık kalem açılış dosyasından {ordered.Length} satır çıkarıldı ({string.Join(", ", ordered)}): {reason}";
            AuditBatch(scope, context, metadata, row.Id, "finance.open-item-opening-batch.lines-excluded.v1", "Exclude",
                request.ExpectedVersion, row.Version, before, view, Truncate(text, ReasonMaximumLength));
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
            throw new FinanceOpenItemOpeningBatchException(409, FinanceOpenItemOpeningBatchCodesV1.VersionConflict,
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
    /// Records one line's open item: in one transaction the batch row joins the save unchanged under its version (an
    /// exclusion that moved it makes the save fail and the line is read again), the line must still be pending, no live
    /// party opening balance may have appeared for its account and currency, and then one open item with the line's derived
    /// id is inserted under the batch's receipt (direction fixed by its source kind, the document date as its economic date)
    /// with its audit event; the item's initial amount is the line's open amount (the document's amount stays on the line). A
    /// line already recorded is done. Answers null when recorded, or the block code.
    /// </summary>
    private async Task<string?> RecordLineAsync(Scope scope, FinanceContext context, CommandMetadata metadata, Guid batchId,
        int lineNumber, CancellationToken cancellationToken)
    {
        for (var round = 1; ; round++)
        {
            dbContext.ChangeTracker.Clear();
            // A submitted line's document never changes, so its lock's name is known before the transaction.
            var identity = await dbContext.OpenItemOpeningBatchLines.AsNoTracking()
                .Where(row => row.BatchId == batchId && row.LineNumber == lineNumber)
                .Select(row => new { row.CompanyId, row.OpenItemSourceKind, row.PartyId, row.DocumentNumber })
                .SingleOrDefaultAsync(cancellationToken);
            // SERIALIZABLE: Accounting's period answer is held until this line commits (FNS-D310).
            await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            try
            {
                // FNS-D293: an invoice with this number may be on its way in: it read the lines before this one was submitted. The
                // document's lock comes before every read of this transaction (their ranges would stop that invoice's own save,
                // which holds the lock); whoever commits first is seen below.
                if (identity is not null && IsInvoiceKind(identity.OpenItemSourceKind)
                    && FinanceInvoiceDocumentIdentity.Of(identity.CompanyId,
                        identity.OpenItemSourceKind == FinanceOpenItemSourceKinds.OpeningReceivableInvoice,
                        identity.PartyId, identity.DocumentNumber) is { } document
                    && !await FinanceInvoiceDocumentLock.AcquireAsync(dbContext, [document], cancellationToken))
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    return FinanceOpenItemOpeningBatchCodesV1.DocumentLockUnavailable;
                }

                var batch = await dbContext.OpenItemOpeningBatches.SingleOrDefaultAsync(row => row.Id == batchId, cancellationToken);
                var line = await dbContext.OpenItemOpeningBatchLines.AsNoTracking()
                    .SingleOrDefaultAsync(row => row.BatchId == batchId && row.LineNumber == lineNumber, cancellationToken);
                if (batch is not { Status: BatchApproved, ReceiptId: { } receiptId } || line is null || line.Released
                    || await dbContext.OpenItems.AsNoTracking().AnyAsync(item => item.Id == line.OpenItemId, cancellationToken))
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    return null;
                }

                if (await dbContext.OpeningBalances.AsNoTracking().AnyAsync(balance => balance.TargetKind == PartyOpeningTarget
                        && balance.TargetId == line.CompanyAccountId && balance.CurrencyId == line.CurrencyId
                        && (balance.Status == OpeningProposed || balance.Status == OpeningApproved), cancellationToken))
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    return FinanceOpenItemOpeningBatchCodesV1.PartyOpeningBalanceExists;
                }

                // YOL-D259: an invoice admitted, or a cut-off moved, since the approval's checks still stops this line.
                if (IsInvoiceKind(line.OpenItemSourceKind)
                    && (await InvoiceLineBlocksAsync([Probe(line)], await RequireOpeningCutoffAsync(scope, cancellationToken),
                        cancellationToken)).FirstOrDefault() is { } invoiceBlock)
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    return invoiceBlock.Code;
                }

                // FNS-D310: the ledger day, read last (every opening kind needs the cut-off, not only the invoices).
                var day = await FinanceOpeningLedgerDay.ForLineAsync(dbContext, context, FinanceOpeningLateLedgerDecisionRow.OpenItemBatch,
                    batchId, batch.ContentSha256, lineNumber, line.CurrencyId, openingCutoff, openingRelease, recordPeriods, timeProvider, cancellationToken);
                if (day.Waiting is { } waiting)
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    return waiting;
                }

                if (day is not { LedgerOn: { } ledgerOn, CutoffOn: { } cutoffOn })
                    throw new FinanceOpenItemOpeningBatchException(503, FinanceOpenItemOpeningBatchCodesV1.OwnerUnavailable);
                var direction = FinanceOpenItemDirectionCodes.ForSourceKind(line.OpenItemSourceKind)
                    ?? throw new FinanceOpenItemOpeningBatchException(503, FinanceOpenItemOpeningBatchCodesV1.OwnerUnavailable);
                if (day.Decision is { } late)
                {
                    // kural: the line keeps who let it in, when and why; written once, with the record itself.
                    dbContext.Attach(line);
                    line.LateAcceptedBy = late.DecidedBy;
                    line.LateAcceptedAtUtc = late.DecidedAtUtc;
                    line.LateAcceptanceReason = late.DecisionReason ?? late.Reason;
                }

                // kural: a completion line's audit names the completed document and the server's five numbers.
                var completion = line.CompletesBatchId is null ? null
                    : (await CompletionsOfAsync([line], cancellationToken)).GetValueOrDefault(line.LineNumber);
                if (line.CompletesBatchId is not null && completion is null)
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    return FinanceOpeningLateTransferCodesV1.CompletionMismatch;
                }

                var now = timeProvider.GetUtcNow();
                var item = new FinanceOpenItemRow
                {
                    Id = line.OpenItemId, CompanyId = scope.CompanyId, SourceKind = line.OpenItemSourceKind, Direction = direction,
                    SourceId = batchId, SourceLineId = Derive(batchId, "source-line", lineNumber), SourceVersion = SourceVersion,
                    SourceBatchId = receiptId, SourceBatchVersion = SourceVersion, SourceBatchChecksum = batch.ContentSha256,
                    PartyId = line.PartyId, CompanyAccountId = line.CompanyAccountId, CurrencyId = line.CurrencyId,
                    // The ERP open item starts at the amount open on the opening date: what was paid before it stays in
                    // Mikro, and the item's own history (outstanding = initial - allocations) holds from here. The document's
                    // amount is kept on the batch line and in the audit event.
                    OriginalAmountText = line.OutstandingAmountText, OutstandingAmountText = line.OutstandingAmountText,
                    // YOL-D103/YOL-D105: a foreign-currency item keeps its own invoice rate and the TL value the ERP computed
                    // from it at submission; a TL item carries neither (CK_OpenItems_Exchange).
                    ExchangeRateText = line.ExchangeRateText, FunctionalAmountText = line.FunctionalAmountText,
                    EconomicDate = line.DocumentDate, LedgerOn = ledgerOn, OpeningCutoffOn = cutoffOn, DueOn = line.DueOn, Status = FinanceOpenItemStatuses.Open, Version = 1,
                    CreatedBy = scope.ActorId, CreatedAtUtc = now, UpdatedBy = scope.ActorId, UpdatedAtUtc = now,
                };
                dbContext.OpenItems.Add(item);
                dbContext.Entry(batch).Property(row => row.Version).IsModified = true;
                var approval = JsonSerializer.Serialize(new
                {
                    rule = "YOL-D52", approvedBy = batch.DecidedBy, appliedBy = scope.ActorId, preparedBy = batch.SubmittedBy, batchId,
                    lineNumber, sourceSystem = line.SourceSystem, sourceId = line.SourceId, partyCodeAsWritten = line.PartyCodeAsWritten,
                    itemKind = line.ItemKind, documentNumber = line.DocumentNumber, documentAmount = line.OriginalAmountText,
                    mikroFunctionalAmount = line.MikroFunctionalAmountText, contentSha256 = batch.ContentSha256, completion,
                }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                var after = JsonSerializer.Serialize(new
                {
                    id = item.Id, sourceKind = item.SourceKind, direction = item.Direction, partyId = item.PartyId,
                    companyAccountId = item.CompanyAccountId, currencyId = item.CurrencyId, original = item.OriginalAmountText,
                    outstanding = item.OutstandingAmountText, exchangeRate = item.ExchangeRateText,
                    functionalAmount = item.FunctionalAmountText, economicDate = item.EconomicDate, ledgerOn = item.LedgerOn,
                    openingCutoffOn = item.OpeningCutoffOn, dueOn = item.DueOn, receiptId, version = item.Version,
                }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                Audit(scope, context, metadata, OpenItemEntityType, item.Id, "finance.open-item.opening-batch-applied.v1", "Create",
                    null, item.Version, "{}", after, approval,
                    $"Açılış açık kalemi ({batch.FileName}, satır {lineNumber}): {line.ItemKind} {line.DocumentNumber} "
                    + $"{line.OutstandingAmountText} {line.CurrencyCode}");
                await dbContext.SaveChangesAsync(cancellationToken);
                await RequireStillAsync(scope, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                dbContext.ChangeTracker.Clear();
                return null;
            }
            catch (DbUpdateException exception) when (IsConflict(exception))
            {
                await transaction.RollbackAsync(CancellationToken.None);
                dbContext.ChangeTracker.Clear();
                if (round < LineAttempts) continue;
                return FinanceOpenItemOpeningBatchCodesV1.VersionConflict;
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
    /// Records how applying an approved batch ended: the first block's code, or none when nothing is blocked. An unchanged
    /// outcome writes nothing; a change writes one audit event. Advisory: an exclusion that moved the batch meanwhile leaves
    /// it to that exclusion's own run.
    /// </summary>
    private async Task RecordApplyOutcomeAsync(Scope scope, FinanceContext context, CommandMetadata metadata, Guid batchId,
        string? failureCode, CancellationToken cancellationToken)
    {
        dbContext.ChangeTracker.Clear();
        var row = await dbContext.OpenItemOpeningBatches.SingleOrDefaultAsync(batch => batch.Id == batchId, cancellationToken);
        if (row is not { Status: BatchApproved } || string.Equals(row.ApplyFailureCode, failureCode, StringComparison.Ordinal))
        {
            dbContext.ChangeTracker.Clear();
            return;
        }

        var lines = await LinesAsync(batchId, cancellationToken);
        var (applied, excluded) = await ProgressAsync(row, cancellationToken);
        var before = Serialize(View(row, lines, applied, excluded));
        row.ApplyFailureCode = failureCode;
        AuditBatch(scope, context, metadata, row.Id,
            failureCode is null ? "finance.open-item-opening-batch.apply-completed.v1" : "finance.open-item-opening-batch.apply-stopped.v1",
            "Apply", row.Version, row.Version, before, View(row, lines, applied, excluded),
            failureCode is null
                ? $"Açık kalem açılış dosyasının uygulaması ilerledi ({applied}/{row.LineCount - excluded} kayıtlı)"
                : $"Açık kalem açılış dosyasının uygulaması durdu: {failureCode} ({applied}/{row.LineCount - excluded} kayıtlı)");
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // An exclusion moved the batch after this read; its own run records the outcome.
        }
        finally
        {
            dbContext.ChangeTracker.Clear();
        }
    }

    private async Task<StoredAnswer?> FindReplayAsync(string command, string keyHash, string payloadHash, Scope scope,
        CancellationToken cancellationToken)
    {
        var stored = await dbContext.OpenItemOpeningBatchCommands.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == command && row.IdempotencyKeyHash == keyHash, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        if (stored is null) return null;
        if (!string.Equals(stored.PayloadHash, payloadHash, StringComparison.Ordinal)
            || !string.Equals(stored.ActorId, scope.ActorId, StringComparison.Ordinal))
            throw new FinanceOpenItemOpeningBatchException(409, FinanceOpenItemOpeningBatchCodesV1.IdempotencyConflict);
        var view = JsonSerializer.Deserialize<FinanceOpenItemOpeningBatchViewV1>(stored.ResultJson, Json)
            ?? throw new FinanceOpenItemOpeningBatchException(503, FinanceOpenItemOpeningBatchCodesV1.OwnerUnavailable);
        return new StoredAnswer(view, true, stored.CorrelationId);
    }

    private Task<FinanceOpenItemOpeningBatchRow?> ReadBatchAsync(Guid batchId, CancellationToken cancellationToken) =>
        dbContext.OpenItemOpeningBatches.AsNoTracking().SingleOrDefaultAsync(batch => batch.Id == batchId, cancellationToken);

    private async Task<IReadOnlyList<FinanceOpenItemOpeningBatchLineRow>> LinesAsync(Guid batchId, CancellationToken cancellationToken) =>
        await dbContext.OpenItemOpeningBatchLines.AsNoTracking().Where(line => line.BatchId == batchId)
            .OrderBy(line => line.LineNumber).ToListAsync(cancellationToken);

    /// <summary>The pending lines of a batch (not released, their open item not recorded), in line order, at most <paramref name="take"/>.</summary>
    private async Task<IReadOnlyList<FinanceOpenItemOpeningBatchLineRow>> PendingLinesAsync(Guid batchId, int take,
        CancellationToken cancellationToken) =>
        await dbContext.OpenItemOpeningBatchLines.AsNoTracking()
            .Where(line => line.BatchId == batchId && !line.Released && !dbContext.OpenItems.Any(item => item.Id == line.OpenItemId))
            .OrderBy(line => line.LineNumber).Take(take).ToListAsync(cancellationToken);

    private async Task<FinanceOpenItemOpeningBatchViewV1> ViewAsync(Guid batchId, CancellationToken cancellationToken)
    {
        var row = await ReadBatchAsync(batchId, cancellationToken)
            ?? throw new FinanceOpenItemOpeningBatchException(404, FinanceOpenItemOpeningBatchCodesV1.NotFound);
        var (applied, excluded) = await ProgressAsync(row, cancellationToken);
        return View(row, await LinesAsync(batchId, cancellationToken), applied, excluded);
    }

    private async Task<FinanceOpenItemOpeningLinesV1> LinePageAsync(Guid batchId, int offset, int limit,
        CancellationToken cancellationToken)
    {
        var row = await ReadBatchAsync(batchId, cancellationToken)
            ?? throw new FinanceOpenItemOpeningBatchException(404, FinanceOpenItemOpeningBatchCodesV1.NotFound);
        var query = dbContext.OpenItemOpeningBatchLines.AsNoTracking().Where(line => line.BatchId == batchId);
        var total = await query.CountAsync(cancellationToken);
        var page = await query.OrderBy(line => line.LineNumber).Skip(offset).Take(limit)
            .Select(line => new { Line = line, Applied = dbContext.OpenItems.Any(item => item.Id == line.OpenItemId) })
            .ToListAsync(cancellationToken);
        var completionsOfPage = await CompletionsOfAsync([.. page.Select(entry => entry.Line)], cancellationToken);
        return new FinanceOpenItemOpeningLinesV1(batchId, row.Version, total, offset, [.. page.Select(entry => new FinanceOpenItemOpeningLineV1(
            entry.Line.LineNumber, entry.Line.SourceSystem, entry.Line.SourceId, entry.Line.PartyCodeAsWritten, entry.Line.PartyCode,
            entry.Line.LegalName, entry.Line.PartyId, entry.Line.CompanyAccountId, entry.Line.ItemKind, entry.Line.DocumentNumber,
            entry.Line.DocumentDate, entry.Line.DueOn, entry.Line.CurrencyCode, entry.Line.OriginalAmountText,
            entry.Line.OutstandingAmountText, entry.Line.ExchangeRateText, entry.Line.FunctionalAmountText,
            entry.Line.MikroFunctionalAmountText, entry.Line.OpenItemId,
            entry.Applied ? FinanceOpenItemOpeningLineStatesV1.Applied
                : entry.Line.Released && row.Status == BatchApproved ? FinanceOpenItemOpeningLineStatesV1.Excluded
                : entry.Line.Released ? FinanceOpenItemOpeningLineStatesV1.Released
                : row.Status == BatchAwaitingPeriod ? FinanceOpenItemOpeningLineStatesV1.AwaitingPeriodDecision
                : FinanceOpenItemOpeningLineStatesV1.Pending,
            entry.Line.Warnings.Length == 0 ? [] : entry.Line.Warnings.Split(','),
            FinanceOpeningLedgerDay.Exclusion(entry.Line.ExcludedReason, entry.Line.ExcludedBy, entry.Line.ExcludedAtUtc),
            completionsOfPage.GetValueOrDefault(entry.Line.LineNumber)))]);
    }

    private async Task<IReadOnlyList<FinanceOpenItemOpeningBatchViewV1>> ListOpenAsync(int take, CancellationToken cancellationToken)
    {
        var rows = await dbContext.OpenItemOpeningBatches.AsNoTracking()
            .Where(batch => batch.Status == BatchSubmitted || batch.Status == BatchApproved || batch.Status == BatchAwaitingPeriod)
            .OrderByDescending(batch => batch.SubmittedAtUtc).ThenBy(batch => batch.Id).ToListAsync(cancellationToken);
        var open = new List<FinanceOpenItemOpeningBatchViewV1>();
        foreach (var row in rows)
        {
            var (applied, excluded) = await ProgressAsync(row, cancellationToken);
            if (row.Status == BatchApproved && applied + excluded >= row.LineCount) continue;
            open.Add(View(row, await LinesAsync(row.Id, cancellationToken), applied, excluded));
            if (open.Count == take) break;
        }

        return open;
    }

    /// <summary>The source records a live line of any batch already holds (DEC-MIG-001).</summary>
    private async Task<IReadOnlySet<(string SourceSystem, string SourceId)>> LoadedSourcesAsync(IReadOnlyCollection<string> sourceIds,
        CancellationToken cancellationToken)
    {
        var loaded = new HashSet<(string, string)>();
        foreach (var chunk in sourceIds.Chunk(1000))
            foreach (var row in await dbContext.OpenItemOpeningBatchLines.AsNoTracking()
                         .Where(line => !line.Released && chunk.Contains(line.SourceId))
                         .Select(line => new { line.SourceSystem, line.SourceId }).ToListAsync(cancellationToken))
                loaded.Add((row.SourceSystem, row.SourceId));
        return loaded;
    }

    /// <summary>
    /// kural: the server's completion facts of stored completion lines — the completed opening line (its document amount and
    /// open amount at the opening), the declared paid amount and evidence, the amount to add, the resulting total and what the
    /// completed opening item still has open today. Keyed by line number; lines without a completion are absent.
    /// </summary>
    private async Task<IReadOnlyDictionary<int, FinanceOpenItemOpeningCompletionV1>> CompletionsOfAsync(
        IReadOnlyList<FinanceOpenItemOpeningBatchLineRow> lines, CancellationToken cancellationToken)
    {
        var completing = lines.Where(line => line.CompletesBatchId is not null && line.CompletesLineNumber is not null).ToArray();
        if (completing.Length == 0) return new Dictionary<int, FinanceOpenItemOpeningCompletionV1>();
        var batchIds = completing.Select(line => line.CompletesBatchId!.Value).Distinct().ToArray();
        var originals = await dbContext.OpenItemOpeningBatchLines.AsNoTracking().Where(line => batchIds.Contains(line.BatchId))
            .Select(line => new
            {
                line.BatchId, line.LineNumber, line.OriginalAmountText, line.OutstandingAmountText,
                Today = dbContext.OpenItems.Where(item => item.Id == line.OpenItemId).Select(item => item.OutstandingAmountText).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
        var answer = new Dictionary<int, FinanceOpenItemOpeningCompletionV1>();
        foreach (var line in completing)
        {
            var original = originals.SingleOrDefault(row => row.BatchId == line.CompletesBatchId && row.LineNumber == line.CompletesLineNumber);
            if (original is null || line.PaidBeforeCutoffText is null || line.PaidEvidence is null
                || StoredFigures(original.OriginalAmountText, line.PaidBeforeCutoffText, original.OutstandingAmountText,
                    line.OutstandingAmountText) is not { } figures) continue;
            answer[line.LineNumber] = CompletionView(line.LineNumber, line.DocumentNumber, line.CurrencyCode, line.CompletesBatchId!.Value,
                line.CompletesLineNumber!.Value, figures, original.Today, line.PaidEvidence);
        }

        return answer;
    }

    /// <summary>
    /// A live line holding a document: the line itself and its Cari, whether it is a completion (YOL-D264 item 2) and whether
    /// its open item is recorded under an approved batch.
    /// </summary>
    private sealed record HeldDocumentLine(Guid BatchId, int LineNumber, Guid CompanyAccountId, string SourceKind,
        string DocumentNumber, string SourceSystem, string SourceId, Guid CurrencyId, string OriginalAmountText,
        string OutstandingAmountText, bool IsCompletion, bool Applied, string PartyCode, string LegalName,
        string? OpeningOpenToday);

    /// <summary>The opening line a file line completes, with the server's figures of the completion.</summary>
    private sealed record CompletedLine(HeldDocumentLine Held, CompletionFigures Figures);

    /// <summary>A line of the file as the document check reads it; only a line of a late batch may complete an opening line.</summary>
    private sealed record DocumentProbe(int LineNumber, Guid CompanyAccountId, string Party,
        (string SourceKind, Guid Issuer, string Number) Key, Guid CurrencyId, string OriginalAmount, string OutstandingAmount, bool MayComplete,
        string PaidBeforeCutoff, string PaidEvidence);

    /// <summary>
    /// The documents a live line of any batch, waiting or recorded, already holds: on the same Cari it is
    /// <see cref="FinanceOpenItemOpeningBatchCodesV1.DocumentInOpenBatch"/>; our own sales number on another customer is
    /// <see cref="FinanceOpenItemOpeningBatchCodesV1.DocumentOnOtherPartyInOpenBatch"/>, naming that line (FNS-D293). The one
    /// exception (YOL-D264 item 2): a late line of the same Cari brings the part the opening is missing, once; it is answered
    /// with the opening line it completes.
    /// </summary>
    private async Task<(IReadOnlyList<FinanceOpenItemOpeningIssueV1> Issues, IReadOnlyDictionary<int, CompletedLine> Completions,
            IReadOnlySet<int> Candidates)>
        HeldDocumentsAsync(IReadOnlyCollection<DocumentProbe> documents, CancellationToken cancellationToken)
    {
        if (documents.Count == 0) return ([], new Dictionary<int, CompletedLine>(), new HashSet<int>());
        var live = dbContext.OpenItemOpeningBatchLines.AsNoTracking().Where(line => !line.Released);
        var held = new Dictionary<(string, Guid, string), List<HeldDocumentLine>>();
        async Task HoldAsync(IQueryable<FinanceOpenItemOpeningBatchLineRow> query)
        {
            foreach (var row in await query.Select(line => new HeldDocumentLine(line.BatchId, line.LineNumber, line.CompanyAccountId,
                         line.OpenItemSourceKind, line.DocumentNumber, line.SourceSystem, line.SourceId, line.CurrencyId,
                         line.OriginalAmountText, line.OutstandingAmountText, line.CompletesBatchId != null,
                         dbContext.OpenItemOpeningBatches.Any(batch => batch.Id == line.BatchId && batch.Status == BatchApproved)
                         && dbContext.OpenItems.Any(item => item.Id == line.OpenItemId), line.PartyCode, line.LegalName,
                         dbContext.OpenItems.Where(item => item.Id == line.OpenItemId).Select(item => item.OutstandingAmountText).FirstOrDefault()))
                         .ToListAsync(cancellationToken))
            {
                var key = DocumentKey(row.SourceKind, row.CompanyAccountId, row.DocumentNumber);
                if (held.TryGetValue(key, out var lines)) lines.Add(row);
                else held.Add(key, [row]);
            }
        }

        const string sale = FinanceOpenItemSourceKinds.OpeningReceivableInvoice;
        // Our own numbers company-wide: compared in memory, because a line keeps its number as the file wrote it.
        if (documents.Any(document => document.Key.SourceKind == sale))
            await HoldAsync(live.Where(line => line.OpenItemSourceKind == sale));
        foreach (var chunk in documents.Where(document => document.Key.SourceKind != sale).Select(document => document.CompanyAccountId)
                     .Distinct().Chunk(1000))
            await HoldAsync(live.Where(line => line.OpenItemSourceKind != sale && chunk.Contains(line.CompanyAccountId)));

        var issues = new List<FinanceOpenItemOpeningIssueV1>();
        var completions = new Dictionary<int, CompletedLine>();
        var candidates = new HashSet<int>();
        foreach (var document in documents)
        {
            if (!held.TryGetValue(document.Key, out var lines)) continue;
            var same = lines.Where(line => line.CompanyAccountId == document.CompanyAccountId).ToArray();
            if (same.Length > 0)
            {
                var original = same.Where(line => !line.IsCompletion).ToArray();
                if (!document.MayComplete || original.Length != 1 || !original[0].Applied)
                {
                    Add(issues, document.LineNumber, "documentNumber", FinanceOpenItemOpeningBatchCodesV1.DocumentInOpenBatch);
                    continue;
                }

                candidates.Add(document.LineNumber);
                var check = CheckCompletion(original[0].CurrencyId, original[0].OriginalAmountText, original[0].OutstandingAmountText,
                    same.Any(line => line.IsCompletion), document.CurrencyId, document.OriginalAmount, document.OutstandingAmount,
                    document.PaidBeforeCutoff, document.PaidEvidence);
                if (check.Figures is not { } figures)
                {
                    Add(issues, document.LineNumber, check.Field!, check.Refusal!);
                    continue;
                }

                if (same.Length == lines.Count)
                {
                    completions[document.LineNumber] = new CompletedLine(original[0], figures);
                    continue;
                }
            }

            var other = lines.First(line => line.CompanyAccountId != document.CompanyAccountId);
            issues.Add(new FinanceOpenItemOpeningIssueV1(document.LineNumber, "documentNumber",
                FinanceOpenItemOpeningBatchCodesV1.DocumentOnOtherPartyInOpenBatch, other.LineNumber,
                PartyText(other.PartyCode, other.LegalName)));
        }

        return (issues, completions, candidates);
    }

    /// <summary>
    /// Two files submitted at the same moment cannot both hold one document: a submission waits here for the other one of the
    /// company and then looks again. The unique index only sees the same Cari and the same spelling.
    /// </summary>
    private async Task LockOpeningDocumentsAsync(Scope scope, CancellationToken cancellationToken)
    {
        var resource = $"finance.opening-documents:{scope.CompanyId:D}";
        var answer = new SqlParameter("@answer", SqlDbType.Int) { Direction = ParameterDirection.Output };
        await dbContext.Database.ExecuteSqlRawAsync(
            "EXEC @answer = sp_getapplock @Resource = @resource, @LockMode = N'Exclusive', @LockOwner = N'Transaction', @LockTimeout = 15000;",
            [answer, new SqlParameter("@resource", SqlDbType.NVarChar, 255) { Value = resource }], cancellationToken);
        if (answer.Value is not int granted || granted < 0)
            throw new FinanceOpenItemOpeningBatchException(503, FinanceOpenItemOpeningBatchCodesV1.OwnerUnavailable);
    }

    private static bool IsInvoiceKind(string sourceKind) =>
        sourceKind is FinanceOpenItemSourceKinds.OpeningReceivableInvoice or FinanceOpenItemSourceKinds.OpeningPayableInvoice;

    private static InvoiceLineProbe Probe(FinanceOpenItemOpeningBatchLineRow line) => new(line.LineNumber, line.CompanyAccountId,
        line.OpenItemSourceKind, line.DocumentNumber, line.DocumentDate, line.OriginalAmountText, line.CurrencyId, line.OpenItemId,
        line is { CompletesBatchId: { } batch, CompletesLineNumber: { } number } ? (batch, number) : null);

    /// <summary>
    /// YOL-D259: the company's opening cut-off date from <see cref="IFinanceOpeningCutoffDateReadPortV1"/>. Anything but Found
    /// (not configured, unavailable, a failing port) refuses the batch as unavailable: an invoice line is never loaded
    /// without a cut-off to judge it by.
    /// </summary>
    private async Task<DateOnly> RequireOpeningCutoffAsync(Scope scope, CancellationToken cancellationToken)
    {
        FinanceOpeningCutoffDateAnswerV1? answer;
        try
        {
            answer = openingCutoff is null ? UnavailableFinanceOpeningCutoffDateReadPort.Unavailable
                : await openingCutoff.ReadAsync(scope.CompanyId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new FinanceOpenItemOpeningBatchException(503, FinanceOpenItemOpeningBatchCodesV1.OwnerUnavailable, innerException: exception);
        }

        return answer is { Status: FinanceOpeningCutoffDateStatusV1.Found, CutoffDate: { } cutoff } ? cutoff
            : throw new FinanceOpenItemOpeningBatchException(503, FinanceOpenItemOpeningBatchCodesV1.OwnerUnavailable);
    }

    /// <summary>
    /// YOL-D259 reverse side for opening invoice lines. (i) A line dated after the cut-off is
    /// <see cref="FinanceOpenItemOpeningBatchCodesV1.DocumentAfterOpeningCutoff"/>. Then, against the live (not cancelled)
    /// invoices the ERP admitted on the mapped side (Sales → receivable, Purchasing → payable): (ii) a number equal to the
    /// line's after normalisation is <see cref="FinanceOpenItemOpeningBatchCodesV1.DocumentAdmittedInErp"/> — the same document
    /// as admission sees it (FNS-D293): our own sales number company-wide, on whichever Cari the invoice was admitted; a
    /// purchase number on the same Cari only; and for a stored line, the same document already recorded by another opening line (not the
    /// one it completes) is <see cref="FinanceOpenItemOpeningBatchCodesV1.DocumentInOpenBatch"/>: submissions stop it first, and the
    /// apply asks again under the document's lock, so one document never makes two debts; (iii) otherwise, on the same Cari, the same total
    /// amount in the same currency with the same stored document date, or (iv) with no stored document date, is
    /// <see cref="FinanceOpenItemOpeningBatchCodesV1.DocumentReviewRequired"/> — a date not known is never passed in silence.
    /// </summary>
    private async Task<IReadOnlyList<LineBlock>> InvoiceLineBlocksAsync(IReadOnlyCollection<InvoiceLineProbe> lines, DateOnly cutoff,
        CancellationToken cancellationToken)
    {
        var blocks = new List<LineBlock>();
        if (lines.Count == 0) return blocks;
        var sold = await AdmittedSalesNumbersAsync(lines.Where(line => line.SourceKind == FinanceOpenItemSourceKinds.OpeningReceivableInvoice)
            .Select(line => FinanceInvoiceDocumentNumber.Normalize(line.DocumentNumber)).OfType<string>().ToHashSet(StringComparer.Ordinal), cancellationToken);
        var admitted = await AdmittedInvoicesAsync([.. lines.Select(line => line.CompanyAccountId).Distinct()], cancellationToken);
        var recorded = await RecordedDocumentsAsync([.. lines.Where(line => line.OpenItemId is not null)], cancellationToken);
        foreach (var line in lines)
        {
            if (line.DocumentDate > cutoff)
            {
                blocks.Add(new LineBlock(line.LineNumber, "documentDate", FinanceOpenItemOpeningBatchCodesV1.DocumentAfterOpeningCutoff));
                continue;
            }

            var same = admitted.Where(invoice => invoice.CompanyAccountId == line.CompanyAccountId && invoice.OpeningKind == line.SourceKind)
                .ToArray();
            var number = FinanceInvoiceDocumentNumber.Normalize(line.DocumentNumber);
            if (number is not null && (line.SourceKind == FinanceOpenItemSourceKinds.OpeningReceivableInvoice
                    ? sold.Contains(number) : same.Any(invoice => invoice.Number == number)))
            {
                blocks.Add(new LineBlock(line.LineNumber, "documentNumber", FinanceOpenItemOpeningBatchCodesV1.DocumentAdmittedInErp));
                continue;
            }

            if (line.OpenItemId is { } own && recorded[DocumentKey(line.SourceKind, line.CompanyAccountId, line.DocumentNumber)]
                    .Any(other => other.OpenItemId != own && line.Completes != (other.BatchId, other.LineNumber)))
            {
                blocks.Add(new LineBlock(line.LineNumber, "documentNumber", FinanceOpenItemOpeningBatchCodesV1.DocumentInOpenBatch));
                continue;
            }

            if (ExactAmount(line.OriginalAmount) is { } amount
                && same.Any(invoice => invoice.CurrencyId == line.CurrencyId && invoice.Total == amount
                    && (invoice.DocumentDate is null || invoice.DocumentDate == line.DocumentDate)))
                blocks.Add(new LineBlock(line.LineNumber, "documentNumber", FinanceOpenItemOpeningBatchCodesV1.DocumentReviewRequired));
        }

        return blocks;
    }

    /// <summary>The opening lines already recorded as open items that can hold one of these lines' documents, by document.</summary>
    private async Task<ILookup<(string SourceKind, Guid Issuer, string Number), (Guid BatchId, int LineNumber, Guid OpenItemId)>> RecordedDocumentsAsync(
        IReadOnlyCollection<InvoiceLineProbe> lines, CancellationToken cancellationToken)
    {
        const string sale = FinanceOpenItemSourceKinds.OpeningReceivableInvoice;
        var recorded = dbContext.OpenItemOpeningBatchLines.AsNoTracking().Where(line => dbContext.OpenItems.Any(item => item.Id == line.OpenItemId));
        var rows = new List<(string SourceKind, Guid Account, string Number, Guid BatchId, int LineNumber, Guid OpenItemId)>();
        async Task AddAsync(IQueryable<FinanceOpenItemOpeningBatchLineRow> query) =>
            rows.AddRange((await query.Select(line => new { line.OpenItemSourceKind, line.CompanyAccountId, line.DocumentNumber, line.BatchId,
                    line.LineNumber, line.OpenItemId }).ToListAsync(cancellationToken))
                .Select(line => (line.OpenItemSourceKind, line.CompanyAccountId, line.DocumentNumber, line.BatchId, line.LineNumber, line.OpenItemId)));
        // Our own numbers company-wide, a supplier's on the same Cari, as the submission compares them.
        if (lines.Any(line => line.SourceKind == sale)) await AddAsync(recorded.Where(line => line.OpenItemSourceKind == sale));
        foreach (var chunk in lines.Where(line => line.SourceKind != sale).Select(line => line.CompanyAccountId).Distinct().Chunk(1000))
            await AddAsync(recorded.Where(line => line.OpenItemSourceKind == FinanceOpenItemSourceKinds.OpeningPayableInvoice && chunk.Contains(line.CompanyAccountId)));
        return rows.ToLookup(row => DocumentKey(row.SourceKind, row.Account, row.Number), row => (row.BatchId, row.LineNumber, row.OpenItemId));
    }

    /// <summary>
    /// FNS-D293: which of these comparison-form numbers a live (not cancelled) sales invoice of the company carries, on any
    /// Cari: as its receipt's stored number or as the official number it currently holds (FIN-S5 claims). Like admission, a
    /// number whose invoice was cancelled is free again.
    /// </summary>
    private async Task<IReadOnlySet<string>> AdmittedSalesNumbersAsync(IReadOnlySet<string> numbers, CancellationToken cancellationToken)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        if (numbers.Count == 0) return found;
        var companyId = companyContext.CompanyId;
        // Compared in memory: the stored forms keep dashes and the official number is kept as it was given.
        var receipts = (await dbContext.OpenItemSourceBatches.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.SourceDocumentNo != null)
                .Select(row => new { row.Id, row.SourceDocumentNo }).ToListAsync(cancellationToken))
            .Select(row => (row.Id, Number: FinanceInvoiceDocumentNumber.Normalize(row.SourceDocumentNo)))
            .Where(row => row.Number is not null && numbers.Contains(row.Number)).ToArray();
        var holders = FinanceOfficialInvoiceIdentityClaimPolicy.CurrentHolders(await dbContext.OfficialInvoiceIdentityClaims.AsNoTracking()
                .Where(claim => claim.CompanyId == companyId && claim.IdentityKind == FinanceOfficialInvoiceIdentityKinds.OfficialNo)
                .ToListAsync(cancellationToken)).Values
            .Select(claim => (Id: claim.HolderSourceDocumentId, Number: FinanceInvoiceDocumentNumber.Normalize(claim.IdentityValue)))
            .Where(claim => claim.Number is not null && numbers.Contains(claim.Number)).ToArray();
        var live = dbContext.OpenItems.AsNoTracking().Where(item => item.CompanyId == companyId
            && item.SourceKind == FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment
            && item.Status != FinanceOpenItemStatuses.Cancelled);
        foreach (var chunk in receipts.Chunk(500))
        {
            Guid[] ids = [.. chunk.Select(receipt => receipt.Id)];
            var liveIds = await live.Where(item => ids.Contains(item.SourceBatchId)).Select(item => item.SourceBatchId).Distinct()
                .ToListAsync(cancellationToken);
            found.UnionWith(chunk.Where(receipt => liveIds.Contains(receipt.Id)).Select(receipt => receipt.Number!));
        }

        foreach (var chunk in holders.Chunk(500))
        {
            Guid[] ids = [.. chunk.Select(holder => holder.Id)];
            var liveIds = await live.Where(item => ids.Contains(item.SourceId)).Select(item => item.SourceId).Distinct()
                .ToListAsync(cancellationToken);
            found.UnionWith(chunk.Where(holder => liveIds.Contains(holder.Id)).Select(holder => holder.Number!));
        }

        return found;
    }

    /// <summary>
    /// The live invoices the ERP admitted on these accounts (Sales and Purchasing installments, at least one not cancelled),
    /// each with its opening side, total of its installments, the receipt's document date and comparable number.
    /// </summary>
    private async Task<IReadOnlyList<AdmittedInvoice>> AdmittedInvoicesAsync(IReadOnlyCollection<Guid> accounts,
        CancellationToken cancellationToken)
    {
        var companyId = companyContext.CompanyId;
        var items = new List<(string SourceKind, Guid SourceId, Guid CompanyAccountId, Guid ReceiptId, string Amount, int Status, Guid CurrencyId)>();
        foreach (var chunk in accounts.Chunk(500))
            items.AddRange((await dbContext.OpenItems.AsNoTracking()
                    .Where(item => item.CompanyId == companyId && chunk.Contains(item.CompanyAccountId)
                        && (item.SourceKind == FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment
                            || item.SourceKind == FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment))
                    .Select(item => new { item.SourceKind, item.SourceId, item.CompanyAccountId, item.SourceBatchId, item.OriginalAmountText, item.Status,
                        item.CurrencyId })
                    .ToListAsync(cancellationToken))
                .Select(item => (item.SourceKind, item.SourceId, item.CompanyAccountId, item.SourceBatchId, item.OriginalAmountText, item.Status,
                    item.CurrencyId)));
        var live = items.GroupBy(item => (item.SourceKind, item.SourceId))
            .Where(invoice => invoice.Any(item => item.Status != FinanceOpenItemStatuses.Cancelled)).ToArray();
        if (live.Length == 0) return [];

        var receipts = new Dictionary<Guid, (DateOnly? DocumentDate, string? Number)>();
        foreach (var chunk in live.Select(invoice => invoice.First().ReceiptId).Distinct().Chunk(500))
            foreach (var receipt in await dbContext.OpenItemSourceBatches.AsNoTracking()
                         .Where(row => row.CompanyId == companyId && chunk.Contains(row.Id))
                         .Select(row => new { row.Id, row.DocumentDate, row.SourceDocumentNo }).ToListAsync(cancellationToken))
                receipts[receipt.Id] = (receipt.DocumentDate, receipt.SourceDocumentNo);

        return [.. live.Select(invoice =>
        {
            var first = invoice.First();
            var receipt = receipts.TryGetValue(first.ReceiptId, out var found) ? found : (null, null);
            var amounts = invoice.Select(item => ExactAmount(item.Amount)).ToArray();
            return new AdmittedInvoice(first.CompanyAccountId, first.CurrencyId,
                invoice.Key.SourceKind == FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment
                    ? FinanceOpenItemSourceKinds.OpeningReceivableInvoice : FinanceOpenItemSourceKinds.OpeningPayableInvoice,
                amounts.All(amount => amount is not null) ? amounts.Sum(amount => amount!.Value) : null, receipt.DocumentDate,
                FinanceInvoiceDocumentNumber.Normalize(receipt.Number));
        })];
    }

    private static decimal? ExactAmount(string? text) =>
        text is not null && decimal.TryParse(text, System.Globalization.NumberStyles.AllowDecimalPoint,
            System.Globalization.CultureInfo.InvariantCulture, out var amount) ? amount : null;

    private sealed record InvoiceLineProbe(int LineNumber, Guid CompanyAccountId, string SourceKind, string DocumentNumber,
        DateOnly DocumentDate, string OriginalAmount, Guid CurrencyId, Guid? OpenItemId = null, (Guid BatchId, int LineNumber)? Completes = null);

    private sealed record AdmittedInvoice(Guid CompanyAccountId, Guid CurrencyId, string OpeningKind, decimal? Total, DateOnly? DocumentDate,
        string? Number);

    private sealed record OpeningDishonouredInstrument(Guid Id, Guid CompanyAccountId, string SerialNumber, Guid CurrencyId,
        string AmountText);

    /// <summary>
    /// P2-e3: the customer instruments the instrument opening loaded as bounced (cheque) or protested (note) on these accounts,
    /// except an opening reversed one (its serial is free again).
    /// </summary>
    private async Task<IReadOnlyList<OpeningDishonouredInstrument>> OpeningDishonouredInstrumentsAsync(
        IReadOnlyCollection<Guid> accounts, CancellationToken cancellationToken)
    {
        const int bounced = (int)CustomerInstrumentStatus.Bounced;
        const int protested = (int)CustomerInstrumentStatus.Protested;
        const int reversed = (int)CustomerInstrumentStatus.OpeningReversed;
        var found = new List<OpeningDishonouredInstrument>();
        foreach (var chunk in accounts.Chunk(1000))
            found.AddRange(await dbContext.CustomerInstruments.AsNoTracking()
                .Where(instrument => chunk.Contains(instrument.CompanyAccountId) && instrument.Status != reversed
                    && (instrument.OpeningStatus == bounced || instrument.OpeningStatus == protested))
                .Select(instrument => new OpeningDishonouredInstrument(instrument.Id, instrument.CompanyAccountId,
                    instrument.SerialNumber, instrument.CurrencyId, instrument.AmountText))
                .ToListAsync(cancellationToken));
        return found;
    }

    /// <summary>The (account, currency) pairs with a proposed or approved party opening balance (FNS-D23).</summary>
    private async Task<IReadOnlySet<(Guid CompanyAccountId, Guid CurrencyId)>> PartyOpeningBalancesAsync(
        IReadOnlyCollection<Guid> accounts, CancellationToken cancellationToken)
    {
        var found = new HashSet<(Guid, Guid)>();
        foreach (var chunk in accounts.Chunk(1000))
            foreach (var row in await dbContext.OpeningBalances.AsNoTracking()
                         .Where(balance => balance.TargetKind == PartyOpeningTarget && chunk.Contains(balance.TargetId)
                             && (balance.Status == OpeningProposed || balance.Status == OpeningApproved))
                         .Select(balance => new { balance.TargetId, balance.CurrencyId }).ToListAsync(cancellationToken))
                found.Add((row.TargetId, row.CurrencyId));
        return found;
    }

    /// <summary>The batch's progress, derived and never stored: recorded lines and, for an approved batch, excluded lines.</summary>
    private async Task<(int Applied, int Excluded)> ProgressAsync(FinanceOpenItemOpeningBatchRow row, CancellationToken cancellationToken)
    {
        var applied = await dbContext.OpenItemOpeningBatchLines.AsNoTracking()
            .Where(line => line.BatchId == row.Id && !line.Released && dbContext.OpenItems.Any(item => item.Id == line.OpenItemId))
            .CountAsync(cancellationToken);
        var excluded = row.Status != BatchApproved ? 0 : await dbContext.OpenItemOpeningBatchLines.AsNoTracking()
            .Where(line => line.BatchId == row.Id && line.Released).CountAsync(cancellationToken);
        return (applied, excluded);
    }

    private static FinanceOpenItemOpeningBatchViewV1 View(FinanceOpenItemOpeningBatchRow row,
        IReadOnlyList<FinanceOpenItemOpeningBatchLineRow> lines, int applied, int excluded) => new FinanceOpenItemOpeningBatchViewV1(row.Id,
        TemplateName(row.TemplateKind),
        row.Status switch
        {
            BatchSubmitted => FinanceOpenItemOpeningBatchStatusesV1.Submitted,
            BatchApproved => FinanceOpenItemOpeningBatchStatusesV1.Approved,
            BatchRejected => FinanceOpenItemOpeningBatchStatusesV1.Rejected,
            BatchAwaitingPeriod => FinanceOpenItemOpeningBatchStatusesV1.AwaitingPeriodDecision,
            _ => throw new FinanceOpenItemOpeningBatchException(503, FinanceOpenItemOpeningBatchCodesV1.OwnerUnavailable),
        },
        row.FileName, row.ContentSha256, row.LineCount, row.WarningCount,
        Totals(lines.Select(line => (line.ItemKind, line.CurrencyCode, line.OutstandingAmountText))), row.SubmittedBy,
        row.SubmittedAtUtc, row.DecidedBy, row.DecidedAtUtc, row.DecisionReason, row.Version, applied, excluded, row.ApplyFailureCode);

    private void AddCommand(Scope scope, FinanceContext context, string command, string keyHash, string payloadHash, Guid batchId,
        FinanceOpenItemOpeningBatchViewV1 view) =>
        dbContext.OpenItemOpeningBatchCommands.Add(new FinanceOpenItemOpeningBatchCommandRow
        {
            CompanyId = scope.CompanyId, CommandName = command, IdempotencyKeyHash = keyHash, ActorId = scope.ActorId,
            PayloadHash = payloadHash, BatchId = batchId, ResultJson = Serialize(view), CorrelationId = context.CorrelationId.Trim(),
            RecordedAtUtc = timeProvider.GetUtcNow(),
        });

    private void AuditBatch(Scope scope, FinanceContext context, CommandMetadata metadata, Guid batchId, string eventType,
        string operation, long? versionBefore, long? versionAfter, string before, FinanceOpenItemOpeningBatchViewV1 after,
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

    private static string Serialize(FinanceOpenItemOpeningBatchViewV1 view) => JsonSerializer.Serialize(view, Json);

    private static string KeyHash(string key) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    private static string PayloadHash<T>(T payload) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, Json))));

    private static bool IsConflict(DbUpdateException exception) =>
        exception is DbUpdateConcurrencyException || exception.InnerException is SqlException { Number: 2601 or 2627 };

    private sealed record StoredAnswer(FinanceOpenItemOpeningBatchViewV1 View, bool Replayed, string? CorrelationId);
}
