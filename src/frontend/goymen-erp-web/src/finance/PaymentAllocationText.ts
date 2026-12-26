export const PAYMENT_ALLOCATION_TEXT = {
  heading: 'Ödemenin borçlara dağıtımı', account: 'Dağıtımın ait olduğu cari', item: 'Açık borç', choose: 'Seçin',
  amount: 'Dağıtım tutarı', reason: 'Dağıtım veya bırakma gerekçesi', submit: 'Dağıtım oluştur', release: 'Dağıtımı bırak',
  retry: 'Aynı isteği yeniden dene',
  finalCheck: 'Son kez sorgula ve denemeyi kapat',
  finalCheckHelp: 'Aynı istek aynı içerikle son kez gönderilir. Önceki gönderim kaydedildiyse kayıt gösterilir; sunucu başka bir kesin yanıt verirse deneme kapatılır ve form açılır.',
  finalOpen: 'Sunucudan kesin yanıt alınamadı; deneme açık kalıyor. Bağlantı veya oturum düzelince yeniden sorgulayın.',
  abandoned: 'Son sorguda eşleştirme kaydedilmedi ve deneme kapatıldı. Önceki gönderimin etkisini eşleştirme listesinden kontrol edin; gerekiyorsa yeniden girin.', previous: 'Önceki sayfa', next: 'Sonraki sayfa', refresh: 'Yeniden oku',
  original: 'Asıl cari', transferred: 'Devir fişi', available: 'Kullanılabilir', noDueDate: 'Vadesiz',
  empty: 'Bu sayfada dağıtılabilir açık borç yok.', saved: 'Dağıtım işlemi kaydedildi.',
  unknown: 'Sonuç bilinmiyor; aynı istek ve içerik korunuyor. Yeni işlem başlatılamaz.',
  refused: 'İşlem kaydedilmedi. Kaynakları yeniden okuyup tekrar seçin.', conflict: 'Kaynak değişti. Güncel kayıtlardan yeniden seçin.',
  statuses: { Active: 'Etkin', Released: 'Bırakıldı' },
  /** FNS-D253: the server's stated refusals for an advance linked to an order, each with its way out. */
  codes: {
    supplier_advance_linked_offset_pending: 'Bu avansın onay bekleyen bir mahsup önerisi var. Önce öneriyi onaylayın veya reddedin; sonra elle dağıtabilirsiniz.',
    supplier_advance_invoice_has_other_orders: 'Bu fatura avansın bağlı olduğu siparişe ait değil. Siparişin kendi faturasını seçin ya da sipariş kapanınca dağıtın.',
    supplier_advance_exceeds_order_share: 'Bu tutar, avansın bağlı olduğu siparişin bu faturadaki kesin açık payından fazla. Fark başka siparişe, siparişe bağlanmamış bir ödemeye, iadeye ya da siparişi kesin olmayan bir satıra ait olabilir. Daha küçük bir tutar girin.',
    supplier_advance_return_share_unproven: 'İade payı belirlenemedi: bu faturadan iade edilen malın hangi siparişe ait olduğu bilinmiyor. İade tutarı siparişine bağlanana kadar ayrılır. Daha küçük bir tutar girin.',
    supplier_advance_order_share_unavailable: 'Faturanın siparişlere düşen payı şu an okunamıyor; hiçbir şey dağıtılmadı. Daha sonra yeniden deneyin.',
    supplier_advance_linked_to_open_order: 'Bu avans açık bir siparişe bağlı; yalnız o siparişin faturalarına gider, eski borca dağıtılamaz. Siparişin sonraki faturası mahsup önerisi oluşturur; sipariş kapanınca, iptal edilince veya tamamen faturalanınca avans serbest kalır.',
  } as Readonly<Record<string, string>>,
} as const
