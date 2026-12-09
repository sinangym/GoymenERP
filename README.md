# Göymen ERP

Göymen ERP, çok şirketli bir çelik/metal işletmesi için geliştirilen bağımsız ERP uygulamasıdır. Tek süreçte
çalışan bir **modüler monolittir**: .NET 10 ASP.NET Core API, 19 modül, SQL Server (EF Core) ve React +
TypeScript web uygulaması.

- Mimari genel bakış ve modül haritası: [`ARCHITECTURE.md`](ARCHITECTURE.md)
- Terimler ve karar kimlikleri (Cari, Tahsis, `SAT-D…`, K3, tren…): [`docs/GLOSSARY.md`](docs/GLOSSARY.md)
- Depo kuralları, mimari değişmezler ve PR kapısı: [`AGENTS.md`](AGENTS.md)
- Karar sicili: [`docs/decisions/KARAR_SICILI.md`](docs/decisions/KARAR_SICILI.md)

Kodun depoda bulunması, ilgili kullanıcı akışının kabul edildiği veya production'ın açıldığı anlamına gelmez.
Kabul kanıtı [kabul matrisinde](docs/acceptance/ACCEPTANCE_MATRIX.csv), teslim durumu
[`docs/handoffs/`](docs/handoffs/) altında izlenir.

## Proje yapısı

```text
src/
  backend/
    GoymenERP.Api/               API host: Program.cs, Endpoints/, <Modül>Runtime/, Shell/, Search/, Ai/, Startup/
    BuildingBlocks/              ortak çekirdek (GoymenERP.BuildingBlocks, GoymenERP.BuildingBlocks.SqlServer)
    DocumentGeneration/          PDF üretimi
    Modules/                     19 modül; her biri GoymenERP.Modules.<Modül>.{Domain,Application,Infrastructure}
      Accounting  AiKnowledge  Audit  Counterparty  Documents  Finance  Idempotency  Identity  Inventory
      Logistics  Manufacturing  Organization  Product  Purchasing  Reporting  Sales  SecurityEvents  Settings  Work
  frontend/goymen-erp-web/       React + TypeScript (ayrıntı: src/frontend/goymen-erp-web/README.md)
tests/
  GoymenERP.<Modül>.UnitTests/   modül birim testleri
  GoymenERP.Api.IntegrationTests/  HTTP, OpenAPI ve gerçek SQL Server kabul testleri
  GoymenERP.ArchitectureTests/   modül sınırı ve tenant filtresi korumaları
  GoymenERP.SqlServerRcsiReadiness.Tests/, GoymenERP.DocumentGeneration.Pdf.Tests/, …
  <snake_case>/                  CI'ın koştuğu Python araç/sözleşme testleri
contracts/                       üretilmiş/sabitlenmiş sözleşmeler: openapi, recovery, release, ai, migration, security
tools/                           üreticiler ve doğrulayıcılar
infra/                           docker-compose dosyaları, yedekleme betikleri, tarayıcı paketi override'ları
docs/                            kararlar, ADR'ler, spec'ler, operasyon rehberleri, ekran kataloğu
GoymenERP.slnx                   .NET çözüm dosyası
```

Her modülün kendi README'si vardır (`src/backend/Modules/<Modül>/README.md`); tablo `ARCHITECTURE.md` §3'te.

## Docker ile yerel çalıştırma

Tek komut (Docker ve Docker Compose v2 gerekir):

```bash
tools/dev.sh            # Windows: pwsh tools/dev.ps1
tools/dev.sh --down     # durdurur; veritabanı volume'u korunur
```

Script sırasıyla:

1. `.env` yoksa `.env.example`'dan oluşturur. SA parolası, yerel cursor imza anahtarları ve sentetik Ürün issuer
   kimlikleri eksik veya `CHANGE_ME` ise rastgele üretir; mevcut değerlere dokunmaz. `.env` git'e girmez.
