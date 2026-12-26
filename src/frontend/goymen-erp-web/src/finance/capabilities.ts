/**
 * Finance screen mount ids and routes — exactly what the backend's
 * `FinanceShellCapabilityProvider` declares (FIN-UI-1a, #325), pinned by a test to that file.
 *
 * STATUS: PUBLISHED (FIN-UI-1c). Every declaration is `ImplementationAvailable: true` since the flip
 * that followed the FIN-01 browser acceptance (#332, run 35444049175). A screen is still published to
 * an actor only with its own narrow Finance permission; without it `CapabilityRoute` closes the route
 * onto the neutral not-found block and calls nothing. The ids are mount keys, not permissions: each
 * route's service measures its own permission afresh.
 *
 * The approval is a CONTROL of the F-04 list (the provider's `ParentCapabilityId`), never a route:
 * it is a `hasCapability` check inside the list, and the server refuses a self-approval (Ö4) anyway.
 */

export const FINANCE_CAPABILITY = {
  /** WP12 (FNS-D13/D113) bank statement workspace; import and match are controls of it. */
  bankStatements: 'finance.bank-statements.read',
  bankStatementsImport: 'finance.bank-statements.import',
  bankStatementsMatch: 'finance.bank-statements.match',
  partyBalanceTransfers: 'finance.party-balance-transfers.record',
  /** İP-15 (FNS-D142): the caller's own expense claims. */
  expenseClaimsOwn: 'finance.expense-claims.submit-own',
  /** İP-15 (FNS-D142): finance's view of every claim; enters for any active employee. */
  expenseClaims: 'finance.expense-claims.manage',
  /** İP-15 3b-2 (decision (a)): the work advance page; one page on three routes (manage / approve / payment approve). */
  employeeAdvances: 'finance.employee-advances.manage',
  employeeAdvanceApproval: 'finance.employee-advances.approve',
  employeeAdvancePaymentApproval: 'finance.employee-advances.payment-approve',
  officialInvoicesRecord: 'finance.official-sales-invoices.record',
  officialInvoicesApprove: 'finance.official-sales-invoices.approve',
  officialInvoicesWithdraw: 'finance.official-sales-invoices.withdraw',
  creditsWorkspace: 'finance.credits.workspace',
  creditsPropose: 'finance.credits.propose',
  creditsApprove: 'finance.credits.approve',
  /** F-02 Tahsilat / Ödeme — the company's manual-receipt drafts. */
  receiptsList: 'finance.receipts.list',
  /** F-02 — a new manual-receipt draft (entered from a Cari account). */
  receiptsDraft: 'finance.receipts.draft',
  /** F-02 — one draft. */
  receiptsDetail: 'finance.receipts.detail',
  /** Customer cheque / note portfolio — read-only route, independent from receipt-list access. */
  customerInstrumentsList: 'finance.customer-instruments.list',
  /** P2-f1b: the given (own) cheque / note register — its own read route; issue / pay / return are its controls. */
  givenInstrumentsList: 'finance.given-instruments.list',
  /** F-04 Banka Hesapları — the bank-account master. */
  bankAccountsList: 'finance.bank-accounts.list',
  /** F-04 — propose a bank account. */
  bankAccountsPropose: 'finance.bank-accounts.propose',
  /** F-04 — the approval control of the list (not a route). */
  bankAccountsApprove: 'finance.bank-accounts.approve',
  /**
   * F-02 — the Record control of the detail (not a route; FIN-T05a). Provider contract 1.1 declares it; the shared
   * shell only serves it after the central owner binds the reviewed 1.1 authority revision. Until then startup stays
   * fail-closed rather than offering an unreviewed control.
   */
  receiptsRecord: 'finance.receipts.record',
  /** FIN-T06/B1: proposal control on a recorded receipt detail. */
  receiptsReversePropose: 'finance.receipts.reverse.propose',
  /** FIN-T06/B1: pending reversal checker route. */
  receiptsReverseApprove: 'finance.receipts.reverse.approve',
  manualBankPaymentsList: 'finance.manual-bank-payments.list',
  manualBankPaymentsCreate: 'finance.manual-bank-payments.create',
  manualBankPaymentsDetail: 'finance.manual-bank-payments.detail',
  manualBankPaymentsApprove: 'finance.manual-bank-payments.approve',
  manualBankPaymentsRecord: 'finance.manual-bank-payments.record',
  /** API-23: propose the reversal of a recorded payment (control of the payment detail). */
  manualBankPaymentsReversePropose: 'finance.manual-bank-payments.reverse.propose',
  /** API-23: approve or reject a pending payment reversal (another user than the proposer). */
  manualBankPaymentsReverseApprove: 'finance.manual-bank-payments.reverse.approve',
  /** FNS-D25 (API-25): the payment not tied to a party — list, preparation, approval and record on one workspace. */
  expensePaymentsWorkspace: 'finance.expense-payments.workspace',
  /** FNS-D25: prepare or replace a draft (control of the workspace). */
  expensePaymentsDraft: 'finance.expense-payments.draft',
  /** FNS-D25: approve another user's draft (control of the workspace; the server refuses a self-approval). */
  expensePaymentsApprove: 'finance.expense-payments.approve',
  /** FNS-D25: the final, explicitly confirmed record — the money fact (control of the workspace). */
  expensePaymentsRecord: 'finance.expense-payments.record',
  /** FNS-D24 (API-32/34): the transfer between two treasury accounts and the currency exchange — one workspace. */
  cashTransfersWorkspace: 'finance.cash-transfers.workspace',
  /** FNS-D24: the explicitly confirmed transfer record — the money fact (control of the workspace). */
  cashTransfersCommit: 'finance.cash-transfers.commit',
  exchangeBookValuesPrepare: 'finance.cash-exchange-book-values.prepare',
  exchangeBookValuesApprove: 'finance.cash-exchange-book-values.approve',
  officialInvoiceImportUpload: 'finance.official-invoice-import.upload',
  officialInvoiceImportApprove: 'finance.official-invoice-import.approve',
  allocationsList: 'finance.allocations.list',
  allocationsWrite: 'finance.allocations.write',
  /** FI04 Açık kalemler — the company's admitted open items, read-only. */
  openItemsList: 'finance.open-items.list',
  /** FI04 — one open item, reached from a row. Money and status stay the amount authority's (not a capability). */
  openItemsDetail: 'finance.open-items.detail',
  /** B-05 (KLN-D3, M-03) Muhasebe > Cari Hesaplar — the party ledger and balance, under `finance.party-ledger.read`. */
  partyLedgerAccounting: 'finance.party-ledger.accounting',
  /** B-05 (KLN-D3, C-04) Cari > Cari Hesap Takibi — the same party-ledger read, entered from Cari. */
  partyLedgerCari: 'finance.party-ledger.cari',
  /** F-018 L1 Kredi Limitleri — the company accounts' credit limits, under `finance.credit-limits.read`. */
  creditLimitsList: 'finance.credit-limits.list',
  /** FNS-D27a: propose a set, change or removal (control of the list; nothing changes until an approver decides it). */
  creditLimitsPropose: 'finance.credit-limits.propose',
  /** FNS-D27 / FNS-D46: set or remove a limit in one step, or decide a proposal (control of the list; FNS-D56 / FNS-D57(3)). */
  creditLimitsApprove: 'finance.credit-limits.approve',
  /** F-018 L2 Müşteri Teminatları — an account's received collaterals, under `finance.collaterals.read`. */
  collateralsList: 'finance.collaterals.list',
  /** FNS-D57: record, change or release a collateral in one step (control of the list; no approval). */
  collateralsRecord: 'finance.collaterals.record',
  /** FIN-S9 (FNS-D23) Açılış Bakiyeleri — under `finance.opening-balances.read`; shown only while the period is open. */
  openingBalancesList: 'finance.opening-balances.list',
  /** FNS-D23: a specialist proposes an opening balance (control of the list). */
  openingBalancesPropose: 'finance.opening-balances.propose',
  /** FNS-D23: a manager approves or rejects a proposal, never their own (control of the list). */
  openingBalancesApprove: 'finance.opening-balances.approve',
  /** E-18 (API-30) Kasa Hesapları — the cash account master, under `finance.cash-account.read`. */
  cashAccountsList: 'finance.cash-accounts.list',
  /** E-18: propose a new cash account (control of the list; another actor decides it in the Work inbox). */
  cashAccountsPropose: 'finance.cash-accounts.propose',
  /** E-18: propose an account's passivation (control of the list; the server refuses a non-zero balance). */
  cashAccountsPassivationPropose: 'finance.cash-accounts.passivation.propose',
  /** E-18: propose a passive account's reactivation (control of the list). */
  cashAccountsReactivationPropose: 'finance.cash-accounts.reactivation.propose',
  /** H-2 (FNS-D204) Hazine masası — each treasury account's ledger balance as of a date, under `finance.treasury-balance.read`. */
  treasuryDesk: 'finance.treasury-desk.view',
  /** DBS-2 (FNS-D201): the DBS workspace under `finance.dbs.read`; propose and approve are its controls. */
  dbsWorkspace: 'finance.dbs.workspace',
  dbsPropose: 'finance.dbs.propose',
  dbsApprove: 'finance.dbs.approve',
  /** KK-2 (FNS-D201): the company card workspace under `finance.company-cards.read`; propose, approve and record are its controls. */
  companyCardsWorkspace: 'finance.company-cards.workspace',
  companyCardsPropose: 'finance.company-cards.propose',
  companyCardsApprove: 'finance.company-cards.approve',
  companyCardsRecord: 'finance.company-cards.record',
  /** AG-043 (FNS-D144): the supplier advance workspace; linking an advance and deciding its offset are its controls. */
  supplierAdvancesWorkspace: 'finance.supplier-advances.workspace',
  supplierAdvancesLink: 'finance.supplier-advances.link',
  supplierAdvanceOffsetsApprove: 'finance.supplier-advance-offsets.approve',
} as const

