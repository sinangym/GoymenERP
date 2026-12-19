# AG-110 + bağlantı miktar gösterimi — test senaryoları (yazıldı, ÇALIŞTIRILMADI)

Kaynak: koordinatör aracılığıyla iletilen Sinan kararı, 19 Aralık 2026 (AG-110 = Seçenek 3, "yalnız etkilenen satırları
beklet"; bağlantı miktar gösterimi T/Ü/S). Bu dosya kabul senaryolarıdır; kod henüz bu kararı UYGULAMIYOR (aşağıdaki
"Kodla fark" bölümü). Kimlikler ve miktarlar sentetiktir.

Kısaltmalar: **T** = sözleşme (bağlantı) toplamı, **Ü** = onaylı net ürün belirleme, **S** = net kesin sevk.

## A. Miktar gösterimi (bağlantı)

"Bağlantı kalanı" tek başına gösterilmez. Üç sayı birlikte gösterilir; açık sevk talebi ve tahsis ayrı satırdır, toplamdan
ikinci kez düşülmez.

| # | Başlangıç | Olay | Beklenen ürün belirlenmemiş (T−Ü) | Beklenen belirlenmiş sevk edilmemiş (Ü−S) | Beklenen toplam sevk edilmemiş (T−S) |
|---|---|---|---|---|---|
| A1 | T=100, Ü=40, S=15 | — | 60 | 25 | 85 |
| A2 | A1; B kalitesi 20→25 revizyonda (bekliyor) | A kalitesinden 5 t kesin sevk | 60 | 20 | 80 |
| A3 | A2 | B revizyonu ONAYLANIR | 55 | 25 | 80 |
| A4 | A2 | B revizyonu REDDEDİLİR | 60 | 20 | 80 |
| A5 | Ü=22 (tek satır), S=12, kalan 10 t talep geri çekilmiş | Geçerli tam sevk iptali (12 t) | 78 | — (Ü sabit 22 ise 22) | 100 |

A5 ek beklentiler: açık talep 0 t; geri çekilmiş talep yeniden AÇILMAZ; ürün belirlemesi ayrıca iptal edilmeden silinmez
(Ü ancak ayrı iptalle 22 → 0 olur ve o zaman T−Ü = 100); stok ters hareketi tek seferlik; mal fiilen çıktıysa dönüş
doğrulanmadan stok yaratılmaz. NOT: kararın "ürün belirlenmemiş 78 t" ifadesi Ü'nün 22 kaldığı durumla tutarlıdır;
"toplam sevk edilmemiş 100 t" ise S=0'dır — tablo bu okumayı yazar.

A6 (gösterim): açık sevk talebi ve tahsis ayrı alanlarda gösterilir; T−Ü, Ü−S, T−S hesabına girmez (aynı miktar iki kez
düşülmez).

## B. Talep ürün belirlemeyi aşarsa (+2 t)

| # | Başlangıç | Olay | Beklenen |
|---|---|---|---|
| B1 | Ü(satır)=20 | Sevk talebi 22 t istenir | Sistem +2 t ürün belirleme için AÇIK ONAY ister; iki adım aynı ekranda yönetilir |
| B2 | B1, +2 t onay bekliyor | 22 t'lik talebin yüklenmesi/sevki | Ek 2 t onaylanmadan sevke AÇILMAZ (yalnız onaylı 20 t sevke açık) |
| B3 | B1 | +2 t onaylanır | Ü=22; yalnız 2 t fark bir kez işlenir; T−Ü 2 azalır |
| B4 | B1 | +2 t reddedilir | Ü=20 kalır; talep 20 t ile sınırlı kalır ya da kullanıcıya düzeltme söylenir; otomatik kabul yok |

## C. AG-110 — onaylı siparişte bekleyen revizyon (Seçenek 3)

| # | Durum | Olay | Beklenen |
|---|---|---|---|
| C1 | Onaylı sipariş, satır A ve B; revizyon yalnız B'nin miktarını değiştiriyor | — | Onaylı sipariş korunur; revizyon ayrı ÖNERİ olarak izlenir |
| C2 | C1 | A için yeni sevk talebi / yükleme / kesin sevk | İzinli; A onaylı miktarıyla yürür |
| C3 | C1 | B için yeni sevk talebi, yükleme veya kesin sevk | BEKLER (reddedilir), neden "B: miktar revizyonu onay bekliyor" olarak gösterilir |
| C4 | Revizyon müşteri, ortak fiyat, vade veya başka ortak koşulu değiştiriyor | Herhangi bir satır için talep/yükleme/sevk | Etkilenen BÜTÜN satırlar bekler; ekranda her satırın bekleme nedeni görünür |
| C5 | C1 | Revizyon onaylanırken | Son sürüm, kesin sevk, yükleme, açık talepler, tahsisler ve bağlantı bakiyesi YENİDEN kontrol edilir; çakışmada otomatik kabul YOK |
| C6 | B'den 12 t kesin sevk edilmiş | B'yi 10 t'ye düşüren revizyon | REDDEDİLİR (kesin sevk edilmiş miktarın altına düşülemez) |
| C7 | C1, B 20→25 | Onay | Yalnız +5 fark BİR KEZ işlenir (bağlantı/ürün belirleme/tahsis) |
| C8 | C1 | Ret | Eski onaylı B satırı AYNEN geçerli; bu sırada A'da yapılan sevkler geri ALINMAZ |
| C9 | Bekleyen öneri var | İptal istenir | Önce öneri geri çekilir, sonra iptal değerlendirilir (öneri varken doğrudan iptal yok) |
| C10 | Eşzamanlı onay ve ret (gerçek SQL) | İki istek aynı sürümle | Yalnız biri kaydedilir; diğeri sürüm çakışması; geçerli sürüm belirsiz kalmaz |

## Kodla fark (bu dalda, 19 Aralık)

- Mevcut revizyon davranışı DEĞİŞTİRİLMEDİ: onaylı sipariş revize edilince sipariş iç onayda "Hazırlanıyor"a döner. Bu
  dalın sevk talebi kuralı (AG-109) iç onay "Onaylı" değilse TÜM satırlar için talebi reddeder — C2 ile çelişir; Seçenek 3
  uygulanınca satır bazlı bekletmeye çevrilmelidir.
- Bağlantı ekranı ve servis bugün tek "kalan" (committed − bound) gösterir; Ü onaylı ürün belirlemeyle, S kesin sevkle
  (Lojistik portu) hesaplanıp A1–A6 üçlüsü gösterilmelidir. Tahsis = ürün belirleme varsayımı (ASSUMPTION) korunursa
  Ü = bound; +2 t açık onay adımı (B1–B4) henüz yok.
