/**
 * The shell's navigation definitions: which mounted capabilities the sidebar names, in what order,
 * and under which label. `AppShell` decides what the server granted and draws it; nothing here
 * grants, hides or routes anything. An entry still renders only where the snapshot carries its
 * capability (DEC-GOV-007).
 *
 * Both tables were moved here unchanged — every id, label, position and comment — from
 * `AppShell.tsx` (the order) and `capabilities.ts` (the labels). Both files still export them, so
 * their existing importers are untouched; `navEntryPointInvariant.test.ts` pins that those exports
 * are these very objects, not copies.
 *
 * Why the keys are the ids themselves rather than `CAPABILITY.…`: `capabilities.ts` re-exports
 * `CAPABILITY_NAV_LABEL` from this file, so a VALUE import of `CAPABILITY` back would be a module
 * cycle, and whenever `capabilities.ts` is evaluated first (as it is in the app) this table would be
 * built before `CAPABILITY` existed. The type import below is erased at build time, and
 * `CapabilityId` keeps the compiler as the check: an unknown or renamed id fails `tsc` in either
 * table, and a missing one fails it in the label table.
 *
 * P1-b added the sidebar's grouping (`NAV_GROUPS`) below the two tables. It decides WHERE an entry is
 * drawn and in which order; `NAV_CAPABILITIES` still decides WHETHER a capability has an entry at all.
 */

import type { CapabilityId } from './capabilities'
import type { PriceListCapabilityId } from '../product/priceLists/capabilities'

/**
 * Every capability the frontend can actually mount as a sidebar entry. Where each one is drawn, and in
 * which order, is `NAV_GROUPS` below; this list's own order is no longer the drawn order.
 */
