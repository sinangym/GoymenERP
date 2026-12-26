export const CREDIT_MOVEMENT_TEXT = {
  title: 'Gerçek kredi hareketleri', intro: 'Banka / kurum belgesindeki gerçek hareketi girin. Plan satırı ödeme sayılmaz; bilinmeyen TL karşılığı boş kalır.',
  add: 'Hareket öner', kind: 'Hareket türü', kinds: { Drawdown: 'Kredi kullanımı', Repayment: 'Geri ödeme', InterestAccrual: 'Faiz tahakkuku', OpeningBalance: 'Açılış bakiyesi', NonCashCompensation: 'Gayrinakdi tazmin', NonCashRepayment: 'Gayrinakdi borç geri ödemesi' },
  nonCashFields: { nonCashActual: 'Gayrinakdi gerçek olay', occurrenceReference: 'Tazmin / ödeme olay referansı', funding: 'Tazmini karşılayan kaynak',
    originalDebt: 'Özgün tazmin borcu', compensationMovementId: 'Onaylı tazmin hareketi', expectedCompensationVersion: 'Seçilen tazmin sürümü', principalSettledAtCompensation: 'Tazmin sırasında açıkça ödenen anapara' },
  funding: { BankOwnFunds: 'Banka kendi kaynaklarından lehtara ödedi', CompanyDirectDebit: 'Şirket hesabından doğrudan tahsil edildi' },
  noCompensations: 'Bu kredi için seçilebilir onaylı tazmin kaydı okunamadı. Kalan borç uygunluğunu Finans doğrular.',
  compensationChanged: 'Seçilen tazmin kaydı değişti veya artık okunamıyor. Güncel kaydı yeniden seçin.',
  nonCashNotice: 'Tazmin ile şirketin gerçek banka ödemesi ayrı olaylardır. Kalan borç veya masraf dağılımı bu ekranda hesaplanmaz.',
  absent: 'Yok',
  reference: 'Kaynak belge / hareket referansı', revision: 'Kaynak revizyonu', documentDate: 'Belge tarihi', date: 'İşlem tarihi', accountingDate: 'Düzeltmenin açık dönem tarihi',
  reason: 'Gerekçe', component: 'Belgedeki kalem', components: { principal: 'Anapara', interest: 'Faiz', bsmv: 'BSMV', kkdf: 'KKDF', commission: 'Komisyon', fee: 'Masraf', vat: 'KDV' },
  amount: 'Kaynak para birimi tutarı', tl: 'Belgedeki TL karşılığı (bilinmiyorsa boş)', bank: 'Belgede gerçek banka giriş / çıkışı var', bankAccount: 'Banka hesabı',
  bankAmount: 'Belgedeki gerçek banka tutarı', bankReference: 'Banka hareket referansı', select: 'Seçiniz', propose: 'Onaya gönder', approve: 'Onayla', reject: 'Reddet',
  correction: 'Açılışı ters kayıt + yeni kayıt ile düzelt', correctionNotice: 'Özgün açılış korunur. Seçilen açık dönem tarihinde ters kayıt ve yeni kaynak birlikte oluşur.',
  empty: 'Gerçek hareket bulunmuyor.', unknown: 'Sonuç doğrulanamadı. Yeni işlem başlatmayın, sayfayı yenilemeyin; aynı isteği yeniden gönderin. Böylece işlem iki kez kaydedilmez.', retry: 'Aynı isteği yeniden gönder',
  own: 'Kendi hareket önerinize karar veremezsiniz.', done: 'Hareket kaydedildi.', refused: 'Hareket uygulanmadı. Güncel kaydı ve kaynak değerleri kontrol edin.',
  noBanks: 'Bu para biriminde hareket yapabilen onaylı banka hesabı bulunamadı.', unknownTl: 'TL karşılığı bilinmiyor', reversal: 'Ters kaydı oluşturuldu',
  statuses: { Proposed: 'Onay bekliyor', Approved: 'Onaylandı', Rejected: 'Reddedildi' }, remove: 'Kalemi kaldır', addComponent: 'Kaynak kalemi ekle', cancel: 'Vazgeç',
} as const
export const CREDIT_POSTING_TEXT = {
  show: 'Muhasebe fiş önerilerini göster / yenile', subject: 'Kredi fiş önerisi', empty: 'Bu kredi için muhasebeye ulaşmış fiş önerisi bulunmuyor.',
  ready: 'Onaylı kaynak eşlemesi hazır. Muhasebe normal fiş ekranında Kredi hareketleri kaynağını seçin; farklı muhasebe yetkilisi onaylar.',
  waiting: 'Kesin fiş oluşmadı; kaynak veya eşleme bekliyor.', reversal: 'Ters kayıt önerisi', functional: 'TL',
  reasons: { credit_approved_source_package_missing: 'Onaylı bileşen eşlemesi, gerçek hareket veya para profili doğrulanamadı.',
    credit_opening_journal_source_unavailable: 'Açılış veya ters açılış için uygun fiş kaynağı bulunmuyor; ikinci hareket oluşturulmaz.', credit_mapping_details_pending_TK30: 'Kaynak için onaylı bileşen eşleme paketi eksik.', credit_mapping_missing: 'Hesap eşlemesi eksik.',
    credit_functional_source_amount_missing: 'Kaynakta TL karşılığı eksik; sıfır veya hesaplanmış kur kullanılmaz.' },
} as const

/** inceleme-A: refusal codes the credit movement screen names in words (others are shown as their code). */
export const CREDIT_MOVEMENT_CODE_TEXT: Readonly<Record<string, string>> = {
  bank_transaction_confirmer_excluded: 'Bu banka numarasını teyit eden kişi bu hareketi onaylayamaz; başka bir kişi onaylamalı.',
}
