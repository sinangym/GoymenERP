# Tamamlama planı — kesinleşmiş kullanıcı kararları (19 Aralık 2026)

Bu dosya yalnız Sinan Göymen'in 19 Aralık 2026'da verdiği kararları kaydeder. Plan önerileri, denetim önerileri ve ajan çıkarımları karar değildir ve burada yer almaz.

Bu kayıt `KARAR_SICILI.md`'ye işlenmemiştir. Sicile işlenmesi ayrı bir değişiklik ve iki bağımsız belge incelemesi ister.

## K-01 Yapay zekâ
Açılışta yapay zekâ kapalı kalır. Mevcut AI çalışması korunur, ayrı takvimle ilerler. #1466 ve #1467 bekler.

## K-02 Codex
Codex yalnız bağımsız doğrulayıcı, finansal hesap denetçisi, ekran–API eşleşme incelemecisi ve ikinci kod incelemecisidir. Yazma yetkisi yoktur. Kod veya test yazmaz, test çalıştırmaz; depoya, panoya veya Issue'ya yazmaz; PR açmaz. Bulguları koordinatör kaydeder. AG-035 için Codex yazarlığı önerisi kaldırıldı.

## K-03 Kalite kuralları
Mevcut kalite kuralları sürer. Finans, muhasebe, yetki, veritabanı ve stok işlerinde iki bağımsız inceleme ve test kanıtı gerekir.

## K-04 Bağlantı ve talepler
100 t bağlantı satış sözleşmesinde izlenir. Ürün belirleme ve sevk talepleri bağlı siparişin içinde ayrı ve sürümlüdür. Aynı miktar iki kez düşülmez. 20 t talep 22 t olursa yalnız 2 t fark işlenir; kalan 78 t olur. Fiziksel stok kesin sevkte düşer. Ayrı ön sipariş modülü yoktur.

## K-05 Belge ve yazdırma
Yalnız asıl dekont, hazırlayan kontrol edip onaya başarıyla gönderdiğinde, bir kez otomatik yazdırılır. Yapay zekâ kapalıyken çalışır. Kuyruğa alma ve fiziksel baskı ayrı kaydedilir. Yeniden deneme ikinci finans hareketi veya ikinci otomatik baskı üretmez. Baskı hatası görünür olur ve onay akışını durdurmaz.

## K-06 Zorunlu kapsam
Zorunlu görev sayısı 70'tir: 62'si 25 Aralık kesimine kadar, 8'i sonraki aşamalarda planlıdır. Bu sayı 70 işletme kabul maddesinden ayrı izlenir. Otomatik erteleme yoktur.
- AG-062, AG-064, AG-065, AG-067 zorunludur.
- AG-078: tahsilat, ödeme, çek/senet ve mahsup fiş kaynakları canlıdan önce.
- AG-081: dar çekirdek canlıdan önce — faturalanmamış kesin sevkin tam iptali; sevkiyat sorumlusu talep eder, satış müdürü bağımsız onaylar. Kısmi ve faturalı düzeltme Ocak'a kalır.
- AG-079, AG-108, AG-109, AG-110, AG-111, AG-112, AG-113 hemen yapılır, açılışta kaymaz.
- Yanlış sevkiyatın varsayılan düzeltmesi müşteri iadesi değildir.

## K-07 Takvim
Kod kesimi 25 Aralık akşamı; prova-2 26–27 Aralık; kabul ve düzeltme 28–30 Aralık; dur/devam 31 Aralık; yükleme ve mutabakat 1–3 Ocak; kullanım 4 Ocak 2027. Güvenlik, finansal bütünlük ve kabul gevşetilmez. Açık P0/P1 kabul hatasına istisna yoktur. Diğer her kaçırma sebep, etki, geçici yöntem, sahip ve kesin bitiş tarihiyle ayrıca kullanıcıya gelir. 1 Şubat yalnız alternatiftir.

## K-08 / K-09 / K-10
K-08: #1450–#1455 tek yeni oturuma devir hazırlanır, başlatılmaz. K-09: pano ve devir tasarımı doküman olarak tutulur. K-10: #1440 netleştirilir; yeni FX geliştirmesi yoktur.

## K-11 Mikro
Ürün Mikro Jump. Entegrasyonun tamamlanması hedeflenir. Genel elle aktarım istisnası yoktur; elle aktarım yalnız ayrı onay, mükerrer önleme, günlük mutabakat, sahip ve bitiş tarihiyle olur. Hesap eşlemesi mali müşavir onayı ister. Gerçek şirket verisi GitHub'a veya AI oturumlarına yüklenmez.

## Diğer
- İlk prova 21–22 Aralık sentetik veriyle yapılır; çalıştırmadan önce ortam, sürüm, kapsam, veritabanı etkisi, geri dönüş, başarı ölçütü ve maliyet onaya sunulur. Çalışmayan veya kısmen çalışan prova başarılı sayılmaz.
- Kapasite: plan A (iki ek oturum), 25 Aralık denenir. Oturumlar O-3 onayından önce açılmaz. Ücretli ek kaynak kullanılmaz.
- AG-080 70 zorunlu görevin dışındadır; ayrı karar olarak sunulacaktır. Elle düzeltme veya erteleme onaylı sayılmaz.
- 19 Aralık onayı yalnız O-1, O-2, O-5 ve O-9 içindir. Genel START-GO verilmedi.
- 19 Aralık ikinci onay: O-3 kademeli — yalnız 20 Aralık A (AG-079, AG-108, AG-109, AG-110) ve B (AG-111, AG-112, AG-113) oturumları; ayrı görev dalı ve dosya sınırı; birleştirme, yeni test yürütme, canlı değişiklik, migration uygulama ve ücretli kaynak yetkisi içermez. O-8: yalnız prova-1 hazırlığı; yürütme ayrı onay. O-4, O-6, O-7 bekler; CC-005 bekler. #1468 taslak kalır.
- Codex kullanıcının kendi hesabından ayrı oturumda başlatılır; Claude ortamında Codex kurulumu veya oturum açma yapılmaz.

## 19 Aralık 2026 — üçüncü karar seti
- **O-3 kademeli:** 21 Aralık C, D, E; 22 Aralık G ve H — yalnız bağımlılıkları hazır işler. F kapsam dışı (O-4). En fazla 13 oturum; kapasite yetmezse daha az. Yetki: yalnız kod ve test yazma, kendi görev dalına commit/push. Test, derleme, CI, PR, birleştirme, migration uygulama, kurulum, rol/yetki atama, ücretli kaynak, canlı işlem yok. Ortak kayıt dosyaları doğrudan değişmez.
- **AG-110 = Seçenek 3:** yalnız etkilenen satırlar bekler; ortak koşul değişirse etkilenen bütün satırlar bekler; onayda son durum yeniden kontrol edilir, çakışmada otomatik kabul yok; sevk edilenin altına düşen revizyon reddedilir; yalnız fark bir kez işlenir; rette eski satır aynen geçerli. Miktarlar ayrı gösterilir: T−Ü (ürün belirlenmemiş), Ü−S (belirlenmiş, sevk edilmemiş), T−S (toplam sevk edilmemiş); açık talep ve tahsis ayrı, ikinci kez düşülmez. Talep ürün belirlemeyi aşarsa ek ürün belirleme açık onay ister.
- **AG-080 = A:** tam çözüm canlı öncesi zorunlu; toplam 71 zorunlu görev. Sahip G; fiş C; cari/ödeme planı Finans tek dosya sahibi.
- Gerçek prova dökümleri son tarihi 23 Aralık izlenir; 31 Aralık kapanış verisi ayrı tutulur.
- Codex bağımsız ve çevrimdışı; yeni Codex oturumu başlatılmaz. CC-005 bekler, AI kapalı. O-4, O-6, O-7 bekler. Prova yürütme ve test DB migration'ı iki ayrı onay ister. Canlıya geçiş ayrıca onaylanır.

