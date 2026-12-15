# 05 — Göymen Premium Glass & Data Intelligence Design System (taslak standart)

> **Araştırma/öneri belgesi — karar değildir.** Bağlayıcı tasarım sistemi `docs/ui/UI_DESIGN_SYSTEM.md` + `tokens.css` olarak kalır; aşağıdaki değerler deneysel standarttır (U-3) ve ancak Lab ölçümü + kullanıcı onayıyla ayrı UI kararına dönüşebilir. Buradaki değerler Göymen için **özgün öneri**dir; CodeXR veya başka bir ürünün kaynak kodundan alınmamıştır. Kaynak gösterilen ilkeler `03_REFERANS_KUTUPHANESI.md`'de doğrulanmıştır. Nihai marka renkleri şirket kimliği incelenmeden kesinleşmez (§5, `OPEN-*` adayı).

## 1. Tasarım prensipleri

1. **Cam gezinme katmanıdır, içerik değil.** Menü, araç çubuğu, dock, komut paleti, açılır paneller ve modallar camdır; tablo, form ve rakam okunan yüzeyler opak ya da opağa yakındır. (Apple Liquid Glass ve Fluent Acrylic/Mica rehberleriyle aynı yön — `03` §3.)
2. **Veri önce gelir.** Her cam efekti okunabilirliği, işlem hızını ve klavye akışını bozmuyorsa vardır. Yoğun veri ekranında efekt bütçesi kabukla sınırlıdır.
3. **Derinlik anlam taşır.** Yükseklik (elevation) = etkileşim önceliği: arka plan < uygulama kabuğu < çalışma yüzeyi < yüzen kontroller < modal. Süs için katman eklenmez.
4. **Hareket açıklar.** Her animasyon "nereden geldi / nereye gitti / ne değişti" sorusunu cevaplar; 400 ms'yi aşmaz (sayaçlar hariç); `prefers-reduced-motion`'da anında ya da yalnız opaklık geçişine iner.
5. **Gerçek veri, dürüst durum.** Sahte KPI, örnek grafik veya "yakında" rakamı üretim ekranında yoktur (KLN-D127, ERP-000K §11). Boş/yetkisiz/eski veri durumları güzel ama açık söyler.
6. **Kademeli zenginleştirme.** Her cam/3D/refraction efektinin opak bir yedeği vardır; efekt kapalıyken ekran eksiksiz çalışır.
7. **Tek kaynak.** Renk, boşluk, yarıçap, gölge, blur, süre ve eğri yalnız token'dan okunur; modül CSS'inde ham değer yeni eklenmez.

## 2. Profiller (aynı sistemin kullanım biçimleri)

| Profil | Nerede | Cam seviyesi (§3) | Hareket | Not |
|---|---|---|---|---|
| **Spatial Premium Glass** | Yönetici ana ekranı (Admin Dashboard V25 *görsel* yönü), yönetim özetleri | L3 kabuk + L2 kartlar | Tam (sayaç, giriş stagger, grafik geçişi) | Ambient arka plan, yüzen menü ve alt dock bu profilde. |
| **Enterprise Glass** | Muhasebe, finans, satış, satın alma, sipariş, üretim, stok, sevkiyat ekranları | L2 kabuk, L0–L1 içerik | Azaltılmış (yalnız geri bildirim, çekmece/modal) | Tablolar opak; satır yüksekliği 36–40 px; klavye önce. |
| **Data Intelligence** | Finans/üretim/satış/satın alma/stok analizleri | L2 kabuk, L1 grafik kartları | Grafik geçişleri ≤ 300 ms | Grafik alanı opak; renk paleti §6.4. |
| **Dark Premium Glass** | Tema seçeneği (grafit/nötr) | Tüm seviyeler | Aynı | Kontrast her token çiftinde yeniden ölçülür. |
| **Burgundy Premium Glass** | Tema seçeneği (bordo/krem/sıcak nötr) | Tüm seviyeler | Aynı | Marka incelemesine kadar aday. |
| **AI Command Center** | Sağ AI paneli / tam ekran asistan | L3 | Dinleme/düşünme/konuşma durum animasyonları | AI canlıda kapalı başlar (S93/S96): yalnız Lab. Ses = yeni karar (§9). |
| **Creative Cinematic** | Kurumsal tanıtım, sunum, özel yönetim ekranı | L4 + kontrollü 3D | Sinematik | ERP iş ekranlarında **kullanılmaz**; ayrı paket/rota. |
| **Factory / Light** | Fabrika terminali, düşük donanım | L0 (opak) | Yalnız geri bildirim | Büyük dokunma hedefleri (≥ 44 px), yüksek kontrast. |

