# Sinan Kararları — 29 Kasım 2026 (Kapanış bağlantıları)

**Kaynak:** Bu oturumda NOPO hizmet kontrolü ve temel birim transferi sorularına Sinan'ın doğrudan cevapları. Mevcut 41 paket içindeki bağlantıları netleştirir; yeni paket, rol ataması veya canlı aktivasyon değildir.

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| ALS-D133 | Siparişsiz hizmetin tek kontrolü | Dar, şirket kapsamlı hizmet kontrol izni tanımlanır. İlgili bölümün yetkilisi, gerçek kabulü kaydeden kişiden farklı olarak hizmeti bir kez kontrol eder. Aynı kabulün kısmi faturalarında tekrar onay istenmez; önemli kontrol kaynağı değişikliklerinde yeniden kontrol gerekir. Kontrol, gerçek kabulün içerik ve sürüm kanıtına bağlıdır; faturanın kısmi eşlenmesi tek başına yeni kontrol oluşturmaz. Yeni izin Critical olmaz ve hiçbir role otomatik atanmaz. Onaylı rutin gider politikası bulunmadığında muafiyet uygulanmaz. Malın ticari kontrolü, muhasebe ve ödeme yetkileri değişmez. | NOPO-MIN, Purchasing gerçek kabul kontrolü, native ekran ve Work yönlendirmesi |
| URN-D28 | Temel birim transferinde kısmi kabul | Gerçek temel birim miktarı üzerinden kısmi kabul yapılabilir. Kabul edilmeyen kalan miktar aynı transferin yoldaki stoğunda açık kalır. Fazla miktar veya kayıp, ayrı onaylı kurallar olmadan kesinleşmez. Otomatik tolerans, yapay kg dönüşümü veya stok silme uygulanmaz. Mevcut transfer altyapısı ve gerçek kaynak kimliği kullanılır; aynı fiziksel miktar ikinci kez hareket oluşturmaz. | UNIT-SCOPE, Inventory transfer, kabul belgesi ve miktar/stock bütünlüğü |
| AI-D57 | C8 ilk dar okuma pilotunun kaynak alanları | İlk pilot yalnız `counterparty.role-counts.v1`, `work.my-tasks.v1` ve `work.inbox-awaiting-me.v1` araçlarının yetkili kullanıcının şirketine ait toplu sayılarını, veri tamlığını ve mevcut kaynakta bulunan iş tarihini okuyabilir. İsim, kayıt kimliği, bağlantı, tutar, kayıt listesi ve hassas veri verilmez. Her çağrıda gerçek kullanıcı, şirket ve güncel izinler doğrulanır. Kaynak bağlantısı mevcut altyapıyla tamamlanır; gerçek OAuth/dış kimlik, sağlayıcı, hukuk ve aktivasyon ayrı insan onayı olmadan açılmaz. | C8 native araç okuyucusu, exact araç/alan kapısı ve kapalı başlangıç |

ALS-D130/131, URN-D27 ve mevcut görev ayrılığı/şirket izolasyonu/tekrar güvenliği korunur. Şirket, kişi, bölüm ve gerçek yetki atamaları insan kapısıdır. Mevcut kg/tartım toleransları bu kararla temel birimlere kopyalanmaz; yeni kayıp/fazla kabul veya değerleme politikası seçilmez.

## Bütünleşik kabule geçiş için dar kapsam yönü

Kaynak: Sinan'ın bu oturumdaki son doğrudan talimatı: “WP10 için mevcut SLA’lara dayalı geciken onay, sahipsiz onay ve geciken kişisel görev yaklaşımını; C2 için görev oluşturma, kayda not ekleme ve kişisel görev tamamlama kapsamını esas almayı öneriyorum. Mevcut kararlarla uzlaştır.” Bu yön mevcut paketlerin ilk kaynak kapsamını seçer; yeni eşik, grant veya aktivasyon kararı değildir.

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| YOL-D44 | WP10 dar başlangıç kapsamı | İlk istisna görünümü mevcut onay SLA’larına göre geciken onaylar, mevcut yetkiyle sahipsiz onaylar ve gerçek son tarihi geçmiş kişisel görevlerden oluşur. Yeni stok/risk/finans/üretim eşiği veya yeni görev motoru kurulmaz. Kaynak veya iş takvimi doğrulanamıyorsa durum belirsiz gösterilir; eksik kaynak sıfır veya zamanında sayılmaz. Başlangıç kapalıdır; mevcut şirket, güncel izin ve aktivasyon kapıları korunur. | Mevcut T2/WP10, Work owner okumaları ve ana sayfa |
| AI-D58 | C2 ilk üç komut ailesi | İlk aileler görev oluşturma, mevcut ERP kaydına not ekleme ve kişisel görevi tamamlama ile sınırlıdır. Mevcut kalıcı C1 önizleme/onay/yürütme hattı ve Work sahip modül komutları yeniden kullanılır. Görev tamamlama ticari onay/ret değildir. AI-D25 kapalı listesi, somut içerik onayı, güncel yetki, şirket, sürüm, idempotency ve yeniden başlatma güvenliği korunur. İnsan onayı olmadan komut veya özellik etkinleştirilmez. Yeni rol/izin atanmaz. | Mevcut T2/WP-C2, C1 defteri, Work komut portları ve insan önizlemesi |

