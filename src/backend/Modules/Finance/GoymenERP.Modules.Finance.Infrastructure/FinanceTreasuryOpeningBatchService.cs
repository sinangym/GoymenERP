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
/// Q-04 B (kural, daraltılmış B; YOL-D51, YOL-D55, YOL-D61, YOL-D83, YOL-D93, YOL-D113, DEC-MIG-001, FNS-D23, FNS-D42,
/// FNS-D84, FNS-D85, FNS-D86): the cash/bank opening balance file as a hash-bound batch.
/// <list type="bullet">
/// <item><b>Preview</b> (<c>finance.opening-balances.propose</c>): parses the <c>cash-bank-opening</c> template exactly and
/// resolves each line's account in one place (<see cref="ResolveAccountsAsync"/>): a bank line by the account's short code
/// (YOL-D118, normalised), a cash line by the account's display name written exactly (ordinal; the proje reversible
/// technical assumption of 22 December 2026, the cash master having no code). The single-amount rules apply unchanged: an
/// approved account in the line's own currency (one of Settings' money currencies), an exact amount greater than zero
/// (zero and negative refused, as on the single path), an opening date not after today's business day, one cut-off per
/// file, and one opening per (account, currency) — refused while a live opening, a pending line of another batch or another
/// line of the file holds it. Each resolved line shows the account's name, currency and id tail. It writes nothing.</item>
/// <item><b>Submit</b> (same permission, Settings opening period open): the same bytes and the hash the preparer saw.</item>
/// <item><b>Decide</b> (<c>finance.opening-balances.approve</c>, period open): a different person approves or rejects the whole
/// file at the version and hash seen (YOL-D51; the schema refuses a self-decision too). Before an approval every line is
/// resolved again; a changed account, a passivated or re-currencied one, a live opening that appeared meanwhile or a period
/// carry is 409 stale and nothing changes. Each line then records, in its own SERIALIZABLE transaction, the approved opening
/// balance and its one opening movement exactly as the single-amount approval writes them (FNS-D84), naming the batch and
/// the source record; <c>UX_OpeningBalances_Live</c> stays the last defence. A line refused after the re-check stops the
/// run (409 apply_refused); the approver excludes it with a reason (YOL-D55) or continues. A rejection releases the lines.
/// A recorded opening is corrected only by the single-amount reversal (FNS-D85).</item>
/// </list>
/// </summary>
public sealed partial class FinanceTreasuryOpeningBatchService(
    FinanceDbContext dbContext,
    ISettingsMoneyCandidateReader currencies,
    IFinanceOpeningPeriodReader openingPeriod,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IErpAuthorityRevalidationService authority,
    IAuditEventCollector auditEvents,
    ICorrelationContext correlation,
    TimeProvider timeProvider) : IFinanceTreasuryOpeningBatchServiceV1
{
    private const int SourceSystemMaximumLength = 32;
    private const int SourceIdMaximumLength = 128;
    private const int AccountCodeMaximumLength = 200;
    private const int CurrencyCodeMaximumLength = 16;
    private const int AmountMaximumLength = 64;
    private const int ReasonMaximumLength = 1000;

    public async Task<FinanceTreasuryOpeningBatchPreviewV1> PreviewAsync(string fileName, byte[] content,
        CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(ErpPermissions.FinanceOpeningBalancesPropose, cancellationToken);
        return (await AnalyzeAsync(scope, fileName ?? "", content, cancellationToken)).Preview;
    }

    public async Task<FinanceTreasuryOpeningSubmitResultV1> SubmitAsync(string fileName, byte[] content,
        string expectedContentSha256, FinanceContext context, CommandMetadata metadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        var scope = await RequireCommandAsync(ErpPermissions.FinanceOpeningBalancesPropose, context, metadata, cancellationToken);
        // Each submission is its own batch (the same file may come back after a rejection); its key's replay keeps the id and
        // answers before any validation (ADR-011).
        var key = metadata.IdempotencyKey.Trim();
        var sha = Convert.ToHexStringLower(SHA256.HashData(content));
        var batchId = Derive(scope.CompanyId, "batch", $"{sha}\n{key}");
        var payloadHash = PayloadHash(new { batchId, sha, fileName = (fileName ?? "").Trim(), expectedContentSha256 });
        if (await FindReplayAsync(SubmitCommand, KeyHash(key), payloadHash, scope, cancellationToken) is { } replay)
            return new FinanceTreasuryOpeningSubmitResultV1(replay.View, true, replay.CorrelationId);
        await RequireOpenPeriodAsync(scope, cancellationToken);
        var analysis = await AnalyzeAsync(scope, fileName ?? "", content, cancellationToken, batchId);
        if (!string.Equals(analysis.Preview.ContentSha256, expectedContentSha256, StringComparison.Ordinal))
            throw new FinanceTreasuryOpeningBatchException(409, FinanceTreasuryOpeningBatchCodesV1.HashMismatch);
        if (analysis.Preview.Issues.Count > 0)
            throw new FinanceTreasuryOpeningBatchException(422, FinanceTreasuryOpeningBatchCodesV1.HasIssues, analysis.Preview.Issues);
        var answer = await StoreSubmissionAsync(scope, context, metadata, payloadHash, batchId, analysis, cancellationToken);
        return new FinanceTreasuryOpeningSubmitResultV1(answer.View, answer.Replayed, answer.CorrelationId);
    }

    public async Task<FinanceTreasuryOpeningDecisionOutcomeV1> DecideAsync(Guid batchId, DecideFinanceTreasuryOpeningBatchV1 request,
        FinanceContext context, CommandMetadata metadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireCommandAsync(ErpPermissions.FinanceOpeningBalancesApprove, context, metadata, cancellationToken);
        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (!request.Approve && reason is null || reason?.Length > ReasonMaximumLength)
            throw new FinanceTreasuryOpeningBatchException(400, FinanceTreasuryOpeningBatchCodesV1.ReasonRequired);
        var keyHash = KeyHash(metadata.IdempotencyKey.Trim());
        var payloadHash = PayloadHash(new { batchId, request.Approve, request.ExpectedVersion, request.ContentSha256, reason });
        var stored = await FindReplayAsync(DecideCommand, keyHash, payloadHash, scope, cancellationToken);
        if (stored is null)
        {
            if (request.Approve)
            {
                await RequireOpenPeriodAsync(scope, cancellationToken);
                if (await ReadBatchAsync(batchId, cancellationToken) is { Status: BatchSubmitted } waiting
                    && waiting.Version == request.ExpectedVersion
                    && string.Equals(waiting.ContentSha256, request.ContentSha256, StringComparison.Ordinal)
                    && !string.Equals(waiting.SubmittedBy, scope.ActorId, StringComparison.Ordinal))
                {
                    var stale = await InspectAsync(scope, await LinesAsync(batchId, cancellationToken), cancellationToken);
                    if (stale.Count > 0 && (await ReadBatchAsync(batchId, cancellationToken))?.Status == BatchSubmitted)
                        throw new FinanceTreasuryOpeningBatchException(409, FinanceTreasuryOpeningBatchCodesV1.Stale,
                            [.. stale.Select(block => new FinanceTreasuryOpeningBatchIssueV1(block.LineNumber, block.Field, block.Code))]);
                }
            }

            stored = await StoreDecisionAsync(scope, context, metadata, keyHash, payloadHash, batchId, request, reason, cancellationToken);
        }

        if (stored.View.Status != FinanceTreasuryOpeningBatchStatusesV1.Approved)
            return Outcome(new FinanceTreasuryOpeningDecisionResultV1(stored.View, 0, 0), stored);
        await ContinueAsync(scope, context, metadata, batchId, cancellationToken);
        return Outcome(Result(await ViewAsync(batchId, cancellationToken)), stored);
    }

    public async Task<FinanceTreasuryOpeningBatchViewV1> ReadAsync(Guid batchId, bool forDecision, CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(Reader(forDecision), cancellationToken);
        var view = await ViewAsync(batchId, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        return view;
    }

    public async Task<FinanceTreasuryOpeningBatchLinesV1> ReadLinesAsync(Guid batchId, bool forDecision, int offset, int limit,
        CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(Reader(forDecision), cancellationToken);
        if (offset < 0 || limit is < 1 or > FinanceTreasuryOpeningBatchFormatV1.MaximumLinesPerPage)
            throw new FinanceTreasuryOpeningBatchException(400, FinanceTreasuryOpeningBatchCodesV1.PageInvalid);
        var page = await LinePageAsync(batchId, offset, limit, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        return page;
    }

    public async Task<FinanceTreasuryOpeningBatchQueueV1> ListForDecisionAsync(CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(ErpPermissions.FinanceOpeningBalancesApprove, cancellationToken);
        var items = await ListOpenAsync(FinanceTreasuryOpeningBatchQueueV1.MaximumItems, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        return new FinanceTreasuryOpeningBatchQueueV1(items);
    }

    public async Task<FinanceTreasuryOpeningBatchPendingLinesV1> ReadPendingLinesAsync(Guid batchId, CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(ErpPermissions.FinanceOpeningBalancesApprove, cancellationToken);
        var view = await ViewAsync(batchId, cancellationToken);
        if (view.Status != FinanceTreasuryOpeningBatchStatusesV1.Approved || view.AppliedLines + view.ExcludedLines >= view.LineCount)
            throw new FinanceTreasuryOpeningBatchException(409, FinanceTreasuryOpeningBatchCodesV1.NotIncomplete);
        var pending = await PendingLinesAsync(batchId, int.MaxValue, cancellationToken);
        var blocks = await InspectAsync(scope, pending, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        return new FinanceTreasuryOpeningBatchPendingLinesV1(view.BatchId, view.Version, [.. pending.Select(line =>
            new FinanceTreasuryOpeningBatchPendingLineV1(line.LineNumber, line.SourceSystem, line.SourceId, KindName(line.TargetKind),
                line.AccountCodeAsWritten, line.AccountName, line.CurrencyCode, line.AmountText,
                [.. blocks.Where(block => block.LineNumber == line.LineNumber)
                    .Select(block => new FinanceTreasuryOpeningBatchBlockV1(block.Field, block.Code))]))]);
    }

    public async Task<FinanceTreasuryOpeningDecisionOutcomeV1> ExcludeLinesAsync(Guid batchId, ExcludeFinanceTreasuryOpeningLinesV1 request,
        FinanceContext context, CommandMetadata metadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireCommandAsync(ErpPermissions.FinanceOpeningBalancesApprove, context, metadata, cancellationToken);
        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (reason is null || reason.Length > ReasonMaximumLength)
            throw new FinanceTreasuryOpeningBatchException(400, FinanceTreasuryOpeningBatchCodesV1.ReasonRequired);
        var numbers = request.LineNumbers ?? [];
        if (numbers.Count == 0 || numbers.Distinct().Count() != numbers.Count)
            throw new FinanceTreasuryOpeningBatchException(400, FinanceTreasuryOpeningBatchCodesV1.LinesRequired);
        int[] ordered = [.. numbers.Order()];
        var keyHash = KeyHash(metadata.IdempotencyKey.Trim());
        var payloadHash = PayloadHash(new { batchId, request.ExpectedVersion, request.ContentSha256, Lines = ordered, reason });
        var stored = await FindReplayAsync(ExcludeCommand, keyHash, payloadHash, scope, cancellationToken);
        if (stored is null)
        {
            await RequireOpenPeriodAsync(scope, cancellationToken);
            var blocked = new HashSet<int>();
            if (await ReadBatchAsync(batchId, cancellationToken) is { Status: BatchApproved })
                blocked.UnionWith((await InspectAsync(scope, await PendingLinesAsync(batchId, int.MaxValue, cancellationToken),
                    cancellationToken)).Select(block => block.LineNumber));
            stored = await StoreExclusionAsync(scope, context, metadata, keyHash, payloadHash, batchId, request, ordered, reason, blocked,
                cancellationToken);
        }

        await ContinueAsync(scope, context, metadata, batchId, cancellationToken);
        return Outcome(Result(await ViewAsync(batchId, cancellationToken)), stored);
    }

    /// <summary>
    /// Records what is still pending after a decision or an exclusion. With nothing pending (a replay of a finished batch) no
    /// opening is written, so the period gate does not run and a replay after the period closed is still a replay.
    /// </summary>
    private async Task ContinueAsync(Scope scope, FinanceContext context, CommandMetadata metadata, Guid batchId,
        CancellationToken cancellationToken)
    {
        if ((await PendingLinesAsync(batchId, 1, cancellationToken)).Count == 0)
        {
            await RecordApplyOutcomeAsync(scope, context, metadata, batchId, null, cancellationToken);
            return;
        }

        var period = await RequireOpenPeriodAsync(scope, cancellationToken);
        await ApplyAsync(scope, context, metadata, batchId, period, cancellationToken);
    }

    /// <summary>
    /// Records the batch's pending lines (at most <see cref="FinanceTreasuryOpeningBatchFormatV1.MaximumLinesPerApply"/> per
    /// call), each in its own transaction; blocked lines are kept as the batch's failure code and answered 409 apply_refused.
    /// </summary>
    private async Task ApplyAsync(Scope scope, FinanceContext context, CommandMetadata metadata, Guid batchId,
        FinanceOpeningPeriodAnswer period, CancellationToken cancellationToken)
    {
        var pending = await PendingLinesAsync(batchId, FinanceTreasuryOpeningBatchFormatV1.MaximumLinesPerApply, cancellationToken);
        var blocks = (await InspectAsync(scope, pending, cancellationToken)).ToList();
        foreach (var line in pending.Where(line => blocks.All(block => block.LineNumber != line.LineNumber)))
        {
            await RequireStillAsync(scope, cancellationToken);
            if (await RecordLineAsync(scope, context, metadata, batchId, line.LineNumber, period, cancellationToken) is { } refused)
                blocks.Add(refused);
        }

        await RequireStillAsync(scope, cancellationToken);
        var first = blocks.OrderBy(block => block.LineNumber).FirstOrDefault();
        await RecordApplyOutcomeAsync(scope, context, metadata, batchId, first?.Code, cancellationToken);
        if (first is not null)
            throw new FinanceTreasuryOpeningBatchException(409, FinanceTreasuryOpeningBatchCodesV1.ApplyRefused,
                [.. blocks.OrderBy(block => block.LineNumber).ThenBy(block => block.Field, StringComparer.Ordinal)
                    .Select(block => new FinanceTreasuryOpeningBatchIssueV1(block.LineNumber, block.Field, block.Code))]);
    }

    /// <summary>
    /// The approval's checks over stored lines: the code resolves again to the same approved account in the same currency
    /// (a passivated, renamed, re-coded or replaced account is refused), the currency is still one of Settings' money
    /// currencies, no live opening has appeared for the account and currency, and no active period carry has captured the
    /// opening date (FNS-D42).
    /// </summary>
    private async Task<IReadOnlyList<LineBlock>> InspectAsync(Scope scope, IReadOnlyList<FinanceTreasuryOpeningBatchLineRow> lines,
        CancellationToken cancellationToken)
    {
        if (lines.Count == 0) return [];
        var resolved = await ResolveAccountsAsync([.. lines.Select(line => (line.TargetKind, line.AccountCodeAsWritten))], cancellationToken);
        var candidates = await CurrencyCandidatesAsync(scope, cancellationToken);
        var live = await LiveOpeningsAsync([.. lines.Select(line => line.AccountId).Distinct()], cancellationToken);
        var carried = await CarriedDatesAsync([.. lines.Select(line => line.AsOfDate).Distinct()], cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        var blocks = new List<LineBlock>();
        foreach (var line in lines)
        {
            if (AccountBlock(line, resolved.GetValueOrDefault((line.TargetKind, line.AccountCodeAsWritten))) is { } refused) blocks.Add(refused);
            if (!candidates.Any(candidate => candidate.CurrencyId == line.CurrencyId))
                blocks.Add(new LineBlock(line.LineNumber, "currencyCode", FinanceTreasuryOpeningBatchCodesV1.CurrencyUnknown));
            if (live.Contains((line.TargetKind, line.AccountId, line.CurrencyId)))
                blocks.Add(new LineBlock(line.LineNumber, "accountCode", FinanceTreasuryOpeningBatchCodesV1.OpeningBalanceExists));
            if (carried.Contains(line.AsOfDate))
                blocks.Add(new LineBlock(line.LineNumber, "asOfDate", FinanceTreasuryOpeningBatchCodesV1.PeriodCarried));
        }

        return [.. blocks.OrderBy(block => block.LineNumber).ThenBy(block => block.Field, StringComparer.Ordinal)];
    }

    /// <summary>
    /// The code as written still names the account the line was submitted for, approved and in the line's currency; null when it does.
    /// Asked before the lines are applied and again inside each line's own transaction.
    /// </summary>
    private static LineBlock? AccountBlock(FinanceTreasuryOpeningBatchLineRow line, AccountResolution? account)
    {
        var code = account is null ? FinanceTreasuryOpeningBatchCodesV1.AccountChanged
            : account.Issue ?? (account.AccountId != line.AccountId ? FinanceTreasuryOpeningBatchCodesV1.AccountChanged
                : !account.IsApproved ? FinanceTreasuryOpeningBatchCodesV1.TargetNotEligible : null);
        return code is not null ? new LineBlock(line.LineNumber, "accountCode", code)
            : account!.CurrencyId != line.CurrencyId
                ? new LineBlock(line.LineNumber, "currencyCode", FinanceTreasuryOpeningBatchCodesV1.CurrencyMismatch) : null;
    }

    /// <summary>
    /// Why an amount text is refused, or null (YOL-D268): "12.500" is ambiguous and never read, a decimal comma is named, and the rest
    /// follows the single-amount rule (an exact decimal greater than zero).
    /// </summary>
    internal static string? AmountRefusal(string amount) =>
        DecimalEntryText.IsAmbiguous(amount) ? FinanceTreasuryOpeningBatchCodesV1.AmountAmbiguous
        : DecimalEntryText.HasDecimalComma(amount) ? FinanceTreasuryOpeningBatchCodesV1.AmountDecimalComma
        : amount.Length <= AmountMaximumLength && FinancePartyCreditLimitService.IsExactAmount(amount) ? null
        : FinanceTreasuryOpeningBatchCodesV1.AmountInvalid;

    private async Task<Analysis> AnalyzeAsync(Scope scope, string fileName, byte[] content, CancellationToken cancellationToken,
        Guid? batchId = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        var name = fileName.Trim();
        if (name.Length is 0 or > 260 || name.Any(char.IsControl))
            throw new FinanceTreasuryOpeningBatchException(400, FinanceTreasuryOpeningBatchCodesV1.FileInvalid);
        if (content.Length == 0) throw new FinanceTreasuryOpeningBatchException(400, FinanceTreasuryOpeningBatchCodesV1.Empty);
        if (content.Length > FinanceTreasuryOpeningBatchFormatV1.MaximumFileBytes)
            throw new FinanceTreasuryOpeningBatchException(400, FinanceTreasuryOpeningBatchCodesV1.TooLarge);
        var sha = Convert.ToHexStringLower(SHA256.HashData(content));
        var id = batchId ?? Derive(scope.CompanyId, "batch", sha);
        var rows = FinanceOpeningCsv.Parse(content, out var lineNumbers)
            ?? throw new FinanceTreasuryOpeningBatchException(400, FinanceTreasuryOpeningBatchCodesV1.FileInvalid);
        if (rows.Count == 0 || !rows[0].Select(cell => cell.Trim()).SequenceEqual(FinanceTreasuryOpeningBatchFormatV1.Columns,
                StringComparer.Ordinal))
            throw new FinanceTreasuryOpeningBatchException(400, FinanceTreasuryOpeningBatchCodesV1.HeaderInvalid);
        if (rows.Count == 1) throw new FinanceTreasuryOpeningBatchException(400, FinanceTreasuryOpeningBatchCodesV1.Empty);
        if (rows.Count - 1 > FinanceTreasuryOpeningBatchFormatV1.MaximumLines)
            throw new FinanceTreasuryOpeningBatchException(400, FinanceTreasuryOpeningBatchCodesV1.TooLarge);
        if (!FinanceBusinessDay.TryToday(timeProvider, out var today))
            throw new FinanceTreasuryOpeningBatchException(503, FinanceTreasuryOpeningBatchCodesV1.OwnerUnavailable);

        var issues = new List<FinanceTreasuryOpeningBatchIssueV1>();
        var parsed = new List<ParsedLine>();
        DateOnly? cutOff = null;
        for (var index = 1; index < rows.Count; index++)
        {
            // The line of the file as the person sees it: an empty line between two rows is counted.
            var lineNumber = lineNumbers[index];
            var cells = rows[index];
            if (cells.Count != FinanceTreasuryOpeningBatchFormatV1.Columns.Count)
            {
                Add(issues, lineNumber, "*", FinanceTreasuryOpeningBatchCodesV1.FileInvalid);
                continue;
            }

            string Cell(int column) => cells[column].Trim();
            // A cash account is named by its exact display name: the cell is compared as written (no trimming).
            var line = new ParsedLine(lineNumber, Cell(0), Cell(1), KindOf(Cell(2)), Cell(2), cells[3], Cell(4), Cell(5), null);
            Require(line.SourceSystem, "sourceSystem", SourceSystemMaximumLength);
            if (!Ascii.IsValid(line.SourceSystem)) Add(issues, lineNumber, "sourceSystem", FinanceTreasuryOpeningBatchCodesV1.SourceSystemNotAscii);
            Require(line.SourceId, "sourceId", SourceIdMaximumLength);
            if (line.TargetKindText.Length == 0) Add(issues, lineNumber, "targetKind", FinanceTreasuryOpeningBatchCodesV1.Required);
            else if (line.TargetKind == 0) Add(issues, lineNumber, "targetKind", FinanceTreasuryOpeningBatchCodesV1.ValueInvalid);
            if (line.AccountCode.Trim().Length == 0) Add(issues, lineNumber, "accountCode", FinanceTreasuryOpeningBatchCodesV1.Required);
            else if (line.AccountCode.Length > AccountCodeMaximumLength || line.AccountCode.Any(char.IsControl))
                Add(issues, lineNumber, "accountCode", FinanceTreasuryOpeningBatchCodesV1.TooLong);
            Require(line.CurrencyCode, "currencyCode", CurrencyCodeMaximumLength);
            // FNS-D23, the single-amount rule unchanged: an exact decimal text greater than zero. Zero and a negative
            // (overdraft) amount are refused, as FinanceOpeningBalanceService refuses them.
            if (line.Amount.Length == 0) Add(issues, lineNumber, "amount", FinanceTreasuryOpeningBatchCodesV1.Required);
            else if (AmountRefusal(line.Amount) is { } amountRefusal) Add(issues, lineNumber, "amount", amountRefusal);
            var asOf = Cell(6);
            if (asOf.Length == 0) Add(issues, lineNumber, "asOfDate", FinanceTreasuryOpeningBatchCodesV1.Required);
            else if (!DateOnly.TryParseExact(asOf, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                     || date.Year < 1900)
                Add(issues, lineNumber, "asOfDate", FinanceTreasuryOpeningBatchCodesV1.DateInvalid);
            else
            {
                line = line with { AsOfDate = date };
                if (date > today) Add(issues, lineNumber, "asOfDate", FinanceTreasuryOpeningBatchCodesV1.AsOfDateInFuture);
                cutOff ??= date;
                if (date != cutOff) Add(issues, lineNumber, "asOfDate", FinanceTreasuryOpeningBatchCodesV1.AsOfDateMismatch);
            }

            parsed.Add(line);

            void Require(string value, string field, int maximum)
            {
                if (value.Length == 0) Add(issues, lineNumber, field, FinanceTreasuryOpeningBatchCodesV1.Required);
                else if (value.Length > maximum || value.Any(char.IsControl)) Add(issues, lineNumber, field, FinanceTreasuryOpeningBatchCodesV1.TooLong);
            }
        }

        // A line already refused for its own cells is resolved (its account and currency issues are shown too) but never
        // counted against the file's other lines or the store's holds.
        var malformed = issues.Select(issue => issue.LineNumber).ToHashSet();
        foreach (var duplicate in parsed.Where(line => line.SourceId.Length > 0)
                     .GroupBy(line => (line.SourceSystem, line.SourceId)).Where(group => group.Count() > 1).SelectMany(group => group.Skip(1)))
            Add(issues, duplicate.LineNumber, "sourceId", FinanceTreasuryOpeningBatchCodesV1.Duplicate);
        var usable = parsed.Where(line => line.SourceSystem.Length is > 0 and <= SourceSystemMaximumLength
            && line.SourceId.Length is > 0 and <= SourceIdMaximumLength).ToArray();
        var loaded = await LoadedSourcesAsync([.. usable.Select(line => line.SourceId).Distinct(StringComparer.Ordinal)], cancellationToken);
        foreach (var line in usable.Where(line => loaded.Contains((line.SourceSystem, line.SourceId))))
            Add(issues, line.LineNumber, "sourceId", FinanceTreasuryOpeningBatchCodesV1.SourceLoaded);

        var resolved = await ResolveAccountsAsync([.. parsed.Where(line => line.TargetKind != 0 && line.AccountCode.Trim().Length > 0
            && line.AccountCode.Length <= AccountCodeMaximumLength).Select(line => (line.TargetKind, line.AccountCode))], cancellationToken);
        var candidates = await CurrencyCandidatesAsync(scope, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);

        var accepted = new List<(ParsedLine Line, AccountResolution Account, Guid CurrencyId)>();
        foreach (var line in parsed)
        {
            AccountResolution? account = null;
            if (resolved.GetValueOrDefault((line.TargetKind, line.AccountCode)) is { } found)
            {
                if (found.Issue is { } issue) Add(issues, line.LineNumber, "accountCode", issue);
                else if (!found.IsApproved) Add(issues, line.LineNumber, "accountCode", FinanceTreasuryOpeningBatchCodesV1.TargetNotEligible);
                else account = found;
            }

            Guid? currencyId = null;
            if (line.CurrencyCode.Length is > 0 and <= CurrencyCodeMaximumLength)
            {
                var currency = candidates.Where(candidate => string.Equals(candidate.Code, line.CurrencyCode, StringComparison.Ordinal))
                    .DistinctBy(candidate => candidate.CurrencyId).ToArray();
                if (currency.Length == 0) Add(issues, line.LineNumber, "currencyCode", FinanceTreasuryOpeningBatchCodesV1.CurrencyUnknown);
                else if (currency.Length > 1) Add(issues, line.LineNumber, "currencyCode", FinanceTreasuryOpeningBatchCodesV1.CurrencyAmbiguous);
                else currencyId = currency[0].CurrencyId;
            }

            // The single-amount rule: the opening is in the account's own currency.
            if (account is not null && currencyId is { } lineCurrency && account.CurrencyId != lineCurrency)
                Add(issues, line.LineNumber, "currencyCode", FinanceTreasuryOpeningBatchCodesV1.CurrencyMismatch);
            else if (account is not null && currencyId is { } same && line.AsOfDate is not null && !malformed.Contains(line.LineNumber))
                accepted.Add((line, account, same));
        }

        // One opening per (account, currency): once in the file, once among live openings and pending lines of other batches.
        foreach (var duplicate in accepted.GroupBy(item => (item.Line.TargetKind, item.Account.AccountId, item.CurrencyId))
                     .Where(group => group.Count() > 1).SelectMany(group => group.Skip(1)))
            Add(issues, duplicate.Line.LineNumber, "accountCode", FinanceTreasuryOpeningBatchCodesV1.TargetDuplicate);
        Guid[] accounts = [.. accepted.Select(item => item.Account.AccountId).Distinct()];
        var live = await LiveOpeningsAsync(accounts, cancellationToken);
        var held = await HeldTargetsAsync(accounts, cancellationToken);
        var carried = await CarriedDatesAsync([.. accepted.Select(item => item.Line.AsOfDate!.Value).Distinct()], cancellationToken);
        foreach (var (line, account, currencyId) in accepted)
        {
            if (live.Contains((line.TargetKind, account.AccountId, currencyId)))
                Add(issues, line.LineNumber, "accountCode", FinanceTreasuryOpeningBatchCodesV1.OpeningBalanceExists);
            else if (held.Contains((line.TargetKind, account.AccountId, currencyId)))
                Add(issues, line.LineNumber, "accountCode", FinanceTreasuryOpeningBatchCodesV1.TargetInOpenBatch);
            if (carried.Contains(line.AsOfDate!.Value))
                Add(issues, line.LineNumber, "asOfDate", FinanceTreasuryOpeningBatchCodesV1.PeriodCarried);
        }

        await RequireStillAsync(scope, cancellationToken);
        var lines = accepted.Select(item => new FinanceTreasuryOpeningBatchLineRow
        {
            CompanyId = scope.CompanyId, BatchId = id, LineNumber = item.Line.LineNumber, SourceSystem = item.Line.SourceSystem,
            SourceId = item.Line.SourceId, TargetKind = item.Line.TargetKind, AccountCodeAsWritten = item.Line.AccountCode,
            AccountId = item.Account.AccountId, AccountName = item.Account.Name, CurrencyId = item.CurrencyId,
            CurrencyCode = item.Line.CurrencyCode, AmountText = item.Line.Amount, AsOfDate = item.Line.AsOfDate!.Value,
            OpeningBalanceId = Derive(id, "opening-balance", item.Line.LineNumber),
        }).ToList();
        // A refused line is not part of any total: the figure never hides that a line has to be corrected.
        var refusedLines = issues.Select(issue => issue.LineNumber).ToHashSet();
        var totals = Totals(parsed.Where(line => !refusedLines.Contains(line.LineNumber))
            .Select(line => (line.TargetKind, line.CurrencyCode, line.Amount)));
        var preview = new FinanceTreasuryOpeningBatchPreviewV1(name, sha, parsed.Count, totals,
            [.. lines.Select(line => new FinanceTreasuryOpeningBatchResolvedLineV1(line.LineNumber, line.SourceSystem, line.SourceId,
                KindName(line.TargetKind), line.AccountCodeAsWritten, line.AccountName, Suffix(line.AccountId), line.CurrencyCode,
                line.AmountText, line.AsOfDate))],
            [.. issues.Distinct().OrderBy(issue => issue.LineNumber).ThenBy(issue => issue.Field, StringComparer.Ordinal)
                .ThenBy(issue => issue.Code, StringComparer.Ordinal)]);
        return new Analysis(preview, lines);
    }

    private static void Add(List<FinanceTreasuryOpeningBatchIssueV1> list, int lineNumber, string field, string code) =>
        list.Add(new FinanceTreasuryOpeningBatchIssueV1(lineNumber, field, code));

    internal static int KindOf(string targetKind) => targetKind switch
    {
        FinanceTreasuryOpeningBatchFormatV1.Cash => FinanceOpeningBalanceService.CashAccountKind,
        FinanceTreasuryOpeningBatchFormatV1.Bank => FinanceOpeningBalanceService.BankAccountKind,
        _ => 0,
    };

    internal static string KindName(int targetKind) => targetKind == FinanceOpeningBalanceService.CashAccountKind
        ? FinanceTreasuryOpeningBatchFormatV1.Cash : FinanceTreasuryOpeningBatchFormatV1.Bank;

    /// <summary>The account id's recognisable tail (the last characters of its canonical text), shown beside its name.</summary>
    internal static string Suffix(Guid accountId) =>
        accountId.ToString("N")[^FinanceTreasuryOpeningBatchFormatV1.AccountIdSuffixLength..];

    /// <summary>Lines and exact amount sums per target kind and currency code (ordinal order, no decimal overflow).</summary>
    internal static IReadOnlyList<FinanceTreasuryOpeningBatchTotalV1> Totals(IEnumerable<(int TargetKind, string CurrencyCode, string Amount)> lines) =>
        [.. lines.GroupBy(line => (Kind: KindName(line.TargetKind), line.CurrencyCode))
            .OrderBy(group => group.Key.Kind, StringComparer.Ordinal).ThenBy(group => group.Key.CurrencyCode, StringComparer.Ordinal)
            .Select(group => new FinanceTreasuryOpeningBatchTotalV1(group.Key.Kind, group.Key.CurrencyCode, group.Count(),
                ExactSum(group.Select(line => line.Amount))))];

    private static string ExactSum(IEnumerable<string> amounts)
    {
        FinanceExactDecimalText.TryParseNonNegative("0", out var sum);
        foreach (var amount in amounts)
            if (FinanceExactDecimalText.TryParsePositive(amount, out var value)) sum = sum.Add(value);
        return sum.Text;
    }

    /// <summary>The shared opening period gate (<see cref="FinanceOpeningPeriodGate"/>), fenced again after it.</summary>
    private async Task<FinanceOpeningPeriodAnswer> RequireOpenPeriodAsync(Scope scope, CancellationToken cancellationToken)
    {
        var answer = FinanceOpeningBalanceService.Normalize(
            await FinanceOpeningPeriodGate.ReadAsync(openingPeriod, scope.CompanyId, cancellationToken));
        await RequireStillAsync(scope, cancellationToken);
        if (!FinanceOpeningPeriodGate.IsOpen(answer))
            throw new FinanceTreasuryOpeningBatchException(409, FinanceTreasuryOpeningBatchCodesV1.PeriodNotOpen);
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
            throw new FinanceTreasuryOpeningBatchException(503, FinanceTreasuryOpeningBatchCodesV1.OwnerUnavailable, innerException: exception);
        }

        await RequireStillAsync(scope, cancellationToken);
        return answer;
    }

    internal static Guid Derive(Guid owner, string purpose, object part)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"goymenerp.treasury-opening-batch.v1|{owner:N}|{purpose}|{part}")));
        var guid = bytes[..16];
        guid[6] = (byte)((guid[6] & 0x0F) | 0x50);
        guid[8] = (byte)((guid[8] & 0x3F) | 0x80);
        return new Guid(guid, bigEndian: true);
    }

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];

    private static string Reader(bool forDecision) =>
        forDecision ? ErpPermissions.FinanceOpeningBalancesApprove : ErpPermissions.FinanceOpeningBalancesPropose;

    private static FinanceTreasuryOpeningDecisionResultV1 Result(FinanceTreasuryOpeningBatchViewV1 current) =>
        new FinanceTreasuryOpeningDecisionResultV1(current, current.AppliedLines, current.LineCount - current.ExcludedLines);

    private static FinanceTreasuryOpeningDecisionOutcomeV1 Outcome(FinanceTreasuryOpeningDecisionResultV1 result, StoredAnswer stored) =>
        new FinanceTreasuryOpeningDecisionOutcomeV1(result, stored.Replayed, stored.CorrelationId);

    private async Task<Scope> RequireCommandAsync(string permission, FinanceContext context, CommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        var scope = await RequireAsync(permission, cancellationToken);
        if (context.CompanyId != scope.CompanyId || !string.Equals(context.ActorId, scope.ActorId, StringComparison.Ordinal))
            throw new FinanceTreasuryOpeningBatchException(403, "forbidden");
        if (string.IsNullOrWhiteSpace(metadata.IdempotencyKey) || metadata.IdempotencyKey.Trim().Length > 128
            || string.IsNullOrWhiteSpace(context.CorrelationId))
            throw new FinanceTreasuryOpeningBatchException(400, FinanceTreasuryOpeningBatchCodesV1.ValidationFailed);
        return scope;
    }

    private async Task<Scope> RequireAsync(string permission, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(currentUser.UserId))
            throw new FinanceTreasuryOpeningBatchException(401, "unauthenticated");
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || !currentUser.CanAccessCompany(companyContext.CompanyId))
            throw new FinanceTreasuryOpeningBatchException(403, "forbidden");
        if (!ErpPermissions.IsKnown(permission))
            throw new FinanceTreasuryOpeningBatchException(503, FinanceTreasuryOpeningBatchCodesV1.PermissionUnregistered);
        var companyId = companyContext.CompanyId;
        var actorId = currentUser.UserId;
        var granted = await authority.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
        if (!granted.IsGranted || !granted.IsCompanyWide || !companyContext.IsResolved || companyContext.CompanyId != companyId
            || !string.Equals(currentUser.UserId, actorId, StringComparison.Ordinal))
            throw new FinanceTreasuryOpeningBatchException(403, "forbidden");
        return new Scope(companyId, actorId, [.. granted.RoleCodes.Order(StringComparer.Ordinal)], permission);
    }

    private async Task RequireStillAsync(Scope scope, CancellationToken cancellationToken)
    {
        var current = await RequireAsync(scope.Permission, cancellationToken);
        if (current.CompanyId != scope.CompanyId || !string.Equals(current.ActorId, scope.ActorId, StringComparison.Ordinal))
            throw new FinanceTreasuryOpeningBatchException(403, "forbidden");
    }

    private sealed record Scope(Guid CompanyId, string ActorId, IReadOnlyCollection<string> RoleCodes, string Permission);

    private sealed record ParsedLine(int LineNumber, string SourceSystem, string SourceId, int TargetKind, string TargetKindText,
        string AccountCode, string CurrencyCode, string Amount, DateOnly? AsOfDate);

    private sealed record Analysis(FinanceTreasuryOpeningBatchPreviewV1 Preview, IReadOnlyList<FinanceTreasuryOpeningBatchLineRow> Lines);

    private sealed record LineBlock(int LineNumber, string Field, string Code);

    /// <summary>
    /// What one (target kind, account code as written) names: the account, its display name, currency and whether it is
    /// approved; or the line issue when it names none.
    /// </summary>
    private sealed record AccountResolution(Guid AccountId, string Name, Guid CurrencyId, bool IsApproved, string? Issue);
}
