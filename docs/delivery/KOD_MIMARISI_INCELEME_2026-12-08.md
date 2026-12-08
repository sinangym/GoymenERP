# 02 — Kod Mimarisi ve Anlaşılabilirlik İncelemesi

> **İnceleme raporu — karar değildir; kararlar `docs/decisions` ve Issue #1189'dadır.**
> Tarih: 8 Aralık 2026 · Kaynak commit: `origin/main` @ `b0b173a9`.
> Düzeltme: 9 Aralık 2026 errata (#1233 review bulguları): karar kimliği sayımları, kullanıcı metni sayısı, P1-4 issuer notu.

## 8 Aralık kararlarıyla eşleşme

8 Aralık 2026 tarihli Sinan yanıtları (Issue #1189 `SINAN-CEVAP` 7531741765 ve 7532135505; kayıt PR #1232) menü ve
ekran önerilerini kapsar; ayrıntısı `docs/delivery/UX_MENU_FRONTEND_INCELEME_2026-12-08.md` başındaki eşleşme
tablosundadır. Bu kod mimarisi raporundaki öneriler için o yanıtlarda ayrı bir karar yoktur; buradaki P1/P2/P3
maddeleri öneri olarak kalır.

**İncelenen kaynak:** `origin/main` @ `b0b173a9` ("feat(finance): YOL-D76 …"), salt-okunur worktree.
**Soru:** "Kod tabanının tamamı mantıklı, tutarlı ve anlaşılır mı? İnsan yazılım mühendisleri (AI değil) bu projeyi
review edip rahatça anlayabilir mi?"
**Yöntem:** Proje referansları, dosya boyutları, desen sayımları, test ve doküman envanteri `git ls-files` + `grep`
ile ölçüldü. Bu ortamda .NET SDK olmadığı için derleme/test **çalıştırılmadı**. Çalıştırma gerektiren tespitler
(ör. RCSI başlangıç hatası) kod okumasından çıkarıldı ve öyle işaretlendi.

---

## 1. Hüküm

**Kısmen.** Kodun kendisi çoğunlukla düzenli, tutarlı ve güvenlik açısından disiplinli. Tek bir servis metodunu açan
deneyimli bir .NET/React mühendisi okuduğunu anlar. Ama **projenin bütününü** insan bir ekibin rahat anlaması
bugün mümkün değil. Bunun dört nedeni var:

1. **Haritası yok.** `ARCHITECTURE.md`, modül haritası (kod adı ↔ Türkçe iş adı ↔ frontend klasörü ↔ şema ↔ izin
   öneki) ve terim sözlüğü yok. Mimari klasöründe toplam 217 satır var (§4.5).
2. **Mühendis bilgisi yanlış yerde duruyor.** "Kritik komut nasıl yazılır", "pin nasıl yenilenir", "test adı
   kuralı" gibi en değerli bilgi `.claude/skills/` altında, yani AI ajanları için yazılmış talimatlarda. İnsan bir
   mühendis bunları bulamaz ya da ajan talimatı olarak görür.
3. **Ölçek ve gürültü.** 1,55 milyon backend satırının yaklaşık 985 bini EF migration'ı. Elle yazılmış kodda
   **10.400** karar kimliği (`\b[A-Z]{2,5}-D[0-9]+`; en sık SAT-D, URT-D, KLN-D, FNS-D) ve **315** GitHub yorum kimliği geçiyor. Doküman satırlarının yaklaşık
   %1'i mühendis içindir, kalanı süreç/governance kaydıdır.
4. **Kazara karmaşıklık.** Hash/parmak izi pinleri (176 + 821 hash) ve 23 bin satırlık beklenti dosyaları var.
   Proje Kasım başında tekrar eden teknik kodu kendisi belgelemişti (`ORTAK_DESENLER_v1.md` C1–C12). O tarihten bu
   yana bu tekrarlar azalmadı, **2–3 kat arttı** (§4.4).

Kısacası **yapı sağlam, ama keşfedilebilirlik zayıf.** P1 önerileri (§7) birkaç haftalık doküman ve
araç işiyle bu tabloyu belirgin şekilde düzeltir. Hiçbiri AGENTS.md'deki güvenlik değişmezlerini zayıflatmaz.

### Boyut bazında puan (1 = zayıf, 5 = çok iyi)

| # | Boyut | Puan | Tek cümle gerekçe |
|---|---|:-:|---|
| 1 | Modül yapısı ve sınırlar | **4** | 19 modül, 21 DbContext, modül başına şema/migration; bağımlılık mimari testle korunuyor. |
| 2 | Katman tutarlılığı (Domain/Application/Infrastructure) | **2** | Finance'te Domain/Application yok; Product'ta Infrastructure .slnx'te yok; Settings'te Domain yok; kesişen orkestrasyon Api host'unda. |
| 3 | Bağımlılık yönü | **3** | Infrastructure kenarları allowlist + ADR ile korunuyor; Application→Application kenarları serbest (43 kenarın 23'ü allowlist dışı). |
| 4 | Dosya/sınıf boyutu | **2** | `src`'de 1500 satırı aşan 28 dosya; testlerde 23.120 ve 13.795 satırlık iki dosya. |
| 5 | Tekrar/ortaklaştırma | **2** | 12 ayrı Idempotency-Key okuyucu (3 farklı davranış), 67 `Scope` kaydı, 164 dosyada aynı SHA-256 kalıbı; frontend'de 39 `isRecord`, 52 `hasExactKeys`. |
| 6 | İsimlendirme | **3** | Kod tanımlayıcıları tutarlı İngilizce; ama tiplerin %55'i `V1`/`V2` ekli, frontend'de `cari/` Türkçe tek istisna. |
| 7 | Test organizasyonu | **3** | 14.116 backend test, açıklayıcı test adları; ama 1.357 dosyalık tek düz klasör ve hash-pin testleri. |
| 8 | Yeni geliştiricinin projeyi çalıştırması | **2** | README güncel değil; compose RCSI'yi açmıyor; cursor anahtarları/Product issuer belgelenmemiş. |
| 9 | Mühendis dokümantasyonu | **2** | 14 ADR ve 17 modül README'si (8.366 satır) var; ama mimari genel bakış ve sözlük yok, README'ler slice günlüğü gibi. |
| 10 | Governance gürültüsü (kod/doküman) | **1** | Migration dışı backend dosyalarının %44'ünde karar kimliği; yaklaşık 45–49 kullanıcı metninde karar kimliği (UX raporu UX-01); `src` içinde handoff dosyaları. |
| 11 | Frontend yapısı | **3** | Küçük bağımlılık seti, ortak `StateBlock`/`RemoteViewState`; ama generated client yok (200 elle yazılmış `*Api.ts`, 180 decoder), `sales/` 310 düz dosya. |
| 12 | Desen tutarlılığı (komut/idempotency/audit/hata) | **3** | Kavramsal iskelet her modülde aynı; uygulama ise her modülde kopya ve küçük farklarla. |
| 13 | Kazara karmaşıklık (pin/envanter/hash) | **2** | Güvenlik amacı meşru, ama insan bir mühendisin "neden kırmızı?" sorusu ajan becerisi olmadan çözülemiyor. |
| | **Genel ortalama** | **≈2,6** | |

---

## 2. Ölçüm özeti

| Ölçü | Değer |
|---|---|
| Backend elle yazılmış C# (`src/backend`, migration hariç) | **551.145** satır / 3.498 dosya |
| EF migration (Designer + Snapshot dahil, üretilmiş) | **984.869** satır / 827 dosya (430 migration, 21 DbContext) |
| `GoymenERP.Api` host projesi | 99.961 satır (Endpoints 45.838 / 221 dosya; Ai 13.340; WorkRuntime 11.066) |
| Modül kodu (migration hariç) | Sales 74k, Inventory 65k, Finance 52k, Purchasing 39k, Settings 36k, Accounting 31k, Manufacturing 29k … |
| Frontend (test hariç) | **238.221** satır; test 814 dosya / 167.069 satır |
| Backend test C# | **643.542** satır / 2.684 dosya; `[Fact]/[Theory]` 14.116 |
| Python araç + test | 23.736 araç satırı + 27.307 test satırı (94 `.py`) |
| HTTP API | 959 path, **1.051 operasyon**, 2.296 şema; `contracts/openapi/goymen-erp-v1.json` 404.628 satır |
| Dokümanlar | 700 dosya / 284.785 satır; `docs/decisions` 205 dosya (197 `SINAN_KARARLARI_*`) |
| `.csproj` | 83 (26 test) |
| Partial class kullanan backend dosyası | 1.118; noktalı parça dosya adları (`X.Slice.cs`) 832 |

Test/kod oranı yüksek: backend'de test satırları üretim satırlarının yaklaşık 1,17 katı, frontend'de yaklaşık 0,7
katı. Bu bir güç. Ama okunacak toplam hacim de o kadar büyüyor.

---

## 3. Güçlü yönler (kanıtlı)

1. **Gerçek modüler monolit.** `GoymenERP.slnx` modül başına `Domain/Application/Infrastructure` projeleri
   tanımlıyor. 21 ayrı DbContext ve modül başına migration geçmişi var (Sales 57, Finance 56, Inventory 54 …).
   "Başka modülün tablosuna yazma" kuralı kod düzeyinde **mimari testlerle** korunuyor:
   `tests/GoymenERP.ArchitectureTests/ModuleDependencyGuardTests.cs`,
   `RefusedAttemptWriteOwnershipGuardTests.cs`, `SecurityEventsWriteOwnershipGuardTests.cs`,
   `PlatformTenantQueryFilterBypassGuard*Tests.cs`. Odoo, ERPNext ve Dolibarr'da bu düzeyde otomatik sınır testi yok.
2. **Kritik komut iskeleti kavramsal olarak tek tip.** Yetki çiti, beklenen sürüm, idempotency replay, tek
   `SaveChanges` + attempt + audit ve kalıcı ret kaydı her modülde aynı sırada uygulanıyor. Örnek:
   `src/backend/Modules/Purchasing/GoymenERP.Modules.Purchasing.Application/PurchasingService.cs`
   `SubmitRequestAsync` (satır 155). Uzun ama okunaklı, adım adım izlenebilen bir metot.
3. **Değer nesneleri ve deterministik hesap.** `BuildingBlocks/Monetary/Money.cs`, `ExchangeRate.cs`,
   `Quantities/Quantity.cs` mevcut. Yuvarlamanın tek yerde yapılması gibi kurallar dokümante edilmiş.
4. **Dil ayrımı disiplinli.** Kod tanımlayıcıları İngilizce. Kullanıcı metinleri frontend'de 226 `*Text.ts`
   dosyasında, backend'de `*Texts.cs` dosyalarında toplanmış. Türkçe tanımlayıcı arandığında gerçek bir örnek
   bulunmadı (yalnız "Fiscal" gibi yanlış pozitifler).
5. **Test kültürü güçlü.** 14.116 backend testi var. Gerçek SQL Server ilişkisel kabul testleri, RCSI testleri,
   tarayıcı E2E'leri (`tests/e2e/`, 208 dosya) ve cümle gibi okunan test adları kullanılıyor (medyan 75 karakter).
   Örnek: `A_loading_instruction_no_longer_blocks_a_decrease_which_never_goes_below_the_shipped_…_on_real_sql`.
6. **Frontend sade bir stack kullanıyor.** Yalnız `react`, `react-router` ve `@tanstack/react-query` var.
   Ekran durumları 276 dosyada ortak `StateBlock`/`RemoteViewState` ile gösteriliyor (loading, empty, forbidden,
   conflict, 503 …).
7. **Modül README'leri ve ADR'ler mevcut.** 17 modül README'si (8.366 satır) ve 14 ADR var. Bağımlılık
   istisnalarının her birinde ADR bağlantısı ve gerekçe bulunuyor (`docs/architecture/MODULE_DEPENDENCY_ALLOWLIST.json`).
8. **XML belge yorumları yaygın.** Backend satırlarının %5,4'ü `///`. Yorumlar genelde "neden"i anlatıyor.

---

## 4. Sorunlar (kanıtlı)

### 4.1 Katmanlama modülden modüle farklı

| Modül | Contracts | Domain | Application | Infrastructure |
|---|:-:|:-:|:-:|:-:|
| Sales, Purchasing, Inventory, Logistics, Manufacturing, Accounting, Counterparty, Identity, Organization, Documents, Audit | – | ✓ | ✓ | ✓ |
| **Finance** | ✓ | **–** | **–** | ✓ (208 dosya; 139'u kök klasörde düz) |
| **Settings** | – | **–** | ✓ | ✓ |
| **Product** | – | ✓ | ✓ | ✓ ama **`.slnx`'te yok** |
| AiKnowledge, Idempotency, SecurityEvents, Work, Reporting | – | ✓ | **–** | ✓ |

- Finance'in politika ve hesaplayıcıları (`FinanceCreditPlanCalculator.cs`, `FinanceAllocationPolicy.cs`,
  `CustomerInstrumentRiskPolicy.cs` …) **Infrastructure** projesinde duruyor. Diğer modüllerde aynı tür kod Domain
  veya Application katmanında. Bir mühendis "iş kuralı nerede?" sorusuna modüle göre farklı cevap alıyor.
- `GoymenERP.slnx` üç projeyi içermiyor: `Product.Infrastructure`, `tests/GoymenERP.CariAcceptance006.Tests` ve
  `tools/GoymenERP.CariAcceptance006`. Bu projeler IDE'nin Solution Explorer'ında görünmüyor. Product.Infrastructure
  derlemeye yalnız Api referansı üzerinden dolaylı giriyor.
- **Application projeleri hem iç servis hem de modülün dış sözleşmesi olarak kullanılıyor.** Örnekler:
  `Manufacturing.Application` → Counterparty, Accounting, Inventory, Organization, Product ve Settings
  `.Application` projelerine bağlı. `Finance.Infrastructure` → `Sales.Application`. Yalnız Finance'te ayrı bir
  `*.Contracts` projesi var. Mimari test yalnız "kısıtlı" kenarları denetliyor. 43 modüller arası proje
  referansının 23'ü allowlist'te değil, çünkü Application hedefleri serbest. Bu kural hiçbir yerde açıkça yazmıyor.
- **Kesişen orkestrasyon Api host'unda toplanmış.** `GoymenERP.Api` 100k satır. İçinde `WorkRuntime` (95 dosya),
  `PurchasingRuntime`, `ManufacturingRuntime`, `SalesRuntime` … gibi 14 "XRuntime" klasörü var. Örnek:
  `PurchasingRuntime/PurchaseGoodsReceiptHost.cs`. Deseni (participant, host transaction) mantıklı, ama hiçbir
  mimari dokümanda anlatılmıyor.
- `BuildingBlocks` (paylaşılan çekirdek) modüle özgü sözleşmeler içeriyor:
  `Concurrency/PurchaseLineSerializationLockContractsV1.cs` ve `SalesOrderLineSerializationLockContractsV1.cs`.
  Ayrıca `Security/ErpPermissions.cs` 2.561 satırlık merkezi bir izin listesi. Her modül bu dosyaya yazıyor.

### 4.2 Dev dosyalar

`src`'de 1000 satırı aşan **75**, 1500 satırı aşan **28** dosya var. Testler ve araçlar dahil: >1500 satır **51**,
>3000 satır **7**.

| Dosya | Satır | Not |
|---|--:|---|
| `tests/GoymenERP.Api.IntegrationTests/OpenApiContractGenerationTests.cs` | **23.120** | Elle tutulan ~1.050 endpoint beklentisi; ayrıca `.CompletionWorkAi.cs` 2.215 ve `.CompletionBusiness.cs` 2.012 |
| `tests/GoymenERP.ArchitectureTests/PlatformTenantQueryFilterBypassGuardTests.cs` | **13.795** | **821** adet 64 haneli hash literal'ı |
| `tools/generate_recovery_surface_inventory.py` | 4.736 | 176 pinlenmiş hash |
| `src/backend/GoymenERP.Api/Endpoints/FinanceEndpoints.cs` | **4.218** | 112 `Map*` çağrısı; 9 partial parçaya rağmen ana dosya hâlâ dev |
| `Manufacturing.Application/ManufacturingApiV1.cs` | 3.488 | Application katmanında "Api" adlı dosya |
| `Finance.Infrastructure/Persistence/FinanceDbContext.cs` | 3.271 | Bütün fluent mapping tek dosyada (`IEntityTypeConfiguration` yok) |
| `SalesStore.cs` / `ManufacturingStore.cs` / `SalesDbContext.cs` | 2.887 / 2.853 / 2.796 | |
| `SalesEndpoints.cs` | 2.607 | |
| `BuildingBlocks/Security/ErpPermissions.cs` | 2.561 | Bütün modüllerin izinleri tek dosyada |
| `Sales.Domain/Drafts/SalesOrderDraft.cs` | 2.061 | Aggregate |
| Frontend `manufacturing/OrderDetailPage.tsx` | 1.791 | Ayrıca `SalesDraftDetailPage.tsx` 1.483, `CariTaxIdentityPanel.tsx` 1.434 |

Partial-class bölmesi yaygın (832 noktalı dosya adı): `FinanceCreditLimitServiceV1.ApprovalSafety.cs`,
`.DecisionRead.cs`, `.DecisionReceipt.cs`, `.DecisionSourceBinding.cs`. Adlandırma tutarlı, bu iyi. Ama partial
class sınıfın kendisini küçültmüyor, yalnız fiziksel olarak dosyalara dağıtıyor. Bir sınıfın sorumluluk sınırını
anlamak için 4–9 dosyayı birlikte okumak gerekiyor.

### 4.3 Klasör yapısı düz

- `tests/GoymenERP.Api.IntegrationTests`: **1.357 dosya, yalnız 2'si alt klasörde.** 352k satırlık tek proje.
- `Finance.UnitTests` 179 dosya, hiç alt klasör yok. `Sales.Application` kökünde 80 dosya, `Sales.Infrastructure/
  Persistence` kökünde 92 dosya var.
- Frontend `src/sales/` **310 dosya, düz.** `finance/` 143 ve `work/` 165 kaynak dosyası içeriyor.
Bir mühendis dosyayı adından değil, `grep` ile buluyor.

### 4.4 Teknik tekrar, kendi raporuna rağmen büyüdü

`docs/governance/ORTAK_DESENLER_v1.md` (3 Kasım 2026) tekrar eden teknik kodu C1–C12 olarak listelemiş ve ortak koda
taşınmasını önermişti. Bugünkü sayımlar:

| Aday | 3 Kasım sayımı | Bugün (`b0b173a9`) |
|---|---|---|
| C1 Idempotency-Key başlık okuyucu | 3 farklı davranış grubu | **12** endpoint dosyasında ayrı okuyucu, hâlâ 3 davranış: (A) boşluğu reddet, (B) kırp ve kabul et, (C) Product'ta yalnız ASCII 33–126 (`.claude/skills/k3-command-skeleton/SKILL.md`) |
| C5 `sealed record Scope(` | 24 dosya | **67** dosya; `RequireStillAsync` 181 dosya |
| C7 SHA-256 hex kalıbı | 60 dosya | **164** dosya |
| C9 frontend `function exact(` / `hasExactKeys` / `isRecord` | 28 / 14 / 14 | **51 / 52 / 39** |
| C11 test harness `installFetch` | 9 | **33** |
| C12 elle `new AbortController()` | 36 | **48** |

Ayrıca 46 ayrı `*ProblemCodes` sınıfı, 12 `*CommandMetadata` kaydı ve 7 `*RequestHash` sınıfı var. Problem kodları
bazı modüllerde modül önekli, bazılarında `validation_failed`, bazılarında kodsuz 400. Skill dosyası açıkça
"Never change an existing module's behaviour … it changes the HTTP contract" diyor. Yani tutarsızlık artık dış
sözleşmenin parçası. İnsan bir reviewer için sonuç şu: "bu modül neden farklı?" sorusunun cevabı koddan değil,
geçmiş PR'lardan çıkıyor.

### 4.5 Mühendis dokümantasyonu ince, governance kalın

| Doküman grubu | Satır | Kime |
|---|--:|---|
| `docs/ui` (ekran kataloğu) | 110.428 | ürün/UX |
| `docs/delivery` | 61.554 | süreç/plan |
| `docs/operations` (runbook) | 59.791 | operasyon |
| `docs/decisions` | 16.424 | karar sicili |
| `docs/handoffs` | 15.178 | ajan devirleri |
| `docs/features` | 11.872 | iş spec'i |
| `docs/master` | 1.999 | ana rapor |
| **`docs/adr` + `docs/architecture` + `docs/domain` + `docs/development`** | **≈2.160** | **mühendis** |

- **`ARCHITECTURE.md`, `CONTRIBUTING.md` ve terim sözlüğü (glossary) yok.** Master raporda "Sözlük" yalnız
  planlanmış bir iş kalemi olarak geçiyor (satır 1918).
- `docs/domain/DOMAIN_MODUL_HARITASI.md` 23 satır ve Türkçe iş adları kullanıyor (Cari, Katalog, Tahsis, Hazine,
  Cari Finans). Bu adlar koddaki modüllerle bire bir eşleşmiyor (Counterparty, Product; Allocation ayrı modül değil;
  Finance = Hazine + Cari Finans). Eşleme tablosu yok.
- `docs/architecture/ADR_REGISTER.md` ADR-003/005/006/007/010'u listeliyor ama `docs/adr/` altında bu dosyalar yok.
  Modüle özgü ADR'ler (ADR-CARI-001, ADR-SAL-001 …) ise register'da yok.
- **Kök `README.md` güncel değil.** Proje ağacında yalnız Identity/Organization ve 3 test projesi görünüyor
  (gerçekte 19 modül ve 26 test projesi var). Migration betiği örneği 21 DbContext'in yalnız 4'ünü gösteriyor.
  README'nin ilk paragrafı "Tren-1", "dalga", "K3" gibi iç süreç jargonuyla başlıyor.
- **Frontend README güncel değil.** "Bu aşamada yalnız yetkili şirket seçici ve Organization özet iskeleti vardır"
  diyor. Gerçekte 2.370 dosya ve 19 modül klasörü var.
- **Modül README'leri değişiklik günlüğü gibi yazılmış.** Örnek: `src/backend/Modules/Sales/README.md` (1.155
  satır) "Source of truth: plan #275 `a5b8143b` T03 (§14), R3, §13; Business #254 §2–5 and #66 5653637829 …" diye
  başlıyor. Mühendisin sorduğu "bu modül ne yapar, ana aggregate'ler, komutlar, portlar, tablolar" soruları
  günlük girdilerinin arasına dağılmış durumda.
- **En iyi mühendis rehberi ajan klasöründe.** `.claude/skills/*/SKILL.md` toplam 861 satır. `k3-command-skeleton`
  kritik komutun 11 adımlık sırasını, store sırasını, endpoint kurallarını ve gereken testleri anlatıyor; aslında
  mükemmel bir "Contributing: critical command" bölümü. `recovery-inventory-repin` ve `architecture-guard-repin`
  ise kırmızı CI'ın nasıl düzeltileceğini anlatan tek yer.

### 4.6 Karar kimlikleri ve süreç izleri kodun içinde

- Ölçü (errata): `git ls-files` ile migration dışı `src/backend/**/*.cs` (3.498 dosya) ve
  `src/frontend/goymen-erp-web/src/**/*.{ts,tsx}` (2.227 dosya, testler dahil) üzerinde regex `\b[A-Z]{2,5}-D[0-9]+`.
  - Backend: **10.400 geçiş, 1.537 / 3.498 dosya (%44)**. `DEC-[A-Z]{2,5}-[0-9]+`, `OPEN-[0-9]+` ve `STK-S[0-9]+`
    eklenince 11.361 geçiş, 1.625 dosya (%46).
  - Frontend: 2.489 geçiş, 705 / 2.227 dosya (%32); genişletilmiş regex ile 2.731 / 766.
  - En sık önekler (backend): `SAT-D` 4.769 · `URT-D` 1.047 · `KLN-D` 977 · `FNS-D` 911 · `ALS-D` 674 · `KIM-D` 673 ·
    `AI-D` 431 · `YOL-D` 426 · `DEC-SAL` 231 · `URN-D` 228.
  - İlk sürümdeki "1.105 dosya / 6.837 geçiş" ve önek listesi (SAT-D 5.934, YOL-D 566, LOJ-D 215 …) yeniden
    üretilemedi; kendi içinde de tutarsızdı (önek toplamı genel toplamı aşıyordu). Yukarıdaki değerler bağımsız
    review ölçümüyle (#1233, review 2) aynıdır.
- GitHub yorum kimlikleri koda gömülmüş: `#66 5653637829` biçiminde backend'de 261, frontend'de 54 geçiş var.
  Ayrıca backend'de 664 `#NNN` issue/PR referansı ve 60 dosyada `NEEDS-SINAN` bulunuyor.
- **Kullanıcıya görünen metinlerde karar kimliği var.** Toplam: ön yüzde yaklaşık 45–49 metin / 13–15 dosya (sayım ve
  yöntem UX raporunda, UX-01 ve Ek B). Aşağıdakiler yalnız örnektir:
  - `src/frontend/goymen-erp-web/src/sales/riskText.ts:75` → "… (net risk politikası açık, OPEN-010)."
  - `sales/salesText.ts:1256-1257` → "… plan kaydedilemez (SAT-D254)."
  - `sales/salesText.ts:760` → "DEC-SAL-005 etki kategorileri"
  - `settings/taxMasterText.ts:25` → "Onaylı varsayılan (SAT-D139)"
  - `settings/workApprovalDurationText.ts:13` → "karar varsayılanı (YOL-D18), sürüm 0"
  - Backend: `Api/Ai/DocumentDrafts/AiDocumentDraftPorts.cs:64` → "Yerel model kapalı (OPEN-014)."
- OpenAPI açıklamalarına da gömülü kimlikler var (`ErpOpenApiContract.EDocumentProfile.cs:35` "SAT-D102 / SAT-D119").
  Bunlar dışa yayınlanan sözleşmenin parçası oluyor.

**Değerlendirme:** Kimlikler izlenebilirlik sağlıyor ve denetim açısından değerli. Ama (a) kimlikten karara
tıklanabilir bir dizin yok (197 `SINAN_KARARLARI_*` dosyasında elle aramak gerekiyor), (b) yorumların çoğu kimliği
cümlenin yerine koyuyor ("SAT-D167's reading", "AK-3 (SAT-D437) 422"), (c) GitHub yorum kimlikleri depo dışı ve
kalıcı olmayan bir kaynağa bağımlı. İnsan reviewer için bu, okunan her satırda bir "dış referans çözme" maliyeti
demek.

### 4.7 Yerel kurulum sürtünmesi

- `infra/docker-compose.yml` SQL Server'ı varsayılan ayarlarla açıyor ve RCSI'yi (`READ_COMMITTED_SNAPSHOT ON`)
  açmıyor. Kodda RCSI'yi açan bir adım da yok. Buna karşılık Development `Initialize` kipinde
  `AuthorizationSnapshotDatabaseReadinessService` başlıyor
  (`Program.cs:321-322`, `IdentityModuleExtensions.cs:226-243`) ve RCSI kapalıysa `InvalidOperationException`
  fırlatıyor. **Kod okumasına göre README'deki "docker compose up" yolu temiz bir veritabanında API'yi
  başlatamaz.** Bu ortamda çalıştırılarak doğrulanmadı; doğrulanmalı. RCSI yalnız
  `docs/operations/CANLI_ORTAM_KURULUM_REHBERI_v1.md` ve `SQL_SERVER_RCSI_READINESS_RUNBOOK.md` içinde anlatılıyor.
  Testler RCSI'yi kendi fixture'larında açıyor (`tests/GoymenERP.Api.IntegrationTests/SqlServerTestDatabase.cs:83`).
- Cursor imza anahtarları modülden modüle farklı davranıyor:
  - `Counterparty:CursorSigningKey`: Development'ta geçici anahtara izin var (`allowEphemeralCursorKey`).
  - `Inventory:StockPositionCursorSigningKeyBase64`: verilmezse anahtar boş kalıyor ve sayfalama **503** dönüyor
    (`InventoryStockPositionCursorCodec.cs:30-37`). Development istisnası yok.
  - `ProductRuntime:CursorSigningKeyBase64` + `IssuerLocalUserId` / `IssuerExternalIdentityId`: issuer
    verilmezse Product runtime tamamen **kapalı** (`ProductRuntimeOptions.IsEnabled => Issuer is not null`). Buna
    bağlı seçimler de kapanıyor (`AddProductPurchaseSelection`, `AddProductBaseUnitStockSelection` …).
  Bu anahtarların hiçbiri `.env.example` veya `docker-compose.yml` içinde yok, README'de de anlatılmıyor.
- Tek komutlu bir başlatma yok (`Makefile`, `justfile` veya `dev.sh` yok). Yerel CI rehberi
  (`docs/development/LOCAL_CI_20261016.md`) kişisel makine yollarına (E:\, WSL dağıtım adı) ve "tarihsel kayıt"
  notlarına dayanıyor.

### 4.8 Pin ve envanter yükü

`generate_recovery_surface_inventory.py` (176 hash), `PlatformTenantQueryFilterBypassGuardTests.cs` (821 hash),
`tools/relational_inventory/*.txt`, `OpenApiContractGenerationTests.cs` (23 bin satır beklenti) ve
`ShellCapabilityRegistryAuthorities.cs` var. Bir backend değişikliği bu dosyalardan birkaçının yeniden
üretilmesini gerektiriyor. Yeniden üretme sırası ve komutları yalnız ajan becerilerinde yazılı (`main-merge-resync`,
`recovery-inventory-repin`, `architecture-guard-repin`, `openapi-regenerate`). Ayrıca generator kirli worktree'de
çalışmayı reddediyor ve HEAD blob'larını okuyor (`_require_inventory_inputs_clean`), yani önce commit atmak
gerekiyor. Amaç meşru: veritabanını atlayan yüzeylerin incelenmeden değişmemesi. Ama insan bir mühendis
"Expected X, found Y" hatasını gördüğünde nedenini ve çözümünü kodda bulamıyor.

### 4.9 Frontend'e özgü

- **Generated client yok.** `src/shell/api.ts` başlığında "HANDOFF: this hand-written client is temporary … Issue
  #122" yazıyor. Bugün **200** elle yazılmış `*Api.ts` dosyası, 308 doğrudan `fetch(` çağrısı ve **180**
  contract/decoder dosyası var. Bunlar 404 bin satırlık OpenAPI belgesinden elle türetilmiş. Örnekler:
  `sales/contract.ts` 2.226 satır, `manufacturing/contract.ts` 1.891 satır.
- Decoder ilkeleri ortak bir modülde değil. Tek aday `src/sales/wirePrimitives.ts`, onu da başka modül import
  etmiyor. `Idempotency-Key` 129 dosyada 651 kez geçiyor.
- `src/ui/` ortak bileşen kütüphanesi küçük: 10 kaynak dosya, 909 satır (Button, DataTable, Field, StatusIndicator,
  ConflictDiff). Sayfalar büyük ve kendi içinde bileşen tanımlıyor.
- Klasör adları İngilizce. Tek istisna `cari/`; backend'deki karşılığı `Counterparty`.

### 4.10 Diğer kafa karıştırıcılar

- `artifacts/finance-owner-carry-5763901883/donor/…` altında `src/` ve `tests/` dosyalarının **eski kopyaları**
  commit edilmiş (`ReversalProposalService.cs`, `ReceiptPages.tsx`, `FinanceRecordSqlServerRelationalAcceptanceTests.cs`
  …). Bunlar `grep` sonuçlarında gerçek kodla karışıyor.
- `src` altında süreç dosyaları var: `Modules/Finance/FIN_T05_HOST_HANDOFF.md`, frontend'de 10 handoff/devir
  dosyası (`SHARED_MOUNT_HANDOFF.md` …).
- `.gitattributes` üretilmiş dosyaları (`*.Designer.cs`, `*ModelSnapshot.cs`, `contracts/openapi/*.json`)
  `linguist-generated` olarak işaretlemiyor. GitHub PR diff'lerinde 885 bin satırlık Designer dosyaları
  katlanmadan görünüyor.
- Tiplerin %55'i (10.756'nın 5.897'si) `V1`/`V2` ekli. Bu, dış sözleşme tipleri için doğru, ama iç servislerde de
  kullanılıyor (`FinanceCreditLimitServiceV1`, `CashExchangeBookValueServiceV1`). Hangi tipin sürümlü bir sözleşme
  olduğu addan anlaşılmıyor.

---

## 5. Açık kaynak ERP'lerle kısa karşılaştırma (genel bilgi, bu depoda ölçülmedi)

| Konu | Odoo | ERPNext (Frappe) | Dolibarr | Göymen ERP |
|---|---|---|---|---|
| Modül tanımı | `addons/<m>/__manifest__.py`: ad, `depends`, veri dosyaları; framework zorunlu kılıyor | DocType JSON + controller; `modules.txt`, `hooks.py` | `core/modules/modXxx.class.php` tanımlayıcı | `.csproj` referansları + JSON allowlist; manifest yok, mimari testle korunuyor |
| Klasör kuralı | `models/ views/ security/ data/ tests/`; her modülde aynı | DocType başına klasör | `class/ admin/ lib/` | Modüle göre değişiyor (§4.1); düz klasörler (§4.3) |
| Yeni geliştirici | Geliştirici dokümanı + "Server Framework 101" eğitimi, `odoo-bin` tek komut | `bench init/start` tek komut, belge sitesi | Docker imajı, wiki | README güncel değil, tek komut yok, RCSI tuzağı (§4.7) |
| Terimler | Kullanıcı ve geliştirici dokümanında ortak terminoloji | DocType adları = iş terimleri | Wiki sözlüğü | Sözlük yok; Türkçe iş adı ↔ İngilizce kod eşlemesi yok |
| Güvenlik/tutarlılık rigoru | ORM erişim kuralları, record rules | Rol izinleri | Hak tabloları | **Daha güçlü:** CompanyId filtresi, idempotency, audit, mimari testler, gerçek SQL testleri |

Bu projeler newcomer'a **framework'ün dayattığı tek tip yapı** sunuyor: her modül aynı şekilde görünüyor,
dolayısıyla birini öğrenen hepsini okur. Göymen ERP'de güvenlik ve tutarlılık rigoru daha yüksek, ama tek tiplik
framework'le değil, kopyalanan iskelet ve ajan talimatlarıyla sağlanıyor. Bu yüzden insan ekip için öğrenme eğrisi
daha dik.

---

## 6. Bir insan mühendisin bugün yaşayacağı tipik ilk hafta

1. README'yi izler. `docker compose up` büyük olasılıkla RCSI hatasıyla durur (§4.7). Çözüm operasyon runbook'unda.
2. Stok pozisyonu ekranında 503 görür (Inventory cursor anahtarı yok). Product seçimleri kapalıdır (issuer yok).
3. Satış kodunda "SAT-D167's reading" gibi yorumları açar. 197 karar dosyasında kimliği arar.
4. Küçük bir endpoint değişikliği yapar. CI dört ayrı pin/envanter hatası verir. Çözüm yalnız
   `.claude/skills/` altında yazılı.
5. Finance'te iş kuralını Domain'de arar, Infrastructure'da bulur. Neden farklı olduğunu açıklayan bir belge yoktur.

Bu adımların hiçbiri kodun **kötü** olmasından kaynaklanmıyor. Hepsi **yönlendirme ve belge** eksikliğinden
kaynaklanıyor. Bu yüzden düzeltme maliyeti görece düşük.

---

## 7. Öneriler (öncelik ve efor)

Efor: **S** ≤ 2 gün, **M** ≤ 2 hafta, **L** > 2 hafta. Her öneri AGENTS.md değişmezlerini korur: CompanyId,
fail-closed, idempotency, audit, outbox, "modül başka modül tablosuna yazmaz", insan kapıları ve `OPEN-*`
kapatmama. Davranış değiştiren her taşıma kendi PR'ında yapılır ve K-seviyesine göre review alır.

### P1 — İnsan ekibin projeye girebilmesi için önce bunlar

| # | Öneri | Efor | Not / güvenlik etkisi |
|---|---|:-:|---|
| P1-1 | **`ARCHITECTURE.md`** (kökte, İngilizce teknik + Türkçe özet): sistem bağlamı, 19 modülün tek tablo **modül haritası** (kod adı ↔ Türkçe iş adı ↔ frontend klasörü ↔ DB şeması ↔ izin öneki ↔ README), katman kuralları (Application = modülün dış port yüzeyi; Infrastructure kenarları allowlist'li), kritik komutun yaşam döngüsü diyagramı, modüller arası desenler (read port, participant, host `XRuntime`, outbox/inbox), RCSI ve tenant filtresinin neden var olduğu. | M | Yalnız doküman; kural koymaz, mevcut kuralları anlatır. |
| P1-2 | **`docs/GLOSSARY.md` terim sözlüğü:** Cari = Counterparty, Cari hesap, Tahsis = Allocation, İrsaliye, Fiş = Voucher, Mizan = Trial balance, Teminat, Çek/Senet, Tartım, Reçete, Kesim … Ayrıca **karar kimliği öneklerinin anlamı** (en sık olanlar: SAT-D, URT-D, KLN-D, FNS-D, ALS-D, KIM-D, AI-D, YOL-D, URN-D, DEC-SAL; ayrıca LOJ-D, STK-S, FIN-T, OPEN, ASSUMPTION, K1/K2/K3, DELTA-OK). | S | Yalnız doküman. |
| P1-3 | **İnsan için `CONTRIBUTING.md` / `docs/engineering/`:** `.claude/skills/*` içeriğini insan rehberine taşı (kritik komut iskeleti, migration forward-fix, test adı kuralları, OpenAPI yeniden üretme, pin yenileme, main resync). Skill'ler bu belgelere bağlantı verir; tek kaynak olur. | M | Kurallar aynen kalır, yalnız yerleri değişir. `.claude/settings.json` değişmez. |
| P1-4 | **Tek komutla yerel çalıştırma** (`tools/dev.sh` + `tools/dev.ps1` veya `make dev`): `.env` kontrolü, compose up, **yalnız dev veritabanı için** RCSI'yi açan init adımı (`ALTER DATABASE … SET READ_COMMITTED_SNAPSHOT ON`), Development'a özel geçici cursor anahtarları ve belgelenmiş Product issuer seed'i, sağlık kontrolü, tarayıcı adresi. | M | Production davranışı değişmez: Production'da anahtar/issuer yoksa yine fail-closed. Product issuer dev seed'i yalnız **yalıtılmış sentetik bir eşleme** olur (`SqlProductMasterAuthorizationService.cs:11-12`: "verified human mapping" sonrası, otomatik grant listesi değil; sentetik eşleme Sinan'ın kimliği değildir). Rol veya Critical grant içermez (ROL-D30 insan kapısı) ve Development dışında yüklenmez. Dev istisnası Counterparty'deki gibi yalnız `Development`/`Testing` ortamında olur. Secret commit edilmez; `.env.example` placeholder kalır. |
| P1-5 | **README'leri güncelle:** kök README (gerçek proje ağacı, 21 DbContext için migration komutu veya `database migrate` operatör komutu, test komutları, "Tren/K3" jargonunu sözlüğe bağla) ve frontend README (gerçek kapsam, klasör haritası, `StateBlock`/decoder deseni). | S | Doküman. |
| P1-6 | **`.slnx` eksiklerini kapat:** `Product.Infrastructure`, `CariAcceptance006` ve test projesini ekle. Eksik proje kalırsa kıran küçük bir test ekle. | S | Davranış değişmez. Recovery pin yenilemesi gerekebilir. |
| P1-7 | **`.gitattributes`:** `**/Migrations/*.Designer.cs`, `*ModelSnapshot.cs`, `contracts/openapi/*.json` ve envanter çıktıları için `linguist-generated=true`. | S | Yalnız GitHub görünümünü değiştirir; review'ı kolaylaştırır. |

### P2 — Okunabilirlik ve tutarlılık

| # | Öneri | Efor | Not / güvenlik etkisi |
|---|---|:-:|---|
| P2-1 | **Karar kimliği hijyeni:** (a) `docs/decisions/` için otomatik üretilen **kimlik dizini** (ID → tek satır özet → dosya/satır), (b) yorum kuralı: önce düz cümleyle ne ve neden, kimlik sonda referans olarak, (c) koddan **GitHub yorum kimliklerini** (`#66 5653637829`, 315 geçiş) çıkar; gerekirse karar dosyasına taşı, (d) **kullanıcı metinlerinden** kimlikleri çıkar (yaklaşık 45–49 metin; UX raporu UX-01, §4.6) ve kimlikleri OpenAPI açıklamalarından ayır. | M | İzlenebilirlik korunur, hatta artar. Karar içeriği ve durumu değişmez. Kullanıcı metni değişikliği UX review'ı ister. |
| P2-2 | **Dev dosyaları böl:** `FinanceDbContext`/`SalesDbContext`/`InventoryDbContext` → aggregate başına `IEntityTypeConfiguration`; `FinanceEndpoints.cs` → alt-alan dosyaları (ana dosyada yalnız route grubu); `ManufacturingApiV1.cs` → komut ve sorgu servislerine; `ErpPermissions.cs` → modül manifestlerinden toplanan registry; büyük store'lar → aggregate başına store. | L | Recovery/mimari pinleri yeniden üretilir. DbContext mapping'i bit bit aynı kalmalı; EF model snapshot farkı **boş** olmalı (migration üretmemeli). Tenant query filter testleri değişmeden geçmeli. |
| P2-3 | **`ORTAK_DESENLER` C1–C12 taşımasını gerçekten yap:** C7 SHA-256, C9/C11/C12 frontend ilkeleri, C2 replay başlıkları ve C6 `ParseVersion` → BuildingBlocks / `src/shell`. Sonra C4/C5/C8 (komut metadata, yetki çiti, participant iskeleti). | L | Belgenin kendi kuralı korunur: yalnız teknik kod taşınır, iş kuralı taşınmaz. Her taşıma ayrı PR, davranış birebir aynı, C1/C3/C4/C5/C8 K3. **C1'deki üç farklı davranışı birleştirmek HTTP sözleşmesini değiştirir;** bu bir karar konusudur, `NEEDS-SINAN`/ADR ile ilerler, sessizce birleştirilmez. |
| P2-4 | **Frontend generated client (Issue #122):** OpenAPI'den TS tipleri ve **fail-closed strict decoder** üret; 200 `*Api.ts` dosyasını ince sarmalayıcılara indir; drift testi ekle. | L | Decoder'ın "bilinmeyen anahtar = hata" davranışı korunur. UI doğrulaması yine tek güvenlik katmanı değildir. |
| P2-5 | **Klasörle:** `Api.IntegrationTests`'i modül alt klasörlerine böl; Finance.Infrastructure'ı feature klasörlerine; frontend `sales/`, `work/`, `finance/` klasörlerini alt özelliklere ayır. | M | Test FQN'leri değişebilir; ASCII FQN kuralı ve ilişkisel envanter dosyaları (`tools/relational_inventory/*.txt`) aynı PR'da güncellenir. Test sayısı düşmemeli. |
| P2-6 | **Kafa karıştıran dosyaları temizle:** `artifacts/finance-owner-carry-*/donor` kopyalarını sil veya arşivle; `src` altındaki handoff `.md` dosyalarını `docs/handoffs/`'a taşı. | S | Kod davranışı değişmez. |
| P2-7 | **Modül README şablonu:** Amaç / ana aggregate'ler ve durum makineleri / komutlar ve izinler / gelen-giden portlar / tablolar ve şema / "okumaya buradan başla" dosyaları. Slice geçmişini `CHANGELOG.md`'ye taşı. | M | Doküman. |

### P3 — Uzun vadeli sadeleştirme

| # | Öneri | Efor | Not / güvenlik etkisi |
|---|---|:-:|---|
| P3-1 | **Doküman ağacını ikiye ayır:** `docs/engineering/` (mimari, ADR, sözlük, rehber) ve `docs/process/` (governance, decisions, handoffs, delivery). Kökte insanlar için kısa bir yönlendirme: "ERP'yi anlamak için şunları oku, süreç için şunları". AGENTS.md ajanlar için kalır, kuralları değişmez. | M | Governance yollarına dokunan taşıma governance PR'ıdır (iki review + hafif kontroller). Yol değişikliği AGENTS.md'deki referansları kırmamalı. Gerekirse yalnız yeni üst belge eklenir, taşıma yapılmaz. |
| P3-2 | **Pin ergonomisi:** 176 + 821 hash'i ve 23 bin satırlık OpenAPI beklentisini kod/test dosyasından üretilmiş **lock/veri dosyalarına** taşı; tek `tools/repin` komutu; hata mesajı insan dilinde ne değiştiğini ve hangi komutun çalıştırılacağını söylesin. | M–L | **Denetim kalır**; incelenmemiş DB-atlama yüzeyi yine kırmızı olur. Yalnız kullanılabilirlik iyileşir. K3 (`.github/**` veya güvenlik testi değişikliği) iki review ile. |
| P3-3 | **Modül başına `*.Contracts` projesi:** Finance'teki gibi. Application→Application bağımlılıkları Contracts'a taşınır; allowlist bu kenarları da kapsar. Modüle özgü tipler BuildingBlocks'tan çıkarılır (`PurchaseLineSerializationLockContractsV1` …). | L | Cross-module contract değişikliği **K3**. Bağımlılık daha sıkı hale gelir, güvenlik güçlenir. |
| P3-4 | **Katman tutarlılığı:** Finance'e Domain/Application ekleyip hesaplayıcı ve politikaları oraya taşı. Settings ve diğer modüller için hangi katmanın neden yokluğunu ARCHITECTURE.md'de açıkla. | L | Formül/para hesapları **taşınır, değiştirilmez**. Golden testler birebir geçmeli (K3: para/formül). |
| P3-5 | **İsimlendirme rehberi:** `V1` eki yalnız dış sözleşme tiplerinde (DTO, event, port) kullanılsın; iç servislerde kullanılmasın. Yeni kod için kural; eski kod fırsat buldukça. | S | Wire sözleşmeleri değişmez. |

### Önerilen sıra

P1-2 → P1-1 → P1-5 → P1-6/P1-7 (ilk hafta, doküman ve küçük ayarlar) → P1-4 (yerel çalıştırma) → P1-3 → P2-1 →
P2-6 → P2-7 → P2-5 → P2-3 (düşük riskli maddeler) → P2-2 → P2-4 → P3.

---

## 8. Sonuç

Göymen ERP'nin **mimari omurgası** (modüler monolit, şirket izolasyonu, idempotency, audit, modül başına şema,
mimari testler) iyi tasarlanmış. Bu konuda tipik açık kaynak ERP'lerin önünde. Sorun omurgada değil. Sorun,
projenin **AI ajanlarının birbirine devrettiği bir süreç kaydı olarak büyümüş olması.** Bilgi karar kimliklerine,
issue yorumlarına ve ajan becerilerine dağılmış durumda. Aynı teknik iskelet her modülde yeniden yazılmış. İnsan
bir ekip bu kodu **review edebilir**: tek dosya düzeyinde okunaklı ve kalıpları tutarlı. Ama **rahatça
anlayabilmesi** için önce P1 maddeleri (harita, sözlük, insan rehberi, tek komutla çalıştırma, güncel README)
gerekli. Bu maddelerin toplam eforu yaklaşık 3–4 hafta ve hiçbiri güvenlik değişmezlerine dokunmuyor.
