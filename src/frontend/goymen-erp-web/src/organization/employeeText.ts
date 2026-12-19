/**
 * Turkish texts of Ayarlar > Organizasyon > Çalışanlar (İP-15, FNS-D142; Sinan #1189 7874130749). Every user-facing string
 * lives here; nothing is composed from a server's localized title or detail.
 */

import { EMPLOYEE_INPUT, EMPLOYEE_PROBLEM } from './employeeContract'

export const EMPLOYEE_TEXT = {
  title: 'Çalışanlar',
  intro:
    'Masraf beyanı ve iş avansı kayıtlarında seçilen çalışan listesi: kod, ad ve isteğe bağlı ERP kullanıcısı. ERP ' +
    'kullanıcısı olmayan çalışan için finans kaydı bu listeden yapılır. Yalnız bu bilgiler tutulur.',
  subject: 'çalışan listesi',
  caption: 'Çalışanlar (koda göre)',
  empty: 'Henüz çalışan yok. "Yeni çalışan" ile ilk kaydı açabilirsiniz.',
  columnCode: 'Kod',
  columnName: 'Ad',
  columnUser: 'ERP kullanıcısı',
  columnStatus: 'Durum',
  columnVersion: 'Sürüm',
  columnActions: 'İşlem',
  noValue: '—',
  userNameUnavailable: 'Bağlı (ad okunamadı)',
  active: 'Aktif',
  inactive: 'Pasif',
  add: 'Yeni çalışan',
  addHeading: 'Yeni çalışan',
  edit: 'Düzenle',
  editHeading: (code: string) => `${code} — yeni sürüm`,
  singleDeciderNote:
    'Değişiklik ikinci bir onaya gitmez; kaydedildiği anda yürürlüğe girer ve gerekçesiyle denetim kaydına geçer. Çalışan ' +
    'silinmez; ayrılan çalışan pasif yapılır.',
  codeLabel: 'Kod',
  codeHelp: `Zorunlu ve kalıcı; en çok ${EMPLOYEE_INPUT.codeMaximumLength} karakter: büyük harf (A-Z), rakam, nokta, alt çizgi veya tire; harf ya da rakamla başlar. Şirket içi sicil veya kısa kod girin; TC kimlik no gibi kişisel numara girmeyin.`,
  codeError: 'Kod biçimi geçersiz.',
  nameLabel: 'Ad',
  nameHelp: `Zorunlu; en çok ${EMPLOYEE_INPUT.nameMaximumLength} karakter.`,
  nameError: 'Ad boş olamaz ve sınırı aşmamalı.',
  activeLabel: 'Aktif',
  userLegend: 'ERP kullanıcısı (isteğe bağlı)',
  userNone: 'Bağlı kullanıcı yok.',
  userSelected: (name: string) => `Bağlı kullanıcı: ${name}`,
  userUnlink: 'Bağlantıyı kaldır',
  userSearchLabel: 'Kullanıcı ara',
  userSearchHelp: 'Şirkette aktif kullanıcılar arasında ada göre arar; boş bırakılırsa ilk sayfa listelenir.',
  userSearch: 'Ara',
  userSearching: 'Aranıyor…',
  userResultsLabel: 'Bulunan kullanıcılar',
  userPick: 'Seç',
  userNoResults: 'Eşleşen aktif kullanıcı yok.',
  userHasMore: 'Daha fazla sonuç var; aramayı daraltın.',
  userSearchFailed: 'Kullanıcı listesi şu anda okunamıyor; çalışan kullanıcı bağlanmadan kaydedilebilir.',
  reasonLabel: 'Gerekçe',
  reasonHelp: `Zorunlu; en çok ${EMPLOYEE_INPUT.reasonMaximumLength} karakter.`,
  save: 'Kaydet',
  cancel: 'Vazgeç',
  saving: 'Kaydediliyor…',
  retrySame: 'Aynı işlemi yeniden dene',
  saved: 'Değişiklik kaydedildi.',
  savedReplay: 'Bu işlem daha önce kaydedilmişti; sonuç yeniden gösterildi.',
  unknownOutcome:
    'Sonuç alınamadı; işlem uygulanmış olabilir. Bu ekrandaki “Aynı işlemi yeniden dene” düğmesini kullanın; yeni işlem başlatmayın, sayfayı yenilemeyin. Böylece işlem iki kez kaydedilmez.',
  staleReloaded: 'Çalışan kaydı siz açtıktan sonra değişti. Güncel hâli yüklendi; değişikliği yeniden yapın.',
  gone: 'Çalışan bulunamadı. Liste yeniden yüklendi.',
} as const

export function employeeRefusalText(status: number, code: string | null): string {
  switch (code) {
    case EMPLOYEE_PROBLEM.reasonRequired:
      return 'Gerekçe zorunludur.'
    case EMPLOYEE_PROBLEM.requestInvalid:
      return 'Girilen değerler geçersiz; alanları kontrol edin.'
    case EMPLOYEE_PROBLEM.commandMetadataInvalid:
      return 'İstek bilgileri eksik ya da geçersiz; sayfayı yenileyip tekrar deneyin.'
    case EMPLOYEE_PROBLEM.codeConflict:
      return 'Bu kod şirkette zaten kullanılıyor; başka bir kod girin.'
    case EMPLOYEE_PROBLEM.notFound:
      return EMPLOYEE_TEXT.gone
    case EMPLOYEE_PROBLEM.userInvalid:
      return 'Seçilen kullanıcı bu şirkette aktif değil; başka bir kullanıcı seçin veya bağlantıyı kaldırın.'
    case EMPLOYEE_PROBLEM.userAlreadyLinked:
      return 'Seçilen kullanıcı başka bir aktif çalışana bağlı.'
    case EMPLOYEE_PROBLEM.idempotencyConflict:
      return 'Bu işlem daha önce farklı içerikle gönderilmiş; bu istek kaydedilmedi; formu yeniden açıp tekrar deneyin.'
    case EMPLOYEE_PROBLEM.versionConflict:
      return EMPLOYEE_TEXT.staleReloaded
    case EMPLOYEE_PROBLEM.unavailable:
      return 'Çalışan kayıtları şu anda yanıt vermiyor; biraz sonra tekrar deneyin.'
    default:
      if (status === 403) return 'Bu işlem için yetkiniz yok.'
      if (status === 415) return 'İstek biçimi kabul edilmedi.'
      return 'İşlem kabul edilmedi.'
  }
}
