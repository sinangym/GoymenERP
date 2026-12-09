# Göymen ERP Architecture

> **Türkçe özet.** Göymen ERP tek süreçte çalışan bir **modüler monolittir**: bir ASP.NET Core API host'u
> (`src/backend/GoymenERP.Api`), 19 iş/platform modülü (`src/backend/Modules/*`) ve bir React web uygulaması
> (`src/frontend/goymen-erp-web`). Her modülün kendi veritabanı şeması ve DbContext'i vardır; bir modül başka
> modülün tablosuna yazmaz. Her kritik kayıt `CompanyId` taşır ve şirket filtresi veritabanı sorgusunda uygulanır.
> Para, stok, üretim veya onay yazan her komut yetki, beklenen sürüm, idempotency anahtarı, korelasyon ve audit ile
> çalışır. Bu belge mevcut yapıyı ve kuralları **anlatır**; yeni kural koymaz. Kuralların kaynağı
> [`AGENTS.md`](AGENTS.md), [ADR'ler](docs/adr/) ve mimari testlerdir. Terimler için
> [`docs/GLOSSARY.md`](docs/GLOSSARY.md).

This document describes the code as it stands (measured on 2026-12-09). Where a rule is enforced by a test, the
test is named. It does not introduce new rules; when it disagrees with `AGENTS.md`, an ADR or a test, those win.

## 1. System context

```text
 Browser (React SPA)  ──HTTP/JSON──►  GoymenERP.Api (ASP.NET Core, .NET 10)  ──EF Core──►  SQL Server
   src/frontend/goymen-erp-web          host: endpoints, auth, CompanyContext,             one database,
                                        cross-module orchestration (*Runtime)              one schema per module
                                          │
                                          ├── Modules/<M>.Application / Domain / Infrastructure
                                          ├── BuildingBlocks (shared kernel), BuildingBlocks.SqlServer
                                          └── DocumentGeneration.Pdf
```

- **Authentication** (`GoymenERP.Api/Security/ErpAuthenticationExtensions.cs`). Three modes exist:
  `LocalAccount` (local ERP account with cookie; KIM-D2: local account now, OIDC later as a setting),
  `OidcJwtBearer` (the default when `Authentication:Mode` is empty outside Testing; the provider choice is open,
  `OPEN-013`) and `DevelopmentBootstrap` (`X-Development-User`, users in `appsettings.Development.json`;
  Development/Testing only). A non-empty `Authentication:Providers` list overrides `Mode` and may enable more than one
  provider, never `DevelopmentBootstrap`. Whatever authenticates the user, company, role and permission scope come
  from the ERP database (Identity module).
- **Company selection.** The client sends `X-Company-Id`; `GoymenERP.Api/Multitenancy/CompanyContextMiddleware.cs`
  checks it against the user's server-side scope and fixes it for the request (ADR-002).
- **Mutating requests** carry `Idempotency-Key`; `X-Correlation-Id` is generated if absent.
- **Files** go through an S3-compatible object storage abstraction (Documents module).
- **AI** never touches the database or raw SQL; it calls schema-described backend tools only
  (`GoymenERP.Api/Ai`, ADR-008).

## 2. Repository layout

```text
src/backend/
  GoymenERP.Api/                 host: Program.cs, Endpoints/, <Module>Runtime/, Shell/, Search/, Ai/, Startup/
  BuildingBlocks/                shared kernel (security/permissions, multitenancy, messaging, concurrency…)
  DocumentGeneration/            PDF rendering
  Modules/<Module>/              GoymenERP.Modules.<Module>.{Domain,Application,Infrastructure}
src/frontend/goymen-erp-web/     React + TypeScript (Vite, Vitest, oxlint)
tests/GoymenERP.*                .NET test projects (unit, integration, architecture, SQL Server RCSI)
tests/<snake_case>/              Python tooling/contract tests run by CI
contracts/                       generated/pinned contracts: openapi, recovery, release, ai, migration, security
tools/                           generators and verifiers (OpenAPI, recovery inventory, relational inventory…)
infra/                           docker-compose files, backup scripts, browser-suite overrides
docs/                            decisions, ADRs, specs, operations runbooks, UI catalogue
```

## 3. Module map

One row per backend module. "Schema" is the SQL schema the module's DbContext owns. "Permission prefix" is the
first segment of the permission names in
`src/backend/BuildingBlocks/GoymenERP.BuildingBlocks/Security/ErpPermissions.cs`.

| Code module | Turkish name | Frontend folder (`src/…/src/`) | DB schema | Permission prefix | README |
|---|---|---|---|---|---|
| `Organization` | Organizasyon (şirket, tesis, lokasyon) | `organization/` | `organization` | `organization.` | [README](src/backend/Modules/Organization/README.md) |
| `Identity` | Kullanıcı ve Yetki | `identity/` | `identity` | `identity.` | [README](src/backend/Modules/Identity/README.md) |
| `Settings` | Ayarlar | `settings/` | `settings` | `settings.` | [README](src/backend/Modules/Settings/README.md) |
| `Audit` | Denetim kaydı | `audit/` | `audit` | `identity.audit.read` | [README](src/backend/Modules/Audit/README.md) |
| `SecurityEvents` | Güvenlik olayları | `settings/` (screens) | `security` | `platform.security-events.read` | — |
| `Idempotency` | (technical) command replay | — | `idempotency` | — | — |
| `Counterparty` | Cari | `cari/` | `counterparty` | `counterparty.` | [README](src/backend/Modules/Counterparty/README.md) |
| `Product` | Ürün / Katalog (incl. price lists) | `product/` | `product` | `product.` | [README](src/backend/Modules/Product/README.md) |
| `Sales` | Satış | `sales/` | `sales` | `sales.` | [README](src/backend/Modules/Sales/README.md) |
| `Purchasing` | Satın Alma / Alış | `purchasing/` | `purchasing` | `purchasing.` | [README](src/backend/Modules/Purchasing/README.md) |
| `Inventory` | Stok (incl. Tahsis) | `inventory/` | `inventory` | `inventory.` | [README](src/backend/Modules/Inventory/README.md) |
| `Logistics` | Lojistik (yükleme, sevkiyat, tartım) | `logistics/` | `logistics` | `logistics.` | [README](src/backend/Modules/Logistics/README.md) |
| `Manufacturing` | Üretim | `manufacturing/` | `manufacturing` | `manufacturing.` | [README](src/backend/Modules/Manufacturing/README.md) |
| `Finance` | Hazine + Cari Finans | `finance/` | `finance` | `finance.` | [README](src/backend/Modules/Finance/README.md) |
| `Accounting` | Muhasebe | `accounting/` | `accounting` | `accounting.` | [README](src/backend/Modules/Accounting/README.md) |
| `Documents` | Belge Kasası | `documents/` | `documents` | `documents.` | [README](src/backend/Modules/Documents/README.md) |
| `Work` | Çalışma Merkezi (görev, onay, outbox dağıtımı) | `work/` | `work` | `work.` | [README](src/backend/Modules/Work/README.md) |
| `Reporting` | Raporlama | `reporting/` | `reporting` | `reporting.` | [README](src/backend/Modules/Reporting/README.md) |
| `AiKnowledge` | Yapay zekâ bilgi/araçları | `ai/` | `aiknowledge`, `ai` (commands) | `ai.` | [README](src/backend/Modules/AiKnowledge/README.md) |

Notes:

- There are 21 DbContexts: one per module, plus `ProductPriceListDbContext` (Product) and
  `GroupSharedCommandDbContext` (Idempotency).
- Several DbContexts map `organization.Companies` read-only for the company foreign key; the owner is Organization.
- Frontend folders that are not modules: `shell/` (app shell, `StateBlock`, capability routing), `ui/` (shared
  components), `search/` (global search), `test/`.
- Older documents use the Turkish domain names of
  [`docs/domain/DOMAIN_MODUL_HARITASI.md`](docs/domain/DOMAIN_MODUL_HARITASI.md); the glossary maps them.

### Layers per module

Most modules have `Domain`, `Application` and `Infrastructure` projects. Exceptions today:

| Shape | Modules |
|---|---|
| Domain + Application + Infrastructure | Accounting, Audit, Counterparty, Documents, Identity, Inventory, Logistics, Manufacturing, Organization, Product, Purchasing, Sales |
| Application + Infrastructure | Settings |
| Contracts + Infrastructure | Finance (policies and calculators live in Infrastructure) |
| Domain + Infrastructure | AiKnowledge, Idempotency, Reporting, SecurityEvents, Work |

The responsibilities below are the observed convention, not a rule enforced by a test (today no Domain project
references EF Core or ASP.NET Core):

- **Domain:** aggregates, state machines, invariants.
- **Application:** use-case services and the module's outward port surface (read ports, contracts other modules
  reference).
