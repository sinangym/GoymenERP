/**
 * FIN-S5 (BS-4, FNS-D28, FNS-D19) — user-visible texts of the controlled official invoice file screens (TEK-03).
 * The server owns every check; this file only names the stable issue codes it returns. An unknown code is shown
 * as the raw code so a new server rule is never hidden.
 */

export const OFFICIAL_INVOICE_IMPORT_TEXT = {
  templateHint:
    'Resmî satış faturası için v3 şablonu kullanılır: v1 sütunlarının ardından officialNo, ettn, '
    + 'taxBaseFunctionalAmount, vatFunctionalAmount, withholdingFunctionalAmount, invoiceDate ve payableFunctionalAmount gelir. '
    + 'Belge sütunları aynı belgenin her taksit satırında aynı olmalıdır. Fatura tarihi olmayan v1/v2 dosyaları '
    + 'uygulanamaz; kaynakta bulunmayan tarih veya TL karşılığı tahmin edilmez.',
  dateMissing:
    'Bu dosyada fatura tarihi yok (eski v1/v2 şablonu). Onaylansa da uygulanamaz. '
    + 'Aynı faturaları v3 şablonuyla (invoiceDate sütunu dolu) yeniden yükleyin.',
  invoiceDate: 'Resmî fatura tarihi',
  importedTl: 'İthal belgedeki ödenecek TL',
  effectiveTl: 'Esas alınan ödenecek TL',
  unknown: 'Kaynakta yok',
  notCalculated: 'Hesaplanamadı; kaynak TL karşılığı yok',
  pendingManual: 'Onay bekleyen elle kayıt var; ithal kaynağı engellemez.',
  manualWins: 'Onaylı elle kayıt esas alınır; ithal belge korunur.',
  differences: 'Kaynaklar arasındaki farklı alanlar',
  // FNS-D64: the server's check; the screen only shows the amounts it returned.
  taxWarnings: 'Uyarı: aşağıdaki belgelerde matrah + KDV − tevkifat, ödenecek tutar (TL) ile uyuşmuyor. Dosya engellenmez; uyarı denetime yazılır.',
  taxWarningDocument: 'Belge',
  taxWarningExpected: 'Beklenen ödenecek tutar (TL)',
  taxWarningPayable: 'Dosyadaki ödenecek tutar (TL)',
  taxWarningDifference: 'Fark (TL)',
  taxWarningCode: 'Uyarı kodu',
  taxWarningNoDocument: 'Belge kimliği yok',
  identityHint:
    'Aynı resmî numara veya ETTN ile iptal edilmemiş bir alacak varken dosya kabul edilmez; kapanmış alacak da '
    + 'engeller. Belge numarası mükerrerliği kabul anında yeniden denetlenir.',
} as const

/** The templates without an invoice date; the server refuses their admission as a whole (it never guesses the date). */
const TEMPLATES_WITHOUT_INVOICE_DATE: readonly string[] = [
  'finance-official-invoice-installment-csv.v1',
  'finance-official-invoice-installment-csv.v2',
]

export function officialInvoiceTemplateLacksDate(templateVersion: string): boolean {
  return TEMPLATES_WITHOUT_INVOICE_DATE.includes(templateVersion)
}

const ISSUE_LABELS: Readonly<Record<string, string>> = {
  official_no_required: 'Resmî fatura numarası boş olamaz.',
  official_no_invalid: 'Resmî fatura numarası geçersiz veya çok uzun.',
  ettn_required: 'ETTN boş olamaz.',
  ettn_invalid: 'ETTN geçerli bir GUID değil.',
  functional_amount_required: 'TL matrah, KDV ve tevkifat tutarları boş olamaz.',
  functional_amount_invalid: 'TL tutarı negatif olmayan, noktalı ondalık sayı olmalıdır.',
  official_document_inconsistent: 'Aynı belgenin taksit satırlarında belge sütunları farklı.',
  official_no_duplicate_in_file: 'Aynı resmî numara dosyada birden fazla belgede var.',
  ettn_duplicate_in_file: 'Aynı ETTN dosyada birden fazla belgede var.',
  finance_official_no_already_open: 'Bu resmî numarayla iptal edilmemiş bir alacak zaten kayıtlı; dosya uygulanmadı.',
  finance_ettn_already_open: 'Bu ETTN ile iptal edilmemiş bir alacak zaten kayıtlı; dosya uygulanmadı.',
  finance_official_invoice_import_date_missing_use_v3:
    'Dosyada fatura tarihi yok; dosya uygulanmadı. Aynı faturaları v3 şablonuyla (invoiceDate sütunu dolu) yükleyin.',
  finance_invoice_in_opening:
    'Bu numaralı fatura Mikro açılışında zaten var; ikinci borç açılmaz. Dosya uygulanmadı. Yanlış olan kaydı düzeltin.',
  finance_invoice_before_opening_cutoff:
    'Fatura tarihi açılış kesim tarihinde veya öncesinde; bu fatura Mikro açılışından gelir. Dosya uygulanmadı.',
  finance_invoice_opening_cutoff_not_configured: 'Açılış kesim tarihi tanımlanmadı; dosya uygulanmadı.',
  finance_official_documents_unavailable: 'Onaylı dosyanın belge bilgileri okunamadı; dosya uygulanmadı.',
}

/** The Turkish label of a server issue code, or null when the code has no label yet. */
export function officialInvoiceIssueLabel(code: string): string | null {
  return Object.prototype.hasOwnProperty.call(ISSUE_LABELS, code) ? ISSUE_LABELS[code] : null
}

/** One issue line: the field and the stable code, followed by the Turkish label when one is known. */
export function officialInvoiceIssueLine(field: string, code: string): string {
  const label = officialInvoiceIssueLabel(code)
  return label === null ? `${field}: ${code}` : `${field}: ${code} — ${label}`
}
