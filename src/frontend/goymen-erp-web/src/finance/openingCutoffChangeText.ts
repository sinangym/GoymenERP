/** YOL-D259: why a new opening cut-off day was not approved. The figures come from the refusal; nothing is computed here. */

export const openingCutoffChangeCodes = {
  datedRecords: 'finance_opening_cutoff_change_dated_records',
  approvedOpenings: 'finance_opening_cutoff_change_approved_openings',
} as const

export interface OpeningCutoffChangeRefusal {
  readonly code: string
  readonly count: number
  /** Business dates (yyyy-MM-dd); null when no record in the way kept its date. */
  readonly earliestOn: string | null
  readonly latestOn: string | null
}

function businessDate(value: string): string {
  const [year, month, day] = value.split('-')
  return `${day}.${month}.${year}`
}

function range(refusal: OpeningCutoffChangeRefusal): string {
  if (refusal.earliestOn === null || refusal.latestOn === null) return ''
  return refusal.earliestOn === refusal.latestOn
    ? ` Kayıt tarihi: ${businessDate(refusal.earliestOn)}.`
    : ` En eski kayıt ${businessDate(refusal.earliestOn)}, en yeni kayıt ${businessDate(refusal.latestOn)}.`
}

/** The Turkish text of the refusal; null for a code this file does not own. */
export function openingCutoffChangeText(refusal: OpeningCutoffChangeRefusal): string | null {
  switch (refusal.code) {
    case openingCutoffChangeCodes.datedRecords:
      return (
        `Kesim tarihi onaylanamadı: yeni kesim gününde veya öncesinde ${refusal.count} finans kaydı var.` +
        range(refusal) +
        ' Ters kaydı girilmiş kayıtlar da sayılır. Bu kayıtlardan önceki bir gün seçin.'
      )
    case openingCutoffChangeCodes.approvedOpenings:
      return (
        `Kesim tarihi değiştirilemez: ${refusal.count} açılış kaydı mevcut kesim gününe göre onaylandı.` +
        ' Onaylı açılış geriye dönük değiştirilmez.'
      )
    default:
      return null
  }
}
