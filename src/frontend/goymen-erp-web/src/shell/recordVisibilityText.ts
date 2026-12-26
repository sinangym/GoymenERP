/** What a list holds, in the accusative the sentence needs. */
export const RECORD_SUBJECT = {
  salesOrders: 'satış siparişlerini', salesRequests: 'talepleri', quotes: 'teklifleri', dispatches: 'irsaliyeleri', salesInvoices: 'satış faturalarını',
  invoiceCandidates: 'faturaya hazır kayıtları', cancellations: 'fatura iptallerini', customerReturns: 'müşteri iadelerini', salesReports: 'rapor kayıtlarını',
  approvals: 'onay bekleyenleri', controlCenter: 'kontrol merkezi kayıtlarını', purchaseRequests: 'satın alma taleplerini',
  purchaseOrders: 'satın alma siparişlerini', incomingInvoices: 'gelen faturaları', serviceOrders: 'hizmet siparişlerini',
  additionalCosts: 'ek masrafları', shipments: 'sevkiyatları', planExcess: 'plan fazlası taleplerini',
} as const
export type RecordSubject = keyof typeof RECORD_SUBJECT

export const RECORD_VISIBILITY_TEXT = {
  narrowed: (subject: RecordSubject) => `Yalnız kendi kayıtlarınız gösteriliyor. Tüm ${RECORD_SUBJECT[subject]} görmek için yetki gerekir.`,
  unknown: 'Listenin kapsamı doğrulanamadı; yalnız kendi kayıtlarınız gösteriliyor olabilir.',
} as const satisfies Record<string, unknown>
