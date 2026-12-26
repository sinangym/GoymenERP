import type { ShiftRecordKind } from './shiftRecordsApi'

/** URT-D125: the shift records of a line, in Turkish and in its own file. */
export const SHIFT_RECORDS_TEXT = {
  heading: 'Hattın vardiya kayıtları',
  detail: 'Bu hattın seçilen gündeki tüketim ve üretim kayıtları, bütün emirleriyle. Gece vardiyası başladığı günde görünür.',
  day: 'Vardiya günü',
  show: 'Kayıtları göster',
  subject: 'Vardiya kayıtları',
  empty: 'Bu günde kayıt yok.',
  planned: (hours: string) => `Takvimdeki vardiya: ${hours}`,
  noShift: 'Takvimde bu gün çalışma yok.',
  outside: 'Vardiya dışı',
  unknown: 'Vardiya belirlenemedi',
  shift: 'Vardiya',
  kind: 'Kayıt',
  order: 'Emir',
  kg: 'Miktar (kg)',
  pieces: 'Adet',
  occurred: 'Gerçek zaman',
  recorded: 'Sisteme giriş',
  openOrder: (reference: string) => `Emri aç (${reference})`,
  trace: 'Satışa kadar izi',
  openTrace: (reference: string) => `Rulonun izini aç (${reference})`,
  thisOrder: 'Bu emir',
  reversed: (kg: string) => `geri alınan: ${kg}`,
  more: 'İlk 500 kayıt gösteriliyor.',
} as const

export const SHIFT_RECORD_KIND_LABEL: Record<ShiftRecordKind, string> = {
  InputIssue: 'Malzeme çıkışı',
  InputReturn: 'Malzeme iadesi',
  OutputDeclaration: 'Üretim',
  WipMeasurement: 'Hatta kalan ölçümü',
}
