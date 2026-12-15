#!/usr/bin/env python3
"""Contract of the selectable browser workflow (.github/workflows/browser-acceptance.yml).

The workflow reuses the C-01 disposable stack. Its artifacts are NOT C-01's, so they get their own
upload allowlist here; the privacy rules themselves are C-01's, loaded from
tools/validate_c01_e2e_contract.py unchanged (by path: the workflow runs tools with `python3 -I`,
which keeps the script directory off sys.path).

Stage 2: each suite runs under one capability profile, each with its own compose file:
- "c01-list-only": the canonical C-01 stack, validated by the canonical validator unchanged;
- "cari-staged": the same disposable envelope plus C01E2e__Profile=cari-list-detail;
- "normal": the same stack without the envelope, so the API serves its normal shell authority.
A suite compose model is mapped back to the canonical shape by exactly its profile's documented
difference and then checked by the canonical validator, so every canonical rule (Testing,
loopback-only ports, per-run disposable database, image digest, identities, labels) applies to
every profile; on top of that the API environment key set must be exact.
"""
from __future__ import annotations

import argparse
import base64
import binascii
import hashlib
import importlib.util
import json
import pathlib
import re
import sys
import xml.etree.ElementTree as ET

_C01_PATH = pathlib.Path(__file__).resolve().with_name("validate_c01_e2e_contract.py")
_spec = importlib.util.spec_from_file_location("validate_c01_e2e_contract", _C01_PATH)
assert _spec is not None and _spec.loader is not None
c01 = importlib.util.module_from_spec(_spec)
sys.modules[_spec.name] = c01
_spec.loader.exec_module(c01)

ContractError = c01.ContractError
require = c01.require

_S04_SAFE_FAILURE_CASE = (
    "S04-PL-03 below-floor pricing is saved pending and a different actor approves it once with a reason"
)
_SAFE_FAILURE_PROPERTY = "safe_failure_phase"
_S04_SAFE_FAILURE_PHASES = frozenset(f"s04_pl03_p{index}" for index in range(1, 8))
_UNSAFE_XML_DECLARATION = re.compile(br"<!\s*(?:DOCTYPE|ENTITY)\b", re.IGNORECASE)
_BOUNDED_ASCII = re.compile(r"^[\x20-\x7e]{1,64}$")
_MAX_JUNIT_BYTES = 2_000_000
_MAX_JUNIT_ELEMENTS = 20_000
_MAX_JUNIT_DEPTH = 16


class _BoundedJUnitTreeBuilder(ET.TreeBuilder):
    def __init__(self) -> None:
        super().__init__()
        self._elements = 0
        self._depth = 0

    def start(self, tag: str, attrs: dict[str, str]) -> ET.Element:
        self._elements += 1
        self._depth += 1
        require(self._elements <= _MAX_JUNIT_ELEMENTS, "S04 JUnit XML has too many elements")
        require(self._depth <= _MAX_JUNIT_DEPTH, "S04 JUnit XML exceeds the bounded depth")
        return super().start(tag, attrs)

    def end(self, tag: str) -> ET.Element:
        element = super().end(tag)
        self._depth -= 1
        return element

SUITES = ("smoke", "c03", "org03", "u02", "s03", "mfg", "fin01", "s04", "acc01", "l04", "pur01", "r14", "c02", "glass")
# s03 writes since S03 (#327): V2A-02 attempts a POST (nothing is stored, but it is no read-only run).
# glass (Premium Glass A-PG3): axe and contrast over the shell; it writes nothing.
READ_ONLY_SUITES = ("smoke", "c03", "glass")
_SUITE_PATTERN = re.compile(r"^[a-z0-9]+$")

PROFILES = ("c01-list-only", "cari-staged", "normal")
SUITE_PROFILES = {
    "smoke": "c01-list-only",
    "c03": "cari-staged",
    "org03": "normal",
    "u02": "normal",
    # S-03 v1 (#321): fail-closed evidence on the normal host (staged Sales screens, no grant).
    "s03": "normal",
    # MFG: the Manufacturing order screen, published on the normal host (MFG-UI-F; the staged profile of #323
    # retired).
    "mfg": "normal",
    # FIN-01: Finance's screens, published on the normal host (FIN-UI-1c; the staged profile of #332 retired).
    "fin01": "normal",
    # S-04 (SİPARİŞ, SALES-A1): the approval journey on the normal host over a gated synthetic draft.
    "s04": "normal",
    # ACC-01 (FİNANS): the Accounting screens are published on the normal host (ACC-V0c, after the acc01
    # acceptance on the staged profile), so the suite runs there and the acc-staged envelope is retired.
    "acc01": "normal",
    # CARI-NORMAL: the create/reopen journey runs on the NORMAL host, which is the whole point —
    # C-01's list-only envelope and c03's read-only multi-company detail journey are not acceptance for it.
    "c02": "normal",
    # L-04 (SİPARİŞ): Logistics is published after LOG-4b acceptance; the final journey runs on the normal host.
    "l04": "normal",
    # PUR-01 (SATINALMA): the published order list/detail and approval control run on the normal host.
    "pur01": "normal",
    # R14 (STOK): real opening-stock create/reopen against Product and Organization owner reads.
    "r14": "normal",
    # Premium Glass A-PG3 (SINAN-CEVAP #1189, 10 Dec 2026): the shell frame in three glass states, read-only; the
    # C-01 list-only host is enough, as for the plumbing smoke.
    "glass": "c01-list-only",
}
PROFILE_COMPOSE_FILES = {
    "c01-list-only": "infra/docker-compose.c01-e2e.yml",
    "cari-staged": "infra/docker-compose.browser-cari-staged.yml",
    "normal": "infra/docker-compose.browser-normal.yml",
}
PROFILE_SUITE_LABELS = {
    "c01-list-only": "C01-REAL-BROWSER-E2E-V1",
    "cari-staged": "BROWSER-SUITE-CARI-STAGED-V1",
    "normal": "BROWSER-SUITE-NORMAL-V1",
}
CANONICAL_SUITE_LABEL = PROFILE_SUITE_LABELS["c01-list-only"]
CARI_STAGED_PROFILE_KEY = "C01E2e__Profile"
CARI_STAGED_PROFILE_VALUE = "cari-list-detail"
# Each envelope profile's exact C01E2e__Profile value (C01E2eShellCapabilityActivation's profiles).
STAGED_PROFILE_VALUES = {
    "cari-staged": CARI_STAGED_PROFILE_VALUE,
}
# The disposable C-01 capability envelope, as the canonical compose file sets it on the API.
ENVELOPE_KEYS = (
    "C01E2e__EnableListCapability",
    "GOYMEN_ERP_C01_E2E_DISPOSABLE",
    "GOYMEN_ERP_C01_E2E_TESTED_COMMIT",
    "GOYMEN_ERP_C01_E2E_RUN_ID",
    "GOYMEN_ERP_C01_E2E_COMPOSE_PROJECT",
    "GOYMEN_ERP_C01_E2E_DATABASE_NAME",
    "GOYMEN_ERP_C01_E2E_REQUEST_EVIDENCE_PATH",
    "GOYMEN_ERP_C01_E2E_EVIDENCE_ISSUER",
    "GOYMEN_ERP_C01_E2E_CONTAINER_IDENTITY",
    "GOYMEN_ERP_C01_E2E_PROCESS_ID",
    "GOYMEN_ERP_C01_E2E_PROCESS_START_IDENTITY",
)
API_READ_FIXTURE_KEYS = (
    "BrowserSuiteApi__Profile",
    "BrowserSuiteApi__Disposable",
    "BrowserSuiteApi__TestedCommit",
    "BrowserSuiteApi__RunId",
    "BrowserSuiteApi__ComposeProject",
)
CANONICAL_API_ENVIRONMENT_KEYS = frozenset({
    "ASPNETCORE_ENVIRONMENT",
    "DB_PROVIDER",
    "DB_CONNECTION_STRING",
    "Counterparty__CursorSigningKey",
    *ENVELOPE_KEYS,
    "BootstrapIdentity__HeaderName",
    "BootstrapIdentity__Users__0__UserId",
    "BootstrapIdentity__Users__0__DisplayName",
    "BootstrapIdentity__Users__1__UserId",
    "BootstrapIdentity__Users__1__DisplayName",
})


# Stage 2 (a2): the only API environment keys a suite may add on top of its profile, through its own
# compose override file (infra/browser-suites/<suite>.override.yml). Closed lists: an unlisted key, or a
# listed key with a value outside its shape, fails; a suite without a list may not have an override.
# The VALUES are the suite owner's (their seed's deterministic identities, their synthetic actors).
SUITE_OVERRIDE_DIRECTORY = "infra/browser-suites"
# RFC 4122 on purpose: a version digit 1-8 and the RFC variant (8, 9, a or b). The issuer ids come from the
# suite seed's generated UUIDs (v4/v5 pass); a hand-typed value that is not a UUID is refused (#322 INFO-1).
_GUID = re.compile(r"^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$")
# No leading zeros: .NET configuration binds "Users__02" and "Users__2" as two different list items, so a
# zero-padded index would silently add an actor outside the contiguity check (#322 ORG P3).
_ACTOR_KEY = re.compile(r"^BootstrapIdentity__Users__(0|[1-9][0-9]*)__(UserId|DisplayName)$")
INVENTORY_STOCK_POSITION_CURSOR_KEY = "Inventory__StockPositionCursorSigningKeyBase64"
_R14_STOCK_POSITION_CURSOR_SHA256 = "630dcd2966c4336691125448bbb25b4ff412a49c732db2c8abc1b8581bd710dd"
MAX_SUITE_ACTORS = 8
# S04's accepted remainder journey adds exactly the L04-provenance preparer/loader pair to its existing
# eight disposable actors. D-05 Inventory needs one ninth R14-only combined approver beside the old count-only and
# scrap-only actors. Every other suite keeps the global cap; this is not a general expansion knob.
SUITE_ACTOR_LIMITS = {"fin01": 9, "s04": 10, "r14": 9}
SUITE_API_EXTENSIONS = {
    # U-02: the Product runtime's issuer binding, matching the suite seed's local user and
    # external identity (ÜRÜN, #319 P3). U-01-360 (#466, user decision 2026-09-27): one disposable
    # activator actor (u02-activator) with its Identity user and a company membership only; its Product
    # master Read + Activate grant is written by the gated seed writer, never by this override.
    "u02": {"issuer": True, "actors": True, "identity": True},
    # ORG-03: extra synthetic development actors after the canonical two (ORG, #319 P3-1), and
    # since the browser slice, their Identity users and grants — no seeded role reads work centres
    # WITHOUT locations, which is exactly the user this suite exists to walk.
    "org03": {"issuer": False, "actors": True, "identity": True},
    # S-03 (SİPARİŞ): the deployment's Product issuer binding (shared with u02, ÜRÜN's values), the
    # suite's actors and their Identity users and grants (coordinator decisions 1 and 3, a2 part 2).
    "s03": {"issuer": True, "actors": True, "identity": True},
    # MFG (ORG, #323 5735635840): Product's disposable issuer plus a recorder, a reader and (MFG-ORD)
    # a closer actor with their Identity users and grants. The issuer is not an actor and holds no grant.
    "mfg": {"issuer": True, "actors": True, "identity": True},
    # FIN-01 (FİNANS, #332): a proposer and an approver actor with their Identity users and grants.
    "fin01": {"issuer": False, "actors": True, "identity": True},
    # S-04 (SİPARİŞ): the existing Product issuer binding plus its Sales actors, Identity users and grants.
    "s04": {"issuer": True, "actors": True, "identity": True},
    # ACC-01 (FİNANS, ACC-V0b): a preparer and an approver actor with their Identity users and grants.
    "acc01": {"issuer": False, "actors": True, "identity": True},
    # L-04 (SİPARİŞ): the actors plus one non-actor Product issuer materialize the real Product fixture.
    "l04": {"issuer": True, "actors": True, "identity": True},
    # PUR-01 (SATINALMA): the existing Product issuer plus creator, approver and read-only actors with
    # disposable Identity users and grants. The issuer itself has no actor, role, assignment or grant.
    "pur01": {"issuer": True, "actors": True, "identity": True},
    # R14: Product issuer plus recorder, denied and Organization arranger actors in the disposable DB.
    "r14": {
        "issuer": True,
        "actors": True,
        "identity": True,
        "runtime": {INVENTORY_STOCK_POSITION_CURSOR_KEY: _R14_STOCK_POSITION_CURSOR_SHA256},
    },
    # CARI-NORMAL: two actors holding the SAME two names in DIFFERENT companies, with their Identity
    # users and grants — the difference is the company, because that is the fence being measured.
    "c02": {"issuer": False, "actors": True, "identity": True},
}
ISSUER_KEYS = ("ProductRuntime__IssuerLocalUserId", "ProductRuntime__IssuerExternalIdentityId")

