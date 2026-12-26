import type { AccountRole } from './contract'

export const ACCOUNTS_TEXT = {
  heading: 'Hesaplar',
  subject: 'ürün hesapları',
  intro: 'Kartın dört hesap rolü Muhasebe\'nin ürün hesap kurallarından okunur; bu kart ikinci bir hesap tablosu tutmaz. Alış satırındaki amaç hesabı seçer; eski fişler ve kesinleşmiş belgeler değişmez.',
  writesPending: 'Hesap ya da istisna değişikliği burada önerilir; kararı başka bir kişi Muhasebe eşleme sayfasında verir.',
  proposeHeading: 'Hesap değişikliği öner', effect: 'Etki', accountPick: 'Hesap', notVerified: 'doğrulanmadı',
  noCandidates: 'Bu rol için hareket alan, kapalı olmayan hesap yok.', planUnavailable: 'Hesap planı okunamadı; öneri gönderilemez.',
  noPlan: 'Aktif hesap planı yok; öneri gönderilemez.', reasonHelp: 'En fazla 500 karakter.', send: 'Öneriyi gönder',
  sent: 'Öneri kaydedildi; kararı Muhasebe verir.', replayed: 'Önceki önerinin sonucu alındı.', unknownSend: 'Sonuç belirsiz; aynı öneriyi tekrar gönderin.',
  retry: 'Aynı öneriyi tekrar gönder', forbidden: 'Bu öneri için yetkiniz yok.', required: 'Hesap ve gerekçe seçin.',
  planRequired: 'Hesap seçmek için hesap planını görme yetkisi gerekir.',
  role: 'Rol', account: 'Hesap', basis: 'Kaynak', verified: 'Hesap doğrulandı', waiting: 'Bekleme nedeni',
  rulesHeading: 'Kurallar ve geçmiş', ruleEffect: 'Etki', validFrom: 'Geçerlilik başlangıcı', status: 'Durum', reason: 'Gerekçe',
  decisionNote: 'Karar notu', scope: 'Kapsam', allProduct: 'Tüm ürün', location: 'Depo', branch: 'Şube',
  noRules: 'Bu kart için ürün kuralı yok; roller grup şablonundan okunur.',
  unverified: (count: number) => `${count} hesap doğrulanmadı; ilgili işlem bekler.`,
  day: 'Okunan gün',
  yes: 'Evet', no: 'Hayır', none: '—',
  undefinedAccount: 'Tanımlı değil',
  productRule: 'Ürün kuralı', groupTemplate: 'Grup şablonu',
  effectAccount: 'Hesap', effectNotApplicable: 'Uygulanmaz', effectEnded: 'Sona erdi',
  statusProposed: 'Onay bekliyor', statusApproved: 'Onaylandı', statusRejected: 'Reddedildi', statusSuperseded: 'Yerine yenisi geçti',
  frozen: 'Sonuç belirsizken alanlar kilitli; aynı öneri aynı anahtarla gönderilir.',
} as const

export const ROLE_LABEL: Record<AccountRole, string> = {
  '150': '150 · İlk madde ve malzeme', '151': '151 · Yarı mamul', '152': '152 · Mamul', '153': '153 · Ticari mal',
}

const WAITING: Record<string, string> = {
  accounting_product_account_rule_missing: 'Kural yok; bu rolü kullanan işlem bekler, başka hesaba atanmaz.',
  accounting_product_account_role_not_applicable: 'Bu rol bu ürüne uygulanmaz.',
  accounting_product_account_group_unknown: 'Kartın grubu okunamadı; grup şablonu uygulanamaz.',
  accounting_product_account_mapping_unavailable: 'Hesap eşlemesi şu anda okunamadı.',
}
export const waitingText = (code: string) => WAITING[code] ?? 'Hesap çözülemedi; ilgili işlem bekler.'

const REFUSAL: Record<string, string> = {
  accounting_product_account_unknown: 'Hesap planda yok.',
  accounting_product_account_wrong_class: 'Hesap bu rolün sınıfında değil.',
  accounting_product_account_has_sub_accounts: 'Hesabın alt hesabı var; hareket almaz.',
  accounting_product_account_closed: 'Hesap kapalı işaretli.',
  accounting_product_account_duplicate_line: 'Aynı satır iki kez gönderildi.',
  accounting_product_account_plan_unavailable: 'Aktif hesap planı yok.',
  accounting_product_account_role_not_applicable: 'Bu rol bu ürüne uygulanmaz.',
  accounting_product_account_group_unknown: 'Kartın grubu okunamadı.',
  accounting_product_account_mapping_unavailable: 'Hesap eşlemesi şu anda okunamadı.',
}
export const refusalText = (code: string | null) => (code === null ? undefined : REFUSAL[code]) ?? 'Öneri kaydedilemedi.'
