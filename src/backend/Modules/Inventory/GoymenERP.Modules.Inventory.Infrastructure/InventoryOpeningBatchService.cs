using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using GoymenERP.BuildingBlocks.Multitenancy;
using DecimalEntryText = GoymenERP.BuildingBlocks.Quantities.DecimalEntryText;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;

namespace GoymenERP.Modules.Inventory.Infrastructure;

/// <summary>
/// W5-MIGRASYON/CUTOVER P2-b (YOL-D51, YOL-D54, DEC-MIG-001): the opening-count file as a hash-bound batch.
/// <list type="bullet">
/// <item><b>Preview</b> (<see cref="InventoryPermissionManifestV1.OpeningStockRecord"/>): parses the
/// <c>stock-opening-count</c> template exactly, resolves location codes and old product codes through their owners, asks
/// Product's stock eligibility for every product at its current version on the counted-on date, and refuses duplicates in
/// the file, source records already loaded and label codes already taken. It writes nothing.</item>
/// <item><b>Submit</b> (same permission): repeats the preview on the same bytes; only an issue-free file whose hash the
/// preparer saw is stored, with every identity derived from the batch and line.</item>
/// <item><b>Decide</b> (<see cref="InventoryPermissionManifestV1.OpeningStockApprove"/>): a different person approves or
/// rejects the whole batch at the version and hash they saw. Before an approval the stored lines are re-validated against
/// the same location and product ports the core uses and the current labels (409 <c>inventory_opening_batch_stale</c> with
/// the lines; nothing changes). Approval then records one opening count per location through the existing opening-count
/// core (same rules, idempotency and audit; the approver's permission), skipping counts already recorded. A core refusal
/// during that application (a race after the re-validation) is kept on the batch and answered 409
/// <c>inventory_opening_batch_apply_refused</c>; any approver but the submitter continues it with an approve decision at
/// the approved version. A rejection releases the lines so the corrected file can carry the same source records.</item>
/// </list>
/// <b>Opening period:</b> a submission (after its key's replay) and an approval of a waiting batch need the company's opening
/// period open (<see cref="IInventoryOpeningPeriodReaderV1"/>): closed is 409 <see cref="InventoryOpeningCodesV1.PeriodClosed"/>,
/// unreadable 503 <see cref="InventoryOpeningCodesV1.PeriodUnavailable"/>, and nothing changes. A period closed between the
/// submission and the approval refuses the approval. A rejection writes no stock and is not gated. Applying an approved batch
/// goes through the opening-count core, which checks the period again for each count.
/// Version 1 records company-owned kilogram pieces only: a base-unit quantity or an owner party is refused per line.
/// </summary>
public sealed class InventoryOpeningBatchService(
    InventoryStore store,
    InventoryOpeningCommandService counts,
    IInventoryOpeningCodeResolutionPortV1 codes,
    IInventoryLocationStatusPort locations,
    IInventoryProductStockPort products,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IErpAuthorityRevalidationService authority,
    IInventoryOpeningOwnerAccountPortV1? ownerAccounts = null,
    IInventoryOpeningPeriodReaderV1? openingPeriod = null) : IInventoryOpeningBatchServiceV1
{
    private const int CodeMaximumLength = 64;
    private const int SourceIdMaximumLength = 128;
    private const int SourceSystemMaximumLength = 32;
    private const int KilogramScale = 3;

    /// <summary>How many times one count is read and offered again after an exclusion changed its lines meanwhile.</summary>
    private const int CountFenceAttempts = 3;

    /// <summary>The stored kilogram columns are decimal(18,3): a line, and the running file total, never exceed this.</summary>
    private const decimal MaximumKg = 999_999_999_999_999.999m;

    public async Task<InventoryOpeningBatchPreviewV1> PreviewAsync(string fileName, byte[] content, DateOnly countedOn,
        CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(InventoryPermissionManifestV1.OpeningStockRecord, cancellationToken);
        var analysis = await AnalyzeAsync(scope, fileName, content, countedOn, cancellationToken);
        return analysis.Preview;
    }

    public async Task<InventoryOpeningBatchSubmitResultV1> SubmitAsync(string fileName, byte[] content, DateOnly countedOn,
        string expectedContentSha256, InventoryCommandMetadata metadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        const string permission = InventoryPermissionManifestV1.OpeningStockRecord;
        var scope = await RequireAsync(permission, cancellationToken);
        ArgumentNullException.ThrowIfNull(content);
        // Each submission is its own batch (the same file may come back after a rejection); its key's replay keeps the id and
        // answers before any validation (ADR-011), so the lines the first answer holds never refuse their own replay.
        var submissionKey = metadata.IdempotencyKey.Trim();
        var contentSha = Convert.ToHexStringLower(SHA256.HashData(content));
        if (await store.FindSubmittedOpeningBatchReplayAsync(Derive(scope.CompanyId, "batch", $"{contentSha}\n{submissionKey}"), contentSha,
                countedOn, TrimmedName(fileName), Authorized(metadata, scope, permission), token => RequireStillAsync(scope, token),
                cancellationToken) is { } replay)
            return new(replay.View, replay.Replayed, replay.OriginalCorrelationId);
        await RequireOpenPeriodAsync(scope, cancellationToken);
        var analysis = await AnalyzeAsync(scope, fileName, content, countedOn, cancellationToken, submissionKey);
        if (!string.Equals(analysis.Preview.ContentSha256, expectedContentSha256, StringComparison.Ordinal))
            throw new InventoryOpeningBatchException(409, InventoryOpeningBatchCodesV1.HashMismatch);
        if (analysis.Preview.Issues.Count > 0)
            throw new InventoryOpeningBatchException(422, InventoryOpeningBatchCodesV1.HasIssues, analysis.Preview.Issues);
        var draft = new InventoryOpeningBatchDraft(analysis.BatchId, analysis.Preview.FileName, analysis.Preview.ContentSha256,
            countedOn, analysis.TotalKg, analysis.Lines);
        var answer = await store.SubmitOpeningBatchAsync(draft, Authorized(metadata, scope, permission),
            token => RequireStillAsync(scope, token), cancellationToken);
        return new(answer.View, answer.Replayed, answer.OriginalCorrelationId);
    }

    public async Task<InventoryOpeningBatchDecisionOutcomeV1> DecideAsync(Guid batchId, DecideInventoryOpeningBatchV1 request,
        InventoryCommandMetadata metadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        const string permission = InventoryPermissionManifestV1.OpeningStockApprove;
        var scope = await RequireAsync(permission, cancellationToken);
        var authorized = Authorized(metadata, scope, permission);
        if (request.Approve && await store.ReadOpeningBatchAsync(batchId, withLines: true, cancellationToken) is
                { View.Status: InventoryOpeningBatchStatusesV1.Submitted } waiting)
        {
            await RequireStillAsync(scope, cancellationToken);
            await RequireOpenPeriodAsync(scope, cancellationToken);
            var stale = await RevalidateAsync(scope, waiting.View, waiting.Lines, cancellationToken);
            // A concurrent approval may have applied the batch meanwhile (its labels then hold the codes): that is not a
            // stale file but a decided batch, so the store answers it (version conflict) instead.
            if (stale.Count > 0 && (await store.ReadOpeningBatchAsync(batchId, withLines: false, cancellationToken))?.View.Status
                    == InventoryOpeningBatchStatusesV1.Submitted)
                throw new InventoryOpeningBatchException(409, InventoryOpeningBatchCodesV1.Stale, stale);
        }

        var (answer, lines) = await store.DecideOpeningBatchAsync(batchId, request, authorized,
            token => RequireStillAsync(scope, token), cancellationToken);
        if (answer.View.Status != InventoryOpeningBatchStatusesV1.Approved)
            return new(new(answer.View, 0, 0), answer.Replayed, answer.OriginalCorrelationId);
        await RecordCountsAsync(answer.View, lines, authorized, cancellationToken);
        var current = (await store.ReadOpeningBatchAsync(batchId, withLines: false, cancellationToken))?.View
            ?? throw new InventoryOpeningBatchException(404, InventoryOpeningBatchCodesV1.NotFound);
        await RequireStillAsync(scope, cancellationToken);
        return new(new(current, current.AppliedPieces, current.LineCount - current.ExcludedPieces), answer.Replayed, answer.OriginalCorrelationId);
    }

    /// <summary>The opening period gate (<see cref="InventoryOpeningPeriodGate"/>): a refusal is answered under fresh authority.</summary>
    private async Task RequireOpenPeriodAsync(Scope scope, CancellationToken cancellationToken)
    {
        if (await InventoryOpeningPeriodGate.RefusalAsync(openingPeriod, scope.CompanyId, cancellationToken) is { } refusal)
        {
            await RequireStillAsync(scope, cancellationToken);
            throw new InventoryOpeningBatchException(refusal.Status, refusal.Code);
        }
    }

    /// <summary>
    /// YOL-D55 (Sinan 7357891411): the pending lines of an approved batch whose application has not completed, each with what
    /// blocks it now (the approval's own checks, plus the label holding a taken code). Any other batch is
    /// <see cref="InventoryOpeningBatchCodesV1.NotIncomplete"/>.
    /// </summary>
    public async Task<InventoryOpeningBatchPendingLinesV1> ReadPendingLinesAsync(Guid batchId, CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(InventoryPermissionManifestV1.OpeningStockApprove, cancellationToken);
        var found = await store.ReadOpeningBatchAsync(batchId, withLines: false, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        var view = found?.View ?? throw new InventoryOpeningBatchException(404, InventoryOpeningBatchCodesV1.NotFound);
        if (view.Status != InventoryOpeningBatchStatusesV1.Approved || view.AppliedPieces + view.ExcludedPieces >= view.LineCount)
            throw new InventoryOpeningBatchException(409, InventoryOpeningBatchCodesV1.NotIncomplete);
        var pending = await store.ReadPendingOpeningBatchLinesAsync(batchId, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        var blocks = await InspectAsync(scope, view, pending, cancellationToken);
        var holders = await store.ReadLabelCodeHoldersAsync([.. pending.Select(line => line.LabelCode).Distinct(StringComparer.OrdinalIgnoreCase)],
            cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        return new(view.BatchId, view.Version, [.. pending.Select(line => new InventoryOpeningBatchPendingLineV1(line.LineNumber, line.SourceSystem,
            line.SourceId, line.LocationId, line.LabelCode, line.ProductId, line.QuantityKg.ToString("0.000", CultureInfo.InvariantCulture),
            [.. blocks.Where(block => block.LineNumber == line.LineNumber).Select(block => new InventoryOpeningBatchLineBlockV1(block.Field, block.Code,
                block.Code == InventoryOpeningBatchCodesV1.LabelCodeTaken && holders.TryGetValue(line.LabelCode, out var holder) ? holder : null))]))]);
    }

    /// <summary>
    /// YOL-D55 (Sinan 7357891411): an approver, never the submitter, excludes blocked pending lines of an approved, incomplete
    /// batch with a reason at the version and hash shown; the remaining lines are applied at once under this command's key
    /// (its replay replays the core's answers). A line is blocked when the pending lines' re-check (the approval's own checks,
    /// <see cref="ReadPendingLinesAsync"/>) names it now; a pending line nothing blocks is refused (<c>line_not_blocked</c>).
    /// The answer is the batch and its recorded pieces of the lines left to record.
    /// </summary>
    public async Task<InventoryOpeningBatchDecisionOutcomeV1> ExcludeLinesAsync(Guid batchId, ExcludeInventoryOpeningBatchLinesV1 request,
        InventoryCommandMetadata metadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        const string permission = InventoryPermissionManifestV1.OpeningStockApprove;
        var scope = await RequireAsync(permission, cancellationToken);
        var authorized = Authorized(metadata, scope, permission);
        Func<CancellationToken, Task> fence = token => RequireStillAsync(scope, token);
        var stored = await store.FindOpeningBatchExclusionReplayAsync(batchId, request, authorized, fence, cancellationToken);
        if (stored is null)
        {
            // The re-check before the store's transaction: the store refuses a named pending line outside this set.
            var blocked = new HashSet<int>();
            if (await store.ReadOpeningBatchAsync(batchId, withLines: false, cancellationToken) is
                { View.Status: InventoryOpeningBatchStatusesV1.Approved } found)
            {
                var pending = await store.ReadPendingOpeningBatchLinesAsync(batchId, cancellationToken);
                await RequireStillAsync(scope, cancellationToken);
                blocked.UnionWith((await InspectAsync(scope, found.View, pending, cancellationToken)).Select(issue => issue.LineNumber));
            }

            stored = await store.ExcludeOpeningBatchLinesAsync(batchId, request, blocked, authorized, fence, cancellationToken);
        }

        var (answer, lines) = stored.Value;
        await RecordCountsAsync(answer.View, lines, authorized, cancellationToken);
        var current = (await store.ReadOpeningBatchAsync(batchId, withLines: false, cancellationToken))?.View
            ?? throw new InventoryOpeningBatchException(404, InventoryOpeningBatchCodesV1.NotFound);
        await RequireStillAsync(scope, cancellationToken);
        return new(new(current, current.AppliedPieces, current.LineCount - current.ExcludedPieces), answer.Replayed, answer.OriginalCorrelationId);
    }

    /// <summary>
    /// The approval's re-validation of the stored lines: each location through the core's location port, each product at the
    /// stored card version through the core's stock eligibility port on the counted-on date, and each label code against the
    /// company's labels, and each owner account through the core's owner port with the core's rule. A refused line is an issue;
    /// an unavailable owner is 503 (the core's own answer).
    /// </summary>
    private Task<IReadOnlyList<InventoryOpeningBatchIssueV1>> RevalidateAsync(Scope scope, InventoryOpeningBatchViewV1 view,
        IReadOnlyList<InventoryOpeningBatchLineRow> lines, CancellationToken cancellationToken) =>
        InspectAsync(scope, view, lines, cancellationToken);

    /// <summary>The checks of <see cref="RevalidateAsync"/> over any stored lines (the approval, and YOL-D55's pending lines).</summary>
    private async Task<IReadOnlyList<InventoryOpeningBatchIssueV1>> InspectAsync(Scope scope, InventoryOpeningBatchViewV1 view,
        IReadOnlyList<InventoryOpeningBatchLineRow> lines, CancellationToken cancellationToken)
    {
        var issues = new List<InventoryOpeningBatchIssueV1>();
        foreach (var location in lines.GroupBy(line => line.LocationId))
        {
            InventoryLocationStatus status;
            try
            {
                status = await locations.ReadAsync(scope.CompanyId, location.Key, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                throw new InventoryOpeningBatchException(503, InventoryOpeningCodesV1.LocationUnavailable, innerException: exception);
            }

            await RequireStillAsync(scope, cancellationToken);
            var code = status switch
            {
                InventoryLocationStatus.Active => null,
                InventoryLocationStatus.NotFound => InventoryOpeningBatchCodesV1.LocationUnknown,
                InventoryLocationStatus.Inactive => InventoryOpeningBatchCodesV1.LocationInactive,
                InventoryLocationStatus.External => InventoryOpeningBatchCodesV1.LocationExternal,
                _ => throw new InventoryOpeningBatchException(503, InventoryOpeningCodesV1.LocationUnavailable),
            };
            if (code is not null) issues.AddRange(location.Select(line => new InventoryOpeningBatchIssueV1(line.LineNumber, "locationCode", code)));
        }

        foreach (var product in lines.GroupBy(line => (line.ProductId, line.ProductVersion)))
        {
            InventoryProductStockAnswer answer;
            try
            {
                answer = await products.EvaluateAsync(product.Key.ProductId, product.Key.ProductVersion, view.CountedOn, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                throw new InventoryOpeningBatchException(503, InventoryOpeningCodesV1.ProductEligibilityUnavailable, innerException: exception);
            }

            await RequireStillAsync(scope, cancellationToken);
            if (!answer.IsEligible)
                issues.AddRange(product.Select(line => new InventoryOpeningBatchIssueV1(line.LineNumber, "productCode",
                    InventoryOpeningBatchCodesV1.ProductNotEligible)));
        }

        // Review B P1-1: each owner account through the core's own owner port, with the core's rule (the account exists in this
        // company, card and account active, customer or supplier role), so a line the core would refuse is a blocked line here too.
        foreach (var owner in lines.Where(line => line.OwnerPartyId is not null)
                     .GroupBy(line => (PartyId: line.OwnerPartyId!.Value, AccountId: line.OwnerCompanyAccountId!.Value)))
        {
            if (ownerAccounts is null) throw new InventoryOpeningBatchException(503, InventoryOpeningCodesV1.OwnerAccountUnavailable);
            InventoryOpeningOwnerAccountAnswerV1 answer;
            try
            {
                answer = await ownerAccounts.GetAuthorizedAsync(owner.Key.PartyId, owner.Key.AccountId, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                await RequireStillAsync(scope, cancellationToken);
                throw new InventoryOpeningBatchException(503, InventoryOpeningCodesV1.OwnerAccountUnavailable, innerException: exception);
            }

            await RequireStillAsync(scope, cancellationToken);
            if (answer.Outcome == InventoryOpeningOwnerAccountOutcomeV1.Denied)
                throw new InventoryOpeningBatchException(403, InventoryOpeningCodesV1.Forbidden);
            if (answer.Outcome is not (InventoryOpeningOwnerAccountOutcomeV1.Found or InventoryOpeningOwnerAccountOutcomeV1.NotFound))
                throw new InventoryOpeningBatchException(503, InventoryOpeningCodesV1.OwnerAccountUnavailable);
            var account = answer.Outcome == InventoryOpeningOwnerAccountOutcomeV1.Found ? answer.Account : null;
            var code = account is null || account.PartyId != owner.Key.PartyId || account.CompanyPartyAccountId != owner.Key.AccountId
                    || account.CompanyId != scope.CompanyId ? InventoryOpeningBatchCodesV1.OwnerUnknown
                : !account.PartyIsActive || !account.AccountIsActive ? InventoryOpeningBatchCodesV1.OwnerInactive
                : !(account.HasCustomerRole || account.HasSupplierRole) ? InventoryOpeningBatchCodesV1.OwnerRoleMissing
                : null;
            if (code is not null) issues.AddRange(owner.Select(line => new InventoryOpeningBatchIssueV1(line.LineNumber, "ownerPartyCode", code)));
        }

        var taken = await store.ReadTakenLabelCodesAsync([.. lines.Select(line => line.LabelCode).Distinct(StringComparer.OrdinalIgnoreCase)],
            cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        issues.AddRange(lines.Where(line => taken.Contains(line.LabelCode))
            .Select(line => new InventoryOpeningBatchIssueV1(line.LineNumber, "labelCode", InventoryOpeningBatchCodesV1.LabelCodeTaken)));
        return [.. issues.OrderBy(issue => issue.LineNumber).ThenBy(issue => issue.Field, StringComparer.Ordinal)];
    }

    /// <summary>
    /// Reads a stored batch: the preparer under <see cref="InventoryPermissionManifestV1.OpeningStockRecord"/>, the approver
    /// under <see cref="InventoryPermissionManifestV1.OpeningStockApprove"/> (the review route), so deciding never needs the
    /// preparer's permission.
    /// </summary>
    public async Task<InventoryOpeningBatchViewV1> ReadAsync(Guid batchId, bool forDecision, CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(forDecision ? InventoryPermissionManifestV1.OpeningStockApprove
            : InventoryPermissionManifestV1.OpeningStockRecord, cancellationToken);
        var found = await store.ReadOpeningBatchAsync(batchId, withLines: false, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        return found?.View ?? throw new InventoryOpeningBatchException(404, InventoryOpeningBatchCodesV1.NotFound);
    }

    /// <summary>The approver's queue under <see cref="InventoryPermissionManifestV1.OpeningStockApprove"/>.</summary>
    public async Task<InventoryOpeningBatchQueueV1> ListForDecisionAsync(CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(InventoryPermissionManifestV1.OpeningStockApprove, cancellationToken);
        var items = await store.ListOpenOpeningBatchesAsync(InventoryOpeningBatchQueueV1.MaximumItems, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        return new(items);
    }

    /// <summary>
    /// One opening count per location, with derived ids. Each count's key is bound to the batch, the count and THIS decision's
    /// Idempotency-Key: the decision's replay replays the core's answers, while a new continuation (any approver but the
    /// submitter) is evaluated afresh, so a refusal the core keeps for good under one key never blocks the next attempt
    /// (ADR-011 §7). The count ids stay derived, so a count already recorded is skipped, and the core answers the same count
    /// under another key as a replay (book = count, recorded once). YOL-D55: each count carries the location's lines that are
    /// not excluded, read just before it, and the core records it only while exactly those lines are not excluded
    /// (<see cref="InventoryStore.StageOpeningBatchCountFenceAsync"/>); a count an exclusion changed meanwhile is refused
    /// with nothing recorded and read again, at most <see cref="CountFenceAttempts"/> times. A core refusal stops the run:
    /// if another approver recorded that count meanwhile it is skipped; otherwise the code is kept on the batch (audited)
    /// and answered 409 <see cref="InventoryOpeningBatchCodesV1.ApplyRefused"/> naming that location's lines. A completed
    /// run clears it.
    /// </summary>
    private async Task RecordCountsAsync(InventoryOpeningBatchViewV1 view, IReadOnlyList<InventoryOpeningBatchLineRow> lines,
        InventoryCommandMetadata metadata, CancellationToken cancellationToken)
    {
        // YOL-D55: an excluded line is never recorded; its location's count carries the other lines.
        var countIds = lines.Where(line => !line.Released).Select(line => line.CountId).Distinct().Order().ToArray();
        var recorded = await store.ReadRecordedOpeningCountIdsAsync(countIds, cancellationToken);
        var attempt = Derive(view.BatchId, "apply", metadata.IdempotencyKey.Trim());
        foreach (var countId in countIds.Where(id => !recorded.Contains(id)))
        {
            for (var round = 1; ; round++)
            {
                var location = await store.ReadOpeningBatchCountLinesAsync(view.BatchId, countId, cancellationToken);
                if (location.Count == 0) break;
                // YOL-D82: a count of stock the company does not own is recorded under that owner (the custodian stays the
                // company); the core validates the owner's account and keeps it out of the stock value.
                var owner = location[0];
                var position = owner.OwnerPartyId is { } partyId
                    ? new OpeningCountPositionContextV1(InventoryOpeningPartyKindV1.Counterparty, partyId, owner.OwnerCompanyAccountId,
                        InventoryOpeningPartyKindV1.Company, owner.CompanyId)
                    : null;
                var request = new OpeningCountRequestV1(countId, location[0].LocationId, view.CountedOn,
                    Truncate($"{view.FileName} · {view.BatchId:N}", 200),
                    [.. location.Select(line => new OpeningCountLineRequestV1(
                        Derive(view.BatchId, "line", line.LineNumber), line.LabelId, line.LabelCode, line.LotId, line.HeatNumber,
                        line.CoilNumber, line.ProductId, line.ProductVersion,
                        // YOL-D268: a machine-written kg never carries the ambiguous shape (12.125 → "12.1250", the same value).
                        DecimalEntryText.ToSystemText(line.QuantityKg.ToString("0.###", CultureInfo.InvariantCulture)),
                        line.PieceCount,
                        InventoryCostClasses.NameOf(line.CostClass)))], position);
                int[] numbers = [.. location.Select(line => line.LineNumber)];
                try
                {
                    await counts.RecordForApprovedBatchAsync(request, metadata with
                    {
                        IdempotencyKey = $"opening-batch:{view.BatchId:N}:{countId:N}:{attempt:N}",
                    }, token => store.StageOpeningBatchCountFenceAsync(view.BatchId, countId, numbers, token), cancellationToken);
                    break;
                }
                catch (InventoryOpeningServiceException refusal) when (refusal.Status is 409 or 422)
                {
                    if ((await store.ReadRecordedOpeningCountIdsAsync([countId], CancellationToken.None)).Contains(countId))
                        break;
                    // The fence's refusal records nothing under the key: the count is read again and offered once more.
                    if (refusal.Status == 409 && refusal.Code == InventoryStoreCodes.ConcurrentChange && round < CountFenceAttempts)
                        continue;
                    await store.RecordOpeningBatchApplyOutcomeAsync(view.BatchId, refusal.Code, metadata, CancellationToken.None);
                    throw new InventoryOpeningBatchException(409, InventoryOpeningBatchCodesV1.ApplyRefused,
                        [.. location.Select(line => new InventoryOpeningBatchIssueV1(line.LineNumber, "*", refusal.Code))],
                        refusal);
                }
            }
        }

        // Unconditional: another approver's stopped run may have left a code after this run read the batch.
        await store.RecordOpeningBatchApplyOutcomeAsync(view.BatchId, null, metadata, cancellationToken);
    }

    private async Task<Analysis> AnalyzeAsync(Scope scope, string fileName, byte[] content, DateOnly countedOn,
        CancellationToken cancellationToken, string? submissionKey = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        var name = (fileName ?? "").Trim();
        if (name.Length is 0 or > 260 || name.Any(char.IsControl) || countedOn == default)
            throw new InventoryOpeningBatchException(400, InventoryOpeningBatchCodesV1.FileInvalid);
        if (content.Length is 0) throw new InventoryOpeningBatchException(400, InventoryOpeningBatchCodesV1.Empty);
        if (content.Length > InventoryOpeningBatchFormatV1.MaximumFileBytes)
            throw new InventoryOpeningBatchException(400, InventoryOpeningBatchCodesV1.TooLarge);
        var sha = Convert.ToHexStringLower(SHA256.HashData(content));
        var batchId = Derive(scope.CompanyId, "batch", submissionKey is null ? sha : $"{sha}\n{submissionKey}");
        var rows = ParseCsv(content);
        // The column of the cost class came last, and later than the first prepared files.
        if (rows.Count == 0 || !rows[0].SequenceEqual(InventoryOpeningBatchFormatV1.Columns, StringComparer.Ordinal)
            && !rows[0].SequenceEqual(InventoryOpeningBatchFormatV1.Columns.SkipLast(1), StringComparer.Ordinal))
            throw new InventoryOpeningBatchException(400, InventoryOpeningBatchCodesV1.HeaderInvalid);
        if (rows.Count == 1) throw new InventoryOpeningBatchException(400, InventoryOpeningBatchCodesV1.Empty);
        if (rows.Count - 1 > InventoryOpeningBatchFormatV1.MaximumLines)
            throw new InventoryOpeningBatchException(400, InventoryOpeningBatchCodesV1.TooLarge);

        var issues = new List<InventoryOpeningBatchIssueV1>();
        var parsed = new List<ParsedLine>();
        for (var index = 1; index < rows.Count; index++)
        {
            var lineNumber = index + 1;
            var cells = rows[index];
            if (cells.Count != rows[0].Count)
            {
                issues.Add(new(lineNumber, "*", InventoryOpeningBatchCodesV1.FileInvalid));
                continue;
            }

            string Cell(int column) => cells[column].Trim();
            var line = new ParsedLine(lineNumber, Cell(0), Cell(1), Cell(2), Cell(3), Cell(4), Null(Cell(5)), Null(Cell(6)),
                Null(Cell(7)), null, null, false, Null(Cell(11)), Null(Cell(12)));
            Require(line.SourceSystem, "sourceSystem", SourceSystemMaximumLength);
            if (!line.SourceSystem.All(char.IsAscii)) issues.Add(new(lineNumber, "sourceSystem", InventoryOpeningBatchCodesV1.SourceSystemNotAscii));
            Require(line.SourceId, "sourceId", SourceIdMaximumLength);
            Require(line.LocationCode, "locationCode", CodeMaximumLength);
            Require(line.LabelCode, "labelCode", CodeMaximumLength);
            // KIM-D90: the label names its ERP card; the Mikro stock code is only compared (and reconciled) by.
            Require(line.ProductCode, "productCode", CodeMaximumLength);
            // KIM-D100 / YOL-D80: the opening cost and the Mikro kg reconciliation are by Mikro code, so every label carries one.
            Require(line.MikroStockCode ?? "", "mikroStockCode", CodeMaximumLength);
            Optional(line.HeatNumber, "heatNumber", CodeMaximumLength);
            Optional(line.CoilNumber, "coilNumber", CodeMaximumLength);
            Optional(line.OwnerPartyCode, "ownerPartyCode", CodeMaximumLength);
            Optional(line.Note, "note", InventoryOpeningBatchFormatV1.NoteMaximumLength);
            if (TryKilograms(Cell(8), out var kg, out var kgCode))
                line = line with { QuantityKg = kg };
            else
                issues.Add(new(lineNumber, "quantityKg", kgCode));
            // KIM-D128: a long product's label counts its pieces (a positive whole number); empty = not counted in pieces.
            if (Cell(9).Length > 0)
            {
                if (Cell(9).Length <= 9 && Cell(9).All(char.IsAsciiDigit) && int.TryParse(Cell(9), NumberStyles.None,
                        CultureInfo.InvariantCulture, out var pieces) && pieces > 0)
                    line = line with { PieceCount = pieces };
                else
                    issues.Add(new(lineNumber, "pieceCount", InventoryOpeningBatchCodesV1.PieceCountInvalid));
            }

            // YOL-D82: an unweighed label carries its theoretical kilograms and a note saying so.
            switch (Cell(10))
            {
                case InventoryOpeningBatchFormatV1.WeightBasisWeighed:
                    break;
                case InventoryOpeningBatchFormatV1.WeightBasisTheoretical:
                    line = line with { TheoreticalWeight = true };
                    if (line.Note is null) issues.Add(new(lineNumber, "note", InventoryOpeningBatchCodesV1.NoteRequired));
                    break;
                case "":
                    issues.Add(new(lineNumber, "weightBasis", InventoryOpeningBatchCodesV1.Required));
                    break;
                default:
                    issues.Add(new(lineNumber, "weightBasis", InventoryOpeningBatchCodesV1.ValueInvalid));
                    break;
            }

            if (cells.Count == InventoryOpeningBatchFormatV1.Columns.Count && Cell(13) is { Length: > 0 } account)
            {
                line = line with { CostClass = InventoryCostClasses.OfMainAccount(account) };
                if (line.CostClass == InventoryCostClasses.NotChosen)
                    issues.Add(new(lineNumber, InventoryOpeningBatchFormatV1.CostClassColumn, InventoryOpeningBatchCodesV1.CostClassInvalid));
                else if (line.OwnerPartyCode is not null)
                    issues.Add(new(lineNumber, InventoryOpeningBatchFormatV1.CostClassColumn, InventoryOpeningBatchCodesV1.CostClassNotOurs));
            }

            parsed.Add(line);

            void Require(string value, string field, int maximum)
            {
                if (value.Length == 0) issues.Add(new(lineNumber, field, InventoryOpeningBatchCodesV1.Required));
                else if (value.Length > maximum || value.Any(char.IsControl)) issues.Add(new(lineNumber, field, InventoryOpeningBatchCodesV1.TooLong));
            }

            void Optional(string? value, string field, int maximum)
            {
                if (value is not null && (value.Length > maximum || value.Any(char.IsControl)))
                    issues.Add(new(lineNumber, field, InventoryOpeningBatchCodesV1.TooLong));
            }
        }

        // The file total (and so every location total) fits the stored column: a line that would carry it over is refused.
        var runningKg = 0m;
        for (var index = 0; index < parsed.Count; index++)
        {
            if (parsed[index].QuantityKg is not { } kg) continue;
            if (runningKg + kg <= MaximumKg)
            {
                runningKg += kg;
                continue;
            }

            issues.Add(new(parsed[index].LineNumber, "quantityKg", InventoryOpeningBatchCodesV1.QuantityInvalid));
            parsed[index] = parsed[index] with { QuantityKg = null };
        }

        foreach (var duplicate in parsed.GroupBy(line => (line.SourceSystem, line.SourceId)).Where(group => group.Count() > 1).SelectMany(group => group.Skip(1)))
            issues.Add(new(duplicate.LineNumber, "sourceId", InventoryOpeningBatchCodesV1.Duplicate));
        foreach (var duplicate in parsed.GroupBy(line => line.LabelCode, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1).SelectMany(group => group.Skip(1)))
            issues.Add(new(duplicate.LineNumber, "labelCode", InventoryOpeningBatchCodesV1.Duplicate));

        var valid = parsed.Where(line => line.SourceId.Length > 0 && line.LabelCode.Length > 0).ToArray();
        // DEC-MIG-001: a source record already loaded into this company, and label codes another label holds.
        var (loaded, taken) = await store.ReadOpeningBatchConflictsAsync(
            valid.Select(line => line.SourceId).Distinct(StringComparer.Ordinal).ToArray(),
            valid.Select(line => line.LabelCode).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        foreach (var line in valid)
        {
            if (loaded.Contains((line.SourceSystem, line.SourceId))) issues.Add(new(line.LineNumber, "sourceId", InventoryOpeningBatchCodesV1.SourceAlreadyLoaded));
            if (taken.Contains(line.LabelCode)) issues.Add(new(line.LineNumber, "labelCode", InventoryOpeningBatchCodesV1.LabelCodeTaken));
        }

        var locationCodes = parsed.Select(line => line.LocationCode).Where(code => code.Length is > 0 and <= CodeMaximumLength)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var locations = (locationCodes.Length == 0 ? [] : await codes.ResolveLocationsAsync(scope.CompanyId, locationCodes, cancellationToken))
            .ToDictionary(row => row.Code, StringComparer.OrdinalIgnoreCase);
        await RequireStillAsync(scope, cancellationToken);
        var productCodes = parsed.Select(line => line.ProductCode).Where(code => code.Length is > 0 and <= CodeMaximumLength)
            .Distinct(StringComparer.Ordinal).ToArray();
        var cards = (productCodes.Length == 0 ? [] : await codes.ResolveProductsAsync(productCodes, cancellationToken))
            .ToDictionary(row => row.ProductCode, StringComparer.Ordinal);
        await RequireStillAsync(scope, cancellationToken);
        // YOL-D82: stock the company does not own names its owner; each code must name exactly one active Cari account.
        var ownerCodes = parsed.Select(line => line.OwnerPartyCode).OfType<string>().Where(code => code.Length <= CodeMaximumLength
            && !code.Any(char.IsControl)).Distinct(StringComparer.Ordinal).ToArray();
        var owners = (ownerCodes.Length == 0 ? [] : await codes.ResolveOwnersAsync(ownerCodes, cancellationToken))
            .GroupBy(row => row.Code, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.DistinctBy(row => row.CompanyAccountId).ToArray(), StringComparer.Ordinal);
        await RequireStillAsync(scope, cancellationToken);
        var eligibility = new Dictionary<Guid, InventoryProductStockAnswer>();
        foreach (var card in cards.Values)
        {
            eligibility[card.ProductId] = await products.EvaluateAsync(card.ProductId, card.ProductVersion, countedOn, cancellationToken);
            await RequireStillAsync(scope, cancellationToken);
        }

        var lines = new List<InventoryOpeningBatchLineRow>();
        foreach (var line in parsed)
        {
            locations.TryGetValue(line.LocationCode, out var location);
            cards.TryGetValue(line.ProductCode, out var card);
            if (line.LocationCode.Length > 0 && location is null) issues.Add(new(line.LineNumber, "locationCode", InventoryOpeningBatchCodesV1.LocationUnknown));
            else if (location is { IsActive: false }) issues.Add(new(line.LineNumber, "locationCode", InventoryOpeningBatchCodesV1.LocationInactive));
            else if (location is { IsExternal: true }) issues.Add(new(line.LineNumber, "locationCode", InventoryOpeningBatchCodesV1.LocationExternal));
            if (line.ProductCode.Length > 0 && card is null) issues.Add(new(line.LineNumber, "productCode", InventoryOpeningBatchCodesV1.ProductUnknown));
            else if (card is not null && !eligibility[card.ProductId].IsEligible) issues.Add(new(line.LineNumber, "productCode", InventoryOpeningBatchCodesV1.ProductNotEligible));
            // AG-020: a family counted in pieces needs its count; a malformed count is already named above.
            else if (card is not null && eligibility[card.ProductId].TracksPieces && line.PieceCount is null
                && !issues.Any(issue => issue.LineNumber == line.LineNumber && issue.Field == "pieceCount"))
                issues.Add(new(line.LineNumber, "pieceCount", InventoryOpeningBatchCodesV1.PieceCountRequired));
            InventoryOpeningOwnerCodeV1? owner = null;
            if (line.OwnerPartyCode is { } ownerCode && ownerCode.Length <= CodeMaximumLength && !ownerCode.Any(char.IsControl))
            {
                var matches = owners.TryGetValue(ownerCode, out var found) ? found : [];
                var code = matches.Length == 0 ? InventoryOpeningBatchCodesV1.OwnerUnknown
                    : matches.Length > 1 ? InventoryOpeningBatchCodesV1.OwnerAmbiguous
                    : !matches[0].IsActive ? InventoryOpeningBatchCodesV1.OwnerInactive
                    // Review A P2-1 / SINAN-CEVAP 7547327950: the core refuses an owner that is neither a customer nor a supplier.
                    : !(matches[0].HasCustomerRole || matches[0].HasSupplierRole) ? InventoryOpeningBatchCodesV1.OwnerRoleMissing
                    : null;
                if (code is null) owner = matches[0];
                else issues.Add(new(line.LineNumber, "ownerPartyCode", code));
            }

            if (location is null || card is null || line.QuantityKg is not { } quantity
                || line.OwnerPartyCode is not null && owner is null) continue;
            lines.Add(new InventoryOpeningBatchLineRow
            {
                CompanyId = scope.CompanyId, BatchId = batchId, LineNumber = line.LineNumber, SourceSystem = line.SourceSystem,
                SourceId = line.SourceId, LocationId = location.LocationId,
                // One count per location and owner: the company's stock keeps its historical count id per location.
                CountId = owner is null ? Derive(batchId, "count", location.LocationId)
                    : Derive(batchId, "count", $"{location.LocationId:N}|{owner.CompanyAccountId:N}"),
                LabelId = Derive(batchId, "label", line.LineNumber), LabelCode = line.LabelCode,
                LotId = Derive(batchId, "lot", line.LineNumber), HeatNumber = line.HeatNumber, CoilNumber = line.CoilNumber,
                ProductId = card.ProductId, ProductVersion = card.ProductVersion, QuantityKg = quantity,
                MikroStockCode = line.MikroStockCode, PieceCount = line.PieceCount, TheoreticalWeight = line.TheoreticalWeight,
                OwnerPartyId = owner?.PartyId, OwnerCompanyAccountId = owner?.CompanyAccountId, Note = line.Note, CostClass = line.CostClass,
            });
        }

        var ordered = issues.OrderBy(issue => issue.LineNumber).ThenBy(issue => issue.Field, StringComparer.Ordinal).ToArray();
        var totalKg = lines.Sum(line => line.QuantityKg);
        var totals = parsed.Where(line => line.QuantityKg is not null).GroupBy(line => line.LocationCode, StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new InventoryOpeningBatchLocationTotalV1(group.Key, group.Count(),
                group.Sum(line => line.QuantityKg!.Value).ToString("0.000", CultureInfo.InvariantCulture)))
            .ToArray();
        var preview = new InventoryOpeningBatchPreviewV1(name, sha, countedOn, parsed.Count,
            parsed.Where(line => line.QuantityKg is not null).Sum(line => line.QuantityKg!.Value).ToString("0.000", CultureInfo.InvariantCulture),
            totals, ordered);
        return new Analysis(batchId, preview, lines, totalKg);
    }

    /// <summary>RFC 4180 CSV in UTF-8 (BOM allowed): quoted fields may hold commas, quotes ("") and line breaks.</summary>
    /// <summary>
    /// A line's kg text: positive, at most <see cref="KilogramScale"/> decimals of VALUE (YOL-D268: a converter-written
    /// 843.9960 is 843.996) and within the stored precision. "12.500" is refused as ambiguous, never read.
    /// </summary>
    internal static bool TryKilograms(string text, out decimal kg, out string code)
    {
        kg = 0m;
        code = InventoryOpeningBatchCodesV1.QuantityInvalid;
        if (DecimalEntryText.IsAmbiguous(text))
        {
            code = InventoryOpeningBatchCodesV1.QuantityAmbiguous;
            return false;
        }

        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed)
            || parsed <= 0 || parsed > MaximumKg || decimal.Round(parsed, KilogramScale) != parsed || text.Length > 22)
        {
            return false;
        }

        kg = decimal.Round(parsed, KilogramScale);
        return true;
    }

    internal static IReadOnlyList<IReadOnlyList<string>> ParseCsv(byte[] content)
    {
        string text;
        try
        {
            text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(content);
        }
        catch (DecoderFallbackException exception)
        {
            throw new InventoryOpeningBatchException(400, InventoryOpeningBatchCodesV1.FileInvalid, innerException: exception);
        }

        if (text.Length > 0 && text[0] == '﻿') text = text[1..];
        var rows = new List<IReadOnlyList<string>>();
        var cells = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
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
                    if (!(cells.Count == 1 && cells[0].Length == 0)) rows.Add(cells);
                    cells = [];
                    break;
                default:
                    cell.Append(character);
                    break;
            }
        }

        if (quoted) throw new InventoryOpeningBatchException(400, InventoryOpeningBatchCodesV1.FileInvalid);
        if (cell.Length > 0 || cells.Count > 0)
        {
            cells.Add(cell.ToString());
            if (!(cells.Count == 1 && cells[0].Length == 0)) rows.Add(cells);
        }

        return rows;
    }

    /// <summary>A name-based identity (RFC 4122 version 5 layout over SHA-256) for a batch part.</summary>
    internal static Guid Derive(Guid owner, string purpose, object part)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"goymenerp.opening-batch.v1|{owner:N}|{purpose}|{part}")));
        var guid = bytes[..16];
        guid[6] = (byte)((guid[6] & 0x0F) | 0x50);
        guid[8] = (byte)((guid[8] & 0x3F) | 0x80);
        return new Guid(guid, bigEndian: true);
    }

    private static string? Null(string value) => value.Length == 0 ? null : value;

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];

    private static InventoryCommandMetadata Authorized(InventoryCommandMetadata metadata, Scope scope, string permission) => metadata with
    {
        ActorId = scope.ActorId,
        PermissionCode = permission,
        RoleCodes = scope.RoleCodes,
    };

    private async Task<Scope> RequireAsync(string permission, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(currentUser.UserId))
            throw new InventoryOpeningBatchException(401, InventoryOpeningCodesV1.Unauthenticated);
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || !currentUser.CanAccessCompany(companyContext.CompanyId))
            throw new InventoryOpeningBatchException(403, InventoryOpeningCodesV1.Forbidden);
        if (!ErpPermissions.IsKnown(permission))
            throw new InventoryOpeningBatchException(503, InventoryOpeningCodesV1.PermissionUnregistered);
        var companyId = companyContext.CompanyId;
        var actorId = currentUser.UserId;
        var granted = await authority.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
        if (!granted.IsGranted || !granted.IsCompanyWide || !companyContext.IsResolved || companyContext.CompanyId != companyId
            || !string.Equals(currentUser.UserId, actorId, StringComparison.Ordinal))
            throw new InventoryOpeningBatchException(403, InventoryOpeningCodesV1.Forbidden);
        return new Scope(companyId, actorId, [.. granted.RoleCodes.Order(StringComparer.Ordinal)], permission);
    }

    private async Task RequireStillAsync(Scope scope, CancellationToken cancellationToken)
    {
        var current = await RequireAsync(scope.Permission, cancellationToken);
        if (current.CompanyId != scope.CompanyId || !string.Equals(current.ActorId, scope.ActorId, StringComparison.Ordinal))
            throw new InventoryOpeningBatchException(403, InventoryOpeningCodesV1.Forbidden);
    }

    private static string TrimmedName(string? fileName) => (fileName ?? "").Trim();

    private sealed record Scope(Guid CompanyId, string ActorId, IReadOnlyCollection<string> RoleCodes, string Permission);

    private sealed record ParsedLine(int LineNumber, string SourceSystem, string SourceId, string LocationCode, string LabelCode,
        string ProductCode, string? MikroStockCode, string? HeatNumber, string? CoilNumber, decimal? QuantityKg, int? PieceCount,
        bool TheoreticalWeight, string? OwnerPartyCode, string? Note, int CostClass = InventoryCostClasses.NotChosen);

    private sealed record Analysis(Guid BatchId, InventoryOpeningBatchPreviewV1 Preview, IReadOnlyList<InventoryOpeningBatchLineRow> Lines,
        decimal TotalKg);
}
