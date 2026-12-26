using System.Globalization;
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
/// YOL-D76 batch rows. Submit writes the batch, its lines, the command record and one audit event in one transaction; the
/// decision changes only the batch's status under its version (a rejection also releases the lines); each line's
/// application writes one approved limit record (and supersedes the account's live records) with its own audit event in its
/// own transaction, fenced on the batch version so an exclusion and an application never cross. The same Idempotency-Key
/// and payload replays the first answer (ADR-011); another payload or actor is <c>idempotency_conflict</c>. Nothing is deleted.
/// </summary>
public sealed partial class FinanceCreditLimitOpeningBatchService
{
    internal const string SubmitCommand = "finance.credit-limit-opening-batch.submit";
    internal const string DecideCommand = "finance.credit-limit-opening-batch.decide";
    internal const string ExcludeCommand = "finance.credit-limit-opening-batch.exclude-lines";
    private const string BatchEntityType = "Finance.CreditLimitOpeningBatch";
    private const string LimitEntityType = "Finance.PartyCreditLimit";
    private const int BatchSubmitted = 1, BatchApproved = 2, BatchRejected = 3;

    /// <summary>How many times one line is offered again after a concurrent change of its batch or account.</summary>
    private const int LineAttempts = 3;

    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();

    private async Task<StoredAnswer> StoreSubmissionAsync(Scope scope, FinanceContext context, CommandMetadata metadata,
        string payloadHash, Guid batchId, Analysis analysis, CancellationToken cancellationToken)
    {
        var keyHash = KeyHash(metadata.IdempotencyKey.Trim());
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var row = new FinanceCreditLimitOpeningBatchRow
            {
                CompanyId = scope.CompanyId, Id = batchId, Status = BatchSubmitted, FileName = analysis.Preview.FileName,
                ContentSha256 = analysis.Preview.ContentSha256, LineCount = analysis.Lines.Count,
                WarningCount = analysis.Preview.Warnings.Count, SubmittedBy = scope.ActorId,
                SubmittedAtUtc = timeProvider.GetUtcNow(), Version = 1, CorrelationId = context.CorrelationId.Trim(),
            };
            dbContext.CreditLimitOpeningBatches.Add(row);
            dbContext.CreditLimitOpeningBatchLines.AddRange(analysis.Lines);
            var view = View(row, analysis.Lines, applied: 0, excluded: 0);
            AddCommand(scope, context, SubmitCommand, keyHash, payloadHash, row.Id, view);
            AuditBatch(scope, context, metadata, row.Id, "finance.credit-limit-opening-batch.submitted.v1", "Submit", null, 1, "{}",
                view, $"Müşteri kredi limiti açılış dosyası {row.FileName} ({row.LineCount} müşteri)");
            await dbContext.SaveChangesAsync(cancellationToken);
            await RequireStillAsync(scope, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new StoredAnswer(view, false, null);
        }
        catch (DbUpdateException exception) when (IsConflict(exception))
        {
            await transaction.RollbackAsync(CancellationToken.None);
            dbContext.ChangeTracker.Clear();
            if (await FindReplayAsync(SubmitCommand, keyHash, payloadHash, scope, cancellationToken) is { } winner) return winner;
            throw new FinanceCreditLimitOpeningBatchException(409, FinanceCreditLimitOpeningBatchCodesV1.SourceAlreadyLoaded,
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
        string keyHash, string payloadHash, Guid batchId, DecideFinanceCreditLimitOpeningBatchV1 request, string? reason,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var row = await dbContext.CreditLimitOpeningBatches.SingleOrDefaultAsync(batch => batch.Id == batchId, cancellationToken)
                ?? throw new FinanceCreditLimitOpeningBatchException(404, FinanceCreditLimitOpeningBatchCodesV1.NotFound);
            // An approved batch whose application stopped is continued by an approve decision at its approved version.
            var continues = row.Status == BatchApproved && request.Approve;
            if (row.Status != BatchSubmitted && !continues)
                throw new FinanceCreditLimitOpeningBatchException(409, FinanceCreditLimitOpeningBatchCodesV1.AlreadyDecided);
            if (row.Version != request.ExpectedVersion)
                throw new FinanceCreditLimitOpeningBatchException(409, FinanceCreditLimitOpeningBatchCodesV1.VersionConflict);
            if (!string.Equals(row.ContentSha256, request.ContentSha256, StringComparison.Ordinal))
                throw new FinanceCreditLimitOpeningBatchException(409, FinanceCreditLimitOpeningBatchCodesV1.HashMismatch);
            // YOL-D51: the preparer never decides their own file (the schema enforces it too).
            if (string.Equals(row.SubmittedBy, scope.ActorId, StringComparison.Ordinal))
                throw new FinanceCreditLimitOpeningBatchException(409, FinanceCreditLimitOpeningBatchCodesV1.SelfDecision);
            var lines = await LinesAsync(batchId, cancellationToken);
            var (applied, excluded) = await ProgressAsync(row, cancellationToken);
            var before = View(row, lines, applied, excluded);
            if (continues)
            {
                // No state change: the key is recorded so its replay continues the same application; the audit names who.
                AddCommand(scope, context, DecideCommand, keyHash, payloadHash, row.Id, before);
                AuditBatch(scope, context, metadata, row.Id, "finance.credit-limit-opening-batch.apply-continued.v1", "Approve",
                    row.Version, row.Version, Serialize(before), before,
                    $"Müşteri kredi limiti açılış dosyasının uygulaması sürdürüldü ({applied}/{row.LineCount - excluded} kayıtlı)");
            }
            else
            {
                // Peşin müşteri kuralı: the approval writes every line's working terms ("Vadeli" → Credit,
                // "Pesin" → Cash) in this transaction, re-checked here; any stale line refuses the whole approval.
                if (request.Approve)
                {
                    var blocks = await ApplyWorkingTermsAsync(scope, context, metadata, row, lines, cancellationToken);
                    if (blocks.Count > 0)
                        throw new FinanceCreditLimitOpeningBatchException(409, FinanceCreditLimitOpeningBatchCodesV1.Stale,
                            [.. blocks.Select(block => new FinanceCreditLimitOpeningBatchIssueV1(block.LineNumber, block.Field, block.Code))]);
                }

                row.Status = request.Approve ? BatchApproved : BatchRejected;
                row.DecidedBy = scope.ActorId;
                row.DecidedAtUtc = timeProvider.GetUtcNow();
                row.DecisionReason = reason;
                row.Version = checked(row.Version + 1);
                if (!request.Approve)
                {
                    foreach (var line in await dbContext.CreditLimitOpeningBatchLines.Where(line => line.BatchId == batchId)
                                 .ToListAsync(cancellationToken))
                        line.Released = true;
                }

                var after = View(row, lines, 0, 0);
                AddCommand(scope, context, DecideCommand, keyHash, payloadHash, row.Id, after);
                AuditBatch(scope, context, metadata, row.Id,
                    request.Approve ? "finance.credit-limit-opening-batch.approved.v1" : "finance.credit-limit-opening-batch.rejected.v1",
                    request.Approve ? "Approve" : "Reject", request.ExpectedVersion, row.Version, Serialize(before), after,
                    reason ?? $"Müşteri kredi limiti açılış dosyası onaylandı ({row.LineCount} müşteri)");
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
            throw new FinanceCreditLimitOpeningBatchException(409, FinanceCreditLimitOpeningBatchCodesV1.VersionConflict,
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
        string keyHash, string payloadHash, Guid batchId, ExcludeFinanceCreditLimitOpeningBatchLinesV1 request, int[] ordered,
        string reason, IReadOnlySet<int> blocked, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var row = await dbContext.CreditLimitOpeningBatches.SingleOrDefaultAsync(batch => batch.Id == batchId, cancellationToken)
                ?? throw new FinanceCreditLimitOpeningBatchException(404, FinanceCreditLimitOpeningBatchCodesV1.NotFound);
            if (row.Status != BatchApproved)
                throw new FinanceCreditLimitOpeningBatchException(409, FinanceCreditLimitOpeningBatchCodesV1.NotIncomplete);
            if (row.Version != request.ExpectedVersion)
                throw new FinanceCreditLimitOpeningBatchException(409, FinanceCreditLimitOpeningBatchCodesV1.VersionConflict);
            if (!string.Equals(row.ContentSha256, request.ContentSha256, StringComparison.Ordinal))
                throw new FinanceCreditLimitOpeningBatchException(409, FinanceCreditLimitOpeningBatchCodesV1.HashMismatch);
            if (string.Equals(row.SubmittedBy, scope.ActorId, StringComparison.Ordinal))
                throw new FinanceCreditLimitOpeningBatchException(409, FinanceCreditLimitOpeningBatchCodesV1.SelfDecision);
            // The batch's lock first: a line application of this batch commits before (and reads as applied) or fails on the
            // moved version and records nothing.
            row.Version = checked(row.Version + 1);
            await dbContext.SaveChangesAsync(cancellationToken);
            var (applied, excluded) = await ProgressAsync(row, cancellationToken);
            var lines = await LinesAsync(batchId, cancellationToken);
            if (applied + excluded + ZeroLines(lines) >= row.LineCount)
                throw new FinanceCreditLimitOpeningBatchException(409, FinanceCreditLimitOpeningBatchCodesV1.NotIncomplete);
            var pending = await dbContext.CreditLimitOpeningBatchLines
                .Where(line => line.BatchId == batchId && !line.Released && !line.IsZero
                    && !dbContext.PartyCreditLimits.Any(limit => limit.Id == line.LimitId))
                .ToDictionaryAsync(line => line.LineNumber, cancellationToken);
            var invalid = ordered.Select(number => (number, code: !pending.ContainsKey(number)
                    ? FinanceCreditLimitOpeningBatchCodesV1.LineNotPending
                    : !blocked.Contains(number) ? FinanceCreditLimitOpeningBatchCodesV1.LineNotBlocked : null))
                .Where(item => item.code is not null).ToArray();
            if (invalid.Length > 0)
                throw new FinanceCreditLimitOpeningBatchException(422, FinanceCreditLimitOpeningBatchCodesV1.LinesInvalid,
                    [.. invalid.Select(item => new FinanceCreditLimitOpeningBatchIssueV1(item.number, "lineNumbers", item.code!))]);
            var before = Serialize(View(row, lines, applied, excluded) with { Version = request.ExpectedVersion });
            foreach (var number in ordered) pending[number].Released = true;
            var view = View(row, lines, applied, excluded + ordered.Length);
            AddCommand(scope, context, ExcludeCommand, keyHash, payloadHash, row.Id, view);
            var text = $"Müşteri kredi limiti açılış dosyasından {ordered.Length} satır çıkarıldı ({string.Join(", ", ordered)}): {reason}";
            AuditBatch(scope, context, metadata, row.Id, "finance.credit-limit-opening-batch.lines-excluded.v1", "Exclude",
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
            throw new FinanceCreditLimitOpeningBatchException(409, FinanceCreditLimitOpeningBatchCodesV1.VersionConflict,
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
    /// Records one line's limit: in one transaction the batch row joins the save unchanged under its version (an exclusion
    /// that moved it makes the save fail and the line is read again), the line must still be pending, the account's limit
    /// revision must still be the stored one, and then the account's live records are superseded and one approved direct
    /// record with the line's derived id is inserted (FNS-D27, FNS-D56) with its audit event. A line already recorded by
    /// another approver is done. Answers null when recorded, or the block code.
    /// </summary>
    private async Task<string?> RecordLineAsync(Scope scope, FinanceContext context, CommandMetadata metadata, Guid batchId,
        int lineNumber, CancellationToken cancellationToken)
    {
        for (var round = 1; ; round++)
        {
            dbContext.ChangeTracker.Clear();
            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
            try
            {
                var batch = await dbContext.CreditLimitOpeningBatches.SingleOrDefaultAsync(row => row.Id == batchId, cancellationToken);
                var line = await dbContext.CreditLimitOpeningBatchLines
                    .SingleOrDefaultAsync(row => row.BatchId == batchId && row.LineNumber == lineNumber, cancellationToken);
                if (batch is not { Status: BatchApproved } || line is null || line.Released || line.IsZero
                    || await dbContext.PartyCreditLimits.AsNoTracking().AnyAsync(limit => limit.Id == line.LimitId, cancellationToken))
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    return null;
                }

                var live = await dbContext.PartyCreditLimits
                    .Where(limit => limit.CompanyAccountId == line.CompanyAccountId
                        && (limit.Status == FinancePartyCreditLimitService.Proposed || limit.Status == FinancePartyCreditLimitService.Approved))
                    .ToListAsync(cancellationToken);
                var revision = await dbContext.PartyCreditLimits.AsNoTracking()
                    .Where(limit => limit.CompanyAccountId == line.CompanyAccountId && limit.AccountRevision != null)
                    .MaxAsync(limit => limit.AccountRevision, cancellationToken) ?? 0;
                var otherParty = await dbContext.PartyCreditLimits.AsNoTracking()
                    .AnyAsync(limit => limit.CompanyAccountId == line.CompanyAccountId && limit.PartyId != line.PartyId, cancellationToken);
                if (revision != line.BaseRevision || otherParty)
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    return otherParty ? FinanceCreditLimitOpeningBatchCodesV1.PartyUnknown : FinanceCreditLimitOpeningBatchCodesV1.LimitChanged;
                }

                // Peşin müşteri kuralı: a limit line is applied only while the account is Credit (the
                // approval wrote it); the working terms fence moves in this save. Nothing refuses after this.
                if (await FinancePartyWorkingTermsStore.RequireCreditAndFenceAsync(dbContext, line.CompanyAccountId, cancellationToken) is not null)
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    return FinanceCreditLimitOpeningBatchCodesV1.WorkingTermsNotCredit;
                }

                var now = timeProvider.GetUtcNow();
                var effective = live.SingleOrDefault(limit => limit.Status == FinancePartyCreditLimitService.Approved);
                var pendingProposal = live.SingleOrDefault(limit => limit.Status == FinancePartyCreditLimitService.Proposed);
                var before = JsonSerializer.Serialize(new { effective = AuditObject(effective), other = AuditObject(pendingProposal) },
                    new JsonSerializerOptions(JsonSerializerDefaults.Web));
                foreach (var superseded in live)
                {
                    superseded.Status = FinancePartyCreditLimitService.Superseded;
                    superseded.SupersededAtUtc = now;
                    superseded.UpdatedAtUtc = now;
                    superseded.Version = checked(superseded.Version + 1);
                }

                var record = new PartyCreditLimitRow
                {
                    Id = line.LimitId, CompanyId = scope.CompanyId, PartyId = line.PartyId, CompanyAccountId = line.CompanyAccountId,
                    Kind = FinancePartyCreditLimitService.SetKind, CurrencyId = line.CurrencyId, AmountText = line.AmountText,
                    Status = FinancePartyCreditLimitService.Approved, IsDirect = true, BaseRevision = revision,
                    AccountRevision = checked(revision + 1), Version = 1, ProposedBy = scope.ActorId, ProposedAtUtc = now,
                    DecidedBy = scope.ActorId, DecidedAtUtc = now, UpdatedAtUtc = now,
                };
                dbContext.PartyCreditLimits.Add(record);
                // The applied line lets go of its account in the same save as the limit: the recorded limit (its derived id
                // never written twice) is the account's own guard from here on, and a later opening file may revise the limit
                // (Sinan 8 Aralık 2026, #1189 7508619281: a new value passes with the old/new warning and a second person's
                // approval). Without this the applied line held the account for good (party_in_open_batch on every later file).
                line.Released = true;
                dbContext.Entry(batch).Property(row => row.Version).IsModified = true;
                var approval = JsonSerializer.Serialize(new
                {
                    rule = "YOL-D76", approvedBy = scope.ActorId, preparedBy = batch.SubmittedBy, batchId,
                    lineNumber, partyCodeAsWritten = line.PartyCodeAsWritten, determinedBy = line.DeterminedBy, note = line.Note,
                    contentSha256 = batch.ContentSha256,
                }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                Audit(scope, context, metadata, LimitEntityType, record.Id, "finance.credit-limit.opening-batch-applied.v1", "Set",
                    null, record.Version, before,
                    JsonSerializer.Serialize(AuditObject(record), new JsonSerializerOptions(JsonSerializerDefaults.Web)), approval,
                    $"Açılış kredi limiti ({batch.FileName}, satır {lineNumber}): {line.AmountText} {line.CurrencyCode}");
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
                return FinanceCreditLimitOpeningBatchCodesV1.LimitChanged;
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
        var row = await dbContext.CreditLimitOpeningBatches.SingleOrDefaultAsync(batch => batch.Id == batchId, cancellationToken);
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
            failureCode is null ? "finance.credit-limit-opening-batch.apply-completed.v1" : "finance.credit-limit-opening-batch.apply-stopped.v1",
            "Apply", row.Version, row.Version, before, View(row, lines, applied, excluded),
            failureCode is null
                ? $"Müşteri kredi limiti açılış dosyasının uygulaması tamamlandı ({applied}/{row.LineCount - excluded} kayıtlı)"
                : $"Müşteri kredi limiti açılış dosyasının uygulaması durdu: {failureCode} ({applied}/{row.LineCount - excluded} kayıtlı)");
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
        var stored = await dbContext.CreditLimitOpeningBatchCommands.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == command && row.IdempotencyKeyHash == keyHash, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        if (stored is null) return null;
        if (!string.Equals(stored.PayloadHash, payloadHash, StringComparison.Ordinal)
            || !string.Equals(stored.ActorId, scope.ActorId, StringComparison.Ordinal))
            throw new FinanceCreditLimitOpeningBatchException(409, FinanceCreditLimitOpeningBatchCodesV1.IdempotencyConflict);
        var view = JsonSerializer.Deserialize<FinanceCreditLimitOpeningBatchViewV1>(stored.ResultJson, Json)
            ?? throw new FinanceCreditLimitOpeningBatchException(503, FinanceCreditLimitOpeningBatchCodesV1.OwnerUnavailable);
        return new StoredAnswer(view, true, stored.CorrelationId);
    }

    private Task<FinanceCreditLimitOpeningBatchRow?> ReadBatchAsync(Guid batchId, CancellationToken cancellationToken) =>
        dbContext.CreditLimitOpeningBatches.AsNoTracking().SingleOrDefaultAsync(batch => batch.Id == batchId, cancellationToken);

    private async Task<IReadOnlyList<FinanceCreditLimitOpeningBatchLineRow>> LinesAsync(Guid batchId, CancellationToken cancellationToken) =>
        await dbContext.CreditLimitOpeningBatchLines.AsNoTracking().Where(line => line.BatchId == batchId)
            .OrderBy(line => line.LineNumber).ToListAsync(cancellationToken);

    /// <summary>The pending lines of a batch (not released, their limit not recorded), in line order, at most <paramref name="take"/>.</summary>
    private async Task<IReadOnlyList<FinanceCreditLimitOpeningBatchLineRow>> PendingLinesAsync(Guid batchId, int take,
        CancellationToken cancellationToken) =>
        await dbContext.CreditLimitOpeningBatchLines.AsNoTracking()
            .Where(line => line.BatchId == batchId && !line.Released && !line.IsZero
                && !dbContext.PartyCreditLimits.Any(limit => limit.Id == line.LimitId))
            .OrderBy(line => line.LineNumber).Take(take).ToListAsync(cancellationToken);

    private async Task<FinanceCreditLimitOpeningBatchViewV1> ViewAsync(Guid batchId, CancellationToken cancellationToken)
    {
        var row = await ReadBatchAsync(batchId, cancellationToken)
            ?? throw new FinanceCreditLimitOpeningBatchException(404, FinanceCreditLimitOpeningBatchCodesV1.NotFound);
        var (applied, excluded) = await ProgressAsync(row, cancellationToken);
        return View(row, await LinesAsync(batchId, cancellationToken), applied, excluded);
    }

    private async Task<FinanceCreditLimitOpeningBatchLinesV1> LinePageAsync(Guid batchId, int offset, int limit,
        CancellationToken cancellationToken)
    {
        var row = await ReadBatchAsync(batchId, cancellationToken)
            ?? throw new FinanceCreditLimitOpeningBatchException(404, FinanceCreditLimitOpeningBatchCodesV1.NotFound);
        var query = dbContext.CreditLimitOpeningBatchLines.AsNoTracking().Where(line => line.BatchId == batchId);
        var total = await query.CountAsync(cancellationToken);
        var page = await query.OrderBy(line => line.LineNumber).Skip(offset).Take(limit)
            .Select(line => new { Line = line, Applied = dbContext.PartyCreditLimits.Any(record => record.Id == line.LimitId) })
            .ToListAsync(cancellationToken);
        return new FinanceCreditLimitOpeningBatchLinesV1(batchId, row.Version, total, offset, [.. page.Select(item => new FinanceCreditLimitOpeningBatchLineV1(
            item.Line.LineNumber, item.Line.PartyCodeAsWritten, item.Line.PartyCode, item.Line.LegalName, item.Line.PartyId,
            item.Line.CompanyAccountId, item.Line.WorkingTerms, item.Line.CurrencyCode, item.Line.AmountText,
            item.Line.PreviousCurrencyCode, item.Line.PreviousAmountText, item.Line.DeterminedBy, item.Line.Note,
            item.Line.IsZero ? FinanceCreditLimitOpeningBatchLineStatesV1.NotRecorded
                : item.Applied ? FinanceCreditLimitOpeningBatchLineStatesV1.Applied
                : item.Line.Released && row.Status == BatchApproved ? FinanceCreditLimitOpeningBatchLineStatesV1.Excluded
                : item.Line.Released ? FinanceCreditLimitOpeningBatchLineStatesV1.Released
                : FinanceCreditLimitOpeningBatchLineStatesV1.Pending,
            item.Line.Warnings.Length == 0 ? [] : item.Line.Warnings.Split(',')))]);
    }

    private async Task<IReadOnlyList<FinanceCreditLimitOpeningBatchViewV1>> ListOpenAsync(int take, CancellationToken cancellationToken)
    {
        var rows = await dbContext.CreditLimitOpeningBatches.AsNoTracking()
            .Where(batch => batch.Status == BatchSubmitted || batch.Status == BatchApproved)
            .OrderByDescending(batch => batch.SubmittedAtUtc).ThenBy(batch => batch.Id).ToListAsync(cancellationToken);
        var open = new List<FinanceCreditLimitOpeningBatchViewV1>();
        foreach (var row in rows)
        {
            var (applied, excluded) = await ProgressAsync(row, cancellationToken);
            var lines = await LinesAsync(row.Id, cancellationToken);
            if (row.Status == BatchApproved && applied + excluded + ZeroLines(lines) >= row.LineCount) continue;
            open.Add(View(row, lines, applied, excluded));
            if (open.Count == take) break;
        }

        return open;
    }

    /// <summary>
    /// The customer accounts a live line of another batch already holds: a line waiting for its decision or its apply. An
    /// applied line has let go (released with its limit), so a later file may revise the account's limit.
    /// </summary>
    private async Task<IReadOnlySet<Guid>> HeldAccountsAsync(IReadOnlyCollection<Guid> accounts, CancellationToken cancellationToken)
    {
        var held = new HashSet<Guid>();
        foreach (var chunk in accounts.Chunk(1000))
            held.UnionWith(await dbContext.CreditLimitOpeningBatchLines.AsNoTracking()
                .Where(line => !line.Released && !line.IsZero && chunk.Contains(line.CompanyAccountId)).Select(line => line.CompanyAccountId)
                .ToListAsync(cancellationToken));
        return held;
    }

    /// <summary>Each account's limit revision ("0" before the first approved record).</summary>
    private async Task<IReadOnlyDictionary<Guid, long>> AccountRevisionsAsync(IReadOnlyCollection<Guid> accounts,
        CancellationToken cancellationToken)
    {
        var revisions = new Dictionary<Guid, long>();
        foreach (var chunk in accounts.Chunk(1000))
            foreach (var row in await dbContext.PartyCreditLimits.AsNoTracking()
                         .Where(limit => chunk.Contains(limit.CompanyAccountId) && limit.AccountRevision != null)
                         .GroupBy(limit => limit.CompanyAccountId)
                         .Select(group => new { group.Key, Revision = group.Max(limit => limit.AccountRevision) })
                         .ToListAsync(cancellationToken))
                revisions[row.Key] = row.Revision ?? 0;
        return revisions;
    }

    /// <summary>Each account's effective record, whether a proposal waits and its revision (preview warnings, submission).</summary>
    private async Task<IReadOnlyDictionary<Guid, AccountLimitState>> AccountStatesAsync(IReadOnlyCollection<Guid> accounts,
        CancellationToken cancellationToken)
    {
        var revisions = await AccountRevisionsAsync(accounts, cancellationToken);
        var live = new List<PartyCreditLimitRow>();
        foreach (var chunk in accounts.Chunk(1000))
            live.AddRange(await dbContext.PartyCreditLimits.AsNoTracking()
                .Where(limit => chunk.Contains(limit.CompanyAccountId)
                    && (limit.Status == FinancePartyCreditLimitService.Proposed || limit.Status == FinancePartyCreditLimitService.Approved))
                .ToListAsync(cancellationToken));
        return accounts.ToDictionary(account => account, account => new AccountLimitState(
            live.SingleOrDefault(limit => limit.CompanyAccountId == account && limit.Status == FinancePartyCreditLimitService.Approved),
            live.Any(limit => limit.CompanyAccountId == account && limit.Status == FinancePartyCreditLimitService.Proposed),
            revisions.GetValueOrDefault(account)));
    }

    /// <summary>
    /// Peşin müşteri kuralı: the approval's working terms checks over stored lines, every line
    /// (a 0 line too): the account's working terms revision is the one stored at submission; a "Pesin" line carries no limit
    /// above 0, and its account has no live (approved, set) limit and no pending limit proposal.
    /// </summary>
    private async Task<IReadOnlyList<LineBlock>> InspectTermsAsync(IReadOnlyList<FinanceCreditLimitOpeningBatchLineRow> lines,
        CancellationToken cancellationToken)
    {
        if (lines.Count == 0) return [];
        var accounts = lines.Select(line => line.CompanyAccountId).Distinct().ToArray();
        var terms = await FinancePartyWorkingTermsStore.StatesAsync(dbContext, accounts, cancellationToken);
        var limits = await AccountStatesAsync(accounts, cancellationToken);
        return [.. lines.SelectMany(line => TermsBlocks(line, terms[line.CompanyAccountId].Revision, limits[line.CompanyAccountId]))];
    }

    private static IEnumerable<LineBlock> TermsBlocks(FinanceCreditLimitOpeningBatchLineRow line, long revision, AccountLimitState limit)
    {
        if (revision != line.WorkingTermsBaseRevision)
            yield return new LineBlock(line.LineNumber, "calismaSekli", FinanceCreditLimitOpeningBatchCodesV1.WorkingTermsChanged);
        if (line.WorkingTerms != FinanceCreditLimitOpeningBatchFormatV1.WorkingTermsCash) yield break;
        if (!line.IsZero)
            yield return new LineBlock(line.LineNumber, "calismaSekli", FinanceCreditLimitOpeningBatchCodesV1.CashCustomerHasLimit);
        if (limit.Effective is { Kind: FinancePartyCreditLimitService.SetKind })
            yield return new LineBlock(line.LineNumber, "calismaSekli", FinanceCreditLimitOpeningBatchCodesV1.CashCustomerLiveLimit);
        if (limit.HasPending)
            yield return new LineBlock(line.LineNumber, "calismaSekli", FinanceCreditLimitOpeningBatchCodesV1.CashCustomerLimitProposalPending);
    }

    /// <summary>
    /// The approval's working terms: in the decision's transaction, every line is checked again (<see cref="InspectTermsAsync"/>)
    /// and, when its terms differ from the account's effective ones (or none was approved), one approved record with the source
    /// "opening file" (batch and line) and the line's derived id supersedes the account's effective record and pending
    /// proposal, with its own audit event naming the file. An unchanged account writes nothing. A concurrent limit write on a
    /// Credit account moves that record's fence, so this save then fails as a version conflict instead of leaving a cash
    /// account with a limit. Answers the blocks; nothing is written when any remains (the caller throws).
    /// </summary>
    private async Task<IReadOnlyList<LineBlock>> ApplyWorkingTermsAsync(Scope scope, FinanceContext context, CommandMetadata metadata,
        FinanceCreditLimitOpeningBatchRow batch, IReadOnlyList<FinanceCreditLimitOpeningBatchLineRow> lines,
        CancellationToken cancellationToken)
    {
        var blocks = await InspectTermsAsync(lines, cancellationToken);
        if (blocks.Count > 0) return blocks;
        var accounts = lines.Select(line => line.CompanyAccountId).Distinct().ToArray();
        var live = new List<PartyWorkingTermsRow>();
        foreach (var chunk in accounts.Chunk(1000))
            live.AddRange(await dbContext.PartyWorkingTerms
                .Where(row => chunk.Contains(row.CompanyAccountId)
                    && (row.Status == FinancePartyWorkingTermsStore.Proposed || row.Status == FinancePartyWorkingTermsStore.Approved))
                .ToListAsync(cancellationToken));
        var revisions = await FinancePartyWorkingTermsStore.StatesAsync(dbContext, accounts, cancellationToken);
        var now = timeProvider.GetUtcNow();
        foreach (var line in lines)
        {
            var terms = FinancePartyWorkingTermsStore.FromOpeningFile(line.WorkingTerms);
            var effective = live.SingleOrDefault(row => row.CompanyAccountId == line.CompanyAccountId
                && row.Status == FinancePartyWorkingTermsStore.Approved);
            if (effective?.Terms == terms) continue;
            var pending = live.SingleOrDefault(row => row.CompanyAccountId == line.CompanyAccountId
                && row.Status == FinancePartyWorkingTermsStore.Proposed);
            var before = FinancePartyCreditLimitService.TermsAccountAudit(effective, pending);
            if (pending is not null) FinancePartyCreditLimitService.SupersedeTerms(pending, now);
            if (effective is not null) FinancePartyCreditLimitService.SupersedeTerms(effective, now);
            var reference = string.Create(CultureInfo.InvariantCulture, $"{batch.Id:D}#{line.LineNumber}");
            var reason = Truncate($"Açılış kredi limiti dosyası {batch.FileName}, satır {line.LineNumber}"
                + (line.Note is { } note ? ": " + note : ""), 500);
            var record = FinancePartyCreditLimitService.NewApprovedTerms(context, line.PartyId, line.CompanyAccountId, terms,
                FinancePartyWorkingTermsStore.SourceOpeningBatch, reference, reason, revisions[line.CompanyAccountId].Revision, now,
                Derive(batch.Id, "working-terms", line.LineNumber));
            dbContext.PartyWorkingTerms.Add(record);
            live.Remove(effective!);
            live.Remove(pending!);
            live.Add(record);
            var approval = JsonSerializer.Serialize(new
            {
                rule = "YOL-D76", decision = "Sinan 22.12.2026", approvedBy = context.ActorId, preparedBy = batch.SubmittedBy,
                batchId = batch.Id, lineNumber = line.LineNumber, partyCodeAsWritten = line.PartyCodeAsWritten,
                workingTerms = line.WorkingTerms, determinedBy = line.DeterminedBy, note = line.Note,
                contentSha256 = batch.ContentSha256, fileName = batch.FileName,
            }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            Audit(scope, context, metadata, "Finance.PartyWorkingTerms", record.Id, "finance.working-terms.opening-batch-applied.v1",
                "Set", null, record.Version, before, FinancePartyCreditLimitService.TermsRecordAudit(record), approval,
                Truncate($"Çalışma şekli ({line.WorkingTerms}) — {reason}", 1000));
        }

        return [];
    }

    /// <summary>The batch's progress, derived and never stored: recorded lines and, for an approved batch, excluded lines.</summary>
    private async Task<(int Applied, int Excluded)> ProgressAsync(FinanceCreditLimitOpeningBatchRow row, CancellationToken cancellationToken)
    {
        // An applied line is released with its limit, so a recorded limit (not the flag) tells applied from excluded.
        var applied = await dbContext.CreditLimitOpeningBatchLines.AsNoTracking()
            .Where(line => line.BatchId == row.Id && dbContext.PartyCreditLimits.Any(limit => limit.Id == line.LimitId))
            .CountAsync(cancellationToken);
        var excluded = row.Status != BatchApproved ? 0 : await dbContext.CreditLimitOpeningBatchLines.AsNoTracking()
            .Where(line => line.BatchId == row.Id && line.Released && !line.IsZero
                && !dbContext.PartyCreditLimits.Any(limit => limit.Id == line.LimitId)).CountAsync(cancellationToken);
        return (applied, excluded);
    }

    private static FinanceCreditLimitOpeningBatchViewV1 View(FinanceCreditLimitOpeningBatchRow row,
        IReadOnlyList<FinanceCreditLimitOpeningBatchLineRow> lines, int applied, int excluded) => new FinanceCreditLimitOpeningBatchViewV1(row.Id,
        row.Status switch
        {
            BatchSubmitted => FinanceCreditLimitOpeningBatchStatusesV1.Submitted,
            BatchApproved => FinanceCreditLimitOpeningBatchStatusesV1.Approved,
            BatchRejected => FinanceCreditLimitOpeningBatchStatusesV1.Rejected,
            _ => throw new FinanceCreditLimitOpeningBatchException(503, FinanceCreditLimitOpeningBatchCodesV1.OwnerUnavailable),
        },
        row.FileName, row.ContentSha256, row.LineCount, ZeroLines(lines), row.WarningCount,
        Totals(lines.Where(line => !line.IsZero).Select(line => (line.CurrencyCode, line.AmountText))), row.SubmittedBy, row.SubmittedAtUtc, row.DecidedBy,
        row.DecidedAtUtc, row.DecisionReason, row.Version, applied, excluded, row.ApplyFailureCode);

    private static int ZeroLines(IReadOnlyList<FinanceCreditLimitOpeningBatchLineRow> lines) => lines.Count(line => line.IsZero);

    private void AddCommand(Scope scope, FinanceContext context, string command, string keyHash, string payloadHash, Guid batchId,
        FinanceCreditLimitOpeningBatchViewV1 view) =>
        dbContext.CreditLimitOpeningBatchCommands.Add(new FinanceCreditLimitOpeningBatchCommandRow
        {
            CompanyId = scope.CompanyId, CommandName = command, IdempotencyKeyHash = keyHash, ActorId = scope.ActorId,
            PayloadHash = payloadHash, BatchId = batchId, ResultJson = Serialize(view), CorrelationId = context.CorrelationId.Trim(),
            RecordedAtUtc = timeProvider.GetUtcNow(),
        });

    private void AuditBatch(Scope scope, FinanceContext context, CommandMetadata metadata, Guid batchId, string eventType,
        string operation, long? versionBefore, long? versionAfter, string before, FinanceCreditLimitOpeningBatchViewV1 after,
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

    private static object? AuditObject(PartyCreditLimitRow? row) => row is null ? null : new
    {
        id = row.Id, partyId = row.PartyId, companyAccountId = row.CompanyAccountId, kind = row.Kind, currencyId = row.CurrencyId,
        amount = row.AmountText, status = row.Status, isDirect = row.IsDirect, accountRevision = row.AccountRevision,
        version = row.Version,
    };

    private static string Serialize(FinanceCreditLimitOpeningBatchViewV1 view) => JsonSerializer.Serialize(view, Json);

    private static string KeyHash(string key) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    private static string PayloadHash<T>(T payload) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, Json))));

    private static bool IsConflict(DbUpdateException exception) =>
        exception is DbUpdateConcurrencyException || exception.InnerException is SqlException { Number: 2601 or 2627 };

    private sealed record StoredAnswer(FinanceCreditLimitOpeningBatchViewV1 View, bool Replayed, string? CorrelationId);

    private sealed record AccountLimitState(PartyCreditLimitRow? Effective, bool HasPending, long Revision);
}

/// <summary>RFC 4180 CSV in UTF-8 (BOM allowed) for the Finance opening templates; null when the bytes are not such a file.</summary>
internal static class FinanceOpeningCsv
{
    public static IReadOnlyList<IReadOnlyList<string>>? Parse(byte[] content) => Parse(content, out _);

    /// <param name="content">The file's bytes.</param>
    /// <param name="lineNumbers">The line of the file each row starts on; an empty line is no row but is counted.</param>
    public static IReadOnlyList<IReadOnlyList<string>>? Parse(byte[] content, out IReadOnlyList<int> lineNumbers)
    {
        var numbers = new List<int>();
        lineNumbers = numbers;
        string text;
        try
        {
            text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(content);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }

        if (text.Length > 0 && text[0] == '﻿') text = text[1..];
        var rows = new List<IReadOnlyList<string>>();
        var cells = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        var line = 1;
        var rowLine = 1;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (character == '\n' || (character == '\r' && !(index + 1 < text.Length && text[index + 1] == '\n'))) line++;
            if (quoted)
            {
                if (character == '"' && index + 1 < text.Length && text[index + 1] == '"') { cell.Append('"'); index++; }
                else if (character == '"') quoted = false;
                else cell.Append(character);
                continue;
            }

            switch (character)
            {
                case '"' when cell.Length == 0:
                    quoted = true;
                    break;
                case ',':
                    cells.Add(cell.ToString()); cell.Clear();
                    break;
                case '\r' when index + 1 < text.Length && text[index + 1] == '\n':
                    break;
                case '\r' or '\n':
                    cells.Add(cell.ToString()); cell.Clear();
                    AddRow();
                    cells = [];
                    rowLine = line;
                    break;
                default:
                    cell.Append(character);
                    break;
            }
        }

        if (quoted) return null;
        if (cell.Length > 0 || cells.Count > 0)
        {
            cells.Add(cell.ToString());
            AddRow();
        }

        return rows;

        void AddRow()
        {
            if (cells.Count == 1 && cells[0].Length == 0) return;
            rows.Add(cells);
            numbers.Add(rowLine);
        }
    }
}
