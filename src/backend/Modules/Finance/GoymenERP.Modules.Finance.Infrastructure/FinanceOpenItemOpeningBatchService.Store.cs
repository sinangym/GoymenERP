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
    private const int BatchSubmitted = 1, BatchApproved = 2, BatchRejected = 3;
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
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var row = await dbContext.OpenItemOpeningBatches.SingleOrDefaultAsync(batch => batch.Id == batchId, cancellationToken)
                ?? throw new FinanceOpenItemOpeningBatchException(404, FinanceOpenItemOpeningBatchCodesV1.NotFound);
            // An approved batch whose application stopped is continued by an approve decision at its approved version.
            var continues = row.Status == BatchApproved && request.Approve;
            if (row.Status != BatchSubmitted && !continues)
                throw new FinanceOpenItemOpeningBatchException(409, FinanceOpenItemOpeningBatchCodesV1.AlreadyDecided);
            if (row.Version != request.ExpectedVersion)
                throw new FinanceOpenItemOpeningBatchException(409, FinanceOpenItemOpeningBatchCodesV1.VersionConflict);
            if (!string.Equals(row.ContentSha256, request.ContentSha256, StringComparison.Ordinal))
                throw new FinanceOpenItemOpeningBatchException(409, FinanceOpenItemOpeningBatchCodesV1.HashMismatch);
            // YOL-D51: the preparer never decides their own file (the schema enforces it too).
            if (string.Equals(row.SubmittedBy, scope.ActorId, StringComparison.Ordinal))
                throw new FinanceOpenItemOpeningBatchException(409, FinanceOpenItemOpeningBatchCodesV1.SelfDecision);
            var lines = await LinesAsync(batchId, cancellationToken);
            var (applied, excluded) = await ProgressAsync(row, cancellationToken);
            var before = View(row, lines, applied, excluded);
            if (continues)
            {
                AddCommand(scope, context, DecideCommand, keyHash, payloadHash, row.Id, before);
                AuditBatch(scope, context, metadata, row.Id, "finance.open-item-opening-batch.apply-continued.v1", "Approve",
                    row.Version, row.Version, Serialize(before), before,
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
        string reason, IReadOnlySet<int> blocked, CancellationToken cancellationToken)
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
            foreach (var number in ordered) pending[number].Released = true;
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
            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
            try
            {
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

                var direction = FinanceOpenItemDirectionCodes.ForSourceKind(line.OpenItemSourceKind)
                    ?? throw new FinanceOpenItemOpeningBatchException(503, FinanceOpenItemOpeningBatchCodesV1.OwnerUnavailable);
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
                    EconomicDate = line.DocumentDate, DueOn = line.DueOn, Status = FinanceOpenItemStatuses.Open, Version = 1,
                    CreatedBy = scope.ActorId, CreatedAtUtc = now, UpdatedBy = scope.ActorId, UpdatedAtUtc = now,
                };
                dbContext.OpenItems.Add(item);
                dbContext.Entry(batch).Property(row => row.Version).IsModified = true;
                var approval = JsonSerializer.Serialize(new
                {
                    rule = "YOL-D52", approvedBy = batch.DecidedBy, appliedBy = scope.ActorId, preparedBy = batch.SubmittedBy, batchId,
                    lineNumber, sourceSystem = line.SourceSystem, sourceId = line.SourceId, partyCodeAsWritten = line.PartyCodeAsWritten,
                    itemKind = line.ItemKind, documentNumber = line.DocumentNumber, documentAmount = line.OriginalAmountText,
                    mikroFunctionalAmount = line.MikroFunctionalAmountText, contentSha256 = batch.ContentSha256,
                }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                var after = JsonSerializer.Serialize(new
                {
                    id = item.Id, sourceKind = item.SourceKind, direction = item.Direction, partyId = item.PartyId,
                    companyAccountId = item.CompanyAccountId, currencyId = item.CurrencyId, original = item.OriginalAmountText,
                    outstanding = item.OutstandingAmountText, exchangeRate = item.ExchangeRateText,
                    functionalAmount = item.FunctionalAmountText, economicDate = item.EconomicDate, dueOn = item.DueOn, receiptId, version = item.Version,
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
        return new FinanceOpenItemOpeningLinesV1(batchId, row.Version, total, offset, [.. page.Select(entry => new FinanceOpenItemOpeningLineV1(
            entry.Line.LineNumber, entry.Line.SourceSystem, entry.Line.SourceId, entry.Line.PartyCodeAsWritten, entry.Line.PartyCode,
            entry.Line.LegalName, entry.Line.PartyId, entry.Line.CompanyAccountId, entry.Line.ItemKind, entry.Line.DocumentNumber,
            entry.Line.DocumentDate, entry.Line.DueOn, entry.Line.CurrencyCode, entry.Line.OriginalAmountText,
            entry.Line.OutstandingAmountText, entry.Line.ExchangeRateText, entry.Line.FunctionalAmountText,
            entry.Line.MikroFunctionalAmountText, entry.Line.OpenItemId,
            entry.Applied ? FinanceOpenItemOpeningLineStatesV1.Applied
                : entry.Line.Released && row.Status == BatchApproved ? FinanceOpenItemOpeningLineStatesV1.Excluded
                : entry.Line.Released ? FinanceOpenItemOpeningLineStatesV1.Released
                : FinanceOpenItemOpeningLineStatesV1.Pending,
            entry.Line.Warnings.Length == 0 ? [] : entry.Line.Warnings.Split(',')))]);
    }

    private async Task<IReadOnlyList<FinanceOpenItemOpeningBatchViewV1>> ListOpenAsync(int take, CancellationToken cancellationToken)
    {
        var rows = await dbContext.OpenItemOpeningBatches.AsNoTracking()
            .Where(batch => batch.Status == BatchSubmitted || batch.Status == BatchApproved)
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

    /// <summary>The (account, source kind, document number) triples a live line of any batch already holds.</summary>
    private async Task<IReadOnlySet<(Guid CompanyAccountId, string SourceKind, string DocumentNumber)>> HeldDocumentsAsync(
        IReadOnlyCollection<Guid> accounts, CancellationToken cancellationToken)
    {
        var held = new HashSet<(Guid, string, string)>();
        foreach (var chunk in accounts.Chunk(1000))
            foreach (var row in await dbContext.OpenItemOpeningBatchLines.AsNoTracking()
                         .Where(line => !line.Released && chunk.Contains(line.CompanyAccountId))
                         .Select(line => new { line.CompanyAccountId, line.OpenItemSourceKind, line.DocumentNumber })
                         .ToListAsync(cancellationToken))
                held.Add((row.CompanyAccountId, row.OpenItemSourceKind, row.DocumentNumber));
        return held;
    }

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
