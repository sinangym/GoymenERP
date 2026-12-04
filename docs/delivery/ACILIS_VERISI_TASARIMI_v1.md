# Açılış verisi aktarımı — teknik tasarım v1 (W5-MIGRASYON/CUTOVER)

**Durum:** tasarım; kod dilimleri aşağıdaki sırayla ayrı PR'larda gelir. İşletme kabulü veya canlı geçiş talimatı değildir.

## Dayanak kararlar

- DEC-GOV-005: tek gecelik toplu geçiş; en az iki prova, final delta, geri dönüş ve mutabakat.
- DEC-MIG-001: her kayıt eski kaynak kimliğini ve batch bilgisini taşır; yeni kimlik eskinin üzerine kurulmaz.
- DEC-MIG-002: sayı, kg, adet, tutar, açık işlem, etiket ve belge hash mutabakatı.
- DEC-MIG-004: eski sistem kanıtı (yedek, belge arşivi, eşleme raporu) silinmez.
- FNS-D23, FNS-D84–D86: açılış yalnız açılış dönemi açıkken; hazırlayan ≠ onaylayan; iş günü tarihi.
- YOL-D51: dosya bazında toplu onay (hash kilitli). YOL-D52: cari açılışı fatura bazında, alacak ve borç.
  YOL-D53: çek/senet portföyü açılışı. YOL-D54: ERP'nin sabit Excel/CSV şablonları
  (`SINAN_KARARLARI_2026-12-02_KURULUM_VE_ACILIS.md`).

## Ortak akış (her veri türü için aynı)

1. **Şablon:** ERP her veri türü için sabit kolonlu bir şablon yayımlar. Her satır `sourceSystem` (ör. `MIKRO`,
   `STOKERP`) ve `sourceId` taşır; ikisi birlikte batch içinde tekildir.
2. **Yükleme ve önizleme:** hazırlayan dosyayı yükler. Sahip modül dosyayı ayrıştırır, her satırı kendi kurallarıyla
   denetler ve bir kalite raporu döner (geçerli, hatalı, şüpheli satırlar ve toplamlar). Hatalı satır taşınmaz; dosya
   düzeltilip yeniden yüklenir.
3. **Onaya gönderme:** geçerli dosya, içerik hash'i ve özetiyle batch olarak kaydedilir.
4. **Onay:** ayrı bir onaylayan batch'i hash'e bağlı olarak tek seferde onaylar veya reddeder; hazırlayan onaylayamaz.
   Onaydan sonra batch değişmez.
5. **Uygulama:** onaylı batch, sahip modülün mevcut açılış komutlarıyla satır satır uygulanır. Her satırın
   idempotency anahtarı batch kimliği ve satırdan türetilir; yeniden çalıştırma ikinci hareket üretmez. Satır → yeni
   kayıt kimliği eşlemesi batch'te saklanır (DEC-MIG-001).
6. **Mutabakat:** kaynak toplamları (şablonla) ile ERP toplamları karşılaştırılır; fark raporu prova kanıtıdır.

Batch tablosu ve onayı **sahip modülde** kalır (resmî fatura CSV aktarımındaki `OfficialInvoiceImportBatch` deseni);
modül başka modülün tablosuna yazmaz. Ortak olan yalnız şablon sözleşmesi, kaynak kimliği alanları ve mutabakat aracıdır.

## Veri türleri, sahipleri ve mevcut durum

