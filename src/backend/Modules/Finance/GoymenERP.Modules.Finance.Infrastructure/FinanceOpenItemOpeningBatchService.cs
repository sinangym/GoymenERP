using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using GoymenERP.BuildingBlocks.Multitenancy;
using DecimalEntryText = GoymenERP.BuildingBlocks.Quantities.DecimalEntryText;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// W5-MIGRASYON/CUTOVER P2-e (YOL-D51, YOL-D52, YOL-D54, YOL-D55, YOL-D81, DEC-MIG-001, FNS-D23): the open receivables and
/// payables files as hash-bound batches.
/// <list type="bullet">
/// <item><b>Preview</b> (<c>finance.opening-balances.propose</c>): parses the template exactly, resolves each Cari code
/// through the Cari owner (receivables: the ERP code or the Mikro sales code, Customer role; payables: the ERP code or the
/// Mikro purchase code, Supplier role), requires one of Settings' money currencies by code (the line's own currency, never
/// converted), exact positive amounts with the open amount not above the document amount, valid dates, and refuses duplicate
/// source records and documents in the file or in another live batch, and an account that already has a live party opening
/// balance in that currency (the opening is recorded once). It writes nothing.</item>
/// <item><b>Submit</b> (same permission, Settings opening period open): the same bytes and the hash the preparer saw.</item>
/// <item><b>Decide</b> (<c>finance.opening-balances.approve</c>, period open): a different person approves or rejects the
/// whole file at the version and hash seen. Before an approval every line is checked again (stale → 409, nothing changes).
/// The approval writes one open item admission receipt; each line then records one open item in its own transaction with
/// the line's derived id, the source kind that fixes its direction, the document date as its economic date, its due date
/// and its ledger day (FNS-D310, <see cref="FinanceOpeningLedgerDay"/>: the cut-off day, or the approved late day). A line refused after the re-check stops the run (409 apply_refused); the approver excludes it with a reason
/// (YOL-D55) or continues. A rejection releases the lines.</item>
/// </list>
/// </summary>
public sealed partial class FinanceOpenItemOpeningBatchService(
    FinanceDbContext dbContext,
    IFinanceOpeningPartyCodePortV1 parties,
    ISettingsMoneyCandidateReader currencies,
    IFinanceOpeningPeriodReader openingPeriod,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IErpAuthorityRevalidationService authority,
    IAuditEventCollector auditEvents,
    ICorrelationContext correlation,
    TimeProvider timeProvider,
    IFinanceOpeningJournalGateReadPortV1 openingGate,
    IFinanceOpeningLateTransferDeadlineReadPortV1 lateDeadline,
    IFinanceOpeningCutoffDateReadPortV1? openingCutoff = null,
    IFinanceOpeningReleaseReadPortV1? openingRelease = null,
    IFinanceOpeningLedgerPeriodPortV1? recordPeriods = null) : IFinanceOpenItemOpeningBatchServiceV1
{
    private const int SourceSystemMaximumLength = 32;
    private const int SourceIdMaximumLength = 128;
    private const int CodeMaximumLength = 128;
    private const int DocumentNumberMaximumLength = 64;
    private const int CurrencyCodeMaximumLength = 16;
    private const int AmountMaximumLength = 64;
    private const int ReasonMaximumLength = 1000;
    private const int LegalNameMaximumLength = 300;
    internal const int ReceivablesTemplate = 1;
    internal const int PayablesTemplate = 2;

    public async Task<FinanceOpenItemOpeningPreviewV1> PreviewAsync(string templateKind, string fileName, byte[] content,
        CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(ErpPermissions.FinanceOpeningBalancesPropose, cancellationToken);
        var late = await GateReleasedAsync(scope, cancellationToken);
        return (await AnalyzeAsync(scope, TemplateOf(templateKind), fileName ?? "", content, late, cancellationToken)).Preview;
    }

    public async Task<FinanceOpenItemOpeningSubmitResultV1> SubmitAsync(string templateKind, string fileName, byte[] content,
        string expectedContentSha256, FinanceContext context, CommandMetadata metadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        var template = TemplateOf(templateKind);
        var scope = await RequireCommandAsync(ErpPermissions.FinanceOpeningBalancesPropose, context, metadata, cancellationToken);
        var key = metadata.IdempotencyKey.Trim();
        var sha = Convert.ToHexStringLower(SHA256.HashData(content));
        var batchId = Derive(scope.CompanyId, "batch", $"{template}\n{sha}\n{key}");
        var payloadHash = PayloadHash(new { batchId, template, sha, fileName = (fileName ?? "").Trim(), expectedContentSha256 });
        if (await FindReplayAsync(SubmitCommand, KeyHash(key), payloadHash, scope, cancellationToken) is { } replay)
            return new FinanceOpenItemOpeningSubmitResultV1(replay.View, true, replay.CorrelationId);
        await RequireOpenPeriodAsync(scope, cancellationToken);
        var late = await GateReleasedAsync(scope, cancellationToken);
        var analysis = await AnalyzeAsync(scope, template, fileName ?? "", content, late, cancellationToken, batchId);
        if (!string.Equals(analysis.Preview.ContentSha256, expectedContentSha256, StringComparison.Ordinal))
            throw new FinanceOpenItemOpeningBatchException(409, FinanceOpenItemOpeningBatchCodesV1.HashMismatch);
        if (analysis.Preview.Issues.Count > 0)
            throw new FinanceOpenItemOpeningBatchException(422, FinanceOpenItemOpeningBatchCodesV1.HasIssues, analysis.Preview.Issues);
        var answer = await StoreSubmissionAsync(scope, context, metadata, payloadHash, batchId, template, analysis, cancellationToken);
        return new FinanceOpenItemOpeningSubmitResultV1(answer.View, answer.Replayed, answer.CorrelationId);
    }

    public async Task<FinanceOpenItemOpeningDecisionOutcomeV1> DecideAsync(Guid batchId, DecideFinanceOpenItemOpeningBatchV1 request,
        FinanceContext context, CommandMetadata metadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireCommandAsync(ErpPermissions.FinanceOpeningBalancesApprove, context, metadata, cancellationToken);
        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (!request.Approve && reason is null || reason?.Length > ReasonMaximumLength)
            throw new FinanceOpenItemOpeningBatchException(400, FinanceOpenItemOpeningBatchCodesV1.ReasonRequired);
        var keyHash = KeyHash(metadata.IdempotencyKey.Trim());
        // kural (rule B): the acknowledged completion lines are part of the request hash only when present, so a decision of a
        // batch without completions hashes exactly as before and its old keys replay the same.
        int[] acknowledged = [.. (request.AcknowledgedCompletionLines ?? []).Order()];
        var payloadHash = acknowledged.Length == 0
            ? PayloadHash(new { batchId, request.Approve, request.ExpectedVersion, request.ContentSha256, reason })
            : PayloadHash(new { batchId, request.Approve, request.ExpectedVersion, request.ContentSha256, reason, acknowledged });
        var stored = await FindReplayAsync(DecideCommand, keyHash, payloadHash, scope, cancellationToken);
        if (stored is null)
        {
            var awaitingPeriod = false;
            if (request.Approve)
            {
                await RequireOpenPeriodAsync(scope, cancellationToken);
                var current = await ReadBatchAsync(batchId, cancellationToken);
                if (current is { Status: BatchSubmitted or BatchAwaitingPeriod })
                {
                    // kural + YOL-D152 + YOL-D264: an approval after the opening journal is a late one — the gate unreadable
                    // or the last day unreadable refuses; a late approval needs its reason; the period closed makes it wait.
                    var outcome = (await LateStateAsync(scope, cancellationToken)).At(timeProvider.GetUtcNow());
                    if (outcome == FinanceOpeningLateTransferOutcomeV1.GateUnavailable)
                        throw new FinanceOpenItemOpeningBatchException(503, FinanceOpenItemOpeningBatchCodesV1.LateGateUnavailable);
                    if (FinanceOpeningLateTransferRulesV1.IsLate(outcome) && reason is null)
                        throw new FinanceOpenItemOpeningBatchException(400, FinanceOpenItemOpeningBatchCodesV1.LateReasonRequired);
                    if (outcome == FinanceOpeningLateTransferOutcomeV1.LastDayUnavailable)
                        throw new FinanceOpenItemOpeningBatchException(503, FinanceOpenItemOpeningBatchCodesV1.LateLastDayUnavailable);
                    awaitingPeriod = outcome == FinanceOpeningLateTransferOutcomeV1.LateAwaitingPeriodDecision;
                }

                // kural (rule B): every completion line's declaration contradicts the opening record, so the approval names each
                // completion line it acknowledges — none missing, none extra; else nothing is written and the batch stays.
                if (current is { Status: BatchSubmitted or BatchAwaitingPeriod })
                {
                    var completionLines = (await LinesAsync(batchId, cancellationToken))
                        .Where(line => line.CompletesBatchId is not null).Select(line => line.LineNumber).ToHashSet();
                    if (acknowledged.Distinct().Count() != acknowledged.Length || acknowledged.Any(number => !completionLines.Contains(number)))
                        throw new FinanceOpenItemOpeningBatchException(400, FinanceOpenItemOpeningBatchCodesV1.CompletionAcknowledgementInvalid);
                    if (completionLines.Any(number => !acknowledged.Contains(number)))
                        throw new FinanceOpenItemOpeningBatchException(400, FinanceOpenItemOpeningBatchCodesV1.CompletionAcknowledgementRequired);
                }

                if (current is { Status: BatchSubmitted or BatchAwaitingPeriod } waiting
                    && waiting.Version == request.ExpectedVersion
                    && string.Equals(waiting.ContentSha256, request.ContentSha256, StringComparison.Ordinal)
                    && !string.Equals(waiting.SubmittedBy, scope.ActorId, StringComparison.Ordinal))
                {
                    var stale = await InspectAsync(scope, waiting.TemplateKind, await LinesAsync(batchId, cancellationToken), cancellationToken);
                    if (stale.Count > 0 && (await ReadBatchAsync(batchId, cancellationToken))?.Status is BatchSubmitted or BatchAwaitingPeriod)
                        throw new FinanceOpenItemOpeningBatchException(409, FinanceOpenItemOpeningBatchCodesV1.Stale,
                            [.. stale.Select(block => new FinanceOpenItemOpeningIssueV1(block.LineNumber, block.Field, block.Code))]);
                }
            }

            stored = await StoreDecisionAsync(scope, context, metadata, keyHash, payloadHash, batchId, request, reason, awaitingPeriod,
                cancellationToken);
        }

        if (stored.View.Status != FinanceOpenItemOpeningBatchStatusesV1.Approved)
            return Outcome(new FinanceOpenItemOpeningDecisionResultV1(stored.View, 0, 0), stored);
        await ContinueAsync(scope, context, metadata, batchId, cancellationToken);
        return Outcome(Result(await ViewAsync(batchId, cancellationToken)), stored);
    }

    public async Task<FinanceOpenItemOpeningBatchViewV1> ReadAsync(Guid batchId, bool forDecision, CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(Reader(forDecision), cancellationToken);
        var view = await ViewAsync(batchId, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        return view;
    }

    public async Task<FinanceOpenItemOpeningLinesV1> ReadLinesAsync(Guid batchId, bool forDecision, int offset, int limit,
        CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(Reader(forDecision), cancellationToken);
        if (offset < 0 || limit is < 1 or > FinanceOpenItemOpeningBatchFormatV1.MaximumLinesPerPage)
            throw new FinanceOpenItemOpeningBatchException(400, FinanceOpenItemOpeningBatchCodesV1.PageInvalid);
        var page = await LinePageAsync(batchId, offset, limit, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        return page;
    }

    public async Task<FinanceOpenItemOpeningQueueV1> ListForDecisionAsync(CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(ErpPermissions.FinanceOpeningBalancesApprove, cancellationToken);
        var items = await ListOpenAsync(FinanceOpenItemOpeningQueueV1.MaximumItems, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        return new FinanceOpenItemOpeningQueueV1(items);
    }

    public async Task<FinanceOpenItemOpeningPendingLinesV1> ReadPendingLinesAsync(Guid batchId, CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(ErpPermissions.FinanceOpeningBalancesApprove, cancellationToken);
        var view = await ViewAsync(batchId, cancellationToken);
        if (view.Status != FinanceOpenItemOpeningBatchStatusesV1.Approved || view.AppliedLines + view.ExcludedLines >= view.LineCount)
            throw new FinanceOpenItemOpeningBatchException(409, FinanceOpenItemOpeningBatchCodesV1.NotIncomplete);
        var pending = await PendingLinesAsync(batchId, int.MaxValue, cancellationToken);
        var batch = await ReadBatchAsync(batchId, cancellationToken)
            ?? throw new FinanceOpenItemOpeningBatchException(404, FinanceOpenItemOpeningBatchCodesV1.NotFound);
        LineBlock[] blocks = [.. await BlocksAsync(scope, batch, pending, cancellationToken),
            .. await WaitingBlocksAsync(new FinanceContext(scope.CompanyId, scope.ActorId, correlation.CorrelationId, null), batchId,
                batch.ContentSha256, pending, cancellationToken)];
        var completions = await CompletionsOfAsync(pending, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        return new FinanceOpenItemOpeningPendingLinesV1(view.BatchId, view.Version, [.. pending.Select(line =>
            new FinanceOpenItemOpeningPendingLineV1(line.LineNumber, line.SourceSystem, line.SourceId, line.PartyCode, line.LegalName,
                line.ItemKind, line.DocumentNumber, line.CurrencyCode, line.OutstandingAmountText,
                [.. blocks.Where(block => block.LineNumber == line.LineNumber)
                    .Select(block => new FinanceOpenItemOpeningBlockV1(block.Field, block.Code))],
                completions.GetValueOrDefault(line.LineNumber)))]);
    }

    /// <summary>kural: the batch's completion lines with the server's five numbers (approver's review and acknowledgement).</summary>
    public async Task<FinanceOpenItemOpeningCompletionsV1> ReadCompletionsAsync(Guid batchId, CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(ErpPermissions.FinanceOpeningBalancesApprove, cancellationToken);
        var batch = await ReadBatchAsync(batchId, cancellationToken)
            ?? throw new FinanceOpenItemOpeningBatchException(404, FinanceOpenItemOpeningBatchCodesV1.NotFound);
        var completions = await CompletionsOfAsync(await LinesAsync(batchId, cancellationToken), cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        return new FinanceOpenItemOpeningCompletionsV1(batch.Id, batch.Version, [.. completions.Values.OrderBy(item => item.LineNumber)]);
    }

    /// <summary>
    /// The pending lines that wait for a ledger day (FNS-D310), as blocks: the approver sees them beside the others and may take
    /// such a line out with a reason instead of waiting for its late day.
    /// </summary>
    private async Task<IReadOnlyList<LineBlock>> WaitingBlocksAsync(FinanceContext context, Guid batchId, string contentSha256,
        IReadOnlyList<FinanceOpenItemOpeningBatchLineRow> pending, CancellationToken cancellationToken)
    {
        var waiting = await FinanceOpeningLedgerDay.ReadWaitingAsync(dbContext, context, FinanceOpeningLateLedgerDecisionRow.OpenItemBatch,
                batchId, contentSha256, [.. pending.Select(line => (line.LineNumber, line.CurrencyId))], openingCutoff, openingRelease,
                recordPeriods, timeProvider, cancellationToken)
            ?? throw new FinanceOpenItemOpeningBatchException(503, FinanceOpenItemOpeningBatchCodesV1.OwnerUnavailable);
        return [.. waiting.OrderBy(line => line.Key).Select(line => new LineBlock(line.Key, "ledgerOn", line.Value))];
    }

    public async Task<FinanceOpenItemOpeningDecisionOutcomeV1> ExcludeLinesAsync(Guid batchId, ExcludeFinanceOpenItemOpeningLinesV1 request,
        FinanceContext context, CommandMetadata metadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireCommandAsync(ErpPermissions.FinanceOpeningBalancesApprove, context, metadata, cancellationToken);
        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (reason is null || reason.Length > ReasonMaximumLength)
            throw new FinanceOpenItemOpeningBatchException(400, FinanceOpenItemOpeningBatchCodesV1.ReasonRequired);
        var numbers = request.LineNumbers ?? [];
        if (numbers.Count == 0 || numbers.Distinct().Count() != numbers.Count)
            throw new FinanceOpenItemOpeningBatchException(400, FinanceOpenItemOpeningBatchCodesV1.LinesRequired);
        int[] ordered = [.. numbers.Order()];
        var keyHash = KeyHash(metadata.IdempotencyKey.Trim());
        var payloadHash = PayloadHash(new { batchId, request.ExpectedVersion, request.ContentSha256, Lines = ordered, reason });
        var stored = await FindReplayAsync(ExcludeCommand, keyHash, payloadHash, scope, cancellationToken);
        if (stored is null)
        {
            await RequireOpenPeriodAsync(scope, cancellationToken);
            var blocked = new HashSet<int>();
            var approvedDays = await FinanceOpeningLedgerDay.ApprovedDecisionsAsync(dbContext,
                FinanceOpeningLateLedgerDecisionRow.OpenItemBatch, batchId, ordered, cancellationToken);
            if (await ReadBatchAsync(batchId, cancellationToken) is { Status: BatchApproved } found)
            {
                var pending = await PendingLinesAsync(batchId, int.MaxValue, cancellationToken);
                blocked.UnionWith((await BlocksAsync(scope, found, pending, cancellationToken)).Select(block => block.LineNumber));
                if (ordered.Any(number => !blocked.Contains(number)))
                    blocked.UnionWith((await WaitingBlocksAsync(context, batchId, found.ContentSha256, pending, cancellationToken))
                        .Select(block => block.LineNumber));
            }
            stored = await StoreExclusionAsync(scope, context, metadata, keyHash, payloadHash, batchId, request, ordered, reason, blocked,
                approvedDays, cancellationToken);
        }

        await ContinueAsync(scope, context, metadata, batchId, cancellationToken);
        return Outcome(Result(await ViewAsync(batchId, cancellationToken)), stored);
    }

    /// <summary>
    /// The blocks of pending lines: the approval's re-check (<see cref="InspectAsync"/>) and the late-transfer rule for the
    /// batch's own approval instant (a line after the last day without an approved late-day decision (FNS-D310), a line waiting for a period decision,
    /// or an unreadable gate / last day).
    /// </summary>
    private async Task<IReadOnlyList<LineBlock>> BlocksAsync(Scope scope, FinanceOpenItemOpeningBatchRow batch,
        IReadOnlyList<FinanceOpenItemOpeningBatchLineRow> lines, CancellationToken cancellationToken)
    {
        var blocks = (await InspectAsync(scope, batch.TemplateKind, lines, cancellationToken)).ToList();
        if (lines.Count == 0 || batch.DecidedAtUtc is not { } approvedAtUtc) return blocks;
        var outcome = (await LateStateAsync(scope, cancellationToken)).At(approvedAtUtc);
        var decided = outcome == FinanceOpeningLateTransferOutcomeV1.LateAfterLastDay
            ? await FinanceOpeningLateTransfer.DecidedLinesAsync(dbContext, FinanceOpeningLateLedgerDecisionRow.OpenItemBatch, batch.Id, batch.ContentSha256,
                lines.Select(line => line.LineNumber), cancellationToken)
            : new HashSet<int>();
        foreach (var line in lines)
            if (FinanceOpeningLateTransfer.LineBlock(outcome, decided.Contains(line.LineNumber),
                    !string.IsNullOrWhiteSpace(batch.DecisionReason)) is { } code)
                blocks.Add(new LineBlock(line.LineNumber, "*", code));
        return [.. blocks.OrderBy(block => block.LineNumber).ThenBy(block => block.Field, StringComparer.Ordinal)];
    }

    private async Task<FinanceOpeningLateTransfer.State> LateStateAsync(Scope scope, CancellationToken cancellationToken)
    {
        var state = await FinanceOpeningLateTransfer.ReadAsync(openingGate, lateDeadline, scope.CompanyId, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        return state;
    }

    /// <summary>
    /// kural: whether a batch prepared now is a late one (the opening journal is posted). An unreadable gate refuses the
    /// preview and the submission (503), never assumed normal.
    /// </summary>
    private async Task<bool> GateReleasedAsync(Scope scope, CancellationToken cancellationToken)
    {
        var state = await LateStateAsync(scope, cancellationToken);
        return state.Gate.Status switch
        {
            FinanceOpeningJournalGateStatusV1.Posted when state.Gate.PostedAtUtc is not null => true,
            FinanceOpeningJournalGateStatusV1.NotPosted => false,
            _ => throw new FinanceOpenItemOpeningBatchException(503, FinanceOpenItemOpeningBatchCodesV1.LateGateUnavailable),
        };
    }

    /// <summary>
    /// Records what is still pending after a decision or an exclusion. With nothing pending (a replay of a finished batch,
    /// or an exclusion of the last blocked lines) no open item is written, so the period gate does not run and a replay
    /// after the opening period closed is still a replay; only a stale stop code is cleared (a no-op when there is none).
    /// </summary>
    private async Task ContinueAsync(Scope scope, FinanceContext context, CommandMetadata metadata, Guid batchId,
        CancellationToken cancellationToken)
    {
        if ((await PendingLinesAsync(batchId, 1, cancellationToken)).Count == 0)
        {
            await RecordApplyOutcomeAsync(scope, context, metadata, batchId, null, cancellationToken);
            return;
        }

        await RequireOpenPeriodAsync(scope, cancellationToken);
        await ApplyAsync(scope, context, metadata, batchId, cancellationToken);
    }

    /// <summary>
    /// Records the batch's pending lines (at most <see cref="FinanceOpenItemOpeningBatchFormatV1.MaximumLinesPerApply"/> per
    /// call), each in its own transaction; blocked lines are kept as the batch's failure code and answered 409 apply_refused.
    /// </summary>
    private async Task ApplyAsync(Scope scope, FinanceContext context, CommandMetadata metadata, Guid batchId,
        CancellationToken cancellationToken)
    {
        var batch = await ReadBatchAsync(batchId, cancellationToken)
            ?? throw new FinanceOpenItemOpeningBatchException(404, FinanceOpenItemOpeningBatchCodesV1.NotFound);
        var pending = await PendingLinesAsync(batchId, FinanceOpenItemOpeningBatchFormatV1.MaximumLinesPerApply, cancellationToken);
        var blocks = (await BlocksAsync(scope, batch, pending, cancellationToken)).ToList();
        foreach (var line in pending.Where(line => blocks.All(block => block.LineNumber != line.LineNumber)))
        {
            await RequireStillAsync(scope, cancellationToken);
            if (await RecordLineAsync(scope, context, metadata, batchId, line.LineNumber, cancellationToken) is { } refused)
                blocks.Add(new LineBlock(line.LineNumber, "*", refused));
        }

        await RequireStillAsync(scope, cancellationToken);
        var first = blocks.OrderBy(block => block.LineNumber).FirstOrDefault();
        await RecordApplyOutcomeAsync(scope, context, metadata, batchId, first?.Code, cancellationToken);
        if (first is not null)
            throw new FinanceOpenItemOpeningBatchException(409, FinanceOpenItemOpeningBatchCodesV1.ApplyRefused,
                [.. blocks.OrderBy(block => block.LineNumber).ThenBy(block => block.Field, StringComparer.Ordinal)
                    .Select(block => new FinanceOpenItemOpeningIssueV1(block.LineNumber, block.Field, block.Code))]);
    }

    /// <summary>
    /// The approval's checks over stored lines: the account answers by its ERP code as the same active account with the role
    /// the template needs, the currency is still one of Settings' money currencies, and no live party opening balance has
    /// appeared for the account in that currency.
    /// </summary>
    private async Task<IReadOnlyList<LineBlock>> InspectAsync(Scope scope, int template,
        IReadOnlyList<FinanceOpenItemOpeningBatchLineRow> lines, CancellationToken cancellationToken)
    {
        if (lines.Count == 0) return [];
        // YOL-D259 reverse side, read before the Cari answers: the line apply checks the same again in its own transaction.
        var blocks = new List<LineBlock>();
        var invoiceLines = lines.Where(line => IsInvoiceKind(line.OpenItemSourceKind)).ToArray();
        if (invoiceLines.Length > 0)
            blocks.AddRange(await InvoiceLineBlocksAsync([.. invoiceLines.Select(Probe)],
                await RequireOpeningCutoffAsync(scope, cancellationToken), cancellationToken));
        var resolved = await ResolvePartiesAsync(scope, [.. lines.Select(line => line.PartyCode).Distinct(StringComparer.Ordinal)],
            cancellationToken);
        var candidates = await CurrencyCandidatesAsync(scope, cancellationToken);
        var balances = await PartyOpeningBalancesAsync([.. lines.Select(line => line.CompanyAccountId).Distinct()], cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        foreach (var line in lines)
        {
            var account = resolved.SingleOrDefault(answer => answer.Code == line.PartyCode
                && answer.MatchedBy == FinanceOpeningPartyCodeMatchV1.PartyCode && answer.CompanyAccountId == line.CompanyAccountId);
            var partyCode = account is null || account.PartyId != line.PartyId ? FinanceOpenItemOpeningBatchCodesV1.PartyUnknown
                : !account.PartyIsActive ? FinanceOpenItemOpeningBatchCodesV1.PartyInactive
                : !account.AccountIsActive ? FinanceOpenItemOpeningBatchCodesV1.AccountInactive
                : !HasRole(template, account) ? FinanceOpenItemOpeningBatchCodesV1.PartyRoleMissing
                : null;
            if (partyCode is not null) blocks.Add(new LineBlock(line.LineNumber, "partyCode", partyCode));
            if (!candidates.Any(candidate => candidate.CurrencyId == line.CurrencyId))
                blocks.Add(new LineBlock(line.LineNumber, "currencyCode", FinanceOpenItemOpeningBatchCodesV1.CurrencyUnknown));
            if (balances.Contains((line.CompanyAccountId, line.CurrencyId)))
                blocks.Add(new LineBlock(line.LineNumber, "partyCode", FinanceOpenItemOpeningBatchCodesV1.PartyOpeningBalanceExists));
        }

        return [.. blocks.OrderBy(block => block.LineNumber).ThenBy(block => block.Field, StringComparer.Ordinal)];
    }

    private async Task<Analysis> AnalyzeAsync(Scope scope, int template, string fileName, byte[] content, bool late,
        CancellationToken cancellationToken, Guid? batchId = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        var name = fileName.Trim();
        if (name.Length is 0 or > 260 || name.Any(char.IsControl))
            throw new FinanceOpenItemOpeningBatchException(400, FinanceOpenItemOpeningBatchCodesV1.FileInvalid);
        if (content.Length == 0) throw new FinanceOpenItemOpeningBatchException(400, FinanceOpenItemOpeningBatchCodesV1.Empty);
        if (content.Length > FinanceOpenItemOpeningBatchFormatV1.MaximumFileBytes)
            throw new FinanceOpenItemOpeningBatchException(400, FinanceOpenItemOpeningBatchCodesV1.TooLarge);
        var sha = Convert.ToHexStringLower(SHA256.HashData(content));
        var id = batchId ?? Derive(scope.CompanyId, "batch", $"{template}\n{sha}");
        var rows = FinanceOpeningCsv.Parse(content, out var lineNumbers)
            ?? throw new FinanceOpenItemOpeningBatchException(400, FinanceOpenItemOpeningBatchCodesV1.FileInvalid);
        // kural: the 12 columns, or exactly those followed by the two optional completion columns; anything else is refused.
        var header = rows.Count == 0 ? [] : rows[0].Select(cell => cell.Trim()).ToArray();
        var width = header.SequenceEqual(FinanceOpenItemOpeningBatchFormatV1.Columns, StringComparer.Ordinal)
            ? FinanceOpenItemOpeningBatchFormatV1.Columns.Count
            : header.SequenceEqual(FinanceOpenItemOpeningBatchFormatV1.ColumnsWithCompletion, StringComparer.Ordinal)
                ? FinanceOpenItemOpeningBatchFormatV1.ColumnsWithCompletion.Count
                : throw new FinanceOpenItemOpeningBatchException(400, FinanceOpenItemOpeningBatchCodesV1.HeaderInvalid);
        if (rows.Count == 1) throw new FinanceOpenItemOpeningBatchException(400, FinanceOpenItemOpeningBatchCodesV1.Empty);
        if (rows.Count - 1 > FinanceOpenItemOpeningBatchFormatV1.MaximumLines)
            throw new FinanceOpenItemOpeningBatchException(400, FinanceOpenItemOpeningBatchCodesV1.TooLarge);

        var issues = new List<FinanceOpenItemOpeningIssueV1>();
        var warnings = new List<FinanceOpenItemOpeningIssueV1>();
        var parsed = new List<ParsedLine>();
        var templateItemKinds = FinanceOpenItemOpeningBatchFormatV1.ItemKindsOf(TemplateName(template));
        for (var index = 1; index < rows.Count; index++)
        {
            var lineNumber = lineNumbers[index];
            var cells = rows[index];
            if (cells.Count != width)
            {
                issues.Add(new FinanceOpenItemOpeningIssueV1(lineNumber, "*", FinanceOpenItemOpeningBatchCodesV1.FileInvalid));
                continue;
            }

            string Cell(int column) => cells[column].Trim();
            var documentDate = ParseDate(Cell(5), "documentDate", required: true);
            // P2-e3 (YOL-D115): a dishonoured cheque / protested note carries its dishonour / protest day as its due date.
            var dishonoured = Cell(3) == FinanceOpenItemOpeningBatchFormatV1.ItemDishonouredInstrument;
            var dueOn = ParseDate(Cell(6), "dueOn", required: dishonoured);
            var line = new ParsedLine(lineNumber, Cell(0), Cell(1), Cell(2), Cell(3), Cell(4), documentDate, dueOn, Cell(7), Cell(8), Cell(9),
                Cell(10), Cell(11), width > 12 ? Cell(12) : "", width > 12 ? Cell(13) : "");
            Require(line.SourceSystem, "sourceSystem", SourceSystemMaximumLength);
            if (!line.SourceSystem.All(char.IsAscii)) Add(issues, lineNumber, "sourceSystem", FinanceOpenItemOpeningBatchCodesV1.SourceSystemNotAscii);
            Require(line.SourceId, "sourceId", SourceIdMaximumLength);
            Require(line.PartyCode, "partyCode", CodeMaximumLength);
            if (line.ItemKind.Length == 0) Add(issues, lineNumber, "kalemTuru", FinanceOpenItemOpeningBatchCodesV1.Required);
            else if (!FinanceOpenItemOpeningBatchFormatV1.ItemKinds.Contains(line.ItemKind, StringComparer.Ordinal))
                Add(issues, lineNumber, "kalemTuru", FinanceOpenItemOpeningBatchCodesV1.ValueInvalid);
            else if (!templateItemKinds.Contains(line.ItemKind, StringComparer.Ordinal))
                Add(issues, lineNumber, "kalemTuru", FinanceOpenItemOpeningBatchCodesV1.ItemKindNotInTemplate);
            Require(line.DocumentNumber, "documentNumber", DocumentNumberMaximumLength);
            Require(line.CurrencyCode, "currencyCode", CurrencyCodeMaximumLength);
            var original = Amount(line.OriginalAmount, "originalAmount");
            var outstanding = Amount(line.OutstandingAmount, "outstandingAmount");
            // YOL-D103/YOL-D105: the rate and the Mikro TL value are checked for form here; whether they must be present
            // (a foreign-currency item) or absent (a TL item) is decided once the currency has resolved, below.
            if (line.ExchangeRate.Length > 0 && (line.ExchangeRate.Length > FinanceOpenItemExchange.RateMaximumLength
                    || !CashTransferValidator.IsRateText(line.ExchangeRate)))
                Add(issues, lineNumber, "faturaKuru", FinanceOpenItemOpeningBatchCodesV1.AmountInvalid);
            // YOL-D268: "12.500" in an amount column is refused, never read (the rate column is not an amount).
            if (line.MikroFunctionalAmount.Length > 0 && AmountRefusal(line.MikroFunctionalAmount) is { } functionalRefusal)
                Add(issues, lineNumber, "tlKarsiligi", functionalRefusal);
            if (original is { } o && outstanding is { } u && u > o)
                Add(issues, lineNumber, "outstandingAmount", FinanceOpenItemOpeningBatchCodesV1.OutstandingAboveOriginal);
            if (documentDate is { } d && dueOn is { } due && due < d)
                Add(warnings, lineNumber, "dueOn", FinanceOpenItemOpeningBatchCodesV1.DueBeforeDocument);
            if (dueOn is not null && line.ItemKind is FinanceOpenItemOpeningBatchFormatV1.ItemAdvance or FinanceOpenItemOpeningBatchFormatV1.ItemOverpayment)
                Add(warnings, lineNumber, "dueOn", FinanceOpenItemOpeningBatchCodesV1.DueOnAdvance);
            parsed.Add(line);

            void Require(string value, string field, int maximum)
            {
                if (value.Length == 0) Add(issues, lineNumber, field, FinanceOpenItemOpeningBatchCodesV1.Required);
                else if (value.Length > maximum || value.Any(char.IsControl)) Add(issues, lineNumber, field, FinanceOpenItemOpeningBatchCodesV1.TooLong);
            }

            DateOnly? ParseDate(string value, string field, bool required)
            {
                if (value.Length == 0)
                {
                    if (required) Add(issues, lineNumber, field, FinanceOpenItemOpeningBatchCodesV1.Required);
                    return null;
                }

                if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                    && date.Year >= 1900) return date;
                Add(issues, lineNumber, field, FinanceOpenItemOpeningBatchCodesV1.DateInvalid);
                return null;
            }

            decimal? Amount(string value, string field)
            {
                if (value.Length == 0) { Add(issues, lineNumber, field, FinanceOpenItemOpeningBatchCodesV1.Required); return null; }
                var refusal = AmountRefusal(value);
                if (refusal is null
                    && decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)) return amount;
                Add(issues, lineNumber, field, refusal ?? FinanceOpenItemOpeningBatchCodesV1.AmountInvalid);
                return null;
            }
        }

        foreach (var duplicate in parsed.Where(line => line.SourceId.Length > 0)
                     .GroupBy(line => (line.SourceSystem, line.SourceId)).Where(group => group.Count() > 1).SelectMany(group => group.Skip(1)))
            Add(issues, duplicate.LineNumber, "sourceId", FinanceOpenItemOpeningBatchCodesV1.Duplicate);
        var usable = parsed.Where(line => line.SourceSystem.Length is > 0 and <= SourceSystemMaximumLength
            && line.SourceId.Length is > 0 and <= SourceIdMaximumLength).ToArray();
        var loaded = await LoadedSourcesAsync([.. usable.Select(line => line.SourceId).Distinct(StringComparer.Ordinal)], cancellationToken);

        var codes = parsed.Select(line => line.PartyCode).Where(code => code.Length is > 0 and <= CodeMaximumLength
            && !code.Any(char.IsControl)).Distinct(StringComparer.Ordinal).ToArray();
        var resolved = codes.Length == 0 ? [] : await ResolvePartiesAsync(scope, codes, cancellationToken);
        var candidates = await CurrencyCandidatesAsync(scope, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);

        var accepted = new List<(ParsedLine Line, FinanceOpeningPartyCodeV1 Account, Guid CurrencyId, string SourceKind)>();
        foreach (var line in parsed)
        {
            FinanceOpeningPartyCodeV1? account = null;
            if (line.PartyCode.Length is > 0 and <= CodeMaximumLength)
            {
                // Receivables name the customer side (ERP code or Mikro sales code, Mikro 120); payables the supplier side
                // (ERP code or Mikro purchase code, Mikro 320).
                var other = template == ReceivablesTemplate ? FinanceOpeningPartyCodeMatchV1.PurchaseCode : FinanceOpeningPartyCodeMatchV1.SalesCode;
                var matches = resolved.Where(answer => answer.Code == line.PartyCode && answer.MatchedBy != other)
                    .DistinctBy(answer => answer.CompanyAccountId).ToArray();
                var code = matches.Length == 0 ? FinanceOpenItemOpeningBatchCodesV1.PartyUnknown
                    : matches.Length > 1 ? FinanceOpenItemOpeningBatchCodesV1.PartyAmbiguous
                    : !matches[0].PartyIsActive ? FinanceOpenItemOpeningBatchCodesV1.PartyInactive
                    : !matches[0].AccountIsActive ? FinanceOpenItemOpeningBatchCodesV1.AccountInactive
                    : !HasRole(template, matches[0]) ? FinanceOpenItemOpeningBatchCodesV1.PartyRoleMissing
                    : null;
                if (code is null) account = matches[0];
                else Add(issues, line.LineNumber, "partyCode", code);
            }

            Guid? currencyId = null;
            if (line.CurrencyCode.Length is > 0 and <= CurrencyCodeMaximumLength)
            {
                var currency = candidates.Where(candidate => string.Equals(candidate.Code, line.CurrencyCode, StringComparison.Ordinal))
                    .DistinctBy(candidate => candidate.CurrencyId).ToArray();
                if (currency.Length == 0) Add(issues, line.LineNumber, "currencyCode", FinanceOpenItemOpeningBatchCodesV1.CurrencyUnknown);
                else if (currency.Length > 1) Add(issues, line.LineNumber, "currencyCode", FinanceOpenItemOpeningBatchCodesV1.CurrencyAmbiguous);
                else currencyId = currency[0].CurrencyId;
            }

            if (currencyId is { } resolvedCurrency)
            {
                var lira = resolvedCurrency == SettingsCurrencyIdentitiesV1.TurkishLira;
                foreach (var (value, field) in new[] { (line.ExchangeRate, "faturaKuru"), (line.MikroFunctionalAmount, "tlKarsiligi") })
                {
                    if (lira && value.Length > 0) Add(issues, line.LineNumber, field, FinanceOpenItemOpeningBatchCodesV1.LiraValueNotAllowed);
                    else if (!lira && value.Length == 0) Add(issues, line.LineNumber, field, FinanceOpenItemOpeningBatchCodesV1.Required);
                }
            }

            if (account is not null && currencyId is { } found && templateItemKinds.Contains(line.ItemKind, StringComparer.Ordinal))
                accepted.Add((line, account, found, FinanceOpenItemOpeningBatchFormatV1.SourceKindOf(TemplateName(template), line.ItemKind)));
        }

        // FNS-D293: an invoice number names one document (ours company-wide, a supplier's on that supplier), however it is written.
        var documents = accepted.Where(item => item.Line.DocumentNumber.Length > 0).Select(item => new DocumentProbe(item.Line.LineNumber,
            item.Account.CompanyAccountId, PartyText(item.Account.PartyCode, item.Account.LegalName),
            DocumentKey(item.SourceKind, item.Account.CompanyAccountId, item.Line.DocumentNumber), item.CurrencyId,
            item.Line.OriginalAmount, item.Line.OutstandingAmount, late, item.Line.PaidBeforeCutoff, item.Line.PaidEvidence)).ToArray();
        foreach (var group in documents.GroupBy(item => item.Key).Where(group => group.Count() > 1))
        {
            foreach (var again in group.GroupBy(item => item.CompanyAccountId).SelectMany(account => account.Skip(1)))
                Add(issues, again.LineNumber, "documentNumber", FinanceOpenItemOpeningBatchCodesV1.DocumentDuplicate);
            var firsts = group.DistinctBy(item => item.CompanyAccountId).Take(2).ToArray();
            if (firsts.Length < 2) continue;
            foreach (var item in group)
            {
                var other = item.CompanyAccountId == firsts[0].CompanyAccountId ? firsts[1] : firsts[0];
                issues.Add(new FinanceOpenItemOpeningIssueV1(item.LineNumber, "documentNumber",
                    FinanceOpenItemOpeningBatchCodesV1.DocumentOnOtherParty, other.LineNumber, other.Party));
            }
        }

        // kural, YOL-D264 item 2: a late line may bring the part the opening is missing, once and on an explicit declaration
        // (it then names the opening line it completes); never a corrected new total.
        var (heldIssues, completions, completionCandidates) = await HeldDocumentsAsync(documents, cancellationToken);
        issues.AddRange(heldIssues);
        // Every accepted completion contradicts the paid amount the opening record implies; the approver acknowledges it.
        foreach (var completing in completions.Keys)
            Add(warnings, completing, "kesimOncesiOdenen", FinanceOpeningLateTransferCodesV1.CompletionPaidDiffersFromOpening);
        // The declaration columns belong to completion lines only.
        foreach (var line in parsed.Where(line => !completionCandidates.Contains(line.LineNumber)
                     && (line.PaidBeforeCutoff.Length > 0 || line.PaidEvidence.Length > 0)))
            Add(issues, line.LineNumber, "kesimOncesiOdenen", FinanceOpeningLateTransferCodesV1.CompletionDeclarationNotAllowed);

        // DEC-MIG-001: a source record enters once; a completion line may carry the record of the very line it completes.
        foreach (var line in usable.Where(line => loaded.Contains((line.SourceSystem, line.SourceId))
                     && !(completions.TryGetValue(line.LineNumber, out var completed)
                         && completed.Held.SourceSystem == line.SourceSystem && completed.Held.SourceId == line.SourceId)))
            Add(issues, line.LineNumber, "sourceId", FinanceOpenItemOpeningBatchCodesV1.SourceLoaded);
        // YOL-D259 reverse side: invoice lines are judged against the opening cut-off and the invoices the ERP admitted.
        if (accepted.Any(item => IsInvoiceKind(item.SourceKind)))
        {
            var cutoff = await RequireOpeningCutoffAsync(scope, cancellationToken);
            var probes = accepted.Where(item => IsInvoiceKind(item.SourceKind) && item.Line.DocumentDate is not null)
                .Select(item => new InvoiceLineProbe(item.Line.LineNumber, item.Account.CompanyAccountId, item.SourceKind,
                    item.Line.DocumentNumber, item.Line.DocumentDate!.Value, item.Line.OriginalAmount, item.CurrencyId)).ToArray();
            foreach (var block in await InvoiceLineBlocksAsync(probes, cutoff, cancellationToken))
                Add(issues, block.LineNumber, block.Field, block.Code);
        }
        var balances = await PartyOpeningBalancesAsync([.. accepted.Select(item => item.Account.CompanyAccountId).Distinct()], cancellationToken);
        foreach (var item in accepted.Where(item => balances.Contains((item.Account.CompanyAccountId, item.CurrencyId))))
            Add(issues, item.Line.LineNumber, "partyCode", FinanceOpenItemOpeningBatchCodesV1.PartyOpeningBalanceExists);
        // P2-e3 (YOL-D112, YOL-D115, SINAN-CEVAP 7655514554 items 1 and 3): the receivable of an opening dishonoured cheque /
        // protested note comes from this file; the instrument opening carries the instrument itself (documentary risk only, no
        // party row), so the two meet once. The line is linked, here and once, to the one opening bounced / protested instrument
        // of the same Cari account with this serial number, currency and amount (the document amount, SINAN-CEVAP 7657376509);
        // collections on the item then
        // lower that instrument's risk. No such instrument, or one that differs in currency or amount (or several), is only a
        // warning — the line loads unlinked, the instrument keeps its whole risk, and the reconciliation report lists the line.
        var links = new Dictionary<int, Guid>();
        var dishonouredLines = accepted.Where(item => item.SourceKind == FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable).ToArray();
        if (dishonouredLines.Length > 0)
        {
            var instruments = await OpeningDishonouredInstrumentsAsync([.. dishonouredLines.Select(item => item.Account.CompanyAccountId).Distinct()],
                cancellationToken);
            foreach (var item in dishonouredLines)
            {
                var serials = instruments.Where(instrument => instrument.CompanyAccountId == item.Account.CompanyAccountId
                    && string.Equals(instrument.SerialNumber, item.Line.DocumentNumber, StringComparison.Ordinal)).ToArray();
                // SINAN-CEVAP 7657376509 card 1 item 1: the document amount (originalAmount) meets the instrument's face value,
                // so a dishonoured instrument partly paid before go-live links too; its risk is then only the open amount.
                var exact = serials.Where(instrument => instrument.CurrencyId == item.CurrencyId
                    && FinanceExactDecimalText.Equal(instrument.AmountText, item.Line.OriginalAmount)).ToArray();
                if (serials.Length == 0)
                    Add(warnings, item.Line.LineNumber, "documentNumber", FinanceOpenItemOpeningBatchCodesV1.OpeningInstrumentNotFound);
                else if (exact.Length != 1)
                    Add(warnings, item.Line.LineNumber, "documentNumber", FinanceOpenItemOpeningBatchCodesV1.OpeningInstrumentMismatch);
                else
                    links[item.Line.LineNumber] = exact[0].Id;
            }
        }

        await RequireStillAsync(scope, cancellationToken);

        var lines = new List<FinanceOpenItemOpeningBatchLineRow>();
        foreach (var (line, account, currencyId, sourceKind) in accepted)
        {
            if (line.DocumentDate is not { } documentDate) continue;
            var foreign = currencyId != SettingsCurrencyIdentitiesV1.TurkishLira;
            // YOL-D105, FNS-D164: the ERP computes the TL value (open amount x the item's own rate, kurus, half up); the
            // file's Mikro value is only compared and kept beside it.
            var functional = foreign ? FinanceFunctionalAmountCalculator.TlValue(line.OutstandingAmount, line.ExchangeRate) : null;
            if (functional is not null && FinancePartyCreditLimitService.IsExactAmount(line.MikroFunctionalAmount)
                && !FinanceExactDecimalText.Equal(functional, line.MikroFunctionalAmount))
                Add(warnings, line.LineNumber, "tlKarsiligi", FinanceOpenItemOpeningBatchCodesV1.FunctionalAmountDiffers);
            var lineWarnings = new List<string>();
            if (account.MatchedBy == FinanceOpeningPartyCodeMatchV1.SalesCode) lineWarnings.Add(FinanceOpenItemOpeningBatchCodesV1.MatchedBySalesCode);
            if (account.MatchedBy == FinanceOpeningPartyCodeMatchV1.PurchaseCode) lineWarnings.Add(FinanceOpenItemOpeningBatchCodesV1.MatchedByPurchaseCode);
            lineWarnings.AddRange(warnings.Where(warning => warning.LineNumber == line.LineNumber).Select(warning => warning.Code));
            lines.Add(new FinanceOpenItemOpeningBatchLineRow
            {
                CompanyId = scope.CompanyId, BatchId = id, LineNumber = line.LineNumber, SourceSystem = line.SourceSystem,
                SourceId = line.SourceId, PartyCodeAsWritten = line.PartyCode, PartyCode = account.PartyCode,
                LegalName = Truncate(account.LegalName, LegalNameMaximumLength), PartyId = account.PartyId,
                CompanyAccountId = account.CompanyAccountId, ItemKind = line.ItemKind, OpenItemSourceKind = sourceKind,
                DocumentNumber = line.DocumentNumber, DocumentDate = documentDate, DueOn = line.DueOn, CurrencyId = currencyId,
                CurrencyCode = line.CurrencyCode, OriginalAmountText = line.OriginalAmount, OutstandingAmountText = line.OutstandingAmount,
                ExchangeRateText = foreign && functional is not null ? line.ExchangeRate : null, FunctionalAmountText = functional,
                MikroFunctionalAmountText = foreign && functional is not null ? line.MikroFunctionalAmount : null,
                Warnings = string.Join(',', lineWarnings.Distinct(StringComparer.Ordinal)), OpenItemId = Derive(id, "open-item", line.LineNumber),
                LinkedInstrumentId = links.TryGetValue(line.LineNumber, out var instrumentId) ? instrumentId : null,
                CompletesBatchId = completions.TryGetValue(line.LineNumber, out var completes) ? completes.Held.BatchId : null,
                CompletesLineNumber = completes?.Held.LineNumber,
                PaidBeforeCutoffText = completes is null ? null : line.PaidBeforeCutoff,
                PaidEvidence = completes is null ? null : line.PaidEvidence,
            });
        }

        var totals = Totals(parsed.Where(line => templateItemKinds.Contains(line.ItemKind, StringComparer.Ordinal)
                && line.CurrencyCode.Length > 0 && FinancePartyCreditLimitService.IsExactAmount(line.OutstandingAmount))
            .Select(line => (line.ItemKind, line.CurrencyCode, line.OutstandingAmount)));
        // kural: the server states each completion's document, paid, opening open amount, amount to add and resulting total.
        IReadOnlyList<FinanceOpenItemOpeningCompletionV1> completionFacts = [.. accepted
            .Where(item => completions.ContainsKey(item.Line.LineNumber))
            .Select(item => (item.Line, Completed: completions[item.Line.LineNumber]))
            .Select(item => CompletionView(item.Line.LineNumber, item.Line.DocumentNumber, item.Line.CurrencyCode,
                item.Completed.Held.BatchId, item.Completed.Held.LineNumber, item.Completed.Figures, item.Completed.Held.OpeningOpenToday,
                item.Line.PaidEvidence))
            .OrderBy(item => item.LineNumber)];
        var preview = new FinanceOpenItemOpeningPreviewV1(TemplateName(template), name, sha, parsed.Count, totals,
            [.. issues.OrderBy(issue => issue.LineNumber).ThenBy(issue => issue.Field, StringComparer.Ordinal)],
            [.. warnings.Concat(lines.SelectMany(line => line.Warnings.Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Where(code => code is FinanceOpenItemOpeningBatchCodesV1.MatchedBySalesCode or FinanceOpenItemOpeningBatchCodesV1.MatchedByPurchaseCode)
                    .Select(code => new FinanceOpenItemOpeningIssueV1(line.LineNumber, "partyCode", code))))
                .OrderBy(warning => warning.LineNumber).ThenBy(warning => warning.Code, StringComparer.Ordinal)], completionFacts);
        return new Analysis(preview, lines);
    }

    /// <summary>
    /// What makes two lines the same document. An invoice: its kind, whose number it is (ours: the company; a supplier's: that
    /// supplier's account) and the number in its comparison form (<see cref="FinanceInvoiceDocumentNumber.Normalize"/>). Any
    /// other item, or a number with nothing to compare: its kind, its account and the number as written.
    /// </summary>
    internal static (string SourceKind, Guid Issuer, string Number) DocumentKey(string sourceKind, Guid companyAccountId, string number) =>
        IsInvoiceKind(sourceKind) && FinanceInvoiceDocumentNumber.Normalize(number) is { } comparable
            ? (sourceKind, sourceKind == FinanceOpenItemSourceKinds.OpeningReceivableInvoice ? Guid.Empty : companyAccountId, comparable)
            : (sourceKind, companyAccountId, number);

    private static string PartyText(string code, string name) => $"{code} {name}".Trim();

    private static void Add(List<FinanceOpenItemOpeningIssueV1> list, int lineNumber, string field, string code) =>
        list.Add(new FinanceOpenItemOpeningIssueV1(lineNumber, field, code));

    /// <summary>
    /// kural (kural: "Alacak veya borç açılışta yer almışsa geç devirle tekrar yazılmasın. Geç devir yalnız eksik kısım için,
    /// kaynak belge ve satır bazında bir kez."): the server's figures of an accepted completion line — the document amount, the
    /// amount PAID before the cutoff (declared), the completed line's opening open amount, the amount to add (the line's own
    /// open amount), the resulting total (opening + to add) and the paid amount the opening record implies (document − opening).
    /// </summary>
    internal sealed record CompletionFigures(string DocumentAmount, string PaidBeforeCutoff, string OpeningOpenAmount, string AmountToAdd,
        string ResultingTotal, string ImpliedPaidAtOpening);

    internal sealed record CompletionCheck(string? Refusal, string? Field, CompletionFigures? Figures);

    /// <summary>
    /// kural: whether a late line may bring the missing part of a document an applied opening line holds. In order: the part
    /// was already brought once (<c>document_already_completed</c>); another document amount or currency
    /// (<c>completion_document_mismatch</c>); the opening already holds the whole document (<c>document_already_in_opening</c>);
    /// no paid-before-cutoff declaration (never assumed 0), an unparsable one, or no evidence; paid + opening above the
    /// document; and the amount to add above document − paid − opening (<c>completion_above_missing</c>: a corrected new total
    /// is a correction, not a completion). Example: 1000 − 600 − 400 = 0, so 500 is refused.
    /// </summary>
    internal static CompletionCheck CheckCompletion(Guid heldCurrencyId, string heldDocumentAmount, string heldOpenAmount,
        bool alreadyCompleted, Guid lineCurrencyId, string lineDocumentAmount, string toAddText, string paidText, string evidence)
    {
        if (alreadyCompleted) return new(FinanceOpeningLateTransferCodesV1.DocumentAlreadyCompleted, "documentNumber", null);
        if (heldCurrencyId != lineCurrencyId || !FinanceExactDecimalText.TryParsePositive(heldDocumentAmount, out var document)
            || !FinanceExactDecimalText.TryParsePositive(heldOpenAmount, out var opened)
            || !FinanceExactDecimalText.Equal(heldDocumentAmount, lineDocumentAmount))
            return new(FinanceOpeningLateTransferCodesV1.CompletionMismatch, "documentNumber", null);
        if (document.CompareTo(opened) <= 0)
            return new(FinanceOpeningLateTransferCodesV1.DocumentAlreadyInOpening, "documentNumber", null);
        if (paidText.Length == 0) return new(FinanceOpeningLateTransferCodesV1.CompletionPaidRequired, "kesimOncesiOdenen", null);
        // YOL-D268: "12.500" is ambiguous here as in every other amount column, never read.
        if (DecimalEntryText.IsAmbiguous(paidText)) return new(FinanceOpenItemOpeningBatchCodesV1.AmountAmbiguous, "kesimOncesiOdenen", null);
        if (!IsExactNonNegativeAmount(paidText, out var paid))
            return new(FinanceOpeningLateTransferCodesV1.CompletionPaidInvalid, "kesimOncesiOdenen", null);
        if (evidence.Length == 0) return new(FinanceOpeningLateTransferCodesV1.CompletionEvidenceRequired, "odemeKaniti", null);
        if (evidence.Length > FinanceOpenItemOpeningBatchFormatV1.PaidEvidenceMaximumLength || evidence.Any(char.IsControl))
            return new(FinanceOpenItemOpeningBatchCodesV1.TooLong, "odemeKaniti", null);
        var accounted = paid.Add(opened);
        if (accounted.CompareTo(document) > 0)
            return new(FinanceOpeningLateTransferCodesV1.CompletionDeclarationAboveDocument, "kesimOncesiOdenen", null);
        var room = document.Subtract(accounted);
        if (!FinanceExactDecimalText.TryParsePositive(toAddText, out var toAdd) || toAdd.CompareTo(room) > 0)
            return new(FinanceOpeningLateTransferCodesV1.CompletionAboveMissing, "outstandingAmount", null);
        return new(null, null, new CompletionFigures(heldDocumentAmount, paidText, heldOpenAmount, toAddText,
            opened.Add(toAdd).Text, document.Subtract(opened).Text));
    }

    /// <summary>The figures of a stored completion line (the read and audit side; the stored texts passed the check).</summary>
    internal static CompletionFigures? StoredFigures(string documentAmount, string paidText, string openingOpen, string toAddText) =>
        FinanceExactDecimalText.TryParsePositive(documentAmount, out var document)
        && FinanceExactDecimalText.TryParsePositive(openingOpen, out var opened)
        && FinanceExactDecimalText.TryParsePositive(toAddText, out var toAdd)
        && FinanceExactDecimalText.TryParseNonNegative(paidText, out _)
        && document.CompareTo(opened) > 0
            ? new CompletionFigures(documentAmount, paidText, openingOpen, toAddText, opened.Add(toAdd).Text,
                document.Subtract(opened).Text)
            : null;

    private static FinanceOpenItemOpeningCompletionV1 CompletionView(int lineNumber, string documentNumber, string currencyCode,
        Guid completedBatchId, int completedLineNumber, CompletionFigures figures, string? openingOpenToday, string evidence) =>
        new(lineNumber, documentNumber, currencyCode, completedBatchId, completedLineNumber, figures.DocumentAmount,
            figures.PaidBeforeCutoff, figures.OpeningOpenAmount, figures.AmountToAdd, figures.ResultingTotal,
            figures.ImpliedPaidAtOpening, openingOpenToday, evidence);

    /// <summary>The existing exact amount rule, with "0" (and "0.00") allowed: a declared zero is a real declaration.</summary>
    private static bool IsExactNonNegativeAmount(string text, out FinanceExactDecimalText value) =>
        FinanceExactDecimalText.TryParseNonNegative(text, out value) && text.Length <= AmountMaximumLength
        && (value.IsZero || FinancePartyCreditLimitService.IsExactAmount(text));

    private static bool HasRole(int template, FinanceOpeningPartyCodeV1 account) =>
        template == ReceivablesTemplate ? account.IsCustomer : account.IsSupplier;

    /// <summary>Lines and exact outstanding sums per item kind and currency code (ordinal order).</summary>
    internal static IReadOnlyList<FinanceOpenItemOpeningTotalV1> Totals(IEnumerable<(string ItemKind, string CurrencyCode, string Amount)> lines) =>
        [.. lines.GroupBy(line => (line.ItemKind, line.CurrencyCode))
            .OrderBy(group => group.Key.ItemKind, StringComparer.Ordinal).ThenBy(group => group.Key.CurrencyCode, StringComparer.Ordinal)
            .Select(group => new FinanceOpenItemOpeningTotalV1(group.Key.ItemKind, group.Key.CurrencyCode, group.Count(),
                ExactSum(group.Select(line => line.Amount))))];

    /// <summary>The exact sum of positive amount texts (no decimal overflow; unparsable texts never reach here).</summary>
    private static string ExactSum(IEnumerable<string> amounts)
    {
        FinanceExactDecimalText.TryParseNonNegative("0", out var sum);
        foreach (var amount in amounts)
            if (FinanceExactDecimalText.TryParsePositive(amount, out var value)) sum = sum.Add(value);
        return sum.Text;
    }

    /// <summary>
    /// An amount column's text (originalAmount, outstandingAmount, tlKarsiligi): null when it is an exact positive amount;
    /// "12.500" is ambiguous (YOL-D268), never read. The rate column (faturaKuru) is not an amount and never comes here.
    /// </summary>
    internal static string? AmountRefusal(string value) =>
        DecimalEntryText.IsAmbiguous(value) ? FinanceOpenItemOpeningBatchCodesV1.AmountAmbiguous
        : value.Length <= AmountMaximumLength && FinancePartyCreditLimitService.IsExactAmount(value) ? null
        : FinanceOpenItemOpeningBatchCodesV1.AmountInvalid;

    internal static int TemplateOf(string templateKind) => templateKind switch
    {
        FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind => ReceivablesTemplate,
        FinanceOpenItemOpeningBatchFormatV1.PayablesKind => PayablesTemplate,
        _ => throw new FinanceOpenItemOpeningBatchException(400, FinanceOpenItemOpeningBatchCodesV1.KindInvalid),
    };

    internal static string TemplateName(int template) => template == ReceivablesTemplate
        ? FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind : FinanceOpenItemOpeningBatchFormatV1.PayablesKind;

    /// <summary>The shared opening period gate (<see cref="FinanceOpeningPeriodGate"/>), fenced again after it.</summary>
    private async Task RequireOpenPeriodAsync(Scope scope, CancellationToken cancellationToken)
    {
        var answer = await FinanceOpeningPeriodGate.ReadAsync(openingPeriod, scope.CompanyId, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        if (!FinanceOpeningPeriodGate.IsOpen(answer))
            throw new FinanceOpenItemOpeningBatchException(409, FinanceOpenItemOpeningBatchCodesV1.PeriodNotOpen);
    }

    private async Task<IReadOnlyList<FinanceOpeningPartyCodeV1>> ResolvePartiesAsync(Scope scope, IReadOnlyCollection<string> codes,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<FinanceOpeningPartyCodeV1> answer;
        try
        {
            answer = await parties.ResolveAsync(codes, cancellationToken);
        }
        catch (FinanceCreditLimitOpeningBatchException exception)
        {
            throw new FinanceOpenItemOpeningBatchException(exception.Status,
                exception.Status == 503 ? FinanceOpenItemOpeningBatchCodesV1.OwnerUnavailable : exception.Code, innerException: exception);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await RequireStillAsync(scope, cancellationToken);
            throw new FinanceOpenItemOpeningBatchException(503, FinanceOpenItemOpeningBatchCodesV1.OwnerUnavailable, innerException: exception);
        }

        await RequireStillAsync(scope, cancellationToken);
        return answer;
    }

    private async Task<IReadOnlyList<MoneyCurrencyCandidateV1>> CurrencyCandidatesAsync(Scope scope, CancellationToken cancellationToken)
    {
        IReadOnlyList<MoneyCurrencyCandidateV1> answer;
        try
        {
            answer = MoneyCurrencyCandidatesV1.EnsureWellFormed(await currencies.GetMoneyCurrencyCandidatesAsync(cancellationToken));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await RequireStillAsync(scope, cancellationToken);
            throw new FinanceOpenItemOpeningBatchException(503, FinanceOpenItemOpeningBatchCodesV1.OwnerUnavailable, innerException: exception);
        }

        await RequireStillAsync(scope, cancellationToken);
        return answer;
    }

    internal static Guid Derive(Guid owner, string purpose, object part)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"goymenerp.open-item-opening-batch.v1|{owner:N}|{purpose}|{part}")));
        var guid = bytes[..16];
        guid[6] = (byte)((guid[6] & 0x0F) | 0x50);
        guid[8] = (byte)((guid[8] & 0x3F) | 0x80);
        return new Guid(guid, bigEndian: true);
    }

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];

    private static string Reader(bool forDecision) =>
        forDecision ? ErpPermissions.FinanceOpeningBalancesApprove : ErpPermissions.FinanceOpeningBalancesPropose;

    private static FinanceOpenItemOpeningDecisionResultV1 Result(FinanceOpenItemOpeningBatchViewV1 current) =>
        new FinanceOpenItemOpeningDecisionResultV1(current, current.AppliedLines, current.LineCount - current.ExcludedLines);

    private static FinanceOpenItemOpeningDecisionOutcomeV1 Outcome(FinanceOpenItemOpeningDecisionResultV1 result, StoredAnswer stored) =>
        new FinanceOpenItemOpeningDecisionOutcomeV1(result, stored.Replayed, stored.CorrelationId);

    private async Task<Scope> RequireCommandAsync(string permission, FinanceContext context, CommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        var scope = await RequireAsync(permission, cancellationToken);
        if (context.CompanyId != scope.CompanyId || !string.Equals(context.ActorId, scope.ActorId, StringComparison.Ordinal))
            throw new FinanceOpenItemOpeningBatchException(403, "forbidden");
        if (string.IsNullOrWhiteSpace(metadata.IdempotencyKey) || metadata.IdempotencyKey.Trim().Length > 128
            || string.IsNullOrWhiteSpace(context.CorrelationId))
            throw new FinanceOpenItemOpeningBatchException(400, FinanceOpenItemOpeningBatchCodesV1.ValidationFailed);
        return scope;
    }

    private async Task<Scope> RequireAsync(string permission, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(currentUser.UserId))
            throw new FinanceOpenItemOpeningBatchException(401, "unauthenticated");
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || !currentUser.CanAccessCompany(companyContext.CompanyId))
            throw new FinanceOpenItemOpeningBatchException(403, "forbidden");
        if (!ErpPermissions.IsKnown(permission))
            throw new FinanceOpenItemOpeningBatchException(503, FinanceOpenItemOpeningBatchCodesV1.PermissionUnregistered);
        var companyId = companyContext.CompanyId;
        var actorId = currentUser.UserId;
        var granted = await authority.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
        if (!granted.IsGranted || !granted.IsCompanyWide || !companyContext.IsResolved || companyContext.CompanyId != companyId
            || !string.Equals(currentUser.UserId, actorId, StringComparison.Ordinal))
            throw new FinanceOpenItemOpeningBatchException(403, "forbidden");
        return new Scope(companyId, actorId, [.. granted.RoleCodes.Order(StringComparer.Ordinal)], permission);
    }

    private async Task RequireStillAsync(Scope scope, CancellationToken cancellationToken)
    {
        var current = await RequireAsync(scope.Permission, cancellationToken);
        if (current.CompanyId != scope.CompanyId || !string.Equals(current.ActorId, scope.ActorId, StringComparison.Ordinal))
            throw new FinanceOpenItemOpeningBatchException(403, "forbidden");
    }

    private sealed record Scope(Guid CompanyId, string ActorId, IReadOnlyCollection<string> RoleCodes, string Permission);

    private sealed record ParsedLine(int LineNumber, string SourceSystem, string SourceId, string PartyCode, string ItemKind,
        string DocumentNumber, DateOnly? DocumentDate, DateOnly? DueOn, string CurrencyCode, string OriginalAmount,
        string OutstandingAmount, string ExchangeRate, string MikroFunctionalAmount, string PaidBeforeCutoff, string PaidEvidence);

    private sealed record Analysis(FinanceOpenItemOpeningPreviewV1 Preview, IReadOnlyList<FinanceOpenItemOpeningBatchLineRow> Lines);

    private sealed record LineBlock(int LineNumber, string Field, string Code);
}