## 19 Aralık 2026 — dördüncü karar seti (R6)
- **AG-176 "Müşteri iadesi ve fatura kuruş bütünlüğü":** zorunlu üst görev; toplam **72 zorunlu görev** (70 işletme kabul maddesinden ayrı). Üç alt görev bağımsız kapanır: AG-059-01, AG-059-02, AG-058-01 (AG-058-02/03 aynı sahipte ayrı kabul maddesi). E koordine eder; 14. oturum açılmaz. AG-077 bağlıdır. AG-072 satın alma/stok kabulüne ayrılmıştır.
- **AG-059-01:** İstanbul iş günü kuralı korunur; ilk başarılı kabulün ekonomik tarihi ve kimliği tekrar denemede değişmez; önceki kabul doğrulamalardan sonra, taksit ön kontrolünden önce bulunur; aynı anahtarla değişmiş içerik reddedilir. İkinci finansal kayıt kanıtlanmış sayılmaz.
- **AG-059-02:** `PartyLedgerService.cs` sahipliği #1469 ile çözülene kadar ikinci yazan yok. AG-067 tek başına kapatmaz.
- **AG-058-05 → AG-062 (E)** ve **AG-058-07 → AG-034 (D)**; AG-034 dayanağı KIM-D64 ve CARI-DEC-004.
- **AG-007** P0 kalır. **AG-064:** D'nin testleri ile dağıtıcıyı bağlama/çalıştırma sahipliği ayrıdır; gerçek teslim ve kesinti sonrası yeniden teslim kanıtı olmadan kapanmaz; canlıda etkinleştirme yetkisi yok.
- **AG-059-03 / MRK-133** P0 önceliğini korur; tolerans içi tutar sessizce silinmez; mali müşavir gerektiren alanlar açık kalır.
- **AG-058-04** A'da kalır; **AG-059-06/07** öneridir. AG-058-06/08/09/10 ilgili kartlara bağlanır; ekranı düzeltmek için sunucu izni gevşetilmez.
- **A kuralları:** bağlantı ve sevk talebi işlemleri ayrı yetkilendirilebilir (görüntüleme; ürün belirleme ve revizyonu; sevk talebi; sözleşme miktarı artış onayı); yalnız eksik izinler ortak listeye önerilir, kişiye yetki atanmaz. 100→120 t mevcut sözleşmeye bağlı ticari revizyon önerisidir: hazırlayan kendi artışını onaylayamaz, mevcut yetkili satış onay zinciri kullanılır, rol adı tahmin edilmez, onaya kadar tavan 100 t; onayda sürüm, tahsis, rezervasyon, sevk ve ticari koşullar yeniden kontrol edilir, yalnız +20 t bir kez işlenir; rette 100 t korunur; artış kendiliğinden sipariş, sevk veya stok hareketi üretmez. DEC-SAL-002 korunur: ürün belirleme talebi otomatik sipariş satırı açmaz; uygun satıra bağlanır, yoksa kullanıcı aynı ekrandan açıkça sipariş/revizyon başlatabilir. 20→22 t'de ek 2 t ayrı onay ister.
- **B kuralı (OPEN-PRINT-03):** tetik anı, hazırlayanın orijinal dekontu kontrol edip onaya başarıyla göndermesidir; taslak kaydı, dosya adı değişikliği, yetkili onayı veya finansal kayıt tek başına baskı başlatmaz. Bu adımı olmayan akışta baskı kapalı kalır; yeni mali onay kademesi ve tetikleyici uydurulmaz. Yalnız orijinal; şirket ve belge başına en fazla bir otomatik iş; yeniden gönderim ikinci iş üretmez; belirsiz yazıcı sonucunda otomatik yeniden basma yok; yetkili ve gerekçeli tekrar baskı ayrı kaydedilir; yazıcı arızası finansı geri almaz.
- **AG-080:** esas, bekleyen iadenin ilgili açık borca henüz yansımamış kısmı kadar fazla ödemenin engellenmesidir; ilgisiz borçlar kilitlenmez; kontrol sunucuda, ödeme onayından ve kesin kayıttan önce.
- **Eksik eşleme:** tahmini veya kısmi fiş yok, Mikro aktarımı yok, boşluk görünür, tekrar denemede tek fiş. Tüm operasyonel kayıtların koşulsuz devamı onaylanmadı; işlem başına öneri ayrıca sunulur.
- Yetki: yalnız bu doküman dalında kart ve karar güncellemesi. Yeni yazma alanı, oturum, kurulum, derleme, test, PR, CI, merge, tren yazımı, migration, yetki, gerçek veri, ücretli hizmet ve canlı işlem yok.

## 19 Aralık 2026 — beşinci karar seti (R7)
- **Erken derleme:** yalnız tek seferlik izole derleme ve hedefli test onaylandı; sabit sürümler tren-13 `507943f124`, A `62dc74122c`, B `b0c592cba6`. Prova, test veritabanı, gerçek SQL, migration uygulaması ve canlı geçiş izni yok. Erken derleme prova sayılmaz.
- **#1473 → main** ve **main → tren-13** bekler; otomatik birleştirme ayarlanmaz. 2. işlem, 1. işlem sonrası main kontrolleri ve güncel tren SHA'sı doğrulanarak ayrıca değerlendirilir.
- **20→22 t:** onaylı ürün miktarı, açık sevk talebi ve fiziksel tahsis ayrılır. Onaylı ürün miktarı 20 t ise ek 2 t, mevcut sipariş veya ürün belirleme revizyonu üzerinden hazırlayandan farklı yetkili tarafından onaylanır; tahsis değişikliği tek başına ticari yetki sağlamaz; mevcut bağımsız revizyon onayı karşılıyorsa mükerrer onay eklenmez. 22 t zaten onaylı ve yalnız sevk talebi artıyorsa yeni ticari onay aranmaz; aynı miktar iki kez düşülmez. Tavan aşımında ticari artış revizyonu gerekir. AG-110 Seçenek 3 ve eşzamanlılıkta yeniden doğrulama sürer.
- **OPEN-PRINT-03:** banka ödemesinde hazırlayanın açık "Kontrol ettim ve onaya gönder" adımı iş kuralıdır; yalnız başarıyla iletilen güncel sürüm onaylanabilir; mevcut bağımsız onay korunur, ikinci yönetici onayı yok. Orijinal dekont o anda mevcut ve doğrulanmışsa tek otomatik iş; dekont banka işleminden sonra oluşuyorsa boş belge/ERP özeti basılmaz, sonradan ekleme ve ayrı baskı kararı akışı sunulur. Masraf ödemelerinde tüm işlemlere banka dekontu şartı yok; banka ve kasa belge gereksinimleri ayrılır. Banka tahsilatında otomatik baskı şimdilik kapalı (işlev kapsamda kalır). B Finance durum geçişlerini değiştirmeden önce dosya sahibi, kapsam ve kabul senaryosunu sunar. Fiziksel yazıcıya bağlanılmaz.
- **Eksik eşleme:** gerçekleşmiş/doğrulanmış dış işlem kaydedilir ve "muhasebeleşmeyi bekliyor" izlenir; başlatılmamış ödeme/transfer taslakta bekler; tekrar ikinci stok/cari/nakit hareketi üretmez; fiziksel iade mali iade onayı değildir; eksik fişe bağlı mahsup ve ilgili kapanış ilerlemez; tahmini/kısmi fiş ve Mikro aktarımı yok; AG-080 fazla ödeme engeli korunur; hesaplar mali müşavir teyidi ister.
- **P15:** 81 P0 açılış değerlendirmesinde kalır; 36 yeni görev açılmaz; topluca kapsam dışı sayılmaz. Kullanılmayacak işlev için kapsam kararı ancak kapalı kalma, diğer akışlara etki, sorumlu ve yeniden değerlendirme tarihiyle sunulur.

## Altıncı karar seti (R8, 20 Aralık 2026)

- **#1473 / GOV-D21:** 19–20 Aralık dondurmasına istisna yok. #1473 acil önceliğini korur; kontroller salt okunur izlenir, yeniden
  çalıştırma ve otomatik birleştirme yok. En erken 21 Aralık (Türkiye saati) yalnız 1. işlem (main) için ayrı onay istenir; başvuru
  öncesi head `d83458161a…`, main `ca8e2c6c97…`, çakışma, tam CI ve bağımsız inceleme kanıtı yeniden kontrol edilir. Devam eden,
  atlanan veya iptal edilen iş başarılı sayılmaz. Aynı hesaptaki iki COMMENTED kaydı GitHub APPROVED sayısına girmez; ajan
  bağımsızlığı oturum kayıtlarıyla kanıtlanamıyorsa açıkça yazılır. 2. işlem (tren-13) 1. işlemden ve main kontrollerinden sonra ayrı.