/** Exported for `navEntryPointInvariant.test.ts`: the nav list and the label table must agree. */
export const NAV_CAPABILITIES: readonly CapabilityId[] = [
  'work.delegations.manage',
  'work.outbox.stuck-deliveries',
  'finance.credits.workspace',
  'finance.official-sales-invoices.record',
  'finance.official-sales-invoices.approve',
  'accounting.manufacturing-cost-differences.prepare',
  'accounting.manufacturing-cost-differences.approve',
  'accounting.invoice-line-cogs.prepare',
  'accounting.invoice-line-cogs.approve',
  'identity.users.manage',
  'paint-memberships.manage',
  'cari.parties.list',
  /**
   * `cariPartiesCreate` is deliberately ABSENT, and it is the one removal here that is a decision
   * rather than a layout fact: K5 (Sinan, 20 Eylül 2026, #66 5748258299) makes creation a single
   * authorised "Yeni …" action INSIDE the relevant list and names cari among the modules whose
   * parallel sidebar-create must not be duplicated. C-01 carries that action from this change on,
   * so the route keeps exactly one entry point — the invariant `TEKNIK_TUZAKLAR §8` states, whose
   * CHOICE clause K5 narrowed.
   *
   * The two moves are in ONE change on purpose: `navEntryPointInvariant.test.ts` warns that
   * removing an entry without adding its replacement produces a screen reachable from nowhere,
   * which is the MFG-02 condition that file exists to catch.
   */
  'cari.accounts.link',
  /**
   * K5 gives Product exactly one sidebar entry: the list. Create remains a mounted,
   * separately authorised route reached through the list's single create action; the
   * 360 and editor likewise stay route-only. Product capabilities still come from the
   * global Product authority, never from a company permission.
   */
  'product.items.list',
  'finance.manual-bank-payments.list',
  'finance.expense-claims.submit-own',
  'finance.expense-claims.manage',
  // İP-15 3b-2: one menu entry for the work advance page; any of its three routes' capabilities draws it.
  'finance.employee-advances.manage',
  'finance.expense-payments.workspace',
  'finance.cash-transfers.workspace',
  'finance.cash-exchange-book-values.prepare',
  'finance.cash-exchange-book-values.approve',
  'finance.credit-limits.list',
  'finance.collaterals.list',
  'finance.opening-balances.list',
  'finance.allocations.list',
  'finance.open-items.list',
  // B-05 (KLN-D3): the party ledger opens from Muhasebe and from Cari; both are Finance's read of one sub-ledger.
  'finance.party-ledger.accounting',
  'finance.party-ledger.cari',
  'finance.party-balance-transfers.record',
  'finance.bank-statements.read',
  /**
   * Listed together with the route that serves it, on purpose: a nav entry whose route
   * is not mounted is a link to the not-found block. It still renders only where the
   * server granted the capability, so until Backend #246 publishes `organization.*` it
   * does not appear. The card is deliberately absent — it is reached from a location
   * row, never from the sidebar.
   */
  'organization.sites.list',
  /**
   * ORG-03. The sidebar is not one option among several here, it is the ONLY one: the
   * route stands on `organization.work-centers.read` alone, so a holder of that and not
   * `organization.locations.read` never opens ORG-01 and could never be linked from it.
   * Nothing else renders only where the server granted it, as ever.
   */
  'organization.work-centers.list',
  /**
   * ORG-05 (KIM-S23). A sidebar entry because nothing else links to it: the screen stands on the plain context read,
   * not on ORG-01's locations read, so it cannot hang off that list.
   */
  'organization.company.tax-id',
  /** S-02 is the single Sales work-list entry. Create lives inside that list; detail opens from a row. */
  'sales.drafts.list',
  /** UI-60 / UI-61: the two read-only Sales lists of the dispatch/invoice flow (S-07, S-08), each on its own grant. */
  'sales.dispatches.list',
  'sales.invoice-candidates.list',
  /** UI-63: the read-only S-09 invoice list, on the invoice read plus the price read. */
  'sales.invoices.list',
  'sales.invoices.official-cancellation',
  /** UI-80: the read-only Sales reports screen, on its own grant. */
  'sales.reports.view',
  /** UI-20 S-01: the request and quote pools, each on its own grant; create and detail are reached from the list. */
  'sales.requests.list',
  'sales.quotes.list',
  /** AG-079 / AG-108 S-11: the contracts with their bağlantı, on the contract read; create and decisions are its controls. */
  'sales.contracts.list',
  /**
   * MFG-02, listed with the route that serves it (MFG-ORD). It renders only where the server's
   * snapshot carries the capability; the order detail is reached from a list row, never the sidebar.
   *
   * It was MISSING until now, and the gap was invisible: the capability, its route and its label all
   * existed and `manufacturingMountDrift` asserted the label — but nothing asserted that any nav entry
   * NAMED it, and nothing in the tree links to `/uretim/emirler`. So a delivered screen could only be
   * opened by typing the URL, and the order detail sat behind a list nobody could reach (#363 review,
   * P3-3). The lesson is in the case beside this file: assert the LINK, not the label it would use.
   */
  'manufacturing.orders.list',
  /**
   * Listed together with the routes that serve them (FIN-UI-1b / FIN-T06). Each renders only where
   * the server's snapshot carries the capability; the new draft, the detail and the propose screen
   * have none. The reversal checker queue is a separate work list and therefore has its own entry.
   */
  'finance.receipts.list',
  'finance.customer-instruments.list',
  'finance.given-instruments.list',
  'finance.official-invoice-import.upload',
  'finance.official-invoice-import.approve',
  'finance.receipts.reverse.approve',
  'finance.bank-accounts.list',
  'finance.cash-accounts.list',
  'finance.treasury-desk.view',
  'finance.dbs.workspace',
  'finance.company-cards.workspace',
  'finance.supplier-advances.workspace',
  /**
   * Listed together with the routes that serve them (ACC-V0b). Each renders only where the server's
   * snapshot carries the capability — staged until the acc01 acceptance — and the propose screen and
   * the journal detail are reached from their own list, never from the sidebar.
   */
  'accounting.periods.list',
  'accounting.journals.list',
  'accounting.finance-rejections.list',
  'accounting.journal-reversals.general-manager',
  'accounting.posting-queues',
  'accounting.subledger-reconciliation',
  'accounting.fiscal-classifications.manage',
  'accounting.source-vouchers.list',
  'accounting.posting-mappings.read',
  'accounting.invoiced-shipment-costs.prepare',
  'accounting.invoiced-shipment-costs.approve',
  'accounting.invoiced-shipment-costs.reverse',
  'accounting.invoiced-shipment-costs.reverse-approve',
  'accounting.purchase-cost-differences.prepare',
  'accounting.purchase-cost-differences.approve',
  'inventory.opening-stock.record',
  'inventory.opening-stock.approve',
  'inventory.opening-cost-files.preview',
  // P2-c: the Cari opening file closes the same "İlk kurulum ve veri aktarımı" section as the opening stock.
  'cari.opening-batches.prepare',
  'cari.opening-batches.approve',
  'inventory.stock-positions.list',
  'inventory.customer-goods-receipts.list',
  'inventory.subcontract-allocations.release-unused',
  'inventory.stock-transfer.write',
  'inventory.stock-transfer.overage-approve',
  'inventory.stock-transfer.loss-record',
  'inventory.stock-transfer.loss-approve',
  /**
   * Listed together with the routes that serve them (LOG-4b). Each renders only where the server's
   * snapshot carries the capability (staged until the l04 suite); the detail is reached from a row.
   */
  // The L-03 creation screen is NOT here: the L-02 list carries its own primary link, and the rule
  // is exactly one entry point per creation route (coordinator, 19 September 2026). Two links with
  // the same accessible name to one route is what l04's strict-mode violation found, and a screen
  // reader announces it twice.
  'logistics.instructions.list',
  'logistics.subcontract-deliveries.list',
  // AT-025: the operations work list's two separate sections, each shown only to an actor holding its own grant.
  'logistics.operations-work.sales',
  'logistics.operations-work.purchase',
  'logistics.shipments.plan-excess.approve',
  'logistics.transfer-departures.record',
  /**
   * P-01 and P-03 are Purchasing's two list entries. Their create actions live inside their lists
   * under K5, and each detail is reached from a row. Submit and approve are controls inside their
   * respective details, never routes or navigation items.
   */
  'purchasing.unordered-acceptances.record',
  'purchasing.requests.list',
  'purchasing.orders.list',
  'purchasing.invoices.list',
  'purchasing.service-orders.list',
  /**
   * SY-01 read subset, listed with the route that serves it. It renders only where the server granted
   * `identity.assignments.read` company-wide; the role card is reached from a row.
   */
  'identity.assignments.list',
  /** UI-K02 (KLN-D2): the read-only audit log, drawn only where the server granted `identity.audit.read` company-wide. */
  'identity.audit.list',
  /** SAT-D61…D70: the Settings discount limit screen, drawn only where the server granted its one name. */
  'settings.sales-discount-limits.manage',
  /** MOD-03: the Settings tax master screen, drawn only where the server granted its one name. */
  'settings.tax-master.manage',
  /** F-025 / B-11: the Settings exchange rate screen, drawn only where the server granted its read name. */
  'settings.exchange-rates.read',
  /** F-029 S4b (SAT-D5): the Settings delivery tolerance screen, drawn only where the server granted its one name. */
  'settings.sales-delivery-tolerances.manage',
  /** F-029 S4b (SAT-D6): the Settings approval amount threshold screen, drawn only where the server granted its one name. */
  'settings.sales-approval-thresholds.manage',
  /** KIM-D34: the Settings login attempt limit screen, drawn only where the server granted its one name. */
  'settings.login-rate-limit.manage',
  /** F-004, KIM-D37: the Settings unit conversion policy screen, drawn only where the server granted its one name. */
  'settings.unit-conversion-policies.manage',
  /** F-029 S1/S2 (URN-D2): the Settings unit profile screen, drawn only where the server granted its one name. */
  'settings.unit-profiles.manage',
  'settings.money-profiles.manage',
  'settings.sales-contract-discount-limit.manage',
  'settings.collateral-types.manage',
  'settings.finance-opening-period.manage',
  'settings.manufacturing-scrap-cost.manage',
  'settings.notification-retention.manage',
  'settings.work-approval-duration.manage',
  'settings.ai-gateway.manage',
  'settings.legal-deadline-calendar.manage',
  'settings.legal-deadlines.read',
  'settings.document-number-series.manage',
  'settings.finance-policies.prepare',
  'settings.cash-count-difference-policies.prepare',
  'settings.bank-institutions.prepare',
  'settings.collateral-rate-policies.prepare',
  'settings.purchase-invoice-variance-policies.manage',
  'settings.goods-receipt-overdelivery-policies.manage',
  'settings.weighing-difference-policies.manage',
  'settings.warehouse-transfer-scale.manage',
  'settings.sales-subcontract-tax-default.manage',
  'settings.purchasing-subcontract-tax-default.manage',
  'documents.company-branding.manage',
  'documents.templates.sales.prepare',
  'documents.templates.inventory.prepare',
  'documents.templates.logistics.prepare',
  'settings.manufacturing-parameter-profiles.read',
  'settings.manufacturing-tolerance-profiles.read',
  /** URT-D89: the Settings work center capacity screen, drawn only where the server granted its one name. */
  'settings.work-center-capacities.manage',
  /** API-98, KIM-D49: the Settings expense and service type lists, drawn only where the server granted its one name. */
  'settings.reference-lists.manage',
  /** B-14, KIM-D51: the Settings paint color and scrap kind lists, drawn only where the server granted its one name. */
  'settings.production-reference-lists.manage',  /** İP-15, FNS-D145: the Settings cost centers, drawn only where the server granted its one name. */
  'settings.cost-centers.manage',
  /** İP-15 3b-1 (S28.2): the Settings employee advance policy, drawn only where the server granted its one name. */
  'settings.employee-advance-policy.manage',
  /** İP-15, FNS-D152: the Settings fixed asset class list, drawn only where the server granted its one name. */
  'settings.fixed-asset-classes.manage',
  /** İP-15, FNS-D146: the Organization fixed asset cards, drawn only where the server granted its one name. */
  'organization.fixed-assets.manage',
  /** İP-15, FNS-D142: the Organization employee list, drawn only where the server granted its one name. */
  'organization.employees.manage',
]

