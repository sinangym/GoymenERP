import type { LotTraceHold } from './labelLotTraceApi'

const HOLDS: Readonly<Record<LotTraceHold, string>> = {
  DocumentsPending: 'Belge bekleniyor: mal kullanılamaz ve sevk edilemez',
  QualityControlPending: 'Kalite kontrolü bekleniyor: mal kullanılamaz ve sevk edilemez',
}
const countries = new Intl.DisplayNames(['tr'], { type: 'region', fallback: 'code' })

export const LABEL_LOT_TRACE_TEXT = {
  heading: 'Menşe ve beyan edilen kalite', subject: 'Menşe bilgisi',
  source: 'Kaynak etiket', heat: 'Döküm no', coil: 'Bobin no', origin: 'Menşe', declared: 'Tedarikçinin beyan ettiği kalite', state: 'Durum',
  unknown: 'Kayıtlı değil', none: 'Yok', usable: 'Bekleyen belge ya da kontrol yok',
  noSource: 'Bu malın giriş kaydı bulunamadı; menşesi gösterilemiyor.',
  tooMany: 'Bu malın kaynağı çok fazla parti; menşeler burada tek tek gösterilemiyor.',
  hold: (value: LotTraceHold) => HOLDS[value],
  country: (code: string) => countries.of(code) ?? code,
} as const