## 3. Cam yoğunluk seviyeleri

| Seviye | Ad | Teknik | Kullanım | Maliyet |
|---|---|---|---|---|
| **L0** | Solid Enterprise | Opak yüzey, 1 px kenar, hafif gölge | Tablolar, formlar, fabrika terminali, "cam kapalı" tercihi, `prefers-reduced-transparency`, `forced-colors` | Yok |
| **L1** | Soft Glass | Yüksek opaklıklı renk tonu (≈ %86–94) + 8–12 px blur | Kart ve grafik yüzeyleri; içerik okunur kalır | Düşük |
| **L2** | Premium Glass | Orta opaklık (≈ %74–82; metin taşıyan camda **en az %72**) + 12–20 px blur + doygunluk 140–170 % + iç vurgu çizgisi + kenar | Kabuk (menü, araç çubuğu), çekmece, popover, komut paleti | Orta |
| **L3** | Spatial Glass | L2 + yüzen yerleşim (kenardan boşluklu, büyük yarıçap), çok katmanlı gölge, ambient ışık yansıması | Yönetici ekranı kabuğu, alt dock, AI paneli | Orta–yüksek |
| **L4** | Liquid Glass | L3 + kenar kırılması (SVG `feDisplacementMap`), speküler vurgu, imleç/eğim tepkili ışık | **Üretim ERP ekranlarında önerilmez.** Yalnız Lab ve Creative Cinematic; en fazla 1–2 dekoratif öğe | Yüksek; kırılma yalnız Chromium'da çalışır, Safari `@supports` testine "var" deyip hiçbir şey çizmez |

Kurallar:

- Bir ekranda **aynı anda en fazla 3 blur katmanı** görünür (ör. menü + araç çubuğu + açık popover). Cam üstüne cam yığılmaz; modal açılınca arkadaki cam katmanların blur'u ek maliyet doğurmasın diye perde (scrim) opaklaştırılır.
- **Tablo hücresine, satıra, form alanına blur uygulanmaz.** Tablo kapsayıcısı L0/L1'dir.
- Kaydırılan büyük alanlara `backdrop-filter` uygulanmaz; sabit (sticky/fixed) kabuk öğelerine uygulanır.
- Animasyon sırasında `backdrop-filter` değeri değiştirilmez; yalnız `opacity`/`transform` canlandırılır.
- L4 kırılma efekti `@supports` ile güvenilir biçimde tespit edilemez (Safari yanlış pozitif verir); bu yüzden iş ekranlarında kullanılmaz. Kırılma asla içerik metninin üstünde değildir.
- **Uzak masaüstü / ince istemci:** GPU hızlandırması olmayan RDP oturumlarında `backdrop-filter` kaydırmada ciddi gecikme yapar (Firefox mühendislik bulguları, `03` §2). Üretim ve depo rolleri ile RDP kullanıcıları için varsayılan **L0** önerilir (yönetici ayarı).

### 3.1 Platform rehberlerinden gelen sıkılaştırmalar (`03` §2, R1–R13)

