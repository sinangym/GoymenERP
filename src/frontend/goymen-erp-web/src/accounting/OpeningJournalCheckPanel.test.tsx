import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { cleanup, render, screen, waitFor, within } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import type { NormalJournalDraft } from './contract'
import { OpeningJournalCheckPanel, OpeningRefusalDetail } from './OpeningJournalCheckPanel'
import { decodeOpeningCheck, decodeOpeningRefusal, decodeOpeningStatus, notEnteredWarnings, OPENING_PURPOSE } from './openingJournalContract'
import { OPENING_ITEM_STATUS_TEXT, OPENING_JOURNAL_TEXT as T, OPENING_REFUSAL_TEXT } from './openingJournalText'
import { sendNormalJournalCommand } from './normalJournalApi'
import { normalJournalApprovalFailureText, normalSourceRefText } from './accountingText'
import { RECON_ACCOUNT, RECON_BANK, RECON_COMPANY, RECON_LIRA } from './reconciliationTesting'

const shell = vi.hoisted(() => ({ state: { routeEntryGeneration: 1 }, report: vi.fn() }))
vi.mock('../shell/shellContext', () => ({ useShellState: () => shell.state }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => 'SENTETIK-snapshot', report: shell.report }) }))

const DRAFT = 'e0422000-0000-4000-8000-0000000019d1'
const SOURCE = 'e0422000-0000-4000-8000-0000000019a1'
const JOURNAL = 'e0422000-0000-4000-8000-0000000019e1'

const bankLine = (patch: Record<string, unknown> = {}) => ({
  subledgerKind: 'Bank', scopeId: RECON_BANK, currencyId: RECON_LIRA, accountIds: [RECON_ACCOUNT], accountCodes: ['102.01'],
  trialBalance: '999.99', subledger: '1000', difference: '-0.01', status: 'Difference', unavailableReason: null,
  valuationBasis: 'AsOf', subledgerReadAtUtc: null, stockDetail: null, lateAcceptance: null, ...patch,
})
const check = (patch: Record<string, unknown> = {}) => ({
  draftId: DRAFT, draftVersion: 1, sourceId: SOURCE, currencyId: RECON_LIRA, accountingDate: '2026-11-30', canApprove: false,
  refusals: ['accounting_opening_journal_subledger_difference'], postedOpeningJournalId: null,
  stockMovement: { status: 'None', movementCount: 0, firstOccurredAtUtc: null, firstSourceKind: null },
  lines: [bankLine()], gaps: [], stockAccounts: [], notCompared: [], checkedAtUtc: '2026-12-22T09:00:00+00:00', stockCodes: [],
  stockUnattributed: [], stockPurposeChooserIds: [], ...patch,
})
const stockAccount = (accountId: string, accountCode: string, trialBalance: string, patch: Record<string, unknown> = {}) => ({
  accountId, accountCode, trialBalance, expected: trialBalance, difference: '0', status: 'Equal', removedByUserId: null,
  removalApprovedByUserId: null, removedAtUtc: null, quantityKg: null, otherUnitPositions: null, ...patch,
})
const bankGap = (patch: Record<string, unknown> = {}) => ({
  subledgerKind: 'Bank', scopeId: RECON_BANK, scopeName: 'SENTETIK banka', currencyId: RECON_LIRA, subledger: '1000',
  status: 'ControlAccountMissing', unavailableReason: null, unavailableProductId: null, unavailableLocationId: null, ...patch,
})
const refusal = (patch: Record<string, unknown> = {}) => ({
  refusals: ['accounting_opening_journal_control_account_missing'], figuresVisible: true,
  items: [{ subledgerKind: 'Bank', status: 'ControlAccountMissing', scopeId: RECON_BANK, scopeName: 'SENTETIK banka',
    currencyId: RECON_LIRA, trialBalance: null, subledger: '1000', difference: null, unavailableProductId: null,
    unavailableLocationId: null }], ...patch,
})
const blindItem = { subledgerKind: 'Bank', status: 'ControlAccountMissing', scopeId: null, scopeName: null, currencyId: null,
  trialBalance: null, subledger: null, difference: null, unavailableProductId: null, unavailableLocationId: null }
