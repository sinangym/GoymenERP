using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FNS-D310: proposes and decides the ledger day of an approved opening batch's waiting lines.
/// <list type="bullet">
/// <item><b>Propose</b> (<c>finance.opening-balances.propose</c>): for ONE line, which really waits (the opening voucher of its
/// currency is approved, or the cut-off month is not open, and no approved day can be used); the day is after the cut-off,
/// not after today and in an open month; before or after the last day for late opening documents, which is
/// stored with the proposal and must be configured; with a reason and the
/// statement that the amount is not already in the opening.</item>
/// <item><b>Decide</b> (<c>finance.opening-balances.approve</c>): a person other than the proposer
/// and the batch's preparer approves or rejects; the content must still be as proposed and the line still pending, and the day and its month are
/// checked again before an approval. The decision writes no line: the approver continues the batch, and the line reads the
/// day, and its month, once more when it is written.</item>
/// </list>
/// Every decision stays; a month that closed after an approval needs a new proposal. No money, no voucher.
/// </summary>
internal sealed class FinanceOpeningLateLedgerServiceV1(
    FinanceDbContext dbContext,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IErpAuthorityRevalidationService authority,
    IAuditEventCollector auditEvents,
    ICorrelationContext correlation,
    TimeProvider timeProvider,
    IFinanceOpeningCutoffDateReadPortV1? cutoffs,
    IFinanceOpeningReleaseReadPortV1? releases,
    IFinanceOpeningLateTransferDeadlineReadPortV1? deadlines,
    IFinanceOpeningLedgerPeriodPortV1? periods) : IFinanceOpeningLateLedgerServiceV1
{
    private const string EntityType = "finance.opening-late-ledger-decision";
    private const int Attempts = 3;
    private const int BatchApproved = 2;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record Scope(Guid CompanyId, string ActorId, IReadOnlyCollection<string> RoleCodes, string Permission);

    public async Task<FinanceOpeningLateLedgerResultV1> ProposeAsync(ProposeFinanceOpeningLateLedgerV1 request, FinanceContext context,
        CommandMetadata metadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireCommandAsync(ErpPermissions.FinanceOpeningBalancesPropose, context, metadata, cancellationToken);
        var kind = KindOf(request.BatchKind);
        var reason = ReasonOf(request.Reason) ?? throw Refused(400, FinanceOpeningLateLedgerCodesV1.ReasonRequired);
        if (!request.NotInOpening) throw Refused(400, FinanceOpeningLateLedgerCodesV1.StatementRequired);
        if (request.BatchId == Guid.Empty || request.LedgerOn == default || request.ContentSha256 is null || request.LineNumber < 1)
            throw Refused(400, FinanceOpeningLateLedgerCodesV1.ValidationFailed);
        var keyHash = Hash(metadata.IdempotencyKey.Trim());
        var payloadHash = Hash(JsonSerializer.Serialize(new { scope.ActorId, kind, request.BatchId, request.ExpectedBatchVersion,
            request.LedgerOn, reason, request.ContentSha256, request.LineNumber }, Json));
        return await RunAsync(async () =>
        {
            if (await dbContext.OpeningLateLedgerDecisions.AsNoTracking()
                    .SingleOrDefaultAsync(row => row.ProposeKeyHash == keyHash, cancellationToken) is { } stored)
                return stored.ProposePayloadHash == payloadHash
                    ? new FinanceOpeningLateLedgerResultV1(ProposedView(stored), true, stored.ProposeCorrelationId)
                    : throw Refused(409, FinanceOpeningLateLedgerCodesV1.IdempotencyConflict);
            var batch = await BatchAsync(kind, request.BatchId, cancellationToken)
                ?? throw Refused(404, FinanceOpeningLateLedgerCodesV1.NotFound);
            if (batch.Version != request.ExpectedBatchVersion
                || !string.Equals(batch.ContentSha256, request.ContentSha256, StringComparison.Ordinal))
                throw Refused(409, FinanceOpeningLateLedgerCodesV1.VersionConflict);
            var latest = await dbContext.OpeningLateLedgerDecisions.AsNoTracking()
                .Where(row => row.BatchKind == kind && row.BatchId == request.BatchId && row.LineNumber == request.LineNumber)
                .OrderByDescending(row => row.Sequence).FirstOrDefaultAsync(cancellationToken);
            if (latest is { Status: FinanceOpeningLateLedgerDecisionRow.Proposed })
                throw Refused(409, FinanceOpeningLateLedgerCodesV1.AlreadyProposed);
            var pending = await PendingLineAsync(kind, request.BatchId, batch.Status, request.LineNumber, cancellationToken)
                ?? throw Refused(422, FinanceOpeningLateLedgerCodesV1.LinesInvalid);
            if ((await WaitingAsync(context, kind, request.BatchId, batch.ContentSha256, [pending], cancellationToken)).Count == 0) throw Refused(409, FinanceOpeningLateLedgerCodesV1.NotNeeded);
            var now = timeProvider.GetUtcNow();
            var (lastDay, lastDayVersion) = await RequireLastDayAsync(scope.CompanyId, now, cancellationToken);
            await RequireUsableDayAsync(context, request.LedgerOn, cancellationToken);
            var row = new FinanceOpeningLateLedgerDecisionRow
            {
                CompanyId = scope.CompanyId, Id = Guid.NewGuid(), BatchKind = kind, BatchId = request.BatchId,
                Sequence = checked((latest?.Sequence ?? 0) + 1), LineNumber = request.LineNumber,
                ContentSha256 = batch.ContentSha256, BatchVersion = batch.Version, BatchPreparedBy = batch.PreparedBy,
                LedgerOn = request.LedgerOn, Reason = reason, NotInOpening = true,
                AppliedLastDay = lastDay, AppliedLastDayVersion = lastDayVersion,
                Status = FinanceOpeningLateLedgerDecisionRow.Proposed, ProposedBy = scope.ActorId, ProposedAtUtc = now, Version = 1,
                ProposeKeyHash = keyHash, ProposePayloadHash = payloadHash, ProposeCorrelationId = context.CorrelationId.Trim(),
            };
            dbContext.OpeningLateLedgerDecisions.Add(row);
            Audit(scope, context, metadata, row, "finance.opening-late-ledger.proposed.v1", "Propose", null, "{}", reason);
            await SaveAsync(scope, cancellationToken);
            return new FinanceOpeningLateLedgerResultV1(View(row), false, null);
        }, FinanceOpeningLateLedgerCodesV1.AlreadyProposed, cancellationToken);
    }

    public async Task<FinanceOpeningLateLedgerResultV1> DecideAsync(Guid decisionId, DecideFinanceOpeningLateLedgerV1 request,
        FinanceContext context, CommandMetadata metadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireCommandAsync(ErpPermissions.FinanceOpeningBalancesApprove, context, metadata, cancellationToken);
        var reason = ReasonOf(request.Reason);
        if (reason is null && (!request.Approve || !string.IsNullOrWhiteSpace(request.Reason)))
            throw Refused(400, FinanceOpeningLateLedgerCodesV1.ReasonRequired);
        var keyHash = Hash(metadata.IdempotencyKey.Trim());
        var payloadHash = Hash(JsonSerializer.Serialize(new { scope.ActorId, decisionId, request.Approve, request.ExpectedVersion, reason }, Json));
        return await RunAsync(async () =>
        {
            if (await dbContext.OpeningLateLedgerDecisions.AsNoTracking()
                    .SingleOrDefaultAsync(stored => stored.DecideKeyHash == keyHash, cancellationToken) is { } replay)
                return replay.DecidePayloadHash == payloadHash
                    ? new FinanceOpeningLateLedgerResultV1(View(replay), true, replay.DecideCorrelationId)
                    : throw Refused(409, FinanceOpeningLateLedgerCodesV1.IdempotencyConflict);
            var row = await dbContext.OpeningLateLedgerDecisions.SingleOrDefaultAsync(stored => stored.Id == decisionId, cancellationToken)
                ?? throw Refused(404, FinanceOpeningLateLedgerCodesV1.NotFound);
            if (row.Status != FinanceOpeningLateLedgerDecisionRow.Proposed)
                throw Refused(409, FinanceOpeningLateLedgerCodesV1.AlreadyDecided);
            if (row.Version != request.ExpectedVersion) throw Refused(409, FinanceOpeningLateLedgerCodesV1.VersionConflict);
            if (string.Equals(row.ProposedBy, scope.ActorId, StringComparison.Ordinal))
                throw Refused(409, FinanceOpeningLateLedgerCodesV1.SelfDecision);
            if (string.Equals(row.BatchPreparedBy, scope.ActorId, StringComparison.Ordinal))
                throw Refused(409, FinanceOpeningLateLedgerCodesV1.PreparerDecision);
            if (request.Approve)
            {
                // Other content, or a line taken out or written meanwhile, is not approved; rejecting is always possible.
                if (await BatchAsync(row.BatchKind, row.BatchId, cancellationToken) is not { } batch
                    || !string.Equals(batch.ContentSha256, row.ContentSha256, StringComparison.Ordinal)
                    || await PendingLineAsync(row.BatchKind, row.BatchId, batch.Status, row.LineNumber, cancellationToken) is null)
                    throw Refused(409, FinanceOpeningLateLedgerCodesV1.BatchChanged);
                await RequireUsableDayAsync(context, row.LedgerOn, cancellationToken);
            }

            var before = JsonSerializer.Serialize(View(row), Json);
            row.Status = request.Approve ? FinanceOpeningLateLedgerDecisionRow.Approved : FinanceOpeningLateLedgerDecisionRow.Rejected;
            row.DecidedBy = scope.ActorId;
            row.DecidedAtUtc = timeProvider.GetUtcNow();
            row.DecisionReason = reason;
            row.Version = checked(row.Version + 1);
            row.DecideKeyHash = keyHash;
            row.DecidePayloadHash = payloadHash;
            row.DecideCorrelationId = context.CorrelationId.Trim();
            Audit(scope, context, metadata, row,
                request.Approve ? "finance.opening-late-ledger.approved.v1" : "finance.opening-late-ledger.rejected.v1",
                request.Approve ? "Approve" : "Reject", request.ExpectedVersion, before, reason ?? "Geç açılış defter günü onaylandı");
            await SaveAsync(scope, cancellationToken);
            return new FinanceOpeningLateLedgerResultV1(View(row), false, null);
        }, FinanceOpeningLateLedgerCodesV1.VersionConflict, cancellationToken);
    }

    public async Task<FinanceOpeningLateLedgerDecisionsV1> ListAsync(string batchKind, Guid batchId, bool forDecision,
        CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(forDecision ? ErpPermissions.FinanceOpeningBalancesApprove
            : ErpPermissions.FinanceOpeningBalancesPropose, cancellationToken);
        var kind = KindOf(batchKind);
        var context = new FinanceContext(scope.CompanyId, scope.ActorId, correlation.CorrelationId, null);
        for (var attempt = 1; ; attempt++)
        {
            // The waiting code comes from the rule that writes the line, which reads the gate and the month in a SERIALIZABLE transaction.
            await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            try
            {
                var batch = await BatchAsync(kind, batchId, cancellationToken) ?? throw Refused(404, FinanceOpeningLateLedgerCodesV1.NotFound);
                var rows = await dbContext.OpeningLateLedgerDecisions.AsNoTracking()
                    .Where(row => row.BatchKind == kind && row.BatchId == batchId)
                    .OrderBy(row => row.LineNumber).ThenBy(row => row.Sequence).ToListAsync(cancellationToken);
                var waiting = await WaitingAsync(context, kind, batchId, batch.ContentSha256, await PendingAsync(kind, batchId, batch.Status, cancellationToken),
                    cancellationToken);
                var (state, lastDay, _) = await DeadlineAsync(scope.CompanyId, timeProvider.GetUtcNow(), cancellationToken);
                await RequireStillAsync(scope, cancellationToken);
                return new FinanceOpeningLateLedgerDecisionsV1(batchKind, batchId, batch.Version, batch.ContentSha256, [.. rows.Select(View)],
                    state, lastDay, [.. waiting.Take(FinanceOpeningLateLedgerFormatV1.MaximumLines)], waiting.Count);
            }
            catch (Exception exception) when (FinanceOpeningLedgerDay.IsDeadlock(exception))
            {
                await FinanceOpeningLedgerDay.RollbackVictimAsync(transaction);
                if (attempt >= Attempts) throw new FinanceOpeningLateLedgerException(503, FinanceOpeningLateLedgerCodesV1.OwnerUnavailable, exception);
            }
        }
    }

    public async Task<FinanceOpeningLateLedgerQueueV1> ListWaitingBatchesAsync(CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(ErpPermissions.FinanceOpeningBalancesPropose, cancellationToken);
        var context = new FinanceContext(scope.CompanyId, scope.ActorId, correlation.CorrelationId, null);
        for (var attempt = 1; ; attempt++)
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            try
            {
                var found = new List<FinanceOpeningLateLedgerQueueItemV1>();
                foreach (var (kind, batch) in await UnfinishedBatchesAsync(cancellationToken))
                {
                    var waiting = await WaitingAsync(context, kind, batch.Id, batch.ContentSha256,
                        await PendingAsync(kind, batch.Id, BatchApproved, cancellationToken), cancellationToken);
                    if (waiting.Count == 0) continue;
                    var open = await dbContext.OpeningLateLedgerDecisions.AsNoTracking()
                        .Where(row => row.BatchKind == kind && row.BatchId == batch.Id && row.Status == FinanceOpeningLateLedgerDecisionRow.Proposed)
                        .Select(row => row.LineNumber).ToListAsync(cancellationToken);
                    found.Add(new FinanceOpeningLateLedgerQueueItemV1(KindName(kind), batch.Id, batch.FileName, batch.LineCount, waiting.Count,
                        waiting.Count(line => open.Contains(line.LineNumber)), batch.SubmittedBy, batch.SubmittedAtUtc, batch.DecidedAtUtc));
                }

                await RequireStillAsync(scope, cancellationToken);
                return new FinanceOpeningLateLedgerQueueV1([.. found.OrderByDescending(item => item.ApprovedAtUtc).ThenBy(item => item.BatchId)
                    .Take(FinanceOpeningLateLedgerQueueV1.MaximumItems)], found.Count);
            }
            catch (Exception exception) when (FinanceOpeningLedgerDay.IsDeadlock(exception))
            {
                await FinanceOpeningLedgerDay.RollbackVictimAsync(transaction);
                if (attempt >= Attempts) throw new FinanceOpeningLateLedgerException(503, FinanceOpeningLateLedgerCodesV1.OwnerUnavailable, exception);
            }
        }
    }

    private sealed record UnfinishedBatch(Guid Id, string FileName, string ContentSha256, int LineCount, string SubmittedBy,
        DateTimeOffset SubmittedAtUtc, DateTimeOffset DecidedAtUtc);

    /// <summary>The approved batches of both kinds that still hold a line neither recorded nor taken out.</summary>
    private async Task<IReadOnlyList<(int Kind, UnfinishedBatch Batch)>> UnfinishedBatchesAsync(CancellationToken cancellationToken)
    {
        var items = await dbContext.OpenItemOpeningBatches.AsNoTracking()
            .Where(row => row.Status == BatchApproved && dbContext.OpenItemOpeningBatchLines.Any(line => line.BatchId == row.Id && !line.Released
                && !dbContext.OpenItems.Any(item => item.Id == line.OpenItemId)))
            .Select(row => new UnfinishedBatch(row.Id, row.FileName, row.ContentSha256, row.LineCount, row.SubmittedBy, row.SubmittedAtUtc,
                row.DecidedAtUtc!.Value)).ToListAsync(cancellationToken);
        var instruments = await dbContext.InstrumentOpeningBatches.AsNoTracking()
            .Where(row => row.Status == BatchApproved && dbContext.InstrumentOpeningBatchLines.Any(line => line.BatchId == row.Id && !line.Released
                && !dbContext.CustomerInstruments.Any(item => item.Id == line.InstrumentId)
                && !dbContext.GivenInstruments.Any(item => item.Id == line.InstrumentId)))
            .Select(row => new UnfinishedBatch(row.Id, row.FileName, row.ContentSha256, row.LineCount, row.SubmittedBy, row.SubmittedAtUtc,
                row.DecidedAtUtc!.Value)).ToListAsync(cancellationToken);
        return [.. items.Select(batch => (FinanceOpeningLateLedgerDecisionRow.OpenItemBatch, batch)),
            .. instruments.Select(batch => (FinanceOpeningLateLedgerDecisionRow.InstrumentBatch, batch))];
    }

    // ---- rules --------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Those of the pending lines that wait for a day, with their code: judged by the very rule that writes the line.
    /// </summary>
    private async Task<IReadOnlyList<FinanceOpeningLateLedgerWaitingLineV1>> WaitingAsync(FinanceContext context, int kind, Guid batchId,
        string contentSha256, IReadOnlyList<PendingLine> lines, CancellationToken cancellationToken)
    {
        var codes = await FinanceOpeningLedgerDay.WaitingAsync(dbContext, context, kind, batchId, contentSha256,
                [.. lines.Select(line => (line.LineNumber, line.CurrencyId))], cutoffs, releases, periods, timeProvider, cancellationToken)
            ?? throw Refused(503, FinanceOpeningLateLedgerCodesV1.OwnerUnavailable);
        return [.. lines.Where(line => codes.ContainsKey(line.LineNumber)).Select(line => new FinanceOpeningLateLedgerWaitingLineV1(
            line.LineNumber, line.DocumentNumber, line.PartyCode, line.LegalName, line.Amount, line.CurrencyCode, codes[line.LineNumber]))];
    }

    private async Task RequireUsableDayAsync(FinanceContext context, DateOnly day, CancellationToken cancellationToken)
    {
        if (await FinanceOpeningLedgerDay.CutoffAsync(cutoffs, context.CompanyId, cancellationToken) is not { } cutoff
            || !FinanceBusinessDay.TryToday(timeProvider, out var today))
            throw Refused(503, FinanceOpeningLateLedgerCodesV1.OwnerUnavailable);
        if (day <= cutoff || day > today) throw Refused(422, FinanceOpeningLateLedgerCodesV1.DayInvalid);
        switch (await FinanceOpeningLedgerDay.PeriodAsync(periods, context, day, cancellationToken))
        {
            case RecordPeriodOutcome.Open: return;
            case RecordPeriodOutcome.NotOpen: throw Refused(409, FinanceOpeningLateLedgerCodesV1.PeriodNotOpen);
            default: throw Refused(503, FinanceOpeningLateLedgerCodesV1.OwnerUnavailable);
        }
    }

    /// <summary>The last day, passed or not, and its setting's version; both are pinned on the proposal.</summary>
    private async Task<(DateOnly LastDay, long Version)> RequireLastDayAsync(Guid companyId, DateTimeOffset now,
        CancellationToken cancellationToken) => await DeadlineAsync(companyId, now, cancellationToken) switch
        {
            (FinanceOpeningLateLedgerDeadlineStatesV1.Open or FinanceOpeningLateLedgerDeadlineStatesV1.Passed, { } lastDay, { } version) => (lastDay, version),
            (FinanceOpeningLateLedgerDeadlineStatesV1.NotConfigured, _, _) =>
                throw Refused(409, FinanceOpeningLateLedgerCodesV1.DeadlineNotConfigured),
            _ => throw Refused(503, FinanceOpeningLateLedgerCodesV1.OwnerUnavailable),
        };

    private async Task<(string State, DateOnly? LastDay, long? Version)> DeadlineAsync(Guid companyId, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        FinanceOpeningLateTransferDeadlineAnswerV1? answer = null;
        try
        {
            if (deadlines is not null) answer = await deadlines.ReadAsync(companyId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException && !FinanceOpeningLedgerDay.IsDeadlock(exception))
        {
            answer = null;
        }

        if (answer is null or { Status: FinanceOpeningLateTransferDeadlineStatusV1.Unavailable }
            || !FinanceBusinessDay.TryDateOf(now, out var today))
            return (FinanceOpeningLateLedgerDeadlineStatesV1.Unavailable, null, null);
        if (answer is not { Status: FinanceOpeningLateTransferDeadlineStatusV1.Found, LastDay: { } lastDay })
            return (FinanceOpeningLateLedgerDeadlineStatesV1.NotConfigured, null, null);
        // A day whose setting version is unknown cannot be pinned on a proposal; 0 is the agreed default, which no one has changed.
        return answer.SettingsVersion is { } version and >= 0
            ? (today > lastDay ? FinanceOpeningLateLedgerDeadlineStatesV1.Passed : FinanceOpeningLateLedgerDeadlineStatesV1.Open, lastDay, version)
            : (FinanceOpeningLateLedgerDeadlineStatesV1.Unavailable, null, null);
    }

    private sealed record Batch(int Status, long Version, string ContentSha256, string PreparedBy);

    private sealed record PendingLine(int LineNumber, string DocumentNumber, string PartyCode, string LegalName, string Amount,
        Guid CurrencyId, string CurrencyCode);

    private async Task<Batch?> BatchAsync(int kind, Guid batchId, CancellationToken cancellationToken) =>
        kind == FinanceOpeningLateLedgerDecisionRow.OpenItemBatch
            ? await dbContext.OpenItemOpeningBatches.AsNoTracking().Where(row => row.Id == batchId)
                .Select(row => new Batch(row.Status, row.Version, row.ContentSha256, row.SubmittedBy)).SingleOrDefaultAsync(cancellationToken)
            : await dbContext.InstrumentOpeningBatches.AsNoTracking().Where(row => row.Id == batchId)
                .Select(row => new Batch(row.Status, row.Version, row.ContentSha256, row.SubmittedBy)).SingleOrDefaultAsync(cancellationToken);

    private async Task<PendingLine?> PendingLineAsync(int kind, Guid batchId, int batchStatus, int lineNumber, CancellationToken cancellationToken) =>
        (await PendingAsync(kind, batchId, batchStatus, cancellationToken, lineNumber)).SingleOrDefault();

    /// <summary>The approved batch's lines that are neither recorded nor taken out, by line number.</summary>
    private async Task<IReadOnlyList<PendingLine>> PendingAsync(int kind, Guid batchId, int batchStatus, CancellationToken cancellationToken,
        int? only = null) =>
        batchStatus != BatchApproved ? []
        : kind == FinanceOpeningLateLedgerDecisionRow.OpenItemBatch
            ? await dbContext.OpenItemOpeningBatchLines.AsNoTracking()
                .Where(line => line.BatchId == batchId && (only == null || line.LineNumber == only) && !line.Released
                    && !dbContext.OpenItems.Any(item => item.Id == line.OpenItemId))
                .OrderBy(line => line.LineNumber).Select(line => new PendingLine(line.LineNumber, line.DocumentNumber, line.PartyCode,
                    line.LegalName, line.OutstandingAmountText, line.CurrencyId, line.CurrencyCode)).ToListAsync(cancellationToken)
            : await dbContext.InstrumentOpeningBatchLines.AsNoTracking()
                .Where(line => line.BatchId == batchId && (only == null || line.LineNumber == only) && !line.Released
                    && !dbContext.CustomerInstruments.Any(item => item.Id == line.InstrumentId)
                    && !dbContext.GivenInstruments.Any(item => item.Id == line.InstrumentId))
                .OrderBy(line => line.LineNumber).Select(line => new PendingLine(line.LineNumber, line.SerialNumber, line.PartyCode,
                    line.LegalName, line.AmountText, line.CurrencyId, line.CurrencyCode)).ToListAsync(cancellationToken);

    // ---- transaction, authority, audit ---------------------------------------------------------------------------------

    /// <summary>One SERIALIZABLE transaction per attempt; a deadlock victim or a lost unique key reads everything again.</summary>
    private async Task<FinanceOpeningLateLedgerResultV1> RunAsync(Func<Task<FinanceOpeningLateLedgerResultV1>> work, string conflictCode,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            dbContext.ChangeTracker.Clear();
            await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            try
            {
                var result = await work();
                await transaction.CommitAsync(cancellationToken);
                dbContext.ChangeTracker.Clear();
                return result;
            }
            catch (Exception exception)
            {
                await FinanceOpeningLedgerDay.RollbackVictimAsync(transaction);
                dbContext.ChangeTracker.Clear();
                var lost = exception is DbUpdateConcurrencyException
                    or DbUpdateException { InnerException: SqlException { Number: 2601 or 2627 } };
                if (!lost && !FinanceOpeningLedgerDay.IsDeadlock(exception)) throw;
                if (attempt >= Attempts) throw new FinanceOpeningLateLedgerException(409, conflictCode, exception);
            }
        }
    }

    private async Task SaveAsync(Scope scope, CancellationToken cancellationToken)
    {
        await dbContext.SaveChangesAsync(cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
    }

    private void Audit(Scope scope, FinanceContext context, CommandMetadata metadata, FinanceOpeningLateLedgerDecisionRow row,
        string eventType, string operation, long? versionBefore, string before, string reason) =>
        auditEvents.Enqueue(new AuditEventDraft(scope.CompanyId, eventType, EntityType, row.Id.ToString("D"), operation, versionBefore,
            row.Version, AuditActorTypes.User, scope.ActorId, scope.Permission, scope.RoleCodes, before,
            JsonSerializer.Serialize(View(row), Json), reason,
            JsonSerializer.Serialize(new { rule = "FNS-D310", row.ProposedBy, row.DecidedBy, row.NotInOpening }, Json),
            AuditAiInvolvement.None, AiContextJson: null, correlation.SourceChannel, correlation.ClientIpAddress, correlation.UserAgent,
            context.CorrelationId, context.CausationId, metadata.IdempotencyKey));

    private async Task<Scope> RequireCommandAsync(string permission, FinanceContext context, CommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        var scope = await RequireAsync(permission, cancellationToken);
        if (context.CompanyId != scope.CompanyId || !string.Equals(context.ActorId, scope.ActorId, StringComparison.Ordinal))
            throw Refused(403, "forbidden");
        if (string.IsNullOrWhiteSpace(metadata.IdempotencyKey) || metadata.IdempotencyKey.Trim().Length > 128
            || string.IsNullOrWhiteSpace(context.CorrelationId))
            throw Refused(400, FinanceOpeningLateLedgerCodesV1.ValidationFailed);
        return scope;
    }

    private async Task<Scope> RequireAsync(string permission, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(currentUser.UserId)) throw Refused(401, "unauthenticated");
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || !currentUser.CanAccessCompany(companyContext.CompanyId))
            throw Refused(403, "forbidden");
        var companyId = companyContext.CompanyId;
        var actorId = currentUser.UserId;
        var granted = await authority.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
        if (!granted.IsGranted || !granted.IsCompanyWide || !companyContext.IsResolved || companyContext.CompanyId != companyId
            || !string.Equals(currentUser.UserId, actorId, StringComparison.Ordinal))
            throw Refused(403, "forbidden");
        return new Scope(companyId, actorId, [.. granted.RoleCodes.Order(StringComparer.Ordinal)], permission);
    }

    private async Task RequireStillAsync(Scope scope, CancellationToken cancellationToken)
    {
        var current = await RequireAsync(scope.Permission, cancellationToken);
        if (current.CompanyId != scope.CompanyId || !string.Equals(current.ActorId, scope.ActorId, StringComparison.Ordinal))
            throw Refused(403, "forbidden");
    }

    private static FinanceOpeningLateLedgerException Refused(int status, string code) => new(status, code);

    private static string? ReasonOf(string? text) =>
        string.IsNullOrWhiteSpace(text) || text.Trim().Length > FinanceOpeningLateLedgerFormatV1.ReasonMaximumLength ? null : text.Trim();

    private static int KindOf(string? kind) => kind switch
    {
        FinanceOpeningLateLedgerFormatV1.OpenItems => FinanceOpeningLateLedgerDecisionRow.OpenItemBatch,
        FinanceOpeningLateLedgerFormatV1.Instruments => FinanceOpeningLateLedgerDecisionRow.InstrumentBatch,
        _ => throw Refused(400, FinanceOpeningLateLedgerCodesV1.ValidationFailed),
    };

    private static string KindName(int kind) => kind == FinanceOpeningLateLedgerDecisionRow.OpenItemBatch
        ? FinanceOpeningLateLedgerFormatV1.OpenItems : FinanceOpeningLateLedgerFormatV1.Instruments;

    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>A replayed proposal answers what the proposal answered, even when it was decided meanwhile.</summary>
    private static FinanceOpeningLateLedgerDecisionV1 ProposedView(FinanceOpeningLateLedgerDecisionRow row) => View(row) with
    {
        Status = FinanceOpeningLateLedgerFormatV1.Proposed, DecidedBy = null, DecidedAtUtc = null, DecisionReason = null, Version = 1,
    };

    private static FinanceOpeningLateLedgerDecisionV1 View(FinanceOpeningLateLedgerDecisionRow row) => new(row.Id,
        KindName(row.BatchKind), row.BatchId, row.Sequence, row.LedgerOn, row.Reason, row.NotInOpening,
        row.Status switch
        {
            FinanceOpeningLateLedgerDecisionRow.Approved => FinanceOpeningLateLedgerFormatV1.Approved,
            FinanceOpeningLateLedgerDecisionRow.Rejected => FinanceOpeningLateLedgerFormatV1.Rejected,
            _ => FinanceOpeningLateLedgerFormatV1.Proposed,
        },
        row.ProposedBy, row.ProposedAtUtc, row.DecidedBy, row.DecidedAtUtc, row.DecisionReason, row.Version,
        row.AppliedLastDay, row.AppliedLastDayVersion, row.LineNumber, row.ContentSha256, row.BatchVersion);
}
