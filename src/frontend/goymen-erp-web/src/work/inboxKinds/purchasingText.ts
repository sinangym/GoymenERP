import type { WorkInboxModuleText } from './textTypes'

/** WP7: the Purchasing kinds added after W1-A (purchase request, supplier return cost exception, service order). */
export const PURCHASING_INBOX_TEXT: WorkInboxModuleText = {
  kinds: {
    'purchasing.request.v1': 'Satın alma talebi onayı',
    'purchasing.supplier-return-cost-exception.v1': 'Tedarikçi iadesi maliyet istisnası',
    'purchasing.service-order.v1': 'Hizmet / fason alış siparişi onayı',
    'purchasing.order-line-stock.v1': 'Alış siparişi stok satırı onayı',
    'purchasing.order-line-department.v1': 'Alış siparişi bölüm satırı onayı',
    'purchasing.order-line-general-manager.v1': 'Alış siparişi satırı genel müdür onayı',
    'purchasing.order-line-second-manager.v1': 'Alış siparişi satırı ikinci yönetici onayı',
  },
  rules: {
    'purchasing.request-approval-required': 'Gönderilen talep, hazırlayan ve gönderen dışında bir kişinin kararını bekliyor',
    'purchasing.supplier-return-manual-cost': 'Fatura maliyeti okunamadı; elle girilen birim maliyet (TL/kg) istisna onayı bekliyor',
    'purchasing.supplier-return-quantity': 'İade edilecek kg',
    'purchasing.service-order-approval-required': 'Her hizmet siparişi hazırlayandan farklı bir kişinin onayını gerektirir',
    'purchasing.service-order-price-revised': 'Onaylı sipariş fiyat revizyonuyla yeniden taslağa döndü; tekrar onay bekliyor',
    'purchasing.order-line-stock': 'Satırın türü: Stok',
    'purchasing.order-line-department': 'Satırın türü: Bölüm gideri. Siparişteki bölüm satırlarının KDV hariç toplamı bölüm limitiyle karşılaştırılır',
    'purchasing.order-line-investment': 'Satırın türü: Yatırım. Siparişteki yatırım satırlarının KDV hariç toplamı genel müdür limitiyle karşılaştırılır',
    'purchasing.order-line-whole-subcontract': 'Satır fason belgeye ait: reddedilirse bütün fason belge siparişten düşer',
    'purchasing.order-lines-decided': 'Satırlar karara bağlandı, siparişi tamamla. Siparişi hazırlayan kişi tamamlayamaz.',
    'purchasing.order-line-amount': 'Bu satırın KDV hariç tutarı',
    'purchasing.order-rejected-lines': 'Daha önce reddedilen satırlar bu onayla siparişten düşecek',
    'purchasing.service-order-own-material-subcontract': 'Kendi malzememizle giden fason siparişi',
  },
  roles: {
    'company-account': 'Cari hesap',
    'purchase-order': 'Alış siparişi',
    department: 'Bölüm',
  },
  permissions: {
    'purchasing.requests.approve': 'Satın alma talebi kararı',
    'purchasing.orders.lines.approve-department': 'Alış siparişi bölüm satırı onayı',
    'purchasing.orders.lines.approve-investment': 'Alış siparişi yatırım satırı onayı',
  },
}
