export const PURCHASE_COST_REVERSAL_TEXT = {
  title: 'İptal edilen alış faturalarının satılan maldaki maliyet farkı', show: 'Maliyet farklarını göster', refresh: 'Yenile', subject: 'İptal maliyet farkları',
  note: 'Bu tutarlar yalnız izlenir. Fiş üretilmez, Mikro’ya gönderilmez.', empty: 'Satılmış mala dokunan alış faturası iptali yok.',
  more: (count: number) => `Yalnız son ${count} kayıt gösteriliyor.`,
  invoice: 'Alış faturası', cancelledOn: 'İptal tarihi', saleDays: 'Satış günleri', parts: 'Satılan parça', difference: 'Geri alınan fark (TL)', sales: 'Satılan malın düzeltmesi (TL)',
  total: 'Satış maliyetine toplam etki (TL)', reasons: 'Neden bekliyor', none: 'Yok', unknown: 'Tanınmayan bekleme nedeni',
  reason: {
    purchase_cost_reversal_owner_undecided: 'Maliyet fişini ERP’nin mi Mikro’nun mu keseceği belli değil.',
    purchase_cost_reversal_cost_pending: 'Satılan malın doğru maliyeti henüz bilinmiyor.',
    purchase_cost_reversal_sale_period_closed: 'Satış ayı kapalı ya da açılmamış; müşavir kuralı bekleniyor.',
    purchase_cost_reversal_original_not_posted: 'Faturanın kendi maliyet farkı fişi hiç kesilmedi.',
  } as Readonly<Record<string, string>>,
} as const

export const purchaseCostReversalReason = (code: string) => Object.hasOwn(PURCHASE_COST_REVERSAL_TEXT.reason, code)
  ? PURCHASE_COST_REVERSAL_TEXT.reason[code] : `${PURCHASE_COST_REVERSAL_TEXT.unknown} (${code})`
