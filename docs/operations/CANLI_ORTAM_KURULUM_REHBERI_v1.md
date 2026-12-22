# Canlı Ortam Kurulum Rehberi v1

- **Tarih:** 2026-11-10; dar kurulum kaynağı güncellemesi: 2026-11-29
- **Okuyucu:** Sinan ve BT sorumlusu (uzman olmayan okuyucu için sade dil)
- **İncelenen taban:** İlk rehber `main` / `78adcd68`; yalnız aşağıdaki kurulum/ilk yönetici/readiness farkları `ed76af16a` ve setup-status kaynağı `3fa028d31` üzerinden yenilendi. Diğer bölümler yeniden kabul edilmiş sayılmaz.
- **Durum:** Rehber / hazırlık belgesi. Karar değildir; yeni `OPEN-*`, karar kimliği veya
  rol/izin ataması üretmez. `KARAR_SICILI.md` ve `docs/decisions/**` değişmez.

---

## 1. Amaç ve kapsam

Bu belge, Göymen ERP'nin ilk canlı (production) kurulumunu sırasıyla anlatır: hangi
sunucular gerekir, hangi ayarlar girilir, veritabanı nasıl hazırlanır, uygulama nasıl
yayınlanır, yedek nasıl alınır.

Rehber **yalnız bugün kodun gerçekten istediklerine** dayanır. Repoda kararı verilmemiş
her nokta **"Sinan/BT seçer"** diye işaretlenmiştir; tahminle doldurulmamıştır.

### 1.1 İnsan kapıları (bu belge hiçbirini açmaz)

`AGENTS.md` "Değişmeyen insan kapıları" gereği şu adımlar **her zaman Sinan'ın somut
kararını** ister. Bu belgeyi okumak veya uygulamak onay yerine geçmez:

| Kapı | Ne demek | Kim karar verir |
|---|---|---|
| Deployment / ortam | Sunucuya ilk yükleme, ortam (environment) açma | Sinan |
| Gizli anahtarlar (secret) | Parola, imza anahtarı, bağlantı dizesi üretme ve saklama | Sinan + BT |
| Workflow etkinleştirme | GitHub Settings → Actions'ta otomasyon açma | Sinan |
| Rol / yetki / Critical | Bir kullanıcıya rol veya izin verme | Sinan |
| Production aktivasyonu | Sistemi gerçek kullanıcılara açma | Sinan |
| `OPEN-*` kapatma | Açık bir kararı kapatma | Sinan |

Bu belge workflow, deploy betiği veya `.github/**` değişikliği **eklemez**; içinde gerçek
parola veya anahtar **yoktur**.

### 1.2 Önce bilinmesi gereken: canlıya geçişi bugün durduran eksikler

Aşağıdaki durumlar kaynak varlığı ile gerçek ortam kabulünü ayırır. 29 Kasım güncellemesi
servis, rol, bayrak veya production ortamı açmaz; fresh-DB SQL ve gerçek kullanıcı tarayıcı
kurulum provası **NOT_RUN** olarak kalır.

| # | Güncel durum | Mevcut kaynak / kalan kapı |
|---|---|---|
| E1 | Yerel hesap giriş ekranı ve oturum akışı vardır; "canlı giriş kodu hiç yok" eski tespiti geçersizdir. Bu, seçilmemiş OIDC sağlayıcısının hazır olduğu anlamına gelmez. | `identity/LoginPage.tsx`, `identity/loginApi.ts`; onaylı kimlik modu, MFA ve gerçek giriş kabulü insan kapısıdır. |
| E2 | Production başlangıcı migration veya geliştirme seed'i çalıştırmaz. 2 Aralık 2026: şema için açık operatör komutu `database migrate --backup-confirmed` ve kaynak commit'e bağlı inceleme paketi üreticisi eklendi (Bölüm 4.2); boş RCSI veritabanında gerçek SQL kanıtı var. Gerçek hedefte uygulama, onaylı başlangıç verisi (şirket/rol/politika) ve provalar hâlâ insan kapısı/teslim konusudur. | Bölüm 4.2; şema kurmak veri/ilk rol kurmak değildir. |
| E3 | `identity bootstrap-founder` ve şirket açma/ilk yönetici atama owner'ları vardır; "ilk kullanıcı yolu yok" eski tespiti geçersizdir. | Bölüm 4.5. Komut, önceden mevcut onaylı şirket/rol/politika kayıtlarını gerektirir; bunları kendisi yaratmaz. Fresh DB'ye bu asgari kayıtların yüklenme artefaktı/gerçek girdileri ve insan seçimi bekler. |
| E4 | Mevcut `identity/AccessGrantPanel.tsx` ve Identity owner atama/onay akışları vardır; salt okuma iddiası geçersizdir. | Gerçek kişi–şirket–rol listesi, Critical/ikinci onay ve etkin atamalar insan kapısıdır; hazır ekran otomatik grant vermez. |

`/kurulum/sirketler` içindeki salt okunur durum paneli aynı açık group setup yetkisini
kullanır: şirket yaşam döngüsü ile sunucunun ürün/outbox/muhasebe kabul anahtarlarını
ayırır. Resmî tatil takvimini yalnız gerçekten erişilebilen etkin şirket bağlamında okur;
öteki şirketlerde **doğrulanamadı** gösterir. Bu, tüm çalışma takvimlerinin, mesaj tesliminin,
muhasebe kaydının veya işletme kabulünün tamamlandığı anlamına gelmez.

---

## 2. Gerekenler listesi

Yalnız kodun bugün istedikleri yazılmıştır. Donanım boyutu (CPU/RAM/disk/RAID/UPS)
`OPEN-014` kapsamında **açıktır**; gerçek envanter repoda yoktur
(`docs/decisions/ACIK_KARARLAR.md`).

