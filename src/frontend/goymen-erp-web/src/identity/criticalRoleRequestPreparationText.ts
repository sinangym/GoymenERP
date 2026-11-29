export const CRITICAL_REQUEST_PREPARATION_TEXT = {
  title: 'Kritik yetki talebi hazırla', role: 'Talep edilecek kritik rol', choose: 'Rol seçin', question: 'Talep gerekçesi ve varsa açık geçerlilik tarihleri',
  intro: 'Bu alan yalnız mevcut ikinci kişi onaylı kritik rol talebini hazırlar. Normal rol ataması, yetki verme ve onaylama işlemi yapmaz. Göreli tarihler hesaplanmaz; gerekiyorsa açık tarih ve saat yazın.',
  prepare: 'Metinden talep taslağı hazırla', open: 'İnsan talep formuna aktar', unknown: 'Görev ayrılığı değerlendirilmediyse bilinmiyor olarak kalır. Birden fazla rol tek başına ihlal sayılmaz; kayıt bazlı hazırlayan/onaylayan ayrımı sürer.',
  unavailable: 'Talep kaynağı veya yetki değişti; taslak aktarılmadı.', holders: 'Aynı rolün diğer etkin kullanıcı sayısı', versions: 'Hedef atama sürümleri',
  handoff: 'Güncel kaynaktan doğrulanan talep önerisi. Aşağıdaki normal talep düğmesine siz basmadıkça kayıt oluşmaz; rol atanmaz.',
} as const
