# Kritik komut iskeleti

Ajan karşılığı (komut düzeyinde kontrol listesi): [`.claude/skills/k3-command-skeleton/SKILL.md`](../../.claude/skills/k3-command-skeleton/SKILL.md).
Genel bakış: kökteki `ARCHITECTURE.md` (kritik komut ve modüller arası desenler bölümleri; PR #1244).

## Ne zaman?

Para, stok, üretim veya onay yazan her komut için: oluştur, gönder, onayla, reddet, geri çek, iptal et, kaydet.
`AGENTS.md`: "Kritik commands: authorization, expected version, idempotency key, correlation/causation, audit."
Her modül aynı teknik iskeleti kendi içinde yeniden yazar. İş kuralı modülün domain'inde kalır; iskeletin **şekli**
örnek dosyadan kopyalanır.

## Örnek dosyalar

Baştan sona okunacak örnek: `src/backend/Modules/Purchasing/GoymenERP.Modules.Purchasing.Application/PurchasingService.cs`
→ `SubmitRequestAsync` (+ `PurchasingService.RequestDecisions.cs`), store `PurchasingStore.cs` → `MutateRequestAsync`,
endpoint `src/backend/GoymenERP.Api/Endpoints/PurchasingEndpoints.cs`. Aynı şekil: `SalesDraftService.cs`,
`LogisticsInstructionService.cs`, `DocumentService.cs`, `ManufacturingApiV1.cs` (sonuç nesnesi varyantı).

## Servis sırası (neden bu sırada?)

1. **Yetki çiti.** Oturum yoksa 401; şirket bağlamı çözülemiyorsa 403; izin adı kayıtlı değilse 503
   (`permission_unregistered`; bu bir kurulum açığıdır, grant değildir). Ardından izin, şirket genelinde ve canlı
   kullanıcı/şirket ile yeniden doğrulanır.
2. **Beklenen sürüm** (`expectedVersion`) ayrıştırılır; geçersizse 400.
3. **İstek hash'i** (kanonik JSON → SHA-256). Aynı idempotency anahtarı farklı içerikle gelirse ayırt etmek için.
4. **Zarf:** aktör, izin, roller, korelasyon/causation, idempotency anahtarı, kanal, IP, user agent.
5. **Tekrar (replay) araması.** Aynı anahtar daha önce işlendiyse saklı cevap veya saklı ret, **ilk** korelasyon
   kimliğiyle döner. Bulunamadı/doğrulama kontrolünden önce gelir; böylece tekrar her zaman aynı cevabı alır.
6. Ucuz şekil kontrolleri (ör. `Guid.Empty` → 404).
7. **Çit yeniden** (`RequireStillAsync`): yazmadan hemen önce aynı şirket ve aynı aktör.
8. **Tek store çağrısı:** domain metodu, denetim kaydı bilgisiyle birlikte.
9. **Hata merdiveni:** sürüm çakışması veya durum reddi → kaydedilen kalıcı 409 (aynı anahtar aynı reddi alır);
   kullanıcının girdiyi düzelterek yeniden deneyebileceği kural reddi → 422 (kaydedilmez); eşzamanlı değişiklik →
   kazananın cevabı.

## Store sırası (tek transaction, tek `SaveChanges`)

Deneme kaydı araması → (varsa aynı içerik kontrolü ve tekrar) → kaydı yükle (şirket filtresi uygulanır) → domain
aggregate'i kur → domain değiştirir → "tam bir sürüm adımı" kontrolü → satıra geri yaz → deneme satırı + audit satırı
(+ dış etki varsa outbox satırı) → tek `SaveChanges`. Satır sürümü eşzamanlılık belirtecidir.

## Endpoint

- `Idempotency-Key` başlığı: **modülün mevcut okuyucusu ve problem kodu** izlenir; bugün modüller arasında farklıdır
  (boşluk reddi / kırpıp kabul / Product'ta yazdırılabilir ASCII). Mevcut bir modülün davranışı yol üstünde
  değiştirilmez; HTTP sözleşmesini ve saklı anahtarları değiştirir.
- Katı JSON gövde (bilinmeyen alan → 400). Tekrar cevabında `Idempotency-Replayed: true` ve
  `Idempotency-Original-Correlation-Id` başlıkları.
- 401/403/404/503 kodsuz problem cevabıdır; diğerleri `code` ve alan hataları taşır.

## Modüller arası

- **Read port:** tüketici arayüzü kendi Application katmanında tanımlar; sahip modül veya Api host adaptörü uygular.
  Her portun kendi sözleşmesi arayüzün üstünde yazılıdır.
- **Participant:** bir iş olayı birden çok modülü atomik değiştiriyorsa host (`GoymenERP.Api/<Modül>Runtime/`)
  transaction'ı açar; her sahip modül kendi DbContext'iyle katılır.
- **Outbox:** dış etkiler sahip modülün aynı kaydında outbox satırı olarak yazılır; tüketiciler tekrarı eler.

## K3 komut PR'ının testleri

- Domain birim testi (durum makinesi, sürüm adımı, hazırlayan ≠ onaylayan).
- Servis testleri: oturum yok / yetki yok / kayıtsız izin; eski sürüm (kalıcı ret + aynı anahtarla reddin tekrarı);
  aynı anahtar farklı içerik; tekrar ilk korelasyonu döner; şirket izolasyonu; okuma ile yazma arasında yetki kaybı.
- HTTP kabul testi: başlık kuralları, katı gövde, kodsuz 401/403/404/503, tekrar başlıkları.
- Gerçek SQL testi: tek kayıt (satır + deneme + audit), yarışta tek kayıt kalır, kontroller tutar; migration Down
  koruması ([`migrations.md`](migrations.md)).
- OpenAPI beklentileri ve izin kaydı ([`generated-files-and-pins.md`](generated-files-and-pins.md),
  [`permissions.md`](permissions.md)).
