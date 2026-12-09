# Design Lab — A2b devir özeti: inceleme hazırlığı, Kalite ↔ Ekonomik görsel farkı, "Dengeli" mod (9 Aralık 2026)

> **Durum: prototip ve ölçüm. Karar değildir.** Dal: `claude/goymen-design-lab-cicb91` (PR yok, CI çalışmaz).
> ERP koduna, ERP bağımlılıklarına ve `docs/ui/UI_DESIGN_SYSTEM.md`'ye dokunulmadı. Veri sentetik. npm paketi yok
> (kurulu Playwright + `/usr/bin/ffmpeg`).
>
> **Bütün FPS sayıları başsız (headless) Chromium 158'de, GPU olmadan, yazılımla çizimle, tek koşuda alındı.
> Gerçek donanım performansı DEĞİLDİR. Yalnız aynı makinede modlar arası göreli karşılaştırma olarak okunmalıdır.**
> Başsız Chromium'da `requestAnimationFrame` 60'ta tavan yapar; "60" = "bu ölçümde darboğaz görülmedi" demektir.

## 1. Yapılanlar

| İş | Sonuç | Dosya |
|---|---|---|
| Kalite / Ekonomik / RDP farkının CSS'ten çıkarılması | §2 | — |
| Görsel fark ölçümü (60 durum × 3 mod, SSIM/PSNR, bölge bazlı fark, fark görüntüsü) | §3 | `tools/visual-diff.js`, `measurements/2026-12-09-a2b-visual-diff.json` |
| Yeni mod `perf=balanced` ("Dengeli"): 2 teknik, mevcut modların davranışı değişmedi | §4 | `css/perf-balanced.css`, `index.html`, `js/app.js` (eksene bir değer) |
| FPS ölçümü (stok 10.000 satır + yönetici kaydırması + CPU yavaşlatma), kontrast | §5 | `tools/measure.js`, `measurements/2026-12-09-a2b-headless-chromium.json` |
| Bordo spatial L3 üçüncül metin kontrast düzeltmesi (3,70 → 4,65) | §6 | `css/spatial.css`, `js/screens.js` |
| Kullanıcı medyası (14 ekran görüntüsü, 5 kayıt MP4 + GIF) — depo dışında | §9 | `tools/media.js` |
| Duman testi: 10 ekran × 4 mod × 2 kompozisyon + stok etkileşimleri her modda | 80 yükleme, 0 hata | `tools/smoke.js` |

## 2. Modlar CSS'te tam olarak neyi değiştiriyor

| | **Kalite** (`perf=quality`, varsayılan) | **Ekonomik** (`perf=economy`) | **RDP / ince istemci** (`perf=rdp`) | **Dengeli** (`perf=balanced`, A2b yeni) |
|---|---|---|---|---|
| Arka plan `#backdrop` | Keskin (renk ağı ya da sahne SVG), filtre yok | Bir kez `filter: blur(42px) saturate(140%)` — statik katman, raster önbellekte kalır | Düz `--bg`, sahne SVG gizli | Bir kez `filter: blur(<seviyeye göre>) saturate(130–135%)`: klasikte kart yarıçapı (L2 10 px, L3 16 px), spatial'da pencere yarıçapı (L2 24 px, L3 34 px) |
| Ray / üst çubuk / Lab çubuğu `.g-nav` | Canlı `backdrop-filter: blur(--b-nav) saturate(--sat)` (L2 16 px/160 %, L3 26 px/170 %) | Yok | Yok, opak | Yok |
| Kartlar `.g-card` | Canlı blur (L2 10 px, L3 16 px) | Yok | Yok, opak | Yok |
| Yüzen/geçici `.g-over` (dock, çekmece, palet, AI, kolon menüsü, toplu işlem) | Canlı blur (L2 18 px, L3 26 px); L4'te dock'ta SVG kırılma | Yok | Yok, opak | **Canlı blur 12 px / 140 %** |
| Tablo `.g-table` | Opak; `table=glass` ise canlı blur | Yok | Opak | Yok |
| Spatial pencere `.app` | Canlı blur (L2 24 px, L3 34 px); iç yüzeyler blursuz yarı saydam | Yok | Opak, gölgesiz | Yok |
| Opaklık, kenar, gölge, yarıçap, iç parıltı | Seviyeye göre | **Kalite ile aynı** | Hepsi opak (`--a-*: 1`), gölge yok, iç parıltı yok | **Kalite ile aynı** |
| Geçişler | Seviyeye göre | Aynı | CSS geçişleri 0 ms | Aynı |