export type FinanceCapabilityId = (typeof FINANCE_CAPABILITY)[keyof typeof FINANCE_CAPABILITY]

export const FINANCE_ROUTE = {
  bankStatements: '/finans/banka-ekstresi',
  partyBalanceTransfers: '/finans/cari-bakiye-devri',
  expenseClaimsOwn: '/finans/masraf-beyanlarim',
  expenseClaims: '/finans/masraf-beyanlari',
  employeeAdvances: '/finans/is-avanslari',
  employeeAdvanceApproval: '/finans/is-avanslari/onay',
  employeeAdvancePaymentApproval: '/finans/is-avanslari/odeme-onayi',
  officialInvoicesRecord: '/finans/resmi-satis-faturalari',
  officialInvoicesApprove: '/finans/resmi-satis-faturasi-onaylari',
  creditsWorkspace: '/finans/krediler',
  receiptsList: '/finans/tahsilatlar',
  // Static before the parameter route: `yeni` must never be read as a source id.
  receiptsDraft: '/finans/tahsilatlar/yeni',
  receiptsDetail: '/finans/tahsilatlar/:sourceId',
  customerInstrumentsList: '/finans/musteri-cek-senetleri',
  givenInstrumentsList: '/finans/verilen-cek-senetleri',
  reversalApprovals: '/finans/ters-kayit-onaylari',
  bankAccountsList: '/finans/banka-hesaplari',
  bankAccountsPropose: '/finans/banka-hesaplari/yeni',
  manualBankPaymentsList: '/finans/odemeler',
  manualBankPaymentsCreate: '/finans/odemeler/yeni',
  manualBankPaymentsDetail: '/finans/odemeler/:paymentId',
  expensePayments: '/finans/masraf-odemeleri',
  cashTransfers: '/finans/virman',
  exchangeBookValuesPrepare: '/finans/doviz-defter-degeri-hazirla',
  exchangeBookValuesApprove: '/finans/doviz-defter-degeri-onaylari',
  officialInvoiceImportUpload: '/finans/onayli-fatura-taksit-kaynagi-yukle',
  officialInvoiceImportApprove: '/finans/resmi-fatura-aktarim-onaylari',
  allocationsList: '/finans/dagitimlar',
  openItemsList: '/finans/acik-kalemler',
  openItemsDetail: '/finans/acik-kalemler/:openItemId',
  partyLedgerAccounting: '/muhasebe/cari-hesaplar',
  partyLedgerCari: '/cari/hesap-takibi',
  creditLimitsList: '/finans/kredi-limitleri',
  collateralsList: '/finans/teminatlar',
  openingBalancesList: '/finans/acilis-bakiyeleri',
  cashAccountsList: '/finans/kasa-hesaplari',
  treasuryDesk: '/finans/hazine-masasi',
  dbsWorkspace: '/finans/dbs',
  companyCardsWorkspace: '/finans/sirket-kartlari',
  supplierAdvancesWorkspace: '/finans/tedarikci-avanslari',
} as const

