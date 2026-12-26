/**
 * Turkish texts of Finans > Masraf beyanları (FNS-D142). Every user-facing string lives
 * here; nothing is composed from a server's localized title or detail.
 */

import { EXPENSE_CLAIM_INPUT, EXPENSE_CLAIM_PROBLEM, type ExpenseClaimStatus } from './expenseClaimContract'

export const EXPENSE_CLAIM_TEXT = {
  ownTitle: 'Masraf beyanlarım',
  ownIntro:
    'İşletme adına yaptığınız harcamayı beyan edin. Beyan önce taslak olarak kaydedilir; fiş veya fatura kaydedilmiş ' +
    'taslağa yüklenir ve satıra bağlanır. Her satırda fiş bulunduğunda beyan gönderilir.',
  manageTitle: 'Masraf beyanları',
  manageIntro:
    'Şirketteki bütün masraf beyanları. Finans, çalışan listesindeki her aktif çalışan adına beyan girebilir. Beyan önce ' +
    'taslak olarak kaydedilir; fiş veya fatura kaydedilmiş taslağa yüklenir.',
  subject: 'masraf beyanları',
  choicesSubject: 'beyan seçenekleri',
  detailSubject: 'masraf beyanı',
  caption: 'Masraf beyanları (en yeni önce)',
  empty: 'Henüz masraf beyanı yok. "Yeni beyan" ile ilk beyanı açabilirsiniz.',
  noOwnEmployee:
    'ERP kullanıcınız çalışan listesindeki bir çalışana bağlı değil. Beyan girebilmek için finans sorumlusuna başvurun.',
  columnEmployee: 'Çalışan',
  columnStatus: 'Durum',
  columnTotal: 'Toplam',
  columnVersion: 'Sürüm',
  columnPrepared: 'Hazırlanma',
  columnActions: 'İşlem',
  open: 'Aç',
  add: 'Yeni beyan',
  newHeading: 'Yeni masraf beyanı',
  editHeading: (code: string) => `${code} — taslak`,
  viewHeading: (code: string) => `${code} — beyan`,
  close: 'Kapat',
  status: {
    Draft: 'Taslak',
    Submitted: 'Onay bekliyor',
    Withdrawn: 'Geri çekildi',
    FirstApproved: 'İkinci onay bekliyor',
    Approved: 'Ödemeye hazır',
    Rejected: 'Reddedildi',
  } satisfies Record<ExpenseClaimStatus, string>,
  employeeLabel: 'Çalışan',
  employeeHelp: 'Beyan bu çalışan adına girilir; kaydedildikten sonra değişmez.',
  employeeChoose: 'Çalışan seçin',
  ownEmployee: (name: string) => `Çalışan: ${name}`,
  currencyLabel: 'Para birimi',
  currencyChoose: 'Para birimi seçin',
  descriptionLabel: 'Açıklama',
  descriptionHelp: `Zorunlu; en çok ${EXPENSE_CLAIM_INPUT.descriptionMaximumLength} karakter.`,
  linesLegend: 'Satırlar',
  lineHeading: (no: number) => `Satır ${no}`,
  itemLabel: 'Masraf kalemi',
  itemChoose: 'Masraf kalemi seçin',
  costCenterLabel: 'Masraf merkezi (hat/tesis)',
  costCenterChoose: 'Masraf merkezi seçin',
  dateLabel: 'Harcama tarihi',
  amountLabel: 'Tutar',
  amountHelp: 'Nokta ile ondalık (ör. 125.50). Ondalık basamak sayısı Ayarlar > Para profillerinden gelir.',
  amountError: 'Tutar sıfırdan büyük, nokta ondalıklı bir sayı olmalı.',
  lineDescriptionLabel: 'Satır açıklaması',
  receiptLabel: 'Fiş / fatura',
  receiptNone: 'Fiş bağlı değil',
  receiptNeedsSave: 'Fiş yüklemek için önce taslağı kaydedin.',
  receiptOption: (fileName: string, versionNo: number) => `${fileName} (sürüm ${versionNo})`,
  receiptPinned: 'Kayıtlı fiş',
  addLine: 'Satır ekle',
  removeLine: (no: number) => `Satır ${no}: kaldır`,
  noChoices: 'Seçenek yok',
  documentsHeading: 'Fiş ve faturalar',
  total: (total: string, currency: string) => `Toplam: ${total} ${currency}`,
  save: 'Taslağı kaydet',
  saving: 'Kaydediliyor…',
  retrySame: 'Aynı işlemi yeniden dene',
  cancel: 'Vazgeç',
  saved: 'Taslak kaydedildi.',
  savedReplay: 'Bu kayıt daha önce yapılmıştı; ilk kaydın sonucu gösteriliyor.',
  submitHeading: 'Gönder',
  submitNote: 'Gönderilen beyan değiştirilemez. Her satırda fiş bulunmalıdır; sistem her fişi yeniden denetler.',
  submitReasonLabel: 'Gönderme notu',
  submit: 'Beyanı gönder',
  submitted: 'Beyan gönderildi.',
  withdrawHeading: 'Geri çek',
  withdrawReasonLabel: 'Geri çekme gerekçesi',
  withdraw: 'Beyanı geri çek',
  withdrawn: 'Beyan geri çekildi.',
  waitingHeading: 'Bekleyen beyan',
  decisionLinesHeading: 'Beyan satırları (salt okunur)',
  decisionViewSubject: 'beyan satırları',
  decisionReceiptNote: 'Fiş her satıra sabitlenmiş sürümüyle bağlıdır; dosyayı Belgeler ekranından açma yetkisi ayrıca değerlendirilir.',
  returnToDraftReasonLabel: 'Taslağa döndürme gerekçesi',
  returnToDraft: 'Beyanı taslağa döndür',
  returnToDraftNote:
    'Gönderme ve ilk onay bilgisi temizlenir; beyanı düzeltip yeniden gönderdiğinizde onay o günün matrisiyle baştan başlar. Fişler beyanda kalır.',
  returnedToDraft: 'Beyan taslağa döndürüldü; düzeltip yeniden gönderebilirsiniz.',
  reasonHelp: `Zorunlu; en çok ${EXPENSE_CLAIM_INPUT.reasonMaximumLength} karakter.`,
  unknownOutcome:
    'Sonuç bilinmiyor: işlem uygulanmış olabilir. Aynı işlemi yeniden deneyin; sistem ikinci bir kayıt oluşturmaz.',
  noValue: '—',
} as const

