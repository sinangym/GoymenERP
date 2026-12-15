# UAT kayıt şablonu v1 (İP-11)

- Tarih: 15 Aralık 2026
- İş paketi: `docs/delivery/KAPANIS_PLANI_v1.md` İP-11 (P34-01, P34-02, P3-2); kullanan iş paketi İP-25 (UAT yürütme).
- Dayandığı kararlar: YOL-D67 (UAT ekibi, kabul ölçütü), YOL-D88 (UAT verisi ve zamanı; YOL-D67'yi değiştirir),
  YOL-D89 (SENTETIK veri), YOL-D66 (geçici istisna kaydı), YOL-D64 ve YOL-D87 (durdurma koşulları, fark toleransı 0),
  YOL-D68 (test/UAT bayrakları), YOL-D90 (test ortamı ayrı, VPN arkasında), ROL-D30, ROL-D35, ROL-D39 (rol paketi,
  süreç sahibi + yedek UAT'ye katılır), YOL-D164–YOL-D180 (`SINAN_KARARLARI_2026-12-15_UAT.md`: ikinci şirket, kritik
  küme, 3 Ocak kontrolü, kodda olmayan ekranlar, Mikro aktarım satırı, kanıtların saklanması, iki aşamalı kabul,
  açık karara bağlı kart, yayında olmayan ekranlar (İP-27) ve takvimi, test ortamı izinleri, gün sonu audit kontrolü,
  taslak cari açma izni, kesin kabulün imzalayanı, test paketinde SYS'nin denetim kaydı okuma izni).
- Senaryo kartları: [`UAT_SENARYO_KARTLARI_v1.md`](UAT_SENARYO_KARTLARI_v1.md).
- Runbook: `docs/operations/CANLI_GECIS_RUNBOOK_v1.md` §9.1 (UAT), §11 (geçici istisna kaydı).

> **Birleşme sırası bağımlılığı.** Runbook (`CANLI_GECIS_RUNBOOK_v1.md`, PR #1439) ve
> `SINAN_KARARLARI_2026-12-15_CANLI_GECIS.md` (YOL-D145–YOL-D163) bu belgenin yazıldığı tabanda henüz yoktur.
> Bu belgedeki runbook bağlantıları o PR `main`'e girince çalışır.

Bu belge karar üretmez. Karar dosyalarında olmayan her nokta **"Uygulama ayrıntısı (geri alınabilir)"** diye
işaretlidir; açık nokta `NEEDS-SINAN` olarak Issue #1189'a yazılır. İlk taslağın altı `NEEDS-SINAN` maddesi
YOL-D164–YOL-D169 ile (Issue #1189 yorum 7739558480), review turu 1'in dört sorusu YOL-D170–YOL-D173 ile (yorum
7739934987), İP-27'nin dört sorusu YOL-D174–YOL-D177 ile (yorum 7740303026), review turu 2'nin üç sorusu
YOL-D178–YOL-D180 ile (yorum 7740816424) yanıtlandı.

**Depo kuralı.** Depo herkese açıktır. Bu şablon **boş** tutulur. Doldurulmuş kayıtlar, kişi adları, kişi–rol
eşlemesi, gerçek belge numaraları, tutarlar ve ekran görüntüleri depoya girmez
(`SINAN_KARARLARI_2026-12-06_ACILIS_HAZIRLIK_EK1.md` Sınırlar; YOL-D89). UAT kanıtları ve
bulgu kaydı, proje sorumlusunun yönettiği şirket içi ortak klasörde ekran görüntüsü ve imzalı tutanaklarla tutulur ve
eski sistemin salt okunur kaldığı süre (YOL-D154; 2027 sonu) kadar saklanır (YOL-D169). UAT-1 kanıtlarının da aynı
klasörde tutulması Uygulama ayrıntısıdır (geri alınabilir); UAT-1 kanıtlarının saklama süresi karara bağlanmadı. Bu belgedeki örnekler **SENTETIK**'tir.
Kişiler yalnız rol adıyla yazılır.

---

## 1. UAT turları

| Tur | Veri | Zaman | Kapsam | Dayanak |
|---|---|---|---|---|
| UAT-1 | Prova-1 verisi (SENTETIK) | 21–25 Aralık 2026 (ilk hafta) ve prova-2'ye kadar | Bütün kartlar | YOL-D88, YOL-D89 |
| UAT-2 | Prova-2 verisi (gerçek döküm) | Prova-2'den sonra, 30 Aralık 2026'ya kadar | "Prova-2 tekrarı = Evet" kartları (para, stok, yetki) = kritik küme | YOL-D88, YOL-D165 |
| UAT-3 | Prova-3 verisi | Yalnız GM prova-3'ü seçerse (28–29 Aralık 2026) | UAT-2 ile aynı küme | YOL-D94 |

Turların takvimini proje sahibi verir (YOL-D67). UAT-3'ün kapsamı **Uygulama ayrıntısı (geri alınabilir)**'dır.

**Şirket ayrımı kartları** test ortamında açılan SENTETIK ikinci şirketle koşar; canlıda tek şirket kalır (YOL-D164).

**3 Ocak 2027 canlı kontrolü** (YOL-D157) bir UAT turu değildir: canlıda yeni kayıt girilmez; ekranlar, bakiyeler,
raporlar ve yetkiler okunarak ve yükleme kontrol edilerek denetlenir. Yazan senaryolar 4 Ocak 2027'de gerçek işle ilk
gün izlenir (YOL-D166). Okunacak ekranların kritik kümeden seçilmesi Uygulama ayrıntısıdır (geri alınabilir).

## 2. Koşu başlığı (her tur × her gün için bir tane)

| Alan | Doldurma kuralı | SENTETIK örnek |
|---|---|---|
| Koşu kimliği | `UAT-<tur>-<GGAA>` (Uygulama ayrıntısı) | UAT-1-2112 |
| Tur | UAT-1 / UAT-2 / UAT-3 (§1) | UAT-1 |
| Tarih | GG.AA.YYYY | 21.12.2026 |
| Ortam | "Test ortamı" (canlıdan ayrı, VPN arkasında; YOL-D90). Adres ve sunucu adı yazılmaz. | Test ortamı |
| Veri seti | Prova-1: SENTETIK set sürümü; prova-2/3: döküm kimliği (depo dışı referans) | SENTETIK set v1 |
| Şirket | Pilot şirket (YOL-D56); şirket ayrımı kartlarında test ortamındaki SENTETIK ikinci şirket (YOL-D164) | Pilot şirket |
| Kod sürümü | Tren dalı adı + head SHA (tam 40 karakter) | `claude/tren-NN` @ `<sha>` |
| Bayraklar | Açık bayrak listesi (YOL-D68); AI bayrakları ayrıca (AI-D81) | Hepsi açık; AI: ajan bayrakları listesi |
| Dış etkiler | e-Belge: test sağlayıcısı veya portal + ETTN eşleme (YOL-D142); e-posta: test kutusu; Mikro aktarımı: **henüz yok** (İP-17) | Test sağlayıcısı / test kutusu / yok |
| Rol paketi | Test ortamına uygulanan S-1a paketinin onay kaydı (ROL-D30, YOL-D175; Issue #1189 yorum no). İP-27 ekranlarının izinleri de bu paketten gelir; taslakta eksik izin çıkarsa ayrıca sorulur, pakete tahminle eklenmez. Test paketinde SYS'deki kişiye `identity.audit.read` (Critical) verilir (§3.1, YOL-D180); ALM'nin taslak cari açma izni (`counterparty.parties.create`) rol taslağına ayrı PR'la eklenince pakete girer (YOL-D178). | #1189 yorum `<no>` |
| Katılımcılar | Yalnız rol kodu + "sahip" / "yedek" (kişi adı depo dışı listede) | MUHM-sahip, MUHM-yedek, FIN-sahip |
| Mutabakat aracı | İP-08 durumu: var / elle (runbook §5) | Elle |
| Koşuyu açan | Proje sorumlusu (rol adı) | Proje sorumlusu |

## 3. Senaryo kaydı (her kart × her koşu için bir satır grubu)

Alanlar KAPANIS_PLANI §6 "Senaryo kartı alanları" ve İP-11 kapsamından (şirket, rol, kaynak kimliği, etki, tarih)
gelir. Kart kimliği ve kartın içeriği `UAT_SENARYO_KARTLARI_v1.md`'dedir; kayıt kartı kopyalamaz, sonucunu yazar.

| Alan | Doldurma kuralı | SENTETIK örnek |
|---|---|---|
| Kart kimliği | `UAT-<ALAN>-NN` | UAT-TAH-01 |
| U / AT eşlemesi | Kartta yazılı U ve AT kimlikleri | U13; AT-058 |
| Koşu kimliği | §2 | UAT-1-2112 |
| Tarih ve saat | GG.AA.YYYY SS:DD | 21.12.2026 10:40 |
| Şirket | Pilot şirket / ikinci şirket | Pilot şirket |
| Rol(ler) | Rol kodu + sahip/yedek; birden çok adımda adım başına | FIN-sahip (kayıt), FINM-yedek (onay) |
| Ön koşul verisi | Kullanılan SENTETIK/döküm kayıtlarının kimlikleri | SENTETIK cari C-0007, açık fatura F-0031 |
| Adımlar | Kartın adım numaraları; sapma varsa ayrıca yazılır | 1–5, sapma yok |
| Beklenen sonuç | Kartın "Beklenen" satırı kopyalanmaz; satırdaki cümleler yazılış sırasıyla B1, B2… diye anılır (Uygulama ayrıntısı, geri alınabilir) | B1–B4 tuttu |
| Gerçekleşen sonuç | Ekranda görülen; beklenenden farkı açıkça | Açık kalem kapandı; banka hareketi bağlandı |
| Etki: stok | kg + adet (+ etiket) değişti mi; hangi lokasyon | Yok |
| Etki: cari / finans | Açık kalem, bakiye, banka/kasa hareketi | Müşteri açık kalemi kapandı |
| Etki: muhasebe | Kaynak fiş / fiş kimliği; Mikro aktarım satırı İP-17 gelene kadar "Engellendi" + geçici istisna (YOL-D168) | Kaynak fiş KF-0102 |
| Etki: audit | Kartı oynayan doldurmaz; "SYS gün sonu kontrolünde" yazılır, sonuç §3.1'den gelir (YOL-D173) | SYS gün sonu kontrolünde |
| Kaynak kimliği | Sistemin verdiği belge/kayıt numarası | TAH-2026-0045 (SENTETIK) |
| Negatif kontroller | Kartın "Negatif" satırı: numaralı değilse cümleler yazılış sırasıyla N1, N2… diye anılır (Uygulama ayrıntısı); ortak kontroller N-ORT-1…6 kendi numarasıyla (N-ORT-4 §3.1'de) | N1 Geçti, N2 Geçti, N-ORT-6 Geçti |
| Sonuç | Geçti / Kaldı / Engellendi / İstisna (§4) | Geçti |
| Bulgu no | §5; birden çoksa virgülle | — |
| Kanıt referansı | Ortak klasördeki dosya adı (ekran görüntüsü, dışa aktarım; YOL-D169). Gerçek veri depoya girmez. | `UAT-1-2112/UAT-TAH-01_1.png` |
| Oynayan imzası | Rol kodu + sahip/yedek; ıslak/elektronik imza depo dışı | FIN-sahip |
| Kontrol eden | Kartı oynayanın dışında bir kişi (Uygulama ayrıntısı) | FINM-yedek |

### 3.1 Gün sonu denetim kaydı kontrolü (SYS)

Kartı oynayan kişi denetim kaydına bakmaz. SYS rolündeki kişi (sahip veya yedek) gün sonunda o günün koşularının
denetim kayıtlarını `/ayarlar/denetim-kaydi`'nde toplu kontrol eder ve sonucu bu tabloya işler; yeni yetki verilmez
(YOL-D173). Bunun için gereken `identity.audit.read` (Critical) test ortamı S-1a paketinde SYS'deki kişiye verilir;
paketi Sinan onaylar (YOL-D180, ROL-D30). Canlı paketi ayrı sorulur. Kontrol N-ORT-4'tür: kritik işlem kullanıcı, rol, önce/sonra ve nedenle görünür. Tablonun biçimi Uygulama
ayrıntısıdır (geri alınabilir).

| Alan | Doldurma kuralı | SENTETIK örnek |
|---|---|---|
| Koşu kimliği / tarih | §2 | UAT-1-2112 / 21.12.2026 |
| Kontrol eden | SYS-sahip / SYS-yedek (rol kodu) | SYS-sahip |
| Kart | Günün koşulan kart kimliği (her kart bir satır) | UAT-TAH-01 |
| Kaynak kimliği | §3'teki kaynak kimliği | TAH-2026-0045 (SENTETIK) |
| Denetim kaydı | Görüldü / Eksik (kullanıcı, rol, önce/sonra, neden) | Görüldü |
| Bulgu no | Eksikse §5 bulgusu; kartın sonucu bulguya göre güncellenir | — |

Denetim kaydında eksik çıkan kartın sonucu "Kaldı" olur ve bulgu açılır (§4, §5). Kartın imzası (§6) o günün SYS
kontrolünden sonra atılır (Uygulama ayrıntısı, geri alınabilir).

## 4. Sonuç değerleri

| Değer | Anlamı | Dayanak |
|---|---|---|
| Geçti | Beklenen sonuçların ve negatif kontrollerin hepsi tuttu | KAPANIS_PLANI §6 |
| Kaldı | En az bir beklenen sonuç veya negatif kontrol tutmadı; bulgu açılır (§5) | KAPANIS_PLANI §6 |
| İstisna | Kaldı, bulgu P2 ve geçici istisna kaydına girdi (sahibi, son tarihi, etkilediği kayıt, onaylayan) | KAPANIS_PLANI §6, YOL-D66 |
| Engellendi | Kart koşulamadı: ekran **henüz yok** (kodda olmayan ekran) veya **yayında değil** (kodda var, sunucuda staged; İP-27), açık karar (`OPEN-016`, ZNC-08), ön koşul verisi yok, ortam/erişim sorunu. İlk üç nedende kart YOL-D66 geçici istisna kaydına sahibi ve bitiş tarihiyle girer. | YOL-D167, YOL-D168, YOL-D171, YOL-D172, YOL-D174; ön koşul/ortam nedeni Uygulama ayrıntısı (geri alınabilir) |

Kodda olmayan ekran, yayında olmayan ekran (İP-27: açma PR'ları 24 Aralık 2026'ya kadar birleşir ve prova-2'de denenir;
28–30 Aralık yalnız düzeltme ve kanıtı geç kalan ekran içindir; YOL-D172, YOL-D174) veya açık karar (ZNC-08, `OPEN-016`
açık kalır; YOL-D171) nedeniyle "Engellendi" kalan kart, geçici istisna kaydındaysa ve eksik P0/P1 değilse UAT
çıkışını durdurmaz; para, stok veya yetki kaybına yol açan eksik P1 sayılır ve çıkışı durdurur (YOL-D167). Mikro
aktarım satırı da böyledir: Ocak'ta Mikro'ya elle aktarım yolu kullanılır, İP-17 bitince kart koşulur (YOL-D168).
Ön koşul veya ortam nedeniyle "Engellendi" kalan kart yeniden koşulur; geçti sayılmaz.

## 5. Bulgu kaydı

### 5.1 Önem dereceleri

Tanımlar KAPANIS_PLANI §6 "Hata yönetimi"nden alınmıştır; durdurma koşulları YOL-D64/YOL-D87'dedir.

| Önem | Tanım | Ne yapılır | Dayanak |
|---|---|---|---|
| P0 | Veri bozulması; para veya stok çift kaydı; yetki ihlali (yetkisiz kişinin kayıt görmesi/yapması, şirket sızıntısı) | Aynı gün düzeltilir, test ortamına yeniden yüklenir, regresyon kartıyla kapanır | KAPANIS_PLANI §6 |
| P1 | İş durduran hata (süreç tamamlanamıyor, onay ilerlemiyor, yanlış tutar/miktar); ayrıca para, stok veya yetki kaybına yol açan kodda olmayan ekran | Aynı gün düzeltilir, yeniden yüklenir, regresyon kartıyla kapanır | KAPANIS_PLANI §6, YOL-D167 |
| P2 | İş durdurmayan, geçici yolu olan hata | Geçici istisna kaydına sahibi ve son tarihiyle girer | KAPANIS_PLANI §6, YOL-D66 |
| P3 | Kozmetik veya iyileştirme | Dalga planına alınır | KAPANIS_PLANI §6, YOL-D63 |

Açıklanamayan para farkı ve kritik yetki ihlali geçişte durdurma koşuludur (YOL-D64, YOL-D87); UAT'de görülürse
P0 açılır ve proje sahibine aynı gün bildirilir. P0/P1 düzeltmesi kod kapılarından geçer (K3'te iki bağımsız
exact-head review; AGENTS.md); prova günlerinde merge yoktur (GOV-D21, YOL-D140).

### 5.2 Bulgu listesi biçimi

Bulgu listesi depo dışında, proje sorumlusunun yönettiği ortak klasörde tutulur ve 2027 sonuna kadar saklanır
(YOL-D169). Kimlik biçimi `UAT-B-NNNN` (Uygulama ayrıntısı).

| Alan | Açıklama | SENTETIK örnek |
|---|---|---|
| Bulgu no | `UAT-B-NNNN` | UAT-B-0007 |
| Açılış tarihi | GG.AA.YYYY | 22.12.2026 |
| Kart / koşu | Kart kimliği + koşu kimliği | UAT-STS-04 / UAT-1-2212 |
| Önem | P0–P3 (§5.1) | P1 |
| Başlık | Tek cümle, ekran ve davranış | Sevk ekranında kısmi sevkten sonra kalan sıfır görünüyor |
| Rol / şirket | Gören rol ve şirket | DEPO-sahip / pilot şirket |
| Etki | Para / stok (kg, adet) / cari / yetki / yalnız görünüm | Stok görünümü |
| Kanıt referansı | Depo dışı dosya adı | `UAT-B-0007_1.png` |
| Sahibi | Düzeltecek taraf (rol adı veya "Claude şeridi") | Claude şeridi |
| Durum | Açık → Düzeltmede → Test ortamında → Regresyon geçti → Kapandı; ya da İstisnaya alındı / Dalga planına alındı | Açık |
| Düzeltme | PR numarası ve head SHA | #NNNN @ `<sha>` |
| Regresyon | Yeniden koşulan kart(lar) ve sonuç | UAT-STS-04 Geçti |
| Geçici istisna no | P2 ise runbook §11 kaydının kimliği | GI-00NN |
| Kapatan | Rol adı (kartı imzalayan süreç sahibi) | SATM-sahip |

Her düzeltme regresyon kartıyla kapanır (KAPANIS_PLANI §6). P0/P1 bulgusu "Kapandı" olmadan ilgili kart imzalanmaz.

### 5.3 Günlük durum toplantısı notu

Her gün 15 dakika (KAPANIS_PLANI §6, runbook §9.1 adım 5). Not depo dışında tutulur.

| Alan | İçerik |
|---|---|
| Tarih / koşu | GG.AA.YYYY / koşu kimliği |
| Koşulan kart sayısı | Geçti / Kaldı / Engellendi / İstisna |
| Açık P0 / P1 | Bulgu numaraları ve sahipleri |
| Yeni P2 | Geçici istisna numaraları |
| Engellenen kartlar | Kart + neden + geçici istisna no (YOL-D167) |
| Mutabakat | Mizan–alt defter farkı; stok (kg, adet, etiket) farkı — "0" veya açıklama |
| Yarın | Koşulacak kartlar |

## 6. İmza tablosu

| İmza | Kim imzalar | Ne zaman | Dayanak |
|---|---|---|---|
| Senaryo kartı | Kartı oynayan süreç sahibi (denetim kaydı SYS gün sonu kontrolünden sonra, §3.1); yedeği de en az bir koşuda oynar. Kritik kümedeki (P2T = Evet) kartları süreç sahipleri imzalar. | Kart "Geçti" veya "İstisna" olduğunda | YOL-D67, YOL-D165, ROL-D35, ROL-D39 |
| Kartın kontrolü | Oynayandan farklı bir kişi | Kart imzasından önce | Uygulama ayrıntısı (geri alınabilir) |
| Alan özeti (süreç bazında) | O alanın süreç sahibi (müdür rolü) | UAT-1 ve UAT-2 sonunda | YOL-D67 |
| Alanın istisnalarının kapanması | O alanın süreç sahibi: kendi alanındaki geçici istisnaların kapandığını imzalar | Kesin kabulden önce, alanın son istisnası kapanınca (§7.2; zamanlama Uygulama ayrıntısı, geri alınabilir) | YOL-D179 |
| Mutabakat sonucu | Mizan–alt defter: MUHM; stok: OPM (değer için MUHM) | UAT-2 sonunda | YOL-D67; rol dağılımı runbook §13 (Uygulama ayrıntısı) |
| Geçici istisna onayı | Kaydın onaylayanı | Kayıt açılırken | YOL-D66 |
| UAT özet raporu | Proje sorumlusu hazırlar | UAT-2 (varsa UAT-3) sonunda | Uygulama ayrıntısı (geri alınabilir) |
| UAT son kararı (UAT çıkışı ve canlı kararı) | Proje sahibi | Özet raporundan sonra; açık geçici istisna olabilir | YOL-D67, YOL-D88, YOL-D170 |
| Kesin kabul | Proje sahibi (Sinan) | Bütün geçici istisnalar kapanınca ve süreç sahipleri kendi alanlarının istisnalarının kapandığını imzalayınca (§7.2) | YOL-D66, YOL-D170, YOL-D179 |

İmza şablonu (depo dışında doldurulur):

Alan → süreç sahibi eşlemesi Uygulama ayrıntısıdır (geri alınabilir); roller `ROL_YETKI_TASLAGI_v1.md` §1'dendir.
Kişi adları depo dışındadır.

| Alan / kart kümesi | Rol | Sahip / yedek | Tarih | Sonuç | İmza |
|---|---|---|---|---|---|
| Satınalma ve mal kabul (UAT-ALS, UAT-MKB) | ALMM | sahip, yedek | | | |
| Satış (UAT-STS) | SATM | sahip, yedek | | | |
| Tahsilat/ödeme, çek/senet, kasa/banka (UAT-TAH, UAT-CEK, UAT-KSB) | FINM | sahip, yedek | | | |
| Stok, üretim ve fason (UAT-STK, UAT-URT) | OPM | sahip, yedek | | | |
| Muhasebe (UAT-MUH) | MUHM | sahip, yedek | | | |
| Cari kart (UAT-RSK-01, -02, -06) | MUHM | sahip, yedek | | | |
| Cari risk, limit, teminat, IBAN (UAT-RSK-03, -04, -05, -07) | FINM | sahip, yedek | | | |
| Onaylarım ve Work (UAT-WRK), Raporlar (UAT-RAP) | GM | sahip | | | |
| Yetki ve şirket ayrımı (UAT-YTK, UAT-SRK) | SYS; son onay GM | sahip, yedek | | | |
| Uçtan uca zincirler (UAT-ZNC) | Bileşen kartların süreç sahipleri | sahip | | | |
| Gün sonu denetim kaydı kontrolü (§3.1) | SYS | sahip / yedek | | | |
| Mutabakat (mizan–alt defter; stok) | MUHM; OPM | sahip | | | |
| UAT son kararı | Proje sahibi | — | | Kabul / Ret | |
| Kesin kabul | Proje sahibi (Sinan; YOL-D179) | — | | Kesin kabul | |

## 7. Çıkış ölçütleri

Kabul iki aşamalıdır (YOL-D170): **UAT çıkışı ve canlı kararı** açık geçici istisnayla verilebilir (§7.1); **kesin
kabul** bütün geçici istisnalar kapanınca yazılır (§7.2, YOL-D66). İkisi de korunur.

### 7.1 UAT çıkışı ve canlı kararı

Hepsi aynı anda sağlanmadan UAT çıkışı verilmez (YOL-D67, YOL-D88; runbook §9.1):

1. U01–U32'ye bağlı bütün kartlar ve kritik küme (P2T = Evet kartları, YOL-D165) "Geçti" ya da "İstisna" — eşleme
   kartlar belgesi §3. Kodda olmayan ekran, yayında olmayan ekran (İP-27) veya açık karar (ZNC-08, `OPEN-016`)
   yüzünden "Engellendi" kalan kart geçici istisna kaydındaysa ve P0/P1 değilse bu maddeyi durdurmaz (YOL-D167,
   YOL-D168, YOL-D171, YOL-D172, YOL-D174). ZNC-06'da (U31) engel İP-09'daki kod eksiğidir ve YOL-D167'ye göre
   işlenir; RPO/RTO hedefi `OPEN-017` açıktır, bu belge hedef seçmez. Ön koşul veya ortam nedeniyle engellenen kart
   yeniden koşulur (§4).
2. Kritik küme prova-2 verisiyle yeniden koşuldu ve geçti (YOL-D88, YOL-D165).
3. Açık P0 ve P1 yok (YOL-D67).
4. Bütün P2'ler ve "Engellendi" + istisna kartları geçici istisna kaydında, sahipli ve tarihli (YOL-D66, YOL-D67).
   Açık istisna UAT çıkışını ve canlı kararını durdurmaz; kesin kabulü durdurur (YOL-D170, §7.2).
5. Mizan–alt defter farkı 0 ve stok mutabakat farkı 0 (YOL-D67; para ve adette tolerans 0, YOL-D64).
6. Her süreç sahibi kendi alanını imzaladı (YOL-D67).
7. Proje sahibi son kararı verdi (YOL-D67).

Geçici istisna kaydına girmemiş "Engellendi" kart varsa 1. madde sağlanmamıştır; sessizce kabul edilmez (YOL-D140,
YOL-D167).

### 7.2 Kesin kabul

"Kesin kabul" ancak şunlar sağlanınca yazılır (YOL-D66, YOL-D170):

1. Geçici istisna kaydındaki bütün kalemler kapandı; istisnaya alınan ve "Engellendi" kalan her kart (İP-17 Mikro
   aktarım satırı, İP-27 ekranları, ZNC-08 `OPEN-016` kararı ve kodu dahil) koşuldu ve "Geçti" oldu.
2. §7.1'deki 3, 5 ve 6. maddeler kesin kabul anında da sağlanıyor (Uygulama ayrıntısı, geri alınabilir).
3. Her süreç sahibi kendi alanındaki geçici istisnaların kapandığını imzaladı (§6; YOL-D179).
4. Proje sahibi (Sinan) kesin kabulü imzaladı (§6; YOL-D179, YOL-D67'deki "son karar Sinan").

Kesin kabul canlı kullanımın başlamasının şartı değildir; canlı kararı §7.1'e göre verilir (YOL-D170).

## 8. Bağlantılar

- Runbook §9.1 UAT, §11 geçici istisna kaydı, §13 iletişim: `docs/operations/CANLI_GECIS_RUNBOOK_v1.md`
- UAT kararları: `docs/decisions/SINAN_KARARLARI_2026-12-15_UAT.md` (YOL-D164–YOL-D180)
- UAT planı: `docs/delivery/KAPANIS_PLANI_v1.md` §6
- U01–U32 durumu: `docs/delivery/GEREKSINIM_IZLENEBILIRLIK_v1.md` (Plan s.32–37 tablosu)
- AT-001…AT-070: `docs/master/GOYMEN_ERP_MASTER_RAPOR_V3.md` §29, `docs/acceptance/ACCEPTANCE_MATRIX.csv`
- Roller: `docs/delivery/ROL_YETKI_TASLAGI_v1.md` §1 (16 rol)
- SENTETIK veri seti: `docs/operations/veri/acilis_sablonlari/SENTETIK_veri_seti_ozeti.md`
