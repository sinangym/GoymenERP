using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// Admits approved official invoice-installment facts as Finance-owned open items. It has no host
/// registration by design: the real approved-file adapter and authority mapping are still absent.
/// </summary>
public sealed class FinanceOpenItemSourceAdmissionService(
    FinanceDbContext dbContext,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IFinanceOpenItemSourceAuthority authority,
    IApprovedFinanceOpenItemSourcePort sourcePort,
    IFinancePartyAccountPort parties,
    IAuditEventCollector auditEvents,
    FinanceAuditEnvelope envelope,
    TimeProvider timeProvider,
    IFinanceSalesInvoiceIdentityReadPortV1? salesIdentities = null,
    IFinanceOpeningCutoffDateReadPortV1? openingCutoff = null) : IFinanceOpenItemSourceAdmissionService
{
    internal const string CommandName = "finance.open-item-source.admit.v1";
    private const int IdentityMaximumLength = 128;
    private const string EntityType = "Finance.OpenItemSourceBatch";
    internal const string SourceDifferenceEventType = "finance.official-invoice.source-difference.v1";
    private const string OfficialSalesInvoiceEntityType = "Finance.OfficialSalesInvoice";
    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();

    public async Task<FinanceOpenItemAdmissionResult> AdmitAsync(
        FinanceContext context,
        CommandMetadata metadata,
        FinanceOpenItemSourceReference source,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(source);
        if (!ValidRequestIdentity(context, metadata))
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                new ValidationIssue("request", "identity_required"));
        }
        if (await FenceAsync(context, source.BatchId, cancellationToken) is { } startRefusal)
        {
            return startRefusal;
        }
        var referenceIssues = FinanceOpenItemSourcePolicy.ValidateReference(source);
        if (referenceIssues.Count > 0)
        {
            return Refused(context, CommandOutcome.ValidationFailed, [.. referenceIssues]);
        }

        var payloadHash = PayloadHash(source);
        if (await PriorAsync(context, metadata, source, payloadHash, cancellationToken) is { } prior)
        {
            return prior;
        }

        var sourceRead = await sourcePort.GetApprovedAsync(context, source, cancellationToken);
        if (await FenceAsync(context, source.BatchId, cancellationToken) is { } sourceFence)
        {
            return sourceFence;
        }
        if (sourceRead.Outcome != ReadOutcome.Found || sourceRead.Resource is null)
        {
            return sourceRead.Outcome switch
            {
                ReadOutcome.Denied => Refused(context, CommandOutcome.Denied),
                ReadOutcome.Unavailable => Refused(context, CommandOutcome.Unavailable,
                    new ValidationIssue("source", "finance_open_item_source_unavailable")),
                _ => Refused(context, CommandOutcome.ValidationFailed,
                    new ValidationIssue("source", "finance_open_item_source_not_found")),
            };
        }

        var batch = sourceRead.Resource;
        var batchIssues = FinanceOpenItemSourcePolicy.ValidateBatch(context, source, batch);
        if (batchIssues.Count > 0)
        {
            return Refused(context, CommandOutcome.ValidationFailed, [.. batchIssues]);
        }

        foreach (var row in batch.Rows)
        {
            var partyRead = await parties.GetAuthorizedAsync(
                context, row.PartyId, row.CompanyAccountId, cancellationToken);
            if (await FenceAsync(context, source.BatchId, cancellationToken) is { } partyFence)
            {
                return partyFence;
            }
            if (partyRead.Outcome != ReadOutcome.Found || partyRead.Resource is not { } party)
            {
                return partyRead.Outcome switch
                {
                    ReadOutcome.Denied => Refused(context, CommandOutcome.Denied),
                    ReadOutcome.Unavailable => Refused(context, CommandOutcome.Unavailable,
                        new ValidationIssue("companyAccountId", "party_account_unavailable")),
                    _ => Refused(context, CommandOutcome.ValidationFailed,
                        new ValidationIssue("companyAccountId", "party_account_not_found")),
                };
            }
            if (party.CompanyId != context.CompanyId || party.PartyId != row.PartyId
                || party.CompanyAccountId != row.CompanyAccountId || !party.IsActive || !party.IsPartyActive)
            {
                return Refused(context, CommandOutcome.ValidationFailed,
                    new ValidationIssue("companyAccountId", "party_account_ineligible"));
            }
        }

        var sourceIds = batch.Rows.Select(row => row.SourceDocumentId).Distinct().ToArray();
        var existing = await dbContext.OpenItems
            .Where(row => row.SourceKind == FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment
                && sourceIds.Contains(row.SourceId))
            .ToListAsync(cancellationToken);
        if (await FenceAsync(context, source.BatchId, cancellationToken) is { } existingFence)
        {
            return existingFence;
        }

        var reused = existing.Count > 0;
        if (reused && (existing.Count != batch.Rows.Count || batch.Rows.Any(row =>
                existing.SingleOrDefault(candidate => candidate.SourceId == row.SourceDocumentId
                    && candidate.SourceLineId == row.SourceInstallmentId) is not { } candidate
                || !FinanceOpenItemSourcePolicy.MatchesExisting(row, candidate))))
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                new ValidationIssue("sourceRowIdentity", "finance_open_item_source_identity_conflict"));
        }

        var now = timeProvider.GetUtcNow();
        var sourceDifferences = new List<FinanceOfficialInvoiceSourceComparison.Difference>();
        SourceFile? file = null;
        if (!reused)
        {
            (file, var fileRefusal) = await ReadFileAsync(context, batch, cancellationToken);
            fileRefusal ??= file is null ? null : await OpeningRefusalAsync(context, batch, file, cancellationToken);
            if (fileRefusal is not null)
            {
                return fileRefusal;
            }
            if (await ClaimOfficialIdentitiesAsync(context, batch, file?.Documents, now, sourceDifferences, cancellationToken)
                is { } claimRefusal)
            {
                dbContext.ChangeTracker.Clear();
                return claimRefusal;
            }
            var invoiceDates = file?.Documents?.ToDictionary(document => document.SourceDocumentId, document => document.InvoiceDate);
            foreach (var row in batch.Rows)
            {
                dbContext.OpenItems.Add(new FinanceOpenItemRow
                {
                    Id = row.OpenItemId,
                    CompanyId = context.CompanyId,
                    SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment,
                    // MOD-15: the direction is the source kind's (a sales installment → receivable), never caller-chosen.
                    Direction = FinanceOpenItemDirectionCodes.ForSourceKind(
                            FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment)
                        ?? throw new InvalidOperationException("Açık kalem kaynak türünün yönü tanımlı değil."),
                    SourceId = row.SourceDocumentId,
                    SourceLineId = row.SourceInstallmentId,
                    SourceVersion = row.SourceVersion,
                    SourceBatchId = batch.BatchId,
                    SourceBatchVersion = batch.BatchVersion,
                    SourceBatchChecksum = batch.BatchChecksum,
                    PartyId = row.PartyId,
                    CompanyAccountId = row.CompanyAccountId,
                    CurrencyId = row.CurrencyId,
                    OriginalAmountText = row.Amount,
                    OutstandingAmountText = row.Amount,
                    // YOL-D259: the file's invoice date; a source without a file has none and FinanceOpeningCutoffGuard refuses it.
                    EconomicDate = invoiceDates?.GetValueOrDefault(row.SourceDocumentId),
                    DueOn = row.DueOn,
                    Status = FinanceOpenItemStatuses.Open,
                    Version = 1,
                    CreatedBy = context.ActorId,
                    CreatedAtUtc = now,
                    UpdatedBy = context.ActorId,
                    UpdatedAtUtc = now,
                });
            }
        }

        var result = new FinanceOpenItemAdmissionResult(
            CommandOutcome.Succeeded, batch.Rows.Select(row => row.OpenItemId).ToArray(),
            reused, context.CorrelationId, []);
        var batchRow = new FinanceOpenItemSourceBatchRow
        {
            Id = batch.BatchId,
            CompanyId = context.CompanyId,
            SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment,
            SourceVersion = batch.BatchVersion,
            SourceChecksum = batch.BatchChecksum,
            IdempotencyKeyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey),
            PayloadHash = payloadHash,
            ActorId = context.ActorId,
            ResultJson = JsonSerializer.Serialize(result, Json),
            CorrelationId = context.CorrelationId,
            CausationId = context.CausationId,
            AdmittedAtUtc = now,
        };
        dbContext.OpenItemSourceBatches.Add(batchRow);
        Audit(context, metadata, batchRow, batch.Rows.Count, reused);
        foreach (var difference in sourceDifferences)
        {
            AuditSourceDifference(context, metadata, difference);
        }
        return await SaveAsync(context, metadata, source, payloadHash, batch, file, result, cancellationToken);
    }

    /// <summary>The uploaded file behind an approved batch; <see cref="Documents"/> is null when its template (v1) has none.</summary>
    private sealed record SourceFile(IReadOnlyList<FinanceOfficialSalesInvoiceImportDocumentV2>? Documents);

    /// <summary>The batch's stored file, or neither when the source is not a file; a refusal when its documents cannot be read back.</summary>
    private async Task<(SourceFile? File, FinanceOpenItemAdmissionResult? Refusal)> ReadFileAsync(FinanceContext context,
        ApprovedFinanceOpenItemSourceBatch batch, CancellationToken cancellationToken)
    {
        var upload = await dbContext.OfficialInvoiceImportBatches.AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == batch.BatchId, cancellationToken);
        if (await FenceAsync(context, batch.BatchId, cancellationToken) is { } fenced) return (null, fenced);
        if (upload is null) return (null, null);
        if (!FinanceOfficialSalesInvoiceImportTemplateV3.HasDocumentColumns(upload.TemplateVersion))
            return (new(null), null);
        return FinanceOfficialInvoiceIdentityClaimPolicy.ReadDocuments(context, upload, batch) is { } documents
            ? (new(documents), null)
            : (null, Refused(context, CommandOutcome.Unavailable,
                new ValidationIssue("source", FinanceOfficialSalesInvoiceImportCodesV2.DocumentsUnavailable)));
    }

    /// <summary>
    /// YOL-D259 / FNS-D293 for the file route, the same rule as <see cref="FinanceInvoiceOpenItemAdmissionService"/>: an invoice
    /// whose number is that of a live opening receivable line (company-wide, whatever the two dates are) or whose date is on or
    /// before the opening cut-off is refused, and with it the whole file (it is admitted all or nothing, as before). One issue
    /// per document, on its first row. The opening line itself is not returned: this result goes out over HTTP as it is, and the
    /// line's amounts have their own read permission; the refused row's number finds it. A v1 or v2 file has no invoice date
    /// and is refused as a whole. Called once before the save and again under the documents' locks; nothing is recorded, so
    /// each attempt is judged again.
    /// </summary>
    private async Task<FinanceOpenItemAdmissionResult?> OpeningRefusalAsync(FinanceContext context,
        ApprovedFinanceOpenItemSourceBatch batch, SourceFile file, CancellationToken cancellationToken)
    {
        FinanceOpeningCutoffDateAnswerV1? answer;
        try
        {
            answer = openingCutoff is null ? UnavailableFinanceOpeningCutoffDateReadPort.Unavailable
                : await openingCutoff.ReadAsync(context.CompanyId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            answer = null;
        }
        if (await FenceAsync(context, batch.BatchId, cancellationToken) is { } fenced) return fenced;
        if (answer is { Status: FinanceOpeningCutoffDateStatusV1.NotConfigured })
            return Refused(context, CommandOutcome.ValidationFailed,
                new ValidationIssue("source", FinanceInvoiceOpenItemAdmissionService.OpeningCutoffNotConfiguredCode));
        if (answer is not { Status: FinanceOpeningCutoffDateStatusV1.Found, CutoffDate: { } cutoff })
            return Refused(context, CommandOutcome.Unavailable,
                new ValidationIssue("source", FinanceInvoiceOpenItemAdmissionService.OpeningCutoffUnavailableCode));
        if (file.Documents is not { } documents || documents.Any(document => document.InvoiceDate is null))
            return Refused(context, CommandOutcome.ValidationFailed,
                new ValidationIssue("source", FinanceOfficialSalesInvoiceImportCodesV2.InvoiceDateMissingUseV3));

        var opening = (await dbContext.OpenItemOpeningBatchLines.AsNoTracking()
                .Where(line => line.CompanyId == context.CompanyId && !line.Released
                    && line.OpenItemSourceKind == FinanceOpenItemSourceKinds.OpeningReceivableInvoice)
                .Select(line => new { line.PartyId, line.DocumentNumber })
                .ToListAsync(cancellationToken))
            .Select(line => FinanceInvoiceDocumentIdentity.Of(context.CompanyId, receivable: true, line.PartyId, line.DocumentNumber))
            .OfType<FinanceInvoiceDocumentIdentity>().ToHashSet();
        if (await FenceAsync(context, batch.BatchId, cancellationToken) is { } afterLines) return afterLines;

        var firstRows = new Dictionary<Guid, int>();
        for (var index = 0; index < batch.Rows.Count; index++) firstRows.TryAdd(batch.Rows[index].SourceDocumentId, index);
        var issues = new List<ValidationIssue>();
        foreach (var document in documents)
        {
            var field = $"rows[{firstRows[document.SourceDocumentId]}]";
            if (Identity(context, document) is { } identity && opening.Contains(identity))
            {
                issues.Add(new ValidationIssue(field + ".officialNo", FinanceInvoiceOpenItemAdmissionService.InOpeningCode));
            }
            else if (document.InvoiceDate <= cutoff)
            {
                issues.Add(new ValidationIssue(field + ".invoiceDate", FinanceInvoiceOpenItemAdmissionService.BeforeOpeningCutoffCode));
            }
        }
        return issues.Count == 0 ? null : Refused(context, CommandOutcome.ValidationFailed, [.. issues]);
    }

    private static FinanceInvoiceDocumentIdentity? Identity(FinanceContext context, FinanceOfficialSalesInvoiceImportDocumentV2 document) =>
        FinanceInvoiceDocumentIdentity.Of(context.CompanyId, receivable: true, partyId: context.CompanyId, document.OfficialNo);

    /// <summary>
    /// FIN-S5 / FNS-D19 (D5): a v2 file's documents claim their official number and ETTN. The claim is refused while
    /// the current holder (another acceptance) still has a not-cancelled open item, whatever its remaining balance
    /// (D5's safe reading of "open"; the narrower reading is a Sinan decision). Installments of the same document
    /// share one claim. A non-file source (<paramref name="documents"/> null) carries no official identity and claims nothing.
    /// Native Sales admissions claim through the same policy and Finance admission-receipt holder (FNS-D28).
    /// FNS-D76 / KLN-D104: an approved manual (D1) record with the same official number or ETTN wins over the import;
    /// the admission is not refused for it, but every field on which the two disagree is collected into
    /// <paramref name="sourceDifferences"/> and written to the audit trail as a warning with the admission.
    /// </summary>
    private async Task<FinanceOpenItemAdmissionResult?> ClaimOfficialIdentitiesAsync(
        FinanceContext context,
        ApprovedFinanceOpenItemSourceBatch batch,
        IReadOnlyList<FinanceOfficialSalesInvoiceImportDocumentV2>? documents,
        DateTimeOffset now,
        List<FinanceOfficialInvoiceSourceComparison.Difference> sourceDifferences,
        CancellationToken cancellationToken)
    {
        if (documents is null)
        {
            return null;
        }

        if (await RefuseUnclaimedNativeIdentityAsync(context, batch, documents, cancellationToken) is { } legacyRefusal)
            return legacyRefusal;

        var officialNos = documents.Select(document => document.OfficialNo).ToArray();
        var ettns = documents.Select(document => document.Ettn).ToArray();
        var claims = await dbContext.OfficialInvoiceIdentityClaims.AsNoTracking()
            .Where(claim => (claim.IdentityKind == FinanceOfficialInvoiceIdentityKinds.OfficialNo
                    && officialNos.Contains(claim.IdentityValue))
                || (claim.IdentityKind == FinanceOfficialInvoiceIdentityKinds.Ettn
                    && ettns.Contains(claim.IdentityValue)))
            .ToListAsync(cancellationToken);
        var holders = FinanceOfficialInvoiceIdentityClaimPolicy.CurrentHolders(claims);
        var holderBatchIds = holders.Values.Select(holder => holder.HolderBatchId).Distinct().ToArray();
        HashSet<(Guid BatchId, Guid DocumentId)> liveHolders = holderBatchIds.Length == 0
            ? new HashSet<(Guid BatchId, Guid DocumentId)>()
            : (await dbContext.OpenItems.AsNoTracking()
                .Where(item => item.SourceKind == FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment
                    && holderBatchIds.Contains(item.SourceBatchId)
                    && item.Status != FinanceOpenItemStatuses.Cancelled)
                .Select(item => new { BatchId = item.SourceBatchId, DocumentId = item.SourceId })
                .Distinct()
                .ToListAsync(cancellationToken))
                .Select(item => (item.BatchId, item.DocumentId))
                .ToHashSet();
        var approvedManualStatus = (int)FinanceOfficialSalesInvoiceStatusV1.Approved;
        var approvedManual = await dbContext.OfficialSalesInvoices.AsNoTracking()
            .Where(row => row.CompanyId == context.CompanyId && row.Status == approvedManualStatus
                && (officialNos.Contains(row.OfficialNo) || ettns.Contains(row.Ettn)))
            .ToListAsync(cancellationToken);
        if (await FenceAsync(context, batch.BatchId, cancellationToken) is { } claimFence)
        {
            return claimFence;
        }

        var decision = FinanceOfficialInvoiceIdentityClaimPolicy.Decide(batch, documents, holders, liveHolders);
        if (decision.Issues.Count > 0)
        {
            return Refused(context, CommandOutcome.ValidationFailed, [.. decision.Issues]);
        }
        sourceDifferences.AddRange(FinanceOfficialInvoiceSourceComparison.Compare(
            approvedManual, FinanceOfficialInvoiceSourceComparison.Imported(batch, documents)));
        foreach (var claim in decision.Claims)
        {
            dbContext.OfficialInvoiceIdentityClaims.Add(new FinanceOfficialInvoiceIdentityClaimRow
            {
                Id = Guid.NewGuid(),
                CompanyId = context.CompanyId,
                IdentityKind = claim.Kind,
                IdentityValue = claim.Value,
                Generation = claim.Generation,
                HolderBatchId = batch.BatchId,
                HolderSourceDocumentId = claim.SourceDocumentId,
                ClaimedBy = context.ActorId,
                ClaimedAtUtc = now,
                CorrelationId = context.CorrelationId,
                CausationId = context.CausationId,
            });
        }
        return null;
    }

    // Company-wide legal identity cannot be narrowed by the incoming party. Live claimless non-file AR receipts
    // need historical Sales proof. Settled AR still counts;
    // cancellation alone removes a live obligation. Never infer identity from amount/date or write historical claims.
    private async Task<FinanceOpenItemAdmissionResult?> RefuseUnclaimedNativeIdentityAsync(FinanceContext context,
        ApprovedFinanceOpenItemSourceBatch batch, IReadOnlyList<FinanceOfficialSalesInvoiceImportDocumentV2> documents,
        CancellationToken cancellationToken)
    {
        const int maximumCandidates = 128;
        var candidates = await dbContext.OpenItems.AsNoTracking().Where(x => x.CompanyId == context.CompanyId
                && x.SourceKind == FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment
                && x.Status != FinanceOpenItemStatuses.Cancelled
                && !dbContext.OfficialInvoiceImportBatches.Any(upload => upload.CompanyId == context.CompanyId && upload.Id == x.SourceBatchId)
                && !dbContext.OfficialInvoiceIdentityClaims.Any(claim => claim.CompanyId == context.CompanyId
                    && claim.HolderBatchId == x.SourceBatchId && claim.HolderSourceDocumentId == x.SourceId))
            .Select(x => new { x.SourceId, x.SourceVersion, x.SourceBatchId, x.SourceBatchVersion, x.SourceBatchChecksum,
                x.PartyId, x.CompanyAccountId }).Distinct().OrderBy(x => x.SourceId).Take(maximumCandidates + 1)
            .ToArrayAsync(cancellationToken);
        if (await FenceAsync(context, batch.BatchId, cancellationToken) is { } candidateFence) return candidateFence;
        if (candidates.Length == 0) return null;
        FinanceOpenItemAdmissionResult Unavailable() => Refused(context, CommandOutcome.Unavailable,
            new ValidationIssue("source", "finance_legacy_invoice_identity_unavailable"));
        if (candidates.Length > maximumCandidates || salesIdentities is null
            || candidates.Select(x => x.SourceId).Distinct().Count() != candidates.Length) return Unavailable();
        var requests = new List<FinanceSalesInvoiceIdentityRequestV1>();
        foreach (var candidate in candidates)
        {
            if (candidate.SourceId == Guid.Empty || candidate.SourceBatchId == Guid.Empty
                || !long.TryParse(candidate.SourceVersion, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out var version) || version < 2
                || candidate.SourceVersion != version.ToString(System.Globalization.CultureInfo.InvariantCulture)
                || candidate.SourceBatchVersion != candidate.SourceVersion) return Unavailable();
            requests.Add(new(candidate.SourceId, version));
        }
        var receiptIds = candidates.Select(x => x.SourceBatchId).ToArray();
        var receipts = await dbContext.OpenItemSourceBatches.AsNoTracking()
            .Where(x => x.CompanyId == context.CompanyId && receiptIds.Contains(x.Id)).ToArrayAsync(cancellationToken);
        if (await FenceAsync(context, batch.BatchId, cancellationToken) is { } receiptFence) return receiptFence;
        if (candidates.Any(x => receipts.SingleOrDefault(r => r.Id == x.SourceBatchId) is not { } receipt
                || receipt.SourceKind != FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment
                || receipt.SourceVersion != x.SourceVersion || receipt.SourceChecksum != x.SourceBatchChecksum)) return Unavailable();
        FinanceOpenItemAdmissionResult? callbackRefusal = null;
        async Task ConsumerFence(CancellationToken token)
        {
            callbackRefusal = await FenceAsync(context, batch.BatchId, token);
            if (callbackRefusal is not null) throw new UnauthorizedAccessException();
        }
        FinanceSalesInvoiceIdentityBatchV1 answer;
        try
        {
            await ConsumerFence(cancellationToken);
            answer = await salesIdentities.ReadAsync(context.CompanyId, requests, ConsumerFence, cancellationToken);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { return callbackRefusal ?? Unavailable(); }
        if (callbackRefusal is not null) return callbackRefusal;
        if (await FenceAsync(context, batch.BatchId, cancellationToken) is { } releaseFence) return releaseFence;
        if (!answer.Available || answer.CompanyId != context.CompanyId || answer.Items.Count != candidates.Length
            || answer.Items.Select(x => x.InvoiceId).Distinct().Count() != candidates.Length) return Unavailable();
        foreach (var candidate in candidates)
        {
            var proof = answer.Items.SingleOrDefault(x => x.InvoiceId == candidate.SourceId);
            if (proof is null || proof.CompanyId != context.CompanyId || proof.AdmissionId != candidate.SourceBatchId
                || proof.OriginalFinalizedVersion.ToString(System.Globalization.CultureInfo.InvariantCulture) != candidate.SourceVersion
                || proof.PartyId != candidate.PartyId || proof.CompanyAccountId != candidate.CompanyAccountId
                || proof.FinalizedEventId == Guid.Empty || string.IsNullOrWhiteSpace(proof.SourceVersion)
                || string.IsNullOrWhiteSpace(proof.OfficialInvoiceNo) || proof.OfficialInvoiceNo.Trim() != proof.OfficialInvoiceNo
                || !Guid.TryParseExact(proof.Ettn, "D", out var ettn) || ettn == Guid.Empty || proof.Ettn != ettn.ToString("D")) return Unavailable();
            if (documents.Any(x => x.OfficialNo == proof.OfficialInvoiceNo))
                return Refused(context, CommandOutcome.ValidationFailed,
                    new ValidationIssue("officialInvoiceNo", FinanceOfficialSalesInvoiceImportCodesV2.OfficialNoAlreadyOpen));
            if (documents.Any(x => x.Ettn == proof.Ettn))
                return Refused(context, CommandOutcome.ValidationFailed,
                    new ValidationIssue("ettn", FinanceOfficialSalesInvoiceImportCodesV2.EttnAlreadyOpen));
        }
        return null;
    }

    private async Task<FinanceOpenItemAdmissionResult?> PriorAsync(
        FinanceContext context,
        CommandMetadata metadata,
        FinanceOpenItemSourceReference source,
        string payloadHash,
        CancellationToken cancellationToken)
    {
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var prior = await dbContext.OpenItemSourceBatches.AsNoTracking().SingleOrDefaultAsync(
            row => row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (prior is not null)
        {
            if (prior.PayloadHash != payloadHash || prior.ActorId != context.ActorId)
            {
                return Refused(context, CommandOutcome.IdempotencyConflict);
            }
            if (await FenceAsync(context, prior.Id, cancellationToken) is { } keyFence)
            {
                return keyFence;
            }
            return Stored(prior);
        }

        prior = await dbContext.OpenItemSourceBatches.AsNoTracking().SingleOrDefaultAsync(
            row => row.Id == source.BatchId, cancellationToken);
        if (prior is null)
        {
            return null;
        }
        if (prior.SourceKind != FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment
            || prior.SourceVersion != source.BatchVersion || prior.SourceChecksum != source.BatchChecksum)
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                new ValidationIssue("batchId", "finance_open_item_batch_identity_conflict"));
        }
        if (await FenceAsync(context, prior.Id, cancellationToken) is { } batchFence)
        {
            return batchFence;
        }
        return Stored(prior);
    }

    private async Task<FinanceOpenItemAdmissionResult> SaveAsync(
        FinanceContext context,
        CommandMetadata metadata,
        FinanceOpenItemSourceReference source,
        string payloadHash,
        ApprovedFinanceOpenItemSourceBatch batch,
        SourceFile? file,
        FinanceOpenItemAdmissionResult result,
        CancellationToken cancellationToken)
    {
        // The save's own transaction starts here: its first step is the opening cut-off lock (FinanceOpeningCutoffGuard).
        await using var transaction = await FinanceOpeningCutoffSave.BeginAsync(dbContext, cancellationToken);
        // FNS-D293: any of the file's documents may be on its way in as an opening line, and the cut-off may have moved. Under
        // the documents' locks both are read again; whoever commits first is seen by the other.
        if (file is { Documents: { } documents })
        {
            var refusal = await FinanceInvoiceDocumentLock.AcquireAsync(dbContext,
                    documents.Select(document => Identity(context, document)).OfType<FinanceInvoiceDocumentIdentity>(), cancellationToken)
                ? await OpeningRefusalAsync(context, batch, file, cancellationToken)
                : Refused(context, CommandOutcome.Unavailable,
                    new ValidationIssue("source", FinanceInvoiceOpenItemAdmissionService.DocumentLockUnavailableCode));
            if (refusal is not null)
            {
                dbContext.ChangeTracker.Clear();
                return refusal;
            }
        }
        if (await FenceAsync(context, source.BatchId, cancellationToken) is { } fenced)
        {
            dbContext.ChangeTracker.Clear();
            return fenced;
        }
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            if (transaction is not null) await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException
            || exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            dbContext.ChangeTracker.Clear();
            // The winner is read outside the failed transaction, whose locks end first.
            if (transaction is not null) await transaction.DisposeAsync();
            return await PriorAsync(context, metadata, source, payloadHash, cancellationToken)
                ?? Refused(context, CommandOutcome.VersionConflict,
                    new ValidationIssue("request", "concurrent_change"));
        }
    }

    private async Task<FinanceOpenItemAdmissionResult?> FenceAsync(
        FinanceContext context,
        Guid batchId,
        CancellationToken cancellationToken)
    {
        if (!SameContext(context))
        {
            return Refused(context, CommandOutcome.Denied);
        }
        var decision = await authority.CheckAsync(context, batchId, cancellationToken);
        if (decision != PermissionDecision.Allowed)
        {
            return decision == PermissionDecision.Denied
                ? Refused(context, CommandOutcome.Denied)
                : Refused(context, CommandOutcome.Unavailable,
                    new ValidationIssue("permission", "finance_open_item_source_authority_unavailable"));
        }
        return SameContext(context) ? null : Refused(context, CommandOutcome.Denied);
    }

    private void Audit(
        FinanceContext context,
        CommandMetadata metadata,
        FinanceOpenItemSourceBatchRow batch,
        int itemCount,
        bool reused) =>
        auditEvents.Enqueue(new AuditEventDraft(
            context.CompanyId, "finance.open-item-source.admitted.v1", EntityType,
            batch.Id.ToString("D"), "Admit", null, 1, AuditActorTypes.User, context.ActorId,
            envelope.PermissionCode, envelope.RoleCodes, "{}",
            JsonSerializer.Serialize(new
            {
                batch.SourceKind,
                batch.SourceVersion,
                batch.SourceChecksum,
                ItemCount = itemCount,
                ReusedExistingIdentity = reused,
            }, Json),
            reused ? "Canonical source identities reused; no second open item created"
                : "Approved source batch admitted as open items",
            ApprovalContextJson: null, AuditAiInvolvement.None, AiContextJson: null,
            envelope.SourceChannel, envelope.ClientIpAddress, envelope.UserAgent,
            context.CorrelationId, context.CausationId, metadata.IdempotencyKey));

    /// <summary>
    /// FNS-D76 / KLN-D104 warning: the approved manual record (the winner) and the imported document disagree. It is
    /// written on the manual record's audit stream and changes neither record.
    /// </summary>
    private void AuditSourceDifference(
        FinanceContext context,
        CommandMetadata metadata,
        FinanceOfficialInvoiceSourceComparison.Difference difference) =>
        auditEvents.Enqueue(new AuditEventDraft(
            context.CompanyId, SourceDifferenceEventType, OfficialSalesInvoiceEntityType,
            difference.ManualInvoiceId.ToString("D"), "SourceDifference", null, null, AuditActorTypes.User,
            context.ActorId, envelope.PermissionCode, envelope.RoleCodes, "{}",
            JsonSerializer.Serialize(new
            {
                Winner = "ManualRecord",
                ImportBatchId = difference.Imported.BatchId,
                ImportSourceDocumentId = difference.Imported.SourceDocumentId,
                difference.Imported.OfficialNo,
                difference.Imported.Ettn,
                Fields = difference.Fields,
            }, Json),
            "Approved manual official invoice and imported document disagree; the approved manual record wins",
            ApprovalContextJson: null, AuditAiInvolvement.None, AiContextJson: null,
            envelope.SourceChannel, envelope.ClientIpAddress, envelope.UserAgent,
            context.CorrelationId, context.CausationId, metadata.IdempotencyKey));

    private static FinanceOpenItemAdmissionResult Stored(FinanceOpenItemSourceBatchRow row) =>
        (JsonSerializer.Deserialize<FinanceOpenItemAdmissionResult>(row.ResultJson, Json)
            ?? throw new InvalidOperationException("Stored open-item admission result cannot be read."))
        with { IsReplay = true };

    private static string PayloadHash(FinanceOpenItemSourceReference source) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            CommandName + "|" + JsonSerializer.Serialize(source, Json)))).ToLowerInvariant();

    private static FinanceOpenItemAdmissionResult Refused(
        FinanceContext context,
        CommandOutcome outcome,
        params ValidationIssue[] issues) =>
        new FinanceOpenItemAdmissionResult(outcome, [], false, context.CorrelationId, issues);

    private bool ValidRequestIdentity(FinanceContext context, CommandMetadata metadata) =>
        SameContext(context)
        && !string.IsNullOrWhiteSpace(metadata.IdempotencyKey)
        && metadata.IdempotencyKey.Length <= IdentityMaximumLength
        && string.Equals(metadata.IdempotencyKey, metadata.IdempotencyKey.Trim(), StringComparison.Ordinal)
        && context.ActorId.Length <= IdentityMaximumLength
        && context.CorrelationId.Length <= IdentityMaximumLength;

    private bool SameContext(FinanceContext context) =>
        currentUser.IsAuthenticated && !string.IsNullOrWhiteSpace(currentUser.UserId)
        && string.Equals(currentUser.UserId, context.ActorId, StringComparison.Ordinal)
        && companyContext.IsResolved && companyContext.CompanyId != Guid.Empty
        && companyContext.CompanyId == context.CompanyId
        && currentUser.CanAccessCompany(context.CompanyId);
}
