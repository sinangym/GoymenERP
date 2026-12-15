# Sinan Kararları — 14 Aralık 2026 EK6 (açılış dışı karşılıksız çek riski ve sınırı, yaşlandırmada "vadesi bugün", DI-00 göstergeleri, brüt marj ve işletme sermayesi formül seçimleri, kur okuma yetkisi taslağı, çek listesi ve bordro, hubvogal ekran kararları, ret akışı, Raporlar menüsü, yeniden deneme metni, backend şeridi ve golden onayı)

Bu belge önceki karar dosyalarını silmez; YOL-D129–YOL-D137, SAT-D509–SAT-D513, FNS-D185–FNS-D190,
KLN-D140–KLN-D146, ROL-D53, ALS-D144 ve GOV-D25'i ekler. Değiştirilen önceki hükümler yalnız şunlardır; her biri
ilgili karar satırının Karar sütununda "Bu karar …" diye başlayan etken bir cümleyle de yazılıdır:

- **SAT-D506** (açılıştaki karşılıksız evrakta tahsilatla risk düşer): SAT-D509 aynı kuralı açılış dışı (normal)
  karşılıksız müşteri çekine uygular.
- **YOL-D30** (yaşlandırma dilimleri) ve **KLN-D139** (ana sayfa yaşlandırma grafiği): YOL-D129 "vadesi bugün" ayrı
  kovasını ekler; "vadesi geçmiş" yarından başlar.
- **SAT-D508** (müşteri ve ürün brüt marj görünümü): SAT-D513 marj tabanını ve hesap seçimlerini belirler.
- **FNS-D183** (DSO/DIO/DPO ve yönetim gelir tablosu): FNS-D187 ve FNS-D188 hesap seçimlerini belirler; DIO kaynağı
  açık kalır.
- **KLN-D130** (ret komutu olmayan 26 onay türü): KLN-D142 reddedilen belgenin onaya dönüşünü, ALS-D144 reddedilen
  taslak satın alma siparişinin iptalini belirler.
- **KLN-D132** (cam teması anahtarı, varsayılan kapalı): KLN-D144 cam temasını varsayılan yapar.
- **KLN-D1** (ana menü): KLN-D140 "Raporlar" girişinin görünürlüğünü belirler.

Diğer bütün hükümler geçerlidir; özellikle SAT-D492, SAT-D506, YOL-D29, YOL-D116, YOL-D121, YOL-D124, FNS-D182,
FNS-D184, KLN-D133, KLN-D134, KLN-D138, ROL-D35, ROL-D51, ROL-D52, AI-D64, AI-D77, GOV-D21 ve GOV-D24 aynen sürer.

**Kaynak:** Sinan, 14 Aralık 2026.

- **S1–S21:** Claude oturumu `session_015Usc2pjuUUJToLvVbBKCHL` (Sinan teslimleri oturumu), AskUserQuestion kartları.
  Sorular açılış oturumunun (`session_015Usc2pAexvjuP7xTg7khkN`), ana oturumun (`session_015Usc2q8jAFkcFZYEt8FyHS`),
  ekran oturumunun (`session_015Usc2qKYHn36M7DCphm4hi`) ve Birleşik prompt oturumunun
  (`session_015Usc2qJqNNq6jssQU5j5zM`) `NEEDS-SINAN` maddelerinden ve PR review notlarından gelir.
- **R1–R20:** Sinan'ın başka Claude oturumlarında verdiği ve o oturumların Issue #1189'a yazdığı cevaplar. Bu dosya
  onları kayıtta yazıldığı gibi aktarır.

Seçilen seçeneklerin adları aynen aktarılır. Soru metinleri ve seçenek açıklamaları anlamı korunarak kısaltılmıştır.
"(Önerilen)" işaretleri soranındır.

Issue #1189 SINAN-CEVAP kayıtları:
[7696971544](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7696971544) (S1–S3),
[7697120212](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7697120212) (S4–S10),
[7697199223](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7697199223) (S4 ve S9 çelişkilerinin giderilmesi, S11),
[7699013706](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7699013706) (S12),
[7699654748](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7699654748) (S13–S15),
[7704604342](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7704604342) (S16, S18, S19),
[7708109041](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7708109041) (S17),
[7708216129](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7708216129) (S20, S21),
[7696935018](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7696935018) (R1–R8),
[7697418724](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7697418724) (R9–R11),
[7698644929](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7698644929) (R12–R13),
[7699096055](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7699096055) (R14–R18),
[7700733140](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7700733140) (R19),
[7703426815](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7703426815) (R20).

