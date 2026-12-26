using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// FIN-S5 (BS-4, FNS-D28): the v2 controlled-file template for official sales invoice installments. It is the v1
/// template (<see cref="FinanceOfficialInvoiceImportTemplateV1"/>, unchanged) followed by the official document
/// columns the accounting export carries: official number, ETTN, and the functional (TL) tax base, VAT and
/// withholding. The document columns repeat on every installment row of the same <c>sourceDocumentId</c> and must
/// be identical there. The file reuses v1's byte and row limits, upload, maker≠checker approval and admission.
/// The tax base + VAT − withholding = payable check (FNS-D64) is a non-blocking preview warning, never a row issue.
/// </summary>
public static class FinanceOfficialSalesInvoiceImportTemplateV2
{
    public const string Version = "finance-official-invoice-installment-csv.v2";

    public const string DocumentColumns =
        "officialNo,ettn,taxBaseFunctionalAmount,vatFunctionalAmount,withholdingFunctionalAmount";

    public const string Header = FinanceOfficialInvoiceImportTemplateV1.Header + "," + DocumentColumns;
}

/// <summary>FNS-D89 / KLN-D102: explicit source payable TL and official invoice date; no exchange-rate derivation.
/// Blank payable TL is unknown, not zero. V1 and V2 remain valid historical formats.</summary>
public static class FinanceOfficialSalesInvoiceImportTemplateV3
{
    public const string Version = "finance-official-invoice-installment-csv.v3";
    public const string DocumentColumns = FinanceOfficialSalesInvoiceImportTemplateV2.DocumentColumns
        + ",invoiceDate,payableFunctionalAmount";
    public const string Header = FinanceOfficialInvoiceImportTemplateV1.Header + "," + DocumentColumns;
    public static bool HasDocumentColumns(string? version) =>
        version is FinanceOfficialSalesInvoiceImportTemplateV2.Version or Version;
}

/// <summary>Stable issue codes of the v2 document columns and of FNS-D19 (D5) official identity admission.</summary>
public static class FinanceOfficialSalesInvoiceImportCodesV2
{
    public const string OfficialNoRequired = "official_no_required";
    public const string OfficialNoInvalid = "official_no_invalid";
    public const string EttnRequired = "ettn_required";
    public const string EttnInvalid = "ettn_invalid";
    public const string FunctionalAmountRequired = "functional_amount_required";
    public const string FunctionalAmountInvalid = "functional_amount_invalid";

    /// <summary>Two installment rows of the same source document carry different document columns.</summary>
    public const string DocumentInconsistent = "official_document_inconsistent";

    /// <summary>Two different source documents in one file carry the same official number.</summary>
    public const string OfficialNoDuplicateInFile = "official_no_duplicate_in_file";

    /// <summary>Two different source documents in one file carry the same ETTN.</summary>
    public const string EttnDuplicateInFile = "ettn_duplicate_in_file";

    /// <summary>FNS-D19: a not-cancelled receivable from another acceptance already carries this official number.</summary>
    public const string OfficialNoAlreadyOpen = "finance_official_no_already_open";

    /// <summary>FNS-D19: a not-cancelled receivable from another acceptance already carries this ETTN.</summary>
    public const string EttnAlreadyOpen = "finance_ettn_already_open";

    /// <summary>
    /// YOL-D259 / FNS-D293: the file's template (v1 or v2) carries no invoice date, so its receivables cannot be placed before
    /// or after the opening cut-off; the date is never guessed. The same invoices are admitted from a v3 file.
    /// </summary>
    public const string InvoiceDateMissingUseV3 = "finance_official_invoice_import_date_missing_use_v3";

    /// <summary>The stored v2 document facts of an approved batch cannot be read back consistently.</summary>
    public const string DocumentsUnavailable = "finance_official_documents_unavailable";
}

/// <summary>
/// One official sales invoice document of a v2 file. Amounts are canonical exact decimal text (DEC-FIN-014) in the
/// company's functional currency; the ETTN is canonical lowercase "D" GUID text.
/// </summary>
public sealed record FinanceOfficialSalesInvoiceImportDocumentV2(
    Guid SourceDocumentId,
    string OfficialNo,
    string Ettn,
    string TaxBaseFunctionalAmount,
    string VatFunctionalAmount,
    string WithholdingFunctionalAmount,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? InvoiceDate = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PayableFunctionalAmount = null);
