# Göymen Design Lab — Premium Glass ve Data Intelligence (prototip)

> **Durum: ÖNERİ / prototip — karar değildir.** Bu klasör ERP uygulamasından tamamen
> yalıtılmıştır: `src/` altındaki hiçbir dosyaya bağlanmaz, hiçbir ERP bağımlılığını
> değiştirmez, npm paketi kullanmaz, ağ çağrısı yapmaz. Tüm veriler sentetiktir
> (müşteriler `M-0xx` kodlu, kişi adı yok). Üretim ERP'sine Premium Glass dönüşümü
> uygulanmaz; buradaki bulgular ayrı bir UI kararına girdi olur
> (`docs/ui/UI_DESIGN_SYSTEM.md` satır 8 ve 31 bugün dekoratif stili, ağır gölgeyi ve geniş degradeyi reddeder).

## Çalıştırma

```bash
# depo kökünden (fontlar src/frontend/goymen-erp-web/src/assets/fonts altından okunur)
python3 -m http.server 8765
# tarayıcı: http://localhost:8765/prototypes/goymen-design-lab/index.html
```

Bağımlılık yok: vanilla JS (klasik `<script>`), CSS değişkenleri, inline SVG.
Lisans/sürüm/güvenlik onayı gerektiren yeni paket eklenmedi.

## Eksenler (üst kontrol çubuğu, `Ctrl K` komut paleti, URL parametresi)

| Eksen | Değerler | URL |
|---|---|---|
| Kompozisyon | Klasik kabuk · Spatial pencere (V25 yönünde özgün yorum: bulanık sahne üstünde tek pencere, ikon rayı, alt dock, iç yüzeylerde blur yok) | `layout=classic\|spatial` |
| Tema | Açık · Koyu · Bordo | `theme=light\|dark\|burgundy` |
| Cam seviyesi | L0 Opak Enterprise · L1 Soft · L2 Premium · L3 Spatial · L4 Kontrollü Liquid | `glass=0..4` |
| Veri yoğunluğu | Sıkı 30 px · Standart 36 px · Rahat 44 px satır | `density=compact\|standard\|comfortable` |
| Animasyon | Açık · Kapalı (`prefers-reduced-motion` izlenir) | `motion=on\|off` |
| Performans | Kalite (canlı `backdrop-filter`) · Dengeli (A2b: seviyeye ayarlı statik bulanık zemin + yalnız yüzen yüzeylerde 12 px canlı blur) · Ekonomik (önceden bulanıklaştırılmış arka plan, canlı blur yok) · RDP/ince istemci (opak, gölgesiz, hareketsiz) | `perf=quality\|balanced\|economy\|rdp` |
| Arka plan | Renk ağı · Sahne (zorlu, yoğun) · Düz | `backdrop=mesh\|scene\|plain` |
| Tablo yüzeyi | Opak · Cam | `table=opaque\|glass` |

Stok ekranına A2'de eklenenler (İP-21 yönünde, yalnız tarayıcıda ve sentetik): hazır + kullanıcı kayıtlı görünümleri, kolon seçimi, görünür satırların `;` ayraçlı UTF-8 CSV dışa aktarımı (dosya adı `etiketler-SENTETIK-<n>.csv`). ERP'de görünüm sunucuda saklanır, dışa aktarım yetki ve denetim kaydı ister. Spatial kompozisyonda yoğun stok ekranında yüzen dock gizlenir (son satırları örtüyordu).

URL'de herhangi bir eksen varsa kayıtlı ayarlar yok sayılır (ölçüm ve paylaşım tekrarlanabilir).

## Ekranlar