const status = (patch: Record<string, unknown> = {}) => ({
  companyId: RECON_COMPANY, state: 'Open', closedReason: null,
  currencies: [{ currencyId: RECON_LIRA, state: 'Open', closedReason: null,
    sources: [{ sourceId: SOURCE, sourceVersion: 'mizan-2026-11-30', postingRuleVersion: 'opening-rule-v1' }], posted: null,
    pendingDrafts: [{ draftId: DRAFT, sourceId: SOURCE, version: 1, accountingDate: '2026-11-30', preparedByUserId: RECON_ACCOUNT }],
    notEntered: [], afterPosting: null }],
  ...patch,
})
const draft = { draftId: DRAFT, version: 1, postingPurpose: OPENING_PURPOSE } as unknown as NormalJournalDraft

const json = (body: unknown, code = 200) => new Response(JSON.stringify(body), { status: code, headers: { 'Content-Type': 'application/json' } })
function mount() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
  return render(<QueryClientProvider client={client}><OpeningJournalCheckPanel namespace="SENTETIK-ns" companyId={RECON_COMPANY} draft={draft} /></QueryClientProvider>)
}

beforeEach(() => Object.defineProperty(navigator, 'onLine', { value: true, configurable: true }))
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  shell.report.mockReset()
})

describe('Açılış fişi — dövizli kalemler (SENTETIK)', () => {
  it('shows what Finance states and what the draft holds per rate, and why the approval stops', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => json(check({ refusals: ['accounting_opening_journal_foreign_items_difference',
      'accounting_opening_journal_foreign_cash_rate_pending'], foreignItems: [{ currencyId: RECON_BANK, exchangeRate: '42', side: 'Debit',
      amount: '500', draftAmount: '0', localAmount: '21000', draftLocalAmount: '0' }] }))))
    mount()
    const table = await screen.findByRole('table', { name: 'Dövizli açık kalemler ile fiş satırları' })
    expect(within(table).getAllByRole('row')[1].textContent).toContain('Borç42500021000' + '0')
    expect(screen.getByText(/kur başına aynı değil/)).toBeTruthy()
    expect(screen.getByText(/müşavir cevabını bekliyor/)).toBeTruthy()
  })
})

describe('Açılış fişi — cari iki yön uyarısı (SENTETIK)', () => {
  const partySides = { receivable: '1370000', draftReceivable: '1400000', receivableDifference: '30000', payable: '80000', draftPayable: '110000', payableDifference: '30000' }

  it('shows both amounts and the difference while the opening stays approvable, and refuses a malformed one', async () => {
    const body = check({ canApprove: true, refusals: [], partySides, lines: [bankLine({ trialBalance: '1000', difference: '0', status: 'Equal' })] })
    expect(decodeOpeningCheck(body, DRAFT)).toMatchObject({ canApprove: true, partySides })
    for (const broken of [null, { ...partySides, extra: 1 }, { ...partySides, payable: '-1' }, { ...partySides, payableDifference: '1,5' }]) {
      expect(decodeOpeningCheck({ ...body, partySides: broken }, DRAFT)).toBeNull()
    }
    vi.stubGlobal('fetch', vi.fn(async () => json(body)))
    mount()
    const table = await screen.findByRole('table', { name: 'Uyarı: cari alacak ve borç toplamı Finans ile aynı değil' })
    expect(within(table).getAllByRole('row').slice(1).map(row => within(row).getAllByRole('cell').slice(1).map(cell => cell.textContent)))
      .toEqual([['1370000', '1400000', '30000'], ['80000', '110000', '30000']])
    expect(screen.getByText(/onayı durdurmaz/)).toBeTruthy()
  })
})

