# Sinan Kararları — 14 Aralık 2026 (mevcut sistemle ekran karşılaştırması: satır girişi, listeler, stok, finans, satın alma, üretim, lojistik, raporlar; kod kesim takvimi ve birleşik iş listesi)

Bu belge önceki karar dosyalarını silmez; YOL-D140–YOL-D145, SAT-D520–SAT-D525, KIM-D145–KIM-D148,
KLN-D150–KLN-D153, FNS-D200–FNS-D205, ROL-D60, ALS-D150–ALS-D152, URT-D120–URT-D121 ve LOJ-D30–LOJ-D31'i ekler.
Kimlikler açık karar PR'larıyla (#1380 EK6, #1382) çakışmasın diye boşluklu seçildi.

Değiştirilen veya daraltılan önceki hükümler yalnız şunlardır; her biri ilgili karar satırında "Bu karar …" diye
başlayan bir cümleyle de yazılıdır:

- **SAT-D276** (`sales.invoices.export` yalnız muhasebe, muhasebe müdürü, genel müdür ve admin rollerinde): KLN-D152
  liste dışa aktarımını listeyi okuyabilen herkese açar. Rol–yetki taslağının güncellenmesi ve grant insan kapısıdır.
- **KLN-D145** (açık PR #1380; satın alma sipariş listesine tutar sütunu eklenmez): KLN-D150 bu listeye fiyat görme
  iznine bağlı tutar sütununu ekler.
- **DEC-FIN-008** (DBS'nin risk ve kullanılabilir DBS limitine etkisi): kural değişmez. FNS-D201 DBS limit takibini ve
  şirket kredi kartı takibini canlıdan önceye alır.
- **YOL-D72** (gider/onay ayrıntıları) ve **İP-15**: değişmez.

Diğer bütün hükümler geçerlidir. Özellikle şunlar aynen sürer: FNS-D6 (her para birimi ayrı defter), FNS-D189
(ekstrede bilgi amaçlı TL karşılığı backend'den), SAT-D72 ve KLN-D143 (ön sipariş = talep → teklif → sipariş),
ALS-D144, KLN-D142, KLN-D146 (açık PR #1380), GOV-D8, GOV-D21 ve GOV-D25.

**Kaynak:** Sinan, 14 Aralık 2026, Claude oturumu `session_015Usc2qJqNNq6jssQU5j5zM` (Birleşik prompt oturumu),
AskUserQuestion kartları. Sorular, eski ERP'nin (bundan sonra "mevcut sistem") ekranlarının GöymenERP ekranlarıyla
karşılaştırılmasından çıktı. Karşılaştırma Sinan'ın gönderdiği ekran görüntüleriyle yapıldı. Görüntüler, raporlar ve
gerçek veri depoya konmaz (Issue #1189 md.4). Seçilen seçeneklerin adları aynen aktarılır. Soru metinleri ve seçenek
açıklamaları anlamı korunarak kısaltılmıştır. "(Önerilen)" işaretleri soranındır. Serbest metin cevapları tırnak
içinde aynen yazılır. Depo herkese açık olduğu için kişi, müşteri ve tedarikçi adı, gerçek tutar ve banka hesabı
yazılmaz.

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması (seçilmeyenler) |
|---|---|---|---|
| T1 | 1 Ocak'tan önce bütün kodun bitmesi isteniyor; prova-2 (26–27 Aralık) son provadır ve sonrasında giren kod provada denenmemiş olur. Kod için son giriş tarihi ne olsun? | 24 Aralık, sonra yalnız düzeltme (Önerilen) | Yeni kod 24 Aralık'a kadar tren dalında yeşil olur; sonrası yalnız prova-2 düzeltmesidir. (Seçilmeyenler: "30 Aralık'a kadar yeni kod"; "İkisinin arası".) |
| T2 | Birleşik ana liste diğer oturumlar ve reviewer'lar görsün diye depoya (`docs/delivery`) konsun mu? Depo herkese açık. | Depoya koy, [eski ERP'nin] adı geçmesin (Önerilen) | Listede eski ERP'nin adı, ekran görüntüsü ve verisi olmaz; yalnız GöymenERP'de yapılacak işler yazılır. Seçenek adındaki sistem adı bu kural gereği köşeli parantezle değiştirildi. (Seçilmeyen: "Depoya koyma".) |
| S-1 | Bağlantı (çerçeve sözleşme) nasıl izlensin? Müşteriyle yapılan toplam miktar/fiyat anlaşmasından sipariş ve sevkiyatlar düşsün, "kalan" görünsün mü? | Sözleşme + kalan düşümü (Önerilen) | Sipariş satırı sözleşmeye bağlanır, kalan sunucuda düşer, "bağlantı kalan" raporu olur. (Seçilmeyenler: "Yalnız rapor"; "Şimdilik yok".) |
| S-2 | Teklif aşamasında stok ön rezervi (süreli ayırma) istensin mi? | Hayır, rezerv siparişte (Önerilen) | Teklif stok ayırmaz. (Seçilmeyen: "Evet, süreli rezerv".) |
| S-3 | Mikro'ya irsaliye/fatura aktarımı sürecek mi, yoksa GöymenERP muhasebesi tek kaynak mı olacak? | İP-17 gibi: dosya ile aktarım (Önerilen) | Aktarım dosyası ve fiş numarasının geri yazımı. (Seçilmeyenler: "GöymenERP tek kaynak"; "Geçiş döneminde ikisi".) |
| S-4 | e-Fatura / e-İrsaliye kesimi nereden yapılsın? | Canlıda portal + eşleme (Önerilen) | Canlıda entegratör portalı, ETTN sistemde eşlenir; içeriden kesim sonraki faz. (Seçilmeyen: "İçeriden, canlıdan önce".) |
| S-5 | DBS limit takibi ve şirket kredi kartı takibi gerekli mi? | Canlıdan önce gerekli | İkisi canlıdan önce yapılır. (Seçilmeyenler: "Canlı sonrası" (önerilen); "Gerek yok".) Sorudaki "DEC-FIN-008 DBS'yi kapsam dışı bırakıyor" notu yanlıştı: DEC-FIN-008 DBS'nin risk ve limit etkisini tanımlar. Cevap bu düzeltmeden etkilenmez. |
| S-6 | Yetkiye iki yeni ayrım eklensin mi: "yalnız kendi kayıtlarım / tüm kayıtlar" kapsamı ve "fiyat görme" izni? (Yeni izin adı ve rol ataması Sinan'ın onayıyla.) | Evet, canlıdan önce | İkisi canlıdan önce, sunucu tarafında. (Seçilmeyenler: "Evet, canlı sonrası" (önerilen); "Hayır".) |
| S-7 | Stok listesinde KG yanında adet ve metre sütunları hangi ürünlerde gösterilsin? | Birimi olan ailelerde (Önerilen) | Yalnız bu birimleri tanımlı ailelerde. (Seçilmeyenler: "Tüm ürünlerde"; "Yalnız kullanıcı seçerse".) |
| S-8 | Excel'e aktarma hangi listelerde olsun? | Tüm listeler serbest | Listeyi görebilen herkes aktarabilir. (Seçilmeyenler: "İzinli kullanıcı + denetim kaydı" (önerilen); "Yalnız rapor merkezi".) |
| S-8b | (Netleştirme) Listeyi görebilen herkes aktarabilecek; arka planda "kim, ne zaman, hangi listeyi aktardı" denetim kaydı tutulsun mu? | Serbest, ama kayıt tutulsun (Önerilen) | Kayıt kullanıcıya görünmez ve işi yavaşlatmaz; bugün rapor merkezinde böyledir. (Seçilmeyen: "Serbest, kayıt da yok".) |
| S-9 | Birden çok irsaliyeyi (aynı cari, henüz onaylanmamış) tek irsaliyede birleştirme kuralı gerekli mi? | Canlıda ölçülsün (Önerilen) | Kural şimdi seçilmez. (Seçilmeyen: "Evet, canlıdan önce".) |
| S-10 | Kur pozisyonu / ikincil kur / cari kur grubu eklensin mi? Mevcut karar FNS-D6: her para birimi ayrı izlenir, çevrilmez. | Serbest metin: "Doğru olan eklenmesi ise eklensin" | Seçimi doğru olana bıraktı; uygulama FNS-D202'dedir. (Seçenekler: "Hayır, FNS-D6 kalsın" (önerilen); "Evet".) |
| S-11 | Satış siparişinde satır girerken birim fiyat fiyat listesinden otomatik gelsin mi? (Bugün elle yazılıyor.) | Otomatik gelsin, değişsin (Önerilen) | Listeden gelir, kullanıcı değiştirebilir. (Seçilmeyenler: "Otomatik gelsin, değişmesin"; "Elle kalsın".) |
| S-12 | Satışçı sipariş/teklif satırında ürün ararken stok miktarını görsün mü? | Kullanılabilir miktarı görsün (Önerilen) | Kullanılabilir miktar görünür. (Seçilmeyenler: "Tüm ayrıntıyı görsün"; "Görmesin".) |
| S-13 | Sipariş girerken sağdaki "Cari durumu" paneli (bakiye, kredi limiti, kullanılan risk, çek/senet riski) kimlere görünsün? | Satış temsilcisi ve üstü (Önerilen) | (Seçilmeyenler: "Yalnız yönetici ve finans"; "Panel olmasın".) |
| S-14 | Satış ya da satın alma satırı girerken aranan ürün yoksa kullanıcı oradan yeni ürün kartı açabilsin mi? | Evet, yalnız taslak (Önerilen) | (Seçilmeyen: "Hayır".) |
| S-15 | Satır girerken iskonto tutar olarak ve vade farkı en baştan girilebilsin mi? (Bugün girişte yalnız iskonto %.) | Evet, girişte de (Önerilen) | (Seçilmeyenler: "Yalnız iskonto tutarı"; "Hayır, bugünkü gibi".) |
| S-16 | Satış ve satın alma sipariş listelerine tutar sütunu ve para birimine göre alt toplam eklensin mi? | Evet, fiyat yetkisine bağlı (Önerilen) | (Seçilmeyenler: "Evet, herkese"; "Hayır".) |
| S-17 | Stok listesinde ürün bazında toplam satırı hangi kaydı toplasın? | Filtrenin tamamı (Önerilen) | (Seçilmeyen: "Yalnız ekrana yüklenenler".) |
| S-18 | Yeni "Hazır stok" raporunda hangi özet kartlar olsun? | Fiziksel/tahsisli/kullanılabilir/bloklu (Önerilen) | (Seçilmeyen: "Yalnız kullanılabilir ve tahsisli".) |
| S-19 | Banka hesabı bakiyesi neye göre gösterilsin? | İkisi yan yana, fark uyarısı (Önerilen) | Kayıtlı hareket bakiyesi ve son işlenmiş ekstre bakiyesi. (Seçilmeyenler: "Yalnız kayıtlı hareketler"; "Yalnız ekstre".) |
| S-20 | Üretim emrine okunur belge numarası verilsin mi, biçimi ne olsun? (Bugün listede teknik kimliğin son 8 karakteri görünüyor.) | Şirket + yıl serisi (Önerilen) | (Seçilmeyen: "Plan numarasıyla aynı".) |
| S-21 | Satış siparişinden açılan üretim planı satış satırına bağlansın mı? | Bağlansın, zorunlu değil (Önerilen) | (Seçilmeyen: "Her zaman zorunlu".) |
| S-22 | Eksik raporlardan hangileri canlıdan önce gelsin? (Çoklu seçim.) | Sevkiyat raporu, Cari bakiye listesi, İrsaliye satış/alış/fark, Hazır stok | Dördü de seçildi. |
| S-23 | Satın alma talebi satırları birden çok satın alma siparişine bölünebilsin mi? | Evet, kalan izlenerek (Önerilen) | (Seçilmeyen: "Hayır, bir talep bir sipariş".) |
| S-24 | Satın alma siparişinde ret nerede olsun? (Bugün ret yalnız Onaylarım'da, gerekçeli.) | Detayda bağlantı, ret Onaylarım'da (Önerilen) | (Seçilmeyen: "Detayda da ret düğmesi".) |
| S-25 | Kasa hareketi (kasaya tahsilat/tediye, kasa bakiyesi, günlük rapor) ilk sürümde olsun mu? | Evet, dört göz onayıyla (Önerilen) | (Seçilmeyenler: "Evet, tek kişi kaydetsin"; "Canlı sonrası".) |
| S-26 | Bildirim zili: hangi olay kime bildirim olarak gitsin? | Onay bekleyen/reddedilen → onaylayıcı ve hazırlayan (Önerilen) | (Seçilmeyenler: "Yukarıdaki + üst sorumluya her zaman kopya"; "Zil canlı sonrası".) |
| S-27 | Mal kabulde tedarikçi irsaliye no/tarihi, menşe ve kalite bilgisi tutulsun mu? | Evet, üçü de (Önerilen) | (Seçilmeyenler: "Yalnız irsaliye no/tarihi"; "Hayır".) |
| S-28 | Satış irsaliyesinde şoför ve araç bilgisi tutulsun mu? (Lojistik modülü bugün bilerek tutmuyor; KVKK.) | Serbest metin: "Hepsi tutulsun" | Uygulama LOJ-D31'dedir. (Seçenekler: "Plaka + telefon; kimlik no yok" (önerilen); "Kimlik no da, maskeli ve süreli"; "Hiç tutulmasın".) |
| S-29 | Yeni kalınlık/kalite/kaplama değerini ve ürün ailesi tanımını kim, nasıl ekleyecek? (Bugün yalnız yazılım sürümüyle geliyor.) | Ürün yöneticisi, onaylı (Önerilen) | (Seçilmeyenler: "Ürün yöneticisi, onaysız"; "Yazılım sürümüyle kalsın".) |
| S-29b | Mevcut sistemdeki toplu "slot tamamla" karşılığı olarak stokta toplu "satışa hazır" işareti gerekli mi? | Hayır, sınıflandırma yeter (Önerilen) | (Seçilmeyen: "Evet, toplu 'satışa hazır' bayrağı".) |
| H-7 | Cari ekstrede bilgi amaçlı TL karşılığı sütunu ve alt özet kartı canlıdan önce olsun mu? | Evet (Önerilen) | (Seçilmeyen: "Canlı sonrası".) |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| YOL-D140 | Kod kesim takvimi (T1) | Canlı öncesi bütün yeni kod 24 Aralık 2026'ya kadar tren dalında yeşil olur. 28–30 Aralık yalnız prova-2 bulgularının düzeltmesine ayrılır. 19–20 Aralık ve 26–27 Aralık prova günlerinde merge yoktur (GOV-D21). K3'te iki bağımsız exact-head review ve insan kapıları aynen sürer; kesim tarihi bir kapıyı atlatma gerekçesi değildir. 24 Aralık'a yetişmeyen iş, birleşik listede "canlı sonrası" olarak işaretlenir ve Sinan'a yazılır. | Bütün şeritler, tren takvimi |
| YOL-D141 | Birleşik iş listesi (T2) | Canlı öncesi birleşik iş listesi `docs/delivery/CANLI_ONCESI_BIRLESIK_IS_LISTESI_v1.md` dosyasında tutulur. Eski ERP'nin adı, ekran görüntüsü ve verisi listeye yazılmaz; "mevcut sistem" denir. | `docs/delivery/` |
| SAT-D520 | Satırda fiyat (S-11) | Birim fiyat fiyat listesinden otomatik gelir; kullanıcı değiştirebilir; listeden sapma rozetle gösterilir. Fiyat ve sapma backend hesaplayıcısından gelir, ekranda hesaplanmaz. Fiyat değiştirme ve onay kuralları değişmez. | Satış teklifi ve siparişi satır girişi |
| SAT-D521 | Ürün aramada stok (S-12) | Satış satırındaki ürün bulucu kullanılabilir miktarı gösterir. Lokasyon ve etiket ayrıntısı mevcut stok okuma yetkisiyle görünür. Rakam mevcut stok okuma portundan gelir. | Ürün bulucu (satış) |
| SAT-D522 | Cari durumu paneli (S-13) | Satır girişindeki cari durumu paneli satış temsilcisi ve üstündeki rollere görünür. Risk ve bakiye tutarları mevcut okuma yetkilerine bağlıdır; yetkisi olmayana "Gizli" yazar. Yeni izin açılmaz. | Satır girişi sağ paneli |
| SAT-D523 | İskonto tutarı ve vade farkı (S-15) | İskonto tutarı ve vade farkı satır girişinde de girilir. Hesap mevcut backend hesaplayıcısıyla yapılır. | Satır girişi |
| SAT-D524 | Bağlantı (S-1) | Bağlantı bir satış sözleşmesidir. Sipariş satırı sözleşmeye bağlanır; kalan miktar sunucuda düşer; "bağlantı kalan" raporu olur. Yeni modül açılmaz; mevcut sözleşme kaydı kullanılır (KLN-D143 ile birlikte). Kalan düşümü stok ve para etkili bir kuraldır; K3. | Satış sözleşmesi, satış siparişi, raporlar |
| SAT-D525 | Teklifte rezerv (S-2) | Teklif stok ayırmaz; rezerv siparişte başlar. Mevcut kural teyit edilir. | Satış teklifi |
| KIM-D145 | Satırdan taslak ürün (S-14) | Satır girişinden yalnız taslak ürün kartı açılabilir; ürün oluşturma yetkisi gerekir. Taslak, mevcut ürün onay akışından geçmeden satılamaz. | Satır girişi, ürün kartı |
| KIM-D146 | Adet/metre sütunları (S-7) | Stok listesinde adet ve metre sütunları yalnız bu birimleri tanımlı ailelerde görünür; sütun seçiciyle gizlenebilir. Dönüşüm backend'dedir. | Stok listesi |
| KIM-D147 | Sözlük ve aile değerleri (S-29) | Ürün sözlüğü ve aile değerlerini ürün yöneticisi Ayarlar'dan ekler. Değişiklik sürümlüdür; ikinci kişi onaylar (hazırlayan ≠ onaylayan). Yeni izin adı gerekirse açılır; grant insan kapısıdır. | Ayarlar, ürün kataloğu |
| KIM-D148 | Toplu "satışa hazır" bayrağı (S-29b) | Yeni bayrak açılmaz; mevcut etiket sınıfı ve blokaj yeter. | Stok, ürün |
| KLN-D150 | Sipariş listelerinde tutar sütunu (S-16) | Satış ve satın alma sipariş listelerinde tutar sütunu ve para birimine göre alt toplam, fiyat görme izni (ROL-D60) olana görünür; olmayana "Gizli" yazar. Toplam sunucuda hesaplanır; farklı para birimleri çevrilip toplanmaz. Bu karar KLN-D145'i (satın alma sipariş listesine tutar sütunu eklenmez; aynı gün daha önceki kart) günceller: S-16 aynı listeyi doğrudan sordu ve sonra cevaplandı. KLN-D145'teki toplam kg ve durum rozetleri sürer. | Satış ve satın alma sipariş listeleri |
| KLN-D151 | Stok ürün toplamı (S-17) | Stok listesindeki ürün toplamı sunucuda, filtrenin bütün sonucu üzerinden hesaplanır. | Stok listesi |
| KLN-D152 | Dışa aktarım (S-8, S-8b) | Bütün listelerde "Excel'e aktar" olur. Listeyi okuyabilen kullanıcı dışa aktarabilir; ayrı dışa aktarım izni aranmaz. Her dışa aktarım denetim kaydına yazılır (kim, hangi liste, hangi filtre, kaç satır, ne zaman). Fiyat görme izni olmayanın dosyasında fiyat ve tutar sütunu olmaz. Dosya sunucuda üretilir. Bu karar SAT-D276'daki `sales.invoices.export` rol kısıtını genişletir; rol–yetki taslağının güncellenmesi ve grant insan kapısıdır. Hassas veri maskeleme kuralı (21 Ekim EK-44/SY-08, `platform.export.sensitive`) bu kararla değişmez. | Bütün listeler, denetim kaydı |
| KLN-D153 | Bildirim zili (S-26) | Onay bekleyen iş onaylayıcıya, reddedilen iş hazırlayana bildirim olarak gider. Üst sorumluya kopya kullanıcı ayarıyla isteğe bağlıdır. Bildirimde okundu işareti vardır. Bildirim yalnız alıcının okuma yetkisi olan belgeyi gösterir. | Üst bar, Onaylarım |
| FNS-D200 | Mikro'ya aktarım (S-3) | Mikro'ya aktarım İP-17'deki gibi dosya ile yapılır ve fiş numarası geri yazılır. Mevcut kararlar (FNS-D136, FNS-D138–FNS-D141) teyit edilir. | İP-17 |
| FNS-D201 | DBS ve şirket kredi kartı (S-5) | DBS limit/boşluk takibi ve şirket kredi kartı takibi canlıdan önce yapılır. DEC-FIN-008 ve FNS-D3 kuralları değişmez; banka ödemesi gelmeden DBS nakit sayılmaz. Limit değerleri ve OPEN-010 oranları bu kararla seçilmez. K3. | Finans, cari risk |
| FNS-D202 | İkincil kur (S-10) | Sinan: "Doğru olan eklenmesi ise eklensin". Seçim (koordinatör, geri alınabilir, `DELEGE` düzeyi): FNS-D6 korunur; her para birimi ayrı defterde izlenir ve çevrilip toplanmaz. Mevcut sistemdeki "cari kur grubu"nun GöymenERP karşılığı para birimi bazlı defterdir. İkincil kur ve kur pozisyonu modeli eklenmez. Doğru olan ek, cari ekstrede bilgi amaçlı TL karşılığıdır (FNS-D189, FNS-D205). Sinan tek satırla değiştirebilir. | Cari ekstre, finans |
| FNS-D203 | Banka bakiyesi (S-19) | Banka hesabında kayıtlı hareketlerin bakiyesi ile son işlenmiş ekstre bakiyesi yan yana gösterilir; fark varsa uyarı çıkar. İki rakam da backend'den gelir. | Banka hesabı ekranı |
| FNS-D204 | Kasa hareketi (S-25) | Kasa tahsilat/tediye hareketi, kasa bakiyesi ve günlük kasa raporu canlıdan önce yapılır. Hazırlayan ile onaylayan farklı kişidir. Silme yoktur; düzeltme ters kayıtla yapılır. K3. | Kasa (H-2, H-3) |
| FNS-D205 | Ekstrede TL karşılığı (H-7) | FNS-D189'daki bilgi amaçlı TL karşılığı ve para birimi bazında alt özet canlıdan önce yapılır. | Cari ekstre |
| ROL-D60 | Veri kapsamı ve fiyat görme (S-6) | "Kendi kayıtlarım / tüm kayıtlar" veri kapsamı ve "fiyat görme" izni canlıdan önce, sunucu tarafında yapılır; ekran gizlemesi tek güvenlik değildir. Yeni izin adları kod ve rol–yetki taslağında açılır. Hangi rolün hangi kapsamı alacağı ve grant insan kapısıdır, Sinan'ın açık onayını ister. | Satış, satın alma ve finans listeleri ve okumaları |
| ALS-D150 | Talepten sipariş (S-23) | Talep satırı birden çok satın alma siparişine bölünebilir; kalan miktar sunucuda izlenir. | Satın alma talebi, siparişi |
| ALS-D151 | Sipariş detayında ret (S-24) | Satın alma siparişi detayında onaylayana "Onaylarım'da karar ver" bağlantısı gösterilir. Ret Onaylarım'da kalır (KLN-D142, ALS-D144 sürer). | Satın alma siparişi detayı |
| ALS-D152 | Mal kabul alanları (S-27) | Mal kabulde tedarikçi irsaliye no ve tarihi, menşe ve kalite alanları tutulur. Menşe ve kalite değerleri Ayarlar listesinden seçilir. Şema değişikliğidir; K3. | Mal kabul |
| URT-D120 | Üretim emri numarası (S-20) | Üretim emrinin okunur numarası şirket ve yıl bazında seri olarak verilir. Kimlik değişmez; numara ayrı alandır. | Üretim emri listesi ve detayı |
| URT-D121 | Plan–satış bağı (S-21) | Siparişten açılan üretim planı satış satırına bağlanır. Stoka üretimde bağ zorunlu değildir. | Üretim planı, satış siparişi |
| LOJ-D30 | İrsaliye birleştirme (S-9) | Kural şimdi seçilmez; canlıdaki kullanım ölçülür. | Sevkiyat |
| LOJ-D31 | Şoför ve araç bilgisi (S-28) | Sinan: "Hepsi tutulsun". Satış irsaliyesinde plaka, dorse, nakliye firması, şoför adı, şoför telefonu ve şoför TC kimlik no tutulur. Telefon ve TC kimlik no ekranda ve dışa aktarımda mevcut maskeleme kuralıyla (21 Ekim EK-44/SY-08: son 4 hane hariç) gösterilir. Kişisel verinin saklama süresi seçilmedi (`NEEDS-SINAN`); saklama politikası tahminle etkinleştirilmez. Bu yüzden TC kimlik no alanı saklama süresi kararlaşana kadar kodda kapalı kalır; diğer alanlar yazılır. Şema değişikliğidir; K3. | Satış irsaliyesi, lojistik |
| YOL-D142 | e-Belge canlıda (S-4) | Canlıda e-Fatura ve e-İrsaliye entegratör portalından kesilir; ETTN sistemde belgeyle eşlenir. İçeriden kesim İP-23 ile sonraki fazdır. Entegratör seçimi ve dış servis aktivasyonu insan kapısıdır. | Satış faturası, irsaliye |
| YOL-D143 | Dört rapor (S-22) | Canlıdan önce dört rapor yapılır: sevkiyat raporu, para birimi bazında cari bakiye listesi, irsaliye satış/alış/fark raporu ve hazır stok raporu. Hepsi Raporlar menüsünde (KLN-D140), salt okunur, backend hesaplı, Excel'e aktarılabilir (KLN-D152). | Rapor merkezi |
| YOL-D144 | Hazır stok raporu (S-18) | Kartlar: fiziksel, tahsisli, kullanılabilir, bloklu; birimi olan ailelerde adet/metre. Tahsisli vurgulu; sipariş bağlantısı ve Excel. Biten etiketler KLN-D146'ya göre listelenmez. | Rapor merkezi, stok |
| YOL-D145 | Önceden alınmayanlar | Mevcut sistemdeki şu davranışlar alınmaz: ürün kartından doğrudan stok düzeltme, elle ürün kodu, belge kanıtsız transfer+irsaliye, ekranda birim formülü, örtük durum değişikliği, elle kur bülteni, elle net tonaj, paralel serbest fatura, onaysız iki yönlü dış muhasebe aktarımı, kullanıcı başına tek rol ve yalnız ekranda verilen "hepsi" kapsamı. Gerekçe: mimari değişmezler ve mevcut kilitli kararlar. | Bütün ekranlar |

## Sınırlar

- `NEEDS-SINAN` (Issue #1189'a yazılır):
  1. LOJ-D31: şoför TC kimlik no ve telefonunun saklama süresi; kimlik no için ayrı okuma yetkisi gerekip gerekmediği.
  2. ROL-D60: hangi rol "tüm kayıtlar" kapsamını ve "fiyat görme" iznini alır (rol–yetki taslağı).
- Bu dosya hiçbir `OPEN-*`'ı kapatmaz. OPEN-010 (DBS/teminat oranları) ve OPEN-012 açık kalır.
- Para, stok, yetki, şema ve modüller arası sözleşme değiştiren kararlar (SAT-D520, SAT-D523, SAT-D524, FNS-D201,
  FNS-D202, FNS-D204, ROL-D60, ALS-D150, ALS-D152, URT-D120, URT-D121, KLN-D152, KLN-D153, LOJ-D31) K3 kod
  dilimleridir; iki bağımsız exact-head review ister. Bu dosya kodu değiştirmez.
- Bu dosya şunların hiçbirini değiştirmez: kod, test, seed, sözleşme, rol–yetki taslağı, `KARAR_SICILI`,
  `ACIK_KARARLAR`. ROL-D60, KLN-D152 ve KIM-D147 grant vermez.
- AI ile ilgili hiçbir karar içermez; AI canlıda kapalı başlar kuralı bu dosyayla değişmez.
- İnsan kapıları değişmez: deployment, environment, secret, Settings etkinleştirme, grant/rol/Critical, production
  aktivasyonu, `OPEN-*` kapatma ve `.claude/settings.json`.
