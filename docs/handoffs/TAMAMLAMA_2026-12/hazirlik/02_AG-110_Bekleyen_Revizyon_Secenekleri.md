# AG-110 — Bekleyen revizyon sırasında hangi sipariş sürümü geçerli?

**Bugünkü kod:** Onaylı sipariş revize edilince onaylı sürüm arşivlenir, sipariş onaysız "Hazırlanıyor" durumuna döner (SalesOrderDraft.cs:1004-1024). Bu sırada iptal reddedilir (:896). Sevk ve talep yalnız onaylı siparişten yapılabildiği için revizyon süresince sevk durur.

## Örnek
100 t bağlantı. Siparişte 40 t ürün belirlenmiş (20 t A kalitesi, 20 t B kalitesi). A'dan 15 t kesin sevk edilmiş. Kalan bağlantı 60 t. Müşteri B kalitesini 20 t → 25 t yapmak istiyor; revizyon onayda bekliyor. O sırada depo A'dan 5 t daha yüklemeye hazır.

| | Seçenek 1 — Bugünkü davranış (durdur) | Seçenek 2 — Onaylı sürüm yürürlükte, revizyon öneri | Seçenek 3 — Karma: değişmeyen satırlar yürür |
|---|---|---|---|
| Revizyon beklerken A'dan 5 t sevk | Yapılamaz; onay beklenir | Yapılır (onaylı sürümdeki 20 t A'dan) | Yapılır (A satırı değişmedi) |
| B'den sevk | Yapılamaz | Yapılır, ama yalnız eski 20 t'ye kadar | Yapılamaz (B satırı revizyonda) |
| Revizyon onaylanınca | Yeni sürüm geçerli; B 25 t | Yalnız fark işlenir: B +5 t; bağlantı kalanı 55 t | Aynı: B +5 t; kalan 55 t |
| Revizyon reddedilince | Eski sürüm geri gelmeli (bugün belirsiz, ayrıca kodlanmalı) | Hiçbir şey değişmez; öneri kapanır | B satırı eski 20 t ile serbest kalır |
| Revizyon miktarı sevk edilenin altına inerse (A 20 → 10 t, 20 t zaten sevk) | Revizyon reddedilir | Öneri reddedilir; onaylı sürüm aynen sürer | Aynı ret |
| İptal | Bekleyen revizyon varken reddedilir | Önce öneri geri çekilir, sonra iptal | Aynı |
| Risk | Sevk duruşu; sahada beklemeyi zorlar | Kullanıcı eski sürümle sevk ettiğini fark etmeyebilir → ekranda "bekleyen değişiklik var" uyarısı şart | Kural karmaşık; test yükü en yüksek |
| İş yükü | En az (yalnız ret sonrası geri dönüş + ekran açıklaması) | Orta (öneri kaydı, geri çekme, fark işleme) | En yüksek |

Tüm seçeneklerde değişmeyenler (K-04): aynı miktar iki kez düşülmez; yalnız fark işlenir; fiziksel stok yalnız kesin sevkte düşer; bağlantıyı aşan miktar ayrı ticari revizyon ister.

## Birlikte değerlendirilen senaryolar (100 t bağlantı)
| Adım | Olay | Bağlantı kalanı | Ürün bekleyen | Açık sevk talebi | Stok |
|---|---|---|---|---|---|
| 1 | Bağlantı 100 t | 100 | 100 | 0 | değişmez |
| 2 | 20 t ürün belirleme (Ürün X) | 100 | 80 | 0 | değişmez |
| 3 | 20 t sevk talebi | 100 | 80 | 20 | değişmez |
| 4 | Talep 20 → 22 t (sürüm 2) | 100 | 78 | 22 (yalnız +2 işlenir) | değişmez |
| 5 | 12 t kesin sevk | 88 | 78 | 10 | −12 t |
| 6 | Kalan 10 t talep geri çekilir | 88 | 78 | 0 | değişmez |
| 7 | Faturasız kesin sevk tam iptali (AG-081, talep + bağımsız onay) | 100 | 78 | 0 | +12 t |
| 8 | Bağlantıyı aşan 110 t ürün belirleme denemesi | — | — | — | sunucu reddeder; ayrı ticari revizyon |

Not: 22 t talep ürün belirlemedeki 20 t'yi aştığı için adım 4'te "ürün bekleyen" 80 → 78 olur (ek 2 t ürün belirlemesi aynı işlemde). Ürün belirlemenin ayrıca istenmesi gerekiyorsa bu da karar maddesidir.

**Sizden karar:** Seçenek 1, 2 veya 3. Oturum A bu karar gelene kadar sipariş durum makinesini değiştirmez.