# Stage 2 (a2 part 2, coordinator decision 1): a suite's actors get their Identity user, external
# identity, roles and company-wide assignments through the real IdentityDataSeeder, appended to the
# built-in seed (src/backend/GoymenERP.Api/Seed/identity-seed.json) as IdentitySeed__* keys of the suite
# override. Closed: synthetic id prefixes, one user per suite actor (subject = its BootstrapIdentity id),
# SENTETIK names, BROWSER_<SUITE>_* role codes, permissions from the suite's closed list only, company
# scope on a seeded company only. The seeder still checks every permission against ErpPermissions.
IDENTITY_SEED_FILE = "src/backend/GoymenERP.Api/Seed/identity-seed.json"
ORGANIZATION_SEED_FILE = "src/backend/GoymenERP.Api/Seed/organization-seed.json"
BOOTSTRAP_ISSUER = "urn:goymen:development-bootstrap"
IDENTITY_VALID_FROM = "2026-01-01T00:00:00+00:00"
# The built-in seed's approver of every assignment (group-bootstrap-admin's Identity user).
IDENTITY_APPROVER = "20000000-0000-0000-0000-000000000003"
_IDENTITY_KEY = re.compile(r"^IdentitySeed__(Users|Roles|Assignments)__(0|[1-9][0-9]*)__(.+)$")
_IDENTITY_FIELDS = {
    "Users": re.compile(r"^(Id|DisplayName|ExternalIdentities__0__(Id|Issuer|Subject))$"),
    "Roles": re.compile(r"^(Id|Code|Name|IsSystem|Permissions__(0|[1-9][0-9]*))$"),
    "Assignments": re.compile(r"^(Id|UserId|RoleId|CompanyId|ValidFromUtc|ApprovedByUserId|Scopes__0__(Type|Id))$"),
}
_SYNTHETIC_ID_PREFIX = {"Users": "b20", "External": "b21", "Roles": "b30", "Assignments": "b40"}
SUITE_IDENTITY_PERMISSIONS = {
    # ORG-03. TWO names, and which actor holds which SUBSET is the evidence rather than a note —
    # this list is the suite's closed set, not a grant, so an actor holding both would leave the
    # suite green while proving nothing the slice claims. ORG's two actors:
    #   org03-work-centers-only  holds organization.work-centers.read ALONE. This is the user the
    #                            slice exists for: no link into ORG-01 exists for them, so the
    #                            sidebar entry is the only way in.
    #   org03-reader             holds both — the row's location link is offered.
    # Both company-wide, because a suite assignment MUST be: the single `require` in
    # validate_suite_identity below demands `Scopes__0__Type == "Company"` and the scope id to be
    # the assignment's own company. Cited by its condition rather than by a line number, which
    # this very comment shifted when it was added.
    # A third actor was designed and withdrawn for that reason: work centres company-wide with
    # locations scoped to ONE location would show every row while only some open, which is the
    # sharpest demonstration of what CanOpenLocationDetail (#377) decides. The PRODUCT supports it —
    # organization.locations.read is not in CompanyWideOnly — but this contract does not, and the
    # two are separate gates. Loosening the rule without first measuring why it exists is a change
    # that deserves its own slice, not a line in this one — and whoever writes that slice starts at
    # test_suite_fixtures' "scope narrower than the company" case, which sends Scopes__0__Type "Site"
    # and pins the refusal ON PURPOSE. So the rule is intentional, not incidental: the argument to
    # make is not "nobody generalised this" but "this was decided, and here is why the decision does
    # not cover a work-centre reader scoped to one location".
    # CARI-NORMAL. TWO names, and BOTH actors hold BOTH — which is the opposite of org03's design and
    # deliberate. org03 varies the permissions to show a capability boundary; c02 holds them CONSTANT
    # and varies the COMPANY, so that when the other-company actor is refused, permissions cannot be
    # the explanation. A closed list of two, therefore, with no per-actor subset to record.
    # SY-01/SY-02 (user decision 2026-09-28): two further actors, c02-access-admin (A) and c02-access-admin-b (B),
    # hold ONLY identity.assignments.read — the same company-fence design, now for the read-only access view.
    # ERP-000G / AT-065: c02-creator and c02-other-company also hold the document vault's two names (the same names in
    # different companies, the suite's design), for the Cari-card document journey (c02-documents.spec.ts).
    # AT-009 (user decision 2026-09-30): c02-tax-maker (A) holds create + read + the two VKN/TCKN names, c02-tax-checker
    # (A) holds read + approve only — the maker-checker pair of the Cari card's VKN/TCKN journey.
    "c02": ("counterparty.parties.create", "counterparty.parties.read", "identity.assignments.read",
            "documents.files.read", "documents.files.upload",
            "counterparty.parties.tax-identity.update", "counterparty.parties.tax-identity.approve"),
    # ORG master edit (user decision 2026-09-27): a THIRD actor, org03-editor, holds the three reads its
    # screens need (work-centers, locations, sites) plus the three master-edit writes. The two readers above
    # keep their exact subsets, so the suite also shows a reader is offered no create/edit control.
    "org03": ("organization.work-centers.read", "organization.locations.read", "organization.sites.read",
              "organization.sites.write", "organization.locations.write", "organization.work-centers.write"),
    # u02: issuer holds nothing; activator keeps only baseline membership. The separate disposable
    # Inventory recorder gets exactly opening + Product owner-read + label/balance reads.
    "u02": ("identity.profile.read", "inventory.opening-stock.record",
            "product.operational-selection.read", "inventory.labels.read", "inventory.balances.read"),
    # SALES-A1 (coordinator): the approval and the draft's party read, for the v2b positive path.
    "s03": ("sales.drafts.create", "sales.drafts.read", "product.operational-selection.read",
            "counterparty.parties.read", "sales.orders.approve"),
    # The recorder's Manufacturing plan/order permissions plus the existing owner permissions required
    # by its real plan-create screen and opening-stock fixture. The reader still holds only
    # manufacturing.orders.read and the closer only that plus manufacturing.orders.close.
    "mfg": (
        "manufacturing.plans.write",
        "manufacturing.plans.read",
        "manufacturing.plans.approve",
        "manufacturing.orders.create",
        "manufacturing.facts.record",
        "manufacturing.orders.read",
        "manufacturing.orders.close",
        "manufacturing.orders.close-exception.approve",
        # IP-27 (Manufacturing 1.16): the disposable closer's reopen control names.
        "manufacturing.orders.reopen",
        "accounting.periods.read",
        "organization.work-centers.read",
        "inventory.labels.read",
        "inventory.balances.read",
        "inventory.opening-stock.record",
        "product.operational-selection.read",
        "counterparty.parties.read",
    ),
    # The Finance names and the Cari owner's authorized party read. The list is the complete
    # union of the disposable Finance actors plus the Work acceptance's Sales preparer,
    # Sales-only approver and combined Finance+Sales approver in fin01.override.yml.
    "fin01": (
        "finance.bank-account.read",
        "finance.bank-account.propose",
        "finance.bank-account.approve",
        "finance.manual-receipt.draft.save",
        "finance.manual-receipt.draft.read",
        "finance.manual-receipt.amount.read",
        "counterparty.parties.read",
        "finance.manual-receipt.record",
        "accounting.periods.read",
        "finance.manual-receipt.reverse.propose",
        "finance.manual-receipt.reverse.approve",
        "finance.manual-bank-payment.draft.save",
        "finance.manual-bank-payment.draft.read",
        "finance.manual-bank-payment.approve",
        "finance.manual-bank-payment.record",
        # DEC-FIN-016 (user decision 2026-09-27): the disposable fin01-proposer alone holds the five customer
        # cheque / promissory-note names; the approver holds none of them.
        "finance.customer-instrument.read",
        "finance.customer-instrument.amount.read",
        "finance.customer-instrument.receive",
        "finance.customer-instrument.status.change",
        "finance.customer-instrument.collect",
        # Party ledger (user decision 2026-09-28): the disposable fin01-proposer alone holds the two ledger reads.
        "finance.party-ledger.read",
        "finance.party-ledger.amount.read",
        # Official-invoice acceptance: proposer uploads; a different approver lists/details/approves and
        # reaches the approved source through the existing manual-receipt draft read.
        "finance.official-invoice-import.upload",
        "finance.official-invoice-import.approve",
        # F-03 same-record acceptance: the disposable approver reopens and releases the exact
        # allocation created from the imported open item. These are existing Finance permissions.
        "finance.allocation.read",
        "finance.allocation.write",
        # FI04-FRONTEND-01: the open-item route and the amount disclosure remain two independent
        # admission names. Listing them here only allows the FIN01 disposable fixture owner to
        # build the reviewed metadata-only / metadata+amount / amount-only profiles; it does not
        # assign either name to an actor or imply one from an allocation/receipt/payment grant.
        "finance.open-items.read",
        "finance.open-items.amount.read",
        "sales.drafts.create",
        "sales.drafts.read",
        "sales.orders.approve",
        # IP-27 (Finance 1.38): the maker (fin01-proposer) and checker (fin01-approver) names of the nine published
        # declarations, held only by these disposable personas.
        "finance.credits.read",
        "finance.credits.propose",
        "finance.credits.approve",
        "finance.official-sales-invoices.record",
        "finance.official-sales-invoices.withdraw",
        "finance.official-sales-invoices.approve",
        "accounting.normal-journal.draft.create",
        "accounting.normal-journal.draft.approve",
        "finance.party-balance-transfers.record",
        # IP-27 PR6 (Settings 1.23, Counterparty 1.12): the settings maker (proposer) and checker (approver) names and
        # the Cari account link create, held only by these disposable personas.
        "settings.policies.prepare",
        "settings.policies.publish",
        "settings.policies.publish-critical",
        "documents.company-branding.manage",
        "documents.templates.sales.prepare",
        "documents.templates.sales.publish",
        "documents.templates.inventory.prepare",
        "documents.templates.inventory.publish",
        "documents.templates.logistics.prepare",
        "documents.templates.logistics.publish",
        "counterparty.accounts.create",
        "purchasing.orders.approve",
    ),
    # SALES-A1's approval axis: the preparer creates and reads, the approver approves and reads, the reader reads.
    # SALES-A2a: the preparer reaches the Cari owner's contact information through its OWN party read.
    # S05 adds the two separate price names to that same disposable preparer; no other actor gains them.
    # DEC-SAL-003 (user decision 2026-09-27): the disposable s04-planner alone adds the delivery-schedule write
    # name beside sales.drafts.read; no other s04 actor holds it. DEC-SAL-005 (user decision 2026-09-27): the disposable
    # s04-canceller alone adds sales.orders.cancel beside sales.drafts.read. DEC-SAL-002 (user decision 2026-09-28): the
    # disposable preparer alone adds sales.orders.quantity.write, like its price write.
    "s04": ("sales.drafts.create", "sales.drafts.read", "sales.orders.approve",
            "counterparty.parties.read", "counterparty.parties.update.basic",
            "product.operational-selection.read", "sales.orders.price.read", "sales.orders.price.write",
            "product.price-lists.read", "product.price-lists.write", "product.price-lists.publish",
            "sales.orders.price-floor-exception.approve",
            "inventory.opening-stock.record", "inventory.labels.read", "inventory.balances.read",
            "inventory.physical-allocation.write", "sales.orders.delivery-schedule.write",
            "sales.orders.cancel", "sales.orders.quantity.write",
            "sales.orders.customer-acceptance.record",
            # S04-RM: the two suite-local actors reproduce the accepted L04 preparer/loader split. Shipment
            # retains its existing dual permission fence with inventory.physical-allocation.write above.
            "logistics.loading-instructions.create", "logistics.loading-instructions.read",
            "logistics.loads.record", "logistics.shipments.record",
            "logistics.dispatch-notes.create", "logistics.dispatch-notes.approve",
            "logistics.deliveries.record"),
    # Accounting's six screen names plus the exact existing Finance reads and normal-draft create/approve
    # used by ACC01-10. They are grants only in this disposable runner database.
    "acc01": ("accounting.periods.read", "accounting.periods.propose", "accounting.periods.approve",
              "accounting.periods.close", "accounting.journals.read", "accounting.posting-queues.read",
              "finance.manual-receipt.draft.read", "finance.manual-receipt.amount.read",
              "accounting.normal-journal.draft.create", "accounting.normal-journal.draft.approve",
              # IP-27 (Accounting 1.24): the stock cost maker (preparer) and checker (approver) names.
              "accounting.journal.reverse.propose", "accounting.account-plan.read", "accounting.journal.reverse.approve",
              # IP-27 (Accounting 1.25): the setup route names of the disposable preparer.
              "accounting.fiscal-classifications.manage", "accounting.posting-mappings.read",
              "accounting.posting-mappings.prepare"),
    # LOG-4a's three Logistics names; the Sales names stay on the two Sales seed actors (the preparer holds none:
    # the picker reads the price-free Logistics approved-lines read under the create name, Sinan §4).
    # ... and the Cari party read the preparer needs to see the customer by name at all: the price-free
    # approved-lines read reaches Cari through the ACTOR's own grant (the s03/s04 precedent), so without it
    # the owner answers nothing and the picker is silently empty (ASSUMPTION-LOG4B-3).
    "l04": ("logistics.loading-instructions.create", "logistics.loading-instructions.read", "logistics.loads.record",
            "logistics.shipments.record", "logistics.deliveries.record", "logistics.weighings.record",
            # AT-055: the disposable loader prepares the dispatch-note draft, approves it and cancels it (user decision 2026-09-30).
            "logistics.dispatch-notes.create", "logistics.dispatch-notes.approve", "logistics.dispatch-notes.cancel",
            "logistics.customer-returns.read", "logistics.customer-returns.request",
            "logistics.customer-returns.decision",
            "sales.drafts.create", "sales.drafts.read", "sales.orders.approve", "counterparty.parties.read",
            "inventory.opening-stock.record", "inventory.labels.read", "inventory.balances.read",
            "inventory.physical-allocation.write", "product.operational-selection.read",
            # AT-025: the disposable l04-operations reader and the seed-only l04-purchase-approver.
            "logistics.operations-work.sales.read", "logistics.operations-work.purchase.read",
            "purchasing.orders.read", "purchasing.goods-receipts.record", "purchasing.orders.approve",
            # IP-27 (Logistics 1.18): plan excess approval (preparer) and weighing correction (loader).
            "logistics.shipments.plan-excess.approve", "logistics.weighings.correct"),
    # PUR-01: the complete union of the disposable creator, approver and reader grants. The creator's
    # two owner-read names are the same intersection the real Purchasing create command already uses;
    # this closed list grants nothing outside the disposable normal profile.
    # PUR-HOST (#478, user decision #5831467690): the disposable receiver adds only goods-receipts.record, and a
    # separate stock reader adds the two Inventory label reads plus Product's operational-selection owner read
    # required by the Inventory screen that shows the SAME received label. The read-only receipt-detail actor
    # combines those existing reads with orders.read; it owns no receipt command.
    # A1-1 (plan API-01): the disposable approver alone adds purchasing.requests.approve (maker != checker: the
    # creator who prepares and submits the request never holds it).
    # A1-1b (plan API-01b, ALS-D46): the disposable creator alone adds purchasing.requests.withdraw (only the
    # preparer or submitter withdraws a submitted request (ALS-D47); the approver never holds it).
    # A1-3 (plan API-10, No.161 §2): the disposable approver alone adds purchasing.orders.cancel (the order remainder
    # cancellation; who holds it in production is NEEDS-SINAN, nobody real receives it).
    "pur01": ("purchasing.orders.read", "purchasing.orders.approve", "purchasing.orders.create",
              "counterparty.parties.read", "product.operational-selection.read",
              "documents.files.read", "documents.files.upload",
              "purchasing.goods-receipts.record", "inventory.labels.read", "inventory.balances.read",
              "purchasing.requests.approve", "purchasing.requests.withdraw", "purchasing.orders.cancel",
              # IP-27 (Purchasing 1.28): the incoming invoice maker (creator) and checker (approver) names.
              "purchasing.invoices.read", "purchasing.orders.price.read", "purchasing.invoices.import",
              "purchasing.invoices.match", "purchasing.invoices.finalize", "purchasing.invoices.approve-variance",
              "purchasing.unordered-commercial-review.decide"),
    # R14: one Inventory recorder with opening/detail reads plus the disposable location-card read,
    # one owner-read-only denied actor, and one dedicated Organization owner-row reader.
    # R19 (user decision 2026-09-27): the disposable r14-transformer adds only the split/merge command name
    # beside the two label reads; no other r14 actor holds it.
    # AT-037 (user decision 2026-09-27): the disposable r14-counter holds only stock-count.record and the
    # disposable r14-count-approver only stock-count.approve, each beside the two label reads (maker != checker).
    # ST-02 scrap write-off: the disposable r14-scrapper holds only stock-scrap.record and the disposable
    # r14-scrap-approver only stock-scrap.approve, each beside the two label reads (maker != checker).
    "r14": ("inventory.opening-stock.record", "product.operational-selection.read",
            "inventory.labels.read", "inventory.balances.read",
            "documents.files.read", "documents.files.upload",
            "inventory.label-classification.write",
            "organization.locations.read", "inventory.label-transformation.record",
            "inventory.stock-count.record", "inventory.stock-count.approve",
            "inventory.stock-scrap.record", "inventory.stock-scrap.approve",
            # STOCK-OWNER-DISPLAY-3: read held only by the disposable r14-recorder (Cari-owned opening count and
            # the Cari card link), create only by the disposable r14-arranger (the seed's one public Cari create).
            "counterparty.parties.read", "counterparty.parties.create"),
}