- **R8 tek seferlik doğrulama:** taban `507943f124…`, A `a073e3ac34…`, B `584da96ce5…` için yeni izole derleme ve hedefli test.
  Yalnız orkestratöre aittir; A–H oturumlarına çalıştırma izni geçmez. Sonuç sonraki commit'lere taşınmaz.
- **R7 temizliği:** `/var/tmp/iso-r7` ve `isor7` koşullu temizlik onayı (kanıt korunduktan sonra, güvenle doğrulanabilen kısım).
- **AG-058-11 → AG-177, AG-058-12 → AG-178:** canlı öncesi zorunlu uygulama işleri; 72 → **74**. 70 işletme kabul maddesi, 81 P15
  P0 kaydı ve Codex teknik ciddiyetleri ayrı kalır. İkisi de K3; son sürümde iki bağımsız inceleme, gerçek SQL ve ekran kanıtı olmadan
  kapanmaz (bu kural şimdi çalıştırma yetkisi vermez). AG-177 sahibi G (WorkInbox kaynağı dosyası açıldı; iki ön yüz dosyası F #1451
  sonrası). AG-178 sahibi E (sekiz dosya, dar kapsam). Çakışan dosyalar bekler, bağımsız bölümler sürer.
- **A, 20→22 t:** onay mercii mevcut satış siparişi onay yetkilisi; otomatik yetki yok. 22 t onaylıysa yalnız sevk talebi değişiminde
  yeni ticari onay yok. 20 t onaylıysa +2 t için aynı şirket, sözleşme, satır ve geçerli revizyonu kapsayan bağımsız onay; mevcut
  onay kapsıyorsa ikinci kez istenmez; eski 20 t onayının farklı kişiden gelmesi tek başına yetmez. Kapsam yoksa revizyon başlatma veya
  artış talebini bağımsız onaya iletme yolu sunulur; 422 çıkmazı yok. `sales.contracts.allocation.increase.approve` yalnız gerekirse
  mevcut satış onay rolü için öneri listesine girer; tavan aşma yetkisi vermez. 100→120 için `sales.contracts.commitment.increase.approve`
  ayrı kalır. `Math.Min` sorusu doğrulama sorusudur, kanıtsız kusur açılmaz.
- **A, C9 kapsamda:** hazırlayan yalnız kendi bekleyen revizyonunu gerekçe ve beklenen sürümle geri çeker; onaylı sürüm, arada yapılmış
  sevkler ve bağımsız satırlar korunur; tekrar ikinci etki üretmez; onayla yarışta tek karar; sipariş iptali ayrı.
- **B, ADR-PRT-002 altı cevap:** iş kuralı olarak B'ye iletildi (hazırlayan kendi güncel taslağını açık teyitle gönderir; eski bekleyen
  taslaklar gönderilmemiş; dekontsuz gönderim açık uyarıyla, baskısız; onayda belge yeniden doğrulanır, değişen taslak eski gönderimle
  onaylanamaz; sonradan eklenen orijinal için ayrı yetkili gerekçeli "Belgeyi bas"; masrafta yeni gönderim adımı yok). Banka ödemesinde
  tek otomatik tetik: doğrulanmış orijinal dekontla başarıyla kalıcılaşan gönderim; fiziksel yazıcı kanıtı gelene kadar otomatik baskı
  kapalı. ADR-PRT-002'deki Codex yazarlığı atfı düzeltilecek (K-02: Codex yalnız inceleyici). B'ye Finance geçişi ve ortak kayıt
  yazma izni yok. Finance banka ödemesi geçişi için tek yazar ataması bekliyor (öneri: `hazirlik/17` son bölüm).
- **P15:** 81 kayıt açılış değerlendirmesinde; 10/7/35/29 tarihsel; 52 = 2–4. gruplarda kod veya karar+kod. 15 sahipsiz kayıt için
  koordinasyon dağılımı: H (043, 231, 233, 234, 235, 251, 255, 399, 181), açılış/mutabakat (067, 225, 452; Finans katkı), E (057, 205,
  208). Bu dağılım geliştirme izni değildir; öneriler `hazirlik/17`.
- **Değişmeyen:** 13 oturum sınırı; C/D/E 21, G/H 22 Aralık; F O-4 bekler; yeni oturum yok; Codex O-5 yeniden başlamaz; #1469 birleşene
  veya kapanana kadar `PartyLedgerService.cs`'de ikinci yazar yok; ücret, rol, kalıcı kurulum, CI, PR, merge, migration uygulama,
  gerçek veri, canlı işlem ve O-8 yürütme izni yok.

## Yedinci karar seti (R9, 20 Aralık 2026)

Kaynak: Sinan'ın R9 talimatı. Ayrıntı ve kanıt: `hazirlik/20_R9_Koordinasyon_ve_4_Ocak_Hatlari.md`.

- **#1473:** main ve tren-13'teki içerik korunur. Geri alma, tekrar birleştirme, otomatik birleştirme ve yeniden koşum yok.
  Koruma geçmiş işleme geriye dönük yetki vermez. 21 Aralık birleştirme talebi (op-1) kapatıldı. Karar çelişkisinin
  incelemesi açık.
- **Tek koordinasyon noktası:** Çelişen talimatlar orkestrasyon oturumunda toplanır. Her main/tren işlemi şu alanlarla
  izlenir: işlem, kaynak ve hedef tam SHA, kapsam, karar kaynağı, zaman, tek uygulayıcı, kullanım durumu. Çelişkide yalnız
  o işlem bekler. GOV-D21 diğer işler için sürer; dondurmanın bitişi kendiliğinden işlem başlatmaz. O-6 ile main ve tren
  yazımı için yeni onay yok.
- **A:**
  - C9'da A seçeneği: hazırlayanın geri çekmesiyle son onaylı ticari içerik Approved durumuna döner; sürüm sayacı geri
    alınmaz; geri çekme ile ret ayrı olaylardır.
  - Kısmi bağlı satırda, başka dağılım yoksa önce bağlı pay kullanılır (30/20/21 → bağlı 0, serbest 9).
  - 20→22 t artışında farklı ve yetkili kişinin güncel revizyon onayı yeterlidir.
  - Yalnız kendi Satış dosyaları.
- **B ve Finance:** Banka ödeme gönderim geçişinin Finance sorumlusu mevcut Finans (FX/DBS/kart) oturumudur. Atama yazma
  izni değildir; sorumluluk kabulü bekleniyor. B baskı sınırında kalır. Codex yalnız inceleyicidir.
- **Eski taslaklar:** #1093, #1099, #1102, #1109 ve #1155 kapatılmaz, değiştirilmez, birleştirilmez. Aynı yöntemde ikinci
  yazar olmaz. #1102/#1109/#1155 alanında (`ConsumePlanAllocationAsync`) ayrık düzenleme izni yoktur.
- **Dar ve koşullu yazma izinleri** (yalnız ilgili oturumun kendi dalı ve doğrudan test metinleri; çalıştırma izni değildir):
  - **H:** AG-041'den sonra ve çakışma yoksa `InventoryStore.StockCounts.cs` içinde sayım onayında kg ve adet tahsis
    güvencesi (MRK-181). Ortak StockLedger değiştirilmez. Üretim yolu kapanmadan bulgu kapanmaz.
  - **H — MRK-255:** H koordinatör ve fiziksel dönüş okumasının tek sahibidir. Yeni sözleşme, Lojistik ve ortak kayıt
    yazımı açılmadı.
  - **G — MRK-255 satın alma tarafı:** AG-033 sonrası ve doğrulanmış fiziksel dönüş kaynağı hazır olduğunda yalnız şu üç
    dosya: `Purchasing.Domain/Services/PurchaseServiceOrder.cs`,
    `Purchasing.Infrastructure/Persistence/PurchaseIncomingInvoiceMatchSource.Services.cs`,
    `Purchasing.Infrastructure/Persistence/PurchasingStore.ServiceInvoiceBindings.cs`.
- **4 Ocak 2027 hatları:** DİLME (BANT), BORU/PROFİL, BOY KESME ve BOYAMA. Soğuk hadde listede yok. MRK-233 sicilde kalır.
  Hat teyidi AG-020, AG-042, değerleme, rol ve ekran kararlarının yerine geçmez.
