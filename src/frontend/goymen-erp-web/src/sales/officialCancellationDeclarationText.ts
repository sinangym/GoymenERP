export const CANCELLATION_DECLARATION_TEXT = {
  heading: 'İptal beyanı (iki kişi)', subject: 'İptal beyanı',
  description: 'Bir kişi resmî iptalin tarihini ve belgesini girer; başka bir kişi resmî sistemde gördüğünü onaylar. Onaylı beyan olmadan ERP iptali kaydedilmez.',
  temporary: 'İki kişili beyan geçici kanıttır.',
  cancelledOn: 'Resmî iptal tarihi', documentReference: 'İptal belgesi (belge numarası veya arşiv yeri)',
  enter: 'Beyanı kaydet', confirm: 'Resmî sistemde iptal edildiğini gördüm, onaylıyorum',
  withdraw: 'Beyanı geri çek', reason: 'Geri çekme gerekçesi',
  entered: 'Beyan girildi; ikinci kişinin onayı bekleniyor.', confirmed: 'Beyan onaylandı. ERP iptalini kaydedebilirsiniz.',
  ownEntry: 'Beyanı siz girdiniz; onayı başka bir kişi vermeli.',
  retrySame: 'Aynı isteği tekrar dene', leave: 'Bu girişimden ayrıl',
} as const

export const CANCELLATION_DECLARATION_PROBLEM_TEXT: Readonly<Record<string, string>> = {
  official_cancellation_declaration_exists: 'Bu fatura için zaten bir beyan var. Ekranı yenileyin.',
  official_cancellation_date_in_future: 'Resmî iptal tarihi ileri bir gün olamaz.',
  sales_invoice_self_approval: 'Beyanı giren kişi onaylayamaz.',
}