Sonuç: Ekonomik ve Dengeli modlarda yüzey opaklıkları Kalite ile aynıdır; bu yüzden **en kötü durum kontrastı üç modda birebir aynıdır** (ölçüldü, §6). Değişen yalnız yüzeyin "arkasında ne göründüğü"dür.

Bulgu (düzeltilmedi, not): RDP modu JS animasyonlarını (sayaç, grafik çizimi) kapatmaz; bunlar `motion` eksenine bağlı. RDP'de `motion=off` ile birlikte kullanılmalı. Ayrıca RDP + spatial'da pencere ve kartlar aynı beyazda ve gölgesiz; kart ayrımı yalnız 1 px çizgiye kalıyor (`10-performans-modlari-spatial-yonetici-L3.jpg`).

## 3. Görsel fark: Kalite ve Ekonomik gerçekte ne kadar farklı

**Yöntem.** Aynı URL, `motion=off`, 1440×900 @1x. Her durum Kalite / Ekonomik / Dengeli olarak çekildi. Canlı FPS sayacı gizlendi, seçili mod düğmesi nötrlendi. Kontrol: aynı durum Kalite'de iki kez çekildi → **SSIM 1,0000, PSNR 96,4 dB** (çizim deterministik). Metrikler: ffmpeg `ssim` / `psnr` (referans Kalite), `blend=difference` ile fark haritası. Bölge bazlı ortalama mutlak fark (0–255 parlaklık) sayfadan okunan dikdörtgenlerle hesaplandı. Bölgeler: *arka plan* (yüzeylerin arasında görünen zemin), *kabuk* (klasikte ray/üst çubuk; spatial'da pencere), *yüzeyler* (kart/tablo), *yüzenler* (dock, kolon menüsü, toplu işlem).

**Ortalama SSIM / PSNR (üç temanın ortalaması; 1,0 = Kalite ile aynı):**

| Ekran | Kompozisyon | Seviye | Sahne zemini: Ekonomik | Sahne: Dengeli | Renk ağı zemini: Ekonomik | Renk ağı: Dengeli |
|---|---|---|---|---|---|---|
| Yönetici | Klasik | L2 | 0,9861 / 31,5 dB | 0,9909 / 35,6 dB | 0,9964 / 41,4 dB | 0,9971 / 42,8 dB |
| Yönetici | Klasik | L3 | 0,9766 / 29,8 | 0,9835 / 32,5 | 0,9915 / 38,3 | 0,9943 / 39,1 |
| Yönetici | Spatial | L2 | 0,9937 / 36,2 | 0,9953 / 38,5 | 0,9972 / 43,2 | 0,9979 / 44,5 |
| Yönetici | Spatial | L3 | 0,9927 / 35,5 | 0,9936 / 36,3 | 0,9964 / 41,6 | 0,9968 / 42,0 |
| Stok | Klasik | L2 | 0,9910 / 32,1 | 0,9931 / 35,8 | 0,9984 / 41,9 | 0,9988 / 43,5 |
| Stok | Klasik | L3 | 0,9845 / 30,4 | 0,9868 / 32,7 | 0,9956 / 39,0 | 0,9961 / 39,4 |
| Stok | Spatial | L2 | 0,9949 / 36,6 | 0,9960 / 38,8 | 0,9977 / 43,9 | 0,9982 / 44,9 |
| Stok | Spatial | L3 | 0,9941 / 36,0 | 0,9946 / 36,8 | 0,9971 / 42,3 | 0,9973 / 42,5 |
| **Örtüşme:** yönetici kaydırılmış (dock içeriğin üstünde) | Klasik | L3 | 0,9765 / 31,0 | 0,9864 / 34,1 | — | — |
| **Örtüşme:** yönetici kaydırılmış | Spatial | L3 | 0,9914 / 35,3 | 0,9935 / 36,5 | — | — |
| **Örtüşme:** stok, kolon menüsü + toplu işlem çubuğu tablonun üstünde | Klasik | L3 | 0,9773 / 30,2 | 0,9866 / 32,7 | — | — |
| **Örtüşme:** stok, kolon menüsü + toplu işlem | Spatial | L3 | 0,9707 / 29,2 | 0,9776 / 29,4 | — | — |