/** The Turkish text of a refused command (status + stable code). */
export function expenseClaimRefusalText(status: number, code: string | null): string {
  switch (code) {
    case EXPENSE_CLAIM_PROBLEM.employeeInvalid:
      return 'Çalışan seçimi geçersiz: aktif bir çalışan seçin.'
    case EXPENSE_CLAIM_PROBLEM.ownEmployeeMissing:
      return EXPENSE_CLAIM_TEXT.noOwnEmployee
    case EXPENSE_CLAIM_PROBLEM.expenseItemInvalid:
      return 'Masraf kalemi artık seçilemiyor. Listeyi yenileyip başka kalem seçin.'
    case EXPENSE_CLAIM_PROBLEM.costCenterInvalid:
      return 'Masraf merkezi geçersiz: yalnız aktif hat/tesis düzeyindeki masraf merkezi seçilebilir.'
    case EXPENSE_CLAIM_PROBLEM.spentOnFuture:
      return 'Harcama tarihi bugünden (İstanbul iş günü) sonra olamaz.'
    case EXPENSE_CLAIM_PROBLEM.spentBeforeOpeningCutoff:
      return 'En az bir satırın harcama tarihi açılış kesim gününde veya öncesinde. Bu harcama masraf formuyla girilemez; yalnız onaylı geç devirle taşınır. Form silinmedi: o satırı çıkarın, öteki satırları kaydedebilirsiniz.'
    case EXPENSE_CLAIM_PROBLEM.moneyProfileUnavailable:
      return 'Bu para birimi ve tarih için "Masraf beyanı tutarı" para profili yok. Ayarlar > Para profillerinden girilmelidir.'
    case EXPENSE_CLAIM_PROBLEM.amountScaleInvalid:
      return 'Tutarın ondalık basamağı para profilinin izin verdiğinden fazla.'
    case EXPENSE_CLAIM_PROBLEM.receiptRequired:
      return 'Göndermek için her satırda fiş veya fatura bulunmalıdır.'
    case EXPENSE_CLAIM_PROBLEM.receiptInvalid:
      return 'Bağlanan fiş bu beyana ait temiz bir belge sürümü değil. Fişi yeniden seçin.'
    case EXPENSE_CLAIM_PROBLEM.receiptReused:
      return 'Bu fiş zaten başka bir beyan satırında kullanılmış. Aynı fiş ikinci kez kullanılamaz; farklı bir fiş bağlayın.'
    case EXPENSE_CLAIM_PROBLEM.statusInvalid:
      return 'Beyanın durumu bu işleme izin vermiyor. Ekran yenilendi.'
    case EXPENSE_CLAIM_PROBLEM.notFound:
      return 'Beyan bulunamadı veya görme yetkiniz yok.'
    case EXPENSE_CLAIM_PROBLEM.requestInvalid:
      return 'Girilen bilgiler geçersiz. Alanları kontrol edin.'
    default:
      break
  }
  if (status === 409) return 'Beyan siz düzenlerken değişti ya da aynı işlem başka bir içerikle gönderildi. Ekran yenilendi.'
  if (status === 403) return 'Bu işlem için yetkiniz yok.'
  return 'İşlem kabul edilmedi.'
}
