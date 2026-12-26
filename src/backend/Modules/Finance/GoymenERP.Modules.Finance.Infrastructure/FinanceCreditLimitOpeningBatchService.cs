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
/// W5-MIGRASYON/CUTOVER YOL-D76 (YOL-D51, YOL-D54, YOL-D55, YOL-D61, YOL-D78, DEC-MIG-001, FNS-D24, FNS-D27, FNS-D56): the
/// customer credit limit opening file as a hash-bound batch.
/// <list type="bullet">
/// <item><b>Preview</b> (<c>finance.credit-limits.propose</c>): parses the <c>customer-credit-limits</c> template exactly,
/// resolves each Cari code through the Cari owner (ERP code or the account's Mikro sales code), requires an active customer
/// account of this company, one of Settings' money currencies by code (YOL-D78: required on every line, never defaulted)
/// and an exact positive amount (stored as written, never rounded or converted, FNS-D24), and refuses duplicates in the file,
/// source records and accounts another live batch holds. An account's existing limit or pending proposal is a warning (the
/// approval replaces it, as the one-step change does). It writes nothing.</item>
/// <item><b>Submit</b> (same permission): repeats the preview on the same bytes; only an issue-free file whose hash the
/// preparer saw is stored, with each account's limit revision at that moment.</item>
/// <item><b>Decide</b> (<c>finance.credit-limits.approve</c>, Critical): a different person approves or rejects the whole
/// batch at the version and hash they saw (YOL-D51; the schema refuses a self-decision too). Before an approval every line
/// is checked again (account, customer role, currency, the account's limit revision); any change is 409
/// <c>credit_limit_opening_batch_stale</c> naming the lines, and nothing changes. Approval then records, per line in its own
/// transaction, one approved direct limit record (FNS-D27, FNS-D56) under the approver, superseding the account's previous
/// effective record and pending proposal, with the line's derived id (recorded once). A line refused during that
/// application (a race after the re-check) is kept as the batch's failure code and answered 409
/// <c>credit_limit_opening_batch_apply_refused</c> naming the line; the approver excludes it with a reason (YOL-D55) or
/// continues the batch with an approve decision at the approved version. A rejection releases the lines.</item>
/// </list>
/// </summary>
public sealed partial class FinanceCreditLimitOpeningBatchService(
    FinanceDbContext dbContext,
    IFinanceOpeningPartyCodePortV1 parties,
    ISettingsMoneyCandidateReader currencies,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IErpAuthorityRevalidationService authority,
    IAuditEventCollector auditEvents,
    ICorrelationContext correlation,
    TimeProvider timeProvider) : IFinanceCreditLimitOpeningBatchServiceV1
{
    private const int CodeMaximumLength = 128;
    private const int CurrencyCodeMaximumLength = 16;
    private const int LegalNameMaximumLength = 300;
    private const int DeterminedByMaximumLength = 128;
    private const int NoteMaximumLength = 500;
    private const int AmountMaximumLength = 64;
    private const int ReasonMaximumLength = 1000;

    public async Task<FinanceCreditLimitOpeningBatchPreviewV1> PreviewAsync(string fileName, byte[] content,
        CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(ErpPermissions.FinanceCreditLimitsPropose, cancellationToken);
        return (await AnalyzeAsync(scope, fileName, content, cancellationToken)).Preview;
    }

    public async Task<FinanceCreditLimitOpeningBatchSubmitResultV1> SubmitAsync(string fileName, byte[] content,
        string expectedContentSha256, FinanceContext context, CommandMetadata metadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        var scope = await RequireCommandAsync(ErpPermissions.FinanceCreditLimitsPropose, context, metadata, cancellationToken);
        // Each submission is its own batch (the same file may come back after a rejection); its key's replay keeps the id and
        // answers before any validation (ADR-011), so the lines the first answer holds never refuse their own replay.
        var key = metadata.IdempotencyKey.Trim();
        var sha = Convert.ToHexStringLower(SHA256.HashData(content));
        var batchId = Derive(scope.CompanyId, "batch", $"{sha}\n{key}");
        var payloadHash = PayloadHash(new { batchId, sha, fileName = (fileName ?? "").Trim() });
        if (await FindReplayAsync(SubmitCommand, KeyHash(key), payloadHash, scope, cancellationToken) is { } replay)
            return new FinanceCreditLimitOpeningBatchSubmitResultV1(replay.View, true, replay.CorrelationId);
        var analysis = await AnalyzeAsync(scope, fileName ?? "", content, cancellationToken, batchId);
        if (!string.Equals(analysis.Preview.ContentSha256, expectedContentSha256, StringComparison.Ordinal))
            throw new FinanceCreditLimitOpeningBatchException(409, FinanceCreditLimitOpeningBatchCodesV1.HashMismatch);
        if (analysis.Preview.Issues.Count > 0)
            throw new FinanceCreditLimitOpeningBatchException(422, FinanceCreditLimitOpeningBatchCodesV1.HasIssues,
                analysis.Preview.Issues);
        var answer = await StoreSubmissionAsync(scope, context, metadata, payloadHash, batchId, analysis, cancellationToken);
        return new FinanceCreditLimitOpeningBatchSubmitResultV1(answer.View, answer.Replayed, answer.CorrelationId);
    }

    public async Task<FinanceCreditLimitOpeningBatchDecisionOutcomeV1> DecideAsync(Guid batchId,
        DecideFinanceCreditLimitOpeningBatchV1 request, FinanceContext context, CommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireCommandAsync(ErpPermissions.FinanceCreditLimitsApprove, context, metadata, cancellationToken);
        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (!request.Approve && reason is null || reason?.Length > ReasonMaximumLength)
            throw new FinanceCreditLimitOpeningBatchException(400, FinanceCreditLimitOpeningBatchCodesV1.ReasonRequired);
        var keyHash = KeyHash(metadata.IdempotencyKey.Trim());
        var payloadHash = PayloadHash(new { batchId, request.Approve, request.ExpectedVersion, request.ContentSha256, reason });
        var stored = await FindReplayAsync(DecideCommand, keyHash, payloadHash, scope, cancellationToken);
        if (stored is null)
        {
            if (request.Approve && await ReadBatchAsync(batchId, cancellationToken) is
                    { Status: BatchSubmitted } waiting && waiting.Version == request.ExpectedVersion
                && string.Equals(waiting.ContentSha256, request.ContentSha256, StringComparison.Ordinal)
                && !string.Equals(waiting.SubmittedBy, scope.ActorId, StringComparison.Ordinal))
            {
                // A 0 line records no limit, so its limit is not re-checked; every line's working terms is (the approval writes
                // it, Peşin müşteri kuralı 22.12.2026).
                var all = await LinesAsync(batchId, cancellationToken);
                var stale = (await InspectAsync(scope, [.. all.Where(line => !line.IsZero)], cancellationToken))
                    .Concat(await InspectTermsAsync(all, cancellationToken))
                    .OrderBy(block => block.LineNumber).ThenBy(block => block.Field, StringComparer.Ordinal).ToList();
                if (stale.Count > 0 && (await ReadBatchAsync(batchId, cancellationToken))?.Status == BatchSubmitted)
                    throw new FinanceCreditLimitOpeningBatchException(409, FinanceCreditLimitOpeningBatchCodesV1.Stale,
                        [.. stale.Select(block => new FinanceCreditLimitOpeningBatchIssueV1(block.LineNumber, block.Field, block.Code))]);
            }

            stored = await StoreDecisionAsync(scope, context, metadata, keyHash, payloadHash, batchId, request, reason,
                cancellationToken);
        }

        if (stored.View.Status != FinanceCreditLimitOpeningBatchStatusesV1.Approved)
            return Outcome(new FinanceCreditLimitOpeningBatchDecisionResultV1(stored.View, 0, 0), stored);
        await ApplyAsync(scope, context, metadata, batchId, cancellationToken);
        var current = await ViewAsync(batchId, cancellationToken);
        return Outcome(Result(current), stored);
    }

    public async Task<FinanceCreditLimitOpeningBatchViewV1> ReadAsync(Guid batchId, bool forDecision,
        CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(Reader(forDecision), cancellationToken);
        var view = await ViewAsync(batchId, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        return view;
    }

    public async Task<FinanceCreditLimitOpeningBatchLinesV1> ReadLinesAsync(Guid batchId, bool forDecision, int offset,
        int limit, CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(Reader(forDecision), cancellationToken);
        if (offset < 0 || limit is < 1 or > FinanceCreditLimitOpeningBatchFormatV1.MaximumLinesPerPage)
            throw new FinanceCreditLimitOpeningBatchException(400, FinanceCreditLimitOpeningBatchCodesV1.PageInvalid);
        var page = await LinePageAsync(batchId, offset, limit, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        return page;
    }

    public async Task<FinanceCreditLimitOpeningBatchQueueV1> ListForDecisionAsync(CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(ErpPermissions.FinanceCreditLimitsApprove, cancellationToken);
        var items = await ListOpenAsync(FinanceCreditLimitOpeningBatchQueueV1.MaximumItems, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        return new FinanceCreditLimitOpeningBatchQueueV1(items);
    }

    /// <summary>
    /// YOL-D55: the pending lines of an approved batch whose application has not completed, each with what blocks it now
    /// (the approval's own checks). Any other batch is <see cref="FinanceCreditLimitOpeningBatchCodesV1.NotIncomplete"/>.
    /// </summary>
    public async Task<FinanceCreditLimitOpeningBatchPendingLinesV1> ReadPendingLinesAsync(Guid batchId,
        CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(ErpPermissions.FinanceCreditLimitsApprove, cancellationToken);
        var view = await ViewAsync(batchId, cancellationToken);
        if (view.Status != FinanceCreditLimitOpeningBatchStatusesV1.Approved
            || view.AppliedLines + view.ExcludedLines + view.ZeroLines >= view.LineCount)
            throw new FinanceCreditLimitOpeningBatchException(409, FinanceCreditLimitOpeningBatchCodesV1.NotIncomplete);
        var pending = await PendingLinesAsync(batchId, int.MaxValue, cancellationToken);
        var blocks = await InspectAsync(scope, pending, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        return new FinanceCreditLimitOpeningBatchPendingLinesV1(view.BatchId, view.Version, [.. pending.Select(line => new FinanceCreditLimitOpeningBatchPendingLineV1(
            line.LineNumber, line.PartyCode, line.LegalName, line.CurrencyCode, line.AmountText,
            [.. blocks.Where(block => block.LineNumber == line.LineNumber)
                .Select(block => new FinanceCreditLimitOpeningBatchLineBlockV1(block.Field, block.Code))]))]);
    }

    /// <summary>
    /// YOL-D55/YOL-D61: an approver, never the submitter, excludes blocked pending lines of an approved, incomplete batch
    /// with a reason at the version and hash shown; the remaining lines are applied at once. A pending line nothing blocks
    /// now is refused (<c>line_not_blocked</c>).
    /// </summary>
    public async Task<FinanceCreditLimitOpeningBatchDecisionOutcomeV1> ExcludeLinesAsync(Guid batchId,
        ExcludeFinanceCreditLimitOpeningBatchLinesV1 request, FinanceContext context, CommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireCommandAsync(ErpPermissions.FinanceCreditLimitsApprove, context, metadata, cancellationToken);
        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (reason is null || reason.Length > ReasonMaximumLength)
            throw new FinanceCreditLimitOpeningBatchException(400, FinanceCreditLimitOpeningBatchCodesV1.ReasonRequired);
        var numbers = request.LineNumbers ?? [];
        if (numbers.Count == 0 || numbers.Distinct().Count() != numbers.Count)
            throw new FinanceCreditLimitOpeningBatchException(400, FinanceCreditLimitOpeningBatchCodesV1.LinesRequired);
        int[] ordered = [.. numbers.Order()];
        var keyHash = KeyHash(metadata.IdempotencyKey.Trim());
        var payloadHash = PayloadHash(new { batchId, request.ExpectedVersion, request.ContentSha256, Lines = ordered, reason });
        var stored = await FindReplayAsync(ExcludeCommand, keyHash, payloadHash, scope, cancellationToken);
        if (stored is null)
        {
            var blocked = new HashSet<int>();
            if (await ReadBatchAsync(batchId, cancellationToken) is { Status: BatchApproved })
                blocked.UnionWith((await InspectAsync(scope, await PendingLinesAsync(batchId, int.MaxValue, cancellationToken),
                    cancellationToken)).Select(block => block.LineNumber));
            stored = await StoreExclusionAsync(scope, context, metadata, keyHash, payloadHash, batchId, request, ordered, reason,
                blocked, cancellationToken);
        }

        await ApplyAsync(scope, context, metadata, batchId, cancellationToken);
        var current = await ViewAsync(batchId, cancellationToken);
        return Outcome(Result(current), stored);
    }

    /// <summary>
    /// Records the batch's pending lines (at most <see cref="FinanceCreditLimitOpeningBatchFormatV1.MaximumLinesPerApply"/>
    /// per call), each in its own transaction. Lines the re-check blocks are skipped; when any remains blocked the first
    /// block's code is kept on the batch (audited) and 409 <see cref="FinanceCreditLimitOpeningBatchCodesV1.ApplyRefused"/>
    /// names the blocked lines. A completed run clears the code.
    /// </summary>
    private async Task ApplyAsync(Scope scope, FinanceContext context, CommandMetadata metadata, Guid batchId,
        CancellationToken cancellationToken)
    {
        var pending = await PendingLinesAsync(batchId, FinanceCreditLimitOpeningBatchFormatV1.MaximumLinesPerApply,
            cancellationToken);
        var blocks = (await InspectAsync(scope, pending, cancellationToken)).ToList();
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
            throw new FinanceCreditLimitOpeningBatchException(409, FinanceCreditLimitOpeningBatchCodesV1.ApplyRefused,
                [.. blocks.OrderBy(block => block.LineNumber).ThenBy(block => block.Field, StringComparer.Ordinal)
                    .Select(block => new FinanceCreditLimitOpeningBatchIssueV1(block.LineNumber, block.Field, block.Code))]);
    }

    /// <summary>
    /// The approval's checks over stored lines: the account answers by its ERP code as the same active customer account,
    /// the currency is still one of Settings' money currencies, and the account's limit revision is the one stored at
    /// submission. A failing line is a block; an unavailable owner is 503.
    /// </summary>
    private async Task<IReadOnlyList<LineBlock>> InspectAsync(Scope scope, IReadOnlyList<FinanceCreditLimitOpeningBatchLineRow> lines,
        CancellationToken cancellationToken)
    {
        if (lines.Count == 0) return [];
        var resolved = await ResolvePartiesAsync(scope, [.. lines.Select(line => line.PartyCode).Distinct(StringComparer.Ordinal)],
            cancellationToken);
        var candidates = await CurrencyCandidatesAsync(scope, cancellationToken);
        var revisions = await AccountRevisionsAsync([.. lines.Select(line => line.CompanyAccountId).Distinct()], cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        var blocks = new List<LineBlock>();
        foreach (var line in lines)
        {
            var matches = resolved.Where(answer => answer.Code == line.PartyCode && answer.MatchedBy == FinanceOpeningPartyCodeMatchV1.PartyCode).ToArray();
            var account = matches.SingleOrDefault(answer => answer.CompanyAccountId == line.CompanyAccountId);
            var partyCode = account is null ? FinanceCreditLimitOpeningBatchCodesV1.PartyUnknown
                : account.PartyId != line.PartyId ? FinanceCreditLimitOpeningBatchCodesV1.PartyUnknown
                : !account.PartyIsActive ? FinanceCreditLimitOpeningBatchCodesV1.PartyInactive
                : !account.AccountIsActive ? FinanceCreditLimitOpeningBatchCodesV1.AccountInactive
                : !account.IsCustomer ? FinanceCreditLimitOpeningBatchCodesV1.PartyNotCustomer
                : null;
            if (partyCode is not null) blocks.Add(new LineBlock(line.LineNumber, "partyCode", partyCode));
            if (!candidates.Any(candidate => candidate.CurrencyId == line.CurrencyId))
                blocks.Add(new LineBlock(line.LineNumber, "currencyCode", FinanceCreditLimitOpeningBatchCodesV1.CurrencyUnknown));
            if (revisions.GetValueOrDefault(line.CompanyAccountId) != line.BaseRevision)
                blocks.Add(new LineBlock(line.LineNumber, "partyCode", FinanceCreditLimitOpeningBatchCodesV1.LimitChanged));
        }

        return [.. blocks.OrderBy(block => block.LineNumber).ThenBy(block => block.Field, StringComparer.Ordinal)];
    }

    private async Task<Analysis> AnalyzeAsync(Scope scope, string fileName, byte[] content, CancellationToken cancellationToken,
        Guid? batchId = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        var name = (fileName ?? "").Trim();
        if (name.Length is 0 or > 260 || name.Any(char.IsControl))
            throw new FinanceCreditLimitOpeningBatchException(400, FinanceCreditLimitOpeningBatchCodesV1.FileInvalid);
        if (content.Length == 0) throw new FinanceCreditLimitOpeningBatchException(400, FinanceCreditLimitOpeningBatchCodesV1.Empty);
        if (content.Length > FinanceCreditLimitOpeningBatchFormatV1.MaximumFileBytes)
            throw new FinanceCreditLimitOpeningBatchException(400, FinanceCreditLimitOpeningBatchCodesV1.TooLarge);
        var sha = Convert.ToHexStringLower(SHA256.HashData(content));
        var id = batchId ?? Derive(scope.CompanyId, "batch", sha);
        var rows = FinanceOpeningCsv.Parse(content, out var lineNumbers)
            ?? throw new FinanceCreditLimitOpeningBatchException(400, FinanceCreditLimitOpeningBatchCodesV1.FileInvalid);
        if (rows.Count == 0 || !rows[0].Select(cell => cell.Trim()).SequenceEqual(FinanceCreditLimitOpeningBatchFormatV1.Columns,
                StringComparer.Ordinal))
            throw new FinanceCreditLimitOpeningBatchException(400, FinanceCreditLimitOpeningBatchCodesV1.HeaderInvalid);
        if (rows.Count == 1) throw new FinanceCreditLimitOpeningBatchException(400, FinanceCreditLimitOpeningBatchCodesV1.Empty);
        if (rows.Count - 1 > FinanceCreditLimitOpeningBatchFormatV1.MaximumLines)
            throw new FinanceCreditLimitOpeningBatchException(400, FinanceCreditLimitOpeningBatchCodesV1.TooLarge);

        var issues = new List<FinanceCreditLimitOpeningBatchIssueV1>();
        var warnings = new List<FinanceCreditLimitOpeningBatchWarningV1>();
        var parsed = new List<ParsedLine>();
        for (var index = 1; index < rows.Count; index++)
        {
            var lineNumber = lineNumbers[index];
            var cells = rows[index];
            if (cells.Count != FinanceCreditLimitOpeningBatchFormatV1.Columns.Count)
            {
                issues.Add(new FinanceCreditLimitOpeningBatchIssueV1(lineNumber, "*", FinanceCreditLimitOpeningBatchCodesV1.FileInvalid));
                continue;
            }

            string Cell(int column) => cells[column].Trim();
            var line = new ParsedLine(lineNumber, Cell(0), Null(Cell(1)), Cell(2), Cell(3), Cell(4), Null(Cell(5)), Null(Cell(6)),
                IsZero: false);
            Require(line.PartyCode, "partyCode", CodeMaximumLength);
            Optional(line.LegalNameAsWritten, "cariUnvan", LegalNameMaximumLength);
            if (line.WorkingTerms.Length == 0) issues.Add(new FinanceCreditLimitOpeningBatchIssueV1(lineNumber, "calismaSekli", FinanceCreditLimitOpeningBatchCodesV1.Required));
            else if (!FinanceCreditLimitOpeningBatchFormatV1.WorkingTerms.Contains(line.WorkingTerms, StringComparer.Ordinal))
                issues.Add(new FinanceCreditLimitOpeningBatchIssueV1(lineNumber, "calismaSekli", FinanceCreditLimitOpeningBatchCodesV1.ValueInvalid));
            Require(line.CurrencyCode, "currencyCode", CurrencyCodeMaximumLength);
            if (line.Amount.Length == 0) issues.Add(new FinanceCreditLimitOpeningBatchIssueV1(lineNumber, "creditLimit", FinanceCreditLimitOpeningBatchCodesV1.Required));
            else
            {
                var (amount, isZero, refusal) = LimitAmount(line.Amount);
                line = line with { Amount = amount, IsZero = isZero };
                if (refusal is not null) issues.Add(new FinanceCreditLimitOpeningBatchIssueV1(lineNumber, "creditLimit", refusal));
            }
            // Peşin müşteri kuralı: a cash customer gets no limit — "Pesin" with a limit above 0 is an
            // ERROR (it was a warning). A blank calismaSekli stays an error (required above).
            if (line.WorkingTerms == FinanceCreditLimitOpeningBatchFormatV1.WorkingTermsCash && !line.IsZero && IsLimitAmount(line.Amount))
                issues.Add(new FinanceCreditLimitOpeningBatchIssueV1(lineNumber, "calismaSekli", FinanceCreditLimitOpeningBatchCodesV1.CashCustomerHasLimit));
            Optional(line.DeterminedBy, "belirleyen", DeterminedByMaximumLength);
            Optional(line.Note, "gerekce", NoteMaximumLength);
            parsed.Add(line);

            void Require(string value, string field, int maximum)
            {
                if (value.Length == 0) issues.Add(new FinanceCreditLimitOpeningBatchIssueV1(lineNumber, field, FinanceCreditLimitOpeningBatchCodesV1.Required));
                else Optional(value, field, maximum);
            }

            void Optional(string? value, string field, int maximum)
            {
                if (value is not null && (value.Length > maximum || value.Any(char.IsControl)))
                    issues.Add(new FinanceCreditLimitOpeningBatchIssueV1(lineNumber, field, FinanceCreditLimitOpeningBatchCodesV1.TooLong));
            }
        }

        var codes = parsed.Select(line => line.PartyCode).Where(code => code.Length is > 0 and <= CodeMaximumLength
            && !code.Any(char.IsControl)).Distinct(StringComparer.Ordinal).ToArray();
        var resolved = codes.Length == 0 ? [] : await ResolvePartiesAsync(scope, codes, cancellationToken);
        var candidates = await CurrencyCandidatesAsync(scope, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);

        var accepted = new List<(ParsedLine Line, FinanceOpeningPartyCodeV1 Account, Guid CurrencyId)>();
        foreach (var line in parsed)
        {
            FinanceOpeningPartyCodeV1? account = null;
            if (line.PartyCode.Length is > 0 and <= CodeMaximumLength)
            {
                // A customer's limit: the ERP code or the Mikro sales code (Mikro 120); a purchase code names the supplier side.
                var matches = resolved.Where(answer => answer.Code == line.PartyCode
                        && answer.MatchedBy != FinanceOpeningPartyCodeMatchV1.PurchaseCode)
                    .DistinctBy(answer => answer.CompanyAccountId).ToArray();
                if (matches.Length == 0) issues.Add(new FinanceCreditLimitOpeningBatchIssueV1(line.LineNumber, "partyCode", FinanceCreditLimitOpeningBatchCodesV1.PartyUnknown));
                else if (matches.Length > 1) issues.Add(new FinanceCreditLimitOpeningBatchIssueV1(line.LineNumber, "partyCode", FinanceCreditLimitOpeningBatchCodesV1.PartyAmbiguous));
                else if (!matches[0].PartyIsActive) issues.Add(new FinanceCreditLimitOpeningBatchIssueV1(line.LineNumber, "partyCode", FinanceCreditLimitOpeningBatchCodesV1.PartyInactive));
                else if (!matches[0].AccountIsActive) issues.Add(new FinanceCreditLimitOpeningBatchIssueV1(line.LineNumber, "partyCode", FinanceCreditLimitOpeningBatchCodesV1.AccountInactive));
                else if (!matches[0].IsCustomer) issues.Add(new FinanceCreditLimitOpeningBatchIssueV1(line.LineNumber, "partyCode", FinanceCreditLimitOpeningBatchCodesV1.PartyNotCustomer));
                else account = matches[0];
            }

            Guid? currencyId = null;
            if (line.CurrencyCode.Length is > 0 and <= CurrencyCodeMaximumLength)
            {
                var currency = candidates.Where(candidate => string.Equals(candidate.Code, line.CurrencyCode, StringComparison.Ordinal))
                    .DistinctBy(candidate => candidate.CurrencyId).ToArray();
                if (currency.Length == 0) issues.Add(new FinanceCreditLimitOpeningBatchIssueV1(line.LineNumber, "currencyCode", FinanceCreditLimitOpeningBatchCodesV1.CurrencyUnknown));
                else if (currency.Length > 1) issues.Add(new FinanceCreditLimitOpeningBatchIssueV1(line.LineNumber, "currencyCode", FinanceCreditLimitOpeningBatchCodesV1.CurrencyAmbiguous));
                else currencyId = currency[0].CurrencyId;
            }

            if (account is not null && currencyId is { } found) accepted.Add((line, account, found));
        }

        // One line per customer (the sheet's own rule), whether its limit is 0 or not.
        foreach (var duplicate in accepted.GroupBy(item => item.Account.CompanyAccountId).Where(group => group.Count() > 1)
                     .SelectMany(group => group.Skip(1)))
            issues.Add(new FinanceCreditLimitOpeningBatchIssueV1(duplicate.Line.LineNumber, "partyCode", FinanceCreditLimitOpeningBatchCodesV1.PartyDuplicate));
        var held = await HeldAccountsAsync([.. accepted.Where(item => !item.Line.IsZero).Select(item => item.Account.CompanyAccountId)
            .Distinct()], cancellationToken);
        foreach (var item in accepted.Where(item => !item.Line.IsZero && held.Contains(item.Account.CompanyAccountId)))
            issues.Add(new FinanceCreditLimitOpeningBatchIssueV1(item.Line.LineNumber, "partyCode", FinanceCreditLimitOpeningBatchCodesV1.PartyInOpenBatch));

        var states = await AccountStatesAsync([.. accepted.Select(item => item.Account.CompanyAccountId).Distinct()], cancellationToken);
        var terms = await FinancePartyWorkingTermsStore.StatesAsync(dbContext,
            [.. accepted.Select(item => item.Account.CompanyAccountId).Distinct()], cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        var lines = new List<FinanceCreditLimitOpeningBatchLineRow>();
        foreach (var (line, account, currencyId) in accepted)
        {
            var state = states.GetValueOrDefault(account.CompanyAccountId);
            var lineWarnings = new List<(string Field, string Code)>();
            string? previousCode = null, previousAmount = null;
            if (line.IsZero) lineWarnings.Add(("creditLimit", FinanceCreditLimitOpeningBatchCodesV1.LimitZeroNotRecorded));
            // "Pesin, 0" does not remove a live limit (0 records no limit): the limit is removed first, and a pending limit
            // proposal is decided first (the Credit → Cash rule of the working terms master).
            if (line.WorkingTerms == FinanceCreditLimitOpeningBatchFormatV1.WorkingTermsCash)
            {
                if (state?.Effective is { Kind: FinancePartyCreditLimitService.SetKind })
                    issues.Add(new FinanceCreditLimitOpeningBatchIssueV1(line.LineNumber, "calismaSekli", FinanceCreditLimitOpeningBatchCodesV1.CashCustomerLiveLimit));
                if (state?.HasPending == true)
                    issues.Add(new FinanceCreditLimitOpeningBatchIssueV1(line.LineNumber, "calismaSekli", FinanceCreditLimitOpeningBatchCodesV1.CashCustomerLimitProposalPending));
            }

            if (line.LegalNameAsWritten is { } written && !SameName(written, account.LegalName))
                lineWarnings.Add(("cariUnvan", FinanceCreditLimitOpeningBatchCodesV1.LegalNameDiffers));
            if (state?.Effective is { Kind: FinancePartyCreditLimitService.SetKind } effective)
            {
                if (!line.IsZero) lineWarnings.Add(("partyCode", FinanceCreditLimitOpeningBatchCodesV1.LimitReplaced));
                previousCode = candidates.FirstOrDefault(candidate => candidate.CurrencyId == effective.CurrencyId)?.Code ?? "?";
                previousAmount = effective.AmountText;
            }

            if (!line.IsZero && state?.HasPending == true)
                lineWarnings.Add(("partyCode", FinanceCreditLimitOpeningBatchCodesV1.ProposalSuperseded));
            warnings.AddRange(lineWarnings.Select(warning =>
                new FinanceCreditLimitOpeningBatchWarningV1(line.LineNumber, warning.Field, warning.Code)));
            lines.Add(new FinanceCreditLimitOpeningBatchLineRow
            {
                CompanyId = scope.CompanyId, BatchId = id, LineNumber = line.LineNumber, PartyCodeAsWritten = line.PartyCode,
                PartyCode = account.PartyCode, LegalName = Truncate(account.LegalName, LegalNameMaximumLength),
                LegalNameAsWritten = line.LegalNameAsWritten, PartyId = account.PartyId, CompanyAccountId = account.CompanyAccountId,
                WorkingTerms = line.WorkingTerms, CurrencyId = currencyId, CurrencyCode = line.CurrencyCode,
                AmountText = line.Amount, BaseRevision = state?.Revision ?? 0,
                PreviousCurrencyCode = previousAmount is null ? null : previousCode, PreviousAmountText = previousAmount,
                DeterminedBy = line.DeterminedBy, Note = line.Note, IsZero = line.IsZero,
                Warnings = string.Join(',', lineWarnings.Select(warning => warning.Code).Distinct(StringComparer.Ordinal)),
                LimitId = Derive(id, "limit", line.LineNumber),
                WorkingTermsBaseRevision = terms.TryGetValue(account.CompanyAccountId, out var termsState) ? termsState.Revision : 0,
            });
        }

        var totals = Totals(parsed.Where(line => !line.IsZero && line.CurrencyCode.Length > 0 && IsLimitAmount(line.Amount))
            .Select(line => (line.CurrencyCode, line.Amount)));
        var preview = new FinanceCreditLimitOpeningBatchPreviewV1(name, sha, parsed.Count, parsed.Count(line => line.IsZero), totals,
            [.. issues.OrderBy(issue => issue.LineNumber).ThenBy(issue => issue.Field, StringComparer.Ordinal)],
            [.. warnings.OrderBy(warning => warning.LineNumber).ThenBy(warning => warning.Code, StringComparer.Ordinal)]);
        return new Analysis(preview, lines);
    }

    /// <summary>
    /// A non-empty creditLimit text: "12.500" is refused as ambiguous, never read (YOL-D268); otherwise the scale is the
    /// VALUE's, so 1250.500 becomes 1250.50 (a text already within <see cref="FinanceCreditLimitOpeningBatchFormatV1.AmountScale"/>
    /// is kept as written); zero is a warning, not a limit.
    /// </summary>
    internal static (string Amount, bool IsZero, string? Refusal) LimitAmount(string text)
    {
        if (DecimalEntryText.IsAmbiguous(text)) return (text, false, FinanceCreditLimitOpeningBatchCodesV1.AmountAmbiguous);
        var amount = DecimalEntryText.WithinScale(text, FinanceCreditLimitOpeningBatchFormatV1.AmountScale) ?? text;
        if (IsZeroAmount(amount)) return (amount, true, null);
        return (amount, false, IsLimitAmount(amount) ? null : FinanceCreditLimitOpeningBatchCodesV1.AmountInvalid);
    }

    /// <summary>An exact decimal text &gt; 0 with at most <see cref="FinanceCreditLimitOpeningBatchFormatV1.AmountScale"/> decimals.</summary>
    internal static bool IsLimitAmount(string amount) =>
        amount.Length <= AmountMaximumLength && FinancePartyCreditLimitService.IsExactAmount(amount)
        && (amount.IndexOf('.') is var dot && (dot < 0 || amount.Length - dot - 1 <= FinanceCreditLimitOpeningBatchFormatV1.AmountScale));

    /// <summary>"0", "0.0", "00.00" …: digits that are all zero, with at most the allowed decimals.</summary>
    internal static bool IsZeroAmount(string amount)
    {
        var parts = amount.Split('.');
        return parts.Length is 1 or 2 && parts[0].Length > 0 && parts[0].Length <= 20 && parts[0].All(digit => digit == '0')
            && (parts.Length == 1 || parts[1].Length is > 0 and <= FinanceCreditLimitOpeningBatchFormatV1.AmountScale
                && parts[1].All(digit => digit == '0'));
    }

    private static bool SameName(string written, string legalName) =>
        string.Equals(Normalize(written), Normalize(legalName), StringComparison.Ordinal);

    private static string Normalize(string value) =>
        string.Join(' ', value.Normalize(NormalizationForm.FormC).ToUpper(CultureInfo.GetCultureInfo("tr-TR"))
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static string? Null(string value) => value.Length == 0 ? null : value;

    /// <summary>
    /// Lines and the exact total per currency code (exact text sums without a digit limit, so no decimal overflow; codes in
    /// ordinal order).
    /// </summary>
    internal static IReadOnlyList<FinanceCreditLimitOpeningBatchCurrencyTotalV1> Totals(IEnumerable<(string CurrencyCode, string Amount)> lines) =>
        [.. lines.GroupBy(line => line.CurrencyCode, StringComparer.Ordinal).OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new FinanceCreditLimitOpeningBatchCurrencyTotalV1(group.Key, group.Count(),
                ExactSum(group.Select(line => line.Amount))))];

    private static string ExactSum(IEnumerable<string> amounts)
    {
        FinanceExactDecimalText.TryParseNonNegative("0", out var sum);
        foreach (var amount in amounts)
            if (FinanceExactDecimalText.TryParsePositive(amount, out var value)) sum = sum.Add(value);
        return sum.Text;
    }

    private async Task<IReadOnlyList<FinanceOpeningPartyCodeV1>> ResolvePartiesAsync(Scope scope, IReadOnlyCollection<string> codes,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<FinanceOpeningPartyCodeV1> answer;
        try
        {
            answer = await parties.ResolveAsync(codes, cancellationToken);
        }
        catch (FinanceCreditLimitOpeningBatchException)
        {
            throw;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await RequireStillAsync(scope, cancellationToken);
            throw new FinanceCreditLimitOpeningBatchException(503, FinanceCreditLimitOpeningBatchCodesV1.OwnerUnavailable,
                innerException: exception);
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
            throw new FinanceCreditLimitOpeningBatchException(503, FinanceCreditLimitOpeningBatchCodesV1.OwnerUnavailable,
                innerException: exception);
        }

        await RequireStillAsync(scope, cancellationToken);
        return answer;
    }

    private static FinanceCreditLimitOpeningBatchDecisionResultV1 Result(FinanceCreditLimitOpeningBatchViewV1 current) =>
        new FinanceCreditLimitOpeningBatchDecisionResultV1(current, current.AppliedLines,
            current.LineCount - current.ExcludedLines - current.ZeroLines);

    private static FinanceCreditLimitOpeningBatchDecisionOutcomeV1 Outcome(FinanceCreditLimitOpeningBatchDecisionResultV1 result,
        StoredAnswer stored) => new FinanceCreditLimitOpeningBatchDecisionOutcomeV1(result, stored.Replayed, stored.CorrelationId);

    /// <summary>A name-based identity (RFC 4122 version 5 layout over SHA-256) for a batch part.</summary>
    internal static Guid Derive(Guid owner, string purpose, object part)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"goymenerp.credit-limit-opening-batch.v1|{owner:N}|{purpose}|{part}")));
        var guid = bytes[..16];
        guid[6] = (byte)((guid[6] & 0x0F) | 0x50);
        guid[8] = (byte)((guid[8] & 0x3F) | 0x80);
        return new Guid(guid, bigEndian: true);
    }

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];

    private static string Reader(bool forDecision) =>
        forDecision ? ErpPermissions.FinanceCreditLimitsApprove : ErpPermissions.FinanceCreditLimitsPropose;

    private async Task<Scope> RequireCommandAsync(string permission, FinanceContext context, CommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        var scope = await RequireAsync(permission, cancellationToken);
        if (context.CompanyId != scope.CompanyId || !string.Equals(context.ActorId, scope.ActorId, StringComparison.Ordinal))
            throw new FinanceCreditLimitOpeningBatchException(403, "forbidden");
        if (string.IsNullOrWhiteSpace(metadata.IdempotencyKey) || metadata.IdempotencyKey.Trim().Length > 128
            || string.IsNullOrWhiteSpace(context.CorrelationId))
            throw new FinanceCreditLimitOpeningBatchException(400, FinanceCreditLimitOpeningBatchCodesV1.ValidationFailed);
        return scope;
    }

    private async Task<Scope> RequireAsync(string permission, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(currentUser.UserId))
            throw new FinanceCreditLimitOpeningBatchException(401, "unauthenticated");
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || !currentUser.CanAccessCompany(companyContext.CompanyId))
            throw new FinanceCreditLimitOpeningBatchException(403, "forbidden");
        if (!ErpPermissions.IsKnown(permission))
            throw new FinanceCreditLimitOpeningBatchException(503, FinanceCreditLimitOpeningBatchCodesV1.PermissionUnregistered);
        var companyId = companyContext.CompanyId;
        var actorId = currentUser.UserId;
        var granted = await authority.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
        if (!granted.IsGranted || !granted.IsCompanyWide || !companyContext.IsResolved || companyContext.CompanyId != companyId
            || !string.Equals(currentUser.UserId, actorId, StringComparison.Ordinal))
            throw new FinanceCreditLimitOpeningBatchException(403, "forbidden");
        return new Scope(companyId, actorId, [.. granted.RoleCodes.Order(StringComparer.Ordinal)], permission);
    }

    private async Task RequireStillAsync(Scope scope, CancellationToken cancellationToken)
    {
        var current = await RequireAsync(scope.Permission, cancellationToken);
        if (current.CompanyId != scope.CompanyId || !string.Equals(current.ActorId, scope.ActorId, StringComparison.Ordinal))
            throw new FinanceCreditLimitOpeningBatchException(403, "forbidden");
    }

    private sealed record Scope(Guid CompanyId, string ActorId, IReadOnlyCollection<string> RoleCodes, string Permission);

    private sealed record ParsedLine(int LineNumber, string PartyCode, string? LegalNameAsWritten, string WorkingTerms,
        string CurrencyCode, string Amount, string? DeterminedBy, string? Note, bool IsZero);

    private sealed record Analysis(FinanceCreditLimitOpeningBatchPreviewV1 Preview, IReadOnlyList<FinanceCreditLimitOpeningBatchLineRow> Lines);

    private sealed record LineBlock(int LineNumber, string Field, string Code);
}
