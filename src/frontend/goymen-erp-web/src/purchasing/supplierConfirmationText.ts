export const SUPPLIER_CONFIRMATION_TEXT = {
  heading: 'Tedarikçi teyidi', note: 'İsteğe bağlı insan teyididir; sipariş onayı veya stok/para işlemi oluşturmaz.',
  open: 'Teyit kaydını aç', choose: 'Temiz PDF veya görsel belge seçin', document: 'Teyit belgesi', preview: 'Belgeyi ve sipariş sürümünü doğrula',
  record: 'Tedarikçi teyidini kaydet', source: 'Taslağın saklanan asıl belgesini bu siparişe bağla',
  sourceNote: 'Belge bağlamak teyit vermez. Sipariş ve belge sürümünü doğruladıktan sonra ayrıca teyidi kaydedin.',
  unsupported: 'Bu taslağın kaynak türü belge kasasına bu akıştan bağlanamıyor. Gerçek PDF/PNG/JPEG belgesini belge panelinden ekleyebilirsiniz.',
  pending: 'Sonuç bilinmiyor. Yeni işlem başlatmayın, sayfayı yenilemeyin; aynı işlemi yeniden sorgulayın. Böylece işlem iki kez kaydedilmez.', retry: 'Aynı işlemi tekrar sorgula', saving: 'İşlem sürüyor.',
  saved: 'Teyit kaydedildi.', attached: 'Asıl belge siparişe bağlandı; teyit henüz verilmedi.', refused: 'İşlem kaydedilemedi. Yetkiyi ve güncel belge/sipariş sürümünü kontrol edin.',
  verified: 'Güncel sipariş ve belge sürümü doğrulandı. Kaydetmek için insan teyidi gereklidir.', empty: 'Bu sayfada teyit kaydı yok.',
  previous: 'Önceki kayıt sayfası', next: 'Sonraki kayıt sayfası', old: 'Önceki sipariş veya belge sürümüne ait teyit',
  current: 'Güncel sürümlere bağlı teyit', sourceUnknown: 'Güncel belge kanıtı okunamadı; teyidin güncelliği doğrulanamıyor.',
  refresh: 'Güncel kaynakları yenile', version: 'Sipariş sürümü', selectOrder: 'Teyit taslağı hazır; ilgili gerçek siparişi seçin. Sipariş seçimi teyit vermez.',
} as const