- **TK-3:** Fason ortak tartıda teorik kg kaynağı `LoadedKgAtWeighing`tır (KLN-D113 TK-3). Yeni karar istenmez.
- **Değişmeyen:**
  - 13 oturum sınırı.
  - C/D/E 21 Aralık, G/H 22 Aralık öncesi açılmaz.
  - F O-4 bekler. AI kapalı. CC-005 bekler.
  - #1469 sonuçlanana kadar `PartyLedgerService.cs` için ikinci yazar yok.
  - Codex O-5 yeniden başlamaz.
  - Ortak kod, izin ataması, pin, OpenAPI, CI, PR, merge, tren yazımı, migration, canlı veri, Mikro, baskı, ücretli kaynak
    ve O-8 yürütmesi yok.
  - R8 derleme izni bitti; yeniden derleme, test ve silme yok.

## Sekizinci karar seti (R10, 20 Aralık 2026)

Kaynak: Sinan'ın R10 talimatı (doğrudan). Issue #1189 yorum 7875692606 (19 Ara 22.16.55 UTC) ayrı bir aktarımdır; yetkinin
kaynağı R10'dur. Ayrıntı: `hazirlik/21_R10_Islem_Yetkisi_ve_Dort_Hat.md`. Öneriler (`hazirlik/21` §8, §10) karar değildir.

1. **İşlem onayı:** Orkestrasyon oturumu, koşullar sağlandığında `claude/tren-13` ve main işlemlerini Sinan adına tek tek
   onaylayabilir. Tren-13 → main bu yetkidedir ve kendi kararını gerektirir. Hazır işlem için aynı onay ikinci kez
   istenmez. R9'daki "O-6 ile main ve tren yazımı için yeni onay yok" maddesi bu yetkiyle yer değiştirir; R9'un op-1'i
   kapalı kalır ve yetki geçmişi onaylamaz.
2. **Kuyruk:** 21 Aralık kuyruğu hazır olana göre, tek tek ilerler. Baştaki sorun bağımsız hazır işi durdurmaz. Toplu
   onay yok.
3. **Dört hat:** 25 Aralık akşamına kadar en küçük düzeltmeler. Ortak formlar tek ön yüz yazarında (UX/menü oturumu). H
   stok ve onay kontrollerine öncelik verir. Kanıtı eksik hat açılmaz. Yeni zorunlu kartlar AG-179…AG-182 (74 → 78).
4. **Tahsisli parça:** Üretim çıkışında tek yazar H, kendi dalında: `ConsumePlanAllocationAsync` ve tahsis hesabı;
   `request.PieceCount` taşıyan çağrı; doğrudan testler. R9 sayım izni sürer. StockLedger, şema, ortak kayıt ve diğer
   yöntemler kapalı.
5. **Revizyon kontrolü bağlama:** #1478 çakışmasından sonra tek entegrasyon yazarı bağlar. A senaryoları ve tarifi verir;
   ortak kayıt dosyasına yazmaz.

- **Sınırlar:** GOV-D21 19–20 Aralık sürer; ilk yürütme en erken 20 Ara 21.00 UTC (21 Ara 00.00 TR). 22 Ara 09.00 UTC
  kesimi kullanılmaz. Tek yetkili uygulayıcı; kaynak yazarı bağımsız inceleyici olamaz. Toplu otomatik birleştirme, dal
  koruması aşma, force-push ve kanıtsız tekrar yasak. Yetki; iş kararı, canlı kurulum, kullanıcı yetkisi, ücretli iş,
  O-4/O-7/O-8, veritabanı işlemi ve canlıya geçiş değildir. Diğer oturumlar onay veremez. GitHub yorumu ve dış duyuru yok.
- **Değişmeyen:** 13 oturum sınırı; C/D/E 21, G/H 22 Aralık; F O-4 bekler; AI kapalı; CC-005 bekler; #1469 bitmeden
  `PartyLedgerService.cs`'e ikinci yazar yok; Codex O-5 yeniden başlamaz; test koşumu ve silme ayrı onay.

## Dokuzuncu karar seti (R11, 20 Aralık 2026)

Kaynak: Sinan'ın R11 talimatı (doğrudan). R10'un beş kararı sürer; karar 5'te entegrasyon yazarı UX/menü. Ayrıntı:
`hazirlik/22_R11_Kararlar_Kuyruk_ve_Kapasite.md`. Öneriler ve talepler (`hazirlik/22` §3.3, §5 ekran seçimi) karar değildir.

1. **Adet koruması:** H'nin kendi dalındaki izni, tahsis kimliği olmayan üretim çıkışında `CurrentFreePositionAsync`
   içindeki adet korumasına, adedi taşıyan çağrıya ve doğrudan test metinlerine genişler. Tahsisli yol ve sayım izni
   sürer. Başka yöntem, StockLedger, şema, ortak kayıt veya genel stok değişikliği yok.
2. **BORU/PROFİL:** Dört ondalıklı birim kg 25 Aralık akşamına hedeflenir. Yetişmezse 4 Ocak 2027'de hattın tamamı ERP'de
   kapalı. Üç ondalıklı ürünlerle sınırlı açılış yok. Yetişse de diğer zorunlu kabul kanıtı eksikse hat açılmaz.
3. **Banka ödemesi — seçenek 1:** Boyama formu bittikten sonra DBS-2 veya KK-2'den yalnız bir ekran UX/menü yazarına
   devredilir. Finans gönderim işini 25 Aralık akşamına yetiştirmeyi dener. Üretim formu yarıda bırakılmaz; iki ekran
   devredilmez. Fiilî baskı, rol verme ve kanıtsız açılış kapsam dışı.

- `hazirlik/21` §10'daki üç soru bu kararlarla cevaplandı.
- İşlem yok: R10/R11 kapsamında kullanılan onay 0. Bu metin hiçbir PR'a peşin onay vermez.

## Onuncu karar seti (R12, 20 Aralık 2026)

Kaynak: Sinan'ın R12 talimatı (doğrudan). R10 ve R11 kararları sürer. Ayrıntı: `hazirlik/23_R12_Gecici_Deneme_ve_Kararlar.md`.

1. **Geçici deneme (b):** Önce #1441'in sahibi yalnız iki mimari denetim kaydını taşıyan küçük bir K3 PR açar. İki bağımsız
   inceleme tamamlanınca tren oturumu tek bir geçici aday ve tek bir taslak PR açar ("GEÇİCİ DOĞRULAMA — BİRLEŞTİRİLMEYECEK").
   Yalnız iki PR'ın ilk otomatik kontrolleri; tekrar yok. En erken 20 Ara 21.00 UTC. #1488, #1441'in tamamı, ücretli kaynak
   ve birleştirme izin dışı. Geçici başarı tren veya main'e aktarılmaz.
2. **Dilme onay kontrolü:** Gerçek süreç Slitting ve bant tanımı yoksa H sunucuda ilk onayı ve yeniden onayı durdurur.
   Taslak kaydı ve eski kayıtların görüntülenmesi korunur. H'nin ek izni bu kontrol ve doğrudan test metinleriyle sınırlı.
3. **İade gösterimi:** Onaylı fiziksel müşteri iadesinden sonra brüt sevk, iade, net teslim ve net açık miktar ayrı gösterilir
   (100 sevk, 20 iade, kapatılmamış ve tolerans dışı → brüt 100, iade 20, net teslim 80, net açık 20 kg). Yeniden sevk ayrı
   kararla başlar; iade kendiliğinden sevk talebi, talimat, tahsis veya sevk yetkisi üretmez.

- `hazirlik/22` §3.3, §9.1 ve §9.5'teki deneme önerileri bu kararla cevaplandı.
- İşlem yok: R10–R12 kapsamında kullanılan tren/main işlem onayı 0.

## On birinci karar seti (R16, 20 Aralık 2026)

Kaynak: Sinan'ın bu görüşmede kartlara doğrudan yanıtları (R16 metni; karar saati bilinmiyor, orkestrasyonda en geç 11.48 UTC
görüldü). R10–R12 kararları ve dondurma sürer. Ayrıntı: `hazirlik/27_R16_Kalici_Aday_Banka_Kasa_Yerel_Test.md`.

