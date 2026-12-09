# EF Core migration ve forward-fix Down

Ajan karşılığı: [`.claude/skills/ef-migration-forward-fix/SKILL.md`](../../.claude/skills/ef-migration-forward-fix/SKILL.md).

## Kural ve neden

`AGENTS.md`: "Migration geri alınabilir veya açık forward-fix planlı olmalı." Depodaki desen: `Down` önce tek bir
gözden geçirilmiş SQL koruması çalıştırır. Bu koruma, geri alma bir verinin anlamını kaybettirecekse `THROW 51xxx`
ile **reddeder**; ancak sonra tabloları/kolonları düşürür. Boş bir veritabanı yine serbestçe geri alınır. Örnek:
`src/backend/Modules/Purchasing/GoymenERP.Modules.Purchasing.Infrastructure/Persistence/Migrations/20261103012142_AddPurchaseRequestLineSource.cs`
(THROW 51167).

Migration/constraint değişikliği **K3**'tür: iki bağımsız exact-head review ve gerçek SQL kanıtı.

## Adımlar

1. Satır sınıfı ve `<Modül>DbContext.OnModelCreating`: yeni kolon, backfill yoksa nullable; check constraint metni
   DbContext üzerinde `internal const string …Check` olarak (testler karşılaştırır). Her yeni tabloda `CompanyId` ve
   modülün şirket sorgu filtresi.
2. Üret (.NET 10; araç sürümü `dotnet-tools.json`'da):

   ```bash
   dotnet tool restore
   dotnet tool run dotnet-ef migrations add <PascalName> \
     --project src/backend/Modules/<M>/GoymenERP.Modules.<M>.Infrastructure/GoymenERP.Modules.<M>.Infrastructure.csproj \
     --startup-project src/backend/GoymenERP.Api/GoymenERP.Api.csproj \
     --context <M>DbContext --output-dir Persistence/Migrations
   ```

   Migration, `.Designer.cs` ve güncel `ModelSnapshot` birlikte commit edilir. Dosya adı `yyyyMMddHHmmss_<Ad>.cs`,
   sınıf adı `<Ad>`.
3. `Down`'un **ilk** işlemi koruma: `IF EXISTS (… kaybolacak veri …) BEGIN THROW 51xxx, '<İngilizce neden>; <Migration>
   is not rolled back (forward fix).', 1; END;` — sonra üretilen drop'lar.
4. THROW numarası: kullanılmamış bir sonraki numara; `main` **ve diğer şeritlerin açık PR'ları** kontrol edilir.
   Modül README'sinin migration tablosuna yazılır.
5. Birim testi (`tests/GoymenERP.<M>.UnitTests/<M>PersistenceModelTests.cs`): son migration listesi ve snapshot
   eşleşmesi; nullability, check constraint SQL'i, indeks; `DownOperations[0]` THROW içeren tek `SqlOperation`.
6. Gerçek SQL testi (`tests/GoymenERP.Api.IntegrationTests/<M>SqlServerRelationalAcceptanceTests*.cs`): koruma
   zararsız satırlarla geçer; korunan satır varken `SqlException.Number == 51xxx` ile reddeder; satır yerinde kalır.
7. Aynı PR'da envanterler: ilişkisel test envanteri ([`tests.md`](tests.md)), mimari guard parmak izleri ve
   recovery migration sayısı ([`generated-files-and-pins.md`](generated-files-and-pins.md)).

## Tuzaklar

- Koruma her drop'tan **önce** gelir.
- Başka bir migration'ın THROW numarasını yeniden kullanmayın; günlüklerde belirsizleşir.
- Aktör kimliklerini karşılaştıran check'lerde ikili collation (`Latin1_General_100_BIN2`).
- Idempotency istek hash'ine giren bir kolonu değiştirmek eski anahtarların tekrar sonucunu değiştirir.
- Veri silme/arşivleme gibi saklama politikası seçimi geliştiricinin değildir: `NEEDS-SINAN`.

## Canlı ortama uygulama

Production başlangıçta migration yapmaz. Operatör taze yedekten sonra `database migrate --backup-confirmed`
komutunu çalıştırır (`src/backend/GoymenERP.Api/Startup/DatabaseCommandLine.cs`; rehber
[`CANLI_ORTAM_KURULUM_REHBERI_v1.md`](../operations/CANLI_ORTAM_KURULUM_REHBERI_v1.md)).