def _seed_file(relative: str, section: str) -> dict:
    document = json.loads((c01.REPOSITORY_ROOT / relative).read_text(encoding="utf-8"))
    require(isinstance(document, dict) and isinstance(document.get(section), dict), f"{relative} has no {section}")
    return document[section]


def _synthetic_id(value: object, kind: str, label: str) -> str:
    require(isinstance(value, str) and _ANY_GUID.fullmatch(value) is not None
            and value.startswith(_SYNTHETIC_ID_PREFIX[kind]),
            f"{label} must be a lowercase synthetic id starting {_SYNTHETIC_ID_PREFIX[kind]}")
    return value


def _indexed(entries: dict[int, dict[str, str]], start: int, label: str) -> list[dict[str, str]]:
    indices = sorted(entries)
    require(indices == list(range(start, start + len(indices))),
            f"suite {label} must continue the built-in seed contiguously from index {start}")
    return [entries[index] for index in indices]


def _issuer_user(suite: str, extra: dict, actor_ids: list[str], users: dict[str, str],
                 user_rows: dict[str, dict[str, str]]) -> str | None:
    """The issuer-user rule (coordinator decision, a narrow extension of D1): a suite that binds the Product
    issuer (issuer list + both ISSUER_KEYS) may seed at most ONE Identity user that is no actor: the
    issuer's own user, whose Id and external identity Id are the issuer keys, whose subject is
    '<suite>-issuer' (never a BootstrapIdentity user, so it cannot sign in) and which holds no role,
    assignment or permission. Returns its id, or None when the suite seeds no such user."""
    non_actor = [user_id for user_id, subject in users.items() if subject not in actor_ids]
    issuer_subject = f"{suite}-issuer"
    require(issuer_subject not in actor_ids, f"no BootstrapIdentity user may be {issuer_subject}")
    if not non_actor:
        return None
    # A second non-actor user fails the actor/user bijection in the caller.
    require(SUITE_API_EXTENSIONS[suite]["issuer"] and all(key in extra for key in ISSUER_KEYS),
            f"suite {suite}: an Identity user without an actor is only the bound Product issuer's")
    issuer_user = non_actor[0]
    row = user_rows[issuer_user]
    require(issuer_user == extra[ISSUER_KEYS[0]],
            "the issuer's Identity user Id must equal ProductRuntime__IssuerLocalUserId")
    require(row["ExternalIdentities__0__Id"] == extra[ISSUER_KEYS[1]],
            "the issuer's external identity Id must equal ProductRuntime__IssuerExternalIdentityId")
    require(users[issuer_user] == issuer_subject, f"the issuer's subject must be {issuer_subject}")
    return issuer_user