| Bileşen | Kodun istediği | Seçim |
|---|---|---|
| **Barındırma yönü** | On-prem/hibrid, VPN erişimli, tesis dışı şifreli yedek yönü korunur (`docs/architecture/DEPLOY_BACKUP_RPO_RTO.md`, `OPEN-014`). | Kendi sunucu odası mı, kiralık sunucu mu, karma mı: **Sinan/BT seçer** |
| **API sunucusu** | .NET 10 ASP.NET Core çalışma zamanı (`global.json` SDK `10.0.300`). Linux konteyner (`src/backend/GoymenERP.Api/Dockerfile`, port 8080) veya doğrudan Windows/Linux kurulumu. **Belge Kasası açılacaksa Windows Server zorunlu** (aşağıya bakın). | İşletim sistemi ve konteyner/doğrudan kurulum: **Sinan/BT seçer** |
| **Veritabanı** | Microsoft SQL Server. Testler ve CI `mcr.microsoft.com/mssql/server:2022-latest` ile koşuyor (`infra/docker-compose.yml`). Türkçe harmanlama `Turkish_100_CI_AS` kullanılır (`ProductPriceListDbContext.cs`). Kimlik modülü veritabanında **RCSI** (`READ_COMMITTED_SNAPSHOT ON`) açık olmasını şart koşar (`docs/operations/SQL_SERVER_RCSI_READINESS_RUNBOOK.md`). | Sürüm (2022 önerilen, CI ile aynı), lisans türü (Standard/Enterprise; Developer canlıda kullanılamaz), tek sunucu / kümeleme: **Sinan/BT seçer** |
| **Belge deposu (dosyalar)** | Canlıda belgeler **sunucudaki bir klasöre** yazılır (`Documents:ObjectStore:RootPath`) ve her yükleme **Windows Defender** (`MpCmdRun.exe`) ile taranır. İkisi birlikte verilmezse yükleme/indirme 503 döner; yarım ayar başlangıçta hata verir. Defender yalnız Windows'ta çalışır. (`DocumentsModuleExtensions.cs`, `DocumentsRuntimeExtensions.cs`) | Belge Kasası ilk gün açılacak mı, klasör hangi diskte/paylaşımda: **Sinan/BT seçer**. Not: `.env.example`'daki `OBJECT_STORAGE_*` (S3) satırları bugün API tarafından **okunmuyor**. |
| **Ön yüz (web) sunucusu** | Statik dosyalar (`npm run build` çıktısı `dist/`). Örnek: nginx (`src/frontend/goymen-erp-web/nginx.conf`, `Dockerfile`). `/api/` isteklerini API'ye yönlendirir; diğer her yolu `index.html`'e düşürür. | nginx / IIS / başka: **Sinan/BT seçer** |
| **Alan adı + TLS (HTTPS)** | API kendi içinde HTTPS yönlendirmesi veya HSTS yapmıyor (`Program.cs`'te yok); TLS önündeki ters vekilde (reverse proxy) sonlanmalı. Kimlik sağlayıcı adresi canlıda **mutlaka HTTPS** olmalı (`ErpAuthenticationExtensions.cs`). | Alan adı, sertifika kaynağı (kurumsal CA / Let's Encrypt / ticari), yalnız VPN içi mi dış erişim mi: **Sinan/BT seçer** |
| **Kimlik sağlayıcı (OIDC/SSO)** | Standart OIDC/JWT: bir `Authority` (HTTPS adres) ve `Audience`. Sağlayıcıdan bağımsız yazılmış (`docs/adr/ADR-004-identity-and-authorization.md`). | Sağlayıcı (ör. Microsoft Entra ID, Keycloak vb.), MFA, dış erişim: **`OPEN-013`, Sinan seçer** |
| **E-posta** | Kodda e-posta gönderen bir servis veya SMTP ayarı **yok**. | Gerekmez (bugün) |
| **Dış entegrasyon** | İlk sürümde muhasebe/e-belge/banka entegrasyonu yok (`OPEN-016`). TCMB kur çekme kapalı varsayılanla gelir (`Settings:ExchangeRates`). | TCMB açılsın mı: **insan kapısı, Sinan seçer** |
| **Yedekleme alanı** | Tesis dışı, şifreli yedek hedefi (`DEPLOY_BACKUP_RPO_RTO.md`). | Hedef (ikinci lokasyon, bulut, bant): **Sinan/BT seçer** |

---

## 3. Gizli anahtarlar ve yapılandırma anahtarları

**Değer yazılmaz.** Gizli olanlar (🔒) kaynak koda, `appsettings*.json`'a veya bu belgeye
**asla** yazılmaz; sunucunun ortam değişkenine veya bir gizli kasa (secret store)
ürününe konur. Hangi kasanın kullanılacağı **Sinan/BT seçer**.

ASP.NET Core kuralı: `Bolum:Alt` anahtarı ortam değişkeninde `Bolum__Alt` (iki alt çizgi)
olarak yazılır. Örnek: `Authentication:Oidc:Authority` → `Authentication__Oidc__Authority`.

### 3.1 Zorunlu olanlar

| Anahtar | Gizli mi | Ne işe yarar | Nereden okunur |
|---|---|---|---|
| `ASPNETCORE_ENVIRONMENT` | Hayır | Ortam adı. Canlıda `Production` olmalı. `Development`/`Testing` canlıda **kullanılmaz** (geliştirme girişi ve otomatik seed bu adlara bağlı). | ASP.NET Core; `Program.cs`, `ErpAuthenticationExtensions.cs` |
| `DB_CONNECTION_STRING` (veya `ConnectionStrings:GoymenErp`) | 🔒 | SQL Server bağlantı dizesi. Canlıda `Encrypt=True` ve geçerli sertifika önerilir; `TrustServerCertificate=True` yalnız geliştirme içindir. | Tüm modül `*ModuleExtensions.cs` dosyaları (`configuration["DB_CONNECTION_STRING"] ?? GetConnectionString("GoymenErp")`) |
| `DB_PROVIDER` | Hayır | Yalnız `SqlServer` desteklenir; boşsa `SqlServer` varsayılır. | `DocumentsModuleExtensions.cs` ve diğer modüller |
| `Authentication:Mode` | Hayır | Canlıda `OidcJwtBearer` (boşsa da bu). `DevelopmentBootstrap` canlıda başlangıçta **reddedilir**. | `src/backend/GoymenERP.Api/Security/ErpAuthenticationExtensions.cs` |
| `Authentication:Providers` (isteğe bağlı liste) | Hayır | ID-6: birden çok giriş şemasını açar; liste doluysa `Authentication:Mode` yerine geçer. Öğeler yalnız `LocalAccount` ve `OidcJwtBearer`; OIDC yalnız listede adı geçerse açıktır (varsayılan kapalı). Liste dizin anahtarlarıyla verilir (`Authentication:Providers:0`, `Authentication:Providers:1`; ortam değişkeninde `Authentication__Providers__0`); virgüllü tek değer, boş/yinelenen öğe ve `DevelopmentBootstrap` başlangıçta **reddedilir**. Production kimlik sağlayıcısı seçimi `OPEN-013` insan kapısıdır. | Aynı dosya |
| `Authentication:Oidc:Authority` | Hayır | Kimlik sağlayıcının HTTPS adresi (kullanıcı bilgisi, sorgu, `#` içermez). | Aynı dosya |
| `Authentication:Oidc:Audience` | Hayır | Token'ın bu API için verildiğini gösteren hedef adı. | Aynı dosya |
| `Authentication:Oidc:RequireHttpsMetadata` | Hayır | Canlıda `true` olmak **zorunda**; `false` başlangıçta reddedilir. | Aynı dosya |
| `Cors:AllowedOrigins` | Hayır | Tarayıcının API'ye istek atabileceği ön yüz adres(ler)i. Varsayılan `http://localhost:5173` canlıda **değiştirilmeli**. Ön yüz ve API aynı alan adında `/api/` ile sunuluyorsa gerekmeyebilir. | `Program.cs` (`GetSection("Cors:AllowedOrigins")`) |
| `Counterparty:CursorSigningKey` | 🔒 | Cari listelerinde sayfalama imleçlerini imzalar. Base64, **en az 32 bayt**. Canlıda geçici anahtar üretilmez; verilmezse Cari sayfalaması çalışmaz. | `CounterpartyCursorCodec.cs`, `CounterpartyModuleExtensions.cs` |
| `Inventory:StockPositionCursorSigningKeyBase64` | 🔒 | Stok durumu ve hareket zaman çizelgesi sayfalaması için imza anahtarı. Base64, en az 32 bayt. Verilmezse bu okumalar 503 döner. | `Program.cs`, `InventoryStockPositionCursorCodec.cs` |

İmza anahtarları rastgele üretilmeli (ör. 32 bayt kriptografik rastgele → base64) ve
her ortamda farklı olmalı. Üretme ve saklama yöntemi: **Sinan/BT seçer**.

