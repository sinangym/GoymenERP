# Sinan Kararları — 4 Aralık 2026, ek 2 (satış türü, ihraç kayıtlı süre aşımı, GTİP, kimlik türü değişiminin ayrıntıları, satış birimi ön değeri)

Bu belge önceki karar dosyalarını silmez; KIM-D85, KIM-D86, KIM-D87, KIM-D88, SAT-D484 ve SAT-D485'i ekler.
`SINAN_KARARLARI_2026-12-04_CARI_KIMLIK_EK1.md`'deki KIM-D82, KIM-D83, SAT-D482 ve SAT-D483 ile KIM-D66 geçerli kalır;
bu kararlar onların açık bıraktığı ayrıntıları seçer. EK1'in "Sınırlar" bölümündeki "süre dolduğu hâlde ihracat
bildirilmezse ERP'nin ne yapacağı" notunu SAT-D485 cevaplar. KIM-D88 ürün kartı hazırlık
Excel'indeki satış birimi ön değerini seçer. `SINAN_KARARLARI_2026-12-02_KAPANIS_SORULARI.md` S-11 2 Aralık'ta
cevaplanmış ve KIM-D71 ile kilitlenmişti ("kartta varsayılan satış birimi boru ve kutu profilde adet, diğer bütün
ailelerde kg"); 4 Aralık soru kartı onu yanlışlıkla "açık kalan kısım" diye sundu. KIM-D88'in KIM-D71'deki kart
varsayılanını değiştirip değiştirmediği cevaptan çıkmaz; Sinan'a soruldu (aşağıda Sınırlar). O dosyalar değiştirilmez.

**Kaynak:** Sinan, 4 Aralık 2026, Claude oturumunda (`session_015Usc2q8jAFkcFZYEt8FyHS`) iki soru kartına verdiği
cevaplar; Issue #1189 yorum 7418327217'de kayıtlı. "(Önerilen)" işaretleri soranındır. Serbest metin cevabı yoktur.

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması |
|---|---|---|---|
| 1 | Satış belgesinde varış ülkesi doğrudan ihracatta zorunlu olacak (SAT-D482). ERP bir satışın doğrudan ihracat olduğunu nereden anlasın? | Siparişte satış türü (Önerilen) | Siparişte tür alanı olur: Yurt içi / İhraç kayıtlı / Doğrudan ihracat. Yurt dışı kimlikli caride varsayılan Doğrudan ihracat, değiştirilebilir; tür irsaliye ve faturaya geçer. Bugünkü "ihraç kayıtlı" işareti (SAT-D147) bu alanın bir değeri olur. Seçilmeyenler: "Carinin kimliğinden: yurt dışı kimlikli cariye her satış doğrudan ihracat sayılır, değiştirilemez. Basittir ama yurt dışı firmaya yurt içinde teslim gibi istisnaları karşılamaz." · "Teslim adresinin ülkesinden: teslim adresi TR dışındaysa doğrudan ihracat sayılır. Adres eksik veya yanlış girilirse tür de yanlış çıkar." |
| 2 | İhraç kayıtlı satışta ihracatçı süresi içinde ihracatı bildirmezse ERP uyarıdan sonra ne yapsın? (SAT-D483 bunu açık bırakmıştı.) | Görev açılsın, engel yok (Önerilen) | Süre dolunca Work'te satış ve muhasebe sorumlusuna görev açılır, kapatılana kadar listede kalır. KDV farkı faturası mali müşavirle elle kararlaştırılır; ERP kendiliğinden fatura kesmez, satışı engellemez. Seçilmeyenler: "Görev + yeni satış onaya düşsün: görev açılır; ayrıca süresi geçmiş açık kalemi olan ihracatçıya yeni ihraç kayıtlı sipariş yetkili onayı olmadan kesinleşmez." · "Görev + KDV farkı taslağı: görev açılır; ERP KDV farkı için taslak fatura hazırlar, muhasebe onaylamadan kesilmez." |
| 3 | İhracat faturasında her satırda GTİP (gümrük tarife) kodu gerekir. GTİP nerede tutulsun? | Ürün kartında (Önerilen) | Kartta GTİP alanı olur (ör. 7208.xx); belge satırı kartın kodunu alır, gerekirse belgede değiştirilir. Ürün kartı Excel'ine GTİP kolonu eklenir. Kodların doğruluğu mali müşavir / gümrük müşaviri teyidiyle. Seçilmeyenler: "Ürün ailesinde: aile başına tek GTİP. Aynı ailede kalınlık veya kaplama farkı farklı GTİP gerektiriyorsa yetmez." · "Yalnız belgede: her ihracat faturasında elle girilir. Kart bakımı yok ama her faturada hata ve tekrar iş riski var." |
| 4 | Yanlış türle açılmış caride kimlik türü onaylı taleple değişince (VKN ↔ yurt dışı kimlik, KIM-D82) vergi dairesi ve e-Fatura mükellefiyet bilgisi ne olsun? | Kendiliğinden düzelsin (Önerilen) | VKN'den yurt dışına geçişte vergi dairesi ve e-Fatura mükellefiyet kaydı kapanır, tarihli geçmişte kalır. Tersinde talepte vergi dairesi zorunlu girilir; e-Fatura durumu "bilinmiyor" başlar, e-Belge katmanında sorgulanır. Seçilmeyen: "Onaylayan alan alan seçsin: talepte her alan için ne olacağı (sil, koru, yeni değer) elle belirtilir. Esnek ama yanlış kalan alan riski var." |
| 5 | Ürün kartı Excel'indeki "Varsayılan satış birimi" kolonu hangi ön değerle doldurulsun? (Sipariş satırında her zaman değiştirilebilir, KIM-D66; S-11'in açık kalan kısmı.) | Hepsi kg, adetliyi siz seçin (Önerilen) | Bütün ailelerde ön değer kg. Adetle satılan ürünlerde Excel'de "adet" seçilir. Stok ve kantar kg olduğu için en az düzeltme gerekir. Seçilmeyenler: "Boru/kutu profil adet, diğerleri kg: yuvarlak boru, kare ve dikdörtgen kutu profil adet; sac, HEA/HEB/IPE/NPU/NPI, köşebent, lama, kare demir ve inşaat demiri kg." · "Sac kg, bütün uzun ürünler adet: rulo, kesilmiş sac ve bant kg; boru, profil, köşebent, lama, kare demir ve inşaat demiri adet." Not: soru S-11'i açık diye sundu; S-11 2 Aralık'ta KIM-D71 ile cevaplanmıştı ve seçilmeyen ilk seçenek KIM-D71'in kart kuralıdır. |
| 6 | Açık siparişi, irsaliyesi veya ödenmemiş faturası olan caride kimlik türü değişimi talebi (KIM-D82) ne olsun? | Uyarıyla izin (Önerilen) | Onaylayan açık belgeleri listede görür. Onaylarsa yeni belgeler yeni kimlikle açılır; eski belgeler kendi tarihindeki kimlikle kalır (KIM-D83 tarihli geçmiş). Seçilmeyen: "Engellensin: açık belgeler kapanana kadar talep onaylanamaz. Daha sıkı ama yanlış kimlikle yeni belge kesilmeye devam eder." |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| KIM-D85 | Kimlik türü değişiminde vergi dairesi ve e-Fatura mükellefiyeti (KIM-D82'nin ayrıntısı; KLN-D38/4) | Onaylı taleple VKN/TCKN'den yurt dışı kimliğe geçişte carinin vergi dairesi ve e-Fatura mükellefiyet kaydı kapanır; ikisi de tarihli geçmişte kalır, silinmez. Yurt dışı kimlikten VKN/TCKN'ye geçişte talepte vergi dairesi zorunludur; e-Fatura mükellefiyet durumu "bilinmiyor" olarak başlar ve e-Belge katmanında (İP-23) sorgulanır. Onaylayanın alan alan seçimi yoktur. Uygulama ayrıntısı (geri alınabilir): ret kodları ve ekran metinleri dilimde belirlenir. | Cari aggregate'i, kimlik türü değişimi talebi (KIM-D82 dilimi), tarihli kimlik geçmişi, e-Belge temeli |
| KIM-D86 | Açık belgeli caride kimlik türü değişimi (KIM-D82'nin ayrıntısı) | Açık siparişi, irsaliyesi veya ödenmemiş faturası olan caride tür değişimi talebi engellenmez. Onaylayan, onay ekranında carinin açık belgelerini görür ve uyarıyı kabul ederek onaylar. Onaydan sonra yeni belgeler yeni kimlikle açılır; mevcut belgeler kendi tarihindeki kimlikle kalır (KIM-D83). Uygulama ayrıntısı (geri alınabilir; cari pasife alma uyarısındaki ilkeyle aynı: ALS-D99, NEEDS-PORT): açık belge listesi her modülün kendi okuma sözleşmesinden gelir; okunamayan kaynak "bilinmiyor" uyarısıdır, "açık belge yok" sayılmaz. | Kimlik türü değişimi talebi ve onay ekranı; Satış, Satınalma ve Finans okuma portları (modüller arası sözleşme, K3) |
| KIM-D87 | GTİP (gümrük tarife kodu) | GTİP ürün kartında tutulur. Satış belgesi satırı kartın GTİP'ini alır ve belgede değiştirilebilir. Kodların doğruluğunu mali müşavir veya gümrük müşaviri teyit eder; Uygulama ayrıntısı (geri alınabilir): ERP kod listesi veya doğrulama kuralı seçmez. Ürün kartı hazırlık Excel'inde GTİP kolonu bulunur. | Ürün kartı, satış belgesi satırı, ihracat faturası (e-Belge temeli İP-23), ürün kartı hazırlık Excel'i |
| KIM-D88 | Ürün kartı hazırlık dosyasında varsayılan satış birimi ön değeri (KIM-D66; KIM-D71 ile ilişkisi açık) | Ürün kartı hazırlık Excel'inde bütün ailelerde varsayılan satış birimi kg olarak ön doldurulur; adetle satılan ürünlerde dolduran kişi "adet" seçer. Kartın varsayılan satış birimi sipariş satırında değiştirilebilir (KIM-D66). Bu karar bir ön değerdir. KIM-D71'deki kart varsayılanının (boru ve kutu profil adet, diğerleri kg) bu kararla değişip değişmediği cevapta yok: `NEEDS-SINAN` (Issue #1189). Uygulama ayrıntısı (geri alınabilir): cevap gelene kadar KIM-D71 kart için geçerli kalır; Excel'de kg ön değeri durur ve dolduran boru/kutu profilde "adet" seçebilir; kart içe aktarımı ana veri yetkilisinin onayından geçer (KIM-D46'daki kg/m içe aktarma onayına benzetildi). | Ürün kartı hazırlık Excel'i, ürün kartı içe aktarma |
| SAT-D484 | Siparişte satış türü (SAT-D482'nin ayrıntısı; SAT-D147) | Satış siparişinde satış türü alanı bulunur: Yurt içi, İhraç kayıtlı, Doğrudan ihracat. Yurt dışı kimlikli caride varsayılan Doğrudan ihracattır, değiştirilebilir. Tür irsaliye ve faturaya geçer. Bugünkü "ihraç kayıtlı" işareti (SAT-D147) bu alanın bir değeri olur. Varış ülkesinin zorunluluğu (SAT-D482) bu alana bakar. | Satış siparişi, irsaliye, fatura; e-Belge temeli (İP-23) |
| SAT-D485 | İhraç kayıtlı satışta süre aşımı (SAT-D483'ün açık bıraktığı nokta) | Süre dolduğu hâlde ihracatçı ihracatı bildirmezse Work'te satış ve muhasebe sorumlusuna görev açılır; görev kapatılana kadar listede kalır. ERP kendiliğinden KDV farkı faturası kesmez veya taslak hazırlamaz ve yeni satışı engellemez; KDV farkı faturası mali müşavirle elle kararlaştırılır. Süre ve uyarı günü SAT-D483'teki gibi mali müşavir teyidiyle Ayarlar'da tutulur. | Satış (ihraç kayıtlı fatura/sevkiyat), Work görevi, Ayarlar |

## Uygulama sırası

- KIM-D85 ve KIM-D86, KIM-D82 ile aynı cari diliminde (K3) uygulanır. KIM-D86'nın açık belge okuması modüller arası
  sözleşmedir; kaynağı olmayan modül "bilinmiyor" uyarısı verir (ALS-D99, NEEDS-PORT ilkesi).
- KIM-D87 ve SAT-D484, SAT-D482/SAT-D483 ile birlikte Satış + e-Belge temeli diliminde planlanır; ürün kartına GTİP
  alanı Ürün diliminde (migration, K3) eklenir.
- SAT-D485, SAT-D483'ün ihracat takibi dilimindedir.
- KIM-D88 ürün kartı hazırlık Excel'inde uygulandı (4 Aralık 2026); kod değişikliği gerektirmez.

## Sınırlar

- GTİP kodlarının hangisinin hangi ürüne ait olduğu bu kararda seçilmedi; mali müşavir / gümrük müşaviri teyidiyle
  ürün kartı Excel'inde doldurulur. GTİP 72/73 "imal" yorumu (YOL haritası, mali müşavir teyidi) ayrıca açıktır.
- İhraç süresi ve uyarı günü SAT-D483'teki gibi mali müşavir teyidine bağlıdır; teyit gelene kadar uyarı ve görev
  çalışmaz.
- KIM-D88 ile KIM-D71'in ilişkisi açık: (a) KIM-D88, KIM-D71'deki aile varsayılanının (boru ve kutu profil adet) yerine
  mi geçer, yoksa (b) KIM-D71 kart için geçerli kalır ve dolduran boru/kutu profilde "adet" mi seçer? Sinan'a
  `NEEDS-SINAN` olarak soruldu (Issue #1189); cevap yeni bir ek karar dosyasına yazılır.
- SAT-D140'a göre "ihraç kayıtlı" siparişteki vergi durumu alanının bir değeridir ve cari kartından otomatik okunmaz.
  SAT-D484 bu değeri satış türü alanına taşır; carinin kimliğinden gelen varsayılan yalnız "Doğrudan ihracat"tır,
  "İhraç kayıtlı" yine elle seçilir. KDV %0 kuralının (SAT-D147) ve varış ülkesi zorunluluğunun (SAT-D482) bu alana
  nasıl bakacağı Satış diliminde tasarlanır.
- Görevin kimlere açılacağı, rol adıyla değil izinle belirlenir; rol–kişi ataması S-1 şablonuyla Sinan'dan gelir.
- Deployment, environment, secret, Settings aktivasyonu, grant/rol/Critical, production aktivasyonu, `OPEN-*` kapatma
  ve `.claude/settings.json` insan kapıları değişmedi.