/** Nav label per capability. Only rendered when the server granted the capability. */
export const CAPABILITY_NAV_LABEL: Record<CapabilityId, string> = {
  'work.delegations.manage': 'İş kuralları ve vekâletler',
  'work.outbox.stuck-deliveries': 'Takılan teslimler',
  'cari.parties.list': 'Cari kartlar',
  'cari.tax-identity-change.work-decision': '',
  'cari.legal-name-change.work-decision': '',
  // No nav entry, and this one is a DECISION rather than the usual "reached from a row": K5 (Sinan,
  // 20 Eylül 2026, #66 5748258299) puts creation inside the relevant list as a single authorised
  // "Yeni …" action and names cari among the modules whose parallel sidebar-create must not be
  // duplicated. C-01 carries that action now. The entry is removed and the list's link is added in
  // the SAME change, because removing one without the other is the MFG-02 condition
  // `navEntryPointInvariant.test.ts` exists to catch.
  'cari.parties.create': '',
  'cari.accounts.link': 'Cariyi şirkete bağla',
  // No nav entry: the detail is reached from a row, never from the sidebar.
  'cari.parties.detail': '',
  // Nor this one: it is reached from the card of the record it edits.
  'cari.accounts.contact.update': '',
  'product.items.list': 'Ürünler',
  // K5: create is reached through the list's single action, never from the sidebar.
  'product.items.create': '',
  // The 360 is reached from a row and the editor from the card it edits. Therefore
  // `NAV_CAPABILITIES` gains exactly one Product entry when the routes are mounted.
  'product.items.detail': '',
  'product.items.edit': '',
  'organization.sites.list': 'Organizasyon',
  // Nor this one: the card is reached from a location row, never from the sidebar. So
  // `NAV_CAPABILITIES` gains exactly ONE Organization entry when the routes are mounted.
  'organization.locations.detail': '',
  // ORG-03 DOES get one: its only entry point is the sidebar, because a holder of
  // work-centers.read without locations.read never reaches ORG-01 to be linked from it.
  // So Organization's sidebar goes from one entry to two — a list each, no card, no control.
  'organization.work-centers.list': 'İş merkezleri',
  // ORG-04: reached from a work-centre row, never from the sidebar; Organization keeps two entries.
  'organization.work-centers.detail': '',
  // ORG-05: its only entry point is the sidebar.
  'organization.company.tax-id': 'Şirket vergi numarası',
  'organization.company-tax-id-change.work-decision': '',
  'sales.drafts.list': 'Satış siparişleri',
  'identity.access-grant-request.work-decision': '',
  'sales.contract-discount.work-decision': '',
  'sales.customer-return.work-decision': '',
  'sales.remainder-change.work-decision': '',
  'sales.risk-exception.work-decision': '',
  'sales.over-delivery-request.work-decision': '',
  'sales.discount-exception.work-decision': '',
  'sales.price-floor-exception.work-decision': '',
  'sales.quote-conversion-request.work-decision': '',
  'sales.request.work-decision': '',
  'sales.order-draft.work-decision': '',
  'sales.invoice.work-decision': '',
  'sales.subcontract-invoice.work-decision': '',
  // K5: creation is reached through the list's authorised action, never a parallel sidebar entry.
  'sales.drafts.create': '',
  // Nor this one: the 360 is reached from a list row, never from the sidebar.
  'sales.drafts.detail': '',
  'sales.dispatches.list': 'Sevkiyat / irsaliyeler',
  'sales.invoice-candidates.list': 'Faturaya hazır',
  'sales.invoices.list': 'Satış faturaları',
  'sales.invoices.official-cancellation': 'Resmî fatura iptal kaydı',
  'sales.reports.view': 'Satış raporları',
  /**
   * KLN-D126 (applies SAT-D8; Sinan 8 Dec 2026, #1189 SINAN-CEVAP 7531741765: "Müşteri iadeleri ayrı menü girişi
   * olmaz"): the return list has no sidebar entry. It is opened from the Satış faturaları list (a return is recorded
   * against an invoice) and from the order's return view; the links are pinned in `sales/SalesInvoiceListPage.test.tsx`
   * and `sales/SalesDraftCustomerReturns.test.tsx`.
   */
  'sales.customer-returns.list': '',
  // UI-70b: create and detail are reached from the return list, never from the sidebar.
  'sales.customer-returns.create': '',
  'sales.customer-returns.detail': '',
  'sales.requests.list': 'Satış talepleri',
  'sales.quotes.list': 'Satış teklifleri',
  'sales.contracts.list': 'Satış bağlantıları',
  'manufacturing.orders.list': 'Üretim emirleri',
  // Nor this one: an order is opened from the list or by its id, never from the sidebar. So
  // `NAV_CAPABILITIES` gains exactly ONE Manufacturing entry.
  'manufacturing.orders.detail': '',
  // K5: creation is reached from the order list; detail is reached from the saved plan result.
  'manufacturing.plans.work-decision': '',
  'manufacturing.plans.create': '',
  'manufacturing.plans.detail': '',
  // MFG-PLAN-LIST: reached from the order list and plan detail, so the sidebar keeps ONE Manufacturing entry.
  'manufacturing.plans.list': '',
  // URT-S13: the monthly scrap prices are reached from the order list, so the sidebar keeps ONE Manufacturing entry.
  'manufacturing.scrap-prices.list': '',
  'finance.receipts.list': 'Tahsilat taslakları',
  'finance.customer-instruments.list': 'Müşteri çekleri ve senetleri',
  'finance.given-instruments.list': 'Verilen çek ve senetler',
  'finance.official-invoice-import.upload': 'Onaylı fatura taksit kaynağı yükle',
  'finance.official-invoice-import.approve': 'Resmî fatura aktarım onayları',
  'finance.allocations.list': 'Finansal dağıtımlar',
  'finance.open-items.list': 'Açık kalemler',
  'finance.open-items.detail': '',
  'finance.party-ledger.accounting': 'Cari hesaplar',
  'finance.party-ledger.cari': 'Cari hesap takibi',
  'finance.party-balance-transfers.record': 'Cari bakiye devri',
  'finance.bank-statements.read': 'Banka ekstresi',
  'finance.receipts.reverse.approve': 'Ters kayıt onayları',
  'finance.bank-accounts.list': 'Banka hesapları',
  // None of these three: the new draft is entered from a Cari account, the detail from a list row and
  // the propose screen from the F-04 list, never from the sidebar.
  'finance.receipts.draft': '',
  'finance.receipts.detail': '',
  'finance.bank-accounts.propose': '',
  'finance.manual-bank-payments.list': 'Giden ödemeler',
  'finance.manual-bank-payments.create': '',
  'finance.manual-bank-payments.detail': '',
  'finance.expense-claims.submit-own': 'Masraf beyanlarım',
  'finance.expense-claims.manage': 'Masraf beyanları',
  'finance.employee-advances.manage': 'İş avansları',
  'finance.employee-advances.approve': '',
  'finance.employee-advances.payment-approve': '',
  'finance.expense-payments.workspace': 'Masraf ödemeleri',
  'finance.cash-transfers.workspace': 'Virman ve döviz bozdurma',
  'finance.cash-exchange-book-values.prepare': 'Döviz defter değeri hazırla',
  'finance.cash-exchange-book-values.approve': 'Döviz defter değeri onayları',
  'finance.credit-limits.list': 'Kredi limitleri',
  'finance.collaterals.list': 'Müşteri teminatları',
  'finance.opening-balances.list': 'Açılış bakiyeleri',
  'finance.cash-accounts.list': 'Kasa hesapları',
  'finance.treasury-desk.view': 'Hazine masası',
  'finance.dbs.workspace': 'DBS hatları',
  'finance.company-cards.workspace': 'Şirket kartları',
  'finance.supplier-advances.workspace': 'Tedarikçi avansları',
  'finance.manual-bank-payment.work-decision': '',
  'finance.cash-receipt.work-decision': '',
  'finance.expense-claim.work-decision': '',
  'finance.recorded-expense-payment.work-decision': '',
  'finance.cash-transfer.work-decision': '',
  'price-lists.price-list-version.work-decision': '',
  'price-lists.package-standard-version.work-decision': '',
  'finance.bank-account-iban-change.work-decision': '',
  'finance.bank-account.work-decision': '',
  'finance.party-credit-limit.work-decision': '',
  'finance.credit-movement.work-decision': '',
  'finance.cash-exchange-book-value.work-decision': '',
  'finance.bank-credit-limit.work-decision': '',
  'finance.opening-balance.work-decision': '',
  'finance.opening-balance-reversal.work-decision': '',
  'finance.expense-payment.work-decision': '',
  'finance.manual-bank-payment-reversal.work-decision': '',
  'finance.manual-receipt-reversal.work-decision': '',
  'finance.official-sales-invoice.work-decision': '',
  'finance.official-invoice-import.work-decision': '',
  'finance.cash-account.work-decision': '',
  'finance.cash-account-passivation.work-decision': '',
  'finance.cash-account-reactivation.work-decision': '',
  'finance.credit-account.work-decision': '',
  'finance.credits.workspace': 'Krediler',
  'finance.official-sales-invoices.record': 'Resmî satış faturaları',
  'finance.official-sales-invoices.approve': 'Resmî satış faturası onayları',
  'accounting.manufacturing-cost-differences.prepare': 'Üretim maliyet farkları',
  'accounting.manufacturing-cost-differences.approve': 'Üretim maliyet farkı onayları',
  'accounting.invoice-line-cogs.prepare': 'Fatura satırı muhasebe düzeltmesi',
  'accounting.invoice-line-cogs.approve': 'Fatura satırı düzeltme onayı',
  'identity.users.manage': 'Kullanıcı yönetimi',
  'paint-memberships.manage': 'Boya ürünleri',
  'accounting.periods.list': 'Muhasebe dönemleri',
  'accounting.journals.list': 'Muhasebe fişleri',
  'accounting.finance-rejections.list': 'Finans retleri',
  // S26b: a menu entry only — no Onaylarım item and no count.
  'accounting.journal-reversals.general-manager': 'Ters kayıt onayları — Genel Müdür',
  'accounting.posting-queues': 'Muhasebe kontrol',
  'accounting.subledger-reconciliation': 'Mutabakat',
  'accounting.fiscal-classifications.manage': 'Mali sınıflandırma',
  // Staged until the actual M-06 browser acceptance; no sidebar publication yet.
  'accounting.trial-balance': '',
  'accounting.source-vouchers.list': 'Kaynak fişler',
  'accounting.posting-mappings.read': 'SMM hesap eşlemeleri',
  'accounting.invoiced-shipment-costs.prepare': 'Sevk SMM hazırlama',
  'accounting.invoiced-shipment-costs.approve': 'Sevk SMM onayı',
  'accounting.invoiced-shipment-costs.reverse': 'Sevk SMM ters kayıt önerileri',
  'accounting.invoiced-shipment-costs.reverse-approve': 'Sevk SMM ters kayıt onayı',
  'accounting.purchase-cost-differences.prepare': 'Alış maliyeti farkı hazırlama',
  'accounting.purchase-cost-differences.approve': 'Alış maliyeti farkı onayı',
  // NAV-OPENING-01: the one-time opening count is set-up work, drawn under Ayarlar (see NAV_GROUPS). Same route,
  // same capability; only the sidebar place and its wording changed.
  'inventory.transfer-overage.work-decision': '',
  'inventory.stock-scrap.work-decision': '',
  'inventory.stock-count.work-decision': '',
  'inventory.transfer-loss.work-decision': '',
  'inventory.opening-cost.work-decision': '',
  'inventory.opening-stock.record': 'Açılış stokları',
  'inventory.opening-stock.approve': 'Açılış partisi onayları',
  'inventory.opening-cost-files.preview': 'Açılış maliyeti dosyası',
  'cari.opening-batches.prepare': 'Cari açılış dosyası',
  'cari.opening-batches.approve': 'Cari açılış onayları',
  'inventory.stock-positions.list': 'Stok / malzeme pozisyonu',
  'inventory.customer-goods-receipts.list': 'Müşteri malı',
  'inventory.subcontract-allocations.release-unused': 'Kullanılmayan fason ayırmayı bırak',
  'inventory.stock-transfer.write': 'Depo transferi planlama',
  'inventory.stock-transfer.overage-approve': 'Transfer fazla kabul onayları',
  'inventory.stock-transfer.loss-record': 'Transfer kayıp talepleri',
  'inventory.stock-transfer.loss-approve': 'Transfer kayıp onayları',
  'identity.assignments.list': 'Kullanıcılar ve yetkiler',
  // The role card is opened from a row of the access list, never from the sidebar.
  'identity.roles.detail': '',
  'identity.audit.list': 'Denetim kaydı',
  'settings.sales-discount-limits.manage': 'İskonto limitleri',
  'settings.purchase-invoice-variance-policies.manage': 'Alış faturası fark toleransı',
  'settings.goods-receipt-overdelivery-policies.manage': 'Fazla teslim eşikleri',
  'settings.weighing-difference-policies.manage': 'Satış kantar farkı oranı',
  'settings.warehouse-transfer-scale.manage': 'Depo transfer tartısı',
  'settings.sales-subcontract-tax-default.manage': 'Satış fason vergi varsayılanı',
  'settings.purchasing-subcontract-tax-default.manage': 'Alış fason vergi varsayılanı',
  'documents.company-branding.manage': 'Şirket logosu ve anteti',
  'documents.templates.sales.prepare': 'Satış belge şablonu',
  'documents.templates.sales.publish': '',
  'documents.templates.inventory.prepare': 'Stok etiket şablonu',
  'documents.templates.inventory.publish': '',
  'documents.templates.logistics.prepare': 'Lojistik belge şablonu',
  'documents.templates.logistics.publish': '',
  'settings.tax-master.manage': 'Vergi (KDV / tevkifat)',
  'settings.exchange-rates.read': 'Kurlar',
  'settings.sales-delivery-tolerances.manage': 'Teslim toleransı',
  'settings.sales-approval-thresholds.manage': 'Onay tutar eşikleri',
  'settings.login-rate-limit.manage': 'Giriş deneme sınırı',
  'settings.unit-conversion-policies.manage': 'Birim çevrim politikası',
  'settings.unit-profiles.manage': 'Birim profilleri',
  'settings.money-profiles.manage': 'Para profilleri',
  'settings.sales-contract-discount-limit.manage': 'Sözleşme iskonto sınırı',
  'settings.collateral-types.manage': 'Teminat türleri ve oranları',
  'settings.finance-opening-period.manage': 'Finans açılış dönemi',
  'settings.manufacturing-scrap-cost.manage': 'Fire maliyete katılımı',
  'settings.notification-retention.manage': 'Bildirim etkinlik süresi',
  'settings.work-approval-duration.manage': 'Onay süreleri',
  'settings.ai-gateway.manage': 'Yapay zekâ yönetimi',
  'settings.legal-deadline-calendar.manage': 'Yasal süre takvimi',
  'settings.legal-deadlines.read': 'Yaklaşan yasal süreler',
  'settings.document-number-series.manage': 'Belge numara serileri',
  'settings.finance-policies.prepare': 'Finans onay politikaları',
  'settings.cash-count-difference-policies.prepare': 'Kasa sayım fark politikaları',
  'settings.bank-institutions.prepare': 'Banka kurumları',
  'settings.collateral-rate-policies.prepare': 'Teminat oran politikaları',
  'settings.manufacturing-parameter-profiles.read': 'Üretim parametre profilleri',
  'settings.manufacturing-tolerance-profiles.read': 'Üretim tolerans profilleri',
  'settings.work-center-capacities.manage': 'İş merkezi kapasitesi',
  'settings.reference-lists.manage': 'Masraf ve hizmet tipleri',
  'settings.production-reference-lists.manage': 'Boya rengi ve hurda türü',
  'settings.cost-centers.manage': 'Masraf merkezleri',
  'settings.employee-advance-policy.manage': 'Çalışan avansı',
  'settings.fixed-asset-classes.manage': 'Demirbaş sınıfları',
  'organization.fixed-assets.manage': 'Demirbaş kartları',
  'organization.employees.manage': 'Çalışanlar',
  // Not these two: a period is proposed from the M-07 list and a journal opened from a row.
  'accounting.periods.propose': '',
  'accounting.journals.detail': '',
  'accounting.normal-journal-drafts.create': '',
  'accounting.normal-journal-drafts.detail': '',
  'accounting.normal-journal-drafts.approve': '',
  'accounting.manufacturing-cost-difference.work-decision': '',
  'accounting.invoice-line-cogs-correction.work-decision': '',
  'accounting.inventory-cost-cancellation.work-decision': '',
  'accounting.source-voucher.work-decision': '',
  'accounting.invoiced-shipment-cost.work-decision': '',
  'accounting.purchase-cost-difference.work-decision': '',
  'accounting.posting-mapping.work-decision': '',
  'accounting.approved-source-catalog.work-decision': '',
  'accounting.journal-reversal.work-decision': '',
  'accounting.period-opening.work-decision': '',
  'accounting.period-reopening.work-decision': '',
  'accounting.normal-journal-draft.work-decision': '',
  'logistics.instructions.list': 'Yükleme talimatları',
  'logistics.subcontract-deliveries.list': 'Fason teslimler',
  'logistics.subcontract-deliveries.create': '',
  'logistics.subcontract-deliveries.detail': '',
  'logistics.subcontract-deliveries.issue': '',
  'logistics.subcontract-deliveries.load': '',
  'logistics.subcontract-deliveries.weigh': '',
  'logistics.subcontract-deliveries.ship': '',
  'logistics.subcontract-deliveries.weighing-correct': '',
  // Neither of these two: the new-instruction screen is reached from the L-02 list's own primary
  // link (one entry point per creation route, the Finance and Accounting precedent), and an
  // instruction is opened from a list row — never from the sidebar.
  'logistics.instructions.create': '',
  'logistics.instructions.detail': '',
  // AT-025: one sidebar entry per section, because each section is its own grant.
  'logistics.operations-work.sales': 'Operasyon işleri — Satış',
  'logistics.operations-work.purchase': 'Operasyon işleri — Satın alma',
  'logistics.dispatch-note.work-decision': '',
  'logistics.customer-return.work-decision': '',
  'logistics.weighing-difference.work-decision': '',
  'logistics.plan-excess.work-decision': '',
  'logistics.shipments.plan-excess.approve': 'Plan üstü sevk onayı',
  'logistics.transfer-departures.record': 'Transfer çıkışları',
  'purchasing.request.work-decision': '',
  'purchasing.order.work-decision': '',
  'purchasing.order-line-stock.work-decision': '',
  'purchasing.order-line-department.work-decision': '',
  'purchasing.order-line-general-manager.work-decision': '',
  'purchasing.order-line-second-manager.work-decision': '',
  'purchasing.supplier-return-cost-exception.work-decision': '',
  'purchasing.goods-receipt-batch.work-decision': '',
  'purchasing.invoice-variance.work-decision': '',
  'purchasing.service-order.work-decision': '',
  'purchasing.unordered-acceptances.record': 'Siparişsiz kabul',
  'purchasing.requests.list': 'Satın alma talepleri',
  // K5: create is reached through the list's single action; detail is reached from a row.
  'purchasing.requests.create': '',
  'purchasing.requests.detail': '',
  'purchasing.orders.list': 'Satın alma siparişleri',
  'purchasing.invoices.list': 'Alış faturaları',
  'purchasing.invoices.detail': '',
  'purchasing.additional-costs.read': '',
  'purchasing.service-orders.list': 'Hizmet ve fason alışları',
  'purchasing.service-orders.create': '',
  'purchasing.service-orders.detail': '',
  // P-04 is staged and, once published, is reached from the list. The detail is reached from a row.
  'purchasing.orders.create': '',
  'purchasing.orders.detail': '',
}