/**
 * Peşin müşteri kuralı: the Finance target of the "Çalışma şeklini seç" shortcut — the
 * credit limit screen with the account's working terms panel open. The Sales approval screen's shortcut (Sales lane) links
 * here too; the screen validates both identities server-side.
 */
export const WORKING_TERMS_QUERY = { party: 'calismaSekliCari', account: 'calismaSekliHesap' } as const

export const workingTermsPath = (partyId: string, companyAccountId: string) =>
  `${FINANCE_ROUTE.creditLimitsList}?${new URLSearchParams({
    [WORKING_TERMS_QUERY.party]: partyId,
    [WORKING_TERMS_QUERY.account]: companyAccountId,
  }).toString()}`

export const receiptDetailPath = (sourceId: string) => `/finans/tahsilatlar/${encodeURIComponent(sourceId)}`

export const openItemDetailPath = (openItemId: string) => `/finans/acik-kalemler/${encodeURIComponent(openItemId)}`

export const manualBankPaymentDetailPath = (paymentId: string) =>
  `/finans/odemeler/${encodeURIComponent(paymentId)}`

/**
 * DEC-FIN-016: on the new-receipt page this query parameter opens the customer cheque / note form instead of the bank /
 * POS receipt draft (`RECEIPT_INSTRUMENT_CHEQUE`); any other value, or none, is the bank / POS draft.
 */
