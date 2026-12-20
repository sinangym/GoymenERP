/**
 * Turkish texts of the Ayarlar > Masraf merkezleri screen (İP-15, FNS-D145). Every user-facing string lives here; the screen
 * composes nothing from a server's localized title or detail and suggests no department or line: the list starts empty.
 */

import { COST_CENTER_INPUT, COST_CENTER_PROBLEM, type CostCenterDepartmentKind } from './costCenterContract'

export const COST_CENTER_TEXT = {
  title: 'Masraf merkezleri',
  intro:
    'Şirketin iki seviyeli masraf merkezleri: bölüm ve altında hat/tesis. Gider satırında masraf merkezi seçilir. Liste boş ' +
    'başlar; hiçbir değer hazır gelmez.',
  subject: 'masraf merkezleri',
  caption: 'Masraf merkezleri (bölüm ve altındaki hat/tesis)',
  empty: 'Henüz masraf merkezi yok. "Yeni bölüm ekle" ile ilk bölümü oluşturabilirsiniz.',
  columnLevel: 'Seviye',
  columnCode: 'Kod',
  columnName: 'Ad',
  columnStatus: 'Durum',
  columnVersion: 'Sürüm',
  columnRecorded: 'Kaydeden / zaman',
  columnActions: 'İşlem',
  department: 'Bölüm',
  departmentOf: (kind: string) => `Bölüm (${kind})`,
  kindLabel: 'Bölüm türü',
  kindHelp: 'Zorunlu ve kalıcı (FNS-D145). Gider hesabının ana hesabı bu türden belirlenir; kayıttan sonra değiştirilmez.',
  kindPlaceholder: 'Bölüm türü seçin',
  kindError: 'Bölüm türünü seçin.',
  line: 'Hat/tesis',
  lineOf: (department: string) => `Hat/tesis (${department})`,
  active: 'Aktif',
  inactive: 'Pasif',
  addDepartment: 'Yeni bölüm ekle',
  addLine: 'Hat/tesis ekle',
  addDepartmentHeading: 'Yeni bölüm',
  addLineHeading: (department: string) => `${department} — yeni hat/tesis`,
  edit: 'Düzenle',
  editHeading: (code: string) => `${code} — yeni sürüm`,
  singleDeciderNote:
    'Değişiklik ikinci bir onaya gitmez; yetkili kişi kaydettiği anda yürürlüğe girer ve gerekçesiyle birlikte denetim ' +
    'kaydına geçer. Kayıt silinmez; kullanılmayacaksa pasif yapılır. Etkin hat/tesisi olan bölüm pasif yapılamaz.',
  codeLabel: 'Kod',
  codeHelp:
    `Zorunlu; büyük harf (A–Z), rakam ve - _ . işaretleri, harf ya da rakamla başlar, en çok ` +
    `${COST_CENTER_INPUT.codeMaximumLength} karakter. Kod şirkette tekildir ve sonradan değiştirilmez.`,
  codeError: 'Kod yalnız büyük harf, rakam ve - _ . içerebilir ve harf ya da rakamla başlamalıdır.',
  nameLabel: 'Ad',
  nameHelp: `Zorunlu; en çok ${COST_CENTER_INPUT.nameMaximumLength} karakter.`,
  nameError: 'Ad boş olamaz ve satır sonu ya da sekme içeremez.',
  activeLabel: 'Aktif (yeni kayıtlarda seçilebilir)',
  reasonLabel: 'Gerekçe',
  reasonHelp: `Zorunlu; en çok ${COST_CENTER_INPUT.reasonMaximumLength} karakter.`,
  save: 'Kaydet',
  cancel: 'Vazgeç',
  saving: 'Kaydediliyor…',
  retrySame: 'Aynı işlemi yeniden dene',
  saved: 'Değişiklik kaydedildi.',
  savedReplay: 'Bu işlem daha önce kaydedilmişti; sonuç yeniden gösterildi.',
  unknownOutcome:
    'Sonuç alınamadı; işlem uygulanmış olabilir. Bu ekrandaki “Aynı işlemi yeniden dene” düğmesini kullanın; yeni işlem başlatmayın, sayfayı yenilemeyin. Böylece işlem iki kez kaydedilmez.',
  staleReloaded: 'Kayıt siz açtıktan sonra değişti. Güncel hâli yüklendi; değişikliği yeniden yapın.',
  gone: 'Masraf merkezi bulunamadı. Liste yeniden yüklendi.',
} as const

/** FNS-D145 department kinds as the screen names them. */
export const COST_CENTER_DEPARTMENT_KIND_LABEL: Record<CostCenterDepartmentKind, string> = {
  Production: 'Üretim',
  Warehouse: 'Depo',
  Sales: 'Satış',
  Purchasing: 'Satınalma',
  FinanceAccounting: 'Finans/Muhasebe',
  Management: 'Yönetim',
  Maintenance: 'Bakım',
}

/** A refusal's text by its stable code (or status when the body is code-less). */
export function costCenterRefusalText(status: number, code: string | null): string {
  switch (code) {
    case COST_CENTER_PROBLEM.reasonRequired:
      return 'Gerekçe zorunludur.'
    case COST_CENTER_PROBLEM.reasonTooLong:
      return `Gerekçe en fazla ${COST_CENTER_INPUT.reasonMaximumLength} karakter olabilir.`
    case COST_CENTER_PROBLEM.requestInvalid:
      return 'Girilen değerler geçersiz; alanları kontrol edin.'
    case COST_CENTER_PROBLEM.commandMetadataInvalid:
      return 'İstek bilgileri eksik ya da geçersiz; sayfayı yenileyip tekrar deneyin.'
    case COST_CENTER_PROBLEM.codeConflict:
      return 'Bu kod bu şirkette zaten kullanılıyor; başka bir kod girin.'
    case COST_CENTER_PROBLEM.notFound:
      return COST_CENTER_TEXT.gone
    case COST_CENTER_PROBLEM.parentInvalid:
      return 'Hat/tesis yalnız bu şirketin bir bölümüne bağlanabilir.'
    case COST_CENTER_PROBLEM.parentInactive:
      return 'Bölüm pasif; altında etkin hat/tesis olamaz. Önce bölümü etkinleştirin.'
    case COST_CENTER_PROBLEM.hasActiveLines:
      return 'Bu bölümün altında etkin hat/tesis var; önce onları pasif yapın.'
    case COST_CENTER_PROBLEM.idempotencyConflict:
      return 'Bu işlem daha önce farklı içerikle gönderilmiş; bu istek kaydedilmedi; formu yeniden açıp tekrar deneyin.'
    case COST_CENTER_PROBLEM.versionConflict:
      return COST_CENTER_TEXT.staleReloaded
    case COST_CENTER_PROBLEM.providerUnavailable:
      return 'Ayarlar hizmeti şu anda yanıt vermiyor; biraz sonra tekrar deneyin.'
    case COST_CENTER_PROBLEM.profileInvalid:
      return 'Kayıtlı değer okunamadı; sistem yöneticisine bildirin.'
    case COST_CENTER_PROBLEM.accessDenied:
      return 'Bu şirkette bu işlem için yetkiniz yok.'
    default:
      if (status === 403) return 'Bu işlem için yetkiniz yok.'
      if (status === 415) return 'İstek biçimi kabul edilmedi.'
      return 'İşlem kabul edilmedi.'
  }
}