/**
 * The price list's own list capability (#590). It is a sidebar entry without being a shell capability:
 * it is granted by `product.price-lists.read` alone, never by a Sales permission.
 */
export type PriceListNavEntry = Extract<PriceListCapabilityId, 'price-lists.list'>

/**
 * Menü dilimi 6a (Sinan, 8 Aralık 2026, #1189 SINAN-CEVAP 7531741765): the personal Work pages drawn in Çalışma
 * Merkezi. They are not capabilities; `navEntries.ts` draws each exactly when its route's own gate would open.
 */
export type WorkNavEntry = 'work.nav.approvals' | 'work.nav.tasks' | 'work.nav.notifications'

/**
 * SINAN-CEVAP 7708216129 md.1 (#1189, 14 Aralık 2026; NEEDS-SINAN 7660971219, KLN-D1 "12 Raporlar"): the report centre
 * is drawn for every signed-in actor. It is not a capability and opens no permission: the server lists only the reports
 * the actor may read and re-authorizes every run; with none, the page says so.
 */
export type ReportsNavEntry = 'reports.nav.center'

export const REPORTS_NAV_LABEL: Readonly<Record<ReportsNavEntry, string>> = {
  'reports.nav.center': 'Rapor merkezi',
}

export const WORK_NAV_LABEL: Readonly<Record<WorkNavEntry, string>> = {
  'work.nav.approvals': 'Onaylarım',
  'work.nav.tasks': 'Görevlerim',
  'work.nav.notifications': 'Bildirimlerim',
}

