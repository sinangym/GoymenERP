# Sinan Kararları — 10 Aralık 2026 EK4 (dövizli ciro ve cari devri, cari mahsupta kur farkı, belge kg fiyatında hizmet satırı, hizmet alımında kalan miktar, çek/senet açılışı ayrıntıları, Birleşik prompt aşamalı teslim paketi: cam teması, açık depo, Design Lab, AI güvenlik ayrıntısı, test bağımlılığı)

Bu belge önceki karar dosyalarını silmez; YOL-D115–YOL-D119, SAT-D504–SAT-D505, FNS-D174–FNS-D179, ALS-D143,
KLN-D131–KLN-D132, AI-D74 ve GOV-D21–GOV-D24'ü ekler. Değiştirilen önceki hükümler yalnız şunlardır; her biri
ilgili karar satırının Karar sütununda "Bu karar …" diye başlayan etken bir cümleyle de yazılıdır:

- **FNS-D173** (ciro faturaya dağıtılır): FNS-D174 bunu farklı para birimine genişletir. FNS-D177 kur yoksa dağıtımın
  reddini, FNS-D178 aynı para birimli dövizli ciroda kur farkını, FNS-D179 devirden sonra karşılıksızda bölünmeyi
  belirler.
- **FNS-D157** (onaylı cari mahsup): FNS-D176 bunu dövizli kalemlere genişletir; mahsupta gerçekleşen kur farkı yazılır.
- **YOL-D107** (açılışta alınan çek): YOL-D116 açılış çeki sonradan karşılıksız ya da iade olursa geri yazılan alacağı
  yaşlandırmalı açık kalem yapar.
- **ALS-D142** (hizmet alışında mal kabul yok): ALS-D143 kısmi faturalı hizmet satırında faturasız kalanın
  kapatılmasını ekler.
