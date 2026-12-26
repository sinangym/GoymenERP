using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// FNS-D150: which part of a payment or receipt is an advance. Finance says it; an account number comes only from the approved mapping
/// (purpose <c>party-advance</c>). The advance part goes to the advance account and the rest to the party.
/// </summary>
internal static class AccountingAdvanceVoucherRulesV1
{
    internal const string CustomerReceipt = "customer-receipt";
    internal const string CustomerRefund = "customer-advance-refund";
    internal const string SupplierPayment = "supplier-payment";
    internal const string SupplierAdvance = "supplier-advance";
    internal const string Unspecified = "unspecified";
    internal const string AppliedStep = "-applied";
    internal const string ReleasedStep = "-released";

    /// <summary>FNS-D263: the direction of the money a supplier returned beyond its advance.</summary>
    internal const string RefundExcess = "advance-refund-excess";

    /// <summary>The values of an offset's <c>AdvanceSide</c> whose voucher is made by the advance allocation itself.</summary>
    internal static bool IsBookedByAllocation(string? advanceSide) => advanceSide is "receivable" or "payable";

    /// <summary>Why the advance part keeps this document waiting; null when it can be booked. A document without the fields is booked as before.</summary>
    internal static string? WaitingReason(AccountingSourceDocumentAdmissionRequestV1 request, AccountingFinanceDocumentV1 finance)
    {
        if (request.DocumentKind == AccountingSourceDocumentKindsV1.PartyOffset)
        {
            return finance.AdvanceSide is null ? null : AccountingSourceDocumentAdmissionReasonsV1.AdvanceOffsetPending;
        }

        if (request.DocumentKind == AccountingSourceDocumentKindsV1.AdvanceAllocation && AllocationKeys(finance.Step) is null)
        {
            return finance.Step is RefundExcess + AppliedStep or RefundExcess + ReleasedStep
                ? AccountingSourceDocumentAdmissionReasonsV1.AdvanceRefundExcessPending : AccountingSourceDocumentAdmissionReasonsV1.AdvanceDirectionPending;
        }

        if (AccountingSourceDocumentKindsV1.HoldsKnownAdvance(request.DocumentKind))
        {
            return HasKnownAdvance(finance.PaymentPurpose, finance.AdvanceAmount) ? AccountingSourceDocumentAdmissionReasonsV1.AdvanceRulePending
                : request.DocumentKind == AccountingSourceDocumentKindsV1.PartyBankReceipt && finance.ReversesSourceId is null
                    && !IsPersonsBankReceipt(finance.PaymentPurpose, finance.AdvanceAmount)
                    ? AccountingSourceDocumentAdmissionReasonsV1.PaymentPurposePending : null;
        }

        if (!AccountingSourceDocumentKindsV1.CarriesAdvance(request.DocumentKind) || (finance.PaymentPurpose is null && finance.AdvanceAmount is null))
        {
            return null;
        }

        var receipt = request.DocumentKind == AccountingSourceDocumentKindsV1.PartyCashReceipt;
        if (receipt ? finance.PaymentPurpose != CustomerReceipt : finance.PaymentPurpose is not (CustomerRefund or SupplierPayment or SupplierAdvance))
        {
            return AccountingSourceDocumentAdmissionReasonsV1.PaymentPurposePending;
        }

        if (!TryAmounts(request, finance, out var total, out var advance))
        {
            return AccountingSourceDocumentAdmissionReasonsV1.AdvanceAmountPending;
        }

        // A refund gives back an advance; the rest of a partial one belongs to no known account. A partial foreign advance has no TL of its own.
        return advance == total ? null
            : finance.PaymentPurpose == CustomerRefund ? AccountingSourceDocumentAdmissionReasonsV1.AdvanceAmountPending
            : advance != 0m && request.CurrencyId != SettingsCurrencyIdentitiesV1.TurkishLira
                ? AccountingSourceDocumentAdmissionReasonsV1.FinanceAdvanceTlPending : null;
    }

    /// <summary>Finance named an advance: a part above zero, or a purpose that is one by itself.</summary>
    internal static bool HasKnownAdvance(string? purpose, string? advanceAmount) => purpose is SupplierAdvance or CustomerRefund
        || AccountingSourceDocumentAmountsV1.TryParse(advanceAmount, out var part) && part > 0m;

    /// <summary>
    /// A person's own draft credits all of a bank receipt to the customer, so only a receipt from a customer (or one that says nothing about
    /// its purpose) takes that path. Any other purpose, one this version does not know included, is held in sight.
    /// </summary>
    internal static bool IsPersonsBankReceipt(string? purpose, string? advanceAmount) =>
        purpose is null or CustomerReceipt or Unspecified && !HasKnownAdvance(purpose, advanceAmount);

    /// <summary>The TL part of an admitted document that goes to the advance account.</summary>
    internal static decimal AdvanceTl(AccountingSourceDocumentAdmissionRequestV1 request, AccountingFinanceDocumentV1 finance, decimal functionalAmount) =>
        !AccountingSourceDocumentKindsV1.CarriesAdvance(request.DocumentKind) || !TryAmounts(request, finance, out var total, out var advance) ? 0m
            : advance == total ? functionalAmount : advance;

    /// <summary>The mapping key of the advance account a payment or receipt uses.</summary>
    internal static string AdvanceKey(string? paymentPurpose) => paymentPurpose is CustomerReceipt or CustomerRefund
        ? AccountingPostingAccountMappingKeysV1.CustomerAdvance : AccountingPostingAccountMappingKeysV1.SupplierAdvance;

    /// <summary>The advance and party keys of an allocation: a customer's advance pays its receivable, a supplier's advance its payable.</summary>
    internal static (string Debit, string Credit)? AllocationKeys(string? step) => step switch
    {
        "customer-advance-applied" => (AccountingPostingAccountMappingKeysV1.CustomerAdvance, AccountingPostingAccountMappingKeysV1.CustomerReceivable),
        "customer-advance-released" => (AccountingPostingAccountMappingKeysV1.CustomerReceivable, AccountingPostingAccountMappingKeysV1.CustomerAdvance),
        "supplier-advance-applied" => (AccountingPostingAccountMappingKeysV1.SupplierPayable, AccountingPostingAccountMappingKeysV1.SupplierAdvance),
        "supplier-advance-released" => (AccountingPostingAccountMappingKeysV1.SupplierAdvance, AccountingPostingAccountMappingKeysV1.SupplierPayable),
        _ => null,
    };

    private static bool TryAmounts(AccountingSourceDocumentAdmissionRequestV1 request, AccountingFinanceDocumentV1 finance, out decimal total, out decimal advance)
    {
        advance = 0m;
        return AccountingSourceDocumentAmountsV1.TryParse(request.DocumentTotals.Payable, out total) && finance.AdvanceAmount is not null
            && AccountingSourceDocumentAmountsV1.TryParse(finance.AdvanceAmount, out advance) && advance >= 0m && advance <= total;
    }
}