/**
 * Menü dilimi 6d (Sinan, 8 Aralık 2026, #1189 SINAN-CEVAP 7531741765; UX report §2.2 "Ayarlar — menüde yalnız
 * kategoriler"): Ayarlar draws ten categories instead of its ~40 screens. A category is a HEADING, never a permission:
 * it is drawn exactly when one of its screens is granted, and its page (`/ayarlar/kategori/<id>`) lists only the granted
 * screens, each still behind its own route gate. Every screen, route, label and capability is unchanged.
 */
export type SettingsCategoryId =
  | 'company'
  | 'units'
  | 'tax'
  | 'sales-rules'
  | 'purchasing-warehouse'
  | 'manufacturing'
  | 'finance'
  | 'workflow-ai'
  | 'system'
  | 'setup'

/**
 * Menü dilimi 6e (UX report §2.2 "[birleştir]"): a work area's related screens drawn as ONE entry that opens a page of
 * them — Muhasebe's cost corrections, control and account definitions, Finans' period operations. Same rule as an
 * Ayarlar category: drawn only with a granted screen, every screen behind its own gate, nothing else changes.
 */
export type WorkAreaHubId = 'cost-corrections' | 'accounting-control' | 'account-definitions' | 'period-operations'

export type NavHubId = SettingsCategoryId | WorkAreaHubId