describe('Açılış fişi — yarım parti (SENTETIK)', () => {
  const line = { batchKind: 'openItems', batchId: SOURCE, lineNumber: 2, documentNumber: 'SENTETIK-2', amount: '20000', currencyId: RECON_LIRA, reasonCode: 'opening_line_not_applied' }

  it('names each unfinished line and refuses a malformed one', async () => {
    const body = check({ refusals: ['accounting_opening_journal_batch_lines_pending'], pendingBatchLines: [line] })
    expect(decodeOpeningCheck(body, DRAFT)?.pendingBatchLines).toEqual([line])
    for (const broken of [null, [{ ...line, extra: 1 }], [{ ...line, lineNumber: 0 }], [{ ...line, documentNumber: '' }]]) {
      expect(decodeOpeningCheck({ ...body, pendingBatchLines: broken }, DRAFT)).toBeNull()
    }
    vi.stubGlobal('fetch', vi.fn(async () => json(body)))
    mount()
    const table = await screen.findByRole('table', { name: 'Deftere işlenmemiş açılış satırları' })
    expect(within(table).getByText('SENTETIK-2')).toBeTruthy()
    expect(within(table).getByText('Deftere işlenmedi')).toBeTruthy()
    expect(screen.getByText(/hariç tutulmadan fiş onaylanmaz/)).toBeTruthy()
  })
})

