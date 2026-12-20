# Sinan'a sorular — 5. dosya (20 Aralık 2026, ~20.16)

Kaynak: fiş okuma dilimi (claude/ip15-masraf-fis-okuma, 5e45c5a) için iki bağımsız K3 incelemesi.
İnceleyicilerden biri bu konuyu P2, diğeri P3 saydı. Bu dosyadaki öneri, teyidiniz olmadan karar değildir.

## S33 — Onaylayan, beyandaki fişi başka bir kayda bağlayabilsin mi?

**Durum.** 15.15 kararı: onaylayan bekleyen beyanın fişlerini salt okunur görür. Kodda onaylayan beyana fiş ekleyemiyor;
bu doğru. Ama "bağla" işlemi kaynak belge için yalnız okuma izni istiyor. Bu yüzden onaylayan, başka bir kayda yazma yetkisi
ve `documents.files.link` izni de varsa (ör. bir finans tahsilat makbuzu), beyandaki fişi o kayda bağlayabiliyor.

**Sonuç.**
- Karar verildikten sonra da fiş o kayıt üzerinden açılabilir kalıyor.
- Fiş, o kaydı okuyabilen başka kişilere de görünür oluyor.
- Fazladan bağlantı, beyan sahibinin daha sonra fişe yeni sürüm eklemesini engelleyebiliyor.

**Seçenekler**
- a) **(Önerilen)** Bağlama, kaynak kayıt için de yazma izni istesin. Onaylayan fişi yalnız görür; başka kayda taşıyamaz.
  Kod değişikliği küçüktür (bağlama kaynağı ve aday sorgusu yazma kontrolüne geçer) ve bir birim testi eklenir.
- b) Bugünkü davranış kalsın. Bağlama izni ve hedef kayda yazma yetkisi olan kişi fişi bağlayabilir.

**Cevap:** a (Sinan, 20 Aralık ~20.14; KARARLAR.md)
