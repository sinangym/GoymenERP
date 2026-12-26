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
/// W5-MIGRASYON/CUTOVER P2-f2 (YOL-D51, YOL-D53, YOL-D54, YOL-D55, DEC-MIG-001, FNS-D23; SINAN-CEVAP 7545199574 item 1,
/// 7555933914 items 4-8): the <c>Cek_Senet</c> opening file as a hash-bound batch, the P2-e shape.
/// <list type="bullet">
/// <item><b>Preview</b> (<c>finance.opening-balances.propose</c>): parses the version 2 template exactly; a received line
/// names a customer (ERP code or Mikro sales code, Customer role) and, when endorsed, an endorsee supplier (ERP code or
/// Mikro purchase code, Supplier role, not the same account); a given line names a supplier (Supplier role, item 8) and the
/// own bank account it is drawn on (approved, money-movement eligible, with an IBAN, of its currency); an at-bank line
/// names its collection bank account (approved, money-movement eligible, of its currency). The currency is one of
/// Settings' money currencies, the amount exact, positive and within the scale of Settings' money profile on the opening
/// date; the receipt / issue date is not after the opening date. Item 8: an instrument twice in the file, in another live
/// batch, or already in the ERP (received: kind, serial, drawer and bank — any status but an opening reversal; given: own
/// bank account, kind and serial — issued or paid) is refused, and so is a source record loaded before. Writes nothing.</item>
/// <item><b>Submit</b> (same permission, Settings opening period open): the same bytes and the hash the preparer saw.</item>
/// <item><b>Decide</b> (<c>finance.opening-balances.approve</c>, period open): a different person approves or rejects the
/// whole file at the version and hash seen; before an approval every line is checked again (stale → 409). Each line then
/// records its instrument in its own transaction with the line's derived id (exactly once), its opening movement on the
/// opening date and its audit event. A line refused after the re-check stops the run (409 apply_refused); the approver
/// excludes it with a reason (YOL-D55) or continues. A rejection releases the lines.</item>
/// <item><b>Reverse</b> (approve permission, period open, not the preparer): recorded instruments untouched since the
/// opening turn <c>OpeningReversed</c> with one movement each; nothing is deleted.</item>
/// </list>
/// </summary>
public sealed partial class FinanceInstrumentOpeningBatchService(
    FinanceDbContext dbContext,
    IFinanceOpeningPartyCodePortV1 parties,
    ISettingsMoneyCandidateReader currencies,
    ISettingsPrerequisiteProvider settings,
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
    IFinanceOpeningLedgerPeriodPortV1? recordPeriods = null) : IFinanceInstrumentOpeningBatchServiceV1
{
    private const int SourceSystemMaximumLength = 32;
    private const int SourceIdMaximumLength = 128;
    private const int CodeMaximumLength = 128;
    private const int CurrencyCodeMaximumLength = 16;
    private const int AmountMaximumLength = 64;
    // YOL-D118: the file names a bank account by its short code (FinanceBankAccountCode), not by its display name.
    private const int BankAccountCodeMaximumLength = FinanceBankAccountCode.MaximumLength;
    private const int ReasonMaximumLength = 1000;
    private const int LegalNameMaximumLength = 300;
    internal const int ReceivedDirection = 1;
    internal const int GivenDirection = 2;
    internal const int ChequeKind = 1;
    internal const int NoteKind = 2;

    /// <summary>The Settings money operation a received instrument's face value is judged by (its collection's receipt).</summary>
    internal const string ReceivedOperation = FinanceMoneyOperations.ManualBankReceiptV1;

    /// <summary>The Settings money operation a given instrument's face value is judged by (its payment from the bank).</summary>
    internal const string GivenOperation = FinanceMoneyOperations.ManualBankPaymentV1;

    public async Task<FinanceInstrumentOpeningPreviewV1> PreviewAsync(string fileName, byte[] content,
        CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(ErpPermissions.FinanceOpeningBalancesPropose, cancellationToken);
        await GateReadableAsync(scope, cancellationToken);
        return (await AnalyzeAsync(scope, fileName ?? "", content, cancellationToken)).Preview;
    }

    public async Task<FinanceInstrumentOpeningSubmitResultV1> SubmitAsync(string fileName, byte[] content,
        string expectedContentSha256, FinanceContext context, CommandMetadata metadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        var scope = await RequireCommandAsync(ErpPermissions.FinanceOpeningBalancesPropose, context, metadata, cancellationToken);
        var key = metadata.IdempotencyKey.Trim();
        var sha = Convert.ToHexStringLower(SHA256.HashData(content));
        var batchId = Derive(scope.CompanyId, "batch", $"{sha}\n{key}");
        var payloadHash = PayloadHash(new { batchId, sha, fileName = (fileName ?? "").Trim(), expectedContentSha256 });
        if (await FindReplayAsync(SubmitCommand, KeyHash(key), payloadHash, scope, cancellationToken) is { } replay)
            return new FinanceInstrumentOpeningSubmitResultV1(replay.View, true, replay.CorrelationId);
        await RequireOpenPeriodAsync(scope, cancellationToken);
        await GateReadableAsync(scope, cancellationToken);
        var analysis = await AnalyzeAsync(scope, fileName ?? "", content, cancellationToken, batchId);
        if (!string.Equals(analysis.Preview.ContentSha256, expectedContentSha256, StringComparison.Ordinal))
            throw new FinanceInstrumentOpeningBatchException(409, FinanceInstrumentOpeningBatchCodesV1.HashMismatch);
        if (analysis.Preview.Issues.Count > 0)
            throw new FinanceInstrumentOpeningBatchException(422, FinanceInstrumentOpeningBatchCodesV1.HasIssues, analysis.Preview.Issues);
        var answer = await StoreSubmissionAsync(scope, context, metadata, payloadHash, batchId, analysis, cancellationToken);
        return new FinanceInstrumentOpeningSubmitResultV1(answer.View, answer.Replayed, answer.CorrelationId);
    }

    public async Task<FinanceInstrumentOpeningDecisionOutcomeV1> DecideAsync(Guid batchId, DecideFinanceInstrumentOpeningBatchV1 request,
        FinanceContext context, CommandMetadata metadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireCommandAsync(ErpPermissions.FinanceOpeningBalancesApprove, context, metadata, cancellationToken);
        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (!request.Approve && reason is null || reason?.Length > ReasonMaximumLength)
            throw new FinanceInstrumentOpeningBatchException(400, FinanceInstrumentOpeningBatchCodesV1.ReasonRequired);
        var keyHash = KeyHash(metadata.IdempotencyKey.Trim());
        var payloadHash = PayloadHash(new { batchId, request.Approve, request.ExpectedVersion, request.ContentSha256, reason });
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
                    // kural + YOL-D152 + YOL-D264: the same late-transfer rule as the open item batch.
                    var outcome = (await LateStateAsync(scope, cancellationToken)).At(timeProvider.GetUtcNow());
                    if (outcome == FinanceOpeningLateTransferOutcomeV1.GateUnavailable)
                        throw new FinanceInstrumentOpeningBatchException(503, FinanceInstrumentOpeningBatchCodesV1.LateGateUnavailable);
                    if (FinanceOpeningLateTransferRulesV1.IsLate(outcome) && reason is null)
                        throw new FinanceInstrumentOpeningBatchException(400, FinanceInstrumentOpeningBatchCodesV1.LateReasonRequired);
                    if (outcome == FinanceOpeningLateTransferOutcomeV1.LastDayUnavailable)
                        throw new FinanceInstrumentOpeningBatchException(503, FinanceInstrumentOpeningBatchCodesV1.LateLastDayUnavailable);
                    awaitingPeriod = outcome == FinanceOpeningLateTransferOutcomeV1.LateAwaitingPeriodDecision;
                }

                if (current is { Status: BatchSubmitted or BatchAwaitingPeriod } waiting
                    && waiting.Version == request.ExpectedVersion
                    && string.Equals(waiting.ContentSha256, request.ContentSha256, StringComparison.Ordinal)
                    && !string.Equals(waiting.SubmittedBy, scope.ActorId, StringComparison.Ordinal))
                {
                    var stale = await InspectAsync(scope, await LinesAsync(batchId, cancellationToken), cancellationToken);
                    if (stale.Count > 0 && (await ReadBatchAsync(batchId, cancellationToken))?.Status is BatchSubmitted or BatchAwaitingPeriod)
                        throw new FinanceInstrumentOpeningBatchException(409, FinanceInstrumentOpeningBatchCodesV1.Stale,
                            [.. stale.Select(block => new FinanceInstrumentOpeningIssueV1(block.LineNumber, block.Field, block.Code))]);
                }
            }

            stored = await StoreDecisionAsync(scope, context, metadata, keyHash, payloadHash, batchId, request, reason, awaitingPeriod,
                cancellationToken);
        }

        if (stored.View.Status != FinanceInstrumentOpeningBatchStatusesV1.Approved)
            return Outcome(new FinanceInstrumentOpeningDecisionResultV1(stored.View, 0, 0), stored);
        await ContinueAsync(scope, context, metadata, batchId, cancellationToken);
        return Outcome(Result(await ViewAsync(batchId, cancellationToken)), stored);
    }

    public async Task<FinanceInstrumentOpeningBatchViewV1> ReadAsync(Guid batchId, bool forDecision, CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(Reader(forDecision), cancellationToken);
        var view = await ViewAsync(batchId, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        return view;
    }

    public async Task<FinanceInstrumentOpeningLinesV1> ReadLinesAsync(Guid batchId, bool forDecision, int offset, int limit,
        CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(Reader(forDecision), cancellationToken);
        if (offset < 0 || limit is < 1 or > FinanceInstrumentOpeningBatchFormatV1.MaximumLinesPerPage)
            throw new FinanceInstrumentOpeningBatchException(400, FinanceInstrumentOpeningBatchCodesV1.PageInvalid);
        var page = await LinePageAsync(batchId, offset, limit, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        return page;
    }

    public async Task<FinanceInstrumentOpeningQueueV1> ListForDecisionAsync(CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(ErpPermissions.FinanceOpeningBalancesApprove, cancellationToken);
        var items = await ListOpenAsync(FinanceInstrumentOpeningQueueV1.MaximumItems, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        return new FinanceInstrumentOpeningQueueV1(items);
    }

    public async Task<FinanceInstrumentOpeningPendingLinesV1> ReadPendingLinesAsync(Guid batchId, CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(ErpPermissions.FinanceOpeningBalancesApprove, cancellationToken);
        var view = await ViewAsync(batchId, cancellationToken);
        if (view.Status != FinanceInstrumentOpeningBatchStatusesV1.Approved
            || view.AppliedLines + view.ExcludedLines + view.ReversedLines >= view.LineCount)
            throw new FinanceInstrumentOpeningBatchException(409, FinanceInstrumentOpeningBatchCodesV1.NotIncomplete);
        var pending = await PendingLinesAsync(batchId, int.MaxValue, cancellationToken);
        var batch = await ReadBatchAsync(batchId, cancellationToken)
            ?? throw new FinanceInstrumentOpeningBatchException(404, FinanceInstrumentOpeningBatchCodesV1.NotFound);
        LineBlock[] blocks = [.. await BlocksAsync(scope, batch, pending, cancellationToken),
            .. await WaitingBlocksAsync(new FinanceContext(scope.CompanyId, scope.ActorId, correlation.CorrelationId, null), batchId,
                batch.ContentSha256, pending, cancellationToken)];
        await RequireStillAsync(scope, cancellationToken);
        return new FinanceInstrumentOpeningPendingLinesV1(view.BatchId, view.Version, [.. pending.Select(line =>
            new FinanceInstrumentOpeningPendingLineV1(line.LineNumber, line.SourceSystem, line.SourceId, DirectionName(line.Direction),
                line.StatusText, line.SerialNumber, line.PartyCode, line.LegalName, line.CurrencyCode, line.AmountText,
                [.. blocks.Where(block => block.LineNumber == line.LineNumber)
                    .Select(block => new FinanceInstrumentOpeningBlockV1(block.Field, block.Code))]))]);
    }

    /// <summary>
    /// The pending lines that wait for a ledger day (FNS-D310), as blocks: the approver sees them beside the others and may take
    /// such a line out with a reason instead of waiting for its late day.
    /// </summary>
    private async Task<IReadOnlyList<LineBlock>> WaitingBlocksAsync(FinanceContext context, Guid batchId, string contentSha256,
        IReadOnlyList<FinanceInstrumentOpeningBatchLineRow> pending, CancellationToken cancellationToken)
    {
        var waiting = await FinanceOpeningLedgerDay.ReadWaitingAsync(dbContext, context, FinanceOpeningLateLedgerDecisionRow.InstrumentBatch,
                batchId, contentSha256, [.. pending.Select(line => (line.LineNumber, line.CurrencyId))], openingCutoff, openingRelease,
                recordPeriods, timeProvider, cancellationToken)
            ?? throw new FinanceInstrumentOpeningBatchException(503, FinanceInstrumentOpeningBatchCodesV1.OwnerUnavailable);
        return [.. waiting.OrderBy(line => line.Key).Select(line => new LineBlock(line.Key, "ledgerOn", line.Value))];
    }

    public async Task<FinanceInstrumentOpeningDecisionOutcomeV1> ExcludeLinesAsync(Guid batchId,
        ExcludeFinanceInstrumentOpeningLinesV1 request, FinanceContext context, CommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireCommandAsync(ErpPermissions.FinanceOpeningBalancesApprove, context, metadata, cancellationToken);
        var (ordered, reason) = LinesAndReason(request.LineNumbers, request.Reason);
        var keyHash = KeyHash(metadata.IdempotencyKey.Trim());
        var payloadHash = PayloadHash(new { batchId, request.ExpectedVersion, request.ContentSha256, Lines = ordered, reason });
        var stored = await FindReplayAsync(ExcludeCommand, keyHash, payloadHash, scope, cancellationToken);
        if (stored is null)
        {
            await RequireOpenPeriodAsync(scope, cancellationToken);
            var blocked = new HashSet<int>();
            var approvedDays = await FinanceOpeningLedgerDay.ApprovedDecisionsAsync(dbContext,
                FinanceOpeningLateLedgerDecisionRow.InstrumentBatch, batchId, ordered, cancellationToken);
            if (await ReadBatchAsync(batchId, cancellationToken) is { Status: BatchApproved } found)
            {
                var pending = await PendingLinesAsync(batchId, int.MaxValue, cancellationToken);
                blocked.UnionWith((await BlocksAsync(scope, found, pending, cancellationToken)).Select(block => block.LineNumber));
                if (ordered.Any(number => !blocked.Contains(number)))
                    blocked.UnionWith((await WaitingBlocksAsync(context, batchId, found.ContentSha256, pending, cancellationToken))
                        .Select(block => block.LineNumber));
            }
            stored = await StoreExclusionAsync(scope, context, metadata, keyHash, payloadHash, batchId, request.ExpectedVersion,
                request.ContentSha256, ordered, reason, blocked, approvedDays, cancellationToken);
        }

        await ContinueAsync(scope, context, metadata, batchId, cancellationToken);
        return Outcome(Result(await ViewAsync(batchId, cancellationToken)), stored);
    }

    public async Task<FinanceInstrumentOpeningDecisionOutcomeV1> ReverseLinesAsync(Guid batchId,
        ReverseFinanceInstrumentOpeningLinesV1 request, FinanceContext context, CommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireCommandAsync(ErpPermissions.FinanceOpeningBalancesApprove, context, metadata, cancellationToken);
        var (ordered, reason) = LinesAndReason(request.LineNumbers, request.Reason);
        var keyHash = KeyHash(metadata.IdempotencyKey.Trim());
        var payloadHash = PayloadHash(new { batchId, request.ExpectedVersion, request.ContentSha256, Lines = ordered, reason });
        var stored = await FindReplayAsync(ReverseCommand, keyHash, payloadHash, scope, cancellationToken);
        if (stored is null)
        {
            await RequireOpenPeriodAsync(scope, cancellationToken);
            stored = await StoreReversalAsync(scope, context, metadata, keyHash, payloadHash, batchId, request.ExpectedVersion,
                request.ContentSha256, ordered, reason, cancellationToken);
        }

        return Outcome(Result(await ViewAsync(batchId, cancellationToken)), stored);
    }

    /// <summary>The approval's re-check and the late-transfer rule for the batch's own approval instant (open item batch alike).</summary>
    private async Task<IReadOnlyList<LineBlock>> BlocksAsync(Scope scope, FinanceInstrumentOpeningBatchRow batch,
        IReadOnlyList<FinanceInstrumentOpeningBatchLineRow> lines, CancellationToken cancellationToken)
    {
        var blocks = (await InspectAsync(scope, lines, cancellationToken)).ToList();
        if (lines.Count == 0 || batch.DecidedAtUtc is not { } approvedAtUtc) return blocks;
        var outcome = (await LateStateAsync(scope, cancellationToken)).At(approvedAtUtc);
        var decided = outcome == FinanceOpeningLateTransferOutcomeV1.LateAfterLastDay
            ? await FinanceOpeningLateTransfer.DecidedLinesAsync(dbContext, FinanceOpeningLateLedgerDecisionRow.InstrumentBatch, batch.Id, batch.ContentSha256,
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

    /// <summary>kural: an unreadable gate refuses the preview and the submission (503), never assumed normal.</summary>
    private async Task GateReadableAsync(Scope scope, CancellationToken cancellationToken)
    {
        var gate = (await LateStateAsync(scope, cancellationToken)).Gate;
        if (gate.Status == FinanceOpeningJournalGateStatusV1.NotPosted
            || gate is { Status: FinanceOpeningJournalGateStatusV1.Posted, PostedAtUtc: not null }) return;
        throw new FinanceInstrumentOpeningBatchException(503, FinanceInstrumentOpeningBatchCodesV1.LateGateUnavailable);
    }

    private static (int[] Ordered, string Reason) LinesAndReason(IReadOnlyList<int>? lineNumbers, string? text)
    {
        var reason = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        if (reason is null || reason.Length > ReasonMaximumLength)
            throw new FinanceInstrumentOpeningBatchException(400, FinanceInstrumentOpeningBatchCodesV1.ReasonRequired);
        var numbers = lineNumbers ?? [];
        if (numbers.Count == 0 || numbers.Distinct().Count() != numbers.Count)
            throw new FinanceInstrumentOpeningBatchException(400, FinanceInstrumentOpeningBatchCodesV1.LinesRequired);
        return ([.. numbers.Order()], reason);
    }

    /// <summary>
    /// Records what is still pending after a decision or an exclusion. With nothing pending no instrument is written, so the
    /// period gate does not run and a replay after the opening period closed is still a replay.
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
    /// Records the batch's pending lines (at most <see cref="FinanceInstrumentOpeningBatchFormatV1.MaximumLinesPerApply"/> per
    /// call), each in its own transaction; blocked lines are kept as the batch's failure code and answered 409 apply_refused.
    /// </summary>
    private async Task ApplyAsync(Scope scope, FinanceContext context, CommandMetadata metadata, Guid batchId,
        CancellationToken cancellationToken)
    {
        var batch = await ReadBatchAsync(batchId, cancellationToken)
            ?? throw new FinanceInstrumentOpeningBatchException(404, FinanceInstrumentOpeningBatchCodesV1.NotFound);
        var pending = await PendingLinesAsync(batchId, FinanceInstrumentOpeningBatchFormatV1.MaximumLinesPerApply, cancellationToken);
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
            throw new FinanceInstrumentOpeningBatchException(409, FinanceInstrumentOpeningBatchCodesV1.ApplyRefused,
                [.. blocks.OrderBy(block => block.LineNumber).ThenBy(block => block.Field, StringComparer.Ordinal)
                    .Select(block => new FinanceInstrumentOpeningIssueV1(block.LineNumber, block.Field, block.Code))]);
    }

    /// <summary>
    /// The approval's checks over stored lines: each account (and the endorsee) answers by its ERP code as the same active
    /// account with the role the line needs, the currency is still one of Settings' money currencies, the bank account is
    /// still eligible, and no instrument recorded meanwhile in the ERP holds the line's serial (item 8).
    /// </summary>
    private async Task<IReadOnlyList<LineBlock>> InspectAsync(Scope scope, IReadOnlyList<FinanceInstrumentOpeningBatchLineRow> lines,
        CancellationToken cancellationToken)
    {
        if (lines.Count == 0) return [];
        var cutoff = await RequireOpeningCutoffAsync(scope, cancellationToken);
        var codes = lines.Select(line => line.PartyCode).Concat(lines.Where(line => line.EndorseePartyId is not null)
            .Select(line => EndorseeErpCode(line))).Distinct(StringComparer.Ordinal).ToArray();
        var resolved = await ResolvePartiesAsync(scope, codes, cancellationToken);
        var candidates = await CurrencyCandidatesAsync(scope, cancellationToken);
        var banks = await BankAccountsByIdAsync([.. lines.Where(line => line.BankAccountId is not null)
            .Select(line => line.BankAccountId!.Value).Distinct()], cancellationToken);
        var serials = await SerialsInUseAsync([.. lines.Select(line => (line.Direction, line.SerialNumber))], cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        var blocks = new List<LineBlock>();
        foreach (var line in lines)
        {
            if (line.AsOfDate != cutoff)
                blocks.Add(new LineBlock(line.LineNumber, "asOfDate", FinanceInstrumentOpeningBatchCodesV1.AsOfDateNotCutoff));
            var account = resolved.SingleOrDefault(answer => answer.Code == line.PartyCode
                && answer.MatchedBy == FinanceOpeningPartyCodeMatchV1.PartyCode && answer.CompanyAccountId == line.CompanyAccountId);
            var partyCode = PartyBlock(account, line.PartyId, line.Direction == ReceivedDirection);
            if (partyCode is not null) blocks.Add(new LineBlock(line.LineNumber, "partyCode", partyCode));
            if (line.EndorseePartyId is { } endorseeParty)
            {
                var endorsee = resolved.SingleOrDefault(answer => answer.Code == EndorseeErpCode(line)
                    && answer.MatchedBy == FinanceOpeningPartyCodeMatchV1.PartyCode
                    && answer.CompanyAccountId == line.EndorseeCompanyAccountId);
                if (PartyBlock(endorsee, endorseeParty, customer: false) is { } endorseeCode)
                    blocks.Add(new LineBlock(line.LineNumber, "endorseePartyCode", endorseeCode));
            }

            if (!candidates.Any(candidate => candidate.CurrencyId == line.CurrencyId))
                blocks.Add(new LineBlock(line.LineNumber, "currencyCode", FinanceInstrumentOpeningBatchCodesV1.CurrencyUnknown));
            if (line.BankAccountId is { } bankId)
            {
                var bank = banks.SingleOrDefault(candidate => candidate.Id == bankId);
                var field = line.Direction == GivenDirection ? "ownBankAccountCode" : "collectionBankAccountCode";
                if (bank is null) blocks.Add(new LineBlock(line.LineNumber, field, FinanceInstrumentOpeningBatchCodesV1.BankAccountUnknown));
                else if (!BankEligible(bank, line.CurrencyId, line.Direction == GivenDirection))
                    blocks.Add(new LineBlock(line.LineNumber, field, FinanceInstrumentOpeningBatchCodesV1.BankAccountIneligible));
            }

            if (serials.Contains((line.Direction, line.SerialKey)))
                blocks.Add(new LineBlock(line.LineNumber, "serialNumber", FinanceInstrumentOpeningBatchCodesV1.SerialInUse));
        }

        return [.. blocks.OrderBy(block => block.LineNumber).ThenBy(block => block.Field, StringComparer.Ordinal)];

        string? PartyBlock(FinanceOpeningPartyCodeV1? answer, Guid partyId, bool customer) =>
            answer is null || answer.PartyId != partyId ? FinanceInstrumentOpeningBatchCodesV1.PartyUnknown
            : !answer.PartyIsActive ? FinanceInstrumentOpeningBatchCodesV1.PartyInactive
            : !answer.AccountIsActive ? FinanceInstrumentOpeningBatchCodesV1.AccountInactive
            : !(customer ? answer.IsCustomer : answer.IsSupplier) ? FinanceInstrumentOpeningBatchCodesV1.PartyRoleMissing
            : null;
    }

    private static string EndorseeErpCode(FinanceInstrumentOpeningBatchLineRow line) => line.EndorseePartyCode ?? "";

    private static bool BankEligible(BankAccountRow bank, Guid currencyId, bool given) =>
        bank.Status == FinanceBankAccountService.Approved && bank.MoneyMovementEligible == true && bank.CurrencyId == currencyId
        && (!given || !string.IsNullOrWhiteSpace(bank.Iban));

    private async Task<Analysis> AnalyzeAsync(Scope scope, string fileName, byte[] content, CancellationToken cancellationToken,
        Guid? batchId = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        var name = fileName.Trim();
        if (name.Length is 0 or > 260 || name.Any(char.IsControl))
            throw new FinanceInstrumentOpeningBatchException(400, FinanceInstrumentOpeningBatchCodesV1.FileInvalid);
        if (content.Length == 0) throw new FinanceInstrumentOpeningBatchException(400, FinanceInstrumentOpeningBatchCodesV1.Empty);
        if (content.Length > FinanceInstrumentOpeningBatchFormatV1.MaximumFileBytes)
            throw new FinanceInstrumentOpeningBatchException(400, FinanceInstrumentOpeningBatchCodesV1.TooLarge);
        var sha = Convert.ToHexStringLower(SHA256.HashData(content));
        var id = batchId ?? Derive(scope.CompanyId, "batch", sha);
        var rows = FinanceOpeningCsv.Parse(content, out var lineNumbers)
            ?? throw new FinanceInstrumentOpeningBatchException(400, FinanceInstrumentOpeningBatchCodesV1.FileInvalid);
        if (rows.Count == 0 || !rows[0].Select(cell => cell.Trim()).SequenceEqual(FinanceInstrumentOpeningBatchFormatV1.Columns,
                StringComparer.Ordinal))
            throw new FinanceInstrumentOpeningBatchException(400, FinanceInstrumentOpeningBatchCodesV1.HeaderInvalid);
        if (rows.Count == 1) throw new FinanceInstrumentOpeningBatchException(400, FinanceInstrumentOpeningBatchCodesV1.Empty);
        if (rows.Count - 1 > FinanceInstrumentOpeningBatchFormatV1.MaximumLines)
            throw new FinanceInstrumentOpeningBatchException(400, FinanceInstrumentOpeningBatchCodesV1.TooLarge);

        var issues = new List<FinanceInstrumentOpeningIssueV1>();
        var warnings = new List<FinanceInstrumentOpeningIssueV1>();
        var parsed = new List<ParsedLine>();
        for (var index = 1; index < rows.Count; index++)
        {
            var lineNumber = lineNumbers[index];
            var cells = rows[index];
            if (cells.Count != FinanceInstrumentOpeningBatchFormatV1.Columns.Count)
            {
                issues.Add(new FinanceInstrumentOpeningIssueV1(lineNumber, "*", FinanceInstrumentOpeningBatchCodesV1.FileInvalid));
                continue;
            }

            var line = ParseLine(lineNumber, cells, issues, warnings);
            parsed.Add(line);
        }

        foreach (var duplicate in parsed.Where(line => line.SourceId.Length > 0)
                     .GroupBy(line => (line.SourceSystem, line.SourceId)).Where(group => group.Count() > 1).SelectMany(group => group.Skip(1)))
            Add(issues, duplicate.LineNumber, "sourceId", FinanceInstrumentOpeningBatchCodesV1.Duplicate);
        var usable = parsed.Where(line => line.SourceSystem.Length is > 0 and <= SourceSystemMaximumLength
            && line.SourceId.Length is > 0 and <= SourceIdMaximumLength).ToArray();
        var loaded = await LoadedSourcesAsync([.. usable.Select(line => line.SourceId).Distinct(StringComparer.Ordinal)], cancellationToken);
        foreach (var line in usable.Where(line => loaded.Contains((line.SourceSystem, line.SourceId))))
            Add(issues, line.LineNumber, "sourceId", FinanceInstrumentOpeningBatchCodesV1.SourceLoaded);
        // #1307 review B P3: one cut-off per file — the first line's opening date is the batch's; another date is refused.
        var cutOff = parsed.Select(line => line.AsOfDate).FirstOrDefault(date => date is not null);
        foreach (var line in parsed.Where(line => line.AsOfDate is { } date && date != cutOff))
            Add(issues, line.LineNumber, "asOfDate", FinanceInstrumentOpeningBatchCodesV1.AsOfDateMismatch);
        // FNS-D310: that one date is the company's approved cut-off; a file of another day is not this opening.
        if (cutOff is { } fileDate && fileDate != await RequireOpeningCutoffAsync(scope, cancellationToken))
            foreach (var line in parsed.Where(line => line.AsOfDate == fileDate))
                Add(issues, line.LineNumber, "asOfDate", FinanceInstrumentOpeningBatchCodesV1.AsOfDateNotCutoff);

        var codes = parsed.SelectMany(line => new[] { line.PartyCode, line.EndorseePartyCode })
            .Where(code => code.Length is > 0 and <= CodeMaximumLength && !code.Any(char.IsControl))
            .Distinct(StringComparer.Ordinal).ToArray();
        var resolved = codes.Length == 0 ? [] : await ResolvePartiesAsync(scope, codes, cancellationToken);
        var candidates = await CurrencyCandidatesAsync(scope, cancellationToken);
        var banks = await BankAccountsAsync([.. parsed.SelectMany(line => new[] { line.CollectionBankAccountCode, line.OwnBankAccountCode })
            .Where(code => code.Length is > 0 and <= BankAccountCodeMaximumLength).Select(FinanceBankAccountCode.Normalize)
            .Where(FinanceBankAccountCode.IsValid).Distinct(StringComparer.Ordinal)], cancellationToken);
        await RequireStillAsync(scope, cancellationToken);

        var profiles = new Dictionary<(Guid, string, DateOnly), MoneyProfileV1?>();
        var accepted = new List<Accepted>();
        foreach (var line in parsed)
        {
            var received = line.Direction == FinanceInstrumentOpeningBatchFormatV1.Received;
            FinanceOpeningPartyCodeV1? account = null;
            if (line.PartyCode.Length is > 0 and <= CodeMaximumLength && line.Direction.Length > 0)
                account = Resolve(line.PartyCode, customer: received, "partyCode");
            FinanceOpeningPartyCodeV1? endorsee = null;
            if (received && line.Status == FinanceInstrumentOpeningBatchFormatV1.Endorsed && line.EndorseePartyCode.Length is > 0 and <= CodeMaximumLength)
            {
                endorsee = Resolve(line.EndorseePartyCode, customer: false, "endorseePartyCode");
                if (endorsee is not null && account is not null && endorsee.CompanyAccountId == account.CompanyAccountId)
                {
                    Add(issues, line.LineNumber, "endorseePartyCode", FinanceInstrumentOpeningBatchCodesV1.EndorseeSameAccount);
                    endorsee = null;
                }
            }

            Guid? currencyId = null;
            if (line.CurrencyCode.Length is > 0 and <= CurrencyCodeMaximumLength)
            {
                var currency = candidates.Where(candidate => string.Equals(candidate.Code, line.CurrencyCode, StringComparison.Ordinal))
                    .DistinctBy(candidate => candidate.CurrencyId).ToArray();
                if (currency.Length == 0) Add(issues, line.LineNumber, "currencyCode", FinanceInstrumentOpeningBatchCodesV1.CurrencyUnknown);
                else if (currency.Length > 1) Add(issues, line.LineNumber, "currencyCode", FinanceInstrumentOpeningBatchCodesV1.CurrencyAmbiguous);
                else currencyId = currency[0].CurrencyId;
            }

            if (currencyId is { } resolvedCurrency)
            {
                var lira = resolvedCurrency == SettingsCurrencyIdentitiesV1.TurkishLira;
                foreach (var (value, field) in new[] { (line.ExchangeRate, "kur"), (line.MikroFunctionalAmount, "tlKarsiligi") })
                {
                    if (lira && value.Length > 0) Add(issues, line.LineNumber, field, FinanceInstrumentOpeningBatchCodesV1.LiraValueNotAllowed);
                    else if (!lira && value.Length == 0) Add(issues, line.LineNumber, field, FinanceInstrumentOpeningBatchCodesV1.Required);
                }
            }

            BankAccountRow? bank = null;
            var bankCode = received ? line.CollectionBankAccountCode : line.OwnBankAccountCode;
            var bankField = received ? "collectionBankAccountCode" : "ownBankAccountCode";
            if (bankCode.Length is > 0 and <= BankAccountCodeMaximumLength && (!received || line.Status == FinanceInstrumentOpeningBatchFormatV1.AtBank))
            {
                // YOL-D118: matched by the account's code, normalised the same way it is stored (case-insensitive).
                var normalizedBankCode = FinanceBankAccountCode.Normalize(bankCode);
                var found = banks.Where(candidate => string.Equals(candidate.Code, normalizedBankCode, StringComparison.Ordinal)).ToArray();
                if (found.Length != 1) Add(issues, line.LineNumber, bankField, FinanceInstrumentOpeningBatchCodesV1.BankAccountUnknown);
                else if (currencyId is { } bankCurrency && !BankEligible(found[0], bankCurrency, !received))
                    Add(issues, line.LineNumber, bankField, FinanceInstrumentOpeningBatchCodesV1.BankAccountIneligible);
                else bank = found[0];
            }

            MoneyProfileV1? profile = null;
            var amountLine = line;
            if (currencyId is { } profileCurrency && line.AsOfDate is { } asOf && line.Direction.Length > 0)
            {
                var operation = received ? ReceivedOperation : GivenOperation;
                if (!profiles.TryGetValue((profileCurrency, operation, asOf), out profile))
                {
                    profile = await ProfileAsync(scope, profileCurrency, operation, asOf, cancellationToken);
                    profiles[(profileCurrency, operation, asOf)] = profile;
                }

                if (profile is null) Add(issues, line.LineNumber, "currencyCode", FinanceInstrumentOpeningBatchCodesV1.MoneyProfileUnavailable);
                // YOL-D268: the scale is the value's (843.9960 has 3 decimals); trailing zeros beyond it are dropped, a
                // text already within the scale is kept as written.
                else if (FinanceExactDecimalText.TryParsePositive(line.Amount, out _))
                {
                    if (AmountAtScale(line.Amount, profile.Scale) is { } fitted)
                        amountLine = line with { Amount = fitted };
                    else
                        Add(issues, line.LineNumber, "amount", FinanceInstrumentOpeningBatchCodesV1.AmountScaleInvalid);
                }
            }

            if (account is not null && currencyId is { } found2 && profile is not null && line.Valid
                && (bank is not null || received && line.Status != FinanceInstrumentOpeningBatchFormatV1.AtBank)
                && (endorsee is not null || line.Status != FinanceInstrumentOpeningBatchFormatV1.Endorsed))
                accepted.Add(new Accepted(amountLine, account, endorsee, found2, profile, bank));

            FinanceOpeningPartyCodeV1? Resolve(string code, bool customer, string field)
            {
                // Received names the customer side (ERP code or Mikro sales code, Mikro 120); given and the endorsee name
                // the supplier side (ERP code or Mikro purchase code, Mikro 320).
                var other = customer ? FinanceOpeningPartyCodeMatchV1.PurchaseCode : FinanceOpeningPartyCodeMatchV1.SalesCode;
                var matches = resolved.Where(answer => answer.Code == code && answer.MatchedBy != other)
                    .DistinctBy(answer => answer.CompanyAccountId).ToArray();
                var blocked = matches.Length == 0 ? FinanceInstrumentOpeningBatchCodesV1.PartyUnknown
                    : matches.Length > 1 ? FinanceInstrumentOpeningBatchCodesV1.PartyAmbiguous
                    : !matches[0].PartyIsActive ? FinanceInstrumentOpeningBatchCodesV1.PartyInactive
                    : !matches[0].AccountIsActive ? FinanceInstrumentOpeningBatchCodesV1.AccountInactive
                    : !(customer ? matches[0].IsCustomer : matches[0].IsSupplier) ? FinanceInstrumentOpeningBatchCodesV1.PartyRoleMissing
                    : null;
                if (blocked is null) return matches[0];
                Add(issues, line.LineNumber, field, blocked);
                return null;
            }
        }

        // Item 8: the same instrument twice in the file, in another live batch, or already recorded in the ERP.
        var keyed = accepted.Select(item => (Item: item, Key: SerialKeyOf(item.Line, item.Bank))).ToArray();
        foreach (var duplicate in keyed.GroupBy(item => (item.Item.Line.Direction, item.Key)).Where(group => group.Count() > 1)
                     .SelectMany(group => group.Skip(1)))
            Add(issues, duplicate.Item.Line.LineNumber, "serialNumber", FinanceInstrumentOpeningBatchCodesV1.SerialDuplicate);
        var probes = keyed.Select(item => (DirectionOf(item.Item.Line.Direction), item.Key)).ToArray();
        var held = await HeldSerialsAsync(probes, cancellationToken);
        var inUse = await SerialsInUseAsync([.. keyed.Select(item => (DirectionOf(item.Item.Line.Direction), item.Item.Line.SerialNumber))],
            cancellationToken);
        foreach (var (item, key) in keyed)
        {
            var probe = (DirectionOf(item.Line.Direction), key);
            if (held.Contains(probe)) Add(issues, item.Line.LineNumber, "serialNumber", FinanceInstrumentOpeningBatchCodesV1.SerialInOpenBatch);
            if (inUse.Contains(probe)) Add(issues, item.Line.LineNumber, "serialNumber", FinanceInstrumentOpeningBatchCodesV1.SerialInUse);
        }

        await RequireStillAsync(scope, cancellationToken);

        var lines = new List<FinanceInstrumentOpeningBatchLineRow>();
        foreach (var (item, key) in keyed)
        {
            var line = item.Line;
            var foreign = item.CurrencyId != SettingsCurrencyIdentitiesV1.TurkishLira;
            // YOL-D105, FNS-D164: the ERP computes the TL value (amount x the rate, kurus, half up); the file's Mikro value is
            // only compared and kept beside it.
            var functional = foreign ? FinanceFunctionalAmountCalculator.TlValue(line.Amount, line.ExchangeRate) : null;
            if (functional is not null && FinancePartyCreditLimitService.IsExactAmount(line.MikroFunctionalAmount)
                && !FinanceExactDecimalText.Equal(functional, line.MikroFunctionalAmount))
                Add(warnings, line.LineNumber, "tlKarsiligi", FinanceInstrumentOpeningBatchCodesV1.FunctionalAmountDiffers);
            var lineWarnings = new List<string>();
            foreach (var party in new[] { item.Account, item.Endorsee }.OfType<FinanceOpeningPartyCodeV1>())
            {
                if (party.MatchedBy == FinanceOpeningPartyCodeMatchV1.SalesCode) lineWarnings.Add(FinanceInstrumentOpeningBatchCodesV1.MatchedBySalesCode);
                if (party.MatchedBy == FinanceOpeningPartyCodeMatchV1.PurchaseCode) lineWarnings.Add(FinanceInstrumentOpeningBatchCodesV1.MatchedByPurchaseCode);
            }

            lineWarnings.AddRange(warnings.Where(warning => warning.LineNumber == line.LineNumber).Select(warning => warning.Code));
            var received = line.Direction == FinanceInstrumentOpeningBatchFormatV1.Received;
            lines.Add(new FinanceInstrumentOpeningBatchLineRow
            {
                CompanyId = scope.CompanyId, BatchId = id, LineNumber = line.LineNumber, SourceSystem = line.SourceSystem,
                SourceId = line.SourceId, Direction = DirectionOf(line.Direction),
                Kind = line.Kind == FinanceInstrumentOpeningBatchFormatV1.Cheque ? ChequeKind : NoteKind, StatusText = line.Status,
                SerialNumber = line.SerialNumber, Drawer = received ? line.Drawer : null,
                BankName = received && line.BankName.Length > 0 ? line.BankName : null,
                BranchName = line.BranchName.Length > 0 ? line.BranchName : null, PartyCodeAsWritten = line.PartyCode,
                PartyCode = item.Account.PartyCode, LegalName = Truncate(item.Account.LegalName, LegalNameMaximumLength),
                PartyId = item.Account.PartyId, CompanyAccountId = item.Account.CompanyAccountId,
                IssuedOrReceivedOn = line.IssuedOrReceivedOn!.Value, AsOfDate = line.AsOfDate!.Value, DueOn = line.DueOn!.Value,
                CurrencyId = item.CurrencyId, CurrencyCode = line.CurrencyCode, AmountText = line.Amount,
                ProfileId = item.Profile.Profile.ProfileId.ToString(), ProfileVersion = item.Profile.Profile.Version.ToString(CultureInfo.InvariantCulture),
                ExchangeRateText = foreign && functional is not null ? line.ExchangeRate : null, FunctionalAmountText = functional,
                MikroFunctionalAmountText = foreign && functional is not null ? line.MikroFunctionalAmount : null,
                BankAccountId = item.Bank?.Id, BankAccountName = item.Bank?.DisplayName,
                EndorseePartyCodeAsWritten = item.Endorsee is null ? null : line.EndorseePartyCode,
                EndorseePartyCode = item.Endorsee?.PartyCode,
                EndorseeLegalName = item.Endorsee is null ? null : Truncate(item.Endorsee.LegalName, LegalNameMaximumLength),
                EndorseePartyId = item.Endorsee?.PartyId, EndorseeCompanyAccountId = item.Endorsee?.CompanyAccountId,
                SerialKey = key, Warnings = string.Join(',', lineWarnings.Distinct(StringComparer.Ordinal)),
                InstrumentId = Derive(id, "instrument", line.LineNumber),
            });
        }

        var totals = Totals(parsed.Where(line => line.Direction.Length > 0 && line.Status.Length > 0 && line.CurrencyCode.Length > 0
                && FinancePartyCreditLimitService.IsExactAmount(line.Amount))
            .Select(line => (line.Direction, line.Status, line.CurrencyCode, line.Amount)));
        var preview = new FinanceInstrumentOpeningPreviewV1(name, sha, parsed.Count, totals,
            [.. issues.OrderBy(issue => issue.LineNumber).ThenBy(issue => issue.Field, StringComparer.Ordinal).ThenBy(issue => issue.Code, StringComparer.Ordinal)],
            [.. warnings.Concat(lines.SelectMany(line => line.Warnings.Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Where(code => code is FinanceInstrumentOpeningBatchCodesV1.MatchedBySalesCode or FinanceInstrumentOpeningBatchCodesV1.MatchedByPurchaseCode)
                    .Distinct(StringComparer.Ordinal)
                    .Select(code => new FinanceInstrumentOpeningIssueV1(line.LineNumber, "partyCode", code))))
                .OrderBy(warning => warning.LineNumber).ThenBy(warning => warning.Code, StringComparer.Ordinal)]);
        return new Analysis(preview, lines);
    }

    /// <summary>One CSV row's cells as written, with every form issue of the row (direction-specific rules included).</summary>
    private static ParsedLine ParseLine(int lineNumber, IReadOnlyList<string> cells, List<FinanceInstrumentOpeningIssueV1> issues,
        List<FinanceInstrumentOpeningIssueV1> warnings)
    {
        string Cell(int column) => cells[column].Trim();
        var before = issues.Count;
        var direction = Cell(2);
        var kind = Cell(3);
        var status = Cell(4);
        var issuedOn = ParseDate(Cell(10), "issuedOrReceivedOn");
        var asOf = ParseDate(Cell(11), "asOfDate");
        var dueOn = ParseDate(Cell(12), "dueOn");
        var line = new ParsedLine(lineNumber, Cell(0), Cell(1), direction, kind, status, Cell(5), Cell(6), Cell(7), Cell(8), Cell(9),
            issuedOn, asOf, dueOn, Cell(13), Cell(14), Cell(15), Cell(16), Cell(17), Cell(18), Cell(19), true);
        Require(line.SourceSystem, "sourceSystem", SourceSystemMaximumLength);
        if (!line.SourceSystem.All(char.IsAscii)) Add(issues, lineNumber, "sourceSystem", FinanceInstrumentOpeningBatchCodesV1.SourceSystemNotAscii);
        Require(line.SourceId, "sourceId", SourceIdMaximumLength);
        var directionKnown = Enumerated(direction, "direction", FinanceInstrumentOpeningBatchFormatV1.Directions);
        var kindKnown = Enumerated(kind, "instrumentKind", FinanceInstrumentOpeningBatchFormatV1.Kinds);
        if (status.Length == 0) Add(issues, lineNumber, "status", FinanceInstrumentOpeningBatchCodesV1.Required);
        else if (directionKnown && kindKnown && !FinanceInstrumentOpeningBatchFormatV1.IsAllowedStatus(direction, kind, status))
            Add(issues, lineNumber, "status", FinanceInstrumentOpeningBatchCodesV1.StatusNotAllowed);
        else if (!FinanceInstrumentOpeningBatchFormatV1.ReceivedStatuses.Concat(FinanceInstrumentOpeningBatchFormatV1.GivenStatuses)
                     .Contains(status, StringComparer.Ordinal))
            Add(issues, lineNumber, "status", FinanceInstrumentOpeningBatchCodesV1.ValueInvalid);
        Require(line.SerialNumber, "serialNumber", CustomerInstrumentRules.SerialNumberMaximumLength);
        Require(line.PartyCode, "partyCode", CodeMaximumLength);
        Require(line.CurrencyCode, "currencyCode", CurrencyCodeMaximumLength);
        Optional(line.BranchName, "branchName", CustomerInstrumentRules.PartyTextMaximumLength);
        if (line.Amount.Length == 0) Add(issues, lineNumber, "amount", FinanceInstrumentOpeningBatchCodesV1.Required);
        // YOL-D268: "12.500" in an amount column is refused, never read (the rate column "kur" is not an amount).
        else if (AmountRefusal(line.Amount) is { } amountRefusal) Add(issues, lineNumber, "amount", amountRefusal);
        if (line.ExchangeRate.Length > 0 && (line.ExchangeRate.Length > FinanceOpenItemExchange.RateMaximumLength
                || !CashTransferValidator.IsRateText(line.ExchangeRate)))
            Add(issues, lineNumber, "kur", FinanceInstrumentOpeningBatchCodesV1.AmountInvalid);
        if (line.MikroFunctionalAmount.Length > 0 && AmountRefusal(line.MikroFunctionalAmount) is { } functionalRefusal)
            Add(issues, lineNumber, "tlKarsiligi", functionalRefusal);
        if (issuedOn is { } issued && asOf is { } opening && issued > opening)
            Add(issues, lineNumber, "issuedOrReceivedOn", FinanceInstrumentOpeningBatchCodesV1.DateAfterOpening);
        if (asOf is { } openingDate && dueOn is { } due && due < openingDate)
            Add(warnings, lineNumber, "dueOn", FinanceInstrumentOpeningBatchCodesV1.DueBeforeOpening);

        if (direction == FinanceInstrumentOpeningBatchFormatV1.Received)
        {
            // A received instrument names its drawer (keşideci), a cheque its drawee bank; the endorsee only when endorsed,
            // the collection bank account only when at the bank; never an own bank account.
            Require(line.Drawer, "drawer", CustomerInstrumentRules.PartyTextMaximumLength);
            if (kind == FinanceInstrumentOpeningBatchFormatV1.Cheque) Require(line.BankName, "bankName", CustomerInstrumentRules.PartyTextMaximumLength);
            else Optional(line.BankName, "bankName", CustomerInstrumentRules.PartyTextMaximumLength);
            Conditional(line.EndorseePartyCode, "endorseePartyCode", status == FinanceInstrumentOpeningBatchFormatV1.Endorsed, CodeMaximumLength);
            Conditional(line.CollectionBankAccountCode, "collectionBankAccountCode", status == FinanceInstrumentOpeningBatchFormatV1.AtBank,
                BankAccountCodeMaximumLength);
            Forbid(line.OwnBankAccountCode, "ownBankAccountCode");
        }
        else if (direction == FinanceInstrumentOpeningBatchFormatV1.Given)
        {
            // A given instrument is the company's own: no drawer, drawee bank, endorsee or collection bank; its own bank
            // account is required (the account it is paid from at maturity).
            Forbid(line.Drawer, "drawer");
            Forbid(line.BankName, "bankName");
            // SINAN-CEVAP 7591553851 item 5: the drawee bank and branch belong to a received cheque (kept on it beside the
            // collection bank account); a given instrument has neither, so a branch there would be dropped silently.
            Forbid(line.BranchName, "branchName");
            Forbid(line.EndorseePartyCode, "endorseePartyCode");
            Forbid(line.CollectionBankAccountCode, "collectionBankAccountCode");
            Require(line.OwnBankAccountCode, "ownBankAccountCode", BankAccountCodeMaximumLength);
        }

        return line with { Valid = issues.Count == before };

        void Require(string value, string field, int maximum)
        {
            if (value.Length == 0) Add(issues, lineNumber, field, FinanceInstrumentOpeningBatchCodesV1.Required);
            else if (value.Length > maximum || value.Any(char.IsControl)) Add(issues, lineNumber, field, FinanceInstrumentOpeningBatchCodesV1.TooLong);
        }

        void Optional(string value, string field, int maximum)
        {
            if (value.Length > maximum || value.Any(char.IsControl)) Add(issues, lineNumber, field, FinanceInstrumentOpeningBatchCodesV1.TooLong);
        }

        void Conditional(string value, string field, bool required, int maximum)
        {
            if (required) Require(value, field, maximum);
            else Forbid(value, field);
        }

        void Forbid(string value, string field)
        {
            if (value.Length > 0) Add(issues, lineNumber, field, FinanceInstrumentOpeningBatchCodesV1.FieldNotAllowed);
        }

        bool Enumerated(string value, string field, IReadOnlyList<string> allowed)
        {
            if (value.Length == 0) { Add(issues, lineNumber, field, FinanceInstrumentOpeningBatchCodesV1.Required); return false; }
            if (allowed.Contains(value, StringComparer.Ordinal)) return true;
            Add(issues, lineNumber, field, FinanceInstrumentOpeningBatchCodesV1.ValueInvalid);
            return false;
        }

        DateOnly? ParseDate(string value, string field)
        {
            if (value.Length == 0) { Add(issues, lineNumber, field, FinanceInstrumentOpeningBatchCodesV1.Required); return null; }
            if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                && date.Year >= 1900) return date;
            Add(issues, lineNumber, field, FinanceInstrumentOpeningBatchCodesV1.DateInvalid);
            return null;
        }
    }

    /// <summary>
    /// The item 8 identity of a line, hashed: a received instrument's kind, serial, drawer and bank (the ERP's own identity
    /// index, <c>UX_CustomerInstruments_Identity</c>); a given one's own bank account, kind and serial
    /// (<c>UX_GivenInstruments_LiveSerial</c>). #1307 review B P3: the texts are compared like those indexes' columns
    /// (database default collation <c>SQL_Latin1_General_CP1_CI_AS</c>) for the common differences: case and trailing spaces are ignored, so "AKBANK" and "Akbank " are one instrument at
    /// preview and approval, not only when the instrument is written. Upper-casing with the invariant culture may join a few
    /// more pairs than the collation (for example a dotless ı with I), which only refuses earlier. Equalities that only the
    /// database collation knows (ß/SS, ligatures, width, or another production collation such as Turkish_CI_AS) are not
    /// caught here: the identity index still refuses them when the instrument is written (serial_in_use, the approval
    /// answers apply_refused) — fail-closed, only later.
    /// </summary>
    internal static string SerialKey(int direction, int kind, string serial, string? drawer, string? bankName, Guid? bankAccountId) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(direction == ReceivedDirection
            ? $"received\n{kind}\n{Normal(serial)}\n{Normal(drawer)}\n{(bankName is null ? "\u0000" : Normal(bankName))}"
            : $"given\n{bankAccountId:N}\n{kind}\n{Normal(serial)}")));

    private static string Normal(string? value) => (value ?? string.Empty).TrimEnd(' ').ToUpperInvariant();

    private static string SerialKeyOf(ParsedLine line, BankAccountRow? bank) => line.Direction == FinanceInstrumentOpeningBatchFormatV1.Received
        ? SerialKey(ReceivedDirection, line.Kind == FinanceInstrumentOpeningBatchFormatV1.Cheque ? ChequeKind : NoteKind, line.SerialNumber,
            line.Drawer, line.BankName.Length > 0 ? line.BankName : null, null)
        : SerialKey(GivenDirection, line.Kind == FinanceInstrumentOpeningBatchFormatV1.Cheque ? ChequeKind : NoteKind, line.SerialNumber,
            null, null, bank!.Id);

    private static void Add(List<FinanceInstrumentOpeningIssueV1> list, int lineNumber, string field, string code) =>
        list.Add(new FinanceInstrumentOpeningIssueV1(lineNumber, field, code));

    /// <summary>
    /// An amount column's text (amount, tlKarsiligi): null when it is an exact positive amount; "12.500" is ambiguous
    /// (YOL-D268), never read. The rate column (kur) is not an amount and never comes here.
    /// </summary>
    internal static string? AmountRefusal(string value) =>
        DecimalEntryText.IsAmbiguous(value) ? FinanceInstrumentOpeningBatchCodesV1.AmountAmbiguous
        : value.Length <= AmountMaximumLength && FinancePartyCreditLimitService.IsExactAmount(value)
          && FinanceExactDecimalText.TryParsePositive(value, out _) ? null
        : FinanceInstrumentOpeningBatchCodesV1.AmountInvalid;

    /// <summary>
    /// The face value at the money profile's scale (YOL-D268: measured on the value, so 1250.500 at 2 is 1250.50 and a
    /// text already within the scale is kept as written); null when the value needs more decimals (never rounded).
    /// </summary>
    internal static string? AmountAtScale(string amount, int scale) => DecimalEntryText.WithinScale(amount, scale);

    internal static int DirectionOf(string direction) =>
        direction == FinanceInstrumentOpeningBatchFormatV1.Received ? ReceivedDirection : GivenDirection;

    internal static string DirectionName(int direction) =>
        direction == ReceivedDirection ? FinanceInstrumentOpeningBatchFormatV1.Received : FinanceInstrumentOpeningBatchFormatV1.Given;

    /// <summary>Lines and exact amount sums per direction, status and currency code (ordinal order).</summary>
    internal static IReadOnlyList<FinanceInstrumentOpeningTotalV1> Totals(
        IEnumerable<(string Direction, string Status, string CurrencyCode, string Amount)> lines) =>
        [.. lines.GroupBy(line => (line.Direction, line.Status, line.CurrencyCode))
            .OrderBy(group => group.Key.Direction, StringComparer.Ordinal).ThenBy(group => group.Key.Status, StringComparer.Ordinal)
            .ThenBy(group => group.Key.CurrencyCode, StringComparer.Ordinal)
            .Select(group => new FinanceInstrumentOpeningTotalV1(group.Key.Direction, group.Key.Status, group.Key.CurrencyCode,
                group.Count(), ExactSum(group.Select(line => line.Amount))))];

    private static string ExactSum(IEnumerable<string> amounts)
    {
        FinanceExactDecimalText.TryParseNonNegative("0", out var sum);
        foreach (var amount in amounts)
            if (FinanceExactDecimalText.TryParsePositive(amount, out var value)) sum = sum.Add(value);
        return sum.Text;
    }

    /// <summary>FNS-D310: the approved cut-off; not configured or not readable refuses the batch as unavailable.</summary>
    private async Task<DateOnly> RequireOpeningCutoffAsync(Scope scope, CancellationToken cancellationToken) =>
        await FinanceOpeningLedgerDay.CutoffAsync(openingCutoff, scope.CompanyId, cancellationToken)
            ?? throw new FinanceInstrumentOpeningBatchException(503, FinanceInstrumentOpeningBatchCodesV1.OwnerUnavailable);

    /// <summary>The shared opening period gate (<see cref="FinanceOpeningPeriodGate"/>), fenced again after it.</summary>
    private async Task RequireOpenPeriodAsync(Scope scope, CancellationToken cancellationToken)
    {
        var answer = await FinanceOpeningPeriodGate.ReadAsync(openingPeriod, scope.CompanyId, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        if (!FinanceOpeningPeriodGate.IsOpen(answer))
            throw new FinanceInstrumentOpeningBatchException(409, FinanceInstrumentOpeningBatchCodesV1.PeriodNotOpen);
    }

    private async Task<IReadOnlyList<FinanceOpeningPartyCodeV1>> ResolvePartiesAsync(Scope scope, IReadOnlyCollection<string> codes,
        CancellationToken cancellationToken)
    {
        if (codes.Count == 0) return [];
        IReadOnlyList<FinanceOpeningPartyCodeV1> answer;
        try
        {
            answer = await parties.ResolveAsync(codes, cancellationToken);
        }
        catch (FinanceCreditLimitOpeningBatchException exception)
        {
            // #1307 review A P3-4: the Cari port's refusal is told in this batch's own words — an authority answer stays a
            // (code-less on the wire) 401/403; anything else is this batch's owner being unavailable, never another batch's code.
            await RequireStillAsync(scope, cancellationToken);
            throw exception.Status is 401 or 403
                ? new FinanceInstrumentOpeningBatchException(exception.Status, exception.Status == 401 ? "unauthenticated" : "forbidden",
                    innerException: exception)
                : new FinanceInstrumentOpeningBatchException(503, FinanceInstrumentOpeningBatchCodesV1.OwnerUnavailable, innerException: exception);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await RequireStillAsync(scope, cancellationToken);
            throw new FinanceInstrumentOpeningBatchException(503, FinanceInstrumentOpeningBatchCodesV1.OwnerUnavailable, innerException: exception);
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
            throw new FinanceInstrumentOpeningBatchException(503, FinanceInstrumentOpeningBatchCodesV1.OwnerUnavailable, innerException: exception);
        }

        await RequireStillAsync(scope, cancellationToken);
        return answer;
    }

    /// <summary>
    /// Settings' active money profile of the currency for the operation on the opening date, or null when Settings has
    /// none for that day (a line issue, never a guessed scale). An owner outage is 503.
    /// </summary>
    private async Task<MoneyProfileV1?> ProfileAsync(Scope scope, Guid currencyId, string operation, DateOnly asOf,
        CancellationToken cancellationToken)
    {
        MoneyProfileV1? profile;
        try
        {
            profile = await settings.GetMoneyProfileAsync(currencyId, operation, asOf, cancellationToken);
        }
        catch (SettingsPrerequisiteException exception) when (exception.Code is SettingsPrerequisiteCodesV1.MoneyProfileNotFound
            or "settings_profile_invalid")
        {
            profile = null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await RequireStillAsync(scope, cancellationToken);
            throw new FinanceInstrumentOpeningBatchException(503, FinanceInstrumentOpeningBatchCodesV1.OwnerUnavailable, innerException: exception);
        }

        await RequireStillAsync(scope, cancellationToken);
        return profile is { IsActive: true } && profile.CompanyId == scope.CompanyId && profile.CurrencyId == currencyId
            && profile.Scale >= 0 && profile.Profile.ProfileId != Guid.Empty && profile.Profile.Version > 0
            ? profile : null;
    }

    internal static Guid Derive(Guid owner, string purpose, object part)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"goymenerp.instrument-opening-batch.v1|{owner:N}|{purpose}|{part}")));
        var guid = bytes[..16];
        guid[6] = (byte)((guid[6] & 0x0F) | 0x50);
        guid[8] = (byte)((guid[8] & 0x3F) | 0x80);
        return new Guid(guid, bigEndian: true);
    }

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];

    private static string Reader(bool forDecision) =>
        forDecision ? ErpPermissions.FinanceOpeningBalancesApprove : ErpPermissions.FinanceOpeningBalancesPropose;

    private static FinanceInstrumentOpeningDecisionResultV1 Result(FinanceInstrumentOpeningBatchViewV1 current) =>
        new FinanceInstrumentOpeningDecisionResultV1(current, current.AppliedLines, current.LineCount - current.ExcludedLines);

    private static FinanceInstrumentOpeningDecisionOutcomeV1 Outcome(FinanceInstrumentOpeningDecisionResultV1 result, StoredAnswer stored) =>
        new FinanceInstrumentOpeningDecisionOutcomeV1(result, stored.Replayed, stored.CorrelationId);

    private async Task<Scope> RequireCommandAsync(string permission, FinanceContext context, CommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        var scope = await RequireAsync(permission, cancellationToken);
        if (context.CompanyId != scope.CompanyId || !string.Equals(context.ActorId, scope.ActorId, StringComparison.Ordinal))
            throw new FinanceInstrumentOpeningBatchException(403, "forbidden");
        if (string.IsNullOrWhiteSpace(metadata.IdempotencyKey) || metadata.IdempotencyKey.Trim().Length > 128
            || string.IsNullOrWhiteSpace(context.CorrelationId))
            throw new FinanceInstrumentOpeningBatchException(400, FinanceInstrumentOpeningBatchCodesV1.ValidationFailed);
        return scope;
    }

    private async Task<Scope> RequireAsync(string permission, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(currentUser.UserId))
            throw new FinanceInstrumentOpeningBatchException(401, "unauthenticated");
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || !currentUser.CanAccessCompany(companyContext.CompanyId))
            throw new FinanceInstrumentOpeningBatchException(403, "forbidden");
        if (!ErpPermissions.IsKnown(permission))
            throw new FinanceInstrumentOpeningBatchException(503, FinanceInstrumentOpeningBatchCodesV1.PermissionUnregistered);
        var companyId = companyContext.CompanyId;
        var actorId = currentUser.UserId;
        var granted = await authority.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
        if (!granted.IsGranted || !granted.IsCompanyWide || !companyContext.IsResolved || companyContext.CompanyId != companyId
            || !string.Equals(currentUser.UserId, actorId, StringComparison.Ordinal))
            throw new FinanceInstrumentOpeningBatchException(403, "forbidden");
        return new Scope(companyId, actorId, [.. granted.RoleCodes.Order(StringComparer.Ordinal)], permission);
    }

    private async Task RequireStillAsync(Scope scope, CancellationToken cancellationToken)
    {
        var current = await RequireAsync(scope.Permission, cancellationToken);
        if (current.CompanyId != scope.CompanyId || !string.Equals(current.ActorId, scope.ActorId, StringComparison.Ordinal))
            throw new FinanceInstrumentOpeningBatchException(403, "forbidden");
    }

    private sealed record Scope(Guid CompanyId, string ActorId, IReadOnlyCollection<string> RoleCodes, string Permission);

    private sealed record ParsedLine(int LineNumber, string SourceSystem, string SourceId, string Direction, string Kind,
        string Status, string SerialNumber, string Drawer, string BankName, string BranchName, string PartyCode,
        DateOnly? IssuedOrReceivedOn, DateOnly? AsOfDate, DateOnly? DueOn, string CurrencyCode, string Amount,
        string ExchangeRate, string MikroFunctionalAmount, string CollectionBankAccountCode, string EndorseePartyCode,
        string OwnBankAccountCode, bool Valid);

    private sealed record Accepted(ParsedLine Line, FinanceOpeningPartyCodeV1 Account, FinanceOpeningPartyCodeV1? Endorsee,
        Guid CurrencyId, MoneyProfileV1 Profile, BankAccountRow? Bank);

    private sealed record Analysis(FinanceInstrumentOpeningPreviewV1 Preview, IReadOnlyList<FinanceInstrumentOpeningBatchLineRow> Lines);

    private sealed record LineBlock(int LineNumber, string Field, string Code);
}