def validate_suite_identity(suite: str, extra: dict, actor_ids: list[str]) -> None:
    """The suite's IdentitySeed__* keys: exactly one synthetic Identity user per suite actor, with grants."""
    grouped: dict[str, dict[int, dict[str, str]]] = {"Users": {}, "Roles": {}, "Assignments": {}}
    for key, value in extra.items():
        match = _IDENTITY_KEY.fullmatch(key)
        if match is None:
            continue
        section, index, field = match.group(1), int(match.group(2)), match.group(3)
        require(_IDENTITY_FIELDS[section].fullmatch(field) is not None, f"IdentitySeed field is not allowed: {key}")
        grouped[section].setdefault(index, {})[field] = value
    if not any(grouped.values()):
        # A suite with an Identity list must give its actors their users; one without keeps #322's
        # actors-only shape, whose actors cannot sign in yet. org03 USED to be that example and is no
        # longer: it declared its grants and is `identity: True` above, so citing it here would hand the
        # next reader an example that the same file contradicts. No suite carries the actors-only shape
        # today; the rule stands for the next one that does.
        require(not actor_ids or not SUITE_API_EXTENSIONS[suite]["identity"],
                f"suite {suite} actors need their Identity users (IdentitySeed) to sign in")
        return
    builtin = _seed_file(IDENTITY_SEED_FILE, "IdentitySeed")
    companies = {company["Id"] for company in _seed_file(ORGANIZATION_SEED_FILE, "OrganizationSeed")["Companies"]}
    permitted = set(SUITE_IDENTITY_PERMISSIONS.get(suite, ()))
    role_prefix = f"BROWSER_{suite.upper()}_"
    ids: set[str] = set()

    def unique(value: str) -> str:
        require(value not in ids, f"synthetic identity id repeated: {value}")
        ids.add(value)
        return value

    users = {}
    user_rows = {}
    for position, user in enumerate(_indexed(grouped["Users"], len(builtin["Users"]), "Identity users")):
        label = f"suite Identity user {position}"
        require(set(user) == {"Id", "DisplayName", "ExternalIdentities__0__Id",
                              "ExternalIdentities__0__Issuer", "ExternalIdentities__0__Subject"},
                f"{label} needs Id, DisplayName and exactly one external identity")
        user_id = unique(_synthetic_id(user["Id"], "Users", f"{label} Id"))
        unique(_synthetic_id(user["ExternalIdentities__0__Id"], "External", f"{label} external identity Id"))
        require(user["DisplayName"].startswith("SENTETIK "), f"{label} must be labelled SENTETIK")
        require(user["ExternalIdentities__0__Issuer"] == BOOTSTRAP_ISSUER,
                f"{label} external identity must be the development bootstrap issuer")
        users[user_id] = user["ExternalIdentities__0__Subject"]
        user_rows[user_id] = user
    issuer_user = _issuer_user(suite, extra, actor_ids, users, user_rows)
    require(sorted(subject for user_id, subject in users.items() if user_id != issuer_user) == sorted(actor_ids),
            "every suite actor needs exactly one Identity user whose subject is its id, and nothing else")

    roles = {}
    for position, role in enumerate(_indexed(grouped["Roles"], len(builtin["Roles"]), "roles")):
        label = f"suite role {position}"
        permissions = [role[key] for key in sorted((key for key in role if key.startswith("Permissions__")),
                                                     key=lambda key: int(key.rsplit("__", 1)[1]))]
        require({"Id", "Code", "Name", "IsSystem"} <= set(role) and permissions,
                f"{label} needs Id, Code, Name, IsSystem and at least one permission")
        indices = sorted(int(key.rsplit("__", 1)[1]) for key in role if key.startswith("Permissions__"))
        require(indices == list(range(len(indices))), f"{label} permissions must be indexed contiguously from 0")
        role_id = unique(_synthetic_id(role["Id"], "Roles", f"{label} Id"))
        role_code = role["Code"]
        suite_role = re.fullmatch(rf"{role_prefix}[A-Z0-9_]{{1,40}}", role_code) is not None
        # S-04 exercises the accepted Sales Support persona through the disposable Identity seed.
        # Every other role remains synthetic and suite-prefixed; all existing name, system,
        # permission, scope and assignment checks below still apply to this one exception.
        require(suite_role or (suite == "s04" and role_code == "SALES_SUPPORT"),
                f"{label} code must start {role_prefix}")
        require(role["Name"].startswith("SENTETIK "), f"{label} must be labelled SENTETIK")
        require(role["IsSystem"] == "false", f"{label} must not be a system role")
        require(len(set(permissions)) == len(permissions), f"{label} repeats a permission")
        outside = sorted(set(permissions) - permitted)
        require(not outside, f"{label} grants permissions outside suite {suite}'s closed list: {outside}")
        roles[role_id] = role

    assigned = set()
    for position, assignment in enumerate(_indexed(grouped["Assignments"], len(builtin["Assignments"]),
                                                   "assignments")):
        label = f"suite assignment {position}"
        require(set(assignment) - {"ApprovedByUserId"} == {"Id", "UserId", "RoleId", "CompanyId", "ValidFromUtc",
                                                          "Scopes__0__Type", "Scopes__0__Id"},
                f"{label} needs Id, UserId, RoleId, CompanyId, ValidFromUtc and one company scope")
        unique(_synthetic_id(assignment["Id"], "Assignments", f"{label} Id"))
        require(assignment["UserId"] in users and assignment["UserId"] != issuer_user,
                f"{label} must assign a suite actor's Identity user (the Product issuer holds no grant)")
        require(assignment["RoleId"] in roles, f"{label} must assign a suite role")
        require(assignment["CompanyId"] in companies, f"{label} company must be a seeded company")
        require(assignment["ValidFromUtc"] == IDENTITY_VALID_FROM, f"{label} must be valid from {IDENTITY_VALID_FROM}")
        require(assignment.get("ApprovedByUserId", IDENTITY_APPROVER) == IDENTITY_APPROVER,
                f"{label} approver must be the built-in seed's approver")
        require(assignment["Scopes__0__Type"] == "Company" and assignment["Scopes__0__Id"] == assignment["CompanyId"],
                f"{label} must be company-wide on its own company")
        assigned.add(assignment["UserId"])
    require(set(users) - {issuer_user} <= assigned, "every suite actor's Identity user needs at least one assignment")
    if suite == "fin01":
        company_gdc = "10000000-0000-0000-0000-000000000001"
        company_gsp = "10000000-0000-0000-0000-000000000002"
        expected = {
            "fin01-proposer": ("b3000000-0000-4000-8000-00000000f101", "BROWSER_FIN01_PROPOSER",
                               "b4000000-0000-4000-8000-00000000f101"),
            "fin01-approver": ("b3000000-0000-4000-8000-00000000f102", "BROWSER_FIN01_APPROVER",
                               "b4000000-0000-4000-8000-00000000f102"),
            "fin01-reader": ("b3000000-0000-4000-8000-00000000f103", "BROWSER_FIN01_ALLOCATION_READER",
                             "b4000000-0000-4000-8000-00000000f103"),
            "fin01-sales-preparer": ("b3000000-0000-4000-8000-00000000f105", "BROWSER_FIN01_SALES_PREPARER",
                                      "b4000000-0000-4000-8000-00000000f105"),
            "fin01-sales-approver": ("b3000000-0000-4000-8000-00000000f106", "BROWSER_FIN01_SALES_APPROVER",
                                      "b4000000-0000-4000-8000-00000000f106"),
            "fin01-both-approver": ("b3000000-0000-4000-8000-00000000f107", "BROWSER_FIN01_COMBINED_APPROVER",
                                     "b4000000-0000-4000-8000-00000000f107"),
            "fin01-open-items-metadata": (
                "b3000000-0000-4000-8000-00000000f108", "BROWSER_FIN01_OPEN_ITEMS_METADATA",
                "b4000000-0000-4000-8000-00000000f108"),
            "fin01-open-items-visible": (
                "b3000000-0000-4000-8000-00000000f109", "BROWSER_FIN01_OPEN_ITEMS_VISIBLE",
                "b4000000-0000-4000-8000-00000000f109"),
            "fin01-open-items-amount-only": (
                "b3000000-0000-4000-8000-00000000f10a", "BROWSER_FIN01_OPEN_ITEMS_AMOUNT_ONLY",
                "b4000000-0000-4000-8000-00000000f10a"),
        }
        require(set(actor_ids) == set(expected), "fin01 requires its exact disposable actor set")
        require(len(roles) == 10 and len(grouped["Assignments"]) == 11,
                "fin01 requires its nine GDC roles, one isolated GSP approval role and exact assignments")
        actor_users = {subject: identity_id for identity_id, subject in users.items()}
        for actor, (role_id, role_code, assignment_id) in expected.items():
            role = roles.get(role_id)
            matching = [row for row in grouped["Assignments"].values()
                        if row["UserId"] == actor_users.get(actor) and row["CompanyId"] == company_gdc]
            require(role is not None and role["Code"] == role_code,
                    f"{actor} requires its exact GDC role")
            require(len(matching) == 1 and matching[0]["Id"] == assignment_id
                    and matching[0]["RoleId"] == role_id,
                    f"{actor} requires its exact GDC assignment")

        work_permissions = {
            "fin01-approver": (
                "finance.bank-account.read",
                "finance.bank-account.approve",
                "finance.manual-receipt.reverse.approve",
                "accounting.periods.read",
                "finance.manual-bank-payment.draft.read",
                "finance.manual-bank-payment.approve",
                "finance.manual-bank-payment.record",
                "counterparty.parties.read",
                "finance.official-invoice-import.approve",
                "finance.manual-receipt.draft.read",
                "finance.allocation.read",
                "finance.allocation.write",
                "finance.manual-receipt.amount.read",
                # IP-27 (Finance 1.38): the checker names of the published credit, official invoice and book value routes.
                "finance.credits.read",
                "finance.credits.approve",
                "finance.official-sales-invoices.approve",
                "accounting.normal-journal.draft.approve",
                # IP-27 PR6: the settings checker names.
                "settings.policies.prepare",
                "settings.policies.publish",
                "settings.policies.publish-critical",
                "documents.templates.sales.publish",
                "documents.templates.inventory.publish",
                "documents.templates.logistics.publish",
                "sales.orders.approve",
            ),
            "fin01-sales-preparer": ("sales.drafts.create", "sales.drafts.read"),
            "fin01-sales-approver": ("sales.drafts.read", "sales.orders.approve"),
            "fin01-both-approver": (
                "finance.official-invoice-import.approve", "sales.drafts.read", "sales.orders.approve"),
            "fin01-open-items-metadata": ("finance.open-items.read",),
            "fin01-open-items-visible": ("finance.open-items.read", "finance.open-items.amount.read"),
            "fin01-open-items-amount-only": ("finance.open-items.amount.read",),
        }
        for actor, permissions in work_permissions.items():
            role = roles[expected[actor][0]]
            actual = tuple(role[f"Permissions__{index}"] for index in range(len(permissions)))
            permission_keys = [key for key in role if key.startswith("Permissions__")]
            require(len(permission_keys) == len(permissions) and actual == permissions,
                    f"{actor} requires its exact isolated Work permissions")

        gsp_role_id = "b3000000-0000-4000-8000-00000000f104"
        gsp_role = roles.get(gsp_role_id)
        require(gsp_role is not None and gsp_role["Code"] == "BROWSER_FIN01_GSP_APPROVER"
                and tuple(gsp_role[key] for key in sorted(
                    (key for key in gsp_role if key.startswith("Permissions__")),
                    key=lambda key: int(key.rsplit("__", 1)[1])))
                == ("finance.official-invoice-import.approve",),
                "fin01 GSP role must contain only the existing official-invoice approval permission")
        gsp_approval_assignments = [
            row for row in grouped["Assignments"].values()
            if row["CompanyId"] == company_gsp and row["RoleId"] == gsp_role_id
        ]
        require(len(gsp_approval_assignments) == 1
                and gsp_approval_assignments[0]["Id"] == "b4000000-0000-4000-8000-00000000f104"
                and gsp_approval_assignments[0]["UserId"] == actor_users.get("fin01-approver"),
                "fin01 GSP assignment must bind only the approver to the isolated approval role")
        visible_other_assignments = [
            row for row in grouped["Assignments"].values()
            if row["CompanyId"] == company_gsp and row["UserId"] == actor_users.get("fin01-open-items-visible")
        ]
        require(len(visible_other_assignments) == 1
                and visible_other_assignments[0]["Id"] == "b4000000-0000-4000-8000-00000000f10b"
                and visible_other_assignments[0]["RoleId"] == "b3000000-0000-4000-8000-00000000f109",
                "fin01 open-item visible actor must keep its exact other-company assignment")
    if suite == "pur01":
        expected = {
            "pur01-approver": ("BROWSER_PUR01_APPROVER",
                               ("purchasing.orders.read", "purchasing.orders.approve",
                                "purchasing.requests.approve", "purchasing.orders.cancel",
                                "purchasing.invoices.read", "purchasing.orders.price.read",
                                "purchasing.invoices.approve-variance",
                                "purchasing.unordered-commercial-review.decide")),
            "pur01-reader": ("BROWSER_PUR01_READER", ("purchasing.orders.read",)),
            "pur01-creator": (
                "BROWSER_PUR01_CREATOR",
                ("purchasing.orders.create", "purchasing.orders.read",
                 "counterparty.parties.read", "product.operational-selection.read",
                 "documents.files.read", "documents.files.upload",
                 "purchasing.requests.withdraw",
                 "purchasing.invoices.read", "purchasing.orders.price.read", "purchasing.invoices.import",
                 "purchasing.invoices.match", "purchasing.invoices.finalize"),
            ),
            "pur01-receiver": ("BROWSER_PUR01_RECEIVER",
                               ("purchasing.orders.read", "purchasing.goods-receipts.record")),
            "pur01-stock-reader": ("BROWSER_PUR01_STOCK_READER",
                                   ("inventory.labels.read", "inventory.balances.read",
                                    "product.operational-selection.read")),
            "pur01-receipt-detail-reader": (
                "BROWSER_PUR01_RECEIPT_DETAIL_READER",
                ("purchasing.orders.read", "inventory.labels.read", "inventory.balances.read",
                 "product.operational-selection.read"),
            ),
        }
        require(set(actor_ids) == set(expected), "pur01 requires its exact disposable actor set")
        require(len(roles) == len(expected) and len(grouped["Assignments"]) == 7,
                "pur01 requires six isolated roles and exactly seven assignments")
        actor_users = {subject: identity_id for identity_id, subject in users.items()}
        company_gdc = "10000000-0000-0000-0000-000000000001"
        company_other = "10000000-0000-0000-0000-000000000002"
        for actor, (role_code, expected_permissions) in expected.items():
            user_id = actor_users.get(actor)
            matching = [row for row in grouped["Assignments"].values() if row["UserId"] == user_id]
            expected_companies = {company_gdc, company_other} if actor == "pur01-creator" else {company_gdc}
            require(user_id is not None and len(matching) == len(expected_companies)
                    and {row["CompanyId"] for row in matching} == expected_companies,
                    f"{actor} requires its exact isolated company assignments")
            role_ids = {row["RoleId"] for row in matching}
            require(len(role_ids) == 1,
                    f"{actor} assignments must reuse one isolated role")
            role = roles[next(iter(role_ids))]
            permission_keys = [key for key in role if key.startswith("Permissions__")]
            actual_permissions = tuple(
                role[f"Permissions__{index}"] for index in range(len(permission_keys)))
            require(role["Code"] == role_code and actual_permissions == expected_permissions,
                    f"{actor} requires its exact isolated permissions")
    if suite == "r14":
        actor_users = {subject: identity_id for identity_id, subject in users.items()}
        require(set(actor_ids) == {
            "r14-recorder", "r14-denied", "r14-arranger", "r14-transformer", "r14-counter",
            "r14-count-approver", "r14-scrapper", "r14-scrap-approver", "r14-both-approver",
        }, "r14 requires its exact nine disposable actors")
        recorder_user = actor_users.get("r14-recorder")
        recorder_assignments = [row for row in grouped["Assignments"].values()
                                if row["UserId"] == recorder_user]
        require(recorder_user is not None and len(recorder_assignments) == 1,
                "r14-recorder requires exactly one isolated assignment")
        recorder_role = roles[recorder_assignments[0]["RoleId"]]
        recorder_permissions = tuple(
            recorder_role[f"Permissions__{index}"]
            for index in range(len([key for key in recorder_role if key.startswith("Permissions__")]))
        )
        require(recorder_role["Code"] == "BROWSER_R14_RECORDER" and recorder_permissions == (
            "inventory.opening-stock.record",
            "product.operational-selection.read",
            "inventory.labels.read",
            "inventory.balances.read",
            "documents.files.read",
            "documents.files.upload",
            "inventory.label-classification.write",
            "organization.locations.read",
            "counterparty.parties.read",
        ), "r14-recorder requires its exact isolated permissions")
        for actor, user_id in actor_users.items():
            if actor in ("r14-recorder", "r14-arranger"):
                continue
            actor_roles = [roles[row["RoleId"]] for row in grouped["Assignments"].values()
                           if row["UserId"] == user_id]
            require(all("organization.locations.read" not in role.values() for role in actor_roles),
                    "only r14-recorder and the dedicated arranger may hold the location read")
        # STOCK-OWNER-DISPLAY-3: the Cari names stay on exactly one disposable actor each. The arranger's role is
        # pinned whole, so the create name cannot arrive beside a Cari read or any stock read.
        arranger_user = actor_users.get("r14-arranger")
        arranger_assignments = [row for row in grouped["Assignments"].values()
                                if row["UserId"] == arranger_user]
        require(arranger_user is not None and len(arranger_assignments) == 1,
                "r14-arranger requires exactly one isolated assignment")
        arranger_role = roles[arranger_assignments[0]["RoleId"]]
        arranger_permissions = tuple(
            arranger_role[f"Permissions__{index}"]
            for index in range(len([key for key in arranger_role if key.startswith("Permissions__")]))
        )
        require(arranger_role["Code"] == "BROWSER_R14_ARRANGER" and arranger_permissions == (
            "organization.locations.read",
            "counterparty.parties.create",
        ), "r14-arranger requires its exact isolated permissions")
        both_approver_user = actor_users.get("r14-both-approver")
        both_approver_assignments = [row for row in grouped["Assignments"].values()
                                     if row["UserId"] == both_approver_user]
        require(both_approver_user is not None and len(both_approver_assignments) == 1,
                "r14-both-approver requires exactly one isolated assignment")
        both_approver_role = roles[both_approver_assignments[0]["RoleId"]]
        both_approver_permissions = tuple(
            both_approver_role[f"Permissions__{index}"]
            for index in range(len([key for key in both_approver_role if key.startswith("Permissions__")]))
        )
        require(both_approver_role["Code"] == "BROWSER_R14_BOTH_APPROVER"
                and both_approver_permissions == (
                    "inventory.labels.read",
                    "inventory.balances.read",
                    "inventory.stock-count.approve",
                    "inventory.stock-scrap.approve",
                    "product.operational-selection.read",
                ), "r14-both-approver requires its exact isolated permissions")
        for actor, user_id in actor_users.items():
            actor_permissions = {
                permission
                for row in grouped["Assignments"].values() if row["UserId"] == user_id
                for key, permission in roles[row["RoleId"]].items() if key.startswith("Permissions__")
            }
            if "inventory.stock-count.approve" in actor_permissions:
                require(actor in ("r14-count-approver", "r14-both-approver"),
                        "only the R14 count-only and combined approvers may hold stock-count approval")
            if "inventory.stock-scrap.approve" in actor_permissions:
                require(actor in ("r14-scrap-approver", "r14-both-approver"),
                        "only the R14 scrap-only and combined approvers may hold stock-scrap approval")
        for actor, user_id in actor_users.items():
            actor_roles = [roles[row["RoleId"]] for row in grouped["Assignments"].values()
                           if row["UserId"] == user_id]
            if actor != "r14-recorder":
                require(all("counterparty.parties.read" not in role.values() for role in actor_roles),
                        "only r14-recorder may hold the Cari read")
            if actor != "r14-arranger":
                require(all("counterparty.parties.create" not in role.values() for role in actor_roles),
                        "only the dedicated r14-arranger may hold the Cari create")
    if suite == "u02":
        company_id = "10000000-0000-0000-0000-000000000001"
        issuer_ids = ("b2000000-0000-4000-8000-000000000201",
                      "b2100000-0000-4000-8000-000000000201")
        inventory_permissions = frozenset((
            "inventory.opening-stock.record", "product.operational-selection.read",
            "inventory.labels.read", "inventory.balances.read",
        ))
        recorder_marker = (
            "u02-inventory-recorder" in actor_ids
            or any(subject == "u02-inventory-recorder" for subject in users.values())
            or "b2000000-0000-4000-8000-000000000220" in users
            or "b3000000-0000-4000-8000-000000000220" in roles
            or any(role["Code"] == "BROWSER_U02_INVENTORY_RECORDER" for role in roles.values())
            or any(row["Id"] == "b4000000-0000-4000-8000-000000000220"
                   or row["UserId"] == "b2000000-0000-4000-8000-000000000220"
                   or row["RoleId"] == "b3000000-0000-4000-8000-000000000220"
                   for row in grouped["Assignments"].values())
        )
        has_inventory_permission = any(
            role[key] in inventory_permissions
            for role in roles.values() for key in role if key.startswith("Permissions__")
        )
        if not (recorder_marker or has_inventory_permission):
            return
        expected = {
            "u02-activator": (
                "b2000000-0000-4000-8000-000000000210",
                "b2100000-0000-4000-8000-000000000210",
                "b3000000-0000-4000-8000-000000000210",
                "b4000000-0000-4000-8000-000000000210",
                "BROWSER_U02_ACTIVATOR", ("identity.profile.read",)),
            "u02-inventory-recorder": (
                "b2000000-0000-4000-8000-000000000220",
                "b2100000-0000-4000-8000-000000000220",
                "b3000000-0000-4000-8000-000000000220",
                "b4000000-0000-4000-8000-000000000220",
                "BROWSER_U02_INVENTORY_RECORDER",
                ("inventory.opening-stock.record", "product.operational-selection.read",
                 "inventory.labels.read", "inventory.balances.read")),
        }
        require(set(actor_ids) == set(expected), "u02 actors must be the exact activator and Inventory recorder")
        require(tuple(extra.get(key) for key in ISSUER_KEYS) == issuer_ids,
                "u02 Product issuer must keep its exact synthetic binding")
        require(set(users) == {issuer_ids[0]} | {entry[0] for entry in expected.values()},
                "u02 Identity users must be only the issuer and exact two actors")
        require(set(roles) == {entry[2] for entry in expected.values()}
                and len(grouped["Assignments"]) == len(expected),
                "u02 roles and assignments must be exactly one per actor")
        for actor, (user_id, external_id, role_id, assignment_id, role_code, permissions) in expected.items():
            require(users.get(user_id) == actor
                    and user_rows[user_id]["ExternalIdentities__0__Id"] == external_id,
                    f"u02 {actor} must keep its exact synthetic Identity binding")
            role = roles[role_id]
            permission_keys = [key for key in role if key.startswith("Permissions__")]
            require(len(permission_keys) == len(permissions),
                    f"u02 {actor} must keep its exact isolated permissions")
            actual_permissions = tuple(role[f"Permissions__{index}"] for index in range(len(permissions)))
            require(role["Code"] == role_code and actual_permissions == permissions,
                    f"u02 {actor} must keep its exact isolated permissions")
            matching = [row for row in grouped["Assignments"].values() if row["UserId"] == user_id]
            require(len(matching) == 1 and matching[0]["Id"] == assignment_id
                    and matching[0]["RoleId"] == role_id and matching[0]["CompanyId"] == company_id,
                    f"u02 {actor} must keep its exact company and role assignment")


