using GoymenERP.Modules.Accounting.Application.Contracts;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// AG-080: the voucher plan of a supplier return invoice: the purchase plan of the returned amounts with its sides swapped (debit
/// payable, credit inventory or expense per line, credit input VAT per rate). Only the VAT that was not withheld is corrected; the
/// withheld part is not reversed (Q-06). Until the accountant confirms that rule a return with withholding waits.
/// Pure and not used yet: the consumer holds every return as <c>posting_rule_pending</c> until its rule is approved.
/// </summary>
internal static class AccountingSupplierReturnVoucherPlanV1
{
    internal const string DocumentKind = AccountingSourceDocumentKindsV1.SupplierReturnInvoice;

    internal static AccountingSourceDocumentPlanV1 Plan(AccountingSourceDocumentAdmissionRequestV1 request, bool withholdingRuleConfirmed = false)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.DocumentKind != DocumentKind)
        {
            return AccountingSourceDocumentPlanV1.Refuse(AccountingSourceDocumentAdmissionReasonsV1.DocumentKindUnsupported);
        }

        var purchase = AccountingSourceDocumentVoucherPlanV1.Plan(request with { DocumentKind = AccountingSourceDocumentKindsV1.PurchaseInvoice });
        if (purchase.RefusalReason is not null)
        {
            return purchase;
        }

        if (!withholdingRuleConfirmed && purchase.Lines.Any(line => line.MappingKey == AccountingPostingAccountMappingKeysV1.WithholdingPayable))
        {
            return AccountingSourceDocumentPlanV1.Refuse(AccountingSourceDocumentAdmissionReasonsV1.WithholdingCounterPending);
        }

        // The purchase plan has already read every amount of these lines.
        var withheld = request.Lines.ToLookup(line => line.VatRateCode, StringComparer.Ordinal);
        return purchase with
        {
            Lines = purchase.Lines.Where(line => line.MappingKey != AccountingPostingAccountMappingKeysV1.WithholdingPayable)
                .Select(line => line with
                {
                    Side = line.Side == AccountingSourceDocumentSidesV1.Debit ? AccountingSourceDocumentSidesV1.Credit : AccountingSourceDocumentSidesV1.Debit,
                    Amount = line.MappingKey == AccountingPostingAccountMappingKeysV1.VatInput
                        ? line.Amount - withheld[line.VatRateCode].Sum(Withholding) : line.Amount,
                }).Where(line => line.Amount > 0m).ToArray(),
        };

        static decimal Withholding(AccountingSourceDocumentLineV1 line) =>
            AccountingSourceDocumentAmountsV1.TryParse(line.Withholding, out var amount) ? amount : 0m;
    }
}