export const RECEIPT_INSTRUMENT_QUERY = 'arac'
export const RECEIPT_INSTRUMENT_CHEQUE = 'cek'

/**
 * The entry into a new draft: the Cari account screen (and the receipt list's Cari search box) links here with the
 * party and its company account; the draft-context read validates both server-side. `instrument` opens the cheque /
 * note form on the same page.
 */
export const receiptDraftPath = (partyId: string, companyAccountId: string, instrument?: 'cheque') => {
  const params = new URLSearchParams({ partyId, companyAccountId })
  if (instrument === 'cheque') params.set(RECEIPT_INSTRUMENT_QUERY, RECEIPT_INSTRUMENT_CHEQUE)
  return `/finans/tahsilatlar/yeni?${params.toString()}`
}

/**
 * The entry into a new outgoing bank payment for one Cari account: the start page opens with that account chosen, and
 * the bank, date and money profile are still chosen there and validated by the draft-context read.
 */
export const manualBankPaymentStartPath = (partyId: string, companyAccountId: string) =>
  `${FINANCE_ROUTE.manualBankPaymentsCreate}?${new URLSearchParams({ partyId, companyAccountId }).toString()}`

/**
 * DEC-FIN-016: this query parameter names the instrument whose detail is open on the dedicated portfolio route.
 * Keeping list and detail on one canonical address lets a user close and reopen the same instrument without requiring
 * receipt-list access.
 */
export const INSTRUMENT_QUERY = 'cekSenet'

export const portfolioInstrumentPath = (instrumentId: string) =>
  `${FINANCE_ROUTE.customerInstrumentsList}?${new URLSearchParams({ [INSTRUMENT_QUERY]: instrumentId }).toString()}`

/**
 * P2-f1b: the given instrument whose detail is open on its register route; `partyId` + `companyAccountId` (the Cari
 * account entry, as for a receipt draft) open the issue form for that supplier account.
 */
export const GIVEN_INSTRUMENT_QUERY = 'verilenCek'

export const givenInstrumentPath = (instrumentId: string) =>
  `${FINANCE_ROUTE.givenInstrumentsList}?${new URLSearchParams({ [GIVEN_INSTRUMENT_QUERY]: instrumentId }).toString()}`

