# Sinan Kararları — 28 Kasım 2026 (Siparişsiz form, banka kimliği ve zamanlı AI)

**Kaynak:** Bu oturumda `Q-NOPO-FORM-READ`, `Q-CREDIT-BANK-PROOF`, `Q-C5-ACTIVE-LIMIT` ve `Q-C5-BUDGET-SOURCE` sorularına Sinan'ın doğrudan onaylı yanıtları. Mevcut 41 paketin bağımlılıklarını tamamlar; yeni backlog veya aktivasyon talimatı değildir.

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| ALS-D131 | Siparişsiz kabul formunun dar seçimi | Siparişsiz kabul yetkisi, yalnız ilgili formda şirket kapsamındaki uygun tedarikçi, ürün, hizmet ve birim kimliği, adı ve sürümünü seçmek için yeterlidir. Genel liste, fiyat, maliyet, bakiye veya rapor erişimi kazandırmaz. Ek izin, grant, rol veya onay aşaması oluşturulmaz. | W2-SATINALMA/NOPO-MIN; sahip modüllerin dar seçim okumaları ve native form |
| FNS-D130 | Gerçek banka hareketinin ortak kanıtı | Şirket, gerçek banka hesabı ve doğrulanmış banka işlem kimliği üzerinden bütün finans kanallarında mükerrer hareket engellenir. Kimlik doğrulanamıyorsa kayıt taslakta bekler; kesin banka hareketi oluşturulmaz. Geçmiş kayıtlar değiştirilmez. Mevcut finans altyapısı yeniden kullanılır. | T2/CREDIT-GROUPS ve banka hareketi üreten mevcut finans kanalları |
| AI-D53 | Sabah özeti görev sınırı ve mevcut bütçe | Başlangıçta kullanıcı ve şirket başına en çok 1 etkin sabah özeti görevi kullanılır; sınır ayarlanabilir. Mevcut AI bütçe altyapısı kullanılır. Bütçe tükenirse veya doğrulanamazsa AI görevi bekler; normal Work görevleri ve bildirimleri çalışmaya devam eder. Yeni bütçe tutarı, sağlayıcı veya aktivasyon oluşturulmaz. | T2/WP-C5; mevcut Settings/AI bütçe sahibi ve Work sabah özeti bağlantısı |

## Uzlaştırma ve kabul sınırları

- ALS-D131, ALS-D130'un gerçekleşmiş alışın kaydı ve sorumlulukların ayrılması kuralını korur. Dar form seçimi başka modülün genel okuma iznine dönüşmez; seçimde ve kaydetmede güncel şirket, kullanıcı, yetki, kayıt sürümü ve uygunluk tekrar denetlenir. Belge seçme, fiyat, ödeme veya fiziksel stok etkisi ayrıca kendi mevcut kurallarına tabidir.
- FNS-D130, FNS-D129'un gerçek banka hareketi ile kredi borcunu ayırmasını korur. Banka özkaynak tazmini şirket hesabında hareket oluşturmaz. Serbest açıklama, ödeme anahtarı veya sadece istemcinin gönderdiği bir kimlik doğrulanmış banka kanıtı sayılmaz. Bütün kanallardaki sahip yollar, transaction/eşzamanlılık, replay, rollback ve kaynağa bağlı tek hareket korunur. Tarihî belirsizlik otomatik veri düzeltmesiyle giderilmez.
- AI-D53, AI-D30/AI-D33 ve mevcut AI-D24 bütçe defterini tamamlar. Onaylanan başlangıç sayısı, sorudaki kullanıcı/şirket başına 1 etkin görevdir. Bu sayı kodda değiştirilemez işletme sabiti yapılmaz. Bütçe kontrolü ikinci defter veya ikinci harcama üretmez; bilinmeyen bütçe kullanılabilir sayılmaz. Normal Work çalışması AI kapısına bağlanmaz.
- `Q-NOPO-FORM-READ`, `Q-CREDIT-BANK-PROOF`, `Q-C5-ACTIVE-LIMIT` ve `Q-C5-BUDGET-SOURCE` cevaplanmıştır. Gerçek işletme verileri, kaynak kanıtı ve teknik kabulün ayrıca tamamlanması gerekir; soru cevabı uygulanmış veya kabul edilmiş kod değildir.
- CompanyId izolasyonu, mevcut görev ayrılığı, expected version, idempotency, audit ve outbox/inbox korunur. Gerçek SQL, tarayıcı, tam CI ve gerekli iki bağımsız exact-head K3 kabulü kaldırılmaz. Rol/grant/Critical ataması, sağlayıcı, secret, deployment, ortam, canlı aktivasyon veya `OPEN-*` kapatma yetkisi verilmez.
