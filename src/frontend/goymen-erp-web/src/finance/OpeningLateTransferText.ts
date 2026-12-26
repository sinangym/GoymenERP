/** kural + YOL-D152 + YOL-D264: Turkish texts of the late (ek) opening batch notice and line codes, shared by both panels. */

import type { OpeningLateTransferOutcome } from './OpeningLateTransferContract'

/** The shared line codes of `FinanceOpeningLateTransferCodesV1`. */
export const LATE_TRANSFER_ISSUE_TEXT: Readonly<Record<string, string>> = {
  late_transfer_after_last_day: 'Ek parti son günden sonra onaylandı; satır yalnız onaylı geç defter günü kararıyla yazılır (gerekçe, gün ve başka kişinin onayı). Karar son günden önce önerilmemişse satırı gerekçeyle çıkarın.',
  late_transfer_period_decision_pending: 'Açılış fişinin dönemi kapalı; satır dönem kararı bekliyor, otomatik fiş oluşmaz.',
  late_transfer_reason_required: 'Parti onayı açılış fişiyle aynı anda verildi ve ek parti sayılıyor ama gerekçesi yok; gerekçe yazılıp uygulama sürdürülene kadar hiçbir şey yazılmaz.',
  late_transfer_unavailable: 'Açılış fişi durumu veya geç devir son günü okunamadı; satır yazılmadı.',
  document_already_in_opening: 'Bu belge açılışta tam tutarıyla var; ek parti bir şey getiremez.',
  document_already_completed: 'Bu belgenin eksik kısmı daha önce bir ek partiyle getirildi; ikinci kez gelemez.',
  completion_above_missing: 'Eklenecek tutar eksik kısımdan büyük (belge tutarı − kesimden önce ödenen − açılıştaki açık tutar). Düzeltilmiş yeni toplam bir tamamlama değil, açılış tutarının düzeltilmesidir; düzeltme yolu ayrı bir iştir ve henüz sistemde yok.',
  completion_paid_declaration_required: 'Tamamlama satırında kesimden önce ödenen tutar (kesimOncesiOdenen) açıkça yazılmalı; boş bırakılamaz, sistem 0 varsaymaz.',
  completion_paid_declaration_invalid: 'Kesimden önce ödenen tutar geçerli bir tutar değil (nokta ayıraçlı, negatif olmayan; 0 geçerlidir).',
  completion_evidence_required: 'Tamamlama satırında ödeme beyanının kanıtı (odemeKaniti) zorunlu.',
  completion_declaration_above_document: 'Kesimden önce ödenen ile açılıştaki açık tutarın toplamı belge tutarından büyük; beyan tutarlı değil.',
  completion_declaration_not_allowed: 'kesimOncesiOdenen ve odemeKaniti yalnız açılışta kısmen olan belgenin eksik kısmını getiren ek satırda yazılır; bu satırda boş olmalı.',
  completion_paid_differs_from_opening: 'Açılış kaydının gösterdiği ödenen tutar beyandan farklı; onaylayan bu satırı ayrıca işaretler.',
  completion_document_mismatch: 'Aynı belge farklı belge tutarı veya para birimiyle geldi.',
}

export const LATE_TRANSFER_TEXT = {
  noticeTitle: 'Ek parti (geç devir)',
  lateNotice: 'Açılış fişi onaylandı: bundan sonra gönderilen her açılış partisi ek partidir. Onay için gerekçe zorunludur; açılışta kısmen olan belgenin yalnız eksik kısmı bir kez gelebilir.',
  lastDay: (day: string) => `Ek parti son günü: ${day} (bu gün dahil, onay tarihi İstanbul saatine göre).`,
  lastDayMissing: 'Ek parti son günü Ayarlar\'dan okunamadı; ek parti onaylanamaz.',
  afterLastDay: 'Son gün geçti: ek partinin satırları yalnız son günden önce önerilmiş ve onaylanmış geç defter günü kararıyla yazılır.',
  periodClosed: 'Açılış fişinin dönemi kapalı: ek parti onaylanırsa hiçbir kayıt yazılmaz, parti dönem kararı bekler.',
  gateUnavailable: 'Açılış fişinin durumu okunamadı; açılış partisi gönderilemez ve onaylanamaz.',
  subject: 'ek parti durumu',
} as const

export const LATE_TRANSFER_OUTCOME_TEXT: Readonly<Record<OpeningLateTransferOutcome, string>> = {
  NotLate: 'Normal açılış partisi',
  Late: 'Ek parti',
  LateAfterLastDay: 'Ek parti (son gün geçti)',
  LateAwaitingPeriodDecision: 'Ek parti (dönem kapalı)',
  GateUnavailable: 'Açılış fişi durumu okunamadı',
  LastDayUnavailable: 'Son gün okunamadı',
}
