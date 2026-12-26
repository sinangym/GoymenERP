export const PRODUCTION_COST_TEXT = {
  title: 'Üretimde kalan malzeme (yalnız malzeme)', show: 'Üretim maliyetini göster', refresh: 'Yenile', subject: 'Üretim maliyeti',
  note: 'İşçilik ve genel gider bu tutarlara dahil değildir. Bu ekran fiş üretmez ve resmî bakiye değildir; Mikro ile ay sonunda karşılaştırılır.',
  total: 'Üretimde kalan toplam', left: 'İş emirlerinde kalan', semiFinished: 'Yarı mamul', unknownCost: 'Maliyeti henüz bilinmeyen malzeme var; toplamlar onu içermez.',
  empty: 'Henüz üretim maliyeti kaydı gelmedi.', more: (count: number) => `Yalnız ilk ${count} iş emri gösteriliyor; toplamlar hepsini içerir.`,
  order: 'İş emri', day: 'Son hareket', issued: 'Çıkan malzeme (kg)', customer: 'Müşteri malı (kg)', material: 'Malzeme (TL)', closed: 'Kapanışla çıkan (TL)',
  leftInProgress: 'Kalan (TL)', rounding: 'Yuvarlama farkı (TL)', reasons: 'Bekleyen', none: 'Yok', unknown: 'Tanınmayan bekleme nedeni',
  reason: {
    manufacturing_cost_pending: 'Malzemenin maliyeti bekleniyor.',
    manufacturing_material_cost_pending: 'Kapanış, bekleyen malzeme nedeniyle tamamlanmadı.',
    manufacturing_stock_class_unknown: 'Stok sınıfı bekleniyor.',
    manufacturing_cost_withdrawn: 'Bilinen maliyet sonradan geri alındı; yeni maliyet bekleniyor.',
    manufacturing_stock_class_withdrawn: 'Bilinen stok sınıfı sonradan geri alındı; yeni sınıf bekleniyor.',
    manufacturing_class_transfer_needed: 'Ticari maldan üretime geçiş (virman) gerekli.',
    manufacturing_original_missing: 'İade edilen malzemenin çıkış kaydı gelmedi.',
    manufacturing_input_missing: 'Kapanışta kullanılan bir malzeme kaydı gelmedi ya da kilosu farklı.',
    manufacturing_input_difference: 'Kapanışla çıkan tutar kullanılan malzemenin tutarına eşit değil.',
    manufacturing_scrap_account_pending: 'Hurda ya da fire hesabı onaylı değil.',
    manufacturing_left_unexplained: 'Kapanışla çıkan tutar malzemeden büyük; kayıt incelenmeli.',
  } as Readonly<Record<string, string>>,
} as const

export const productionCostReason = (code: string) => Object.hasOwn(PRODUCTION_COST_TEXT.reason, code)
  ? PRODUCTION_COST_TEXT.reason[code] : `${PRODUCTION_COST_TEXT.unknown} (${code})`