describe('Açılış fişi — sözleşme (SENTETIK)', () => {
  it('accepts the exact report and state and refuses a foreign draft, an extra key or an approval claim with refusals', () => {
    expect(decodeOpeningCheck(check(), DRAFT)?.refusals).toEqual(['accounting_opening_journal_subledger_difference'])
    expect(decodeOpeningCheck(check(), SOURCE)).toBeNull()
    expect(decodeOpeningCheck({ ...check(), extra: 1 }, DRAFT)).toBeNull()
    expect(decodeOpeningCheck(check({ canApprove: true }), DRAFT)).toBeNull()
    expect(decodeOpeningCheck(check({ canApprove: true, refusals: [], lines: [bankLine({ trialBalance: '1000', difference: '0', status: 'Equal' })] }), DRAFT)?.canApprove).toBe(true)
    expect(decodeOpeningCheck(check({ stockMovement: { status: 'Exists', movementCount: 0, firstOccurredAtUtc: null, firstSourceKind: null } }), DRAFT)).toBeNull()
    expect(decodeOpeningStatus(status(), RECON_COMPANY)?.currencies[0].sources).toHaveLength(1)
    expect(decodeOpeningStatus(status(), RECON_LIRA)).toBeNull()
  })

  it('reads the foreign items per own rate and refuses an extra key, a missing amount or a rate of zero', () => {
    const item = { currencyId: RECON_BANK, exchangeRate: '42', side: 'Debit', amount: '500', draftAmount: '0', localAmount: '21000', draftLocalAmount: '0' }
    expect(decodeOpeningCheck(check({ foreignItems: [item] }), DRAFT)?.foreignItems).toEqual([item])
    for (const broken of [null, [{ ...item, extra: 1 }], [{ ...item, exchangeRate: '0' }], [{ ...item, draftAmount: null }], [{ ...item, side: 'Both' }]]) {
      expect(decodeOpeningCheck(check({ foreignItems: broken }), DRAFT)).toBeNull()
    }
  })

  it('reads the opening cutoff panel exactly (küçük paket (a)) and an older server without it', () => {
    expect(decodeOpeningStatus(status(), RECON_COMPANY)?.openingCutoff).toBeNull()
    const openingCutoff = {
      cutoffDate: '2026-11-30', pendingCutoffDate: null,
      rows: [
        { source: 'OpeningDraft', sourceId: DRAFT, currencyId: RECON_LIRA, date: '2026-11-29', status: 'Mismatch' },
        { source: 'FinanceOpeningBatch', sourceId: null, currencyId: null, date: null, status: 'Unavailable' },
      ],
    }
    expect(decodeOpeningStatus(status({ openingCutoff }), RECON_COMPANY)?.openingCutoff).toEqual(openingCutoff)
    expect(decodeOpeningStatus(status({ openingCutoff: { ...openingCutoff, extra: 1 } }), RECON_COMPANY)).toBeNull()
    expect(decodeOpeningStatus(status({ openingCutoff: { ...openingCutoff, cutoffDate: null } }), RECON_COMPANY)).toBeNull()
    expect(decodeOpeningStatus(status({ openingCutoff: { ...openingCutoff, rows: [{ ...openingCutoff.rows[1], date: '2026-11-29' }] } }),
      RECON_COMPANY)).toBeNull()
  })

  it('reads a closed flow only with its reason and a posted currency only with its journal', () => {
    const closed = decodeOpeningStatus(status({ state: 'Closed', closedReason: 'accounting_opening_journal_mapping_missing',
      currencies: [{ currencyId: RECON_LIRA, state: 'Closed', closedReason: 'accounting_opening_journal_mapping_missing', sources: [],
        posted: null, pendingDrafts: [], notEntered: [], afterPosting: null }] }), RECON_COMPANY)
    expect(closed?.closedReason).toBe('accounting_opening_journal_mapping_missing')
    expect(decodeOpeningStatus(status({ state: 'Closed', closedReason: null }), RECON_COMPANY)).toBeNull()
    const posted = { currencyId: RECON_LIRA, state: 'Posted', closedReason: null, sources: [], pendingDrafts: [], notEntered: [], afterPosting: null,
      posted: { journalId: JOURNAL, sourceId: SOURCE, accountingDate: '2026-11-30' } }
    expect(decodeOpeningStatus(status({ currencies: [posted] }), RECON_COMPANY)?.currencies[0].posted?.journalId).toBe(JOURNAL)
    expect(decodeOpeningStatus(status({ currencies: [{ ...posted, posted: null }] }), RECON_COMPANY)).toBeNull()
    // After posting: an empty list means every scope is equal; an equal line in it, or a list without a posted journal, is malformed.
    expect(decodeOpeningStatus(status({ currencies: [{ ...posted, afterPosting: [] }] }), RECON_COMPANY)?.currencies[0].afterPosting).toEqual([])
    expect(decodeOpeningStatus(status({ currencies: [{ ...posted, afterPosting: [{}] }] }), RECON_COMPANY)).toBeNull()
    expect(decodeOpeningStatus(status({ currencies: [{ ...status().currencies[0], afterPosting: [] }] }), RECON_COMPANY)).toBeNull()
    expect(T.afterPosting('Cari', '-0.01')).toBe('Açılış fişinden sonra Cari bakiyesi değişmiş: fark -0.01.')
  })

  it('lists a currency whose balance a pending draft leaves out (P2-2, OPEN-ACL3) and reads it exactly', () => {
    const left = { draftId: DRAFT, draftCurrencyId: RECON_LIRA, subledgerKind: 'Bank', scopeId: RECON_BANK, scopeName: 'SENTETIK USD banka',
      amount: '500' }
    const usd = { currencyId: JOURNAL, state: 'Closed', closedReason: 'accounting_opening_journal_mapping_missing', sources: [],
      posted: null, pendingDrafts: [], notEntered: [left], afterPosting: null }
    const decoded = decodeOpeningStatus(status({ currencies: [...status().currencies, usd] }), RECON_COMPANY)
    expect(decoded?.currencies[1].notEntered).toEqual([left])
    // The draft's own currency is never "left out of" itself; an extra key or a missing list is not this contract.
    expect(decodeOpeningStatus(status({ currencies: [{ ...usd, notEntered: [{ ...left, draftCurrencyId: JOURNAL }] }] }), RECON_COMPANY)).toBeNull()
    expect(decodeOpeningStatus(status({ currencies: [{ ...usd, notEntered: [{ ...left, extra: 1 }] }] }), RECON_COMPANY)).toBeNull()
    const { notEntered: _dropped, ...withoutList } = usd
    expect(decodeOpeningStatus(status({ currencies: [withoutList] }), RECON_COMPANY)).toBeNull()
    expect(T.notEntered('USD', '500')).toBe('USD para biriminde 500 bu fişe girmedi')
  })

  it('says an opening approval refusal by its code', () => {
    expect(normalJournalApprovalFailureText({ kind: 'opening-refusal', code: 'accounting_opening_journal_already_posted', detail: null }))
      .toContain(OPENING_REFUSAL_TEXT.accounting_opening_journal_already_posted)
    for (const code of ['accounting_opening_journal_rule_version_mismatch', 'accounting_opening_journal_control_account_missing'])
      expect(OPENING_REFUSAL_TEXT[code]).toBeTruthy()
    expect(OPENING_REFUSAL_TEXT.accounting_opening_journal_stock_group_mapping_missing).toBeUndefined()
  })

  it('reads the gaps of the report exactly: a scope only on bank or cash, an unvalued product only on stock', () => {
    expect(decodeOpeningCheck(check({ gaps: [bankGap()] }), DRAFT)?.gaps[0].scopeName).toBe('SENTETIK banka')
    expect(decodeOpeningCheck(check({ gaps: [bankGap({ subledgerKind: 'Party' })] }), DRAFT)).toBeNull()
    expect(decodeOpeningCheck(check({ gaps: [bankGap({ extra: 1 })] }), DRAFT)).toBeNull()
    expect(decodeOpeningCheck(check({ gaps: [bankGap({ status: 'GroupMappingMissing' })] }), DRAFT)).toBeNull()
    expect(decodeOpeningCheck(check({ gaps: [bankGap({ subledgerKind: 'Stock', scopeId: null, scopeName: null, subledger: null,
      currencyId: null, status: 'Unavailable', unavailableReason: 'subledger_read_unavailable', unavailableProductId: SOURCE,
      unavailableLocationId: JOURNAL })] }), DRAFT)?.gaps[0].unavailableProductId).toBe(SOURCE)
    expect(decodeOpeningCheck(check({ gaps: [bankGap({ unavailableProductId: SOURCE })] }), DRAFT)).toBeNull()
    expect(decodeOpeningCheck(check({ gaps: [bankGap({ status: 'Unavailable', subledger: null, currencyId: null,
      unavailableReason: 'subledger_read_denied' })] }), DRAFT)?.gaps).toHaveLength(1)
    expect(decodeOpeningCheck(check({ gaps: [bankGap({ status: 'Unavailable' })] }), DRAFT)).toBeNull()
    const withoutGaps: Record<string, unknown> = check()
    delete withoutGaps.gaps
    expect(decodeOpeningCheck(withoutGaps, DRAFT)).toBeNull()
  })

  it('reads the stock split and the other-currency balances exactly and refuses a check without them', () => {
    const split = [stockAccount(RECON_ACCOUNT, '150.01', '800000'), stockAccount(SOURCE, '153.01', '200000')]
    const usd = { subledgerKind: 'Bank', scopeId: RECON_BANK, scopeName: null, currencyId: JOURNAL, subledger: '7', status: 'NotCompared',
      unavailableReason: null, unavailableProductId: null, unavailableLocationId: null }
    const decoded = decodeOpeningCheck(check({ stockAccounts: split, notCompared: [usd] }), DRAFT)
    expect(decoded?.stockAccounts.map(account => account.trialBalance)).toEqual(['800000', '200000'])
    expect(decoded?.notCompared[0]).toEqual({ subledgerKind: 'Bank', scopeId: RECON_BANK, scopeName: null, currencyId: JOURNAL,
      subledger: '7', status: 'NotCompared' })
    expect(decodeOpeningCheck(check({ notCompared: [{ ...usd, status: 'ControlAccountMissing' }] }), DRAFT)).toBeNull()
    expect(decodeOpeningCheck(check({ stockAccounts: [{ ...split[0], extra: 1 }] }), DRAFT)).toBeNull()
    const withoutSplit: Record<string, unknown> = check()
    delete withoutSplit.stockAccounts
    expect(decodeOpeningCheck(withoutSplit, DRAFT)).toBeNull()
  })

  it('reads the approval refusal with figures, and without them only the kind and the status', () => {
    expect(decodeOpeningRefusal(refusal())?.items[0].subledger).toBe('1000')
    expect(decodeOpeningRefusal(refusal({ figuresVisible: false, items: [blindItem] }))?.items[0].subledger).toBeNull()
    // A "hidden" answer that still carries an amount or a scope is not this contract.
    expect(decodeOpeningRefusal(refusal({ figuresVisible: false }))).toBeNull()
    expect(decodeOpeningRefusal(refusal({ refusals: [] }))).toBeNull()
    expect(decodeOpeningRefusal({ ...refusal(), extra: 1 })).toBeNull()
  })

  it('keeps the 409 refusal detail of an opening approval and drops a foreign or malformed one', async () => {
    const send = (body: unknown) => {
      vi.stubGlobal('fetch', vi.fn(async () => json(body, 409)))
      return sendNormalJournalCommand(RECON_COMPANY, { operation: 'approve', idempotencyKey: 'SENTETIK-key', draftId: DRAFT,
        expectedVersion: 1, periodId: SOURCE })
    }
    const code = 'accounting_opening_journal_control_account_missing'
    expect(await send({ code, openingJournal: refusal() })).toEqual({ type: 'failed',
      failure: { kind: 'opening-refusal', code, detail: decodeOpeningRefusal(refusal()) } })
    expect(await send({ code })).toEqual({ type: 'failed', failure: { kind: 'opening-refusal', code, detail: null } })
    expect(await send({ code, openingJournal: { ...refusal(), extra: 1 } }))
      .toEqual({ type: 'failed', failure: { kind: 'opening-refusal', code, detail: null } })
  })
})