| Sıra | Veri | Sahip | Mevcut yol | Gereken |
|---|---|---|---|---|
| 1 | Cari (unvan, VKN/TCKN, adres, rol) | Counterparty | Tek tek oluşturma | Toplu yükleme + kaynak kimliği |
| 2 | Ürün kartı | Product | XLSX içe aktarma (taslak kart, `legacyCode`) | Kaynak kimliği ve batch bağı |
| 3 | Açılış stok sayımı (etiket, kg, adet) | Inventory | Lokasyon başına sayım komutu | Batch sarmalayıcı + toplu onay |
| 4 | Açılış maliyeti | Inventory | Tek tek, onaylı | Batch sarmalayıcı |
| 5 | Kasa/banka açılış bakiyesi | Finance | Tek tek, onaylı | Batch sarmalayıcı |
| 6 | Müşteri alacakları (fatura bazında) | Finance | Resmî fatura CSV (açık kalem) | Açılış kaynak türü + batch bağı |
| 7 | Tedarikçi borçları (fatura bazında) | Finance | Yok | Yeni açılış yolu (YOL-D52) |
| 8 | Çek/senet portföyü | Finance | Yok | Yeni açılış yolu (YOL-D53) |
| 9 | Kredi açılışı | Finance | Tek tek, onaylı | Batch sarmalayıcı |
| 10 | Tarihsel belge arşivi | Documents | Tek tek yükleme | Sonraki aşama; hash manifesti |

Not: cari başına toplam açılış bakiyesi (mevcut `OpeningBalance` Party hedefi) YOL-D52 ile fatura bazlı yolun yerine
kullanılmaz; çift sayımı önlemek için aynı cari için ikisi birlikte uygulanmaz.

## Mutabakat aracı

- Kaynak toplamları şablonu: şirket, veri türü, anahtar (ör. lokasyon+ürün, cari+para birimi), sayı, kg, adet, tutar.
- ERP toplamları: sahip modüllerin salt okuma uçları veya yalnız okuyan bakım SQL'i (geri yükleme sonrası kontrol
  betiklerindeki gibi); hiçbir şey yazmaz.
- Karşılaştırma: anahtar bazında fark; tolerans varsayılanı sıfırdır. Gerçek tolerans `Q-CUTOVER` ile Sinan/mali
  müşavir tarafından belirlenir.

## Teslim dilimleri

| Dilim | İçerik | Sınıf |
|---|---|---|
| P2-a | Şablon sözleşmesi (kolonlar, kaynak kimliği kuralları) ve mutabakat aracı | K2 |
| P2-b | Inventory açılış sayımı ve maliyeti için batch + toplu onay | K3 |
| P2-c | Counterparty toplu yükleme + kaynak kimliği | K3 |
| P2-d | Finance kasa/banka açılışı ve kredi açılışı için batch | K3 |
| P2-e | Fatura bazlı açılış: alacak (mevcut yol) ve borç (yeni) | K3 |
| P2-f | Çek/senet portföyü açılışı | K3 |

Her dilim gerçek SQL kanıtı (yükleme, onay, ret, hazırlayan ≠ onaylayan, tekrar, eşleme), şirket ayrımı testi ve iki
bağımsız exact-head review ister.

## P2-b ön koşulları (2 Aralık 2026 kaynak okuması)

- Mevcut açılış sayımı komutu (`InventoryOpeningCommandService.RecordAsync`) lokasyonu, ürünü (kart sürümüyle), etiketi ve
  lotu iç kimlikleriyle ister; şablon ise lokasyon kodu ve ürün eski kodu taşır. Gerekenler:
  - Organization: şirket içinde lokasyon kodundan kimliğe toplu okuma ucu (mevcut `IOrganizationLocationDisplayReaderV1`
    deseni; izin uygulamaz, tüketen modül kendi yetkisini denetler).
  - Product: eski koddan (`product.CodeRegistrations`, `IsCurrent = 0`) ürün kimliği, güncel kart sürümü ve yaşam
    döngüsüne toplu okuma ucu; Ürün çalışma zamanı kapısına bağlıdır.
  - Etiket ve lot kimlikleri batch kimliği ve satırdan belirlenimli türetilir; aynı satırın tekrarı aynı kimliği verir.
- Mevcut açılış sayımı yalnız kg ile izlenen ürünü alır; temel birimli (adet, metre) ürünün açılış stoku için yol yok.
  Bu P2-b'de ayrı alt iş olarak ele alınır (URN-D27: temel birim kg'a çevrilmez).