# Stage 2 (a2 part 2): suites whose owner seeds data through the fixture runner
# (tests/GoymenERP.BrowserSuiteFixtureTool, class in Suites/<Suite>/), each with the closed list of the
# output keys exported to the browser suite as BROWSER_E2E_<SUITE>_SEED. Values are GUIDs, actor ids
# or the suite's explicitly approved closed scalar values. A read-only suite cannot have a fixture:
# its post-browser SQL check compares against the
# canonical baseline, which a seed would move.
FIXTURE_TOOL_SUITES_DIRECTORY = "tests/GoymenERP.BrowserSuiteFixtureTool/Suites"
SUITE_FIXTURE_OUTPUTS: dict[str, frozenset[str]] = {
    # ÜRÜN's Suites/U02 seed: the company, gated code group, fixed synthetic technical family and actors.
    "u02": frozenset({"companyId", "codeGroupId", "technicalFamilyId", "authorizedActor", "unauthorizedActor",
                      "activatorActor", "inventoryRecorderActor"}),
    # ORG's Suites/MFG seed (#323 5735635840): the actors, the company, the seeded work centre (read
    # through the real Organization API) and the plan -> approval -> order it writes through the real API.
    # MFG-ORD adds the closer actor; the list and the close need no further seeded row.
    "mfg": frozenset({
        "recorderActor", "readerActor", "closerActor", "companyId", "workCenterId", "orderId", "rollId",
        "issueRollId", "issueRollCode", "replayRollId", "replayRollCode", "conflictRollId",
        "conflictRollCode", "listRollId", "listRollCode", "closeRollId", "closeRollCode",
        "planCreateRollId", "planCreateRollCode", "planReplayRollId", "planReplayRollCode",
        "planRefusalRollId", "planRefusalRollCode", "outputUiRollId", "outputUiRollCode",
        "outputProductId", "outputProductVersion",
        "outputRequiredDocuments", "outputOwnerKind", "outputOwnerId", "outputCustodianKind",
        "outputCustodianId", "outputLocationId", "outputInitialBlock",
    }),
    # FİNANS's Suites/Fin01 seed (#332): the companies, real Cari customer, Finance actors and the
    # Work acceptance's isolated Sales/combined personas. Its fixed Sales draft uses only the gated
    # disposable writer and the real Sales submission command.
    "fin01": frozenset({
        "companyId", "otherCompanyId", "partyId", "companyAccountId", "proposerActor", "approverActor", "readerActor",
        "salesPreparerActor", "financeOnlyActor", "salesOnlyActor", "bothActor", "neitherActor", "salesDraftId", "financeBatchId",
        "openItemBatchId", "openItemPartyId", "openItemCompanyAccountId",
        "openItemMetadataActor", "openItemVisibleActor", "openItemAmountOnlyActor", "openItemNeitherActor",
        "openItemNewestId", "openItemContinuationId", "openItemEqualTimestampLowerId", "openItemCount",
    }),
    # SİPARİŞ's Suites/S04 seed: the three actors, the company and the one Preparing draft written through
    # the gated Sales draft writer (C01E2eSalesDraftFixtureWriter).
    # SALES-A2a adds the second draft the delivery-reference path uses, the real party and its company
    # account, and the address and contact the owner answered. Allocation acceptance adds the exact Sales
    # line and Inventory label ids plus the label's current positive version. Other texts stay deterministic
    # constants in the spec instead of travelling as seed outputs.
    "s04": frozenset({"preparerActor", "approverActor", "readerActor", "companyId", "draftId",
                      "deliveryDraftId", "realPartyId", "realCompanyAccountId", "deliveryAddressId",
                      "deliveryContactId", "supportCreatorActor", "ordinaryCreatorActor", "supportDraftId",
                      "ordinaryApproveDraftId", "ordinaryRejectDraftId", "withdrawalDraftId",
                      "productId", "productVersion", "productUnitId", "productUnitProfileId",
                      "productUnitProfileVersion", "productCode", "productName",
                      "allocationLineId", "allocationLabelId", "allocationLabelVersion",
                      "plannerActor", "scheduleDraftId"}),
    # FİNANS's Suites/ACC01 seed: the two actors and both companies. Periods are proposed, approved and closed
    # through the real API; since ACC-REV-UI phase 1 the seed also installs one fixed SENTETIK posted journal
    # (gated fixture writer, owner posting path) so ACC01-09 can open M-04 detail and read M-06. Its id is read
    # from real APIs. ACC01-10 additionally exports the exact source and approved mapping labels.
    "acc01": frozenset({"companyId", "companyBId", "preparerActor", "approverActor",
                         "normalSourceLabel", "normalOccurredOn", "normalAmount",
                         "normalDebitLabel", "normalCreditLabel", "openPeriodId"}),
    # SİPARİŞ's Suites/L04 seed: the three actors, both companies, the customer (by id and name), the approved draft
    # line, the instruction created and issued through the real API, its open and gated-blocked lines,
    # and the shipment allocation/label created for the same disposable journey.
    # The customer's NAME is not exported: seed_export accepts only a GUID or an actor id, and the spec
    # asserts the deterministic SENTETIK label as a constant instead.
    "l04": frozenset({"preparerActor", "loaderActor", "readerActor", "companyId", "otherCompanyId", "customerPartyId",
                      "companyAccountId", "draftId", "approvedLineId", "instructionId", "blockedLineId",
                      "openLineId", "shipmentAllocationId", "shipmentLabelId",
                      "shipmentReceiptAcceptanceId", "shipmentReceiptMovementId"}),
    # SATINALMA's Suites/PUR01 seed: the existing synthetic Draft approval axis plus the separate creator,
    # the real Cari-owned active Supplier account and Product's exact gated purchase-candidate tuple.
    "pur01": frozenset({"creatorActor", "approverActor", "readerActor", "receiverActor", "stockReaderActor",
                        "companyId", "otherCompanyId",
                        "orderId", "lineId", "supplierPartyId", "companyAccountId",
                        "otherSupplierPartyId", "otherCompanyAccountId", "productId",
                        "productVersion", "productUnitId", "productUnitProfileId",
                        "productUnitProfileVersion", "productCode", "productName"}),
    # STOK's Suites/R14 seed: disposable actors, company fence, active Organization location and Product's
    # exact gated stock-candidate tuple. The browser creates the Inventory record itself.
    "r14": frozenset({"recorderActor", "deniedActor", "arrangerActor", "transformerActor",
                      "counterActor", "countApproverActor", "scrapperActor", "scrapApproverActor",
                      "bothApproverActor", "companyId",
                      "otherCompanyId",
                      "locationId", "productId", "productVersion", "productUnitId",
                      "productUnitProfileId", "productUnitProfileVersion", "productCode", "productName",
                      # STOCK-OWNER-DISPLAY-3: the one synthetic Cari owner the seed opens through the public
                      # Cari API, and its GDC account (the opening command's owner-account reference). GUIDs only.
                      "ownerPartyId", "ownerCompanyAccountId"}),
}
_OUTPUT_KEY = re.compile(r"^[a-z][A-Za-z0-9]{0,39}$")
# Any non-nil lowercase GUID: seeded reference ids (companies, work centres) need not be RFC 4122.
_ANY_GUID = re.compile(r"^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$")
CANONICAL_ACTORS = ("group-bootstrap-admin", "company-a-user")


