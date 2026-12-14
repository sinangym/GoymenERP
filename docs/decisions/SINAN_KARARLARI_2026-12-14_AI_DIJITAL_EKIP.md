# Sinan Kararları — 14 Aralık 2026 (dış AI veri sınırı, şirket içi AI'ın pasif öğrenimi, sağlayıcı ve canlı açılış, Dijital Ekip ajan yapısı, ilk dalga ajanları, sesli giriş)

Bu belge önceki karar dosyalarını silmez; AI-D78–AI-D85'i ekler. Değiştirilen önceki hükümler yalnız şunlardır; her biri
ilgili karar satırının Karar sütununda "Bu karar …" diye başlayan etken bir cümleyle de yazılıdır:

- **AI-D24** ve **AI-D63** (belge ve e-posta serbest metni yalnız şirket içi modelde okunur; serbest metin okuma açılmaz):
  AI-D78 serbest metnin, kişisel veri şirket içinde çıkarıldıktan sonra dış modelde okunmasına izin verir.
- **AI-D4**, **DEC-AI-004** ve **DEC-AI-009**'un ilgili kısmı ile **AI-D3**'ün sınıf sınırı (fiyat ve finans tutarı dış AI'a yalnız takma adla gider; hassas olmayan veri yalnız Genel ve Şirket içi sınıftır;
  hassas finans verisi varsayılan yerelde kalır; ERP verisi şirket içinde kalır): AI-D78 tutarı, miktarı ve türetilen
  oranı ham değeriyle buluta gidebilir sınıfa alır. Yöneticinin Ayarlar'daki veri türü anahtarları (AI-D4)
  korunur, ama 1 Ocak'ta **açık** gelir; yönetici bir türü kapatabilir (S10).
- **AI-D49**, **AI-D64** ve **AI-D77** (para tutarı ve tutardan türetilen oran buluta gitmez; kişi adı maskeli olsa da
  yerelde kalır; maske yalnız ek emniyettir): AI-D78 tutarı, miktarı ve türetilen oranı buluta gidebilir sınıfa alır;
  kişi adı ve şahıs firması unvanı şirket içinde koda çevrildikten sonra kalan metin dış modele gidebilir (S11). Maskelenmemiş kişi adı ve kişisel veri
  dışarı çıkmaz.
- **AI-D62** (karşılaştırma Şubat 2027'de, AI canlıda kapalı başlar): AI-D80 karşılaştırmayı hemen yapar; AI-D81 AI'ı
  1 Ocak 2027'de bütün kullanıcılara açık başlatır.
- **AI-D22** (uzman ajanlar ve koordinatör, AI-29, ertelenir): AI-D82 ajanları dar biçimde ("tek motor + rol kartı") açar;
  AI-D22'deki diğer ertelemeler (AI-25, AI-28 ve AI-27'nin otonomi artışı) yürürlükte kalır.

Diğer bütün hükümler geçerlidir; özellikle DEC-AI-001…009'un yukarıda sayılmayan kısımları, AI-D3/AI-D4'ün kişisel ve çok
gizli veri hükmü (kişisel ve çok gizli veri dışarı çıkmaz), AI-D5 (sağlayıcı veriyi saklamaz ve eğitimde kullanmaz), AI-D25 (kapalı liste: onay/ret, ödeme,
dönem kapanışı, rol/izin, politika yayımı AI'a açılmaz), AI-D34, AI-D40, AI-D55, AI-D74/AI-D75 (güvenlik boşlukları AI
açılmadan kapatılır) ve AI-D76 (canlıda ayrı AI erişim servisi; ERP dışarıdan erişilebilir olmaz) aynen sürer.

