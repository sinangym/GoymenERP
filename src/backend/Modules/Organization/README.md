# Organization

## Cross-module schema contracts

- The alternate keys `organization.Locations (CompanyId, Id)` (`AK_Locations_CompanyId_Id`, Inventory INV-2) and `organization.WorkCenters (CompanyId, Id)` (`AK_WorkCenters_CompanyId_Id`, Manufacturing MFG-5) are foreign-key targets of other modules' tables; renaming, dropping or re-keying them is a cross-module schema change and needs those owners' migration in the same slice.

## Module reads for other modules

- `IOrganizationLocationStatusReaderV1.ReadAsync(companyId, locationId)` answers another module's own command with the location's own `IsActive` and `IsExternal` (supplier depots, SINAN_KARARLARI_2026-08-31 §3), or null when the resolved company has no such location. It is company-scoped by the server-resolved `ICompanyContext` (the tenant query filter, never bypassed) and applies **no** user permission or row scope: the calling module authorizes its own command, and a caller's Organization read grant must not decide it. `IOrganizationService.GetLocationAsync` stays the user read.
- A `companyId` that is not the resolved company (or no resolved company) throws `OrganizationCompanyContextMismatchException` (`organization_company_context_mismatch`); a source failure is not caught.
- The site's state is deliberately not part of it: no source decides that an inactive site makes its locations unusable. How a caller treats inactive or external locations is the caller's own rule.

## ORG-04 — one work center's read-only card (W1-ORG / AV-01, Business #66 5702892195)

- `GET /api/v1/organization/work-centers/{id}` (`GetOrganizationWorkCenterV1`) → `WorkCenterDetail`: `id`, `locationId`, `code`, `name`, canonical `kind`, `isActive`, the record's lossless `version`, and `canOpenLocationDetail`.
  - The work-centre read's own grant (`organization.work-centers.read`) and the ORG-03 list's own scope predicate (`ApplyWorkCenterScope`, shared by both reads), under the tenant filter. Another company's, an out-of-scope and an unknown id are the same code-less 404, never a 403.
  - `canOpenLocationDetail` is the list's flag, by the same rule: the location card's own read predicate on `organization.locations.read`; without that permission no location query is issued and the flag is false. The card never shows a location name it was not given.
  - A read: no command, audit event or idempotency record. `version` is carried for a later stale check; the card writes nothing.
- Shell: `organization.work-centers.detail` → `/ayarlar/organizasyon/is-merkezleri/:workCenterId` (`ORG-04`, parameterized, `AnyGrantedScope`, `organization.work-centers.read` alone, like ORG-03). Owner contract 1.1 → 1.2; the accepted authority revisions are the central writer's round.
- Not here: no status change, capacity, shift, load, ownership, production or location label, no new permission, grant, migration or policy (OPEN-001/OPEN-030 untouched).
- `IOrganizationService.GetWorkCenterAsync` has a default body that throws: it keeps the shell registry's central in-memory doubles compiling without an edit outside this module. The registered `OrganizationService` answers it; the default can go once those doubles implement the read.

## Master edit — create and edit sites, locations and work centres (first-release outcome)

- Commands (`IOrganizationMasterDataService`, kept apart from `IOrganizationService` so the reads' central test doubles are not widened):
  - `POST /api/v1/organization/sites` `{code, name, type, reason}` → 201 `{id, version}`; `PUT …/sites/{id}` `{code, name, expectedVersion, reason}` → 204. Permission `organization.sites.write` — a site has no parent inside the company, so only a company-wide grant reaches it (a narrower scope is the code-less 404).
  - `POST /api/v1/organization/locations` `{siteId, code, name, reason}` → 201; `PUT …/locations/{id}` → 204. Permission `organization.locations.write`: create needs the parent site in scope (company-wide or that site); edit uses the location read predicate. The external flag is NOT a request field: it follows the parent site's type (`ExternalWarehouse` → external), the seed's own derivation (DEC-ORG-004, OPEN-002).
  - `POST /api/v1/organization/work-centers` `{locationId, code, name, kind, reason}` → 201; `PUT …/work-centers/{id}` → 204. Permission `organization.work-centers.write`: create needs the parent location in scope (company-wide, its site, or the location); edit uses the work-centre read predicate.
  - Edits change code and name only. A site's type, a location's site and external flag, a work centre's location and kind (the Manufacturing planning reference's immutable fact) are fixed at creation.