export type SettingsCategoryNavEntry = `hub.${NavHubId}`

export interface NavHub {
  readonly id: NavHubId
  readonly label: string
  /** The hub page's own static route. */
  readonly path: string
  /** The screens of the hub, in drawn order; each a `NAV_CAPABILITIES` entry. */
  readonly entries: readonly CapabilityId[]
}

/** An Ayarlar category is a hub whose page lives under `/ayarlar/kategori/`. */
export type SettingsCategory = NavHub

export const settingsCategoryPath = (id: SettingsCategoryId) => `/ayarlar/kategori/${id}`
export const hubEntry = (id: NavHubId): SettingsCategoryNavEntry => `hub.${id}`

export const SETTINGS_CATEGORIES: readonly SettingsCategory[] = [
  {
    id: 'company',
    path: settingsCategoryPath('company'),
    label: 'Şirket ve organizasyon',
    entries: [
      'organization.sites.list',
      'organization.work-centers.list',
      // URT-D89: the work center capacity follows the work centers it belongs to.
      'settings.work-center-capacities.manage',
      'organization.company.tax-id',
      'documents.company-branding.manage',
      'documents.templates.sales.prepare',
      'documents.templates.inventory.prepare',
      'documents.templates.logistics.prepare',
      'settings.document-number-series.manage',
    ],
  },
  {
    id: 'units',
    path: settingsCategoryPath('units'),
    label: 'Birim, para ve kur',
    // KLN-D2 order kept: units before rates (F-004, KIM-D37; F-029 S1/S2; F-025 / B-11).
    entries: ['settings.unit-conversion-policies.manage', 'settings.unit-profiles.manage', 'settings.money-profiles.manage', 'settings.exchange-rates.read'],
  },
  {
    id: 'tax',
    path: settingsCategoryPath('tax'),
    label: 'Vergi',
    entries: ['settings.tax-master.manage', 'settings.sales-subcontract-tax-default.manage', 'settings.purchasing-subcontract-tax-default.manage'],
  },
  {
    id: 'sales-rules',
    path: settingsCategoryPath('sales-rules'),
    label: 'Satış kuralları',
    entries: ['settings.sales-discount-limits.manage', 'settings.sales-contract-discount-limit.manage', 'settings.sales-delivery-tolerances.manage', 'settings.sales-approval-thresholds.manage', 'settings.weighing-difference-policies.manage'],
  },
  {
    id: 'purchasing-warehouse',
    path: settingsCategoryPath('purchasing-warehouse'),
    label: 'Satın alma ve depo',
    // API-98 (KIM-D49): the company reference lists are the expense and service types.
    entries: ['settings.purchase-invoice-variance-policies.manage', 'settings.goods-receipt-overdelivery-policies.manage', 'settings.warehouse-transfer-scale.manage', 'settings.reference-lists.manage'],
  },
  {
    id: 'manufacturing',
    path: settingsCategoryPath('manufacturing'),
    label: 'Üretim',
    // B-14 (KIM-D51): the production reference lists are the paint colours and scrap types.
    entries: ['settings.manufacturing-parameter-profiles.read', 'settings.manufacturing-tolerance-profiles.read', 'settings.manufacturing-scrap-cost.manage', 'settings.production-reference-lists.manage'],
  },
  {
    id: 'finance',
    path: settingsCategoryPath('finance'),
    label: 'Finans',
    // İP-15 (FNS-D145, FNS-D152, FNS-D146): cost centers, fixed asset classes and fixed asset cards close the Finance section.
    entries: ['settings.finance-policies.prepare', 'settings.cash-count-difference-policies.prepare', 'settings.bank-institutions.prepare', 'settings.collateral-types.manage', 'settings.collateral-rate-policies.prepare', 'settings.finance-opening-period.manage', 'settings.cost-centers.manage', 'settings.employee-advance-policy.manage', 'settings.fixed-asset-classes.manage', 'organization.fixed-assets.manage', 'organization.employees.manage'],
  },
  {
    id: 'workflow-ai',
    path: settingsCategoryPath('workflow-ai'),
    label: 'İş akışı ve yapay zekâ',
    entries: ['settings.work-approval-duration.manage', 'settings.notification-retention.manage', 'settings.legal-deadline-calendar.manage', 'settings.ai-gateway.manage'],
  },
  {
    id: 'system',
    path: settingsCategoryPath('system'),
    label: 'Sistem yönetimi',
    // KLN-D2: users, roles, audit log; KIM-D34: the group-wide sign-in attempt limit.
    entries: ['identity.assignments.list', 'identity.users.manage', 'identity.audit.list', 'settings.login-rate-limit.manage'],
  },
  {
    id: 'setup',
    path: settingsCategoryPath('setup'),
    label: 'İlk kurulum ve veri aktarımı',
    // NAV-OPENING-01, P2-b/P2-c (YOL-D51), menü dilimi 6b: opening stock, the Cari opening file, the opening balances.
    entries: ['inventory.opening-stock.record', 'inventory.opening-stock.approve', 'inventory.opening-cost-files.preview', 'cari.opening-batches.prepare', 'cari.opening-batches.approve', 'finance.opening-balances.list'],
  },
]