7696935018 kaydı "EK5'e girecektir" diyordu; EK5 bu kaydı içermedi, kayıt bu dosyaya girer. 7696935018'in S-3 ve S-7
kısımlarının yerine 7697199223 md.1–2 geçer. md.8'deki "Codex şeridi" ve "ChatGPT formül şeridince onay" ifadelerinin
yerine 7697418724 md.2 geçer (GOV-D25).

S9, S16 ve R4'te önerilen seçenek seçilmedi. Sinan'ın serbest metinleri aynen aktarılır:

- S4'te önce soruyla karşılık verdi: "Adetli olanlarıda adetli şekilde mi göstermek gerekir?"
- S9: "Bugün olan ayrıca vadesi bugün yazsın bence, vadesi geçen yarından itibaren olabilir".
- R12: "Düzeltince otomatik dönsün de olsun, yeniden gönder butonu da olsun."

Aynı gün iki bilgi sorusu da cevaplandı. Bunlar karar değildir. Tasarım kaynağı olan eski ERP (hubvogal), Sinan'ın
VPN ile bağlandığı bir web adresindedir. İnceleme ekran görüntüleriyle yapılır; VPN ve şifre paylaşılmaz, görüntüler
depoya konmaz.

Depo herkese açık olduğu için kişi adı, müşteri/tedarikçi adı, gerçek tutar ve banka hesabı yazılmaz. Örnek sayılar
kartlardaki örneklerdir.