export const givenInstrumentIssuePath = (partyId: string, companyAccountId: string) =>
  `${FINANCE_ROUTE.givenInstrumentsList}?${new URLSearchParams({ partyId, companyAccountId }).toString()}`

/**
 * The party ledger (cari hesap ekstresi) is addressed by these query parameters on its routes — Muhasebe > Cari
 * Hesaplar and Cari > Cari Hesap Takibi (B-05) — and, as before, on the F-02 list: they name the party account and the
 * date range, so the range survives opening a row's source and coming back, and the same address reopens the same
 * ledger.
 */
export const LEDGER_QUERY = {
  party: 'ekstreCari',
  account: 'ekstreHesap',
  from: 'ekstreBaslangic',
  to: 'ekstreBitis',
} as const

export const partyLedgerPath = (
  partyId: string,
  companyAccountId: string,
  range?: { readonly from: string; readonly to: string },
  base: string = FINANCE_ROUTE.receiptsList,
) => {
  const params = new URLSearchParams({ [LEDGER_QUERY.party]: partyId, [LEDGER_QUERY.account]: companyAccountId })
  if (range !== undefined) {
    params.set(LEDGER_QUERY.from, range.from)
    params.set(LEDGER_QUERY.to, range.to)
  }
  return `${base}?${params.toString()}`
}

/** WP8: owner-published approval-only routes; declared by Finance, rendered by Work. No read/report grant is implied. */
export const FINANCE_WORK_DECISION_CAPABILITIES = [
  ['finance.credit-movement.work-decision', '/onaylarim/finance.credit-movement.v1/:approvalId'],
  ['finance.cash-exchange-book-value.work-decision', '/onaylarim/finance.cash-exchange-book-value.v1/:approvalId'],
  ['finance.bank-credit-limit.work-decision', '/onaylarim/finance.bank-credit-limit.v1/:approvalId'],
  ['finance.opening-balance.work-decision', '/onaylarim/finance.opening-balance.v1/:approvalId'],
  ['finance.opening-balance-reversal.work-decision', '/onaylarim/finance.opening-balance-reversal.v1/:approvalId'],

  ['finance.expense-payment.work-decision', '/onaylarim/finance.expense-payment.v1/:approvalId'],
  ['finance.manual-bank-payment-reversal.work-decision', '/onaylarim/finance.manual-bank-payment-reversal.v1/:approvalId'],
  ['finance.manual-receipt-reversal.work-decision', '/onaylarim/finance.manual-receipt-reversal.v1/:approvalId'],
  ['finance.cash-receipt.work-decision', '/onaylarim/finance.cash-receipt.v1/:approvalId'],
  ['finance.expense-claim.work-decision', '/onaylarim/finance.expense-claim.v1/:approvalId'],
  ['finance.recorded-expense-payment.work-decision', '/onaylarim/finance.recorded-expense-payment.v1/:approvalId'],
  ['finance.cash-transfer.work-decision', '/onaylarim/finance.cash-transfer.v1/:approvalId'],
  ['finance.official-sales-invoice.work-decision', '/onaylarim/finance.official-sales-invoice.v1/:approvalId'],
  ['finance.official-invoice-import.work-decision', '/onaylarim/finance.official-invoice-import.v1/:approvalId'],
  ['finance.party-credit-limit.work-decision', '/onaylarim/finance.party-credit-limit.v1/:approvalId'],
  ['finance.manual-bank-payment.work-decision', '/onaylarim/finance.manual-bank-payment.v1/:approvalId'],
  ['finance.bank-account-iban-change.work-decision', '/onaylarim/finance.bank-account-iban-change.v1/:approvalId'],
  ['finance.bank-account.work-decision', '/onaylarim/finance.bank-account.v1/:approvalId'],
  ['finance.credit-account.work-decision', '/onaylarim/finance.credit-account.v1/:approvalId'],
  ['finance.cash-account.work-decision', '/onaylarim/finance.cash-account.v1/:approvalId'],
  ['finance.cash-account-passivation.work-decision', '/onaylarim/finance.cash-account-passivation.v1/:approvalId'],
  ['finance.cash-account-reactivation.work-decision', '/onaylarim/finance.cash-account-reactivation.v1/:approvalId'],
] as const
