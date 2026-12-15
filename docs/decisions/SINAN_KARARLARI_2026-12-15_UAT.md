# Sinan Kararları — 15 Aralık 2026 (UAT: şirket ayrımı kartları, kritik kart kümesi, 3 Ocak canlı kontrolü, kodda olmayan ekranlar, Mikro aktarım satırı, UAT-2 kanıtlarının saklanması, iki aşamalı kabul, açık karara bağlı kart, yayında olmayan ekranlar, gün sonu denetim kaydı kontrolü, İP-27 takvimi ve izinleri, taslak cari açma izni, kesin kabulün imzalayanı, test paketinde denetim kaydı okuma izni)

Bu belge önceki karar dosyalarını silmez; YOL-D164–YOL-D180'i ekler. Değiştirilen veya ayrıntılandırılan önceki
hükümler yalnız şunlardır; her biri ilgili karar satırının Karar sütununda "Bu karar …" diye başlayan bir cümleyle de
yazılıdır:

- **YOL-D56** (ilk kullanım ve provalar yalnız pilot şirketle): YOL-D164 yalnız test ortamında UAT şirket ayrımı
  kartları için SENTETIK ikinci şirkete izin verir; canlı tek şirket kalır.
- **YOL-D66** ("kapanmadan prova/kabul tamam sayılmaz"): YOL-D170 kabulü iki aşamaya ayırır. UAT çıkışı ve canlı
  kararı açık geçici istisnayla verilebilir (YOL-D167, YOL-D168); "kesin kabul" bütün istisnalar kapanınca yazılır.
- **YOL-D67** ("kritik AT senaryoları"; "U01–U32 … geçer"): YOL-D165 kritik kümeyi tanımlar. YOL-D167, YOL-D171 ve
  YOL-D172 "Engellendi" yazılıp geçici istisna kaydına giren kartın P0/P1 değilse UAT çıkışını durdurmadığını belirler;
  bu kartlar YOL-D170'e göre kesin kabulden önce koşulur.
