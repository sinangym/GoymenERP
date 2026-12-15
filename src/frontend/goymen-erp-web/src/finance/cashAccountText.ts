/**
 * Turkish text for E-18 — Kasa hesapları (the cash account master, API-30).
 *
 * Same rule as ./financeText.ts: chosen from a decoded state or a stable code, never parsed from server prose. A cash
 * account is a definition only: no balance and no money on this screen.
 */

import type { CashAccountStateChange, CashAccountStatus } from './cashAccountContract'
import type { CashAccountOperation } from './cashAccountHttp'
import type { CommandOutcomeName } from './contract'

export const CASH_ACCOUNT_TEXT = {
  title: 'Kasa hesapları',
  notice:
    'Kasa hesabı yalnız bir tanımdır: bakiye ve para hareketi bu ekranda yoktur. Yeni hesap, pasife alma ve yeniden ' +
    'etkinleştirme bir kullanıcı tarafından önerilir, başka bir yetkili Onaylarım ekranında onaylar veya reddeder; ' +
    'öneren kendi önerisine karar veremez. Bakiyesi sıfır olmayan hesabın pasife alınmasını sunucu reddeder.',
  listSubject: 'kasa hesapları',
  currencySubject: 'para birimi adayları',
  listCaption: 'Kasa hesapları',
  listEmpty: 'Henüz kasa hesabı yok.',
  column: {
    name: 'Hesap adı',
    currency: 'Para birimi',
    status: 'Durum',
    active: 'Kullanımda',
    pending: 'Bekleyen karar',
    action: 'İşlem',
  },
  activeYes: 'Etkin',
  activeNo: 'Etkin değil',
  none: '—',
  /** A currency the caller cannot name: only a proposer reads Settings' candidates. */
  currencyUnnamed: (currencyId: string) => `Para birimi ${currencyId.slice(0, 8)}`,
  pendingOpening: 'Açılış onayı bekliyor',
  ownProposal: 'Bu öneriyi siz yaptınız; başka bir yetkili karar verir.',
  ownPendingChange: 'Bu değişikliği siz önerdiniz; başka bir yetkili karar verir.',
  inboxLink: 'Onaylarım ekranında karar ver',
  rejectionReason: 'Red gerekçesi',
  proposeHeading: 'Yeni kasa hesabı öner',
  proposeNotice: 'Öneri, başka bir yetkili onaylayana kadar kullanılmaz.',
  displayName: 'Hesap adı',
  displayNameRequired: 'Hesap adını girin.',
  currency: 'Para birimi',
  currencyPlaceholder: 'Para birimi seçin',
  currencyRequired: 'Para birimi seçin.',
  noCurrencies: 'Ayarlar\'da tanımlı para birimi adayı yok; öneri yapılamaz.',
  proposeSubmit: 'Öneriyi gönder',
  passivationOpen: 'Pasife alma öner',
  reactivationOpen: 'Yeniden etkinleştirme öner',
  confirmPassivation: 'Bu hesabın pasife alınmasını önermek istiyor musunuz? Karar onaylanana kadar hesap etkin kalır.',
  confirmReactivation: 'Bu hesabın yeniden etkinleştirilmesini önermek istiyor musunuz?',
  confirm: 'Öner',
  cancel: 'Vazgeç',
  submitting: 'Gönderiliyor…',
  unknownTitle: 'Sonuç bilinmiyor',
  unknownBody:
    'İsteğin sonucu alınamadı. Aynı isteği yeniden gönderin; sunucu ilk denemenin sonucunu verir. Vazgeçerseniz ' +
    'listeyi yenileyip durumu kontrol edin.',
  resend: 'Aynı isteği yeniden gönder',
  abandon: 'Vazgeç',
  blocked: 'Sonucu bilinmeyen bir istek var; önce onu yeniden gönderin veya vazgeçin.',
  replayNote: 'Bu yanıt daha önce gönderilen aynı isteğin kayıtlı sonucudur.',
  dismiss: 'Kapat',
  reload: 'Listeyi yenile',
  refusedStatus: {
    400: 'İstek geçersiz bulundu.',
    401: 'Oturumunuz sona ermiş; yeniden giriş yapın.',
    403: 'Bu işlem için yetkiniz yok.',
    404: 'Kasa hesabı bulunamadı.',
    415: 'İstek biçimi kabul edilmedi.',
  } as Readonly<Record<number, string>>,
  refusedOther: 'İstek reddedildi.',
  outcome: {
    Unavailable: 'Hizmet şu anda kullanılamıyor.',
    Denied: 'Bu işlem için yetkiniz yok.',
    ValidationFailed: 'Sunucu isteği kabul etmedi.',
    VersionConflict: 'Hesap siz bakarken değişti; listeyi yenileyip yeniden deneyin.',
    IdempotencyConflict: 'Aynı istek kimliğiyle farklı bir istek gönderilmiş; işlem uygulanmadı.',
  } as Readonly<Record<Exclude<CommandOutcomeName, 'Succeeded'>, string>>,
} as const

export const CASH_ACCOUNT_STATUS: Readonly<Record<CashAccountStatus, string>> = {
  Proposed: 'Önerildi',
  Approved: 'Onaylı',
  Rejected: 'Reddedildi',
  Passive: 'Pasif',
}

export const CASH_ACCOUNT_PENDING_CHANGE: Readonly<Record<CashAccountStateChange, string>> = {
  Passivation: 'Pasife alma onayı bekliyor',
  Reactivation: 'Yeniden etkinleştirme onayı bekliyor',
}

export const CASH_ACCOUNT_SUCCESS: Readonly<Record<CashAccountOperation, string>> = {
  propose: 'Kasa hesabı önerildi; başka bir yetkilinin onayını bekliyor.',
  passivation: 'Pasife alma önerildi; başka bir yetkilinin onayını bekliyor.',
  reactivation: 'Yeniden etkinleştirme önerildi; başka bir yetkilinin onayını bekliyor.',
}

const ISSUE_TEXT: Readonly<Record<string, string>> = {
  display_name_invalid: 'Hesap adı geçersiz (başta veya sonda boşluk olamaz, en fazla 200 karakter).',
  finance_value_does_not_fit: 'Girilen değer çok uzun.',
  currency_not_a_candidate: 'Seçilen para birimi Ayarlar\'daki adaylar arasında değil.',
  cash_account_name_taken: 'Bu adla bir kasa hesabı zaten var.',
  cash_account_not_active: 'Yalnız onaylı (etkin) bir hesap pasife alınabilir.',
  cash_account_not_passive: 'Yalnız pasif bir hesap yeniden etkinleştirilebilir.',
  cash_account_change_pending: 'Bu hesap için karar bekleyen bir değişiklik zaten var.',
  cash_account_balance_not_zero: 'Bakiyesi sıfır olmayan kasa hesabı pasife alınamaz.',
  cash_account_currency_not_a_candidate:
    'Hesabın para birimi artık Ayarlar\'daki adaylar arasında değil; yeniden etkinleştirilemez.',
  cash_account_not_found: 'Kasa hesabı bulunamadı.',
  version_conflict: 'Hesap siz bakarken değişti.',
}

export function cashAccountIssueText(code: string): string {
  return ISSUE_TEXT[code] ?? `Sunucu kodu: ${code}`
}