describe('Açılış fişi — ret ayrıntısı (SENTETIK)', () => {
  it('shows the bank and its balance with the figures and only the kind and status without them', () => {
    render(<OpeningRefusalDetail detail={decodeOpeningRefusal(refusal())!} />)
    expect(screen.getByText(/SENTETIK banka/)).toBeTruthy()
    expect(screen.getByText(/1000/)).toBeTruthy()
    cleanup()
    render(<OpeningRefusalDetail detail={decodeOpeningRefusal(refusal({ figuresVisible: false, items: [blindItem] }))!} />)
    expect(screen.getByText(new RegExp(OPENING_ITEM_STATUS_TEXT.ControlAccountMissing))).toBeTruthy()
    expect(screen.queryByText(/SENTETIK banka/)).toBeNull()
    expect(screen.queryByText(/1000/)).toBeNull()
    expect(screen.getByText(T.refusalHidden)).toBeTruthy()
    cleanup()
    render(<OpeningRefusalDetail detail={decodeOpeningRefusal(refusal({ refusals: ['accounting_opening_journal_subledger_unavailable'],
      items: [{ subledgerKind: 'Stock', status: 'Unavailable', scopeId: null, scopeName: null, currencyId: RECON_LIRA,
        trialBalance: '1000000', subledger: null, difference: null, unavailableProductId: SOURCE, unavailableLocationId: JOURNAL }] }))!} />)
    expect(screen.getByText(new RegExp(SOURCE))).toBeTruthy()
  })
})