def has_fixture(suite: str) -> bool:
    profile_of(suite)
    present = suite in SUITE_FIXTURE_OUTPUTS
    require(not present or suite not in READ_ONLY_SUITES,
            f"read-only suite {suite} cannot seed data through a fixture")
    return present


def seed_export(suite: str, seed: object) -> str:
    """The GITHUB_ENV line that hands the seed outputs to the browser suite, after the closed-list check."""
    require(has_fixture(suite), f"suite {suite} has no fixture")
    require(isinstance(seed, dict), "seed outputs must be an object")
    expected = SUITE_FIXTURE_OUTPUTS[suite]
    require(set(seed) == set(expected),
            f"seed output keys are not the closed list: missing {sorted(expected - set(seed))}, "
            f"extra {sorted(set(seed) - expected)}")
    if suite == "u02":
        require(seed["companyId"] == "10000000-0000-0000-0000-000000000001",
                "u02 seed company must be the exact GDC company")
        for key in ("codeGroupId", "technicalFamilyId"):
            value = seed[key]
            require(isinstance(value, str) and _ANY_GUID.fullmatch(value) is not None
                    and value != "00000000-0000-0000-0000-000000000000",
                    f"u02 seed output {key} must be a canonical nonzero lowercase GUID")
        actor_keys = ("authorizedActor", "unauthorizedActor", "activatorActor", "inventoryRecorderActor")
        actor_values = [seed[key] for key in actor_keys]
        require(all(isinstance(value, str) for value in actor_values),
                "u02 seed actor outputs must be strings")
        require(seed["inventoryRecorderActor"] == "u02-inventory-recorder"
                and len(set(actor_values)) == len(actor_keys),
                "u02 seed actors must be distinct and use the exact Inventory recorder")
    if suite == "fin01":
        guid_keys = (
            "financeBatchId", "openItemBatchId", "openItemPartyId", "openItemCompanyAccountId",
            "openItemNewestId", "openItemContinuationId", "openItemEqualTimestampLowerId",
        )
        for key in guid_keys:
            require(isinstance(seed[key], str)
                    and _ANY_GUID.fullmatch(seed[key]) is not None
                    and seed[key] != "00000000-0000-0000-0000-000000000000",
                    f"fin01 {key} must be a canonical nonzero lowercase GUID")
        actors = [seed[key] for key in (
            "proposerActor", "approverActor", "readerActor", "salesPreparerActor",
            "salesOnlyActor", "bothActor", "neitherActor",
        )]
        require(len(set(actors)) == len(actors), "fin01 seed actors must be distinct")
        require(seed["financeOnlyActor"] == seed["approverActor"],
                "fin01 Finance-only persona must be the suite's real Finance approver")
        require(seed["neitherActor"] == "company-a-user",
                "fin01 neither persona must be the canonical unauthorized actor")
        open_item_actors = [seed[key] for key in (
            "openItemMetadataActor", "openItemVisibleActor", "openItemAmountOnlyActor", "openItemNeitherActor",
        )]
        require(all(isinstance(value, str) and value for value in open_item_actors)
                and len(set(open_item_actors)) == len(open_item_actors),
                "fin01 open-item seed actors must be nonempty and distinct")
        require(seed["openItemNeitherActor"] == "company-a-user",
                "fin01 open-item neither persona must be the canonical unauthorized actor")
        require(isinstance(seed["openItemCount"], str)
                and re.fullmatch(r"[1-9][0-9]*", seed["openItemCount"]) is not None
                and int(seed["openItemCount"]) >= 51,
                "fin01 openItemCount must be a numeric string of at least 51")
        require(seed["companyId"] != seed["otherCompanyId"], "fin01 seed companies must be distinct")
    mfg_actor_keys = frozenset({"recorderActor", "readerActor", "closerActor"})
    mfg_exact_text = {
        "issueRollCode": "SYN-MFG-ROLL-2",
        "replayRollCode": "SYN-MFG-ROLL-3",
        "conflictRollCode": "SYN-MFG-ROLL-4",
        "listRollCode": "SYN-MFG-ROLL-5",
        "closeRollCode": "SYN-MFG-ROLL-6",
        "planCreateRollCode": "SYN-MFG-ROLL-7",
        "planReplayRollCode": "SYN-MFG-ROLL-8",
        "planRefusalRollCode": "SYN-MFG-ROLL-9",
        "outputUiRollCode": "SYN-MFG-ROLL-10",
        "outputRequiredDocuments": "[]",
        "outputOwnerKind": "Company",
        "outputCustodianKind": "Company",
        "outputInitialBlock": "Free",
    }
    acc01_exact_text = {
        "normalOccurredOn": "2026-09-24",
        "normalAmount": "10.25",
        "normalDebitLabel": "SENTETIK-100 - Sentetik borc hesabi (Borç)",
        "normalCreditLabel": "SENTETIK-120 - Sentetik alacak hesabi (Alacak)",
    }
    acc01_scalar_keys = frozenset(acc01_exact_text) | {"normalSourceLabel"}
    mfg_guid_keys = expected - mfg_actor_keys - frozenset(mfg_exact_text) - {"outputProductVersion"}
    for key, value in seed.items():
        require(isinstance(value, str), f"seed output {key} must be a string")
        is_guid = _ANY_GUID.fullmatch(value) is not None and value != "00000000-0000-0000-0000-000000000000"
        is_actor = value in CANONICAL_ACTORS or re.fullmatch(rf"{suite}-[a-z0-9-]{{1,48}}", value) is not None
        if suite == "u02" and key in ("authorizedActor", "unauthorizedActor",
                                      "activatorActor", "inventoryRecorderActor"):
            require(is_actor, f"u02 seed output {key} must be a current-run actor id")
        if suite == "mfg":
            if key in mfg_actor_keys:
                require(is_actor, f"mfg seed output {key} must be a current-run actor id")
            elif key in mfg_guid_keys:
                require(is_guid, f"mfg seed output {key} must be a canonical nonzero lowercase GUID")
            elif key == "outputProductVersion":
                require(re.fullmatch(r"[1-9][0-9]*", value) is not None,
                        "mfg seed output outputProductVersion must be a positive integer")
            else:
                require(mfg_exact_text.get(key) == value,
                        f"mfg seed output {key} must match its exact closed-contract value")
            continue
        if suite == "acc01" and key in acc01_scalar_keys:
            if key == "normalSourceLabel":
                require(re.fullmatch(r"Kaynak ref\. \.\.\.[0-9a-f]{8} - 2026-09-24", value) is not None,
                        "acc01 seed output normalSourceLabel must match its exact closed-contract pattern")
            else:
                require(acc01_exact_text[key] == value,
                        f"acc01 seed output {key} must match its exact closed-contract value")
            continue
        if suite == "r14" and key in {"ownerPartyId", "ownerCompanyAccountId"}:
            # STOCK-OWNER-DISPLAY-3: ids only — never an actor id, a party code or a name.
            require(is_guid, f"r14 seed output {key} must be the GUID of the stock owner")
            continue
        if suite == "r14" and key in {"productCode", "productName"}:
            r14_product_scalars = {
                "productCode": "SAC-1",
                "productName": "SENTETIK browser-suite:r14 genuine S235JR 3 mm x 248 mm kaplamasiz sac",
            }
            require(r14_product_scalars[key] == value,
                    f"r14 seed output {key} must match its exact Product scalar contract")
            continue
        is_s04_version = suite == "s04" and key in {"productVersion", "productUnitProfileVersion",
                                                     "allocationLabelVersion"} \
            and re.fullmatch(r"[1-9][0-9]*", value) is not None
        is_s04_code = suite == "s04" and key == "productCode" \
            and re.fullmatch(r"SYNS04G-[1-9][0-9]*", value) is not None
        is_s04_name = suite == "s04" and key == "productName" \
            and value == "SENTETIK browser-suite:s04 stock-display-qualified sales candidate"
        is_pur01_version = suite == "pur01" and key in {"productVersion", "productUnitProfileVersion"} \
            and re.fullmatch(r"[1-9][0-9]*", value) is not None
        is_pur01_code = suite == "pur01" and key == "productCode" \
            and re.fullmatch(r"SYNPUR01-[1-9][0-9]*", value) is not None
        is_pur01_name = suite == "pur01" and key == "productName" \
            and value == "SENTETIK browser-suite:pur01 purchase candidate"
        is_r14_version = suite == "r14" and key in {"productVersion", "productUnitProfileVersion"} \
            and re.fullmatch(r"[1-9][0-9]*", value) is not None
        is_fin01_count = suite == "fin01" and key == "openItemCount" \
            and re.fullmatch(r"[1-9][0-9]*", value) is not None and int(value) >= 51
        require(is_guid or is_actor or is_s04_version or is_s04_code or is_s04_name
                or is_pur01_version or is_pur01_code or is_pur01_name
                or is_r14_version or is_fin01_count,
                f"seed output {key} must be a GUID or an actor id or an approved suite scalar value")
    if suite == "mfg":
        require(seed["outputOwnerId"] == seed["companyId"],
                "mfg output owner must be the seeded company")
        require(seed["outputCustodianId"] == seed["companyId"],
                "mfg output custodian must be the seeded company")
    compact = json.dumps(seed, sort_keys=True, separators=(",", ":"))
    return f"BROWSER_E2E_{suite.upper()}_SEED={compact}"