- **YOL-D157** (3 Ocak kritik senaryo kontrolü): YOL-D166 kontrolün canlıda salt okuma olduğunu belirler.
- **YOL-D140** (zorunlu iş yetişmezse sessizce kaydırılmaz): YOL-D167 ve YOL-D168 UAT çıkışında kodda olmayan ekran ve
  Mikro aktarım satırı için yolu belirler. YOL-D172 kodda olup sunucuda yayında olmayan ekranlar için yeni iş paketi
  İP-27'yi açar; YOL-D174 açma PR'larının 24 Aralık 2026'ya kadar birleşmesini ve 26–27 Aralık prova-2'de denenmesini
  ister (YOL-D140'taki 24 Aralık kod kesimiyle aynı), 28–30 Aralık yalnız düzeltmeler ve kanıtı geç kalan ekranlar
  içindir; yetişmeyen ekran YOL-D167 yolundan gider.
- **SAT-D192** (cari yönetimi Muhasebe Müdürü + GM) ve rol–yetki taslağındaki `counterparty.parties.create` satırı:
  YOL-D178 taslak cari açmada daha yeni KIM-D63'ün geçerli olduğunu belirler; ALM'ye cari oluşturma izni rol
  taslağına ve S-1a paketine eklenir, aktivasyon MUHM/GM'de kalır.

Diğer bütün hükümler geçerlidir; özellikle YOL-D64 (para ve adette fark toleransı 0, durdurma koşulları), YOL-D66'nın
geçici istisna kaydının içeriği (sahibi, son tarihi, etkilediği kayıt, onaylayanı; süresi dolanın GM'ye uyarısı),
YOL-D67'nin öteki kabul ölçütleri (açık P0/P1 yok, mizan–alt defter ve stok farkı 0, süreç sahiplerinin imzası, son
karar Sinan), YOL-D88 ve YOL-D89 (canlıya SENTETIK veri girmez) aynen sürer. Kişi adları ve kişi–rol eşlemesi depoya
girmez (`SINAN_KARARLARI_2026-12-06_ACILIS_HAZIRLIK_EK1.md` Sınırlar); kişi–nöbet eşlemesi için YOL-D87 sürer.

**Kaynak:** Sinan, 15 Aralık 2026, Claude oturumunda kart soruları; dört tur. İlk tur (#1–#6):
`docs/operations/UAT_SENARYO_KARTLARI_v1.md` §5'teki altı `NEEDS-SINAN` maddesi (İP-11); yanıtlar Issue #1189 yorum
7739558480'de (15:10:02 UTC, yorum saati). İkinci tur (#7–#10): UAT belgelerinin review turu 1'de çıkan dört soru;
yanıtlar Issue #1189 yorum 7739934987'de (15:22:15 UTC, yorum saati; yorumda 1–4 diye numaralıdır). Üçüncü tur
(#11–#14): İP-27'nin (#9) takvimi, izinleri ve iki ekranı; yanıtlar Issue #1189 yorum 7740303026'da (15:33:38 UTC,
yorum saati; yorumda 1–4 diye numaralıdır). Aynı yorum İP-27'nin altı K3 PR ile yürüyeceğini ve sırasını bilgi olarak
yazar (finans → alış faturası → stok maliyeti → fason/plan üstü/üretim → muhasebe kurulum + ters kayıt → ayarlar + cari
bağlama); bu sıra bir soru yanıtı değildir, karar satırı olarak yazılmadı. Dördüncü tur (#15–#17): UAT belgelerinin
review turu 2'de çıkan üç soru; yanıtlar Issue #1189 yorum 7740816424'te (15:50:09 UTC, yorum saati; yorumda 1–3 diye
numaralıdır). Yorum, yanıtların YOL-D178–YOL-D180 olarak bu dosyaya yazılacağını da belirtir. Dört yorum da
`NEEDS-SINAN + SINAN-CEVAP` olarak kayıtlıdır. Seçilen seçeneklerin adları ve açıklamaları yorumlardaki gibi aynen
aktarılır. Yorumlar seçilmeyen seçenekleri yalnız adlarıyla kaydetti; açıklamaları kayıtlı olmadığından burada yalnız
adları yazılıdır.

**Kimlik kontrolü:** YOL-D serisinde en yüksek kimlik `origin/main`'de YOL-D128, `origin/claude/tren-12`'de YOL-D144;
açık PR'ların (19) `origin/main`'e göre diff'lerinde `YOL-D1[5-9][0-9]` arandı, yalnız #1439'da YOL-D145–YOL-D163
geçiyor. Bu belge YOL-D164'ten başlar. İkinci tur için açık PR'ların diff'lerinde `YOL-D1[7-9][0-9]` yeniden arandı
(15 Aralık 2026); hiçbirinde geçmiyor, YOL-D170–YOL-D177 boştur. Dördüncü tur için aynı arama yinelendi (15 Aralık
2026); YOL-D178–YOL-D180 boştur.

**Birleşme sırası bağımlılığı.** YOL-D154 (eski sistemin 2027 sonuna kadar salt okunur kalması) ve YOL-D157 yalnız
PR #1439'dadır; bu belge onlara dayandığı için #1439'dan önce `main`'e girmez.

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması |
|---|---|---|---|
| 1 | UAT'ta şirket ayrımı, pilot tek şirket (YOL-D56) | **Evet, yalnız test ortamında** | "Test ortamında SENTETİK ikinci şirket açılır, şirket ayrımı kartları orada koşar; canlıda tek şirket kalır." (Seçilmeyen: "Hayır, otomatik testler yeter".) |
| 2 | YOL-D67 "kritik kabul senaryoları" kümesi | **Evet, para/stok/yetki kartları** | "Prova-2'de tekrar koşulacak diye işaretli kartlar kritik kümedir; süreç sahipleri bunları imzalar." (Seçilmeyen: "Daha dar: süreç sahibi seçsin".) |
| 3 | 3 Ocak kritik senaryo kontrolü (YOL-D157), canlıda | **Salt okuma + yükleme kontrolü** | "Canlıda yeni kayıt girilmez; ekranlar, bakiyeler, raporlar ve yetkiler okunarak kontrol edilir. Yazan senaryolar 4 Ocak'ta gerçek işle ilk gün izlenir." (Seçilmeyen: "Gerçek küçük işlem + iptal".) |
| 4 | 30 Aralık'ta kodda olmayan ekran açıkları kalırsa UAT çıkışı (YOL-D140) | **Geçici istisna kaydıyla geçer** | "Eksik kart "Engellendi" yazılır, YOL-D66 geçici istisna kaydına sahibi ve bitiş tarihiyle girer; P0/P1 değilse çıkışı durdurmaz. Para/stok/yetki kaybına yol açan eksik P1 sayılır." (Seçilmeyen: "Hepsi bitmeden geçmez".) |
| 5 | KAPANIS §6 "Mikro aktarım satırı" (İP-17 henüz yok) | **"Engellendi" + geçici istisna** | "Kart Engellendi yazılır ve istisna kaydına girer; Ocak'ta Mikro'ya elle aktarım yolu kullanılır, İP-17 bitince kart koşar." (Seçilmeyen: "Çıkış koşulundan çıkar".) |
| 6 | UAT-2 kanıtları ve bulgu kaydı (gerçek veri, repo dışı) | **Şirket içi ortak klasör, 2027 sonuna kadar** | "Proje sorumlusunun yönettiği ortak klasörde, ekran görüntüsü ve imzalı tutanaklarla; eski sistemin salt okunur kaldığı süre (YOL-D154) kadar saklanır." (Seçilmeyenler: "Aynı yer, 10 yıl"; "Sonra karar".) |
| 7 | YOL-D66 ("geçici istisna kapanmadan prova/kabul tamam sayılmaz") ile YOL-D167/D168 (istisna açıkken UAT çıkışı) nasıl bağdaşsın? | **İki aşama (Önerilen)** | "UAT çıkışı ve canlı kararı açık istisnayla verilebilir (D167); 'kesin kabul' bütün istisnalar kapanınca yazılır (D66). İkisi de korunur." (Seçilmeyenler: "D167 D66'yı daraltır"; "D66 geçerli".) |
| 8 | ZNC-08 (U29) açık karar OPEN-016 yüzünden koşulamıyor; UAT'de nasıl işlensin? | **D167 gibi işlensin (Önerilen)** | "Kart 'Engellendi' yazılır ve geçici istisna kaydına girer; OPEN-016 açık kalır, karar ve kod gelince kart koşulur; P0/P1 değilse çıkışı durdurmaz." (Seçilmeyenler: "OPEN-016'yı şimdi soralım"; "UAT kapsamından çıkar".) |
| 9 | Kodda rotası olan ama sunucuda yayında olmayan (staged, ImplementationAvailable=false) ekranlar | **30 Aralık'a kadar aç (Önerilen)** | "Yeni bir İP açılır; her ekran kabul kanıtıyla (gerçek SQL + tarayıcı) normal sunucuda yayına alınır, önce para/stok kartları; yetişmeyen D167'ye göre 'Engellendi' + istisna." (Seçilmeyenler: "Yalnız para/stok olanlar"; "Açılmasın".) |
| 10 | Kartlardaki audit kontrolü (identity.audit.read yalnız SYS'de) | **SYS toplu kontrol (Önerilen)** | "Kartı oynayan kişi audit'e bakmaz; SYS rolündeki kişi gün sonunda o günün koşularının denetim kayıtlarını toplu kontrol eder ve şablona işler. Yeni yetki verilmez." (Seçilmeyenler: "Müdür rollerine izin"; "Audit kontrolü kaldır".) |
| 11 | İP-27: ekranlar ne zamana kadar açılsın? | **24 Aralık, prova-2'de dene (Önerilen)** | "Bütün açma PR'ları 24 Aralık'a kadar birleşir; 26–27 Aralık prova-2 bunları da dener. 28–30 Aralık yalnız düzeltmeler ve kanıtı geç kalan ekranlar için kullanılır." (Seçilmeyenler: "30 Aralık'a kadar serbest"; "Yalnız para/stok 24 Aralık'a".) |
| 12 | İP-27: test ortamında (prova-2/UAT) bu ekranların izinleri nereden gelsin? | **Onaylı rol paketi (Önerilen)** | "İzinler rol taslağına göre S-1a rol paketinde bulunur; sen paketi test ortamı için bir kez onaylarsın (ROL-D30). Taslakta eksik izin çıkarsa ayrıca sorulur." (Seçilmeyen: "Ayrı prova listesi".) Yorumdaki ek: "Grant insan kapısı olarak kalır." |
| 13 | İP-27: ters kayıt onay ekranının okuma servisi eksik | **Eksik servisi yaz (Önerilen)** | "Eksik okuma servisi eklenir ve ekran kendi rotasıyla açılır." (Seçilmeyen: "Onaylarım'a taşı".) |
| 14 | İP-27: belge şablonu ekranlarında izinsiz ortak üst sayfa | **Her iş ayrı sayfa (Önerilen)** | "Hazırla ve yayımla ayrı sayfalar olur; her birini kendi izni açar. İzin ayrımı değişmez." (Seçilmeyen: "Yayımla, hazırla'nın altında".) |
| 15 | KIM-D63 ("satınalmacı yeni cariyi taslak açar; aktivasyon MUHM/GM'de") ile rol taslağı (`counterparty.parties.create` yalnız MUHM ve GM'de, SAT-D192) çelişiyor; hangisi geçerli? | **ALM'ye izin eklensin (Önerilen)** | "KIM-D63 geçerli olur: rol taslağında ALM'ye cari oluşturma izni eklenir ve S-1a paketine girer. Aktivasyon MUHM/GM'de kalır, eksik cari taslakta bekler." (Seçilmeyen: "Yalnız MUHM/GM açar".) Yorumdaki ek: "Grant, Sinan'ın paket onayıyla uygulanır (ROL-D30)." |
| 16 | Kesin kabul kaydını (YOL-D170) kim imzalasın? | **Proje sahibi (Sinan) (Önerilen)** | "Süreç sahipleri kendi alanlarındaki istisnaların kapandığını imzalar; kesin kabulü proje sahibi verir. Bu, YOL-D67'deki 'son karar Sinan' kuralıyla aynıdır." (Seçilmeyenler: "GM"; "Proje sorumlusu + GM".) |
| 17 | `identity.audit.read` (Critical, rol taslağında IK) test ortamı S-1a paketinde SYS'ye verilsin mi (YOL-D173 gün sonu audit kontrolü)? | **Evet, test paketinde (Önerilen)** | "identity.audit.read test ortamı S-1a paketinde SYS'deki kişiye verilir; paketi sen onaylarsın (ROL-D30). Canlı paketi ayrı sorulur." (Seçilmeyenler: "Test + canlı paketinde"; "Verilmesin".) |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| YOL-D164 | UAT'ta şirket ayrımı (#1; YOL-D56'yı test ortamı için ayrıntılandırır) | Bu karar YOL-D56'yı yalnız test ortamındaki UAT için ayrıntılandırır. Test ortamında SENTETIK ikinci şirket açılır; şirket ayrımı kartları (senaryo kartlarındaki SRK kartları) orada koşar. Canlıda tek şirket (pilot şirket) kalır. İlk atama paketi yalnız pilot şirketi kapsadığından (ROL-D39) ikinci şirkette kullanıcılara rol verilmesi ayrı bir paket olarak hazırlanır ve Sinan'ın ayrı paket onayıyla uygulanır (ROL-D30; grant insan kapısıdır, bu karar rol vermez). Uygulama ayrıntısı (geri alınabilir): şirket adı SENTETIK ile başlar. | `docs/operations/UAT_SENARYO_KARTLARI_v1.md` SRK kartları, test ortamı kurulumu |
| YOL-D165 | Kritik kabul senaryoları kümesi (#2; YOL-D67'yi uygular) | Bu karar YOL-D67'deki "kritik AT senaryoları"nı tanımlar: senaryo kartlarında "prova-2'de tekrar koşulacak" (P2T = Evet; para, stok, yetki) diye işaretli kartlar kritik kümedir. Süreç sahipleri bu kartları imzalar. | Senaryo kartları §1, §3; kayıt şablonu §6–§7 |
| YOL-D166 | 3 Ocak kritik senaryo kontrolü canlıda (#3; YOL-D157'yi uygular) | Bu karar YOL-D157'deki 3 Ocak kritik senaryo kontrolünün biçimini belirler: canlıda yeni kayıt girilmez; ekranlar, bakiyeler, raporlar ve yetkiler okunarak ve yükleme kontrol edilerek denetlenir. Yazan senaryolar 4 Ocak 2027'de gerçek işle ilk gün izlenir. Uygulama ayrıntısı (geri alınabilir): 3 Ocak'ta okunan ekranların listesi senaryo kartlarındaki kritik kümeden seçilir. | Runbook §9.3 adım 8, kayıt şablonu §1 |
| YOL-D167 | Kodda olmayan ekranlarda UAT çıkışı (#4; YOL-D140 ve YOL-D66'yı uygular) | Bu karar YOL-D140'ı UAT çıkışı için uygular: 30 Aralık 2026'da kodda olmayan ekrana bağlı kart "Engellendi" yazılır ve YOL-D66 geçici istisna kaydına sahibi ve bitiş tarihiyle girer; P0/P1 değilse UAT çıkışını durdurmaz. Para, stok veya yetki kaybına yol açan eksik P1 sayılır (açık P1 çıkışı durdurur, YOL-D67). | Kayıt şablonu §4, §5.1, §7; senaryo kartları §4 |
| YOL-D168 | Mikro aktarım satırı (#5; YOL-D167'yi İP-17'ye uygular) | KAPANIS_PLANI §6'daki "Mikro aktarım satırı" beklenen sonucu İP-17 gelene kadar "Engellendi" yazılır ve geçici istisna kaydına girer. Ocak'ta Mikro'ya elle aktarım yolu kullanılır; İP-17 bitince kart koşulur. | Senaryo kartları MUH-09, ZNC-01; kayıt şablonu §3 |
| YOL-D169 | UAT-2 kanıtları ve bulgu kaydının saklanması (#6) | UAT-2'nin (gerçek veri) kanıtları ve bulgu kaydı depo dışında, proje sorumlusunun yönettiği şirket içi ortak klasörde, ekran görüntüsü ve imzalı tutanaklarla tutulur; eski sistemin salt okunur kaldığı süre (YOL-D154; 2027 sonu) kadar saklanır. Uygulama ayrıntısı (geri alınabilir): UAT-1 (SENTETIK) kanıtları da aynı klasörde tutulur (saklama süresi bu kararla belirlenmez, Sınırlar); klasörün adı ve erişim listesi depoya yazılmaz. | Kayıt şablonu (depo kuralı, §3, §5.2) |
| YOL-D170 | İki aşamalı kabul (#7; YOL-D66'yı ayrıntılandırır) | Bu karar YOL-D66'daki "kapanmadan prova/kabul tamam sayılmaz" hükmünü iki aşamaya ayırır. UAT çıkışı ve canlı kararı açık geçici istisnayla verilebilir (YOL-D167, YOL-D168). "Kesin kabul" bütün geçici istisnalar kapanınca yazılır (YOL-D66). İki hüküm de korunur. | Kayıt şablonu §4, §6, §7 |
| YOL-D171 | Açık karara bağlı kart: ZNC-08 / U29 (#8; YOL-D167'yi `OPEN-016`'ya bağlı karta uygular) | UAT-ZNC-08 (U29, belirsiz dış gönderim sorgusu) YOL-D167'deki gibi işlenir: kart "Engellendi" yazılır ve geçici istisna kaydına girer; P0/P1 değilse UAT çıkışını durdurmaz. `OPEN-016` açık kalır; karar ve kod gelince kart koşulur. | Senaryo kartları ZNC-08, §4; kayıt şablonu §7 |
| YOL-D172 | Kodda olup sunucuda yayında olmayan ekranlar (#9; yeni iş paketi İP-27; YOL-D140'ı ayrıntılandırır) | Yeni iş paketi **İP-27** açılır: kodda rotası olan ama normal sunucuda yayında olmayan (backend shell kaydında `ImplementationAvailable = false`, "staged") ekranlar 30 Aralık 2026'ya kadar normal sunucuda yayına alınır. Her ekran kabul kanıtıyla (gerçek SQL + tarayıcı) açılır; önce para ve stok kartlarının ekranları açılır. 30 Aralık'a yetişmeyen ekranın kartı YOL-D167'ye göre "Engellendi" yazılır ve geçici istisna kaydına girer. Bu karar hiçbir izni, rolü veya grant'i değiştirmez; ekranın yayına alınması kullanıcıya yetki vermez. Uygulama ayrıntısı (geri alınabilir): ekran listesi senaryo kartları Ek A'dadır (15 Aralık 2026 tren-12 tabanından çıkarıldı). | Senaryo kartları §1, §3.3, §4, Ek A; birleşik iş listesi (İP-27) |
| YOL-D173 | Kartlardaki denetim kaydı (audit) kontrolü (#10) | Kartı oynayan kişi denetim kaydına bakmaz. SYS rolündeki kişi gün sonunda o günün koşularının denetim kayıtlarını toplu kontrol eder ve sonucu kayıt şablonuna işler. Yeni yetki verilmez. | Senaryo kartları N-ORT-4; kayıt şablonu §3, §3.1 |
| YOL-D174 | İP-27 takvimi (#11; YOL-D172'nin son tarihini daraltır) | Bu karar YOL-D172'deki 30 Aralık 2026 son tarihini daraltır: İP-27'nin bütün açma PR'ları 24 Aralık 2026'ya kadar birleşir; 26–27 Aralık prova-2 bu ekranları da dener. 28–30 Aralık yalnız düzeltmeler ve kanıtı geç kalan ekranlar için kullanılır. 30 Aralık'ta hâlâ yayında olmayan ekranın kartı YOL-D172 ve YOL-D167'ye göre "Engellendi" + geçici istisnadır. | Senaryo kartları §1, §4, Ek A; kayıt şablonu §4, §7 |
| YOL-D175 | İP-27 ekranlarının test ortamındaki izinleri (#12; ROL-D30'u uygular) | Test ortamında (prova-2/UAT) bu ekranların izinleri rol–yetki taslağına göre S-1a rol paketinde bulunur; Sinan paketi test ortamı için bir kez onaylar (ROL-D30). Taslakta eksik izin çıkarsa ayrıca sorulur. Grant insan kapısı olarak kalır. | Kayıt şablonu §2 (rol paketi), senaryo kartları Ek A |
| YOL-D176 | Ters kayıt onay ekranı (#13; İP-27) | Ters kayıt öneri onay ekranının eksik okuma servisi (öneriyi kimliğiyle okuyan GET) yazılır; `/muhasebe/ters-kayit-onay/:proposalId` ekranı Onaylarım'a taşınmaz, kendi rotasıyla açılır. | Senaryo kartları MUH-03, Ek A |
| YOL-D177 | Belge şablonu ekranları (#14; İP-27) | Belge şablonu ekranlarında izinsiz ortak üst sayfa kalmaz: hazırla ve yayımla ayrı sayfalar olur; her birini kendi izni açar. İzin ayrımı (hazırla / yayımla) değişmez. | Senaryo kartları Ek A (Ayarlar satırları) |
| YOL-D178 | Taslak cari açma izni (#15; KIM-D63 ile SAT-D192/rol taslağı çelişkisini çözer) | Bu karar taslak cari açmada KIM-D63'ün SAT-D192'ye ve rol–yetki taslağındaki `counterparty.parties.create` satırına (yalnız GM ve MUHM) üstün olduğunu belirler: satınalmacı (ALM) yeni cariyi taslak açar. Rol–yetki taslağında ALM'ye `counterparty.parties.create` izni eklenir ve izin S-1a paketine girer. Aktivasyon MUHM/GM'de kalır; eksik cari taslakta bekler. Grant, Sinan'ın paket onayıyla uygulanır (ROL-D30). Uygulama ayrıntısı (geri alınabilir): rol–yetki taslağının (`ROL_YETKI_TASLAGI_v1.md`/`.csv`) güncellenmesi ayrı bir rol taslağı PR'ıyla yapılır; bu dosyanın PR'ı taslağa dokunmaz. | Rol–yetki taslağı (ayrı PR), S-1a paketi, senaryo kartları RSK-01 |
| YOL-D179 | Kesin kabulün imzalayanı (#16; YOL-D170'i ayrıntılandırır, YOL-D67'yi uygular) | Kesin kabul kaydını proje sahibi (Sinan) imzalar. Süreç sahipleri kendi alanlarındaki geçici istisnaların kapandığını imzalar; kesin kabulü proje sahibi verir. Bu, YOL-D67'deki "son karar Sinan" kuralıyla aynıdır. | Kayıt şablonu §6, §7.2 |
| YOL-D180 | Test paketinde denetim kaydı okuma izni (#17; YOL-D173'ü uygular, ROL-D30) | `identity.audit.read` (Critical; rol taslağında SYS hücresi `IK`) test ortamı S-1a paketinde SYS rolündeki kişiye verilir; paketi Sinan onaylar (ROL-D30). Canlı paketi ayrı sorulur. | Kayıt şablonu §2 (rol paketi), §3.1; senaryo kartları N-ORT-4 |

## Sınırlar

- Bu dosya yalnız yukarıdaki on yedi yanıtı kaydeder. UAT belgelerindeki "Uygulama ayrıntısı (geri alınabilir)" işaretli
  noktalar (kontrol eden kişi, özet raporu, kimlik biçimleri, U16–U20 motor sırası, kartın para/stok/yetki sınıflaması)
  karar değildir.
- YOL-D169 yalnız UAT kanıtları ve bulgu kaydı içindir; genel saklama/imha politikası ve 2027 sonrası akıbet
  (YOL-D154'teki arşiv/kapatma kararı) açıktır.
- YOL-D169 UAT-1 (SENTETIK) kanıtları için saklama süresi belirlemez; UAT-1 kanıtlarının saklama süresi açıktır.
- YOL-D164 canlıda ikinci şirket açmaz; YOL-D56'daki diğer grup şirketlerinin eklenmesi ayrı karardır. YOL-D164
  ROL-D39'u değiştirmez: ilk atama paketinin yalnız pilot şirketi kapsaması sürer; ikinci şirketteki rol ataması ayrı
  paket onayıdır (ROL-D30).
- YOL-D170 kesin kabul kaydının biçimini belirlemez; kayıt şablonundaki satırın biçimi Uygulama ayrıntısıdır.
  İmzalayan YOL-D179 ile karara bağlandı (proje sahibi; süreç sahipleri kendi alanlarındaki istisnaların kapandığını
  imzalar).
- YOL-D171 `OPEN-016`'yı kapatmaz ve U29 için bir politika seçmez; `OPEN-016` açıktır.
- YOL-D172 hiçbir role izin vermez, grant veya Critical değiştirmez; GOV-D21 ve YOL-D140'taki merge dondurma günleri ve
  K3'teki iki bağımsız exact-head review aynen sürer. İP-27'nin birleşik iş listesine ve KAPANIS_PLANI'na eklenmesi bu
  dosyanın dışındadır.
- YOL-D174 GOV-D21 ve YOL-D140'taki merge dondurma günlerini (19–20 ve 26–27 Aralık) değiştirmez; 28–30 Aralık
  penceresi yalnız düzeltme ve kanıtı geç kalan ekran içindir, yeni kapsam açmaz.
- YOL-D175 kimseye izin vermez: rol paketinin test ortamı onayı Sinan'ındır (ROL-D30); taslakta eksik izin çıkarsa
  `NEEDS-SINAN` olarak sorulur, tahminle pakete eklenmez. Canlı grant insan kapısıdır.
- YOL-D176 ve YOL-D177 yeni izin adı açmaz ve izin ayrımını değiştirmez; yalnız ekranın açılma yolunu belirler.
- YOL-D173 SYS'ye yeni izin vermez. SYS'nin denetim kaydı okuma izni (`identity.audit.read`, Critical, taslakta
  `IK`) yalnız test ortamı S-1a paketi için YOL-D180 ile karara bağlandı; grant Sinan'ın paket onayıyla uygulanır
  (ROL-D30). Canlı paketinde bu iznin SYS'ye verilip verilmeyeceği ayrı sorulur; bu dosya canlı paketi için karar
  vermez.
- YOL-D178 izni kendiliğinden vermez: ALM'nin `counterparty.parties.create` izni rol taslağına ayrı bir rol taslağı
  PR'ıyla eklenir ve grant Sinan'ın paket onayıyla uygulanır (ROL-D30). Aktivasyon izni (MUHM/GM) değişmez.
  Taslak cari açmak için ALM'ye başka bir izin (ör. `counterparty.accounts.create`) de gerekiyorsa bu karar onu
  vermez; YOL-D175'e göre `NEEDS-SINAN` olarak ayrıca sorulur.
- YOL-D179 kesin kabulün zamanını ve şartlarını değiştirmez (YOL-D66, YOL-D170).
- YOL-D166 canlıda okuma için kişilere ek yetki vermez; 3 Ocak'ta kullanılan yetkiler canlı rol paketindedir (ROL-D30).
- Bu dosya kod, test, seed, sözleşme, rol–yetki taslağı, `KARAR_SICILI` veya `ACIK_KARARLAR` değiştirmez (YOL-D178'in
  rol taslağı değişikliği ayrı PR'dadır); hiçbir `OPEN-*` kapatılmaz (`OPEN-016`, `OPEN-017` açıktır).
- İnsan kapıları değişmez: deployment, environment, secret, Settings etkinleştirme, grant/rol/Critical, production
  aktivasyonu, `OPEN-*` kapatma ve `.claude/settings.json`.