describe('Açılış fişi — fark raporu (SENTETIK)', () => {
  it('shows the server figures and the reason the approval stops, without computing anything', async () => {
    const fetchMock = vi.fn(async () => json(check()))
    vi.stubGlobal('fetch', fetchMock)
    mount()
    expect(await screen.findByText(OPENING_REFUSAL_TEXT.accounting_opening_journal_subledger_difference)).toBeTruthy()
    expect(screen.getByText('-0.01')).toBeTruthy()
    expect(screen.getByText('999.99')).toBeTruthy()
    expect(String((fetchMock.mock.calls[0] as unknown[])[0])).toContain(`/accounting/opening-journal/drafts/${DRAFT}/check`)
  })

  it('names a kind/scope that has a balance but no control account', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => json(check({ refusals: ['accounting_opening_journal_control_account_missing'],
      lines: [], gaps: [bankGap()] }))))
    mount()
    expect(await screen.findByText('SENTETIK banka')).toBeTruthy()
    expect(screen.getByText(OPENING_ITEM_STATUS_TEXT.ControlAccountMissing)).toBeTruthy()
    expect(screen.getByText(OPENING_REFUSAL_TEXT.accounting_opening_journal_control_account_missing)).toBeTruthy()
  })

  it('shows the stock split with its note and the other-currency balance as not compared', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => json(check({ canApprove: true, refusals: [],
      lines: [bankLine({ trialBalance: '1000', difference: '0', status: 'Equal' })],
      stockAccounts: [stockAccount(RECON_ACCOUNT, '150.01', '800000')],
      notCompared: [{ subledgerKind: 'Bank', scopeId: RECON_BANK, scopeName: null, currencyId: JOURNAL, subledger: '7',
        status: 'NotCompared', unavailableReason: null, unavailableProductId: null, unavailableLocationId: null }] }))))
    mount()
    expect(await screen.findByText(T.stockSplitNote)).toBeTruthy()
    expect(screen.getAllByText('800000')).toHaveLength(2)
    expect(screen.getByText(T.notComparedNote)).toBeTruthy()
    expect(screen.getByText(OPENING_ITEM_STATUS_TEXT.NotCompared)).toBeTruthy()
    // P2-2 (OPEN-ACL3): the left-out balance is an explicit warning, and it does not stop the approval.
    expect(screen.getByText(T.notEntered(normalSourceRefText(JOURNAL), '7'))).toBeTruthy()
    expect(screen.getByText(T.notEnteredNote)).toBeTruthy()
    expect(screen.getByText(T.canApprove)).toBeTruthy()
  })

  it('YOL-D151: shows each stock account with expected, difference and status, the removal, the Mikro codes and the choosers', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => json(check({ refusals: ['accounting_opening_journal_stock_account_difference',
      'accounting_opening_journal_stock_removed_account_in_use'],
      lines: [bankLine({ trialBalance: '1000', difference: '0', status: 'Equal' })],
      stockAccounts: [stockAccount(RECON_ACCOUNT, '150.01', '900000', { expected: '800000', difference: '100000', status: 'Difference' }),
        stockAccount(SOURCE, '152.01', '0', { expected: '5', difference: '-5', status: 'RemovedInUse', removedByUserId: RECON_BANK,
          removalApprovedByUserId: RECON_COMPANY, removedAtUtc: '2026-12-20T08:00:00+00:00' })],
      stockCodes: [{ mikroCode: 'SENTETIK-KOD-A', amount: '800000', purpose: 'production-input', accountId: RECON_ACCOUNT,
        accountCode: '150.01', status: 'Assigned', reason: null, quantityKg: '8000', otherUnitPositions: 1, unvalued: [] },
      { mikroCode: 'SENTETIK-KOD-B', amount: '5', purpose: null, accountId: null, accountCode: null, status: 'PurposeMissing', reason: null,
        quantityKg: '12.5', otherUnitPositions: 0,
        unvalued: [{ locationId: RECON_BANK, productId: RECON_COMPANY, quantity: '12.5', isKilogram: true }] }],
      stockPurposeChooserIds: [RECON_BANK] }))))
    mount()
    expect(await screen.findByText('100000')).toBeTruthy()
    expect(screen.getByText(OPENING_ITEM_STATUS_TEXT.RemovedInUse)).toBeTruthy()
    expect(screen.getByText(T.stockRemoval(RECON_BANK, RECON_COMPANY, '2026-12-20T08:00:00+00:00'))).toBeTruthy()
    expect(screen.getByText('SENTETIK-KOD-B')).toBeTruthy()
    expect(screen.getByText(`8000 ${T.stockOtherUnits(1)}`)).toBeTruthy()
    expect(screen.getByText(T.stockUnvalued('SENTETIK-KOD-B', RECON_COMPANY, RECON_BANK, '12.5', true))).toBeTruthy()
    expect(screen.getByText(OPENING_REFUSAL_TEXT.accounting_opening_journal_stock_account_difference)).toBeTruthy()
    expect(screen.getByText(T.stockChoosers)).toBeTruthy()
  })

  it('YOL-D151: refuses a stock row whose expected figure does not fit its status and a removal on a listed row', () => {
    expect(decodeOpeningCheck(check({ stockAccounts: [stockAccount(RECON_ACCOUNT, '150.01', '1', { status: 'Unlisted' })] }), DRAFT))
      .toBeNull()
    expect(decodeOpeningCheck(check({ stockAccounts: [stockAccount(RECON_ACCOUNT, '150.01', '1',
      { removedByUserId: RECON_BANK })] }), DRAFT)).toBeNull()
    expect(decodeOpeningCheck(check({ stockAccounts: [stockAccount(RECON_ACCOUNT, '152.01', '1',
      { expected: null, difference: null, status: 'Unlisted' })] }), DRAFT)?.stockAccounts[0].status).toBe('Unlisted')
    const withoutChoosers: Record<string, unknown> = check()
    delete withoutChoosers.stockPurposeChooserIds
    expect(decodeOpeningCheck(withoutChoosers, DRAFT)).toBeNull()
  })

  it('refuses a Mikro code row whose quantity is missing, negative or names a valueless position without a quantity', () => {
    const code = { mikroCode: 'SENTETIK-KOD-A', amount: '0', purpose: null, accountId: null, accountCode: null, status: 'PurposeMissing',
      reason: null, quantityKg: '5', otherUnitPositions: 0,
      unvalued: [{ locationId: RECON_BANK, productId: RECON_COMPANY, quantity: '5', isKilogram: true }] }
    const decode = (row: unknown) => decodeOpeningCheck(check({ stockCodes: [row] }), DRAFT)
    expect(decode(code)?.stockCodes[0].unvalued).toHaveLength(1)
    expect(decode({ ...code, quantityKg: undefined })).toBeNull()
    expect(decode({ ...code, quantityKg: '-5' })).toBeNull()
    expect(decode({ ...code, otherUnitPositions: -1 })).toBeNull()
    expect(decode({ ...code, unvalued: [{ ...code.unvalued[0], quantity: '0' }] })).toBeNull()
  })

  it('P3-4: a zero balance in another currency is no "bu fişe girmedi" warning', async () => {
    const zero = { subledgerKind: 'Bank', scopeId: RECON_BANK, scopeName: null, currencyId: JOURNAL, subledger: '0',
      status: 'NotCompared', unavailableReason: null, unavailableProductId: null, unavailableLocationId: null }
    expect(notEnteredWarnings([{ subledger: '0' }, { subledger: '-0.00' }, { subledger: '7' }, { subledger: null }]))
      .toEqual([{ subledger: '7' }, { subledger: null }])
    vi.stubGlobal('fetch', vi.fn(async () => json(check({ canApprove: true, refusals: [],
      lines: [bankLine({ trialBalance: '1000', difference: '0', status: 'Equal' })], notCompared: [zero] }))))
    mount()
    expect(await screen.findByText(T.notComparedNote)).toBeTruthy()
    expect(screen.queryByText(T.notEntered(normalSourceRefText(JOURNAL), '0'))).toBeNull()
  })

  it('says the draft can be approved when the server has no refusal', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => json(check({ canApprove: true, refusals: [],
      lines: [bankLine({ trialBalance: '1000', difference: '0', status: 'Equal' })] }))))
    mount()
    expect(await screen.findByText(T.canApprove)).toBeTruthy()
  })

  it('reports a 403 to the shell boundary and shows a malformed answer as such', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => json({ status: 403 }, 403)))
    mount()
    await waitFor(() => expect(shell.report).toHaveBeenCalledWith(403, 'SENTETIK-snapshot'))
    cleanup()
    vi.stubGlobal('fetch', vi.fn(async () => json({ ...check(), extra: true })))
    mount()
    expect(await screen.findByRole('button', { name: T.refresh }).catch(() => null)).toBeNull()
  })
})