export const WORK_AREA_HUBS: readonly NavHub[] = [
  {
    id: 'period-operations',
    label: 'Dönem işlemleri',
    path: '/finans/donem-islemleri',
    entries: ['finance.cash-exchange-book-values.prepare', 'finance.party-balance-transfers.record'],
  },
  {
    id: 'accounting-control',
    label: 'Kontrol',
    path: '/muhasebe/kontroller',
    entries: ['accounting.posting-queues', 'accounting.source-vouchers.list', 'accounting.subledger-reconciliation'],
  },
  {
    id: 'cost-corrections',
    label: 'Maliyet düzeltmeleri',
    path: '/muhasebe/maliyet-duzeltmeleri',
    // Each correction's approvals are in Çalışma Merkezi › Onaylarım (menü dilimi 6a).
    entries: [
      'accounting.invoiced-shipment-costs.prepare',
      'accounting.invoiced-shipment-costs.reverse',
      'accounting.purchase-cost-differences.prepare',
      'accounting.manufacturing-cost-differences.prepare',
      'accounting.invoice-line-cogs.prepare',
    ],
  },
  {
    id: 'account-definitions',
    label: 'Hesap tanımları',
    path: '/muhasebe/hesap-tanimlari',
    entries: ['accounting.fiscal-classifications.manage', 'accounting.posting-mappings.read'],
  },
]

/** Anything a sidebar group may hold: a shell capability from `NAV_CAPABILITIES`, the price list, a Work page or an Ayarlar category. */
export type NavEntryId = CapabilityId | PriceListNavEntry | WorkNavEntry | ReportsNavEntry | SettingsCategoryNavEntry

/** One workspace entry per module; either existing action capability can open its fresh route gate.
 * The page and its owner API separately authorize preparation and publication. */
export const NAV_PURPOSE_CAPABILITIES: Readonly<Partial<Record<NavEntryId, readonly CapabilityId[]>>> = {
  'documents.templates.sales.prepare': ['documents.templates.sales.prepare', 'documents.templates.sales.publish'],
  'documents.templates.inventory.prepare': ['documents.templates.inventory.prepare', 'documents.templates.inventory.publish'],
  'documents.templates.logistics.prepare': ['documents.templates.logistics.prepare', 'documents.templates.logistics.publish'],
  // İP-15 3b-2 (decision (a)): the preparer, the independent approver and the payment approver open the same page.
  'finance.employee-advances.manage': [
    'finance.employee-advances.manage',
    'finance.employee-advances.approve',
    'finance.employee-advances.payment-approve',
  ],
}

export type NavGroupId =
  | 'work'
  | 'sales'
  | 'purchasing'
  | 'manufacturing'
  | 'stock-logistics'
  | 'product'
  | 'cari'
  | 'finance'
  | 'accounting'
  | 'reports'
  | 'settings'

export interface NavGroup {
  readonly id: NavGroupId
  readonly label: string
  readonly entries: readonly NavEntryId[]
  /**
   * A visible section label (NAV-OPENING-01, KLN-D2). The named entry opens a section that runs to the next named
   * entry; the label is drawn directly above the section's first GRANTED entry. It is words only: not a link, not a
   * control and never a permission — it is drawn only together with a granted entry of its section, never on its own.
   */
  readonly subheadings?: Readonly<Partial<Record<NavEntryId, string>>>
}

/**
 * The sidebar's work-area groups, in drawn order. KLN-D1/D2 (Sinan, 3 November 2026,
 * `docs/decisions/SINAN_KARARLARI_2026-11-03_MENU.md`) replaced the UX v1.2 order: Satış · Satın Alma · Üretim ·
 * Stok & Lojistik · Ürün & Hizmet · Cari · Finans & Hazine · Muhasebe · Ayarlar (Ana Veriler / Sistem Yönetimi).
 * Belgeler is a menu heading in KLN-D1 too, but no published entry belongs to it yet, so it is not drawn (below).
 * Raporlar is drawn for every signed-in actor (SINAN-CEVAP 7708216129 md.1). "Ana sayfa" is not a group: it is the single `NAV_HOME` link above them.
 * Only WHERE entries are drawn changed; every capability, route and leaf label is the same.
 *
 * A group is a HEADING, never a permission. It has no capability of its own and is drawn exactly when
 * at least one of its entries is granted, so an authorised entry can never be lost to its group, and a
 * group with nothing granted is not drawn at all.
 *
 * Belgeler is absent on purpose. It gets a group the day a real, published workspace exists for it; until then a
 * group would be empty or a planned link, and neither is ever drawn. Raporlar is the one heading drawn without a
 * capability: Sinan chose it for every signed-in actor (SINAN-CEVAP 7708216129 md.1); its page and the server still
 * authorize every report.
 *
 * Leaf labels are `CAPABILITY_NAV_LABEL`'s, unchanged. The preview's proposed leaf names (e.g.
 * "Satış siparişleri", "Stok durumu") belong to their pages and are not this package's to change.
 */
