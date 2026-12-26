import type { CompletenessField } from './draftActivation'

/** KIM-D63 card texts (Turkish, localizable). */
export const DRAFT_TEXT = {
  heading: 'Cari durumu',
  draft: 'Taslak cari: siparişte kullanılabilir; fatura, irsaliye ve ödeme için tamamlanıp aktive edilmelidir.',
  active: 'Cari resmî belgede kullanılabilir.',
  activeIncomplete: 'Cari aktif, ancak eksikler tamamlanana kadar resmî belgede kullanılamaz.',
  inactive: 'Cari pasif.',
  missing: 'Resmî belge için eksik:',
  field: { accountActive: 'Bu şirketteki hesap pasif', legalName: 'Unvan', taxIdentity: 'Vergi kimliği (VKN/TCKN ya da yurt dışı ülke)',
    address: 'Adres', iban: 'Geçerli IBAN', activation: 'Aktivasyon (yetkili onayı)' } satisfies Record<CompletenessField, string>,
  reason: 'Aktivasyon gerekçesi', activate: 'Cariyi aktive et', sending: 'Aktive ediliyor.', done: 'Cari aktive edildi.',
  refused: 'Cari aktive edilemedi: resmî belge için eksikleri var. Eksikleri tamamlayıp yeniden deneyin.', unavailable: 'Cari durumu şu anda okunamadı.',
  conflict: 'Kart bu arada değişti ya da artık taslak değil; durum yeniden okundu.',
  forbidden: 'Cari aktivasyonu için yetkiniz yok.',
  notSent: 'Aktivasyon yapılamadı.',
  unclear: 'Sonuç belirsiz. Aynı isteği yeniden gönderebilirsiniz; cari iki kez aktive edilmez.',
  retry: 'Aynı isteği yeniden gönder',
  reasonRequired: 'Gerekçeyi yazın.',
} as const