1. **Kalıcı tren adayı:** "Geçici plan kalksın. Tek aday hazırlansın, iki bağımsız tam incelemeden sonra tek PR ve ilk
   otomatik koşulara izin veriyorum." R12 karar 1'in iki geçici PR planı kalktı (0/2 kullanımla kapandı). Dokuz dosyalık tek
   K3 aday, hedef tren-13 tek PR ve açılıştaki ilk otomatik işler. Birleştirme dahil değil.
2. **Banka ve kasa:** "Banka ve kasa için açıkça onaya gönderme şartı olsun. #1501 taslak olarak korunsun." Eski/yeni banka
   taslakları ve kasa tediyesi açık gönderim ister; geçmiş onay/kayıt korunur. Geriye dönük yetki, DB uygulaması veya
   birleştirme talimatı değildir.
3. **Yerel kontroller:** "Derleme, birim ve sentetik gerçek SQL testlerine izin veriyorum." Yetkili yazılım işlerinde izole
   ortamda; Actions, tren, main, gerçek veri, ortak DB, tarayıcı provası, ücretli kaynak, Mikro, baskı, canlı kabul, O-5
   dışarıda; yeni yazım yetkisi doğmaz.

- Bekleyen: kart teyit koşulu (4), AG-177 iki dosya ve payda (5), Mikro yıl kaynağı (6); açık soru: eksik fişin hemen
  düzenlenmesi (7). Aktarılmış kart yanıtları bu sete yazılmadı.

## On ikinci karar seti (R17, 20 Aralık 2026)

Kaynak: Sinan'ın doğrudan yanıtları (R17; saat bilinmiyor, orkestrasyonda en geç 12.16 UTC görüldü). Uygulama tercihleri ve
gerekçeleri alıntı dışında: `hazirlik/28_R17_AI_Payi_Satis_Snapshot_Onayci_Kasa.md` §2.

8. **Kalıcı adayın AI payı:** "Hepsini tamamlamak istiyorum mantıklı olan hangisi ise" — orkestrasyon mevcut #1465 sahibini seçti;
   bekletme yalnız üç AI kaydı için kalkar. Başka maddeler için toplu onay değildir.
9. **A'nın iki migration'ı:** "A kendi dalında iki Designer dosyasını ve Sales snapshot'ını doğru sırayla üretsin. Birleşik adayda
   tekrar doğrulansın."
10. **Önceki göndericinin onay hakkı:** "Mantıklı olan hangisi ise onaycı herzaman gönderilenler değişse bile onaylayabilir" —
    hazırlayan, düzenleyen ve son gönderen dışlamaları sürer; bankada gönderen hazırlayandır (R8).
11. **Kesin kayıtta teyit:** "Kasa çıkışı gerçekleşti" teyidi zorunlu olsun. Bankada "Banka sonucu gerçekleşti" kalsın.

- Bekleyen: 4 (kart teyidi), 5 (AG-177), 6 (Mikro yılı), 7 (eksik Mikro fişi). #1501 taslak kalır; birleştirme, DB uygulaması yok.

## On üçüncü karar seti (R18, 20 Aralık 2026)

Kaynak: Sinan'ın aynı görüşmedeki doğrudan yanıtları (saat görünmüyor; orkestrasyonda en geç 12.40 UTC; ek serbest metin yok).
Uygulama karşılıkları alıntı dışında: `hazirlik/29_R18_Alti_Karar_ve_582_Ayrimi.md` §2.

4. **Kart teyidi:** "Özgün soru, seçilen yanıt, ek metin ve zaman doğrulanabiliyorsa kabul edilsin. Ortak hesap yorumu tek başına yetmez."
5. **AG-177 paydası ve G yazımı:** "Evet. Onaylı dilim bağlıysa dilimin kalanı, hiç bağ yoksa açık sipariş satırının kalanı kullanılsın. G yazabilsin."
6. **Mikro yılı:** "Muhasebe tarihinin takvim yılı, örnekte 2027."
7. **Eksik Mikro fişi:** "Eksik fişten kaynağına geçip düzeltelim. Çözülemezse o fiş gerekçesiyle beklesin, hazır ikisini kullanıcı ayrıca seçip aktarabilsin."
12. **Bağlantı veri kısıtı:** "Evet. A, henüz uygulanmadığı doğrulanan migration'ı ve doğrudan testlerini kendi dalında düzeltsin. Yeni sütun eklenmesin."
13. **Kasa gönderimi:** "Bankadaki gibi yalnız hazırlayan göndersin. Finans iki türü ve doğrudan testlerini yerelde düzeltsin."

- Sınırlar: #1501 taslak, push/birleştirme yok; yeni rol, sütun, matris kuralı yok; G 22 Aralık; 8–11 numaraları değişmez.

### Ek — 20 Aralık 2026 13.47 UTC civarı (R20 ile aynı mesaj; yeni set açılmadı)

Sinan'ın doğrudan yanıtı (orkestrasyonun Finans sorusuna): "Finans ayrı inceleme dalına gönderilebilir."
Uygulama (alıntı dışında): yalnız karar-13 yerel başı, yeni ve PR'sız bir inceleme dalına tek push; #1501 kaynak dalı ve taslak durumu değişmez; PR, etiket, elle tetikleme, birleştirme yok. Ayrıntı `hazirlik/31` §1.

### Ek — 20 Aralık 2026 ~13.56 UTC (seçenek kartı; yeni set açılmadı)

Soru: düzenlenip taslağa dönen eski banka/kasa ödemesinin listede bulunamaması (yalnız en yeni 50) için kesimden önce ne yapılsın? Sinan'ın seçimi: "Kesimden önce düzelt (Önerilen)" — sonraki sayfa, "taslağa dönen / benim hazırladıklarım" süzgeci, kasa satırı adı; Finans inceleme dalında yerel test + iki bağımsız inceleme; push/PR yok (seçenek metni). Uygulama: `hazirlik/31` §11.

### Ek — 20 Aralık 2026 ~14.05 UTC (yeni set açılmadı)

Sinan'ın doğrudan yazısı: "bütün açık oturumlardan kapanması gereken artık işi kalmayanları kapatalım, sen Orchestration olarak ana kordinatörsün, diğer tüm açık veya açılacak oturumlar bunu bilsin senden onay alıp sana sorabilir"
Uygulama (alıntı dışında): işi biten oturum arşivlendi; açık oturumlara ve C/D/E, G/H açılış görevlerine koordinatör satırı eklendi. Mevcut kapılar (K-03, R10 tekil işlemler, insan kapıları, makbuzlar) değişmez. Ayrıntı `hazirlik/31` §12.

### Ek — 20 Aralık 2026 ~14.02 UTC (seçenek kartı; yeni set açılmadı) — masraf onayı (#1503)

- İkinci onay adımında ret: "Yalnız kuraldaki rol (Önerilen)" — ikinci adımda onay da ret de yalnız kuraldaki rolden.
- Kural ilk adım için rol belirtse de ilk onay: "Hayır, herkes (Önerilen)" — onay yetkisi olan ve beyan sahibi olmayan herkes; rol kısıtı yalnız ikinci adımda.
Soru koordinatör oturumundan geldi (K3-A 6430486905). Ayrıntı `hazirlik/31` §13.

### Ek — 20 Aralık 2026 ~14.08 UTC (Sinan'ın yapıştırdığı danışman metni §6; yeni set açılmadı) — oturum sınırı ve koordinasyon

- Toplam açık oturum ≤22, eş zamanlı aktif çalışan ≤13; bekleyen ve aktif ayrı izlenir. Orchestration ana koordinatör.
- C/D/E (21 Ara) ve G/H (22 Ara) takvimde açılabilir; bağımlılık, çalışma alanı çakışması ve aktif sınır kontrolü olmadan geliştirmeye başlamaz.
- Finans yalnız yerel; push/PR yok; karar 13 korunur; yeni sürüme iki bağımsız inceleme; önceki dokuz dosyalık inceleme #1501 zincirinin tamamı sayılmaz.
- Masraf: beyanı hazırlayan, çalışan–kullanıcı eşlemesi sonradan değişse de kendi beyanını onaylayamaz. Bekleyen beyan sessizce yeni matrise geçmez; uygulama değişikliği gerekiyorsa önce seçenekler Sinan'a sunulur.
- #1500 CI kökü çözülür, #1503 yeniden doğrulanır; yerel yeşil tren kabulü değildir. #1439 tek işlem onayı sürer; İP-27 yedi PR tekil; O-5 başlamaz.
- "ERP'de AI sipariş formu" oturumuna koordinatör bildirimi: AI işini yeniden başlatma izni değildir; CC-005 ve #1466'ya yeni işlem yok.
Ayrıntı `hazirlik/31` §14; merkezi tablo `hazirlik/KOORDINASYON_DURUM.md`.

