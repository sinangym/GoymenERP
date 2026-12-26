/**
 * Finance's refusal codes a user can act on. Sales keeps only the first 40 characters of a reason code in its ledger
 * (`SalesInvoiceService.OutcomeText`), so the lookup compares exactly that prefix.
 */
const TEXTS: Readonly<Record<string, string>> = {
  finance_invoice_opening_cutoff_not_configured: 'Açılış kesim tarihi onaylanmadı.',
  finance_invoice_in_opening: 'Bu fatura açılışta zaten var; ERP’ye ikinci kez alınmaz.',
  finance_invoice_before_opening_cutoff: 'Açılış kesiminden önceki belge; ERP’ye yalnız ek açılış partisiyle girer. Muhasebe bölümüne bildirin.',
  finance_invoice_date_required_for_opening_cutoff: 'Fatura tarihi olmadan açılış kesimiyle karşılaştırılamaz.',
}

const STORED_REASON_LENGTH = 40
const BY_STORED = new Map(Object.entries(TEXTS).map(([code, text]) => [code.slice(0, STORED_REASON_LENGTH), text]))

/** The Turkish text of a stored reason; null when the code has none (the raw outcome stays visible). */
export function financeReasonText(reason: string | null | undefined): string | null {
  return reason ? (BY_STORED.get(reason.slice(0, STORED_REASON_LENGTH)) ?? null) : null
}
