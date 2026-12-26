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
/// F2b / API-11 (SAT-D96, FNS-D14): closes the open items of an admitted invoice that its producer cancelled, with a
/// reversal and without deleting anything. One save writes the cancellation receipt (key hash, payload hash, actor,
/// answer), one reversal row per open item (its original amount), the items' new status (Cancelled, outstanding zero)
/// and the audit event, all or nothing. An item with an active allocation is refused unless the command carries the
/// explicit confirmation (FNS-D14): then each allocation is released once and the advance stays. No host registration yet: the producers' cancellation commands wire it
/// when they exist; until then nothing calls it.
/// </summary>
public sealed class FinanceInvoiceOpenItemCancellationService(
    FinanceDbContext dbContext,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IFinanceInvoiceOpenItemCancellationAuthorityV1 authority,
    IAuditEventCollector auditEvents,
    FinanceAuditEnvelope envelope,
    TimeProvider timeProvider) : IFinanceInvoiceOpenItemCancellationPortV1
{
    internal const string CommandName = "finance.invoice-open-items.cancel.v1";
    internal const string NotAdmittedCode = "finance_invoice_not_admitted";
    internal const string VersionMismatchCode = "finance_invoice_version_mismatch";
    internal const string HasAllocationsCode = "finance_invoice_cancellation_has_allocations";
    /// <summary>Stored amounts or item state the cancellation cannot read back safely: nothing is written (not an allocation warning).</summary>
    internal const string StoredStateNotUnderstoodCode = "finance_invoice_cancellation_state_not_understood";
    internal const string AlreadyCancelledCode = "finance_invoice_already_cancelled";
    internal const string CancellationIdentityConflictCode = "finance_invoice_cancellation_identity_conflict";
    private const int TokenMaximumLength = 128;
    private const string EntityType = "Finance.InvoiceOpenItemCancellation";
    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();

    public async Task<FinanceInvoiceOpenItemCancellationResultV1> CancelAsync(
        FinanceContext context,
        CommandMetadata metadata,
        FinanceInvoiceOpenItemCancellationV1 cancellation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(cancellation);
        cancellationToken.ThrowIfCancellationRequested();
        if (!SameContext(context))
        {
            return Refused(context, CommandOutcome.Denied);
        }
        if (!ValidRequestIdentity(context, metadata))
        {
            return Refused(context, CommandOutcome.ValidationFailed, new ValidationIssue("request", "identity_required"));
        }

        var issues = Validate(cancellation, out var kind);
        if (issues.Count > 0)
        {
            return Refused(context, CommandOutcome.ValidationFailed, [.. issues]);
        }

        if (await FenceAsync(context, cancellation, cancellationToken) is { } fenced)
        {
            return fenced;
        }

        var payloadHash = PayloadHash(cancellation);
        if (await PriorAsync(context, metadata, cancellation.CancellationId, payloadHash, cancellationToken) is { } prior)
        {
            return prior;
        }

        // The invoice was cancelled already, by another cancellation id: the same invoice is not reversed twice.
        var invoiceId = cancellation.InvoiceId;
        if (await dbContext.InvoiceCancellations.AsNoTracking()
            .AnyAsync(row => row.SourceKind == kind && row.InvoiceId == invoiceId, cancellationToken))
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                new ValidationIssue("invoiceId", AlreadyCancelledCode));
        }

        var items = await dbContext.OpenItems
            .Where(row => row.SourceKind == kind && row.SourceId == invoiceId)
            .OrderBy(row => row.DueOn).ThenBy(row => row.Id)
            .ToListAsync(cancellationToken);
        if (items.Count == 0)
        {
            return Refused(context, CommandOutcome.ValidationFailed, new ValidationIssue("invoiceId", NotAdmittedCode));
        }
        if (items.Any(row => row.Status == FinanceOpenItemStatuses.Cancelled))
        {
            // A concurrent cancellation committed between the receipt check above and this read: the receipt and the
            // status change are one transaction, so this is the same already-cancelled refusal, not an unknown shape.
            return Refused(context, CommandOutcome.ValidationFailed,
                new ValidationIssue("invoiceId", AlreadyCancelledCode));
        }
        if (items.Any(row => row.SourceVersion != cancellation.InvoiceVersion))
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                new ValidationIssue("invoiceVersion", VersionMismatchCode));
        }

        var itemIds = items.Select(row => row.Id).ToArray();
        // FX-F: an item with a proposed or approved party offset is not cancelled here; the offset is decided (or, once
        // the reversal slice exists, reversed) first. The refusal names the offset instead of an unknown stored shape.
        if (await dbContext.PartyOffsets.AsNoTracking().AnyAsync(row => row.Status != FinancePartyOffsetStatuses.Rejected
                && (itemIds.Contains(row.ReceivableOpenItemId) || itemIds.Contains(row.PayableOpenItemId)), cancellationToken))
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                new ValidationIssue("invoiceId", FinancePartyOffsetCodesV1.OpenItemHasOffset));
        }
        // KK-1b: an item a company card payment touched (recorded or cancelled) is not cancelled here: its dated read could not
        // prove both. The card payment stays the supplier debt's closing until the purchase side decides otherwise.
        if (await dbContext.CompanyCardSpends.AsNoTracking().AnyAsync(row => row.PayableOpenItemId != null
                && itemIds.Contains(row.PayableOpenItemId.Value), cancellationToken))
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                new ValidationIssue("invoiceId", FinanceCompanyCardCodesV1.OpenItemHasCardPayment));
        }
        var allocations = await dbContext.Allocations
            .Where(row => itemIds.Contains(row.OpenItemId) && row.Status == FinanceAllocationStatuses.Active)
            .OrderBy(row => row.Id)
            .ToListAsync(cancellationToken);
        // F3a / API-20: an active PAYMENT allocation on a payable is released the same way (warn, then confirm).
        var paymentAllocations = await dbContext.PaymentAllocations
            .Where(row => itemIds.Contains(row.OpenItemId) && row.Status == FinanceAllocationStatuses.Active)
            .OrderBy(row => row.Id)
            .ToListAsync(cancellationToken);
        // P2-f1c: an active ENDORSEMENT allocation (an endorsed customer instrument's F-03 allocation) is released the same way.
        var endorsementAllocations = await dbContext.CustomerInstrumentAllocations
            .Where(row => itemIds.Contains(row.OpenItemId) && row.Status == FinanceAllocationStatuses.Active)
            .OrderBy(row => row.Id)
            .ToListAsync(cancellationToken);
        if ((allocations.Count > 0 || paymentAllocations.Count > 0 || endorsementAllocations.Count > 0)
            && !cancellation.ReleaseActiveAllocations)
        {
            // The warning: the producer shows it and asks again with the confirmation (SAT-D96).
            return Refused(context, CommandOutcome.ValidationFailed,
                new ValidationIssue("invoiceId", HasAllocationsCode));
        }

        var now = timeProvider.GetUtcNow();
        foreach (var allocation in allocations)
        {
            var item = items.Single(row => row.Id == allocation.OpenItemId);
            var sourceState = await dbContext.SourceAllocationStates
                .SingleOrDefaultAsync(row => row.SourceId == allocation.SourceId, cancellationToken);
            if (sourceState is null)
            {
                dbContext.ChangeTracker.Clear();
                throw new InvalidOperationException("Stored allocation source state is missing.");
            }
            if (!FinanceExactDecimalText.TryParsePositive(allocation.AmountText, out var amount)
                || !FinanceExactDecimalText.TryParsePositive(FinanceAllocationSides.ItemAmount(allocation), out var itemAmount)
                || FinanceAllocationSides.ItemCurrency(allocation) != item.CurrencyId
                || !FinanceExactDecimalText.TryParseNonNegative(sourceState.UnallocatedAmountText, out var available)
                || !FinanceExactDecimalText.TryParseNonNegative(item.OutstandingAmountText, out var outstanding))
            {
                dbContext.ChangeTracker.Clear();
                return Refused(context, CommandOutcome.ValidationFailed,
                    new ValidationIssue("invoiceId", StoredStateNotUnderstoodCode));
            }
            var receiptSource = await dbContext.ReceiptDrafts.AsNoTracking().Where(x => x.Id == allocation.SourceId)
                .Select(x => new { x.CompanyAccountId, x.Version, x.Purpose }).SingleAsync(cancellationToken);
            var sourceAccount = receiptSource.CompanyAccountId;
            await FinancePartyBalanceAssignment.RestoreAsync(dbContext, FinanceBalanceAssignmentKinds.Receipt,
                allocation.SourceId, sourceAccount, allocation.AllocationAccountId, allocation.AmountText, cancellationToken);
            allocation.Status = FinanceAllocationStatuses.Released;
            allocation.Version = checked(allocation.Version + 1);
            allocation.ReleasedBy = context.ActorId;
            allocation.ReleasedAtUtc = now;
            allocation.ReleaseReason = cancellation.Reason;
            allocation.ReleaseEconomicDate = cancellation.EconomicDate;
            allocation.ReleaseCancellationId = cancellation.CancellationId;
            // FNS-D150: the advance part this allocation took goes back to the receipt's customer advance (released).
            FinanceAdvanceAllocationOutboxV1.ReceiptReleased(dbContext, context, allocation.SourceId, receiptSource.Version,
                receiptSource.Purpose, allocation, item, now);
            // FX-C: the released allocation's realized exchange difference is reversed in the same save (append-only).
            if (await FinanceRealizedExchangeDifferences.ReverseAsync(dbContext,
                    FinanceRealizedExchangeDifferenceSources.ReceiptAllocation, allocation.Id, cancellation.EconomicDate,
                    context.ActorId, now, cancellationToken) is { } exchangeReversal)
            {
                dbContext.RealizedExchangeDifferences.Add(exchangeReversal);
            }
            sourceState.UnallocatedAmountText = available.Add(amount).Text;
            sourceState.Version = checked(sourceState.Version + 1);
            sourceState.UpdatedBy = context.ActorId;
            sourceState.UpdatedAtUtc = now;
            item.OutstandingAmountText = outstanding.Add(itemAmount).Text;
            item.Status = FinanceOpenItemStatuses.Open;
        }
        foreach (var allocation in paymentAllocations)
        {
            var item = items.Single(row => row.Id == allocation.OpenItemId);
            var paymentState = await dbContext.PaymentAllocationStates
                .SingleOrDefaultAsync(row => row.PaymentId == allocation.PaymentId, cancellationToken);
            if (paymentState is null)
            {
                dbContext.ChangeTracker.Clear();
                throw new InvalidOperationException("Stored payment allocation state is missing.");
            }
            if (!FinanceExactDecimalText.TryParsePositive(allocation.AmountText, out var amount)
                || !FinanceExactDecimalText.TryParsePositive(FinanceAllocationSides.ItemAmount(allocation), out var itemAmount)
                || FinanceAllocationSides.ItemCurrency(allocation) != item.CurrencyId
                || !FinanceExactDecimalText.TryParseNonNegative(paymentState.UnallocatedAmountText, out var available)
                || !FinanceExactDecimalText.TryParseNonNegative(item.OutstandingAmountText, out var outstanding))
            {
                dbContext.ChangeTracker.Clear();
                return Refused(context, CommandOutcome.ValidationFailed,
                    new ValidationIssue("invoiceId", StoredStateNotUnderstoodCode));
            }
            var paymentSource = await dbContext.ManualBankPayments.AsNoTracking().Where(x => x.Id == allocation.PaymentId)
                .Select(x => new { x.CompanyAccountId, x.Version }).SingleAsync(cancellationToken);
            var sourceAccount = paymentSource.CompanyAccountId;
            await FinancePartyBalanceAssignment.RestoreAsync(dbContext, FinanceBalanceAssignmentKinds.Payment,
                allocation.PaymentId, sourceAccount, allocation.AllocationAccountId, allocation.AmountText, cancellationToken);
            allocation.Status = FinanceAllocationStatuses.Released;
            allocation.Version = checked(allocation.Version + 1);
            allocation.ReleasedBy = context.ActorId;
            allocation.ReleasedAtUtc = now;
            allocation.ReleaseReason = cancellation.Reason;
            allocation.ReleaseEconomicDate = cancellation.EconomicDate;
            allocation.ReleaseCancellationId = cancellation.CancellationId;
            // FNS-D150: the advance part this allocation took goes back to the supplier advance (released).
            FinanceAdvanceAllocationOutboxV1.PaymentReleased(dbContext, context, allocation.PaymentId, paymentSource.Version,
                allocation, item, now);
            // FX-C: the released allocation's realized exchange difference is reversed in the same save (append-only).
            if (await FinanceRealizedExchangeDifferences.ReverseAsync(dbContext,
                    FinanceRealizedExchangeDifferenceSources.PaymentAllocation, allocation.Id, cancellation.EconomicDate,
                    context.ActorId, now, cancellationToken) is { } exchangeReversal)
            {
                dbContext.RealizedExchangeDifferences.Add(exchangeReversal);
            }
            paymentState.UnallocatedAmountText = available.Add(amount).Text;
            paymentState.Version = checked(paymentState.Version + 1);
            paymentState.UpdatedBy = context.ActorId;
            paymentState.UpdatedAtUtc = now;
            item.OutstandingAmountText = outstanding.Add(itemAmount).Text;
            item.Status = FinanceOpenItemStatuses.Open;
        }
        var endorsementStates = new Dictionary<Guid, CustomerInstrumentAllocationStateRow>();
        foreach (var allocation in endorsementAllocations)
        {
            var item = items.Single(row => row.Id == allocation.OpenItemId);
            if (!endorsementStates.TryGetValue(allocation.InstrumentId, out var endorsementState))
            {
                endorsementState = await dbContext.CustomerInstrumentAllocationStates
                    .SingleOrDefaultAsync(row => row.InstrumentId == allocation.InstrumentId, cancellationToken);
                if (endorsementState is null)
                {
                    dbContext.ChangeTracker.Clear();
                    throw new InvalidOperationException("Stored endorsement allocation state is missing.");
                }

                endorsementStates.Add(allocation.InstrumentId, endorsementState);
            }

            // #1292 review A P3-2: the receipt / payment releases write the cancellation's date as it is (null for a legacy
            // request, possibly before the allocation). An endorsement allocation's release carries a date that is never
            // before the allocation's own (CK_CustomerInstrumentAllocations_Release), so the cancellation's date is used when
            // it is on or after the allocation's and the allocation's own date otherwise. The dated open-item read refuses a
            // release whose date differs from its cancellation's in both paths alike (fail closed, never a guessed history).
            FinanceAllocationMutation mutation;
            try
            {
                mutation = FinanceAllocationPolicy.ReleaseEndorsement(allocation, item, endorsementState, null,
                    cancellation.EconomicDate is { } releasedOn && releasedOn >= allocation.EconomicDate
                        ? releasedOn : allocation.EconomicDate);
            }
            catch (FinanceAllocationPolicyException)
            {
                dbContext.ChangeTracker.Clear();
                return Refused(context, CommandOutcome.ValidationFailed,
                    new ValidationIssue("invoiceId", StoredStateNotUnderstoodCode));
            }

            // P2-f1d (item 2): the endorsement credit returns to the beneficiary that spent it (the item's own positions are
            // cleared with the cancellation below, as for a receipt).
            var instrumentAccount = await dbContext.CustomerInstruments.AsNoTracking()
                .Where(row => row.Id == allocation.InstrumentId).Select(row => row.CompanyAccountId)
                .SingleAsync(cancellationToken);
            await CustomerInstrumentAllocationService.RestoreBeneficiaryAsync(dbContext, allocation, instrumentAccount, item,
                false, cancellationToken);
            var endorsementReleasedOn = cancellation.EconomicDate is { } cancelledOn && cancelledOn >= allocation.EconomicDate
                ? cancelledOn : allocation.EconomicDate;
            // The cancellation's own version step covers its automatic releases (the item is not bumped per release).
            CustomerInstrumentAllocationService.Release(allocation, item, endorsementState, mutation,
                CustomerInstrumentAllocationReleaseKind.InvoiceCancellation, context.ActorId, now, cancellation.Reason,
                endorsementReleasedOn, cancellation.CancellationId, bumpOpenItem: false);
            // P2-f1d (item 1): the released allocation's realized exchange difference is reversed in the same save.
            await CustomerInstrumentAllocationService.ReverseExchangeAsync(dbContext, allocation, endorsementReleasedOn, context.ActorId,
                now, cancellationToken);
        }

        foreach (var endorsementState in endorsementStates.Values)
        {
            endorsementState.Version = checked(endorsementState.Version + 1);
        }

        if (items.Any(row => row.Status != FinanceOpenItemStatuses.Open
            || !FinanceExactDecimalText.Equal(row.OutstandingAmountText, row.OriginalAmountText)))
        {
            // Something other than an active allocation reduced the item: not understood, nothing is written.
            dbContext.ChangeTracker.Clear();
            return Refused(context, CommandOutcome.ValidationFailed,
                new ValidationIssue("invoiceId", StoredStateNotUnderstoodCode));
        }

        foreach (var item in items)
        {
            dbContext.InvoiceCancellationItems.Add(new FinanceInvoiceCancellationItemRow
            {
                CompanyId = context.CompanyId,
                CancellationId = cancellation.CancellationId,
                OpenItemId = item.Id,
                ReversedAmountText = item.OriginalAmountText,
            });
            await FinancePartyBalanceAssignment.ClearAsync(dbContext, FinanceBalanceAssignmentKinds.OpenItem, item.Id, cancellationToken);
            item.Status = FinanceOpenItemStatuses.Cancelled;
            item.OutstandingAmountText = "0";
            item.Version = checked(item.Version + 1);
            item.UpdatedBy = context.ActorId;
            item.UpdatedAtUtc = now;
        }

        var result = new FinanceInvoiceOpenItemCancellationResultV1(CommandOutcome.Succeeded, itemIds, false,
            context.CorrelationId, []);
        dbContext.InvoiceCancellations.Add(new FinanceInvoiceCancellationRow
        {
            Id = cancellation.CancellationId,
            CompanyId = context.CompanyId,
            SourceKind = kind,
            InvoiceId = cancellation.InvoiceId,
            InvoiceVersion = cancellation.InvoiceVersion,
            Reason = cancellation.Reason,
            IdempotencyKeyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey),
            PayloadHash = payloadHash,
            ActorId = context.ActorId,
            ResultJson = JsonSerializer.Serialize(result, Json),
            CorrelationId = context.CorrelationId,
            CausationId = context.CausationId,
            CancelledAtUtc = now,
            EconomicDate = cancellation.EconomicDate,
        });
        // The authority is measured again right before the save: a grant withdrawn meanwhile writes nothing
        // (the audit draft is queued only after the fence, so a refusal leaves none behind).
        if (await FenceAsync(context, cancellation, cancellationToken) is { } late)
        {
            dbContext.ChangeTracker.Clear();
            return late;
        }
        Audit(context, metadata, cancellation, kind, items.Count, allocations.Select(row => row.Id).Concat(paymentAllocations.Select(row => row.Id))
            .Concat(endorsementAllocations.Select(row => row.Id)).ToArray());

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return result;
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException
            || exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            dbContext.ChangeTracker.Clear();
            return await PriorAsync(context, metadata, cancellation.CancellationId, payloadHash, cancellationToken)
                ?? Refused(context, CommandOutcome.VersionConflict, new ValidationIssue("request", "concurrent_change"));
        }
    }

    /// <summary>The pure shape rules; <paramref name="kind"/> follows the producer, as on admission.</summary>
    internal static IReadOnlyList<ValidationIssue> Validate(FinanceInvoiceOpenItemCancellationV1 cancellation,
        out string kind)
    {
        var issues = new List<ValidationIssue>();
        kind = cancellation.Producer switch
        {
            FinanceInvoiceProducerV1.Sales => FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment,
            FinanceInvoiceProducerV1.Purchasing => FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment,
            _ => string.Empty,
        };
        if (kind.Length == 0)
        {
            issues.Add(new ValidationIssue("producer", "finance_invoice_producer_invalid"));
        }
        if (cancellation.CancellationId == Guid.Empty || cancellation.InvoiceId == Guid.Empty)
        {
            issues.Add(new ValidationIssue("cancellation", "identity_required"));
        }
        if (!IsToken(cancellation.InvoiceVersion))
        {
            issues.Add(new ValidationIssue("invoiceVersion", "finance_invoice_version_invalid"));
        }
        if (string.IsNullOrWhiteSpace(cancellation.Reason)
            || cancellation.Reason.Length > FinanceInvoiceCancellationRules.ReasonMaximumLength
            || !string.Equals(cancellation.Reason, cancellation.Reason.Trim(), StringComparison.Ordinal)
            || cancellation.Reason.Any(char.IsControl))
        {
            issues.Add(new ValidationIssue("reason", "finance_invoice_cancellation_reason_invalid"));
        }
        if (cancellation.EconomicDate == default(DateOnly))
            issues.Add(new ValidationIssue("economicDate", "finance_invoice_cancellation_economic_date_invalid"));
        return issues;
    }

    private async Task<FinanceInvoiceOpenItemCancellationResultV1?> FenceAsync(FinanceContext context,
        FinanceInvoiceOpenItemCancellationV1 cancellation, CancellationToken cancellationToken)
    {
        if (!SameContext(context))
        {
            return Refused(context, CommandOutcome.Denied);
        }

        var decision = await authority.CheckAsync(context, cancellation.Producer, cancellation.InvoiceId,
            cancellationToken);
        if (decision != PermissionDecision.Allowed)
        {
            return decision == PermissionDecision.Denied
                ? Refused(context, CommandOutcome.Denied)
                : Refused(context, CommandOutcome.Unavailable,
                    new ValidationIssue("permission", "finance_invoice_cancellation_authority_unavailable"));
        }

        return SameContext(context) ? null : Refused(context, CommandOutcome.Denied);
    }

    /// <summary>
    /// The stored answer of this cancellation, found by key (ADR-011: same key, payload and actor replay; otherwise a
    /// conflict) or by <see cref="FinanceInvoiceOpenItemCancellationV1.CancellationId"/>: a resend under a new key, e.g.
    /// by another authorised user (SAT-D208), replays when its payload is the same and is refused when it is not.
    /// </summary>
    private async Task<FinanceInvoiceOpenItemCancellationResultV1?> PriorAsync(FinanceContext context,
        CommandMetadata metadata, Guid cancellationId, string payloadHash, CancellationToken cancellationToken)
    {
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var prior = await dbContext.InvoiceCancellations.AsNoTracking()
            .SingleOrDefaultAsync(row => row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (prior is not null)
        {
            return prior.PayloadHash != payloadHash || prior.ActorId != context.ActorId
                ? Refused(context, CommandOutcome.IdempotencyConflict)
                : Stored(prior);
        }

        prior = await dbContext.InvoiceCancellations.AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == cancellationId, cancellationToken);
        if (prior is null)
        {
            return null;
        }

        return prior.PayloadHash != payloadHash
            ? Refused(context, CommandOutcome.ValidationFailed,
                new ValidationIssue("cancellationId", CancellationIdentityConflictCode))
            : Stored(prior);
    }

    private static FinanceInvoiceOpenItemCancellationResultV1 Stored(FinanceInvoiceCancellationRow prior) =>
        (JsonSerializer.Deserialize<FinanceInvoiceOpenItemCancellationResultV1>(prior.ResultJson, Json)
            ?? throw new InvalidOperationException("Stored invoice cancellation result cannot be read."))
        with { IsReplay = true };

    private void Audit(FinanceContext context, CommandMetadata metadata, FinanceInvoiceOpenItemCancellationV1 cancellation,
        string kind, int itemCount, Guid[] releasedAllocationIds) =>
        auditEvents.Enqueue(new AuditEventDraft(
            context.CompanyId, "finance.invoice-open-items.cancelled.v1", EntityType,
            cancellation.CancellationId.ToString("D"), "Cancel", null, 1, AuditActorTypes.User, context.ActorId,
            envelope.PermissionCode, envelope.RoleCodes, "{}",
            JsonSerializer.Serialize(new
            {
                Producer = cancellation.Producer.ToString(),
                SourceKind = kind,
                cancellation.InvoiceId,
                cancellation.InvoiceVersion,
                OpenItemCount = itemCount,
                ReleasedAllocationIds = releasedAllocationIds,
            }, Json),
            cancellation.Reason,
            ApprovalContextJson: null, AuditAiInvolvement.None, AiContextJson: null,
            envelope.SourceChannel, envelope.ClientIpAddress, envelope.UserAgent,
            context.CorrelationId, context.CausationId, metadata.IdempotencyKey));

    internal static string PayloadHash(FinanceInvoiceOpenItemCancellationV1 cancellation) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            CommandName + "|" + JsonSerializer.Serialize(cancellation, Json)))).ToLowerInvariant();

    private static FinanceInvoiceOpenItemCancellationResultV1 Refused(FinanceContext context, CommandOutcome outcome,
        params ValidationIssue[] issues) =>
        new FinanceInvoiceOpenItemCancellationResultV1(outcome, [], false, context.CorrelationId, issues);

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
