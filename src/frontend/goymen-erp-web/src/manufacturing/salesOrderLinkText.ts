/** AG-041 (U2-b / API-16): the plan's sales order link control, in Turkish and in its own file. */

export const SALES_ORDER_LINK_TEXT = {
  link: 'Sipariş satırına bağla',
  move: 'Sipariş bağını değiştir',
  remove: 'Sipariş bağını kaldır',
  save: 'Bağı kaydet',
  saving: 'Sipariş bağı kaydediliyor…',
  dismiss: 'Vazgeç',
  note: 'Yalnız onaylı satış siparişinin satırı bağlanır. Bağ, planın içeriğini, sürümünü ve onayını değiştirmez.',
  noOrderAccess: 'Satış siparişlerini görme yetkiniz olmadığı için bu ekrandan sipariş satırı seçilemez.',
  ordersSubject: 'Onaylı satış siparişleri',
  linesSubject: 'Sipariş satırları',
  order: 'Onaylı satış siparişi',
  line: 'Sipariş satırı',
  choose: 'Seçin',
  noOrders: 'Bu sayfada bağlanabilecek onaylı sipariş yok.',
  noLines: 'Bu siparişte bağlanabilecek satır yok.',
  olderOrders: 'Daha eski siparişler',
  firstOrders: 'En yeni siparişlere dön',
  unchanged: 'Plan zaten bu sipariş satırına bağlı.',
  orderOption: (documentNo: string, customer: string) => `${documentNo} · ${customer}`,
  lineOption: (lineNo: number, code: string, name: string, quantity: string, unit: string) =>
    `${lineNo}. satır · ${code} ${name} · ${quantity}${unit === '' ? '' : ` ${unit}`}`,
  linkedRefreshed: 'Sipariş bağı kaydedildi ve güncel plan yeniden okundu.',
  removedRefreshed: 'Sipariş bağı kaldırıldı ve güncel plan yeniden okundu.',
  refreshPending: 'Sipariş bağı değişikliği uygulandı; güncel plan henüz yeniden okunamadı.',
  unknown: 'Sipariş bağı değişikliğinin sonucu belirsiz. Yeni işlem başlatmayın, sayfayı yenilemeyin; aynı işlemi yeniden gönderin. Böylece işlem iki kez kaydedilmez.',
} as const

const UNPROCESSABLE: Readonly<Record<string, string>> = {
  manufacturing_plan_cancelled: 'Plan iptal edilmiş; sipariş bağı değiştirilemez.',
  manufacturing_plan_sales_order_link_order_closed: 'Planın üretim emri kapanmış; sipariş bağı artık değiştirilemez.',
  manufacturing_plan_sales_order_link_no_change: 'İstek plandaki sipariş bağını değiştirmiyor; kayıt yapılmadı.',
  manufacturing_plan_sales_order_party_mismatch: 'Plandaki müşteri malı bu siparişin müşterisine ait değil; bağ kaydedilmedi.',
  manufacturing_plan_sales_order_line_not_approved: 'Satış siparişi onaylı değil; yalnız onaylı siparişin satırı bağlanır.',
  manufacturing_plan_sales_order_line_not_found: 'Sipariş satırı bu şirkette bulunamadı; bağ kaydedilmedi.',
  manufacturing_plan_customer_goods_require_subcontract_order:
    'Müşteri malı içeren plan yalnız fason hizmet siparişinin satırına bağlanır; bağ kaydedilmedi.',
}

/** The link change's refusal, in the user's terms. */
export function salesOrderLinkFailureText(status: number, code: string | null): string {
  if (status === 401 || status === 403) return 'Sipariş bağını değiştirme yetkiniz artık geçerli değil.'
  if (status === 404) return 'Plan bu şirket bağlamında bulunamadı.'
  if (status === 409 && code === 'manufacturing_plan_sales_order_link_changed') {
    return 'Planın sipariş bağı siz okuduktan sonra başka bir işlemle değişti; bağ kaydedilmedi.'
  }
  if (status === 409 && code === 'manufacturing_version_conflict') {
    return 'Plan siz okuduktan sonra değişti; sipariş bağı kaydedilmedi.'
  }
  if (status === 422 && code !== null && Object.hasOwn(UNPROCESSABLE, code)) return UNPROCESSABLE[code]
  if (status === 400) return 'Sipariş satırı veya sürüm sunucu tarafından kabul edilmedi.'
  if (status === 422) return `Sipariş bağı iş kuralı tarafından reddedildi (${code ?? 'rule_refusal'}).`
  return `Sipariş bağı kaydedilmedi (${code ?? status}).`
}