### 3.2 Özelliğe bağlı olanlar (açılmazsa boş kalır)

| Anahtar | Gizli mi | Ne işe yarar | Boş kalırsa | Nereden okunur |
|---|---|---|---|---|
| `Documents:ObjectStore:RootPath` | Hayır (yol) | Belge dosyalarının yazılacağı sunucu klasörü. | Belge yükleme/indirme 503 | `DocumentsModuleExtensions.cs` |
| `Documents:Scanner:Mode` | Hayır | Canlıda `WindowsDefender`, boş veya `None` (`None` yalnız klasör ve Defender hiç ayarlanmamışsa geçerlidir; belge kasası kapalı kalır). `DevelopmentSignature` canlıda reddedilir. | — | Aynı dosya |
| `Documents:Scanner:Defender:ExecutablePath` | Hayır | `MpCmdRun.exe` tam yolu. `RootPath` ile **birlikte** verilmeli. | Belge Kasası kapalı | Aynı dosya |
| `Documents:Scanner:Defender:QuarantinePath` | Hayır | Tarama sırasında geçici klasör. | Sistem geçici klasörü | Aynı dosya |
| `Documents:Scanner:Defender:TimeoutSeconds` | Hayır | Tarama zaman aşımı (varsayılan 120). | Varsayılan | `appsettings.json` |
| `Documents:Scanner:Defender:MaximumConcurrentScans` | Hayır | Aynı anda en çok tarama (varsayılan 2). | Varsayılan | `appsettings.json` |
| `Documents:MaximumUploadBytes` | Hayır | En büyük dosya (varsayılan 20 MiB; 2026-09-30 kullanıcı kararı). | Varsayılan | `appsettings.json` |
| `ProductRuntime:IssuerLocalUserId`, `ProductRuntime:IssuerExternalIdentityId` | Hayır | Ürün pilot yetkilisinin doğrulanmış kimlik bağı. İkisi birlikte verilir. | Ürün modülü kapalı | `src/backend/GoymenERP.Api/ProductRuntime/ProductRuntimeExtensions.cs` |
| `ProductRuntime:CursorSigningKeyBase64` | 🔒 | Ürün listesi imleç imzası (ürün modülü açıksa zorunlu). | — | Aynı dosya |
| `Settings:ExchangeRates:TcmbEnabled`, `TcmbBaseAddress`, `TcmbTimeoutSeconds` | Hayır | TCMB kur bültenini çekme. Açılması **insan kapısı**. | Kapalı (kur içe alma reddedilir) | `ExchangeRateSources.cs` |
| `Logging:LogLevel:*` | Hayır | Log seviyesi (varsayılan `Information`, `Microsoft.AspNetCore` = `Warning`). | Varsayılan | `appsettings.json` |
| `AllowedHosts` | Hayır | Kabul edilen alan adları (varsayılan `*`). Canlıda gerçek alan adıyla daraltılması önerilir. | `*` | `appsettings.json` |

### 3.3 Canlıda **verilmemesi** gerekenler

| Anahtar | Neden |
|---|---|
| `DatabaseStartup:Mode` | Yalnız `Initialize`/`ValidateOnly`; `ValidateOnly` canlıda reddedilir (`Startup/DatabaseStartupMode.cs`). Boş bırakın. |
| `BootstrapIdentity:*`, `VITE_BOOTSTRAP_IDENTITY_ENABLED=true`, `VITE_DEV_USER` | Geliştirme girişi. Canlıda açılmaz. |
| `C01E2e:*`, `BrowserSuiteFixture:*`, `BrowserSuiteApi:*` | Test/E2E düzeneği anahtarları. |
| `MSSQL_SA_PASSWORD` | Yalnız yerel Docker geliştirmesi (`infra/docker-compose.yml`). Uygulama `sa` hesabıyla bağlanmamalı. |
| `Work:OutboxDispatcher:*` | `Program.cs` artık `AddWorkOutboxDispatcher` çağırır; servis yalnız `Enabled=true` ve geçerli mevcut ayarlarla başlar. Açılması/değerleri insan kapısıdır; bu rehber açmaz (`WorkOutboxDispatcherOptions.cs`). |

### 3.4 Ön yüz derleme değişkenleri (derleme anında gömülür)

| Değişken | Ne işe yarar | Canlı değeri |
|---|---|---|
| `VITE_API_BASE_URL` | API adresi. Boşsa `/api/v1` (aynı alan adı). | Aynı alan adı kullanılırsa **hiç tanımlamayın** (boş değer verilmez) |
| `VITE_BOOTSTRAP_IDENTITY_ENABLED` | Geliştirme girişi | `false` (Dockerfile varsayılanı) |

Ön yüz değişkenleri tarayıcıya gömülür; bunlara **asla gizli bilgi** konmaz.

---

## 4. Adım adım kurulum

Öneri: önce aynı adımlarla bir **Test/UAT** ortamı kurun, orada deneyin, sonra canlıya
tekrarlayın (`DEPLOY_BACKUP_RPO_RTO.md` "Ortamlar").

### 4.1 Veritabanı

1. SQL Server'ı kurun (sürüm/lisans: Bölüm 2). Sunucu harmanlaması Türkçe karakterleri
   desteklemeli; uygulama gereken yerde `Turkish_100_CI_AS`'yi kendisi belirtir.
2. Boş bir veritabanı oluşturun (adı **Sinan/BT seçer**; geliştirmede `GoymenErp`).
3. **RCSI'yi açın.** Kimlik modülü `sys.databases.is_read_committed_snapshot_on = 1`
   değilse yetki okumasını reddeder. Kontrol ve bakım penceresi adımları için
   `docs/operations/SQL_SERVER_RCSI_READINESS_RUNBOOK.md` dosyasını izleyin
   (özellikle "RCSI-OFF remediation"). `ALTER DATABASE` komutunu BT, onaylı bakım
   penceresinde çalıştırır.
