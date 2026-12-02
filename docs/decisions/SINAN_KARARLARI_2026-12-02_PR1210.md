# Sinan Kararları — 2 Aralık 2026 (PR #1210 açık soruları: vekâlet kilidi, satış onayı, sahipsiz fatura testi)

Bu belge önceki karar dosyalarını silmez; YOL-D46, YOL-D47 ve YOL-D48'i ekler. YOL-D23, ROL-D4 ve 5750987986 madde 2 geçerli kalır; YOL-D47 YOL-D23'ün satış siparişindeki uygulamasını netleştirir.

**Kaynak:** Sinan, 2 Aralık 2026, Claude oturumunda soru kartıyla (PR #1210; NEEDS-SINAN Issue #1189 yorum 7327316848, SINAN-CEVAP yorum 7336973230). "(Önerilen)" işaretleri soranındır. Q2 ilk soruluşunda Claude YOL-D23'ü yanlış özetlediği için düzeltilmiş metinle yeniden soruldu; Sinan'ın serbest cevabı aynen: "Eğer onay yetkisi varsa onaylayabilsin demiştik, sende onay yetkisi varsa bir kendisi hazırladığı için başka onaycıdan onay alsın demiştin".

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması |
|---|---|---|---|
| Q1 | 30 Kasım kilit sıkılaştırmasından (`f3520cd3`) beri yerel vekâlet kilidine bağlanmamış türlerde (Cari vergi kimliği/unvan, Stok transfer fire/fazla, Satınalma tedarikçi iade maliyeti, parti amaçlı ret) vekâletli Work kararı açılamıyor (503). Ne yapılsın? | Şimdilik kapalı kalsın (Önerilen) | Bu türlerde vekâletli karar güvenle reddedilmeye devam eder; testler bu reddi doğrulayacak şekilde güncellenir; bağlama işi sonra Codex backend şeridinde. Seçilmeyen: "Şimdi bağlansın" (her tür için yerel kilit ve kilit uyumluluk kanıtı; üretim kodu, K3, iki review). |
| Q2 | Satış siparişinde A hazırlar, B onaya gönderir. Onay izni olan B aynı siparişi onaylayabilir mi? | Serbest cevap (yukarıda): onay yetkisi olan B onaylayabilir; kaydı kendisi hazırlayan A başka bir onaycıdan onay alır. | Seçilmeyen: "B onaylayamaz (mevcut kod)" (hem hazırlayan hem gönderen dışlanır). |
| Q3 | Sahipsiz hizmet faturası eşleştirmesindeki iki "kayıt hatası" testi hatayı fatura kaydının kullanmadığı bir denetim yazıcısına enjekte ediyor; bu yolda bilinmeyen kayıt hataları 503 yerine 500 dönüyor. Ne yapılsın? | Codex şeridine bırak (Önerilen) | Claude dokunmaz; denetim yolu ve hata eşlemesi Codex backend şeridinde tasarlanır. Seçilmeyen: "Ben düzelteyim" (işlem içi denetim yazıcısı ve 503 eşlemesi; üretim kodu, K3). |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| YOL-D46 | Bağlanmamış türlerde vekâletli Work kararı | Yerel vekâlet kilidi kanıtı olmayan türlerde vekâletli Work kararı kapalı kalır (503, sahip etkisi yok). Bağlama ayrı bir iş olarak Codex backend şeridine bırakılır. Uygulama ayrıntısı (geri alınabilir). | `WorkDecisionDelegationLeaseFactoryV1`; Cari, Stok transfer fire/fazla, Satınalma iade/parti amaçlı Work SQL testleri |
| YOL-D47 | Satış siparişi onayında dışlanan kişi | Onay ölçütü onay iznidir (YOL-D23). Yalnız siparişi hazırlayan (kaydı oluşturan) kendi siparişini onaylayamaz veya reddedemez ve başka bir onaycıya gider; bu her personada geçerlidir. Onaya gönderen veya katkı veren kişi onay iznine sahipse karar verebilir (5750987986 madde 2). | `SalesDraftService` persona çiti, `SalesOrderWorkDecisionReadV1` Work gelen kutusu dışlaması, ilgili birim/SQL testleri |
| YOL-D48 | Sahipsiz hizmet faturası kayıt hatası testleri | Test enjeksiyon noktası ve bilinmeyen kayıt hatasının eşlemesi Codex backend şeridinde tasarlanır; PR #1210 bu iki test açık kalarak ilerler. Uygulama ayrıntısı (geri alınabilir). | `PurchasingStore.IncomingInvoices`, `InventorySqlServerRelationalAcceptanceTests.UnorderedServiceClaims` |

## Sınırlar

- Satış faturası ve diğer satış türlerinin kendi gönderen dışlama kuralları bu kararla değişmez; YOL-D47 yalnız satış siparişi kararıdır.
- Vekâletli Work kararlarının hangi türlerde açılacağı (YOL-D46 sonrası bağlama) ayrı karar ve K3 kanıtı ister.
- Deployment, environment, secret, Settings aktivasyonu, grant/rol/Critical, production aktivasyonu, `OPEN-*` kapatma ve `.claude/settings.json` insan kapıları değişmedi.
