/** ALS-D168: an invoice that waits for the supplier's corrected one. */
export const INVOICE_CORRECTION_TEXT = {
  heading: 'Düzeltilmiş fatura bekleniyor', subject: 'Düzeltilmiş fatura',
  intro: 'Bu fatura iade edilen malı da içerdiği için borç yazılmadı ve açık bekliyor. Tedarikçiden kalan malın düzeltilmiş faturasını isteyin.',
  next: 'Düzeltilmiş fatura gelince: önce onu ayrı fatura olarak kaydedip kalan malın kabulüyle eşleştirin, sonra buradan bağlayın.',
  receipts: 'Kabul ve iade durumu', columns: { order: 'Sipariş satırı', accepted: 'Teslim alınan', returned: 'İade edilen', remaining: 'Kalan', invoiced: 'Kesinleşen faturada', expected: 'Kalanın beklenen karşılığı' },
  unit: 'Miktarlar alış siparişinin birimiyle gösterilir.',
  expected: 'Beklenen tutar (KDV hariç, sipariş fiyatıyla; borç değildir)', confirmed: 'Kesinleşmiş borç (Finansa aktarılan düzeltilmiş fatura)',
  unknown: 'bilinmiyor', none: 'henüz yok',
  documents: 'Aynı malın diğer faturaları', noDocuments: 'Bu kabullere eşleştirilmiş başka fatura yok. Düzeltilmiş faturayı kaydedip eşleştirin.',
  net: 'KDV hariç', payable: 'Ödenecek', linked: 'Düzeltilmiş fatura olarak bağlı', link: 'Düzeltilmiş fatura olarak bağla', relink: 'Bağı bu faturaya çevir',
  linkOf: (number: string, action: string) => `${number}: ${action}`,
  settleHeading: 'Kontrol et ve sonuçlandır',
  settleHint: 'Bağlı fatura kesinleştikten sonra, fark onayı yetkisi olan ve bu faturaları kaydetmemiş, bağlamamış başka bir kişi sonuçlandırır. Stok, borç ve avans yeniden oluşmaz. Hizmet ve masraf satırlarını faturaların üzerinden siz karşılaştırın.',
  settleWaits: 'Bağlı fatura kesinleşmeden sonuçlandırılamaz.', settleReason: 'Kontrol notu', settle: 'Kontrol ettim, sonuçlandır', invalidReason: 'Ne kontrol ettiğinizi yazın.',
  notOfficial: 'Bu işlem resmî iptal değildir ve Mikro kaydı oluşturmaz.',
  notReopened: 'Sonuçlandırınca bu fatura kapanır ve yeniden açılmaz. Bu yüzden yerine geçen düzeltilmiş fatura programda iptal edilemez.',
  settled: 'Sonuçlandıran kontrol notu', corrected: (number: string) => `Yerine geçen düzeltilmiş fatura: ${number}`,
} as const
export const INVOICE_CORRECTION_PROBLEM: Readonly<Record<string, string>> = {
  purchasing_invoice_correction_mismatch: 'Seçilen fatura bu malın düzeltilmiş faturası olamaz. Aynı tedarikçi hesabı ve para birimiyle, bu faturadan sonra kaydedilmiş ve aynı kabullerle eşleştirilmiş olmalı.',
  purchasing_invoice_correction_already_used: 'Seçilen fatura başka bir hatalı faturanın yerine bağlanmış.',
  purchasing_invoice_correction_not_ready: 'Bağlı düzeltilmiş fatura henüz kesinleşmedi ya da bağ değişti. Önce faturayı kesinleştirin, sonra yeniden deneyin.',
  purchasing_invoice_correction_incomplete: 'Bağlı fatura kalan malın tamamını içermiyor. Kalan malın tamamı için düzeltilmiş fatura isteyin.',
  purchasing_invoice_maker_checker: 'Bu faturaları kaydeden, eşleştiren veya bağlayan kişi sonuçlandıramaz; başka bir yetkili sonuçlandırmalı.',
}
