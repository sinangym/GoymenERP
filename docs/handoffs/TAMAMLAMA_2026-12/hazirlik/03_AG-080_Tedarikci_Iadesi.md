# AG-080 — Tedarikçi iadesinin stok, cari, ödeme planı ve muhasebe etkisi (karar için)

AG-080, 70 zorunlu görevin dışında. Elle düzeltme veya erteleme onaylı sayılmaz.

## Bugün kodda olan
- Tedarikçi iadesi yalnız stok çıkışı yapar: iade kaydı + stok/etiket/hareket aynı işlemde (PurchaseSupplierReturnHost.cs). Maliyet istisnası bekliyorsa stok hiç oynamaz.
- Cari borç, ödeme planı ve muhasebe fişi etkisi kodda yok.

## Var olan karar (SINAN_KARARLARI_2026-10-21, madde 20)
Tedarikçiye iade = Göymen'in kestiği **iade faturası**; orijinal alış faturası ve kaynak sipariş/kabul bağı zorunlu. "Ters kayıt + yeni fatura" kullanılmaz. Ayrıca iade sonrası yenisi gelecekse sipariş satırı kabul kalanı iade miktarı kadar yeniden açılır (EK-07).

## Örnek: 10 t alınmış, 10 t faturalanmış, 2 t kusurlu iade
| Alan | Bugün | Tam çözümde |
|---|---|---|
| Stok | −2 t (var) | −2 t |
| Cari (tedarikçi borcu) | Değişmez → borç 2 t fazla görünür | İade faturası onaylanınca borç 2 t tutarı kadar azalır |
| Ödeme planı | Değişmez → fazla ödeme riski | Açık taksitlerden düşülür; ödenmişse alacak/mahsup |
| Muhasebe | Fiş yok | İade faturası fişi (borç: satıcılar; alacak: stok/alış iadeleri + KDV) — hesaplar mali müşavir eşlemesine bağlı |
| Sipariş | Kalan açılmaz | Yenisi gelecekse kalan 2 t açılır |

## Seçenekler
| | A — Tam çözüm canlıdan önce | B — Dar çekirdek canlıdan önce | C — Canlı sonrası |
|---|---|---|---|
| Kapsam | İade faturası kaydı + cari + ödeme planı + muhasebe fişi + kısmi iade | İade faturası kaydı + cari borç azalışı + fiş taslağı; ödeme planı mahsubu Ocak | Yalnız bugünkü stok çıkışı |
| Risk | 25 Aralık kesimine yük; muhasebe köprüsü (C) ve satın alma (G) oturumlarıyla dosya paylaşımı | Ödeme planı elle izlenir (ayrı onay, sahip, bitiş tarihi gerekir) | Borç fazla görünür, fazla ödeme riski; elle düzeltme gerekir |
| Bağımlılık | AG-067 (iade faturası muhasebe tüketicisi), hesap eşlemesi | Aynı | — |
| Oturum | G'ye eklenir, C ile sıralı | G'ye eklenir | — |

Etkilenen işlem sıklığını bilmiyorum; seçim için aylık tedarikçi iadesi adedi önemli.