def api_environment(model: dict, suite: str, expected_commit: str, expected_project: str) -> dict[str, str]:
    """The API container's environment for the fixture runner's in-process host, after the full compose check."""
    validate_suite_compose(model, suite, expected_commit, expected_project)
    environment = model["services"]["api"]["environment"]
    require(all(isinstance(value, str) for value in environment.values()), "API environment values must be strings")
    return dict(sorted(environment.items()))


def suite_override_file(suite: str) -> str | None:
    """The suite's compose override file, if it has one; only suites with a closed extension list may."""
    profile_of(suite)
    relative = f"{SUITE_OVERRIDE_DIRECTORY}/{suite}.override.yml"
    exists = (c01.REPOSITORY_ROOT / relative).is_file()
    require(not exists or suite in SUITE_API_EXTENSIONS,
            f"suite {suite} has an override file but no closed extension list")
    return relative if exists else None


def _reviewed_r14_runtime_values() -> dict[str, str]:
    """Read the one reviewed disposable R14 runtime key from the checked-out suite override."""
    relative = suite_override_file("r14")
    require(relative is not None, "suite r14 artifact privacy requires exactly one reviewed runtime binding")
    source = (c01.REPOSITORY_ROOT / relative).read_text(encoding="utf-8")
    matches = re.findall(
        rf"^[ \t]+{re.escape(INVENTORY_STOCK_POSITION_CURSOR_KEY)}:[ \t]+([^#\r\n]+?)[ \t]*$",
        source,
        flags=re.MULTILINE,
    )
    require(len(matches) == 1,
            "suite r14 artifact privacy requires exactly one reviewed runtime binding")
    runtime_values = {INVENTORY_STOCK_POSITION_CURSOR_KEY: matches[0].strip()}
    validate_suite_extensions("r14", runtime_values)
    return runtime_values


def validate_suite_extensions(suite: str, extra: dict) -> None:
    """The keys a suite adds are exactly allowed by its closed list, with values of the right shape."""
    allowed = SUITE_API_EXTENSIONS.get(suite)
    runtime = allowed.get("runtime", {}) if allowed is not None else {}
    missing_runtime = sorted(set(runtime) - set(extra))
    require(not missing_runtime,
            f"suite {suite} runtime fixture key set is not exact: missing {missing_runtime}")
    if not extra:
        return
    require(allowed is not None, f"suite {suite} may not extend the API environment: {sorted(extra)}")
    actors: dict[int, dict[str, str]] = {}
    for key, value in extra.items():
        require(isinstance(value, str), f"suite extension {key} must be a string")
        if key in runtime:
            try:
                decoded = base64.b64decode(value, validate=True)
            except (binascii.Error, ValueError):
                raise ContractError(f"suite {suite} runtime fixture {key} is not valid base64") from None
            require(len(decoded) == 32, f"suite {suite} runtime fixture {key} must decode to 32 bytes")
            require(hashlib.sha256(decoded).hexdigest() == runtime[key],
                    f"suite {suite} runtime fixture {key} does not match the reviewed disposable value")
            continue
        if key in ISSUER_KEYS:
            require(allowed["issuer"], f"suite {suite} may not set {key}")
            require(_GUID.fullmatch(value) is not None, f"{key} must be a lowercase non-nil GUID")
            continue
        if _IDENTITY_KEY.fullmatch(key) is not None:
            require(allowed["identity"], f"suite {suite} may not seed Identity users")
            continue
        match = _ACTOR_KEY.fullmatch(key)
        require(match is not None, f"suite {suite} extension key is not allowed: {key}")
        require(allowed["actors"], f"suite {suite} may not add development actors")
        actors.setdefault(int(match.group(1)), {})[match.group(2)] = value
    if allowed["issuer"]:
        present = [key for key in ISSUER_KEYS if key in extra]
        require(len(present) in (0, len(ISSUER_KEYS)), "the Product issuer binding needs both keys or neither")
        if present:
            require(extra[ISSUER_KEYS[0]] != extra[ISSUER_KEYS[1]], "the issuer's local and external ids must differ")
    actor_ids: list[str] = []
    if actors:
        indices = sorted(actors)
        require(indices == list(range(2, 2 + len(indices))),
                "suite actors must continue the canonical two contiguously from index 2")
        actor_limit = SUITE_ACTOR_LIMITS.get(suite, MAX_SUITE_ACTORS)
        require(len(indices) <= actor_limit, f"at most {actor_limit} suite actors")
        ids = set()
        for index in indices:
            actor = actors[index]
            require(set(actor) == {"UserId", "DisplayName"}, f"suite actor {index} needs UserId and DisplayName")
            require(re.fullmatch(rf"{suite}-[a-z0-9-]{{1,48}}", actor["UserId"]) is not None,
                    f"suite actor {index} id must be '{suite}-' followed by lowercase letters, digits or '-'")
            require(actor["DisplayName"].startswith("SENTETIK "), f"suite actor {index} must be labelled SENTETIK")
            require(actor["UserId"] not in ids, f"suite actor id repeated: {actor['UserId']}")
            ids.add(actor["UserId"])
        actor_ids = sorted(ids)
    validate_suite_identity(suite, extra, actor_ids)


def profile_of(suite: str) -> str:
    require(isinstance(suite, str) and _SUITE_PATTERN.fullmatch(suite) is not None, "suite name is not safe")
    require(suite in SUITES, f"unknown browser suite: {suite}")
    profile = SUITE_PROFILES.get(suite)
    require(profile in PROFILES, f"browser suite {suite} has no known capability profile")
    return profile


def _relabel(value: object, source: str, target: str) -> object:
    if isinstance(value, dict):
        return {key: _relabel(item, source, target) for key, item in value.items()}
    if isinstance(value, list):
        return [_relabel(item, source, target) for item in value]
    if value == source:
        return target
    return value


def validate_suite_compose(model: dict, suite: str, expected_commit: str, expected_project: str) -> None:
    """The suite's compose model is its profile's exact difference from the canonical C-01 model."""
    profile = profile_of(suite)
    require(isinstance(model, dict), "compose model must be an object")
    label = PROFILE_SUITE_LABELS[profile]
    services = model.get("services")
    require(isinstance(services, dict) and "api" in services, "compose model has no api service")
    for name, service in services.items():
        require(isinstance(service, dict), f"{name} service must be an object")
        require(service.get("labels", {}).get("com.goymen.e2e.suite") == label, f"{name} suite label is not the {profile} label")
    environment = services["api"].get("environment")
    require(isinstance(environment, dict), "API environment must be an object")
    canonical_environment = dict(environment)
    if profile == "c01-list-only":
        expected_keys = CANONICAL_API_ENVIRONMENT_KEYS
    elif profile in STAGED_PROFILE_VALUES:
        require(environment.get(CARI_STAGED_PROFILE_KEY) == STAGED_PROFILE_VALUES[profile],
                f"{profile} API must carry the {STAGED_PROFILE_VALUES[profile]} profile")
        expected_keys = CANONICAL_API_ENVIRONMENT_KEYS | {CARI_STAGED_PROFILE_KEY}
        del canonical_environment[CARI_STAGED_PROFILE_KEY]
    else:
        for key in environment:
            require(not key.startswith("C01E2e__") and not key.startswith("GOYMEN_ERP_C01_E2E_"),
                    f"normal profile API must not carry the disposable capability envelope ({key})")
        expected_keys = CANONICAL_API_ENVIRONMENT_KEYS - set(ENVELOPE_KEYS)
        if suite in ("mfg", "acc01"):
            expected_keys |= set(API_READ_FIXTURE_KEYS)
            require(environment.get("BrowserSuiteApi__Profile") == suite,
                    f"{suite} API read fixture profile must be {suite}")
            require(environment.get("BrowserSuiteApi__Disposable") == "CONFIRMED",
                    f"{suite} API read fixture must be explicitly disposable")
            require(environment.get("BrowserSuiteApi__TestedCommit") == expected_commit,
                    f"{suite} API read fixture source SHA drift")
            require(environment.get("BrowserSuiteApi__RunId") == expected_project.split("-")[-2],
                    f"{suite} API read fixture run id drift")
            require(environment.get("BrowserSuiteApi__ComposeProject") == expected_project,
                    f"{suite} API read fixture compose project drift")
            for key in API_READ_FIXTURE_KEYS:
                canonical_environment.pop(key, None)
        # Only to let the canonical rules run: the envelope values they expect, never sent to the API.
        canonical_environment.update({
            "C01E2e__EnableListCapability": "true",
            "GOYMEN_ERP_C01_E2E_DISPOSABLE": "CONFIRMED",
            "GOYMEN_ERP_C01_E2E_TESTED_COMMIT": expected_commit,
            "GOYMEN_ERP_C01_E2E_RUN_ID": expected_project.split("-")[-2] if "-" in expected_project else "",
            "GOYMEN_ERP_C01_E2E_COMPOSE_PROJECT": expected_project,
            "GOYMEN_ERP_C01_E2E_DATABASE_NAME": (
                "GoymenErpC01_" + "_".join(expected_project.split("-")[-2:])
            ),
            "GOYMEN_ERP_C01_E2E_REQUEST_EVIDENCE_PATH": (
                "/evidence/c01-activation-api-requests.jsonl"
            ),
            "GOYMEN_ERP_C01_E2E_EVIDENCE_ISSUER": "goymenerp-api-c01-testing-v1",
            "GOYMEN_ERP_C01_E2E_CONTAINER_IDENTITY": f"{expected_project}-api",
            "GOYMEN_ERP_C01_E2E_PROCESS_ID": "1",
            "GOYMEN_ERP_C01_E2E_PROCESS_START_IDENTITY": (
                f"{expected_project}-api-process-1"
            ),
        })
    extra = {key: environment[key] for key in set(environment) - set(expected_keys)}
    missing = sorted(set(expected_keys) - set(environment))
    runtime_keys = set(SUITE_API_EXTENSIONS.get(suite, {}).get("runtime", {}))
    unlisted = sorted(key for key in extra
                      if key not in ISSUER_KEYS and _ACTOR_KEY.fullmatch(key) is None
                      and _IDENTITY_KEY.fullmatch(key) is None and key not in runtime_keys)
    require(not missing and not unlisted,
            f"{profile} API environment key set is not exact: missing {missing}, extra {unlisted}")
    validate_suite_extensions(suite, extra)
    for key in extra:
        canonical_environment.pop(key, None)
    canonical = _relabel(model, label, CANONICAL_SUITE_LABEL)
    canonical["services"]["api"]["environment"] = canonical_environment
    c01.validate_compose(canonical, expected_commit, expected_project)


