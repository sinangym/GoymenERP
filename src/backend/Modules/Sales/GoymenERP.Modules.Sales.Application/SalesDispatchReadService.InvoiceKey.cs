using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>What one dispatch share contributes to its SAT-D101 group key, and what the key record cannot carry.</summary>
/// <param name="DueDates">The whole due plan; empty = no due source ("vade eksik").</param>
/// <param name="InvoiceType">Null while the invoice of the share would wait: the group is then not invoiceable.</param>
internal sealed record SalesInvoiceCandidateKeyFacts(IReadOnlyList<SalesDueDate> DueDates, string? InvoiceType,
    SalesDueTerms? DueTerms, Guid MoneyProfileId, string? MoneyProfileVersion, int MoneyScale)
{
    public static SalesInvoiceCandidateKeyFacts Unresolved { get; } = new([], null, null, Guid.Empty, null, 0);

    /// <summary>The same test API-32 applies to two shares of one invoice (terms, every date, money profile).</summary>
    public bool SameInvoice(SalesInvoiceCandidateKeyFacts other) =>
        MoneyProfileId == other.MoneyProfileId && MoneyScale == other.MoneyScale && MoneyProfileVersion == other.MoneyProfileVersion
        && (DueTerms is null ? other.DueTerms is null : other.DueTerms is not null && SalesDueTerms.SameTerms(DueTerms, other.DueTerms))
        && DueDates.Select(date => date.DueDate).SequenceEqual(other.DueDates.Select(date => date.DueDate));
}

/// <summary>
/// AG-062: the candidate list reads a share's due plan and tax from the SAME price basis, gate and waits the invoice command
/// uses (declared on the invoice service so the private rules are reused, never copied).
/// </summary>
public sealed partial class SalesInvoiceService
{
    internal static SalesInvoiceCandidateKeyFacts CandidateKeyFacts(SalesInvoiceableShipmentV1 share, SalesOrderDraft order)
    {
        var reasons = new List<SalesDraftFieldError>();
        if (Prepare("share", share, order, reasons) is { } ready)
        {
            return new(ready.DueDates, InvoiceTypeOf(ready.Line.Tax!), ready.Basis.DueTerms, ready.Basis.MoneyProfileId,
                ready.Basis.MoneyProfileVersion, ready.Basis.MoneyScale);
        }

        // A share that waits for another reason still shows the due date its order already gives.
        if (GateReason(order) is not null)
        {
            return SalesInvoiceCandidateKeyFacts.Unresolved;
        }

        var basis = Basis(order);
        if (basis.DueTerms is null)
        {
            return SalesInvoiceCandidateKeyFacts.Unresolved;
        }

        var due = SalesDueDateCalculator.Compute(basis.DueTerms, order.Header.BusinessDate, Day(share.ShippedAtUtc));
        return new(due.IsResolved ? due.DueDates : [], null, basis.DueTerms, basis.MoneyProfileId, basis.MoneyProfileVersion,
            basis.MoneyScale);
    }

    /// <summary>
    /// ASSUMPTION-AG062-1 (reversible, grouping only): SAT-D101's four UBL-TR types read from the line's approved tax snapshot —
    /// export-registered buyer → IHRACKAYITLI, exempt or zero VAT with a code → ISTISNA, withholding applied → TEVKIFAT, else SATIS.
    /// </summary>
    private static string InvoiceTypeOf(SalesLineTaxSnapshot tax) =>
        tax.BuyerSituation == "ExportRegistered" ? "IHRACKAYITLI"
        : tax.VatState is SalesLineTaxStates.Exempt or SalesLineTaxStates.ZeroRated
            || tax.VatPercent == 0m && tax.ExemptionCode is not null ? "ISTISNA"
        : tax.WithholdingState == SalesLineTaxStates.Resolved ? "TEVKIFAT"
        : "SATIS";
}