1. **Tek yol kuralı:** bir yığılma yolunda (ör. araç çubuğu → açılan menü) **en fazla bir** blur katmanı. Cam araç çubuğundan açılan menü opak/yüksek opaklıklı yüzeydir (Apple "glass on glass", Fluent "layering acrylic").
2. **Kalıcı bölme panelleri opaktır:** sabitlenmiş (docked) sol menü Enterprise Glass'ta **renk tonlu opak** yüzeydir (Fluent Mica yaklaşımı); yalnız içeriğin **üstüne kayarak açıldığında** (daraltılmış/overlay mod, mobil) camdır.
3. **"Bir kez örnekle" tekniği (Mica):** Spatial profildeki ambient arka plan **önceden bulanıklaştırılmış statik bir görsel/gradyan** olarak çizilir; üstündeki yüzeyler `backdrop-filter` olmadan, yarı opak renk tonuyla aynı cam görünümünü verir. Canlı `backdrop-filter` yalnız hareketli içeriğin üstüne gelen küçük, geçici yüzeylerde (komut paleti, popover, toast) kullanılır. Bu, RDP/ince istemci ve düşük GPU için ana performans önlemidir.
4. **Bento kartları blur'lu değildir:** kart ızgarası paylaşılan tek arka plan üstünde `raised` opak/tonlu kartlardır (1 px iç vurgu çizgisi). Yüzey ölçeği her temada dört adım: `sunken` · `base` · `raised` · `overlay`; yalnız `overlay` cam olabilir (Atlassian/Carbon/M3).
5. **Kaydırılan tablo üstündeki yapışkan başlık:** tam blur yerine `mask-image`/gradyan solma veya yüksek opaklıklı düz yüzey (Apple "scroll edge effect").
6. **Ekran alanı bütçesi:** aynı anda görünür blur'lu yüzey ≤ 3 ve görünüm alanının ≤ ~%15'i (`ASSUMPTION-UI-GLASS-01 adayı`, Lab ölçümüne kadar).
7. **Üretim/lojistik canlı panoları:** ISA-101 yaklaşımı — gri/düşük doygunluklu opak tema, renk yalnız istisna/alarm için; cam ve gradyan yok.

## 4. Token mimarisi

### 4.1 Katmanlar

```
Primitive (ham palet, yalnız tema dosyalarında)   → --goy-ref-blue-600: #2a57e3
Semantic  (bileşenlerin okuduğu, bugünkü --goy-ds-*) → --goy-ds-color-accent
Material  (yeni: cam/yüzey reçeteleri)             → --goy-ds-glass-l2-bg, --goy-ds-glass-l2-blur
Motion    (yeni)                                   → --goy-ds-duration-short, --goy-ds-ease-standard
```

Bileşenler yalnız **semantic + material + motion** okur. Tema değiştirmek = primitive→semantic eşlemesini değiştirmek.

### 4.2 Bugünkü testlerle uyumlu yerleşim (öneri; DS sahibi onayı gerekir)

`src/ui/tokens.test.ts`, `tokens.css` içinde `@media`, `@supports`, ikinci seçici ve `url()` kullanımını yasaklıyor. Bu ilke korunur:

- `src/ui/tokens.css` — bugünkü açık tema değerleri + yeni material/motion token'larının **L0 (opak) varsayılanları**. Tek `:root` kuralı kalır.
- **Yeni** `src/ui/themes/glass.css` — `:root[data-goy-glass="soft|premium|spatial"]` seçicileriyle material token'larını cam değerlerine çevirir; `@supports (backdrop-filter: blur(1px))` ve `@media (prefers-reduced-transparency: reduce)`, `(prefers-contrast: more)`, `(forced-colors: active)` burada.
- **Yeni** `src/ui/themes/dark.css`, `burgundy.css` — `:root[data-goy-theme="dark|burgundy"]`.
- **Yeni** koruma testi `src/ui/themes.test.ts` — tema dosyaları yalnız `--goy-ds-*` değişkeni atar, öğe stili vermez; her temada `tokenContrast` çiftleri yeniden ölçülür (cam yüzeyde en kötü arka plan varsayımıyla, §7.2).
- `index.css` testine iki import eklenmesi (test güncellemesi, aynı PR'da).

### 4.3 Önerilen yeni token'lar (L0 varsayılan → Premium Glass açık tema önerisi)

| Token | L0 (opak) | Premium Glass (açık) | Not |
|---|---|---|---|
| `--goy-ds-bg-canvas` | `#f6f7f9` | ambient gradyan (tema dosyasında) | Arka plan katmanı |
| `--goy-ds-glass-l1-bg` | `#ffffff` | `rgb(255 255 255 / 0.88)` | Kart |
| `--goy-ds-glass-l2-bg` | `#ffffff` | `rgb(255 255 255 / 0.78)` | Kabuk, popover (metin taşır → ≥ 0.73, KLN-D135 açık tema eşiği) |
| `--goy-ds-glass-l3-bg` | `#ffffff` | `rgb(255 255 255 / 0.73)` | Dock, yüzen pencere (daha güçlü blur, aynı okunurluk tabanı). KLN-D135 (C-PG2): metin taşıyan cam tema başına en az açık %73, koyu %59, bordo %86 opaktır |
| `--goy-ds-glass-scrim` | `rgb(20 25 32 / 0.40)` | `rgb(20 25 32 / 0.32)` | Modal perdesi |
| `--goy-ds-glass-blur-1/2/3` | `0px` | `8px / 14px / 20px` | `backdrop-filter: blur()`; 16 px üstü yalnız küçük sabit yüzeyde |
| `--goy-ds-glass-saturate` | `100%` | `160%` | |
| `--goy-ds-glass-border` | `var(--goy-ds-color-border)` | `rgb(255 255 255 / 0.55)` | Dış kenar |
| `--goy-ds-glass-highlight` | `none` | `inset 0 1px 0 rgb(255 255 255 / 0.65)` | Üst iç ışık çizgisi |
| `--goy-ds-shadow-2` | `0 2px 6px rgb(20 25 32 / .08)` | aynı | Kart |
| `--goy-ds-shadow-3` | `0 8px 24px rgb(20 25 32 / .10)` | `0 12px 32px rgb(16 24 48 / .14), 0 2px 6px rgb(16 24 48 / .06)` | Yüzen |
| `--goy-ds-shadow-4` | `0 16px 48px rgb(20 25 32 / .16)` | `0 24px 64px rgb(16 24 48 / .20)` | Modal |
| `--goy-ds-radius-lg / xl / 2xl` | `12 / 16 / 20px` | `14 / 20 / 28px` | Cam yüzey büyük yarıçap ister |
| `--goy-ds-noise-opacity` | `0` | `0.03` | Doku; görsel yalnız tema dosyasında |

Koyu tema önerisi (grafit): canvas `#0d1015`, L1 `rgb(22 27 34 / 0.88)`, L2 `rgb(22 27 34 / 0.78)` (beyaz metin için en kötü durumda ≥ 0.58, ikincil metin için 0.71–0.81 gerekir), kenar `rgb(255 255 255 / 0.10)`, vurgu çizgisi `inset 0 1px 0 rgb(255 255 255 / 0.08)`. Bordo önerisi: vurgu `#7a1f33` (metin üstünde `#ffffff` ≥ 4,5:1 hedefi), yüzey krem `#f7f1e8`, sıcak nötr metin `#2a1f1c`. **Hepsi `tokenContrast` benzeri testten geçmeden kabul edilmez.**

### 4.4 Boşluk, ızgara, yarıçap

- 4 px ızgara korunur; eklenecek adımlar: `--goy-ds-space-5: 20px`, `--goy-ds-space-8: 32px`, `--goy-ds-space-10: 40px`, `--goy-ds-space-12: 48px`.
- Yönetici ekranı: 12 kolonlu bento ızgara, 16/20/24 px boşluk (yoğunluk ayarına göre). İş ekranı: içerik tam genişlik, form 2–3 kolon (UX raporu §4.3: sabit 560–960 px formlar geniş ekranda boşluk bırakıyor).
- Yoğunluk: **Kompakt** (satır 32 px, kontrol 28 px) / **Standart** (36–40 / 32) / **Rahat** (44 / 36). `[data-goy-density]` ile.

## 5. Renk sistemi

- **Cam üstünde vurgu rengi:** yalnız birincil eylem renklendirilir (Apple: "tint only the primary action"); vurgu renginde metin cam üstüne yazılmaz. Apple'ın "clear" cam varyantı (arkasında görsel/video ister) kullanılmaz, yalnız buzlu (frosted) varyant.
- **Marka:** Bugün kodda vurgu `#2a57e3`, belgede `#0B6FE8`, D-01 aday görselinde mavi "G" logosu. Şirket kimlik kılavuzu repoda yok; DEC-DOC-010 logo/anteti kullanıcının sağlamasını şart koşuyor. **Öneri:** `OPEN-UI-BRAND-01` — "kurumsal birincil renk ve logo kaynağı" — kesinleşene kadar `#2a57e3` korunur.
- **Semantik:** başarı/uyarı/tehlike/bilgi bugünkü token'lar; durum her zaman metin + ikon + renk.
- **Cam üstünde renk:** canlı renkler (vurgu, durum) cam yüzeyin üstünde opak "chip" içinde verilir; cam tonuna karışarak solmasın.
- **Ambient arka plan:** 2–3 yumuşak radyal gradyan (marka mavisi + soğuk mor/turkuaz; bordo temada sıcak ton), düşük doygunluk; içerik altında kontrastı düşürmeyecek şekilde. Varsayılan statik; isteğe bağlı 40–60 s yavaş kayma, `prefers-reduced-motion`'da kapalı.

## 6. Tipografi ve sayılar

- **IBM Plex Sans / Mono** korunur (OFL, yerel, Türkçe glifler tamam). Yeni yazı tipi eklenmez.
- Ölçek (DS-08 ile birleşik, 30 boyut → 8): `11.5 / 12.5 / 13.5 / 14 / 16 / 20 / 28 / 40 px`. 40 px yalnız KPI ana rakamı.
- Rakamlar: `font-variant-numeric: tabular-nums` (tablo, KPI, sayaç). Birim ayrı ve daha küçük (`1.840 t`, `12,8 M TL`); Türkçe biçim (`Intl.NumberFormat('tr-TR')`).
- Cam üstünde metin ağırlığı en az 500 (14 px altı) — ince yazı bulanık zeminde kaybolur.

### 6.4 Grafik renkleri

- Kategorik palet 6–8 renk, renk körlüğü simülasyonunda ayırt edilebilir; açık ve koyu temada ayrı değerler; seriler ayrıca desen/etiketle ayrılabilir.
- Sıralı (sequential) ve iki yönlü (diverging: kâr/zarar, hedef sapması) paletler ayrı token: `--goy-ds-chart-cat-1…8`, `--goy-ds-chart-seq-*`, `--goy-ds-chart-div-neg/neutral/pos`.
- Grafik alanı L1/L0 yüzeyde; ızgara çizgileri `--goy-ds-color-border` %60.

## 7. Erişilebilirlik (WCAG 2.2 AA)

### 7.1 Zorunlular

- Metin 4,5:1, büyük metin ve UI bileşen sınırı 3:1, odak göstergesi 3:1 ve en az 2 px (2.4.11/2.4.13 yönü).
- Klavye: her etkileşim Tab/Shift+Tab, Enter/Space, Esc; komut paleti Ctrl+K; dock ve menüde ok tuşları; odak tuzağı yalnız modal/çekmecede.
- `prefers-reduced-motion: reduce` → hareket yok/opaklık; sayaç son değeri doğrudan gösterir.
- `prefers-reduced-transparency: reduce` (yalnız Chrome/Edge'de çalışır; Firefox'ta ayar arkasında, Safari'de yok) ve **uygulama içi "Cam efekti: Kapalı / Hafif / Tam" tercihi** → L0. Tarayıcı desteğine güvenilmez; uygulama tercihi şarttır.
- `prefers-contrast: more` ve `forced-colors: active` → L0, kenarlar `CanvasText`/sistem renkleri.
- Dokunma hedefi ≥ 24×24 px (2.5.8), fabrika terminalinde ≥ 44 px.
- Grafiklerin metin alternatifi (özet cümle + "tablo olarak gör").

### 7.2 Cam üstünde kontrast ölçümü

Saydam yüzeyin kontrastı arkasına göre değişir. Hesap (`research/design-references.md`): saf beyaz/siyah arka plan varsayımıyla, metin taşıyan cam renk tonu **en az ~%72 opak** olmalı. Kural: cam yüzey üzerindeki metin kontrastı, **arka plan katmanının en açık ve en koyu noktası** üzerine bindirilmiş cam renginin hesaplanan karışımına göre ölçülür (en kötü durum). Test: tema başına `glass-l*-bg` alfa karışımı × ambient gradyanın uç renkleri → `tokenContrast` çiftleri. Geçmeyen seviye o temada içerik yüzeyi olamaz.

## 8. Hareket standardı

| Token | Değer | Kullanım |
|---|---|---|
| `--goy-ds-duration-instant` | `80ms` | Hover rengi, basılı durum |
| `--goy-ds-duration-short` | `140ms` | Odak, küçük geçiş, tooltip |
| `--goy-ds-duration-medium` | `220ms` | Popover, sekme, menü daraltma |
| `--goy-ds-duration-long` | `320ms` | Çekmece, modal, sayfa geçişi |
| `--goy-ds-duration-counter` | `900ms` | KPI sayacı (yalnız ilk yükleme) |
| `--goy-ds-ease-standard` | `cubic-bezier(0.2, 0, 0.38, 0.9)` (Carbon *productive*) | Varsayılan — IBM Plex ile aynı aileden, iş ekranı odaklı |
| `--goy-ds-ease-enter` | `cubic-bezier(0, 0, 0.38, 0.9)` | Giriş |
| `--goy-ds-ease-exit` | `cubic-bezier(0.2, 0, 1, 0.9)` | Çıkış (girişten %20 kısa) |
| `--goy-ds-ease-expressive` | `cubic-bezier(0.4, 0.14, 0.3, 1)` | Yalnız yönetici ekranı/sunum |
| Yay (JS gerekirse) | stiffness 380, damping 32, mass 1 | Dock büyütme, paylaşımlı yerleşim |

| Animasyon | Amaç | Süre | Maliyet | Azaltılmış hareket |
|---|---|---|---|---|
| Sayfa geçişi | Bağlam değişimini göstermek | 220–320 ms, opaklık + 4–8 px kayma | Düşük (View Transitions / CSS) | Anında |
| Yay animasyonları | Dock/aktif gösterge doğallığı | ≤ 350 ms | Orta (JS) | Anında |
| Paylaşımlı yerleşim | Kart→detay sürekliliği | 320 ms | Orta | Opaklık |
| Kademeli giriş (stagger) | KPI/kart sırası | 30–40 ms aralık, toplam ≤ 400 ms | Düşük | Yok |
| Animasyonlu dock | Konum ve hedef geri bildirimi | 140–220 ms | Orta (transform) | Büyütme yok |
| Menü daraltma | Alan kazanımı | 220 ms (genişlik yerine transform/grid) | Düşük | Anında |
| Animasyonlu sayaç | Değerin geldiğini göstermek | 900 ms, yalnız ilk yükleme | Düşük | Son değer |
| Grafik geçişi | Filtre değişiminde süreklilik | 250–300 ms | Orta (kütüphane) | Anında |
| Hover/odak | Etkileşim geri bildirimi | 80–140 ms | Çok düşük | Aynı (renk değişimi hareket değildir) |
| İskelet (skeleton) | Yükleniyor algısı | 1,2–1,6 s nabız | Düşük | Statik gri |
| Modal/çekmece | Katman açılışı | 220–320 ms | Orta (blur'lu perde) | Opaklık |
| Sürükle-bırak | Yeniden sıralama | anlık + 200 ms yerleşme | Orta | Klavye alternatifi zorunlu |
| Ses dalga formu / AI dinliyor-düşünüyor-konuşuyor | Asistan durumu | Sürekli, düşük kare (≤ 30 fps) | Orta | Metin durum etiketi ("Dinliyor…") |

Kurallar: yalnız `transform` ve `opacity` canlandırılır (kompozitör); `width/height/top/left/filter/backdrop-filter` canlandırılmaz. Aynı anda en fazla bir "büyük" hareket. Kullanıcı yazarken arayüz hareket etmez.

## 9. Responsive davranış

| Aralık | Kabuk | Yönetici ekranı |
|---|---|---|
| ≥ 1600 px | Yüzen cam menü (L3) + araç çubuğu + isteğe bağlı sağ AI paneli | 12 kolon bento |
| 1280–1599 | Daraltılabilir menü | 12 kolon, kart birleşir |
| 1024–1279 | Simge menü (64–72 px) | 8 kolon |
| 768–1023 | Kaplama menü; alt dock isteğe bağlı | 2 kolon |
| < 768 | Alt dock (4–5 ana hedef) + "Diğer" sayfası; araç çubuğu tek satır | Tek kolon KPI kartları; tablolar kart görünümüne iner |

Mobil yönetim paneli ayrı tasarım akışıdır (salt okuma ağırlıklı, onay kartları, KPI). Blur mobilde en fazla L2.

## 10. Performans bütçesi

| Ölçü | Hedef | Bugün |
|---|---|---|
| İlk yükleme JS (gzip) | ≤ 350 KB kabuk + rota parçaları | **1,52 MB tek parça** |
| LCP (masaüstü, test sunucusu) | ≤ 2,0 s | ölçülmedi |
| INP | ≤ 200 ms | ölçülmedi |
| CLS | ≤ 0,05 | ölçülmedi |
| Kaydırma | 60 fps, uzun görev yok (1000 satırlık sanallaştırılmış tabloda) | ölçülmedi |
| Görünür blur katmanı | ≤ 3 | — |
| Animasyon kütüphanesi | ≤ 1 (CSS önce) | 0 |
| Grafik kütüphanesi | 1, rota bazlı tembel yükleme | 0 |

Düşük donanım otomatik algılaması yapılmaz (güvenilmez); bunun yerine kullanıcı tercihi + `prefers-reduced-*` + fabrika terminali için yönetici varsayılanı.

## 11. Kaçınılması gereken hatalar

1. Tablo/form arkasına hareketli veya renkli arka plan koymak.
2. Her karta blur — GPU taşması ve bulanık okuma.
3. Cam üstüne ince/gri küçük yazı.
4. Durumu yalnız renkle (yeşil/kırmızı) vermek.
5. Sahte KPI, "demo" grafik, örnek rakamın üretimde kalması.
6. Sürekli dönen/parlayan dekoratif öğeler; iş ekranında parallax.
7. Sayaç animasyonunu her yeniden render'da oynatmak.
8. Koyu temada saf siyah `#000` ve saf beyaz metin (titreme/halation).
9. 3D/WebGL'i ana iş akışına koymak.
10. Modül CSS'ine yeni ham hex eklemek; ikinci token ailesi kurmak.
11. Liquid Glass kırılmasını metin üstünde kullanmak.
12. Klavye alternatifi olmayan sürükle-bırak.
