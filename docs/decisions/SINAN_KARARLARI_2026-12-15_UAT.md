# Sinan Kararları — 15 Aralık 2026 (UAT: şirket ayrımı kartları, kritik kart kümesi, 3 Ocak canlı kontrolü, kodda olmayan ekranlar, Mikro aktarım satırı, UAT-2 kanıtlarının saklanması)

Bu belge önceki karar dosyalarını silmez; YOL-D164–YOL-D169'u ekler. Değiştirilen veya ayrıntılandırılan önceki
hükümler yalnız şunlardır; her biri ilgili karar satırının Karar sütununda "Bu karar …" diye başlayan bir cümleyle de
yazılıdır:

- **YOL-D56** (ilk kullanım ve provalar yalnız pilot şirketle): YOL-D164 yalnız test ortamında UAT şirket ayrımı
  kartları için SENTETIK ikinci şirkete izin verir; canlı tek şirket kalır.
- **YOL-D67** ("kritik AT senaryoları"): YOL-D165 kritik kümeyi tanımlar.
- **YOL-D157** (3 Ocak kritik senaryo kontrolü): YOL-D166 kontrolün canlıda salt okuma olduğunu belirler.
- **YOL-D140** (zorunlu iş yetişmezse sessizce kaydırılmaz): YOL-D167 ve YOL-D168 UAT çıkışında kodda olmayan ekran ve
  Mikro aktarım satırı için yolu belirler.

Diğer bütün hükümler geçerlidir; özellikle YOL-D64 (para ve adette fark toleransı 0, durdurma koşulları), YOL-D66,
YOL-D67'nin öteki kabul ölçütleri (açık P0/P1 yok, mizan–alt defter ve stok farkı 0, süreç sahiplerinin imzası, son
karar Sinan), YOL-D88, YOL-D89 (canlıya SENTETIK veri girmez) ve YOL-D87 (kişi eşlemesi depoya girmez) aynen sürer.

**Kaynak:** Sinan, 15 Aralık 2026, Claude oturumunda kart soruları. Sorular `docs/operations/UAT_SENARYO_KARTLARI_v1.md`
§5'teki altı `NEEDS-SINAN` maddesidir (İP-11). Yanıtlar Issue #1189 yorum 7739558480'de (15:10:02 UTC, yorum saati)
`NEEDS-SINAN + SINAN-CEVAP` olarak kayıtlıdır. Seçilen seçeneklerin adları ve açıklamaları o yorumdaki gibi aynen
aktarılır. Yorum seçilmeyen seçenekleri yalnız adlarıyla kaydetti; açıklamaları kayıtlı olmadığından burada yalnız
adları yazılıdır.

