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
/// Q-04 B batch rows. Submit writes the batch, its lines, the command record and one audit event in one transaction; the
/// decision changes only the batch's status under its version (a rejection releases the lines); each line's application
/// writes, in its own SERIALIZABLE transaction fenced on the batch version, one approved opening balance and its one opening
/// movement (FNS-D84) with the opening's audit event. The same Idempotency-Key and payload replays the first answer
/// (ADR-011); another payload or actor is <c>idempotency_conflict</c>. Nothing is deleted.
/// </summary>
public sealed partial class FinanceTreasuryOpeningBatchService
{
    internal const string SubmitCommand = "finance.treasury-opening-batch.submit";
    internal const string DecideCommand = "finance.treasury-opening-batch.decide";
    internal const string ExcludeCommand = "finance.treasury-opening-batch.exclude-lines";

    private const string BatchEntityType = "Finance.TreasuryOpeningBatch";
    private const string OpeningEntityType = "Finance.OpeningBalance";
    private const int BatchSubmitted = 1, BatchApproved = 2, BatchRejected = 3;

    /// <summary>The cash master's rejected status (<see cref="CashAccountRow"/>: 3); a rejected row frees its name.</summary>
    private const int CashAccountRejected = 3;

    /// <summary>The single-amount opening's version after its approval (proposal 1, decision 2).</summary>
    private const long ApprovedOpeningVersion = 2;

    /// <summary>How many times one line is offered again after a concurrent change (a moved batch, a deadlock victim).</summary>
    private const int LineAttempts = 3;

    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();
    private static readonly JsonSerializerOptions AuditJson = new JsonSerializerOptions(JsonSerializerDefaults.Web);

