# Göymen Premium Glass & Data Intelligence Design System — araştırma paketi

> **Araştırma ve planlama paketi — karar değildir.** Bağlayıcı kaynaklar `docs/decisions/**`, `docs/master/GOYMEN_ERP_MASTER_RAPOR_V3.md` ve Issue #1189'dur. Bu klasör hiçbir iş kuralını, rolü, veri modelini, ürün kartı veya etiket kararını değiştirmez; ERP koduna dokunmaz. **Bağlayıcı tasarım sistemi bugün `docs/ui/UI_DESIGN_SYSTEM.md` + `tokens.css`'tir ve öyle kalır**; bu paket onun yerine geçmez, yalnız Design Lab ölçümü ve kullanıcı onayından sonra ayrı bir UI kararına girdi olur (9 Aralık 2026, U-2/U-3: cam değerleri deneyseldir).
> Başlangıç: 9 Aralık 2026 · Dal: `claude/goymen-premium-glass-design-0fnbu7` · Taban: `main@e84972a`.

## Okuma sırası

| Dosya | İçerik |
|---|---|
| `00_YONETICI_OZETI_VE_ILK_TESLIMAT.md` | 12 sorunun somut cevabı, öneriler, beklenen kararlar |
| `01_MEVCUT_DURUM_DENETIMI.md` | Mevcut ön yüz: yığın, token benimseme ölçümü, ekran görüntüsü gözlemleri, yeniden kullan/iyileştir/dokunma |
| `02_CODEXR_ANALIZI_VE_LISANS.md` | CodeXR katalog doğrulaması, V25 analizi, paketler, fiyat, lisans |
| `03_REFERANS_KUTUPHANESI.md` | Global referanslar, kurumsal cam kuralları R1–R13, en uygun 15 referans |
| `04_ANTHROPIC_ARACLARI_VE_SKILLS.md` | Anthropic Skills/plugin değerlendirmesi, Göymen skill planı, dosya yerleşimi |
| `05_TASARIM_SISTEMI.md` | Prensipler, profiller, cam seviyeleri L0–L4, token mimarisi, renk, tipografi, erişilebilirlik, hareket, responsive, performans, kaçınılacaklar |
| `06_BILESEN_STANDARTLARI.md` | 28 bileşen: bugünkü durum, hedef, cam seviyesi, yedi durum modeli |
| `07_DATA_INTELLIGENCE.md` | KPI kataloğu: gerçek uç nokta / kısmi / yok, yetki, birim, drill-down |
| `08_YENIDEN_KULLANIM_MATRISI.md` | Kütüphane ve araçların A–E sınıflandırması, asgari yığın |
| `09_DESIGN_LAB_VE_KALITE.md` | Lab yeri ve sınırları, prototip sırası, ölçüm planı, UI kalite kontrol listesi |
| `10_YOL_HARITASI_VE_TAHMIN.md` | Fazlar, canlıya geçişle ilişki, efor tahmini, kararlar |
| `skills-taslak/` | `goymen-premium-glass`, `goymen-data-intelligence`, `goymen-ui-quality` taslakları (**etkin değil**) |
| `research/` | Ajan araştırma raporlarının İngilizce tam metinleri (kaynak URL'leri, alıntılar, ölçümler) |

## Aşama ve devir özetleri

| Aşama | Durum | Devir notu |
|---|---|---|
| A1 — Repo denetimi | Tamam | 2.374 dosya, 75 CSS modülü (+ 4 genel CSS; toplam 79 `*.css`), 1.184 sabit hex; tek parça 6,13 MB JS; CSP yok; tokens.test öğe stili/`@media` yasaklıyor → tema dosyaları ayrı test ister. |
| A2 — Ekran görüntüleri | Tamam (sentetik) | 13 görüntü, oturum çalışma alanında; depoya konmadı. Modül verisi yok (503 durumları). |
| A3 — CodeXR | Tamam | codexrui.com ve lisans birinci elden okundu; V25'in 13 sayfası ve 7 dashboard önizlemede gözlendi (51 görüntü, depo dışında). Topmate fiyatları bot denetimi nedeniyle yalnız arama özetinden. |
| A4 — Global referanslar | Tamam (kısıtlı ağ) | 58 referans; Apple/Fluent/Carbon/M3 birinci elden; galeriler engelli. |
| A5 — Anthropic araçları | Tamam | frontend-design + skill-creator önerildi; AGENTS.md/CLAUDE.md tuzağı belgelendi. |
| A6 — Kütüphaneler | Tamam | Asgari yığın: CSS + View Transitions + Motion (sınırlı) + React Aria + TanStack Table/Virtual + ECharts/visx + lucide. |
| A7 — Data Intelligence | Tamam | 12 kart bugün gerçek veriyle kurulabilir; şirket toplamları için backend portu gerekir. |
| A8 — Plan | Tamam | Lab L1 (P1–P3) önerildi; üretim koduna giriş canlı sonrası. |

## Bu pakette yapılmayanlar

Paket kurulumu (ERP projesine), satın alma, dış servis bağlantısı, commit/push, deployment, `.claude/**` değişikliği, ERP kod değişikliği. Ekran görüntüsü için yerelde `npm ci` (mevcut kilit dosyasıyla, projeye yeni paket eklemeden) ve `vite build` çalıştırıldı; ERP çalışma ağacında değişiklik bırakılmadı.