- Protocol (the active-state command's): `Idempotency-Key` required; a repeated key with the same payload and actor replays the stored terminal answer (`Idempotency-Replayed`, original correlation) and applies nothing again; same key + other payload/actor is the code-less 409 without `conflict`. Every terminal answer is stored: 201/204, 404 (another company's / out-of-scope / unknown record or parent — never a 403), 409 with `conflict {expectedVersion, currentVersion}` for a stale version, 422 `organization_code_in_use` for a code another record of the same kind holds in the company (active or not; the `(CompanyId, Code)` unique index also decides a lost race). A reason (1–1000) is required: each applied command writes exactly one audit event (`organization.{site|location|work-center}.{created|updated}.v1`, operation `Create` / `Update` / `NoChange`, the request's source channel — `Web` for the UI) in the same transaction.
- Company fence: the resolved `ICompanyContext` (tenant query filter + the DbContext write guard); metadata naming another company never runs.
- Reads: `SiteSummary` now publishes the site's `version` (the site edit's `expectedVersion`). A created location is immediately a candidate of `IOrganizationLocationCandidatesV1` when internal and active (Inventory's location selector), and a created work centre is answered by `IOrganizationWorkCenterPlanningReferenceV1` (Manufacturing).
- Seed: the runtime seed recognises its records by their deterministic id as well as by code, so renaming a seeded record's code does not make the next start re-add it under the old code (which would collide with the id).
- Shell (provider 1.2 → 1.3), controls only: `organization.sites.manage` and `organization.locations.create` (ORG-01), `organization.locations.edit` (ORG-02), `organization.work-centers.create` (ORG-03), `organization.work-centers.edit` (ORG-04). Registration of the three write names, the authority revisions, OpenAPI and pins are the central round.
- Not here: site / work-centre active state, deletes, address, capacity, responsible role or any other depot-card attribute (ORGANIZASYON_MODELI §Depo kartı); VKN / company edit (OPEN-030).

## External-location operator source (OPEN-002 / DEC-ORG-004 / STK-001)

- An external location may hold one nullable `OperatorPartyId`. Internal locations are constrained to null and an assigned id cannot be the empty GUID. There is no cross-module foreign key: Counterparty remains the Party fact owner.
- `IOrganizationMasterDataService.SetLocationOperatorAsync` assigns or replaces the operator under the existing `organization.locations.write` scope, requires `expectedVersion`, reason and idempotency metadata, and has no clear/delete operation. The existing company and row-scope fences apply before and after the Counterparty eligibility await.
- Eligibility is obtained only through `IOrganizationLocationOperatorEligibilityPortV1`. The Organization module keeps a fail-closed unavailable default; the host replaces it with the exact `ICounterpartyLocationOperatorEligibilitySourceV1` adapter after registering Counterparty. Unavailable eligibility is a nonterminal 503 and stores no idempotency receipt or audit. Unknown/ineligible data is not disclosed.
- `PUT /api/v1/organization/locations/{id}/operator` accepts `{operatorPartyId, expectedVersion, reason}` and uses the existing `organization.locations.write` grant. Success/no-change is 204; another company's, unknown, out-of-scope or authority-drift cases are code-less 404; stale/idempotency conflict is code-less 409; an ineligible operator is terminal 422 `organization_location_operator_ineligible`; an unavailable eligibility source is unrecorded 503 `organization_location_operator_dependency_unavailable`. The route cannot clear an assignment.
- `GET /api/v1/organization/locations` and `GET /api/v1/organization/locations/{id}` expose nullable `operatorPartyId` from the Organization-owned row. They do not look up or infer a Cari display name.
- A stored successful replay does not re-evaluate a party that became inactive later: the historical `OperatorPartyId`, audit and old response remain immutable. A new command must pass the current company-scoped Supplier eligibility check.
- `IOrganizationTransferDestinationSourceV1` is the bounded company-scoped read for an Inventory transfer command: location id, active/external flags, nullable operator party and exact location version. It applies no user permission or row-by-row lookup and makes no transfer decision itself.
- This integration deliberately adds no permission/grant, seed PartyId, Counterparty write or Inventory write. A real external-depot PartyId remains data-owner work.

## B-15 — work-centre shift calendar and planning reference V2 (URT-D11 / URT-D29)

- `GET /api/v1/organization/work-centers/{id}/calendar` → `WorkCenterCalendarDetail` `{workCenterId, source, version, timeZoneId, shifts[{day, start, end}], closedDates[]}` under the work-centre read's own grant and scope predicate. A work centre with no saved calendar answers the URT-D11 default (Monday–Friday 08:00–16:00, one shift, weekend closed, no holidays) with `version` 0 and `source` `Default`; nothing is stored for it.
- `PUT …/work-centers/{id}/calendar` `{shifts, closedDates, expectedVersion, reason}` → 204 under the new permission `organization.work-centers.calendar.write` (registered only; no grant, role or Critical). `expectedVersion` 0 saves the first calendar; equal content is an audited `NoChange` that writes no revision. The active-state command protocol applies (idempotency key, replay, stale-version 409, audit, row scope).
- Storage: `organization.WorkCenterCalendars` (one head row per work centre, `Version` ≥ 1, row version), `WorkCenterCalendarShifts` and `WorkCenterCalendarClosedDates` (append-only, tagged with the head revision; the current calendar is the rows whose `Revision` equals the head's `Version`). Rows are tenant-filtered and the DbContext write guard refuses deleting any calendar row or modifying a shift/closed-date row.
- Rules: shifts are whole-minute windows with `Start ≠ End`, may touch but not overlap, at most 8 per day and 56 per calendar; closed dates are distinct, at most 1000. Times are wall-clock in `Europe/Istanbul`. KIM-S25 (KIM-D33): an `End` earlier than `Start` spills into the next day (22:00–06:00; 16:00–00:00 ends at midnight; a Sunday shift spills into Monday). Overlap is checked on the weekly clock, so the next-day part may not overlap the next day's shifts. The shift belongs to the day it starts on; the SQL check `CK_WorkCenterCalendarShifts_Window` is `[StartTime] <> [EndTime]`.
- Migration `AddWorkCenterCalendar`: Down guard **51361** refuses while any calendar exists (forward fix); an empty store rolls back freely.
- Migration `AllowWorkCenterOvernightShifts` (KIM-S25): Up replaces the window check `[StartTime] < [EndTime]` with `[StartTime] <> [EndTime]` (every older row satisfies it). Down guard **51444** refuses while any shift row of any revision ends on the next day (forward fix); same-day rows roll back freely.
- `IOrganizationWorkCenterPlanningReferenceV2` (consumer Manufacturing) = V1's identity and kind plus the calendar's `Version`, `Source`, `TimeZoneId`, `Shifts` and `Holidays`, with V1's fences. `IOrganizationWorkCenterPlanningReferenceV1` is unchanged. Since KIM-S25 a V2 shift with `End < Start` ends on the next day (the shape is unchanged; a capacity consumer splits it across both days — URT-S10).
- Shell (provider 1.3 → 1.4): control `organization.work-centers.calendar.edit` on ORG-04.
- Not here (URT-D29): no capacity, load or termin computation; the calendar write grant stays open. Holidays are entered manually per work centre (KIM-D32).

## KIM-S23 — company VKN: required, maker-checker change, unique (KIM-D28 / DEC-ORG-005)

- A real (non-placeholder) company always carries its VKN (ten ASCII digits): the `Company` constructor refuses a missing one and the check `CK_Companies_Vkn_RequiredUnlessPlaceholder` holds the same fact in SQL. The filtered unique index `IX_Companies_Vkn` (`[Vkn] IS NOT NULL`) keeps one VKN to one company across the group; the seed refuses duplicate VKNs before writing.
- `GET /api/v1/organization/company/tax-id` → `CompanyTaxIdView` `{companyId, code, legalName, vkn, isPlaceholder, version, pending, lastDecided, viewer{canRequest, canApprove, isRequesterOfPending}}` for the resolved company only; 403 to a caller holding neither tax-id permission company-wide. The plain organization reads do not publish the VKN.
- `POST …/company/tax-id/change-requests` `{expectedVersion, proposedVkn, reason}` → 201 `{id, version}` (permission `organization.company.tax-id.request`). The company's VKN does not move: the request is stored as `Pending` with the VKN and company version it was prepared against. At most one pending request per company (filtered unique index `IX_CompanyTaxIdChangeRequests_CompanyId_Pending`).
- `POST …/change-requests/{id}/decision` `{expectedVersion, decision: approve|reject, note}` → 204 (permission `organization.company.tax-id.approve`). The preparer can neither approve nor reject their own request (hazırlayan ≠ onaylayan; also the check `CK_CompanyTaxIdChangeRequests_MakerChecker`). Approval writes the VKN and closes the request in one transaction; an approval over a company change the request did not see is refused (the request can still be rejected).
- Protocol: the master edit's (idempotency key, replay, stale-version 409 with `conflict`, every terminal answer stored, one audit event per applied command: `organization.company.tax-id.change-{requested|approved|rejected}.v1`). Problem codes: 422 `organization_company_tax_id_in_use`; 409 `organization_company_tax_id_change_pending`, `…_change_not_pending`, `…_change_stale`, `…_self_decision`, `…_unchanged`. Another company's request is the code-less 404.
- Company fence: requests are tenant-filtered; outside the bootstrap seed the DbContext refuses creating or deleting a company row and modifying any company other than the resolved one, and never deletes a change request.
- Migration `AddCompanyTaxIdChangeRequests`: Up refuses (**51445**) while a non-placeholder company has no VKN and (**51442**) while two companies share a VKN, before the index and check are created; Down refuses (**51443**) while any change request exists (forward fix).
- Permissions (registered, not granted — who holds them is a human gate):

  | Name | Scope | Critical |
  | --- | --- | --- |
  | `organization.company.tax-id.request` | company-wide only | no |
  | `organization.company.tax-id.approve` | company-wide only | no |

- Shell (provider 1.4 → 1.5): route `organization.company.tax-id` → `/ayarlar/organizasyon/sirket-vergi-no` (`ORG-05`, single company, company-wide, on `organization.context.read`); the request/approve buttons follow the server's viewer flags.
- Not here: VKN check-digit validation, whether a placeholder's first VKN may skip approval, whether the approve grant is Critical or needs grant-time dual control, and the placeholder seed VKN are open questions for the owner (NEEDS-SINAN); OPEN-030 status is unchanged.

## KIM-SC34 — staged placeholder VKN correction (KIM-D41 / KIM-D48)

- Migration `StageCompanyTaxIdCorrections` creates `organization.CompanyTaxIdCorrections` (company-owned, tenant-filtered, never deleted) and stages one `Pending` row per placeholder, non-invoice-capable company that still carries the stand-in VKN. The `Companies` row is **not** changed by the migration: the earlier `ClearPlaceholderCompanyVkn` Up is emptied (superseded).
- `GET /api/v1/organization/company/tax-id/corrections` lists the resolved company's corrections (either tax-id permission company-wide; `canApply` = approve). `POST …/corrections/{id}/apply` `{expectedVersion}` → 204 (permission `organization.company.tax-id.approve`) writes the corrected VKN (or clears it) and closes the correction in one transaction, with one audit event `organization.company.tax-id.correction-applied.v1`: SYSTEM actor (the staging source), before `{OldVkn, NewVkn, Source}`, approver in the payload.
- Problem codes: 409 `…_correction_not_pending`, `…_correction_stale` (the company VKN moved since staging); 422 `organization_company_tax_id_in_use`.
- Down guard **51877** refuses while any correction is `Applied` (forward fix); pending-only rows roll back freely.


### KIM-S5 W7 lifecycle foundation (KIM-D18/D20/D21; historical source checkpoint)

- Generated migration `20261116185536_AddCompanySetupLifecycleAndMessaging`: owner inbox/outbox and lifecycle source; Up DDL only. Existing companies remain Active.
- Down first refuses with **51945** while company setup lifecycle/history would lose meaning (forward fix). No database application was performed.
- Only the two exact setup events pass the pending-company dispatcher gate; business events stay held. Dispatcher activation remains human-owned.
- The W7 checkpoint had no opening endpoint or group authority source. KIM-D56 and the W8 implementation below supersede that source gap; production grants, dispatcher activation and runtime acceptance remain separate human/verification gates.
- Unit/contract and real SQL facts are written; runtime acceptance is NOT_RUN.


### KIM-S5 / KIM-D56 company opening

The group-authorized opening command creates a real, non-placeholder, invoice-disabled `SetupPending` company,
one Organization-owned opening event, one global-key terminal and canonical Audit records in the same transaction.
It grants the opener nothing. A separate group-authorized explicit first-Admin selection produces Identity's event;
only the Organization consumer completes the lifecycle. Dispatcher/production activation remains human-owned.

`CompanyOpeningExecutions` is an Organization-owned global command-key journal: actor/target changes cannot
partition an idempotency key. Fresh group authority fences every owner read and replay. Its owner write proof
binds company, actor and transaction; ordinary direct company creation, journal mutation and deletion remain closed.
This deliberate global-key read scope requires K3 review rather than an automatic tenant-bypass allowlist entry.
Same-key attempts are serialized on a transaction-owned `sp_getapplock` (Exclusive, 30 s,
`goymen:organization:company-opening-key:<key hash>`) taken first in the opening transaction, so a second attempt
reads the key only after the first transaction ended and replays its committed terminal. Without it the deadlock loser
read the key outside any transaction; under RCSI that read missed a winner that had not committed and answered 503.
A refused lock is 503 and writes nothing.

EF-generated `20261116205304_AddAuthorizedCompanyOpening` creates only the journal (DDL-only Up, no seed).
Down first refuses with **THROW 51948** while any terminal history exists. The group setup UI has its own server
capability response and works without an operational-company membership; normal company gates stay unchanged.

## İP-15 fixed asset cards (FNS-D146, FNS-D152, FNS-D153; Sinan #1189 7871291061)

Module placement is an implementation detail (reversible; coordinator, 19 Dec). `20261219203049_AddFixedAssets` (pure DDL
Up) adds the insert-only `organization.FixedAssets` (number + sequence unique per company, `DMB-` + six digits,
ASSUMPTION-IP15-FA-1) and `organization.FixedAssetVersions` (name, location of the same company by composite FK, optional
Settings class id, custodian, serial, Mikro code, status InUse/Faulty/Disposed). Down first refuses with **THROW 52612**
while any card exists (forward fix). No depreciation or ledger field (YOL-D3). Sinan #1189 7874116494 adds the optional acquisition date and amount: the amount is a Money exact at the
Settings money profile of `organization.fixed-asset-acquisition.v1` (an empty authoring target until a person records it;
fail closed), stored as text with its currency and the profile id/version snapshot; an amount needs its date
(ASSUMPTION-IP15-FA-3). The invoice link comes after go-live. Routes under `/api/v1/organization/fixed-assets` stand on `organization.fixed-assets.manage` (company-wide,
not Critical, registered, granted to no role). The class is checked through `IOrganizationFixedAssetClassSourceV1`
(module default fail-closed; the host adapts the Settings reference list).

## İP-15 employee list (FNS-D142; Sinan #1189 7874130749)

- Finance records expense claims and work advances on behalf of employees with no ERP user, so Organization keeps a
  minimal employee list: code (unique per company, immutable), name, active and an optional ERP user link. No other
  personal data is stored; tests use SENTETIK data only. Module placement is an implementation detail (reversible).
- Tables `organization.Employees` / `organization.EmployeeVersions`: company in every key and foreign key, company query
  filter, insert-only (a change is a new version). Migration `20261219212408_AddEmployees` is pure DDL; its Down refuses
  with `THROW 52613` while any employee exists (forward fix).
- `organization.employees.manage` (company-wide, not Critical, granted to no role). Commands take reason,
  Idempotency-Key and the expected version; one audit per real change; nothing is deleted.
- A linked user must be an active member of the company (host adapter over Identity's membership port, fail closed) and
  links to at most one active employee. Versions are insert-only, so no filtered unique index can carry that rule;
  instead every link is checked and written in one transaction under a fixed `sp_getapplock` on (company, user)
  (`EmployeeUserLinkLock`), so racing links of the same user are serialized. Should two active links still exist
  (written around the service), the reader answers `Unavailable` for that user (fail closed). The user picker (`GET /employees/user-choices?query=`) lists active members by
  display name only; the list shows the linked user's display name or `null` when the directory cannot answer.
- `IOrganizationEmployeeReaderV1` is the read port Finance will use (by id, or the active employee linked to a user); it
  applies no Organization permission and refuses another company.
