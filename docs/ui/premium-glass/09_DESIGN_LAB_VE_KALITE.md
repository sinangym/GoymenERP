# 09 — UI Design Lab ve kalite denetimi planı

> **Plan belgesi — karar değildir.** Lab, kullanıcı onayından sonra kurulur. Canlı ERP'ye bağlanmaz, gerçek şirket verisi kullanmaz.

> **U-4 (9 Aralık 2026; karar sicilinde değil) bu planın önüne geçer:** Lab tam yalıtılmış olur, `src/**` altına girmez ve ERP `src/ui` dosyalarını okumaz (konum `prototypes/goymen-design-lab/` ya da ayrı dal), yalnız sentetik veri kullanır ve U-4'teki 8 ekranla sınırlıdır. Aşağıdaki konum, göreli token yolları ve P1–P8 listesi U-4'ten önceki öneridir; çelişkide U-4 geçerlidir.

## 1. Lab'ın yeri ve sınırları

| Konu | Öneri |
|---|---|
| Konum | Ayrı paket: `src/frontend/goymen-design-lab/` (kendi `package.json`, Vite + React 19 + TS; ERP ile aynı sürümler). ERP paketine bağımlılık eklemez. |
| Paylaşılan kod | ERP'nin `src/ui/tokens.css`, `fonts.css` ve önerilen `src/ui/themes/*.css` dosyaları göreli yolla **okunur**; Lab'da geliştirilen bileşen olgunlaşınca ERP `src/ui/` altına ayrı PR ile taşınır. |
| Veri | Yalnız sentetik, deterministik veri üreticisi (`lab/data/*.ts`); ekranda kalıcı "Sentetik demo verisi" etiketi; gerçek cari/ürün adı yok. |
| Ağ | Hiçbir dış servis, font CDN'i, analitik yok; `/api` yok. |
| Yayın | Yalnız yerel `npm run dev` / `vite preview` ve ekran görüntüsü; deployment yok (insan kapısı). |
| CI | İlk aşamada CI'a eklenmez (ana `frontend` işini etkilememek için); olgunlaşınca ayrı iş, kullanıcı onayıyla. |
| Lisans | Üçüncü taraf ücretli kod (CodeXR dahil) Lab'a da kopyalanmaz; yalnız görsel ilham. |

## 2. Prototip sırası

Önce **en çok riski çözen küçük grup** (Faz L1, ~6–8 iş günü):

| # | Prototip | Neden ilk | Kapsadığı istekler |
|---|---|---|---|
| **P1** | **Enterprise Glass kabuk + yoğun stok tablosu** — cam menü/araç çubuğu, komut paleti, 1.000 satırlık sanallaştırılmış stok tablosu, filtre çekmecesi, yoğunluk ve "Cam efekti" anahtarı | En büyük risk: cam + yoğun veri okunabilirliği + performans. İş ekranlarının %80'i bu kalıp. | 2, 6, 10 |
| **P2** | **Yönetici ana ekranı (Spatial Premium Glass + Data Intelligence)** — V25 *görsel yönünde* özgün yerleşim: ambient arka plan, yüzen cam pencere, alt dock, KLN-D127 iş kartları + `07` §4'teki 12 gerçek-kaynaklı kartın sentetik hâli, 2 grafik | Kullanıcının ana görsel hedefi; kabul edilirse tüm sistemi besler | 1, 6 |
| **P3** | **Tema ve cam yoğunluğu karşılaştırma sayfası** — L0…L4 yan yana; Açık / Koyu (grafit) / Bordo; kontrast ölçüm çıktısı; FPS/uzun görev ölçümü | Tema ve marka kararı için somut seçim ekranı | 5, 10 |

Sonra (Faz L2, kararlara bağlı): P4 finans panosu, P5 üretim panosu, P6 AI Sidebar (Friday *tarzı*, özgün) + AI Command Center, P7 mobil yönetim paneli, P8 Creative Cinematic tanıtım ekranı.

## 3. Kalite ölçümü