- Açılış sayımı bugün tek yetkili kullanıcıyla yapılıyor (karar A, #66 5738113623 §2). YOL-D51 açılış dosyası için ayrı
  onaylayan ister; batch akışı bunu ekler, tekil sayım komutu değişmez.

## P2-b uygulama planı

- Okuma uçları: `IOrganizationLocationCodeReaderV1` (lokasyon kodu → kimlik, aktif/dış) ve
  `IProductLegacyCodeResolverV1` (eski kod → kart kimliği, kod, güncel sürüm, yaşam döngüsü; operasyonel seçim okuma izni;
  Ürün çalışma zamanı kapalıyken 503). İkisi de yalnız okur.
- Tablolar (inventory şeması, ileri düzeltmeli Down): `OpeningBatches` (şirket, kimlik, tür, durum, dosya adı, içerik
  SHA-256, satır sayısı, toplam kg, sayım tarihi, hazırlayan/zaman, karar veren/zaman/gerekçe, sürüm, korelasyon) ve
  `OpeningBatchLines` (şirket, batch, satır no, kaynak sistem, kaynak kimliği, lokasyon, etiket ve lot kimliği
  belirlenimli, etiket kodu, döküm/bobin, ürün kimliği ve sürümü, kg, sayım kimliği). Şirket içinde
  (kaynak sistem, kaynak kimliği) tekil (DEC-MIG-001).
- Akış: önizleme (dosya ayrıştırma, kod çözme, ürün stok uygunluğu, kalite raporu; yazma yok) → gönderme (aynı içerik
  hash'iyle yeniden denetim, batch Submitted, audit, idempotency) → karar (ayrı izin `inventory.opening-stock.approve`,
  hazırlayan ≠ onaylayan, beklenen sürüm ve içerik hash'i) → onayda lokasyon başına mevcut sayım çekirdeği belirlenimli
  sayım kimliği ve idempotency anahtarıyla çağrılır; yarıda kalan uygulama aynı kararla güvenle sürdürülür.
- Mevcut `InventoryOpeningCommandService.RecordAsync` davranışı değişmez; çekirdeği izin adını parametre alacak şekilde
  ayrılır (tekil yol `opening-stock.record`, batch uygulaması `opening-stock.approve`, kaynak kanal `Import`).
- Not: Ürün stok uygunluğu, onaylı ürün ailesi verisi yayımlanana kadar her seçimi 503 ile reddediyor
  (`ProductStockEligibilityService`); bu, açılış sayımının gerçek veriyle uygulanması için bir veri ön koşuludur (Q-UNITS).

## P2-c uygulaması — cari açılış partisi (3 Aralık 2026)

Dayanak: YOL-D51, YOL-D54, YOL-D55, YOL-D61, KIM-D60, KIM-D61, KIM-D62, KIM-D65
(`SINAN_KARARLARI_2026-12-02_KAPANIS_SORULARI.md`), DEC-MIG-001.

- Şablon (`contracts/migration/opening-templates-v1.json`, `counterparties`): 20 kolon; `code` kolonu yoktur, cari kodunu
  ERP üretir (KIM-D60). Eski programın cari kodu `integrationCode` ile gelir ve şirket hesabının
  `ExternalIntegrationCode` alanına yazılır; şirket içinde tekildir (filtreli tekil indeks). Yer tutucu VKN/TCKN
  (`1111111111`, `2222222222`, `11111111111`) satırı reddedilir; yurt dışı cari `foreignCountryCode` ile gelir (TR
  yazılamaz; KIM-D65), `foreignTaxNumber` varsa yazılır, bilinmiyorsa boş kalır (KIM-D77). Yabancı numara alanındaki
  yer tutucu boş sayılır: satır uyarıyla (`foreign_tax_number_placeholder_ignored`) yalnız ülkeyle aktarılır (KIM-D81).
  Bir satır hem VKN/TCKN hem yurt dışı kimlik veremez (`tax_identity_kind_conflict`; KIM-D79). `taxOffice` yalnız vergi
  kimliği olan satırda yazılır (KIM-D62).
- Plan (önizleme = onaydaki yeniden planlama): satırlar vergi kimliğine göre gruplanır; VKN'siz satır kendi grubudur.
  Grup başına eylem: **Create** (yeni cari), **Link** (kayıtlı cari bu şirkete bağlanır), **Map** (cari bu şirkette zaten
  kayıtlı; kaynak kimliği ve entegrasyon kodu mevcut hesaba eşlenir, eksik roller audit'li eklenir). Unvan/tür/vergi
  dairesi farkı, benzer unvan, aynı yabancı kimlik, yazılmayan entegrasyon kodu ve uygulanmayan iletişim uyarıdır.
  Pasif/birleştirilmiş cari, aynı VKN'de birden fazla aktif cari ve kullanıcının göremediği cari satırı reddeder (KIM-D61).
- Tablolar (`counterparty` şeması): `OpeningBatches`, `OpeningBatchLines` (aktif kaynak tekil: `[Released] = 0`),
  `PartySourceIdentities` (şirket içinde (kaynak sistem, kaynak kimliği) bir kez; yalnız eklenir — P2-e/P2-f de kullanır);
  `Parties.TaxOffice`, `Parties.ForeignTaxCountryCode/ForeignTaxNumber`. Migration `20261203073540_AddCounterpartyOpeningBatches`;
  Down, açılış partisi, kaynak kimliği, vergi dairesi veya yabancı vergi kimliği varken **THROW 52541** ile durur
  (ileri düzeltme). SaveChanges koruyucusu partiyi
  ve kaynak kimliğini değiştirmeye/silmeye izin vermez; satır yalnız bir kez serbest bırakılır.
- Akış: önizleme (yazmaz) → gönderme (aynı içerik hash'i, idempotency, audit) → karar (ayrı izin
  `counterparty.opening-batches.approve`, hazırlayan ≠ onaylayan BIN2, beklenen sürüm + hash; plan değiştiyse
  `counterparty_opening_batch_stale` ve değişen satırlar) → uygulama (çağrı başına en çok 500 grup; büyük dosyada parti
  "uygulaması yarım" olarak kuyrukta kalır ve sürdürülür) → YOL-D55/D61: engelli bekleyen satırlar gerekçeyle çıkarılır.
  Ret bütün kaynak kayıtlarını serbest bırakır.
- Uçlar `/api/v1/counterparties/opening-batches` (10 rota; Cari istemci sözleşmesi başlığı zorunlu). Kabuk Counterparty 1.10:
  `cari.opening-batches.prepare` (`/cari/acilis`, `/cari/acilis/partiler/:batchId`) ve `cari.opening-batches.approve`
  (`/cari/acilis/toplu-onaylar`); ikisi Ayarlar → "İlk kurulum ve veri aktarımı" bölümünde stok açılışından sonra
  (geri alınabilir yerleşim).
- İzin kayıtlıdır; hiçbir role verilmez (insan kapısı). Kanıt: birim (persistence modeli, Down, yazma koruyucusu, şablon),
  HTTP sözleşmesi ve gerçek SQL (`CounterpartyOpeningBatchSqlServerRelationalAcceptanceTests`: oluştur+bağla+eşle bir
  kez, bayat plan ve ret, 502 grupla yarım uygulama ve gerekçeli çıkarma).
- Sonraki dilim P2-c2: cari kartında vergi dairesi ve yabancı kimliğin gösterimi/düzenlenmesi (KIM-D62, KIM-D65) ve
  entegrasyon kodunun cari okuma yetkisiyle görünmesi (KIM-D60).

## Açık kalanlar

- `Q-CUTOVER`: açılış tarihi, kaynak sistem listesi, RPO/RTO, geçiş ve destek sorumluları, fark toleransı.
- YOL-D52/D53'ün muhasebe fişi etkisi (ilk yıl Mikro muhasebe sahibi).
- Açık satış/satın alma siparişleri, tahsis ve üretim planları için açılış (strateji sırası 5–7) bu tasarımın dışında;
  ayrı karar ister.