- **SAT-D465** (belge düzeyi kg fiyatı = net mal tutarı ÷ net kg; kg'siz hizmet satırları dahil edilmez): SAT-D504
  bunu kg ile girilen hizmet satırları için genişletir; kg'siz (saat, sefer, adet) hizmet satırları SAT-D465 gereği
  dışarıda kalır.
- **SAT-D492** (açık tedarikçi borcu riskten düşülür): SAT-D505 açılıştaki cirolu çekin karşılıksız çıkmasıyla yeniden
  açılan tedarikçi borcunu bu kapsamın dışında tutar.

Diğer bütün hükümler geçerlidir; özellikle FNS-D147, FNS-D148, FNS-D158, FNS-D159, FNS-D168–FNS-D172, SAT-D431, SAT-D466,
SAT-D495–SAT-D503, YOL-D3, YOL-D51, YOL-D52, YOL-D53, YOL-D103, YOL-D105, YOL-D108–YOL-D113, KIM-D133–KIM-D139,
KLN-D124, AI-D62, AI-D63, AI-D64, DEC-FIN-016, GOV-D7, GOV-D8 ve GOV-D20 aynen sürer.

**Kaynak:** Sinan, 9 Aralık 2026 gecesi ve 10 Aralık 2026, Claude oturumu `session_015Usc2pjuUUJToLvVbBKCHL` (Sinan
teslimleri oturumu), AskUserQuestion kartları. Seçilen seçeneklerin adları ve Sinan'ın serbest metinleri aynen
aktarılır; soru metinleri ve seçenek açıklamaları anlamı korunarak kısaltılmıştır. "(Önerilen)" işaretleri soranındır.
Sorular açılış oturumunun (`session_015Usc2pAexvjuP7xTg7khkN`), ana oturumun (`session_015Usc2q8jAFkcFZYEt8FyHS`),
döviz oturumunun (`session_015Usc2qMFUrqxY9N4oeM4F2`), ekran oturumunun (`session_015Usc2qKYHn36M7DCphm4hi`) ve
Birleşik prompt oturumunun (`session_015Usc2qJqNNq6jssQU5j5zM`) `NEEDS-SINAN` maddelerinden gelir. Kartlar (UTC):

- S1–S4: 9 Aralık 23:13 kartı (Birleşik prompt incelemesi).
- S5–S7: 07:20 kartı. S8: 07:31 kartı. S9–S12: 08:07 kartı (aşamalı teslim paketi). S13: 09:17 kartı.
- S14: 09:31 kartı. S15–S17: 13:10 kartı. S18–S21: 15:37 kartı. S22–S23: 15:38 kartı.

Issue #1189 SINAN-CEVAP kayıtları:
[7569560891](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7569560891) (S1–S4),
[7578572430](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7578572430) (S5–S7),
[7578712468](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7578712468) (S8),
[7579722274](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7579722274) (S9–S12),
[7581201820](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7581201820) (S13),
[7581557712](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7581557712) (S14),
[7587202918](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7587202918) (S15–S17),
[7591553851](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7591553851) (S18–S23),
[7652151467](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7652151467) (7578572430 md.3 ve 7569560891 (1)–(2) için düzeltme notu).

S2, S3, S4, S13 ve S22'de Sinan serbest metin yazdı; S7, S9 ve S10'da önerilen seçenek seçilmedi. Depo herkese açık
olduğu için kişi adı, müşteri/tedarikçi adı, gerçek tutar, kur değeri ve limit değeri yazılmaz; örnek sayılar
kartlardaki örneklerdir.

Sinan'ın serbest metin cevapları aynen:

- S2: "Ne yapmak istediğini ve eksikleri tespit edip buna göre onu doğru şekilde yönlendirip eksikleri kapatmakta
  gerekiyor buna uygun ne yapılması gerekiyorsa o şekilde ilerlet"
- S3: "Burda ne demek istedipini tam anlamamakla birlikte ben o tasarımları istiyorum bağımlılık yaratmayacak şekilde
  bunu nasıl alabiliriz , bağımlılıktan kastı destek veya lisans olmazsa kullanılmaz mı yoksa açık kaynaklı ise sürekli
  kullanılabilir mi"
- S4: "O otrumdakileride mantıklı şekilde uygulamak istiyorum onlar içinde bu süreç gerekli ise yapılması mı gerekiyor"
- S13: "Bulunsun depoda gerekirse internet veya web veya github da araştırılısn"
- S22: "Çekin bankasıda hangi bankaya verdiğimizde iki bilgininde tutuluyor olması gerek"
- Ayrıca 10 Aralık sözlü istek (kart dışı): "Bence birleşik prompt oturumundakikerde benim yapımı bozmayacak şekilde
  yapılıp dahil edilebilir" (S9–S12 kartlarının çıkış noktası).

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması (seçilmeyenler) |
|---|---|---|---|
| S1 | Premium Glass araştırma paketi PR #1276: iki onay almış, yalnız docs/ui; ama PR açıklaması "Merge edilmeyecek (kullanıcı talimatı)" diyor ve teyit kayıtlı değil. Ne olsun? | Teyit et, kayda geçsin (Önerilen) | Teyit #1189'a yazılır, PR açıklaması düzeltilir; iki onay ve şartlar tamamsa merge edilir. Paket araştırmadır, karar değildir. (Seçilmeyenler: "Merge edilmesin, açık kalsın"; "Kapatılsın".) |
| S2 | Birleşik prompt belgeleri AI güvenlik katmanındaki boşlukları dosya ve satır numarasıyla yazıyor; depo herkese açık. Ne olsun? | Serbest metin (yukarıda aynen) | Seçilmeyenler: "Ayrıntı depoya girmesin (Önerilen)": satır numaralı ayrıntı belgelerden çıkarılır, yalnız özet kalır, düzeltme ayrı kod işi olur. "Kalsın, önce düzeltilsin". "Olduğu gibi kalsın". |
| S3 | Design Lab (sentetik veri, PR'sız dal) ve Lab'a grafik kütüphanesi (ECharts/visx) eklenmesi planı. Ne olsun? | Serbest metin (yukarıda aynen) | Seçilmeyenler: "Devam, lisans ve güvenlik kontrolüyle (Önerilen)"; "Paket eklenmesin"; "Lab dursun". |
| S4 | Belge PR'ları her push'ta tam CI'ı tetikliyor ve kod PR'larıyla kuyruğu paylaşıyor; bu belgeler için CI kuralı gerekmiyor. Ne yapalım? | Serbest metin (yukarıda aynen) | Seçilmeyenler: "Belge PR'larında CI iptal edilsin (Önerilen)"; "CI yol filtresi değişsin"; "Dokunma". |
| S5 | Ciro edilen müşteri çeki faturaya dağıtılıyor. Çekin para birimi faturanınkinden farklıysa (ör. USD çek, TL fatura) ne olsun? | Tahsilat gibi, ciro günü kuru (Önerilen) | USD çek TL faturaya ciro gününün TCMB döviz satış kuruyla dağıtılır; dövizli tahsilatla aynı kural. (Seçilmeyenler: "Çek vade günü kuru"; "Yalnız aynı para birimi".) |
| S6 | Cari devrinde, cirodan kalan ve faturaya dağıtılmamış tutar ne olsun? | Tahsilat kredisi gibi aktarılsın (Önerilen) | Dağıtılmamış ciro tutarı, dağıtılmamış tahsilat gibi bakiyeyle birlikte yeni hesaba aktarılır; çek ve riskteki yeri değişmez. (Seçilmeyenler: "Önce dağıtılsın"; "Eski hesapta kalsın".) |
| S7 | Belge kg fiyatı (siparişin ortalama TL/kg'ı) hesaplanırken kg ile girilen hizmet satırları hesaba katılsın mı? Örnek: 1000 kg mal × 100 TL + 1000 kg boya × 10 TL. | Hepsi birlikte | kg ile girilen hizmet satırları da katılır; örnekte 55 TL/kg çıkar. (Seçilmeyenler: "Yalnız mal satırları (Önerilen)": 100 TL/kg; "Hizmet varsa hesaplanamaz".) |
| S8 | Cari mahsupta kalemler dövizliyse fatura kuru ile mahsup günü kuru arasındaki fark ne olsun? | Kur farkı kaydedilsin (Önerilen) | Tahsilat/ödemedeki kural: mahsup günü TCMB döviz satış kuruyla her kalemin gerçekleşen kur farkı yazılır, fatura aday listesine girer. (Seçilmeyenler: "Fark kaydedilmesin"; "Şimdilik yalnız TL".) |
| S9 | Birleşik prompt'taki yapıyı bozmayan işler (varsayılanı kapalı cam teması, AI güvenlik test yardımcıları, formül kataloğu belgesi) ne zaman yapılsın? | Hemen başlasın | Hemen yazılır, review'dan geçince merge edilir; yalnız prova günleri (19–20 Aralık) dondurulur. (Seçilmeyenler: "Prova sonrası, 22 Aralık'tan itibaren (Önerilen)"; "Canlıdan sonra (15 Ocak+)".) |
| S10 | Cam teması anahtarı ("Görünüm: Cam efekti", varsayılan kapalı; tablo/form/tutar/uyarı opak) canlıda ne zaman görünsün? | İlk günden herkese | Anahtar canlının ilk gününden menüde görünür; varsayılan kapalı. (Seçilmeyenler: "15 Ocak sonrası pilot kullanıcılara (Önerilen)"; "Yalnız test ortamında".) |
| S11 | Depo herkese açık; docs/ui altındaki 101 tasarım dosyası hâlâ "özel depo" diye işaretli. Ne yapılsın? | Açık sayılsın, metin düzeltilsin (Önerilen) | İçerik "açıkta durabilir" ilan edilir, "PRIVATE" ifadeleri düzeltilir; GitHub güvenlik ayarları Sinan'a önerilir. (Seçilmeyenler: "Hassaslar kaldırılsın"; "Geçmiş yeniden yazılsın".) |
| S12 | Design Lab ve 7 proje skill'i taslak PR'ı (#1269) ne olsun? | Lab ayrı kalsın, #1269 kapansın (Önerilen) | Lab ERP koduna girmez, kendi dalında kalır; #1269 kapatılır, içerik Ocak'taki skill PR'larıyla gelir. (Seçilmeyenler: "Lab ayrı, #1269 açık kalsın"; "Lab da depoya girsin".) |
| S13 | Cam temasının erişilebilirlik testi için axe (açık kaynak, MPL-2.0) depoda yok; yalnız test klasörüne eklenirse ERP'ye girmez. Ne yapılsın? | Serbest metin (yukarıda aynen) | Seçilmeyenler: "Yalnız testlere eklensin (Önerilen)"; "Paket eklenmesin". |
| S14 | Hizmet alım siparişinde satırın bir kısmı faturalandıysa kalan kısım kapatılabilsin mi? Örnek: 10 saatin 6'sı faturalandı. | Evet, faturasız kalan kapansın (Önerilen) | Yalnız faturalanmamış kalan kapatılır/iptal edilir; faturalanan kısım değişmez. (Seçilmeyen: "Hayır, kapatılamasın".) |
| S15 | Dövizli ciroda (USD çek → TL fatura) ciro gününün TCMB kuru yoksa ne olsun? | Reddedilsin, kur gelince yapılsın (Önerilen) | Kur yüklenene kadar dağıtım reddedilir; dövizli tahsilatla aynı. Ciro işlemi etkilenmez. (Seçilmeyen: "Geçici dağıtım, kur gelince kesinleşsin".) |
| S16 | Aynı para birimli dövizli ciroda (USD çek → USD fatura) gerçekleşen kur farkı yazılsın mı? | Evet, tahsilat gibi yazılsın (Önerilen) | Ciro günü kuruyla kur farkı yazılır, aday listesine girer. (Seçilmeyen: "Hayır, yazılmasın".) |
| S17 | Cari devrinden sonra cirolu çek karşılıksız çıkarsa yeniden açılan alacak nerede açılsın? | Tahsilat gibi bölünsün (Önerilen) | Devirden önce eski hesapta kapanan kısım eski hesapta, yeni hesapta dağıtılan kısım yeni hesapta açılır. (Seçilmeyen: "Hepsi yeni hesapta açılsın".) |
| S18 | Açılışta karşılıksız çekin/protestolu senedin alacağı nereden gelsin? | Açık alacak dosyasından (Önerilen) | Alacak açık alacak dosyasında yer alır; çek satırı cari bakiyeyi ikinci kez yazmaz. (Seçilmeyen: "Çek satırı alacağı yazsın".) |
| S19 | Açılış çeki sonradan karşılıksız/iade olursa geri yazılan alacak nasıl görünsün? | Açık kalem de oluşsun (Önerilen) | Vadesi ve yaşlandırmasıyla açık kalem olur; tahsilat dağıtılabilir. (Seçilmeyen: "Yalnız ekstre ve risk".) |
| S20 | Açılışta yüklenen cirolu çek karşılıksız çıkarsa yeniden açılan tedarikçi borcu müşteri riskinden düşülsün mü? | Düşülmesin, temkinli (Önerilen) | Ekstrede görünür, müşteri riskinden düşülmez. (Seçilmeyen: "Açık borç sayılsın, düşülsün".) |
| S21 | Yanlış yüklenen açılış çek/senedinin ters çevrilmesi nasıl olsun? | Tek adım, başka kişi (Önerilen) | Yükleyen dışında yetkili tek işlemle ters kayıt yazar; silme yok. (Seçilmeyen: "İki adım: öneri ve onay".) |
| S22 | Şablondaki banka hesabı sütunları sistemdeki hangi hesapla eşleşsin? Şu an görünen adla. | Serbest metin: "Çekin bankasıda hangi bankaya verdiğimizde iki bilgininde tutuluyor olması gerek" | Seçilmeyenler: "Hesap koduyla eşleşsin (Önerilen)"; "IBAN ile eşleşsin"; "Ad ile kalsın". |
| S23 | Açılış çekinin banka tahsili ekstre içe aktarımında otomatik eşleşmiyor. Ne olsun? | Şimdilik elle (Önerilen) | İlk haftalarda elle eşleştirilir; otomatik eşleşme canlı sonrası ayrı iş. (Seçilmeyen: "Otomatik eşleşsin".) |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| AI-D74 | AI güvenlik denetim ayrıntısının yayımlanması (S2) | Sinan'ın yönlendirmesi: eksikler tespit edilip kapatılır. Bulunan boşluklar kod işi olarak izlenir (AI-T1…AI-T10); AI canlıda kapalı başladığı için AI-D62 aktivasyonundan önce kapatılır. Okuma (geri alınabilir, temkinli; Sinan'ın seçtiği seçenek değildir): herkese açık depoya boşlukların dosya/satır numaralı tarifi yazılmaz, depoda özet düzeyi kalır, ayrıntılı plan depo dışında Sinan'a verilir. Uygulama ayrıntısı (geri alınabilir): paketlerin sırası ve dilimlenmesi oturumların önerisidir. | AI güvenlik katmanı, docs/delivery/arastirma, ana oturum görev listesi |
| KLN-D131 | Tasarım önerilerinin ERP'ye alınma biçimi (S3, S9) | Sinan tasarımları istiyor, ama bağımlılık yaratmadan (S3). A sınıfı işler için seçtiği şart: mevcut ekranların görünümü değişmez ve yeni paket eklenmez (S9 kart metni). Okuma (geri alınabilir; Sinan'ın seçtiği seçenek değildir, #1189 7569560891 (3) yönlendirmesi): tasarım önerileri ERP'ye kendi tasarım token'larımız ve kendi React bileşenlerimizle gelir; Design Lab yalnız sentetik veriyle ve ERP'den ayrı kalır; Lab'a yeni npm paketi eklenirse sürüm sabitlenir, lisans ve `npm audit` sonucu PR'a yazılır. ERP'ye grafik kütüphanesi (ECharts/visx) eklenmesi ayrı karardır (`NEEDS-SINAN`). Sinan'ın sorusuna verilen bilgi: açık kaynak lisanslı (MIT, Apache-2.0, MPL-2.0) paketler destek ya da lisans süresine bağlı değildir, süresiz kullanılabilir; bağımlılığın bedeli güncelleme ve güvenlik takibidir. | Frontend tasarım sistemi, Design Lab dalı |
| GOV-D21 | Yapıyı bozmayan işlerin zamanlaması (S9, sözlü istek) | Birleşik prompt aşamalı teslim paketinin A sınıfı işleri hemen yazılır ve review'dan geçince merge edilir: cam teması A-PG1…A-PG4, AI-T1 test yardımcıları, DI-00 formül kataloğu belgesi. Şartlar: yeni runtime paketi yok, varsayılan görünüm değişmez, formül yalnız backend calculator, para/stok/yetki/migration yok, her parça ayrı PR ve testleriyle. Prova günleri (19–20 Aralık) merge dondurulur; canlı işi önceliklidir. | Ekran, ana ve Birleşik prompt oturumları |
| KLN-D132 | Cam teması anahtarı (S10) | "Görünüm: Cam efekti" anahtarı canlının ilk gününden herkese görünür; varsayılan kapalıdır. Cam yalnız çerçeveye uygulanır; tablo, form, tutar ve uyarı metinleri opak kalır; erişilebilirlik tercihlerinde otomatik opak geri dönüş sürer. Uygulama ayrıntısı (geri alınabilir): tercih şimdilik tarayıcıda saklanır ve frontend LF-11 yerel saklama kuralına tabidir (gözden geçirilmiş dosya, baseline kaydı); sunucuda kullanıcı başına saklanması canlı sonrası iştir. | Kullanıcı menüsü, tema dosyası |
| GOV-D22 | Açık depo ve docs/ui sınıflandırması (S11) | docs/ui varlıkları "public-OK" sayılır, "PRIVATE" ifadeleri düzeltilir. GitHub güvenlik ayarları (secret scanning, push protection, dal koruması) ve eski deneme parolasının değiştirilmesi insan kapısıdır; Sinan yapar. Uygulama ayrıntısı (geri alınabilir): Birleşik prompt oturumunun önerdiği ek ayarlar (Dependabot uyarıları, fork PR onayı) Sinan'a öneri olarak iletilir. | docs/ui README ve manifest, GitHub ayarları |
| GOV-D23 | Design Lab ve #1269 (S12) | Design Lab main'e girmez, kendi dalında kalır. #1269 kapatılır; içerik Ocak'taki skill konsolidasyonu PR'larıyla gelir. | Lab dalı, #1269 |
| GOV-D24 | Test bağımlılığı (S13) | Sinan: aracın depoda bulunması, gerekirse internet/GitHub'da araştırılması. Okuma (geri alınabilir; #1189 7581201820): erişilebilirlik testi aracı axe (`@axe-core/playwright`, açık kaynak) yalnız tarayıcı test klasörüne test bağımlılığı olarak eklenir; ERP runtime paketine girmez. Sürüm tam sabitlenir; lisans ve güncel sürüm resmî kaynaktan (npm, GitHub) doğrulanır, `npm audit` sonucu PR'a yazılır. | tests/e2e |
| FNS-D174 | Farklı para birimli ciro dağıtımı (S5; FNS-D172 ve FNS-D170'i uygular) | USD çek TL faturaya (ve tersi) ciro gününün TCMB döviz satış kuruyla dağıtılır; küsurat farkı kur farkına yazılır. Bu karar FNS-D173'teki dağıtımı farklı para birimine genişletir. | Finans ciro dağıtımı (P2-f1d) |
| FNS-D175 | Cari devrinde dağıtılmamış ciro kredisi (S6) | Dağıtılmamış ciro tutarı, dağıtılmamış tahsilat gibi bakiyeyle birlikte yeni hesaba aktarılır; eski hesapta kalmaz. Çekin kendisi ve riskteki yeri değişmez. | Cari devri, ciro (P2-f1d) |
| SAT-D504 | Belge kg fiyatında kg ile girilen hizmet satırı (S7) | kg ile girilen hizmet satırları (ör. fason boyama 1000 kg × 10 TL) belge kg fiyatının payına ve paydasına katılır; kart örneğinde (1000 kg mal × 100 TL + 1000 kg boya × 10 TL) 55 TL/kg çıkar. Saat, sefer veya adet birimli (kg'siz) hizmet satırları SAT-D465 gereği belge kg fiyatına girmez; belge kg fiyatı öteki satırlardan hesaplanır. Kodun bugünkü "hesaplanamaz" gösterimi SAT-D465 dilimine kadar süren fail-closed ara hâldir, karar değildir. Bu karar SAT-D465'i kg ile girilen hizmet satırı için genişletir. SAT-D431 gereği bağımsız golden onaylanmadan gösterim açılmaz (Sınırlar). | Satış belge kg fiyatı (backend calculator, B2c-2), ADET_KG golden EK2 |
| FNS-D176 | Dövizli cari mahsupta kur farkı (S8) | Aynı para birimindeki dövizli alacak ve borç kalemi mahsup edilince her kalemin fatura kuru ile mahsup günü TCMB döviz satış kuru arasındaki fark gerçekleşen kur farkı olarak yazılır; kalem bazında kuruşa yuvarlama, fatura aday listesine giriş; eksik kur FNS-D170, yuvarlama FNS-D172. Mahsup para hareketi üretmez; hazırlayan onaylayamaz. Bu karar FNS-D157'deki mahsubu dövizli kalemlere genişletir. | Finans cari mahsup (FX-F1b) |
| ALS-D143 | Hizmet alım siparişinde kısmi faturalı satır (S14) | Yalnız faturalanmamış kalan kapatılabilir veya iptal edilebilir; faturalanan kısım değişmez, satır faturalanan miktarla tamamlanmış olarak biter; fatura ve muhasebe etkisi yoktur. Bu karar ALS-D142'deki hizmet alış akışını genişletir. | Satın alma hizmet siparişi (B2c-2) |
| FNS-D177 | Çapraz çiftte ciro günü kuru yoksa (S15) | USD çek → TL fatura dağıtımı, ciro gününün kuru yüklenene kadar reddedilir; dövizli tahsilatla aynı. Ciro işleminin kendisi etkilenmez. "Kur yoksa dağıtım yapılır" kuralı (FNS-D170) yalnız kur farkı satırının beklemesi içindir. Bu karar FNS-D174'ü günceller. | Finans ciro dağıtımı |
| FNS-D178 | Aynı para birimli dövizli ciroda kur farkı (S16) | USD çek USD faturayı kapatınca ciro günü kuruyla gerçekleşen kur farkı yazılır ve fatura aday listesine girer. Bu karar FNS-D173'ü genişletir. | Finans ciro dağıtımı, kur farkı raporu |
| FNS-D179 | Devirden sonra karşılıksız cirolu çek (S17) | Tahsilat kuralıyla bölünür: devirden önce eski hesapta kapanan kısım eski hesapta, yeni hesapta dağıtılan kısım yeni hesapta yeniden açılır. Bu karar FNS-D175'i genişletir. | Finans ciro, cari devri |
| YOL-D115 | Açılışta karşılıksız/protestolu evrakın alacağı (S18; YOL-D112'yi uygular) | Alacak açık alacak (P2-e) dosyasından gelir; evrak satırı cari ekstreye ikinci kez yazmaz. | Çek/senet açılışı (P2-f2), açık alacak dosyası |
| YOL-D116 | Açılış çeki sonradan karşılıksız/iade olursa (S19) | Geri yazılan alacak vadesi ve yaşlandırmasıyla açık kalem olur; tahsilat dağıtılabilir, yaşlandırmada görünür (normal karşılıksız çekle aynı sonuç). Bu karar YOL-D107'yi genişletir. | Çek/senet açılışı (P2-f2), açık kalem |
| SAT-D505 | Açılıştaki cirolu çek karşılıksız çıkarsa yeniden açılan tedarikçi borcu (S20; SAT-D502'yi uygular) | Ekstrede görünür, müşteri riskinden düşülmez (temkinli). Bu karar SAT-D492'deki düşülecek açık tedarikçi borcu kapsamını açılış cirolu çekinin karşılıksızından yeniden açılan borç için daraltır. | Satış kredi riski |
| YOL-D117 | Açılış evrakının ters çevrilmesi (S21) | Yükleyen dışında yetkili bir kişi tek işlemle ters kayıt yazar; silme yok. | Çek/senet açılışı (P2-f2) |
| YOL-D118 | Açılış çekinde banka bilgisi (S22) | Alınan çekte çekin bankası/şubesi (bankName, branchName) ve çekin tahsile verildiği kendi banka hesabımız ayrı ayrı tutulur; şablon v2 ikisini de taşır. Sistemdeki banka hesabıyla eşleşme yöntemi (ad, kod veya IBAN) seçilmedi. Uygulama ayrıntısı (geri alınabilir): bugünkü ad eşleşmesi (onaylı, para hareketine açık, aynı para birimi). | Cek_Senet şablon v2, çek/senet açılışı |
| YOL-D119 | Açılış çekinin banka tahsilinde ekstre eşleşmesi (S23) | Şimdilik elle eşleştirilir; otomatik eşleşme canlı sonrası ayrı iştir. | Banka ekstresi içe aktarımı |

S1 (#1276'nın merge teyidi) ve S4 (belge PR'larında CI) uygulama ve süreç notudur, karar numarası almaz. S4'te Sinan seçenek seçmedi; Issue #1189 7569560891 (2)'deki "iptal edilebilir" ifadesi #1189 7652151467 ile düzeltildi. S4 için
22 Ekim kuralı aynen uygulanır: yalnız `docs/**` değiştiren PR'da CI şartı yoktur; `contracts/**`, CI'ın okuduğu
dosya veya `.github/**` değiştiren PR'da fresh CI şarttır.

## Sınırlar

- Sorulmayan ve prova sonrasına kalan kararlar (`NEEDS-SINAN`): bordo tema kontrastı (C-PG2), tasarım sistemi eki
  (C-PG3), aşamalı teslim paketinin K-1…K-11 maddeleri; cari mahsup izinlerinin hangi role verileceği; açılış çek
  şablonundaki banka hesabının sistemdeki hesapla eşleşme yöntemi (ad, kod veya IBAN; YOL-D118); AI güvenlik
  ayrıntısının yayımlanmaması okumasının teyidi (AI-D74); ERP'ye grafik kütüphanesi eklenip eklenmeyeceği ve ne zaman
  (KLN-D131).
- **SAT-D504 golden şartı:** SAT-D431 ve SAT-D465 gereği `ADET_KG_FORMUL_GOLDEN_V1_EK2.md`'ye kg ile girilen hizmet
  satırı örnekleri (kart örneği 55 TL/kg, iade, SAT-D466 sıfır/negatif) eklenip bağımsız onaylanmadan gösterim açılmaz.
  Fason satırının kg kaynağı (SAT-D503: teslim tartısı net kg), teorik/gerçek kg ayrımı ve alış tarafı golden'da
  sabitlenir; karar gerektiren nokta `NEEDS-SINAN` olur.
- FNS-D174–FNS-D179, SAT-D504, SAT-D505, ALS-D143 ve YOL-D115–YOL-D118 K3 kod dilimleridir
  (para/risk/formül/stok); bu dosya kodu değiştirmez.
- Yeni izin adları ve rol atamaları (ör. cari mahsup öner/onayla) insan kapısıdır; bu dosya grant vermez.
- Bu dosya kod, test, seed, sözleşme, rol–yetki taslağı, `KARAR_SICILI` veya `ACIK_KARARLAR` değiştirmez; hiçbir
  `OPEN-*` kapatılmaz.
- İnsan kapıları değişmez: deployment, environment, secret, Settings etkinleştirme (GitHub güvenlik ayarları ve TCMB
  kur kaynağı dahil), grant/rol/Critical, production aktivasyonu (AI-D62 dahil), `OPEN-*` kapatma ve
  `.claude/settings.json`.