### Ek — 20 Aralık 2026 ~14.20 UTC (seçenek kartı) — takılan masraf beyanının çıkışı (#1503)

- "Taslağa döndür (Önerilen)": beyan sahibi ya da yetkili kişi beyanı taslağa döndürür; güncel matrisle yeniden gönderilir, onay baştan başlar; geçmiş korunur; fiş aynı beyanda kalır, 11.15.18 fiş kilidi gevşemez. Geri çekme kapanış olarak kalır.

### Ek — 20 Aralık 2026 ~14.25 UTC (seçenek kartı) — Finans AG-058-54 incelemeye aktarım

- "Yama mesajla (Önerilen)": push/PR yok; yerel baş 147dc679 (ağaç 7294acc5) iki bağımsız inceleyiciye format-patch ile gider, ağaç eşleşmesi doğrulanır.

### Ek — 20 Aralık 2026 ~14.50 UTC (seçenek kartları) — İP-17 K1c Mikro aktarımı

- Hazırla adımında makbuz okuma izni yoksa: "Olduğu gibi (Önerilen)". İstek bütünüyle reddedilir (403); rol okuma iznini içermelidir.
- Kodsuz Hazır fiş (7885362903): "Gerekçeyle beklesin (Önerilen)". Fiş "Cari rolü belirsiz" gerekçesiyle Kuyruk'ta bekler; kural ya da eşleme tanımlanınca yeniden değerlendirilir.
- Hesap kodu eksikliği: "Ekran yok, süreçte (Önerilen)". Kod muhasebe paket sürecinde tamamlanır; fiş gerekçesiyle bekler; yeni ekran yok.

### Ek — 20 Aralık 2026 ~15.15 UTC (seçenek kartları) — masraf onay görünümü ve NEEDS-SINAN 7885736810

