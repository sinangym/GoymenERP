# Sinan Kararları — 14 Aralık 2026 (mevcut sistemle ekran karşılaştırması: satır girişi, listeler, stok, finans, satın alma, üretim, lojistik, raporlar; kod kesim takvimi ve birleşik iş listesi)

Bu belge önceki karar dosyalarını silmez; YOL-D140–YOL-D144, SAT-D520–SAT-D525, KIM-D145–KIM-D148,
KLN-D150–KLN-D153, FNS-D200–FNS-D205, ROL-D60, ALS-D150–ALS-D152, URT-D120–URT-D121 ve LOJ-D30–LOJ-D31'i ekler.
Kimlikler açık karar PR'larıyla (#1380 EK6, #1382) çakışmasın diye boşluklu seçildi.

Değiştirilen veya daraltılan önceki hükümler yalnız şunlardır; her biri ilgili karar satırında "Bu karar …" diye
başlayan bir cümleyle de yazılıdır:

- **SAT-D276** (`sales.invoices.export` yalnız muhasebe, muhasebe müdürü, genel müdür ve admin rollerinde): KLN-D152
  liste dışa aktarımını listeyi okuyabilen herkese açar. Rol–yetki taslağının güncellenmesi ve grant insan kapısıdır.
- **KLN-D145** (açık PR #1380; satın alma sipariş listesine tutar sütunu eklenmez): KLN-D150 bu listeye fiyat görme
  iznine bağlı tutar sütununu ekler.
- **KLN-D143** (açık PR #1380; ön sipariş/bağlantı için yeni modül veya sayfa açılmaz, karşılığı talep → teklif →
  sipariş): SAT-D524 bağlantıyı mevcut satış sözleşmesi kaydıyla (SAT-D28) izler ve kalan düşümünü ekler. Yeni modül
  açılmaz; ön sipariş için talep → teklif → sipariş akışı sürer.

Diğer bütün hükümler geçerlidir. Özellikle şunlar aynen sürer: DEC-FIN-008 ve FNS-D3 (DBS kuralları; FNS-D201 yalnız
takibin zamanını öne alır), FNS-D9 (şirket kredi kartı tam takibi), FNS-D6 (her para birimi ayrı defter), FNS-D189
(ekstrede bilgi amaçlı TL karşılığı backend'den), SAT-D72, YOL-D72 ve İP-15 (ilk canlı kullanımdan önce yapılacak
gider/onay işleri), ALS-D39 (alış sevk bildiriminde şoför bilgisi), ALS-D144, KLN-D142, KLN-D146, GOV-D8, GOV-D21 ve
GOV-D25.

**Bağımlılık:** Bu dosya açık PR #1380'deki (EK6) kararlara atıf yapar: KLN-D140–KLN-D146, ALS-D144, FNS-D185–FNS-D190,
SAT-D509–SAT-D513, YOL-D129 ve GOV-D25. Bu dosya #1380 merge edilmeden merge edilmez.

**Kaynak:** Sinan, 14 Aralık 2026, Claude oturumu `session_015Usc2qJqNNq6jssQU5j5zM` (Birleşik prompt oturumu),
AskUserQuestion kartları. Sorular, eski ERP'nin (bundan sonra "mevcut sistem") ekranlarının GöymenERP ekranlarıyla
karşılaştırılmasından çıktı. İlk kartta (29 sorunun toplu kabulü) Sinan "Hepsini kabul" yerine "Tek tek soralım"
dedi; bu yüzden aşağıda yalnız tek tek sorulup cevaplanan konular karardır. Aynı oturumun önceki iki kartı (biten etiketler,
reddedilen siparişin iptali) EK6'da R19/R20 olarak (KLN-D146, ALS-D144) kayıtlıdır ve burada tekrarlanmaz. Karşılaştırma Sinan'ın gönderdiği ekran görüntüleriyle yapıldı. Görüntüler, raporlar ve
gerçek veri depoya konmaz (Issue #1189 md.4). Seçilen seçeneklerin adları aynen aktarılır. Soru metinleri ve seçenek
açıklamaları anlamı korunarak kısaltılmıştır. "(Önerilen)" işaretleri soranındır. Serbest metin cevapları tırnak
içinde aynen yazılır. Depo herkese açık olduğu için kişi, müşteri ve tedarikçi adı, gerçek tutar ve banka hesabı
yazılmaz.

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması (seçilmeyenler) |
|---|---|---|---|
| T1 | 1 Ocak'tan önce bütün kodun bitmesi isteniyor; prova-2 (26–27 Aralık) son provadır ve sonrasında giren kod provada denenmemiş olur. Kod için son giriş tarihi ne olsun? | 24 Aralık, sonra yalnız düzeltme (Önerilen) | Tüm yeni kod 24 Aralık'a kadar tren'de yeşil; Prova-2'de denenir; 28–30 Aralık yalnız Prova-2'den çıkan düzeltmeler. (Seçilmeyenler: "30 Aralık'a kadar yeni kod": Prova-2'den sonra da yeni özellik girebilir; risk: denenmemiş kod canlıya çıkar; "İkisinin arası": K1/K2 (ekran ve okuma) işleri 30 Aralık'a kadar, K3 (para, stok, yetki, migration) işleri 24 Aralık'ta kesilir.) |
| T2 | Birleşik ana liste diğer oturumlar ve reviewer'lar görsün diye depoya (`docs/delivery`) konsun mu? Depo herkese açık. | Depoya koy, [eski ERP'nin] adı geçmesin (Önerilen) | docs/delivery altında yalnız GöymenERP işleri; kaynak 'kullanıcı ekran değerlendirmesi' diye anılır. Seçenek adındaki sistem adı, bu kararın gereği köşeli parantezle değiştirildi; açıklamadaki "kaynak 'kullanıcı ekran değerlendirmesi'" yerine bu dosyada "mevcut sistem" denir. |
| S-1 | Bağlantı (çerçeve sözleşme) nasıl izlensin? Müşteriyle yapılan toplam miktar/fiyat anlaşmasından sipariş ve sevkiyatlar düşsün, "kalan" görünsün mü? | Sözleşme + kalan düşümü (Önerilen) | Mevcut satış sözleşmesi ekranı menüye alınır; sipariş satırı sözleşmeye bağlanır, kalan sunucuda izlenir, 'bağlantı kalan' raporu. (Seçilmeyenler: "Yalnız rapor": Siparişler sözleşmeye etiketlenir, kalan rapordan görülür; düşüm kuralı yok; "Şimdilik yok": Canlı sonrası değerlendirilir.) |
| S-2 | Teklif aşamasında stok ön rezervi (süreli ayırma) istensin mi? | Hayır, rezerv siparişte (Önerilen) | Bugünkü gibi; ihtiyaç canlıda ölçülür. (Seçilmeyenler: "Evet, süreli rezerv": Teklif geçerlilik süresince stok ayrılır (K3, büyük iş).) |
| S-3 | Mikro'ya irsaliye/fatura aktarımı sürecek mi, yoksa GöymenERP muhasebesi tek kaynak mı olacak? | İP-17 gibi: dosya ile aktarım (Önerilen) | GöymenERP fiş üretir, Mikro'ya dosya ile aktarılır, fiş no geri yazılır; dış bağlantı/servis yok. (Seçilmeyenler: "GöymenERP tek kaynak": Mikro'ya aktarım yapılmaz; "Geçiş döneminde ikisi": Belirli bir tarihe kadar paralel.) |
| S-4 | e-Fatura / e-İrsaliye kesimi nereden yapılsın? | Canlıda portal + eşleme (Önerilen) | Bugünkü gibi entegratör portalından kesilir, GöymenERP ETTN ile eşler; içeriden kesim İP-23 ile sonraki faz. (Seçilmeyenler: "İçeriden, canlıdan önce": Entegratör seçimi ve anahtar gerekir (ücretli servis + dış bağlantı, ayrı onay).) |
| S-5 | DBS limit takibi ve şirket kredi kartı takibi gerekli mi? | Canlıdan önce gerekli | 24 Aralık'a sığması zor (K3, yeni tablo ve onay akışı). (Seçilmeyenler: "Canlı sonrası" (önerilen): DEC-FIN-008 şimdilik kalsın; 4 Ocak sonrası ayrı dilim; "Gerek yok": Bankadan takip edilir.) Sorudaki "DEC-FIN-008 DBS'yi kapsam dışı bırakıyor" notu yanlıştı: DEC-FIN-008 DBS'nin risk ve limit etkisini tanımlar; şirket kredi kartı takibi de FNS-D9'da zaten kararlıdır. Cevap bu düzeltmeden etkilenmez. |
| S-6 | Yetkiye iki yeni ayrım eklensin mi: "yalnız kendi kayıtlarım / tüm kayıtlar" kapsamı ve "fiyat görme" izni? (Yeni izin adı ve rol ataması Sinan'ın onayıyla.) | Evet, canlıdan önce | İzin modeli değişikliği (K3), tüm listelere dokunur; risk yüksek. (Seçilmeyenler: "Evet, canlı sonrası" (önerilen): Sunucu tarafında; rol ataması sizde. Canlıda mevcut roller yeterli; "Hayır": Mevcut rol modeli yeterli.) |
| S-7 | Stok listesinde KG yanında adet ve metre sütunları hangi ürünlerde gösterilsin? | Birimi olan ailelerde (Önerilen) | Ailesi adet/metre izleyen ürünlerde; kullanıcı sütun seçiciyle gizleyebilir. (Seçilmeyenler: "Tüm ürünlerde": Boşsa '—'; "Yalnız kullanıcı seçerse": Varsayılan gizli.) |
| S-8 | Excel'e aktarma hangi listelerde olsun? | Tüm listeler serbest | Denetimsiz. (Seçilmeyenler: "İzinli kullanıcı + denetim kaydı" (önerilen): Rapor merkezindeki gibi: her aktarım denetime yazılır, fiyat yetkisiz sütunlar dışarıda; "Yalnız rapor merkezi": Listelerde dışa aktarma olmaz.) |
| S-8b | (Netleştirme) Listeyi görebilen herkes aktarabilecek; arka planda "kim, ne zaman, hangi listeyi aktardı" denetim kaydı tutulsun mu? | Serbest, ama kayıt tutulsun (Önerilen) | Herkes aktarır; denetim kaydı arka planda; fiyat yetkisi olmayanın dosyasında fiyat sütunu olmaz. (Seçilmeyenler: "Serbest, kayıt da yok": Denetim kaydı tutulmaz (mevcut güvenlik kuralını değiştirir).) |
| S-9 | Birden çok irsaliyeyi (aynı cari, henüz onaylanmamış) tek irsaliyede birleştirme kuralı gerekli mi? | Canlıda ölçülsün (Önerilen) | Bugün yükleme talimatı birden çok satırı zaten tek irsaliyede topluyor. (Seçilmeyenler: "Evet, canlıdan önce": K3, yükleme talimatı modeline dokunur.) |
| S-10 | Kur pozisyonu / ikincil kur / cari kur grubu eklensin mi? Mevcut karar FNS-D6: her para birimi ayrı izlenir, çevrilmez. | Serbest metin: "Doğru olan eklenmesi ise eklensin" | Seçimi doğru olana bıraktı; uygulama FNS-D202'dedir. (Seçenekler: "Hayır, FNS-D6 kalsın" (önerilen): TL karşılığı yalnız bilgi amaçlı (H-7) gösterilebilir; "Evet": Kur modeli değişikliği; büyük K3) |
| S-11 | Satış siparişinde satır girerken birim fiyat fiyat listesinden otomatik gelsin mi? (Bugün elle yazılıyor.) | Otomatik gelsin, değişsin (Önerilen) | Geçerli fiyat listesinden gelir, kullanıcı değiştirebilir; değişince 'listeden sapma' rozeti görünür. (Seçilmeyenler: "Otomatik gelsin, değişmesin": Yalnız fiyat revizyonu yetkisi olan değiştirebilir; "Elle kalsın": Bugünkü gibi; liste yalnız revizyonda.) |
| S-12 | Satışçı sipariş/teklif satırında ürün ararken stok miktarını görsün mü? | Kullanılabilir miktarı görsün (Önerilen) | Fiziksel − bloklu − tahsisli; lokasyon ayrıntısı yalnız stok görme yetkisi olana. (Seçilmeyenler: "Tüm ayrıntıyı görsün": Fiziksel, tahsisli, bloklu ve lokasyon herkese; "Görmesin": Satış ekranında stok bilgisi olmasın.) |
| S-13 | Sipariş girerken sağdaki "Cari durumu" paneli (bakiye, kredi limiti, kullanılan risk, çek/senet riski) kimlere görünsün? | Satış temsilcisi ve üstü (Önerilen) | Tutarlar mevcut cari/finans okuma yetkisine bağlı; yetkisize 'Gizli'. (Seçilmeyenler: "Yalnız yönetici ve finans": Satış temsilcisi yalnız 'limit uygun / aşıyor' bilgisini görür; "Panel olmasın": Risk yalnız kayıtlı siparişin detayında kalsın.) |
| S-14 | Satış ya da satın alma satırı girerken aranan ürün yoksa kullanıcı oradan yeni ürün kartı açabilsin mi? | Evet, yalnız taslak (Önerilen) | Yalnız ürün oluşturma yetkisi olana; kart taslak açılır, aktifleştirme mevcut onayla. (Seçilmeyenler: "Hayır": Ürün kartı yalnız Ürünler ekranından açılır.) |
| S-15 | Satır girerken iskonto tutar olarak ve vade farkı en baştan girilebilsin mi? (Bugün girişte yalnız iskonto %.) | Evet, girişte de (Önerilen) | % / tutar anahtarı ve vade farkı satırda; hesap aynı backend hesaplayıcısıyla. (Seçilmeyenler: "Yalnız iskonto tutarı": Vade farkı revizyonda kalsın; "Hayır, bugünkü gibi": Girişte yalnız iskonto %.) |
| S-16 | Satış ve satın alma sipariş listelerine tutar sütunu ve para birimine göre alt toplam eklensin mi? | Evet, fiyat yetkisine bağlı (Önerilen) | Fiyat görme yetkisi olmayana 'Gizli' (bugün fatura listesinde olduğu gibi). (Seçilmeyenler: "Evet, herkese": Listeyi gören herkes tutarı da görür; "Hayır": Tutar yalnız detayda.) |
| S-17 | Stok listesinde ürün bazında toplam satırı hangi kaydı toplasın? | Filtrenin tamamı (Önerilen) | Sunucu, filtreye uyan tüm etiketleri toplar; ekranda kalan sayfa sayısı önemli olmaz. (Seçilmeyenler: "Yalnız ekrana yüklenenler": 'Daha fazla göster' ile yüklendikçe toplam değişir.) |
| S-18 | Yeni "Hazır stok" raporunda hangi özet kartlar olsun? | Fiziksel/tahsisli/kullanılabilir/bloklu (Önerilen) | Dört kart kg ve birimi olan ailelerde adet/metre; tahsisli satırlar vurgulu, siparişe bağlantı, Excel. (Seçilmeyenler: "Yalnız kullanılabilir ve tahsisli": Daha sade.) |
| S-19 | Banka hesabı bakiyesi neye göre gösterilsin? | İkisi yan yana, fark uyarısı (Önerilen) | Kayıtlı hareketlerden bakiye + son işlenmiş ekstre bakiyesi; fark varsa uyarı. (Seçilmeyenler: "Yalnız kayıtlı hareketler": ; "Yalnız ekstre": .) |
| S-20 | Üretim emrine okunur belge numarası verilsin mi, biçimi ne olsun? (Bugün listede teknik kimliğin son 8 karakteri görünüyor.) | Şirket + yıl serisi (Önerilen) | Satış belgelerindeki gibi şirket ve yıl bazlı artan seri, ör. UE-2027-000123. (Seçilmeyenler: "Plan numarasıyla aynı": Emir, planın numarasını taşır.) |
| S-21 | Satış siparişinden açılan üretim planı satış satırına bağlansın mı? | Bağlansın, zorunlu değil (Önerilen) | Siparişten açılınca otomatik bağlanır; stoka üretimde bağlantısız plan da olabilir. (Seçilmeyenler: "Her zaman zorunlu": Stoka üretim de bir siparişe bağlanmak zorunda.) |
| S-22 | Eksik raporlardan hangileri canlıdan önce gelsin? (Çoklu seçim.) | Sevkiyat raporu, Cari bakiye listesi, İrsaliye satış/alış/fark, Hazır stok | Çoklu seçim; dördü de seçildi. |
| S-23 | Satın alma talebi satırları birden çok satın alma siparişine bölünebilsin mi? | Evet, kalan izlenerek (Önerilen) | Talep satırının kalanı görünür; farklı tedarikçilere bölünebilir. (Seçilmeyenler: "Hayır, bir talep bir sipariş": .) |
| S-24 | Satın alma siparişinde ret nerede olsun? (Bugün ret yalnız Onaylarım'da, gerekçeli.) | Detayda bağlantı, ret Onaylarım'da (Önerilen) | Sipariş detayında onaylayana 'Onaylarım'da karar ver' bağlantısı; karar tek yerde. (Seçilmeyenler: "Detayda da ret düğmesi": Aynı komut, detaydan da (gerekçe zorunlu).) |
| S-25 | Kasa hareketi (kasaya tahsilat/tediye, kasa bakiyesi, günlük rapor) ilk sürümde olsun mu? | Evet, dört göz onayıyla (Önerilen) | Tahsilat taslağıyla aynı kural: hazırlayan ≠ onaylayan. (Seçilmeyenler: "Evet, tek kişi kaydetsin": Kasa işlemi onaysız kesinleşir (mevcut finans kuralından farklı); "Canlı sonrası": .) |
| S-26 | Bildirim zili: hangi olay kime bildirim olarak gitsin? | Onay bekleyen/reddedilen → onaylayıcı ve hazırlayan (Önerilen) | Üst sorumluya kopya kullanıcı ayarıyla isteğe bağlı; okundu/okunmadı işareti. (Seçilmeyenler: "Yukarıdaki + üst sorumluya her zaman kopya": ; "Zil canlı sonrası": .) |
| S-27 | Mal kabulde tedarikçi irsaliye no/tarihi, menşe ve kalite bilgisi tutulsun mu? | Evet, üçü de (Önerilen) | İrsaliye eşleşmesi ve izlenebilirlik için; menşe ve kalite Ayarlar'daki listeden seçilir. (Seçilmeyenler: "Yalnız irsaliye no/tarihi": ; "Hayır": .) |
| S-28 | Satış irsaliyesinde şoför ve araç bilgisi tutulsun mu? (Lojistik modülü bugün bilerek tutmuyor; KVKK.) | Serbest metin: "Hepsi tutulsun" | Serbest metin; uygulama LOJ-D31'dedir. (Seçenekler: "Plaka + telefon; kimlik no yok" (önerilen): Araç/dorse plakası, nakliye firması, şoför adı ve telefonu; TC kimlik no tutulmaz; "Kimlik no da, maskeli ve süreli": e-İrsaliye için gerekiyorsa; ekranda maskeli, saklama süresi sonunda silinir; "Hiç tutulmasın": Bugünkü gibi) |
| S-29 | Yeni kalınlık/kalite/kaplama değerini ve ürün ailesi tanımını kim, nasıl ekleyecek? (Bugün yalnız yazılım sürümüyle geliyor.) | Ürün yöneticisi, onaylı (Önerilen) | Ayarlar'da sözlük/aile ekranı; değişiklik sürümlü, ikinci kişi onaylar. (Seçilmeyenler: "Ürün yöneticisi, onaysız": ; "Yazılım sürümüyle kalsın": Canlı sonrası değerlendirilir.) |
| S-29b | Mevcut sistemdeki toplu "slot tamamla" karşılığı olarak stokta toplu "satışa hazır" işareti gerekli mi? | Hayır, sınıflandırma yeter (Önerilen) | Mevcut etiket sınıfı (Standart/2. kalite/Hurda) ve blokaj kullanılır; toplu seçim ortak liste kitiyle gelir. (Seçilmeyenler: "Evet, toplu 'satışa hazır' bayrağı": Yeni durum alanı (K3, migration).) |
| H-7 | Cari ekstrede bilgi amaçlı TL karşılığı sütunu ve alt özet kartı canlıdan önce olsun mu? | Evet (Önerilen) | TCMB kuru ve tarih kuralı backend'de; yalnız bilgi, defter çevrilmez (FNS-D6 korunur). (Seçilmeyenler: "Canlı sonrası": .) |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| YOL-D140 | Kod kesim takvimi (T1) | Canlı öncesi yeni kod 24 Aralık 2026'ya kadar tren dalında yeşil olur; prova-2'de denenir. 28–30 Aralık yalnız prova-2 bulgularının düzeltmesine ayrılır. 19–20 Aralık merge dondurması GOV-D21'e göre sürer; 26–27 Aralık (prova-2) için dondurma bu kararla seçilmez (`NEEDS-SINAN`). K3'te iki bağımsız exact-head review ve insan kapıları aynen sürer; kesim tarihi bir kapıyı atlatma gerekçesi değildir. 24 Aralık'a yetişmeyen ve canlıdan önce zorunlu olmayan iş birleşik listede "canlı sonrası" olarak işaretlenir ve Sinan'a yazılır. Canlıdan önce zorunlu bir iş yetişmezse YOL-D94'teki durdurma kuralları ve `NEEDS-SINAN` uygulanır; sessizce kaydırılmaz. | Bütün şeritler, tren takvimi |
| YOL-D141 | Birleşik iş listesi (T2) | Canlı öncesi birleşik iş listesi `docs/delivery/CANLI_ONCESI_BIRLESIK_IS_LISTESI_v1.md` dosyasında tutulur. Eski ERP'nin adı, ekran görüntüsü ve verisi listeye yazılmaz; "mevcut sistem" denir. | `docs/delivery/` |
| SAT-D520 | Satırda fiyat (S-11) | Birim fiyat fiyat listesinden otomatik gelir; kullanıcı değiştirebilir; listeden sapma rozetle gösterilir. Fiyat ve sapma backend hesaplayıcısından gelir, ekranda hesaplanmaz. Fiyat değiştirme ve onay kuralları değişmez. | Satış teklifi ve siparişi satır girişi |
| SAT-D521 | Ürün aramada stok (S-12) | Satış satırındaki ürün bulucu kullanılabilir miktarı gösterir. Lokasyon ve etiket ayrıntısı mevcut stok okuma yetkisiyle görünür. Rakam mevcut stok okuma portundan gelir. | Ürün bulucu (satış) |
| SAT-D522 | Cari durumu paneli (S-13) | Satır girişindeki cari durumu paneli satış temsilcisi ve üstündeki kullanıcılara görünür. Kodda rol adı yazılmaz: panel, satış siparişi girebilen kullanıcıya açılır; risk ve bakiye tutarları mevcut cari/finans okuma izinlerine bağlıdır, izni olmayana "Gizli" yazar. Yeni izin açılmaz. Uygulama ayrıntısı (geri alınabilir): panelin hangi mevcut izinle açılacağı rol–yetki taslağıyla birlikte gösterilir. | Satır girişi sağ paneli |
| SAT-D523 | İskonto tutarı ve vade farkı (S-15) | İskonto tutarı ve vade farkı satır girişinde de girilir. Hesap mevcut backend hesaplayıcısıyla yapılır. | Satır girişi |
| SAT-D524 | Bağlantı (S-1) | Bağlantı bir satış sözleşmesidir: Satış modülündeki mevcut satış sözleşmesi kaydı (SAT-D28) kullanılır ve ekranlara bağlanır. Sipariş satırı sözleşmeye bağlanır; kalan miktar sunucuda düşer; "bağlantı kalan" raporu olur. Yeni modül açılmaz. Bu karar KLN-D143'ü daraltır: bağlantının karşılığı yalnız talep → teklif → sipariş akışı değil, ayrıca sözleşme ve kalan takibidir. Kalan düşümü stok ve para etkili bir kuraldır; K3. | Satış sözleşmesi, satış siparişi, raporlar |
| SAT-D525 | Teklifte rezerv (S-2) | Teklif stok ayırmaz; rezerv siparişte başlar. Mevcut kural teyit edilir. | Satış teklifi |
| KIM-D145 | Satırdan taslak ürün (S-14) | Satır girişinden yalnız taslak ürün kartı açılabilir; ürün oluşturma yetkisi gerekir. Taslak, mevcut ürün onay akışından geçmeden satılamaz. | Satır girişi, ürün kartı |
| KIM-D146 | Adet/metre sütunları (S-7) | Stok listesinde adet ve metre sütunları yalnız bu birimleri tanımlı ailelerde görünür; sütun seçiciyle gizlenebilir. Dönüşüm backend'dedir. | Stok listesi |
| KIM-D147 | Sözlük ve aile değerleri (S-29) | Ürün sözlüğü ve aile değerlerini ürün yöneticisi Ayarlar'dan ekler. Değişiklik sürümlüdür; ikinci kişi onaylar (hazırlayan ≠ onaylayan). Yeni izin adı gerekirse kod önerir; izin adı ve rol ataması Sinan'ın açık onayıyla etkinleşir. | Ayarlar, ürün kataloğu |
| KIM-D148 | Toplu "satışa hazır" bayrağı (S-29b) | Yeni bayrak açılmaz; mevcut etiket sınıfı ve blokaj yeter. | Stok, ürün |
| KLN-D150 | Sipariş listelerinde tutar sütunu (S-16) | Satış ve satın alma sipariş listelerinde tutar sütunu ve para birimine göre alt toplam, fiyat görme izni (ROL-D60) olana görünür; olmayana "Gizli" yazar. Toplam sunucuda hesaplanır; farklı para birimleri çevrilip toplanmaz. Bu karar KLN-D145'i (satın alma sipariş listesine tutar sütunu eklenmez; aynı gün daha önceki kart) günceller: S-16 aynı listeyi doğrudan sordu ve sonra cevaplandı. KLN-D145'teki toplam kg ve durum rozetleri sürer. | Satış ve satın alma sipariş listeleri |
| KLN-D151 | Stok ürün toplamı (S-17) | Stok listesindeki ürün toplamı sunucuda, filtrenin bütün sonucu üzerinden hesaplanır. | Stok listesi |
| KLN-D152 | Dışa aktarım (S-8, S-8b) | Bütün listelerde "Excel'e aktar" olur. Listeyi okuyabilen kullanıcı dışa aktarabilir; ayrı dışa aktarım izni aranmaz. Her dışa aktarım denetim kaydına yazılır. Fiyat görme izni olmayanın dosyasında fiyat ve tutar sütunu olmaz. Bu karar SAT-D276'daki `sales.invoices.export` rol kısıtını genişletir; bu genişleme `NEEDS-SINAN` 4 ile teyit edilir ve teyide kadar mevcut izin kontrolü kodda kalır. Yeni listelerde dışa aktarım, listenin okuma izniyle açılır; yeni izin adı ve grant gerekmez. Maskesiz hassas alanın (21 Ekim EK-44/SY-08) dışa aktarımı için `platform.export.sensitive` izni aynen sürer. Uygulama ayrıntısı (geri alınabilir): dosya sunucuda üretilir; denetim kaydı kimi, hangi listeyi, hangi filtreyi, kaç satırı ve zamanı yazar. | Bütün listeler, denetim kaydı |
| KLN-D153 | Bildirim zili (S-26) | Onay bekleyen iş onaylayıcıya, reddedilen iş hazırlayana bildirim olarak gider. Üst sorumluya kopya kullanıcı ayarıyla isteğe bağlıdır. Bildirimde okundu işareti vardır. Bildirim yalnız alıcının okuma yetkisi olan belgeyi gösterir. | Üst bar, Onaylarım |
| FNS-D200 | Mikro'ya aktarım (S-3) | Mikro'ya aktarım İP-17'deki gibi dosya ile yapılır ve fiş numarası geri yazılır. Mevcut kararlar (FNS-D136, FNS-D138–FNS-D141) teyit edilir. | İP-17 |
| FNS-D201 | DBS ve şirket kredi kartı (S-5) | DBS limit/boşluk takibi ve şirket kredi kartı takibi canlıdan önce yapılır. DEC-FIN-008 ve FNS-D3 kuralları değişmez; banka ödemesi gelmeden DBS nakit sayılmaz. Kredi kartı takibinin kapsamı FNS-D9'daki tam takiptir (kart, limit, harcama, ekstre, ekstre ödemesi); bu karar yalnız zamanını canlı öncesine alır. Limit değerleri ve OPEN-010 oranları bu kararla seçilmez. K3. | Finans, cari risk |
| FNS-D202 | İkincil kur (S-10) | Sinan: "Doğru olan eklenmesi ise eklensin". Seçim (koordinatör, geri alınabilir, `DELEGE-2026-12-14-01`): FNS-D6 korunur; her para birimi ayrı defterde izlenir ve çevrilip toplanmaz. Mevcut sistemdeki "cari kur grubu"nun GöymenERP karşılığı para birimi bazlı defterdir. İkincil kur ve kur pozisyonu modeli eklenmez. Doğru olan ek, cari ekstrede bilgi amaçlı TL karşılığıdır (FNS-D189, FNS-D205). Seçim Issue #1189'a `DELEGE-2026-12-14-01` satırıyla yazılır; Sinan tek satırla değiştirebilir. Kod değişikliği gerektirmez. | Cari ekstre, finans |
| FNS-D203 | Banka bakiyesi (S-19) | Banka hesabında kayıtlı hareketlerin bakiyesi ile son işlenmiş ekstre bakiyesi yan yana gösterilir; fark varsa uyarı çıkar. İki rakam da backend'den gelir. | Banka hesabı ekranı |
| FNS-D204 | Kasa hareketi (S-25) | Kasa tahsilat/tediye hareketi, kasa bakiyesi ve günlük kasa raporu canlıdan önce yapılır. Hazırlayan ile onaylayan farklı kişidir. Silme yoktur; düzeltme ters kayıtla yapılır. K3. | Kasa (H-2, H-3) |
| FNS-D205 | Ekstrede TL karşılığı (H-7) | FNS-D189'daki bilgi amaçlı TL karşılığı ve para birimi bazında alt özet canlıdan önce yapılır. | Cari ekstre |
| ROL-D60 | Veri kapsamı ve fiyat görme (S-6) | "Kendi kayıtlarım / tüm kayıtlar" veri kapsamı ve "fiyat görme" izni canlıdan önce, sunucu tarafında yapılır; ekran gizlemesi tek güvenlik değildir. S-6 kartının dediği gibi yeni izin adları ve rol ataması Sinan'ın onayıyla yapılır: kod izin adlarını önerir ve rol–yetki taslağına öneri olarak yazar; Sinan onaylamadan grant ve etkinleştirme yoktur. | Satış, satın alma ve finans listeleri ve okumaları |
| ALS-D150 | Talepten sipariş (S-23) | Talep satırı birden çok satın alma siparişine bölünebilir; kalan miktar sunucuda izlenir. | Satın alma talebi, siparişi |
| ALS-D151 | Sipariş detayında ret (S-24) | Satın alma siparişi detayında onaylayana "Onaylarım'da karar ver" bağlantısı gösterilir. Ret Onaylarım'da kalır (KLN-D142, ALS-D144 sürer). | Satın alma siparişi detayı |
| ALS-D152 | Mal kabul alanları (S-27) | Mal kabulde tedarikçi irsaliye no ve tarihi, menşe ve kalite alanları tutulur. Menşe ve kalite değerleri Ayarlar listesinden seçilir. Şema değişikliğidir; K3. | Mal kabul |
| URT-D120 | Üretim emri numarası (S-20) | Üretim emrinin okunur numarası şirket ve yıl bazında seri olarak verilir. Kimlik değişmez; numara ayrı alandır. | Üretim emri listesi ve detayı |
| URT-D121 | Plan–satış bağı (S-21) | Siparişten açılan üretim planı satış satırına bağlanır. Stoka üretimde bağ zorunlu değildir. | Üretim planı, satış siparişi |
| LOJ-D30 | İrsaliye birleştirme (S-9) | Kural şimdi seçilmez; canlıdaki kullanım ölçülür. | Sevkiyat |
| LOJ-D31 | Şoför ve araç bilgisi (S-28) | Sinan: "Hepsi tutulsun". Satış irsaliyesinde plaka, dorse, nakliye firması, şoför adı, şoför telefonu ve şoför TC kimlik no tutulur. Ekranda ve dışa aktarımda TC kimlik no son 4 hane hariç, telefon 21 Ekim EK-44/SY-08 maskeleme kuralıyla gösterilir. Emsal: ALS-D39 alış sevk bildiriminde şoför bilgisini "TC dahil hepsi" ve saklamayı 10 yıl (ticari defter süresi) olarak seçti. Satış irsaliyesinde saklama süresi seçilmedi (`NEEDS-SINAN`; öneri ALS-D39 emsali); saklama politikası tahminle etkinleştirilmez. Bu yüzden TC kimlik no alanı saklama süresi kararlaşana kadar kodda kapalı kalır; diğer alanlar yazılır. Şema değişikliğidir; K3. | Satış irsaliyesi, lojistik |
| YOL-D142 | e-Belge canlıda (S-4) | Canlıda e-Fatura ve e-İrsaliye entegratör portalından kesilir; ETTN sistemde belgeyle eşlenir. İçeriden kesim İP-23 ile sonraki fazdır. Entegratör seçimi ve dış servis aktivasyonu insan kapısıdır. | Satış faturası, irsaliye |
| YOL-D143 | Dört rapor (S-22) | Canlıdan önce dört rapor yapılır: sevkiyat raporu, para birimi bazında cari bakiye listesi, irsaliye satış/alış/fark raporu ve hazır stok raporu. Hepsi Raporlar menüsünde (KLN-D140), salt okunur, backend hesaplı, Excel'e aktarılabilir (KLN-D152). | Rapor merkezi |
| YOL-D144 | Hazır stok raporu (S-18) | Kartlar: fiziksel, tahsisli, kullanılabilir, bloklu; birimi olan ailelerde adet/metre. Tahsisli vurgulu; sipariş bağlantısı ve Excel. Biten etiketler KLN-D146'ya göre listelenmez. | Rapor merkezi, stok |

## Sınırlar

- `NEEDS-SINAN` (Issue #1189'a yazılır):
  1. LOJ-D31: satış irsaliyesinde şoför TC kimlik no ve telefonunun saklama süresi (öneri: ALS-D39 emsali 10 yıl);
     kimlik no için ayrı okuma yetkisi gerekip gerekmediği.
  2. ROL-D60: yeni izin adları ve hangi rolün "tüm kayıtlar" kapsamını ve "fiyat görme" iznini alacağı.
  3. YOL-D140: prova-2 günlerinde (26–27 Aralık) merge dondurması olsun mu?
  4. KLN-D152: SAT-D276'nın satış rollerini dışlayan fatura dışa aktarım hükmü de genişlesin mi (satış faturası
     listesini okuyan satış kullanıcısı da aktarabilsin mi)? Cevaba kadar `sales.invoices.export` kontrolü kodda kalır.
- Bu dosya hiçbir `OPEN-*`'ı kapatmaz. OPEN-010 (DBS/teminat oranları) ve OPEN-012 açık kalır.
- Para, stok, yetki, şema ve modüller arası sözleşme değiştiren kararlar (SAT-D520, SAT-D523, SAT-D524, FNS-D201,
  FNS-D204, FNS-D205, ROL-D60, ALS-D150, ALS-D152, URT-D120, URT-D121, KLN-D150, KLN-D152, KLN-D153,
  KIM-D145, KIM-D147, LOJ-D31) K3 kod
  dilimleridir; iki bağımsız exact-head review ister. Bu dosya kodu değiştirmez.
- Bu dosya şunların hiçbirini değiştirmez: kod, test, seed, sözleşme, rol–yetki taslağı, `KARAR_SICILI`,
  `ACIK_KARARLAR`. ROL-D60, KLN-D152 ve KIM-D147 grant vermez ve izin adı etkinleştirmez.
- Ekran karşılaştırma raporlarındaki "alınmasın" önerileri karar değildir. Bu dosyada karara bağlanan "alınmayanlar"
  yalnız SAT-D525 (teklifte rezerv), LOJ-D30 (irsaliye birleştirme şimdilik yok), FNS-D202 (ikincil kur) ve KIM-D148
  (toplu "satışa hazır" bayrağı) satırlarıdır.
- AI ile ilgili hiçbir karar içermez; AI canlıda kapalı başlar kuralı bu dosyayla değişmez.
- İnsan kapıları değişmez: deployment, environment, secret, Settings etkinleştirme, grant/rol/Critical, production
  aktivasyonu, `OPEN-*` kapatma ve `.claude/settings.json`.