| # | Ekran | Durum |
|---|---|---|
| 1 | Yönetici özeti (V25 yönünde özgün Spatial) — KPI kartları, 60 günlük üretim/sevk grafiği, onaylar, yaşlandırma, hat bazında üretim, riskler, AI öneri kartı | **İlk teslimat** |
| 4 | Yoğun stok tablosu + etiket çekmecesi — 1.000/10.000 satır sanal kaydırma, sıralama, arama, depo/durum filtresi, klavye (↑↓ Enter Boşluk Esc), toplu işlem çubuğu, "görünür satır toplamı — şirket toplamı değildir" uyarısı, etiket önizleme ve iz sürme | **İlk teslimat** |
| — | Tema ve cam karşılaştırması — aynı içerik L0–L4, tarayıcıda hesaplanan en kötü durum kontrastı, tema × seviye tablosu ve eşik opaklık | **İlk teslimat** |
| 6 | Friday tarzı özgün AI paneli — betikli cevaplar, durum animasyonları, yerel AI-D64 ön kontrol demosu, bas-konuş simülasyonu (mikrofon açılmaz) | İlk teslimat (panel) |
| — | Üç tema yan yana — aynı ekran (yönetici/stok/cam seviyeleri) üç temada, etkileşimli, Lab kontrolleri üçüne birden uygulanır (`embed=1` kopyalar kayıtlı ayarı değiştirmez) | **A2** |
| — | Liquid Glass deneyi — CSS buzlu cam vs SVG `feDisplacementMap` kırılma, sürüklenebilir mercek | İzole deney |
| 2, 3, 5, 7, 8 | Finans/nakit, Üretim Intelligence, Sipariş girişi, AI Command Center, Mobil | Faz L2 (yer tutucu; aynı bileşenlerle) |

Her KPI kartı kaynağını gösterir: **Uç nokta var** / **Toplama portu gerekli** /
**Kararla tanımlı, uç nokta yok** (EK-26 FormulaId bekliyor). Kartlardaki sayılar
sentetiktir; ERP'de aynı sayı yalnız ortak deterministik KPI servisinden gelir.

## Ölçümler

`tools/measure.js` (Playwright, depoda kurulu olanı kullanır):

```bash
node prototypes/goymen-design-lab/tools/measure.js <çıktı-klasörü> [--shots]
```