C3 mevcut yetkili owner kaynaklarına bağlanır. Doğrulanamayan yetki/görev ayrılığı sonucu “değerlendirilmedi” kalır; güvenli veya yetkili sayılmaz. Kaynak sürümü kanıtlanamayan hedefte AI hazırlama kapalıdır. Mevcut native insan işlemindeki yeniden doğrulamalar korunur; yeni yetki motoru kurulmaz. Kesinleşmiş mali düzeltmenin bekleyen iki önerisi bu talimatla onaylanmış sayılmamıştır.

## Kesinleşmiş mali düzeltmenin kaynak miktarı ve değeri

Kaynak: Sinan'ın bu oturumda kesinleşmiş mali düzeltmenin tutar kaynağı sorusuna doğrudan cevabı: “Düzeltme tutarı, kesinleşmiş kaynak kaydın ilgili miktara karşılık gelen değerinden, mevcut para birimi ve yuvarlama politikasıyla hesaplansın.” Önceki kısmi düzeltmelerin dikkate alınması ve miktar/değer sınırının aşılmaması da açıkça onaylandı.

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| ALS-D134 | Kesinleşmiş mali sınıflandırma düzeltmesinin değeri | Düzeltme tutarı kesinleşmiş kaynak kaydın ilgili miktar payının değerinden, mevcut para birimi ve yuvarlama politikasıyla hesaplanır. Önceki kısmi düzeltmeler hesaba katılır; kaynak miktar ve değer aşılamaz. Güncel stok ortalaması üzerinden yeniden değerleme yapılmaz. Eski fiş, vergi, cari borç ve fiziksel stok değişmez; yalnız onaylı eski ve yeni hesaplar arasında kaynak kayda bağlı düzeltme fişi oluşur. Muhasebe personeli hazırlar, farklı yetkili Muhasebe Müdürü onaylar; mevcut dönem ve görev ayrılığı kuralları korunur. | Mevcut CORRECTION-MIN, Accounting kaynak payı ve native düzeltme fişi |

ALS-D132 yalnız kesinleşmemiş dağıtım içindir; ALS-D134 kesinleşmiş düzeltme değerini belirler, stok değerleme yöntemini değiştirmez. Mikro'ya aktarılmış kaydın düzeltmesinde dış mutabakatın kapanışı aşağıdaki ALS-D135 ile ayrıca belirlenmiştir. ALS-D134 tek başına dış sisteme aktarım, ikinci kayıt, yeni hesap eşlemesi veya kapalı dönemi açma yetkisi vermez.

## Mikro mutabakatı ve kaynak düzeltme ilişkisi

Kaynak: Sinan'ın bu oturumdaki ikinci mali düzeltme sorusuna doğrudan cevabı: “ERP’de ayrı onaylı düzeltme kaydı oluşturulabilsin. Mikro’daki ilgili düzeltme fişinin kanıtı doğrulanana kadar dış mutabakat açık kalsın ve Work üzerinden takip edilsin.”

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| ALS-D135 | Mali düzeltmede Mikro dış mutabakatı | ERP’de ayrı onaylı düzeltme oluşabilir; ilgili Mikro düzeltme fişinin kimliği ve tutarı doğrulanana kadar dış mutabakat açık kalır ve Work üzerinden izlenir. Eski kayıtlar korunur; aynı düzeltme ikinci kez aktarılmaz, mükerrer muhasebe kaydı oluşmaz. Gerçek Mikro aktarım yöntemi belirlenene kadar otomatik aktarım kapalıdır. Mevcut Belge Kasası, muhasebe ve mutabakat altyapısı kullanılır. Kanıt veya aktarım durumu bilinmiyorsa tamamlanmış sayılmaz. | CORRECTION-MIN, Mikro mutabakatı ve Work sahip modül okuması |

ALS-D135, ERP iç düzeltmesinin onaylı kaynak payı üzerinden yürütülmesine izin verir; dış sistemde işlem yapılmış veya dış mutabakat kapanmış olduğu iddiasını üretmez. Belge yüklemek tek başına Mikro doğrulama kanıtı değildir; doğrulanmış kaynak bulunana kadar dış kapanış güvenli kapalıdır.

Son kullanıcı teyidi: ALS-D135 kapsamında dış kapanış için yalnız belge yüklenmiş olması yeterli değildir; ilgili Mikro düzeltme fişinin kimliği ve tutarı doğrulanır. Bu teyit yeni aktarım veya otomatik işlem yetkisi vermez.
