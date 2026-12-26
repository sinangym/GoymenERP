using System.Text;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// YOL-D259 / FNS-D293: one comparison form for invoice document numbers on both sides of the opening cut-off — the admission
/// receipt's <c>SourceDocumentNo</c>, the Sales official number and an opening invoice line's document number. The same form as
/// Purchasing's duplicate rule: every whitespace character and dash removed, upper case (invariant), Unicode form C. Nothing
/// else is dropped: leading zeros, slashes and dots keep two numbers apart. Comparison only; the written number is shown.
/// </summary>
internal static class FinanceInvoiceDocumentNumber
{
    internal static string? Normalize(string? value)
    {
        if (value is null) return null;
        var compact = string.Concat(value.Where(character => !char.IsWhiteSpace(character)
            && character is not ('-' or '\u2010' or '\u2011' or '\u2012' or '\u2013' or '\u2014'))).ToUpperInvariant();
        if (compact.Length == 0) return null;
        try
        {
            return compact.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            return compact; // Not valid Unicode text: compared as written.
        }
    }

    /// <summary>The stored form (YOL-D259 receipts): whitespace removed, upper case. Dashes stay, as already recorded.</summary>
    internal static string? Stored(string? value)
    {
        if (value is null) return null;
        var compact = string.Concat(value.Where(character => !char.IsWhiteSpace(character))).ToUpperInvariant();
        return compact.Length == 0 ? null : compact;
    }

    /// <summary>
    /// The number an admission stores: its own <c>SourceDocumentNo</c>; for Sales, when absent, the official number.
    /// </summary>
    internal static string? ForAdmission(FinanceInvoiceOpenItemAdmissionV1 invoice) =>
        Stored(invoice.SourceDocumentNo)
        ?? (invoice.Producer == FinanceInvoiceProducerV1.Sales ? Stored(invoice.OfficialInvoiceNo) : null);
}
