---
name: goymen-premium-glass
description: Use when touching glass, blur, translucency, backdrop-filter, theme (light/dark/burgundy), elevation or motion in Göymen ERP UI, or when working in prototypes/goymen-design-lab. Premium Glass is a PROPOSAL, not a decision - it tells you what is binding today (docs/ui/UI_DESIGN_SYSTEM.md + src/ui/tokens.css), what the Design Lab measured (glass levels L0-L4, per-theme minimum opacity, scroll FPS) and the hard limits that keep production screens unchanged until Sinan approves.
---

# Göymen Premium Glass (ÖNERİ — karar değildir)

> **Durum:** Premium Glass tasarım dili onaylanmamıştır. Bu skill bağlayıcı bir tasarım kararı **değildir**;
> bugünkü bağlayıcı kaynakları gösterir ve Lab ölçümleriyle sınırları tarif eder. Üretim ekranına Premium Glass
> dönüşümü uygulanmaz (9 Aralık 2026 kullanıcı talimatı). Onaydan sonra bu skill ayrı governance PR'ı ile
> "bağlayıcı" sürüme geçirilir.

## 0. Öncelik

1. `docs/decisions/**` ve `AGENTS.md` > `docs/ui/UI_DESIGN_SYSTEM.md` > `src/frontend/goymen-erp-web/src/ui/tokens.css` > bu skill.
2. `UI_DESIGN_SYSTEM.md` bugün "ağır gölge, geniş degrade" kullanmaz ve opak lacivert menü + beyaz araç çubuğu tarif eder
   (§1, §2). Premium Glass bununla çelişir; çelişki onaylanana kadar **üretim kodunda mevcut tasarım sistemi geçerlidir**.
3. İş kuralı, yetki, CompanyId, decoder ve ekran durumu görsel bir gerekçeyle değiştirilmez
   (durumlar için `frontend-screen-states`).

## 1. Nerede uygulanır

| Yer | Glass serbest mi? |
|---|---|
| `prototypes/goymen-design-lab/**` (izole, sentetik veri) | Evet, L0–L4 deneyi serbest |
| `src/frontend/goymen-erp-web/**` (üretim) | **Hayır** — onay gelene kadar mevcut tokenlar |
| Yeni token/tema dosyası (`src/ui/themes/*.css`) | Yalnız onaylı governance PR'ında |

## 2. Lab ölçümleri (2026-12-09, headless Chromium; `prototypes/goymen-design-lab/measurements/`)

Glass yalnız navigasyonla sınırlı tutulmak zorunda değildir; sınırı **ölçüm** belirler. Önceki taslaktaki sabit
"%72 opaklık" kuralı ölçümle güncellendi:

| Tema | Üçüncül metin için en düşük kart opaklığı (en kötü arka plan, 4.5:1) |
|---|---|
| Açık | ≈ %73 |
| Koyu | ≈ %59 |
| Bordo | ≈ %86 |

- Kontrast tarayıcıda WCAG formülüyle, arka planın en açık ve en koyu ucu üzerinden en kötü karışımla hesaplanır
  (`tools/measure.js`). Tema veya arka plan değişince yeniden ölç; sayıyı ezbere kopyalama.
- Kaydırma (1000 satır, sanal tablo): opak tablo + canlı blur L3'te ≈ 43 FPS; **cam tablo** + canlı blur L2/L3'te
  ≈ 23–26 FPS; ekonomi (önceden bulanıklaştırılmış arka plan) ve RDP (opak) modlarında ≈ 61 FPS. Headless sayılar
  yalnız görelidir; gerçek cihazda ölçülmeden karar verilmez.
- Sonuç (öneri): yoğun tablo ve sayı okuma yüzeyi opak (L0/L1); kartlar temaya göre eşik opaklığın üstünde L1/L2;
  canlı `backdrop-filter` büyük kayan alanda kullanılmaz; RDP/uzak masaüstü için opak mod zorunlu seçenek.

## 3. Sert sınırlar (Lab'da da geçerli)

1. Renk/boşluk/yarıçap/gölge/blur/süre yalnız token'dan okunur; modül CSS'inde ham hex/px gölge eklenmez.
2. Her cam efektinin L0 karşılığı vardır: uygulama ayarı, `prefers-reduced-transparency`, `prefers-contrast: more`,
   `forced-colors: active`, `backdrop-filter` desteği yokluğu.
3. `backdrop-filter` animasyonu yok; aynı anda en çok 3 görünür blur katmanı.
4. L4 "Liquid Glass" (SVG displacement) yalnız Lab/deney; metnin üstünde değil, Safari'de çizilmez.
5. Animasyon yalnız `transform`/`opacity`; `prefers-reduced-motion` → anlık ya da yalnız opaklık.
6. Durum = metin + ikon + renk; renk tek başına anlam taşımaz. Sayılar `tabular-nums`, `tr-TR`.
7. Yeni bağımlılık (grafik/motion kütüphanesi, WebGL) ayrı onay ister: lisans, sürüm, güvenlik kontrolüyle.
8. Ücretli/lisanslı tasarım kodu (ör. CodeXR) repoya kopyalanmaz; satın alma ve iletişim Sinan onayına bağlıdır.

## 4. Bitirmeden önce

- `goymen-ui-quality` kapısını çalıştır (ekran görüntüsü, axe, klavye, azaltılmış hareket/saydamlık, FPS).
- KPI veya grafik varsa `goymen-data-intelligence`.
- Üretim frontend'inde değişiklik yaptıysan: `npm run lint`, `npm run build`, `npm test`
  (`src/frontend/goymen-erp-web`).
