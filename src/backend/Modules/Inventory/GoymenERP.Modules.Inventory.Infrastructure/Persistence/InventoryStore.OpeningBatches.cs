using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>A validated opening batch ready to be stored (P2-b); every identity is already derived.</summary>
internal sealed record InventoryOpeningBatchDraft(Guid BatchId, string FileName, string ContentSha256, DateOnly CountedOn,
    decimal TotalKg, IReadOnlyList<InventoryOpeningBatchLineRow> Lines);

/// <summary>
/// A stored command's answer: the batch view, whether it replays an earlier answer of the same key and payload, and that
/// answer's original correlation (the route writes <c>Idempotency-Replayed</c> and <c>Idempotency-Original-Correlation-Id</c>).
/// </summary>
internal sealed record InventoryOpeningBatchStoreAnswer(InventoryOpeningBatchViewV1 View, bool Replayed, string? OriginalCorrelationId);

/// <summary>
/// P2-b (YOL-D51, DEC-MIG-001): the opening batch's own rows. Submit writes the batch, its lines, the command record and
/// one audit event in one transaction; the decision changes only the batch's status under its version and writes its
/// command record and audit event. A rejection releases the batch's lines (they stop holding their source records and
/// label codes) so the corrected file can be loaded; an approval whose application stopped is continued by an approve
/// decision at the approved version, by any approver but the submitter. The same Idempotency-Key and payload replays the
/// first answer (ADR-011); another payload or actor is <c>idempotency_conflict</c>. Nothing is deleted.
/// </summary>
public sealed partial class InventoryStore
{
    internal const string SubmitOpeningBatchCommand = "inventory.opening-batch.submit";
    internal const string DecideOpeningBatchCommand = "inventory.opening-batch.decide";
    internal const string ExcludeOpeningBatchLinesCommand = "inventory.opening-batch.exclude-lines";
    private const string OpeningBatchEntityType = "Inventory.OpeningBatch";
    private const int BatchSubmitted = 1, BatchApproved = 2, BatchRejected = 3;

    /// <summary>YOL-D151: the stored status of an approved opening batch (its live lines name the Mikro stock code).</summary>
    internal const int OpeningBatchApprovedStatus = BatchApproved;

    /// <summary>
    /// ADR-011 before any validation: the stored answer of this key for the same file, name, date and batch, or none. Another
    /// payload or actor under the key is <c>idempotency_conflict</c>.
    /// </summary>
    internal async Task<InventoryOpeningBatchStoreAnswer?> FindSubmittedOpeningBatchReplayAsync(Guid batchId, string contentSha256,
        DateOnly countedOn, string fileName, InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence,
        CancellationToken cancellationToken)
    {
        RequireMetadata(metadata);
        RequireResolvedCompany();
        return await FindOpeningBatchReplayAsync(SubmitOpeningBatchCommand, GenealogyHash(metadata.IdempotencyKey.Trim()),
            GenealogyPayloadHash(new { BatchId = batchId, ContentSha256 = contentSha256, CountedOn = countedOn, FileName = fileName }),
            metadata.ActorId, freshAuthorityFence, cancellationToken);
    }

