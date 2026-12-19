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