En düşük tekil değer: Ekonomik, yönetici klasik L3 koyu sahne, SSIM 0,9666. Tema bazında ayrıntı JSON'dadır. **Dengeli, 60 durumun 60'ında Kalite'ye Ekonomik'ten daha yakın** çıktı (SSIM).

**Fark nerede toplanıyor (bölge bazlı ortalama mutlak fark, sahne zemini):**

- **Yüzeylerin arasındaki zemin.** Klasik ekranda alanın yalnız %12–19'u, ama Ekonomik farkının %52–72'si burada. Ortalama fark 8–10/255. Kalite'de zemin keskindir, ancak cam yüzeyin altında buzlanır. Ekonomik'te her yer 42 px bulanık. Kalite'deki "keskin zemin – buzlu kart" zıtlığı Ekonomik'te kaybolur. Dengeli'de bu bölgedeki fark 2,8–3,8'e iner (daha küçük statik yarıçap).
- **Kartların içi.** Klasik yönetici ekranında Ekonomik 1,3–1,9, Dengeli 0,3–0,4. Kalite kartın arkasını 10–16 px ve %160–170 doygunlukla buzlar; Ekonomik 42 px'lik soluk zemin gösterir.
- **Spatial pencere.** Fark çok küçük (SSIM ≥ 0,989). Pencere neredeyse bütün ekranı kaplar ve iç yüzeyler her modda blursuzdur. Fark yalnız 18 px'lik dış kenarda (alanın %5'i) ve renk doygunluğunda kalır.
- **Yüzen yüzeyler (asıl "canlı cam" farkı).** Statik ekranda dock'un altında yalnız sabit zemin olduğundan fark küçük (≈1). İçerik kaydırılıp dock'un ya da menünün altından geçtiğinde, Ekonomik'te dock/menü altındaki **metin keskin ve okunur kalır**, Kalite'de buzlanır. Kaydırılmış yönetici ekranında dock bölgesi farkı 7,0'dır (`06-yonetici-scrolled-classic-L3-dark-scene.jpg`). Dengeli bu farkı 0,5'e indirir, çünkü yüzenlerde canlı blur korunur. Spatial kolon menüsünde fark 9,6 → 7,3: Dengeli 12 px, Kalite 26 px yarıçap kullanır.
- **Renk ağı zemininde** (varsayılan) fark daha da küçüktür (SSIM ≥ 0,987), çünkü zemin zaten yumuşak degradedir; bulanıklaştırmak az şey değiştirir. Fark en çok "Sahne" zemininde görünür.

**Okuma.** Statik bir karede Kalite ile Ekonomik arasındaki fark küçük ve büyük ölçüde zemin keskinliğinden ibarettir. Kalite'yi "premium" yapan iki şey var: (1) yüzeylerin arasındaki keskin zemin ile buzlu yüzey arasındaki zıtlık, (2) içerik bir cam yüzeyin altından geçerken buzlanması. Ekonomik ikisini de kaybeder. Dengeli birinciyi kısmen, ikinciyi yüzen yüzeylerde geri getirir. Bunlar ölçümdür. Hangisinin "yeterince premium" olduğu kullanıcı değerlendirmesidir.

## 4. Dengeli mod (`perf=balanced`) — daha düşük maliyetle premium görünüm araştırması

