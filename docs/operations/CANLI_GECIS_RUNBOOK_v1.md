# Canlıya Geçiş Runbook'u v1 (İP-10)

- Tarih: 15 Aralık 2026
- İş paketi: `docs/delivery/KAPANIS_PLANI_v1.md` İP-10 (P33-02, P33-06, P33-11, P2-3)
- Dayandığı kararlar: YOL-D56, YOL-D64, YOL-D66; ayrıca YOL-D58, YOL-D67, YOL-D87, YOL-D88, YOL-D89, YOL-D94,
  YOL-D140, GOV-D21, YOL-D145–YOL-D163 (`docs/decisions/SINAN_KARARLARI_2026-12-15_CANLI_GECIS.md`) ve bu
  belgede adı geçen diğer kararlar.
- İlgili belgeler: `docs/operations/CANLI_ORTAM_KURULUM_REHBERI_v1.md`,
  `docs/operations/YEDEK_GERI_YUKLEME_RUNBOOK_v1.md`, `docs/operations/veri/acilis_sablonlari/README.md`,
  `docs/migration/CUTOVER_RUNBOOK.md`, `docs/delivery/CANLI_ONCESI_BIRLESIK_IS_LISTESI_v1.md` §1.

> **Birleşme sırası bağımlılığı.** YOL-D140, YOL-D141, YOL-D142, AI-D81 ve
> `docs/delivery/CANLI_ONCESI_BIRLESIK_IS_LISTESI_v1.md` şu an yalnız `claude/tren-12` dalındadır (PR #1438).
> Bu belge onlara dayanır. Bu belgenin PR'ı (#1439), #1438 `main`'e girmeden merge edilmez.

Bu belge karar üretmez. Karar dosyalarında olmayan her nokta ya "Uygulama ayrıntısı (geri alınabilir)" diye
işaretlidir ya da `NEEDS-SINAN` olarak Issue #1189'a yazılır (§15). Çelişkide karar dosyası geçerlidir.

Bu runbook için sorulan `NEEDS-SINAN` listesi Issue #1189 yorum 7737784337'dedir. Yanıtlar yedi turda geldi,
`SINAN_KARARLARI_2026-12-15_CANLI_GECIS.md` dosyasına YOL-D145–YOL-D163 olarak yazıldı ve ilgili bölümlere
işlendi. Madde numaraları ("md.") o listedeki numaralardır.

| Tur | SINAN-CEVAP yorumu | Kararlar |
|---|---|---|
| 1 | 7737898818 (md. 1 saat kısmı, 2, 3, 8) | YOL-D145–YOL-D148 |
| 2 | 7737949198 (md. 4, 5, 7, 10) | YOL-D149–YOL-D152 |
| 3 | 7737992822 (e-Belge geri dönüşü, CUTOVER_RUNBOOK md. 9, md. 9, 11) | YOL-D153–YOL-D156 |
| 4 | 7738382321 (md. 1 saat planı, 6, 12) | YOL-D157–YOL-D159 |
| 5 | 7738791330 (prova-3 başarısızlığında Şubat planı) | YOL-D160 |
| 6 | 7738925498 (tur 4 review: stok kg kapısı; prova-2 sonrası erteleme) | YOL-D161–YOL-D162 |
| 7 | 7739069018 (tur 5 review: stok adet ve etiket mutabakatı) | YOL-D163 |

Depo herkese açıktır. Bu belgede firma adı, tutar, adres veya parola yoktur. Kişi adı yalnız karar kaynağı
gösteriminde (`SINAN-CEVAP`, `NEEDS-SINAN`) geçer. Kişi–rol ve kişi–nöbet eşlemesi depoya girmez (YOL-D87); depo
dışındaki listede tutulur. Eski uygulamaya "mevcut sistem" denir (YOL-D141).

Kodda henüz olmayan özellikler adımlarda **"Henüz yok"** diye işaretlidir; elle yapılacak yol yanında yazılıdır ve
hepsi §14'teki açık listesindedir.

---

## 1. Kapsam ve takvim

İlk canlı kullanım ve provalar yalnız pilot şirketle yapılır. Diğer grup şirketleri, pilot şirketin işletme
kabulü tamamlanınca aynı runbook'la eklenir (YOL-D56).

| Tarih | Aşama | Dayanak |
|---|---|---|
| 19–20 Aralık 2026 | Prova-1 (SENTETIK veri, teknik prova). Merge yok. | YOL-D87, YOL-D89, GOV-D21 |
| 21–24 Aralık 2026 | Eşleme düzeltmesi; 24 Aralık'ta bütün yeni kod tren dalında yeşil | YOL-D140 |
| 21–30 Aralık 2026 | UAT (önce prova-1 verisiyle) | YOL-D88 |
| En geç 23 Aralık 2026 | Gerçek Mikro dökümleri gelir | YOL-D89 |
| 26–27 Aralık 2026 | Prova-2 (gerçek döküm, Mikro mutabakatı). Merge yok. | YOL-D87, YOL-D94, YOL-D140 |
| 27 Aralık 2026'dan sonra | Yeni cari/ürün kartı açma dondurulur; zorunlu kartlar istisna listesine | YOL-D149 |
| 28–29 Aralık 2026 | Gerekirse düzeltilmiş prova-3 (GM seçer) | YOL-D94 |
| 28–30 Aralık 2026 | Yalnız prova-2 bulgularının düzeltmesi | YOL-D140 |
| 30 Aralık 2026 | Yedek geçici istisnasının son tarihi | YOL-D90, YOL-D97 |
| 31 Aralık 2026, 18:00 | Mevcut sistemde ve Mikro'da 2026 kayıt girişi durur | YOL-D147 |
| 31 Aralık akşamı – 3 Ocak 2027 | Geçiş (cutover); açılış bakiyeleri 31.12.2026 itibarıyla | YOL-D87 |
| 31 Aralık 2026, 18:00–22:00 | Final döküm | YOL-D157 |
| 1 Ocak 2027 sabah | Açılış stok sayımı (depo ekibi; muhasebeden bir imzacı) | YOL-D148, YOL-D157 |
| 1 Ocak 2027 öğleden sonra | Kart ve bakiye yüklemesi | YOL-D157 |
| 2 Ocak 2027 | Mutabakat ve farkların kapatılması | YOL-D157 |
| 3 Ocak 2027 | Kritik senaryo kontrolü | YOL-D157 |
| 3 Ocak 2027, 18:00 | "Devam/dur" kararı: Genel Müdür | YOL-D87, YOL-D157 |
| 4 Ocak 2027 | ERP günlük kullanıma girer | YOL-D87 |
| 4–15 Ocak 2027 (iş günleri) | Destek nöbeti | YOL-D64, YOL-D87 |
| 15 Ocak 2027 | Geri dönüşün son günü; geç devir penceresinin kapanışı | YOL-D150, YOL-D152 |
| 2027 sonuna kadar | Başarılı canlıdan sonra mevcut sistem salt okunur | YOL-D154 |
| Yalnız durdurma, prova-3 başarısızlığı veya prova-2 başarısızlığında GM'nin erteleme seçmesi halinde: 1 Şubat 2027 | Yeni açılış, 31.01.2027 bakiyeleriyle; Ocak sonunda yeni bir prova-2 başarılı olmadan geçilmez | YOL-D158, YOL-D160, YOL-D162 |

Geçişte uygulanan hedefler (YOL-D64, YOL-D87, YOL-D97, YOL-D159, YOL-D161, YOL-D163). Bunlar geçişin kabul ölçütüdür; `OPEN-017`'yi
kapatmaz (§15):

- Para ve adette fark toleransı **0** (YOL-D64). Açılış stok kg mutabakatında da tolerans **0**'dır; açılış sayıma
  dayanır ve Mikro ile farkta sayım esas alınır (YOL-D159). Engelleyen kontrol imzalı sayım tutanağı ↔ ERP
  açılışıdır, fark 0. Mikro ↔ sayım farklarının her biri gerekçeli, imzalı listeye yazılır; gerekçesiz fark aşamayı
  durdurur (YOL-D161; §5).
- Açılış stok adet ve etiket mutabakatında aynı kural uygulanır: engelleyen kontrol imzalı sayım tutanağı ↔ ERP
  açılışıdır, adet ve etiket farkı 0. Mikro ↔ sayım adet farkları aynı gerekçeli, imzalı listeye yazılır; etiket
  Mikro ile karşılaştırılmaz. YOL-D64'teki "adette fark 0" açılış stokunda sayım ↔ ERP farkı olarak okunur
  (YOL-D163; §5).
- RTO 4 saat. RPO sunucu arızasında 15 dakikadır; tesis kaybında en çok bir haftalık veri kaybı kabul edilmiştir.
  `OPEN-017`'ye göre RPO/RTO hâlâ geçici varsayımdır; gerçek geri yükleme ölçümüyle kilitlenmesi açıktır.
- Durdurma koşulları: açıklanamayan para farkı, kritik yetki ihlali, geri yükleme (restore) başarısızlığı.
  Durdurma halinde Mikro'da devam edilir; yeni açılış 1 Şubat 2027'dir (YOL-D87, YOL-D158; §10).

## 2. Roller ve sahipler

Bu belgede yalnız rol adı kullanılır. Kısaltmalar rol–yetki taslağındaki kodlardır. Gerçek kişi ataması S-1a rol
paketindedir (ROL-D30) ve depo dışındadır.

| Rol | Bu runbook'taki görevi |
|---|---|
| Proje sahibi | Takvim, UAT son kararı, canlı (production) aktivasyonu, rol paketi onayı, `OPEN-*` kapatma, bütün insan kapıları (YOL-D67, ROL-D30) |
| Proje sorumlusu | Prova raporlarını hazırlar ve imzalar (YOL-D145); geçici istisna listesini tutar (YOL-D146). Kişi eşlemesi depo dışındadır. |
| Genel Müdür (GM) | Cari ve stok açılış dosyası onayı; prova "tamam" kararı (YOL-D145); prova-2 başarısızsa erteleme/prova-3 seçimi; 3 Ocak "devam/dur"; destek döneminde durdurma (ROL-D32, YOL-D94, YOL-D87) |
| Finans Müdürü (FINM) | Finans açılış onayı; cari ve stok açılış dosyasında GM'nin yedek onaycısı (ROL-D41, ROL-D45, FNS-D23) |
| Muhasebe Müdürü (MUHM) | Cari açılış dosyasını hazırlar ve yükler; maliyet dosyasında onaycı (hazırlayan değilse) (ROL-D41) |
| Muhasebe (MUH) | Açılış stok maliyetini hazırlar; 150/153 mutabakatı (ROL-D41, YOL-D92) |
| Operasyon Müdürü (OPM) | Açılış stok sayımını kaydeder (ROL-D41) |
| Depo ekibi | 1 Ocak açılış sayımını yapar; muhasebeden biri tutanağı imzalar (YOL-D148) |
| Finans (FIN) | Finans açılış bakiyelerini önerir (ROL-D41 (b)); açık alacak, açık borç ve çek/senet dosyalarını Açılış bakiyeleri ekranında önizler ve gönderir (şablon README'si, YOL-D117) |
| Sistem yöneticisi yedeği (SYS yedeği) | Yükleme desteği; destek döneminde koordinatör (YOL-D87) |
| BT sorumlusu | Sunucu, test ortamı, VPN, yedek, geri yükleme, ortam ayarları (YOL-D90) |
| Süreç sahipleri ve yedekleri | UAT senaryoları, imza, destek nöbeti (YOL-D67, YOL-D87) |
| Mali müşavir | S-3 hesap eşleme şablonunu Muhasebe ile doldurur (KAPANIS_PLANI §5 S-3) |
| Claude şeridi | Prova talimatı, SENTETIK mutabakat, senaryo kartları, hata düzeltmeleri (kod kapılarıyla). Gerçek döküme ve canlı veritabanına erişmez. |

Her dosyada hazırlayan onaylayamaz (YOL-D51, SAT-D304).

**İnsan kapıları (bu runbook hiçbirini açmaz):** sunucu ve ortam kurulumu, canlıya kod dağıtımı (deployment,
environment), gizli anahtarlar (secret), GitHub Settings etkinleştirmeleri, rol/izin/Critical ataması (grant),
production aktivasyonu, `OPEN-*` kapatma, TCMB kur kaynağını açma (YOL-D114), e-Belge entegratörü ve dış servis
aktivasyonu (YOL-D142), outbox dağıtıcısını açma (yedek runbook'u §7 adım 8, S14), AI bayrakları (AI-D81).
Bu adımlar her zaman proje sahibinin somut kararını ister.

**Kısa sözlük:** *tren dalı* = kodun canlıdan önce toplandığı ara dal; *merge* = kodun ana dala alınması;
*P0/P1* = işi durduran / ciddi hata, *P2/P3* = beklemeye alınabilen hata; *K3* = iki bağımsız inceleme isteyen
kritik değişiklik; *outbox* = dışarı gidecek e-posta ve mesajların bekletildiği kuyruk; *batch* = bir kez yüklenen
açılış dosyası partisi.

## 3. Her aşamada ortak kurallar

1. Prova ve UAT test ortamında yapılır. Test ortamı canlıdan ayrıdır ve VPN arkasındadır (YOL-D90).
2. Test ortamında dış etkiler test sağlayıcısına, e-posta test kutusuna gider (YOL-D67, KAPANIS_PLANI §6). Mikro
   aktarım dosyası **henüz yok** (İP-17 bekliyor); bu nedenle provada Mikro aktarımı denenmez.
3. **Canlıya SENTETIK veri asla girmez** (YOL-D89).
4. Açılış dosyalarında tarih hücresi boş bırakılır; her provada o provanın kesim tarihiyle doldurulur; canlıda
   31.12.2026 kesimi kullanılır (YOL-D83).
5. Dosyalar yalnız CSV (UTF-8, virgül ayraçlı) yüklenir. Türkçe Excel'in `;` ayraçlı çıktısı reddedilir.
   Dönüştürme `xlsx_to_csv.py` ile, `--hazirlik-haric` seçeneğiyle yapılır (şablon README'si). Dönüştürmeyi dosya
   sahibi yapar; SYS yedeği yardım eder (Uygulama ayrıntısı, geri alınabilir).
6. Onaylanan dosya değişmez. Hatalı satır gerekçeyle çıkarılır ve düzeltilmiş dosyayla yeniden yüklenir
   (YOL-D55, YOL-D61). Yanlış yüklenen evrakı yükleyen dışında bir yetkili ters kaydeder; silme yoktur
   (YOL-D117).
7. Prova günlerinde merge yoktur (GOV-D21, YOL-D140). Kesim tarihi bir kod kapısını atlatma gerekçesi değildir.
8. Canlıdan önce zorunlu bir iş yetişmezse sessizce kaydırılmaz; YOL-D94 durdurma kuralı ve `NEEDS-SINAN`
   uygulanır (YOL-D140).
9. Gerçek veriyle mutabakat raporu depo dışında üretilir ve proje sahibine depo dışında verilir (YOL-D125).
10. Açılış kayıtları Mikro aktarım dosyalarına girmez; Mikro 2027 açılışını kendi devir fişiyle yapar
    (YOL-D156).

## 4. Kurulum ön şartları ve açılış verisi yükleme sırası

### 4.1 Yüklemeden önce açık olması gerekenler

Her prova ve geçişte, §4.2'deki ilk dosya yüklenmeden önce aşağıdakiler tamamdır. Kim yapar sütunu **Uygulama
ayrıntısı (geri alınabilir)**'dır; gerçek atama ROL-D30 paketindedir.

| # | Ön şart | Ekran | Kim yapar → onaylar | Not |
|---|---|---|---|---|
| K1 | Finans açılış dönemi açık | Ayarlar › Finans açılış dönemi (`/ayarlar/finans-acilis-donemi`) | FINM | Kasa, banka ve cari açılış bakiyesi yalnız dönem açıkken girilir (FNS-D23). Dönem açık değilse sistem `opening_period_unavailable` / `opening_period_closed` ile reddeder. Bekleyen öneri varken dönem değiştirilmez: onay `opening_period_version_changed` ile reddedilir. |
| K2 | Muhasebe dönemi açık | Muhasebe › Dönemler (`/muhasebe/donemler`, öneri `/muhasebe/donemler/yeni`) | MUH → MUHM | 150/153 açılış fişinin tarihine düşen dönem önerilir ve onaylanır. |
| K3 | S-3 hesap eşlemesi etkin | Muhasebe › Hesap eşlemeleri (`/muhasebe/hesap-eslemeleri`) | MUH + mali müşavir → MUHM | Eşleme onaylı etkinleştirmeyle devreye girer; değişiklik aynı ekrandan yapılır (KLN-D7). |
| K4 | Kasa ve banka hesapları tanımlı | Finans › Banka hesapları (`/finans/banka-hesaplari`, öneri `/finans/banka-hesaplari/yeni`) ve Kasa hesapları (`/finans/kasa-hesaplari`; ekran tren-12 ile gelir), tek tek öner + onayla | FIN → FINM | Bakiye dosyasından önce (YOL-D83); kısa hesap kodu verilir (YOL-D127). |

**Finans açılış döneminin kapanışı (Uygulama ayrıntısı, geri alınabilir):** canlıda dönemi FINM kapatır. Kapatma,
ilk hafta tek tek girilen açılış işleri (§12) ve geç devir penceresi (15 Ocak) bittikten sonra yapılır; tarih ve
saat geçiş kaydına yazılır. Dönem kapanınca açılış ekranı görünmez (FNS-D23).

### 4.2 Yükleme sırası

Sabit sıralar karardır: kasa/banka hesapları bakiye dosyasından önce tanımlanır (YOL-D83); çek/senet dosyası
açık alacak dosyasından önce yüklenir (YOL-D126). Diğer sıra bağımlılıktan çıkar ve
**Uygulama ayrıntısı (geri alınabilir)**'dır. "Hazırlar → Onaylar" sütununda kaynak gösterilmeyen hücreler de
uygulama ayrıntısıdır; gerçek atama ROL-D30 paketindedir.

| # | Veri | Ekran | Hazırlar → Onaylar | Not |
|---|---|---|---|---|
| 0 | Şirket kurulumu (S-1b), Ayarlar limit/eşik (S-7), rol paketi (S-1a) | Kurulum, Ayarlar | BT → proje sahibi | Rol paketi insan kapısı (ROL-D30); S-7 değerleri depoya yazılmaz (YOL-D91) |
| 1 | Mikro hesap eşleme (S-3) | §4.1 K3 | MUH + mali müşavir → MUHM | KLN-D7 |
| 2 | Ürün kartları (S-2) | Ürün kartı | Süreç sahibi → proje sahibi | Sayım dosyası ERP ürün koduyla yazılır (KIM-D90) |
| 3 | Kasa ve banka hesapları | §4.1 K4 | FIN → FINM | YOL-D83, YOL-D127 |
| 4 | Cari (`counterparties`) | Cari › Açılış (`/cari/acilis`; onay `/cari/acilis/toplu-onaylar`) | MUHM → GM (yedek FINM) | Son 2 yıl hareketli veya bakiyeli cariler (KIM-D110); ROL-D41, ROL-D45 |
| 5 | Stok sayımı (`Sayim`) | Stok › Açılış (`/stok/acilis`; onay `/stok/acilis/toplu-onaylar`) | OPM → GM (yedek FINM) | Etiket bazında; emanet/fason ayrı satır (YOL-D82); yalnız çelik stoku (YOL-D104) |
| 6 | Stok açılış maliyeti | **Henüz yok:** giriş ekranı yok; yalnız onay kartı var (`/onaylarim/inventory.opening-cost.v1/...`) | MUH → GM veya MUHM | Mikro kodu bazında kg maliyeti (YOL-D80, KIM-D100, YOL-D92). Elle yol ve açık: §14 A3 |
| 7 | Çek/senet (`Cek_Senet`) | Finans › Açılış bakiyeleri (`/finans/acilis-bakiyeleri`) | FIN → başka yetkili | Prova-1'e girmez, prova-2'de denenir (YOL-D108, YOL-D86); YOL-D117 |
| 8 | Açık alacak (`Acik_Alacak`) | Finans › Açılış bakiyeleri | FIN → FINM | Çek/senetten **sonra** (YOL-D126); avans ayrı satır (YOL-D81) |
| 9 | Açık borç (`Acik_Borc`) | Finans › Açılış bakiyeleri | FIN → FINM | Dövizli kalemde fatura kuru zorunlu (YOL-D103, YOL-D105) |
| 10 | Kasa/banka bakiyesi | Finans › Açılış bakiyeleri, tek tek | FIN → FINM | Cari için tek tutarlı bakiye girilmez (YOL-D113); FNS-D23 |
| 11 | Müşteri kredi limiti (`Limitler`) | Finans › Kredi limitleri (`/finans/kredi-limitleri`) | Hazırlayan → yetkili onaycı | `creditLimit = 0` satırı kayıt yazmaz, limit tanımsız demektir (YOL-D76, YOL-D85) |
| 12 | Muhasebe açılış fişi (150/153) | Muhasebe › Normal fiş (`/muhasebe/normal-fisler/yeni`) | MUH → MUHM | §4.1 K2 şartı; stok değeriyle karşılaştırılır (YOL-D92) |
| 13 | Teminatlar | Cari kartının Finans paneli; panelin bağlantısıyla açılan Finans › Teminatlar (`/finans/teminatlar`), tek tek | FIN | Karar (YOL-D79): teminatlar açılış hafta sonunda "cari kartındaki Finans panelinden tek tek girilir". Panel bugün salt okunurdur; girişin panelin bağlantısıyla açılan `/finans/teminatlar` ekranında yapılması **Uygulama ayrıntısı (geri alınabilir)**'dır. Gün: Pazar (`SINAN_KARARLARI_2026-12-06_ACILIS_HAZIRLIK.md` S64). |
| 14 | Banka kredileri | Finans › Krediler (`/finans/krediler`), tek tek | FIN → FINM | Canlının ilk haftası (YOL-D93). Açılış tarihli, eski kullandırımlı kayıt desteği doğrulanmadı: §14 A5 |

Dış depo stoku (`Dis_Depo`) sistem kabul edene kadar yüklenmez (şablon README'si). Toplu geçişte girilemeyen
kayıtlar YOL-D58'e göre geç devir penceresinden açılış tarihiyle ve "geç devir" işaretiyle girer; hazırlayan
dışında biri onaylar. Pencere 15 Ocak'ta kapanır (YOL-D152). Pencere **henüz yok** (İP-07 bekliyor); elle yol ve
açık: §14 A1.

## 5. Mutabakat kontrolleri

Her prova ve geçişte aşağıdaki kontroller yapılır. İki tür ölçüm vardır:

- **Araçla:** `tools/migration/reconcile_opening_totals.py` iki toplam dosyasını karşılaştırır. İki dosya da
  UTF-8 CSV'dir ve kolonları `company,kind,key,measure,value`'dur; `kind` ve `measure` şablon sözleşmesindeki
  (`contracts/migration/opening-templates-v1.json`) adlardır. Çıkış kodları: `0` fark yok, `1` fark var, `2`
  geçersiz girdi. Eşleşmeyen `KarsiliksizEvrak` satırları `--exceptions` ile raporda listelenir ve çıkış kodunu
  değiştirmez (YOL-D123, YOL-D125).
- **Çıkış kodu koşu başınadır.** Araç bir koşuda dosyalardaki bütün kontrolleri karşılaştırır ve tek bir çıkış kodu
  döner; hangi kontrolde fark olduğunu söylemez. Her kontrolün sonucu raporun (`--report`) `differences` listesinden
  `kind` ve `measure` alanlarına göre okunur. Bir kontrol ancak iki şartla tamamdır: o kontrolün `kind`/`measure`
  çifti iki girdi dosyasında da en az bir satırla bulunur ve raporun `differences` listesinde o çiftte satır yoktur.
  Araç yalnız dosyalarda bulunan satırları karşılaştırdığından, iki dosyaya da hiç yazılmamış bir kontrol boş
  `differences` ile geçmiş görünür. Aracın raporunda yalnız toplam sayılar vardır (`compared`, `sourceRows`,
  `erpRows`); kontrol başına satır sayısı yoktur. Bu yüzden her kontrolün `kind`/`measure` çiftinin iki dosyada da
  bulunduğunu hazırlayan kişi iki CSV'ye bakarak denetler ve çift başına satır sayılarını mutabakat kaydına yazar
  (Uygulama ayrıntısı, geri alınabilir). Bu sayımın araç raporuna eklenmesi küçük bir araç iyileştirmesidir ve İP-08
  açığıdır (§14 A6).
- **Tolerans.** Açılış mutabakatında bütün araç kontrolleri tolerans 0 ile koşar; bu, aracın `--tolerances`
  dosyası **olmadan** çalıştırılmasıyla uygulanır (dosya yoksa izin verilen fark 0'dır). Ayarlar'daki tolerans
  ekranları açılış mutabakatını okumaz. YOL-D159'daki Ayarlar değerinin ilgili S-7 alanına girilmesi kurulum işidir
  ve S-7 değerleri depoya yazılmaz (YOL-D91).
  İstenirse bir kontrol (ör. stok kg) yalnız o kontrolün satırlarını içeren kendi toplam dosyalarıyla ayrı
  çalıştırılır; o koşunun çıkış kodu yalnız o kontrolündür (Uygulama ayrıntısı, geri alınabilir).
- **Elle:** araçla ölçülemeyen satırlar. Kanıt sütunundaki belge imzalı olarak geçiş kaydına eklenir.

**Toplam dosyalarını kim üretir (Uygulama ayrıntısı, geri alınabilir):**

- *Kaynak toplamları* (`--source`): Mikro'dan ve mevcut sistemden toplam çıkaran bir araç depoda yoktur. Dosya
  sahibi, dökümden ve Mikro raporundan toplamları sözleşme biçimiyle elle doldurur; onaycı rol kontrol eder.
  İstisna: `stock-opening-count` / `kg`, `pieces` ve `labels` satırlarının kaynağı Mikro değil, **imzalı sayım
  tutanağının** toplamlarıdır (YOL-D161, YOL-D163). Sayım tutanağı toplamlarının CSV'sini kimin hazırladığı ve
  kimin kontrol ettiği Uygulama ayrıntısıdır (geri alınabilir; öneri: OPM hazırlar, tutanağı imzalayan muhasebe kişisi kontrol eder).
- *ERP toplamları* (`--erp`): ERP'de toplam dışa aktarımı **henüz yok** (İP-08 bekliyor). Geçici yol: dosya sahibi
  onaylı partinin ekran toplamlarını ve ilgili liste ekranlarını kullanarak doldurur; onaycı rol kontrol eder.
- Prova-1'de (SENTETIK) aracı Claude şeridi çalıştırabilir. Gerçek döküm ve canlı veride aracı MUHM ya da BT
  sorumlusu depo dışındaki bir bilgisayarda çalıştırır; dosyalar ve rapor depoya girmez (YOL-D125).

Örnek komut (dosya adları örnektir):

```
python3 tools/migration/reconcile_opening_totals.py --source kaynak_toplamlar.csv --erp erp_toplamlar.csv \
  --exceptions uyari_satirlari.csv --report mutabakat_raporu.json
```

| Kontrol | Ölçüm yolu | Kabul | Sorumlu | Dayanak |
|---|---|---|---|---|
| Cari sayısı | Araç: `counterparties` / `count` | Fark 0 | MUHM | KIM-D110 |
| Ürün kartı sayısı | Araç: `products` / `count` | Fark 0 | Süreç sahibi | KIM-D90 |
| Stok kg: sayım ↔ ERP (engelleyen) | Araç: `stock-opening-count` / `kg` (anahtar lokasyon × Mikro kodu). Kaynak = imzalı sayım tutanağının toplamları; ERP = yüklenen açılış. `--tolerances` dosyası yok. | Fark 0; fark varsa aşama tamam sayılmaz (YOL-D159, YOL-D161) | OPM | YOL-D64, YOL-D159, YOL-D161, KIM-D90 |
| Stok adet ve etiket: sayım ↔ ERP (engelleyen) | Araç: `stock-opening-count` / `pieces`, `labels` (kg ile aynı anahtar). Kaynak = imzalı sayım tutanağının toplamları; ERP = yüklenen açılış. `--tolerances` dosyası yok. | Fark 0; fark varsa aşama tamam sayılmaz (YOL-D163) | OPM | YOL-D64, YOL-D161, YOL-D163 |
| Stok kg ve adet: Mikro ↔ sayım (liste) | **Elle/liste:** Mikro kg ve adet toplamları ↔ imzalı sayım tutanağı, aynı anahtarla. Etiket Mikro ile karşılaştırılmaz (YOL-D163). Farkları bulmak için araç ayrı bir koşuda (kaynak = Mikro, ERP = sayım toplamları) çalıştırılabilir; bu koşunun çıkış kodu aşamayı belirlemez (Uygulama ayrıntısı, geri alınabilir). | Fark olabilir; sayım esas alınır. Her fark gerekçesiyle imzalı listeye yazılır. Aşamayı durdurmaz; **gerekçesi olmayan bir fark aşamayı durdurur** (YOL-D161). Kanıt: gerekçeli, imzalı fark listesi; listeyi kimin hazırlayıp imzaladığı Uygulama ayrıntısıdır (geri alınabilir; öneri: OPM hazırlar, muhasebe imzalar). | OPM (öneri) | YOL-D159, YOL-D161, YOL-D163 |
| Stok kg maliyeti | Araç: `stock-opening-cost` / `unitCostPerKg` | Fark 0 | MUH | YOL-D80, KIM-D100 |
| Cari bakiyeleri | Araç: `receivables`, `payables` / `count`, `outstandingAmount` (cari × kalem türü × para birimi) | Fark 0 | FIN | YOL-D52, YOL-D107, YOL-D110 |
| Çek portföyü | Araç: `cheques-notes` / `count`, `amount` (yön × durum × para birimi) | Fark 0 | FIN | YOL-D53, YOL-D107 |
| Kasa/banka | Araç: `cash-bank-opening` / `amount` (hesap × para birimi) | Fark 0 | FIN | YOL-D64 |
| Kredi limiti | Araç: `customer-credit-limits` / `count`, `creditLimit`. Kaynak tarafa **yalnız `creditLimit > 0` satırlar** sayılır. | Fark 0 | Hazırlayan; onaycı kontrol eder | YOL-D76 |
| Banka kredileri | Araç: `credits` / `principalOutstanding` (ilk hafta girişinden sonra) | Fark 0 | FIN | YOL-D93 |
| Mizan ↔ alt defter | **Elle** (araç İP-08, henüz yok): Muhasebe › Mizan (`/muhasebe/mizan`) kontrol hesapları ↔ cari, banka, stok alt defter toplamları | Fark 0. Kanıt: MUHM imzalı karşılaştırma tablosu | MUHM | YOL-D67, İP-08 |
| Stok değeri ↔ 150/153 | **Elle** (sistem kontrolü henüz yok, §14 A4): Σ(kg × kg maliyeti) ↔ 150/153 açılış fişi tutarı | Fark 0 (YOL-D92 tolerans değeri 0). Kanıt: MUH hesap tablosu, MUHM imzası | MUH → MUHM | YOL-D92, KIM-D100 |
| Dövizli kalem TL karşılığı | **Elle:** önizleme ekranındaki TL uyarı satırları (ERP TL ↔ dosyadaki Mikro TL) | Uyarı verir; her uyarı incelenir ve gerekçesi yazılır. Kanıt: FIN imzalı uyarı listesi | FIN | YOL-D105, FNS-D164 |

Bir aşama ancak o aşamada koşan araç kontrollerinin hepsi tamamsa (her kontrolün `kind`/`measure` çifti iki dosyada
da var ve raporun `differences` listesinde o çiftte satır yok; tek koşuda çıkış kodu `0`) ve elle satırların hepsinde
imzalı kanıt varsa tamam sayılır. Mikro ↔ sayım stok kg ve adet listesindeki farklar aşamayı durdurmaz; listede
gerekçesi olmayan bir fark aşamayı durdurur (YOL-D161, YOL-D163).
Aşamaya göre koşmayan satırlar (Uygulama ayrıntısı, geri alınabilir):

- Prova-1: `cheques-notes` (çekler prova-1'de yüklenmez) ve `stock-opening-cost` (maliyet giriş ekranı yok, §14
  A3) koşmaz; prova raporunda "koşmadı" ve nedeni yazılır.
- Prova-2: `credits` satırı **koşmaz**. Banka kredileri canlının ilk haftasında tek tek girilir (YOL-D93); provada
  kredi yüklenmez. Prova-2 raporunda "koşmadı" ve nedeni yazılır.
- Cutover: `credits` satırı da koşmaz; ilk haftadaki kredi girişinden sonra koşar. Cutover çıkışında "ilk haftaya
  kaldı" diye kayda yazılır.

**Fark çıkarsa:**

1. Mutabakatı yapan rol farkı satır düzeyinde listeler (kaynak, anahtar, tutar). Sorumlu: ilgili dosya sahibi;
   SENTETIK provada Claude şeridi.
2. Dosya sahibi farkın nedenini bulur: kaynak döküm, eşleme, dönüştürme veya ERP hatası.
3. Kaynak veya eşleme hatasıysa: hatalı satır gerekçeyle çıkarılır (YOL-D55) ya da ters kaydedilir (YOL-D117);
   düzeltilmiş dosya yeniden yüklenir ve yeniden onaylanır.
4. Stok değeri farkında açılış onayı durdurulur; Muhasebe Müdürü inceler; maliyet ya da sayım düzeltilir
   (YOL-D92). Sistem bu farkta onayı kendisi durdurmaz (henüz yok, §14 A4); durdurmayı onaycı yapar.
5. ERP hatasıysa hata kaydı açılır; P0/P1 aynı gün düzeltilir (KAPANIS_PLANI §6).
6. Mutabakat yeniden çalıştırılır.
7. Geçişte açıklanamayan para farkı durdurma koşuludur (YOL-D64): GM'ye bildirilir, §10 uygulanır.

## 6. Prova-1 (19–20 Aralık 2026)

**Amaç:** SENTETIK veriyle teknik prova: yükleme, onay, kontrol ve geri yükleme (YOL-D89). Prova-1 "yükleme ve
akış provası" sayılır; Mikro mutabakatlı başarılı prova sayılmaz (YOL-D94).

**Giriş şartları:**

- Test ortamı kurulu, VPN arkasında; S-1a rol paketi test ortamında proje sahibinin paket onayıyla uygulanmış
  (YOL-D89, ROL-D30).
- §4.1'deki K1–K4 test ortamında tamam; finans açılış dönemi prova-1 kesim tarihiyle açık.
- SENTETIK dosyalar hazır (`docs/operations/veri/acilis_sablonlari/SENTETIK_*`).
- Prova öncesi kod tren dalında; prova günlerinde merge yok (GOV-D21).

**Adımlar:**

1. BT sorumlusu: test veritabanının prova öncesi tam yedeğini alır; yedek adını prova kaydına yazar.
2. Claude şeridi: prova talimatını ve kesim tarihini (prova-1 tarihi) dosya sahiplerine verir (YOL-D83).
3. MUHM: cari CSV'sini yükler. GM (yedek FINM): önizler ve onaylar.
4. OPM: stok sayım CSV'sini yükler. GM (yedek FINM): onaylar.
5. MUH: stok maliyeti. Giriş ekranı **henüz yok** (§14 A3); ekran prova-1'e yetişmezse prova-1 maliyetsiz yapılır
   ve bu kayda yazılır (Uygulama ayrıntısı, geri alınabilir).
6. FIN: açık alacak ve açık borç dosyalarını gönderir; FINM onaylar. Çek/senet prova-1'e girmez (YOL-D108).
   Bu nedenle SENTETIK finans dosyasındaki `KarsiliksizEvrak` satırları `opening_instrument_not_found` uyarısı
   verir; bu beklenen sonuçtur, prova bulgusu değildir.
7. FIN: kasa/banka bakiyelerini tek tek önerir; FINM onaylar.
8. Yetkili hazırlayan: kredi limiti dosyasını yükler; başka bir yetkili onaylar.
9. Claude şeridi: §5'in araç satırlarını SENTETIK kaynak toplamlarıyla çalıştırır; elle satırları ilgili dosya
   sahibi yapar.
10. Hatalı dosya testi: `SENTETIK_Acilis_cari_HATALI_test.xlsx` yüklenir; ret ve satır çıkarma denenir.
11. BT sorumlusu: test ortamına geri yükleme denemesi yapar; süreyi RTO ile karşılaştırır
    (yedek runbook'u §6).
12. Proje sorumlusu: prova raporunu yazar ve imzalar (süreler, hatalar, mutabakat sonucu, açık bulgular)
    (YOL-D145).

**Çıkış kriterleri:** bütün dosyalar onaydan geçti (maliyet ekranı yoksa bu kayıtlı); §5'te prova-1'de koşan araç
satırlarında çıkış kodu 0; geri yükleme başarılı; bulgular hata listesinde sahibiyle.

**Kanıt/kayıt:** imzalı prova raporu, mutabakat raporu, geri yükleme süresi, hata listesi.

**Dur/devam:** "Tamam" kararını GM verir (YOL-D145). Prova-1 başarısızlığı takvimi tek başına durdurmaz;
bulgular 21–24 Aralık'ta düzeltilir (Uygulama ayrıntısı, geri alınabilir; YOL-D94 prova-1'i teknik prova sayar).

## 7. Eşleme düzeltmesi (21–24 Aralık 2026)

**Amaç:** Prova-1 bulgularını ve gerçek dökümlerin ilk kontrolünü düzeltmek; prova-2'yi sabit kodla koşturmak.

**Giriş şartları:** prova-1 raporu ve hata listesi hazır.

**Adımlar:**

1. MUH + mali müşavir: S-3 hesap eşlemesindeki hataları Muhasebe › Hesap eşlemeleri ekranında düzeltir; MUHM
   etkinleştirmeyi onaylar (KLN-D7).
2. Süreç sahibi + OPM: ürün kartı ↔ Mikro stok kodu eşlemesini düzeltir; bir Mikro kodu birden çok ERP kartına
   düşebilir (KIM-D90).
3. MUHM: cari kodlarını kontrol eder; Mikro satış ve alış kodu ayrı alanlardır (KIM-D92).
4. FIN: banka hesap kısa kodlarını kontrol eder (YOL-D127).
5. BT sorumlusu: gerçek Mikro dökümlerini en geç 23 Aralık'ta teslim eder (YOL-D89).
6. Dosya sahipleri: gerçek dökümleri şablonlara doldurur; önizleme hatalarını düzeltir.
7. Claude şeridi: kod düzeltmeleri 24 Aralık'a kadar tren dalında yeşil olur (YOL-D140). 24 Aralık'a yetişmeyen
   zorunlu iş proje sahibine `NEEDS-SINAN` olarak yazılır.

**Çıkış kriterleri:** prova-1 P0/P1 bulgusu açık değil; gerçek dosyalar önizlemeden kırmızı satırsız geçiyor;
tren dalı yeşil.

**Kanıt/kayıt:** düzeltme listesi; tren dalının son commit'i ve CI kaydı.

**Dur/devam:** Gerçek döküm 23 Aralık'ta gelmezse prova-2 Mikro mutabakatlı yapılamaz; bu durum YOL-D94 durdurma
sorusudur ve GM'ye prova raporuyla gider.

## 8. Prova-2 (26–27 Aralık 2026) ve gerekirse prova-3 (28–29 Aralık 2026)

**Amaç:** Gerçek Mikro dökümüyle, Mikro mutabakatlı başarılı prova. 1 Ocak açılışı için şarttır (YOL-D94).

**Giriş şartları:**

- Kod 24 Aralık'taki son commit'te sabit; prova günlerinde merge yok (YOL-D140).
- Gerçek dökümler şablonlara doldurulmuş; test ortamına gerçek döküm yüklenecek (YOL-D89).
- §4.1'deki K1–K4 test ortamında tamam.
- AI da prova-2'de denenir (AI-D81).

**Adımlar:**

1. BT sorumlusu: test veritabanının prova öncesi tam yedeğini alır.
2. Dosya sahipleri: §4.2 sırasıyla yükler; onaycılar onaylar. Çek/senet bu provada denenir (YOL-D108); önce
   çek/senet, sonra açık alacak (YOL-D126).
3. MUH: stok maliyetini (ekran varsa) ve 150/153 açılış fişini girer; MUHM veya GM onaylar.
4. Dosya sahipleri, MUHM veya BT sorumlusu: §5 kontrollerinin hepsini Mikro toplamlarına karşı depo dışında
   çalıştırır (YOL-D125).
5. Dosya sahipleri: farkları §5'teki sırayla kapatır.
6. BT sorumlusu: geri yükleme denemesi yapar (yedek istisnasının kapanması için de gereklidir; YOL-D90, YOL-D97).
7. Süreç sahipleri: kritik UAT senaryolarını (para, stok, yetki) prova-2 verisiyle yeniden koşar (YOL-D88).
8. Proje sorumlusu: prova-2 raporunu yazar, imzalar ve GM'ye verir (YOL-D145).
9. 27 Aralık'tan sonra yeni kart açma dondurulur (YOL-D149, §9.2).

**Çıkış kriterleri:** para ve adette fark 0; stok kg, adet ve etikette engelleyen kontrol (sayım ↔ ERP) farkı 0 ve
Mikro ↔ sayım (kg ve adet) listesindeki her farkın gerekçesi imzalı (YOL-D159, YOL-D161, YOL-D163); stok değeri
↔ 150/153 farkı 0; geri yükleme başarılı; açık P0/P1 yok. Provada fiziksel sayım yoktur (sayım 1 Ocak'tadır,
YOL-D148); provada sayım tutanağının yerine provada yüklenen sayım dosyasının toplamları kullanılır (Uygulama ayrıntısı, geri alınabilir). Bu yüzden
provada sayım ↔ ERP kontrolü yalnız sayım dosyasının ERP'ye doğru yüklendiğini gösterir. Provada sayım dosyası
Mikro dökümünden doldurulduğu için (§7 adım 6) Mikro ↔ sayım listesinin boş çıkması ya da yalnız eşleme farklarını
göstermesi beklenir (ör. KIM-D90: bir Mikro kodunun birden çok ERP kartına düşmesi); bu, Mikro ile fiziksel sayımın
karşılaştırması değildir.

**Kanıt/kayıt:** imzalı prova-2 raporu, mutabakat raporu (proje sahibine depo dışında), §5 elle kontrol
kanıtları, geri yükleme kaydı.

**Dur/devam (GM):** "Tamam" kararını GM verir (YOL-D145). Prova-2 başarısızsa YOL-D64
durdurma kuralları uygulanır. GM prova raporuna bakarak seçer: ya 1 Ocak açılışı ertelenir ya da 28–29 Aralık'ta
düzeltilmiş prova-3 yapılır (YOL-D94). Prova-3 aynı adımları ve aynı çıkış kriterlerini kullanır.

**GM prova-3 yerine ertelemeyi seçerse** (YOL-D162): durdurma ve prova-3 başarısızlığındaki kural uygulanır (YOL-D158,
YOL-D160). Yeni açılış 1 Şubat 2027'dir, 31.01.2027 bakiyeleriyle; Ocak sonunda yeni bir prova-2 başarılı olmadan
geçilmez. Ocak'ta Mikro ve mevcut sistemle devam edilir.

**Prova-3 de başarısızsa** (YOL-D151): 1 Ocak açılışı yapılmaz; canlı Şubat başına ertelenir. Ocak'ta Mikro ve
mevcut sistemle devam edilir; Şubat başı için yeni prova planı kurulur. Yeni açılış 1 Şubat 2027'dir, 31.01.2027
bakiyeleriyle; Ocak sonunda gerçek veriyle yeni bir prova-2 başarılı olmadan geçilmez (YOL-D160).

## 9. İşletme kabulü (UAT), delta ve geçiş

### 9.1 UAT (21–30 Aralık 2026)

**Amaç:** Gerçek rollerle uçtan uca kabul (YOL-D67, YOL-D88; ayrıntı KAPANIS_PLANI §6, İP-25).

**Giriş şartları:** test ortamı; prova-1 verisi; her rolde süreç sahibi + yedeği kendi kullanıcısıyla; senaryo
kartları (İP-11).

**Adımlar:**

1. Proje sahibi: UAT takvimini verir (YOL-D67).
2. Süreç sahipleri: 21–25 Aralık'ta tekil senaryoları SENTETIK veriyle koşar (YOL-D89).
3. Süreç sahipleri: prova-2'den sonra para, stok ve yetki senaryolarını prova-2 verisiyle yeniden koşar (YOL-D88).
4. Claude şeridi: P0/P1'i aynı gün düzeltir; P2'yi geçici istisna kaydına yazdırır (§11); P3'ü dalga planına alır.
5. Her gün 15 dakikalık durum toplantısı (KAPANIS_PLANI §6).
6. Süreç sahipleri: senaryo kartlarını imzalar.

**Çıkış kriterleri (YOL-D67):** U01–U32 ve kritik AT senaryoları geçti; açık P0/P1 yok; P2'ler geçici istisna
kaydında; mizan–alt defter ve stok mutabakat farkı 0; süreç sahipleri imzaladı.

**Kanıt/kayıt:** imzalı senaryo kartları (İP-11 kayıt şablonu); hata listesi (önem, sahip, durum); geçici istisna
listesi; günlük toplantı notları.

**Dur/devam:** Son karar proje sahibindedir (YOL-D67). Geçici istisna kaydı kapanmadan kabul tamam sayılmaz
(YOL-D66).

### 9.2 Delta (27–31 Aralık 2026)

**Amaç:** Prova-2 dökümünden sonra değişen veriyi canlı dosyalarına almak. Açılış verisi tek kesimle geçer
(DEC-GOV-005, YOL-D58).

**Kart dondurma (YOL-D149):** 27 Aralık'tan sonra Mikro'da ve mevcut sistemde yeni cari ve ürün kartı açılmaz.
Zorunlu olanlar istisna listesine yazılır ve 31 Aralık delta yüklemesinde ERP'ye de açılır. Liste, proje
sorumlusunun tuttuğu paylaşımlı Excel'de ayrı bir sayfadır (Uygulama ayrıntısı, geri alınabilir).

**Giriş şartları:** prova-2 (veya prova-3) raporu imzalı; prova-2 dökümünün saati kayıtlı; kart dondurma
duyurulmuş.

**Adımlar (Uygulama ayrıntısı, geri alınabilir):**

1. Dosya sahipleri: dondurmadan sonra istisnayla açılan kartları istisna listesinden alır; her kartı ilgili
   canlı şablona işler.
2. Dosya sahipleri: prova-2 dökümünün alındığı an ile 27 Aralık dondurması arasında Mikro'da ve mevcut sistemde
   açılan kartları (oluşturma tarihine göre) çıkarır ve canlı şablona işler.
3. MUH + mali müşavir: prova-2'de düzeltilen eşlemeleri canlıda Muhasebe › Hesap eşlemeleri ekranına işler; MUHM
   etkinleştirir.
4. BT sorumlusu: 31.12.2026 kesimli final dökümlerin alınma saatini ve sorumlusunu kayda yazar.
5. Claude şeridi: prova-2 bulgularının düzeltmelerini 28–30 Aralık'ta bitirir (YOL-D140).

**Çıkış kriterleri:** istisna listesindeki her kart ve prova-2 dökümü ile 27 Aralık arasında açılan her kart
canlı şablonda; listede şablona işlenmemiş satır yok; canlı eşleme onaylı ve etkin; final döküm saati ve sorumlusu
kayıtlı.

**Kanıt/kayıt:** kart istisna listesi (her satırda şablona işlendi işareti), döküm–dondurma arası açılan kartlar
listesi, eşleme onay kaydı, final döküm kaydı.

### 9.3 Geçiş / cutover (31 Aralık 2026 akşamı – 3 Ocak 2027)

**Amaç:** 31.12.2026 bakiyeleriyle canlı açılış. 2026 yılı Mikro'da kapanır (YOL-D87, YOL-D3).

**Giriş şartları:**

- Prova-2 (veya prova-3) başarılı ve GM "tamam" dedi (YOL-D94, YOL-D145).
- Canlı ortam kurulumu tamam ve `CANLI_ORTAM_KURULUM_REHBERI_v1.md` §7 kontrol listesi işaretli (insan kapısı).
- Yedek geçici istisnası kapandı (YOL-D97 kapanış şartı). YOL-D90 gereği canlıdan önce harici disk kopyası ve test
  ortamına en az bir başarılı geri yükleme denemesi yapılmış olmalıdır; **yapılmadıysa YOL-D64 durdurma kuralı
  çalışır** ve konu GM'ye gider.
- Canlı veritabanında SENTETIK ve geliştirme verisi yok (YOL-D89).
- Canlı rol paketi proje sahibi tarafından ayrıca onaylandı (YOL-D89, ROL-D30).
- §4.1'deki K1–K4 canlıda tamam; finans açılış dönemi 31.12.2026 kesimiyle açık.

Geçiş hafta sonunda dosya sahibi roller (MUHM, OPM, FIN, MUH, FINM), SYS yedeği, GM ve BT çalışır (YOL-D87).

**Adımlar.** Gün ve saat planı karardır (YOL-D147, YOL-D157): 31 Aralık 18:00'de giriş durur, 18:00–22:00 final
döküm; 1 Ocak sabah stok sayımı, öğleden sonra kart/bakiye yüklemesi; 2 Ocak mutabakat ve farklar; 3 Ocak kritik
senaryo kontrolü, 18:00'de GM kararı. Adımların bu plan içindeki sırası ve kim yapar sütunu **Uygulama ayrıntısı
(geri alınabilir)**'dır.

1. BT sorumlusu (31 Aralık, 18:00): mevcut sistemde ve Mikro'da 2026 kayıt girişinin durduğunu teyit eder
   (YOL-D147); canlı veritabanının boş kurulum yedeğini alır.
2. BT sorumlusu (31 Aralık, 18:00–22:00): 31.12.2026 kesimli Mikro ve mevcut sistem final dökümlerini alır ve
   dosya sahiplerine verir (YOL-D157).
3. Depo ekibi (1 Ocak sabah): hareket yokken açılış stok sayımını etiket bazında yapar; muhasebeden bir kişi sayım
   tutanağını imzalar (YOL-D148). OPM sayımı dosyaya işler.
4. Dosya sahipleri (1 Ocak öğleden sonra): §4.2 sırasıyla kart ve bakiye dosyalarını canlıya yükler; onaycılar
   onaylar. Her dosyada tarih 31.12.2026'dır (YOL-D83, YOL-D157).
5. Dosya sahipleri + MUHM (2 Ocak): §5 mutabakatını depo dışında çalıştırır; farkları kapatır (YOL-D125,
   YOL-D157). Stok kg, adet ve etikette engelleyen kontrol imzalı sayım tutanağı ↔ ERP açılışıdır, fark 0'dır;
   Mikro ↔ sayım kg ve adet farklarının her biri gerekçesiyle imzalı listeye yazılır, gerekçesiz fark aşamayı
   durdurur; etiket Mikro ile karşılaştırılmaz (YOL-D159, YOL-D161, YOL-D163).
6. FIN (3 Ocak, Pazar): teminatları tek tek girer. Karar YOL-D79'dur (cari kartındaki Finans panelinden); girişin
   panelin bağlantısıyla açılan Finans › Teminatlar (`/finans/teminatlar`) ekranında yapılması Uygulama
   ayrıntısıdır (geri alınabilir; §4.2 #13).
7. BT sorumlusu: yüklemeden sonra tam yedek alır; yedeği `infra/backup/sql/30_verify_backup_file.sql`
   (`RESTORE VERIFYONLY`) ile doğrular ve sonucu kayda yazar (yedek runbook'u §3, §5.1).
8. Süreç sahipleri (3 Ocak): kritik senaryo kontrolünü (YOL-D157) ve duman testini yapar (giriş, şirket ayrımı,
   yetki, sipariş, stok, finans; CUTOVER_RUNBOOK md. 6).
9. Proje sahibi: canlı aktivasyonu, TCMB kur kaynağı, bayraklar ve outbox dağıtıcısı için insan kapısı kararlarını
   verir.
10. GM (3 Ocak, 18:00): "devam/dur" kararını verir ve kayda yazdırır (YOL-D87, YOL-D157).

**Çıkış kriterleri:** §5'teki bütün kontroller tamam (araç kontrolleri iki dosyada da var ve farksız, stok kg, adet
ve etikette sayım ↔ ERP farkı 0; elle satırlar imzalı, Mikro ↔ sayım listesindeki her fark gerekçeli; `credits` satırı ilk
haftaya kaldı diye kayıtlı); kritik yetki ihlali yok; yedek doğrulaması geçti; açılış onayları tamam;
kalan eksikler geçici istisna kaydında.

**Kanıt/kayıt:** geçiş kaydı (kim, ne zaman, hangi dosya, hangi batch kimliği), imzalı sayım tutanağı, mutabakat
raporu, yedek adları ve doğrulama sonucu, GM kararı ve saati. ERP'nin tek doğru kaynak olduğu tarih de geçiş
kaydına yazılır (CUTOVER_RUNBOOK md. 10; Uygulama ayrıntısı).

**Dur/devam (GM):** Durdurma koşulu varsa ERP açılmaz ve Mikro'da devam edilir; §10 uygulanır. Yeni açılış
1 Şubat 2027'de, 31.01.2027 bakiyeleriyle yapılır; Ocak sonunda gerçek veriyle yeni bir prova-2 başarılı olmadan
geçilmez (YOL-D87, YOL-D158). Devam kararında ERP 4 Ocak'ta kullanıma girer. Başarılı canlıdan sonra mevcut sistem
2027 sonuna kadar salt okunur kalır: yeni kayıt girilmez, eski kayıtlara bakılabilir; 2027 sonunda arşiv/kapatma
ayrıca karara bağlanır (YOL-D154).

## 10. Geri dönüş ve dış etkilerin uzlaştırılması

Durdurma kararı GM'dedir (YOL-D87). Durdurma halinde Mikro'da devam edilir (YOL-D64). Geri dönüş 15 Ocak 2027'ye
kadar yapılabilir; ERP'de kaydı hangi birim girdiyse eski sisteme de o birim girer, muhasebe mutabakatı yapar
(YOL-D150). Aşağıdaki prosedür P33-11 satırını karşılar. Karar dosyalarında ayrı bir geri
dönüş prosedürü yoktur; kararla bağlanmamış adımlar **Uygulama ayrıntısı (geri alınabilir)**'dır.

### 10.1 Geri dönüş adımları

**Giriş şartı:** GM'nin yazılı durdurma kararı; tarih 15 Ocak 2027 veya öncesi.

1. GM: durdurma kararını, nedenini ve saatini yazar.
2. BT sorumlusu: ERP'de yeni yazmayı durdurur. ERP'de bunun için bir bayrak veya düğme **henüz yok** (İP-08
   durdurma mekanizması bekliyor). Elle yol: yedek runbook'u §7 adım 1'deki gibi API durdurulur ve kullanıcı
   erişimi kapatılır. Her ikisi de insan kapısıdır; proje sahibinin kararıyla yapılır.
3. BT sorumlusu: outbox dağıtıcısının kapalı olduğunu teyit eder; bekleyen dış etkiler incelenmeden açılmaz
   (yedek runbook'u §7 adım 8, S14).
4. BT sorumlusu: o anın tam yedeğini alır. ERP verisi silinmez; kanıt olarak saklanır.
5. MUHM: §10.2 dış etki listesini çıkarır (Claude şeridi listeyi çıkaracak sorgu/rapor talimatını verir; gerçek
   veriye erişmez).
6. Kaydı açan birim: her dış etkiyi §10.2'deki kurala göre eski sisteme bir kez girer ve listede işaretler
   (YOL-D150).
7. Muhasebe (MUHM): girilen kayıtların mutabakatını yapar (YOL-D150).
8. GM: uzlaştırma listesi kapandığında Mikro'da devamı teyit eder.
9. Proje sahibi: 1 Şubat 2027 açılışı için yeni prova planını verir. Açılış 31.01.2027 bakiyeleriyle yapılır;
   Ocak sonunda gerçek veriyle yeni bir prova-2 başarılı olmadan geçilmez (YOL-D158).

**Çıkış kriterleri:** §10.2 listesinde her satır "eski sisteme girildi" ya da "gerekmez (gerekçe)" diye
işaretli; işaretlenmemiş satır yok; muhasebe mutabakatı fark 0; bildirim gereken cariler bildirildi.

**Kanıt/kayıt:** GM durdurma kararı ve saati; durdurma anı yedeğinin adı; imzalı uzlaştırma listesi; muhasebe
mutabakat tablosu; bildirim listesi.

### 10.2 Dış etki uzlaştırma tablosu

Temel kural: fiziksel, ticari veya finansal olay bir kez kaydedilir. Mikro'ya ya da mevcut sisteme aynı olay
ikinci kez yazılmaz; kopya hareket üretilmez (AGENTS.md mimari değişmezler, ALS-D135).

| Dış etki | Durum | Uzlaştırma | Sahip |
|---|---|---|---|
| e-Fatura / e-İrsaliye | Canlıda entegratör portalından kesilir; ETTN sistemde belgeyle eşlenir (YOL-D142; bu karar YOL-D96'daki Mikro entegratöründen kesimi canlı için günceller) | Kesilmiş belge geri alınmaz, geçerli kalır. ETTN ile Mikro'ya/mevcut sisteme aynı belge olarak bir kez girilir. İptal/iade yalnız mevzuatın normal yoluyla yapılır (YOL-D153) | Belgeyi kesen birim → MUHM |
| Mikro aktarımı | Aktarım dosyası ve fiş no geri yazımı **henüz yok** (İP-17 bekliyor; FNS-D138). Açılış kayıtları zaten aktarıma girmez (YOL-D156) | İP-17 gelene kadar: ERP'deki muhasebe fişleri (`/muhasebe/fisler`) listelenir; her fiş Mikro'ya bir kez elle girilir. İP-17 gelirse: fiş no'su geri yazılmış dosyalar Mikro'da var sayılır, geri yazılmamışlar tek tek kontrol edilir; ya aktarılır ya elle girilir, ikisi birden yapılmaz | MUH → MUHM |
| E-posta | Giden e-posta geri alınamaz | Yalnız belge veya ekstre gönderilmiş carilere satış veya finans birimi kısa bir bildirim yapar; bilgilendirme e-postaları için bildirim yapılmaz (YOL-D155). Liste audit/outbox kaydından çıkarılır | Satış veya finans birimi |
| Banka | ERP'de kaydedilen tahsilat ve ödemeler | Banka ekstresiyle karşılaştırılır; Mikro'da yoksa bir kez girilir (Uygulama ayrıntısı). Açılış çekinin banka tahsilinde ekstre eşleşmesi zaten elle yapılır (YOL-D119) | FIN → FINM |
| Stok hareketleri | Fiziksel olay gerçekleşmiştir | Sevk, kabul, transfer ve üretim kayıtları listelenir; mevcut sisteme ve Mikro'ya bir kez girilir | Kaydı açan birim (çoğunlukla OPM) |
| Çek/senet | Durum geçişleri ERP'de | Ciro, tahsil, iade listesi çıkarılır; Mikro portföyüne bir kez işlenir | FIN |

Geçiş sırasında (4 Ocak'tan önce) durdurulursa ERP kullanıma girmediği için bu tablonun çoğu boş çıkmalıdır; boş
olduğu yine de kontrol edilir ve kayda yazılır. 15 Ocak'tan sonra geri dönüş yoktur (YOL-D150);
o tarihten sonra çıkan sorun ERP içinde düzeltilir (Uygulama ayrıntısı, geri alınabilir).

### 10.3 Geri yükleme (restore) gerekirse

Gerçek geri yükleme `YEDEK_GERI_YUKLEME_RUNBOOK_v1.md` §7'ye göre yapılır. Başlatma kararı ve geri yüklenen
veritabanını kullanıcılara açma insan kapısıdır. Geri yükleme başarısızlığı durdurma koşuludur (YOL-D64).

## 11. Geçici istisna kaydı (YOL-D66)

Canlıya geçişte bilerek kabul edilen her istisna ERP iş kutusunda "geçici istisna" olarak tutulur. Süresi dolan
kayıt GM'ye uyarı olur. Kayıt kapanmadan ilgili prova veya kabul tamam sayılmaz (YOL-D66). UAT'deki P2 hataları
bu kayda girer (KAPANIS_PLANI §6).

**Ekran gelene kadar** (YOL-D146): kayıt, aşağıdaki kolonlarla tek bir paylaşımlı Excel
dosyasında tutulur. Dosyayı proje sorumlusu tutar; dosya depoya girmez. İş kutusu ekranı (İP-10'un K2 parçası,
kodda **henüz yok**) hazır olunca kayıtlar ekrana aktarılır. Excel'de süre uyarısı otomatik değildir; proje
sorumlusu her gün sonu toplantısında son tarihi geçen kayıtları GM'ye bildirir (Uygulama ayrıntısı, geri
alınabilir).

**Zorunlu alanlar (YOL-D66):** sahibi, son tarihi, etkilediği kayıt, onaylayan.
**Ek alanlar (Uygulama ayrıntısı, geri alınabilir):** kimlik, açılış tarihi, gerekçe, dayanak karar, durum
(Açık / Kapandı / Süresi doldu), kapanış kanıtı.

| Alan | SENTETIK örnek |
|---|---|
| Kimlik | GI-0001 |
| Başlık | Yedek geçici olarak aynı sunucuda (ayrı disk) |
| Gerekçe | Harici diskler geçiş döneminde devreye girmedi |
| Dayanak | YOL-D90, YOL-D97 |
| Etkilediği kayıt | Canlı veritabanı yedek kopyası |
| Sahibi | BT sorumlusu |
| Onaylayan | Genel Müdür |
| Açılış tarihi | Uygulama ayrıntısı |
| Son tarih | 30.12.2026 |
| Kapanış şartı | Harici diskler devrede ve test ortamına başarılı geri yükleme (YOL-D97) |
| Durum | Açık |

## 12. İlk iki hafta destek (4–15 Ocak 2027, iş günleri)

**Amaç:** İlk kullanım günlerinde sorunu aynı gün çözmek ve durdurma koşullarını izlemek (YOL-D64, YOL-D87).

**Düzen (YOL-D87):** SYS yedeği iki hafta destek koordinatörüdür (kullanıcı ve yetki sorunları). Her gün bir süreç
sahibi nöbetçidir; sıra satış/alış → operasyon → finans → muhasebe. Durdurma kararı GM'dedir. Gün sonunda kısa
durum toplantısı yapılır. Kişi–nöbet eşlemesi depo dışındadır.

**Günlük adımlar:**

1. SYS yedeği: sabah açılış kontrolü (giriş, sağlık ucu, gece yedeği).
2. MUHM: mizan ↔ alt defter farkına bakar; açıklanamayan para farkı varsa hemen GM'ye bildirir (FNS-D139).
   Günlük fark raporu **henüz yok** (İP-08 bekliyor); gelene kadar §5'teki elle karşılaştırma kullanılır.
3. Nöbetçi süreç sahibi: kullanıcı sorularını ve hataları kaydeder; P0/P1'i koordinatöre iletir.
4. Claude şeridi: P0/P1 düzeltmesini kod kapılarıyla hazırlar (K3'te iki bağımsız review sürer). Düzeltmenin
   canlıya dağıtılması (deployment) insan kapısıdır; proje sahibinin kararıyla yapılır.
5. BT sorumlusu: yedek ve disk değişimini izler (YOL-D97).
6. Gün sonu toplantısı: açık hatalar, geçici istisnalar (süresi geçenler GM'ye), durdurma koşulu var mı.

**İlk hafta yapılacak açılış işleri:** banka kredileri tek tek girilir (YOL-D93; açılış tarihli kayıt desteği
§14 A5); çek/senet dosyası yüklenemediyse vadesi ilk haftaya düşenlerden başlayarak tek tek girilir (YOL-D86);
avans mahsubu ayrı dilim olarak gelir (FNS-D155).

**Geç belge (YOL-D152):** 31.12.2026'dan sonra Mikro'ya giren 2026 tarihli belgenin cari ve
stok etkisi, YOL-D58'deki geç devir yoluyla onaylı düzeltme olarak ERP açılışına eklenir. Pencere 15 Ocak'ta
kapanır. Pencere **henüz yok** (İP-07 bekliyor); elle yol §14 A1.

**Çıkış kriterleri:** 15 Ocak'ta açık P0/P1 yok; geçici istisnaların hepsi sahipli ve tarihli; mizan ↔ alt defter
farkı 0; geç devir listesi kapandı; finans açılış dönemi kapatıldı (§4.1).

**Dur/devam:** Durdurma koşulu çıkarsa GM karar verir; 15 Ocak'a kadar §10 uygulanır.

## 13. İletişim ve yükseltme

| Konu | İlk muhatap | Yükseltme | Son karar |
|---|---|---|---|
| Giriş, kullanıcı, yetki | SYS yedeği (koordinatör) | BT sorumlusu | Proje sahibi (grant insan kapısı) |
| Sunucu, ağ, VPN, yedek | BT sorumlusu | GM | Proje sahibi |
| Açılış dosyası hatası | Dosya sahibi rolü | Onaycı rol | GM |
| Mutabakat farkı | MUHM | FINM | GM (durdurma) |
| Stok/sayım farkı | OPM | MUHM (değer) | GM |
| Kod hatası | Nöbetçi süreç sahibi | Claude şeridi | Proje sahibi (kapsam, dağıtım) |
| Takvim, kabul | Proje sorumlusu | Proje sahibi | Proje sahibi |
| Prova "tamam" | Proje sorumlusu (rapor) | GM | GM |
| Devam/dur | Koordinatör | GM | GM |

Kişi adları ve telefonlar bu tabloya yazılmaz; depo dışındaki nöbet listesinde tutulur (YOL-D87).

## 14. Canlıya geçiş açıkları (kodda henüz olmayanlar)

Aşağıdakiler runbook'un dayandığı ama kodda henüz olmayan parçalardır. Her biri birleşik iş listesindeki İP'ye
bağlıdır. 24 Aralık'a yetişmeyen zorunlu iş için YOL-D140 kuralı ve `NEEDS-SINAN` uygulanır. Elle yollar
**Uygulama ayrıntısı (geri alınabilir)**'dır.

| # | Eksik | İP / durum | Etkilediği adım | Elle yol (gelene kadar) |
|---|---|---|---|---|
| A1 | Geç devir penceresi (süre, "geç devir" işareti) | İP-07, bekliyor | §4.2 son paragraf, §12 geç belge | Kayıt, istisna listesine (§11) belge ve tutar bilgisiyle yazılır; pencere gelince girilir. 15 Ocak'a kadar gelmezse `NEEDS-SINAN` yazılır. |
| A2 | Mikro aktarım dosyası ve fiş no geri yazımı | İP-17, bekliyor (Mikro örnek dosyası bekleniyor) | §3 kural 2, §10.2 Mikro satırı | ERP fişleri listelenir; Mikro'ya bir kez elle girilir. |
| A3 | Açılış stok maliyeti giriş ekranı (tekil ve toplu) | Backend ucu var; ön yüzde yalnız onay kartı var | §4.2 #6, §6 adım 5, §8 adım 3 | Prova-1 maliyetsiz. Prova-2'ye yetişmezse YOL-D94/YOL-D140 kuralı uygulanır ve `NEEDS-SINAN` yazılır. |
| A4 | Stok değeri ↔ 150/153 sistem kontrolü ve onayı durdurma (YOL-D92 tolerans ayarı) | Kodda yok | §5 stok değeri satırı, fark adımı 4 | MUH elle hesaplar, MUHM imzalar; fark varsa onaycı onaylamaz. |
| A5 | Banka kredilerinde açılış tarihli, eski kullandırımlı kayıt | İP-04 kısmen (kasa/banka); kredi ekranı var, açılış tarihli giriş doğrulanmadı | §4.2 #14, §12 ilk hafta | İlk haftadan önce test ortamında bir kredi açılış tarihiyle denenir. Olmazsa YOL-D93'teki yol seçimi için `NEEDS-SINAN` yazılır. |
| A6 | ERP toplam dışa aktarımı, mutabakat aracı raporunda kontrol (`kind`/`measure`) başına satır sayısı, mizan ↔ alt defter aracı, günlük fark raporu, ERP'de yazmayı durdurma mekanizması | İP-08, bekliyor (prova-2 için gerekli) | §5, §10.1 adım 2, §12 adım 2 | §5'teki elle toplamlar ve imzalı kanıtlar; satır sayıları hazırlayanca iki CSV'den çıkarılır (§5); durdurma için API'yi durdurma (insan kapısı). |
| A7 | Geçici istisna iş kutusu ekranı | İP-10 K2 parçası, kodda yok | §11 | Paylaşımlı Excel (YOL-D146). |

## 15. Açık noktalar

Bu runbook için sorulan `NEEDS-SINAN` listesinin (Issue #1189 yorum 7737784337) bütün maddeleri yanıtlandı
(YOL-D145–YOL-D163; belgenin başındaki tur tablosu). Bu runbook'ta açık `NEEDS-SINAN` kalmadı. Yeni bir açık çıkarsa
Issue #1189'a `NEEDS-SINAN` olarak yazılır; yanıta kadar bu runbook tahminle doldurmaz.

Önceden açık olanlar (bu belge kapatmaz): TCMB kur kaynağı ve elle kur (YOL-D114); outbox dağıtıcısının açılması
(S14); RPO/RTO'nun gerçek geri yükleme ölçümüyle doğrulanıp kilitlenmesi, yedek saklama ve tesis dışı hedef
(`OPEN-017`, `OPEN-014`); kimlik sağlayıcı ve dış erişim (`OPEN-013`); e-Belge entegratör seçimi (`OPEN-016`,
YOL-D95); mevcut sistemin 2027 sonundaki arşiv/kapatma kararı (YOL-D154).
