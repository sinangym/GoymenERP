using GoymenERP.Modules.Accounting.Application.Contracts;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// AG-067: the voucher plan of a customer return invoice: the sales plan of the returned amounts with its sides swapped (credit
/// receivable, debit revenue per line, debit VAT per rate). Content checks stay in the one sales plan. Every planned line carries
/// <see cref="LinePurpose"/>, so the company maps the accounts of a return itself.
/// The mapping matcher falls back to a row that names no purpose; the admission must therefore refuse an answer from such a row
/// ("eşleme bekliyor") instead of silently posting a return to the general sales account. Not wired yet.
/// </summary>
internal static class AccountingSalesReturnVoucherPlanV1
{
    /// <summary>The posting mapping's line purpose of a customer return.</summary>
    internal const string LinePurpose = "sales-return";

    internal static AccountingSourceDocumentPlanV1 Plan(AccountingSourceDocumentAdmissionRequestV1 request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.DocumentKind != Inbox.AccountingSalesReturnInvoiceFinalizedInboxV1.DocumentKind)
        {
            return AccountingSourceDocumentPlanV1.Refuse(AccountingSourceDocumentAdmissionReasonsV1.DocumentKindUnsupported);
        }

        var sale = AccountingSourceDocumentVoucherPlanV1.Plan(request);
        return sale.RefusalReason is not null
            ? sale
            : sale with
            {
                Lines = sale.Lines.Select(line => line with
                {
                    Side = line.Side == AccountingSourceDocumentSidesV1.Debit
                        ? AccountingSourceDocumentSidesV1.Credit
                        : AccountingSourceDocumentSidesV1.Debit,
                    LinePurpose = LinePurpose,
                }).ToArray(),
            };
    }
}