- **Infrastructure:** DbContext, migrations, stores, participants, module registration (`*ModuleExtensions.cs`).
- **Api host:** HTTP endpoints (`Endpoints/<Module>Endpoints.cs`), OpenAPI description, and cross-module
  orchestration in `<Module>Runtime/` folders where one request spans several modules.

## 4. Enforced boundaries

| Rule | Where it is enforced |
|---|---|
| A project reference from one module to **another module's `Domain` or `Infrastructure`** project must be listed, with an ADR and a reason. References to another module's `Application` project are not restricted. | `tests/GoymenERP.ArchitectureTests/ModuleDependencyGuardTests.cs` + [`docs/architecture/MODULE_DEPENDENCY_ALLOWLIST.json`](docs/architecture/MODULE_DEPENDENCY_ALLOWLIST.json) |
| Code that bypasses the tenant query filter or talks to SQL directly (`Microsoft.Data.SqlClient`, `migrationBuilder.Sql`, design-time factories…) is pinned by fingerprint; a change needs review and a re-pin. | `tests/GoymenERP.ArchitectureTests/PlatformTenantQueryFilterBypassGuard*Tests.cs` |
| Refused-attempt rows and security events are written only by their owners. | `RefusedAttemptWriteOwnershipGuardTests.cs`, `SecurityEventsWriteOwnershipGuardTests.cs` |
| No default credentials in code/config. | `DefaultCredentialGuardTests.cs` |
| The HTTP contract matches the generated OpenAPI document byte for byte. | `contracts/openapi/goymen-erp-v1.json`, `tests/GoymenERP.Api.IntegrationTests/OpenApiContractGenerationTests.cs` |
| Surfaces that matter for backup/restore (DbContexts, migrations, reviewed stores, build-control files) are inventoried. | `tools/generate_recovery_surface_inventory.py`, `contracts/recovery/`, `tests/recovery_surface_inventory/` |

