/** Turkish texts of the home page charts (TEK-03: no literal Turkish in TSX). Plain language, no codes on screen. */
export const HOME_CHARTS_TEXT = {
  heading: 'Özet grafikler',
  currency: 'Para birimi',
  count: 'Adet',
  amount: 'Tutar',
  approvals: {
    title: 'Bekleyen onaylar',
    subject: 'Bekleyen onaylar',
    kind: 'Tür',
    overdue: 'Süresi geçmiş',
    notOverdue: 'Süresi geçmemiş',
    unknown: 'Süresi belirsiz',
    total: 'Toplam',
    description: (items: number, kinds: number) =>
      `Kararınızı bekleyen ${items} kayıt, ${kinds} türe ve süresinin geçip geçmediğine göre çubuklarla gösteriliyor.`,
    tableCaption: 'Bekleyen onaylar: türe ve süreye göre adet',
    partial: (limit: number, kinds: readonly string[]) =>
      `Şu türlerde yalnız ilk ${limit} kayıt sayıldı; gerçek sayı daha fazla olabilir: ${kinds.join(', ')}.`,
    unavailable: (kinds: readonly string[]) => `Şu türler şu anda okunamadı ve grafikte yok: ${kinds.join(', ')}.`,
    open: 'Onaylarım sayfasına git',
  },
  aging: {
    title: 'Müşteri alacak yaşlandırması',
    subject: 'Alacak yaşlandırması',
    asOf: (date: string) => `Ölçüm tarihi: ${date}. Her para birimi ayrı gösterilir; para birimleri birbirine çevrilmez ve toplanmaz.`,
    description: (currency: string, date: string) =>
      `${currency} cinsinden açık müşteri alacakları, ${date} tarihine göre vade aralıklarında çubuklarla gösteriliyor.`,
    tableCaption: (date: string) => `Müşteri alacak yaşlandırması (${date}), para birimine göre`,
    buckets: {
      notDue: 'Vadesi gelmemiş',
      dueToday: 'Vadesi bugün',
      overdue1To30: '1-30 gün',
      overdue31To60: '31-60 gün',
      overdue61To90: '61-90 gün',
      overdue90Plus: '90+ gün',
      dueUnknown: 'Vadesi bilinmeyen',
    } as Readonly<Record<string, string>>,
    total: 'Toplam açık',
    totalLine: (currency: string, total: string, dishonoured: string) =>
      `${currency} toplam açık alacak: ${total}. Karşılıksız çek/protestolu senet (toplamın içinde): ${dishonoured}.`,
    itemCount: 'Açık kalem',
    dishonoured: 'Karşılıksız çek/protestolu senet (toplamın içinde)',
    windowFull: 'Açık kalem sayısı okuma sınırını aştığı için yaşlandırma eksik gösterilmez. Raporlar sayfasından daha dar bir okuma yapın.',
    notConnected: 'Alacak bilgisi şu anda bağlı değil.',
    more: 'Tüm para birimleri bu grafiğe sığmadı; tam liste Raporlar sayfasında.',
    open: 'Raporlarda aç',
  },
  risk: {
    title: 'Müşteri çek/senet riski',
    subject: 'Çek/senet riski',
    asOf: (date: string) => `Ölçüm tarihi: ${date}. Her para birimi ayrı gösterilir; para birimleri birbirine çevrilmez ve toplanmaz.`,
    description: (currency: string, metric: string) =>
      `${currency} cinsinden müşteri çek ve senetleri, durumlarına göre ${metric} olarak çubuklarla gösteriliyor.`,
    countsOnly: 'Bazı tutarlar size gösterilmediği için grafik adetleri gösteriyor.',
    exposure: (count: number, amount: string) => `Açık risk: ${count} adet — ${amount}`,
    tableCaption: (currency: string) => `Müşteri çek/senet riski — ${currency}`,
    status: 'Durum',
    byAmount: 'tutar',
    byCount: 'adet',
    open: 'Çek/senet portföyüne git',
  },
} as const