Kaynak notu (yeni karar değildir): EK5'teki KLN-D138 satırının başlığı yalnız S27'yi anar. Satırdaki rapor grafiklerinin
zamanı (21–24 Aralık) EK5 S33'e (7699282360) dayanır. EK5'in S27 cevap sütunundaki "canlıdan sonraki ilk hafta"
ifadesinin yerine S33 geçer.

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması (seçilmeyenler) |
|---|---|---|---|
| S1 | Açılış dışı (normal) karşılıksız müşteri çekinde de, açık alacak kalemine dağıtılan tahsilat kadar çekin riskteki tutarı düşsün mü? (EK5 Sınırlar'daki `NEEDS-SINAN`.) | Evet, aynı kural (Önerilen) | Kalem tamamen tahsil edilince çek riskten çıkar; açılış evrakı ile canlıdaki karşılıksız çek aynı davranır; K3 kod işi. (Seçilmeyen: "Hayır, iade edilene kadar tam".) |
| S2 | Tonaj kaç ondalıkla gösterilsin? (DI-00 S-0) | 3 ondalık (Önerilen) | Ton gösterimi 3 ondalıklıdır (kg hassasiyeti) ve yarım yukarı yuvarlanır. (Seçilmeyen: "1 ondalık".) |
| S3 | Günlük sevk tonajı neyi saysın? (DI-00 S-1a/b/c, `KPI-D01-SHIP-T`) | Onaylı irsaliye, kantar neti (Önerilen) | Onaylı irsaliyeler sayılır, gün irsaliye tarihidir. Ağırlık kantar netinden alınır, kantar yoksa belge miktarından. İptal edilen irsaliye sayılmaz. (Seçilmeyenler: "Araç çıkışı yapılmış irsaliye"; "Onaylı irsaliye, yalnız belge".) |
| S4 | Açık sipariş tonajında kg olmayan satır ne olsun? (DI-00 S-3) | Tonaj + ayrı adet değeri (Önerilen) | Tonaj yalnız kg'lı satırlardan hesaplanır. Adetli satırlar kartta ayrı değer olarak görünür (ör. "ayrıca 120 adet"). Birim çevrilmez. Çelişki 7697199223 md.1 ile giderildi; 7697418724 md.1 kuralı bütün kg dışı birimlere genişletir (R9). (Seçilmeyenler: "Yalnız tonaj, işaretli"; "kg'a çevirip tonaja kat".) |
| S5 | Kabul bekleyen revizyon miktarı nasıl gösterilsin? (DI-00 S-3a) | Kartta ayrı ikinci değer (Önerilen) | (Seçilmeyen: "Yalnız açılır listede".) |
| S6 | Kantar istisna oranında istisna ve dönem ne olsun? (DI-00 S-4a/b) | Tolerans dışı fark, iş günü (Önerilen) | İstisna, Ayarlar'daki toleransı aşan kayıtlı tartım farkıdır; dönem iş günüdür. (Seçilmeyenler: "Fark veya elle düzeltme, 7 gün"; "Elle düzeltme, ay başından".) |
| S7 | Hat verimi neye göre hesaplansın? (DI-00 S-5a/b/c) | Emir planı, tamamlananlar, mamul (Önerilen) | Taban üretim emrindeki plan miktarıdır. Yalnız dönemde tamamlanan emirler sayılır; çıktıya yalnız mamul girer. (Seçilmeyen: "Revize plan, tüm emirler".) |
| S8 | Kütle dengesi sapması nasıl toplansın? (DI-00 S-6/S-6b) | Girdi ağırlıklı, bobin, kapanan (Önerilen) | Toplam fark toplam girdi kg'a bölünür. Ölçü birimi bobindir; dönemde kapanan bobinler sayılır. (Seçilmeyenler: "Basit ortalama"; "Emir bazında, girdi ağırlıklı".) |
| S9 | Vadesi bugün olan alacak nereye düşsün? (DI-00 S-7) | Serbest metin; açıklama kartında "Doğru: ayrı 'bugün' kovası" (Önerilen) | İlk kartta önerilen "Evet, bugünkü kural" seçilmedi; Sinan serbest metin yazdı (yukarıda). Açıklama kartında okuma teyit edildi (7697199223 md.2). Yaşlandırma raporunda ve göstergede "vadesi bugün" ayrı sütun/değer olur. "Vadesi geçmiş" yarından başlar. |
| S10 | Bekleyen/hatalı muhasebe kaydı kartı ne göstersin? (DI-00 S-8) | Üç değer (Önerilen) | Kart toplamı gösterir; tıklanınca hatalı ve bekleyen sayılarına iner. (Seçilmeyen: "Yalnız toplam".) |
| S11 | Normal karşılıksız çekte riskten hangi tahsilat düşülsün? (S1'i uygular) | Açık alacakla sınırla (Önerilen) | Çekin riskteki tutarı, aynı carinin aynı dövizdeki açık alacak toplamını geçemez. Müşteri ödedikçe risk düşer. Birden çok çekte en eskiden başlanır. Ek işlem yoktur. (Seçilmeyenler: "Kullanıcı faturaya bağlasın"; "Normal çekte bugünkü gibi".) |
| S12 | Kur okuma yetkisi (`settings.exchange-rates.read`; kur çipi ve ana sayfa kur kartı) hangi rollere verilsin? | Bütün iç roller (Önerilen) | Yetki yalnız onaylı TCMB kur tablosunu okur; kur yazamaz. Grant ayrıca Sinan'ın onayını ister. (Seçilmeyenler: "Yalnız satış, satın alma, finans"; "Şimdilik hiçbiri".) |
| S13 | Geçmiş tarihli risk görünümünde karşılıksız çek nasıl görünsün? | Tam tutar, notla (Önerilen) | Geçmiş tarihte çek tam tutarıyla görünür, yanında "geçmiş tarihte sınır uygulanmaz" notu çıkar; bugünkü riskte sınır uygulanır. (Seçilmeyen: "Geçmişte de hesaplansın".) |
| S14 | Kredi panelindeki evraklı risk tutarı da sınırlı tutarı göstersin mi? | Evet, aynı kural (Önerilen) | Panel, risk hesabıyla aynı tutarı gösterir. (Seçilmeyen: "Hayır, panelde tam tutar".) |
| S15 | Faturaya dağıtılmamış ödeme sınırdaki açık alacağı ne zaman düşürsün? | Dağıtılınca düşsün (Önerilen) | Dağıtılmamış ödeme, faturaya dağıtılana kadar açık alacak toplamını düşürmez. (Seçilmeyen: "Hemen düşsün".) |
| S16 | Karşılıksız çekin yerine müşteri portföy çeki verirse alacak iki kez sayılıyor (örnekte risk 200). Ne zaman düzeltilsin? (#1365 review notu) | Şimdi düzelt (100) | Aynı carinin aynı dövizdeki portföyde/bankada tahsil edilmemiş çeklerinin karşıladığı alacak da sınır havuzundan düşülür; örnekte risk 100 olur; prova öncesi K3. (Seçilmeyen: "Şimdilik 200, Ocak'ta düzelt (Önerilen)".) |
| S17 | Açılışta zaten karşılıksız gelen ve alacağı açılış dosyasında kalem olarak duran çekin yerine portföy çeki verilirse de risk 200 çıkıyor. Aynı düzeltme yapılsın mı? (#1376 review notu) | Evet, aynı düzeltme (Önerilen) | Açılış ve canlı aynı davranır; örnekte risk 100 olur; #1376'ya eklenir. (Seçilmeyen: "Hayır, açılışta 200 kalsın".) |
| S18 | Çek listesinin alt satırındaki "kalan toplamı" neyi göstersin? (H-4) | Tahsil edilmemiş tutar (Önerilen) | Portföy, banka, karşılıksız ve ciroda henüz ödenmemiş evrak toplanır; müşteri risk ekranındaki evraklı riskle aynı rakamdır. Açılışta ters kaydı yapılmış evrak girmez. (Seçilmeyenler: "Yalnız karşılıksızın kalanı"; "Toplam ve adet yeter".) |
| S19 | Çek giriş/çıkış bordrosuna hangi hareketler girsin? (H-4) | Bankadan geri alma da giriş (Önerilen) | Giriş: alınan ve bankadan geri alınan evrak. Çıkış: ciro, bankaya tahsile verme, müşteriye iade. Tahsil edilen ve açılışta devreden evrak bordroya girmez. (Seçilmeyenler: "Bugünkü gibi"; "Hepsi bordroya".) |
| S20 | Menüdeki "Raporlar" girişi (Rapor Merkezi'nin kendi yetkisi yok) nasıl açılsın? | Herkese görünsün (Önerilen) | Oturum açmış herkes görür; okunabilecek rapor yoksa sayfa bunu söyler; yeni yetki açılmaz. (Seçilmeyen: "Ayrı menü yetkisi".) |
| S21 | "Aynı işlem anahtarıyla yeniden deneyin" uyarı metni nasıl olsun? | Düz Türkçe (Önerilen) | "Anahtar" kelimesi kalkar; ekrandaki "Yeniden dene" düğmesinin çift kaydı önlediği, formu yeniden göndermenin veya sayfayı yenilemenin önlemediği düz söylenir. (Seçilmeyenler: "Terim kalsın, açıklansın"; "Canlıdan sonra".) |

### Diğer oturumlarda kaydedilen cevaplar

| # | Konu | Cevap (kayıtta yazıldığı gibi, kısaltılmış) |
|---|---|---|
| R1 | DI-00 KPI seçimleri S-0…S-8 | "Hepsi öneriyle" (Önerilen). S-3 ve S-7 kısımlarının yerine S4 ve S9 geçer. |
| R2 | S-9 OTIF göstergesi | "Evet, son 30 gün" (Önerilen). Mevcut OTIF hesaplayıcısından; söz günü son 30 gün. |
| R3 | K-6 S-G1 marj tabanı | "Sipariş" (Önerilen). İç onaylı sipariş satırı; etiket "sipariş brüt marjı". |
| R4 | K-6 kısa kapatılan satır | "Sevk edilen kadar". Satır kapatıldığı (sevk edilen) miktarla sayılır; sevk edilmeyen kısım marja girmez; kapanış miktarı girdisi gerekir. |
| R5 | K-6 S-G2…S-G7 | "Hepsi öneriyle" (Önerilen). |
| R6 | K-8 DSO/DPO S-W1…S-W9 | "Hepsi öneriyle" (Önerilen). S-W7 (DIO kaynağı) seçilmedi; OPEN-008'e bağlı kalır. |
| R7 | Yönetim gelir tablosu S-Y1…S-Y4 | "Hepsi öneriyle" (Önerilen). Hesap → satır eşlemesi mali müşavir teyidine bağlıdır (K-20). |
| R8 | Formüllerin kodlama zamanı | "Hemen, kapalı anahtarla". Önerilen "provadan sonra" seçilmedi. Prova dondurması ve canlı önceliği geçerlidir; aktivasyon ayrı insan kararıdır. |
| R9 | S-3, kg ve adet dışındaki birimler | "Her birim ayrı değer" (Önerilen). |
| R10 | Backend şeridi ve golden onayı | "Codex şu anda bu proje için çalışmıyor; yapılacaklar Claude içinde yapılacak." Golden'ı ChatGPT formül şeridi yerine Sinan onaylar. |
| R11 | Sıra | Canlı öncesi gerekenler önce; KPI hesaplayıcıları sonra, kapalı anahtarla. 19–20 Aralık prova dondurması geçerlidir. |
| R12 | Reddedilen belgenin onaya dönüşü (26 tür) | Serbest metin (yukarıda): hem düzeltince kendiliğinden dönüş hem "Yeniden onaya gönder" düğmesi. |
| R13 | Ret geçmişi | "Son ret görünsün, hepsi audit'te" (Önerilen). |
| R14 | Cari ekstre (H-7) | TL ve döviz yan yana ya da sayfa içinde para birimine göre sekme; bakiyeler çevrilip toplanmaz; K3. |
| R15 | Çek toplu işlem (H-5) | Bütün durum geçişleri toplu yapılabilir; her çek kendi kuralı, expected-version'ı ve audit'iyle; sonuç çek bazında; K3. |
| R16 | Ön sipariş / bağlantı (H-13) | Yeni modül veya sayfa açılmaz; karşılığı mevcut satış talebi → teklif → sipariş akışıdır. |
| R17 | Premium Glass | Varsayılan tema olur; kullanıcı menüsünden kapatılabilir. |
| R18 | Satın alma sipariş listesi (H-12) | Tutar sütunu seçilmedi; toplam kg ve durum rozetleri eklenebilir. |
| R19 | Stok pozisyon listesi (H-10) | Sıfır bakiyeli (biten) etiketler gösterilmez; geçmiş için hareket zaman çizelgesi kullanılır. |
| R20 | Reddedilen taslak satın alma siparişi (#86) | Hazırlayan gerekçe yazarak iptal edebilir; silme yok; mevcut iptal yetkisi; ayrı K3 dilimi, canlı öncesi. |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| SAT-D509 | Açılış dışı karşılıksız müşteri çeki ve risk (S1) | Karşılıksız müşteri çekinin evraklı riskteki tutarı, carinin açık alacağına dağıtılan tahsilat kadar azalır (SAT-D510'daki sınırla); açık alacak kapanınca çek riskten çıkar. Açılış evrakı ile canlıdaki karşılıksız çek aynı davranır. Bu karar SAT-D506'yı genişletir. | Satış kredi riski, çek/senet |
| SAT-D510 | Normal karşılıksız çekte riskin sınırı (S11) | Karşılıksız çekin riskteki tutarı = en küçüğü (çek tutarı, aynı carinin aynı dövizdeki açık alacak toplamı). Birden çok karşılıksız çekte açık alacak en eski çekten başlayarak paylaştırılır. Kullanıcıdan ek işlem istenmez. Açılışta alacağı kendi açık kalemiyle duran evrak SAT-D506 ile doğrudan bağlıdır. | Satış kredi riski |
| SAT-D511 | Sınırın geçmiş görünüm, panel ve dağıtılmamış ödemedeki uygulaması (S13–S15) | Bugünkü riskte SAT-D510 sınırı uygulanır. Geçmiş tarihli risk görünümünde karşılıksız çek tam tutarıyla ve "geçmiş tarihte sınır uygulanmaz" notuyla görünür. Kredi panelindeki evraklı risk, risk hesabıyla aynı sınırlı tutarı gösterir. Faturaya dağıtılmamış ödeme, dağıtılana kadar sınırdaki açık alacak toplamını düşürmez. | Satış kredi riski, kredi paneli |
| SAT-D512 | Karşılıksız çekin yerine verilen çek: çift sayım (S16, S17) | Karşılıksız evrakın risk sınırı hesaplanırken, aynı carinin aynı dövizdeki portföyde veya bankada tahsil edilmemiş çeklerinin karşıladığı alacak da açık alacak havuzundan düşülür (örnekte risk 200 değil 100). Kural, açılışta kendi KarsiliksizEvrak kalemiyle duran evrakta da uygulanır. Prova öncesi K3 kod işidir. Bu karar SAT-D511'i genişletir. | Satış kredi riski (#1365, #1376) |
| YOL-D129 | Yaşlandırmada "vadesi bugün" (S9) | Vadesi bugün olan kalem ayrı "vadesi bugün" sütunu/değeri olarak gösterilir; "vadesi geçmiş" yarından başlar. Yaşlandırma hesaplayıcısı, rapor, ana sayfa yaşlandırma grafiği ve risk aynı kuralı kullanır. Bu karar YOL-D30'u ve KLN-D139'u günceller. Yaşlandırma hesaplayıcısında K3 kod işidir. | Yaşlandırma hesaplayıcısı ve raporu, ana sayfa grafiği |
| YOL-D130 | Tonaj gösterimi (S2) | Ton değerleri 3 ondalıkla gösterilir ve yarım yukarı (`AwayFromZero`) yuvarlanır. | DI-00 göstergeleri |
| YOL-D131 | Günlük sevk tonajı `KPI-D01-SHIP-T` (S3) | Onaylı irsaliyeler sayılır; gün irsaliye tarihidir. Ağırlık kantar netinden, kantar yoksa belge miktarından alınır. İptal edilen irsaliye sayılmaz. | DI-00, ana sayfa |
| YOL-D132 | Açık sipariş tonajı `KPI-D03-OPENORD-T` (S4, S5, R9) | Tonaj yalnız kg'lı açık satırlardan hesaplanır. Adet, metre, m², rulo vb. her birim kendi toplamıyla ayrı değer olarak gösterilir; birim çevrilmez. Kabul bekleyen revizyon miktarı tonaja girmez, kartta ayrı ikinci değer olarak gösterilir. | DI-00, yönetim özeti |
| YOL-D133 | Kantar istisna oranı `KPI-D04-WB-EXC` (S6) | İstisna, Ayarlar'daki toleransı aşan kayıtlı tartım farkıdır; dönem iş günüdür. Gösterge eşik uygulamaz. | DI-00, operasyon nabzı |
| YOL-D134 | Hat verimi `KPI-PR01-EFF` (S7) | Taban üretim emrindeki plan miktarıdır; yalnız dönemde tamamlanan emirler sayılır; çıktıya yalnız mamul girer. | DI-00, üretim ana bakış |
| YOL-D135 | Kütle dengesi sapması `KPI-PR01-MASSBAL` (S8) | Toplam fark toplam girdi kg'a bölünür (girdi ağırlıklı); ölçü birimi bobindir; dönemde kapanan bobinler sayılır. Mevcut kütle dengesi motoru ve URT-D6 yeniden yazılmaz. | DI-00, üretim ana bakış |
| YOL-D136 | Bekleyen/hatalı muhasebe kaydı `KPI-M01-PENDING` (S10) | Kart toplamı gösterir; tıklanınca hatalı ve bekleyen sayılarına iner. | DI-00, muhasebe kontrol merkezi |
| YOL-D137 | OTIF göstergesi `KPI-OTIF-30D` (R2) | Mevcut OTIF hesaplayıcısından (YOL-D29), söz günü son 30 gün içindeki satırlarla hesaplanır. | DI-00, yönetim |
| SAT-D513 | Brüt marj hesap seçimleri (R3–R5) | Taban iç onaylı sipariş satırıdır; etiket "sipariş brüt marjı". Kısa kapatılan satır kapatıldığı (sevk edilen) miktarla sayılır; sevk edilmeyen kısım marja girmez; bunun için kapanış miktarı girdisi gerekir. S-G2…S-G7 araştırma belgesindeki öneriyle seçildi: dönem iç onay günü; iptal sayılmaz; iade v1'de yansımaz ve raporda yazılır; kesin toplam ve bir kez yuvarlama; net satışı 0 olan satır dahil; mevcut `sales.orders.margin.read` izni; hizmet satırı mal brüt marjı dışında, sayısı ayrıca yazılır. Bu karar SAT-D508'i daraltır. | Raporlar, satış marjı |
| FNS-D187 | DSO/DPO hesap seçimleri (R6) | S-W1…S-W9 (S-W7 hariç) araştırma belgesindeki öneriyle seçildi: KDV dahil fatura tabanı; dönem sonu bakiye yöntemi; takvim günü; para birimi başına; DPO paydası KDV dahil borç faturaları; DPO kapsamı bütün borçlar; Mikro açılış alacağı ilk üç ay dışında, sonra dahil ve geçiş etiketlenir; iade/alacak dekontu paydadan düşülür, avans düşülmez. DIO kaynağı (S-W7) seçilmedi ve OPEN-008'e bağlı kalır. Bu karar FNS-D183'ü daraltır. | Raporlar, finans |
| FNS-D188 | Yönetim gelir tablosu seçimleri (R7) | Hesap bazında açık eşleme; eşlenmemiş hesap ayrı satırda ve sonuç `partial`; yalnız TL, döviz satırları ayrı; yalnız 690/692 kapanış kayıtları dışlanır, yansıtma kayıtları kalır; kaynak GöymenERP mizanı, Mikro ile mutabakatlı dönemler, "resmî değildir" etiketi. Hesap → satır eşlemesi mali müşavir teyidine bağlıdır. Bu karar FNS-D183'ü daraltır. | Raporlar, muhasebe |
| GOV-D25 | Backend şeridi, golden onayı ve formül kodlama zamanı (R8, R10, R11) | Codex bu projede çalışmadığı sürece backend işleri (uç, gerçek SQL, OpenAPI, formül hesaplayıcısı) Claude şeritlerinde yapılır. Formül golden'larını ChatGPT formül şeridi yerine Sinan onaylar; Claude örnek hesapları kısa kartla sorar. Onaylanan FormulaId'ler hemen, kapalı anahtarla yazılabilir. Sıra: canlı öncesi gerekenler önce, KPI hesaplayıcıları sonra. FormulaId golden onaylanana kadar taslaktır. 19–20 Aralık prova dondurması, K3'te iki bağımsız exact-head review, tren akışı (GOV-D8) ve insan kapıları aynen sürer; aktivasyon ayrı insan kararıdır. | Süreç, formül golden'ları |
| ROL-D53 | Kur okuma yetkisinin rol taslağı (S12) | `settings.exchange-rates.read` rol–yetki taslağında bütün iç rollere verilir. Yetki yalnız onaylı TCMB kur tablosunu okur; kur yazamaz ve değiştiremez. Bu yalnız rol–yetki taslağı kararıdır; sistemde grant insan kapısıdır ve Sinan'ın ayrıca açık onayını ister. | Rol–yetki taslağı, kur çipi, ana sayfa kur kartı (H-11) |
| FNS-D185 | Çek listesi "kalan toplamı" (S18) | Liste alt satırındaki kalan toplamı, henüz tahsil edilmemiş evrakı toplar: portföy, banka, karşılıksız ve ciroda henüz ödenmemiş evrak. Rakam müşteri risk ekranındaki evraklı riskle aynı backend hesabından gelir. Açılışta ters kaydı yapılmış evrak toplama girmez. | Çek/senet listesi (H-4) |
| FNS-D186 | Çek giriş/çıkış bordrosu (S19) | Giriş bordrosu: alınan evrak ve bankadan portföye geri alınan evrak. Çıkış bordrosu: ciro, bankaya tahsile verme, müşteriye iade. Tahsil edilen evrak bordroya girmez, para hareketiyle izlenir. Açılışta devreden evrak bordroya girmez, açılış listesi ayrıdır. | Çek/senet bordrosu (H-4) |
| FNS-D189 | Cari ekstrede para birimleri (R14) | Cari ekstrede TL ve döviz yan yana ya da sayfa içinde para birimine göre sekmeyle gösterilebilir. Bakiyeler çevrilip toplanmaz; döviz satırının TL karşılığı yalnız bilgi amaçlıdır ve backend'den gelir. K3. | Cari ekstre (H-7) |
| FNS-D190 | Çek toplu işlem (R15) | Bütün çek durum geçişleri toplu yapılabilir. Her çek mevcut tekil geçiş kurallarına, kendi expected-version'ına ve audit kaydına tabidir; sonuç çek bazında başarılı/başarısız döner. K3. | Çek/senet (H-5) |
| KLN-D140 | Menüde "Raporlar" girişi (S20) | "Raporlar" girişi oturum açmış her kullanıcıya görünür. Rapor listesini sunucu kullanıcının okuma yetkilerine göre süzer; okunabilecek rapor yoksa sayfa bunu açıkça söyler. Yeni yetki açılmaz. Bu karar KLN-D1'i genişletir. | Ana menü, Rapor Merkezi |
| KLN-D141 | Yeniden deneme uyarı metni (S21) | Kullanıcı metinlerinden "işlem anahtarı / anahtar" ifadesi kalkar. Metin, sonucu belirsiz işlemin ekrandaki "Yeniden dene" düğmesiyle tekrarlanınca çift kayıt oluşturmadığını, formu yeniden göndermenin veya sayfayı yenilemenin oluşturabileceğini düz Türkçeyle söyler. Davranış (idempotency) değişmez. Uygulama ayrıntısı (geri alınabilir): metinler modül modül, ayrı PR'larla değişir; kesin cümle ekran incelemesinde belirlenir. | Bütün ekranların hata/yeniden deneme metinleri |
| KLN-D142 | Reddedilen belgenin onaya dönüşü (R12, R13) | Reddedilen belge "Reddedildi" işaretini ve gerekçesini taşır, onay listesinden çıkar. Hazırlayan belgede değişiklik yapınca işaret kalkar ve belge kendiliğinden onay listesine döner; hazırlayan değişiklik yapmadan da "Yeniden onaya gönder" diyebilir. İşaret varken belge onaylanamaz. Belgede yalnız son ret (gerekçe, reddeden, zaman) görünür; bütün retler audit kaydında kalır. Bu karar KLN-D130'u genişletir. | 26 onay türü, Onaylarım |
| ALS-D144 | Reddedilen taslak satın alma siparişinin iptali (R20) | Onaylarım'da reddedilen taslak satın alma siparişini hazırlayan, gerekçe yazarak iptal edebilir. Silme yoktur, iptal audit'te kalır, mevcut iptal yetkisi kullanılır. Ayrı K3 dilimi olarak canlı öncesi yapılır. Bu karar KLN-D130'u genişletir. | Satın alma siparişi, Onaylarım |
| KLN-D143 | Ön sipariş / bağlantı (R16) | Yeni modül veya sayfa açılmaz. Karşılığı mevcut satış talebi → teklif → sipariş akışıdır (SAT-D72); ekranlarda bu akış kullanılır. | Satış ekranları (H-13) |
| KLN-D144 | Premium Glass varsayılan (R17) | Cam teması varsayılan olur; kullanıcı menüsünden kapatılabilir. KLN-D132'nin diğer kuralları (cam yalnız çerçevede, tablo/form/tutar/uyarı opak, erişilebilirlik tercihi) ve KLN-D135 aynen sürer. Bu karar KLN-D132'yi günceller. | Cam teması |
| KLN-D145 | Satın alma sipariş listesi (R18) | Listeye tutar sütunu eklenmez. Toplam kg ve durum rozetleri eklenebilir. | Satın alma sipariş listesi (H-12) |
| KLN-D146 | Stok pozisyon listesinde sıfır bakiye (R19) | Sıfır bakiyeli (biten) etiketler stok pozisyon listesinde gösterilmez; geçmiş için hareket zaman çizelgesi kullanılır. | Stok pozisyon listesi (H-10) |

## Sınırlar

- Bu dosya hiçbir `OPEN-*`'ı kapatmaz. OPEN-008 (stok değerleme, DIO kaynağı) ve OPEN-011 açık kalır.
- FNS-D182 açık kalır: mutabakat mektubunun sıklığı ve tutar eşiği seçilmedi.
- Yönetim gelir tablosunun hesap → satır eşlemesi mali müşavir teyidine bağlıdır (K-20).
- YOL-D130–YOL-D137, SAT-D513, FNS-D187 ve FNS-D188 formül seçimleridir. FormulaId'ler golden Sinan'ca onaylanana kadar
  taslak kalır (GOV-D25). Göstergelerin ve raporların etkinleştirilmesi ayrı insan kararıdır.
- Kullanım zamanı FNS-D184'e göre Ocak 2027'dir. Bu dosya eşik veya uyarı seçmez.
- Aşağıdakiler K3 kod dilimleridir (para, risk, hesaplayıcı); bu dosya kodu değiştirmez:
  - SAT-D509–SAT-D512, YOL-D129, FNS-D185, FNS-D186, FNS-D189, FNS-D190;
  - KLN-D142 (her modülde ayrı komut) ve ALS-D144.
- ROL-D53 bir rol–yetki taslağı kararıdır. Bu dosya grant vermez ve rol–yetki taslak dosyasını değiştirmez. KLN-D140
  ile ALS-D144 yeni yetki açmaz.
- GOV-D25 şerit dağılımını değiştirir. `AGENTS.md` ve `docs/governance/**` metinleri bu dosyayla değişmez. Metin
  güncellemesi ayrı bir governance PR'ının işidir.
- Bu dosya şunların hiçbirini değiştirmez: kod, test, seed, sözleşme, rol–yetki taslağı, `KARAR_SICILI`,
  `ACIK_KARARLAR`, araştırma belgeleri.
- İnsan kapıları değişmez: deployment, environment, secret, Settings etkinleştirme, grant/rol/Critical, production
  aktivasyonu, `OPEN-*` kapatma ve `.claude/settings.json`.