When one of these fails with "drifted", "does not match the exact fingerprint" or a count mismatch, the regeneration
steps are in `.claude/skills/` (`recovery-inventory-repin`, `architecture-guard-repin`, `openapi-regenerate`,
`main-merge-resync`).

## 5. Company isolation (tenant filter) — why

A user authorised for company A must not learn anything about company B through IDs, URLs, query parameters,
commands, error text or totals. A UI filter cannot guarantee that, so isolation is layered (ADR-002,
[`docs/adr/ADR-002-company-isolation.md`](docs/adr/ADR-002-company-isolation.md)):

1. The allowed company list comes from server-side role assignments, not from the client.
2. `X-Company-Id` is validated and frozen into a request-scoped `CompanyContext`.
3. EF Core global query filters apply the selected `CompanyId` to every tenant entity.
4. A save guard refuses tenant rows whose `CompanyId` differs from the active context (ADR-002 states it for
   `OrganizationDbContext`).
5. `(CompanyId, …)` unique indexes and composite foreign keys stop cross-company links in the database.
6. A known ID of another company returns the same generic 404 as a missing one.

`IgnoreQueryFilters` is for seed, migration and audited system work only; such call sites are pinned by the bypass
guard tests above. Group-wide reports need a separate, authorised cross-company read model.

## 6. RCSI — why

The application database must have SQL Server `READ_COMMITTED_SNAPSHOT` on. The Identity module reads a user's
authorization image (assignments, roles, scopes, permissions) in **one SQL statement**; under RCSI that gives a
statement-consistent, non-blocking snapshot without the read/write deadlocks a `Serializable` transaction caused
(`ErpAuthorizationService.cs`). Therefore:

- At start-up in `DatabaseStartup:Mode=Initialize` (the default), `AuthorizationSnapshotDatabaseReadinessService`
  checks `sys.databases.is_read_committed_snapshot_on` and stops the process if it is off
  (`BuildingBlocks.SqlServer/SqlServerRcsiReadiness.cs`).
- The operator command `database migrate --backup-confirmed` refuses before any migration if RCSI is off.
- The application never runs `ALTER DATABASE` itself. Operators follow
  [`docs/operations/SQL_SERVER_RCSI_READINESS_RUNBOOK.md`](docs/operations/SQL_SERVER_RCSI_READINESS_RUNBOOK.md);
  test fixtures switch RCSI on for their own throw-away databases.

## 7. Critical command lifecycle

A critical command writes money, stock, production or an approval. The house skeleton (canonical example
`Modules/Purchasing/…Application/PurchasingService.cs` → `SubmitRequestAsync`, store `PurchasingStore.cs` →
`MutateRequestAsync`, endpoint `GoymenERP.Api/Endpoints/PurchasingEndpoints.cs`):

```text
HTTP POST  Idempotency-Key, X-Company-Id, body {…, expectedVersion}
  │ endpoint: strict JSON, header checks, metadata (key, correlation, causation)
  ▼
service
  1. permission fence      RequireAsync(permission)  → 401 / 403 / 503 permission_unregistered
  2. parse expectedVersion → 400 validation_failed
  3. request hash          canonical JSON → SHA-256
  4. envelope              actor, permission, roles, correlation, causation, idempotency key
  5. replay lookup         same key → stored response or stored refusal (Idempotency-Replayed: true)
  6. shape checks          → 404 not_found
  7. fence again           RequireStillAsync (same company, same actor) right before the write
  8. one store call  ─────────────────────────────────────────────┐
  9. catch ladder: version conflict / rule refusal → recorded     │
     terminal 409 (replays with the same key); 422 not recorded   │
                                                                  ▼
store (one transaction, one SaveChanges)
  attempt lookup → load aggregate (company filter applies) → domain method(expectedVersion)
  → exactly one version step → attempt row + audit row (+ outbox row if external effect) → SaveChanges
```

