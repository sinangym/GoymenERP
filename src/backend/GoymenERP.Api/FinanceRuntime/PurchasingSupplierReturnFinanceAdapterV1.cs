using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Api.FinanceRuntime;

/// <summary>
/// AG-080 host adapter: binds Purchasing's consumer port (<see cref="IPurchaseSupplierReturnFinancePortV1"/>) onto Finance's
/// invoice acceptance (kind SupplierReturn) and its installment read, the same shape as the Sales customer return adapter.
/// Until this binding a finalised supplier return invoice waited as FinancePending for ever.
/// <list type="bullet">
/// <item>The acceptance identity is the return document itself; Purchasing's idempotency key is passed through unchanged, so a
/// repeated offer (same key, same content) is Finance's stored replay and the return is credited once.</item>
/// <item>Only a succeeded Finance outcome is Admitted. A refusal carries Finance's FIRST issue code unchanged in
/// <c>Reason</c> (<c>finance_customer_return_allocation_*</c>, <c>finance_customer_return_identity_conflict</c>, ...): Purchasing
/// opens a new installment choice or finds the earlier acceptance only on those exact codes.</item>
/// <item>Denied and Unavailable are never an acceptance: Denied is reported as a refusal with its own reason (no Finance issue
/// exists), Unavailable as unavailable. The authority itself is the host's fresh measurement of
/// <c>purchasing.supplier-return-invoices.finalize</c> (<c>FinanceInvoiceAcceptanceAuthority</c>); nothing is granted here.</item>
/// </list>
/// </summary>
public sealed class PurchasingSupplierReturnFinanceAdapterV1(
    IFinanceInvoiceAcceptancePortV2 acceptance,
    IFinanceCustomerReturnInstallmentReadPortV2 installments) : IPurchaseSupplierReturnFinancePortV1
{
    /// <summary>A refusal Finance gave without an issue code.</summary>
    public const string RefusedReason = "finance_supplier_return_refused";

    /// <summary>The authority fence answered Denied: no Finance issue exists, the document stays FinancePending.</summary>
    public const string DeniedReason = "finance_supplier_return_acceptance_denied";

    public async Task<PurchaseSupplierReturnFinanceAnswerV1> OfferAsync(PurchaseSupplierReturnFinanceOfferV1 offer,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(offer);
        var result = await acceptance.AcceptAsync(
            new FinanceContext(offer.CompanyId, offer.ActorId, offer.CorrelationId, offer.CausationId),
            new CommandMetadata(offer.IdempotencyKey), ToAcceptance(offer), cancellationToken);
        return Map(result);
    }

    public async Task<PurchaseSupplierReturnInstallmentAnswerV1> ReadInstallmentsAsync(PurchaseSupplierReturnInstallmentQueryV1 query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var prefill = await installments.ReadAsync(
            new FinanceContext(query.CompanyId, query.ActorId, query.CorrelationId, query.CausationId),
            new FinanceCustomerReturnInstallmentQueryV2(FinanceInvoiceProducerV1.Purchasing, FinanceInvoiceAcceptanceKindV2.SupplierReturn,
                query.ReturnInvoiceId, query.OriginalInvoiceId, query.OriginalInvoiceVersion, query.Amount),
            cancellationToken);
        return Map(prefill);
    }

    internal static FinanceInvoiceAcceptanceV2 ToAcceptance(PurchaseSupplierReturnFinanceOfferV1 offer)
    {
        ArgumentNullException.ThrowIfNull(offer);
        return new FinanceInvoiceAcceptanceV2(
            offer.ReturnInvoiceId,
            FinanceInvoiceProducerV1.Purchasing,
            FinanceInvoiceAcceptanceKindV2.SupplierReturn,
            offer.ReturnInvoiceId,
            offer.DocumentVersion,
            offer.OriginalInvoiceId,
            offer.OriginalInvoiceVersion,
            offer.SupplierPartyId,
            offer.CompanyAccountId,
            offer.CurrencyId,
            offer.Amount,
            offer.FunctionalAmount,
            offer.BusinessDate,
            offer.Allocations is null
                ? null
                : [.. offer.Allocations.Select(item => new FinanceInvoiceAcceptanceAllocationV2(item.OpenItemId, item.Amount))]);
    }

    internal static PurchaseSupplierReturnFinanceAnswerV1 Map(FinanceInvoiceAcceptanceResultV2 result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var (outcome, reason) = Map(result.Outcome, result.Issues);
        return new PurchaseSupplierReturnFinanceAnswerV1(outcome, reason);
    }

    internal static PurchaseSupplierReturnInstallmentAnswerV1 Map(FinanceCustomerReturnInstallmentPrefillV2 prefill)
    {
        ArgumentNullException.ThrowIfNull(prefill);
        var (outcome, reason) = Map(prefill.Outcome, prefill.Issues);
        if (outcome != PurchaseInvoiceFinanceAdmissionOutcomeV1.Admitted)
            return new PurchaseSupplierReturnInstallmentAnswerV1(outcome, reason, null);
        // A malformed Finance answer (missing list, item or amount) is not an answer: Purchasing fails closed on Unavailable.
        if (prefill.Installments is null || prefill.Installments.Any(item => item is null)
            || prefill.AppliedAmount is null || prefill.AdvanceAmount is null)
            return new PurchaseSupplierReturnInstallmentAnswerV1(PurchaseInvoiceFinanceAdmissionOutcomeV1.Unavailable,
                PurchaseSupplierReturnFinanceAnswerV1.Unavailable.Reason, null);
        return new PurchaseSupplierReturnInstallmentAnswerV1(outcome, reason, new PurchaseSupplierReturnInvoiceInstallmentsV1(
            prefill.SelectionAllowed, prefill.AppliedAmount, prefill.AdvanceAmount,
            [.. prefill.Installments.Select(item => new PurchaseSupplierReturnInvoiceInstallmentV1(item.OpenItemId, item.DueOn,
                item.OriginalAmount, item.OutstandingAmount, item.PrefillAmount))]));
    }

    private static (PurchaseInvoiceFinanceAdmissionOutcomeV1 Outcome, string Reason) Map(CommandOutcome outcome,
        IReadOnlyList<ValidationIssue>? issues) => outcome switch
    {
        CommandOutcome.Succeeded => (PurchaseInvoiceFinanceAdmissionOutcomeV1.Admitted, string.Empty),
        CommandOutcome.ValidationFailed => (PurchaseInvoiceFinanceAdmissionOutcomeV1.Refused,
            issues is { Count: > 0 } && issues[0] is { } first && !string.IsNullOrWhiteSpace(first.Code) ? first.Code : RefusedReason),
        CommandOutcome.IdempotencyConflict => (PurchaseInvoiceFinanceAdmissionOutcomeV1.KeyConflict, "finance_idempotency_conflict"),
        CommandOutcome.VersionConflict => (PurchaseInvoiceFinanceAdmissionOutcomeV1.Retry, "finance_concurrent_change"),
        CommandOutcome.Denied => (PurchaseInvoiceFinanceAdmissionOutcomeV1.Refused, DeniedReason),
        _ => (PurchaseInvoiceFinanceAdmissionOutcomeV1.Unavailable, PurchaseSupplierReturnFinanceAnswerV1.Unavailable.Reason),
    };
}
