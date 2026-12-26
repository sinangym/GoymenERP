/**
 * Turkish texts of Ayarlar > Organizasyon > Demirbaş kartları (İP-15, FNS-D146/D152/D153). Every user-facing string lives
 * here; nothing is composed from a server's localized title or detail.
 */

import { FIXED_ASSET_INPUT, FIXED_ASSET_PROBLEM, type FixedAssetStatus } from './fixedAssetContract'

export const FIXED_ASSET_TEXT = {
  title: 'Demirbaş kartları',
  intro:
    'Şirketin demirbaş kartları: numara, ad, sınıf, konum ve zimmetli kişi. Numarayı sistem verir ve değişmez. Amortisman ' +
    've resmî defter Mikro\'da kalır; kartta tutar alanı yoktur.',
  subject: 'demirbaş kartları',
  caption: 'Demirbaş kartları (numaraya göre)',
  empty: 'Henüz demirbaş kartı yok. "Yeni demirbaş kartı" ile ilk kartı açabilirsiniz.',
  columnNumber: 'No',
  columnName: 'Ad',
  columnClass: 'Sınıf',
  columnLocation: 'Konum',
  columnCustodian: 'Zimmetli kişi',
  columnStatus: 'Durum',
  columnVersion: 'Sürüm',
  columnActions: 'İşlem',
  noValue: '—',
  unknownClass: 'Pasif sınıf',
  add: 'Yeni demirbaş kartı',
  addHeading: 'Yeni demirbaş kartı',
  edit: 'Düzenle',
  editHeading: (number: string) => `${number} — yeni sürüm`,
  singleDeciderNote:
    'Değişiklik ikinci bir onaya gitmez; kaydedildiği anda yürürlüğe girer ve gerekçesiyle denetim kaydına geçer. Kart ' +
    'silinmez; kullanılmayan demirbaş "Elden çıkarıldı" olarak kaydedilir.',
  nameLabel: 'Ad',
  nameHelp: `Zorunlu; en çok ${FIXED_ASSET_INPUT.nameMaximumLength} karakter.`,
  locationLabel: 'Konum',
  locationPlaceholder: 'Konum seçin',
  noLocations: 'Seçilebilecek aktif konum yok; önce Organizasyon ekranında bir lokasyon açın.',
  classLabel: 'Sınıf (isteğe bağlı)',
  classNone: 'Sınıf yok',
  classesUnavailable: 'Demirbaş sınıfları şu anda okunamıyor; kart sınıfsız kaydedilebilir.',
  custodianLabel: 'Zimmetli kişi (isteğe bağlı)',
  serialLabel: 'Seri no (isteğe bağlı)',
  mikroLabel: 'Mikro sabit kıymet kodu (isteğe bağlı)',
  statusLabel: 'Durum',
  acquiredOnLabel: 'Alış tarihi (isteğe bağlı)',
  amountLabel: 'Alış tutarı (isteğe bağlı)',
  amountHelp: 'Nokta ile ondalık, örn. 1250.50. Tutar girilirse para birimi ve alış tarihi de gerekir; tutar yuvarlanmaz.',
  currencyLabel: 'Para birimi',
  currencyNone: 'Para birimi seçin',
  amountInvalid: 'Tutar girildiyse sıfırdan büyük bir sayı (nokta ile ondalık), para birimi ve alış tarihi gerekir.',
  columnAcquired: 'Alış',
  reasonLabel: 'Gerekçe',
  reasonHelp: `Zorunlu; en çok ${FIXED_ASSET_INPUT.reasonMaximumLength} karakter.`,
  invalid: 'Alanları kontrol edin: ad ve konum zorunlu, metinler sınırı aşmamalı.',
  save: 'Kaydet',
  cancel: 'Vazgeç',
  saving: 'Kaydediliyor…',
  retrySame: 'Aynı işlemi yeniden dene',
  saved: 'Değişiklik kaydedildi.',
  savedReplay: 'Bu işlem daha önce kaydedilmişti; sonuç yeniden gösterildi.',
  unknownOutcome:
    'Sonuç alınamadı; işlem uygulanmış olabilir. Bu ekrandaki “Aynı işlemi yeniden dene” düğmesini kullanın; yeni işlem başlatmayın, sayfayı yenilemeyin. Böylece işlem iki kez kaydedilmez.',
  staleReloaded: 'Kart siz açtıktan sonra değişti. Güncel hâli yüklendi; değişikliği yeniden yapın.',
  gone: 'Demirbaş kartı bulunamadı. Liste yeniden yüklendi.',
} as const

export const FIXED_ASSET_STATUS_LABEL: Record<FixedAssetStatus, string> = {
  InUse: 'Kullanımda',
  Faulty: 'Arızalı',
  Disposed: 'Elden çıkarıldı',
}

export function fixedAssetRefusalText(status: number, code: string | null): string {
  switch (code) {
    case FIXED_ASSET_PROBLEM.reasonRequired:
      return 'Gerekçe zorunludur.'
    case FIXED_ASSET_PROBLEM.requestInvalid:
      return 'Girilen değerler geçersiz; alanları kontrol edin.'
    case FIXED_ASSET_PROBLEM.commandMetadataInvalid:
      return 'İstek bilgileri eksik ya da geçersiz; sayfayı yenileyip tekrar deneyin.'
    case FIXED_ASSET_PROBLEM.notFound:
      return FIXED_ASSET_TEXT.gone
    case FIXED_ASSET_PROBLEM.locationInvalid:
      return 'Konum bu şirketin aktif bir lokasyonu olmalıdır.'
    case FIXED_ASSET_PROBLEM.classInvalid:
      return 'Sınıf demirbaş sınıfları listesinde aktif olmalıdır.'
    case FIXED_ASSET_PROBLEM.moneyProfileUnavailable:
      return 'Bu para birimi ve tarih için demirbaş alış tutarı para profili Ayarlar\'da tanımlı değil ya da şu anda okunamıyor; tutarı boş bırakın, profili tanımlatın veya biraz sonra tekrar deneyin.'
    case FIXED_ASSET_PROBLEM.numberExhausted:
      return 'Demirbaş numara aralığı doldu; sistem yöneticisine bildirin.'
    case FIXED_ASSET_PROBLEM.idempotencyConflict:
      return 'Bu işlem daha önce farklı içerikle gönderilmiş; bu istek kaydedilmedi; formu yeniden açıp tekrar deneyin.'
    case FIXED_ASSET_PROBLEM.versionConflict:
      return FIXED_ASSET_TEXT.staleReloaded
    case FIXED_ASSET_PROBLEM.unavailable:
      return 'Demirbaş kayıtları şu anda yanıt vermiyor; biraz sonra tekrar deneyin.'
    default:
      if (status === 403) return 'Bu işlem için yetkiniz yok.'
      if (status === 415) return 'İstek biçimi kabul edilmedi.'
      return 'İşlem kabul edilmedi.'
  }
}
