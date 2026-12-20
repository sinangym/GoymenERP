# Sinan'a sorular — 6. dosya (20 Aralık 2026, ~20.16)

Kaynak: Masraf oturumunun iş avansı (3b-1) uygulaması. Bu dosyadaki öneri, teyidiniz olmadan karar değildir.

## S34 — İş avansı tutar limiti aşılırsa ne olur?

**Durum.** S28.2 kararı: tutar limiti, para birimi ve gün sayısından biri eksikse avans taslak kalır, onaylanamaz. Limitin
girilmiş olduğu durumda limitin neye uygulanacağı ve aşılınca ne olacağı karar metninde yok. Cevap gelene kadar kod güvenli
tarafta kalıyor: limit kuralı bilinmediği için avans onayı reddediliyor.

**Örnek.** Limit 10.000 TL. Çalışanın 6.000 TL açık avansı var; yeni avans talebi 5.000 TL.
- Tek avans 5.000 TL ≤ 10.000 TL.
- Açık toplam + yeni = 11.000 TL > 10.000 TL.

**Seçenekler**
- a) **(Önerilen)** Limit, çalışanın o para birimindeki açık avanslarının toplamına uygulanır (açık toplam + yeni avans).
  Aşılırsa onay reddedilir ve ekran açık toplamı, yeni tutarı ve limiti gösterir. Örnekte onay reddedilir.
  Gerekçe: limit, çalışanın elinde aynı anda bulunabilecek şirket parasını sınırlamak içindir; tek avansa uygulanırsa
  küçük parçalara bölerek aşılabilir.
- b) Limit tek avansa uygulanır; açık toplam kontrol edilmez. Örnekte onay verilir.
- c) Yalnız uyarı (S28.4'teki gecikme uyarısı gibi). Onaylayan aşımı görerek karar verir.

**Cevap:** a (Sinan, 20 Aralık ~20.17; KARARLAR.md)