Dayanak ilkesi (bilinen tasarım sistemi yaklaşımı, kaynak kopyası yok): Fluent'in **Mica** yaklaşımında uzun ömürlü taban yüzey, bir kez örneklenmiş bulanık zemin kullanır. **Acrylic**, yani canlı blur, yalnız geçici ve hafif kapanan yüzeylere (menü, açılır panel) ayrılır. Ölçümle desteklenen gerekçe: Chromium'da canlı `backdrop-filter`, altındaki ya da içindeki içerik her değiştiğinde yeniden hesaplanır ve maliyeti alan × yarıçapla büyür. Statik bir katmanın `filter` sonucu ise önbellekte kalır (Ekonomik'in 60 FPS'i bunu doğrular).

**Teknik 1 — seviyeye ayarlı statik buz.** Zemin bir kez bulanıklaştırılır. Yarıçap, Kalite'de o yüzeyin kullandığı yarıçaptır (klasik: kart, spatial: pencere). Ekonomik'in sabit 42 px'i kullanılmaz. Taban yüzeylerde canlı blur yoktur. Yarıçap taraması (SSIM, Kalite'ye benzerlik, 16 durum ortalaması): 8 px 0,9900 · 20 px 0,9900 · 28 px 0,9896 · 42 px 0,9881 (Ekonomik 0,9878). Fark küçük ama tutarlı. Kart/pencere yarıçapına eşlemek en ilkeli seçimdir.

**Teknik 2 — yalnız yüzen/geçici yüzeyde küçük yarıçaplı canlı blur** (`.g-over`: 12 px, %140). Dock ve menüler kaydırılan içeriğin üstünde buzlanmaya devam eder.