export const NAV_GROUPS: readonly NavGroup[] = [
  {
    id: 'work',
    label: 'Çalışma Merkezi',
    /**
     * Menü dilimi 6a (Sinan, 8 Aralık 2026): Onaylarım · Görevlerim · Bildirimlerim · Yaklaşan yasal süreler · İş kuralları
     * ve vekâletler. Every module's "… onayları" entry is drawn here, under "Onaylarım", instead of in its module: the
     * entries, routes and capabilities are the same, only where they are drawn moved. The setup approvals (opening
     * stock, Cari opening file) stay with their set-up section in Ayarlar.
     */
    entries: [
      'work.nav.approvals',
      'finance.official-sales-invoices.approve',
      'finance.official-invoice-import.approve',
      'finance.receipts.reverse.approve',
      'finance.cash-exchange-book-values.approve',
      'logistics.shipments.plan-excess.approve',
      'inventory.stock-transfer.overage-approve',
      'inventory.stock-transfer.loss-approve',
      'accounting.invoiced-shipment-costs.approve',
      'accounting.invoiced-shipment-costs.reverse-approve',
      'accounting.purchase-cost-differences.approve',
      'accounting.manufacturing-cost-differences.approve',
      'accounting.invoice-line-cogs.approve',
      'work.nav.tasks',
      'work.nav.notifications',
      'settings.legal-deadlines.read',
      'work.delegations.manage',
      'work.outbox.stuck-deliveries',
    ],
    subheadings: {
      'finance.official-sales-invoices.approve': 'Modül onay listeleri',
      'work.nav.tasks': 'Görevler ve bildirimler',
      'settings.legal-deadlines.read': 'Süreler ve kurallar',
    },
  },
  {
    id: 'sales',
    label: 'Satış',
    entries: ['sales.requests.list', 'sales.quotes.list', 'sales.contracts.list', 'sales.drafts.list', 'sales.dispatches.list', 'sales.invoice-candidates.list', 'sales.invoices.list', 'sales.invoices.official-cancellation', 'sales.reports.view', 'price-lists.list'],
  },
  { id: 'purchasing', label: 'Satın Alma', entries: ['purchasing.requests.list', 'purchasing.orders.list', 'purchasing.service-orders.list', 'purchasing.invoices.list'] },
  { id: 'manufacturing', label: 'Üretim', entries: ['manufacturing.orders.list'] },
  {
    id: 'stock-logistics',
    /**
     * KLN-D1: stock, allocation, loading, shipment, weighing and goods receipt are one menu. The purchase side of the
     * operations work list (L-09, expected receipts) is logistics work, so it moved here from Satın Alma.
     */
    label: 'Stok & Lojistik',
    entries: [
      'inventory.stock-positions.list',
      'inventory.customer-goods-receipts.list',
      'inventory.subcontract-allocations.release-unused',
      'inventory.stock-transfer.write',
      'inventory.stock-transfer.loss-record',
      'logistics.operations-work.sales',
      'logistics.instructions.list',
      'logistics.subcontract-deliveries.list',
      'logistics.operations-work.purchase',
      // Menü dilimi 6b (Sinan 8 Dec 2026, KLN-D1 "mal kabul"): the receipt without an order follows the expected
      // receipts (Mal kabul). Route and capability unchanged; it moved from Satın Alma.
      'purchasing.unordered-acceptances.record',
      'logistics.transfer-departures.record',
    ],
  },
  { id: 'product', label: 'Ürün & Hizmet', entries: ['product.items.list', 'paint-memberships.manage'] },
  {
    id: 'cari',
    label: 'Cari',
    /**
     * Menü dilimi 6b (Sinan 8 Dec 2026, KLN-D1 "Cari … risk"): the credit limits and customer collaterals are drawn
     * here under "Risk"; routes stay under /finans and the capabilities are Finance's, unchanged.
     */
    entries: ['cari.parties.list', 'cari.accounts.link', 'finance.party-ledger.cari', 'finance.credit-limits.list', 'finance.collaterals.list'],
    subheadings: { 'finance.credit-limits.list': 'Risk' },
  },
  {
    id: 'finance',
    label: 'Finans & Hazine',
    entries: [
      'finance.credits.workspace',
      'finance.bank-statements.read',
      'finance.official-sales-invoices.record',
      'finance.receipts.list',
      'finance.manual-bank-payments.list',
      'finance.expense-claims.manage',
      'finance.employee-advances.manage',
      'finance.expense-claims.submit-own',
      'finance.expense-payments.workspace',
      'finance.cash-transfers.workspace',
      'finance.bank-accounts.list',
      'finance.cash-accounts.list',
      'finance.treasury-desk.view',
      'finance.dbs.workspace',
      'finance.company-cards.workspace',
      'finance.supplier-advances.workspace',
      'finance.customer-instruments.list',
      'finance.given-instruments.list',
      'finance.open-items.list',
      'finance.allocations.list',
      'finance.official-invoice-import.upload',
      // Menü dilimi 6e: the foreign currency book value and the Cari balance transfer are one "Dönem işlemleri" entry.
      'hub.period-operations',
    ],
  },
  {
    id: 'accounting',
    label: 'Muhasebe',
    /**
     * Menü dilimi 6e (UX report §2.2): Fişler · Dönemler · Kontrol · Maliyet düzeltmeleri · Cari hesaplar (KLN-D3) ·
     * Hesap tanımları. The three hubs open pages of their screens; every screen and capability is unchanged.
     */
    entries: ['accounting.journals.list', 'accounting.finance-rejections.list', 'accounting.journal-reversals.general-manager',
      'accounting.periods.list', 'hub.accounting-control', 'hub.cost-corrections',
      'finance.party-ledger.accounting', 'hub.account-definitions'],
  },
  { id: 'reports', label: 'Raporlar', entries: ['reports.nav.center'] },
  {
    id: 'settings',
    label: 'Ayarlar',
    /**
     * Menü dilimi 6d: only the ten categories are drawn (`SETTINGS_CATEGORIES`); each opens a category page listing
     * its granted screens. KLN-D2's two sections live on as the categories (Ana Veriler: company, units, tax, sales rules,
     * purchasing and warehouse, manufacturing, finance; Sistem Yönetimi: workflow and system). The setup category stays last (NAV-OPENING-01): an
     * actor holding only the opening-stock capability sees Ayarlar with just that category, and no admin gate.
     */
    entries: SETTINGS_CATEGORIES.map((category) => hubEntry(category.id)),
  },
]

/**
 * Who owns a page that lies under no sidebar entry (NAV-OPENING-01). `/stok/acilis` and everything below it belong
 * to the opening-stock entry by the ordinary longest-entry rule; every OTHER `/stok/…` page (a label card, the
 * movement timeline) is daily stock work and belongs to the stock-positions ENTRY — so to whichever group draws that
 * entry, and only while the actor is granted it. Ownership hangs on the authorised entry, never on a group: a heading
 * gains no permission, and an actor without the entry has no work area claimed for those pages.
 */
export const NAV_PATH_OWNERS: readonly { readonly prefix: string; readonly entry: NavEntryId }[] = [
  { prefix: '/stok', entry: 'inventory.stock-positions.list' },
]

/** The home link above the groups. The index route is always mounted, so it needs no capability. */
export const NAV_HOME = { label: 'Ana sayfa', path: '/' } as const

/** The sidebar's own words, apart from the entry and group labels. */
export const NAV_TEXT = {
  /** Personel kullanımı (d): below 1024 px the toolbar's secondary commands sit behind this button. */
  moreCommands: 'Diğer',
  moreCommandsLabel: 'Diğer komutlar',
  /** The phone toolbar button that opens the menu drawer. */
  menuButton: 'Menü',
  /** The drawer's accessible name. Its navigation region keeps the name it has on the desktop. */
  drawer: 'Menü',
  closeDrawer: 'Menüyü kapat',
  /** Read after a group's name when the open page is one of its entries or below one of them. */
  activeGroupHint: ', açık sayfa bu grupta',
  /** Menü dilimi 6c (Sinan 8 Dec 2026): the toolbar's "+ Yeni" menu of the granted create screens. */
  newMenuButton: '+ Yeni',
  newMenuLabel: 'Yeni kayıt',
  /** Menü dilimi 6c: the desktop sidebar can be narrowed to its icons and widened again. */
  collapseSidebar: 'Menüyü daralt',
  expandSidebar: 'Menüyü genişlet',
  /** Menü dilimi 6d: an Ayarlar category page. */
  settingsCategoryIntro: 'Bu kategorideki ayar ekranları. Yalnız yetkiniz olan ekranlar listelenir.',
  settingsCategoryParent: 'Ayarlar',
  /** Menü dilimi 6e: a work-area hub page (Kontrol, Maliyet düzeltmeleri, Hesap tanımları, Dönem işlemleri). */
  hubIntro: 'Bu bölümdeki ekranlar. Yalnız yetkiniz olan ekranlar listelenir.',
} as const

/** Every hub, Ayarlar categories first. */
export const NAV_HUBS: readonly NavHub[] = [...SETTINGS_CATEGORIES, ...WORK_AREA_HUBS]

/** Menü dilimi 6d: every Ayarlar screen, category by category, in drawn order (the categories' own order). */
export const SETTINGS_SCREENS: readonly CapabilityId[] = SETTINGS_CATEGORIES.flatMap((category) => category.entries)

/** Menü dilimi 6d: a group's entries with every Ayarlar category replaced by its screens — where each screen is placed. */
export function placedEntries(group: NavGroup): readonly NavEntryId[] {
  return group.entries.flatMap<NavEntryId>((entry) => NAV_HUBS.find((hub) => hubEntry(hub.id) === entry)?.entries ?? [entry])
}