| Ölçü | Araç | Eşik / yöntem | Durum |
|---|---|---|---|
| Görsel kalite | Playwright ekran görüntüsü (1440/1024/390) + Göymen kontrol listesi (§4) + kullanıcı değerlendirmesi | Kontrol listesi tam | Planlandı |
| İşlevsellik | Vitest + Testing Library (bileşen), Playwright (Lab akışları) | Yeşil | Planlandı |
| UX | Görev senaryosu: "kritik stok bul → etikete in → filtrele" süresi, tık sayısı | Bugünkü ekranla karşılaştırma | Planlandı |
| Veri yoğunluğu | Ekran başına görünür satır (1440×900, Standart yoğunluk) | ≥ 18 satır | Planlandı |
| Tutarlılık | Ham hex / token dışı değer taraması (`listFormAudit` benzeri) | Lab'da 0 | Planlandı |
| Erişilebilirlik | `@axe-core/playwright` (WCAG 2.2 AA etiketleri), klavye turu, `forcedColors`/`reducedMotion` emülasyonu, kontrast testi | 0 ciddi/kritik ihlal | Planlandı — **yeni geliştirme bağımlılığı, onay gerekir** |
| Responsive | 390 / 768 / 1024 / 1440 / 1600 | Yatay taşma yok, görev tamamlanabilir | Planlandı |
| CPU/GPU | Chromium performance trace (CDP), kaydırma + modal aç/kapat + dock hover | Uzun görev > 50 ms yok; 60 fps hedef | Planlandı |
| Bellek | `performance.measureUserAgentSpecificMemory` / CDP heap | 10 dk gezinti sonrası büyüme yok | Planlandı |
| Bundle | `vite build` çıktısı | Kabuk ≤ 350 KB gzip; grafik ayrı parça | Planlandı |
| Scroll / yoğun tablo | 1.000 ve 10.000 satır sanallaştırılmış | INP ≤ 200 ms | Planlandı |
| Core Web Vitals | Lighthouse CLI (masaüstü profili, yerel) | LCP ≤ 2 s, CLS ≤ 0,05 | Planlandı — Lighthouse kurulumu onay ister |
| Kod kalitesi | oxlint, tsc, `/code-review` | Yeşil | Planlandı |
| ERP regresyonu | Mevcut `npm test` (CI parçaları), `tests/e2e` T-lane paketleri | Değişmeden yeşil | Planlandı |

**Bu araştırma aşamasında hiçbir Premium Glass ölçümü yapılmadı.** Yapılan tek ölçüm: mevcut üretim paketi (`vite build`: JS 6.134 KB / gzip 1.517 KB, CSS 216 KB / gzip 33 KB) ve sentetik yanıtlı ekran görüntüleri.

## 4. UI kalite kontrol listesi (her ekran/PR)

1. Profil ve cam seviyesi doğru mu (tablo/form opak mı)?
2. Görünür blur katmanı ≤ 3; `backdrop-filter` canlandırılmıyor.
3. Bütün değerler token'dan; yeni ham hex yok.
4. Yedi durum (normal…error) ve ekran durumları (yükleniyor, boş, filtre-boş, yetkisiz, çatışma, servis yok, eski veri) tasarlanmış.
5. Kontrast: metin 4,5:1 (cam üstünde en kötü arka plan), odak 3:1.
6. Klavye: tam tur, görünür odak, Esc, Ctrl+K.
7. Azaltılmış hareket / şeffaflık / yüksek kontrast / forced-colors altında kullanılabilir.
8. Sayılar `tr-TR`, `tabular-nums`, birim ayrı; para birimleri karışmıyor.
9. Her KPI'ın sunucu kaynağı ve yetkisi belli; sahte veri yok.
10. Mobil 390 px'de görev tamamlanabiliyor.
11. Paket boyutu artışı gerekçeli; yeni bağımlılık onaylı.
12. Mevcut testler ve e2e seçicileri değişmeden geçiyor.
13. Kullanıcı metni Türkçe, geliştirici dili yok (UX-01/02), eylem/sonuç fiilleri tutarlı.
14. Ekran görüntüsü kanıtı PR'da; çalıştırılmayan kontrol "NOT RUN" yazılı.