    private async Task<StoredAnswer> StoreSubmissionAsync(Scope scope, FinanceContext context, CommandMetadata metadata,
        string payloadHash, Guid batchId, Analysis analysis, CancellationToken cancellationToken)
    {
        var keyHash = KeyHash(metadata.IdempotencyKey.Trim());
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var row = new FinanceTreasuryOpeningBatchRow
            {
                CompanyId = scope.CompanyId, Id = batchId, Status = BatchSubmitted, FileName = analysis.Preview.FileName,
                ContentSha256 = analysis.Preview.ContentSha256, LineCount = analysis.Lines.Count, SubmittedBy = scope.ActorId,
                SubmittedAtUtc = timeProvider.GetUtcNow(), Version = 1, CorrelationId = context.CorrelationId.Trim(),
            };
            dbContext.TreasuryOpeningBatches.Add(row);
            dbContext.TreasuryOpeningBatchLines.AddRange(analysis.Lines);
            var view = View(row, analysis.Lines, applied: 0, excluded: 0);
            AddCommand(scope, context, SubmitCommand, keyHash, payloadHash, row.Id, view);
            AuditBatch(scope, context, metadata, row.Id, "finance.treasury-opening-batch.submitted.v1", "Submit", null, 1, "{}",
                view, $"Kasa/banka açılış dosyası {row.FileName} ({row.LineCount} satır)");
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
            throw new FinanceTreasuryOpeningBatchException(409, FinanceTreasuryOpeningBatchCodesV1.SourceAlreadyLoaded,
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
        string keyHash, string payloadHash, Guid batchId, DecideFinanceTreasuryOpeningBatchV1 request, string? reason,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var row = await dbContext.TreasuryOpeningBatches.SingleOrDefaultAsync(batch => batch.Id == batchId, cancellationToken)
                ?? throw new FinanceTreasuryOpeningBatchException(404, FinanceTreasuryOpeningBatchCodesV1.NotFound);
            // An approved batch whose application stopped is continued by an approve decision at its approved version.
            var continues = row.Status == BatchApproved && request.Approve;
            if (row.Status != BatchSubmitted && !continues)
                throw new FinanceTreasuryOpeningBatchException(409, FinanceTreasuryOpeningBatchCodesV1.AlreadyDecided);
            if (row.Version != request.ExpectedVersion)
                throw new FinanceTreasuryOpeningBatchException(409, FinanceTreasuryOpeningBatchCodesV1.VersionConflict);
            // YOL-D51: the decision is bound to the exact file the approver saw; one changed byte changes the hash.
            if (!string.Equals(row.ContentSha256, request.ContentSha256, StringComparison.Ordinal))
                throw new FinanceTreasuryOpeningBatchException(409, FinanceTreasuryOpeningBatchCodesV1.HashMismatch);
            // YOL-D51: the preparer never decides their own file (CK_TreasuryOpeningBatches_State enforces it too).
            if (string.Equals(row.SubmittedBy, scope.ActorId, StringComparison.Ordinal))
                throw new FinanceTreasuryOpeningBatchException(409, FinanceTreasuryOpeningBatchCodesV1.SelfDecision);
            var lines = await LinesAsync(batchId, cancellationToken);
            var (applied, excluded) = await ProgressAsync(row, cancellationToken);
            var before = View(row, lines, applied, excluded);
            if (continues)
            {
                AddCommand(scope, context, DecideCommand, keyHash, payloadHash, row.Id, before);
                AuditBatch(scope, context, metadata, row.Id, "finance.treasury-opening-batch.apply-continued.v1", "Approve",
                    row.Version, row.Version, Serialize(before), before,
                    $"Kasa/banka açılış dosyasının uygulaması sürdürüldü ({applied}/{row.LineCount - excluded} kayıtlı)");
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
                    foreach (var line in await dbContext.TreasuryOpeningBatchLines.Where(line => line.BatchId == batchId)
                                 .ToListAsync(cancellationToken))
                        line.Released = true;
                }

                var after = View(row, lines, 0, 0);
                AddCommand(scope, context, DecideCommand, keyHash, payloadHash, row.Id, after);
                AuditBatch(scope, context, metadata, row.Id,
                    request.Approve ? "finance.treasury-opening-batch.approved.v1" : "finance.treasury-opening-batch.rejected.v1",
                    request.Approve ? "Approve" : "Reject", request.ExpectedVersion, row.Version, Serialize(before), after,
                    reason ?? $"Kasa/banka açılış dosyası onaylandı ({row.LineCount} satır)");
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
            throw new FinanceTreasuryOpeningBatchException(409, FinanceTreasuryOpeningBatchCodesV1.VersionConflict,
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
        string keyHash, string payloadHash, Guid batchId, ExcludeFinanceTreasuryOpeningLinesV1 request, int[] ordered,
        string reason, IReadOnlySet<int> blocked, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var row = await dbContext.TreasuryOpeningBatches.SingleOrDefaultAsync(batch => batch.Id == batchId, cancellationToken)
                ?? throw new FinanceTreasuryOpeningBatchException(404, FinanceTreasuryOpeningBatchCodesV1.NotFound);
            if (row.Status != BatchApproved)
                throw new FinanceTreasuryOpeningBatchException(409, FinanceTreasuryOpeningBatchCodesV1.NotIncomplete);
            if (row.Version != request.ExpectedVersion)
                throw new FinanceTreasuryOpeningBatchException(409, FinanceTreasuryOpeningBatchCodesV1.VersionConflict);
            if (!string.Equals(row.ContentSha256, request.ContentSha256, StringComparison.Ordinal))
                throw new FinanceTreasuryOpeningBatchException(409, FinanceTreasuryOpeningBatchCodesV1.HashMismatch);
            if (string.Equals(row.SubmittedBy, scope.ActorId, StringComparison.Ordinal))
                throw new FinanceTreasuryOpeningBatchException(409, FinanceTreasuryOpeningBatchCodesV1.SelfDecision);
            // The batch's lock first: a line application of this batch commits before (and reads as applied) or fails on the
            // moved version and records nothing.
            row.Version = checked(row.Version + 1);
            await dbContext.SaveChangesAsync(cancellationToken);
            var (applied, excluded) = await ProgressAsync(row, cancellationToken);
            var lines = await LinesAsync(batchId, cancellationToken);
            if (applied + excluded >= row.LineCount)
                throw new FinanceTreasuryOpeningBatchException(409, FinanceTreasuryOpeningBatchCodesV1.NotIncomplete);
            var pending = await dbContext.TreasuryOpeningBatchLines
                .Where(line => line.BatchId == batchId && !line.Released
                    && !dbContext.OpeningBalances.Any(opening => opening.Id == line.OpeningBalanceId))
                .ToDictionaryAsync(line => line.LineNumber, cancellationToken);
            var invalid = ordered.Select(number => (number, code: !pending.ContainsKey(number)
                    ? FinanceTreasuryOpeningBatchCodesV1.LineNotPending
                    : !blocked.Contains(number) ? FinanceTreasuryOpeningBatchCodesV1.LineNotBlocked : null))
                .Where(item => item.code is not null).ToArray();
            if (invalid.Length > 0)
                throw new FinanceTreasuryOpeningBatchException(422, FinanceTreasuryOpeningBatchCodesV1.LinesInvalid,
                    [.. invalid.Select(item => new FinanceTreasuryOpeningBatchIssueV1(item.number, "lineNumbers", item.code!))]);
            var before = Serialize(View(row, lines, applied, excluded) with { Version = request.ExpectedVersion });
            foreach (var number in ordered) pending[number].Released = true;
            var view = View(row, lines, applied, excluded + ordered.Length);
            AddCommand(scope, context, ExcludeCommand, keyHash, payloadHash, row.Id, view);
            var text = $"Kasa/banka açılış dosyasından {ordered.Length} satır çıkarıldı ({string.Join(", ", ordered)}): {reason}";
            AuditBatch(scope, context, metadata, row.Id, "finance.treasury-opening-batch.lines-excluded.v1", "Exclude",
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
            throw new FinanceTreasuryOpeningBatchException(409, FinanceTreasuryOpeningBatchCodesV1.VersionConflict,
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
    /// Records one line's opening, as the single-amount approval writes it (FNS-D23, FNS-D84): in one SERIALIZABLE
    /// transaction the batch row joins the save unchanged under its version (an exclusion that moved it makes the save fail and
    /// the line is read again), the line must still be pending, no proposed or approved opening may exist for its account and
    /// currency and no active period carry may have captured its date (FNS-D42); then the approved opening (the batch's
    /// submitter as proposer, its approver as decider, the period version now, the batch and the source record named) and its
    /// one opening movement are inserted with the opening's audit event. <c>UX_OpeningBalances_Live</c> refuses a racing
    /// single-amount opening; the next round then reads it and answers its code. The account is resolved again in the same
    /// transaction. Answers null when recorded, or the block.
    /// </summary>
    private async Task<LineBlock?> RecordLineAsync(Scope scope, FinanceContext context, CommandMetadata metadata, Guid batchId,
        int lineNumber, FinanceOpeningPeriodAnswer period, CancellationToken cancellationToken)
    {
        for (var round = 1; ; round++)
        {
            dbContext.ChangeTracker.Clear();
            await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            try
            {
                var batch = await dbContext.TreasuryOpeningBatches.SingleOrDefaultAsync(row => row.Id == batchId, cancellationToken);
                var line = await dbContext.TreasuryOpeningBatchLines.AsNoTracking()
                    .SingleOrDefaultAsync(row => row.BatchId == batchId && row.LineNumber == lineNumber, cancellationToken);
                if (batch is not { Status: BatchApproved, DecidedBy: { } approver, DecidedAtUtc: { } approvedAt } || line is null
                    || line.Released
                    || await dbContext.OpeningBalances.AsNoTracking().AnyAsync(opening => opening.Id == line.OpeningBalanceId, cancellationToken))
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    return null;
                }

                // The account is read again under this transaction: a passivation, a new code or another currency since the check stops the line.
                var refused = AccountBlock(line, (await ResolveAccountsAsync([(line.TargetKind, line.AccountCodeAsWritten)], cancellationToken))
                    .GetValueOrDefault((line.TargetKind, line.AccountCodeAsWritten)));
                string? refusal = null;
                if (await dbContext.OpeningBalances.AsNoTracking().AnyAsync(opening => opening.TargetKind == line.TargetKind
                        && opening.TargetId == line.AccountId && opening.CurrencyId == line.CurrencyId
                        && (opening.Status == FinanceOpeningBalanceService.Proposed || opening.Status == FinanceOpeningBalanceService.Approved),
                        cancellationToken))
                    refusal = FinanceTreasuryOpeningBatchCodesV1.OpeningBalanceExists;
                else if ((await CarriedDatesAsync([line.AsOfDate], cancellationToken)).Count > 0)
                    refusal = FinanceTreasuryOpeningBatchCodesV1.PeriodCarried;
                refused ??= refusal is null ? null : new LineBlock(lineNumber, "*", refusal);
                if (refused is not null)
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    return refused;
                }

                var now = timeProvider.GetUtcNow();
                var opening = new OpeningBalanceRow
                {
                    Id = line.OpeningBalanceId, CompanyId = scope.CompanyId, TargetKind = line.TargetKind, TargetId = line.AccountId,
                    PartyId = null, CurrencyId = line.CurrencyId, Direction = null, AmountText = line.AmountText,
                    AsOfDate = line.AsOfDate, Status = FinanceOpeningBalanceService.Approved, OpeningPeriodVersion = period.Version!,
                    ProposedBy = batch.SubmittedBy, ProposedAtUtc = batch.SubmittedAtUtc, DecidedBy = approver,
                    DecidedAtUtc = approvedAt, Version = ApprovedOpeningVersion, UpdatedAtUtc = now, SourceBatchId = batchId,
                    SourceId = line.SourceId,
                };
                dbContext.OpeningBalances.Add(opening);
                // FNS-D84: the one opening movement, in the same save as the approved opening.
                dbContext.OpeningBalanceMovements.Add(new OpeningBalanceMovementRow
                {
                    Id = Derive(batchId, "opening-movement", lineNumber), CompanyId = scope.CompanyId, OpeningBalanceId = opening.Id,
                    Kind = FinanceOpeningBalanceService.OpeningMovement, TargetKind = opening.TargetKind, TargetId = opening.TargetId,
                    PartyId = null, CurrencyId = opening.CurrencyId, Direction = null, AmountText = opening.AmountText,
                    OccurredOn = opening.AsOfDate, RecordedBy = scope.ActorId, RecordedAtUtc = now,
                });
                dbContext.Entry(batch).Property(row => row.Version).IsModified = true;
                var approval = JsonSerializer.Serialize(new
                {
                    rule = "FNS-D23", source = "Q-04 B", preparedBy = batch.SubmittedBy, approvedBy = approver, appliedBy = scope.ActorId,
                    batchId, lineNumber, sourceSystem = line.SourceSystem, sourceId = line.SourceId,
                    accountCodeAsWritten = line.AccountCodeAsWritten, contentSha256 = batch.ContentSha256,
                    openingPeriodVersion = period.Version, movement = "opening",
                }, AuditJson);
                var after = JsonSerializer.Serialize(new
                {
                    id = opening.Id, targetKind = opening.TargetKind, targetId = opening.TargetId, currencyId = opening.CurrencyId,
                    amount = opening.AmountText, asOfDate = opening.AsOfDate, status = opening.Status, version = opening.Version,
                    sourceBatchId = batchId, sourceId = line.SourceId,
                }, AuditJson);
                Audit(scope, context, metadata, OpeningEntityType, opening.Id, "finance.opening-balance.batch-applied.v1", "Approve",
                    null, opening.Version, "{}", after, approval,
                    $"Kasa/banka açılış bakiyesi ({batch.FileName}, satır {lineNumber}): {line.AccountName} {line.AmountText} {line.CurrencyCode}");
                await dbContext.SaveChangesAsync(cancellationToken);
                await RequireStillAsync(scope, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                dbContext.ChangeTracker.Clear();
                return null;
            }
            catch (Exception exception) when (IsRetryable(exception))
            {
                await transaction.RollbackAsync(CancellationToken.None);
                dbContext.ChangeTracker.Clear();
                if (round < LineAttempts) continue;
                return new LineBlock(lineNumber, "*", FinanceTreasuryOpeningBatchCodesV1.VersionConflict);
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
    /// outcome writes nothing; a change writes one audit event.
    /// </summary>
    private async Task RecordApplyOutcomeAsync(Scope scope, FinanceContext context, CommandMetadata metadata, Guid batchId,
        string? failureCode, CancellationToken cancellationToken)
    {
        dbContext.ChangeTracker.Clear();
        var row = await dbContext.TreasuryOpeningBatches.SingleOrDefaultAsync(batch => batch.Id == batchId, cancellationToken);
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
            failureCode is null ? "finance.treasury-opening-batch.apply-completed.v1" : "finance.treasury-opening-batch.apply-stopped.v1",
            "Apply", row.Version, row.Version, before, View(row, lines, applied, excluded),
            failureCode is null
                ? $"Kasa/banka açılış dosyasının uygulaması ilerledi ({applied}/{row.LineCount - excluded} kayıtlı)"
                : $"Kasa/banka açılış dosyasının uygulaması durdu: {failureCode} ({applied}/{row.LineCount - excluded} kayıtlı)");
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
        var stored = await dbContext.TreasuryOpeningBatchCommands.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == command && row.IdempotencyKeyHash == keyHash, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        if (stored is null) return null;
        if (!string.Equals(stored.PayloadHash, payloadHash, StringComparison.Ordinal)
            || !string.Equals(stored.ActorId, scope.ActorId, StringComparison.Ordinal))
            throw new FinanceTreasuryOpeningBatchException(409, FinanceTreasuryOpeningBatchCodesV1.IdempotencyConflict);
        var view = JsonSerializer.Deserialize<FinanceTreasuryOpeningBatchViewV1>(stored.ResultJson, Json)
            ?? throw new FinanceTreasuryOpeningBatchException(503, FinanceTreasuryOpeningBatchCodesV1.OwnerUnavailable);
        return new StoredAnswer(view, true, stored.CorrelationId);
    }

    /// <summary>
    /// The one place a line's account code is resolved (Q-04 B). A bank line names the account by its short code (YOL-D118),
    /// normalised as the bank master stores it. A cash line names the account by its display name written exactly — ordinal,
    /// no case, space or near-match tolerance (the proje reversible technical assumption of 22 December 2026: the cash
    /// master has no code field; a later code field changes only this method). Accounts of any status are read so a
    /// proposed, rejected or passive account is told apart from a missing one; the company query filter keeps another
    /// company's accounts out.
    /// </summary>
    private async Task<IReadOnlyDictionary<(int TargetKind, string Code), AccountResolution>> ResolveAccountsAsync(
        IReadOnlyCollection<(int TargetKind, string Code)> codes, CancellationToken cancellationToken)
    {
        var answer = new Dictionary<(int, string), AccountResolution>();
        string[] bankCodes = [.. codes.Where(code => code.TargetKind == FinanceOpeningBalanceService.BankAccountKind)
            .Select(code => code.Code).Distinct(StringComparer.Ordinal)];
        string[] cashNames = [.. codes.Where(code => code.TargetKind == FinanceOpeningBalanceService.CashAccountKind)
            .Select(code => code.Code).Distinct(StringComparer.Ordinal)];

        string[] normalized = [.. bankCodes.Select(FinanceBankAccountCode.Normalize).Where(FinanceBankAccountCode.IsValid)
            .Distinct(StringComparer.Ordinal)];
        var banks = new List<BankAccountRow>();
        foreach (var chunk in normalized.Chunk(1000))
            banks.AddRange(await dbContext.BankAccounts.AsNoTracking()
                .Where(account => account.Code != null && chunk.Contains(account.Code)).ToListAsync(cancellationToken));
        foreach (var code in bankCodes)
        {
            var key = FinanceBankAccountCode.Normalize(code);
            var match = banks.SingleOrDefault(account => string.Equals(account.Code, key, StringComparison.Ordinal));
            answer[(FinanceOpeningBalanceService.BankAccountKind, code)] = match is null
                ? new AccountResolution(Guid.Empty, "", Guid.Empty, false, FinanceTreasuryOpeningBatchCodesV1.BankAccountUnknown)
                : new AccountResolution(match.Id, match.DisplayName, match.CurrencyId,
                    match.Status == FinanceBankAccountService.Approved, null);
        }

        var cash = new List<CashAccountRow>();
        foreach (var chunk in cashNames.Chunk(1000))
            cash.AddRange(await dbContext.CashAccounts.AsNoTracking()
                .Where(account => chunk.Contains(account.DisplayName)).ToListAsync(cancellationToken));
        foreach (var name in cashNames)
        {
            // The column's collation may fold case or trailing spaces; the match itself is ordinal, as written.
            var matches = cash.Where(account => string.Equals(account.DisplayName, name, StringComparison.Ordinal)).ToArray();
            // A live name (proposed, approved, passive) is unique per company (UX_CashAccounts_LiveName); a rejected one is not.
            var match = matches.SingleOrDefault(account => account.Status != CashAccountRejected)
                ?? matches.OrderByDescending(account => account.ProposedAtUtc).FirstOrDefault();
            answer[(FinanceOpeningBalanceService.CashAccountKind, name)] = match is null
                ? new AccountResolution(Guid.Empty, "", Guid.Empty, false, FinanceTreasuryOpeningBatchCodesV1.CashAccountUnknown)
                : new AccountResolution(match.Id, match.DisplayName, match.CurrencyId,
                    match.Status == FinanceCashAccountService.Approved, null);
        }

        return answer;
    }

    private Task<FinanceTreasuryOpeningBatchRow?> ReadBatchAsync(Guid batchId, CancellationToken cancellationToken) =>
        dbContext.TreasuryOpeningBatches.AsNoTracking().SingleOrDefaultAsync(batch => batch.Id == batchId, cancellationToken);

    private async Task<IReadOnlyList<FinanceTreasuryOpeningBatchLineRow>> LinesAsync(Guid batchId, CancellationToken cancellationToken) =>
        await dbContext.TreasuryOpeningBatchLines.AsNoTracking().Where(line => line.BatchId == batchId)
            .OrderBy(line => line.LineNumber).ToListAsync(cancellationToken);

    /// <summary>The pending lines of a batch (not released, their opening not recorded), in line order, at most <paramref name="take"/>.</summary>
    private async Task<IReadOnlyList<FinanceTreasuryOpeningBatchLineRow>> PendingLinesAsync(Guid batchId, int take,
        CancellationToken cancellationToken) =>
        await dbContext.TreasuryOpeningBatchLines.AsNoTracking()
            .Where(line => line.BatchId == batchId && !line.Released
                && !dbContext.OpeningBalances.Any(opening => opening.Id == line.OpeningBalanceId))
            .OrderBy(line => line.LineNumber).Take(take).ToListAsync(cancellationToken);

    private async Task<FinanceTreasuryOpeningBatchViewV1> ViewAsync(Guid batchId, CancellationToken cancellationToken)
    {
        var row = await ReadBatchAsync(batchId, cancellationToken)
            ?? throw new FinanceTreasuryOpeningBatchException(404, FinanceTreasuryOpeningBatchCodesV1.NotFound);
        var (applied, excluded) = await ProgressAsync(row, cancellationToken);
        return View(row, await LinesAsync(batchId, cancellationToken), applied, excluded);
    }

    private async Task<FinanceTreasuryOpeningBatchLinesV1> LinePageAsync(Guid batchId, int offset, int limit,
        CancellationToken cancellationToken)
    {
        var row = await ReadBatchAsync(batchId, cancellationToken)
            ?? throw new FinanceTreasuryOpeningBatchException(404, FinanceTreasuryOpeningBatchCodesV1.NotFound);
        var query = dbContext.TreasuryOpeningBatchLines.AsNoTracking().Where(line => line.BatchId == batchId);
        var total = await query.CountAsync(cancellationToken);
        var page = await query.OrderBy(line => line.LineNumber).Skip(offset).Take(limit)
            .Select(line => new { Line = line, Applied = dbContext.OpeningBalances.Any(opening => opening.Id == line.OpeningBalanceId) })
            .ToListAsync(cancellationToken);
        return new FinanceTreasuryOpeningBatchLinesV1(batchId, row.Version, total, offset, [.. page.Select(entry =>
            new FinanceTreasuryOpeningBatchLineV1(entry.Line.LineNumber, entry.Line.SourceSystem, entry.Line.SourceId,
                KindName(entry.Line.TargetKind), entry.Line.AccountCodeAsWritten, entry.Line.AccountId, entry.Line.AccountName,
                Suffix(entry.Line.AccountId), entry.Line.CurrencyCode, entry.Line.AmountText, entry.Line.AsOfDate,
                entry.Line.OpeningBalanceId,
                entry.Applied ? FinanceTreasuryOpeningBatchLineStatesV1.Applied
                    : entry.Line.Released && row.Status == BatchApproved ? FinanceTreasuryOpeningBatchLineStatesV1.Excluded
                    : entry.Line.Released ? FinanceTreasuryOpeningBatchLineStatesV1.Released
                    : FinanceTreasuryOpeningBatchLineStatesV1.Pending))]);
    }

    private async Task<IReadOnlyList<FinanceTreasuryOpeningBatchViewV1>> ListOpenAsync(int take, CancellationToken cancellationToken)
    {
        var rows = await dbContext.TreasuryOpeningBatches.AsNoTracking()
            .Where(batch => batch.Status == BatchSubmitted || batch.Status == BatchApproved)
            .OrderByDescending(batch => batch.SubmittedAtUtc).ThenBy(batch => batch.Id).ToListAsync(cancellationToken);
        var open = new List<FinanceTreasuryOpeningBatchViewV1>();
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
            foreach (var row in await dbContext.TreasuryOpeningBatchLines.AsNoTracking()
                         .Where(line => !line.Released && chunk.Contains(line.SourceId))
                         .Select(line => new { line.SourceSystem, line.SourceId }).ToListAsync(cancellationToken))
                loaded.Add((row.SourceSystem, row.SourceId));
        return loaded;
    }

    /// <summary>The (kind, account, currency) targets a pending line of any batch holds (not released, opening not yet recorded).</summary>
    private async Task<IReadOnlySet<(int TargetKind, Guid AccountId, Guid CurrencyId)>> HeldTargetsAsync(
        IReadOnlyCollection<Guid> accounts, CancellationToken cancellationToken)
    {
        var held = new HashSet<(int, Guid, Guid)>();
        foreach (var chunk in accounts.Chunk(1000))
            foreach (var row in await dbContext.TreasuryOpeningBatchLines.AsNoTracking()
                         .Where(line => !line.Released && chunk.Contains(line.AccountId)
                             && !dbContext.OpeningBalances.Any(opening => opening.Id == line.OpeningBalanceId))
                         .Select(line => new { line.TargetKind, line.AccountId, line.CurrencyId }).ToListAsync(cancellationToken))
                held.Add((row.TargetKind, row.AccountId, row.CurrencyId));
        return held;
    }

    /// <summary>The (kind, account, currency) targets with a proposed or approved opening (FNS-D23, either path).</summary>
    private async Task<IReadOnlySet<(int TargetKind, Guid AccountId, Guid CurrencyId)>> LiveOpeningsAsync(
        IReadOnlyCollection<Guid> accounts, CancellationToken cancellationToken)
    {
        var live = new HashSet<(int, Guid, Guid)>();
        foreach (var chunk in accounts.Chunk(1000))
            foreach (var row in await dbContext.OpeningBalances.AsNoTracking()
                         .Where(opening => chunk.Contains(opening.TargetId)
                             && (opening.Status == FinanceOpeningBalanceService.Proposed || opening.Status == FinanceOpeningBalanceService.Approved))
                         .Select(opening => new { opening.TargetKind, opening.TargetId, opening.CurrencyId }).ToListAsync(cancellationToken))
                live.Add((row.TargetKind, row.TargetId, row.CurrencyId));
        return live;
    }

    /// <summary>FNS-D42: the dates an active (not reversed) period carry has captured, as the single-amount approval checks.</summary>
    private async Task<IReadOnlySet<DateOnly>> CarriedDatesAsync(IReadOnlyCollection<DateOnly> dates, CancellationToken cancellationToken)
    {
        if (dates.Count == 0) return new HashSet<DateOnly>();
        var earliest = dates.Min();
        var ends = await dbContext.PeriodCarryVouchers.AsNoTracking()
            .Where(voucher => voucher.SourceEndsOn >= earliest
                && !dbContext.PeriodCarryReversals.Any(reversal => reversal.VoucherId == voucher.Id))
            .Select(voucher => voucher.SourceEndsOn).ToListAsync(cancellationToken);
        return dates.Where(date => ends.Any(end => end >= date)).ToHashSet();
    }

    /// <summary>The batch's progress, derived and never stored: recorded lines and, for an approved batch, excluded lines.</summary>
    private async Task<(int Applied, int Excluded)> ProgressAsync(FinanceTreasuryOpeningBatchRow row, CancellationToken cancellationToken)
    {
        var applied = await dbContext.TreasuryOpeningBatchLines.AsNoTracking()
            .Where(line => line.BatchId == row.Id && !line.Released
                && dbContext.OpeningBalances.Any(opening => opening.Id == line.OpeningBalanceId))
            .CountAsync(cancellationToken);
        var excluded = row.Status != BatchApproved ? 0 : await dbContext.TreasuryOpeningBatchLines.AsNoTracking()
            .Where(line => line.BatchId == row.Id && line.Released).CountAsync(cancellationToken);
        return (applied, excluded);
    }

    private static FinanceTreasuryOpeningBatchViewV1 View(FinanceTreasuryOpeningBatchRow row,
        IReadOnlyList<FinanceTreasuryOpeningBatchLineRow> lines, int applied, int excluded) => new FinanceTreasuryOpeningBatchViewV1(row.Id,
        row.Status switch
        {
            BatchSubmitted => FinanceTreasuryOpeningBatchStatusesV1.Submitted,
            BatchApproved => FinanceTreasuryOpeningBatchStatusesV1.Approved,
            BatchRejected => FinanceTreasuryOpeningBatchStatusesV1.Rejected,
            _ => throw new FinanceTreasuryOpeningBatchException(503, FinanceTreasuryOpeningBatchCodesV1.OwnerUnavailable),
        },
        row.FileName, row.ContentSha256, row.LineCount,
        Totals(lines.Select(line => (line.TargetKind, line.CurrencyCode, line.AmountText))), row.SubmittedBy, row.SubmittedAtUtc,
        row.DecidedBy, row.DecidedAtUtc, row.DecisionReason, row.Version, applied, excluded, row.ApplyFailureCode);

    private void AddCommand(Scope scope, FinanceContext context, string command, string keyHash, string payloadHash, Guid batchId,
        FinanceTreasuryOpeningBatchViewV1 view) =>
        dbContext.TreasuryOpeningBatchCommands.Add(new FinanceTreasuryOpeningBatchCommandRow
        {
            CompanyId = scope.CompanyId, CommandName = command, IdempotencyKeyHash = keyHash, ActorId = scope.ActorId,
            PayloadHash = payloadHash, BatchId = batchId, ResultJson = Serialize(view), CorrelationId = context.CorrelationId.Trim(),
            RecordedAtUtc = timeProvider.GetUtcNow(),
        });

    private void AuditBatch(Scope scope, FinanceContext context, CommandMetadata metadata, Guid batchId, string eventType,
        string operation, long? versionBefore, long? versionAfter, string before, FinanceTreasuryOpeningBatchViewV1 after,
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

    private static string Serialize(FinanceTreasuryOpeningBatchViewV1 view) => JsonSerializer.Serialize(view, Json);

    private static string KeyHash(string key) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    private static string PayloadHash<T>(T payload) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, Json))));

    private static bool IsConflict(DbUpdateException exception) =>
        exception is DbUpdateConcurrencyException || exception.InnerException is SqlException { Number: 2601 or 2627 };

    /// <summary>
    /// A line write lost a race: a moved batch, a unique race (2601/2627) or a SERIALIZABLE deadlock victim (Finance's reviewed
    /// 1205 classifier, every shape).
    /// </summary>
    private static bool IsRetryable(Exception exception) =>
        exception is DbUpdateException update && IsConflict(update) || FinanceTreasuryTransaction.IsDeadlockVictim(exception);

    private sealed record StoredAnswer(FinanceTreasuryOpeningBatchViewV1 View, bool Replayed, string? CorrelationId);
}