Per `AGENTS.md`, formula, UI and reports use the same deterministic backend calculator; price, formula and
tolerance are not rewritten inside a screen. Details and the tests a K3 command PR carries:
`.claude/skills/k3-command-skeleton/SKILL.md`.

## 8. Cross-module patterns

A module never writes another module's tables. It uses one of three patterns:

- **Read port.** The consumer declares an `I…ReadPortV1` interface in its Application layer; it is implemented
  either by the owner module (e.g. `ISalesPartyRiskReadPortV1` ← `FinanceSalesPartyRiskReadPortV1`, registered in
  `FinanceModuleExtensions.cs`) or by an adapter in the Api host (e.g. `Endpoints/InventorySalesMarginCostReadPortV1.cs`,
  `InventoryRuntime/*Source.cs`). Each port's own contract (availability states, authority, company scope) is
  written on the interface; `ISalesPartyRiskReadPortV1`, for example, carries no authority and answers
  `Unavailable` / `NoSource` / `Available` per figure instead of a silent zero.
- **Participant (host transaction).** When one business event must change several modules atomically, a host in
  `GoymenERP.Api/<Module>Runtime/` opens the connection and transaction, and each owner's
  `…Participant.EnlistAsync(...)` builds its own DbContext on that connection and stages its rows. The host owns
  commit/rollback. Example: `PurchasingRuntime/PurchaseGoodsReceiptHost.cs` with `PurchaseAcceptanceParticipant` and
  `InventoryGoodsReceiptParticipant`.
- **Outbox / inbox (asynchronous).** The owner writes a versioned outbox row in the same save as the business change
  (e.g. `InventoryOutboxEventSource`, `PurchasingOutboxEventSource`). `Modules/Work/…/Outbox/WorkOutboxDispatcher.cs`
  reads registered sources and delivers at least once to registered consumers, recording an inbox/dedup key
  `(company, consumer, message id)`, with retry and poison handling. Consumers live with their owner module (e.g.
  `Accounting…/Inbox/AccountingSalesInvoiceFinalizedInboxConsumer.cs`, `SalesLogisticsShipmentInboxConsumer.cs`).

A physical, commercial or financial event is recorded once; corrections are reversals or cancellations, not deletes
or second movements.

## 9. Database and migrations

- Each module owns its migrations under `…Infrastructure/Migrations`. Down migrations are reversible or refuse with a
  forward-fix guard (`.claude/skills/ef-migration-forward-fix/SKILL.md`).
- **Development/Testing:** with `DatabaseStartup:Mode=Initialize` (default) the API applies every module's
  migrations and the development seed at start-up (`Program.cs`). The Product, ProductPriceList and group-shared
  command steps run only while the Product runtime is enabled (see the README section "Bilinen yerel kurulum noktaları").
- **Production:** never migrates at start-up. The operator runs the API binary with
  `database migrate --backup-confirmed` after a fresh backup; it applies the modules in the reviewed order
  (`GoymenERP.Api/Startup/DatabaseCommandLine.cs`; Product steps follow the same Product runtime gate) and writes no
  seed, grant or user.

## 10. Frontend

React 19 + TypeScript, Vite, TanStack Query, React Router; tests with Vitest and Testing Library; lint with oxlint.
Each module folder holds its pages, a hand-written API client, a strict response decoder (`contract.ts`) and a
Turkish text file (`*Text.ts`). Screens render every remote state through `shell/StateBlock.tsx` (loading, empty,
forbidden, conflict, offline, 503, malformed…). The shell hides routes and controls by server-provided
capabilities. See [`src/frontend/goymen-erp-web/README.md`](src/frontend/goymen-erp-web/README.md).

## 11. Further reading

- [`AGENTS.md`](AGENTS.md) — architecture invariants, coding rules, PR gate.
- [`docs/adr/`](docs/adr/) — ADRs (company isolation, identity, audit, idempotency, frontend stack, module ADRs).
- [`docs/domain/DURUM_MAKINELERI.md`](docs/domain/DURUM_MAKINELERI.md) — state machines.
- [`docs/decisions/KARAR_SICILI.md`](docs/decisions/KARAR_SICILI.md) — decision register.
- [`docs/GLOSSARY.md`](docs/GLOSSARY.md) — terms and decision-id prefixes.
