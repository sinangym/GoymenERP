using System.Security.Cryptography;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Idempotency.Domain.Executions;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence;

/// <summary>
/// W5-MIGRASYON/CUTOVER P2-c (YOL-D51, YOL-D54, YOL-D55, YOL-D61, DEC-MIG-001, KIM-D60–D62, KIM-D65): the Cari opening
/// file as a hash-bound batch.
/// <list type="bullet">
/// <item><b>Preview</b> (<c>counterparty.parties.create</c> + <c>counterparty.parties.read</c>): parses the
/// <c>counterparties</c> template exactly and plans one Cari per tax number group (KIM-D61): a line without a tax number
/// opens a new card; lines sharing a tax number are one card whose roles merge and whose later addresses become delivery
/// addresses; a tax number registered on one active card links that card to this company, or maps the source records
/// to its existing account (missing roles added, none removed). A passive or merged card, several active cards, a card
/// the reader cannot see, a placeholder tax number (KIM-D65), a taken integration code (KIM-D60) and a source record
/// already loaded (DEC-MIG-001) are line issues; name, kind and tax office differences are warnings. It writes nothing.</item>
/// <item><b>Submit</b> (same permissions): repeats the preview on the same bytes; only an issue-free file whose hash the
/// preparer saw is stored with its plan, every created identity derived from the batch and group.</item>
/// <item><b>Decide</b> (<c>counterparty.opening-batches.approve</c> + <c>counterparty.parties.read</c>): a different
/// person approves or rejects the whole batch at the version and hash they saw. Before an approval the stored plan is
/// re-checked (409 <c>counterparty_opening_batch_stale</c> with the lines; nothing changes). Approval then applies
/// <see cref="CounterpartyOpeningBatchFormatV1.MaximumGroupsPerApply"/> groups per call, each in its own transaction
/// with its source records; a refusal is kept on the batch and answered 409
/// <c>counterparty_opening_batch_apply_refused</c>; any approver but the submitter continues it at the approved version
/// or excludes the blocked lines with a reason (YOL-D61). A rejection releases the lines.</item>
/// </list>
/// </summary>
internal sealed partial class CounterpartyOpeningBatchService(
    CounterpartyDbContext dbContext,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IErpAuthorizationService authorizationService,
    IErpAuthorityRevalidationService authority,
    IAuditEventCollector auditEvents,
    TimeProvider timeProvider) : ICounterpartyOpeningBatchServiceV1
{
    internal const string SubmitCommand = "counterparty.opening-batch.submit.v1";
    internal const string DecideCommand = "counterparty.opening-batch.decide.v1";
    internal const string ExcludeCommand = "counterparty.opening-batch.exclude-lines.v1";
    private const string BatchEntityType = "Counterparty.OpeningBatch";
    private const int CommandSchemaVersion = 1;
    private const int ReasonMaximumLength = 1000;
    private const int StatusSubmitted = 1, StatusApproved = 2, StatusRejected = 3;
    private const int ActionCreate = 1, ActionLink = 2, ActionMap = 3;

    private static readonly string[] PreparePermissions =
        [ErpPermissions.CounterpartyPartiesCreate, ErpPermissions.CounterpartyPartiesRead];

    private static readonly string[] ApprovePermissions =
        [ErpPermissions.CounterpartyOpeningBatchesApprove, ErpPermissions.CounterpartyPartiesRead];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<CounterpartyOpeningBatchPreviewV1> PreviewAsync(string fileName, byte[] content,
        CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(PreparePermissions, cancellationToken);
        return (await AnalyzeAsync(scope, fileName, content, submissionKey: null, cancellationToken)).Preview;
    }

    public async Task<CounterpartyOpeningBatchSubmitResultV1> SubmitAsync(string fileName, byte[] content,
        string expectedContentSha256, CounterpartyCommandMetadata metadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        var scope = await RequireAsync(PreparePermissions, cancellationToken);
        RequireMetadata(metadata, scope);
        // Each submission is its own batch (the same file may come back after a rejection); its key's replay keeps the id
        // and answers before any validation (ADR-011), so the lines the first answer holds never refuse their own replay.
        var submissionKey = metadata.IdempotencyKey.Trim();
        var contentSha = Convert.ToHexStringLower(SHA256.HashData(content));
        var batchId = Derive(scope.CompanyId, "batch", $"{contentSha}\n{submissionKey}");
        var keyHash = IdempotencyHash.ComputeKey(submissionKey);
        var payloadHash = IdempotencyHash.ComputePayload(new SubmitFingerprint(batchId, contentSha, TrimmedName(fileName)));
        if (await FindReplayAsync(SubmitCommand, keyHash, payloadHash, scope, cancellationToken) is { } replay)
            return new(replay.View, true, replay.OriginalCorrelationId);
        var analysis = await AnalyzeAsync(scope, fileName, content, submissionKey, cancellationToken);
        if (!string.Equals(analysis.Preview.ContentSha256, expectedContentSha256, StringComparison.Ordinal))
            throw new CounterpartyOpeningBatchException(409, CounterpartyOpeningBatchCodesV1.HashMismatch);
        if (analysis.Preview.Issues.Count > 0)
            throw new CounterpartyOpeningBatchException(422, CounterpartyOpeningBatchCodesV1.HasIssues, analysis.Preview.Issues);
        if (await dbContext.OpeningBatches.AsNoTracking().AnyAsync(row => row.Id == batchId, cancellationToken))
        {
            await RequireStillAsync(scope, cancellationToken);
            throw new CounterpartyOpeningBatchException(409, CounterpartyOpeningBatchCodesV1.SourceAlreadyLoaded);
        }

        dbContext.ChangeTracker.Clear();
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var preview = analysis.Preview;
            var row = new CounterpartyOpeningBatchRow
            {
                CompanyId = scope.CompanyId, Id = batchId, Status = StatusSubmitted, FileName = preview.FileName,
                ContentSha256 = preview.ContentSha256, LineCount = preview.LineCount, GroupCount = preview.GroupCount,
                CreateCount = preview.CreateCount, LinkCount = preview.LinkCount, MapCount = preview.MapCount,
                WarningCount = preview.Warnings.Count, SubmittedBy = scope.ActorId, SubmittedAtUtc = timeProvider.GetUtcNow(),
                Version = 1, CorrelationId = metadata.CorrelationId.Trim(),
            };
            dbContext.OpeningBatches.Add(row);
            foreach (var line in analysis.Lines) dbContext.OpeningBatchLines.Add(line);
            var view = View(row, appliedLines: 0, excludedLines: 0);
            dbContext.CommandExecutions.Add(CommandRow(SubmitCommand, keyHash, payloadHash, metadata, scope, 201, view));
            Audit(scope, metadata, row.Id, "counterparty.opening-batch.submitted.v1", "Submit", null, 1, "{}",
                JsonSerializer.Serialize(view, Json),
                $"Cari açılış dosyası {row.FileName} ({row.LineCount} satır, {row.GroupCount} cari)");
            await dbContext.SaveChangesAsync(cancellationToken);
            await RequireStillAsync(scope, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new(view, false, null);
        }
        catch (DbUpdateException exception)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            dbContext.ChangeTracker.Clear();
            if (await FindReplayAsync(SubmitCommand, keyHash, payloadHash, scope, cancellationToken) is { } winner)
                return new(winner.View, true, winner.OriginalCorrelationId);
            throw new CounterpartyOpeningBatchException(409, CounterpartyOpeningBatchCodesV1.SourceAlreadyLoaded,
                innerException: exception);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task<CounterpartyOpeningBatchDecisionOutcomeV1> DecideAsync(Guid batchId,
        DecideCounterpartyOpeningBatchV1 request, CounterpartyCommandMetadata metadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireAsync(ApprovePermissions, cancellationToken);
        RequireMetadata(metadata, scope);
        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if ((!request.Approve && reason is null) || reason?.Length > ReasonMaximumLength)
            throw new CounterpartyOpeningBatchException(400, CounterpartyOpeningBatchCodesV1.ReasonRequired);
        var keyHash = IdempotencyHash.ComputeKey(metadata.IdempotencyKey.Trim());
        var payloadHash = IdempotencyHash.ComputePayload(new DecideFingerprint(batchId, request.Approve,
            request.ExpectedVersion, request.ContentSha256, reason));
        var replay = await FindReplayAsync(DecideCommand, keyHash, payloadHash, scope, cancellationToken);
        CounterpartyOpeningBatchViewV1 decided;
        if (replay is not null)
        {
            decided = replay.View;
        }
        else
        {
            if (request.Approve && await dbContext.OpeningBatches.AsNoTracking()
                    .SingleOrDefaultAsync(row => row.Id == batchId, cancellationToken) is { Status: StatusSubmitted })
            {
                var stale = await InspectAsync(scope, await LinesAsync(batchId, pendingOnly: true, cancellationToken),
                    cancellationToken);
                // A concurrent approval may have applied the batch meanwhile (its accounts then exist): that is a decided
                // batch, answered by the store below (version conflict), not a stale file.
                if (stale.Count > 0 && (await dbContext.OpeningBatches.AsNoTracking()
                        .SingleOrDefaultAsync(row => row.Id == batchId, cancellationToken))?.Status == StatusSubmitted)
                    throw new CounterpartyOpeningBatchException(409, CounterpartyOpeningBatchCodesV1.Stale,
                        [.. stale.Select(issue => new CounterpartyOpeningBatchIssueV1(issue.LineNumber, issue.Field, issue.Code))]);
            }

            decided = await StoreDecisionAsync(batchId, request, reason, keyHash, payloadHash, metadata, scope,
                cancellationToken);
        }

        if (decided.Status != CounterpartyOpeningBatchStatusesV1.Approved)
            return new(new(decided, 0, 0), replay is not null, replay?.OriginalCorrelationId);
        await ApplyAsync(batchId, metadata, scope, cancellationToken);
        var current = await ReadViewAsync(batchId, cancellationToken)
            ?? throw new CounterpartyOpeningBatchException(404, CounterpartyOpeningBatchCodesV1.NotFound);
        await RequireStillAsync(scope, cancellationToken);
        return new(new(current, current.AppliedLines, current.LineCount - current.ExcludedLines), replay is not null,
            replay?.OriginalCorrelationId);
    }

    public async Task<CounterpartyOpeningBatchViewV1> ReadAsync(Guid batchId, bool forDecision,
        CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(forDecision ? ApprovePermissions : PreparePermissions, cancellationToken);
        var view = await ReadViewAsync(batchId, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        return view ?? throw new CounterpartyOpeningBatchException(404, CounterpartyOpeningBatchCodesV1.NotFound);
    }

    public async Task<CounterpartyOpeningBatchLinesV1> ReadLinesAsync(Guid batchId, bool forDecision, int offset, int limit,
        CancellationToken cancellationToken)
    {
        if (offset < 0 || limit is < 1 or > CounterpartyOpeningBatchFormatV1.MaximumLinesPerPage)
            throw new CounterpartyOpeningBatchException(400, CounterpartyOpeningBatchCodesV1.PageInvalid);
        var scope = await RequireAsync(forDecision ? ApprovePermissions : PreparePermissions, cancellationToken);
        var batch = await dbContext.OpeningBatches.AsNoTracking().SingleOrDefaultAsync(row => row.Id == batchId,
            cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        if (batch is null) throw new CounterpartyOpeningBatchException(404, CounterpartyOpeningBatchCodesV1.NotFound);
        var lines = await dbContext.OpeningBatchLines.AsNoTracking().Where(line => line.BatchId == batchId)
            .OrderBy(line => line.LineNumber).Skip(offset).Take(limit).ToListAsync(cancellationToken);
        var numbers = lines.Select(line => line.LineNumber).ToArray();
        var mapped = (await dbContext.PartySourceIdentities.AsNoTracking()
            .Where(source => source.BatchId == batchId && numbers.Contains(source.LineNumber))
            .Select(source => source.LineNumber).ToListAsync(cancellationToken)).ToHashSet();
        var partyIds = lines.Select(line => line.PartyId).Distinct().ToArray();
        var visible = await VisiblePartyIdsAsync(scope, partyIds, cancellationToken);
        var codes = (await dbContext.Parties.AsNoTracking().Where(party => partyIds.Contains(party.Id))
                .Select(party => new { party.Id, party.Code }).ToListAsync(cancellationToken))
            .ToDictionary(party => party.Id, party => party.Code.Value);
        await RequireStillAsync(scope, cancellationToken);
        return new(batchId, batch.Version, batch.LineCount, offset, [.. lines.Select(line => new CounterpartyOpeningBatchLineV1(
            line.LineNumber, line.SourceSystem, line.SourceId, line.IntegrationCode, KindName(line.PartyKind), line.LegalName,
            line.TaxIdentityNumber, line.ForeignTaxCountryCode, RoleNames(line.Roles), ActionName(line.Action),
            visible.Contains(line.PartyId) && codes.TryGetValue(line.PartyId, out var code) ? code : null,
            mapped.Contains(line.LineNumber) ? CounterpartyOpeningBatchLineStatesV1.Applied
                : line.Released ? CounterpartyOpeningBatchLineStatesV1.Excluded : CounterpartyOpeningBatchLineStatesV1.Pending,
            SplitWarnings(line.Warnings)))]);
    }

    public async Task<CounterpartyOpeningBatchQueueV1> ListForDecisionAsync(CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(ApprovePermissions, cancellationToken);
        var rows = await dbContext.OpeningBatches.AsNoTracking()
            .Where(batch => batch.Status == StatusSubmitted || batch.Status == StatusApproved)
            .OrderByDescending(batch => batch.SubmittedAtUtc).ThenBy(batch => batch.Id).ToListAsync(cancellationToken);
        var open = new List<CounterpartyOpeningBatchViewV1>();
        foreach (var row in rows)
        {
            var (applied, excluded) = await ProgressAsync(row, cancellationToken);
            if (row.Status == StatusApproved && applied + excluded >= row.LineCount) continue;
            open.Add(View(row, applied, excluded));
            if (open.Count == CounterpartyOpeningBatchQueueV1.MaximumItems) break;
        }

        await RequireStillAsync(scope, cancellationToken);
        return new(open);
    }

    /// <summary>
    /// YOL-D55/YOL-D61: the pending lines of an approved batch whose application has not completed, each with what blocks
    /// its group now. Any other batch is <see cref="CounterpartyOpeningBatchCodesV1.NotIncomplete"/>.
    /// </summary>
    public async Task<CounterpartyOpeningBatchPendingLinesV1> ReadPendingLinesAsync(Guid batchId,
        CancellationToken cancellationToken)
    {
        var scope = await RequireAsync(ApprovePermissions, cancellationToken);
        var view = await ReadViewAsync(batchId, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        if (view is null) throw new CounterpartyOpeningBatchException(404, CounterpartyOpeningBatchCodesV1.NotFound);
        if (view.Status != CounterpartyOpeningBatchStatusesV1.Approved || view.AppliedLines + view.ExcludedLines >= view.LineCount)
            throw new CounterpartyOpeningBatchException(409, CounterpartyOpeningBatchCodesV1.NotIncomplete);
        var pending = await LinesAsync(batchId, pendingOnly: true, cancellationToken);
        var blocks = (await InspectAsync(scope, pending, cancellationToken)).ToLookup(block => block.LineNumber);
        await RequireStillAsync(scope, cancellationToken);
        return new(view.BatchId, view.Version, [.. pending.Select(line => new CounterpartyOpeningBatchPendingLineV1(
            line.LineNumber, line.SourceSystem, line.SourceId, line.LegalName, line.TaxIdentityNumber, ActionName(line.Action),
            [.. blocks[line.LineNumber].Select(block => new CounterpartyOpeningBatchLineBlockV1(block.Field, block.Code,
                block.PartyId, block.PartyCode))]))]);
    }

    /// <summary>
    /// YOL-D55/YOL-D61: an approver, never the submitter, excludes blocked pending lines of an approved, incomplete batch
    /// with a reason at the version and hash shown; the remaining groups are applied at once. A line is blocked when the
    /// pending lines' re-check (<see cref="ReadPendingLinesAsync"/>) names it now; a pending line nothing blocks is refused
    /// (<c>line_not_blocked</c>). The answer is the batch and its applied lines of the lines left to apply.
    /// </summary>
    public async Task<CounterpartyOpeningBatchDecisionOutcomeV1> ExcludeLinesAsync(Guid batchId,
        ExcludeCounterpartyOpeningBatchLinesV1 request, CounterpartyCommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireAsync(ApprovePermissions, cancellationToken);
        RequireMetadata(metadata, scope);
        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (reason is null || reason.Length > ReasonMaximumLength)
            throw new CounterpartyOpeningBatchException(400, CounterpartyOpeningBatchCodesV1.ReasonRequired);
        var lineNumbers = request.LineNumbers ?? [];
        if (lineNumbers.Count == 0 || lineNumbers.Distinct().Count() != lineNumbers.Count)
            throw new CounterpartyOpeningBatchException(400, CounterpartyOpeningBatchCodesV1.LinesRequired);
        var ordered = lineNumbers.Order().ToArray();
        var keyHash = IdempotencyHash.ComputeKey(metadata.IdempotencyKey.Trim());
        var payloadHash = IdempotencyHash.ComputePayload(new ExcludeFingerprint(batchId, request.ExpectedVersion,
            request.ContentSha256, ordered, reason));
        var replay = await FindReplayAsync(ExcludeCommand, keyHash, payloadHash, scope, cancellationToken);
        if (replay is null)
        {
            // The re-check before the transaction: the store refuses a named pending line outside this set.
            var blocked = new HashSet<int>();
            if (await dbContext.OpeningBatches.AsNoTracking().SingleOrDefaultAsync(row => row.Id == batchId, cancellationToken)
                is { Status: StatusApproved })
                blocked.UnionWith((await InspectAsync(scope, await LinesAsync(batchId, pendingOnly: true, cancellationToken),
                    cancellationToken)).Select(block => block.LineNumber));
            await RequireStillAsync(scope, cancellationToken);
            await StoreExclusionAsync(batchId, request, ordered, blocked, reason, keyHash, payloadHash, metadata, scope,
                cancellationToken);
        }
        await ApplyAsync(batchId, metadata, scope, cancellationToken);
        var current = await ReadViewAsync(batchId, cancellationToken)
            ?? throw new CounterpartyOpeningBatchException(404, CounterpartyOpeningBatchCodesV1.NotFound);
        await RequireStillAsync(scope, cancellationToken);
        return new(new(current, current.AppliedLines, current.LineCount - current.ExcludedLines), replay is not null,
            replay?.OriginalCorrelationId);
    }

    private async Task<CounterpartyOpeningBatchViewV1> StoreDecisionAsync(Guid batchId,
        DecideCounterpartyOpeningBatchV1 request, string? reason, string keyHash, string payloadHash,
        CounterpartyCommandMetadata metadata, Scope scope, CancellationToken cancellationToken)
    {
        dbContext.ChangeTracker.Clear();
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var row = await dbContext.OpeningBatches.SingleOrDefaultAsync(batch => batch.Id == batchId, cancellationToken)
                ?? throw new CounterpartyOpeningBatchException(404, CounterpartyOpeningBatchCodesV1.NotFound);
            // An approved batch whose application has not completed is continued by an approve decision at its version.
            var continues = row.Status == StatusApproved && request.Approve;
            if (row.Status != StatusSubmitted && !continues)
                throw new CounterpartyOpeningBatchException(409, CounterpartyOpeningBatchCodesV1.AlreadyDecided);
            if (row.Version != request.ExpectedVersion)
                throw new CounterpartyOpeningBatchException(409, CounterpartyOpeningBatchCodesV1.VersionConflict);
            if (!string.Equals(row.ContentSha256, request.ContentSha256, StringComparison.Ordinal))
                throw new CounterpartyOpeningBatchException(409, CounterpartyOpeningBatchCodesV1.HashMismatch);
            // YOL-D51 / FNS-D23: the preparer never decides their own file (the schema enforces it too).
            if (string.Equals(row.SubmittedBy, scope.ActorId, StringComparison.Ordinal))
                throw new CounterpartyOpeningBatchException(409, CounterpartyOpeningBatchCodesV1.SelfDecision);
            var (appliedBefore, excludedBefore) = await ProgressAsync(row, cancellationToken);
            var before = JsonSerializer.Serialize(View(row, appliedBefore, excludedBefore), Json);
            CounterpartyOpeningBatchViewV1 view;
            if (continues)
            {
                // No state change: the key is recorded so its replay continues the same application, and the audit names
                // who continued it.
                view = View(row, appliedBefore, excludedBefore);
                Audit(scope, metadata, row.Id, "counterparty.opening-batch.apply-continued.v1", "Approve", row.Version,
                    row.Version, before, before,
                    $"Cari açılış dosyasının uygulaması sürdürüldü ({appliedBefore}/{row.LineCount - excludedBefore} satır)");
            }
            else
            {
                row.Status = request.Approve ? StatusApproved : StatusRejected;
                row.DecidedBy = scope.ActorId;
                row.DecidedAtUtc = timeProvider.GetUtcNow();
                row.DecisionReason = reason;
                row.Version = checked(row.Version + 1);
                if (!request.Approve)
                {
                    // Design "Ortak akış" step 2: the rejected file's lines release their source records.
                    foreach (var line in await dbContext.OpeningBatchLines.Where(line => line.BatchId == batchId)
                                 .ToListAsync(cancellationToken))
                        line.Released = true;
                }

                view = View(row, 0, 0);
                Audit(scope, metadata, row.Id,
                    request.Approve ? "counterparty.opening-batch.approved.v1" : "counterparty.opening-batch.rejected.v1",
                    request.Approve ? "Approve" : "Reject", request.ExpectedVersion, row.Version, before,
                    JsonSerializer.Serialize(view, Json),
                    reason ?? $"Cari açılış dosyası onaylandı ({row.LineCount} satır, {row.GroupCount} cari)");
            }

            dbContext.CommandExecutions.Add(CommandRow(DecideCommand, keyHash, payloadHash, metadata, scope, 200, view));
            await dbContext.SaveChangesAsync(cancellationToken);
            await RequireStillAsync(scope, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            return view;
        }
        catch (DbUpdateException exception)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            dbContext.ChangeTracker.Clear();
            if (await FindReplayAsync(DecideCommand, keyHash, payloadHash, scope, cancellationToken) is { } winner)
                return winner.View;
            throw new CounterpartyOpeningBatchException(409, CounterpartyOpeningBatchCodesV1.VersionConflict,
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
    /// The exclusion's one transaction. The batch row is written first (its version moves), so the exclusion holds the
    /// batch's lock before it reads which lines are pending: a group being applied at that moment (its serializable
    /// transaction holds the batch row it read) commits first and its lines read as applied, and a group starting after it
    /// waits and then reads the released lines. Only named pending lines in <paramref name="blocked"/> are released.
    /// </summary>
    private async Task StoreExclusionAsync(Guid batchId, ExcludeCounterpartyOpeningBatchLinesV1 request,
        IReadOnlyList<int> ordered, IReadOnlySet<int> blocked, string reason, string keyHash, string payloadHash,
        CounterpartyCommandMetadata metadata, Scope scope, CancellationToken cancellationToken)
    {
        dbContext.ChangeTracker.Clear();
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var row = await dbContext.OpeningBatches.SingleOrDefaultAsync(batch => batch.Id == batchId, cancellationToken)
                ?? throw new CounterpartyOpeningBatchException(404, CounterpartyOpeningBatchCodesV1.NotFound);
            if (row.Status != StatusApproved)
                throw new CounterpartyOpeningBatchException(409, CounterpartyOpeningBatchCodesV1.NotIncomplete);
            if (row.Version != request.ExpectedVersion)
                throw new CounterpartyOpeningBatchException(409, CounterpartyOpeningBatchCodesV1.VersionConflict);
            if (!string.Equals(row.ContentSha256, request.ContentSha256, StringComparison.Ordinal))
                throw new CounterpartyOpeningBatchException(409, CounterpartyOpeningBatchCodesV1.HashMismatch);
            // FNS-D23: the preparer never decides what their own file records.
            if (string.Equals(row.SubmittedBy, scope.ActorId, StringComparison.Ordinal))
                throw new CounterpartyOpeningBatchException(409, CounterpartyOpeningBatchCodesV1.SelfDecision);
            // The batch's lock first: every read below starts after it and sees each group of this batch committed before.
            row.Version = checked(row.Version + 1);
            await dbContext.SaveChangesAsync(cancellationToken);
            var (appliedBefore, excludedBefore) = await ProgressAsync(row, cancellationToken);
            if (appliedBefore + excludedBefore >= row.LineCount)
                throw new CounterpartyOpeningBatchException(409, CounterpartyOpeningBatchCodesV1.NotIncomplete);
            var pending = await dbContext.OpeningBatchLines
                .Where(line => line.BatchId == batchId && !line.Released && !dbContext.PartySourceIdentities.Any(
                    source => source.BatchId == batchId && source.LineNumber == line.LineNumber))
                .ToDictionaryAsync(line => line.LineNumber, cancellationToken);
            var invalid = ordered
                .Select(number => (number, code: !pending.ContainsKey(number) ? CounterpartyOpeningBatchCodesV1.LineNotPending
                    : !blocked.Contains(number) ? CounterpartyOpeningBatchCodesV1.LineNotBlocked : null))
                .Where(item => item.code is not null).ToArray();
            if (invalid.Length > 0)
                throw new CounterpartyOpeningBatchException(422, CounterpartyOpeningBatchCodesV1.LinesInvalid,
                    [.. invalid.Select(item => new CounterpartyOpeningBatchIssueV1(item.number, "lineNumbers", item.code!))]);
            var before = JsonSerializer.Serialize(View(row, appliedBefore, excludedBefore) with { Version = request.ExpectedVersion }, Json);
            foreach (var number in ordered) pending[number].Released = true;
            var view = View(row, appliedBefore, excludedBefore + ordered.Count);
            dbContext.CommandExecutions.Add(CommandRow(ExcludeCommand, keyHash, payloadHash, metadata, scope, 200, view));
            var text = $"Cari açılış dosyasından {ordered.Count} satır çıkarıldı ({string.Join(", ", ordered)}): {reason}";
            Audit(scope, metadata, row.Id, "counterparty.opening-batch.lines-excluded.v1", "Exclude", request.ExpectedVersion,
                row.Version, before, JsonSerializer.Serialize(view, Json),
                text.Length <= ReasonMaximumLength ? text : text[..ReasonMaximumLength]);
            await dbContext.SaveChangesAsync(cancellationToken);
            await RequireStillAsync(scope, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
        }
        catch (DbUpdateException exception)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            dbContext.ChangeTracker.Clear();
            if (await FindReplayAsync(ExcludeCommand, keyHash, payloadHash, scope, cancellationToken) is not null) return;
            throw new CounterpartyOpeningBatchException(409, CounterpartyOpeningBatchCodesV1.VersionConflict,
                innerException: exception);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<CounterpartyOpeningBatchViewV1?> ReadViewAsync(Guid batchId, CancellationToken cancellationToken)
    {
        var row = await dbContext.OpeningBatches.AsNoTracking().SingleOrDefaultAsync(batch => batch.Id == batchId,
            cancellationToken);
        if (row is null) return null;
        var (applied, excluded) = await ProgressAsync(row, cancellationToken);
        return View(row, applied, excluded);
    }

    /// <summary>
    /// The batch's progress, derived and never stored: the lines whose source record is mapped and, for an approved batch,
    /// the excluded lines.
    /// </summary>
    private async Task<(int Applied, int Excluded)> ProgressAsync(CounterpartyOpeningBatchRow row,
        CancellationToken cancellationToken)
    {
        var applied = await dbContext.PartySourceIdentities.AsNoTracking().CountAsync(source => source.BatchId == row.Id,
            cancellationToken);
        var excluded = row.Status != StatusApproved ? 0 : await dbContext.OpeningBatchLines.AsNoTracking()
            .CountAsync(line => line.BatchId == row.Id && line.Released, cancellationToken);
        return (applied, excluded);
    }

    private async Task<IReadOnlyList<CounterpartyOpeningBatchLineRow>> LinesAsync(Guid batchId, bool pendingOnly,
        CancellationToken cancellationToken) =>
        await dbContext.OpeningBatchLines.AsNoTracking()
            .Where(line => line.BatchId == batchId && (!pendingOnly || (!line.Released && !dbContext.PartySourceIdentities.Any(
                source => source.BatchId == batchId && source.LineNumber == line.LineNumber))))
            .OrderBy(line => line.LineNumber).ToListAsync(cancellationToken);

    private async Task<StoredAnswer?> FindReplayAsync(string command, string keyHash, string payloadHash, Scope scope,
        CancellationToken cancellationToken)
    {
        var stored = await dbContext.CommandExecutions.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == command && row.IdempotencyKeyHash == keyHash, cancellationToken);
        await RequireStillAsync(scope, cancellationToken);
        if (stored is null) return null;
        if (!string.Equals(stored.RequestHash, payloadHash, StringComparison.Ordinal)
            || !string.Equals(stored.ActorId, scope.ActorId, StringComparison.Ordinal))
            throw new CounterpartyOpeningBatchException(409, CounterpartyOpeningBatchCodesV1.IdempotencyConflict);
        var view = JsonSerializer.Deserialize<CounterpartyOpeningBatchViewV1>(stored.ResponseJson, Json)
            ?? throw new InvalidOperationException("Cari açılış partisi komut kaydı okunamadı.");
        return new(view, stored.OriginalCorrelationId);
    }

    private CommandExecution CommandRow(string command, string keyHash, string payloadHash, CounterpartyCommandMetadata metadata,
        Scope scope, int status, CounterpartyOpeningBatchViewV1 view) =>
        CommandExecution.Complete(new CommandExecutionData(Guid.NewGuid(), scope.CompanyId, command, keyHash, payloadHash,
            scope.ActorId, view.Status, status, JsonSerializer.Serialize(view, Json), metadata.CorrelationId.Trim(),
            timeProvider.GetUtcNow(), CommandSchemaVersion));

    private void Audit(Scope scope, CounterpartyCommandMetadata metadata, Guid entityId, string eventType, string operation,
        long? versionBefore, long? versionAfter, string before, string after, string reason, string entityType = BatchEntityType,
        string? permission = null) =>
        auditEvents.Enqueue(new AuditEventDraft(scope.CompanyId, eventType, entityType, entityId.ToString("D"), operation,
            versionBefore, versionAfter, AuditActorTypes.User, scope.ActorId, permission ?? scope.Permission, scope.RoleCodes,
            before, after, reason, null, AuditAiInvolvement.None, null, metadata.SourceChannel, metadata.ClientIpAddress,
            metadata.UserAgent, metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));

    private static CounterpartyOpeningBatchViewV1 View(CounterpartyOpeningBatchRow row, int appliedLines, int excludedLines) =>
        new(row.Id, row.Status switch
            {
                StatusSubmitted => CounterpartyOpeningBatchStatusesV1.Submitted,
                StatusApproved => CounterpartyOpeningBatchStatusesV1.Approved,
                StatusRejected => CounterpartyOpeningBatchStatusesV1.Rejected,
                _ => throw new InvalidOperationException("Bilinmeyen Cari açılış partisi durumu."),
            },
            row.FileName, row.ContentSha256, row.LineCount, row.GroupCount, row.CreateCount, row.LinkCount, row.MapCount,
            row.WarningCount, row.SubmittedBy, row.SubmittedAtUtc, row.DecidedBy, row.DecidedAtUtc, row.DecisionReason,
            row.Version, appliedLines, excludedLines, row.ApplyFailureCode);

    private async Task<Scope> RequireAsync(IReadOnlyList<string> permissions, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(currentUser.UserId))
            throw new CounterpartyOpeningBatchException(401, CounterpartyOpeningBatchCodesV1.Unauthenticated);
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty
            || !currentUser.CanAccessCompany(companyContext.CompanyId))
            throw new CounterpartyOpeningBatchException(403, CounterpartyOpeningBatchCodesV1.Forbidden);
        if (permissions.Any(permission => !ErpPermissions.IsKnown(permission)))
            throw new CounterpartyOpeningBatchException(503, CounterpartyOpeningBatchCodesV1.PermissionUnregistered);
        var companyId = companyContext.CompanyId;
        var actorId = currentUser.UserId;
        IReadOnlyCollection<string>? roles = null;
        foreach (var permission in permissions)
        {
            var granted = await authority.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
            if (!granted.IsGranted || !granted.IsCompanyWide || !companyContext.IsResolved
                || companyContext.CompanyId != companyId || !string.Equals(currentUser.UserId, actorId, StringComparison.Ordinal))
                throw new CounterpartyOpeningBatchException(403, CounterpartyOpeningBatchCodesV1.Forbidden);
            roles ??= [.. granted.RoleCodes.Order(StringComparer.Ordinal)];
        }

        return new Scope(companyId, actorId.Trim(), roles ?? [], permissions);
    }

    private async Task RequireStillAsync(Scope scope, CancellationToken cancellationToken)
    {
        var current = await RequireAsync(scope.Permissions, cancellationToken);
        if (current.CompanyId != scope.CompanyId || !string.Equals(current.ActorId, scope.ActorId, StringComparison.Ordinal))
            throw new CounterpartyOpeningBatchException(403, CounterpartyOpeningBatchCodesV1.Forbidden);
    }

    private static void RequireMetadata(CounterpartyCommandMetadata metadata, Scope scope)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        if (metadata.CompanyId != scope.CompanyId || !string.Equals(metadata.ActorId?.Trim(), scope.ActorId, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(metadata.IdempotencyKey) || string.IsNullOrWhiteSpace(metadata.CorrelationId))
            throw new CounterpartyOpeningBatchException(403, CounterpartyOpeningBatchCodesV1.Forbidden);
    }

    private static string TrimmedName(string? fileName) => (fileName ?? "").Trim();

    private sealed record Scope(Guid CompanyId, string ActorId, IReadOnlyCollection<string> RoleCodes,
        IReadOnlyList<string> Permissions)
    {
        public string Permission => Permissions[0];
    }

    private sealed record StoredAnswer(CounterpartyOpeningBatchViewV1 View, string? OriginalCorrelationId);

    private sealed record SubmitFingerprint(Guid BatchId, string ContentSha256, string FileName);

    private sealed record DecideFingerprint(Guid BatchId, bool Approve, long ExpectedVersion, string ContentSha256,
        string? Reason);

    private sealed record ExcludeFingerprint(Guid BatchId, long ExpectedVersion, string ContentSha256,
        IReadOnlyList<int> Lines, string Reason);
}
