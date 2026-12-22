# U-01 / U-02 backend contract v1

Source: Business #181 `3f5deca6f1c338d44a4e9b52787c27dbab85846e`,
`PRODUCT_U01_U02_IDENTITY_LIFECYCLE_JIT_SPEC_v1.md` §19 and
[minimum-field arbitration](https://github.com/sinangym/GoymenERP/issues/100#issuecomment-5646263306).
DEC-PRD-003/004/010, Master §7.4 and locked #98/#99 remain binding.
The September 12 pilot grant/revocation decision is Sinan's alone; company admin
membership never grants global Product authority. This is not a named user grant,
Identity ID mapping, schema/runtime acceptance or production authorization.

## Exact module HTTP contract

| Operation | Route | Result |
|---|---|---|
| List/search | GET /api/v1/products | ProductPage: items + nullable nextCursor |
| Card | GET /api/v1/products/{id} | ProductCardView; 404 not_found |
| Code groups | GET /api/v1/products/code-groups | ProductCodeGroup[] from authorized real catalogue |
| Reference choices | GET /api/v1/products/reference-options?groupId=...&classId=... | ProductReferenceOptions from authorized catalogues |
| Draft create | POST /api/v1/products | 201 ProductMutationResponse + Location |
| Basic Draft edit | PATCH /api/v1/products/{id}/draft | 200 ProductMutationResponse |
| Approval | POST /api/v1/products/{id}/activation | 200 ProductMutationResponse (Draft -> Active) |
| Deactivation | POST /api/v1/products/{id}/deactivation | 200 ProductMutationResponse (Active -> Inactive) |
| Reactivation | POST /api/v1/products/{id}/reactivation | 200 ProductMutationResponse (Inactive -> Active) |
| Duplicate preview | GET /api/v1/products/duplicate-candidates?name=...&excludeProductId=... | ProductDuplicateCandidates (exact-name warning, never a block) |

The module endpoint source compiles and is exercised using ASP.NET TestServer with
an explicitly controlled service double. It is NOT mapped into the main host yet.
No production Product service, global grant, applied migration, or SQL acceptance
is claimed. These routes are pinned for frontend integration, not live URLs.

List parameters: q (trimmed, max 200, no controls), lifecycle (exact Draft, Active,
Inactive), optional groupId/classId/familyId, roles (comma-separated distinct purchasable/sellable/productionInput/productionOutput), roleMatch (any/all; default any), sort (code/name/updatedAtUtc; default code), direction (asc/desc; default asc), completeness (NotEvaluated/Incomplete/Complete), pageSize (1..100, default 50), opaque cursor.
A role filter matches known true values only; any/all applies to the submitted distinct roles. Unknown is not false. nextCursor=null means the final page; a non-null cursor is the only continuation signal. No total count is advertised. Server ordering uses the selected key and immutable UUID tie-breaker in the selected direction. The persistence
reader applies the same authorized scope and all filters on every page. Cursor
binding/codec is implemented below; host registration and real SQL acceptance remain open.

Create minimum: name (trimmed Unicode, 1..250, no controls) and non-nil groupId.
The group must resolve to a real authorized code group with a valid prefix.
classId/familyId are separate nullable references. Roles and references are optional;
provided unknown/incompatible values fail as a whole. Same name is not a duplicate
hard block. Group/code stay immutable in this basic edit; reassignment/code exceptions
require the later explicit alias/code command.

```json
{"name":"Siyah sac","groupId":"f4fc7672-0b46-41ba-a017-393401ba61dd","roles":{"sellable":{"value":false,"provenance":"manual"}}}
```

The UUID above is synthetic example input, not a seeded group.
Roles have purchasable/sellable/productionInput/productionOutput keys. Each read value
is {value: boolean|null, provenance: manual|derived|not-evaluated}. Not-evaluated
requires null. Explicit false is preserved. Write only accepts manual+boolean or
not-evaluated+null; derived provenance is server-only. Omitted create roles are
not-evaluated; omitted edit roles remain unchanged. Derived roles cannot be overwritten.

References: optional templateId + templateVersion (both together), attributes keyed
by FieldId with JSON values validated by the approved template profile, units with
independent stock/purchase/sales/price/production/package UnitIds, trackingPolicyId.
Stock UnitId must resolve to kilogram semantics. There is no assumed conversion,
weight calculation, lot identity, physical quality, stock quantity or price amount.
A missing catalogue must reject supplied references; no permissive provider exists.

```json
{"expectedVersion":"1","changes":{"name":"Siyah sac — düzeltilen taslak","familyId":null},"reason":"Ürün adını ve aile bağını düzeltme"}
```

Edit changes: name, classId, familyId, roles, references. Omitted fields at all levels
remain unchanged. Explicit null clears only nullable scalar references; name/roles/
reference container and attribute/unit collections cannot be null. Template/version
changes with existing attributes require explicit attribute input; hidden attributes
are not dropped. All submitted references are revalidated before mutation. Reason is
trimmed, required, max 1000, no controls. Frontend shows the global impact before save.
Create has no expectedVersion. Edit version is canonical positive decimal string up
to Int64.MaxValue, never a JS Number. Domain owns checked version increment; persistence
must also use a concurrency predicate, rehydrate the stored version and reject stale
writes atomically. Domain-only version is not a substitute for SQL concurrency proof.

Success shape is {card:{product:{id,code,name,groupId,classId,familyId,roles,lifecycle,
version,createdAtUtc,updatedAtUtc},references,completeness},isReplay}. GET card returns
card itself; list items use the same product core. Lifecycle wire values are exactly
Draft/Active/Inactive. Times are UTC ISO-8601 with AtUtc suffix. Completeness carries
evaluation + missingFields; NotEvaluated must not be rendered as complete or activatable.
The accepted provider must compute missing information; examples/tests are not registry
truth. No activation command is included.

Idempotency-Key: exactly one 1..128 printable ASCII token excluding whitespace/comma.
Same logical attempt keeps key/path/normalized payload/actor and accepted origin context.
Current global authorization is required before any read, mutation or replay. An
unknown outcome must not be retried with a new key. isReplay is an explicit response
indicator; replay remains the original successful operation status (create 201, edit 200).

ProblemDetails stable codes: validation_failed (400 + errors[{field,code}]), invalid_cursor
(400), not_found (404), version_conflict (409 + decimal-string expectedVersion/currentVersion),
idempotency_conflict (409), lifecycle_conflict (409). Host authentication/authorization
and unexpected errors retain canonical platform 401/403/500/503 handling. Unexpected
projection faults occur before writing IResult; the host handler redacts details.
Read/mutation responses are private,no-store. Unknown request fields are rejected.

## Code and materialization boundaries

Visible code format: canonical uppercase ASCII [A-Z0-9] prefix (1..32), hyphen,
positive Int64 unpadded sequence. This is an explicit technical format, not a hardcoded
real group list. Turkish display names remain Unicode; a catalogue prefix such as
ÇELİK is unsupported and must be corrected by its owner, not silently transliterated.
ProductCode.Parse rejects alternate/colliding noncanonical forms. Global code/alias
DB uniqueness and allocation are mandatory next persistence work.

No parameterless Product constructor remains. Construction goes through CreateDraft
with non-nil group and validated code/name. Reading default(ProductCode).Value yields
null, not an NRE; the old review's predicted NRE was inaccurate. Projection now calls
ProductCode.Parse so malformed code cannot leave a successful response. Internal Restore validates stored identity/lifecycle/version before projection; tests cover Active/Inactive history, invalid state and version overflow.

## Integration and remaining ownership

- Product Backend: domain/app/DTO/endpoint/reference validation and tests are here.
  IProductService is a narrow Product-owned port, with no runtime implementation yet.
  IProductReferenceCatalog is a reference-validation port, not a seeded catalogue.
- Existing platform Backend: authored solution delta fd20534894a6a4e64b9a2804a1430e766273f252
  registers the existing Domain/Application/test projects. ProductEndpoints.cs now belongs to the existing GoymenERP.Api/Endpoints surface; a separate Product.Api assembly was removed after the architecture guard rejected its extra FrameworkReference. The central Application project reference remains a Backend-authored delta.
- Platform #103/#104: current global authorization subject/scope, separate subject/origin
  canonical audit, durable global command identity and replay binding must be pinned.
  Product-specific candidate permissions are product.master.read, product.draft.create,
  product.draft.edit; they are NOT registry entries or grants. No capability is advertised
  by the main host. Product-owned static route/operation names are defined in source.
- After that source contract is accepted, Product Backend supplies Product persistence,
  code/alias registry, atomic create/edit, real SQL and early API acceptance. Platform
  owner supplies central DI/host/OpenAPI integration without changing the Cari candidate.
- The same Product Claude aligns its decoder/form to this contract and owns real browser
  acceptance. Reserved isolated ports: API26080/SQL26433/UI26173.

## Verification scope

The prior 07a0401 source ran 61 Product tests in CI; the current reference/list-query delta adds seven controlled HTTP cases. Updated final-head results are recorded in the PR. No SQL, real global-authority, browser or activation acceptance is
included. TestServer fixtures are explicit test doubles. The actual final CI must run
the registered Product test project; earlier green CI on e4fdf9 did not run it.

```powershell
dotnet test tests/GoymenERP.Product.UnitTests/GoymenERP.Product.UnitTests.csproj
```
## Frontend consumption completion

Reference options are a single authorized, group/class-filtered response containing
classes/families (id,displayName), units (id,displayName,symbol,isKilogram), trackingPolicies
(id,displayName), templates (id,version,displayName), and unavailableCatalogs. The latter
uses classes/families/units/trackingPolicies/templates keys. An unavailable catalogue
is different from a valid empty catalogue and must not produce made-up choices. Actual
catalogue providers remain an implementation dependency; no synthetic production seed.

Every list/card product projection now carries labels {group,class,family,primaryStockUnit}
and completeness {evaluation,missingFields}. Labels are server-resolved and nullable
when no value or unavailable source exists. The frontend does not fan out UUIDs into
other module reads. Card.completeness is a compatibility projection of product.completeness,
not an independently calculated status. NotEvaluated is not complete; a Complete reference
check still does not advertise an activation capability. Formula/package completeness
that has not been evaluated is not fabricated.

The exact v1 field-error set is ProductFieldCodesV1.All: invalid_name,
invalid_role_provenance, invalid_reference, invalid_code_prefix, template_pair_required,
explicit_attribute_change_required, null_not_allowed, required, invalid_metadata,
invalid_reason, invalid_version, derived_role_readonly, template_required. Frontend
maps these to Turkish resource strings and keeps a generic unknown-code fallback while
preserving the field binding. isReplay remains in the response body; no replay header
is advertised. Lifecycle conflict and reason max1000 remain unchanged.

## Product persistence preparation after #237

`Product.Infrastructure/Persistence/ProductCommandIntent` freezes the submitted
request, binds edit target/version/reason, preserves omitted/null and array order,
and sorts JSON object properties before SHA-256 hashing. Numeric lexemes are retained
without floating-point conversion; a differently written numeric value may conflict
rather than being silently treated as equivalent. Duplicate nested attribute members
are rejected. Raw idempotency keys are not retained. Input snapshots are sensitive and
must not be logged or used as an authority decision.

`ProductStoredRecord` captures/restores Product identity, lifecycle/version, tagged
roles and an independent reference JSON snapshot. Unknown/corrupt stored role pairs
and missing reference payloads fail rather than being shown as false/empty.
The snapshot/fingerprint tests themselves do not prove SQL schema, migration,
unique constraints, resolver registration or a transaction. The accepted owner replay
resolver and atomic writer must still reauthorize and commit Product + audit + terminal
together. `AuthorizedMissing` is never a reservation. No global eligibility or
production grant is inferred from this code.

The same continuation now contains `ProductDbContext` / `ProductRow` with SQL Server
mapping for Products and one CodeRegistrations namespace, a version concurrency token,
role-pair/lifecycle/identity/JSON checks, and stable-order indexes. No migration or DDL
has run. SaveChanges fails explicitly until the shared atomic writer enrollment exists;
an arbitrary SQL transaction alone must not enable a partial Product-only commit.

`ProductCommandGateway` consumes the merged #243 resolver (no privileged reader access),
maps conflict without old data, and validates replay schema, operation status, required
body members and Product identity/lifecycle/version. Read authority uses the strict
shared read context. OriginalCorrelationId is retained internally for the owner's host
metadata mapping; no new header or response field is invented. SQL provider/model and
controlled resolver tests are not real SQL/bootstrap acceptance. The central owner must
admit the exact DbContext and Idempotency.Domain edge described by ADR-PRD-001 before
the architecture gate can pass. Global grants and production activation remain closed.

`ProductCodeGroupRow` is an explicitly provisioned catalogue, without a fabricated
default. `ProductCodeCounter` is keyed by prefix so groups sharing a prefix also share
the sequence. Allocation stages counter changes and skips the current/retired code
namespace; the future atomic writer must retry the entire command on a sequence,
code or terminal-key race. Allocation alone never saves or returns an HTTP result.

`ProductReader` composes SQL reads with fresh global authorization before and after
the query. `ProductReadStore` applies all list filters and deterministic keyset ordering;
an EXISTS alias search avoids duplicates. Unavailable completeness evaluation remains
NotEvaluated. Code/name/updatedAtUtc continuation in both directions is verified by SQL
Server provider translation, which is not real SQL execution evidence.
`ProductCursorCodec` authenticates position, normalized query (including page size),
actor, origin and authority revision. The host must supply signing material and a
technical lifetime. No key is committed, generated as a production default or registered
in the host. Reference labels outside the available code-group catalogue remain null.

`ProductRegistryReferenceCatalog` (formerly `ProductCodeOnlyReferenceCatalog`) validates the actual SQL code group for the minimum
Draft. Missing optional class/family/unit/template/tracking values remain permitted;
supplied references without an accepted catalogue adapter fail validation. The read
options endpoint explicitly lists all five catalogues as unavailable, rather than
claiming that they are valid empty catalogues. This does not complete the separate
selected-family/unit/template sub-slice. No default group or fake reference is seeded.

## Draft transaction participant (source; schema/SQL admission still pending)

`ProductService` implements the existing application interface. It delegates reads
to `ProductReader`; writes use `ProductCommandGateway` and the host implementation
of `IProductDraftCommandRunner.RunAsync(ProductPreparedCommand, CancellationToken)`.
Prepared replays also reach the host for fresh authority and original-correlation
metadata. There is no permissive/default runner or host registration in this module.

`ProductDraftParticipant.EnlistAsync(DbConnection, DbTransaction,
GroupSharedMasterCommandContext, CancellationToken, TimeProvider? = null)` borrows the
owner's already-open handles. It rejects a foreign transaction/closed connection and
creates only a fresh Product context. `ExecuteAsync(ProductCommandIntent, CT)` consumes
the frozen envelope, validates catalogue/version/lifecycle, stages exactly one Product
change and flushes that context. Create also stages exactly one code registration and
prefix counter; edit cannot change the catalogue/counter/code tables. A participant
executes once; every retry needs a new participant/context. Ordinary SaveChanges stays
closed, including all public overloads. Disposal never owns commit, rollback or close.

`ProductDraftWriteResult` contains Response, StatusCode, ResponseJson, ProductId,
VersionBefore/After, BeforeJson/AfterJson, Reason and EventType. Create returns201 and
`product.draft.created.v1` with the system action label `Ürün taslağı oluşturma`;
edit returns200 and `product.draft.basic-edited.v1` with the normalized submitted reason.
The host supplies canonical source/actor/origin/correlation/causation/AI metadata.
No audit or terminal table is mapped or written by Product.

The returned participant result is **uncommitted**. The accepted shared host must
flush canonical audit and the matching global terminal before its sole commit;
any exception rolls back the entire attempt. Product-row concurrency becomes409
version_conflict; counter concurrency and unique-key races remain whole-attempt
host retries, with a fresh resolver after rollback. Borrowed SQL handles alone are
not evidence of audit/idempotency atomicity. Public persistence and real SQL execution
remain closed until the #104 source/schema gate and shared implementation are accepted.

## Sales eligibility runtime (operational selection)

`ProductSalesEligibilityService` implements `IProductSalesEligibilityV1` (#255 port) for an
operational Sales selection. It is not the global master read and borrows no global Product
grant. K-1(a) (Sinan's decision, Business #66 5719251344): it requires an authenticated actor
with access to the server-resolved company AND the narrow `product.operational-selection.read`
permission for that same company, measured through the central fresh-authority port
`IErpAuthorityRevalidationService` (#276) for the freshly read company and never from request
data. The consuming module's own selector permission is still
required on its side (Sales keeps a default-deny binding).

What each of those three means in one request, measured rather than assumed:

- **Company and actor are live.** They are re-read on every fenced revalidation, so a change
  mid-flight turns the result in hand into 403.
- **The permission is measured again at every fence.** The service asks the central
  revalidation port (#276), which re-reads the stored authority and replaces the request's
  cached answer. A grant revoked by another request while this one is in flight is therefore
  seen at the next fence and turns the result in hand into 403; it cannot come back later in the
  same request. This closes the per-request limit measured in #265 5719822744. The price is one
  authority read per fence (five for a full evaluation). The answer is used as the cached path
  uses it (`PermissionScope.IsGranted`); this service decides no scope semantics. A grant added
  mid-request is seen the same way; it opens nothing the stored authority does not say.
- **The guarantee is per awaited read.** A read's result, success or failure, is released only
  after the check at that point. Values derived locally afterwards — preconditions, the
  order-unit comparison, the restore integrity fault, the final snapshot — are returned
  without a further check; the window after the last fence cannot be closed here.

The narrow name is declared in `ProductPermissionManifestV1` and registered centrally in
`ErpPermissions` (#277) — registered, not granted: no seeded role or assignment carries it. This
slice does not touch `ErpPermissions`, the Identity seed, the shell capability manifest, DI/host
wiring or OpenAPI. Granting it is a human's step; until then every caller is denied — the
decision's default-closed rule, not an implicit grant.

Order and outcomes:

| Step | Outcome |
|---|---|
| Scope missing/foreign | `ProductOperationException` 403 `product_access_denied`, before any read |
| Narrow selection permission missing for the server company | `ProductOperationException` 403 `product_access_denied`, before any read; same code, no separate signal |
| Company or actor changed during any read | `ProductOperationException` 403 `product_access_denied`, replacing that read's result or failure |
| Permission revoked while the request is in flight | `ProductOperationException` 403 `product_access_denied` at the next fence, replacing the result or failure in hand (re-measured through #276's port) |
| Null selection from a caller without the permission | `ProductOperationException` 403 `product_access_denied`: the gate runs before the argument is looked at |
| Stored record cannot be restored | `InvalidOperationException` |
| Product missing / empty id | error `productId invalid_reference` |
| Draft or Inactive, unknown/false sellable, stale version, missing stock/sales unit | `ProductSalesPreconditions` errors |
| Order unit is not one the card is sold in (see "Order units" below) | error `orderUnitId unsupported_order_unit` |
| Offered kilogram/piece order unit whose Settings profile is not usable on the date | error `orderUnitId invalid_reference` |
| Family-required rules | `IProductFamilyRequirementPolicyV1`. GDC band/coil (`ProductFamilyRequirementPolicyV2`, PRD-FAM-1) returns its field errors; a card with no family is `familyId required` and a card of a family no accepted rule set covers is `familyId family_rule_set_unavailable` (per card: a batch or list keeps the other cards' answers); no released definition at all is 503 `product_family_policy_unavailable`; a null answer or a malformed definition is 503 `product_family_policy_invalid` |
| Stock/sales unit profile inactive, not effective on the date, or stock not kilogram | error `references.units.stock` / `references.units.sales` `invalid_reference` |
| Settings provider failure | `SettingsPrerequisiteException` with the provider's code (`settings_access_denied`, `settings_provider_unavailable`, …); `settings_profile_invalid` only for malformed, foreign or self-contradictory profile data |
| All pass | `ProductSalesSnapshotV1` with the owner's exact profile ids/versions; the order unit is the asked one |

### Error channel

The channel is part of the port contract (`IProductSalesEligibilityV1` documents it and
`ProductSalesEligibilityServiceTests` pins it). A result with `Errors` is the owner's answer about
this selection; an exception is not.

Codes that arrive in `Errors` at this base:

| Field | Codes |
|---|---|
| `productId` | `invalid_reference`, `lifecycle_conflict`, `not_sellable` |
| `expectedProductVersion` | `version_conflict`, `invalid_version` |
| `references.units.stock`, `references.units.sales` | `invalid_reference` (binding missing, or the owner's profile cannot be used on `EffectiveOn`) |
| `orderUnitId` | `invalid_reference`, `unsupported_order_unit` |
| `references.attributes.{fieldId}` (GDC band/coil) | `required`, `family_invalid_value`, `family_precision_exceeded`, `family_not_controlled` |
| `references.units.stock`, `references.units.sales` (GDC band/coil) | `required`; `family_unit_path_mismatch` (sales only) |

- `version_conflict` and `lifecycle_conflict` arrive in `Errors`; neither is thrown, and
  Product.Domain's `ProductVersionConflictException` never crosses this read path.
- Several errors can arrive together and their order carries no precedence. The consumer maps
  them; Product does not publish a separate unit code.
- `SettingsPrerequisiteException` reaches the consumer unchanged, after the same company/actor
  fence as every other read: Product neither reinterprets nor renames a Settings code (including
  `settings_unit_profile_not_found`). A profile the owner does return but that cannot be used on
  `EffectiveOn` is an answer about this selection, so it is an error, not this exception.
- How a consumer turns these channels and codes into its own public answers is that consumer's
  contract, not Product's. For Sales it is defined in `src/backend/Modules/Sales/REFERENCE_READ_V1.md`
  (and `CONTRACT_V1.md`); this README does not restate it.
- `InvalidOperationException` (corrupt stored record) and `OperationCanceledException` are not
  owner outcomes; the platform handles them.

Fail-closed limits at this base, not policy choices:

- The first family's rules are accepted and implemented; its **data** is not there yet. See
  "GDC band/coil family policy" below: until the authorised family, template-field and
  dictionary source exists, the shipped definition source answers 503 ("veri eksik"), so an
  otherwise valid Active selection is still never usable. No other family is accepted, and
  nothing here infers one.
- **Order units (AG-020; KIM-D66).** `IProductSalesCandidatesV1` returns the card's default sales unit as the **first**
  entry of `OrderUnits`; a form preselects it. A stocked product then also offers the other one of kilogram and piece: the
  kilogram because it is the stock unit, the standard piece unit only while the card's own dimensions, kg/m table and
  conversion policy give its theoretical kg (`IProductPurchaseUnitConversionV1`). Without that source the piece is neither
  offered nor accepted. The sales eligibility port accepts exactly the offered units; a service card has only its sales unit.
  Metre is not offered.
- **Pieces by family (AG-020; KIM-D66, KIM-D93, KIM-D98, KIM-D128).** `ProductDimensionSectionKindsV1.TracksPieces` names the
  families counted in kilograms and pieces: tubes, box profiles, long products and welded mesh. The family of the card's
  dimension row decides, not the units chosen on the card. Cut sheet, coil and band stay on their earlier rule (the card names
  the piece unit); a card without a dimension row has no known family and also stays on it.
- Approval (Draft -> Active) exists since the activation slice below; until a person holds the
  global `Activate` grant, real rows stay Draft and are rejected with `lifecycle_conflict`.
- The runtime is not yet composed in the API host. Host wiring (DI, the reviewed-source
  fingerprint and its composition test) is the central writer's; the name is registered (#277)
  and a real grant is a human gate. Until then the Sales product
  read never reaches this runtime: with its default binding (no product selector permission) it
  answers 403 before looking for a runtime, and only once that permission is bound would a
  missing runtime answer 503 `product_provider_unavailable`. K-1(a) is not complete until the
  code, the independent reviews and CI are done; this slice is the Product-side part.

Candidate/offered-unit enumeration for a company user is not implemented: without an accepted
family policy its only honest answer would be 503.

## Stock eligibility runtime (T07, operational selection for a stock operation)

`ProductStockEligibilityService` implements `IProductStockEligibilityV1`, the owner's answer to "may this Product at this version be stocked on this date, and under which stock-unit profile?" It follows the sales port's pattern and channels. Only the stock rules are asked:

`IProductStockCandidatesV1` is the bounded selector source for the same operation. It searches only
Active stored cards, then releases only exact `IProductStockEligibilityV1` positives together with
the Settings-owned stock unit code/profile identity. It adds no commercial role, conversion,
availability, reservation or allocation rule; `SearchWindowFull` describes the examined stored
window rather than an exhaustive availability claim.

| Rule | Source | Answer |
|---|---|---|
| Only an Active card | DEC-PRD-010 ("a draft card cannot be used in a definitive transaction") | `productId` `lifecycle_conflict` |
| The expected version | port pattern | `expectedProductVersion` `version_conflict` / `invalid_version` |
| A stock unit binding exists, and its Settings profile is usable on the date **and kilogram** | DEC-PRD-007 ("the main stock quantity is kg") | `references.units.stock` `invalid_reference` |
| The card's family-required policy | as for sales: a card is a valid card of its family or not | the policy's own field errors; `503` while the family's data is missing |
| **No role** | no source ties stocking to Purchasable / Sellable / ProductionInput / ProductionOutput | nothing is invented; a card that is not sellable can still be stocked |

- **Not read.** The sales unit and the sales role are sales' questions; for stock they are neither checked nor read. A family whose accepted rules require a sales binding still refuses a card without one, through the family policy (the GDC band/coil rule does).
- **Authority.** The same narrow `product.operational-selection.read` permission, measured afresh through `IErpAuthorityRevalidationService` before anything is read and after every awaited read: four measurements for a full evaluation. The refusal is the one `product_access_denied` 403. Inventory's own permission is still required on Inventory's side.
- **Code.** The fence code is repeated from the sales runtime on purpose, so the reviewed sales runtime is not touched. Merging the two is a later refactor with its own review.
- **Not wired yet.** The host registration is a central step, together with C3. The port is **not registered** and no Inventory command calls it yet.
- **Tests.** `ProductStockEligibilityServiceTests` reuses the sales tests' synthetic world.

## Shell capabilities (the normal screens)

`ProductShellCapabilityProvider` publishes Product's four screens to the shell, so an actor holding the global Product authority reaches them in the normal runtime:

| Capability | Route | Screen | Granted by (global Product authority) |
|---|---|---|---|
| `product.items.list` | `/urun` | U-01 | `Read` |
| `product.items.detail` | `/urun/:productId` | U-01-360 | `Read` |
| `product.items.create` | `/urun/yeni` | U-02 | `DraftCreate` |
| `product.items.edit` | `/urun/:productId/duzenle` | U-02-EDIT | `DraftBasicEdit` |

- **No company permission and no new permission name.** The central registry accepts a Product capability only with its exact operation, owner `PRODUCT`, single-company context and no company permission. The shell grants it from the explicit global Product assignments, the same authority every Product API call already enforces.
- **Unconfigured means nothing is shown.** Without the Product runtime configuration there is no Product authority, so no screen is granted.
- **C-01 stays list-only.** The disposable C-01 browser stack replaces the providers and remains Counterparty list-only.
- **Evidence.** A registry test, a host test, the C-01 activation test and a real-SQL grant/revoke test through the real provider. The browser evidence comes with the U-02 suite (BROWSER-CI stage 2).

## GDC band/coil family policy (first accepted family)

Source: Business #265 5722701085 (Sinan Ö1/Ö2 of 2026-09-18, #66 5722637822). The rule set is
accepted; `ProductFamilyRequirementPolicyV2` encodes it exactly over the released family definition (PRD-FAM-1):

| Rule | Field | Answer when broken |
|---|---|---|
| Nominal thickness > 0 mm, at most 3 decimals | `references.attributes.{thickness field}` | missing/null → `required`; not a number or ≤ 0 → `family_invalid_value`; 4th decimal → `family_precision_exceeded` (refused, never rounded) |
| Nominal width > 0 mm, at most 3 decimals | `references.attributes.{width field}` | same |
| Controlled quality | `references.attributes.{quality field}` | missing/null → `required`; not an owner-listed reference → `family_not_controlled` |
| Controlled coating status; "kaplamasız" is a valid stated status, unknown/null is not | `references.attributes.{coating field}` | missing/null → `required`; not listed → `family_not_controlled` |
| kg→kg, no conversion: the sales unit is the stock unit | `references.units.stock`, `references.units.sales` | a missing binding → `required` (never a silent pass); different units → `family_unit_path_mismatch` on `references.units.sales` |

- Colour is meaningful only for a painted family; nothing is required of this one.
- Every broken rule is reported together; order carries no precedence.
- Draft/Inactive, the sellable role, the Settings profiles (stock must be kilogram) and the
  authority fences stay the eligibility read's: a positive answer needs all of them together.
- **The released family definition (PRD-FAM-1).** Families, the template version bound to them and
  the controlled dictionaries come from the Product-owned registry (`product.Families`,
  `product.Templates`, `product.TemplateFamilies`, `product.TemplateFields`,
  `product.DictionaryEntries`) through `IProductFamilyDefinitionSourceV2` /
  `SqlProductFamilyDefinitionSource`. The field keys and roles are data, not code: the rule set
  needs one required, unconditional field for each of thickness, width, quality and coating, and
  the coating dictionary states exactly one explicit "none" (Kaplamasız). Cins/Tür/Tip are fixed
  by the family (#66 5739827887), never typed on a card.
- **No release, no answer.** With an empty registry every evaluation is 503
  `product_family_policy_unavailable` (as the unavailable source it replaced), draft save refuses
  any family and template (`invalid_reference`), and reference options keep `families` and
  `templates` unavailable. Nothing is seeded; the first release is loaded only by the decided route
  (Business Q6) and every row carries its `SourceRef`. A release that IS loaded but malformed
  (`product_family_policy_invalid`) reads the same way on the draft and options paths (fail-closed), but
  the options read logs a warning with the code (#334 P3-1), so an operator fault does not look like "no
  release" until an eligibility call reveals it; a missing release is the normal state and is not logged.
- **Candidates.** A dictionary entry is Approved or Candidate. A candidate (a Göymen commercial code
  without an established meaning, or a web/standard suggestion) is held without an invented meaning
  or mass and never satisfies a controlled field: `family_value_candidate`. Only a field that takes
  candidates (the optional sub-quality) may hold one, and only under its own parent grade
  (`family_value_parent_mismatch`).
- **Applicability.** A designation applies with the zinc coating and a colour with the painted one;
  supplied elsewhere they are `family_field_not_applicable`. Whether a designation is required with
  zinc is open (not required). A non-role field may be released with an EMPTY dictionary while its
  values are undecided (Business 5740811346: colour applies with the painted coating, no colour value
  is activated): the release stays well formed, the field refuses every value
  (`family_not_controlled`), and when it is required its cards stay closed (`required`). A role
  field's dictionary still needs an approved entry.
- The card must be bound to its family's template version (`references.templateId` missing →
  `required`, another template or version → `family_template_mismatch`); an attribute the template
  does not have is `family_field_unknown`.
- A card with no family is the field error `familyId` `required`; a card of a family the release does not
  hold, or whose rule set the read does not accept, is `familyId` `family_rule_set_unavailable`. Never "no
  errors", but an answer about that card only: a stock-display, matcher, similarity, candidate or opening
  batch refuses (or skips) that card and keeps every other card's answer, instead of failing the whole
  response. No released definition at all is still 503 `product_family_policy_unavailable`. A malformed release (a family in no or two templates, a missing or optional role
  field, no or two explicit "none" values, a candidate "none", an unknown dictionary, a condition
  on an unknown or unapproved code, a parent code that does not exist, a non-positive mass,
  duplicate codes, blank sources) is 503 `product_family_policy_invalid` as a whole.
- **Draft save** checks only the template binding and the attribute keys, with the closed v1 draft
  codes (`invalid_reference`): a Draft may be incomplete or hold a candidate. The family policy's
  own codes (`ProductFamilyPolicyCodesV1`) answer when a card is judged for operational use; Sales
  maps them like any Product field error.
- A card names a released family or none: `FK_Products_Families_FamilyId` (no card held a family
  before the registry). The registry migration's Down refuses (51044) while any Product or registry
  row exists: forward fix.
- **Units (PRD-UNIT-1, U-08 minimal).** A global card's unit reference is the Settings unit
  IDENTITY: company-independent, "kg is kg in every company" (`SettingsUnitIdentitiesV1`), read through
  Settings' `ISettingsUnitIdentityCatalogV1`. At save, the stock unit must be the kilogram identity
  (Ö1 kg→kg) and the sales unit any known identity; the family policy keeps sales = stock. Only the
  stock and sales roles are open; purchase, price, production and package stay `invalid_reference`
  until their own decision. Whether a company may use the unit is its PROFILE, checked at eligibility
  (`ProductUnitProfileAdapter`), fail-closed: a well-formed profile that cannot be used on the date (inactive,
  outside its window, not kilogram for stock) is the field error `references.units.stock` /
  `references.units.sales` `invalid_reference`; a company WITHOUT such a profile gets the Settings answer
  passed through as a `SettingsPrerequisiteException`, never a field error — `settings_provider_unavailable`
  (no approved source for the company) or `settings_unit_profile_not_found` (a source without the unit) —
  and consumers map those themselves (#335 P3-1). No unit, conversion or factor is added; reference options list the identities (the code
  is shown, as the source has no display name). Without the Settings catalogue every unit is refused,
  as before.

```powershell
dotnet test tests/GoymenERP.Product.UnitTests/GoymenERP.Product.UnitTests.csproj --filter FullyQualifiedName~ProductSalesEligibilityServiceTests
```

**Sales unit default on the new-card form (AG-020, KIM-D94).** The form offers kg as the sales unit; it is a proposal the user can
change and stores nothing by itself. Release condition: this default (commit `b4766065`) goes live only in the same train as the
sales, dispatch and return change that carries both quantities (kg and pieces). Pieces are never derived from kg: 100 kg /
10 pieces less 61 kg / 6 pieces leaves 39 kg / 4 pieces because both numbers were entered.

## Card approval (Draft -> Active, DEC-PRD-010)

Card: #66 5735046942, approved by the coordinator. DEC-PRD-010 (KİLİTLİ): a Draft card is not used in a
firm transaction; "Stok/planlama rolü onaylayabilir; yetki ayarlanabilir."

| Rule | Where |
|---|---|
| Only Draft becomes Active, at the version the approver read; one version up; every card value kept | `Product.Activate`, `ProductRow.ApplyActivation` |
| A stale version is `409 version_conflict`; a card that is not a Draft is `409 lifecycle_conflict`; an unknown card `404`; an Active card is not edited as a draft (`409 lifecycle_conflict`) | `ProductDraftOperation` |
| Only the accepted `Sac -> Sıcak Haddelenmiş -> Kesilmiş Sac/Levha` family must satisfy its released required-reference policy before activation; missing fields are structured `422 validation_failed`. The expected version is checked first, so a stale caller still receives `409` without learning current field completeness. | `ProductDraftOperation`, `ProductActivationValidationException` |
| Authority is the global Product operation `Activate`, measured fresh on every attempt and again before commit (a revocation in flight is `403`, nothing written); no company permission | `ProductCommandGateway`, the host runner |
| `POST /api/v1/products/{id}/activation` with `{expectedVersion}` and `Idempotency-Key`: the same key and request replays the stored `200` with `Idempotency-Replayed` and the first correlation; another request under the key is `409 idempotency_conflict`; two racing callers of one key leave one transition, the loser replays it | the shared command boundary (`product.card.activate.v1`) |
| One canonical audit event `product.card.activated.v1`, before/after card, in the same transaction | the host's audit session |

- **Family before activation in stockable groups.** SINAN-CEVAP 2026-12-09 (#1189, "Aile gelmeden aktif olmasın";
  KIM-D108, DEC-PRD-010): a card of SAC, BRP, INS or HAD with no family is created and imported as a draft, but its
  activation is 422 `validation_failed` with `familyId` `product_family_required_for_activation`; it waits as a draft
  until its family is assigned. HRD and HZM are not covered by the decision and keep the old semantics. The same 422
  answers a reactivation (Inactive -> Active) of such a family-less card, and nothing is written (SINAN-CEVAP 2026-12-09,
  #1189 7560369948).
- **Service cards (HZM).** SINAN-CEVAP 2026-12-09 (#1189 7560369948; KIM-D67, KIM-D108, KIM-D125): an HZM card has no
  stock unit and no family (`ProductServiceCodeGroupV1`). A draft naming a stock unit or a family is refused on that
  field (`invalid_reference`); its sales and purchase units must be among kg, sefer, saat and adet
  (`ProductServiceTradeUnitsV1`; SINAN-CEVAP 7568477609 "Hizmette de kg olsun": ton is used on no card, e.g. contract painting
  is entered in kg). The sales eligibility does not ask the family policy for such a card, reads only its sales unit profile
  and returns `ProductSalesSnapshotV1.StockUnit = null`. All four units carry an approved Settings profile in GDC, GSP and GIN
  (saat with two decimals); ton has none. The purchase eligibility answers such a card the same way (no family policy, purchase
  unit among the four, `ProductPurchaseSnapshotV1.IsService`) and the unordered acceptance surface refuses it (B2c-2).
- **HZM cards stored before #1279.** An HZM card stored earlier with a stock unit or a family is refused by the sales and the
  purchase eligibility on that field (`references.units.stock` / `familyId` `invalid_reference`), never silently ignored; it is
  usable again once the stock unit and family are removed by a card revision.
- **Ton outside HZM.** Ton has no company profile (SINAN-CEVAP 7568477609), so no stockable card reaches base-unit stock in ton
  and the purchase unit conversion answers no ton factor, exactly as before #1279; stockable cards keep kg as stock and
  purchase unit.
- **No general completeness precondition.** Family-less cards outside those groups and the four released coil/slit
  families keep DEC-PRD-010 activation semantics. PRODUCT-TECH-FAMILY-02 adds only the exact cut-sheet/plate exception above;
  other eligibility reads (sales/stock) still judge the whole card at the moment of use.
- **Not here:** maker != checker (not in the sources), Excel import, deactivation (Active -> Inactive),
  bulk approval, the UI and its shell control (the registry's global-Product table and control rule are
  central; they come with the U-01-360 control slice), the role mapping and any grant (a human decision).
- **ADR-011 §7 terminal replay** of a refusal (stale version, not found) is not stored by the shared
  Product command boundary: only a success is a terminal there, as for the draft writes. A retried refusal
  is computed again (and still refused). This slice does not change the shared boundary.

**Central (CARİ), before this compiles:** `GroupSharedMasterOperation.Activate` (BuildingBlocks); Identity
`ProductMasterOperation.Activate = 4`, the `CK_ProductMasterAssignments_Operation` migration and the explicit
mapping in `SqlProductMasterAuthorizationService` (its allowlist admits `Activate` and its default branch
becomes an explicit case — today `_ => DraftBasicEdit` would read an Activate check as a DraftBasicEdit grant);
`UnconfiguredProductService.ActivateAsync` in `ProductRuntimeExtensions`; guard pins; the relational
verifier's five `ProductActivationSqlServerRelationalAcceptanceTests` names; OpenAPI (`ActivateProductV1`).

## Card deactivation and reactivation (Active <-> Inactive)

Sources: DEC-CAR-003 (KILITLI: a used card/product is never deleted, it is taken out of use), PRD-SCOPE-001
(#98) and section 7.9 of the group-shared master draft (a global Inactive closes new order, purchase, stock and
production use in both companies; historical records stay visible), PRD-PERM-001 (#99, option A: the pilot
activate/deactivate/reactivate moves are SYSTEM_ADMINISTRATOR-bounded explicit global grants; a generic
maker-checker is not an MVP prerequisite), AT-007 / AT-013 (deactivation keeps history; an inactive master is
not picked for a new transaction but stays visible on old ones).

| Rule | Where |
|---|---|
| Only Active becomes Inactive and only Inactive becomes Active, at the version the actor read; one version up; every card value kept; never to or from Draft | `Product.Deactivate` / `Product.Reactivate`, `ProductRow.ApplyLifecycleChange` |
| Body `{expectedVersion, reason}` (unknown members refused); the reason is trimmed, 1..1000, no control characters, and normalised BEFORE hashing, so surrounding blanks are one logical command | `ChangeProductLifecycleRequest`, `ProductCommandIntent.Deactivate` / `Reactivate` |
| Each move is its OWN global operation (`Deactivate` = 5, `Reactivate` = 6), measured fresh and again before commit; no other grant (not even `Activate`) opens it, and neither opens the other | `ProductCommandGateway`, the host runner, Identity's explicit arms |
| Same key + same request replays the stored 200 (`Idempotency-Replayed`, first correlation); another request under the key is `409 idempotency_conflict`; the same key from another origin company is a conflict too | the shared command boundary (`product.card.deactivate.v1` / `product.card.reactivate.v1`) |
| The wrong source state is `409 lifecycle_conflict`, a stale version `409 version_conflict`, an unknown card `404` | `ProductDraftOperation` |
| One canonical audit event (`product.card.deactivated.v1` / `product.card.reactivated.v1`), before/after card, the actor's reason and the request's SourceChannel (Web), in the same transaction | the host's audit session |
| The history shows the move with its reason and time (`Deactivate` / `Reactivate`); an event whose snapshots do not show that exact move is an integrity fault | `ProductHistoryProjector` |

- **What an Inactive card means downstream.** Nothing new is built for it: every operational read already
  admits only Active (`ProductSalesPreconditions`, `ProductStockPreconditions`, `ProductPurchasePreconditions`,
  hence the Manufacturing technical snapshot; the sales/stock/purchase candidate readers search only Active
  cards), and the move raises the version, so a selection held at the old version is `version_conflict`.
  Existing orders, stock and snapshots keep their copied values; the card itself stays readable (card, list
  with `lifecycle=Inactive`, history).
- **Shell.** Provider 1.2 adds the U-01-360 child controls `product.items.deactivate` / `product.items.reactivate`
  (operations `Deactivate` / `Reactivate`) beside `product.items.activate`.
- **Not here / open.** Who made the move is not shown (the history carries no actor, #181 section 5.4; an
  Identity display source is a separate decision). A second approver (maker != checker) for deactivation is
  not in the sources and is not invented: the move is fail-closed behind its own explicit grant, and nobody
  holds it outside disposable test databases. The exact treatment of in-flight documents (a draft order line
  already holding the product) is the draft's open item 11: they are refused at their next Product check and
  no cascade is run. No bulk deactivation; no grant.

**Central (coordinator), before this runs on the host:** shell authority re-pins for Product 1.2, OpenAPI
`DeactivateProductV1` / `ReactivateProductV1`, the architecture guard pins (the two new migrations with raw
SQL, `ProductRuntimeExtensions.cs`, `GroupSharedCommandDbContext.cs`, `tools/relational_inventory/product.txt`)
and the four new `ProductDeactivationSqlServerRelationalAcceptanceTests` names in the relational inventory.

## Duplicate warning (spec §10.2 / §15, first release)

Sources: spec PRODUCT-U01-U02-JIT-001 §7 (code/alias collision; DB uniqueness settles the minting race), §10.2
("Code/alias exact collision hard block'tur. Name/technical similarity yalnız warning/compare üretir; kendi başına
kaydı birleştirmez veya engellemez."), §15 ("duplicate candidate read-only preview"), DEC-PRD-010 (a Draft is not
used in a firm transaction; approval is its own step) and this README ("Same name is not a duplicate hard block").
DEC-PRD-010's "mükerrer kontrol" step belongs to the Excel import (AT-019/AT-020), which is not built here.

| Rule | Where |
|---|---|
| **Hard block = code/alias.** The code is server-minted; a second holder of a code is refused by the unique keys of `product.Products.Code` and `product.CodeRegistrations` (SQL 2601/2627), the same keys that settle concurrent minting. No check-then-insert. | `ProductDbContext`, `ProductDuplicateCandidatesSqlServerRelationalAcceptanceTests` |
| **Warning = exact name** (`exactName`): cards whose name equals the given one after the write path's trim (`Product.NormalizeName`), compared as `Name = @name` under the column's own `Turkish_100_CI_AS` (Turkish case-insensitive: İ=i, I=ı; accent-sensitive), every lifecycle, the card being edited/approved excluded, code order, at most 20 (`hasMore` says there are more). No LIKE, score, token or threshold. | `ProductDuplicateRules`, `ProductReadStore.BuildExactNameQuery`, `ProductReader.GetDuplicateCandidatesAsync` |
| Authority: the global Product `Read` (PRD-PERM-001), measured before the name is even validated (no 400 oracle) and again before the answer is released; `private, no-store`; nothing is written. | `ProductReader`, `ProductEndpoints` |
| The warning never blocks a create, an edit or an approval; the server applies no duplicate precondition to any command. | `ProductDraftOperation` (unchanged) |
| UI: the saved-Draft screen, the Draft card (fresh on every open) and the edit page (after the name field is left) list the other cards with links. The approval re-reads the warning before a NEW attempt: if it names other cards than those on screen, nothing is sent and the fresh list is shown; the next press approves. A failed re-read blocks nothing. A same-key retry skips the re-read. | `DuplicateCandidates.tsx`, `duplicateQuery.ts`, `ProductDetailPage.tsx` |

**Open (NEEDS-SINAN, not guessed):** which technical attributes define "the same product" (defining-attribute
duplicate) and any similarity rule/threshold (§10.2 technical similarity, AI candidates §12); whether approving
a card that has exact-name candidates must require an explicit, recorded acknowledgement (today: shown, re-read,
never blocking; the "changed list needs a second press" step is a reversible UX choice, not a policy); whether
a manual-code/alias command (admin exception, §7) gets its own collision preview.

**Central (coordinator), before this runs on the host:** OpenAPI `GetProductDuplicateCandidatesV1` + schema
`ProductDuplicateCandidates` (regenerated artifact, additive only), its `OpenApiContractGenerationTests.Product`
expectation, the `ProductRuntimeExtensions.cs` guard re-pin (the unconfigured service gains the member, which
throws like its siblings; no new database capability, MigrateAsync stays 2) and the five new
`ProductDuplicateCandidatesSqlServerRelationalAcceptanceTests` names in `tools/relational_inventory/product.txt`.
No permission, shell capability, migration or grant changes.

## Price lists (AT-018; the reference for AT-021)

Sources: user decision 2026-09-30 ("the Product module owns price lists, versioned and validity-dated; on a sales
order line the list price is shown as a REFERENCE and is the default until changed"), DEC-PRD-011 (KİLİTLİ: prices by
company / product-cari group / cari; unit, currency, date, quantity tier, discount, floor and margin policy), master
§7.4 "Fiyatlar" and §10.2 (list price, ordered adjustments and net shown apart), §27 U-05 "Fiyatlar — Liste, sürüm ve
geçerlilik", AT-018 ("Fiyat sürümü para, birim, KDV, kanal ve geçerlilik bağlamını korur").

| Concern | Rule |
|---|---|
| Owner and scope | Product, **on the shared product card** (SAT-D149, EK20: one value for every company, entered once): `product.ProductCardItemTypes` (keyed by the product, `[ItemType] IN ('Steel','Scrap','Service')`, version, update facts and `UpdatedInCompanyId` — the company the last change was made in), mapped in `ProductPriceListDbContext` with its own write guard (no delete, written only from a resolved company naming it as the acting company, only the type and update facts move). No rate and no code is stored on the product. |
| Model | A list (name unique per company under `Turkish_100_CI_AS`, currency, channel, VAT basis) with numbered **versions** (validFrom, optional validThrough, Draft → Published) and per-version **lines** (product, price unit, unit price, optional floor). `PriceList` (Product.Domain) is the single authority. |
| Context (AT-018) | Currency (ISO 4217 text, matched exactly at use, never converted), channel, VAT basis, validity and the price unit are stored on the list/version/line and returned with every reference. |
| Validity | A published version applies from its start until the next published version starts, or its own end, whichever first; published starts strictly increase (also `UX_PriceListVersions_PublishedValidFrom`); a gap answers no price — nothing falls back to an older version. Derived display status: Taslak / Planlı / Geçerli / Geçmiş. |
| Draft / publish | One draft per list (`UX_PriceListVersions_OneDraft`); only a draft is revised (its lines replaced as a whole: kept line ids update in place, dropped ones are deleted — the only delete the write guard admits, and only for a draft version). The exact version persistently records every creator/editor actor; none of those actors may publish that version, so another currently-authorized actor must publish. Publishing also needs ≥ 1 line and a start not before the publishing (UTC) date; a published version and its lines never change; a change is a new version opened from the latest published prices. |
| Product checks | Every line's product must be an **Active, sellable** card priced in its own **stock or sales** unit (the card's `ReferencesJson`), checked on every draft save and again at publication; the lines' foreign key to `product.Products`. |
| Money | Exact decimal text on the wire (≤ 15 integer, ≤ 4 decimals, never rounded, never a JS number); `decimal(19,4)`; price > 0; floor ≤ price (also `CK_PriceListLines_Price`). |
| Authority | `product.price-lists.read`, `product.price-lists.write` (create, draft revision, new version, product options) and `product.price-lists.publish` — each its own company-wide name, measured fresh before anything is read and again right before the single save (none after the commit); unregistered → 503, denied → 403. Registered and granted by the central/human steps. |
| Idempotency / audit | ADR-011: `product.price-list.create.v1` / `revise-draft.v1` / `start-version.v1` / `publish.v1`, attempt key (company, command, SHA-256 of the key) under a binary collation; same key + content + actor → the stored list (`isReplay`, `Idempotency-Replayed`); another content or actor → 409 `idempotency_conflict`; a stale version (`version_conflict`) or wrong version state (`product_price_list_state_conflict`) is the key's recorded terminal answer. One canonical audit event per command (`product.price-list.created.v1`, `…draft-revised.v1`, `…version-started.v1`, `…version-published.v1`) with before/after in the same save. |
| Routes | `GET/POST /api/v1/price-lists`, `GET /api/v1/price-lists/{id}`, `POST …/{id}/draft-revision`, `POST …/{id}/versions`, `POST …/{id}/publication`, `GET /api/v1/price-lists/product-options?q=` (`ProductPriceListEndpoints`). |
| Sales reference | `IProductPriceReferenceReaderV1` / `IProductQuantityPriceReferenceReaderV1` (Product.Application, unchanged signatures): the context company's **company-wide** Sales-channel prices for a product in given units, currency and date — `SearchAsync` (every company list that prices it) and `GetAsync` (exactly the list/version a line names, still pricing that date). A customer-specific list is never answered by V1. The port carries no authority; Sales fences its own price name. |
| Scope (MOD-02, SAT-D9) | Every list has a scope fixed at creation: `Company` (no target; every list stored before MOD-02) or `Customer` (the Cari party AND its company account in this company — DEC-CAR-002). `POST /api/v1/price-lists` takes an optional `scope {kind, partyId, companyAccountId}` (omitted → `Company`, and the idempotency hash of a company request is unchanged); a `Customer` scope is checked with the Cari owner through `IProductPriceListCustomerPortV1` (host adapter `CounterpartyProductPriceListCustomerPortV1` over the authorized Counterparty party read): unknown party/account → 422 `customer_invalid`, inactive → 422 `customer_not_active`, owner refuses the read → 403, no port/owner failure → 503 `product_price_list_customer_provider_unavailable`. `CustomerGroup` waits for the group field of the Cari card, owned by Counterparty (SAT-D57), and is refused (422 `price_list_scope_unavailable`); there is **no `Agreement` list scope** — the agreement price lives on the Sales contract record (SAT-D58, SAT-D28), so `kind: "Agreement"` is an unknown kind (400). Held by `CK_PriceLists_Scope`; the write guard keeps the scope immutable. Views carry `scope`. |
| Tier chain (MOD-02, SAT-D9/D10) | `IProductQuantityPriceReferenceReaderV2.ResolveAsync` (`PriceTierChain`, Product.Domain): agreement > customer-specific > customer group > company for one line (product, exact price unit, quantity, currency, business date, optional customer). The first tier with an answer wins; several lists in that tier are `Ambiguous` (candidates returned, none picked — the person chooses, SAT-D59); no tier → `NoPrice` (no zero, no default, no older version). The agreement tier (`agreement_sales_contract_missing`: owner = Sales contract record, SAT-D58) and the customer-group tier (`customer_group_cari_field_missing`: owner = Counterparty's Cari card field, SAT-D57) are reported `Unavailable` and the chain goes on. No tier → a manual price is allowed and the line goes to approval under SAT-D43 (SAT-D60; Sales). Another customer's list never answers. The answer carries the outcome, matched tier, reference (list id, version id/no, validity), candidates, every tier's status/reason, the evaluated business date and its time zone, and the package-standard snapshot (`Unavailable`: no package-standard master exists — nothing invented). |
| Business day (SAT-D10) | `PriceListBusinessDay` (Europe/Istanbul, IANA zone from the host; no UTC fallback): "today" for publication (no backdating) and for the derived status / active version is the Istanbul date of the instant; storage stays UTC. Replaces ASSUMPTION-PRL-6. |
| Rollback | Migration `20260930113416_AddProductPriceLists`; `Down` refuses with `THROW 51063` while any list or attempt exists (forward fix). Migration `20261027123034_AddPriceListScope` (existing lists become `Company` via the column default): `Down` refuses with `THROW 51072` while any customer-specific list exists (dropping the columns would turn it into a company-wide price — forward fix); with company lists only it rolls back freely. |
| Screens | U-05 `/fiyat-listeleri` (list), `/fiyat-listeleri/yeni` (create), `/fiyat-listeleri/:priceListId` (versions, draft edit, publish, new version) — `src/product/priceLists/**`, capability ids `price-lists.list/create/detail/edit/publish` (not `product.*`: the shell registry reserves that prefix for the global Product master). |
| Evidence | Unit: `PriceListDomainTests`, `ProductPriceListPersistenceTests` (model, guard, snapshot = model, rollback refusal, fences before any read, MOD-02 scope refusals), `PriceTierChainTests` (MOD-02: tier precedence, another customer, ambiguity, no price, inactive lists, company isolation, Istanbul boundaries around midnight UTC). Real SQL: `ProductPriceListSqlServerRelationalAcceptanceTests` (+ `.TierChain.cs`: customer list wins for its customer only, V1 stays company-wide, CK + 51072 rollback refusal, the Cari answer gate). Host: `ProductPriceListHostCompositionTests` (V2 + customer port composition, adapter). Frontend: `PriceLists.test.tsx`. |

**Assumptions (fail-closed minimal choices; reversible, listed for decision):**

- ASSUMPTION-PRL-1 channel: only `Sales`; purchase/common channel lists are refused (`CK_PriceLists_Channel`).
- ASSUMPTION-PRL-2 VAT: prices are stored **KDV hariç** only; no VAT rate is stored or applied.
- ASSUMPTION-PRL-3 currency: one ISO code per list, format-checked only; used only for an order in the same currency; no conversion.
- ~~ASSUMPTION-PRL-4~~ scope: **superseded by SAT-D9** (2026-10-25): the tier chain picks the list automatically (MOD-02 above). Several lists of one tier: the person chooses (SAT-D59, `Ambiguous`). Waiting on their owners: the Cari card group field (SAT-D57) and the Sales contract record (SAT-D58). Still open: product-group scope.
- ASSUMPTION-PRL-5 floor: an optional per-line floor price; Sales refuses a net price below it (no approver is decided, so it is not routed to an approval).
- ~~ASSUMPTION-PRL-6~~ dates: **superseded by SAT-D10**: "today" is the Europe/Istanbul business day; publication cannot backdate a start.
- ASSUMPTION-PRL-7 no margin policy, no bulk update/simulation (U-06), no Excel import (AT-019/020). Quantity tiers are
  lower-inclusive / upper-exclusive; overlap is rejected and a gap has no automatic fallback.

**Open decisions (NEEDS-SINAN):** purchase/common channels and VAT-inclusive lists; who approves a price below the floor (and whether a floor is per role/date, master §7.4) — AT-021's "doğru
onay"; margin policy; the company time zone
for "today" is decided (SAT-D10); whether an Inactive card's published price stays visible as a reference; the package-standard
master (U-07) the tier chain's snapshot waits for.

Sinan'ın 2 Ekim 2026 tarihli kesin kararı: aynı fiyat sürümünü oluşturan **veya değiştiren** aktörlerden hiçbiri o
sürümü yayımlayamaz; başka bir `product.price-lists.publish` yetkili aktör yayımlar. Bu ayrım yeni rol ya da grant
üretmez; sürümün `PreparerActorIdsJson` geçmişi, fresh authority/company/version ve ADR-011 replay sınırlarıyla uygulanır.

**Central (coordinator), before this runs on the host:** see `AT-018-central-delta.patch` in the delivery notes — the
three `ErpPermissions` names; `AddProductPriceLists` + `InitializeProductPriceListsAsync` (after the Product runtime) +
`MapProductPriceListEndpoints` in `Program.cs`; the price-list shell provider and its authority re-pin; OpenAPI (+7
operations); the tenant-bypass guard pins (the new DbContext and the AuditEvent context inventory, the store's SqlClient use, the
registration's MigrateAsync branch, the migration's reviewed `Sql`); `MODULE_DEPENDENCY_ALLOWLIST.json`
(Product.Infrastructure → Audit.Infrastructure, ADR-009); the three relational-inventory names.

## Product item type (MOD-03, EK19 SAT-D134; EK20 SAT-D149)

Source: `docs/decisions/SINAN_KARARLARI_2026-10-31_SATIS_EK19.md` (SAT-D134: the product card holds NO tax class and NO tax
exception, only an ITEM TYPE — demir / hurda / hizmet; the tax is the Settings default for that type, SAT-D139, changeable on
the order line, SAT-D93). It replaces the EK12 classification (`ProductTaxClassifications`, `product.tax-classification.manage`),
which never reached main and is removed.

| Concern | Rule |
|---|---|
| Owner and scope | Product, **company-scoped** (like the price lists, in `ProductPriceListDbContext`; EK19 open item: company vs. the global card was not asked — kept here, reversible): `product.ProductItemTypes` (company, product, `ItemType` `[ItemType] IN ('Steel','Scrap','Service')`, version, update facts). No rate and no code is stored on the product. |
| Authority | ONE name, `product.item-type.manage` (`ProductItemTypePermissionsV1.Manage` = `ErpPermissions.ProductItemTypeManage`): company-wide, not Critical, granted to NO role here (SAT-D145 names Müdür and Admin; the grant is a separate PR, a human gate). SAT-D149: a holder in ANY company changes the shared value. Measured fresh first and before the answer / save. |
| Command | `PUT /api/v1/product-item-types/{productId}` `{expectedVersion ("0" = none), itemType, reason}`: Idempotency-Key (own `ProductItemTypeAttempts`, SHA-256 key under a binary collation; same key + body replays, another body 409), stale version 409, unknown card code-less 404, unknown type 400; ONE audit event `product.item-type.changed.v1` in the ACTING company (before/after images carry `updatedInCompanyId`, the after-image `actingCompanyId`) with the whole reason; a no-op writes none. `GET` answers the shared item type (version "0" and null while none) with `updatedInCompanyId`. The command answers stay company-scoped. |
| Read port | `IProductItemTypeReaderV1` (access only, no permission; never throws for a missing card or item type) — consumed by the host's `SettingsProductItemTypeHost` for the Settings line tax port (`ISettingsLineTaxResolverV1.ResolveAsync`). |
| Screen | The product card shows the item type, says it is shared by every company (and when the last change was made in another one) and changes it (`ProductItemTypePanel`); without the permission the server answers 403 and the panel is hidden. |
| Rollback | Migration `20261031195253_AddProductItemTypes` (`dotnet ef`): `Down` refuses with `THROW 51132` while any item type or command answer exists (forward fix). Forward-fix migration `20261101144030_MoveProductItemTypesToProductCard` (`dotnet ef`, SAT-D149): `Up` refuses with `THROW 51151` when one product has different item types in different companies (it never chooses), otherwise moves the agreed value (version 1, the latest change's actor/time/company) and drops `product.ProductItemTypes`; `Down` refuses with `THROW 51152` while any shared item type exists, and on an empty store restores the empty company-scoped table. |

Not here: who besides `product.item-type.manage` holders reads the item type (EK20 open item); choosing the order's buyer situation (SAT-D140, Sales follow-up).

## Product dimensions (BS-9, U-08 input)

Source: `docs/decisions/SINAN_KARARLARI_2026-11-11*.md` BS-9/BS-17 and `SINAN_KARARLARI_2026-11-12_URUN_EK1.md` URN-D7..D9;
candidate measures in `docs/delivery/URUN_BIRIM_CEVRIM_KATSAYI_ADAYLARI_v1.md`. A separate "Ebat/kalınlık" tab on the product
card holds the section measures that the U-08 unit conversion reads. A product without a row has "kaynak yok" (no estimate).
The density is the company Settings value (not stored on the card); galvanizing is not counted.

| Concern | Rule |
|---|---|
| Owner and scope | Product, ONE row on the **shared** card keyed by `ProductId` (the SAT-D149 item-type pattern), in `ProductPriceListDbContext`: `product.ProductCardDimensions` (`SectionKind` `IN ('Sheet','Coil','RoundTube','Profile')`, millimetre measures `decimal(18,3)`, `KgPerMetre` `decimal(18,6)`, version, update facts with `UpdatedInCompanyId`); command answers in the company-scoped `product.ProductDimensionAttempts`. Written only through `ProductDimensionService` (DbContext write guard). |
| Shape | Sheet: thickness, width, length. Coil: thickness, width. RoundTube: outer diameter, wall (2·wall ≤ OD), optional kg/m (table value). Profile: width, height, wall (2·wall ≤ width and ≤ height), kg/m required. Every other measure is null; every measure is > 0. Checked by `ProductDimensionShape` and the database check `CK_ProductCardDimensions_Shape`. URN-D8: inputs are never rounded — a value with more decimals than its column holds is refused (`product_dimension_measure_invalid`). |
| Authority | ONE name, `product.dimension.manage` (`ProductDimensionPermissionsV1.Manage` = `ErpPermissions.ProductDimensionManage`): company-wide, not Critical, granted to NO role here (the grant is a human gate). A holder in ANY company changes the shared value. Measured fresh first and before the answer / save. |
| Command | `PUT /api/v1/product-dimensions/{productId}` `{expectedVersion ("0" = none), sectionKind, thicknessMm, widthMm, lengthMm, heightMm, outerDiameterMm, wallThicknessMm, kgPerMetre, reason}`: Idempotency-Key (own attempts, same key + body replays, another body 409), stale version 409, unknown card code-less 404, shape/precision 400; ONE audit event `product.dimension.changed.v1` in the ACTING company with the whole reason; a no-op writes none. `GET` answers the shared row (version "0" and nulls while none) with `updatedInCompanyId`. |
| Read port | `IProductDimensionReaderV1` (access only, no permission; never throws for a missing card or row) — for the U-08 conversion consumer (STK-S11). The calculator itself is unchanged here. |
| Screen | `ProductDimensionPanel` on the product card: shows the measures or "girilmemiş (kaynak yok)", says the row is shared (and when the last change was made in another company), changes it with an explicit kind; without the permission the server answers 403 and the panel is hidden. |
| Rollback | Migration `20261114194618_AddProductCardDimensions` (`dotnet ef`): `Down` refuses with `THROW 51290` while any dimension row or command answer exists (forward fix); an empty store rolls back freely. |

Not here: who besides `product.dimension.manage` holders reads the measures; whether the shared (not per-company) row and the
per-kind required measures are final (NEEDS-SINAN); overlap with flat-family template fields.

### Section kinds and the kg/m table (STK-S37R, URN-D11…D16)

Source: `SINAN_KARARLARI` URN-D11 (four kinds: Sac, Rulo, Yuvarlak boru, Profil) and URN-D13…D16. This supersedes the "kg/m
required / typed on the card" rows above: **kg/m is never typed on the card**. It comes from the company's kg/m table, imported
from a source-labelled file. A profile card needs a table row for its measures (otherwise 409
`product_dimension_weight_source_missing`); a round tube's table value is optional. The card's `kgPerMetre` field is gone from
the request; the view answers the table's `kgPerMetre`, `kgPerMetreSourceLabel` and `kgPerMetreTableVersion`.

| Concern | Rule |
|---|---|
| Owner and scope | Product, company-scoped, in `ProductPriceListDbContext`: `product.ProductProfileWeightImports` (one insert-only version per import: source label, reason, file name, SHA-256, vault `DocumentId`, actor, time), `product.ProductProfileWeightLines` (`Profile` width/height/wall or `RoundTube` outer diameter/wall, kg/m; `UX_ProductProfileWeightLines_Measures` one row per measure pair of a version) and `product.ProductProfileWeightAttempts`. Insert-only (DbContext write guard). The newest version is current; no draft table is seeded (URN-D16). |
| File | UTF-8 `.csv` (BOM allowed), header `sectionKind;widthMm;heightMm;outerDiameterMm;wallThicknessMm;kgPerMetre`, `;` separator, `.` decimal, at most 1 MiB and 5000 rows; values are never rounded. Matching is exact on the stored measures (NEEDS-SINAN: profile width/height orientation). |
| Vault | URN-D13: the file goes to the Platform document vault under the user-upload rules through `IProductProfileWeightFileVaultV1`; only a stored, allowlisted, scan-clean file is imported. Until Platform offers an in-process user-upload port, the registered adapter answers Unavailable: the import is refused 503 `product_profile_weight_file_vault_unavailable` and nothing is stored (fail-closed; the same key can be retried). |
| Authority | ONE name, `product.profile-weights.import` (`ErpPermissions.ProductProfileWeightsImport`): company-wide, not Critical, granted to NO role here (URN-D15; the grant is a human gate). |
| Command | `GET /api/v1/product-profile-weight-tables/current` and `POST /api/v1/product-profile-weight-tables` `{expectedVersion, sourceLabel (mandatory, URN-D14), reason, fileName, contentBase64}`: Idempotency-Key, stale version 409, invalid file 400 with the row number; ONE audit event `product.profile-weights.imported.v1`. |
| Rollback | Migration `AddProductProfileWeightImports` (`dotnet ef`): `Down` refuses with `THROW 51483` while any import or import answer exists, or while a profile card has no stored kg/m (the old shape check would not hold) — forward fix; an empty store rolls back freely. |

### Section families (STK-SC33-b, KLN-D87)

Source: SINAN-CEVAP 33 / KLN-D87 (every KLN-D48 family now; URN-D11's four kinds keep their fields). One rule table
(`ProductDimensionShape.Rules`) feeds the 400 answer and `CK_ProductCardDimensions_Shape`, so they cannot drift.

| Area | Rule |
|---|---|
| Kinds | `Sheet`, `Coil`, `RoundTube`, `Profile` (unchanged); long products `EqualAngle`, `UnequalAngle`, `FlatBar` (lama), `NarrowFlatBar` (silme), `RoundBar`, `SquareBar`, `HexBar`, `TeeBar` (length optional); `StructuralProfile` (`profileSeries` `UPN`/`NPI`/`IPE`/`HEA`/`HEB`/`HEM` + `profileSize`, length optional); `Rebar`, `WireRod`, `WeldedMesh` (wire diameter in `outerDiameterMm`, `meshSpacingMm`, width, length); `ChequeredSheet`, `PerforatedSheet`, `CorrugatedSheet` (sheet measures); `ErwTube` / `ErwProfile` (round tube / profile measures) and `PaintedErwTube` / `PaintedErwProfile` (plus `surfaceFinish`). |
| Fields | Trailing optional request/view/read fields `profileSeries`, `profileSize`, `meshSpacingMm`, `surfaceFinish`; `CK_ProductCardDimensions_Texts` holds the series list, the size format (capitals, digits, dot) and a non-empty surface. A request with none of them hashes exactly as before (old keys replay). |
| kg/m | URN-D16 extends to the ERW kinds: `ErwProfile`/`PaintedErwProfile` need the company table's `Profile` row (409 `product_dimension_weight_source_missing` otherwise); `ErwTube`/`PaintedErwTube` read the `RoundTube` row when present. `StructuralProfile` reads the table's `StructuralProfile` row of its series and size; without one it has no source. Long products, rebar, wire rod, mesh and sheet derivatives have NO kg/m source (a consumer that needs kg refuses, KLN-D66). NEEDS-SINAN: the source and version of the standard structural table (KLN-D87 does not choose it) and any kg/m source for the other new families. |
| Table file | The V1 header stays valid; the extended header `…;kgPerMetre;profileSeries;profileSize` also takes `StructuralProfile` rows (every measure empty, series and size set). `ProductProfileWeightLines.WallThicknessMm` is nullable only for those rows. |
| Snapshot V2 | `ProductManufacturingDimensionV2` carries the four fields as trailing optional members; the stored row is re-validated with the same shape. |
| Rollback | Migration `AddProductSectionFamilies` (`dotnet ef`): `Down` refuses with `THROW 51737` while a card of a new kind (or with a new field) or a structural / wall-less weight line exists — forward fix; otherwise it restores the four-kind checks. |

## Package standard (STK-S12, B-08 / BS-10)

Source: `docs/delivery/KALAN_MODULLER_HAZIRLIK_PLANI_v1.md` B-08, `SINAN_KARARLARI_2026-11-11` BS-10, DEC-PRD-008 /
D-PACKAGE=A, URT-D27 and AT-017. The pieces per package of a product is **not** a card attribute. It is the company's
package standard table, versioned and read by the consumers as a suggestion that they snapshot. The table is first imported
from an Excel file and then edited in the ERP. While no table or no entry exists, the read port answers `NoSource`. No value is
guessed or seeded, and OPEN-007 stays open.

| Concern | Rule |
|---|---|
| Owner and scope | Product, company-scoped, in `ProductPriceListDbContext`. `product.ProductPackageStandardVersions` holds one insert-only version per import or edit: `Import` (source label, file name, SHA-256, size) or `Edit` (the edited product), plus reason, actor, time and a deterministic `VersionId`. `product.ProductPackageStandardLines` holds the whole table of a version, one row per product, with pieces > 0. `product.ProductPackageStandardAttempts` holds the command answers. All three are insert-only (DbContext write guard). The newest version is current, and a past version never changes (AT-017). |
| File | `.xlsx`, first worksheet, header row `Ürün kodu` / `Paket içi adet` (other columns are ignored). Each row has the product card code as text and the pieces as a positive whole number. A code appears once per file. Empty rows are ignored; formula cells refuse the file. Limits: at most 2 MiB and 5000 rows. The whole file is refused with the row numbers (at most 20 listed, the total always named), and nothing is stored. The file replaces the whole table. |
| Authority | ONE name, `product.package-standards.manage` (`ErpPermissions.ProductPackageStandardsManage`), covers the screen, the import and the edit. It is company-wide, not Critical, and granted to NO role here; the grant is a human gate. |
| Commands | `GET /api/v1/product-package-standards/current`; `POST /api/v1/product-package-standards/imports` `{expectedVersion, sourceLabel (mandatory), reason, fileName, contentBase64}`; `PUT /api/v1/product-package-standards/products/{productId}` `{expectedVersion, piecesPerPackage (null removes the entry), reason}`. Each takes an Idempotency-Key. A stale version is refused with 409. Setting the same value creates no version. Each new version writes ONE audit event (`product.package-standards.imported.v2` / `product.package-standards.entry-set.v2`, entity `Product.PackageStandardTable`). |
| Read port | `IProductPackageStandardReaderV2.GetAsync(productId)` (consumed by Sales and Production) answers one of `Found` (pieces, `StandardVersion`, `StandardVersionId`, source kind and label), `NoSource`, `NotFound`, `Denied` (not a member of the company) or `Unavailable`. It checks access only; no permission is measured. The old `ProductPackageStandardStatusV2` placeholder of the price resolution is unchanged. |
| Not implemented (NEEDS-SINAN) | The plant override of DEC-PRD-008 (SAT-D382: none). The customer exception, the approval and the kept files are STK-SC36-c below. |
| Rollback | Migration `AddProductPackageStandards` (`dotnet ef`). `Down` refuses with `THROW 51492` while any version or command answer exists, so the fix is forward; an empty store rolls back freely. |
| Screen | The product detail page has a `PackageImportPanel`. It shows the current table with its source, imports a file and edits the product's own entry. |

### Customer override, approval and kept files (STK-SC36-c, SAT-D382 / SAT-D383 / SAT-D397 / SAT-D401)

| Concern | Rule |
|---|---|
| Default and override | The product's entry is the default; a customer's entry for the same product overrides it (`product.ProductPackageStandardCustomerLines`, one row per customer and product in the same version, pieces > 0). No plant override. Setting an override needs the Cari owner's answer that the customer is an active account of this company (`IProductPackageStandardCustomerPortV3`, fail-closed 503 when it cannot answer); removing one does not. |
| Approval | Every new version (import, product edit, customer edit) is proposed as `Pending` (`RequiresApproval`). It takes effect only once another person approves it with an effective date of today's Istanbul business day or later and never earlier than the latest approved date (`product.ProductPackageStandardDecisions`, insert-only, one decision per version). At most one version waits; a rejected version never takes effect. Versions written before this slice stay effective without a decision (`Legacy`). The version in effect on a date is the approved one with the latest effective date on or before it (the higher version on the same date). |
| Authority | Edits and the file list measure `product.package-standards.manage`; the approver's view and decisions measure `product.package-standards.approve` (`ErpPermissions.ProductPackageStandardsApprove`, company-wide, not Critical, granted to NO role). The preparer may not decide (`ProductPackageStandardApprovalOptionsV3.Closed`; NEEDS-SINAN). |
| Commands | `GET /approval-state` (manage), `GET /pending` (approve), `GET /imports`, `GET /imports/{importId}/report`, `PUT /customers/{customerId}/products/{productId}`, `POST /versions/{version}/approve` `{effectiveFrom, reason}`, `POST /versions/{version}/reject` `{reason}` under `/api/v1/product-package-standards`. Each command takes an Idempotency-Key; the proposal and the decision each write one audit event on `Product.PackageStandardTable` (`version-approved.v3` / `version-rejected.v3`). |
| Kept files | Every import that reaches the row check is kept in `product.ProductPackageStandardImportFiles` with its full report: `Accepted` with its version, or `Refused` (row errors, a stale version, a waiting version) as the key's terminal answer with one audit event (`import-file-kept.v3`, entity `Product.PackageStandardImportFile`). A trigger refuses every UPDATE and DELETE (`THROW 51871`). No retention period, deletion or download exists (SAT-D397 / SAT-D401; retention, vault and scan stay NEEDS-SINAN). An inactive product is a row error in a file and a 409 in an edit. |
| Read port | `IProductPackageStandardReaderV3.GetAsync(productId, customerId?, on)`: the customer's override if any, otherwise the product default, of the version in effect on the consumer's business date, with the entry scope and effective date. V2 reads the product default in effect today. |
| Rollback | Migration `AddProductPackageStandardApprovalAndFiles` (`dotnet ef`). `Down` refuses with `THROW 51872` while a decision, an override, a kept file or a version that requires approval exists (forward fix); an empty store rolls back freely. |


## Paint membership (STK-S13, BS-10 / URT-D25)

The company imports the explicit paint-product list from a real `.xlsx` file, then maintains membership in ERP.
No Product name, steel taxonomy, item type, supplier name or color text is interpreted as membership. No source is seeded.
`IProductPaintMembershipReaderV1` answers the actual Product ID/version and the immutable membership version; an absent
source is `NoSource`, a passive card is `Inactive`, and an unreadable owner is `Unavailable`. The consuming Manufacturing
operation owns its own permission fence, asks the real Cari supplier owner, and uses the optional Settings PaintColor ID/version.

- `product.paint-memberships.manage` is a registration-only company-wide name; no grant, role or Critical assignment.
- `GET /api/v1/product-paint-memberships/current`; `POST /imports/validate`; `POST /imports`; `PUT /products/{productId}`.
  Commands require expected versions, Idempotency-Key, actual actor/company, correlation/causation and a reason. The screen
  capability is `paint-memberships.manage`, route `/boya-urunleri`, screen `STK-S13`. Runtime activation remains unchanged.
- The first logical worksheet contains the user-mapped text product-code column (default `Ürün kodu`). Leading zeros and case
  are preserved. Formula/macros/external links/DTD, duplicate codes or ambiguous headers are refused. At most 2 MiB / 5000 rows.
  Every code must resolve to one actual active Product. Validation writes nothing. Apply parses the same bytes again and binds
  SHA-256 + actor/company + Product versions + current table version to the preview token. Any row error refuses the whole file.
- Import adds the explicitly named products and carries every absent member forward. ERP edits explicitly add or remove one
  member only after a real first import. Inactive members remain visible to maintenance for explicit removal; consumers never
  receive them as eligible paint products. A no-op stores its immutable answer without a new version or change event.
- `PaintMembershipVersions`, `PaintMembershipLines` and `PaintMembershipAttempts` belong to `ProductPriceListDbContext`.
  Full versions and original terminal answers are append-only; Product is read-only. A serializable SQL transaction preserves
  the actual card/version and current membership set. The Audit owner borrows the same transaction after the Product save;
  a failure or the final fresh-authority loss rolls back membership, attempt and Audit together. Source hash/name, reason and
  before/after version remain in history; this slice invents no file-retention or approval policy.
- Migration `AddProductPaintMemberships` is generated with EF; first Down guard **51975** protects all three stores before drops.
  The model-only design-time factory does not enable a Product issuer or connect/apply SQL. It is a new context-construction
  source requiring K3 review; no architecture allowlist is expanded merely to pass a guard.
- Source checks include parser/unit/model, real-SQL lifecycle/replay/company/preview/card-version/audit rollback/final-fence/race/
  Down facts, HTTP declarations and Vitest sources. Runtime tests, SQL, browser and CI remain **NOT_RUN** at this checkpoint.
  Central Program mapping/provider registration, OpenAPI/registry/recovery/guard/relational/group pins are integrated centrally.


### SAT-D419/D422 explicit COGS classification (W8)

The global Product card now carries a separate explicit `TradeGoods` or `Manufactured` classification through the Product-owned append-only `product.CogsClassifications` extension. A known card without a recorded choice remains `NotSet`; lifecycle, tax item type, purchase, production and physical stock never infer a choice. Finance remains the owner of account mapping and Sales/Accounting of any finalized invoice correction. This command changes no amount, quantity, tax, movement or invoice.

- Administration: `GET/PUT /api/v1/product-cogs-classifications/{productId}`. Read uses existing explicit global Product Read; write requires separate global `SetCogsClassification = 7`. `product.cogs-classifications.manage` is registered only; a company role or any existing Product operation cannot supply op7. No role/actor assignment, seed or Critical classification was added.
- The operational `IProductCogsClassificationReadPortV1` returns actual Product/classification versions, kind, origin and source version under the authenticated resolved company. Its consuming command enforces its own permission; unavailable and an actual unset class remain distinct. It grants no global write.
- Write checks the expected Product version and independent classification version in a serializable host transaction. Product history, canonical global Audit and the existing global Idempotency terminal commit or roll back together. Global keys remain subject/command/key hash; actor/origin are immutable binding evidence rather than extra key partitions. No-op creates no extra class revision/audit change; stale refusals and their restricted Audit draft are terminal in the same transaction. Original success/refusal replays stay immutable after subsequent class changes.
- Product row version remains unchanged by the extension. The canonical event records that actual unchanged Product version; its snapshots carry the +1 classification revision. Both chains are validated, including prior kind/origin/time proof. Bounded same-clock owner reads sort the class revision before a page cut, rather than random event IDs.
- EF-generated forward migrations: `20261117082903_AddProductCogsClassifications` (Down refuses with **51978** while any class history exists); `20261117082918_AddProductCogsClassificationAuthority` (Identity, **51979** while any op7 decision remains, including revoked); `20261117082927_AddProductCogsClassificationTerminals` (Idempotency, **51981** while a COGS terminal remains). Existing stores are not backfilled and historical commands retain their original key policy.
- UI: the existing Product card contains the explicit class panel and a separate server-granted child control `product.items.set-cogs-classification` (PRODUCT owner version 1.3). It shows no inferred account, retains ambiguous command bodies/keys by API/session/actor/company/product and rejects former-context replies.

Runtime SQL, unit tests, Vitest, browser, CI and final K3 reviews remain separate evidence. Central route mapping, registry admission/fingerprint, OpenAPI, recovery/release and relational/test-group inventories are coordinated at train integration. New private Product participant context construction and narrow canonical Audit operation changes remain K3 review surfaces; no query-filter bypass or guard allowlist was added.

### AK-1 — theoretical kg per unit read port (SAT-D437, KLN-D119)

`IProductTheoreticalKilogramsPerUnitReadPortV1.ReadAsync(productId, unitId, effectiveOn)` (implemented by
`ProductTheoreticalKilogramsPerUnitReadPort`, registered with `AddProductPurchaseUnitConversion`) answers how many kg one
unit of the card weighs in theory, as a view over the existing B-07 source (`ProductPurchaseUnitConversionService` and
`ProductUnitConversionCalculatorV1`; no new formula). `Found` carries the figure and its evidence (card version, formula
version, dimension/weight-table versions, Settings policy id/version/density, unit profile id/version, unit semantics
version) so a consumer can pin it at order approval (SAT-D437); a unit not on the card or without a kg source is `NoSource`,
a weight-table conflict `Refused`, and not-found/denied/unavailable carry no figure (fail-closed).

## Released code groups (KIM-D89, KIM-D106, KIM-D108)

Code groups are global (group-shared master data, no `CompanyId`) and are opened only by a reviewed data-only
migration; there is no create command, permission or management screen (KIM-D106). Ids are UUIDv5 of the lower-case
prefix in namespace `4a97dc56-91c7-57f3-bf78-0652ab82b266` (= UUIDv5(URL,
`https://github.com/sinangym/GoymenERP/product/code-groups`)); constants live in `ProductInitialCodeGroupV1`.

| Prefix | Name | Id | Source | Migration |
|---|---|---|---|---|
| SAC | Sac | `829e576d-c635-502a-97b8-9d5074c9d6a0` | issue66-5979389135 | `20261004213000_ReleaseInitialProductCodeGroup` (51045) |
| BRP | Boru ve profil | `7cc2cccb-1ae9-50da-bd96-9a36e630a785` | KIM-D89, KIM-D106 | `20261207090000_ReleaseOpeningProductCodeGroups` (52550) |
| INS | İnşaat demiri ve çelik hasır | `7ced2162-4fec-51f4-ad79-1b86b0591adb` | KIM-D89, KIM-D93, KIM-D106 | same |
| HAD | Hadde profili | `c24b6c61-c6e6-55b6-a9e9-fe856080916f` | KIM-D89, KIM-D106 | same |
| HRD | Hurda | `f8d0e107-caca-552b-ac23-8117f4d80f4a` | KIM-D108 | same |
| HZM | Hizmet | `06c8b876-2a0c-5abd-a210-bcb78c66c1fa` | KIM-D108 | same |

A group carries only id, name and prefix. The unit rule of KIM-D108/KIM-D67 (scrap in kg, services in their own unit)
is a card/unit-profile concern and is not stored on the group. Code numbering is the existing per-prefix sequence
(`BRP-1`, `BRP-2`, ...), as for SAC.

Rollback: `ReleaseOpeningProductCodeGroups` Up refuses (`THROW 52550`) an existing id, name or prefix collision instead
of adopting it. Down refuses with `THROW 52550` while any of the five rows is missing or changed, or while a Product card,
code counter, code registration or Product replay terminal references one of them (forward fix); with no reference it
removes exactly the five rows.

Product import group column (Sinan 2026-12-07, "Kısa kod da kabul"): the `groupId` column takes the grup kodu (ör. BRP)
veya grup kimliği. A UUID keeps working as before; otherwise the trimmed cell must equal a prefix of the code groups read
from the database exactly and case-sensitively (`BRP`, not `brp`; Sinan's answer on Issue #1189, SINAN-CEVAP 7475865295: upper case, exact match), and a prefix held by more than one
group is refused (fail closed). Anything else is `invalid_group`. Preview and apply resolve the cell the same way and
store the group id.