4. Uygulama için **ayrı bir SQL kullanıcısı** oluşturun (`sa` değil). Gereken izin
   düzeyi (migration'ı aynı kullanıcı mı, ayrı yönetici hesabı mı uygular) **Sinan/BT
   seçer**. Öneri: migration için yetkili ayrı hesap, uygulama için daha dar hesap.
5. Bağlantı dizesini (🔒 `DB_CONNECTION_STRING`) gizli kasaya koyun.

### 4.2 Migration (şema) uygulama

**2 Aralık 2026 güncellemesi (W1-ORG/BOOTSTRAP).** Ölçülen gerçek: bu migration seti **düz SQL betiğiyle
kurulamaz**. Hem `--idempotent` hem tam (`--idempotent` olmayan) EF betiği boş SQL Server 2022 veritabanında
ilk bağlamda (`OrganizationDbContext`, `20260831142045_AddCompanyFiscalRuntimeSeed`) `Invalid column name 'Vkn'`
ile durur, çünkü migration aynı adımda eklediği kolonu hemen kullanır ve SQL Server bütün batch'i önce derler.
Uygulamanın kendi EF migrator'ı komutları tek tek çalıştırdığı için aynı set sorunsuz uygulanır. Bu nedenle:

- **Uygulama:** aynı commit'ten yayımlanan API, hedef bağlantı dizesiyle
  `dotnet GoymenERP.Api.dll database migrate --backup-confirmed` olarak çalıştırılır (`Startup/DatabaseCommandLine.cs`).
  Web sunucusu başlamaz; RCSI hazır değilse hiçbir migration uygulanmadan durur; modüller aşağıdaki sırayla kendi
  migration giriş noktalarıyla uygulanır (Organization ve Identity için seed çalıştırmayan `Migrate…SchemaAsync`);
  Ürün adımları Ürün çalışma zamanı kapısına bağlıdır; sonunda `/health/ready` ile aynı şema denetimi çalışır.
  Seed, şirket, kullanıcı, rol, yetki veya politika kaydı yazılmaz. Çıkış: 0 tamamlandı, 1 reddedildi/başarısız,
  2 kullanım. Kanıt: `PlatformDatabaseMigrateCommandSqlServerRelationalAcceptanceTests` (boş RCSI veritabanında
  21 bağlam kaynak migration listesine eşit, seed yok, ikinci çalıştırma değişiklik yapmaz, readiness 200; RCSI
  kapalıyken ret ve hiç migration tablosu yok).
- **İnceleme paketi:** `python3 tools/generate_production_migration_package.py --output <boş-klasör>` temiz bir
  commit'te API'yi bir kez derler ve her bağlam için `dotnet-ef migrations script` inceleme kopyasını, `ORDER`,
  `manifest.json` (kaynak commit, bağlam başına migration listesi ve SHA-256) ve `SHA256SUMS` dosyalarını üretir;
  `--check <klasör>` paketi .NET olmadan yeniden doğrular. Paket içindeki `KURULUM.md` operatör adımlarını verir.
  Kod içindeki gözden geçirilmiş sıra, migration'ı olan bütün bağlamları birebir kapsamazsa ya da bir betik kendi
  bağlamının bir migration'ını içermezse araç durur. SQL dosyaları doğrudan uygulanmaz.
- Aşağıdaki 2. adımdaki `--startup-project <Infrastructure>` örneği çalışmaz (Infrastructure projeleri
  `Microsoft.EntityFrameworkCore.Design` içermez); başlangıç projesi `src/backend/GoymenERP.Api/GoymenERP.Api.csproj`
  olmalıdır. Araç bunu kendisi kullanır.
- S4 (uygulama yöntemi) seçimi Sinan/BT'dedir; bu güncelleme yalnız düz SQL yolunun ölçülen sınırını ve hazır komutu kaydeder.

Canlıda uygulama şemayı **kendisi kurmaz** (E2). `Program.cs` yalnız
`Development`/`Testing` ve `DatabaseStartup:Mode=Initialize` birleşiminde
`Initialize…ModuleAsync` çağırır. Production için `ValidateOnly` seçilerek bu davranış
etkinleştirilemez; bu mod da yalnız geliştirme/test içindir.

Mevcut yeniden kullanım yolu EF Core migration kaynakları ve her context'in
`*DesignTimeDbContextFactory.cs` dosyasıdır. Artık **ProductPriceList** için de fabrika
vardır; SQL üretimi için API'yi/ürün issuer'ını açmak gerekmez. Aşağıdaki liste mevcut
21 context'i kapsar; yayın adayının tam SHA'sında yeniden sayılmalıdır:

| Infrastructure modülü | Context adı (`--context`) |
|---|---|
| Organization | `OrganizationDbContext` |
| Settings | `SettingsDbContext` |
| Identity | `IdentityDbContext` |
| Audit | `AuditDbContext` |
| SecurityEvents | `SecurityEventsDbContext` |
| Idempotency | `CommandExecutionDbContext`, `GroupSharedCommandDbContext` |
| Counterparty | `CounterpartyDbContext` |
| Inventory | `InventoryDbContext` |
| Product | `ProductDbContext`, `ProductPriceListDbContext` |
| Finance | `FinanceDbContext` |
| Sales | `SalesDbContext` |
| Manufacturing | `ManufacturingDbContext` |
| Logistics | `LogisticsDbContext` |
| Purchasing | `PurchasingDbContext` |
| Accounting | `AccountingDbContext` |
| Work | `WorkDbContext` |
| Reporting | `ReportingDbContext` |
| AiKnowledge | `AiKnowledgeDbContext` |
| Documents | `DocumentsDbContext` |

1. Sabit yayın SHA'sını, paket bağımlılıklarını ve migration sırasını dondurun. Mevcut
   `tools/generate_release_manifest.py --source-commit <40 karakterlik küçük harf tam SHA>`
   yalnız kaynak manifesti üretir; bir deployment veya SQL kabulü değildir.
2. Her satır için kaynak projeyi
   `src/backend/Modules/<Modül>/GoymenERP.Modules.<Modül>.Infrastructure` olarak seçin;
   **aynı Infrastructure projesini** startup-project yaparak mevcut tasarım zamanı
   fabrikasını kullanın. Kökteki `dotnet-tools.json` (`dotnet-ef 10.0.8`) manifestini kullanarak `dotnet tool restore` sonrasında
   örnek üretim şablonu:
   `dotnet ef migrations script --idempotent --context <Context> --project <Infrastructure> --startup-project <Infrastructure> --output <onaylı-artefakt-yolu.sql>`.
   Bu bir uygulanmış paket veya denenmiş komut iddiası değildir; bu tur üretilmedi/çalıştırılmadı.
   Tasarım zamanı bağlantıları hedef canlı bağlantısı değildir; `database update` ile
   örtülü hedef seçmeyin. Üretim artefaktlarına kaynak SHA/context ve dosya hash'leri bağlanmalıdır.
3. DBA/BT SQL'i ve cross-context yabancı anahtarlarını inceler. Mevcut geliştirme sırası
   Organization → Settings → Identity → Audit → SecurityEvents → CommandExecution →
   Counterparty → Inventory → Product + GroupSharedCommand → ProductPriceList → Finance →
   Sales → Manufacturing → Logistics → Purchasing → Accounting → Work → Reporting →
   AiKnowledge → Documents'tır. Product grubunun çalışma zamanı kullanımı mevcut insan
   kapısıyla koşulludur; kapalı bayrak SQL/seed bağımlılıkları incelenmeden açılmaz.
4. Aynı SHA'nın gözden geçirilmiş şema artefaktı **izole fresh Test/UAT DB'de** uygulanır;
   gerçek RCSI/constraint/migration-history, failure/rollback ve restore kanıtı alınır.
   Seed ayrı işlemdir: geliştirme JSON'unu veya test hesaplarını production'a kopyalamayın.
   Onaylı gerçek şirket/rol/politika referanslarını ve minimal yükleme artefaktını ayrıca
   hazırlayıp gözden geçirmek halen gereken somut teslimdir; migration SQL'i bunu tamamlamaz.
5. Work migration'ları artık mevcut başlangıç zincirindedir; önceki "çağrılmıyor" tespiti
   geçersizdir. Reporting, AiKnowledge ve SecurityEvents de kaynak envanterinde atlanmamalıdır.
6. `DatabaseSchemaCompatibilityHealthCheck` artık **18 context'i** birebir migration
   geçmişiyle denetler: Organization, Settings, Identity, Audit, CommandExecution,
   Counterparty, Inventory, Product, ProductPriceList, GroupSharedCommand, Finance, Sales,
   Manufacturing, Logistics, Purchasing, Accounting, Documents, Work. Product runtime
   kapalıyken yalnız Product/ProductPriceList/GroupSharedCommand atlanır.
7. **SecurityEvents, Reporting ve AiKnowledge** bu health listesinin dışındadır; bunların
   gerçek migration history'si de kaynak migration listesiyle ayrıca karşılaştırılır.
   `dotnet ef migrations list --no-connect --context <Context> --project <Infrastructure> --startup-project <Infrastructure>`
   mevcut fabrikayı kullanır; gerçek DB history'sini okuduğu veya kabul verdiği varsayılmaz.
   History şeması/tablo adı her fabrikanın `MigrationsHistoryTable` ayarından alınır;
   tek ortak history tablosu varsayılmaz. `/health/ready=200` bütün context/işletme kabulü değildir.

Down bazı gerçek verileri korumak için ilk adımda `THROW` ile reddeder; sırf rollback
kolaylaşsın diye guard kaldırılmaz. Uygulama/geri dönüş paketi ile migration öncesi tam
backup ve gerçek restore provası beraber değerlendirilir. Bu rehber hiçbir DB'ye
bağlanmadı; production migration/seed çalıştırmadı.

### 4.3 API yayını

1. Yayın paketini aynı commit'ten üretin. İki hazır yol var:
   - Konteyner: `src/backend/GoymenERP.Api/Dockerfile` (port 8080, `dotnet GoymenERP.Api.dll`).
   - Doğrudan: `dotnet publish src/backend/GoymenERP.Api/GoymenERP.Api.csproj -c Release -o <klasör>`.
   Belge Kasası açılacaksa Windows sunucu ve doğrudan kurulum (veya Windows konteyner)
   gerekir, çünkü Defender taraması Linux'ta çalışmaz.
2. Bölüm 3.1'deki zorunlu anahtarları ortam değişkeni/gizli kasa üzerinden verin;
   `ASPNETCORE_ENVIRONMENT=Production`.
3. Uygulamayı servis olarak çalıştırın (Windows Service / systemd / konteyner
   orkestrasyonu: **Sinan/BT seçer**).
4. Başlangıç hata verirse mesaj Türkçedir ve hangi anahtarın eksik/yanlış olduğunu söyler
   (örn. "OIDC/JWT için Authentication:Oidc:Authority ve Audience zorunludur.").
5. Kontrol: `GET /health/live` → 200 (uygulama ayakta), `GET /health/ready` → 200 (şema
   uyumlu). Bu iki uç kimlik istemez; dışarıya açılıp açılmayacağı **Sinan/BT seçer**
   (öneri: yalnız iç ağ/izleme).

### 4.4 Ön yüz yayını

1. `src/frontend/goymen-erp-web` klasöründe: `npm ci` → `npm run lint` → `npm test` →
   `npm run build`. Çıktı `dist/` klasörüdür (`package.json`).
2. `VITE_BOOTSTRAP_IDENTITY_ENABLED=false` ile derleyin (Dockerfile varsayılanı).
3. `dist/` içeriğini web sunucusuna koyun. Örnek nginx ayarı repoda:
   `src/frontend/goymen-erp-web/nginx.conf` — `/api/` isteklerini API'ye yönlendirir,
   SPA yollarını `index.html`'e düşürür. Canlıda bunun önüne **443/TLS** dinleyen bir
   blok ve gerçek alan adı eklenmelidir (örnek dosya yalnız port 80 dinler).
4. Yerel hesap girişinin mevcut olması gerçek ortam kabulü değildir. Onaylı kimlik modu,
   HTTPS/cookie, parola değişikliği, MFA ve şirketler arası olumsuz erişim gerçek kullanıcıyla
   doğrulanır; OIDC veya başka sağlayıcı kendiliğinden açılmaz.

### 4.5 İlk kurucu, şirketler ve ilk şirket yöneticisi

**2 Aralık 2026 güncellemesi (S5, Sinan cevabı Issue #1189 7349142492: "Onaylı dosyadan tek komut").** Boş veritabanında
`database migrate` sonrası ilk şirketler ve Sistem Yöneticisi rol tanımı onaylı bir dosyadan
`dotnet GoymenERP.Api.dll setup initial-reference --file <onaylı.json>` (önce denetim) ve aynı komutun `--apply`
biçimiyle yüklenir (`Startup/SetupCommandLine.cs`). Biçim: `docs/operations/veri/ilk_kurulum_referansi_v1.ornek.json`
(SENTETIK örnek). Komut dosyayı ve onay alanını denetler, şirketlerde alan adı/VKN kontrol hanesi ve yer tutucu kurallarını,
rolde `Identity:AdminRoleCode` eşliğini, katalogda olan ve en az bir Critical izin taşıyan listeyi ister; ilk yönetici
seçme izni (KIM-D56) rol paketine giremez. Yazma Organization ve Identity sahipleri üzerinden Serializable işlemle olur;
aynı dosya ikinci kez hiçbir şeyi değiştirmez, kayıtlı veriden farklı bir dosya ya da dosyanın adlandırmadığı bir şirket
yüklemeyi reddeder. **Hiçbir rol atanmaz ve hiçbir yetki verilmez**; sıradaki adım `identity bootstrap-founder`'dır.
Gerçek dosyanın içeriği (şirket kimlikleri, GIN yer tutucusunun durumu, ROL-D6 izin listesi) Sinan onayıyla hazırlanır.
Kanıt: `PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests`, `SetupInitialReferenceCommandLineTests`.
Bu yükleme ERP denetim satırı yazmaz (komut çıktısı dosya SHA-256'sını ve onay alanını verir; operatör saklar); kalıcı
denetim kaydı hemen ardından çalışan kurucu kurulumundan gelir.

**6 Aralık 2026 güncellemesi (Sinan cevabı Issue #1189 7464560189: "kurulum dosyası yolu").** Onaylı rol kataloğu aynı
tek seferlik kurulumda yüklenir; rol oluşturan bir API yoktur ve açılmaz.

- **`roles` bloğu.** Dosyaya isteğe bağlı bir `roles` listesi eklenir; her öğe `systemAdministratorRole` ile aynı
  biçimdedir (`id`, `code`, `name`, `permissions`). Biçim adı `goymenerp.initial-reference.v1` olarak kalır: `roles`
  alanı olmayan (veya `null` olan) dosya önceki gibi davranır, yeni sürüm gerekmez. Alan verildiyse boş olamaz.
- **Denetim (hiçbir şey yazılmadan reddeder).** Kimlikler ve kodlar Sistem Yöneticisi dahil bütün rollerde tekildir (kod
  karşılaştırması büyük/küçük harf duyarsızdır); kod en çok 64, ad en çok 200 karakterdir; izin listesi dolu, tekrarsız ve
  katalogdadır. İlk yönetici seçme izni (KIM-D56) hiçbir role, şirket açma izni (`organization.companies.open`, ROL-D39)
  hiçbir katalog rolüne konamaz. `SYSTEM_ADMINISTRATOR` kodu yalnız `systemAdministratorRole` alanında kullanılır.
  Katalog rollerinde Critical izin bulunabilir: onaylı dosya insan kararıdır (Sinan 6 Aralık 2026, Issue #1189
  7464636117).
- **Yükleme.** `--apply` önce rolleri veritabanıyla karşılaştırır, sonra şirketleri ve rolleri yükler; rol
  karşılaştırması reddederse şirket de yazılmaz. Rol yüklemesi tek Serializable işlemdir. Boş veritabanında bütün roller
  oluşur; aynı dosya ikinci kez hiçbir şeyi değiştirmez (her rol için "zaten aynı"); kayıtlı bir rol dosyadan farklıysa
  veya dosyada olmayan bir rol kayıtlıysa yükleme bütünüyle reddedilir. Uygulama ayrıntısı (geri alınabilir): daha önce
  yalnız Sistem Yöneticisiyle kurulmuş veritabanına aynı Sistem Yöneticisini tekrarlayan dosya eksik katalog rollerini
  ekler; kayıtlı hiçbir rol değişmez.
- **Sistem rolü işareti.** Sistem Yöneticisi ve Sistem Yöneticisi Yedeği (`SYSTEM_ADMINISTRATOR_BACKUP`) sistem rolü
  olarak, diğer katalog rolleri sistem rolü olmadan kaydedilir. Ürün ana verisini yalnız bu iki rol tutabilir (Sinan 6
  Aralık 2026); atama ve erişim talebi akışları işarete bakmaz, katalog rolleri bu akışlarla atanabilir. Uygulama
  ayrıntısı (geri alınabilir).
- **Rol içeriğinin kaynağı.** `python3 -I -S -B tools/build_initial_reference_roles.py` onaylı
  `docs/delivery/ROL_YETKI_TASLAGI_v1.csv` dosyasından `roles` listesini (bayraksız) veya `--system-administrator-role`
  ile `systemAdministratorRole` nesnesini üretir; çıktı aynı CSV için bayt bayt aynıdır (rol kimlikleri sabit ad alanından
  UUIDv5). Kural: `+` ve `K` hücreleri izni verir; `IK` hücreleri yalnız SYS, GM, FIN, FINM ve MUHM sütunlarında verir
  (ROL-D43, ROL-D44), diğer sütunlarda CSV kararla `+`/`K` yapana kadar dışarıda kalır. SYS sütunu ikiye ayrılır (ROL-D34,
  ROL-D43): Sistem Yöneticisi = SYS − `identity.access.approve`; Sistem Yöneticisi Yedeği = SYS − `identity.roles.manage`.
  Tanınmayan hücre değeri, tekrar eden izin veya eksik sütun aracı durdurur. Üretilen listeyi dosyaya koymak ve dosyayı
  onaylatmak insan adımıdır.
- **Değişmeyen insan kapıları.** Bu yükleme rol **tanımlarını** yazar; kişilere rol atamaz ve yetki vermez. Kurucu
  akışı (`identity bootstrap-founder`), ilk atama paketi (ROL-D30) ve kişi–rol atamaları önceki gibi ayrı insan
  kararlarıdır.

Kanıt: `PlatformInitialReferenceCommandSqlServerRelationalAcceptanceTests` (rollerle yükleme, tekrar, farklı rol reddi),
`SetupInitialReferenceCommandLineTests`, `IdentityInitialReferenceRolesTests`, `tests/initial_reference_roles/`.

Mevcut native komut yayın paketinde `dotnet GoymenERP.Api.dll identity bootstrap-founder`
olarak çalıştırılabilir; **bu rehber komutu çalıştırmaz**. `IdentityCommandLine.RunAsync`
yalnız LocalAccount modu, gerçek etkileşimli konsol ve gerekli önkoşullarla yürütür; web
host'unu başlatmaz. Parola argümana, dosyaya, sohbete veya log'a yazılmaz.

`FounderBootstrapService.RunAsync/WriteAsync` onaylı `Identity:AdminRoleCode`, etkin/Critical
rol, en az bir mevcut Identity şirketi, geçerli yerel parola politikası ve henüz kurucu
olmaması koşullarını denetler. Transaction içinde kullanıcı/kimlik bilgisi, mevcut
şirketler için rol ataması, tek seferlik marker ve audit/outbox oluşturur. **Rolü, şirketi
veya gerçek politika girdisini yaratmaz.** Bu yüzden fresh DB'nin gerekli asgari
Organization/Identity referanslarını onaylı veriden yükleyen gözden geçirilmiş artefakt
ve ilk kişi seçimi hâlâ gereklidir; geliştirme seed'i bu teslimin yerine geçmez.

Kurucudan sonraki şirket açma/ilk yönetici adımları mevcut `CompanySetupPage`,
`OrganizationCompanyOpeningV1` ve `IdentityCompanySetupService` üzerinden yürür. Açma ve
ilk yönetici seçme ayrı açık group setup yetkileridir; bir şirket rolü bunları otomatik
kazandırmaz. Şirket olayının ilgili inbox'ta uygulanması ve yaşam döngüsünün tamamlanması
ayrıca doğrulanır; sunucu outbox anahtarının açık olması teslim kanıtı değildir.

### 4.6 Rol ataması — kod mevcut, gerçek atamalar insan kapısı

Mevcut `identity/AccessGrantPanel.tsx` ve native Identity atama/onay/geri alma yolları
kullanılır; ayrı bir seed veya ikinci yetki motoru geliştirilmez. Gerçek kişi–şirket–rol
şablonları `docs/delivery/ROL_YETKI_TASLAGI_v1.md` ve güncel karar siciliyle eşleştirilir.
Taslak grant değildir; Critical ve görev ayrılığı koşulları korunur. Her etkin atama yine
Sinan'ın somut onayıdır. Setup-status ekranı rol ataması, genel şirket okuması veya diğer
şirketlerin ticari/mali verilerini okuma yetkisi kazandırmaz.

#### Satış izinleri kurulum kontrol listesi

Sinan aşağıdaki üç izin için somut rol kararını verdi (SAT-D282 —
`docs/decisions/SINAN_KARARLARI_2026-11-10_SATIS_EK55.md`). İş rolleri ve satış izinleri için
kodda rol tanımı/seed/grant yoktur. Ayrı rol tanımı adımı **Ayarlar ekranıdır** (Sinan cevabı
2026-11-10, #66 6772460073; 6771735647'nin yerine geçer): EK54 SAT-D276 (3) gereği kurulum
operatörü bu atamaları Ayarlar rol ekranından yapar. Gerçek atamalar onaylanıncaya kadar (E4) bu liste
bekler; ilk rol dağılımının başka bir yolla verilmesi ayrıca Sinan kararıdır.

- [ ] `sales.invoices.export` (satış faturalarını Excel'e aktarma, API-34): **Muhasebe,
  Muhasebe Müdürü, Genel Müdür, Admin**. Satış Müdürü ve Satış Uzmanı **almaz** (SAT-D276).
- [ ] `sales.orders.margin.read` (siparişte marjı görme, S-05): **Genel Müdür, Admin**;
  başka rol almaz (SAT-D250, SAT-D276).
- [ ] `sales.orders.source-plan.write` (sipariş satırının kaynak planını belirleme, API-11):
  **Satış Destek, Satış Uzmanı, Satış Müdürü, Genel Müdür, Admin** (SAT-D179; "Müdür"
  SAT-D188 ile Satış Müdürü ve Genel Müdür'dür). Sevkiyatçı, Muhasebe ve Muhasebe Müdürü
  almaz.

---

## 5. Yedekleme ve geri yükleme

Bu konuda repoda ayrıntılı belgeler var; burada tekrar edilmez:

- `docs/operations/YEDEK_GERI_YUKLEME_RUNBOOK_v1.md` — yedek, izleme, aylık geri yükleme
  denemesi ve gerçek geri yükleme adımları; betikler `infra/backup/`, doğrulayıcı
  `tools/verify_backup_restore.py` (yalnız dosya okur; SQL Server'a bağlanmaz).
- `docs/architecture/DEPLOY_BACKUP_RPO_RTO.md` — hedefler ve production kapısı.
- `docs/features/ERP-000N_BACKUP_RESTORE_READINESS.md` — yedek/geri yükleme hazırlık
  analizi (2026-08-29). Betik ve doğrulayıcı artık runbook'tadır; production kapısı
  (gerçek geri yükleme tatbikatı, saklama, tesis dışı kopya) hâlâ açıktır.
- `contracts/recovery/recovery-surface-inventory-v1.schema.json` ve
  `tools/generate_recovery_surface_inventory.py` — hangi tablo/şemaların geri yüklemede
  kapsanması gerektiğinin kaynak envanteri (yalnız kaynak; yedek almaz).

Asgari uygulama (BT için sade özet):

1. **Ne yedeklenir:** (a) SQL Server veritabanının tamamı, (b) Belge Kasası klasörü
   (`Documents:ObjectStore:RootPath`), (c) yapılandırma ve gizli anahtarlar (ayrı ve
   şifreli; imza anahtarları kaybolursa sayfalama imleçleri geçersiz olur).
2. **Veritabanı:** tam yedek + işlem günlüğü (log) yedeği ile nokta-zamana dönüş.
   Hedef RPO 15 dk / RTO 4 saat: günlük tam yedek + 15 dakikada bir günlük yedeği, ayda
   bir geri yükleme denemesi (`KLN-D36`). Bu bir hedeftir; ölçümle kilitlenmesi açıktır
   (`OPEN-017`). Saklama süresi ve tesis dışı hedef **Sinan/BT seçer**.
3. **Veritabanı ve belge klasörü birlikte** geri yüklenmeli ve sayı/özet (checksum)
   mutabakatı yapılmalıdır (`DEPLOY_BACKUP_RPO_RTO.md` "Production kapısı").
4. Kopyalardan biri **tesis dışında ve şifreli** tutulur.
5. Bugünkü kodda belge silme yolu yoktur. Yasal alt sınır (TTK 10 yıl / VUK 5 yıl —
   büyüğü) kullanıcı kararıyla **sistemce zorlanır** (`SINAN_KARARLARI_2026-10-21.md` EK-43);
   bunun altına inilemez. Açık olan belge türüne göre süre tablosu, yasal tutma (legal hold)
   ve imha yöntemidir (`DEC-DOC-008`, `OPEN-018`/`OPEN-021`); bunlar **Sinan kararıdır**,
   yedek kopyaların saklama süresi bu alt sınırla çelişmeyecek şekilde ayarlanır.
6. Canlıya geçmeden önce en az bir kez **gerçek geri yükleme tatbikatı** yapılır ve
   sonucu yazılır.

---

## 6. İzleme ve loglar

Bugün kodda olan:

- **Loglar:** ASP.NET Core'un yerleşik loglaması (varsayılan konsol). Seviye
  `Logging:LogLevel` ile ayarlanır. Merkezi log toplama (ör. dosyaya yazma, log sunucusu)
  kodda **yok**; servis yöneticisinin (Windows Event Log / journald / konteyner) çıktıyı
  toplaması gerekir. Araç: **Sinan/BT seçer**.
- **Korelasyon:** her isteğe korelasyon kimliği eklenir (`CorrelationContextMiddleware.cs`);
  sorun bildirirken bu kimlik paylaşılır. Kritik işlemler ayrıca veritabanındaki denetim
  (audit) kaydına yazılır.
- **Sağlık uçları:** `GET /health/live` (ayakta mı) ve `GET /health/ready` (veritabanı ve
  şema uyumlu mu). İzleme aracı bunları düzenli çağırmalı.

Hedeflenen ama kodda henüz olmayan: merkezi metrik/trace (OpenTelemetry vb.), yavaş
sorgu, kuyruk, disk ve **yedek alarmı** (`docs/security/GOZLEMLENEBILIRLIK_GUVENLIK.md`,
DEC-TEC-009). İlk aşamada BT'nin asgari izlemesi: sağlık uçları, disk doluluğu, SQL
Server ajan işleri (yedek başarı/başarısızlık), sertifika bitiş tarihi.

---

## 7. Canlıya geçiş öncesi kontrol listesi

Her madde işaretlenmeden production aktivasyonu istenmez. Aktivasyon kararı Sinan'dadır.
Mevcut iki veri aktarım provası ve tek gecelik toplu geçiş kararı korunur; şirket bazlı
eğitim/prova bunu değiştirmez. Fresh-DB SQL, tarayıcı, iki prova ve gerçek restore bu
belge güncellemesiyle yapılmış sayılmaz; **NOT_RUN / insan kapısı** olarak izlenir.

**Engelleyiciler**

- [ ] E1: onaylı kimlik moduyla mevcut giriş/MFA gerçek Test/UAT kullanıcısıyla denendi; sağlayıcı varsayılmadı.
- [ ] E2 kapandı: migration uygulama yöntemi seçildi, Test/UAT'ta denendi.
- [ ] E3: onaylı asgari şirket/rol/politika yükleme artefaktı ve mevcut kurucu komutu izole fresh DB üzerinde doğrulandı.
- [ ] E4: mevcut atama yolunda gerçek kişi–şirket–rol listesi ve gereken bağımsız onaylar doğrulandı.
- [ ] `OPEN-013` (kimlik sağlayıcı, MFA, dış erişim) için Sinan kararı var.

**Ortam ve güvenlik**

- [ ] `ASPNETCORE_ENVIRONMENT=Production`; `DevelopmentBootstrap` ve `VITE_BOOTSTRAP_IDENTITY_ENABLED=true` yok.
- [ ] Tüm 🔒 değerler gizli kasada; repoda, `appsettings*.json`'da veya e-postada değer yok.
- [ ] Uygulama SQL'e `sa` ile değil kendi hesabıyla bağlanıyor; bağlantı şifreli.
- [ ] HTTPS çalışıyor; sertifika geçerli; HTTP → HTTPS yönlendirmesi ters vekilde.
- [ ] `Cors:AllowedOrigins` ve `AllowedHosts` gerçek alan adına göre ayarlandı.
- [ ] RCSI açık (`SQL_SERVER_RCSI_READINESS_RUNBOOK.md`).
- [ ] `GET /health/ready` = 200 (koşullu 18 context) **ve** SecurityEvents, Reporting, AiKnowledge dahil bütün migration geçmişleri kaynak SHA ile karşılaştırıldı (Bölüm 4.2).
- [ ] Belge Kasası açılacaksa: klasör + Defender birlikte ayarlı, bir dosya yükleme/indirme denendi.

**Veri**

- [ ] **Test verisi temizlendi:** canlı veritabanı boş kurulumdan başladı; geliştirme/test
      ortamındaki örnek cari, ürün, sipariş, stok ve belgeler canlıya **taşınmadı**.
- [ ] Geliştirme kullanıcıları (`company-a-user`, `company-b-user`,
      `group-bootstrap-admin`, `company-a-viewer`, `site-audit-reader` — issuer
      `urn:goymen:development-bootstrap`) canlı veritabanında **yok**.
- [ ] `organization-seed.json`'daki yer tutucu şirket (GIN, `IsPlaceholder: true`,
      VKN `1111111111`) canlıya alınıp alınmayacağı Sinan kararıyla belirlendi.
- [ ] Eski sistemden veri aktarımı yapılacaksa `docs/migration/CUTOVER_RUNBOOK.md`
      (prova, final delta, mutabakat, geri dönüş zaman sınırı) izlendi.

**İlk mal kabulden önce**

- [ ] Her şirkette fazla teslim eşiği (AG-177) hazır: Sinan'ın kararıyla bir kişiye
      `settings.goods-receipt-overdelivery-policies.manage` yetkisi verildi ve o kişi uyarı ile onay
      yüzdelerini **Ayarlar > Satın alma ve depo > Fazla teslim eşikleri** ekranında yayımladı.
      Eşik yayımlanmadan, fazla teslim olmasa bile kilogramla alınan hiçbir satıra mal kabul
      yapılamaz; ekran "Fazla teslim eşiği girilmemiş; Ayarlar'dan girilmeli" der. Yüzdeleri kod seçmez.
- [ ] **Zorunlu kontrol:** Her şirkette %1 uyarı / %2 onay eşiği yayımlandı (başlangıç değeri: ALS-D114 (1) /
      ALS-D43; kesin değer `OPEN-004`, Sinan), yetki verildi ve kilogramla alınan bir satırda bir deneme teslimi kabul edildi. Üçü tamam olmadan
      gerçek kg teslimi başlatılmaz.

**Yedek ve operasyon**

- [ ] Veritabanı + belge klasörü yedeği otomatik alınıyor; bir kopya tesis dışında, şifreli.
- [ ] En az bir geri yükleme tatbikatı yapıldı, süre ve sonuç yazıldı.
- [ ] Sağlık uçları ve yedek işleri izleniyor; uyarı kime gidecek belli.
- [ ] Yayınlanan commit ve (varsa) sürüm manifesti kaydedildi; geri dönüş planı
      (önceki sürüm paketi + migration öncesi yedek) hazır.

---

## 8. Açık seçimler listesi

| # | Seçim | İlgili | Kim |
|---|---|---|---|
| S1 | Kimlik sağlayıcı (OIDC/SSO), MFA, dış erişim politikası | `OPEN-013` | Sinan |
| S2 | Sunucu donanımı, işletim sistemi, ağ, UPS; on-prem/kiralık/karma | `OPEN-014` | Sinan/BT |
| S3 | SQL Server sürümü, lisansı, tek sunucu/kümeleme; uygulama ve migration hesaplarının izinleri | — | Sinan/BT |
| S4 | Migration uygulama yöntemi (onaylı araç `database migrate --backup-confirmed` / EF bundle; düz veya idempotent SQL betiği bu sette derlenmez, Bölüm 4.2) ve Work modülünün dahil edilmesi | E2 | Sinan/BT + Codex |
| S5 | Canlı ilk Admin ve şirket kaydının yöntemi (2 Aralık 2026: onaylı dosyadan `setup initial-reference`, Bölüm 4.5) ve ilk Admin kişisi; GIN yer tutucusunun durumu | E3 | Sinan |
| S6 | Rol atama yolu ve ilk rol dağılımı | E4, `OPEN-013`, `SATIS_ROL_YETKI_ONERISI_v1.md` | Sinan |
| S7 | Belge Kasası ilk gün açılsın mı; klasör konumu; Windows sunucu | DEC-DOC-009 | Sinan/BT |
| S8 | Alan adı, TLS sertifika kaynağı, ters vekil (nginx/IIS), yalnız VPN mi dış erişim mi | `OPEN-014` | Sinan/BT |
| S9 | Gizli kasa ürünü ve anahtar üretme/yenileme yöntemi | — | Sinan/BT |
| S10 | Saklama süresi, tesis dışı hedef, yerel yedek şifrelemesi; yedekleme işinin kurulup etkinleştirilmesi; RPO/RTO'nun ölçümle kesinleşmesi (sıklık hedefi `KLN-D36`; adımlar `YEDEK_GERI_YUKLEME_RUNBOOK_v1.md`) | `OPEN-017`, `OPEN-014` | Sinan/BT |
| S11 | Log toplama ve izleme aracı; alarm alıcıları | DEC-TEC-009 | Sinan/BT |
| S12 | Sağlık uçlarının dışarıya açık olup olmayacağı | — | BT |
| S13 | TCMB kur kaynağının açılması | `Settings:ExchangeRates`, insan kapısı | Sinan |
| S14 | Outbox dağıtıcısının bağlanması ve değerleri (BatchSize, MaxAttempts vb.) | `WorkOutboxDispatcherOptions.cs`, NEEDS-SINAN | Sinan + Codex |
| S15 | Ürün pilot yetkilisi bağı (`ProductRuntime:*`) — Ürün modülü canlıda açılsın mı | — | Sinan |

---

## Kaynaklar

- `AGENTS.md` (insan kapıları, mimari değişmezler)
- `src/backend/GoymenERP.Api/Program.cs`, `appsettings.json`, `appsettings.Development.json`, `Seed/*.json`, `Dockerfile`
- `src/backend/GoymenERP.Api/Security/ErpAuthenticationExtensions.cs`, `ErpClaimsTransformation.cs`
- `src/backend/GoymenERP.Api/Startup/DatabaseStartupMode.cs`, `DatabaseSchemaCompatibilityHealthCheck.cs`
- `src/backend/GoymenERP.Api/Endpoints/HealthEndpoints.cs`, `IdentityEndpoints.cs`
- `src/backend/Modules/Documents/GoymenERP.Modules.Documents.Infrastructure/DocumentsModuleExtensions.cs`
- `src/backend/Modules/Counterparty/GoymenERP.Modules.Counterparty.Infrastructure/Persistence/CounterpartyCursorCodec.cs`
- `src/backend/Modules/Settings/GoymenERP.Modules.Settings.Infrastructure/ExchangeRates/ExchangeRateSources.cs`
- `src/backend/Modules/Work/GoymenERP.Modules.Work.Infrastructure/Outbox/WorkOutboxDispatcherOptions.cs`
- `src/frontend/goymen-erp-web/package.json`, `Dockerfile`, `nginx.conf`, `src/identity/capabilities.ts`
- `.env.example`, `global.json`, `dotnet-tools.json`, `infra/docker-compose.yml`
- `docs/architecture/DEPLOY_BACKUP_RPO_RTO.md`, `docs/features/ERP-000N_BACKUP_RESTORE_READINESS.md`
- `docs/operations/SQL_SERVER_RCSI_READINESS_RUNBOOK.md`, `docs/migration/CUTOVER_RUNBOOK.md`
- `docs/adr/ADR-004-identity-and-authorization.md`, `docs/security/GOZLEMLENEBILIRLIK_GUVENLIK.md`
- `docs/decisions/ACIK_KARARLAR.md` (`OPEN-013`, `OPEN-014`, `OPEN-016`, `OPEN-017`)
- `docs/delivery/SATIS_ROL_YETKI_ONERISI_v1.md`
- `tools/generate_release_manifest.py`, `tools/generate_recovery_surface_inventory.py`
