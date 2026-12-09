---
name: goymen-data-intelligence
description: Use when adding or changing a KPI, number card, dashboard, chart, sparkline, aging/bucket view, home work card or management summary in Göymen ERP (src/frontend/goymen-erp-web or prototypes/goymen-design-lab), or when designing the shared deterministic KPI service. Enforces server-computed numbers only, no browser sums, no mixed currencies, chart accessibility, and synthetic data labelled as such in the Lab. Proposal-level guidance except where it cites a locked decision.
---

# Göymen Data Intelligence

> **Durum:** Kilitli kararlardan gelen satırlar `[KARAR]` ile işaretlidir ve bağlayıcıdır. Geri kalanı
> **ÖNERİ — karar değildir**; ortak KPI servisi ve grafik kütüphanesi henüz onaylanmamıştır.

## Sert kurallar

1. `[KARAR]` Ekranda bir sayı ancak sunucu onu bu kullanıcı ve şirket için hesaplıyorsa gösterilir; sahte/mock KPI
   veya örnek grafik üretim koduna girmez (KLN-D127, DEC-GOV-007, `docs/decisions/SINAN_KARARLARI_2026-12-08_ACILIS_HAZIRLIK_EK2.md`).
2. Sayfalı liste cevabını tarayıcıda toplayıp KPI yapma. Eksik toplam → dürüst tablo/liste + Codex şeridine backend
   isteği; yer tutucu sayı değil.
3. `[KARAR]` Formül/tolerans ekranda yeniden yazılmaz; formül, UI ve rapor aynı deterministik backend calculator'ını
   kullanır (`AGENTS.md` Mimari değişmezler).
4. Para birimleri toplanmaz; miktar birimini korur (kg/t/adet). Kur dönüşümü backend'in işidir.
5. Decoder katı: tam anahtar, şirket kontrolü, fail-closed `null` — `frontend-screen-states`.
6. AI (LLM) hiçbir KPI'yı hesaplamaz; yalnız backend aracının döndürdüğü hazır sayıyı anlatır (`goymen-finance-ai`).

## KPI satırı (kart yazmadan önce doldur)

| Alan | Örnek |
|---|---|
| Kaynak endpoint | `src/backend/GoymenERP.Api/Endpoints/**` içinde doğrulanmış yol |
| Yetki/capability | permission adı (yeni ise `permission-capability-registration`) |
| Birim / para kuralı | TRY, şirket para birimi; kg |
| `FormulaId` | ortak KPI servisinde tanımlı kimlik (öneri) |
| Yenileme, drill-down | "son güncelleme" + hedef ekran |
| Durumlar | boş / yasak / bayat / hata |
| Kaynak durumu | VAR (endpoint var) · KISMI · SPEC (yalnız tasarım) |

## Grafik

- Veri şekline göre: zaman → çizgi/alan; kova → yığılmış yatay çubuk; karşılaştırma → çubuk; tek oran → değer
  (+ hedef çizgisi yalnız hedef kararlaştırılmışsa).
- Her grafikte başlık, birim, dönem, kaynak + son güncelleme, özet cümlesi, "tablo olarak gör", klavyeyle erişilen
  veri, renk körü güvenli palet; renk tek başına anlam taşımaz.
- Grafik kodu rota bazında tembel yüklenir; kabuk paketine girmez. Kütüphane seçimi Lab ölçümünden sonra ve onayla.

## Design Lab

- Yalnız sentetik veri, görünür "Sentetik demo verisi" etiketi; üretim kodu Lab'dan import etmez.
- Filtrelenmiş toplam "şirket toplamı değildir" uyarısıyla gösterilir.
