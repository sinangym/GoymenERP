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

**Cevap:** a (Sinan, 20 Aralık ~20.04; KARARLAR.md)

## S30 — Sipariş iptal edilince veya satır kapanınca bağlantı payının ne kadarı serbest kalır?

**Durum.** AG-079'daki kural: iptal edilen siparişte pay 0'a iner, kapanan satırda yalnız sevk edilen miktar tutulur ve kalan
bağlantıya geri açılır. S16 dalı bunu değiştirmiş: açık talep varsa o kadarı da tutuluyor. Kodda bu değişiklik "Orchestration
uygulama yorumu" diye etiketlenmiş, ama bu konuda verilmiş bir yorum veya karar yok; bağımsız incelemeyle ortaya çıktı.

**Örnek.** Sipariş iptal edildi; pay 20 t, iptalden önce açılmış 18 t sevk talebi var.
- AG-079'a göre 20 t'nin tamamı bağlantıya geri açılır. İptal edilen siparişin talepleri sevk edilemez.
- Yeni koda göre 18 t bağlantıda kilitli kalır; talepleri biri tek tek geri çekene kadar başka satıra bağlanamaz.

**Seçenekler**
- a) **(Önerilen)** AG-079 kuralı kalsın: iptalde 0, kapanan satırda sevk edilen. İptal edilmiş veya kapanmış satırın açık
  talepleri sevk edilemeyeceği için pay hesabına girmez. Dal bu davranışa geri döndürülür ve test eklenir.
- b) Yeni davranış: açık talepler geri çekilene kadar o miktar bağlantıda tutulur.

**Cevap:** a (Sinan, 20 Aralık ~20.04; KARARLAR.md)

## S31 — Kalan değişikliği, satırı bağlantıdan alınan payın altına indirmek isterse ne olur?

**Durum.** Kalan değişikliği (S15 akışı) bir satırın miktarını düşürür. Satır bağlantıdan pay almışsa ve yeni miktar bu payın
altına iniyorsa şu anki kod onayı 409 ile reddediyor; önce payın elle azaltılması gerekiyor. Açık sevk talebi sınırı ayrı bir
kuraldır ve her iki seçenekte de kalır (açık talebin altına inilemez).

**Örnek.** Satır 20 t, bağlantı payı 20 t, sevk talebi yok. Kalan değişikliği satırı 12 t'ye indiriyor.
- a) Onay sırasında pay da aynı işlemde 12 t'ye iner, 8 t bağlantıya geri açılır.
- b) Onay reddedilir; kullanıcı önce payı 12 t'ye indirir, sonra kalan değişikliğini yeniden onaya sunar.

**Seçenekler**
- a) **(Önerilen)** Aynı işlemde otomatik bırakma. Gelecek tedarik ayırmasının S15'te aynı işlemde bırakılmasıyla ve AG-079'un
  "iptal/kapama kalanı geri açar" kuralıyla uyumludur. Bırakma başarısız olursa onay tamamlanmaz.
- b) Ret (409): önce pay elle azaltılır.

**Cevap:** a (Sinan, 20 Aralık ~20.04; KARARLAR.md)

## S32 — Satış bağlantı/sevk talebi işi 25 Aralık kesimine nasıl girsin?

**Durum.** Sekiz bağımsız incelemenin sekizi de düzeltme istedi. Birleşik listede 14 kod maddesi var (incelemeler/00_...).
Dördü P1 düzeyinde:
- R18 testi her koşuda kırılıyor.
- Başka birimde kaydedilen sevk 0 sayılıyor.
- Uçların ve servislerin yetki, tekrar ve şirket testleri yok.
- Pay sınırı sevk edileni saymıyor (S29).

Bu işi yazan oturumun bağlamı dolu. Yalnız ilk üç küçük düzeltmeyi yapabiliyor.

**Seçenekler**
- a) **(Önerilen)** Kalan düzeltmeler (A4–A14) için tek bir taze oturum açılsın. Aktif oturum sınırı (≤13) içinde kalınır;
  gerekirse işi biten bir oturum kapatılır. İş 25 Aralık'a yetişmezse satış bağlantı/sevk talebi uçları kesimde kapalı kalır
  (bağlama yapılmaz) ve tren-15'e kalır.
- b) Yeni oturum açılmasın. Satış bağlantı/sevk talebi işi bu kesimden çıkarılır; yalnız S15 (kalan → gelecek tedarik) ve
  hazır olan küçük düzeltmeler girer.

**Cevap:** a (Sinan, 20 Aralık ~20.04; KARARLAR.md)