def upload_allowlist(suite: str) -> tuple[str, ...]:
    """The only files the workflow may upload for one suite, relative to the artifact root."""
    require(isinstance(suite, str) and _SUITE_PATTERN.fullmatch(suite) is not None, "suite name is not safe")
    require(suite in SUITES, f"unknown browser suite: {suite}")
    return (
        f"browser-{suite}-junit.xml",
        "browser-fixture-evidence.json",
        "browser-suite-fixture-evidence.json",
        "browser-suite-seed.json",
        "browser-post-browser-sql-evidence.json",
        "container-logs/compose-ps.txt",
    )


def upload_paths(root: str | pathlib.Path, suite: str) -> list[pathlib.Path]:
    artifact_root = pathlib.Path(root).resolve()
    require(artifact_root.is_dir(), "artifact root is missing")
    selected: list[pathlib.Path] = []
    for relative in upload_allowlist(suite):
        candidate = artifact_root / relative
        if not candidate.exists():
            continue
        require(candidate.is_file(), f"artifact allowlist entry is not a file: {relative}")
        require(not candidate.is_symlink(), f"artifact allowlist entry is a symlink: {relative}")
        require(candidate.resolve().is_relative_to(artifact_root), f"artifact allowlist entry escapes root: {relative}")
        selected.append(candidate)
    require(selected, "artifact upload allowlist selected no files")
    return selected


def _s04_safe_failure_phase(content: bytes) -> str | None:
    """Extract only the bounded annotation; failure payloads remain opaque."""
    require(len(content) <= _MAX_JUNIT_BYTES, "S04 JUnit XML exceeds the bounded input size")
    declaration_view = content.replace(b"\x00", b"")
    require(_UNSAFE_XML_DECLARATION.search(declaration_view) is None,
            "S04 JUnit XML declarations are not allowed")
    try:
        parser = ET.XMLParser(target=_BoundedJUnitTreeBuilder())
        root = ET.fromstring(content, parser=parser)
    except ET.ParseError as error:
        raise ContractError("S04 JUnit XML is malformed") from error

    if root.tag == "testsuite":
        suites = (root,)
    elif root.tag == "testsuites":
        suites = tuple(child for child in root if child.tag == "testsuite")
    else:
        require(_SAFE_FAILURE_PROPERTY.encode("ascii") not in content,
                "safe failure phase marker is outside the JUnit suite structure")
        return None

    direct_cases = tuple(
        child
        for suite in suites
        for child in suite
        if child.tag == "testcase"
    )
    targets = tuple(
        element
        for element in root.iter("testcase")
        if element.attrib.get("name") == _S04_SAFE_FAILURE_CASE
    )
    markers = tuple(
        element
        for element in root.iter("property")
        if element.attrib.get("name") == _SAFE_FAILURE_PROPERTY
    )

    require(len(targets) <= 1, "S04 safe failure testcase is duplicated")
    if not targets:
        require(not markers, "safe failure phase marker is outside S04-PL-03")
        return None

    target = targets[0]
    require(any(target is candidate for candidate in direct_cases),
            "S04 safe failure testcase has the wrong XML depth")
    require(len(markers) <= 1, "S04 safe failure phase marker is duplicated")
    if not markers:
        return None

    properties = tuple(child for child in target if child.tag == "properties")
    require(len(properties) == 1, "S04 safe failure properties has the wrong XML depth")
    direct_markers = tuple(
        child
        for child in properties[0]
        if child.tag == "property" and child.attrib.get("name") == _SAFE_FAILURE_PROPERTY
    )
    require(len(direct_markers) == 1 and direct_markers[0] is markers[0],
            "S04 safe failure phase marker has the wrong XML depth")
    marker = direct_markers[0]
    require(set(marker.attrib) == {"name", "value"} and not list(marker)
            and (marker.text is None or marker.text.strip() == ""),
            "S04 safe failure phase marker must be a direct leaf value")
    require(content.count(_SAFE_FAILURE_PROPERTY.encode("ascii")) == 1,
            "S04 safe failure phase marker uses multiple channels")

    value = marker.attrib["value"]
    require(_BOUNDED_ASCII.fullmatch(value) is not None,
            "S04 safe failure phase must be bounded ASCII")
    require(value in _S04_SAFE_FAILURE_PHASES, "S04 safe failure phase is unknown")

    direct_outcomes = tuple(child for child in target if child.tag in {"failure", "error"})
    nested_outcomes = tuple(
        child
        for child in target.iter()
        if child is not target and child.tag in {"failure", "error"}
    )
    require(len(nested_outcomes) == len(direct_outcomes),
            "S04 failure outcome has the wrong XML depth")
    require(len(direct_outcomes) <= 1, "S04 failure outcome uses multiple channels")
    require(not direct_outcomes or not any(child.tag == "skipped" for child in target),
            "S04 failure outcome uses multiple channels")
    return value if direct_outcomes else None


def validate_privacy(
    root: str | pathlib.Path,
    suite: str,
    forbidden_values: list[str] | tuple[str, ...] = (),
    compose_model: dict | None = None,
) -> str | None:
    """Every file that would be uploaded is free of C-01's forbidden patterns and of the run's secrets."""
    artifact_root = pathlib.Path(root).resolve()
    selected = upload_paths(artifact_root, suite)
    runtime = SUITE_API_EXTENSIONS.get(suite, {}).get("runtime", {})
    if runtime:
        if compose_model is not None:
            require(isinstance(compose_model, dict),
                    "artifact privacy compose model is not an object")
            services = compose_model.get("services")
            require(isinstance(services, dict) and isinstance(services.get("api"), dict),
                    "artifact privacy compose model has no API service")
            environment = services["api"].get("environment")
            require(isinstance(environment, dict), "artifact privacy compose model has no API environment")
            runtime_values = {key: environment.get(key) for key in runtime}
            require(all(isinstance(value, str) for value in runtime_values.values()),
                    f"suite {suite} artifact privacy runtime key set is not exact")
        else:
            # A workflow-dispatch run uses the workflow definition on the default branch while checking out the
            # selected PR head. During that narrow version-skew window the old workflow has no compose-model
            # argument and its forbidden values do not contain R14's key. Recover only the checked-out R14 override's
            # single reviewed binding; validation below enforces strict base64, exact length and pinned decoded hash.
            require(suite == "r14" and len(runtime) == 1,
                    f"suite {suite} artifact privacy requires the merged compose model")
            runtime_values = _reviewed_r14_runtime_values()
        validate_suite_extensions(suite, runtime_values)
        forbidden_values = (*forbidden_values, *runtime_values.values())
    needles: list[bytes] = []
    for index, value in enumerate(forbidden_values):
        require(isinstance(value, str) and len(value.encode("utf-8")) >= 8,
                f"runtime forbidden value {index} is missing or too short")
        needles.append(value.encode("utf-8"))
    for path in selected:
        content = path.read_bytes()
        relative = path.relative_to(artifact_root).as_posix()
        for label, pattern in c01.ARTIFACT_FORBIDDEN_PATTERNS:
            require(pattern.search(content) is None, f"artifact privacy violation ({label}): {relative}")
        for index, needle in enumerate(needles):
            require(needle not in content, f"artifact privacy violation (runtime secret {index}): {relative}")
    if suite == "s04":
        junit = artifact_root / "browser-s04-junit.xml"
        if junit in selected:
            return _s04_safe_failure_phase(junit.read_bytes())
    return None


def parser() -> argparse.ArgumentParser:
    result = argparse.ArgumentParser()
    commands = result.add_subparsers(dest="command", required=True)
    privacy = commands.add_parser("privacy")
    privacy.add_argument("--root", required=True)
    privacy.add_argument("--suite", required=True)
    privacy.add_argument("--forbidden-value", action="append", default=[])
    privacy.add_argument("--compose-model")
    profile = commands.add_parser("profile")
    profile.add_argument("--suite", required=True)
    compose = commands.add_parser("compose")
    compose.add_argument("--suite", required=True)
    compose.add_argument("--expected-commit", required=True)
    compose.add_argument("--expected-project", required=True)
    environment = commands.add_parser("api-environment")
    environment.add_argument("--suite", required=True)
    environment.add_argument("--expected-commit", required=True)
    environment.add_argument("--expected-project", required=True)
    environment.add_argument("--out", required=True)
    export = commands.add_parser("seed-export")
    export.add_argument("--suite", required=True)
    export.add_argument("--seed", required=True)
    return result


def main(argv: list[str] | None = None) -> int:
    arguments = parser().parse_args(argv)
    try:
        if arguments.command == "privacy":
            compose_model = None
            if arguments.compose_model is not None:
                try:
                    compose_model = json.loads(pathlib.Path(arguments.compose_model).read_text(encoding="utf-8"))
                except (OSError, json.JSONDecodeError) as error:
                    raise ContractError("artifact privacy compose model is unreadable") from error
            safe_phase = validate_privacy(
                arguments.root,
                arguments.suite,
                arguments.forbidden_value,
                compose_model,
            )
            if safe_phase is not None:
                print(f"BROWSER_SAFE_PHASE={safe_phase}")
        elif arguments.command == "profile":
            selected = profile_of(arguments.suite)
            # GITHUB_OUTPUT lines for the workflow.
            print(f"profile={selected}")
            print(f"compose_file={PROFILE_COMPOSE_FILES[selected]}")
            print(f"override_file={suite_override_file(arguments.suite) or ''}")
            print(f"fixture={'true' if has_fixture(arguments.suite) else 'false'}")
            return 0
        elif arguments.command == "api-environment":
            try:
                model = json.load(sys.stdin)
            except json.JSONDecodeError as error:
                raise ContractError("compose model is not JSON") from error
            environment = api_environment(model, arguments.suite, arguments.expected_commit, arguments.expected_project)
            output = pathlib.Path(arguments.out)
            require(output.suffix == ".json", "the API environment file must be .json")
            require(not output.resolve().is_relative_to((c01.REPOSITORY_ROOT / "artifacts").resolve()),
                    "the API environment holds the run's secrets and must stay outside artifacts/")
            output.write_text(json.dumps(environment, indent=2) + "\n", encoding="utf-8")
            return 0
        elif arguments.command == "seed-export":
            try:
                seed = json.loads(pathlib.Path(arguments.seed).read_text(encoding="utf-8"))
            except (OSError, json.JSONDecodeError) as error:
                raise ContractError("seed outputs are unreadable") from error
            # GITHUB_ENV line only; the values are GUIDs and actor ids.
            print(seed_export(arguments.suite, seed))
            return 0
        elif arguments.command == "compose":
            try:
                model = json.load(sys.stdin)
            except json.JSONDecodeError as error:
                raise ContractError("compose model is not JSON") from error
            validate_suite_compose(model, arguments.suite, arguments.expected_commit, arguments.expected_project)
    except ContractError as error:
        print(f"Browser acceptance contract validation failed: {error}", file=sys.stderr)
        return 1
    print("Browser acceptance contract validation passed.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