2. SQL Server'ı başlatır ve sağlıklı olmasını bekler.
3. **Yalnız bu yerel compose SQL Server'ında** `GoymenErp` veritabanını oluşturur ve `READ_COMMITTED_SNAPSHOT`'ı açar.
4. API ve web'i `infra/docker-compose.yml` + `infra/docker-compose.dev.yml` ile başlatır, `/health/live` yanıt
   verene kadar bekler.

- Web: `http://localhost:5173`
- API: `http://localhost:5080`
- Canlılık: `http://localhost:5080/health/live`

`infra/docker-compose.dev.yml` anahtarları Development API'ye geçirir ve yalnız yerel veritabanında rolü, ataması ve
grant'i olmayan sentetik bir Ürün issuer kullanıcısı tohumlar; kimse onunla giriş yapamaz. Backend kodunda varsayılan
anahtar yoktur; Production anahtarsız açılmaz (fail-closed).

Development ortamında API, başlarken modüllerin migration'larını ve geliştirme seed verisini uygular. Parola veya
gerçek secret depoya yazılmaz.

**`.env` kaybolursa:** script yeni bir SA parolası ve yeni issuer kimlikleri üretir, ancak eski veritabanı volume'u eski
parolayı taşır; SQL Server sağlıklı olmaz veya seed çakışır. Yerel geliştirme verisini silmeyi göze alıyorsanız
compose `down` komutunu `-v` seçeneğiyle (volume'larla birlikte) çalıştırıp `tools/dev.sh`'i yeniden başlatın.

**Elle çalıştırma:** script olmadan `docker compose --env-file .env -f infra/docker-compose.yml up --build` de
çalışır; ancak aşağıdaki noktaları (RCSI, anahtarlar) kendiniz karşılamanız gerekir.

### Bilinen yerel kurulum noktaları

- **RCSI.** Uygulama veritabanında SQL Server `READ_COMMITTED_SNAPSHOT` açık olmalıdır; kapalıysa API başlarken
  durur (nedeni: `ARCHITECTURE.md` §6). `infra/docker-compose.yml` bunu açmaz (`tools/dev.sh` açar). Elle, yalnız yerel geliştirme veritabanında:
  `ALTER DATABASE [GoymenErp] SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE;`. Canlı ortam için
  [`SQL_SERVER_RCSI_READINESS_RUNBOOK.md`](docs/operations/SQL_SERVER_RCSI_READINESS_RUNBOOK.md).
- **Stok pozisyonu sayfalama anahtarı.** `Inventory:StockPositionCursorSigningKeyBase64` (en az 32 bayt, base64)
  verilmezse stok pozisyonu ve hareket listelerinde sonraki sayfa için cursor üretilirken 503 döner; Development
  istisnası yoktur.
- **Cari sayfalama anahtarı.** `Counterparty:CursorSigningKey` verilmezse Development/Testing'de geçici anahtar
  üretilir.
- **Ürün çalışma zamanı.** `ProductRuntime:IssuerLocalUserId` ve `ProductRuntime:IssuerExternalIdentityId`
  verilmezse Ürün çalışma zamanı kapalıdır: Ürün komutları, Ürün'e bağlı seçimler ve Ürün migration adımları
  çalışmaz. Issuer verildiğinde `ProductRuntime:CursorSigningKeyBase64` okunur; yoksa Development/Testing'de geçici
  anahtar üretilir, diğer ortamlarda uygulama başlamaz.

`infra/docker-compose.yml`, API konteynerine yalnız `ASPNETCORE_ENVIRONMENT`, `DB_PROVIDER` ve
`DB_CONNECTION_STRING` geçirir; `--env-file .env` yalnız compose dosyasındaki `${…}` değişkenlerini doldurur. Bu
yüzden yukarıdaki anahtarlar `.env`'e yazılarak tek başına konteynere ulaşmaz; `tools/dev.sh` bunları
`infra/docker-compose.dev.yml` üzerinden geçirir. Native çalıştırmada ortam değişkeni olarak
(`Inventory__StockPositionCursorSigningKeyBase64` biçiminde, `:` yerine `__`) verilirler.

## Native geliştirme

Çalışan bir SQL Server için bağlantıyı ortam değişkeniyle verin:

```bash
export DB_PROVIDER=SqlServer
export DB_CONNECTION_STRING="Server=localhost,1433;Database=GoymenErp;User Id=sa;Password=<yerel-secret>;TrustServerCertificate=True"
dotnet tool restore
dotnet run --project src/backend/GoymenERP.Api/GoymenERP.Api.csproj
```

Ayrı terminalde:

```bash
cd src/frontend/goymen-erp-web
npm ci
npm run dev
```

**Kimlik** (`src/backend/GoymenERP.Api/Security/ErpAuthenticationExtensions.cs`). Üç kip vardır:

- `DevelopmentBootstrap`: yalnız Development/Testing; `X-Development-User` başlığı, izinli kullanıcılar
  `src/backend/GoymenERP.Api/appsettings.Development.json` içinde (istemci varsayılanı `company-a-user`).
- `LocalAccount`: yerel ERP hesabı (KIM-D2: şimdilik yerel hesap, OIDC sonra ayar olarak).
- `OidcJwtBearer`: Testing dışında `Authentication:Mode` boşsa varsayılandır; `Authority` ve `Audience` verilmezse
  uygulama açılmaz. Sağlayıcı seçimi `OPEN-013` ile açıktır.

Boş olmayan `Authentication:Providers` listesi `Mode`'un yerine geçer ve birden çok kipi açabilir
(`DevelopmentBootstrap` hariç). Şirket/rol/izin kapsamının kaynağı her durumda ERP veritabanıdır.

**İstek başlıkları.** Şirket kapsamlı çağrılar `X-Company-Id` ister; değer sunucu tarafı rol atamalarına karşı
kontrol edilir. Değiştiren (mutating) komutlar `Idempotency-Key` ister; `X-Correlation-Id` gelmezse sunucu üretir.

## Veritabanı migration'ları

- **Development/Testing:** API başlarken (`DatabaseStartup:Mode=Initialize`, varsayılan) bütün modüllerin
  migration'larını uygular.
- **Production:** başlangıçta migration yapılmaz. Operatör, taze yedekten sonra API ikilisini şu komutla çalıştırır:

  ```bash
  dotnet GoymenERP.Api.dll database migrate --backup-confirmed
  ```

  Komut modülleri gözden geçirilmiş sırayla uygular (`src/backend/GoymenERP.Api/Startup/DatabaseCommandLine.cs`;
  Ürün çalışma zamanı kapalıysa Product ve ProductPriceList adımları atlanır), seed/grant/kullanıcı yazmaz ve RCSI kapalıysa başlamadan reddeder. Çıkış kodları: 0 tamam, 1 ret/hata, 2 kullanım.
  Rehber: [`CANLI_ORTAM_KURULUM_REHBERI_v1.md`](docs/operations/CANLI_ORTAM_KURULUM_REHBERI_v1.md).

- **İnceleme için SQL betiği:** tek bir DbContext için idempotent betik:

  ```bash
  dotnet tool run dotnet-ef migrations script --idempotent \
    --project src/backend/Modules/<Modül>/GoymenERP.Modules.<Modül>.Infrastructure/GoymenERP.Modules.<Modül>.Infrastructure.csproj \
    --startup-project src/backend/GoymenERP.Api/GoymenERP.Api.csproj \
    --context <Modül>DbContext \
    --output artifacts/<modül>-migration.sql
  ```

  Bütün modüllerin canlı şema paketi `tools/generate_production_migration_package.py` ile üretilir. Yeni migration
  ekleme adımları: `.claude/skills/ef-migration-forward-fix/SKILL.md`.

## Doğrulama komutları

Backend:

```bash
dotnet restore GoymenERP.slnx
dotnet build GoymenERP.slnx --configuration Release --no-restore
dotnet test GoymenERP.slnx --configuration Release --no-build
dotnet list GoymenERP.slnx package --vulnerable --include-transitive
```

Tek test projesi veya filtre:

```bash
dotnet test tests/GoymenERP.ArchitectureTests/GoymenERP.ArchitectureTests.csproj
dotnet test tests/GoymenERP.Sales.UnitTests/GoymenERP.Sales.UnitTests.csproj --filter "FullyQualifiedName~SalesDraft"
```

Frontend (CI ile aynı):

```bash
cd src/frontend/goymen-erp-web
npm ci
npm audit --audit-level=high
npm run lint
npm test -- --maxWorkers=1 --no-file-parallelism
npm run build
```

Hızlı yerel ön kontrol (SQL Server ve Docker gerekmez; CI kanıtı yerine geçmez):

```bash
python3 tools/pre_push_check.py          # hafif kontroller
python3 tools/pre_push_check.py --full   # recovery/release pin testleri de (temiz git ağacı ister)
```

### Gerçek SQL Server testleri

İlişkisel kabul testleri bağlantıyı yalnız ortam değişkeninden alır ve her test için benzersiz geçici veritabanı
açıp siler:

```bash
export GOYMEN_ERP_TEST_SQLSERVER_CONNECTION="Server=localhost,1433;Database=master;User Id=sa;Password=<yerel-secret>;Encrypt=True;TrustServerCertificate=True"
dotnet test tests/GoymenERP.Api.IntegrationTests/GoymenERP.Api.IntegrationTests.csproj \
  --configuration Release \
  --filter "FullyQualifiedName~SqlServerRelationalAcceptanceTests"
```

Değişken yoksa bu testler yerelde `Skipped` görünür; CI'daki SQL Server işleri değişkeni zorunlu tanımlar.
Yeni bir ilişkisel test eklendiğinde `tools/relational_inventory/<modül>.txt` envanterine de yazılır
(`.claude/skills/test-naming-and-groups/SKILL.md`).

`GOYMEN_ERP_TEST_SQLSERVER_DATA_DIRECTORY`, yalnız test sürecinde, önceden hazırlanmış mutlak bir dizine
ayarlanırsa `SqlServerRelationalApiFactory` kullanan yeni test veritabanlarının veri/log dosyaları o dizinde
oluşturulur (yalnız localhost, sentetik adlar; mevcut dosyalar üzerine yazılmaz).

### Üretilmiş dosyalar ve pin'ler

Bazı dosyalar üretilir ve testte sabitlenir. CI "drifted" veya "fingerprint" hatası verirse ilgili rehber:

| Hata / dosya | Rehber |
|---|---|
| `contracts/openapi/goymen-erp-v1.json`, "OpenAPI contract drift" | `.claude/skills/openapi-regenerate/SKILL.md` |
| "Recovery surface inventory" / "Release manifest" drifted | `.claude/skills/recovery-inventory-repin/SKILL.md` |
| `PlatformTenantQueryFilterBypassGuardTests` fingerprint | `.claude/skills/architecture-guard-repin/SKILL.md` |
| `main` ilerledi, pin dosyalarında çakışma | `.claude/skills/main-merge-resync/SKILL.md` |

## Geçici varsayımlar

- Hukuki şirket adları ve resmî bilgileri teyit edilmediği için seed'de `TBD-GOY-01/02` yer tutucuları kullanılır.
- OIDC sağlayıcısı ve dış erişim politikası `OPEN-013` kapanışında seçilir.
- SQL Server nihai ürün kararı değildir; PoC performans, Türkçe arama, restore ve veri hacmi testlerinden geçmelidir
  ([`docs/architecture/SQL_SERVER_POC.md`](docs/architecture/SQL_SERVER_POC.md)).