- Masraf (#1503): onaylayan, karar vereceği beyanın satırlarını ve fişlerini salt okunur görür: "Salt okunur görünsün (Önerilen)".
- 7885736810 M1 fatura: "Cari kapalıyken dursun (Önerilen)". Fatura kesim, iptal ve içe aktarma uçları Cari durdurulunca durur.
- M2 kur farkı: "Değer yazan dursun (Önerilen)". Ekstre eşleştirme açık; defter değeri Kasa ile, kur farkı etkilediği grupla durur.
- M3 stoğa yakın adımlar: "Değer değiştiren dursun (Önerilen)".
  - Stok değerini değiştirenler Stok durdurulunca durur.
  - Müşteri iadesini kesinleştirme Stok ya da Cari durdurulunca durur.
  - Belge, ayırma, tartım ve yükleme açık kalır.
  - Etiket dönüşümü Stok'ta kalır.
  - Her uç kendi kodunda doğrulanır.
- M4 banka/kasa daraltması ve taslağa döndürmenin onaylayana açılması: kart cevaplanmadı; bugünkü davranış sürer.

### Ek — 20 Aralık 2026 ~17.40 UTC (seçenek kartı, toplu sorular)

- 7885736810 M4 banka/kasa: "İkisi birlikte (Önerilen)". Bugünkü davranış kalır.
- Masraf taslağa döndürme yetkisi: "Hayır, sahip ve yönetici (Önerilen)". Onaylayan beyanı taslağa döndüremez, reddeder.
- Onaylarım'da tam ret nedeni: "Canlıdan sonra (Önerilen)". Kesime kadar genel cümle kalır.
- O-4: "22 Aralık'ta açılsın (Önerilen)". F, G ve H ile 22 Aralık'ta açılır; yalnız #1450–#1455 dosyaları. Bağımlılık, çakışma ve oturum sınırı kontrolü yapılır.

### Ek — 20 Aralık 2026 ~17.55 UTC (seçenek kartları 1a, 1b, 1c, 2)

- 1a: "Önce aday, sonra main (Önerilen)". K3 adayı iki tam inceleme ve yeşil CI ile tren-13'e girer; sonra tren-13 → main. Main birleşimi bu kararla onaylanmadı; kontrol çıktısıyla ayrı tek işlem kartı gerekir.
- 1b: "Tren-14'e (Önerilen)". Tren-13 yalnız adayla kapanır. Tren-14 dalı, tren-13 main'e girdikten sonra main'den açılır. İçine alınan her PR R10 onayı ister.
- 1c: "Liste onayı (Önerilen)". Kapıları tamam olan PR'lar PR, head SHA ve inceleme kimlikleriyle tek listede sunulur ve tek kartla onaylanır. Kapılar değişmez; listede olmayan ya da head'i değişen PR girmez.
- 2: "Tek push + iki tam inceleme (Önerilen)". Finans cc4df497 #1501 dalına tek ileri push ile gider; force yok; PR taslak kalır. Push ci.yml, C-01, cari C02 ve UI katalog koşularını başlatır. Ardından df739cec → cc4df497 zinciri iki tam K3 incelemeden geçer.
- 3 (#1428) ve 4 (#1491): cevaplanmadı. Sinan, kalan bütün soruların dosya olarak verilmesini istedi.

> Uygulama notu (Orchestration, 20 Aralık 16.42 UTC) — karar değildir. 15.15 M1 kararı ("Cari kapalıyken dursun"), cari açık kalemi yazan uçlara uygulanır. Kararın "her uç kendi kodunda doğrulanır" ilkesine göre:
> - Cariye yazan Retry ve Apply uçları Party grubundadır.
> - Yalnız kayıt yazan iptal kaydı ve içe aktarma toplu onayı NoBalance grubundadır.
> Sinan aksini söylerse değişir.

## Ek — 20 Aralık 2026 ~17.47 UTC: soru dosyası cevapları (hazirlik/34)

[K] Sinan, `hazirlik/34_Sinan_Sorular_Dosyasi.md` için hazırlanan cevap taslağını seçenek kartında "Hepsini benimse" diyerek kabul etti. Aşağıdaki 21 cevap karardır. Her cevaptaki açıklama, kararın parçasıdır.

**Tren ve yayın**
- S3 (#1428) — a. Kod ve testler main'e girer; bugün dizin onayı (`ai.knowledge.approve`) yapılmaz. Bu onay, AI açılırken ayrı kartla Sinan'a gelir.
- S4 (#1491) — a. PR izni hiçbir role vermeden tren-14 listesinde değerlendirilir. Ayrıntı panelinin kullanılabilmesi için rol ataması ayrıca gerekir.

**Mikro aktarımı (#1499)**
- S5 — a. Fişin muhasebe tarihindeki sahip geçerlidir. Örnek: yürürlük günü 15 Ocak ise 10 Ocak fişini ERP taşır; 15 Ocak dahil sonraki tarihli fişlerde yeni sahip geçerlidir.
- S6 — a. Ters fiş, asıl fişin Mikro'ya ulaştığı doğrulanana kadar bekler.
- S7 — a. Cari kaynak belgeden alınır, hesap kodundan tahmin yapılmaz. Çözülemeyen fişten kaynak belgeye gidilebilir ve hazır fişler ayrı seçilebilir.

**Mutabakat durdurma**
- S8 — a. Grup durdurulduğunda sayım, fire, transfer kayıp/fazla, açılış maliyeti ve kredi hareketi türlerinin hem onayı hem reddi bekler.

**Finans ve muhasebe**
- S9 (FNS-D239) — a. Mevcut Ayarlar belge numara serisi kullanılır: şirket, fiş türü ve muhasebe tarihinin takvim yılı ayrı seri oluşturur (ör. MF-2026-000123). Seri boşluksuzdur ve yıl başında sıfırlanır. Numara kesin kayıtta verilir; aynı işlemin tekrarında aynı numara korunur.
- S10 — Soru değildir; FNS-D236 aynen geçerlidir.
- S11 — b. Aynı şirketin kendi hesapları arasındaki virman şirket toplamında netlenir, hesap kırılımında iki satır kalır. Örnek: 1.000 TL virman, kaynak hesapta −1.000 TL ve hedef hesapta +1.000 TL olarak görünür. Farklı para birimleri doğrudan toplanmaz.
- S12 — a. Ekranda "Kural öncesi kayıt — onaylı sayılır" metni gösterilir; kural değişmez. Geçmiş kayda onaylayan kişi veya zaman yazılmaz.
- S21 — a. Ortak listenin başlığı "Giden banka ve kasa ödemeleri" olur (fark incelemesi gerekir).
- S22 (AG-059-02) — a. #1469'dan sonra yerel, sentetik bir SQL testi yapılır; push yoktur. İlk senaryo: iade kapanıştan önce kaydedilir, 1.000 TL fatura, 400 TL tahsilat ve 100 TL iade. Açık kalem, ekstre kapanışı ve yeni dönem açılışının her biri 500 TL olmalıdır. Geriye tarihli kayıt ayrı bir senaryoda ölçülür. Hata kanıtlanırsa düzeltme ayrıca sorulur.
- S19 — a. Yalnız bugün ve öncesi kabul edilir. "Bugün", şirketin İstanbul iş günüdür; gün sınırındaki kayıt buna göre değerlendirilir.
- S20 — a. 4 Ocak için ekstre tarihleri elle girilir. Kart bazlı kurallar canlıya geçişten sonra yapılır.

**Satış ve sevkiyat**
- S13 — a. 20 → 22 t artışında yürürlükteki sipariş revizyonu ve bağımsız onaylayan bilgisi aranır; ayrı bir izin eklenmez.
- S14 — a. Lojistiğin "yükleme" tanımı netleşene kadar mevcut geri çekme tabanı korunur.
- S15 (AG-058-41) — a. Kalan onayı, gelecek tedarik ayırmasını aynı işlemde bırakır. Örnek: 100 kg → 80 kg'da 20 kg bırakılır; kalanın tümü iptal edildiğinde 60 kg bırakılır. Ayırma bırakılamazsa onay tamamlanmaz. Fiziksel tahsis varsa ret kodu PhysicalReleaseUnavailable olur. Yeni K3 işidir; yeni iznin bir role atanması ayrı insan kararıdır.
- S16 — b. Pay azaltılırken "açık talep ≤ yeni pay" kuralı, karşı defter sürümü koşulu ve satış satırı kilidi (KLN-D65 deseni) uygulanır. Örnek: 18 t açık talep varken payın 10 t'ye indirilmesi reddedilir; eşzamanlı talep açma ve pay azaltmada da bu sınır korunur. Yeni K3 işidir.
- S17 — a. Hazır miktar tahsisin kendi birimiyle gösterilir; adet, metre ve kg ayrı kalır, birimler toplanmaz.

**Üretim**
- S18 (AG-179) — a. 4 Ocak için mevcut akış kullanılır. Eğitimde, onaydan önce net kullanılabilir enin kontrol edilmesi ve eksikse doğru enle yeni plan açılması gösterilir.

**Test ve prova**
- S23 — a. 21–22 Aralık'ta yalnız test ortamı için S-1a rol paketi PR'ı hazırlanır ve açılır (bugüne kadarki "ek PR yok" sınırına bu karar istisnadır). EK6 farkı işlendikten sonra provada kullanılacak son paket Sinan'ın tek onayına sunulur.
- S24 — a. R18'in 17 SQL örneği ve S5 senaryosu tren CI kapsamına açıkça alınır. S5 için önce çalıştırılabilir bir test gerekir. Kanıt, son tren başında bu örneklerin gerçekten çalıştığını gösteren sonuçtur.

[İ] Orchestration uygulama notu: S15 ve S16 için önce sahibi oturumdan kesime göre süre tahmini alınır. 25 Aralık'a yetişmeyen iş Sinan'a geri getirilir.

[Ö] §8 rol matrisi, §9 değerler, §10 belgeler ve §11 baskı satırları, Sinan'ın seçimiyle **öneri olarak** kaydedilir; karar değildir. Hiçbir rol ataması, değer girişi veya otomatik baskı açılması yapılmaz; bunlar Sinan'ın ayrı işlemidir.
- §8 önerileri (rol adıyla):
  - `settings.transition-stop.manage`: şimdilik yok.
  - Mikro aktarımı: okuma Muhasebe, yönetim Muhasebe Müdürü; sahiplik ayarı teyide kadar kapalı.
  - Alt defter mutabakatı, masraf merkezi ve demirbaş sınıfı ayarları: Muhasebe Müdürü.
  - Demirbaş kaydı ve çalışan yönetimi: şimdilik yok, sorumlusu belirlenecek.
  - Masraf: çalışan kendi beyanını hazırlar; onay masraf onay yetkilisinde; ikinci adım kuraldaki rolde; ödeme ayrı Finans kayıt rolünde.
  - DBS ve şirket kartı: şimdilik yok.
  - Elle dekont ve kasa virmanı onayı: finansal onay rolü, Sinan teyit edecek.
  - Bağlantı tavanı artışı: bağımsız satış onay rolü.
  - Kantar farkı okuma: kaydeden ve onaylayan roller, şirket kapsamı korunur.
  - Baskı okuma ve teyit: Muhasebe ve yazıcı başındaki görevli.
  - Tekrar baskı ve ilk baskı: Muhasebe Sorumlusu.
  - Belge kasası okuma: masraf onaylayan roller, yalnız inceleme yetkileri olan beyanın fişleri için.
- §9 karar bekliyor:
  - kontrol hesabı eşlemesi (mali müşavirden);
  - FNS-D136 iki limit ve para birimi;
  - demirbaş ve masraf para profilleri;
  - masraf ikinci onay eşiği, para birimi ve rolü (boşken tek adım);
  - iş avansı tutarı, para birimi ve süresi (boşken sınırsız).
- §10:
  - Mikro'dan sentetik, kişisel veri içermeyen örnek dosya istenecek.
  - AI sözleşme ve anahtar teslimi için yalnız hazırlık yapılır; gizli değer dosyaya girmez; K-01 sürer.
  - AG-020 aile taslağı ve AG-042 emanet kabul usulü Sinan'ın onayına sunulacak.
- §11 baskı: a, a, a, a önerisi; 10 yıllık saklama, belge saklama politikasıyla birlikte insan onayı bekler.

## Ek — 20 Aralık 2026 ~18.42 UTC: ikinci soru dosyası cevapları (hazirlik/35)

[K] Sinan seçenek kartında "Üçünü de benimse" ve S27 için "Süreçle kapansın" seçeneklerini seçti. Her cevaptaki açıklama, kararın parçasıdır.

- **S25 — a.** Normal (elle) muhasebe fişinde hazırlayan ile kesinleştiren ayrı kişiler olur; hazırlayan kendi fişini onaylayamaz (FNS-D136 uygulanır).
  - EK8 madde 29.3'teki cari bakiye devir fişi tek adımda yürür; bu istisna kalır.
  - `NormalJournalDraftV1.cs:335`'teki dayanaksız izin kaldırılır. Küçük bir K3 düzeltmesidir: onay komutu ve yetki testi, iki tam inceleme.
- **S26.1 — a.** Şirketin TL limiti Ayarlar'a girilene kadar kapsamdaki her fişte, Muhasebe Müdürü onayına ek olarak GM onayı aranır.
- **S26.2 — a.** Şirketin TL limiti, fişin toplam borcunun TL karşılığıyla karşılaştırılır.
  - Tutar limite eşitse Muhasebe Müdürü onayı yeterlidir.
  - GM onayı yalnız limit aşıldığında aranır.
  - Ters fiş (S9a) ve Mikro fiş limiti (K2) aynı ayarı ve aynı kuralı kullanır.
  - GM izninin bir role verilmesi insan kapısıdır.
  - Limitin tutarı S-7 formundadır (YOL-D91) ve depoya yazılmaz.
- **S27 — a.** 4 Ocak için kod değişmez. Muhasebe, hesap eşlemesini onaylarken bütün 120/320 alt hesaplarını eşlemeye koyar; açık süreçle kapanır. Ne kuralda ne eşlemede olan satırın durumu README'de yazılı kalır.

[İ] 34. dosyanın §9 satırı Sinan'ın düzeltmesiyle güncellendi: GM limiti S-7 formunda cevaplandı. Limit tanımsızken davranış S26.1'dir.

## Ek — 20 Aralık 2026 ~19.42 UTC: üçüncü soru dosyası cevapları (hazirlik/36)

[K] Sinan seçenek kartında S28 için "Dördünü benimse" ve S26.3 için "TL dışı fişte GM" seçeneklerini seçti. Her cevaptaki açıklama, kararın parçasıdır.

- **S28.1 (iş avansını kim onaylar) — a.** Avansı, masraf beyanı onay yetkisi olan bağımsız bir kişi onaylar. Hazırlayan ile avansı alan çalışan farklı kişilerse ikisi de o avansın onayından dışlanır.
- **S28.2 (ayarlar eksikken) — a.** Tutar limiti, para birimi veya gün sayısından biri bile eksikse avans taslak olarak kaydedilebilir, ama onaylanamaz. Onay ekranı hangi ayarın tamamlanması gerektiğini gösterir.
- **S28.3 (mahsup sırası) — a.** Aynı şirket, çalışan ve para birimindeki mahsup edilebilir avanslar içinde en eski açık avans önce kapanır; artan tutar sıradaki avanstan düşer.
  - Örnek: 3.000 TL eski ve 5.000 TL yeni açık avans varken 4.000 TL'lik onaylı masraf eski avansı kapatır; yeni avansın bakiyesi 4.000 TL olur.
- **S28.4 (süre aşımı) — a.** Yalnız uyarı verilir; gecikme listede görünür. Yeni avansı değerlendiren yetkili, geciken açık bakiyeyi ve gecikme gününü görerek karar verir.
- **S26.3 (yabancı para birimli fişte GM limiti) — a.** TRY dışı muhasebe fişinde TL karşılığı fişte kayıtlı olmadığı için limitten bağımsız olarak GM onayı istenir. Yeni kur okuması yapılmaz.

### 20 Aralık 2026 ~20.04 eki — Satış bağlantı ve sevk talebi (hazirlik/37, S29–S32)

[K] Sinan dört cevabı da benimsedi; aşağıdaki ek şartlar dahil.
- **S29 (pay azaltmada alt sınır) — a.**
  - Açık satırda korunacak en düşük pay = gerçekleşmiş sevk + hâlâ sevk edilebilir açık talep. Açık talep, talebin henüz sevk edilmemiş kısmıdır.
  - Pay azaltma ve geri çekmede aynı ölçü kullanılır.
  - Başka birimde kaydedilmiş sevk, doğrulanmış birim dönüşümüyle hesaba katılır. Dönüşüm karşılığı bilinmiyorsa pay bırakma bekler (fail-closed).
  - Örnek: 18 t talebin 8 t'si sevk edildiyse alt sınır 8 + 10 = 18 t olur.
- **S30 (iptal ve kapanışta serbest kalan pay) — a.** AG-079 uygulanır.
  - İptalde siparişe bağlı pay sıfıra iner. Kapanan satırda yalnız fiilen sevk edilen miktar tutulur.
  - Eski açık talepler üzerinden sevk yapılamadığı aynı işlem sonucunda güvenceye alınır.
  - Örnekler: iptalde 20 t pay, 18 t açık talep ve sevk yoksa 20 t bağlantıya döner. Kapanışta 20 t payın 8 t'si sevk edildiyse 8 t tutulur, 12 t döner.
  - Kısmen sevk edilmiş siparişin iptaline izin veriliyorsa, pay sıfırlanırken gerçekleşmiş sevkin bağlantı tüketiminde nasıl korunduğu gösterilir. İptal ve sevk aynı anda istenirse gerçekleşen sevk yalnız bir kez sayılır.
  - Kaynak bu durumu karşılamıyorsa S29 ile çelişen örnek Orchestration üzerinden Sinan'a getirilir.
- **S31 (kalan değişikliği bağlı payın altına inerse) — a.**
  - Yeni miktar S29 sınırını karşılıyorsa onay ve fazla payın bırakılması aynı işlemde tamamlanır.
  - Bırakma başarısız olursa onay da geri alınır. Tekrarlanan istek aynı payı ikinci kez bırakmaz.
  - Örnekler: 20 t satır ve 20 t pay, sevk ve talep yokken 12 t'ye indirilirse 8 t geri açılır. 8 t sevk ve 10 t açık talep varken 12 t'ye indirme reddedilir (alt sınır 18 t) ve pay korunur.
- **S32 (kesime giriş) — a.**
  - İlk oturum A1–A3'ü tamamlayıp değişiklikleri ve kalan bulguları devreder. A4–A14'ü tek yeni oturum üstlenir.
  - Orchestration açılıştan önce aktif oturum sayısını kontrol eder; yeni oturumla birlikte en fazla 13 aktif oturum olur.
  - Kesime giriş için son birleşik sürümde dört P1'in kapandığı gösterilir: R18 testi geçer; farklı birimdeki sevk doğru sayılır; uç ve servislerde yetki, şirket kapsamı ve tekrar davranışı sınanır; S29 pay sınırı doğrulanır.
  - Kalan inceleme maddeleri sonuçlandırılır. Gerçek SQL kanıtı ve iki bağımsız tam K3 incelemesi aynı son sürüme bağlanır.
  - 25 Aralık akşamına yetişmezse satış bağlantı ve sevk talebi uçları kapalı kalır ve iş tren-15'e taşınır.

### 20 Aralık 2026 ~20.14 eki — Masraf fişi bağlama (hazirlik/39, S33)

[K] Sinan S33 cevabını benimsedi.
- **S33 (onaylayan fişi başka kayda bağlayabilir mi) — a.**
  - Onaylayan, bekleyen beyandaki fişi incelemek için açabilir.
  - Fişi başka bir kayda bağlamak için üç yetki birlikte aranır: kaynak kayda yazma, hedef kayda yazma ve `documents.files.link`.
    Kural hem bağlanabilir fişleri listeleyen sorguda hem bağlantıyı oluşturan sunucu komutunda uygulanır.
  - Gerekçe: yeni bağlantı, fişi hedef kaydı okuyabilen kişilere de görünür kılar.
  - Kabul örneği: onaylayanın beyanda yalnız okuma yetkisi, tahsilat makbuzunda yazma yetkisi ve `documents.files.link` izni var.
    Fişi beyandan açabilir. Makbuza bağlanabilecek adaylar arasında bu fiş yer almaz. Sunucu bağlama isteğini reddeder ve
    bağlantı sayısı değişmez. Üç yetkiye de sahip kullanıcı, diğer belge kuralları sağlandığında fişi bağlayabilir.

### 20 Aralık 2026 ~20.17 eki — İş avansı tutar limiti (hazirlik/41, S34)

[K] Sinan S34 cevabını benimsedi.
- **S34 (limit aşımı) — a.**
  - Onay anında aynı şirket, çalışan ve para birimindeki açık avansların kalan tutarları toplanır. Bu toplama yeni avans
    tutarı bir kez eklenir.
  - Toplam limite eşitse ya da altındaysa, diğer onay koşulları sağlandığında onay geçer. Toplam limiti aşarsa onay reddedilir
    ve avans taslakta kalır. Böylece birkaç küçük talep de aynı toplam sınıra tabi olur.
  - Örnekler (limit 10.000 TL, açık bakiye 6.000 TL):
    - Yeni avans 5.000 TL → toplam 11.000 TL → ret, aşım 1.000 TL.
    - Yeni avans 4.000 TL → toplam 10.000 TL → geçer.
  - Ret halinde ekran açık bakiyeyi, yeni tutarı ve limiti birlikte gösterir.
  - Aynı çalışanın iki avansı eşzamanlı onaya gelirse ilk onayın etkisi ikinci tutar kontrolüne yansır.
  - S28.4 süre aşımı uyarısı ayrı işler. Örnek: 6.000 TL açık bakiyenin vadesi geçmişse 4.000 TL talepte gecikme uyarısı
    görünür. 5.000 TL talepte ise toplam limit aşıldığı için onay reddedilir.
