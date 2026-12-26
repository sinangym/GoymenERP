using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

public sealed record ManualBankPaymentBinding(string? MoneyOperation);

public sealed record ManualBankPaymentAuditEnvelopes(
    FinanceAuditEnvelope Draft,
    FinanceAuditEnvelope Approve,
    FinanceAuditEnvelope Record);

/// <summary>
/// R47 A-now manual outgoing bank payment. Draft and approval have no money effect. Only a successful,
/// explicitly confirmed final Record appends one outgoing event. Missing bank reference is allowed;
/// an unconfirmed result is not. The approver must differ from the preparer, while the separately
/// authorized final actor may be the approver or another authorized person. FNS-D87: a bank account never goes below
/// zero; the final Record asks <see cref="IFinanceTreasuryBalanceGuard"/> whether the account's current balance covers the
/// payment and refuses an insufficient or unknown answer (fail-closed) before anything is written.
/// </summary>
public sealed partial class ManualBankPaymentService(
    FinanceDbContext dbContext,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IFinancePermissionPort permissions,
    IFinancePartyAccountPort parties,
    IManualBankPaymentDocumentValidationPort documents,
    ISettingsPrerequisiteProvider settings,
    IFinanceRecordPeriodRule periodRule,
    IAuditEventCollector auditEvents,
    ManualBankPaymentBinding binding,
    ManualBankPaymentAuditEnvelopes envelopes,
    TimeProvider timeProvider,
    IFinanceTreasuryBalanceGuard balanceGuard,
    IAuditTransactionWriterV1? auditOwner = null,
    IFinanceDocumentNumberReservationV1? documentNumbers = null,
    IFinanceBankTransactionEvidenceV1? bankEvidence = null,
    IFinanceSupplierReturnPendingPortV1? supplierReturns = null,
    IFinanceCustomerCashUsePortV1? customerCashUses = null,
    IFinancePurchaseOrderReadPortV1? purchaseOrders = null) : IManualBankPaymentService, IManualBankPaymentPartyPendingReadV1
{
    public const string DraftCommand = "finance.manual-bank-payment.draft.save";
    public const string ApproveCommand = "finance.manual-bank-payment.approve";
    public const string RecordCommand = "finance.manual-bank-payment.record";

    private const string EntityType = "Finance.ManualBankPayment";
    private const int ApprovedBankAccountStatus = 2;
    private const int ApprovedCashAccountStatus = 2;
    private const int CashAccountPassivationChange = 1;
    private const int CashAccountChangePending = 1;
    private const int IdentityMaximumLength = 128;
    private const int PageSize = 50;
    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();

    public async Task<ManualBankPaymentCommandResult> DraftSaveAsync(
        FinanceContext context,
        CommandMetadata metadata,
        ManualBankPaymentDraftSaveRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(request);
        // FNS-D270: a refund draft reserves its amount from its save (a draft is approvable as it is), so its save is measured
        // in one transaction under the customer-account lock, like the approval and the record.
        if (customerCashUses is null || request.Preparation is not { Purpose: ManualBankPaymentPurpose.CustomerAdvanceRefund })
            return await DraftSaveCoreAsync(context, metadata, request, cancellationToken);
        return await FinanceTreasuryTransaction.ExecuteAsync(dbContext,
            () => DraftSaveCoreAsync(context, metadata, request, cancellationToken),
            () => Task.FromResult(Refused(context, CommandOutcome.Unavailable,
                Issue("money.amount", FinanceCustomerRefundCashUseGuard.UnavailableCode))),
            auditOwner, cancellationToken, result => result.Outcome == CommandOutcome.Succeeded);
    }

    private async Task<ManualBankPaymentCommandResult> DraftSaveCoreAsync(
        FinanceContext context,
        CommandMetadata metadata,
        ManualBankPaymentDraftSaveRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (!SameContext(context)) return Refused(context, CommandOutcome.Denied);
        if (await FenceAsync(context, FinanceAction.SaveManualBankPaymentDraft, request.PaymentId, cancellationToken)
            is { } denied) return denied;
        if (!ValidMetadata(context, metadata))
            return Refused(context, CommandOutcome.ValidationFailed, Issue("idempotencyKey", "idempotency_key_invalid"));

        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        // SINAN-CEVAP 7545246157: an undefined purpose value cannot be serialized into the payload hash, so it is a shape refusal
        // before it; a missing purpose is refused after the replay lookup (review B P3-2: a stored answer of the same key and
        // payload still replays) and before any read.
        if (request.Preparation is { Purpose: { } given }
            && given is not (ManualBankPaymentPurpose.SupplierPayment or ManualBankPaymentPurpose.CustomerAdvanceRefund))
            return Refused(context, CommandOutcome.ValidationFailed, Issue("purpose", PurposeRequiredCode));
        // E-35 / FNS-D206: an undefined treasury kind cannot be serialized into the payload hash either.
        if (request.Preparation is { TreasuryKind: { } kind }
            && kind is not (FinanceTreasuryAccountKindV1.Bank or FinanceTreasuryAccountKindV1.Cash))
            return Refused(context, CommandOutcome.ValidationFailed, Issue("treasuryKind", TreasuryKindInvalidCode));
        var payloadHash = Hash(request);
        if (await PriorAsync(context, DraftCommand, FinanceAction.SaveManualBankPaymentDraft, keyHash, payloadHash,
                cancellationToken) is { } prior) return prior;
        if (request.Preparation is { Purpose: null })
            return Refused(context, CommandOutcome.ValidationFailed, Issue("purpose", PurposeRequiredCode));
        if (!ManualBankPaymentValidator.IsValidDraftIdentity(request) || request.Preparation is null
            || request.Preparation.Money is null || request.Preparation.Profile is null)
            return Refused(context, CommandOutcome.ValidationFailed, Issue("paymentId", "payment_identity_invalid"));
        if (!ManualBankPaymentValidator.IsValidLinkedDocument(request.LinkedDocument))
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("linkedDocument", "finance_manual_bank_payment_document_invalid"));
        // FNS-D206: a cash payment has no bank; a bank reference on it would be a fact that never happened.
        if (IsCash(request.Preparation) && request.Preparation.BankReference is not null)
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("bankReference", CashBankReferenceNotAllowedCode));
        // FNS-D216: a cash payment is not dated after today's business day (not terminal: the key stays free).
        if (IsCash(request.Preparation)
            && FinanceCashMovementDate.Refusal(request.Preparation.OccurredOn, timeProvider.GetUtcNow()) is { } cashDate)
            return Refused(context, cashDate.Outcome, cashDate.Issue);
        // S10 bind: a passive customer's refund draft is measured under the passive party lock too (FinancePassivePartyGate);
        // it is taken FIRST, as the approval and the record take it (LockPaymentAccountFirstAsync), so every refund command
        // locks in one order — passive party account, payment, customer account — and two of them never wait on each other.
        if (request.Preparation.Purpose == ManualBankPaymentPurpose.CustomerAdvanceRefund
            && !await FinancePassivePartyGate.LockAccountAsync(dbContext, context.CompanyId, request.Preparation.CompanyAccountId,
                request.Preparation.Money.CurrencyId, cancellationToken))
            // Not granted (a timeout or the deadlock victim): the draft save's transaction rolls back and nothing is reserved,
            // so it is the refund's definite coded refusal, as for the customer-account lock below.
            return Refused(context, CommandOutcome.Unavailable,
                Issue("money.amount", FinanceCustomerRefundCashUseGuard.UnavailableCode));
        // Refund cancel/reject slice: a revised draft's own lock first (lock order: payment, then customer account).
        if (request.PaymentId is { } revisedId && !await FinanceCustomerRefundCashUseGuard.LockPaymentAsync(dbContext,
                context.CompanyId, revisedId, cancellationToken))
            return Refused(context, CommandOutcome.Unavailable,
                Issue("paymentId", FinanceCustomerRefundCashUseGuard.UnavailableCode));
        // FNS-D270: the customer-account lock (a refund draft reserves its amount); no-op outside a transaction.
        if (!await FinanceCustomerRefundCashUseGuard.LockAsync(dbContext, customerCashUses, context.CompanyId,
                request.Preparation.CompanyAccountId, (int?)request.Preparation.Purpose, cancellationToken))
            return Refused(context, CommandOutcome.Unavailable,
                Issue("money.amount", FinanceCustomerRefundCashUseGuard.UnavailableCode));

        ManualBankPaymentRow? row = null;
        if (request.PaymentId is { } paymentId)
        {
            row = await dbContext.ManualBankPayments.SingleOrDefaultAsync(candidate => candidate.Id == paymentId,
                cancellationToken);
            if (await FenceAsync(context, FinanceAction.SaveManualBankPaymentDraft, paymentId, cancellationToken)
                is { } afterRead) return afterRead;
            if (row is null)
                return await TerminalAsync(context, DraftCommand, FinanceAction.SaveManualBankPaymentDraft, keyHash,
                    payloadHash, null, Refused(context, CommandOutcome.ValidationFailed,
                        Issue("paymentId", "payment_not_found")), cancellationToken);
            if (VersionText(row.Version) != request.ExpectedVersion)
                return await TerminalAsync(context, DraftCommand, FinanceAction.SaveManualBankPaymentDraft, keyHash,
                    payloadHash, row.Id, Refused(context, CommandOutcome.VersionConflict,
                        Issue("expectedVersion", "version_conflict")), cancellationToken);
            if (row.Status != ManualBankPaymentStatuses.Draft)
                return Refused(context, CommandOutcome.ValidationFailed, Issue("paymentId", "payment_not_draft"));
        }

        var preparation = request.Preparation;
        var bank = await ReadEligibleTreasuryAsync(context, preparation, FinanceAction.SaveManualBankPaymentDraft,
            request.PaymentId, cancellationToken);
        if (bank.Result is { } bankFailure) return bankFailure;
        var party = await parties.GetAuthorizedAsync(context, preparation.PartyId, preparation.CompanyAccountId,
            cancellationToken);
        if (await FenceAsync(context, FinanceAction.SaveManualBankPaymentDraft, request.PaymentId, cancellationToken)
            is { } afterParty) return afterParty;
        if (party.Outcome != ReadOutcome.Found || party.Resource is null)
            return OwnerFailure(context, party.Outcome, "companyAccountId", "party_account_ineligible",
                "party_account_unavailable");

        if (await ValidatePreparationAsync(context, preparation, bank.View!, party.Resource, request.PaymentId,
                FinanceAction.SaveManualBankPaymentDraft, cancellationToken) is { } invalid) return invalid;
        // FNS-D270: the requested refund must fit the refundable money now (its own earlier reservation is not deducted twice).
        if (preparation.Purpose != ManualBankPaymentPurpose.SupplierPayment)
        {
            var reserve = await FinanceCustomerRefundCashUseGuard.RefusalAsync(dbContext, companyContext, customerCashUses,
                context.CompanyId, preparation.PartyId, preparation.CompanyAccountId, preparation.Money.CurrencyId,
                (int?)preparation.Purpose, preparation.Money.Amount, DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime),
                cancellationToken, row?.Id);
            if (await FenceAsync(context, FinanceAction.SaveManualBankPaymentDraft, request.PaymentId, cancellationToken)
                is { } afterReserve) return afterReserve;
            if (reserve is { } refused) return Refused(context, refused.Outcome, refused.Issue);
        }

        var linked = await ResolveLinkedDocumentAsync(context, request.LinkedDocument, request.PaymentId,
            cancellationToken);
        if (linked.Result is { } linkedFailure) return linkedFailure;

        var now = timeProvider.GetUtcNow();
        var before = row is null ? "{}" : AuditJson(row);
        var versionBefore = row?.Version;
        if (row is null)
        {
            row = new ManualBankPaymentRow
            {
                Id = Guid.NewGuid(),
                CompanyId = context.CompanyId,
                Version = 1,
                Status = ManualBankPaymentStatuses.Draft,
                PreparedBy = context.ActorId,
                PreparedAtUtc = now,
            };
            Apply(row, preparation, linked.Reference);
            dbContext.ManualBankPayments.Add(row);
        }
        else
        {
            Apply(row, preparation, linked.Reference);
            row.Version = checked(row.Version + 1);
        }

        var result = Succeeded(context, row);
        AddCommand(context, DraftCommand, keyHash, payloadHash, row.Id, result, now);
        Audit(context, metadata, row, envelopes.Draft,
            versionBefore is null ? "finance.manual-bank-payment.created.v1" : "finance.manual-bank-payment.updated.v1",
            versionBefore is null ? "Create" : "Update", versionBefore, before);
        if (await FenceAsync(context, FinanceAction.SaveManualBankPaymentDraft, row.Id, cancellationToken)
            is { } beforeSave) return beforeSave;
        return await SaveAsync(context, DraftCommand, FinanceAction.SaveManualBankPaymentDraft, keyHash, payloadHash,
            cancellationToken) ?? result;
    }

    public async Task<ManualBankPaymentCommandResult> ApproveAsync(
        FinanceContext context,
        CommandMetadata metadata,
        ApproveManualBankPaymentRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (!SameContext(context)) return Refused(context, CommandOutcome.Denied);
        if (await FenceAsync(context, FinanceAction.ApproveManualBankPayment, request.PaymentId, cancellationToken)
            is { } denied) return denied;
        if (!ValidMetadata(context, metadata))
            return Refused(context, CommandOutcome.ValidationFailed, Issue("idempotencyKey", "idempotency_key_invalid"));

        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var payloadHash = Hash(request);
        if (await PriorAsync(context, ApproveCommand, FinanceAction.ApproveManualBankPayment, keyHash, payloadHash,
                cancellationToken) is { } prior) return prior;
        if (ownedApprovalReplayOnly)
            return Refused(context, CommandOutcome.VersionConflict, Issue("request", "concurrent_change"));
        // Refund cancel/reject slice: the payment's own lock before its row (lock order: payment, then customer account).
        if (!await FinanceCustomerRefundCashUseGuard.LockPaymentAsync(dbContext, context.CompanyId, request.PaymentId,
                cancellationToken))
            return Refused(context, CommandOutcome.Unavailable,
                Issue("paymentId", FinanceCustomerRefundCashUseGuard.UnavailableCode));
        var row = await dbContext.ManualBankPayments.SingleOrDefaultAsync(candidate => candidate.Id == request.PaymentId,
            cancellationToken);
        if (await FenceAsync(context, FinanceAction.ApproveManualBankPayment, request.PaymentId, cancellationToken)
            is { } afterRead) return afterRead;
        if (row is null)
            return await TerminalAsync(context, ApproveCommand, FinanceAction.ApproveManualBankPayment, keyHash,
                payloadHash, null, Refused(context, CommandOutcome.ValidationFailed,
                    Issue("paymentId", "payment_not_found")), cancellationToken);
        if (VersionText(row.Version) != request.ExpectedVersion)
            return await TerminalAsync(context, ApproveCommand, FinanceAction.ApproveManualBankPayment, keyHash,
                payloadHash, row.Id, Refused(context, CommandOutcome.VersionConflict,
                    Issue("expectedVersion", "version_conflict")), cancellationToken);
        // S10: in the owned (serializable) approval transaction the customer-account lock comes first, before the other reads,
        // so two refunds of one customer are approved one after the other (the record re-checks under the same lock).
        if (!await FinanceCustomerRefundCashUseGuard.LockAsync(dbContext, customerCashUses, context.CompanyId, row.CompanyAccountId,
                row.Purpose, cancellationToken))
            return Refused(context, CommandOutcome.Unavailable,
                Issue("money.amount", FinanceCustomerRefundCashUseGuard.UnavailableCode));
        if (!ManualBankPaymentValidator.CanApprove(ToStatus(row.Status), row.PreparedBy, context.ActorId, request))
            return Refused(context, CommandOutcome.ValidationFailed, Issue("paymentId", "payment_approval_invalid"));
        // FNS-D118: a reviser of the draft is a preparer and cannot approve it.
        var revisedByApprover = await RevisedByAsync(row.Id, context.ActorId, cancellationToken);
        if (await FenceAsync(context, FinanceAction.ApproveManualBankPayment, row.Id, cancellationToken)
            is { } afterRevisers) return afterRevisers;
        if (revisedByApprover)
            return Refused(context, CommandOutcome.ValidationFailed, Issue("paymentId", "payment_approval_invalid"));
        // FNS-D65 / FNS-D34 (as for an expense payment): while the paying cash account is passive or its passivation waits for
        // a decision, no cash payment from it is approved. Not terminal: the same approval may be asked again later.
        if (row.TreasuryKind == TreasuryKinds.Cash)
        {
            var cash = await dbContext.CashAccounts.AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.Id == row.TreasuryAccountId, cancellationToken);
            if (await FenceAsync(context, FinanceAction.ApproveManualBankPayment, row.Id, cancellationToken)
                is { } afterCash) return afterCash;
            if (cash is null || cash.Status != ApprovedCashAccountStatus || PassivationPending(cash))
                return Refused(context, CommandOutcome.ValidationFailed, Issue("treasuryAccountId",
                    cash is not null && cash.Status == ApprovedCashAccountStatus
                        ? CashAccountPassivationPendingCode : CashAccountIneligibleCode));
        }
        // Pasif cari çekirdeği: an approved payment waits against the same balance, so it is measured when approved too.
        if (await ApprovalPassivePartyRefusalAsync(context, row, cancellationToken) is { } passive) return passive;
        // AG-080 / Q-06: a supplier payment may not pay goods already returned and awaiting their return invoice.
        if (await SupplierReturnRefusalAsync(context, FinanceAction.ApproveManualBankPayment, row, cancellationToken)
            is { } returned) return returned;
        // S10: cash a shipment used is not refunded (checked again, under the account lock, at record).
        if (await CustomerCashUseRefusalAsync(context, FinanceAction.ApproveManualBankPayment, row, cancellationToken)
            is { } usedByShipment) return usedByShipment;
        // FNS-D253 / FNS-D289: while the supplier owes a refund, a new advance needs an open order; what was seen stays in the approval.
        var refundDebt = await FinanceSupplierRefundDebt.PaymentRefusalAsync(dbContext, purchaseOrders, row, recording: false, cancellationToken);
        if (await FenceAsync(context, FinanceAction.ApproveManualBankPayment, row.Id, cancellationToken) is { } afterDebt) return afterDebt;
        if (refundDebt.Refusal is { } owes) return Refused(context, owes.Outcome, owes.Issue);

        var before = AuditJson(row);
        var versionBefore = row.Version;
        var now = timeProvider.GetUtcNow();
        row.Status = ManualBankPaymentStatuses.Approved;
        row.ApprovedBy = context.ActorId;
        row.ApprovedAtUtc = now;
        row.Version = checked(row.Version + 1);
        var result = Succeeded(context, row);
        AddCommand(context, ApproveCommand, keyHash, payloadHash, row.Id, result, now);
        Audit(context, metadata, row, envelopes.Approve, "finance.manual-bank-payment.approved.v1", "Approve",
            versionBefore, before, refundDebt.Debts.Any(x => !x.Total.IsZero)
                ? JsonSerializer.Serialize(new { supplierRefundDebt = FinanceSupplierRefundDebt.View(refundDebt.Debts) }, Json) : null);
        if (await FenceAsync(context, FinanceAction.ApproveManualBankPayment, row.Id, cancellationToken)
            is { } beforeSave) return beforeSave;
        return await SaveAsync(context, ApproveCommand, FinanceAction.ApproveManualBankPayment, keyHash, payloadHash,
            cancellationToken) ?? result;
    }

    public async Task<ManualBankPaymentCommandResult> RecordAsync(
        FinanceContext context,
        CommandMetadata metadata,
        RecordManualBankPaymentRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(request);
        if (!SameContext(context)) return Refused(context, CommandOutcome.Denied);
        if (await FenceAsync(context, FinanceAction.RecordManualBankPayment, request.PaymentId, cancellationToken)
            is { } denied) return denied;
        return await FinanceTreasuryTransaction.ExecuteAsync(dbContext,
            async () =>
            {
                // Pasif cari çekirdeği: the party account's lock is the transaction's first step (then the supplier-return
                // cap's, always in this order) — the payment's own row read by its key, then the lock.
                if (await LockPaymentAccountFirstAsync(context, request.PaymentId, cancellationToken) is { } locked)
                    return locked;
                var result = await RecordTreasuryCoreAsync(context, metadata, request, cancellationToken);
                return result.Outcome == CommandOutcome.Succeeded
                    ? await FenceAsync(context, FinanceAction.RecordManualBankPayment, request.PaymentId, cancellationToken) ?? result : result;
            },
            async () => await FenceAsync(context, FinanceAction.RecordManualBankPayment, request.PaymentId, cancellationToken)
                ?? Refused(context, CommandOutcome.Unavailable, Issue("treasuryAccountId", TreasuryBalanceAnswer.UnavailableCode)), auditOwner, cancellationToken, result => result.Outcome == CommandOutcome.Succeeded);
    }

    private async Task<ManualBankPaymentCommandResult> RecordTreasuryCoreAsync(
        FinanceContext context,
        CommandMetadata metadata,
        RecordManualBankPaymentRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (!SameContext(context)) return Refused(context, CommandOutcome.Denied);
        if (await FenceAsync(context, FinanceAction.RecordManualBankPayment, request.PaymentId, cancellationToken)
            is { } denied) return denied;
        if (!ValidMetadata(context, metadata))
            return Refused(context, CommandOutcome.ValidationFailed, Issue("idempotencyKey", "idempotency_key_invalid"));

        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var payloadHash = Hash(request);
        if (await PriorAsync(context, RecordCommand, FinanceAction.RecordManualBankPayment, keyHash, payloadHash,
                cancellationToken) is { } prior) return prior;
        // Refund cancel/reject slice: the payment's own lock before its row (the cancel takes it first too): one of them wins.
        if (!await FinanceCustomerRefundCashUseGuard.LockPaymentAsync(dbContext, context.CompanyId, request.PaymentId,
                cancellationToken))
            return Refused(context, CommandOutcome.Unavailable,
                Issue("paymentId", FinanceCustomerRefundCashUseGuard.UnavailableCode));
        var row = await dbContext.ManualBankPayments.SingleOrDefaultAsync(candidate => candidate.Id == request.PaymentId,
            cancellationToken);
        if (await FenceAsync(context, FinanceAction.RecordManualBankPayment, request.PaymentId, cancellationToken)
            is { } afterRead) return afterRead;
        if (row is null)
            return await TerminalAsync(context, RecordCommand, FinanceAction.RecordManualBankPayment, keyHash,
                payloadHash, null, Refused(context, CommandOutcome.ValidationFailed,
                    Issue("paymentId", "payment_not_found")), cancellationToken);
        if (VersionText(row.Version) != request.ExpectedVersion)
            return await TerminalAsync(context, RecordCommand, FinanceAction.RecordManualBankPayment, keyHash,
                payloadHash, row.Id, Refused(context, CommandOutcome.VersionConflict,
                    Issue("expectedVersion", "version_conflict")), cancellationToken);
        if (row.Status is ManualBankPaymentStatuses.Cancelled or ManualBankPaymentStatuses.Rejected)
            return await TerminalAsync(context, RecordCommand, FinanceAction.RecordManualBankPayment, keyHash,
                payloadHash, row.Id, Refused(context, CommandOutcome.VersionConflict,
                    Issue("status", ManualBankPaymentClosureProblemCodesV1.Closed)), cancellationToken);
        var recordIssues = ManualBankPaymentValidator.ValidateRecord(ToStatus(row.Status), request);
        if (recordIssues.Count > 0) return Refused(context, CommandOutcome.ValidationFailed, [.. recordIssues]);
        // S10: the customer-account lock the shipment payment gate takes first, before this serializable record reads anything else.
        if (!await FinanceCustomerRefundCashUseGuard.LockAsync(dbContext, customerCashUses, context.CompanyId, row.CompanyAccountId,
                row.Purpose, cancellationToken))
            return Refused(context, CommandOutcome.Unavailable,
                Issue("money.amount", FinanceCustomerRefundCashUseGuard.UnavailableCode));

        var preparation = Preparation(row);
        var bank = await ReadEligibleTreasuryAsync(context, preparation, FinanceAction.RecordManualBankPayment, row.Id,
            cancellationToken);
        if (bank.Result is { } bankFailure) return bankFailure;
        var party = await parties.GetAuthorizedAsync(context, row.PartyId, row.CompanyAccountId, cancellationToken);
        if (await FenceAsync(context, FinanceAction.RecordManualBankPayment, row.Id, cancellationToken)
            is { } afterParty) return afterParty;
        if (party.Outcome != ReadOutcome.Found || party.Resource is null)
            return OwnerFailure(context, party.Outcome, "companyAccountId", "party_account_ineligible",
                "party_account_unavailable");
        if (await ValidatePreparationAsync(context, preparation, bank.View!, party.Resource, row.Id,
                FinanceAction.RecordManualBankPayment, cancellationToken) is { } invalid) return invalid;

        var now = timeProvider.GetUtcNow();
        var period = await periodRule.CheckAsync(context, row.OccurredOn, row.ValueOn, now, cancellationToken);
        if (await FenceAsync(context, FinanceAction.RecordManualBankPayment, row.Id, cancellationToken)
            is { } afterPeriod) return afterPeriod;
        if (period.Outcome != RecordPeriodOutcome.Open)
            return Refused(context, period.Outcome == RecordPeriodOutcome.Unavailable
                ? CommandOutcome.Unavailable : CommandOutcome.ValidationFailed,
                Issue("occurredOn", period.Code ?? (period.Outcome == RecordPeriodOutcome.Unavailable
                    ? RecordPeriodAnswer.RuleUnavailableCode : RecordPeriodAnswer.PeriodNotOpenCode)));

        // FNS-D87 (with FNS-D11 / FNS-D22): the bank account's CURRENT balance at record time must cover the payment; a
        // payment that would take the account below zero is refused, never clipped. Credit use is not a negative bank
        // balance (it lives in separate credit accounts), so no overdraft exception applies here. FNS-D11: a cash payment
        // asks the cash account's own book (FNS-D6: in its own currency, never converted).
        var cashPayment = row.TreasuryKind == TreasuryKinds.Cash;
        // FNS-D216: the stored date is checked again at record: a cash payment is never recorded for a later day.
        if (cashPayment && FinanceCashMovementDate.Refusal(row.OccurredOn, now) is { } cashDate)
            return Refused(context, cashDate.Outcome, cashDate.Issue);
        TreasuryBalanceAnswer? balance;
        try
        {
            balance = await balanceGuard.CheckOutgoingAsync(context,
                cashPayment ? ExpensePaymentSourceKind.Cash : ExpensePaymentSourceKind.Bank, row.TreasuryAccountId,
                new MoneyText(row.AmountText, row.CurrencyId), cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            balance = null;
        }

        if (await FenceAsync(context, FinanceAction.RecordManualBankPayment, row.Id, cancellationToken)
            is { } afterBalance) return afterBalance;
        if (balance is null || balance.Outcome == TreasuryBalanceOutcome.Unavailable)
            return Refused(context, CommandOutcome.Unavailable,
                Issue("treasuryAccountId", TreasuryBalanceAnswer.UnavailableCode));
        if (balance.Outcome != TreasuryBalanceOutcome.Sufficient)
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("money.amount", TreasuryBalanceAnswer.InsufficientCode));
        // AG-080 / Q-06: read again right before the record; a return accepted pending after the approval refuses it here
        // (the approved payment stays approved and shows why).
        if (await SupplierReturnRefusalAsync(context, FinanceAction.RecordManualBankPayment, row, cancellationToken)
            is { } returned) return returned;
        // S10: under the customer-account lock the shipment payment gate takes first, a refund that would
        // give back cash a shipment used is refused (409); the approved payment stays approved and shows why.
        if (await CustomerCashUseRefusalAsync(context, FinanceAction.RecordManualBankPayment, row, cancellationToken)
            is { } usedByShipment) return usedByShipment;
        // FNS-D253: measured again, so of two approved payments only what still fits the debt is paid without an order.
        var refundDebt = await FinanceSupplierRefundDebt.PaymentRefusalAsync(dbContext, purchaseOrders, row, recording: true, cancellationToken);
        if (await FenceAsync(context, FinanceAction.RecordManualBankPayment, row.Id, cancellationToken) is { } afterDebt) return afterDebt;
        if (refundDebt.Refusal is { } owes) return Refused(context, owes.Outcome, owes.Issue);

        // A cash payment has no bank transaction to prove (as a cash expense payment).
        if (!cashPayment)
        {
            var facts = new FinanceBankTransactionRequestV1(context.CompanyId, row.TreasuryAccountId, row.CurrencyId,
                row.AmountText, row.OccurredOn, FinanceBankDirectionV1.Outgoing, FinanceBankSourceV1.ManualPayment, row.Id);
            var claim = await FinanceBankTransactionClaimV1.VerifyAndStageAsync(dbContext, bankEvidence, context, facts,
                async () => await FenceAsync(context, FinanceAction.RecordManualBankPayment, row.Id, cancellationToken) is null, cancellationToken);
            if (await FenceAsync(context, FinanceAction.RecordManualBankPayment, row.Id, cancellationToken) is { } afterBankProof) return afterBankProof;
            if (claim != FinanceBankClaimOutcomeV1.Staged)
                return Refused(context, FinanceBankTransactionClaimV1.OutcomeOf(claim),
                    Issue("treasuryAccountId", FinanceBankTransactionClaimV1.CodeOf(claim)));
        }
        var before = AuditJson(row);
        // FNS-D209: a cash payment takes its number from the separate cash payment series.
        var numbering = await FinanceDocumentNumbering.ReserveAsync(dbContext, documentNumbers, context, metadata,
            envelopes.Record, cashPayment ? SettingsFinanceDocumentPurposeV1.CashPaymentRecord
                : SettingsFinanceDocumentPurposeV1.ManualBankPaymentRecord, row.Id, row.OccurredOn, cancellationToken);
        if (await FenceAsync(context, FinanceAction.RecordManualBankPayment, row.Id, cancellationToken) is { } afterNumber) return afterNumber;
        if (numbering.Number is not { } number) return Refused(context,
            numbering.Denied ? CommandOutcome.Denied : CommandOutcome.Unavailable,
            Issue("documentNumber", numbering.Code ?? SettingsDocumentNumberSeriesProblemCodesV1.Unavailable));
        row.DocumentNumber = number.Number;
        row.DocumentNumberFormatVersion = number.FormatVersion;

        var versionBefore = row.Version;
        row.Status = ManualBankPaymentStatuses.Recorded;
        row.RecordedBy = context.ActorId;
        row.RecordedAtUtc = now;
        row.BankResultConfirmed = true;
        row.Version = checked(row.Version + 1);
        var moneyEvent = new OutgoingMoneyEventRow
        {
            Id = Guid.NewGuid(),
            CompanyId = context.CompanyId,
            PaymentId = row.Id,
            PartyId = row.PartyId,
            CompanyAccountId = row.CompanyAccountId,
            TreasuryAccountId = row.TreasuryAccountId,
            CurrencyId = row.CurrencyId,
            AmountText = row.AmountText,
            ProfileId = row.ProfileId,
            ProfileVersion = row.ProfileVersion,
            OccurredOn = row.OccurredOn,
            ValueOn = row.ValueOn,
            RecordedAtUtc = now,
            RecordedBy = context.ActorId,
            CorrelationId = context.CorrelationId,
            Purpose = row.Purpose,
            TreasuryKind = row.TreasuryKind,
        };
        dbContext.OutgoingMoneyEvents.Add(moneyEvent);
        // AG-078: the payment's party movement event, in this same save.
        FinancePartyMovementOutboxV1.PaymentRecorded(dbContext, context, row, moneyEvent);
        var result = Succeeded(context, row);
        AddCommand(context, RecordCommand, keyHash, payloadHash, row.Id, result, now);
        Audit(context, metadata, row, envelopes.Record, "finance.manual-bank-payment.recorded.v1", "Record",
            versionBefore, before);
        if (await FenceAsync(context, FinanceAction.RecordManualBankPayment, row.Id, cancellationToken)
            is { } beforeSave) return beforeSave;
        return await SaveAsync(context, RecordCommand, FinanceAction.RecordManualBankPayment, keyHash, payloadHash,
            cancellationToken) ?? result;
    }

    public Task<ReadResult<ManualBankPaymentPage>> ListAuthorizedAsync(
        FinanceContext context,
        string? cursor,
        CancellationToken cancellationToken) => ListAsync(context, null, cursor, cancellationToken);

    /// <inheritdoc cref="IManualBankPaymentPartyPendingReadV1.ListUnrecordedForPartyAsync"/>
    public Task<ReadResult<ManualBankPaymentPage>> ListUnrecordedForPartyAsync(
        FinanceContext context,
        Guid partyId,
        string? cursor,
        CancellationToken cancellationToken) => partyId == Guid.Empty
            ? Task.FromResult(new ReadResult<ManualBankPaymentPage>(ReadOutcome.NotFound, null))
            : ListAsync(context, partyId, cursor, cancellationToken);

    private async Task<ReadResult<ManualBankPaymentPage>> ListAsync(
        FinanceContext context,
        Guid? partyId,
        string? cursor,
        CancellationToken cancellationToken)
    {
        if (!SameContext(context)) return new ReadResult<ManualBankPaymentPage>(ReadOutcome.Denied, null);
        var decision = await permissions.CheckAsync(context, FinanceAction.ReadManualBankPayments, null, cancellationToken);
        if (decision != PermissionDecision.Allowed || !SameContext(context)) return ReadFailure<ManualBankPaymentPage>(decision);
        var query = dbContext.ManualBankPayments.AsNoTracking();
        if (partyId is { } party)
            // A cancelled or rejected request (refund cancel/reject slice) is not unrecorded work.
            query = query.Where(row => row.PartyId == party
                && (row.Status == ManualBankPaymentStatuses.Draft || row.Status == ManualBankPaymentStatuses.Approved));
        if (cursor is not null)
        {
            if (DraftListCursor.Decode(cursor, context.CompanyId) is not { } after)
                return new ReadResult<ManualBankPaymentPage>(ReadOutcome.NotFound, null);
            query = query.Where(row => row.PreparedAtUtc < after.CreatedAtUtc
                || (row.PreparedAtUtc == after.CreatedAtUtc && row.Id.CompareTo(after.Id) < 0));
        }
        var rows = await query.OrderByDescending(row => row.PreparedAtUtc).ThenByDescending(row => row.Id)
            .Take(PageSize + 1).ToListAsync(cancellationToken);
        var again = await permissions.CheckAsync(context, FinanceAction.ReadManualBankPayments, null, cancellationToken);
        if (again != PermissionDecision.Allowed || !SameContext(context)) return ReadFailure<ManualBankPaymentPage>(again);
        var page = rows.Take(PageSize).ToArray();
        var next = rows.Count > PageSize
            ? DraftListCursor.Encode(context.CompanyId, page[^1].PreparedAtUtc, page[^1].Id)
            : null;
        return new ReadResult<ManualBankPaymentPage>(
            ReadOutcome.Found,
            new ManualBankPaymentPage(context.CompanyId, page.Select(View).ToArray(), next));
    }

    public async Task<ReadResult<ManualBankPaymentView>> DetailAuthorizedAsync(
        FinanceContext context,
        Guid paymentId,
        CancellationToken cancellationToken)
    {
        if (!SameContext(context)) return new ReadResult<ManualBankPaymentView>(ReadOutcome.Denied, null);
        var decision = await permissions.CheckAsync(context, FinanceAction.ReadManualBankPayments, paymentId, cancellationToken);
        if (decision != PermissionDecision.Allowed || !SameContext(context)) return ReadFailure<ManualBankPaymentView>(decision);
        var row = await dbContext.ManualBankPayments.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == paymentId, cancellationToken);
        // FNS-D253: whoever decides sees what the supplier owes back; a paid or refund payment shows nothing.
        FinanceSupplierRefundDebtViewV1? refundDebt = null;
        if (row is not null && row.Status != ManualBankPaymentStatuses.Recorded
            && row.Purpose != (int)ManualBankPaymentPurpose.CustomerAdvanceRefund)
        {
            var debts = await FinanceSupplierRefundDebt.MeasureAsync(dbContext, purchaseOrders, context.CompanyId, row.PartyId, cancellationToken);
            if (debts is not { Count: 0 }) refundDebt = FinanceSupplierRefundDebt.View(debts);
        }
        var again = await permissions.CheckAsync(context, FinanceAction.ReadManualBankPayments, paymentId, cancellationToken);
        if (again != PermissionDecision.Allowed || !SameContext(context)) return ReadFailure<ManualBankPaymentView>(again);
        return row is null
            ? new ReadResult<ManualBankPaymentView>(ReadOutcome.NotFound, null)
            : new ReadResult<ManualBankPaymentView>(ReadOutcome.Found, View(row) with { SupplierRefundDebt = refundDebt });
    }

    /// <summary>A draft without a purpose (SINAN-CEVAP 7545246157).</summary>
    public const string PurposeRequiredCode = "manual_bank_payment_purpose_required";

    /// <summary>E-35 / FNS-D206: a treasury kind outside Bank and Cash.</summary>
    public const string TreasuryKindInvalidCode = "manual_payment_treasury_kind_invalid";

    /// <summary>FNS-D206: a cash payment carries no bank reference.</summary>
    public const string CashBankReferenceNotAllowedCode = "cash_payment_bank_reference_not_allowed";

    /// <summary>FNS-D34 / FNS-D206: the cash account is not an approved, active cash account in the payment's currency.</summary>
    public const string CashAccountIneligibleCode = "cash_account_ineligible";

    /// <summary>FNS-D65: the cash account's passivation waits for a decision.</summary>
    public const string CashAccountPassivationPendingCode = "cash_account_passivation_pending";

    internal static string Hash<T>(T request) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request, Json))))
            .ToLowerInvariant();

    private static bool IsCash(ManualBankPaymentPreparation preparation) =>
        preparation.TreasuryKind == FinanceTreasuryAccountKindV1.Cash;

    /// <summary>
    /// FNS-D34 / FNS-D65: why a cash account may not take a movement now (null when it may): it is missing, not approved
    /// (proposed, rejected or passive), or its passivation waits for a decision.
    /// </summary>
    internal static string? CashAccountRefusal(CashAccountRow? cash) =>
        cash is null || cash.Status != ApprovedCashAccountStatus ? CashAccountIneligibleCode
        : PassivationPending(cash) ? CashAccountPassivationPendingCode
        : null;

    /// <summary>FNS-D50: the cash account's passivation is proposed and not yet decided.</summary>
    private static bool PassivationPending(CashAccountRow cash) =>
        cash.ChangeKind == CashAccountPassivationChange && cash.ChangeStatus == CashAccountChangePending;

    /// <summary>
    /// The paying account: an eligible bank account, or (FNS-D206 / FNS-D34 / FNS-D65) an approved, active cash account in the
    /// payment's currency whose passivation does not wait for a decision. Either answers the shared preparation validator's
    /// account view.
    /// </summary>
    private async Task<(BankAccountView? View, ManualBankPaymentCommandResult? Result)> ReadEligibleTreasuryAsync(
        FinanceContext context,
        ManualBankPaymentPreparation preparation,
        FinanceAction action,
        Guid? paymentId,
        CancellationToken cancellationToken)
    {
        if (IsCash(preparation))
        {
            var cash = await dbContext.CashAccounts.AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.Id == preparation.TreasuryAccountId, cancellationToken);
            if (await FenceAsync(context, action, paymentId, cancellationToken) is { } cashFenced) return (null, cashFenced);
            if (cash is null || cash.Status != ApprovedCashAccountStatus || cash.CurrencyId != preparation.Money.CurrencyId)
                return (null, Refused(context, CommandOutcome.ValidationFailed,
                    Issue("treasuryAccountId", CashAccountIneligibleCode)));
            if (PassivationPending(cash))
                return (null, Refused(context, CommandOutcome.ValidationFailed,
                    Issue("treasuryAccountId", CashAccountPassivationPendingCode)));
            return (new BankAccountView(cash.Id, cash.CompanyId, cash.CurrencyId, cash.DisplayName,
                IsActive: true, IsUsableForReceipt: true, VersionText(cash.Version)), null);
        }

        var row = await dbContext.BankAccounts.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == preparation.TreasuryAccountId, cancellationToken);
        if (await FenceAsync(context, action, paymentId, cancellationToken) is { } fenced) return (null, fenced);
        if (row is null || row.Status != ApprovedBankAccountStatus || row.MoneyMovementEligible != true
            || row.CurrencyId != preparation.Money.CurrencyId || string.IsNullOrWhiteSpace(row.Iban))
            return (null, Refused(context, CommandOutcome.ValidationFailed,
                Issue("treasuryAccountId", "bank_account_ineligible")));
        return (new BankAccountView(row.Id, row.CompanyId, row.CurrencyId, row.DisplayName,
            IsActive: true, IsUsableForReceipt: true, VersionText(row.Version)), null);
    }

    private async Task<ManualBankPaymentCommandResult?> ValidatePreparationAsync(
        FinanceContext context,
        ManualBankPaymentPreparation preparation,
        BankAccountView bank,
        PartyAccountEligibility party,
        Guid? paymentId,
        FinanceAction action,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(binding.MoneyOperation))
            return Refused(context, CommandOutcome.Unavailable,
                Issue("profile", "finance_operation_mapping_unavailable"));
        // Pasif cari çekirdeği (FinancePassivePartyGate): a passive account is paid no more than the company owes it.
        var (eligible, passive) = await PassivePartyAsync(context, action, paymentId, party, preparation.PartyId,
            preparation.CompanyAccountId, preparation.Money, preparation.Purpose, cancellationToken);
        if (passive is not null) return passive;
        party = eligible;
        try
        {
            var receiptShape = new ReceiptPreparation(preparation.PartyId, preparation.CompanyAccountId,
                preparation.TreasuryAccountId, preparation.Money, preparation.Profile, preparation.OccurredOn,
                preparation.ValueOn, preparation.BankReference, preparation.Description);
            var issues = await new SettingsReceiptPrerequisites(settings).ValidatePreparationAsync(context,
                binding.MoneyOperation, receiptShape, bank, party, cancellationToken);
            if (await FenceAsync(context, action, paymentId, cancellationToken) is { } fenced) return fenced;
            return issues.Count == 0 ? null : Refused(context, CommandOutcome.ValidationFailed, [.. issues]);
        }
        catch (SettingsPrerequisiteException exception)
        {
            if (await FenceAsync(context, action, paymentId, cancellationToken) is { } fenced) return fenced;
            return exception.Code == "settings_access_denied"
                ? Refused(context, CommandOutcome.Denied)
                : Refused(context, CommandOutcome.Unavailable, Issue("profile", exception.Code));
        }
    }

    private async Task<(ManualBankPaymentLinkedDocument? Reference, ManualBankPaymentCommandResult? Result)>
        ResolveLinkedDocumentAsync(
            FinanceContext context,
            ManualBankPaymentLinkedDocumentRequest? requested,
            Guid? paymentId,
            CancellationToken cancellationToken)
    {
        if (requested is null) return (null, null);

        ManualBankPaymentDocumentValidationResult answer;
        try
        {
            answer = await documents.ValidateAsync(context, requested.DocumentId, requested.ExpectedVersion,
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (await FenceAsync(context, FinanceAction.SaveManualBankPaymentDraft, paymentId, cancellationToken)
                is { } fenced) return (null, fenced);
            return (null, Refused(context, CommandOutcome.Unavailable,
                Issue("linkedDocument", "finance_manual_bank_payment_document_unavailable")));
        }

        if (await FenceAsync(context, FinanceAction.SaveManualBankPaymentDraft, paymentId, cancellationToken)
            is { } afterOwner) return (null, afterOwner);
        if (answer is null) return (null, Refused(context, CommandOutcome.Unavailable,
            Issue("linkedDocument", "finance_manual_bank_payment_document_unavailable")));

        if (answer.Outcome == ManualBankPaymentDocumentValidationOutcome.Found)
        {
            var reference = answer.Reference;
            if (reference is null || reference.DocumentId == Guid.Empty
                || reference.DocumentId != requested.DocumentId
                || !ManualBankPaymentValidator.IsOpaqueVersion(reference.Version)
                || !string.Equals(reference.Version, requested.ExpectedVersion, StringComparison.Ordinal))
                return (null, Refused(context, CommandOutcome.Unavailable,
                    Issue("linkedDocument", "finance_manual_bank_payment_document_unavailable")));
            return (reference, null);
        }

        return answer.Outcome switch
        {
            ManualBankPaymentDocumentValidationOutcome.Invalid => (null, Refused(context,
                CommandOutcome.ValidationFailed,
                Issue("linkedDocument", "finance_manual_bank_payment_document_invalid"))),
            ManualBankPaymentDocumentValidationOutcome.Denied => (null, Refused(context, CommandOutcome.Denied)),
            ManualBankPaymentDocumentValidationOutcome.NotFound => (null, Refused(context,
                CommandOutcome.ValidationFailed,
                Issue("linkedDocument", "finance_manual_bank_payment_document_not_found"))),
            ManualBankPaymentDocumentValidationOutcome.VersionConflict => (null, Refused(context,
                CommandOutcome.VersionConflict,
                Issue("linkedDocument", "finance_manual_bank_payment_document_version_conflict"))),
            _ => (null, Refused(context, CommandOutcome.Unavailable,
                Issue("linkedDocument", "finance_manual_bank_payment_document_unavailable"))),
        };
    }

    private async Task<ManualBankPaymentCommandResult?> PriorAsync(
        FinanceContext context,
        string command,
        FinanceAction action,
        string keyHash,
        string payloadHash,
        CancellationToken cancellationToken)
    {
        var prior = await dbContext.Commands.AsNoTracking().SingleOrDefaultAsync(row =>
            row.CommandName == command && row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (await FenceAsync(context, action, prior?.ManualBankPaymentId, cancellationToken) is { } fenced) return fenced;
        if (prior is null) return null;
        if (prior.PayloadHash != payloadHash || prior.ActorId != context.ActorId)
            return Refused(context, CommandOutcome.IdempotencyConflict);
        var stored = JsonSerializer.Deserialize<ManualBankPaymentCommandResult>(prior.ResultJson, Json)
            ?? throw new InvalidOperationException("Kayitli odeme komut sonucu okunamadi.");
        return stored with { IsReplay = true };
    }

    private async Task<ManualBankPaymentCommandResult?> SaveAsync(
        FinanceContext context,
        string command,
        FinanceAction action,
        string keyHash,
        string payloadHash,
        CancellationToken cancellationToken)
    {
        if (command == ApproveCommand && ownedApprovalActive)
        {
            await SaveOwnedApprovalAsync(context, cancellationToken);
            return null;
        }
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException
            || exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            if (FinanceTreasuryTransaction.RequiresFullRollback(dbContext)) throw;
            dbContext.ChangeTracker.Clear();
            return await PriorAsync(context, command, action, keyHash, payloadHash, cancellationToken)
                ?? Refused(context, CommandOutcome.VersionConflict, Issue("request", "concurrent_change"));
        }
    }

    private async Task<ManualBankPaymentCommandResult?> SupplierReturnRefusalAsync(FinanceContext context, FinanceAction action,
        ManualBankPaymentRow row, CancellationToken cancellationToken)
    {
        // A customer advance refund pays no supplier invoice.
        if (row.Purpose == (int)ManualBankPaymentPurpose.CustomerAdvanceRefund) return null;
        // P1 (Q-06 item 4): the account lock first, so two payments of the same supplier account are measured in turn.
        if (supplierReturns is not null && !await FinanceSupplierReturnPaymentCap.LockAccountAsync(dbContext, context.CompanyId,
                row.CompanyAccountId, row.CurrencyId, cancellationToken))
            return Refused(context, CommandOutcome.Unavailable,
                Issue("money.amount", FinanceSupplierReturnPaymentCap.UnavailableCode));
        var refusal = await FinanceSupplierReturnPaymentCap.AccountRefusalAsync(dbContext, supplierReturns, context.CompanyId,
            row.PartyId, row.CompanyAccountId, row.CurrencyId, row.AmountText, cancellationToken, row.Id);
        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } fenced) return fenced;
        return refusal is { } found ? Refused(context, found.Outcome, found.Issue) : null;
    }

    private async Task<ManualBankPaymentCommandResult?> CustomerCashUseRefusalAsync(FinanceContext context, FinanceAction action,
        ManualBankPaymentRow row, CancellationToken cancellationToken)
    {
        var refusal = await FinanceCustomerRefundCashUseGuard.RefusalAsync(dbContext, companyContext, customerCashUses,
            context.CompanyId, row.PartyId, row.CompanyAccountId, row.CurrencyId, row.Purpose, row.AmountText,
            DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime), cancellationToken, row.Id);
        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } fenced) return fenced;
        return refusal is { } found ? Refused(context, found.Outcome, found.Issue) : null;
    }

    private async Task<ManualBankPaymentCommandResult> TerminalAsync(
        FinanceContext context,
        string command,
        FinanceAction action,
        string keyHash,
        string payloadHash,
        Guid? paymentId,
        ManualBankPaymentCommandResult refusal,
        CancellationToken cancellationToken)
    {
        AddCommand(context, command, keyHash, payloadHash, paymentId, refusal, timeProvider.GetUtcNow());
        if (await FenceAsync(context, action, paymentId, cancellationToken) is { } fenced) return fenced;
        return await SaveAsync(context, command, action, keyHash, payloadHash, cancellationToken) ?? refusal;
    }

    private async Task<ManualBankPaymentCommandResult?> FenceAsync(
        FinanceContext context,
        FinanceAction action,
        Guid? paymentId,
        CancellationToken cancellationToken)
    {
        if (!SameContext(context)) return Refused(context, CommandOutcome.Denied);
        var decision = await permissions.CheckAsync(context, action, paymentId, cancellationToken);
        if (decision != PermissionDecision.Allowed)
            return decision == PermissionDecision.Denied
                ? Refused(context, CommandOutcome.Denied)
                : Refused(context, CommandOutcome.Unavailable,
                    Issue("permission", "finance_permission_mapping_unavailable"));
        return SameContext(context) ? null : Refused(context, CommandOutcome.Denied);
    }

    /// <summary>
    /// FNS-D118 (SINAN_KARARLARI_2026-11-22_EK_SORULAR.md, E-55; YOL-D23), on P6 (maker != approver, SINAN_KARARLARI_2026-10-21)
    /// with No 103: as on orders, the preparer may revise the draft and an approver holding the approval permission decides.
    /// There is no separate "send for approval" step, so everyone who prepared or revised the draft is on the preparer's
    /// side: a successful draft save by the actor for this payment bars that actor from approving it. No other exclusion.
    /// The successful saves are the module's own command rows (one per accepted create/update, written with the row).
    /// </summary>
    private async Task<bool> RevisedByAsync(Guid paymentId, string actorId, CancellationToken cancellationToken)
    {
        var results = await dbContext.Commands.AsNoTracking()
            .Where(command => command.CommandName == DraftCommand && command.ManualBankPaymentId == paymentId
                && command.ActorId == actorId)
            .Select(command => command.ResultJson)
            .ToListAsync(cancellationToken);
        return results.Any(json =>
            (JsonSerializer.Deserialize<ManualBankPaymentCommandResult>(json, Json)
                ?? throw new InvalidOperationException("Kayitli manuel banka odemesi komut sonucu okunamadi.")).Outcome
            == CommandOutcome.Succeeded);
    }

    private void AddCommand(
        FinanceContext context,
        string command,
        string keyHash,
        string payloadHash,
        Guid? paymentId,
        ManualBankPaymentCommandResult result,
        DateTimeOffset now) => dbContext.Commands.Add(new FinanceCommandRow
        {
            CompanyId = context.CompanyId,
            CommandName = command,
            IdempotencyKeyHash = keyHash,
            ActorId = context.ActorId,
            PayloadHash = payloadHash,
            ManualBankPaymentId = paymentId,
            ResultJson = JsonSerializer.Serialize(result, Json),
            CorrelationId = context.CorrelationId,
            RecordedAtUtc = now,
        });

    private void Audit(
        FinanceContext context,
        CommandMetadata metadata,
        ManualBankPaymentRow row,
        FinanceAuditEnvelope envelope,
        string eventType,
        string operation,
        long? versionBefore,
        string before,
        string? approvalContext = null) => auditEvents.Enqueue(new AuditEventDraft(
            context.CompanyId,
            eventType,
            EntityType,
            row.Id.ToString("D"),
            operation,
            versionBefore,
            row.Version,
            AuditActorTypes.User,
            context.ActorId,
            envelope.PermissionCode,
            envelope.RoleCodes,
            before,
            AuditJson(row),
            "Manuel giden banka odemesi",
            ApprovalContextJson: approvalContext,
            AuditAiInvolvement.None,
            AiContextJson: null,
            envelope.SourceChannel,
            envelope.ClientIpAddress,
            envelope.UserAgent,
            context.CorrelationId,
            context.CausationId,
            metadata.IdempotencyKey));

    private bool SameContext(FinanceContext context) =>
        currentUser.IsAuthenticated && !string.IsNullOrWhiteSpace(currentUser.UserId)
        && currentUser.UserId == context.ActorId && companyContext.IsResolved
        && companyContext.CompanyId != Guid.Empty && companyContext.CompanyId == context.CompanyId
        && currentUser.CanAccessCompany(context.CompanyId);

    private static bool ValidMetadata(FinanceContext context, CommandMetadata metadata) =>
        !string.IsNullOrWhiteSpace(metadata.IdempotencyKey)
        && metadata.IdempotencyKey == metadata.IdempotencyKey.Trim()
        && metadata.IdempotencyKey.Length <= IdentityMaximumLength
        && context.ActorId.Length <= IdentityMaximumLength
        && context.CorrelationId.Length <= IdentityMaximumLength;

    private static ManualBankPaymentStatus ToStatus(int status) => status switch
    {
        ManualBankPaymentStatuses.Draft => ManualBankPaymentStatus.Draft,
        ManualBankPaymentStatuses.Approved => ManualBankPaymentStatus.Approved,
        ManualBankPaymentStatuses.Recorded => ManualBankPaymentStatus.Recorded,
        ManualBankPaymentStatuses.Cancelled => ManualBankPaymentStatus.Cancelled,
        ManualBankPaymentStatuses.Rejected => ManualBankPaymentStatus.Rejected,
        _ => throw new InvalidOperationException("Bilinmeyen odeme durumu."),
    };

    private static void Apply(ManualBankPaymentRow row, ManualBankPaymentPreparation preparation,
        ManualBankPaymentLinkedDocument? linkedDocument)
    {
        row.PartyId = preparation.PartyId;
        row.CompanyAccountId = preparation.CompanyAccountId;
        row.TreasuryAccountId = preparation.TreasuryAccountId;
        row.CurrencyId = preparation.Money.CurrencyId;
        row.AmountText = preparation.Money.Amount;
        row.ProfileId = preparation.Profile.ProfileId;
        row.ProfileVersion = preparation.Profile.Version;
        row.OccurredOn = preparation.OccurredOn;
        row.ValueOn = preparation.ValueOn;
        row.BankReference = preparation.BankReference;
        row.Description = preparation.Description;
        row.LinkedDocumentId = linkedDocument?.DocumentId;
        row.LinkedDocumentVersion = linkedDocument?.Version;
        row.Purpose = preparation.Purpose is { } purpose ? (int)purpose : null;
        row.TreasuryKind = IsCash(preparation) ? TreasuryKinds.Cash : TreasuryKinds.Bank;
    }

    private static ManualBankPaymentPreparation Preparation(ManualBankPaymentRow row) => new ManualBankPaymentPreparation(
        row.PartyId, row.CompanyAccountId, row.TreasuryAccountId,
        new MoneyText(row.AmountText, row.CurrencyId), new ProfileReference(row.ProfileId, row.ProfileVersion),
        row.OccurredOn, row.ValueOn, row.BankReference, row.Description,
        row.Purpose is { } purpose ? (ManualBankPaymentPurpose)purpose : null,
        // The bank payload stays unchanged (null); only a cash payment names its kind.
        row.TreasuryKind == TreasuryKinds.Cash ? FinanceTreasuryAccountKindV1.Cash : null);

    private static ManualBankPaymentView View(ManualBankPaymentRow row) => new ManualBankPaymentView(
        row.Id, row.CompanyId, ToStatus(row.Status), Preparation(row),
        row.LinkedDocumentId is { } documentId
            ? new ManualBankPaymentLinkedDocument(documentId, row.LinkedDocumentVersion!)
            : null,
        row.PreparedBy, row.PreparedAtUtc,
        row.ApprovedBy, row.ApprovedAtUtc, row.RecordedBy, row.RecordedAtUtc, row.BankResultConfirmed,
        VersionText(row.Version), FinanceDocumentNumbering.View(row),
        row.ClosedBy is { } closedBy && row.ClosedAtUtc is { } closedAt
            ? new ManualBankPaymentClosureV1(closedBy, closedAt, row.ClosedReason) : null);

    private static ManualBankPaymentCommandResult Succeeded(FinanceContext context, ManualBankPaymentRow row) =>
        new ManualBankPaymentCommandResult(
            CommandOutcome.Succeeded, View(row), IsReplay: false, context.CorrelationId, []);

    private static ManualBankPaymentCommandResult Refused(
        FinanceContext context,
        CommandOutcome outcome,
        params ValidationIssue[] issues) => new ManualBankPaymentCommandResult(
            outcome, null, IsReplay: false, context.CorrelationId, issues);

    private static ReadResult<T> ReadFailure<T>(PermissionDecision decision) where T : class =>
        new ReadResult<T>(
            decision == PermissionDecision.Unavailable ? ReadOutcome.Unavailable : ReadOutcome.Denied,
            null);

    /// <summary>
    /// Pasif cari çekirdeği: a passive party account is paid no more than the company still owes it on open payable items
    /// (a customer advance refund: no more than its own unallocated receipts), less what is already given or approved. An active account, or an answer for another company,
    /// party or account (the validator refuses that), passes through unchanged; a passive one that fits is handed on as
    /// eligible. In the record transaction the account lock is held to the commit.
    /// </summary>
    private async Task<(PartyAccountEligibility Party, ManualBankPaymentCommandResult? Refusal)> PassivePartyAsync(
        FinanceContext context, FinanceAction action, Guid? paymentId, PartyAccountEligibility party, Guid partyId,
        Guid companyAccountId, MoneyText money, ManualBankPaymentPurpose? purpose, CancellationToken cancellationToken)
    {
        if (!FinancePassivePartyGate.IsPassive(party.IsActive, party.IsPartyActive) || party.CompanyId != context.CompanyId
            || party.PartyId != partyId
            || party.CompanyAccountId != companyAccountId)
            return (party, null);
        var refusal = await FinancePassivePartyGate.RefusalAsync(dbContext, context.CompanyId, partyId, companyAccountId,
            money.CurrencyId, money.Amount, purpose == ManualBankPaymentPurpose.CustomerAdvanceRefund
                ? FinancePassivePartyGate.Direction.OutgoingRefund
                : FinancePassivePartyGate.Direction.Outgoing, "money.amount", paymentId, cancellationToken,
            // S10 / FNS-D270: a passive customer's refund is measured by the one refundable-money measure, with the same
            // host-composed cash-use owner and business day as the active refund gate (CustomerCashUseRefusalAsync).
            new FinancePassivePartyGate.RefundMeasure(companyContext, customerCashUses,
                DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime)));
        if (await FenceAsync(context, action, paymentId, cancellationToken) is { } fenced) return (party, fenced);
        return refusal is { } found
            ? (party, Refused(context, found.Outcome, found.Issue))
            : (party with { IsActive = true, IsPartyActive = true }, null);
    }

    /// <summary>
    /// The party account's lock as the first step of the record's or the approval's transaction: the payment's own row read
    /// by its key (a key lock only), then the account lock, before any range is read. Null when taken or nothing to lock.
    /// </summary>
    internal async Task<ManualBankPaymentCommandResult?> LockPaymentAccountFirstAsync(FinanceContext context, Guid paymentId,
        CancellationToken cancellationToken)
    {
        var scope = await dbContext.ManualBankPayments.AsNoTracking().Where(row => row.Id == paymentId)
            .Select(row => new { row.CompanyAccountId, row.CurrencyId }).SingleOrDefaultAsync(cancellationToken);
        return scope is null || await FinancePassivePartyGate.LockAccountAsync(dbContext, context.CompanyId,
                scope.CompanyAccountId, scope.CurrencyId, cancellationToken)
            ? null
            : Refused(context, CommandOutcome.Unavailable, Issue("money.amount", FinancePassivePartyGate.UnavailableCode));
    }

    /// <summary>The approval's own read of the party account, measured by <see cref="PassivePartyAsync"/>.</summary>
    private async Task<ManualBankPaymentCommandResult?> ApprovalPassivePartyRefusalAsync(FinanceContext context,
        ManualBankPaymentRow row, CancellationToken cancellationToken)
    {
        const FinanceAction action = FinanceAction.ApproveManualBankPayment;
        var party = await parties.GetAuthorizedAsync(context, row.PartyId, row.CompanyAccountId, cancellationToken);
        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } fenced) return fenced;
        // The approval never refused on the party account before; an answer it cannot use is left to the record, which
        // reads the account again and refuses there.
        if (party.Outcome != ReadOutcome.Found || party.Resource is null) return null;
        var (_, refusal) = await PassivePartyAsync(context, action, row.Id, party.Resource, row.PartyId,
            row.CompanyAccountId, new MoneyText(row.AmountText, row.CurrencyId), (ManualBankPaymentPurpose?)row.Purpose,
            cancellationToken);
        return refusal;
    }

    private static ManualBankPaymentCommandResult OwnerFailure(
        FinanceContext context,
        ReadOutcome outcome,
        string field,
        string notFoundCode,
        string unavailableCode) => outcome switch
        {
            ReadOutcome.Denied => Refused(context, CommandOutcome.Denied),
            ReadOutcome.NotFound => Refused(context, CommandOutcome.ValidationFailed, Issue(field, notFoundCode)),
            _ => Refused(context, CommandOutcome.Unavailable, Issue(field, unavailableCode)),
        };

    private static string VersionText(long version) => version.ToString(CultureInfo.InvariantCulture);
    private static ValidationIssue Issue(string field, string code) => new ValidationIssue(field, code);

    private static string AuditJson(ManualBankPaymentRow row) => JsonSerializer.Serialize(new
    {
        row.Id,
        documentNumber = FinanceDocumentNumbering.View(row),
        version = VersionText(row.Version),
        status = ToStatus(row.Status).ToString(),
        row.PartyId,
        row.CompanyAccountId,
        row.TreasuryAccountId,
        row.CurrencyId,
        row.OccurredOn,
        row.ValueOn,
        purpose = row.Purpose,
        treasuryKind = row.TreasuryKind,
        profile = new { row.ProfileId, row.ProfileVersion },
        row.PreparedBy,
        row.ApprovedBy,
        row.RecordedBy,
        row.BankResultConfirmed,
        row.ClosedBy,
        row.ClosedReason,
    }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
}

public sealed class UnavailableManualBankPaymentDocumentValidationPort
    : IManualBankPaymentDocumentValidationPort
{
    public Task<ManualBankPaymentDocumentValidationResult> ValidateAsync(
        FinanceContext context,
        Guid documentId,
        string expectedVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new ManualBankPaymentDocumentValidationResult(
            ManualBankPaymentDocumentValidationOutcome.Unavailable, null));
    }
}