**Kaynak:** Sinan, 14 Aralık 2026, Claude Code oturumu `session_015Usc2n2T3yPYuZUxKYrnSV` ("ERP'de AI sipariş formu
oluşturma"). Önce serbest mesajlar, sonra AskUserQuestion kartları (S1–S8), en son karar dosyası ve görev dağıtımı için
"Evet". Seçilen seçeneklerin adları aynen aktarılır; soru metinleri ve seçenek açıklamaları anlamı korunarak
kısaltılmıştır. "(Önerilen)" işaretleri soranındır. S3 ve S5'te önerilen seçenek seçilmedi; S3'e serbest metin yazıldı.

Issue #1189 SINAN-CEVAP kaydı:
[7708715365](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7708715365) (serbest mesajlar, S1–S9).
S10–S11, iki DOCS review'unun bulguları üzerine "Sinan teslimleri" oturumunda
(`session_015Usc2pjuUUJToLvVbBKCHL`) kartla soruldu; Issue #1189 SINAN-CEVAP kaydı:
[7708897736](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7708897736). İki soruda da önerilen seçenek seçildi. S12 aynı oturumda soruldu: [7709099712](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7709099712).

Sinan'ın serbest mesajlarından (aynen):

> "Dış ai lar hepsinde kullanılabilir olsunki gpu yada kendi modelimiz ilk başta zor öğrenmesin hemen kullanmaya
> başlayabilelim bu bağlamda daha önce söylediğim kapalı kalsın kararlarını güncelleyebilirsin"

> "Kısmını buna gerek kalmadan çözerek geliştirme sürecinin önünü açalım; sadece şirket içi ai olma şartı yok dış ai yi
> kullanalım ama arka tarafta şirket içi ai de bu süreçte pasif olarak öğrenime geçsin, tutar miktar gibi kişisel bilgi
> içermeyen şeylerde ai ye gidebilir, Şubata kalmadan hemen başlayıp bitirelim, avukat görüşünü şimdi başlatmaya gerek
> yok avukat görüşüne gerek kalmadan başlayıp bitirelim, ayrıca soracağın soruları önerili biçimde sor"

("Buna gerek kalmadan" ifadesi, bir önceki cevaptaki "kişisel veri aktarımı olursa KVKK madde 9 için avukat teyidi
yeniden gerekir" cümlesine cevaptır.)

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması (seçilmeyenler) |
|---|---|---|---|
| S1 | Dış AI'a (buluta) giden içerikten ne çıkarılsın? (Şahıs firmasının unvanı kişi adı içerdiği için kişisel veri sayılır.) | Kişisel veri çıkar, gerisi gider (Önerilen) | Kişi adı, telefon, e-posta, TCKN, IBAN ve adres şirket içinde maskelenir; cari unvanları koda çevrilir, eşleştirme şirket içinde yapılır; tutar, miktar, ürün, ölçü ve tarih açık gider; avukat şartı doğmaz; maskenin kaçırdığı durumdaki sorumluluk AI-D64'teki gibi şirkette kalır. (Seçilmeyenler: "Tüzel kişi unvanları da açık gitsin" — yalnız şahıs firması unvanı maskelenir, yanlış sınıflamada kişisel veri dışarı çıkar; "Ham metin hiç gitmesin" — yalnız ayrıştırılmış ürün/miktar/tutar parçaları gider, dağınık metinde başarı düşer.) |
| S2 | Arkada çalışacak şirket içi AI'ın "pasif öğrenimi" nasıl başlasın? (GPU ve şirket içi model yok.) | Şimdi veri biriktir, model sonra (Önerilen) | İnsanın onayladığı sonuçlar (kaydedilen kayıt, düzeltmeler, gelen ham içerik) şirket içinde öğrenme ve deneme setine yazılır; donanım gelince yerel model aynı işi arkada yapar, bulutla karşılaştırılır, yeterince iyi olunca devralabilir; eğitimde bulutun cevapları değil insanın onayladığı kayıtlar kullanılır. (Seçilmeyenler: "Ocak'ta CPU ile küçük model"; "GPU şimdi alınsın".) |
| S3 | Dış AI ne zaman ve hangi sağlayıcıyla başlasın? | **Serbest cevap:** "Hemen başlasın canlı ile kullanalım bence" | (Seçilmeyenler: "Hemen geliştir, 16 Ocak'tan sonra pilot (Önerilen)" — karşılaştırma hemen, 1 Ocak'ta kapalı, destek nöbeti sonrası 2–3 kullanıcıyla pilot; "Karşılaştırma yok, tek sağlayıcı"; "1 Ocak'ta açık başlasın".) |
| S4 | Ajanlar sistemde nasıl kurulsun ve gösterilsin? | Tek motor + adlı rol kartları (Önerilen) | Arkada tek AI; ekranda "Dijital Ekip": her ajanın adı, sorumlu insanı, kuyruğu, yetkisi ve başarı oranı görünür; kullanıcı tek asistan kutusuna yazar, iş doğru ajana gider; ajanlar birbirleriyle serbestçe konuşmaz, adımları ERP sıralar. (Seçilmeyenler: "Tek asistan kişiliği"; "Her birime ayrı ajan".) |
| S5 | AI canlıyla birlikte nasıl kullanılsın? (Kesin şart: AI kapanırsa veya hata verirse ERP normal çalışır, DEC-AI-001.) | 1 Ocak'ta herkese açık | Geçiş günü bütün kullanıcılarda açık olur; prova-2'de AI da denenmiş olmalı. (Seçilmeyenler: "1 Ocak'ta hazır, kapalı; ilk hafta pilot (Önerilen)"; "Prova-2'de denensin, 1 Ocak'ta pilot açık".) |
| S6 | Hangi dış AI sağlayıcısı kullanılsın? (Sözleşme, sıfır saklama onayı ve API anahtarı Sinan'ın işidir.) | İkisi hazır, hızlı karşılaştırma (Önerilen) | Anthropic ve OpenAI aynı sentetik soru setiyle birkaç günde karşılaştırılır; iyi olan ana, diğeri yedek; saklama/eğitim soruları ikisine de hemen gönderilir. (Seçilmeyenler: "Yalnız Anthropic"; "Yalnız OpenAI".) |
| S7 | İlk dalgada hangi ajanlar kurulsun? (çoklu seçim) | Satış Sipariş Asistanı (Önerilen); Satınalma Asistanı (Önerilen); Onay ve takip koordinatörü (Önerilen); Sevkiyat ve tahsilat takipçileri | Dördü de seçildi (bkz. AI-D83). |
| S8 | Sesli giriş ilk dalgada nasıl olsun? | Telefonun klavye mikrofonu (Önerilen) | Kullanıcı telefonun yazdırma özelliğiyle konuşur, ERP yalnız metni alır; ERP'ye ses kodu girmez. (Seçilmeyenler: "ERP'ye ses kaydı, yazıya çevirme bulutta" — ses kişisel veridir, avukat şartı geri gelir; "Ses sonraya kalsın".) |
| S9 | Karar dosyası, aşağıdaki dört koruma şartıyla birlikte hazırlanıp görevler oturumlara gönderilsin mi? (1) prova-2'de AI da denenir; (2) "AI açık" ve "ajan başına" iki bayrak, güvenlik testlerini geçmeyen ajan 1 Ocak'ta açılmaz; (3) AI hata verirse ERP normal formla sürer; (4) sözleşme, sıfır saklama onayı ve anahtarlar 23 Aralık'a kadar Sinan'dan. | **"Evet"** | Dört koruma şartı AI-D81'e girer. |
| S10 | Yöneticinin Ayarlar'daki veri türü anahtarı (AI-D4, DEC-AI-004) ne olsun? | Anahtar kalsın, açık başlasın (Önerilen) | Ayarlar'daki veri türü anahtarları korunur; 1 Ocak'ta açık gelir, tutar ve miktar dış AI'a gider; yönetici gerekirse bir türü (ör. bakiye) kapatabilir. (Seçilmeyenler: "Anahtar kalsın, kapalı başlasın" — her tür yönetici açana kadar gitmez; anahtarın tamamen kalktığı üçüncü seçenek — kartta "Anahtar kalkmasın ama sormasın" adıyla gösterildi, açıklaması "anahtar kalkar, kişisel veri dışındaki her şey her zaman gider" idi.) |
| S11 | Kişi adı geçen içerik, ad maskelendikten sonra dış AI'a gitsin mi? (AI-D49, AI-D64) | Evet, maskeleyip gönder (Önerilen) | Kişi adı ve şahıs firması unvanı şirket içinde koda çevrilir, içeriğin geri kalanı gider; eski "kişi adı maskeli olsa da gitmez" kuralı kalkar. (Seçilmeyen: "Hayır, kişi adı geçen kayıt gitmesin".) |
| S12 | Satış marjı ve müşteri/tedarikçi sözleşme fiyatları (AI-D4'te eşleme bekleyen kalemler) dış AI'a gitsin mi? | Gitsin, anahtarla kapatılabilsin (Önerilen) | Marj (oran ve tutar) ve sözleşme fiyatları diğer tutarlar gibi gider; sağlayıcıyla sıfır saklama şartı geçerlidir; yönetici bu türleri Ayarlar'dan kapatabilir. (Seçilmeyenler: "Gitsin ama kapalı başlasın"; "Hiç gitmesin".) |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| AI-D78 | Dış AI veri sınırı (S1, S10, S11, S12; serbest mesaj) | Dış AI'a **kişisel veri gitmez**: kişi adı, telefon, e-posta, TCKN, IBAN, adres ve şahıs firması unvanı gönderimden önce **şirket içinde** maskelenir. Cari ve tedarikçi unvanları (tüzel kişi dahil) koda çevrilir (ör. `CARI-17`); eşleştirme ve geri çözme yalnız şirket içinde yapılır, eşleme dışarı çıkmaz. **Tutar, miktar, ürün, ölçü, tarih ve tutardan türetilen oran açık gidebilir.** Bu sınırla belge, e-posta, yapıştırılan mesaj (WhatsApp, Excel, PDF metni) ve görüntü içeriği dış modelde okunabilir. Kişisel veri dışarı çıkmadığı için KVKK madde 9 avukat teyidi aranmaz; maskenin kaçırdığı durumdaki sorumluluk şirkette kalır. Denetim fail-closed'dur: emin olunamazsa ilgili parça gönderilmez. Bu karar AI-D3'ün hassas olmayan veri sınıfını tutar, miktar ve türetilen oran için genişletir. Bu karar AI-D24 ve AI-D63'ün serbest metnin yalnız şirket içi modelde okunması kuralını günceller. Bu karar AI-D4'ün tutar için takma ad şartını günceller: tutar, miktar ve türetilen oran ham değeriyle gidebilir. Bu karar DEC-AI-004'ün "hassas finans verisi varsayılan yerelde" kuralını ve DEC-AI-009'un "ERP verisi şirket içinde kalır" kuralını bu sınırdaki veri için günceller. Bu karar AI-D49 ve AI-D64'ün "para tutarı buluta gitmez" kuralını günceller. Bu karar AI-D49'un "kişi adı maskeli olsa da yerelde kalır" kuralını ve AI-D64'ün "maske yalnız ek emniyettir" kuralını günceller: kişi adı şirket içinde maskelendikten sonra kalan metin dış modele gidebilir. Bu karar AI-D77'nin tutardan türetilen oran kuralını günceller. Bu karar AI-D4'ün veri türü izninin varsayılan kapalı kuralını günceller: Ayarlar'daki veri türü anahtarları korunur ve 1 Ocak'ta açık gelir; yönetici bir türü kapatabilir (S10). Cari kimliği koda çevrilerek gider; IBAN S1 listesindeki kişisel veri olarak maskelenir. Bu karar AI-D4'ün marj ve sözleşme kalemlerinin eşleme şartını günceller: satış marjı (oran ve tutar) ile müşteri/tedarikçi sözleşme fiyatları diğer tutarlar gibi gider, yönetici bu türleri Ayarlar'dan kapatabilir; sağlayıcının sıfır saklama şartı (AI-D5) geçerlidir (S12). Maskelenmemiş kişi adı ve kişisel veri dışarı çıkmaz; AI-D3/AI-D4'ün kişisel ve çok gizli veri hükmü ve AI-D5 aynen sürer. Uygulama ayrıntısı (geri alınabilir; hepsi daraltıcı yönde): maskeleme kuralları ve kişi adı sözlüğü (cari yetkilileri, kullanıcılar, personel); kişiye ait VKN'nin de maskelenmesi; birimin açık gidebilen alanlara katılması; ad↔kod eşlemesinin kayda yazılmaması; görüntü/fotoğrafın gönderilmeden önce aynı kişisel veri denetiminden geçmesi ve denetlenemeyen görüntünün gönderilmemesi. | AI ağ geçidi, dış çıkış denetimi (AI-T2…AI-T5), belgeden taslak, sohbet paneli |
| AI-D79 | Şirket içi AI'ın pasif öğrenimi (S2; serbest mesaj) | Şimdilik GPU ve şirket içi model kurulmaz (AI-D63'ün donanım hükmü sürer). İnsanın onayladığı sonuçlar — kaydedilen kayıt, kullanıcının alan bazındaki düzeltmeleri ve kaynak içerik — şirket içinde **öğrenme ve deneme setine** yazılır. Eğitimde dış modelin cevapları değil, insanın onayladığı kayıtlar kullanılır. Donanım geldiğinde yerel model aynı işi arkada sessizce yapar, sonuçları dış modelle karşılaştırılır; devralması ayrı karardır. Set şirket içinde kalır, dışarı gönderilmez; kaynak içeriğin saklanması AI-D40'a uyar. Set her kayıtta CompanyId taşır; bir şirketin kaydı başka şirketin işinde kullanılmaz (AGENTS.md CompanyId kuralı). | AI öğrenme ve deneme seti, değerlendirme seti |
| AI-D80 | Sağlayıcı ve karşılaştırma (S3, S6) | Anthropic ve OpenAI ikisi de bağlanır. Karşılaştırma Şubat 2027'yi beklemeden **hemen**, sentetik soru setiyle yapılır; iyi sonuç veren ana sağlayıcı, diğeri yedek olur. Uygulama ayrıntısı (geri alınabilir): karşılaştırma test ortamında koşar. Saklama ve eğitim soruları iki sağlayıcıya da hemen gönderilir. Bu karar AI-D62'nin karşılaştırma zamanını günceller. Sağlayıcı sözleşmesi, sıfır saklama onayı ve API anahtarı Sinan'dadır; AI-D5 kanıtı olmadan sağlayıcı açılmaz. | AI ağ geçidi, dış sağlayıcı adaptörleri, değerlendirme seti |
| AI-D81 | Canlı açılış (S3, S5, S9) | AI **1 Ocak 2027'de bütün kullanıcılara açık** başlar. Dört koruma şartı: (1) 26–27 Aralık prova-2'de AI da denenir; (2) iki bayrak vardır: "AI açık" ve her ajan için ayrı bayrak; AI-D74/AI-D75 güvenlik testlerini geçmeyen ajan, kodu hazır olsa da 1 Ocak'ta açılmaz, hazır olanlar herkese açık başlar; (3) AI kapanırsa veya hata verirse ERP normal formla çalışmaya devam eder (DEC-AI-001); (4) iki sağlayıcının sözleşmesi, sıfır saklama onayı ve anahtarları 23 Aralık 2026'ya kadar Sinan tarafından sağlanır, sağlanmazsa AI açılmaz. Bu karar AI-D62'nin "AI canlıda kapalı başlar" kuralını günceller. "Bütün kullanıcılara açık", `ai.panel.use` grant'ı ve ajan başına yetki insan tarafından verildikten sonra geçerlidir; hangi rollere verileceği `NEEDS-SINAN` (b)'dedir. Canlıda bayrağı açmak, AI-D76 erişim servisinin kurulumu ve grant'lar insan kapısıdır (Sinan); 19–20 Aralık merge dondurması (GOV-D21) sürer. | AI ayarları, ajan bayrakları, prova-2 planı, canlıya geçiş |
| AI-D82 | Dijital Ekip ajan yapısı (S4) | Ajanlar **tek motor + adlı rol kartları** olarak kurulur: tek ağ geçidi, tek bilgi tabanı, tek araç kataloğu, tek denetim kaydı. Her rol kartında ad, sorumlu insan (rol), tetikleyici, izinli araçlar, otonomi seviyesi ve sürüm bulunur. Kullanıcı her ekrandaki tek asistan kutusuna yazar, iş doğru ajana yönlendirilir; "Dijital Ekip" ekranında ajanların kuyruğu, yaptığı işler ve kabul oranı görünür. Ajanlar birbirleriyle serbestçe konuşmaz; adımları ERP'nin olayları ve durumları sıralar. Ajanın hazırladığı her iş denetimde ajan kimliğiyle ve onu kaydeden/onaylayan insanla birlikte görünür. Ajan onaylamaz; AI-D25 kapalı listesi, AI-D34 ve hazırlayan≠onaylayan kuralları aynen sürer. Bu karar AI-D22'nin AI-29 ertelemesini bu dar biçim için günceller. Bilgi grafiği (AI-28), tarif kütüphanesi (AI-25) ve otonomi artışı (AI-27'nin ikinci yarısı) ertelemesi AI-D22'deki gibi sürer; ilk dalgada rol kartındaki otonomi seviyesi yalnız taslak, öneri, görev ve bildirimdir. | AI ajan sicili, Work iş kutusu, Dijital Ekip ekranı, denetim |
| AI-D83 | İlk dalga ajanları (S7) | İlk dalgada: (1) **Satış Sipariş Asistanı** — WhatsApp/e-posta metni, Excel, PDF ve fotoğraftan satış siparişi taslağı, eksik bilgi için en fazla birkaç kısa ve seçmeli soru; (2) **Satınalma Asistanı** — talep ve alış siparişi taslağı, tedarikçi teyidi eşleştirme, geciken teslim takibi; (3) **Onay ve takip koordinatörü** — onay kartında özet ve risk işareti, geciken onay/iş hatırlatması, sabah özeti; (4) **Sevkiyat ve tahsilat takipçileri** — yükleme talimatı/irsaliye taslağı, vadesi gelen alacak takibi, hatırlatma e-postası taslağı. Ajanlar yalnız taslak, öneri, görev ve bildirim üretir; kaydı kullanıcı yapar, onayı yetkili insan verir. Fiyat, iskonto ve marj hesabı backend hesaplayıcısındadır. Dışarı e-posta gönderimi AI-D55'e göre somut insan onayıyla yapılır; e-posta hesabının bağlanması insan kapısıdır, hesap bağlanana kadar takipçiler yalnız taslak üretir. | Satış, Satınalma, Lojistik, Finans, Work |
| AI-D84 | Sesli giriş (S8) | İlk dalgada ERP ses almaz; kullanıcı telefonun klavye yazdırma (dikte) özelliğiyle konuşur, ERP yalnız metni alır. Telefonun dikte özelliğinin sesi nerede işlediği cihaza bağlıdır; personel yapay zekâ kullanım politikasına not düşülür. ERP içinde ses kaydı ve yerel yazıya çevirme, şirket içi model geldiğinde ayrı kararla eklenir. | Asistan kutusu, personel AI politikası taslağı |
| AI-D85 | Takvim (serbest mesaj; S3, S9) | AI işleri Şubat'ı beklemeden hemen başlar ve 1 Ocak hedefiyle yürür. Kodlar ayrı dallarda ve bayrak kapalı yazılır, canlıya geçiş yoluna (açılış, devir, prova) dokunmaz; tren ve review kapıları (GOV-D8/D9, K3'te iki bağımsız exact-head review) aynen sürer. Bir ajan 1 Ocak'a yetişmezse AI-D81 (2) gereği o ajan sonradan açılır; canlıya geçiş AI'ı beklemez. | Yol haritası, AI dilimleri |

## Sınırlar

- `NEEDS-SINAN`: (a) Yeni ekran/uç nokta eklendiğinde AI bilgisinin (araç kataloğu, sürüm notu) de güncellenmesini isteyen PR
  kuralı ve sürüm notu testinin CI'a alınması (önerildi, cevaplanmadı); (b) ajanların hangi rollere açılacağı ve ajan
  başına grant (insan kapısı); (c) yerel modelin işi devralma ölçütü; (d) öğrenme setindeki kaynak içeriğin AI-D40 dışında
  ayrı saklama süresi gerekip gerekmediği. (e) marj ve sözleşme fiyatı sorusu S12 ile cevaplandı (AI-D78).
- Takip işi: karar indeksindeki bulut uygunluk etiketi (`cloud_eligibility_basis`) hâlâ AI-D49 kuralına dayanır;
  AI-D78'e göre güncellenmesi ayrı bir PR'dır.
- Kişisel verinin dışarı gönderilmesi bu kararla açılmaz. İleride kişisel veri gönderilmek istenirse KVKK madde 9 hukuk
  teyidi yeniden gerekir (AI-D64 uygulama notu).
- Bu dosya kod, test, seed, sözleşme, rol–yetki taslağı, `KARAR_SICILI` veya `ACIK_KARARLAR` değiştirmez; OPEN-014 ve
  OPEN-020 kapanmaz.
- İnsan kapıları değişmez: deployment, environment, secret (sağlayıcı anahtarları dahil), Settings etkinleştirme,
  grant/rol/Critical, production aktivasyonu (AI bayraklarını canlıda açmak ve AI-D76 erişim servisinin kurulumu dahil),
  `OPEN-*` kapatma ve `.claude/settings.json`.
