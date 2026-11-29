export const CRITICAL_REQUEST_PREPARATION_TEXT = {
  title: 'Kritik yetki talebi hazırla', role: 'Talep edilecek kritik rol', choose: 'Rol seçin', question: 'Talep gerekçesi ve varsa açık geçerlilik tarihleri',
  intro: 'Bu alan yalnız mevcut ikinci kişi onaylı kritik rol talebini hazırlar. Normal rol ataması, yetki verme ve onaylama işlemi yapmaz. Göreli tarihler hesaplanmaz; gerekiyorsa açık tarih ve saat yazın.',
  prepare: 'Metinden talep taslağı hazırla', open: 'İnsan talep formuna aktar', unknown: 'Görev ayrılığı değerlendirilmediyse bilinmiyor olarak kalır. Birden fazla rol tek başına ihlal sayılmaz; kayıt bazlı hazırlayan/onaylayan ayrımı sürer.',
  unavailable: 'Talep kaynağı veya yetki değişti; taslak aktarılmadı.', holders: 'Aynı rolün diğer etkin kullanıcı sayısı', versions: 'Hedef atama sürümleri',
  handoff: 'Güncel kaynaktan doğrulanan talep önerisi. Aşağıdaki normal talep düğmesine siz basmadıkça kayıt oluşmaz; rol atanmaz.',
} as const

export const ROLE_ASSIGNMENT_FORM_PREPARATION_TEXT = { ...CRITICAL_REQUEST_PREPARATION_TEXT,
  title: 'Normal rol atama formunu hazırla', role: 'İnsan formunda atanacak normal rol', question: 'Atama gerekçesi ve varsa açık geçerlilik tarihleri',
  intro: 'Bu alan yalnız mevcut insan atama formunu doldurmak için öneri hazırlar. Kalıcı yetki talebi oluşturmaz ve rol atamaz. Göreli tarihler hesaplanmaz.',
  prepare: 'Metinden form önerisi hazırla', open: 'İnsan atama formuna aktar', unavailable: 'Form kaynağı veya yetki değişti; öneri aktarılmadı.',
  handoff: 'Bu bir form önerisidir, bekleyen yetki talebi değildir. Gerçek rol ataması yalnız aşağıdaki normal atama düğmesine yetkili insan bastığında native komutla gerçekleşir.',
} as const

export const ROLE_CAPABILITY_IMPACT_TEXT = {
  read: 'İzin ön koşullarından etkilenen aday işlemleri göster', title: 'Aday ekran ve işlem ön koşulları',
  notice: 'Bu liste yalnız mevcut izin kodları ile önerilen rol kodlarının birleşimini kayıtlı ön koşullarla karşılaştırır. Etkin yetki, kapsam, çalışabilirlik veya görev ayrılığı kararı değildir.',
  unavailable: 'Güncel ön koşul kaynağı doğrulanamadı; etki bilinmiyor.', none: 'Seçilen rolün kodlarıyla kesişen kayıtlı ön koşul bulunmadı. Bu, yetki veya görev ayrılığı için güvenli sonucu değildir.',
  missing: 'Kod birleşiminde hâlâ eksik ön koşullar', noneMissing: 'Kod eksiği görünmüyor; kapsam ve çalışma zamanı ayrıca doğrulanmalıdır.',
  detail: 'Teknik kaynak ayrıntısı',
} as const

export const ROLE_PREPARATION_BOUNDARY_TEXT = {
  title: 'İnsan formuna aktarım sınırı', sod: 'Sahip modülün görev ayrılığı değerlendirmesi', scope: 'Sahip modülün kapsam genişlemesi değerlendirmesi',
  unassessed: 'Değerlendirilmedi; güvenli veya uygun sonucu değildir.', conflict: 'Sahip modül çatışma bildirdi.', noConflict: 'Sahip modül çatışma bildirmedi; bu bir yetki veya işlem onayı değildir.',
  expands: 'Sahip modül kapsam genişlemesi bildirdi.', noExpansion: 'Sahip modül kapsam genişlemesi bildirmedi; etkin yetki verildiği anlamına gelmez.',
  humanRequired: 'Bu hazırlık etkin yetkiyi değerlendirmez ve izin vermez. Gerçek işlem yalnız yetkili insanın mevcut formu göndermesiyle yürür; sahip modül güncel yetki, kayıt sürümü, görev ayrılığı ve tekrarlı istek kurallarını yeniden uygular.',
} as const
