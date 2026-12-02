using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>A validated opening batch ready to be stored (P2-b); every identity is already derived.</summary>
internal sealed record InventoryOpeningBatchDraft(Guid BatchId, string FileName, string ContentSha256, DateOnly CountedOn,
    decimal TotalKg, IReadOnlyList<InventoryOpeningBatchLineRow> Lines);

/// <summary>
/// P2-b (YOL-D51, DEC-MIG-001): the opening batch's own rows. Submit writes the batch, its lines, the command record and
/// one audit event in one transaction; the decision changes only the batch's status under its version and writes its
/// command record and audit event. The same Idempotency-Key and payload replays the first answer (ADR-011); another
/// payload or actor is <c>idempotency_conflict</c>. Nothing is deleted.
/// </summary>
public sealed partial class InventoryStore
{
    internal const string SubmitOpeningBatchCommand = "inventory.opening-batch.submit";
    internal const string DecideOpeningBatchCommand = "inventory.opening-batch.decide";
    private const string OpeningBatchEntityType = "Inventory.OpeningBatch";
    private const int BatchSubmitted = 1, BatchApproved = 2, BatchRejected = 3;

    internal async Task<InventoryOpeningBatchViewV1> SubmitOpeningBatchAsync(InventoryOpeningBatchDraft draft,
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
            var view = OpeningBatchView(row);
            dbContext.Commands.Add(OpeningBatchCommandRow(SubmitOpeningBatchCommand, companyId, keyHash, payloadHash, metadata, row.Id, view));
            Audit(metadata, companyId, OpeningBatchEntityType, row.Id, "inventory.opening-batch.submitted.v1", "Submit",
                versionBefore: null, versionAfter: 1, before: "{}", after: JsonSerializer.Serialize(view, Json),
                $"Açılış sayımı dosyası {row.FileName} ({row.LineCount} etiket)");
            await dbContext.SaveChangesAsync(cancellationToken);
            await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return view;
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

    internal async Task<(InventoryOpeningBatchViewV1 View, IReadOnlyList<InventoryOpeningBatchLineRow> Lines)> DecideOpeningBatchAsync(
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
            return (replay, replay.Status == InventoryOpeningBatchStatusesV1.Approved ? await LinesAsync(batchId, cancellationToken) : []);

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var row = await dbContext.OpeningBatches.SingleOrDefaultAsync(batch => batch.Id == batchId, cancellationToken)
                ?? throw new InventoryOpeningBatchException(404, InventoryOpeningBatchCodesV1.NotFound);
            if (row.Status != BatchSubmitted) throw new InventoryOpeningBatchException(409, InventoryOpeningBatchCodesV1.AlreadyDecided);
            if (row.Version != request.ExpectedVersion) throw new InventoryOpeningBatchException(409, InventoryOpeningBatchCodesV1.VersionConflict);
            if (!string.Equals(row.ContentSha256, request.ContentSha256, StringComparison.Ordinal))
                throw new InventoryOpeningBatchException(409, InventoryOpeningBatchCodesV1.HashMismatch);
            // YOL-D51 / FNS-D23: the preparer never decides their own file (the schema enforces it too).
            if (string.Equals(row.SubmittedBy, metadata.ActorId.Trim(), StringComparison.Ordinal))
                throw new InventoryOpeningBatchException(403, InventoryOpeningBatchCodesV1.SelfDecision);
            var before = JsonSerializer.Serialize(OpeningBatchView(row), Json);
            row.Status = request.Approve ? BatchApproved : BatchRejected;
            row.DecidedBy = metadata.ActorId.Trim();
            row.DecidedAtUtc = timeProvider.GetUtcNow();
            row.DecisionReason = reason;
            row.Version = checked(row.Version + 1);
            var view = OpeningBatchView(row);
            dbContext.Commands.Add(OpeningBatchCommandRow(DecideOpeningBatchCommand, companyId, keyHash, payloadHash, metadata, row.Id, view));
            Audit(metadata, companyId, OpeningBatchEntityType, row.Id,
                request.Approve ? "inventory.opening-batch.approved.v1" : "inventory.opening-batch.rejected.v1",
                request.Approve ? "Approve" : "Reject", versionBefore: request.ExpectedVersion, versionAfter: row.Version, before,
                JsonSerializer.Serialize(view, Json), reason ?? $"Açılış sayımı dosyası onaylandı ({row.LineCount} etiket)");
            await dbContext.SaveChangesAsync(cancellationToken);
            await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return (view, request.Approve ? await LinesAsync(batchId, cancellationToken) : []);
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException || IsUniqueConstraintViolation(exception))
        {
            await transaction.RollbackAsync(CancellationToken.None);
            dbContext.ChangeTracker.Clear();
            if (await FindOpeningBatchReplayAsync(DecideOpeningBatchCommand, keyHash, payloadHash, metadata.ActorId,
                    freshAuthorityFence, cancellationToken) is { } winner)
                return (winner, winner.Status == InventoryOpeningBatchStatusesV1.Approved ? await LinesAsync(batchId, cancellationToken) : []);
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
        return (OpeningBatchView(row), withLines ? await LinesAsync(batchId, cancellationToken) : []);
    }

    /// <summary>The approver's queue: the company's batches still waiting for a decision, newest first, at most <paramref name="take"/>.</summary>
    internal async Task<IReadOnlyList<InventoryOpeningBatchViewV1>> ListSubmittedOpeningBatchesAsync(int take,
        CancellationToken cancellationToken)
    {
        RequireResolvedCompany();
        var rows = await dbContext.OpeningBatches.AsNoTracking().Where(batch => batch.Status == BatchSubmitted)
            .OrderByDescending(batch => batch.SubmittedAtUtc).ThenBy(batch => batch.Id).Take(take).ToListAsync(cancellationToken);
        return [.. rows.Select(OpeningBatchView)];
    }

    /// <summary>
    /// DEC-MIG-001 preview reads: the (system, id) pairs of these source ids already loaded into the company, and the label
    /// codes another label of the company already holds.
    /// </summary>
    internal async Task<(IReadOnlySet<(string SourceSystem, string SourceId)> Loaded, IReadOnlySet<string> TakenLabelCodes)>
        ReadOpeningBatchConflictsAsync(IReadOnlyCollection<string> sourceIds, IReadOnlyCollection<string> labelCodes,
            CancellationToken cancellationToken)
    {
        RequireResolvedCompany();
        var loaded = sourceIds.Count == 0 ? [] : (await dbContext.OpeningBatchLines.AsNoTracking()
                .Where(row => sourceIds.Contains(row.SourceId)).Select(row => new { row.SourceSystem, row.SourceId })
                .ToListAsync(cancellationToken))
            .Select(row => (row.SourceSystem, row.SourceId)).ToHashSet();
        var taken = labelCodes.Count == 0 ? [] : (await dbContext.Labels.AsNoTracking()
                .Where(row => labelCodes.Contains(row.Code)).Select(row => row.Code).ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (loaded, taken);
    }

    private async Task<IReadOnlyList<InventoryOpeningBatchLineRow>> LinesAsync(Guid batchId, CancellationToken cancellationToken) =>
        await dbContext.OpeningBatchLines.AsNoTracking().Where(line => line.BatchId == batchId).OrderBy(line => line.LineNumber)
            .ToListAsync(cancellationToken);

    private async Task<InventoryOpeningBatchViewV1?> FindOpeningBatchReplayAsync(string command, string keyHash, string payloadHash,
        string actorId, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken)
    {
        var stored = await dbContext.Commands.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == command && row.IdempotencyKeyHash == keyHash, cancellationToken);
        await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
        if (stored is null) return null;
        if (!string.Equals(stored.PayloadHash, payloadHash, StringComparison.Ordinal)
            || !string.Equals(stored.ActorId, actorId.Trim(), StringComparison.Ordinal))
            throw new InventoryOpeningBatchException(409, InventoryOpeningCodesV1.IdempotencyConflict);
        return JsonSerializer.Deserialize<InventoryOpeningBatchViewV1>(stored.ResultJson, Json)
            ?? throw new InventoryOpeningBatchException(503, InventoryOpeningCodesV1.LocationUnavailable);
    }

    private InventoryCommandRow OpeningBatchCommandRow(string command, Guid companyId, string keyHash, string payloadHash,
        InventoryCommandMetadata metadata, Guid targetId, InventoryOpeningBatchViewV1 view) => new()
        {
            CompanyId = companyId, CommandName = command, IdempotencyKeyHash = keyHash, ActorId = metadata.ActorId.Trim(),
            PayloadHash = payloadHash, TargetId = targetId, ResultJson = JsonSerializer.Serialize(view, Json),
            CorrelationId = metadata.CorrelationId.Trim(), RecordedAtUtc = timeProvider.GetUtcNow(),
        };

    private static InventoryOpeningBatchViewV1 OpeningBatchView(InventoryOpeningBatchRow row) => new(row.Id,
        row.Status switch
        {
            BatchSubmitted => InventoryOpeningBatchStatusesV1.Submitted,
            BatchApproved => InventoryOpeningBatchStatusesV1.Approved,
            BatchRejected => InventoryOpeningBatchStatusesV1.Rejected,
            _ => throw new InventoryOpeningBatchException(503, InventoryOpeningCodesV1.LocationUnavailable),
        },
        row.FileName, row.ContentSha256, row.CountedOn, row.LineCount, row.TotalKg.ToString("0.000", CultureInfo.InvariantCulture),
        row.SubmittedBy, row.SubmittedAtUtc, row.DecidedBy, row.DecidedAtUtc, row.DecisionReason, row.Version);
}
