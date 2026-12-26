import { formatDecimalTextTr } from '../finance/decimalText'
import type { OwnerPermissionStatus } from './subcontractOwnerPermissionApi'

const PREFIX = 'inventory_subcontract_owner_permission_'
const REFUSALS: Readonly<Record<string, string>> = {
  [`${PREFIX}owner_not_on_order`]: 'Bu fason siparişinde bu müşterinin malı yok. İzin kaydedilmedi.',
  [`${PREFIX}already_recorded`]: 'Bu izin zaten kayıtlı. Listeyi yenileyin.',
  [`${PREFIX}already_decided`]: 'Bu izin için karar verilmiş. Listeyi yenileyin.',
  [`${PREFIX}self_approval`]: 'İzni kaydeden kişi onaylayamaz. Başka bir yetkili onaylamalı.',
  inventory_transfer_subcontract_order_not_found: 'Fason siparişi bulunamadı. Listeyi yenileyin.',
  inventory_transfer_concurrent_change: 'Kayıt siz bakarken değişti. Listeyi yenileyin.',
}
const STATUS: Readonly<Record<OwnerPermissionStatus, string>> = { PendingApproval: 'Onay bekliyor', Approved: 'Onaylandı', Rejected: 'Reddedildi' }

export const OWNER_PERMISSION_TEXT = {
  subject: 'müşteri malının fason izni', heading: 'Müşteri malının fason izni',
  help: 'Müşterinin malı fasoncuya ancak müşterinin bu iş için verdiği izinle gider. Malın sahibi değişmez.',
  caption: 'Müşterinin izni ve bu çıkış (kg)', customer: 'Müşteri', permitted: 'Onaylı izin', waiting: 'Onay bekleyen', sent: 'Giden', sending: 'Bu sevk', missing: 'Eksik izin',
  covered: 'Müşteri izni bu sevki karşılıyor.', notCovered: 'Müşteri izni bu sevki karşılamıyor. İzin onaylanmadan mal çıkmaz.',
  record: 'Müşteri iznini kaydet', quantity: 'İzin verilen miktar (kg)', document: 'İzin belgesi (varsa numarası)', reason: 'İzin nasıl alındı / gerekçe',
  save: 'İzni onaya gönder', invalid: 'Müşteriyi, sıfırdan büyük kiloyu ve gerekçeyi girin.', choose: 'Seçin',
  listCaption: 'Bu siparişin müşteri izinleri', status: 'Durum', action: 'Karar', none: 'Kayıtlı izin yok.', windowFull: 'Yalnız ilk 100 izin gösteriliyor.',
  waitingHeading: 'Onay bekleyen müşteri izinleri', order: 'Fason siparişi', openOrder: 'Siparişi aç', decisionReason: 'Karar gerekçesi',
  approve: 'Onayla', reject: 'Reddet', ownRecord: 'İzni siz kaydettiniz; başka bir yetkili karar vermeli.',
  retry: 'Aynı isteği tekrar gönder', leave: 'Bırak', done: () => 'Kaydedildi.',
  partyNoRead: 'Müşteri adını görme yetkiniz yok', partyLoading: 'Müşteri adı okunuyor', partyUnread: 'Müşteri adı okunamadı',
  kg: (value: string) => `${formatDecimalTextTr(value) ?? value} kg`,
  statusName: (value: OwnerPermissionStatus) => STATUS[value],
  refusal: (code: string | null | undefined): string | null => (code != null && Object.hasOwn(REFUSALS, code) ? REFUSALS[code]! : null),
} as const
