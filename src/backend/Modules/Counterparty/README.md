# Counterparty (Cari) module

Only the AT-009, SAT-D57 and SAT-D102/SAT-D119 slices and the location-operator source are described here; the earlier Cari slices are
documented in `docs/features/CARI_*` and `docs/handoffs/CARI_*`.

## Location operator eligibility source v1

`ICounterpartyLocationOperatorEligibilitySourceV1` is the exact, company-scoped Cari
answer for an Organization location command that has already authorized its own operation.
It accepts the current server company/actor and one proposed `PartyId`; it never exposes a
Cari list, search or card endpoint and grants no authority. An eligible operator is an active
Party with an active, unique account in that company carrying the existing `Supplier` role.
`Tolling` remains independent and does not substitute for `Supplier`. Missing/foreign,
inactive and non-supplier records are closed outcomes with no display payload. The source
writes no assignment, audit, idempotency, outbox or domain record; Organization relation
storage and seed Party mapping are separate delivery slices.

## AT-009 — VKN/TCKN on the Cari card (user decision 2026-09-30)

| Rule | Behaviour |
|---|---|
| Validation | A number is stored only when it is 10 digits with a valid Gelir İdaresi VKN check digit, or 11 digits (first not 0) with valid NVİ TCKN check digits (`Domain/Parties/TaxIdentityNumber.cs`). Surrounding whitespace is trimmed; nothing else is cleaned. An invalid number is refused `400 tax_identity_invalid` and never stored. The database repeats the format (10/11 ASCII digits) as a check constraint. |
| Duplicate | The same number on another Cari card **of the active company** is a warning, never a refusal (branch / same firm). The read carries `duplicates`; `POST …/duplicates` with `{ "taxIdentityNumber": "..." }` in the JSON body gives the same warning before saving without placing the identifier in the URL. Cards other companies hold are not looked at (company fence). The lookup index is **not** unique. |
| First entry | `PUT /api/v1/counterparties/{partyId}/tax-identity` `{expectedVersion, taxIdentityNumber}` → 204. A party that already has a number: `409 tax_identity_change_requires_approval`. |
| Change | `PUT …/tax-identity/change-request` `{expectedVersion, proposedTaxIdentityNumber, reason}` → 204; the request is **pending** and the stored number does not move. One pending request per party per company (filtered unique index `UX_PartyTaxIdentityChangeRequests_Pending`, `[Status] = N'Pending'`). Refusals: `tax_identity_not_set`, `tax_identity_unchanged`, `tax_identity_change_pending`. |
| Maker-checker | `PUT …/tax-identity/change-request/decision` `{expectedVersion, changeRequestId, decision: approve\|reject, note?}` → 204. The proposer is refused `409 tax_identity_self_decision` even when they hold the approve permission; the database refuses a decided row whose decider is its requester. Approval re-checks that the party still carries the number the request was made for (`409 tax_identity_change_stale`). A decided request never moves again (`tax_identity_change_not_pending`). |
| Read | `GET …/tax-identity` → number, kind (`vkn`/`tckn`), duplicates, `pendingChange`, `lastDecidedChange`, `viewer {canUpdate, canApprove, isRequesterOfPending}` measured for the reader, and (P2-c2) `taxOffice`, `foreignTaxCountryCode`, `foreignTaxNumber`. |
| Tax office (KIM-D62) | `PUT /api/v1/counterparties/{partyId}/tax-office` `{expectedVersion, taxOffice}` → 204; `null` or blank clears it. Edited directly (not in CARI-DEC-004's critical list, so no maker-checker) under `counterparty.parties.tax-identity.update` + `counterparty.parties.read`. Written only beside a number: `409 tax_office_requires_tax_identity`. At most 100 characters, no control characters (`400 validation_failed`). A save of the stored value is a guarded no-op (no new version, no audit). The persistence guard lets a stored tax office be replaced or cleared only inside the command's edit permit; an opening batch may only fill a blank one. Audit `counterparty.party.tax-office.changed.v1`. |
| Foreign tax identity (KIM-D73, KIM-D77, KIM-D78, KIM-D79) | "As the VKN": `PUT /api/v1/counterparties/{partyId}/foreign-tax-identity` `{expectedVersion, countryCode, taxNumber}` → 204 under `counterparty.parties.tax-identity.update` + `counterparty.parties.read`. The country is required (two Latin letters other than `TR`, upper-cased); the number is optional (KIM-D77: abroad there is no VKN, the country is enough), trimmed, at most 50 characters, no control characters, never a placeholder such as `1111111111` (an unknown number stays blank). A number without a country is `400 validation_failed`. A first entry is the country with or without a number, or a number added to a stored lone country (KIM-D78: nothing is replaced, so no approval); the same stored country again without a number is a replayable no-op (no version, no audit). A stored number or a different country is never replaced here: `409 foreign_tax_identity_change_requires_approval` (its change needs a second person's approval: the next row). KIM-D79: a Cari carries a VKN/TCKN or a foreign identity, never both: entering the other kind is `409 tax_identity_kind_conflict` on both first-entry commands (stored and replayed), the domain refuses it, and the check `CK_Parties_SingleTaxIdentity` holds it in the database. The same country + number on another card of the active company is a warning, never a refusal: the read carries `foreignDuplicates`, and `POST /api/v1/counterparties/foreign-tax-identity/duplicates` `{countryCode, taxNumber}` (number required) gives it before saving; a lone country or a placeholder number never warns. The persistence guard lets the columns through only as such a first entry. Audit `counterparty.party.foreign-tax-identity.entered.v1` with only the last four characters of the number (null without one). |
| Foreign tax identity change or removal (KIM-D80, KIM-D84, P2-c3/P2-c4a) | `PUT /api/v1/counterparties/{partyId}/foreign-tax-identity/change-request` `{expectedVersion, operation, countryCode, taxNumber, reason}` → 204 under `counterparty.parties.tax-identity.update` + `counterparty.parties.read`; `operation` is `change` (the new country, with or without a number, validated as the first entry) or `remove` (country and number blank). The request records the stored identity as it is, a placeholder number saved before KIM-D77 included, so the approved change or removal is how such a number leaves the card; a proposal never carries a placeholder. The reason is required (1–1000 characters). The request is **pending** in `counterparty.PartyForeignTaxIdentityChangeRequests` and the stored identity does not move; one pending request per party per company (filtered unique `UX_PartyForeignTaxIdentityChangeRequests_Pending`). Refusals: `tax_identity_not_set` (no foreign identity stored), `tax_identity_kind_conflict` (the Cari carries a VKN/TCKN), `tax_identity_unchanged`, `foreign_tax_number_entry_is_direct` (KIM-D84: a number added to the stored lone country, i.e. same country and no stored number, is the direct first entry of KIM-D78 and never a request; the card form says so before sending), `tax_identity_change_pending`. `PUT …/foreign-tax-identity/change-request/decision` `{expectedVersion, changeRequestId, decision: approve\|reject, note?}` under `counterparty.parties.tax-identity.approve` + read: another person approves or rejects once (`tax_identity_self_decision` for the requester, BIN2 check `CK_PartyForeignTaxIdentityChangeRequests_Decision`); `tax_identity_change_not_pending`; an approval is `tax_identity_change_stale` once the Party version, the stored foreign identity or a VKN moved since the request. Approval writes the proposal to the Party in the same save (a removal leaves the Cari with no foreign identity); the Party write guard lets the foreign columns change only when that same save approves a matching request of the active company. The read carries `pendingForeignChange` (with `proposedDuplicates` for a proposed country + number), `lastDecidedForeignChange` and `viewer.isRequesterOfPendingForeignChange`. Audit `counterparty.party.foreign-tax-identity.change-requested|change-approved|removal-approved|change-rejected.v1`, numbers masked to their last four characters. |

Common to every command: company-wide permission (`counterparty.parties.tax-identity.update` for entry and request,
`counterparty.parties.tax-identity.approve` for the decision, plus `counterparty.parties.read`), one `Idempotency-Key`
(204 / 404 / 409 answers are stored and replayed), the **Party** version as decimal text (`version_conflict` when
stale), the active company's account as the existence fence (404 otherwise), one audit event per real change
(`counterparty.party.tax-identity.entered|change-requested|change-approved|change-rejected.v1`,
`counterparty.party.tax-office.changed.v1`, `counterparty.party.foreign-tax-identity.entered.v1`; the approval carries
its `ApprovalContextJson`). The number is never written to logs.

The number belongs to the **Party** (one legal counterparty for every Göymen company, DEC-CAR-001); the change
request belongs to the company it was raised in. The Party write guard allows only this column (with its version
and timestamp) to change. Migration `20260930150000_AddPartyTaxIdentity`; rollback is refused with `51059` while
any number or request exists.

Screen: the Cari card's identity section (`src/frontend/goymen-erp-web/src/cari/CariTaxIdentityPanel.tsx`).
Browser journey: `tests/e2e/cari-c02/specs/c02-tax-identity.spec.ts` (actors `c02-tax-maker`, `c02-tax-checker`).

## SAT-D57 — customer (price) group on the Cari card (Sinan, 2026-10-27, `SINAN_KARARLARI_2026-10-27_SATIS_EK9.md`)

**Owner.** Counterparty owns both the company's group list (`counterparty.CustomerGroups`) and the assignment
(`CompanyPartyAccount.CustomerGroupId`). The decision puts the group on the Cari card, company-scoped; keeping the
list in the same module lets the database itself refuse another company's group (composite foreign key
`(CompanyId, CustomerGroupId) → CustomerGroups(CompanyId, Id)`), which a Settings-owned list could not do without a
cross-module foreign key. Managing the list "from Ayarlar" is only the UX reading of the option text (EK9 says so); the
screen is `/cari/musteri-gruplari` (see below), the data stays here.

| Rule | Behaviour |
|---|---|
| List | `GET /api/v1/counterparties/customer-groups` → `{companyId, items[{id,name,isActive,version}], viewer{canManage}}`, the active company's groups only (passive ones included). **Nothing is seeded** — not in code, not in the migration: Sinan's examples (toptancı, perakendeci, imalatçı) are entered by the company's administrator. |
| Create | `POST …/customer-groups` `{id, name}` → 204. The caller chooses the UUID, so a lost answer is retried with the same key and id. Name: trimmed, NFC, 1..100, no control characters (`400 validation_failed`); unique per company among active AND passive groups (`409 customer_group_name_taken`; index `UX_CustomerGroups_CompanyId_Name`). An id that already exists is `409 customer_group_exists`. |
| Rename / passive | `PUT …/customer-groups/{id}/name` `{expectedVersion, name}`, `PUT …/customer-groups/{id}/active-state` `{expectedVersion, isActive}` → 204; the GROUP version as decimal text (`version_conflict`), `404 not_found` for an unknown or another company's group. A group is never deleted (write guard); deactivation is reversible. A same-value command is a fenced no-op without a version move or audit. |
| Account read | `GET /api/v1/counterparties/{partyId}/company-account/customer-group` → `{partyId, accountId, companyId, version, accountIsActive, customerGroup|null, viewer{canAssign}}`; `customerGroup: null` = no group (the price chain's group tier is skipped for this account). |
| Assign | `PUT …/{partyId}/company-account/customer-group` `{expectedVersion, customerGroupId}` → 204; the ACCOUNT version (shared with the other account commands); `customerGroupId` must be present — a group id or an explicit `null` to clear. A group that is not the active company's is `422 customer_group_not_found` (never named); a passive group is `409 customer_group_inactive` unless it already is the account's group (then a no-op). A passive group keeps its existing assignments **and their price** (SAT-D77, Sinan 2026-10-28, EK12 #853): passive only closes the group to new assignments. |

Common to every command: company-wide permission (`counterparty.customer-groups.manage` for the list,
`counterparty.accounts.customer-group.assign` for the account, plus `counterparty.parties.read`), measured first and
re-measured before the write; one `Idempotency-Key` (stored 204/404/409/422 answers replay); correlation/causation on
the stored execution and the audit; one audit event per real change (`counterparty.customer-group.created|renamed|
active-state.changed.v1`, `counterparty.company-account.customer-group.changed.v1`). Both permission names are
registered and Critical-free, **assigned to no role** (human gate).

**Read port.** `ICounterpartyAccountCustomerGroupSourceV1.GetAuthorizedAsync(companyId, companyAccountId)` answers
`Found` (with `CustomerGroupId` or null, the group's active flag and the account version), `NotFound`, `Denied` (context
is not the requested company, or no company-wide `counterparty.parties.read`) or `Unavailable` (any owner failure).
Consumers treat Denied/Unavailable as "could not be read" (SAT-D58 fail-closed), never as "no group". A passive group's
existing assignment is a usable `Found` group (SAT-D77): its price still applies; `CustomerGroupIsActive = false` is
information only. Counterparty does
not reference Product or Sales; the price list's CustomerGroup scope consumes this port in its own slice.

Migration `20261027202534_AddCounterpartyCustomerGroups` (generated with `dotnet ef`): rollback is refused with
`51091` while any group or assignment exists; with an empty list it drops the table and the all-null column.

Screens: the Cari card's account section (`src/frontend/goymen-erp-web/src/cari/CariCustomerGroupPanel.tsx`) and the
company list `/cari/musteri-gruplari` (`CariCustomerGroupsPage.tsx`), linked from the Cari list and card and mounted
under the Cari list capability (its read needs exactly `counterparty.parties.read`). Drawing it under the Ayarlar
sidebar group needs its own server shell capability (a Cari owner-contract change) and is left to that step.

## SAT-D102 / SAT-D119 / SAT-D120 — customer e-belge status and e-Fatura scenario (Sinan, 2026-10-28 and 2026-10-31; `SINAN_KARARLARI_2026-10-28_SATIS_EK13.md`, `…_2026-10-31_SATIS_EK17.md`)

**Owner and the CompanyId exception.** SAT-D119 makes the customer's e-belge status a fact of the customer's VKN/TCKN,
shared by every Göymen company. Counterparty owns it as ONE group-level record per tax identity number,
`counterparty.CustomerEDocumentProfiles` (`CustomerEDocumentProfile`): status, when/who/in which company it was last
checked, and the e-Fatura scenario override. This table deliberately has **no `CompanyId` tenant key and no query
filter** — the same narrow, documented group-wide exception as `Parties` (DEC-CAR-001). The exception is held narrow by
these rules:

- **Reach only through the caller's own account.** Every read and command first measures the company-wide permission,
  then requires the ACTIVE company's `CompanyPartyAccount` for the requested party (`CompanyId == server company`); only
  then is the party's VKN read and the shared row resolved. No account → 404 / port `NotFound`; the VKN is not even read.
  No list, search or "by VKN" route exists, so a company can reach a profile only for a customer it already holds.
- **Company-private rows never leak.** The shared row carries only status, check time, checker, checking company and
  override. Accounts, groups, contact data and every other company-scoped row stay behind their CompanyId filter.
- **The write guard** forbids deleting a profile and changing its id or VKN, requires a resolved company context, and
  refuses a newly written checking company other than the active one (a check is always recorded in the writing company).
- **The checking company is not a tenant key.** `EDocumentStatusCheckedInCompanyId` (FK to the company) only decides who
  sees the checker (below).

| Rule | Behaviour |
|---|---|
| Status | `Unknown` (0, never inferred) / `EInvoiceTaxpayer` (1, wire `EInvoice`) / `EArchive` (2). A known status carries the server time, the checker's actor id and the checking company; Unknown carries none of them (check constraint `CK_CustomerEDocumentProfiles_Status`). |
| Read | `GET /api/v1/counterparties/{partyId}/company-account/e-document` → `taxIdentityNumberPresent`, `status`, `statusCheckedAtUtc`, `statusCheckedInActiveCompany`, `statusCheckedByDisplayName`, `scenarioOverrideCode`, `evaluatedOn` (Europe/Istanbul business day), the active company's Settings `scenarioCodes {state, codes}` and `settingsDefault {state, scenarioCode}`, `effectiveScenario`, the fence `version` + `profileToken`, `viewer {canUpdate}`. |
| Fence (review P2-1) | The PAIR the read returned: `version` (the shared PROFILE version as decimal text; `"0"` = no profile yet, the first write creates it) and `profileToken` (opaque: SHA-256 over the party's VKN and the profile's id, or "none"). Commands send both (`expectedVersion`, `expectedProfileToken`). Another profile than the one read — e.g. after the party's VKN changed — is 409 `version_conflict` even when the numbers agree, so a stale client can never overwrite another taxpayer's record (ABA). The token goes only to a reader who already sees the card's VKN, so today it reveals nothing beyond the reader's own card; it is an UNKEYED hash, though, and with no profile it is a function of the VKN alone (a 10/11-digit space is searchable), so it must not be logged, snapshotted or shown elsewhere — a server-keyed HMAC is a follow-up to land before a consumer (API-32) stores it. |
| Record check | `PUT …/e-document/status` `{expectedVersion, expectedProfileToken, status}` → 204. A known status always records a new check (time + checker + company move, version moves, audited) even when unchanged; `Unknown` resets; Unknown → Unknown is a fenced no-op. |
| Scenario override | `PUT …/e-document/scenario` `{expectedVersion, expectedProfileToken, scenarioCode}` (must be present; `null` clears). A NEW code must be in the ACTING company's Settings list in force today: no list → 422 `einvoice_scenario_code_list_missing`; not listed → 422 `einvoice_scenario_not_listed`; Settings unreadable → platform 503 `service_unavailable`, nothing stored (retry with the same key). Re-sending the stored code is a no-op. Lexical shape `^[A-Z][A-Z0-9_]{0,31}$` (check constraint). |
| Settings (SAT-D120) | The code list starts with the standard GİB/UBL-TR set `TEMELFATURA, TICARIFATURA, EARSIVFATURA, IHRACAT` (reviewed, effective-dated catalog for GDC/GSP/GIN, Settings README). The **default stays empty** (SAT-D102), so a customer without an override is `Unresolved`. |
| Effective scenario | One rule (`CounterpartyEInvoiceScenarioResolverV1`), evaluated per reading company: override if present AND listed in that company's list → `Resolved/CustomerOverride`; an override the list does not carry → `Unresolved/CustomerOverrideNotListed` (never falls back to the default); no override → the Settings default or `Unresolved/SettingsDefaultNotSet`; Settings unreadable → `Unavailable`. Whether status and scenario fit (e.g. `EARSIVFATURA` on an `EInvoice` customer) is the invoice consumer's rule. |
| Passive account | ASSUMPTION-CARI-EDOC-4 (below): the read works (`accountIsActive: false`, the screen is read-only); both commands are 422 `e_document_account_inactive` and nothing is stored. |
| No VKN | A party with no VKN/TCKN cannot have a profile: the read shows `taxIdentityNumberPresent: false`, Unknown, Unresolved, `profileToken: null`; both commands are 422 `e_document_tax_identity_required` and nothing is stored. |

**Who checked (review P3-1, the more private reading of EK17).** EK17 calls the sharing of the checker a reversible
interpretation. This slice shares the CHECK (its existence and date are visible group-wide — the SAT-D119 trade-off: a
company that opens a card with a VKN learns that the VKN was checked somewhere in the group and when) but NOT the
checker: only a reader of the company the check was recorded in gets `statusCheckedInActiveCompany: true` and the
checker's display name (Identity directory, MOD-08; null when it cannot be resolved — the raw id is never shown). Other
companies get `false` and the card says "başka bir grup şirketinde kontrol edildi". The same holds for the audit trail
(review B-P2-1): an audit image written under a company other than the checking one carries the check time and
`EDocumentStatusCheckedInActingCompany: false`, with the checker's user id and the checking company written as `null`;
only the checking company's own audit rows carry them. Whether the checker should be shown to the other companies is
NEEDS-SINAN-5.

**Reversible assumptions (EK17 "Açık kalanlar" left these to this K3 PR).** Each is fail-closed and can be changed by a
later decision without data loss:

- **ASSUMPTION-CARI-EDOC-1 — sharing key.** The key is the normalized VKN/TCKN string of the party (the AT-009 value
  object's canonical 10/11 ASCII digits). Different Party/branch cards that carry the same number therefore share one
  profile. Reason: the e-belge status is the GİB taxpayer's, and GİB keys it by the number; AT-009 already allows the same
  number on several cards as a warning. NEEDS-SINAN-4 asks whether this is intended or the key should be a single Party.
- **ASSUMPTION-CARI-EDOC-2 — TCKN and no number.** A TCKN is a key exactly like a VKN (a natural-person taxpayer). A
  customer with NO number (final consumer, e-Arşiv) gets no profile: the commands are 422 and nothing is stored, so no
  status is ever attached to an unidentifiable customer. Reason: without a number there is nothing to share and nothing GİB
  could confirm.
- **ASSUMPTION-CARI-EDOC-3 — VKN change (OPEN-030).** The status follows the number: after a party's VKN changes from X
  to Y (AT-009 maker-checker), its card reads Y's profile (Unknown if Y was never checked); X's profile stays with X as it
  is — not moved, not merged, not deleted (another card may still carry X). A client that read X and posts after the
  change gets 409 through the profile-bound fence above. Reason: SAT-D119 "VKN'ye bağlı tek olgu".
- **ASSUMPTION-CARI-EDOC-4 — passive account.** A passive account of the acting company reads the shared profile but
  does not change it (422 `e_document_account_inactive`, stored and replayed like every other refusal; the screen offers
  no form). Reason: the profile is shared by the whole group, and a company that closed its relationship with the
  customer should not move another company's record; reactivating the account reopens the commands.

Common to both commands: company-wide `counterparty.accounts.e-document.update` (registered, not Critical, **assigned to
no role** — human gate; deliberately not `counterparty.parties.update.basic`) plus `counterparty.parties.read`, measured
first and re-measured before the write; one `Idempotency-Key` per company (stored 204/404/409/422 replay; the same key in
another company is a separate command); correlation/causation; one audit event per real change,
`counterparty.customer-e-document.status.recorded.v1` and `counterparty.customer-e-document.e-invoice-scenario.changed.v1`,
entity `Counterparty.CustomerEDocumentProfile` / the profile id; the VKN is never written to the audit payload or logs.
The first create of a VKN's profile runs in one transaction behind an `UPDLOCK, HOLDLOCK` key-range lock on the VKN
(review B-P2-2): a concurrent creator — possibly another company — waits, then sees the winner's row and gets 409
`version_conflict`, so the unique index `UX_CustomerEDocumentProfiles_TaxIdentityNumber` is not hit and SQL Server's
duplicate-key message (which names the number) is never raised or logged.

**Audit trail (review P3-2).** The audit event is written in the ACTING company (the platform rule: every audit row has
its company). A change made by company B to a profile company A also reads therefore appears in B's trail, not in A's.
A cross-company trail of one profile, readable by its profile id, is a follow-up.

**Read port.** `ICounterpartyAccountEDocumentProfileSourceV1.GetAuthorizedAsync(companyId, companyAccountId,
effectiveOn)` resolves the account → its party's VKN → the shared profile and answers `Found` (status, check time,
override, effective scenario, `ProfileVersion` — the shared PROFILE version, never the account's — and `ProfileToken`),
`NotFound`, `Denied` or `Unavailable` (fail-closed). Intended consumer: the Sales invoice draft (API-32, S5 follow-up),
which must refuse an e-Fatura draft while the status is Unknown or the scenario is not `Resolved`, and judge the
status/scenario fit itself. It is not wired into Sales in this slice.

Migration `20261031143822_AddCustomerEDocumentProfiles` (generated with `dotnet ef`): the group-level table, unique
VKN/TCKN index, the checking-company foreign key and four check constraints (VKN digits, version, status/check
consistency, override shape); nothing seeded. Rollback is refused with `51122` while any profile exists; with an empty
table it drops the table. Forward-fix plan otherwise: keep the additive table and correct with a new migration.

Screen: the Cari card's account section (`src/frontend/goymen-erp-web/src/cari/CariEDocumentPanel.tsx`).

## ALS-D111 / ALS-D113 / ALS-D97 — official legal name (maker-checker) and trade name on the Cari card (F-027)

ALS-D111 + ALS-D113 replace the one-step ALS-D95/ALS-D110 path: the retired `PUT …/legal-name` and its permission
`counterparty.parties.legal-name.update` no longer exist (no role or seed held it).

| Rule | Behaviour |
|---|---|
| Read | `GET /api/v1/counterparties/{partyId}/legal-name` → `partyId`, `companyId`, `code`, the PARTY `version` as decimal text, `legalName`, `pendingChange`, `lastDecidedChange` (`id`, `status` pending/approved/rejected, `currentLegalName`, `proposedLegalName`, `reason`, `requestedBy`, `requestedAtUtc`, `decidedBy`, `decidedAtUtc`, `decisionNote`), `viewer {canPropose, canApprove, isRequesterOfPending}`. |
| Propose | `POST …/legal-name/change-requests` `{expectedVersion, proposedLegalName, reason}` → 204 under the company-wide `counterparties.legal_name.propose` plus `counterparty.parties.read`. **The legal name does not change.** 409 `legal_name_unchanged` (same name), `legal_name_change_pending` (one pending request per party and company; a unique filtered index decides a race), `version_conflict`. |
| Decide | `POST …/legal-name/change-decisions` `{expectedVersion, changeRequestId, decision: approve\|reject, note?}` → 204 under the company-wide `counterparties.legal_name.approve` plus `counterparty.parties.read`. One approval is enough. The proposer is refused even holding both names (409 `legal_name_self_decision`; the database check refuses `DecidedBy = RequestedBy` too). A decided request is 409 `legal_name_change_not_pending`. An approval of a request whose party version or legal name moved since the request is 409 `legal_name_change_stale` (it can still be rejected). Approval applies the proposal, moves the PARTY version once and appends a dated identity revision (KLN-D38 (3)). |
| Idempotency | One Idempotency-Key per command; stored terminal answers replay for the same key and body; another body is 409 `idempotency_conflict`. |
| Audit | `counterparty.party.legal-name.change-requested.v1` (request snapshot), `…change-approved.v1` on the party (`BeforeJson`/`AfterJson` `{LegalName, Version}`, `ApprovalContextJson` with requester and decider), `…change-rejected.v1` on the request. Logs never carry the name. |
| Persistence | Table `counterparty.PartyLegalNameChangeRequests` (company-scoped, query-filtered; immutable request fields; never deleted). Migration `AddCounterpartyLegalNameChangeRequests` — Down refuses with THROW 51847 while a request exists (forward fix); empty, it drops the table. |
| Permission | Both names are registered in the central catalogue (company-wide only, not Critical). **Registering grants nothing**: no role, seed or user holds them. Intended personas (ALS-D111): Muhasebe Uzmanı proposes; Muhasebe Müdürü or GM approves. The grant is a human gate. Until then both commands are 403 and the screen shows the legal name read-only. |
| Trade name (ALS-D97) | Unchanged: `…/trade-name` under `counterparty.parties.update.basic`, fenced on the same PARTY version. VKN/TCKN, MERSİS and IBAN stay in the CARI-DEC-004 maker-checker flow. |

## F-027 / DEC-CAR-003 / CARI-AC-016 — making a company cari account passive (ALC-S11)

No separate approval: the existing `PUT /api/v1/counterparties/{partyId}/company-account/active-state` command is the
passive action. It already carries `counterparty.accounts.status.update` (no new permission, no new grant), a 1-1000
character reason, `expectedVersion` (409 on a stale version), `Idempotency-Key` replay and the
`counterparty.company-account.active-state.changed.v1` audit event. ALC-S11 adds one outbox row in the same save, so the
account change, the command execution, the audit event and the event commit or roll back together.

| Event | Payload | When |
| --- | --- | --- |
| `counterparty.party.deactivated.v1` (schema 1, `CounterpartyPartyDeactivatedOutboxV1`) | `{companyId, partyId, reason, version}`: the company, the group party, the trimmed reason and the account version after the change | Only on a real active → passive change of the company account. A passive → passive save, a reactivation, a refusal (400/403/404/409) and a replay write nothing. |

The row lives in the module's own append-only `[counterparty].[OutboxMessages]` (company-scoped query filter, company
foreign key, `ISJSON` and envelope checks, unique `(CompanyId, EventType, AggregateId, Sequence)` with
`Sequence = AggregateVersion = account version`, so one account version yields at most one event). Update/delete and
another company's row are refused before the database call. Persisting is not publishing: no dispatcher reads this
table yet (consumers satis, alis_cari, finans are a follow-up).

Migration `20261115132003_AddCounterpartyOutbox` (generated with `dotnet ef`): rollback is refused with `51441` while any outbox
row exists; with an empty table it drops the table. Forward-fix plan otherwise: keep the additive table and correct with
a new migration.

## F-027 / EK-18 #76-#77 — duplicate party merge (ALC-S12, `SINAN_KARARLARI_2026-10-21.md`)

A duplicate Cari party is merged into a surviving party at group level. Party is global, so the approval reaches every
company that holds a card of either party.

- `GET /api/v1/counterparties/{partyId}/merge` — the card's code, name and PARTY version (decimal text), the same-VKN/TCKN
  candidates the active company holds (unmerged, each with its version), `mergedInto` when the card was merged away
  (`code` only when the active company also holds the survivor) and `viewer.canApproveMerge`.
- `PUT /api/v1/counterparties/{partyId}/merge` — body `{mergedPartyId, expectedVersion, mergedPartyExpectedVersion, reason}`;
  204 on success. Needs `counterparty.parties.merge.approve` and `counterparty.parties.read`, company-wide, in EVERY
  company that holds a card of either party (measured first, re-measured before the single save). A duplicate in a
  company the actor cannot reach is the same 404 as an unknown one.

`counterparty.parties.merge.approve` is a catalogue registration only (#76): not Critical, no shipped role or seed
carries it; the group-manager grant is a human gate. One `Idempotency-Key` (204/404/409 replay); both PARTY versions are
fenced (the survivor through a no-change predicate on its row). Refusals: `version_conflict`, `party_already_merged`,
`party_merge_target_merged`, `party_merge_tax_identity_mismatch` (two different VKN/TCKN values; open policy, see below).

In one transaction: the duplicate becomes passive and points at the survivor for good (`[Parties].[MergedIntoPartyId]`,
check `CK_Parties_MergedInto`), one append-only `[counterparty].[PartyMerges]` record (unique per merged party, no update
or delete), one audit event `counterparty.party.merged.v1` in the approving company and one outbox row per holding company:

| Event | Payload | When |
| --- | --- | --- |
| `counterparty.party.merged.v1` (schema 1, `CounterpartyPartyMergedOutboxV1`, aggregate `Counterparty.PartyMerge` = merge id, sequence 1) | `{companyId, mergeId, survivorPartyId, mergedPartyId, mergedPartyVersion, approvalCompanyId}`; the reason stays in the approving company's record and audit | One row for each company holding a card of either party. A refusal or a replay writes nothing. |

Existing documents stay on the merged card and their party is never changed (KLN-D77); an open balance moves to the survivor
only with the separate transfer voucher (KLN-D72). This command moves no company account, balance or document. There is no unmerge (#77): a wrong merge is corrected forward with a new card and reversed links,
keeping the source ids and the audit trail.

Migration `20261115165158_AddCounterpartyPartyMerge`: Up is pure DDL (nullable column, self foreign key,
filtered index, new table). Rollback is refused with `51453` while any merge record or merged party exists; with no merge
it drops the table and the column. Forward-fix plan otherwise: keep the additive schema and correct with a new migration.

Open (NEEDS-SINAN): a separate request/maker step before the approval; one group-level authority instead of the grant in
every holding company; moving the duplicate's accounts/balances; merging two different VKN/TCKN values; notifying all
group companies instead of the holding ones.

## ALS-D99 / ALS-D100 / ALS-D101 — deactivation warning, group-wide deactivation (ALC-F1, F-SC23; Sinan, 2026-11-15)

| Rule | Behaviour |
| --- | --- |
| Warning (ALS-D99) | `GET /api/v1/counterparties/{partyId}/company-account/deactivation-warning` (permission `counterparty.accounts.status.update`, company-wide) → `companyId`, `partyId`, `accountVersion` (decimal text), `isActive`, one line per owner kind in fixed order (`finance-open-balance`, `sales-open-documents`, `purchasing-open-documents`) with `outcome` `clear` / `open` (with `openItemCount`, counts only, never amounts) / `denied` / `unavailable`, and `acknowledgementRequired` (any line not `clear`). |
| Owner ports | Each line comes from exactly one `ICounterpartyDeactivationExposureSourceV1` the API host registers over the owner's own read contract (Finance party balance, Sales open documents, Purchasing open orders). Counterparty never reads those tables. **No source is registered yet (NEEDS-PORT)**: a missing, duplicated, failing or malformed source reads `unavailable`, which is a warning to acknowledge, never a silent "nothing open". |
| Command | The existing `PUT …/company-account/active-state` takes `exposureWarningAcknowledged`. On an active → passive change the server re-reads the warning (the client's preview is never trusted); when it is not clear and the flag is missing the answer is 422 `deactivation_warning_acknowledgement_required`, **not stored** (the same key can be retried with the flag) and not audited. The warning never blocks; the 1-1000 character reason stays mandatory. |
| Audit | The deactivation audit's `AfterJson` adds `DeactivationWarning {Scope, Shown, AcknowledgementRequired, Acknowledged, Items[{Kind, Outcome, OpenItemCount}]}`. |
| Group (ALS-D100) | `GET …/{partyId}/group-deactivation-preview` and `POST …/{partyId}/group-deactivation` `{targets[{companyId, expectedVersion}], reason, exposureWarningAcknowledged}` → 200 with one outcome per named company (`deactivated`, `already-passive`, `version-conflict` + `currentVersion`, `not-found`, `forbidden`, `warning-acknowledgement-required`, `idempotency-conflict`, `failed`) plus `not-requested` for every reachable company whose account is still active. Each company runs as its own command in its own scope (own expected version, own key derived from the request key and the company, own audit, own `counterparty.party.deactivated.v1` event, own transaction); one company's failure never rolls back another. Companies the actor cannot reach are never disclosed. |
| Group permission | `counterparty.parties.group-deactivate`: separate from the per-company name, company-wide only, not Critical, checked in the origin company and again in every target company. **Registered, not granted**: giving it to the personas the decision names is a human gate. Until then every group call is 403. |
| Tolerance close (ALS-D101) | Not implemented here: the tolerance belongs to Purchasing (API-95 provider) and its value is an OPEN-004 policy; the line close keeps its mandatory reason until that provider exists. |

No migration: the command reuses the existing account, command-execution, audit and outbox tables. The group screen is
a follow-up (it needs a new shell capability); the frontend carries its decoders and transport (`src/cari/deactivationWarning*.ts`).


## W8 SQL constraint repair — identity history Unicode value

`20261118165020_RepairPartyIdentityRevisionTaxNumberFormat` was generated with EF Core 10.0.8.
`PartyIdentityRevisions.Value` remains Unicode for Turkish legal names. Its tax-number branch now checks
10/11 ASCII digits with `DATALENGTH = 2 * LEN`; ordinary varchar tax-number columns keep their original check.
Up replaces only this check constraint; no column or data is changed. Down first refuses with **THROW 51799**
while any tax-number history (`Attribute = 1`) exists, then restores the previous constraint. With only legal-name
history or an empty table the guard passes. Existing tax history is retained; use a reviewed forward fix instead.
The model, ASCII/trailing-space SQL regression and Down guard evidence remain subject to the final K3 review.

## WP7-2 — Work inbox sources (AI-D31/AI-D32)

Read-only `IWorkInboxSourceV1` sources: `counterparty.tax-identity-change.v1` (pending VKN/TCKN change requests;
`counterparty.parties.tax-identity.approve` + `counterparty.parties.read`, company-wide; maker = requester) and
`counterparty.legal-name-change.v1` (pending legal name change requests; `counterparties.legal_name.approve` +
`counterparty.parties.read`; maker = proposer). Both flag a request prepared against a party version that moved since. The
tax numbers are never put into the inbox. The party merge (`ApproveCounterpartyPartyMergeV1`) is a single-step approved record
with no pending state, so it has no inbox source: nothing waits for a decision.
## FNS-D121 / FNS-D122 — IBAN list on the Cari card (Sinan, 2026-11-22/23) — K3

The Counterparty owner keeps each party's IBAN list in `counterparty.PartyIbans` (IBAN, bank name, optional description;
versioned, audited). FNS-D122: an IBAN of any registered country passes ISO 13616 — the per-country length table of
`IbanRegistryV1` (BuildingBlocks, source: SWIFT IBAN Registry) plus mod-97; a Turkish IBAN keeps `TR` + 24 digits. An
unknown country, a wrong length and wrong check digits are refused with their own codes
(`counterparty_party_iban_country_unknown`, `_length_invalid`, `_check_digits_invalid`; malformed text `_invalid`). The
value is stored normalized (no spaces, upper case, `varchar(34)`); the SQL check keeps the shape and the TR rule. Personal data class Confidential (AI-D42: `iban` in `CounterpartyAiRelease`).

| Part | What |
|---|---|
| Permissions | `counterparty.party-ibans.read`, `counterparty.party-ibans.manage` (company-wide, no grant) |
| Endpoints | `GET/POST /api/v1/counterparties/{partyId}/ibans`, `POST …/ibans/{ibanId}/deactivate` (expected version + reason) |
| Skeleton | Fence, Idempotency-Key replay, expected version, one save of row + command record + audit (`counterparty.party-iban.added.v1`, `.deactivated.v1`) |
| Rules | One active row per (company, party, IBAN); deactivation is the only change (version 1 → 2); no delete |
| Migration | `20261123075528_AddPartyIbans`; Down refuses with **THROW 52252** while rows exist (forward fix) |
| Read port | `ICounterpartyPartyIbanSourceV1` answers Finance's statement IBAN question (active rows, same company) |

Shell (Counterparty 1.6): controls `cari.party-ibans.read` and `cari.party-ibans.manage` inside C-03 (same route,
context and scope as the detail; declarations grant nothing). The Cari detail draws the panel only with the read control
and its add/deactivate controls only with the manage control; the API re-checks each request. The two disposable C-01
envelopes and the CARI-ACCEPTANCE-006 profile keep both controls closed/outside. The screen pre-checks only the ISO 13616
shape and check digits; the country length table stays the server's.
Real SQL facts are written and NOT_RUN locally.
## P2-c — Cari opening batch (YOL-D51, YOL-D55, KIM-D60/D61/D62/D65) — K3

The preparer uploads the `counterparties` opening template; the plan groups lines by tax identity and gives each group one
action (Create, Link to this company, Map to the existing account). Another person approves or rejects the whole file;
the approval re-plans first and refuses a changed plan. Design: `docs/delivery/ACILIS_VERISI_TASARIMI_v1.md` (P2-c).

| Part | What |
|---|---|
| Permissions | `counterparty.parties.create` + `counterparty.parties.read` (prepare; read every batch of the company, not only the reader's own); `counterparty.opening-batches.approve` (decide, review, continue, exclude; company-wide, not Critical, no grant) |
| Endpoints | `POST /api/v1/counterparties/opening-batches/preview`, `POST …/opening-batches`, `GET …/{id}`, `GET …/{id}/lines`, `GET …/review-queue`, `GET …/{id}/review`, `GET …/{id}/review/lines`, `POST …/{id}/decision`, `GET …/{id}/pending-lines`, `POST …/{id}/exclusions` |
| Tables | `counterparty.OpeningBatches`, `OpeningBatchLines`, `PartySourceIdentities`; `Parties.TaxOffice`, `Parties.ForeignTaxCountryCode/ForeignTaxNumber`; filtered unique `UX_CompanyPartyAccounts_ExternalIntegrationCode` |
| Rules | Maker ≠ checker (BIN2 check); expected version + content hash; at most 500 groups per apply (the batch stays "incomplete" and is continued); a source record is mapped once per company; rejection releases the lines; write guard refuses deleting a batch or editing a stored line or source identity |
| Migration | `20261203073540_AddCounterpartyOpeningBatches`; Down refuses with **THROW 52541** while batches, source identities, tax offices or foreign tax identities exist (forward fix) |
| Before Up (`AddCounterpartyOpeningBatches`) | The filtered unique index fails (SQL error 1505) if a company already holds one integration code on two accounts. Run `SELECT [CompanyId], [ExternalIntegrationCode], COUNT(*) FROM [counterparty].[CompanyPartyAccounts] WHERE [ExternalIntegrationCode] IS NOT NULL GROUP BY [CompanyId], [ExternalIntegrationCode] HAVING COUNT(*) > 1;` first; any row is cleared by a human decision before the migration, never by the migration |
| Migration (KIM-D77) | `20261203203019_AllowForeignTaxCountryWithoutNumber` relaxes `CK_Parties_ForeignTaxIdentity` and `CK_OpeningBatchLines_Text` so a foreign country may stand without a number (a number never without a country); Down refuses with **THROW 52542** while a Cari or an opening batch line keeps a country without a number (forward fix), then restores the pair checks |
| Migration (KIM-D80, P2-c3) | `20261204123404_AddForeignTaxIdentityChangeRequests` adds `counterparty.PartyForeignTaxIdentityChangeRequests` (checks `CK_PartyForeignTaxIdentityChangeRequests_Status/Current/Proposed/Differs/Decision/Text`, Restrict FKs to the Party and the company, the filtered unique pending index; every check term is TRUE or FALSE, so no NULL comparison lets a row through, and the write guard keeps a request born pending and decided once). Down refuses with **THROW 52544** while any change request exists (its maker-checker history would be lost; forward fix); an empty table rolls back freely |
| Migration (KIM-D79) | `20261204050432_RequireSingleTaxIdentityKind` adds `CK_Parties_SingleTaxIdentity` (`[TaxIdentityNumber] IS NULL OR [ForeignTaxCountryCode] IS NULL`). Up first refuses with **THROW 52543** while a Cari already carries both kinds: which one stays is a human correction, never the migration's. Down only drops the check (no value loses its meaning), so it rolls back freely |
| Opening file and tax identity kinds | KIM-D79: a line giving a VKN/TCKN and a foreign identity is a line issue `tax_identity_kind_conflict` (a placeholder VKN stays its own `tax_identity_placeholder` issue only); a stored line holding both (stored before the rule) makes the approval stale with that line. KIM-D81: a placeholder foreign number (`1111111111`, `2222222222`, `11111111111`) counts as blank: the line is stored with its country alone and the warning `foreign_tax_number_placeholder_ignored`; a placeholder stored before KIM-D81 is applied as blank too |
| Migration (KIM-D92) | `20261204202344_AddCompanyPartyAccountPurchaseIntegrationCode` adds the nullable `CompanyPartyAccounts.ExternalPurchaseIntegrationCode` (nvarchar(128)) and its filtered unique `UX_CompanyPartyAccounts_ExternalPurchaseIntegrationCode` (`CompanyId`, code; `IS NOT NULL`). KIM-D102: Up then moves the stored codes by the role rule of the opening file in one statement — an account with the Supplier role gets its code as the purchase code and keeps it as the sales code only with the Customer role too; an account with neither role keeps it as the sales code; a moved account gets a new version; no audit event (a migration has no actor). Down refuses with **THROW 52545** while any account holds a purchase code (forward fix); an empty column rolls back freely |
| Opening file and Mikro codes (KIM-D92/KIM-D101/KIM-D103) | A line's role picks the field of its code: a Customer line gives the sales code, a Supplier line the purchase code, a line with both roles gives both fields its one code; the group's first such line gives each field (KIM-D61). A Tolling line must also carry Customer and/or Supplier (who invoices whom: Mikro 120 / 320), else the issue `direction_role_required`. A code that differs from the field's code is recorded on the source alone with the warning `integration_code_not_kept`. A stored code of the account stays (each field is set only when blank). A code another account of the company holds in either field is the issue `integration_code_taken`. A stored line with Tolling alone (stored before KIM-D103) makes the approval stale with that line (`direction_role_required`). Each field is unique per company by its own index; that a code is not held in the other field of another account is checked by the command and the plan only, not by the database (a concurrent write to the two fields is a known limit, recorded as a follow-up) |
| Card roles (KIM-D104) | Create (`POST /api/v1/counterparties`) and link (`POST …/{partyId}/company-account`) refuse a role set that carries Tolling without Customer or Supplier: 400 `direction_role_required`, nothing is stored and no idempotency result is kept. No role at all stays valid. An account stored before the rule keeps its roles until they are edited: `CompanyPartyAccount.SetRoles` and `AddRoles` apply the rule to the resulting set (there is no role-edit command yet). The rule is one function, `PartyRoleRules.LacksDirection`, shared with the opening file (KIM-D103). There is no database check, because stored rows may predate the rule. |
| Service role removed (KIM-D114/KIM-D118) | The roles are Customer (1), Supplier (2) and Tolling (4); a service bought makes the party a Supplier, a service sold a Customer. The former Service flag (8) is refused everywhere: create/link body 400 `validation_failed`, `role=Service` list filter 400, opening file `roles` value `Service` → line issue `roles_invalid`, domain `ArgumentOutOfRangeException`. OpenAPI `PartyRole` is 0..7 with allowed flags 1, 2, 4. The AI tool `counterparty.role-counts.v1` gives four owner counts (no `serviceCount`; output@2). Finance `FinancePartyAccountRoles` has no Service flag. Past audit payloads that name `Service` stay as written (history). |
| Migration (KIM-D114/KIM-D118) | `RemoveServicePartyRole` narrows `CK_CompanyPartyAccounts_Roles` to `[Roles] BETWEEN 0 AND 7` and the roles part of `CK_OpeningBatchLines_Identity` to `BETWEEN 1 AND 7`. Up first refuses with **THROW 52546** (company party accounts) or **THROW 52547** (opening batch lines) while a row carries Service (8) without Customer or Supplier; the message lists up to 15 of them (account and party ids, or batch id and line number) — their direction is Sinan's to give, never guessed. Then it clears flag 8 on every other row (Customer/Supplier/Tolling stay; a cleared account gets a new version; no audit event, a migration has no actor) and narrows the checks. Down only widens the checks back to 0..15 / 1..15; the cleared flag is not restored (forward fix) |

Shell (Counterparty 1.10): `cari.opening-batches.prepare` and `cari.opening-batches.approve`; the declarations grant
nothing and the API re-checks each permission.

P2-c2 (KIM-D60/D62/D65) on the Cari card: the detail account carries `externalIntegrationCode` (the accounting
program's code of the account, shown with the Cari read permission as "Muhasebe programı (Mikro) cari kodu"); the tax
identity panel shows and edits the tax office and shows the foreign tax identity (country, and the number when there is
one). KIM-D72: the integration code is edited on the card with `PUT /api/v1/counterparties/{partyId}/integration-code`
under `counterparty.accounts.integration-code.update` (registered, not granted). KIM-D92: that code is the Mikro sales
(customer) code; the account also carries `externalPurchaseIntegrationCode`, the Mikro purchase (supplier) code, edited
with `PUT /api/v1/counterparties/{partyId}/purchase-integration-code` under the same permissions (KIM-D105, Sinan
2026-12-04, Issue #1189 7427393815) and with the same answers. Each field is unique in the company; a code another account holds in either field is refused 409
`integration_code_taken`, while one account may hold the same code in both (KIM-D101). KIM-D73/KIM-D77: the foreign identity
is entered on the card as in the "Foreign tax identity" row above; KIM-D80 (P2-c3): a stored one is changed or removed
by the maker-checker request in the "Foreign tax identity change or removal" row.

## Grup şirketi bağlantısı (WP14, YOL-D31)

`Party.GroupCompanyId` cari kartının hangi Göymen grup şirketi olduğunu tutar (grup geneli; cari gibi bütün şirketlerde aynı).
Grup içi işlem dökümü grup şirketini **yalnız** bu bağlantıyla tanır; VKN eşleşmesi grup şirketi saymaz.

- `GET /api/v1/counterparties/{partyId}/group-company-link` (`counterparty.parties.read`): bağlantı, PARTY sürümü, izin bilgisi.
- `PUT …/group-company-link` (`counterparty.parties.group-company-link.update` + read; kayıtlı, **kimseye verilmedi**):
  `{ expectedVersion, groupCompanyId | null }`; tek Idempotency-Key, PARTY sürüm çiti, gerçek değişiklikte bir audit olayı
  (`counterparty.party.group-company-link.changed.v1`), aynı değer no-op. Hedef Organization'ın şirket yaşam döngüsü
  okumasında etkin bir şirket değilse 400; dizin bağlı değilse 503.
- Okuma portu `ICounterpartyGroupCompanyLinkReadPortV1` bütün bağlantıları verir (yetki taşımaz, yazmaz).
- Migration `AddPartyGroupCompanyLink`: nullable kolon, filtreli indeks, `organization.Companies`'e Restrict FK. Down guard
  **52271** bağlantılı cari varken reddeder (forward fix); bağlantı yoksa geri alınır. Party yazma koruması bu komutta yalnız
  `GroupCompanyId`, `Version`, `UpdatedAtUtc`, `RowVersion` değişimine izin verir.


## Pasif IBAN kanıtı NULL koruması

`20261129171245_RequireInactivePartyIbanEvidence`, pasifleştiren kişi ve gerekçe için SQL CHECK UNKNOWN boşluğunu kapatır. Up eksik geçmiş kanıtı `THROW 52495` ile reddeder; kayıtları kendiliğinden düzeltmez. Down, pasif IBAN varken güvenceyi zayıflatmamak için `THROW 52496` ile durur. Eski migration korunur; mevcut SQL fact'ı iki NULL reddi, legacy ön kontrolü ve transaction rollback ile geçmişin korunmasını kapsar. Gerçek SQL ve K3 kabulü bekler.

## Responsible person of a company account (AG-046)

`CompanyPartyAccounts.ResponsibleUserId` (nullable, no foreign key: users belong to Identity) names the person responsible
for the account in that company. `GET`/`PUT …/{partyId}/company-account/responsible` read and assign (or clear with an
explicit null) it; `GET …/responsible-candidates?q=` lists the company's active people for an assigner. The command needs
`counterparty.accounts.responsible.assign` (registered, granted to no role), the account version and an Idempotency-Key, and
writes one audit event per real change. The list parameter `responsibleToMe=true` keeps the signed-in user's own accounts;
the user is taken from the session, never from the request.

- The field is a filter, not a visibility rule: who may see a card is unchanged.
- **ASSUMPTION-AG046-1:** any active member of the company may be named responsible. A person who becomes passive stays
  recorded and is shown as passive, but is not newly assigned. An unanswered user directory decides nothing (503).
- Migration `20261222173233_AddCompanyPartyAccountResponsibleUser`: additive; Down refuses with `52641` while a person is recorded.
