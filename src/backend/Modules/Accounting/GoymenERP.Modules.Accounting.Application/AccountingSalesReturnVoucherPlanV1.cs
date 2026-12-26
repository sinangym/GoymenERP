using GoymenERP.Modules.Accounting.Application.Contracts;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// AG-067: the voucher plan of a customer return invoice: the sales plan of the returned amounts with its sides swapped (credit
/// receivable, debit revenue per line, debit VAT per rate). Content checks stay in the one sales plan. Every planned line carries
/// <see cref="LinePurpose"/>, so the company maps the accounts of a return itself.
/// The admission asks only the rows that name this purpose (<c>ResolveForLinePurposeAsync</c>): without one the return waits
/// ("eşleme bekliyor") instead of silently posting to the general sales account.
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

        if (request.Lines is { Count: 0 })
        {
            return AccountingSourceDocumentPlanV1.Refuse(AccountingSourceDocumentAdmissionReasonsV1.ReturnLinesPending);
        }

        var sale = AccountingSourceDocumentVoucherPlanV1.Plan(request);
        if (sale.RefusalReason == AccountingSourceDocumentAdmissionReasonsV1.TotalsMismatch && OnlyTheReportedTotalDiffers(request))
        {
            return AccountingSourceDocumentPlanV1.Refuse(AccountingSourceDocumentAdmissionReasonsV1.ReturnTotalDifferencePending);
        }

        if (sale.RefusalReason is AccountingSourceDocumentAdmissionReasonsV1.AmountInvalid
                or AccountingSourceDocumentAdmissionReasonsV1.WithholdingExceedsVat
            && CarriesResidue(request))
        {
            return AccountingSourceDocumentPlanV1.Refuse(AccountingSourceDocumentAdmissionReasonsV1.ReturnResiduePending);
        }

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

    /// <summary>
    /// True when every line and component agrees and only the reported total does not. The difference is neither judged against a
    /// tolerance nor booked here; any other disagreement stays a content fault.
    /// </summary>
    private static bool OnlyTheReportedTotalDiffers(AccountingSourceDocumentAdmissionRequestV1 request) =>
        WithComponentTotal(request.DocumentTotals) is { } document && WithComponentTotal(request.FunctionalTotals) is { } functional
        && AccountingSourceDocumentVoucherPlanV1.Plan(request with { DocumentTotals = document, FunctionalTotals = functional })
            .RefusalReason is null;

    /// <summary>
    /// True when every amount is readable and one is negative or a line's withholding exceeds its VAT (each amount type is prorated
    /// separately); an unreadable amount stays a content fault.
    /// </summary>
    private static bool CarriesResidue(AccountingSourceDocumentAdmissionRequestV1 request)
    {
        string[] amounts =
        [
            .. new[] { request.DocumentTotals, request.FunctionalTotals }.SelectMany(totals =>
                new[] { totals.Net, totals.Vat, totals.Withholding, totals.Payable }),
            .. request.Lines.SelectMany(line => new[] { line.Net, line.Vat, line.Withholding }),
        ];
        return amounts.All(amount => AccountingSourceDocumentAmountsV1.TryParse(Negative(amount) ? amount[1..] : amount, out _))
            && (amounts.Any(Negative) || request.Lines.Any(line => AccountingSourceDocumentAmountsV1.TryParse(line.Vat, out var vat)
                && AccountingSourceDocumentAmountsV1.TryParse(line.Withholding, out var withholding) && withholding > vat));

        static bool Negative(string? amount) => amount is ['-', ..];
    }

    private static AccountingSourceDocumentTotalsV1? WithComponentTotal(AccountingSourceDocumentTotalsV1 totals) =>
        AccountingSourceDocumentAmountsV1.TryParse(totals.Net, out var net) && AccountingSourceDocumentAmountsV1.TryParse(totals.Vat, out var vat)
        && AccountingSourceDocumentAmountsV1.TryParse(totals.Withholding, out var withholding) && withholding <= vat
            ? totals with { Payable = Inbox.AccountingSalesInvoiceFinalizedInboxConsumer.Text(net + vat - withholding) }
            : null;
}