**Kimlik kontrolü:** YOL-D serisinde en yüksek kimlik `origin/main`'de YOL-D128, `origin/claude/tren-12`'de YOL-D144;
açık PR'ların (19) `origin/main`'e göre diff'lerinde `YOL-D1[5-9][0-9]` arandı, yalnız #1439'da YOL-D145–YOL-D163
geçiyor. Bu belge YOL-D164'ten başlar.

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

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| YOL-D164 | UAT'ta şirket ayrımı (#1; YOL-D56'yı test ortamı için ayrıntılandırır) | Bu karar YOL-D56'yı yalnız test ortamındaki UAT için ayrıntılandırır. Test ortamında SENTETIK ikinci şirket açılır; şirket ayrımı kartları (senaryo kartlarındaki SRK kartları) orada koşar. Canlıda tek şirket (pilot şirket) kalır. Uygulama ayrıntısı (geri alınabilir): ikinci şirketin test ortamında açılışı ve kullanıcılara o şirkette rol verilmesi test ortamındaki onaylı rol paketinin (ROL-D30) parçası olarak yapılır; şirket adı SENTETIK ile başlar. | `docs/operations/UAT_SENARYO_KARTLARI_v1.md` SRK kartları, test ortamı kurulumu |
| YOL-D165 | Kritik kabul senaryoları kümesi (#2; YOL-D67'yi uygular) | Bu karar YOL-D67'deki "kritik AT senaryoları"nı tanımlar: senaryo kartlarında "prova-2'de tekrar koşulacak" (P2T = Evet; para, stok, yetki) diye işaretli kartlar kritik kümedir. Süreç sahipleri bu kartları imzalar. | Senaryo kartları §1, §3; kayıt şablonu §6–§7 |
| YOL-D166 | 3 Ocak kritik senaryo kontrolü canlıda (#3; YOL-D157'yi uygular) | Bu karar YOL-D157'deki 3 Ocak kritik senaryo kontrolünün biçimini belirler: canlıda yeni kayıt girilmez; ekranlar, bakiyeler, raporlar ve yetkiler okunarak ve yükleme kontrol edilerek denetlenir. Yazan senaryolar 4 Ocak 2027'de gerçek işle ilk gün izlenir. Uygulama ayrıntısı (geri alınabilir): 3 Ocak'ta okunan ekranların listesi senaryo kartlarındaki kritik kümeden seçilir. | Runbook §9.3 adım 8, kayıt şablonu §1 |
| YOL-D167 | Kodda olmayan ekranlarda UAT çıkışı (#4; YOL-D140 ve YOL-D66'yı uygular) | Bu karar YOL-D140'ı UAT çıkışı için uygular: 30 Aralık 2026'da kodda olmayan ekrana bağlı kart "Engellendi" yazılır ve YOL-D66 geçici istisna kaydına sahibi ve bitiş tarihiyle girer; P0/P1 değilse UAT çıkışını durdurmaz. Para, stok veya yetki kaybına yol açan eksik P1 sayılır (açık P1 çıkışı durdurur, YOL-D67). | Kayıt şablonu §4, §5.1, §7; senaryo kartları §4 |
| YOL-D168 | Mikro aktarım satırı (#5; YOL-D167'yi İP-17'ye uygular) | KAPANIS_PLANI §6'daki "Mikro aktarım satırı" beklenen sonucu İP-17 gelene kadar "Engellendi" yazılır ve geçici istisna kaydına girer. Ocak'ta Mikro'ya elle aktarım yolu kullanılır; İP-17 bitince kart koşulur. | Senaryo kartları MUH-09, ZNC-01; kayıt şablonu §3 |
| YOL-D169 | UAT-2 kanıtları ve bulgu kaydının saklanması (#6) | UAT-2'nin (gerçek veri) kanıtları ve bulgu kaydı depo dışında, proje sorumlusunun yönettiği şirket içi ortak klasörde, ekran görüntüsü ve imzalı tutanaklarla tutulur; eski sistemin salt okunur kaldığı süre (YOL-D154; 2027 sonu) kadar saklanır. Uygulama ayrıntısı (geri alınabilir): UAT-1 (SENTETIK) kanıtları da aynı klasörde tutulur; klasörün adı ve erişim listesi depoya yazılmaz. | Kayıt şablonu (depo kuralı, §3, §5.2) |

## Sınırlar

- Bu dosya yalnız yukarıdaki altı yanıtı kaydeder. UAT belgelerindeki "Uygulama ayrıntısı (geri alınabilir)" işaretli
  noktalar (kontrol eden kişi, özet raporu, kimlik biçimleri, U16–U20 motor sırası, kartın para/stok/yetki sınıflaması)
  karar değildir.
- YOL-D169 yalnız UAT kanıtları ve bulgu kaydı içindir; genel saklama/imha politikası ve 2027 sonrası akıbet
  (YOL-D154'teki arşiv/kapatma kararı) açıktır.
- YOL-D164 canlıda ikinci şirket açmaz; YOL-D56'daki diğer grup şirketlerinin eklenmesi ayrı karardır.
- YOL-D166 canlıda okuma için kişilere ek yetki vermez; 3 Ocak'ta kullanılan yetkiler canlı rol paketindedir (ROL-D30).
- Bu dosya kod, test, seed, sözleşme, rol–yetki taslağı, `KARAR_SICILI` veya `ACIK_KARARLAR` değiştirmez; hiçbir
  `OPEN-*` kapatılmaz (`OPEN-016`, `OPEN-017` açıktır).
- İnsan kapıları değişmez: deployment, environment, secret, Settings etkinleştirme, grant/rol/Critical, production
  aktivasyonu, `OPEN-*` kapatma ve `.claude/settings.json`.
