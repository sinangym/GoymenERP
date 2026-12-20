# Sinan'a sorular — 4. dosya (20 Aralık 2026, ~20.05)

Kaynak: S16 dalının bağımsız K3 incelemesi (Orchestration'ın başlattığı salt-okur inceleme, head 2b8bb76b).
Bu dosyadaki öneri, sizin teyidiniz olmadan karar değildir.

## S29 — Pay azaltılırken sevk edilmiş miktar sayılır mı?

**Durum.** S16 = b kararı: "Pay azaltılırken açık talep ≤ yeni pay." Karardaki örnekte sevk yok (18 t açık talep, pay 10 t → ret).
Kod "açık talep"i talep − sevk olarak ölçüyor. Sistemin başka bir kuralı (R6) ise payı sevk edilen dahil toplam olarak okuyor:
toplam talep ≤ belirlenen pay.

**Örnek.** Bir satırın payı 18 t, talep 18 t, bunun 8 t'si sevk edilmiş, açık talep 10 t.
- Şu anki kodla pay 10 t'ye indirilebiliyor (açık 10 ≤ 10). 8 t bağlantıya geri dönüyor ve başka bir satıra bağlanabiliyor.
  Satırda ise 8 t sevk + 10 t açık = 18 t kullanılmış durumda. Aynı 8 t iki kez kullanılmış olur.
- Sevk dahil ölçülürse indirilebilecek en düşük pay 18 t olur (8 sevk + 10 açık).

Aynı ölçü, payın geri çekilmesinde ve kapalı/iptal satırda bırakılan miktarda da kullanılır.

**Seçenekler**
- a) **(Önerilen)** Sınır = sevk edilen + açık talep. Pay, satırda kullanılmış miktarın altına inemez. Sevk edilen miktar
  bağlantıya geri dönmez. Mevcut R6 kuralıyla ve "aynı miktar iki kez kullanılmaz" ilkesiyle uyumludur.
- b) Sınır yalnız açık talep olsun (karar metninin harfi). Sevk edilen miktar bağlantıya geri dönebilir. Bu durumda R6 kuralının
  da değişmesi gerekir; ayrı bir karar ister.

**Cevap:** ____
