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
/// F2a / MOD-04: admits a finalised Sales or Purchasing invoice as Finance open items, one per installment, with the
/// direction its producer fixes (MOD-15: sales → receivable, purchasing → payable). One save writes the admission receipt
/// (the existing <c>OpenItemSourceBatches</c> row: key hash, payload hash, actor, result), the open items and the audit
/// event, all or nothing. Idempotent: the same key and payload replay; an invoice already admitted with the same rows is a
/// reuse; with other rows it is refused. No host registration yet: the producers' finalisation ports (Sales S5,
/// Purchasing A5) wire it when they exist; until then nothing calls it.
/// </summary>
public sealed class FinanceInvoiceOpenItemAdmissionService(
    FinanceDbContext dbContext,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IFinancePartyAccountPort parties,
    IFinanceInvoiceOpenItemAdmissionAuthorityV1 authority,
    IAuditEventCollector auditEvents,
    FinanceAuditEnvelope envelope,
    TimeProvider timeProvider,
    IFinanceOpeningCutoffDateReadPortV1? openingCutoff = null,
    IFinanceInvoiceOrderSharePortV1? orderShares = null) : IFinanceInvoiceOpenItemAdmissionPortV1
{
    internal const string CommandName = "finance.invoice-open-items.admit.v1";
    internal const string AlreadyAdmittedCode = "finance_invoice_already_admitted";
    internal const string AdmissionIdentityConflictCode = "finance_invoice_admission_identity_conflict";
    internal const string AlreadyCancelledCode = FinanceInvoiceOpenItemCancellationService.AlreadyCancelledCode;
    /// <summary>YOL-D259: the invoice's document number is that of a live opening invoice line (FNS-D293: whatever the two dates are).</summary>
    internal const string InOpeningCode = "finance_invoice_in_opening";
    /// <summary>YOL-D259: dated on or before the opening cut-off; it enters the ERP only through a late opening batch.</summary>
    internal const string BeforeOpeningCutoffCode = "finance_invoice_before_opening_cutoff";
    /// <summary>YOL-D259: a cut-off is known but the invoice states no document date, so it cannot be placed.</summary>
    internal const string OpeningCutoffDateRequiredCode = "finance_invoice_date_required_for_opening_cutoff";
    /// <summary>
    /// YOL-D259: the company has no approved opening cut-off date yet; nothing is admitted until it has one. A wait, not a
    /// refusal: the outcome is <see cref="CommandOutcome.Unavailable"/> and the hosts carry this code to the producer.
    /// </summary>
    public const string OpeningCutoffNotConfiguredCode = "finance_invoice_opening_cutoff_not_configured";
    /// <summary>FNS-D293: the document's lock was not granted (another save of the same document is still running); retry.</summary>
    internal const string DocumentLockUnavailableCode = "finance_invoice_document_lock_unavailable";
    /// <summary>YOL-D259: the opening cut-off date could not be read (unavailable outcome; try again).</summary>
    internal const string OpeningCutoffUnavailableCode = "finance_invoice_opening_cutoff_unavailable";
    /// <summary>YOL-D259: a document date was given but is not a date.</summary>
    internal const string DocumentDateInvalidCode = "finance_invoice_document_date_invalid";
    /// <summary>YOL-D259: the source document number is longer than 64 characters, blank or carries control characters.</summary>
    internal const string SourceDocumentNoInvalidCode = "finance_invoice_source_document_no_invalid";
    private const int TokenMaximumLength = 128;
    private const string EntityType = "Finance.InvoiceOpenItemAdmission";
    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();

    public async Task<FinanceOpenItemAdmissionResult> AdmitAsync(
        FinanceContext context,
        CommandMetadata metadata,
        FinanceInvoiceOpenItemAdmissionV1 invoice,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(invoice);
        cancellationToken.ThrowIfCancellationRequested();
        if (!SameContext(context))
        {
            return Refused(context, CommandOutcome.Denied);
        }
        if (!ValidRequestIdentity(context, metadata))
        {
            return Refused(context, CommandOutcome.ValidationFailed, new ValidationIssue("request", "identity_required"));
        }

        var issues = Validate(invoice, out var kind, out var direction);
        if (issues.Count > 0)
        {
            return Refused(context, CommandOutcome.ValidationFailed, [.. issues]);
        }

        if (await FenceAsync(context, invoice, cancellationToken) is { } fenced)
        {
            return fenced;
        }

        var payloadHash = PayloadHash(invoice);
        if (await PriorAsync(context, metadata, invoice, payloadHash, cancellationToken) is { } prior)
        {
            return await FenceAsync(context, invoice, cancellationToken) ?? prior;
        }

        // Additive owner proof is checked only for a new admission. Existing keys retain their immutable
        // pre-D5 result/hash when Sales re-drives an offer with the now-available matched official fields.
        var identityIssues = OfficialIdentity(invoice, out var officialIdentity);
        if (identityIssues.Count > 0)
            return Refused(context, CommandOutcome.ValidationFailed, [.. identityIssues]);

        var partyRead = await parties.GetAuthorizedAsync(context, invoice.PartyId, invoice.CompanyAccountId,
            cancellationToken);
        if (!SameContext(context))
        {
            return Refused(context, CommandOutcome.Denied);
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
        // ALS-D99 (3): a passive account or party is refused unless the producer states the invoice closes a document opened
        // before it was made passive; the identities must match either way.
        if (party.CompanyId != context.CompanyId || party.PartyId != invoice.PartyId
            || party.CompanyAccountId != invoice.CompanyAccountId
            || (!invoice.ClosesEarlierDocument && (!party.IsActive || !party.IsPartyActive)))
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                new ValidationIssue("companyAccountId", "party_account_ineligible"));
        }

        var invoiceId = invoice.InvoiceId;
        var existing = await dbContext.OpenItems
            .Where(row => row.SourceKind == kind && row.SourceId == invoiceId)
            .ToListAsync(cancellationToken);
        var reused = existing.Count > 0;
        if (reused && !SameRows(invoice, kind, direction, existing))
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                new ValidationIssue("invoiceId", AlreadyAdmittedCode));
        }
        // F2b: a cancelled invoice is closed; a late or resent admission is not told it is admitted (re-issue instead).
        if (existing.Any(row => row.Status == FinanceOpenItemStatuses.Cancelled))
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                new ValidationIssue("invoiceId", AlreadyCancelledCode));
        }

        if (!reused && await OpeningCutoffRefusalAsync(context, invoice, cancellationToken) is { } openingRefusal)
            return openingRefusal;

        var now = timeProvider.GetUtcNow();
        if (!reused)
        {
            if (officialIdentity is not null
                && await ClaimOfficialIdentityAsync(context, invoice, officialIdentity, now, cancellationToken) is { } claimRefusal)
                return claimRefusal;
            foreach (var installment in invoice.Installments)
            {
                dbContext.OpenItems.Add(new FinanceOpenItemRow
                {
                    Id = installment.OpenItemId,
                    CompanyId = context.CompanyId,
                    SourceKind = kind,
                    Direction = direction,
                    SourceId = invoice.InvoiceId,
                    SourceLineId = installment.InstallmentId,
                    SourceVersion = invoice.InvoiceVersion,
                    SourceBatchId = invoice.AdmissionId,
                    SourceBatchVersion = invoice.InvoiceVersion,
                    SourceBatchChecksum = payloadHash,
                    PartyId = invoice.PartyId,
                    CompanyAccountId = invoice.CompanyAccountId,
                    CurrencyId = invoice.CurrencyId,
                    OriginalAmountText = installment.Amount,
                    OutstandingAmountText = installment.Amount,
                    ExchangeRateText = invoice.ExchangeRate,
                    FunctionalAmountText = installment.FunctionalAmount,
                    EconomicDate = invoice.EconomicDate,
                    DueOn = installment.DueOn,
                    Status = FinanceOpenItemStatuses.Open,
                    Version = 1,
                    CreatedBy = context.ActorId,
                    CreatedAtUtc = now,
                    UpdatedBy = context.ActorId,
                    UpdatedAtUtc = now,
                });
            }
        }

        var openItemIds = reused
            ? invoice.Installments.Select(installment =>
                existing.Single(row => row.SourceLineId == installment.InstallmentId).Id).ToArray()
            : invoice.Installments.Select(installment => installment.OpenItemId).ToArray();
        var result = new FinanceOpenItemAdmissionResult(CommandOutcome.Succeeded, openItemIds, reused,
            context.CorrelationId, []);
        var receipt = new FinanceOpenItemSourceBatchRow
        {
            Id = invoice.AdmissionId,
            CompanyId = context.CompanyId,
            SourceKind = kind,
            SourceVersion = invoice.InvoiceVersion,
            SourceChecksum = payloadHash,
            IdempotencyKeyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey),
            PayloadHash = payloadHash,
            ActorId = context.ActorId,
            ResultJson = JsonSerializer.Serialize(result, Json),
            CorrelationId = context.CorrelationId,
            CausationId = context.CausationId,
            AdmittedAtUtc = now,
            // YOL-D259: the invoice's document date and normalised number, read by the opening batch's reverse side.
            DocumentDate = invoice.DocumentDate,
            SourceDocumentNo = FinanceInvoiceDocumentNumber.ForAdmission(invoice),
        };
        dbContext.OpenItemSourceBatches.Add(receipt);
        // The save's own transaction starts here: its first step is the opening cut-off lock (FinanceOpeningCutoffGuard).
        await using var transaction = await FinanceOpeningCutoffSave.BeginAsync(dbContext, cancellationToken);
        // FNS-D293: the same document may be on its way in as an opening line, and the cut-off may have moved since the check
        // above. Under the document's lock both are read again; whoever commits first is seen by the other.
        if (!reused)
        {
            if (DocumentIdentity(context, invoice) is { } document
                && !await FinanceInvoiceDocumentLock.AcquireAsync(dbContext, [document], cancellationToken))
            {
                dbContext.ChangeTracker.Clear();
                return Refused(context, CommandOutcome.Unavailable, new ValidationIssue(NumberField(invoice), DocumentLockUnavailableCode));
            }
            if (await OpeningCutoffRefusalAsync(context, invoice, cancellationToken) is { } lateRefusal)
            {
                dbContext.ChangeTracker.Clear();
                return lateRefusal;
            }
        }

        // The authority is measured again right before the save: a grant withdrawn meanwhile writes nothing, and no
        // audit event is queued for it.
        if (await FenceAsync(context, invoice, cancellationToken) is { } late)
        {
            dbContext.ChangeTracker.Clear();
            return late;
        }

        // AG-043 (FNS-D144): a Purchasing invoice of an order with a linked advance proposes its offset in this same save;
        // accounting decides it later. A reused admission proposes nothing new.
        if (!reused && invoice.Producer == FinanceInvoiceProducerV1.Purchasing && invoice.PurchaseOrderIds is { Count: > 0 } orders)
        {
            // FNS-D253: the invoice's orders, kept for the linked-advance rule (an advance pays only its own order's invoice).
            foreach (var order in orders.Distinct().Where(x => x != Guid.Empty))
                dbContext.InvoicePurchaseOrders.Add(new FinanceInvoicePurchaseOrderRow
                {
                    CompanyId = context.CompanyId, InvoiceId = invoice.InvoiceId, PurchaseOrderId = order,
                });
            var created = dbContext.ChangeTracker.Entries<FinanceOpenItemRow>()
                .Where(entry => entry.State == EntityState.Added && entry.Entity.SourceId == invoice.InvoiceId)
                .Select(entry => entry.Entity).ToList();
            await FinanceSupplierAdvanceServiceV1.ProposeForInvoice(dbContext, context, invoice.InvoiceId, orders, created, now,
                orderShares, cancellationToken);
        }

        Audit(context, metadata, invoice, kind, reused, passive: !party.IsActive || !party.IsPartyActive);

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
            // The failed write is rolled back before the winner's stored answer is read.
            if (transaction is not null) await transaction.DisposeAsync();
            return await PriorAsync(context, metadata, invoice, payloadHash, cancellationToken)
                ?? Refused(context, CommandOutcome.VersionConflict, new ValidationIssue("request", "concurrent_change"));
        }
    }

    /// <summary>The pure shape rules; <paramref name="kind"/> and <paramref name="direction"/> follow the producer.</summary>
    internal static IReadOnlyList<ValidationIssue> Validate(FinanceInvoiceOpenItemAdmissionV1 invoice, out string kind,
        out int direction)
    {
        var issues = new List<ValidationIssue>();
        (kind, direction) = invoice.Producer switch
        {
            FinanceInvoiceProducerV1.Sales => (FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment,
                FinanceOpenItemDirectionCodes.Receivable),
            FinanceInvoiceProducerV1.Purchasing => (FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment,
                FinanceOpenItemDirectionCodes.Payable),
            _ => (string.Empty, 0),
        };
        if (kind.Length == 0 || FinanceOpenItemDirectionCodes.ForSourceKind(kind) != direction)
        {
            issues.Add(new ValidationIssue("producer", "finance_invoice_producer_invalid"));
        }
        if (invoice.AdmissionId == Guid.Empty || invoice.InvoiceId == Guid.Empty || invoice.PartyId == Guid.Empty
            || invoice.CompanyAccountId == Guid.Empty || invoice.CurrencyId == Guid.Empty)
        {
            issues.Add(new ValidationIssue("invoice", "identity_required"));
        }
        if (!IsToken(invoice.InvoiceVersion))
        {
            issues.Add(new ValidationIssue("invoiceVersion", "finance_invoice_version_invalid"));
        }

        if (invoice.EconomicDate == default(DateOnly))
            issues.Add(new ValidationIssue("economicDate", "finance_invoice_economic_date_invalid"));
        if (invoice.DocumentDate == default(DateOnly))
            issues.Add(new ValidationIssue("documentDate", DocumentDateInvalidCode));
        if (invoice.SourceDocumentNo is { } sourceNo && (sourceNo.Length > FinanceDbContext.SourceDocumentNoMaximumLength
                || sourceNo.Any(char.IsControl) || FinanceInvoiceDocumentNumber.Stored(sourceNo) is null))
            issues.Add(new ValidationIssue("sourceDocumentNo", SourceDocumentNoInvalidCode));
        var installments = invoice.Installments;
        if (installments is null || installments.Count == 0)
        {
            issues.Add(new ValidationIssue("installments", "finance_invoice_installments_required"));
            return issues;
        }

        var foreign = invoice.ExchangeRate is not null;
        if (foreign && (invoice.ExchangeRate!.Length > FinanceOpenItemExchange.RateMaximumLength
            || !FinanceExactDecimalText.TryParsePositive(invoice.ExchangeRate, out _)))
        {
            issues.Add(new ValidationIssue("exchangeRate", "finance_invoice_exchange_rate_invalid"));
        }

        var itemIds = new HashSet<Guid>();
        var installmentIds = new HashSet<Guid>();
        for (var index = 0; index < installments.Count; index++)
        {
            var installment = installments[index];
            var field = $"installments[{index}]";
            if (installment is null)
            {
                issues.Add(new ValidationIssue(field, "identity_required"));
                continue;
            }
            if (installment.OpenItemId == Guid.Empty || installment.InstallmentId == Guid.Empty)
            {
                issues.Add(new ValidationIssue(field, "identity_required"));
            }
            if (!itemIds.Add(installment.OpenItemId) || !installmentIds.Add(installment.InstallmentId))
            {
                issues.Add(new ValidationIssue(field, "finance_invoice_installment_duplicate"));
            }
            // SAT-D86 / ALS-D24: installments are a numbered plan, 1…n, in order.
            if (installment.Sequence != index + 1)
            {
                issues.Add(new ValidationIssue(field + ".sequence", "finance_invoice_installment_sequence_invalid"));
            }
            if (installment.DueOn == default)
            {
                issues.Add(new ValidationIssue(field + ".dueOn", "finance_invoice_installment_due_required"));
            }
            if (!FinanceExactDecimalText.TryParsePositive(installment.Amount, out _))
            {
                issues.Add(new ValidationIssue(field + ".amount", "finance_open_item_amount_invalid"));
            }
            if (foreign != (installment.FunctionalAmount is not null)
                || (foreign && !FinanceExactDecimalText.TryParsePositive(installment.FunctionalAmount, out _)))
            {
                issues.Add(new ValidationIssue(field + ".functionalAmount", "finance_invoice_functional_amount_invalid"));
            }
        }
        return issues;
    }

    private static bool SameRows(FinanceInvoiceOpenItemAdmissionV1 invoice, string kind, int direction,
        IReadOnlyList<FinanceOpenItemRow> existing) =>
        existing.Count == invoice.Installments.Count
        && invoice.Installments.All(installment =>
            existing.SingleOrDefault(row => row.SourceLineId == installment.InstallmentId) is { } row
            && row.SourceKind == kind
            && row.Direction == direction
            && row.SourceVersion == invoice.InvoiceVersion
            && row.PartyId == invoice.PartyId
            && row.CompanyAccountId == invoice.CompanyAccountId
            && row.CurrencyId == invoice.CurrencyId
            && FinanceExactDecimalText.Equal(row.OriginalAmountText, installment.Amount)
            && row.DueOn == installment.DueOn
            && (row.EconomicDate is null || row.EconomicDate == invoice.EconomicDate)
            && SameOptionalAmount(row.ExchangeRateText, invoice.ExchangeRate)
            && SameOptionalAmount(row.FunctionalAmountText, installment.FunctionalAmount));

    /// <summary>Exact decimal equality ("38.45" = "38.450"); both absent is equal, one absent is not.</summary>
    private static bool SameOptionalAmount(string? stored, string? requested) =>
        stored is null || requested is null
            ? stored is null && requested is null
            : FinanceExactDecimalText.Equal(stored, requested);

    private async Task<FinanceOpenItemAdmissionResult?> FenceAsync(FinanceContext context,
        FinanceInvoiceOpenItemAdmissionV1 invoice, CancellationToken cancellationToken)
    {
        if (!SameContext(context))
        {
            return Refused(context, CommandOutcome.Denied);
        }

        var decision = await authority.CheckAsync(context, invoice.Producer, invoice.InvoiceId, cancellationToken);
        if (decision != PermissionDecision.Allowed)
        {
            return decision == PermissionDecision.Denied
                ? Refused(context, CommandOutcome.Denied)
                : Refused(context, CommandOutcome.Unavailable,
                    new ValidationIssue("permission", "finance_invoice_admission_authority_unavailable"));
        }

        return SameContext(context) ? null : Refused(context, CommandOutcome.Denied);
    }

    /// <summary>
    /// The stored answer of this admission, found by key (ADR-011: same key, payload and actor replay; otherwise a
    /// conflict) or — like F-03's batch id — by <see cref="FinanceInvoiceOpenItemAdmissionV1.AdmissionId"/>: a resend of
    /// the same admission under a new key, e.g. by another authorised user (SAT-D208), replays when its payload is the
    /// same and is refused when it is not.
    /// </summary>
    private async Task<FinanceOpenItemAdmissionResult?> PriorAsync(FinanceContext context, CommandMetadata metadata,
        FinanceInvoiceOpenItemAdmissionV1 invoice, string payloadHash, CancellationToken cancellationToken)
    {
        var admissionId = invoice.AdmissionId;
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var prior = await dbContext.OpenItemSourceBatches.AsNoTracking()
            .SingleOrDefaultAsync(row => row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (prior is not null)
        {
            return prior.PayloadHash != payloadHash || prior.ActorId != context.ActorId || !SameDocumentIdentity(prior, invoice)
                ? Refused(context, CommandOutcome.IdempotencyConflict)
                : await StoredWithDateProofAsync(prior);
        }

        prior = await dbContext.OpenItemSourceBatches.AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == admissionId, cancellationToken);
        if (prior is null)
        {
            return null;
        }

        return prior.PayloadHash != payloadHash || !SameDocumentIdentity(prior, invoice)
            ? Refused(context, CommandOutcome.ValidationFailed,
                new ValidationIssue("admissionId", AdmissionIdentityConflictCode))
            : await StoredWithDateProofAsync(prior);

        async Task<FinanceOpenItemAdmissionResult> StoredWithDateProofAsync(FinanceOpenItemSourceBatchRow retained)
        {
            // This additive date proof does not change pre-existing monetary payload hashes or fill legacy null dates.
            // Once retained, however, it cannot be replaced or omitted on a replay of the same invoice identity.
            var sourceKind = invoice.Producer == FinanceInvoiceProducerV1.Sales
                ? FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment
                : FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment;
            var mismatch = await dbContext.OpenItems.AsNoTracking().AnyAsync(row => row.CompanyId == context.CompanyId
                && row.SourceKind == sourceKind && row.SourceId == invoice.InvoiceId && row.EconomicDate != null && row.EconomicDate != invoice.EconomicDate,
                cancellationToken);
            return mismatch ? Refused(context, CommandOutcome.IdempotencyConflict) : Stored(retained);
        }
    }

    /// <summary>
    /// YOL-D259: the document date and number are not in the V1 payload hash, so a replay is compared with the values the
    /// receipt stored: another date or number under the same admission is a conflict, never the old answer in silence.
    /// Additive like the economic date and the official identity: a value the receipt never stored (a receipt from before
    /// the extension, or an offer without it) is not filled and does not conflict; a stored value cannot be replaced or
    /// omitted.
    /// </summary>
    private static bool SameDocumentIdentity(FinanceOpenItemSourceBatchRow prior, FinanceInvoiceOpenItemAdmissionV1 invoice) =>
        (prior.DocumentDate is null || prior.DocumentDate == invoice.DocumentDate)
        && (prior.SourceDocumentNo is null
            || string.Equals(prior.SourceDocumentNo, FinanceInvoiceDocumentNumber.ForAdmission(invoice), StringComparison.Ordinal));

    private static FinanceOpenItemAdmissionResult Stored(FinanceOpenItemSourceBatchRow prior) =>
        (JsonSerializer.Deserialize<FinanceOpenItemAdmissionResult>(prior.ResultJson, Json)
            ?? throw new InvalidOperationException("Stored invoice admission result cannot be read."))
        with { IsReplay = true };

    private void Audit(FinanceContext context, CommandMetadata metadata, FinanceInvoiceOpenItemAdmissionV1 invoice,
        string kind, bool reused, bool passive) =>
        auditEvents.Enqueue(new AuditEventDraft(
            context.CompanyId, "finance.invoice-open-items.admitted.v1", EntityType,
            invoice.AdmissionId.ToString("D"), "Admit", null, 1, AuditActorTypes.User, context.ActorId,
            envelope.PermissionCode, envelope.RoleCodes, "{}",
            // ALS-D99 (3): an invoice admitted on a passive account says so (the producer's earlier-document statement);
            // every other admission keeps its historical detail shape.
            passive
                ? JsonSerializer.Serialize(new
                {
                    Producer = invoice.Producer.ToString(),
                    SourceKind = kind,
                    invoice.InvoiceId,
                    invoice.InvoiceVersion,
                    InstallmentCount = invoice.Installments.Count,
                    ReusedExistingIdentity = reused,
                    PassivePartyEarlierDocument = true,
                }, Json)
                : JsonSerializer.Serialize(new
                {
                    Producer = invoice.Producer.ToString(),
                    SourceKind = kind,
                    invoice.InvoiceId,
                    invoice.InvoiceVersion,
                    InstallmentCount = invoice.Installments.Count,
                    ReusedExistingIdentity = reused,
                }, Json),
            reused ? "Invoice already admitted with the same installments; no second open item created"
                : "Finalised invoice admitted as open items",
            ApprovalContextJson: null, AuditAiInvolvement.None, AiContextJson: null,
            envelope.SourceChannel, envelope.ClientIpAddress, envelope.UserAgent,
            context.CorrelationId, context.CausationId, metadata.IdempotencyKey));

    private static string PayloadHash(FinanceInvoiceOpenItemAdmissionV1 invoice) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            // Preserve the exact historical V1 shape/order. Official identity is owner proof, not a change
            // to the financial payload of an already recorded admission (Sales contract FNS-D28).
            CommandName + "|" + JsonSerializer.Serialize(new
            {
                invoice.AdmissionId, invoice.Producer, invoice.InvoiceId, invoice.InvoiceVersion, invoice.PartyId,
                invoice.CompanyAccountId, invoice.CurrencyId, invoice.ExchangeRate, invoice.Installments,
            }, Json)))).ToLowerInvariant();

    internal static IReadOnlyList<ValidationIssue> OfficialIdentity(FinanceInvoiceOpenItemAdmissionV1 invoice,
        out FinanceOfficialInvoiceIdentityClaimPolicy.Document? document)
    {
        document = null;
        if (invoice.OfficialInvoiceNo is null && invoice.Ettn is null) return [];
        var issues = new List<ValidationIssue>();
        if (invoice.Producer != FinanceInvoiceProducerV1.Sales)
            issues.Add(new("producer", "finance_invoice_official_identity_producer_invalid"));
        if (string.IsNullOrWhiteSpace(invoice.OfficialInvoiceNo) || invoice.OfficialInvoiceNo != invoice.OfficialInvoiceNo.Trim()
            || invoice.OfficialInvoiceNo.Length > FinanceDbContext.OfficialSalesInvoiceMaximumOfficialNoLength
            || invoice.OfficialInvoiceNo.Any(char.IsControl))
            issues.Add(new("officialInvoiceNo", FinanceOfficialSalesInvoiceImportCodesV2.OfficialNoInvalid));
        if (invoice.Ettn is null || invoice.Ettn.Length != FinanceDbContext.OfficialSalesInvoiceEttnLength
            || !Guid.TryParseExact(invoice.Ettn, "D", out var ettn) || ettn == Guid.Empty)
            issues.Add(new("ettn", FinanceOfficialSalesInvoiceImportCodesV2.EttnInvalid));
        if (issues.Count == 0)
            document = new(invoice.InvoiceId, invoice.OfficialInvoiceNo!, Guid.Parse(invoice.Ettn!).ToString("D"), "officialInvoiceNo", "ettn");
        return issues;
    }

    private async Task<FinanceOpenItemAdmissionResult?> ClaimOfficialIdentityAsync(FinanceContext context,
        FinanceInvoiceOpenItemAdmissionV1 invoice, FinanceOfficialInvoiceIdentityClaimPolicy.Document document,
        DateTimeOffset now, CancellationToken token)
    {
        var claims = await dbContext.OfficialInvoiceIdentityClaims.AsNoTracking().Where(claim => claim.CompanyId == context.CompanyId
            && (claim.IdentityKind == FinanceOfficialInvoiceIdentityKinds.OfficialNo && claim.IdentityValue == document.OfficialNo
                || claim.IdentityKind == FinanceOfficialInvoiceIdentityKinds.Ettn && claim.IdentityValue == document.Ettn)).ToListAsync(token);
        if (await FenceAsync(context, invoice, token) is { } afterClaims) return afterClaims;
        var holders = FinanceOfficialInvoiceIdentityClaimPolicy.CurrentHolders(claims);
        var holderIds = holders.Values.Select(row => row.HolderBatchId).Distinct().ToArray();
        var live = (await dbContext.OpenItems.AsNoTracking().Where(item => item.CompanyId == context.CompanyId
                && item.SourceKind == FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment
                && holderIds.Contains(item.SourceBatchId) && item.Status != FinanceOpenItemStatuses.Cancelled)
            .Select(item => new { item.SourceBatchId, item.SourceId }).Distinct().ToListAsync(token))
            .Select(item => (item.SourceBatchId, item.SourceId)).ToHashSet();
        if (await FenceAsync(context, invoice, token) is { } afterItems) return afterItems;
        var decision = FinanceOfficialInvoiceIdentityClaimPolicy.Decide(invoice.AdmissionId, [document], holders, live);
        if (decision.Issues.Count > 0) return Refused(context, CommandOutcome.ValidationFailed, [.. decision.Issues]);
        foreach (var claim in decision.Claims)
            dbContext.OfficialInvoiceIdentityClaims.Add(new FinanceOfficialInvoiceIdentityClaimRow
            {
                Id = Guid.NewGuid(), CompanyId = context.CompanyId, IdentityKind = claim.Kind, IdentityValue = claim.Value,
                Generation = claim.Generation, HolderBatchId = invoice.AdmissionId, HolderSourceDocumentId = invoice.InvoiceId,
                ClaimedBy = context.ActorId, ClaimedAtUtc = now, CorrelationId = context.CorrelationId, CausationId = context.CausationId,
            });
        // Claims, source receipt and installments are persisted by the same existing owner SaveChanges transaction.
        return null;
    }

    /// <summary>
    /// YOL-D259: an invoice dated on or before the opening cut-off belongs to Mikro's books; its
    /// open part enters the ERP once, through the two-person opening batch (a late one when it was missed), never through
    /// admission. The cut-off comes only from <see cref="IFinanceOpeningCutoffDateReadPortV1"/>; no other date stands in.
    /// Found: checked. NotConfigured: <see cref="CommandOutcome.Unavailable"/> with <see cref="OpeningCutoffNotConfiguredCode"/>
    /// — the invoice waits and the producer's re-drive admits it once the cut-off is approved (inceleme; never a permanent
    /// refusal). Unavailable (or a port that fails): <see cref="CommandOutcome.Unavailable"/> with
    /// <see cref="OpeningCutoffUnavailableCode"/>. The check uses <see cref="FinanceInvoiceOpenItemAdmissionV1.DocumentDate"/>
    /// only (never the economic date); without one against a found cut-off it is refused
    /// <see cref="OpeningCutoffDateRequiredCode"/>. FNS-D293: on any date, a document number equal to that of a
    /// live opening invoice line — company-wide for a sales invoice, of the same supplier for a purchase — is
    /// <see cref="InOpeningCode"/> with that line; there is no way past it but correcting the wrong record. Otherwise, on or
    /// before the cut-off: <see cref="BeforeOpeningCutoffCode"/> with the Cari's lines of the same currency that could be the same
    /// document. Called once before the save and again under the document's lock. Nothing
    /// is written and no refusal is recorded: each attempt is judged again (a cut-off configured later admits the same key).
    /// </summary>
    private async Task<FinanceOpenItemAdmissionResult?> OpeningCutoffRefusalAsync(FinanceContext context,
        FinanceInvoiceOpenItemAdmissionV1 invoice, CancellationToken token)
    {
        FinanceOpeningCutoffDateAnswerV1? answer;
        try
        {
            answer = openingCutoff is null ? UnavailableFinanceOpeningCutoffDateReadPort.Unavailable
                : await openingCutoff.ReadAsync(context.CompanyId, token);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            answer = null;
        }
        if (await FenceAsync(context, invoice, token) is { } fenced) return fenced;
        if (answer is { Status: FinanceOpeningCutoffDateStatusV1.NotConfigured })
            return Refused(context, CommandOutcome.Unavailable, new ValidationIssue("documentDate", OpeningCutoffNotConfiguredCode));
        if (answer is not { Status: FinanceOpeningCutoffDateStatusV1.Found, CutoffDate: { } cut })
            return Refused(context, CommandOutcome.Unavailable, new ValidationIssue("documentDate", OpeningCutoffUnavailableCode));
        if (invoice.DocumentDate is not { } invoiceDate)
            return Refused(context, CommandOutcome.ValidationFailed, new ValidationIssue("documentDate", OpeningCutoffDateRequiredCode));

        // FNS-D293: the document number is compared whatever the invoice's date is: one document has one debt, also when its
        // two dates fall on two sides of the cut-off. The amount never stops an invoice dated after the cut-off.
        var receivable = invoice.Producer == FinanceInvoiceProducerV1.Sales;
        var openingKind = receivable
            ? FinanceOpenItemSourceKinds.OpeningReceivableInvoice : FinanceOpenItemSourceKinds.OpeningPayableInvoice;
        // A sales number is the company's own, on whichever Cari it was written; a purchase number is its supplier's.
        var lines = await dbContext.OpenItemOpeningBatchLines.AsNoTracking()
            .Where(line => line.CompanyId == context.CompanyId && !line.Released && line.OpenItemSourceKind == openingKind
                && (receivable || line.PartyId == invoice.PartyId))
            .OrderBy(line => line.DocumentDate).ThenBy(line => line.BatchId).ThenBy(line => line.LineNumber)
            .ToListAsync(token);
        if (await FenceAsync(context, invoice, token) is { } afterLines) return afterLines;

        if (DocumentIdentity(context, invoice) is { } document)
        {
            var exact = lines.Where(line => FinanceInvoiceDocumentIdentity.Of(line.CompanyId, receivable, line.PartyId,
                line.DocumentNumber) == document).Select(Candidate).ToList();
            if (exact.Count > 0)
                return new(CommandOutcome.ValidationFailed, [], false, context.CorrelationId,
                    [new ValidationIssue(NumberField(invoice), InOpeningCode)], exact);
        }

        if (invoiceDate > cut) return null;
        var total = InvoiceTotal(invoice);
        // Candidates are of the invoice's own currency only: the same figure in another currency is another document.
        var candidates = lines.Where(line => line.CompanyAccountId == invoice.CompanyAccountId && line.CurrencyId == invoice.CurrencyId)
            .Where(line => !OfficialNumberFormat(FinanceInvoiceDocumentNumber.Normalize(line.DocumentNumber) ?? "")
            || line.DocumentDate == invoiceDate && total is { } sum
                && decimal.TryParse(line.OriginalAmountText, System.Globalization.NumberStyles.AllowDecimalPoint,
                    System.Globalization.CultureInfo.InvariantCulture, out var amount) && amount == sum)
            .Select(Candidate).ToList();
        return new(CommandOutcome.ValidationFailed, [], false, context.CorrelationId,
            [new ValidationIssue("documentDate", BeforeOpeningCutoffCode)], candidates.Count > 0 ? candidates : null);
    }

    /// <summary>FNS-D293: the invoice's document identity, or null when the producer gave no number.</summary>
    private static FinanceInvoiceDocumentIdentity? DocumentIdentity(FinanceContext context, FinanceInvoiceOpenItemAdmissionV1 invoice) =>
        FinanceInvoiceDocumentIdentity.Of(context.CompanyId, invoice.Producer == FinanceInvoiceProducerV1.Sales, invoice.PartyId,
            FinanceInvoiceDocumentNumber.ForAdmission(invoice));

    private static string NumberField(FinanceInvoiceOpenItemAdmissionV1 invoice) =>
        invoice.SourceDocumentNo is null ? "officialInvoiceNo" : "sourceDocumentNo";

    /// <summary>YOL-D259: the e-invoice number shape (3 letters or digits, the year, a 9-digit sequence); comparison only.</summary>
    internal static bool OfficialNumberFormat(string value) =>
        value.Length == 16 && value.Take(3).All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9')
        && value.Skip(3).All(char.IsAsciiDigit);

    private static decimal? InvoiceTotal(FinanceInvoiceOpenItemAdmissionV1 invoice)
    {
        var total = 0m;
        foreach (var installment in invoice.Installments)
        {
            if (!decimal.TryParse(installment.Amount, System.Globalization.NumberStyles.AllowDecimalPoint,
                    System.Globalization.CultureInfo.InvariantCulture, out var amount)) return null;
            total += amount;
        }
        return total;
    }

    private static FinanceOpeningInvoiceCandidateV1 Candidate(FinanceOpenItemOpeningBatchLineRow line) => new(line.BatchId,
        line.LineNumber, line.DocumentNumber, line.DocumentDate, line.CurrencyCode, line.OriginalAmountText,
        line.OutstandingAmountText);

    private static FinanceOpenItemAdmissionResult Refused(FinanceContext context, CommandOutcome outcome,
        params ValidationIssue[] issues) =>
        new(outcome, [], false, context.CorrelationId, issues);

    private bool ValidRequestIdentity(FinanceContext context, CommandMetadata metadata) =>
        !string.IsNullOrWhiteSpace(metadata.IdempotencyKey)
        && metadata.IdempotencyKey.Length <= TokenMaximumLength
        && string.Equals(metadata.IdempotencyKey, metadata.IdempotencyKey.Trim(), StringComparison.Ordinal)
        && context.ActorId.Length <= TokenMaximumLength
        && context.CorrelationId.Length <= TokenMaximumLength;

    private static bool IsToken(string? value) =>
        !string.IsNullOrEmpty(value)
        && value.Length <= TokenMaximumLength
        && string.Equals(value, value.Trim(), StringComparison.Ordinal)
        && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_' or ':' or '/');

    private bool SameContext(FinanceContext context) =>
        currentUser.IsAuthenticated && !string.IsNullOrWhiteSpace(currentUser.UserId)
        && string.Equals(currentUser.UserId, context.ActorId, StringComparison.Ordinal)
        && companyContext.IsResolved && companyContext.CompanyId != Guid.Empty
        && companyContext.CompanyId == context.CompanyId
        && currentUser.CanAccessCompany(context.CompanyId);
}