Son koşu: `measurements/2026-12-09-headless-chromium.json` (Chromium 158, başsız, GPU'suz).

**Kontrast (en kötü durum alt sınırı, üçüncül metin, ≥4,5 gerekir):**

| Tema | L0 | L1 | L2 | L3/L4 | Eşik kart opaklığı |
|---|---|---|---|---|---|
| Açık | 5,81 | 5,50 | 4,92 | 4,30 ✗ | %73 |
| Koyu | 6,39 | 6,13 | 5,58 | 4,92 | %59 |
| Bordo | 5,66 | 5,15 | 4,22 ✗ | 3,29 ✗ | %86 |

Ana ve ikincil metin bütün tema/seviyelerde ≥4,5 geçer. Sonuç: "%72 evrensel kural"
değil; eşik temaya göre %59–%86 arasında değişir. Bordo temada L2 ve üstünde içerik
yüzeyi ya daha opak olmalı ya da üçüncül metin tonu koyulaştırılmalı.

**Kaydırma (10.000 satır, 3 sn programlı kaydırma, FPS — yalnız göreli):**

| Tablo | Performans | L0 | L2 | L3 |
|---|---|---|---|---|
| Opak | Kalite | 60 | 56 | 43 |
| Cam | Kalite | 61 | 26 | 23 |
| Opak / Cam | Ekonomik | 61 | 61 | 60–61 |
| Opak / Cam | RDP | 60–61 | 61 | 61 |

Uzun görev: hiçbir koşuda 0. DOM'da en fazla 31 satır (sanal kaydırma).
Başsız Chromium yazılımla çizer (GPU yok); bu, GPU'suz ince istemci/RDP için kötü
durum yaklaşımıdır, gerçek cihaz ölçümünün yerini tutmaz. Çıkarım: yoğun tabloda canlı
`backdrop-filter` en pahalı kalemdir; tablo opak + kabuk cam, ya da "Ekonomik" mod
(önceden bulanıklaştırılmış zemin) tam kare hızını korur.

## Sınırlar

- Gerçek AI/STT/TTS çağrısı yoktur. AI paneli betiklidir; AI-D64 kontrolü burada
  yalnız görsel demodur (gerçek kontrol backend'de, yerel ve ana veriyle).
- WebGL yoktur. L4 SVG kırılması yalnız Chromium'da çizilir ve yalnız dock/raya uygulanır.
- CodeXR veya başka ücretli kaynaktan kod kopyalanmamıştır; V25/V30/V58/V60/V63/V64/
  Friday yalnız ilke olarak (katmanlama, mekânsal pencere, dock, durum orb'u) referanstır.

## A2 ölçümü (9 Aralık 2026) — `measurements/2026-12-09-a2-headless-chromium.json`

Tek koşu, başsız Chromium 158, GPU'suz, 1440×900, arka plan "Sahne" (zorlu). **FPS yalnız modlar arası göreli karşılaştırmadır**; mutlak değer ve gerçek istemci davranışı değildir. Ekran görüntüleri: `measurements/2026-12-09-a2-shots/`.

**10.000 satır kaydırma, FPS (açık tema):**

| Kompozisyon | Tablo | Kalite L0 | Kalite L2 | Kalite L3 | Ekonomik L2/L3 | RDP L2/L3 |
|---|---|---|---|---|---|---|
| Klasik | Opak | 61 | 45 | 36 | 60 / 60 | 61 / 61 |
| Klasik | Cam | 60 | 20 | 19 | 60 / 61 | 60 / 61 |
| Spatial | Opak | 61 | 16 | 15 | 61 / 61 | 60 / 61 |
| Spatial | Cam (blursuz yarı saydam) | 60 | 20 | 18 | 60 / 60 | 60 / 61 |

Bulgular:

- **[Ö] Hipotez desteklenmedi:** "Blur yalnız pencerede, iç kartlar blursuz" düzeni, canlı blur açıkken (Kalite) yoğun tabloda klasik kabuktan daha yavaş (L2: 16 vs 45 FPS). Çıkarım: kaydırılan içerik büyük bir `backdrop-filter` katmanının içinde olduğu için her karede yeniden birleştirme gerekiyor.
- **[Ö] Ekonomik mod** (arka plan bir kez önceden bulanıklaştırılır, canlı blur yok) bütün kompozisyonlarda ≈60 FPS. Spatial pencere ekonomik modda görsel olarak kalite moduna çok yakın (`17-spatial-yonetici-L2-ekonomik.jpg` ↔ `10-…acik.jpg`); bu görsel kıyas kullanıcı değerlendirmesi değildir.
- **[Ö] Kontrast (spatial iç yüzey, üçüncül metin, en kötü durum, ≥4,5):** L2 etkin opaklık %86 → açık 5,11 · koyu 5,77 · bordo 4,52 (sınırda geçer); L3 %74,5 → açık 4,58 · koyu 5,22 · bordo **3,70 ✗**.
- **[Ö] Hata düzeltildi:** spatial L0'da `blur(0px) saturate()` hâlâ filtre katmanı oluşturuyordu (ilk koşuda 33 FPS); L0'da filtre kaldırıldı → 61.
- **[Ön] (bağlayıcı değil, U-3):** Spatial yön sürdürülecekse varsayılan "Ekonomik" (önceden bulanık arka plan) olmalı; canlı blur yalnız statik yüzeylerde (ray/üst çubuk/dock) denenmeli. Karar gerçek istemcide (ince istemci/RDP dahil) aynı sayfanın sayacıyla ve kullanıcı değerlendirmesiyle verilir.

## A2b (9 Aralık 2026) — inceleme hazırlığı ve "Dengeli" mod — ayrıntı `LAB_DEVIR_A2b.md`

- **Görsel fark ölçüldü** (`tools/visual-diff.js`, `measurements/2026-12-09-a2b-visual-diff.json`): 60 durumda Kalite ↔ Ekonomik SSIM 0,967–0,999. Fark çoğunlukla yüzeylerin arasındaki zeminde (Kalite'de keskin, Ekonomik'te 42 px bulanık) ve içerik dock/menü altından geçtiğinde (Ekonomik'te buzlanma yok) toplanıyor.
- **Yeni `perf=balanced`** (`css/perf-balanced.css`): 60/60 durumda Kalite'ye Ekonomik'ten daha yakın. Başsız ölçümde Ekonomik ile aynı ≈60 FPS (Kalite: stok spatial 16–17, yönetici spatial 15). **Başsız Chromium, GPU yok, tek koşu: yalnız göreli.**
- **Bordo spatial L3/L4** iç yüzey %72: üçüncül metin 3,70 → 4,65:1.
- Yeni araçlar: `tools/visual-diff.js`, `tools/media.js` (medya depo dışına yazılır), `tools/smoke.js` (10 ekran × 4 mod × 2 kompozisyon). `tools/measure.js` Dengeli modu, yönetici kaydırmasını ve `--throttle=4,8` seçeneğini içerir.