    internal async Task<InventoryOpeningBatchStoreAnswer> SubmitOpeningBatchAsync(InventoryOpeningBatchDraft draft,
        InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        RequireMetadata(metadata);
        RequireResolvedCompany();
        var companyId = companyContext.CompanyId;
        var keyHash = GenealogyHash(metadata.IdempotencyKey.Trim());
        var payloadHash = GenealogyPayloadHash(new { draft.BatchId, draft.ContentSha256, draft.CountedOn, draft.FileName });
        if (await FindOpeningBatchReplayAsync(SubmitOpeningBatchCommand, keyHash, payloadHash, metadata.ActorId,
                freshAuthorityFence, cancellationToken) is { } replay)
            return replay;
        if (await dbContext.OpeningBatches.AsNoTracking().AnyAsync(row => row.Id == draft.BatchId, cancellationToken))
        {
            await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
            throw new InventoryOpeningBatchException(409, InventoryOpeningBatchCodesV1.SourceAlreadyLoaded);
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var row = new InventoryOpeningBatchRow
            {
                CompanyId = companyId, Id = draft.BatchId, Status = BatchSubmitted, FileName = draft.FileName,
                ContentSha256 = draft.ContentSha256, LineCount = draft.Lines.Count, TotalKg = draft.TotalKg,
                CountedOn = draft.CountedOn, SubmittedBy = metadata.ActorId.Trim(), SubmittedAtUtc = timeProvider.GetUtcNow(),
                Version = 1, CorrelationId = metadata.CorrelationId.Trim(),
            };
            dbContext.OpeningBatches.Add(row);
            foreach (var line in draft.Lines) dbContext.OpeningBatchLines.Add(line);
            var view = OpeningBatchView(row, appliedPieces: 0, excludedPieces: 0);
            dbContext.Commands.Add(OpeningBatchCommandRow(SubmitOpeningBatchCommand, companyId, keyHash, payloadHash, metadata, row.Id, view));
            Audit(metadata, companyId, OpeningBatchEntityType, row.Id, "inventory.opening-batch.submitted.v1", "Submit",
                versionBefore: null, versionAfter: 1, before: "{}", after: JsonSerializer.Serialize(view, Json),
                $"Açılış sayımı dosyası {row.FileName} ({row.LineCount} etiket)");
            await dbContext.SaveChangesAsync(cancellationToken);
            await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new(view, Replayed: false, OriginalCorrelationId: null);
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException || IsUniqueConstraintViolation(exception))
        {
            await transaction.RollbackAsync(CancellationToken.None);
            dbContext.ChangeTracker.Clear();
            if (await FindOpeningBatchReplayAsync(SubmitOpeningBatchCommand, keyHash, payloadHash, metadata.ActorId,
                    freshAuthorityFence, cancellationToken) is { } winner)
                return winner;
            throw new InventoryOpeningBatchException(409, InventoryOpeningBatchCodesV1.SourceAlreadyLoaded, innerException: exception);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    internal async Task<(InventoryOpeningBatchStoreAnswer Answer, IReadOnlyList<InventoryOpeningBatchLineRow> Lines)> DecideOpeningBatchAsync(
        Guid batchId, DecideInventoryOpeningBatchV1 request, InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequireMetadata(metadata);
        RequireResolvedCompany();
        var companyId = companyContext.CompanyId;
        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (!request.Approve && reason is null || reason?.Length > 1000)
            throw new InventoryOpeningBatchException(400, InventoryOpeningBatchCodesV1.ReasonRequired);
        var keyHash = GenealogyHash(metadata.IdempotencyKey.Trim());
        var payloadHash = GenealogyPayloadHash(new { batchId, request.Approve, request.ExpectedVersion, request.ContentSha256, reason });
        if (await FindOpeningBatchReplayAsync(DecideOpeningBatchCommand, keyHash, payloadHash, metadata.ActorId,
                freshAuthorityFence, cancellationToken) is { } replay)
            return (replay, replay.View.Status == InventoryOpeningBatchStatusesV1.Approved ? await LinesAsync(batchId, cancellationToken) : []);

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var row = await dbContext.OpeningBatches.SingleOrDefaultAsync(batch => batch.Id == batchId, cancellationToken)
                ?? throw new InventoryOpeningBatchException(404, InventoryOpeningBatchCodesV1.NotFound);
            // An approved batch whose application stopped is continued by an approve decision at its approved version.
            var continues = row.Status == BatchApproved && request.Approve;
            if (row.Status != BatchSubmitted && !continues)
                throw new InventoryOpeningBatchException(409, InventoryOpeningBatchCodesV1.AlreadyDecided);
            if (row.Version != request.ExpectedVersion) throw new InventoryOpeningBatchException(409, InventoryOpeningBatchCodesV1.VersionConflict);
            if (!string.Equals(row.ContentSha256, request.ContentSha256, StringComparison.Ordinal))
                throw new InventoryOpeningBatchException(409, InventoryOpeningBatchCodesV1.HashMismatch);
            // YOL-D51 / FNS-D23: the preparer never decides their own file (the schema enforces it too).
            if (string.Equals(row.SubmittedBy, metadata.ActorId.Trim(), StringComparison.Ordinal))
                throw new InventoryOpeningBatchException(409, InventoryOpeningBatchCodesV1.SelfDecision);
            var (appliedBefore, excludedBefore) = await OpeningProgressAsync(row, cancellationToken);
            var before = JsonSerializer.Serialize(OpeningBatchView(row, appliedBefore, excludedBefore), Json);
            if (continues)
            {
                // No state change: the key is recorded so its replay continues the same application, and the audit names
                // who continued it.
                var current = OpeningBatchView(row, appliedBefore, excludedBefore);
                dbContext.Commands.Add(OpeningBatchCommandRow(DecideOpeningBatchCommand, companyId, keyHash, payloadHash, metadata, row.Id, current));
                Audit(metadata, companyId, OpeningBatchEntityType, row.Id, "inventory.opening-batch.apply-continued.v1", "Approve",
                    versionBefore: row.Version, versionAfter: row.Version, before, before,
                    $"Açılış sayımı dosyasının uygulaması sürdürüldü ({appliedBefore}/{row.LineCount - excludedBefore} etiket kayıtlı)");
                await dbContext.SaveChangesAsync(cancellationToken);
                await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return (new(current, Replayed: false, OriginalCorrelationId: null), await LinesAsync(batchId, cancellationToken));
            }

            row.Status = request.Approve ? BatchApproved : BatchRejected;
            row.DecidedBy = metadata.ActorId.Trim();
            row.DecidedAtUtc = timeProvider.GetUtcNow();
            row.DecisionReason = reason;
            row.Version = checked(row.Version + 1);
            if (!request.Approve)
            {
                // Design "Ortak akış" step 2: the rejected file's lines release their source records and label codes.
                foreach (var line in await dbContext.OpeningBatchLines.Where(line => line.BatchId == batchId).ToListAsync(cancellationToken))
                    line.Released = true;
            }

            var view = OpeningBatchView(row, appliedPieces: 0, excludedPieces: 0);
            dbContext.Commands.Add(OpeningBatchCommandRow(DecideOpeningBatchCommand, companyId, keyHash, payloadHash, metadata, row.Id, view));
            Audit(metadata, companyId, OpeningBatchEntityType, row.Id,
                request.Approve ? "inventory.opening-batch.approved.v1" : "inventory.opening-batch.rejected.v1",
                request.Approve ? "Approve" : "Reject", versionBefore: request.ExpectedVersion, versionAfter: row.Version, before,
                JsonSerializer.Serialize(view, Json), reason ?? $"Açılış sayımı dosyası onaylandı ({row.LineCount} etiket)");
            await dbContext.SaveChangesAsync(cancellationToken);
            await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return (new(view, Replayed: false, OriginalCorrelationId: null), request.Approve ? await LinesAsync(batchId, cancellationToken) : []);
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException || IsUniqueConstraintViolation(exception))
        {
            await transaction.RollbackAsync(CancellationToken.None);
            dbContext.ChangeTracker.Clear();
            if (await FindOpeningBatchReplayAsync(DecideOpeningBatchCommand, keyHash, payloadHash, metadata.ActorId,
                    freshAuthorityFence, cancellationToken) is { } winner)
                return (winner, winner.View.Status == InventoryOpeningBatchStatusesV1.Approved ? await LinesAsync(batchId, cancellationToken) : []);
            throw new InventoryOpeningBatchException(409, InventoryOpeningBatchCodesV1.VersionConflict, innerException: exception);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    internal async Task<(InventoryOpeningBatchViewV1 View, IReadOnlyList<InventoryOpeningBatchLineRow> Lines)?> ReadOpeningBatchAsync(
        Guid batchId, bool withLines, CancellationToken cancellationToken)
    {
        RequireResolvedCompany();
        var row = await dbContext.OpeningBatches.AsNoTracking().SingleOrDefaultAsync(batch => batch.Id == batchId, cancellationToken);
        if (row is null) return null;
        var (applied, excluded) = await OpeningProgressAsync(row, cancellationToken);
        return (OpeningBatchView(row, applied, excluded), withLines ? await LinesAsync(batchId, cancellationToken) : []);
    }

    /// <summary>The opening counts of these derived ids that the core already recorded (an applied location).</summary>
    internal async Task<IReadOnlySet<Guid>> ReadRecordedOpeningCountIdsAsync(IReadOnlyCollection<Guid> countIds,
        CancellationToken cancellationToken)
    {
        RequireResolvedCompany();
        return countIds.Count == 0 ? new HashSet<Guid>() : (await dbContext.OpeningCounts.AsNoTracking()
            .Where(count => countIds.Contains(count.Id)).Select(count => count.Id).ToListAsync(cancellationToken)).ToHashSet();
    }

    /// <summary>
    /// Records how applying an approved batch ended: the core's refusal code when it stopped, or none when it completed.
    /// Only an approved batch carries one (the schema's state check enforces it). Each change writes one audit event naming
    /// the code before and after; an unchanged outcome writes nothing. The record is advisory: an exclusion that moved the
    /// batch meanwhile (YOL-D55) leaves it to that exclusion's own run.
    /// </summary>
    internal async Task RecordOpeningBatchApplyOutcomeAsync(Guid batchId, string? failureCode, InventoryCommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        RequireMetadata(metadata);
        RequireResolvedCompany();
        // The decision or a count's fence may have left the row tracked at an older version: read it afresh.
        foreach (var tracked in dbContext.ChangeTracker.Entries<InventoryOpeningBatchRow>().ToArray()) tracked.State = EntityState.Detached;
        var row = await dbContext.OpeningBatches.SingleOrDefaultAsync(batch => batch.Id == batchId, cancellationToken)
            ?? throw new InventoryOpeningBatchException(404, InventoryOpeningBatchCodesV1.NotFound);
        if (row.Status != BatchApproved || string.Equals(row.ApplyFailureCode, failureCode, StringComparison.Ordinal))
        {
            dbContext.ChangeTracker.Clear();
            return;
        }

        var (applied, excluded) = await OpeningProgressAsync(row, cancellationToken);
        var before = JsonSerializer.Serialize(OpeningBatchView(row, applied, excluded), Json);
        row.ApplyFailureCode = failureCode;
        Audit(metadata, companyContext.CompanyId, OpeningBatchEntityType, row.Id,
            failureCode is null ? "inventory.opening-batch.apply-completed.v1" : "inventory.opening-batch.apply-stopped.v1", "Apply",
            versionBefore: row.Version, versionAfter: row.Version, before,
            JsonSerializer.Serialize(OpeningBatchView(row, applied, excluded), Json),
            failureCode is null
                ? $"Açılış sayımı dosyasının uygulaması tamamlandı ({applied}/{row.LineCount - excluded} etiket kayıtlı)"
                : $"Açılış sayımı dosyasının uygulaması durdu: {failureCode} ({applied}/{row.LineCount - excluded} etiket kayıtlı)");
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

    /// <summary>The label codes a label of the company already holds (the approval's re-validation).</summary>
    internal async Task<IReadOnlySet<string>> ReadTakenLabelCodesAsync(IReadOnlyCollection<string> labelCodes,
        CancellationToken cancellationToken) =>
        new HashSet<string>((await ReadLabelCodeHoldersAsync(labelCodes, cancellationToken)).Keys, StringComparer.OrdinalIgnoreCase);

    /// <summary>The company's labels holding these codes, by code (YOL-D55: the approver opens the conflicting label).</summary>
    internal async Task<IReadOnlyDictionary<string, Guid>> ReadLabelCodeHoldersAsync(IReadOnlyCollection<string> labelCodes,
        CancellationToken cancellationToken)
    {
        RequireResolvedCompany();
        var holders = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        if (labelCodes.Count == 0) return holders;
        foreach (var label in await dbContext.Labels.AsNoTracking().Where(row => labelCodes.Contains(row.Code))
                     .Select(row => new { row.Code, row.Id }).ToListAsync(cancellationToken))
            holders.TryAdd(label.Code, label.Id);
        return holders;
    }

    /// <summary>
    /// YOL-D55: the pending lines of a batch (not excluded, their opening count not recorded), in line order.
    /// </summary>
    internal async Task<IReadOnlyList<InventoryOpeningBatchLineRow>> ReadPendingOpeningBatchLinesAsync(Guid batchId,
        CancellationToken cancellationToken)
    {
        RequireResolvedCompany();
        return await dbContext.OpeningBatchLines.AsNoTracking()
            .Where(line => line.BatchId == batchId && !line.Released && !dbContext.OpeningCounts.Any(count => count.Id == line.CountId))
            .OrderBy(line => line.LineNumber).ToListAsync(cancellationToken);
    }

    /// <summary>
    /// YOL-D55: an exclusion's stored answer under its key and payload, read before the caller re-checks the lines (ADR-011:
    /// a replay answers before any validation, so lines its first answer released never refuse their own replay). The
    /// payload is validated as <see cref="ExcludeOpeningBatchLinesAsync"/> does (400).
    /// </summary>
    internal async Task<(InventoryOpeningBatchStoreAnswer Answer, IReadOnlyList<InventoryOpeningBatchLineRow> Lines)?> FindOpeningBatchExclusionReplayAsync(
        Guid batchId, ExcludeInventoryOpeningBatchLinesV1 request, InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken)
    {
        RequireMetadata(metadata);
        RequireResolvedCompany();
        var (keyHash, payloadHash, _, _) = ExclusionKey(batchId, request, metadata);
        return await FindOpeningBatchReplayAsync(ExcludeOpeningBatchLinesCommand, keyHash, payloadHash, metadata.ActorId,
                freshAuthorityFence, cancellationToken) is { } replay
            ? (replay, await LinesAsync(batchId, cancellationToken))
            : null;
    }

    /// <summary>
    /// YOL-D55 (Sinan 7357891411): an approver, never the submitter, excludes blocked pending lines of an approved batch whose
    /// application has not completed, with a reason, at the version and hash shown. <paramref name="blocked"/> are the pending
    /// lines the caller's re-check found blocked now; a named pending line outside it is refused (<c>line_not_blocked</c>).
    /// The batch row is written first (its version moves), so the exclusion holds the batch's lock before it reads which
    /// lines are pending: an opening count of this batch being recorded at that moment (which writes the batch row in its own
    /// save, see <see cref="StageOpeningBatchCountFenceAsync"/>) commits first and its lines read as recorded, or it fails on
    /// the moved version and records nothing. The lines are released (they stop holding their source records and label
    /// codes, so a corrected file carries them again), and the command record and one audit event naming the lines and the
    /// reason are written in the same transaction. The same key and payload replays the first answer; the remaining lines
    /// come back for the caller to apply.
    /// </summary>
    internal async Task<(InventoryOpeningBatchStoreAnswer Answer, IReadOnlyList<InventoryOpeningBatchLineRow> Lines)> ExcludeOpeningBatchLinesAsync(
        Guid batchId, ExcludeInventoryOpeningBatchLinesV1 request, IReadOnlySet<int> blocked, InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(blocked);
        RequireMetadata(metadata);
        RequireResolvedCompany();
        var companyId = companyContext.CompanyId;
        var (keyHash, payloadHash, ordered, reason) = ExclusionKey(batchId, request, metadata);
        if (await FindOpeningBatchReplayAsync(ExcludeOpeningBatchLinesCommand, keyHash, payloadHash, metadata.ActorId,
                freshAuthorityFence, cancellationToken) is { } replay)
            return (replay, await LinesAsync(batchId, cancellationToken));

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var row = await dbContext.OpeningBatches.SingleOrDefaultAsync(batch => batch.Id == batchId, cancellationToken)
                ?? throw new InventoryOpeningBatchException(404, InventoryOpeningBatchCodesV1.NotFound);
            if (row.Status != BatchApproved) throw new InventoryOpeningBatchException(409, InventoryOpeningBatchCodesV1.NotIncomplete);
            if (row.Version != request.ExpectedVersion) throw new InventoryOpeningBatchException(409, InventoryOpeningBatchCodesV1.VersionConflict);
            if (!string.Equals(row.ContentSha256, request.ContentSha256, StringComparison.Ordinal))
                throw new InventoryOpeningBatchException(409, InventoryOpeningBatchCodesV1.HashMismatch);
            // FNS-D23: the preparer never decides what their own file records.
            if (string.Equals(row.SubmittedBy, metadata.ActorId.Trim(), StringComparison.Ordinal))
                throw new InventoryOpeningBatchException(409, InventoryOpeningBatchCodesV1.SelfDecision);
            // The batch's lock first (a concurrent count or exclusion of this batch fails on the version or waits): every read
            // below starts after it, so it sees each count of this batch that committed before.
            row.Version = checked(row.Version + 1);
            await dbContext.SaveChangesAsync(cancellationToken);
            var (appliedBefore, excludedBefore) = await OpeningProgressAsync(row, cancellationToken);
            if (appliedBefore + excludedBefore >= row.LineCount)
                throw new InventoryOpeningBatchException(409, InventoryOpeningBatchCodesV1.NotIncomplete);
            var pending = await dbContext.OpeningBatchLines
                .Where(line => line.BatchId == batchId && !line.Released && !dbContext.OpeningCounts.Any(count => count.Id == line.CountId))
                .ToDictionaryAsync(line => line.LineNumber, cancellationToken);
            var invalid = ordered
                .Select(number => (number, code: !pending.ContainsKey(number) ? InventoryOpeningBatchCodesV1.LineNotPending
                    : !blocked.Contains(number) ? InventoryOpeningBatchCodesV1.LineNotBlocked : null))
                .Where(item => item.code is not null).ToArray();
            if (invalid.Length > 0)
                throw new InventoryOpeningBatchException(422, InventoryOpeningBatchCodesV1.LinesInvalid,
                    [.. invalid.Select(item => new InventoryOpeningBatchIssueV1(item.number, "lineNumbers", item.code!))]);
            var before = JsonSerializer.Serialize(OpeningBatchView(row, appliedBefore, excludedBefore) with { Version = request.ExpectedVersion }, Json);
            foreach (var number in ordered) pending[number].Released = true;
            var view = OpeningBatchView(row, appliedBefore, excludedBefore + ordered.Length);
            dbContext.Commands.Add(OpeningBatchCommandRow(ExcludeOpeningBatchLinesCommand, companyId, keyHash, payloadHash, metadata, row.Id, view));
            Audit(metadata, companyId, OpeningBatchEntityType, row.Id, "inventory.opening-batch.lines-excluded.v1", "Exclude",
                versionBefore: request.ExpectedVersion, versionAfter: row.Version, before, JsonSerializer.Serialize(view, Json),
                ExclusionAuditReason(ordered, reason));
            await dbContext.SaveChangesAsync(cancellationToken);
            await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return (new(view, Replayed: false, OriginalCorrelationId: null), await LinesAsync(batchId, cancellationToken));
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException || IsUniqueConstraintViolation(exception))
        {
            await transaction.RollbackAsync(CancellationToken.None);
            dbContext.ChangeTracker.Clear();
            if (await FindOpeningBatchReplayAsync(ExcludeOpeningBatchLinesCommand, keyHash, payloadHash, metadata.ActorId,
                    freshAuthorityFence, cancellationToken) is { } winner)
                return (winner, await LinesAsync(batchId, cancellationToken));
            throw new InventoryOpeningBatchException(409, InventoryOpeningBatchCodesV1.VersionConflict, innerException: exception);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>The lines of one location's count of a batch that are not excluded (what that count records now), in line order.</summary>
    internal async Task<IReadOnlyList<InventoryOpeningBatchLineRow>> ReadOpeningBatchCountLinesAsync(Guid batchId, Guid countId,
        CancellationToken cancellationToken)
    {
        RequireResolvedCompany();
        return await dbContext.OpeningBatchLines.AsNoTracking()
            .Where(line => line.BatchId == batchId && line.CountId == countId && !line.Released)
            .OrderBy(line => line.LineNumber).ToListAsync(cancellationToken);
    }

    /// <summary>
    /// YOL-D55 race fence for one count of an approved batch, staged in the opening-count core's own save: the batch row is
    /// read at its current version and then the count's lines; unless exactly <paramref name="lineNumbers"/> are the count's
    /// lines that are not excluded, the count is refused (<see cref="InventoryStoreCodes.ConcurrentChange"/>, nothing
    /// recorded; the caller reads the lines again). Otherwise the batch row joins the core's save unchanged under that
    /// version (its concurrency check and lock): an exclusion that commits before that save moves the version and the count
    /// fails, and one that starts after it waits for the save and then reads the count as recorded
    /// (<see cref="ExcludeOpeningBatchLinesAsync"/>). The core's tracker keeps the row only until its save or its refusal.
    /// </summary>
    internal async Task StageOpeningBatchCountFenceAsync(Guid batchId, Guid countId, IReadOnlyCollection<int> lineNumbers,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lineNumbers);
        RequireResolvedCompany();
        // A row an earlier count of this run left tracked would answer with its old version: read it afresh.
        foreach (var tracked in dbContext.ChangeTracker.Entries<InventoryOpeningBatchRow>().ToArray()) tracked.State = EntityState.Detached;
        // The version first, then the lines: an exclusion committing between the two reads is seen in the lines.
        var row = await dbContext.OpeningBatches.SingleOrDefaultAsync(batch => batch.Id == batchId, cancellationToken);
        var current = row is null ? [] : await dbContext.OpeningBatchLines.AsNoTracking()
            .Where(line => line.BatchId == batchId && line.CountId == countId && !line.Released)
            .Select(line => line.LineNumber).ToListAsync(cancellationToken);
        if (row is not { Status: BatchApproved } || !current.Order().SequenceEqual(lineNumbers.Order()))
        {
            if (row is not null) dbContext.Entry(row).State = EntityState.Detached;
            throw Refused(InventoryStoreCodes.ConcurrentChange,
                "Açılış sayımı dosyasının bu lokasyondaki satırları değişti; sayım kaydedilmedi, satırlar yeniden okunur.");
        }

        dbContext.Entry(row).Property(batch => batch.Version).IsModified = true;
    }

    /// <summary>
    /// The approver's queue: the company's batches still waiting for a decision and the approved ones whose application has
    /// not completed, newest first, at most <paramref name="take"/>.
    /// </summary>
    internal async Task<IReadOnlyList<InventoryOpeningBatchViewV1>> ListOpenOpeningBatchesAsync(int take,
        CancellationToken cancellationToken)
    {
        RequireResolvedCompany();
        var rows = await dbContext.OpeningBatches.AsNoTracking()
            .Where(batch => batch.Status == BatchSubmitted || batch.Status == BatchApproved)
            .OrderByDescending(batch => batch.SubmittedAtUtc).ThenBy(batch => batch.Id).ToListAsync(cancellationToken);
        var open = new List<InventoryOpeningBatchViewV1>();
        foreach (var row in rows)
        {
            var (applied, excluded) = await OpeningProgressAsync(row, cancellationToken);
            if (row.Status == BatchApproved && applied + excluded >= row.LineCount) continue;
            open.Add(OpeningBatchView(row, applied, excluded));
            if (open.Count == take) break;
        }

        return open;
    }

    /// <summary>
    /// DEC-MIG-001 preview reads: the (system, id) pairs of these source ids a waiting or approved batch of the company holds,
    /// and the label codes a label or such a batch already holds (a rejected batch's released lines hold neither).
    /// </summary>
    internal async Task<(IReadOnlySet<(string SourceSystem, string SourceId)> Loaded, IReadOnlySet<string> TakenLabelCodes)>
        ReadOpeningBatchConflictsAsync(IReadOnlyCollection<string> sourceIds, IReadOnlyCollection<string> labelCodes,
            CancellationToken cancellationToken)
    {
        RequireResolvedCompany();
        var loaded = sourceIds.Count == 0 ? [] : (await dbContext.OpeningBatchLines.AsNoTracking()
                .Where(row => !row.Released && sourceIds.Contains(row.SourceId)).Select(row => new { row.SourceSystem, row.SourceId })
                .ToListAsync(cancellationToken))
            .Select(row => (row.SourceSystem, row.SourceId)).ToHashSet();
        var taken = new HashSet<string>(await ReadTakenLabelCodesAsync(labelCodes, cancellationToken), StringComparer.OrdinalIgnoreCase);
        if (labelCodes.Count > 0)
            taken.UnionWith(await dbContext.OpeningBatchLines.AsNoTracking()
                .Where(row => !row.Released && labelCodes.Contains(row.LabelCode)).Select(row => row.LabelCode).ToListAsync(cancellationToken));
        return (loaded, taken);
    }

    private async Task<IReadOnlyList<InventoryOpeningBatchLineRow>> LinesAsync(Guid batchId, CancellationToken cancellationToken) =>
        await dbContext.OpeningBatchLines.AsNoTracking().Where(line => line.BatchId == batchId).OrderBy(line => line.LineNumber)
            .ToListAsync(cancellationToken);

    /// <summary>
    /// The batch's progress, derived and never stored: the lines whose opening count is recorded (an excluded line never
    /// counts, even when its location's count was recorded without it) and, for an approved batch, the excluded lines.
    /// </summary>
    private async Task<(int Applied, int Excluded)> OpeningProgressAsync(InventoryOpeningBatchRow row, CancellationToken cancellationToken)
    {
        var applied = await dbContext.OpeningBatchLines.AsNoTracking()
            .Where(line => line.BatchId == row.Id && !line.Released && dbContext.OpeningCounts.Any(count => count.Id == line.CountId))
            .CountAsync(cancellationToken);
        var excluded = row.Status != BatchApproved ? 0 : await dbContext.OpeningBatchLines.AsNoTracking()
            .Where(line => line.BatchId == row.Id && line.Released).CountAsync(cancellationToken);
        return (applied, excluded);
    }

    /// <summary>The exclusion's validated payload (400 otherwise) and its key and payload hashes.</summary>
    private static (string KeyHash, string PayloadHash, int[] Ordered, string Reason) ExclusionKey(Guid batchId,
        ExcludeInventoryOpeningBatchLinesV1 request, InventoryCommandMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (reason is null || reason.Length > 1000) throw new InventoryOpeningBatchException(400, InventoryOpeningBatchCodesV1.ReasonRequired);
        var lineNumbers = request.LineNumbers ?? [];
        if (lineNumbers.Count == 0 || lineNumbers.Distinct().Count() != lineNumbers.Count)
            throw new InventoryOpeningBatchException(400, InventoryOpeningBatchCodesV1.LinesRequired);
        var ordered = lineNumbers.Order().ToArray();
        return (GenealogyHash(metadata.IdempotencyKey.Trim()),
            GenealogyPayloadHash(new { batchId, request.ExpectedVersion, request.ContentSha256, Lines = ordered, reason }), ordered, reason);
    }

    /// <summary>The exclusion's audit reason within the audit column (1000): the line numbers, then the approver's reason.</summary>
    private static string ExclusionAuditReason(IReadOnlyList<int> lines, string reason)
    {
        var text = $"Açılış sayımı dosyasından {lines.Count} satır çıkarıldı ({string.Join(", ", lines)}): {reason}";
        return text.Length <= 1000 ? text : text[..1000];
    }

    private async Task<InventoryOpeningBatchStoreAnswer?> FindOpeningBatchReplayAsync(string command, string keyHash, string payloadHash,
        string actorId, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken)
    {
        var stored = await dbContext.Commands.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == command && row.IdempotencyKeyHash == keyHash, cancellationToken);
        await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
        if (stored is null) return null;
        if (!string.Equals(stored.PayloadHash, payloadHash, StringComparison.Ordinal)
            || !string.Equals(stored.ActorId, actorId.Trim(), StringComparison.Ordinal))
            throw new InventoryOpeningBatchException(409, InventoryOpeningCodesV1.IdempotencyConflict);
        var view = JsonSerializer.Deserialize<InventoryOpeningBatchViewV1>(stored.ResultJson, Json)
            ?? throw new InventoryOpeningBatchException(503, InventoryOpeningCodesV1.LocationUnavailable);
        return new(view, Replayed: true, OriginalCorrelationId: stored.CorrelationId);
    }

    private InventoryCommandRow OpeningBatchCommandRow(string command, Guid companyId, string keyHash, string payloadHash,
        InventoryCommandMetadata metadata, Guid targetId, InventoryOpeningBatchViewV1 view) => new()
        {
            CompanyId = companyId, CommandName = command, IdempotencyKeyHash = keyHash, ActorId = metadata.ActorId.Trim(),
            PayloadHash = payloadHash, TargetId = targetId, ResultJson = JsonSerializer.Serialize(view, Json),
            CorrelationId = metadata.CorrelationId.Trim(), RecordedAtUtc = timeProvider.GetUtcNow(),
        };

    private static InventoryOpeningBatchViewV1 OpeningBatchView(InventoryOpeningBatchRow row, int appliedPieces, int excludedPieces) => new(row.Id,
        row.Status switch
        {
            BatchSubmitted => InventoryOpeningBatchStatusesV1.Submitted,
            BatchApproved => InventoryOpeningBatchStatusesV1.Approved,
            BatchRejected => InventoryOpeningBatchStatusesV1.Rejected,
            _ => throw new InventoryOpeningBatchException(503, InventoryOpeningCodesV1.LocationUnavailable),
        },
        row.FileName, row.ContentSha256, row.CountedOn, row.LineCount, row.TotalKg.ToString("0.000", CultureInfo.InvariantCulture),
        row.SubmittedBy, row.SubmittedAtUtc, row.DecidedBy, row.DecidedAtUtc, row.DecisionReason, row.Version, appliedPieces,
        excludedPieces, row.ApplyFailureCode);
}