**Denenip çıkarılanlar** (Kalite'ye benzerliği düşürdü):

- SVG feTurbulence grain: koyu temada gürültü gibi göründü. Ortalama SSIM 0,990 → 0,978. Grain her çekimde aynı çizilmediği için bu değer yaklaşıktır.
- Beyaz üst kenar parıltısı: 0,9907 → 0,9876, koyu temada belirgin.

Kalite'ye en yakın görünüm, Kalite'de olmayan bir doku eklememekle elde ediliyor.

**Ayrıca denenmedi:** `contain: paint`. Ölçümde Dengeli zaten tavanda (60) olduğu için ek yararı bu düzenekte ölçülemezdi.

## 5. FPS ölçümü (başsız Chromium 158, GPU yok, tek koşu, 1440×900, açık tema, "Sahne" zemini — YALNIZ GÖRELİ)

**Stok, 10.000 satır, 3 sn programlı kaydırma (FPS):**

| Kompozisyon | Tablo | Kalite L0 | Kalite L2 | Kalite L3 | Dengeli L2 | Dengeli L3 | Ekonomik L2 | Ekonomik L3 | RDP L2 | RDP L3 |
|---|---|---|---|---|---|---|---|---|---|---|
| Klasik | Opak | 61 | 42 | 41 | 60 | 60 | 61 | 60 | 60 | 60 |
| Klasik | Cam | 60 | 20 | 20 | 60 | 60 | 60 | 61 | 60 | 60 |
| Spatial | Opak | 60 | 17 | 16 | 60 | 60 | 60 | 60 | 60 | 60 |
| Spatial | Cam | 61 | 17 | 16 | 60 | 60 | 60 | 60 | 60 | 61 |

**Yönetici ekranı, ana alan kaydırması (dock görünür: klasik L3 ve spatial), FPS:**

| Kompozisyon | Kalite L2 | Kalite L3 | Dengeli L2 | Dengeli L3 | Ekonomik L2 | Ekonomik L3 | RDP L2 | RDP L3 |
|---|---|---|---|---|---|---|---|---|
| Klasik | 22 | 19 | 61 | 60 | 60 | 60 | 61 | 60 |
| Spatial | 15 | 15 | 61 | 61 | 61 | 61 | 60 | 60 |

**Ek: CPU yavaşlatma (CDP `setCPUThrottlingRate`, yalnız ana iş parçacığı; raster/compositor yavaşlamaz — yavaş istemci benzetimi değildir):**

| Durum | ×4 Kalite | ×4 Dengeli | ×4 Ekonomik | ×4 RDP | ×8 Kalite | ×8 Dengeli | ×8 Ekonomik | ×8 RDP |
|---|---|---|---|---|---|---|---|---|
| Stok spatial L2 | 15 | 26 | 26 | 27 | 11 | 13 | 12 | 13 |
| Stok klasik L3 | 25 | 26 | 27 | 29 | 12 | 13 | 12 | 13 |
| Yönetici spatial L2 | 17 | 60 | 58 | 60 | 18 | 61 | 60 | 61 |
| Yönetici klasik L3 | 19 | 61 | 60 | 60 | 20 | 61 | 61 | 61 |

Uzun görev: hiçbir koşuda 0. Sayfa hatası: 0. DOM'da en fazla 30 satır (sanal kaydırma).

**Okuma (göreli):**

- Önceki "Ekonomik ≈60, Kalite 15–20" sonucu yinelendi.
- Kalite'nin düşüşü canlı blurun **kayan içerikle aynı birleştirme katmanında** olmasından gelir: spatial pencere, cam tablo, kart ızgarası.
- Dengeli bu düzenekte Ekonomik'ten ayırt edilemiyor; yüzen yüzeylerdeki 12 px canlı blur ölçülebilir maliyet getirmedi.
- CPU ×4'te stok kaydırması ana iş parçacığına (sanal satır çizimi) bağlanıyor ve Dengeli/Ekonomik/RDP birbirine yakın (26–29). Fark tek koşunun gürültüsü içinde.
- Bunlar GPU'lu bir dizüstünde ya da RDP üzerinden aynı sırayla görünmeyebilir. RDP'de asıl maliyet ekran güncellemesinin ağ üzerinden kodlanmasıdır; bulanık ve hareketli alanlar orada da pahalı olabilir.

## 6. Kontrast ve bordo düzeltmesi

- Dengeli/Ekonomik/Kalite canlı CSS'ten okunan opaklıklarla aynı kontrastı verir (`spatialLive`, `classicLive`). Dengeli modun kendine özgü bir kontrast riski yoktur.
- **Bordo + spatial L3/L4:** iç yüzey %42 → **%72** (`spatial.css`, yalnız bordo + spatial L3/L4; `--a-in` yalnız spatial kurallarında okunur). Etkin opaklık %74,5 → %87,7. Üçüncül metin en kötü durumda **3,70 → 4,65:1** ✓ (ölçüldü). Bedeli: bordo L3 spatial iç yüzeyleri görünüşte L2'ye yaklaşır. Cam seviyeleri ekranındaki spatial tablo bu değeri `*` ile gösterir.
- Spatial bordo L2: 4,52 (sınırda geçer, değiştirilmedi).
- **Açık kalan (öneri, uygulanmadı, U-3):** klasik kabukta bordo L2 kart 4,22, L3 3,29; açık tema L3 kart 4,30. Daha geniş seçenek, bordo `--ink-3`'ü `#74615a` → `#665249` koyulaştırmak (hesap: spatial L3 4,65, klasik L2 5,30, klasik L3 4,13 — hâlâ ✗). Bu, bütün bordo ekranlarının metin tonunu değiştirir; kullanıcı kararıdır.

## 7. Öneri (bağlayıcı değil) — gerçek donanımda neyin değerlendirileceği

1. **Varsayılan aday: Dengeli.** Başsız ölçümde Ekonomik ile aynı kare hızı, görselde Kalite'ye her durumda Ekonomik'ten yakın. Kayan içerik üstünde dock/menü buzlanması korunur.
2. **Yedek: Ekonomik**, Dengeli gerçek cihazda yüzen yüzeylerde takılırsa. **RDP modu** ince istemci/uzak masaüstü için ayrı tutulur.
3. **Kalite** yalnız güçlü GPU'lu cihazda ve opak tabloyla anlamlı olabilir. Spatial + Kalite + yoğun tablo başsız ölçümde en kötü durum (15–17).

**Gerçek donanım ölçüm protokolü:**

- **Cihazlar:** (a) ofis Windows dizüstü (tümleşik GPU), (b) masaüstü (ayrık GPU varsa), (c) RDP/ince istemci oturumu (RemoteFX/GPU yok), (d) fabrika terminali (varsa).
- **Tarayıcı:** Chrome ve Edge'in o günkü kararlı sürümleri (`chrome://version` ve `edge://version` kaydedilir), donanım hızlandırma açık ve kapalı (Ayarlar → Sistem; `chrome://gpu` çıktısı kaydedilir).
- **Pencere:** tam ekran 1920×1080 ve 1366×768, ölçek %100 ve %125.
- **Senaryo** (her mod: quality, balanced, economy, rdp; L2 ve L3; klasik ve spatial):
  - Stok ekranında "10.000 satır" → tablo içinde fare tekerleği ya da sürükleme çubuğu ile 10 sn kaydırma.
  - Yönetici ekranında 10 sn yukarı-aşağı kaydırma.
- **Araçlar:** sayfadaki FPS/Uzun görev sayacı + DevTools → Performance (kayıt, "Frames" ve "Main" izleri) + DevTools → Rendering → **Frame Rendering Stats (FPS meter)**.
- **Tekrar:** her hücre **3 koşu, medyan** raporlanır. Arada sayfa yenilenir, diğer sekmeler kapatılır, güç modu "en iyi performans".
- **RDP için ek:** istemci tarafında akıcılık gözlemi ve sunucuda CPU/ağ kullanımı (Görev Yöneticisi). Bulanık zeminin RDP sıkıştırmasına etkisi ayrıca not edilir.
- **Görsel değerlendirme:** Sinan aynı cihazda dört modu yan yana (`#yanyana` ya da sekmeler) değerlendirir. Tercih ve "fark ediyor musunuz?" sorusu kaydedilir.

## 8. Kullanıcı inceleme rehberi

Çalıştırma (depo kökünden): `python3 -m http.server 8765` → taban adres `http://localhost:8765/prototypes/goymen-design-lab/index.html`.

URL parametreleri (gerçek adlar, `js/app.js`): `layout=classic|spatial` · `theme=light|dark|burgundy` · `glass=0..4` · `density=compact|standard|comfortable` · `motion=on|off` · `perf=quality|balanced|economy|rdp` · `backdrop=mesh|scene|plain` · `table=opaque|glass`. Ekranlar (hash): `#yonetici`, `#stok`, `#temalar`, `#yanyana`, `#deney`; yer tutucular `#finans`, `#uretim`, `#siparis`, `#komuta`, `#mobil`. URL'de bir eksen varsa kayıtlı ayar yok sayılır.

| Ne denenir | Bağlantı (taban adrese eklenir) |
|---|---|
| Spatial Premium Glass yönetici ekranı | `?layout=spatial&theme=light&glass=2&backdrop=scene#yonetici` |
| Aynısı, koyu L3 | `?layout=spatial&theme=dark&glass=3&backdrop=scene#yonetici` |
| Klasik kabuk | `?layout=classic&theme=light&glass=2#yonetici` |
| Temalar | `theme=light` / `theme=dark` / `theme=burgundy` |
| Cam seviyeleri L0–L4 | `?layout=spatial&glass=0` … `glass=4` (`#temalar` ekranında beş seviye yan yana + kontrast tabloları) |
| Performans modları (aynı ekranda sırayla) | `?layout=spatial&glass=3&backdrop=scene&perf=quality#yonetici`, sonra `perf=balanced`, `perf=economy`, `perf=rdp` |
| **Farkı görmek için:** ekranı aşağı kaydırıp dock'un altından geçen metne bakın | `?layout=classic&glass=3&backdrop=scene&theme=dark&perf=quality#yonetici` ↔ `perf=economy` ↔ `perf=balanced` |
| Yoğun stok tablosu, 10.000 satır, FPS sayacı | `?layout=spatial&glass=2&backdrop=scene&perf=quality#stok` → "10.000 satır" → tabloda kaydırın, sağ üstteki FPS'e bakın; `perf=balanced` ile tekrarlayın |
| Filtreler | `#stok`: arama kutusu, depo seçimi, durum çipleri (Serbest/Rezerve/…) |
| Kayıtlı görünümler | `#stok`: "Görünüm" listesi (hazır 4 görünüm), ad yazıp "Görünümü kaydet" (★), "Sil" |
| Kolon seçimi | `#stok`: "Kolonlar (n/11)" |
| CSV dışa aktarım | `#stok`: "CSV dışa aktar (görünür satırlar)" → `etiketler-SENTETIK-<n>.csv` (UTF-8 BOM, `;`) |
| Üç tema yan yana | `?layout=spatial&glass=2&backdrop=scene#yanyana` (üstte Yönetici/Stok/Cam seviyeleri) |
| Cam tablo yüzeyi | `&table=glass` |
| Hareket açık/kapalı | `&motion=on` / `&motion=off` |

## 9. Medya (depo dışında; telefonda izlemek için)

Kök: `/tmp/claude-0/s/699194464780/scratchpad/lab-a2b/media/` (geçici scratchpad; yeniden üretmek için `node prototypes/goymen-design-lab/tools/media.js <klasör>` ve `tools/visual-diff.js <klasör>`).

**Ekran görüntüleri** (1440×900, deviceScaleFactor 2, JPEG):

- `/tmp/claude-0/s/699194464780/scratchpad/lab-a2b/media/screens/01-yonetici-spatial-L2-acik-kalite.jpg`
- `/tmp/claude-0/s/699194464780/scratchpad/lab-a2b/media/screens/01b-yonetici-spatial-L3-koyu-kalite.jpg`
- `/tmp/claude-0/s/699194464780/scratchpad/lab-a2b/media/screens/02-yonetici-klasik-L2-acik.jpg`
- `/tmp/claude-0/s/699194464780/scratchpad/lab-a2b/media/screens/03-stok-filtreler.jpg`
- `/tmp/claude-0/s/699194464780/scratchpad/lab-a2b/media/screens/04-stok-kayitli-gorunumler.jpg` (yerel açılır liste ekran görüntüsüne girmediği için liste kutusu olarak açıldı)
- `/tmp/claude-0/s/699194464780/scratchpad/lab-a2b/media/screens/05-stok-kolon-secimi.jpg`
- `/tmp/claude-0/s/699194464780/scratchpad/lab-a2b/media/screens/06-csv-disa-aktarim-ilk-satirlar.jpg`
- `/tmp/claude-0/s/699194464780/scratchpad/lab-a2b/media/screens/07-uc-tema-yan-yana-yonetici.jpg`
- `/tmp/claude-0/s/699194464780/scratchpad/lab-a2b/media/screens/07b-uc-tema-yan-yana-stok.jpg`
- `/tmp/claude-0/s/699194464780/scratchpad/lab-a2b/media/screens/08-tema-cam-karsilastirma-acik.jpg`
- `/tmp/claude-0/s/699194464780/scratchpad/lab-a2b/media/screens/08b-kontrast-tablolari-bordo.jpg`
- `/tmp/claude-0/s/699194464780/scratchpad/lab-a2b/media/screens/09-tema-x-cam-izgarasi-spatial.jpg` (3 tema × L0–L4)
- `/tmp/claude-0/s/699194464780/scratchpad/lab-a2b/media/screens/10-performans-modlari-spatial-yonetici-L3.jpg` (2×2: Kalite/Dengeli/Ekonomik/RDP)
- `/tmp/claude-0/s/699194464780/scratchpad/lab-a2b/media/screens/10-performans-modlari-klasik-stok-L3.jpg`

**CSV:**

- `/tmp/claude-0/s/699194464780/scratchpad/lab-a2b/media/etiketler-SENTETIK-44.csv`
- İlk satırlar: `/tmp/claude-0/s/699194464780/scratchpad/lab-a2b/media/csv-ilk-satirlar.txt`

```
Etiket;Ürün;Ebat;Kalite;Adet;Kg;Depo;Lok.;Yaş (gün);Durum
ET-26169903;Galvaniz boru;Ø60,3x2,9;S355J2;45;2852;Mamul saha A;F-10;135;Serbest
ET-26180437;Galvaniz boru;Ø42,4x2,5;S235JR;147;10173;Mamul saha A;B-3;109;Serbest
ET-26188846;Galvaniz boru;Ø60,3x2,9;S235JR;182;2280;Mamul saha A;C-17;131;Serbest
```

(Filtre: "boru" + Mamul saha A + Serbest, "Boy (mm)" kolonu gizli → 44 satır.)

**Kayıtlar** (Playwright, 1280×800; MP4 H.264 crf 28 + GIF ≤ 4 MB; başsız ve GPU'suz, akıcılık gerçek cihazı temsil etmez):

| Kayıt | MP4 | GIF |
|---|---|---|
| (a) Yönetici, spatial, animasyon açık, 10,4 sn | `/tmp/claude-0/s/699194464780/scratchpad/lab-a2b/media/video/a-yonetici-spatial-animasyon.mp4` (1,1 MB) | `…/video/a-yonetici-spatial-animasyon.gif` (3,4 MB) |
| (b) Stok 10.000 satır kaydırma, Kalite ↔ Ekonomik yan yana, 8 sn (sayfadaki FPS sayacı görünür) | `/tmp/claude-0/s/699194464780/scratchpad/lab-a2b/media/video/b-stok-kaydirma-kalite-vs-ekonomik.mp4` (0,4 MB) | `…/video/b-stok-kaydirma-kalite-vs-ekonomik.gif` (3,6 MB) |
| (b2) Aynı kaydırma, Dengeli, 8 sn | `/tmp/claude-0/s/699194464780/scratchpad/lab-a2b/media/video/b2-stok-kaydirma-dengeli.mp4` (0,9 MB) | `…/video/b2-stok-kaydirma-dengeli.gif` (3,7 MB) |
| (c) Filtre + kayıtlı görünüm + kolon + CSV, 12 sn (sondaki dosya kutusu kayıt betiğinin gösterimidir, uygulamanın parçası değildir) | `/tmp/claude-0/s/699194464780/scratchpad/lab-a2b/media/video/c-gorunum-filtre-csv.mp4` (0,4 MB) | `…/video/c-gorunum-filtre-csv.gif` (1,3 MB) |
| (d) Klasik ↔ spatial ve tema/cam geçişi, 12 sn | `/tmp/claude-0/s/699194464780/scratchpad/lab-a2b/media/video/d-kompozisyon-tema.mp4` (1,0 MB) | `…/video/d-kompozisyon-tema.gif` (2,5 MB) |

**Görsel fark:**

- 60 karşılaştırma görseli (2×2: Kalite · Ekonomik · Dengeli · Fark ×4): `/tmp/claude-0/s/699194464780/scratchpad/lab-a2b/media/diff/cmp/*.jpg`
- Ham PNG ve fark haritaları: `/tmp/claude-0/s/699194464780/scratchpad/lab-a2b/media/diff/png/`

Depoda yalnız seçilmiş 9 küçük görsel var (toplam ≈0,85 MB): `measurements/2026-12-09-a2b-shots/`.

## 10. Doğrulanmayanlar

- Gerçek cihazda ölçüm yok (§7 protokolü bekliyor). Kullanıcı değerlendirmesi yok.
- Safari/Firefox denenmedi. Firefox'ta `backdrop-filter` davranışı ve maliyeti farklı olabilir.
- Başsız Chromium'un yazılım çizimi, GPU'lu Chromium ile piksel düzeyinde aynı olmayabilir. SSIM değerleri bu ortamın değerleridir.
- axe ve ekran okuyucu turu bu aşamada yapılmadı (A8).
