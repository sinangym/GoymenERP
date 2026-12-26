import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { ACCOUNTING_CAPABILITY, ACCOUNTING_ROUTE, normalDraftApprovalPath } from './capabilities'
import { COMPANY_A, installFetch, json, renderAt, requestsFor } from './testHarness'
import { decodeNormalJournalDraft, decodeNormalJournalDraftSourcePreparation } from './contract'
import { NORMAL_JOURNAL_TEXT } from './accountingText'
import { OPENING_PURPOSE } from './openingJournalContract'
import { OPENING_JOURNAL_TEXT } from './openingJournalText'

const COMPANY = COMPANY_A
const DRAFT = 'a0000000-0000-4000-8000-000000000002'
const SOURCE = 'a0000000-0000-4000-8000-000000000003'
const ACTOR = 'a0000000-0000-4000-8000-000000000004'
const PERIOD = 'a0000000-0000-4000-8000-000000000005'
const ACCOUNT_1 = 'a0000000-0000-4000-8000-000000000006'
const ACCOUNT_2 = 'a0000000-0000-4000-8000-000000000007'
const CURRENCY = 'a0000000-0000-4000-8000-000000000008'
const PREPARATION = 'B'.repeat(64)

function sourcePage() {
  return {
    companyId: COMPANY,
    items: [{
      id: SOURCE, companyId: COMPANY, sourceNumber: 'SENTETIK-TAHSILAT-1', version: '2', stage: 'Recorded',
      partyId: 'a0000000-0000-4000-8000-000000000009',
      companyAccountId: 'a0000000-0000-4000-8000-000000000010',
      treasuryAccountId: 'a0000000-0000-4000-8000-000000000011', currencyId: CURRENCY,
      occurredOn: '2026-09-24', valueOn: null,
      amount: { disclosure: 'Visible', money: { amount: '10.25', currencyId: CURRENCY } },
    }],
    nextCursor: null,
  }
}

function preparation(overrides: Record<string, unknown> = {}) {
  return {
    companyId: COMPANY, sourceId: SOURCE, preparationVersion: PREPARATION, sourceVersion: '2',
    ownerProfileId: 'finance-profile', ownerProfileVersion: '7', currencyId: CURRENCY,
    postingPurpose: 'approved-purpose', postingRuleVersion: 'approved-rule-v1',
    accountPlanSourceVersion: 'mikro-v1', accountPlanSourceSha256: 'a'.repeat(64),
    mappings: [
      { mappingKey: 'debit', side: 'Debit', accountId: ACCOUNT_1, accountCode: '100', accountName: 'Kasa' },
      { mappingKey: 'credit', side: 'Credit', accountId: ACCOUNT_2, accountCode: '120', accountName: 'Alicilar' },
    ], ...overrides,
  }
}

function draft(overrides: Record<string, unknown> = {}) {
  return {
    draftId: DRAFT, companyId: COMPANY, version: 1, status: 'Draft', preparedByUserId: ACTOR,
    preparedAtUtc: '2026-09-24T13:00:00Z', approvedByUserId: null, approvedAtUtc: null,
    periodId: null, postedJournalId: null, sourceId: SOURCE, postingPurpose: 'approved-purpose',
    postingRuleVersion: 'approved-rule-v1', accountPlanSourceVersion: 'mikro-v1',
    accountPlanSourceSha256: 'a'.repeat(64), currencyId: CURRENCY, transactionDate: '2026-09-24',
    accountingDate: '2026-09-24', valueDate: null,
    lines: [
      { lineNumber: 1, mappingKey: 'debit', side: 'Debit', accountId: ACCOUNT_1, amount: '10.25' },
      { lineNumber: 2, mappingKey: 'credit', side: 'Credit', accountId: ACCOUNT_2, amount: '10.25' },
    ], ...overrides,
  }
}

function openingStatus() {
  return {
    companyId: COMPANY, state: 'Open', closedReason: null,
    currencies: [{ currencyId: CURRENCY, state: 'Open', closedReason: null,
      sources: [{ sourceId: SOURCE, sourceVersion: 'mizan-2026-11-30', postingRuleVersion: 'opening-rule-v1' }], posted: null,
      pendingDrafts: [], notEntered: [], afterPosting: null }],
  }
}

function installOpeningFetch() {
  return installFetch({
    capabilities: [ACCOUNTING_CAPABILITY.normalDraftCreate],
    respond: (url, init) => {
      if (url.includes('/finance/manual-receipts')) return json(sourcePage())
      if (url.endsWith('/accounting/opening-journal')) return json(openingStatus())
      if (url.endsWith(`/normal-journal-draft-sources/${SOURCE}`)) return json(preparation({ postingPurpose: OPENING_PURPOSE }))
      if (url.endsWith('/normal-journal-drafts') && init?.method === 'POST') {
        return json(draft({ postingPurpose: OPENING_PURPOSE }), 201)
      }
      return undefined
    },
  })
}

/** Chooses the SENTETIK opening source, fills dates, accounts and amounts, and types the given reason. */
async function fillOpeningDraft(reason: string) {
  fireEvent.change(await screen.findByLabelText('Kaynak grubu'), { target: { value: 'opening' } })
  await screen.findByRole('option', { name: /mizan-2026-11-30/ })
  fireEvent.change(screen.getByLabelText('Onaylı finans kaynağı'), { target: { value: SOURCE } })
  await screen.findByText('Onaylı ayna mikro-v1; kural approved-rule-v1.')
  const accounts = screen.getAllByLabelText('Onaylı hesap')
  fireEvent.change(accounts[0], { target: { value: `Debit:${ACCOUNT_1}` } })
  fireEvent.change(accounts[1], { target: { value: `Credit:${ACCOUNT_2}` } })
  fireEvent.change(screen.getByLabelText('İşlem tarihi'), { target: { value: '2026-11-30' } })
  fireEvent.change(screen.getByLabelText('Muhasebe tarihi'), { target: { value: '2026-11-30' } })
  screen.getAllByLabelText('Tutar').forEach(input => fireEvent.change(input, { target: { value: '1000' } }))
  fireEvent.change(screen.getByLabelText('Gerekçe'), { target: { value: reason } })
}

async function selectRecordedSource() {
  await screen.findByRole('option', { name: /SENTETIK-TAHSILAT-1/ })
  fireEvent.change(screen.getByLabelText('Onaylı finans kaynağı'), { target: { value: SOURCE } })
  // FNS-D264: a manual draft without a supporting document is refused by the server when it has no reason.
  fireEvent.change(screen.getByLabelText('Gerekçe'), { target: { value: ' SENTETIK gerekçe ' } })
}

afterEach(() => {
  vi.restoreAllMocks()
  vi.unstubAllGlobals()
})

describe('normal journal source-bound creation', () => {
  it('chooses an actual credit proposal and copies its approved component lines into the existing normal draft', async () => {
    const mapped = preparation({ postingPurpose: 'finance.credit.drawdown', mappings: [
      { mappingKey: 'credit.bank', side: 'Debit', accountId: ACCOUNT_1, accountCode: 'SENTETIK-1', accountName: 'Bank' },
      { mappingKey: 'credit.component.principal', side: 'Credit', accountId: ACCOUNT_2, accountCode: 'SENTETIK-2', accountName: 'Principal' },
    ], exactSourceLines: [{ mappingKey: 'credit.bank', side: 'Debit', amount: '100' },
      { mappingKey: 'credit.component.principal', side: 'Credit', amount: '100' }] })
    const recorded = installFetch({ capabilities: [ACCOUNTING_CAPABILITY.normalDraftCreate, ACCOUNTING_CAPABILITY.journalsList], respond: (url, init) => {
      if (url.includes('/finance/manual-receipts')) return json(sourcePage())
      if (url.endsWith('/credit-movement-proposals')) return json({ companyId: COMPANY, items: [{ proposalId: SOURCE, companyId: COMPANY,
        status: 'ReadyForPreparation', mappingStatus: 'MappingReady', mappingVersion: null, waitingReasons: [], receivedAtUtc: '2026-11-18T09:00:00Z',
        source: { eventId: SOURCE, companyId: COMPANY, movementId: DRAFT, creditAccountId: ACTOR, currencyId: CURRENCY, kind: 'Drawdown',
          sourceDocument: { reference: 'SENTETIK-KREDI-1', documentDate: '2026-11-18', revision: '1' },
          transactionDate: '2026-11-18', accountingDate: '2026-11-18', reversesMovementId: null, approvedBy: ACTOR, reason: 'SENTETIK source',
          bankEffect: { bankAccountId: ACCOUNT_1, amount: '100', sourceReference: 'SENTETIK actual bank' },
          components: [{ kind: 'principal', amount: '100', functionalAmount: null }] } }] })
      if (url.endsWith(`/normal-journal-draft-sources/${SOURCE}`)) return json(mapped)
      if (url.endsWith('/normal-journal-drafts') && init?.method === 'POST') return json(draft(), 201)
      return undefined
    } })
    renderAt(ACCOUNTING_ROUTE.normalDraftCreate)
    fireEvent.change(await screen.findByLabelText('Kaynak grubu'), { target: { value: 'credit' } })
    await screen.findByRole('option', { name: /SENTETIK-KREDI-1/ })
    fireEvent.change(screen.getByLabelText('Onaylı finans kaynağı'), { target: { value: SOURCE } })
    fireEvent.click(await screen.findByRole('button', { name: 'Gerçek kaynak ve onaylı hesap eşlemesinin fiş satırlarını kullan' }))
    expect(screen.getAllByLabelText('Tutar').map(x => (x as HTMLInputElement).value)).toEqual(['100', '100'])
    fireEvent.change(screen.getByLabelText('İşlem tarihi'), { target: { value: '2026-11-18' } })
    fireEvent.change(screen.getByLabelText('Muhasebe tarihi'), { target: { value: '2026-11-18' } })
    fireEvent.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
    await waitFor(() => expect(requestsFor(recorded, '/normal-journal-drafts', 'POST')).toHaveLength(1))
    expect(requestsFor(recorded, '/normal-journal-drafts', 'POST')[0].body).toMatchObject({ sourceId: SOURCE,
      expectedPreparationVersion: PREPARATION, lines: [{ accountId: ACCOUNT_1, side: 'Debit', amount: '100' },
        { accountId: ACCOUNT_2, side: 'Credit', amount: '100' }] })
  })

  const DOLLAR = 'a0000000-0000-4000-8000-000000000012'
  const foreignItem = (exchangeRate: string, amount: string, localAmount: string) => ({ side: 'Debit', currencyId: DOLLAR, exchangeRate, amount, localAmount })
  const openingStatus = { companyId: COMPANY, state: 'Open', closedReason: null, currencies: [{ currencyId: CURRENCY, state: 'Open', closedReason: null,
    sources: [{ sourceId: SOURCE, sourceVersion: 'mizan-SENTETIK', postingRuleVersion: 'opening-rule-v1' }], posted: null, pendingDrafts: [], notEntered: [], afterPosting: null }] }

  it('writes each foreign open item of the TL opening with its own rate and sends a typed comma amount as decimal text', async () => {
    const body = preparation({ postingPurpose: OPENING_PURPOSE, openingForeignItems: { status: 'Read', itemsWithoutRate: 0,
      items: [foreignItem('40', '1000', '40000'), foreignItem('42.5', '500.5', '21271.25')] } })
    const recorded = installFetch({ capabilities: [ACCOUNTING_CAPABILITY.normalDraftCreate], respond: (url, init) => {
      if (url.endsWith('/accounting/opening-journal')) return json(openingStatus)
      if (url.includes('/finance/manual-receipts')) return json(sourcePage())
      if (url.endsWith(`/normal-journal-draft-sources/${SOURCE}`)) return json(body)
      if (url.endsWith('/normal-journal-drafts') && init?.method === 'POST') return json(draft(), 201)
      return undefined
    } })
    renderAt(ACCOUNTING_ROUTE.normalDraftCreate)
    fireEvent.change(await screen.findByLabelText('Kaynak grubu'), { target: { value: 'opening' } })
    await screen.findByRole('option', { name: /mizan-SENTETIK/ })
    fireEvent.change(screen.getByLabelText('Onaylı finans kaynağı'), { target: { value: SOURCE } })
    const table = await screen.findByRole('table', { name: 'Dövizli açık kalemler' })
    fireEvent.click(within(table).getByRole('button', { name: /1\.000 tutarı 40 kuruyla/ }))
    fireEvent.click(within(table).getByRole('button', { name: /500,5 tutarı 42,5 kuruyla/ }))
    expect(within(table).getAllByText('Fişte var.')).toHaveLength(2)
    expect(screen.getAllByLabelText('Tutar').map(x => (x as HTMLInputElement).value)).toEqual(['', '', '40000', '21271,25'])
    expect(screen.getAllByLabelText('Döviz tutarı').map(x => (x as HTMLInputElement).value)).toEqual(['1000', '500,5'])
    // The rate is text, never a field: it is the invoice's own.
    expect(screen.getByText(/Kur 42,5/).tagName).toBe('P')
    fireEvent.click(screen.getAllByRole('button', { name: NORMAL_JOURNAL_TEXT.removeLine })[0])
    screen.getAllByLabelText(NORMAL_JOURNAL_TEXT.account).forEach((select, index) =>
      fireEvent.change(select, { target: { value: index === 0 ? `Credit:${ACCOUNT_2}` : `Debit:${ACCOUNT_1}` } }))
    fireEvent.change(screen.getAllByLabelText('Tutar')[0], { target: { value: '61271,25' } })
    fireEvent.change(screen.getByLabelText('İşlem tarihi'), { target: { value: '2026-11-18' } })
    fireEvent.change(screen.getByLabelText('Muhasebe tarihi'), { target: { value: '2026-11-18' } })
    // K-114: an opening draft always goes to the General Manager and needs its reason.
    fireEvent.change(screen.getByLabelText('Gerekçe'), { target: { value: 'SENTETIK açılış' } })
    fireEvent.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
    await waitFor(() => expect(requestsFor(recorded, '/normal-journal-drafts', 'POST')).toHaveLength(1))
    expect((requestsFor(recorded, '/normal-journal-drafts', 'POST')[0].body as { lines: unknown }).lines).toEqual([
      { accountId: ACCOUNT_2, side: 'Credit', amount: '61271.25' },
      { accountId: ACCOUNT_1, side: 'Debit', amount: '40000', foreign: { currencyId: DOLLAR, amount: '1000', exchangeRate: '40' } },
      { accountId: ACCOUNT_1, side: 'Debit', amount: '21271.25', foreign: { currencyId: DOLLAR, amount: '500.5', exchangeRate: '42.5' } }])
  })

  it.each([['Denied', 0, /okuma yetkisi gerekir/], ['Unavailable', 0, /okunamadı; döviz bakiyesi yok demek değildir/], ['Read', 2, /2 dövizli açık kalemin kendi kuru yok/]])(
    'says why foreign items are missing instead of showing none (%s)', async (status, itemsWithoutRate, message) => {
      installFetch({ capabilities: [ACCOUNTING_CAPABILITY.normalDraftCreate], respond: url => {
        if (url.endsWith('/accounting/opening-journal')) return json(openingStatus)
        if (url.includes('/finance/manual-receipts')) return json(sourcePage())
        if (url.endsWith(`/normal-journal-draft-sources/${SOURCE}`)) return json(preparation({ postingPurpose: OPENING_PURPOSE,
          openingForeignItems: { status, items: [], itemsWithoutRate } }))
        return undefined
      } })
      renderAt(ACCOUNTING_ROUTE.normalDraftCreate)
      fireEvent.change(await screen.findByLabelText('Kaynak grubu'), { target: { value: 'opening' } })
      await screen.findByRole('option', { name: /mizan-SENTETIK/ })
      fireEvent.change(screen.getByLabelText('Onaylı finans kaynağı'), { target: { value: SOURCE } })
      expect(await screen.findByText(message)).toBeTruthy()
    })

  it('decodes foreign items and foreign draft lines exactly', () => {
    const items = (patch: Record<string, unknown>) => decodeNormalJournalDraftSourcePreparation(preparation({ openingForeignItems: {
      status: 'Read', items: [foreignItem('40', '1000', '40000')], itemsWithoutRate: 0, ...patch } }), COMPANY, SOURCE)
    expect(items({})?.openingForeignItems?.items[0].exchangeRate).toBe('40')
    for (const patch of [{ status: 'None' }, { status: 'Unavailable' }, { items: null }, { itemsWithoutRate: -1 }, { extra: 1 },
      { items: [foreignItem('0', '1000', '40000')] }, { items: [foreignItem('40', '1', '40'), foreignItem('40', '2', '80')] }]) expect(items(patch)).toBeNull()
    const foreign = { currencyId: DOLLAR, amount: '1000', rate: '40', rateDate: '2026-11-18', rateType: 'opening-record', rateSource: 'source-document' }
    const withForeign = (value: unknown) => decodeNormalJournalDraft(draft({ lines: [
      { lineNumber: 1, mappingKey: 'debit', side: 'Debit', accountId: ACCOUNT_1, amount: '40000', foreign: value },
      { lineNumber: 2, mappingKey: 'credit', side: 'Credit', accountId: ACCOUNT_2, amount: '40000' }] }), COMPANY)
    expect(withForeign(foreign)?.lines[0].foreign).toEqual(foreign)
    for (const value of [null, { ...foreign, rate: '0' }, { ...foreign, rateSource: 'guess' }, { ...foreign, extra: 1 }]) expect(withForeign(value)).toBeNull()
  })

  it('decodes source component amounts only when their mapping and identity proof agree', () => {
    const body = preparation({ exactSourceLines: [
      { mappingKey: 'debit', side: 'Debit', amount: '100.01' },
      { mappingKey: 'credit', side: 'Credit', amount: '100.01' },
    ] })
    expect(decodeNormalJournalDraftSourcePreparation(body, COMPANY, SOURCE)?.exactSourceLines?.[0].amount).toBe('100.01')
    for (const lines of [null, [], [{ mappingKey: 'debit', side: 'Debit', amount: '0' }, { mappingKey: 'credit', side: 'Credit', amount: '1' }],
      [{ mappingKey: 'debit', side: 'Credit', amount: '1' }, { mappingKey: 'credit', side: 'Credit', amount: '1' }],
      [{ mappingKey: 'debit', side: 'Debit', amount: '1' }, { mappingKey: 'debit', side: 'Debit', amount: '1' }],
      [{ mappingKey: 'debit', side: 'Debit', amount: '1', invented: true }, { mappingKey: 'credit', side: 'Credit', amount: '1' }],
    ]) expect(decodeNormalJournalDraftSourcePreparation({ ...body, exactSourceLines: lines }, COMPANY, SOURCE)).toBeNull()
  })

  it('copies backend exact source components into mapped lines without calculating an exchange difference in the browser', async () => {
    const gain = 'a0000000-0000-4000-8000-000000000099'
    const mapped = preparation({ mappings: [
      { mappingKey: 'target', side: 'Debit', accountId: ACCOUNT_1, accountCode: 'SENTETIK-1', accountName: 'Target' },
      { mappingKey: 'source', side: 'Credit', accountId: ACCOUNT_2, accountCode: 'SENTETIK-2', accountName: 'Source' },
      { mappingKey: 'gain', side: 'Credit', accountId: gain, accountCode: 'SENTETIK-3', accountName: 'Gain' },
    ], exactSourceLines: [{ mappingKey: 'target', side: 'Debit', amount: '3300' },
      { mappingKey: 'source', side: 'Credit', amount: '3100' }, { mappingKey: 'gain', side: 'Credit', amount: '200' }] })
    const recorded = installFetch({ capabilities: [ACCOUNTING_CAPABILITY.normalDraftCreate], respond: (url, init) => {
      if (url.includes('/finance/manual-receipts')) return json(sourcePage())
      if (url.endsWith(`/normal-journal-draft-sources/${SOURCE}`)) return json(mapped)
      if (url.endsWith('/normal-journal-drafts') && init?.method === 'POST') return json(draft(), 201)
      return undefined
    } })
    renderAt(ACCOUNTING_ROUTE.normalDraftCreate)
    await selectRecordedSource()
    fireEvent.click(await screen.findByRole('button', { name: 'Gerçek kaynak ve onaylı hesap eşlemesinin fiş satırlarını kullan' }))
    expect(screen.getAllByLabelText('Tutar').map(x => (x as HTMLInputElement).value)).toEqual(['3300', '3100', '200'])
    fireEvent.change(screen.getByLabelText('İşlem tarihi'), { target: { value: '2026-09-24' } })
    fireEvent.change(screen.getByLabelText('Muhasebe tarihi'), { target: { value: '2026-09-24' } })
    fireEvent.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
    await waitFor(() => expect(requestsFor(recorded, '/normal-journal-drafts', 'POST')).toHaveLength(1))
    expect(requestsFor(recorded, '/normal-journal-drafts', 'POST')[0].body).toMatchObject({ lines: [
      { accountId: ACCOUNT_1, side: 'Debit', amount: '3300' }, { accountId: ACCOUNT_2, side: 'Credit', amount: '3100' },
      { accountId: gain, side: 'Credit', amount: '200' },
    ] })
  })

  it('selects the received expense through Accounting and shows an unavailable binding without offering a draft', async () => {
    const recorded = installFetch({
      capabilities: [ACCOUNTING_CAPABILITY.normalDraftCreate, ACCOUNTING_CAPABILITY.journalsList],
      respond: url => {
        if (url.includes('/finance/manual-receipts')) return json(sourcePage())
        if (url.endsWith('/finance-journal-sources')) return json({ companyId: COMPANY, items: [{
          eventId: DRAFT, companyId: COMPANY, sourceId: SOURCE, sourceKind: 'finance.expense-payment.recorded.v1', sourceVersion: '3',
          currencyId: CURRENCY, amount: '100.01', ownerProfileId: 'SENTETIK-profile', ownerProfileVersion: '1',
          occurredOn: '2026-11-17', recordedAtUtc: '2026-11-17T09:00:00Z', receivedAtUtc: '2026-11-17T09:01:00Z',
          status: 'Received', mappingStatus: 'BindingUnavailable', preparationVersion: null,
        }] })
        if (url.endsWith(`/normal-journal-draft-sources/${SOURCE}`)) return json({}, 503)
        return undefined
      },
    })
    renderAt(ACCOUNTING_ROUTE.normalDraftCreate)
    fireEvent.change(await screen.findByLabelText('Kaynak grubu'), { target: { value: 'financial' } })
    await screen.findByRole('option', { name: /Masraf ödemesi/ })
    fireEvent.change(screen.getByLabelText('Onaylı finans kaynağı'), { target: { value: SOURCE } })
    await screen.findByText('Bu kaynak için onaylı hesap eşlemesi yok. Eşleme tamamlanmadan fiş taslağı hazırlanamaz.')
    expect(screen.getByText('Kaynak tutarı: 100.01')).toBeTruthy()
    expect((screen.getByRole('button', { name: 'Taslağı kaydet' }) as HTMLButtonElement).disabled).toBe(true)
    expect(requestsFor(recorded, '/normal-journal-drafts', 'POST')).toHaveLength(0)
  })

  it('submits approved choices and the exact preparation version', async () => {
    const recorded = installFetch({
      capabilities: [ACCOUNTING_CAPABILITY.normalDraftCreate],
      respond: (url, init) => {
        if (url.includes('/finance/manual-receipts')) return json(sourcePage())
        if (url.endsWith(`/normal-journal-draft-sources/${SOURCE}`)) return json(preparation())
        if (url.endsWith('/normal-journal-drafts') && init?.method === 'POST') return json(draft(), 201)
        return undefined
      },
    })
    renderAt(ACCOUNTING_ROUTE.normalDraftCreate)
    await selectRecordedSource()
    await screen.findByText('Onaylı ayna mikro-v1; kural approved-rule-v1.')
    const sourcePicker = screen.getByLabelText('Onaylı finans kaynağı', { exact: true })
    expect(sourcePicker.id).toBe('normal-journal-source')
    expect(document.querySelector('label[for="normal-journal-source"]')?.textContent).toBe('Onaylı finans kaynağı')
    const accounts = screen.getAllByLabelText('Onaylı hesap', { exact: true })
    expect(accounts.map(account => account.id)).toEqual(['normal-journal-account-0', 'normal-journal-account-1'])
    expect(accounts.every(account =>
      document.querySelector(`label[for="${account.id}"]`)?.textContent === 'Onaylı hesap')).toBe(true)
    fireEvent.change(accounts[0], { target: { value: `Debit:${ACCOUNT_1}` } })
    fireEvent.change(accounts[1], { target: { value: `Credit:${ACCOUNT_2}` } })
    fireEvent.change(screen.getByLabelText('İşlem tarihi'), { target: { value: '2026-09-24' } })
    fireEvent.change(screen.getByLabelText('Muhasebe tarihi'), { target: { value: '2026-09-24' } })
    const amounts = screen.getAllByLabelText('Tutar')
    fireEvent.change(amounts[0], { target: { value: '10,25' } })
    fireEvent.change(amounts[1], { target: { value: '10,25' } })
    fireEvent.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))

    await screen.findByText('Normal fiş taslağı kaydedildi')
    const command = requestsFor(recorded, '/normal-journal-drafts', 'POST').at(-1)
    expect(command?.body).toMatchObject({
      sourceId: SOURCE,
      transactionDate: '2026-09-24',
      accountingDate: '2026-09-24',
      expectedPreparationVersion: PREPARATION,
      reason: 'SENTETIK gerekçe',
      lines: [
        { accountId: ACCOUNT_1, side: 'Debit', amount: '10.25' },
        { accountId: ACCOUNT_2, side: 'Credit', amount: '10.25' },
      ],
    })
  })

  it.each([['empty', ''], ['whitespace', '   ']])(
    'sends no opening draft with an %s reason and shows the reason error (K-114)', async (_label, typed) => {
      const recorded = installOpeningFetch()
      renderAt(ACCOUNTING_ROUTE.normalDraftCreate)
      await fillOpeningDraft(typed)
      fireEvent.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
      expect((await screen.findByText(NORMAL_JOURNAL_TEXT.reasonRequired)).getAttribute('role')).toBe('alert')
      expect(requestsFor(recorded, '/normal-journal-drafts', 'POST')).toHaveLength(0)
    })

  it('sends the trimmed reason of an opening draft (K-114)', async () => {
    const recorded = installOpeningFetch()
    renderAt(ACCOUNTING_ROUTE.normalDraftCreate)
    await fillOpeningDraft('  SENTETIK açılış gerekçesi ')
    fireEvent.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
    await waitFor(() => expect(requestsFor(recorded, '/normal-journal-drafts', 'POST')).toHaveLength(1))
    expect(requestsFor(recorded, '/normal-journal-drafts', 'POST')[0].body).toMatchObject({ sourceId: SOURCE,
      reason: 'SENTETIK açılış gerekçesi' })
    expect(screen.queryByText(NORMAL_JOURNAL_TEXT.reasonRequired)).toBeNull()
  })

  it('sends no manual draft without a reason, says so when the server asks for one, and keeps what was typed', async () => {
    const recorded = installFetch({
      capabilities: [ACCOUNTING_CAPABILITY.normalDraftCreate],
      respond: (url, init) => {
        if (url.includes('/finance/manual-receipts')) return json(sourcePage())
        if (url.endsWith(`/normal-journal-draft-sources/${SOURCE}`)) return json(preparation())
        if (url.endsWith('/normal-journal-drafts') && init?.method === 'POST') return json({ code: 'reason_required', field: 'reason' }, 400)
        return undefined
      },
    })
    renderAt(ACCOUNTING_ROUTE.normalDraftCreate)
    await selectRecordedSource()
    await screen.findByText('Onaylı ayna mikro-v1; kural approved-rule-v1.')
    const accounts = screen.getAllByLabelText('Onaylı hesap')
    fireEvent.change(accounts[0], { target: { value: `Debit:${ACCOUNT_1}` } })
    fireEvent.change(accounts[1], { target: { value: `Credit:${ACCOUNT_2}` } })
    fireEvent.change(screen.getByLabelText('İşlem tarihi'), { target: { value: '2026-09-24' } })
    fireEvent.change(screen.getByLabelText('Muhasebe tarihi'), { target: { value: '2026-09-24' } })
    screen.getAllByLabelText('Tutar').forEach(input => fireEvent.change(input, { target: { value: '10,25' } }))
    fireEvent.change(screen.getByLabelText('Gerekçe'), { target: { value: '  ' } })
    fireEvent.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
    expect(await screen.findByText(/^Gerekçe yazın\./)).toBeTruthy()
    expect(requestsFor(recorded, '/normal-journal-drafts', 'POST')).toHaveLength(0)

    fireEvent.change(screen.getByLabelText('Gerekçe'), { target: { value: 'SENTETIK' } })
    fireEvent.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
    expect(await screen.findByText(/^İstek reddedildi: Gerekçe yazın\./)).toBeTruthy()
    expect((screen.getByLabelText('Gerekçe') as HTMLTextAreaElement).value).toBe('SENTETIK')
    expect((screen.getAllByLabelText('Tutar')[0] as HTMLInputElement).value).toBe('10,25')
  })

  it('shows the approver the reason of the draft and refuses a draft whose reason is not a text', async () => {
    let reason: unknown = 'SENTETIK gerekçe'
    installFetch({
      capabilities: [ACCOUNTING_CAPABILITY.normalDraftCreate, ACCOUNTING_CAPABILITY.normalDraftApprove],
      respond: (url) => url.endsWith(`/normal-journal-drafts/${DRAFT}`) ? json(draft({ reason })) : undefined,
    })
    renderAt(normalDraftApprovalPath(DRAFT))
    expect(await screen.findByText('SENTETIK gerekçe')).toBeTruthy()
    reason = null
    expect(decodeNormalJournalDraft(draft({ reason }), COMPANY)).toBeNull()
    expect(decodeNormalJournalDraft(draft(), COMPANY)).not.toHaveProperty('reason')
  })

  it.each([['AwaitingGeneralManager', 'Genel Müdür onayı bekliyor; fiş henüz kaydedilmedi'], ['Rejected', 'Genel Müdür reddetti']])(
    'reads a draft in status %s, says it and offers no manager approval', async (status, text) => {
      installFetch({
        capabilities: [ACCOUNTING_CAPABILITY.normalDraftApprove],
        respond: (url) => url.endsWith(`/normal-journal-drafts/${DRAFT}`) ? json(draft({ status, version: 2 })) : undefined,
      })
      renderAt(normalDraftApprovalPath(DRAFT))
      expect(await screen.findByText(text)).toBeTruthy()
      expect(screen.queryByRole('button', { name: /onayla/i })).toBeNull()
      expect(decodeNormalJournalDraft(draft({ status, postedJournalId: DRAFT }), COMPANY)).toBeNull()
    })

  it.each([['Draft', 1], ['AwaitingGeneralManager', 2], ['Rejected', 2]])(
    'K-114: an opening draft in status %s shows the opening check only while it can still be approved', async (status, version) => {
      const recorded = installFetch({
        capabilities: [ACCOUNTING_CAPABILITY.normalDraftApprove],
        respond: (url) => url.endsWith(`/normal-journal-drafts/${DRAFT}`) ? json(draft({ status, version, postingPurpose: OPENING_PURPOSE })) : undefined,
      })
      renderAt(normalDraftApprovalPath(DRAFT))
      expect(await screen.findByText(NORMAL_JOURNAL_TEXT.draftStatuses[status as 'Draft'])).toBeTruthy()
      const waits = status !== 'Rejected'
      if (waits) await waitFor(() => expect(requestsFor(recorded, `/opening-journal/drafts/${DRAFT}/check`)).toHaveLength(1))
      expect(screen.queryByRole('heading', { name: OPENING_JOURNAL_TEXT.checkTitle }) !== null).toBe(waits)
    })

  it('surfaces stale preparation and refreshes the chooser without changing the sent body', async () => {
    let reads = 0
    const recorded = installFetch({
      capabilities: [ACCOUNTING_CAPABILITY.normalDraftCreate],
      respond: (url, init) => {
        if (url.includes('/finance/manual-receipts')) return json(sourcePage())
        if (url.endsWith(`/normal-journal-draft-sources/${SOURCE}`)) {
          reads += 1
          return json(preparation({ preparationVersion: (reads === 1 ? 'B' : 'C').repeat(64) }))
        }
        if (url.endsWith('/normal-journal-drafts') && init?.method === 'POST') {
          return json({ code: 'accounting_normal_journal_preparation_version_conflict' }, 409)
        }
        return undefined
      },
    })
    renderAt(ACCOUNTING_ROUTE.normalDraftCreate)
    await selectRecordedSource()
    await screen.findByText('Onaylı ayna mikro-v1; kural approved-rule-v1.')
    const accounts = screen.getAllByLabelText('Onaylı hesap')
    fireEvent.change(accounts[0], { target: { value: `Debit:${ACCOUNT_1}` } })
    fireEvent.change(accounts[1], { target: { value: `Credit:${ACCOUNT_2}` } })
    fireEvent.change(screen.getByLabelText('İşlem tarihi'), { target: { value: '2026-09-24' } })
    fireEvent.change(screen.getByLabelText('Muhasebe tarihi'), { target: { value: '2026-09-24' } })
    screen.getAllByLabelText('Tutar').forEach(input => fireEvent.change(input, { target: { value: '10,25' } }))
    fireEvent.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))

    await screen.findByText('Onaylı hesap hazırlığı değişti. Seçimleri yenileyin.')
    const command = requestsFor(recorded, '/normal-journal-drafts', 'POST')[0]
    expect(command.body).toMatchObject({ expectedPreparationVersion: PREPARATION })
    fireEvent.click(screen.getByRole('button', { name: 'Hazırlığı yenile' }))
    await waitFor(() => expect(reads).toBe(2))
  })

  it('reads every authorized source page before offering a recorded source', async () => {
    const firstSource = sourcePage()
    const recorded = installFetch({
      capabilities: [ACCOUNTING_CAPABILITY.normalDraftCreate],
      respond: (url) => {
        if (url.includes('/finance/manual-receipts')) {
          const cursor = new URL(url, 'http://test').searchParams.get('cursor')
          if (cursor === null) return json({
            ...firstSource,
            items: firstSource.items.map(source => ({
              ...source,
              id: 'a0000000-0000-4000-8000-000000000099',
              sourceNumber: 'SENTETIK-TASLAK-ILK-SAYFA',
              stage: 'Draft',
            })),
            nextCursor: 'recorded-page',
          })
          if (cursor === 'recorded-page') return json(sourcePage())
        }
        if (url.endsWith(`/normal-journal-draft-sources/${SOURCE}`)) return json(preparation())
        return undefined
      },
    })
    renderAt(ACCOUNTING_ROUTE.normalDraftCreate)
    const picker = await screen.findByLabelText('Onaylı finans kaynağı')
    await screen.findByRole('option', { name: /SENTETIK-TAHSILAT-1/ })
    expect(screen.queryByRole('option', { name: /SENTETIK-TASLAK-ILK-SAYFA/ })).toBeNull()
    expect(requestsFor(recorded, '/finance/manual-receipts', 'GET')).toHaveLength(2)
    fireEvent.change(picker, { target: { value: SOURCE } })
    await screen.findByText('Onaylı ayna mikro-v1; kural approved-rule-v1.')
  })

  it('recalls an unknown create after close and re-entry and retries the exact key and body', async () => {
    let creates = 0
    const recorded = installFetch({
      capabilities: [ACCOUNTING_CAPABILITY.normalDraftCreate],
      respond: (url, init) => {
        if (url.includes('/finance/manual-receipts')) return json(sourcePage())
        if (url.endsWith(`/normal-journal-draft-sources/${SOURCE}`)) return json(preparation())
        if (url.endsWith('/normal-journal-drafts') && init?.method === 'POST') {
          creates += 1
          if (creates === 1) throw new TypeError('network')
          if (creates === 2) return json({ status: 401 }, 401)
          return json(draft(), 201)
        }
        return undefined
      },
    })
    const first = renderAt(ACCOUNTING_ROUTE.normalDraftCreate)
    await selectRecordedSource()
    await screen.findByText('Onaylı ayna mikro-v1; kural approved-rule-v1.')
    const accounts = screen.getAllByLabelText('Onaylı hesap')
    fireEvent.change(accounts[0], { target: { value: `Debit:${ACCOUNT_1}` } })
    fireEvent.change(accounts[1], { target: { value: `Credit:${ACCOUNT_2}` } })
    fireEvent.change(screen.getByLabelText('İşlem tarihi'), { target: { value: '2026-09-24' } })
    fireEvent.change(screen.getByLabelText('Muhasebe tarihi'), { target: { value: '2026-09-24' } })
    screen.getAllByLabelText('Tutar').forEach(input => fireEvent.change(input, { target: { value: '10,25' } }))
    fireEvent.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
    await screen.findByRole('button', { name: 'Aynı isteği yeniden gönder' })

    first.view.unmount()
    const second = renderAt(ACCOUNTING_ROUTE.normalDraftCreate)
    fireEvent.click(await screen.findByRole('button', { name: 'Aynı isteği yeniden gönder' }))
    await screen.findByText(/Oturum sonlandı/i)

    second.view.unmount()
    renderAt(ACCOUNTING_ROUTE.normalDraftCreate)
    fireEvent.click(await screen.findByRole('button', { name: 'Aynı isteği yeniden gönder' }))
    await screen.findByText('Normal fiş taslağı kaydedildi')

    const commands = requestsFor(recorded, '/normal-journal-drafts', 'POST')
    expect(commands).toHaveLength(3)
    for (const command of commands.slice(1)) {
      expect(command.headers['Idempotency-Key']).toBe(commands[0].headers['Idempotency-Key'])
      expect(command.body).toEqual(commands[0].body)
    }
  })
})

const PREPARER = 'a0000000-0000-4000-8000-000000000012'
const APPROVER = 'a0000000-0000-4000-8000-000000000013'
const OTHER_PERIOD = 'a0000000-0000-4000-8000-000000000014'
const PROPOSED_PERIOD = 'a0000000-0000-4000-8000-000000000015'
const CLOSED_PERIOD = 'a0000000-0000-4000-8000-000000000016'

/** A period row exactly as the server's M-07 read returns it; the facts follow the status. */
function period(periodId: string, startsOn: string, endsOn: string, status: 'Proposed' | 'Open' | 'Closed') {
  return {
    periodId, companyId: COMPANY, startsOn, endsOn, status, version: 2,
    preparedByUserId: PREPARER, preparedAtUtc: '2026-09-01T08:00:00Z',
    approvedByUserId: status === 'Proposed' ? null : APPROVER,
    approvedAtUtc: status === 'Proposed' ? null : '2026-09-01T09:00:00Z',
    closedByUserId: status === 'Closed' ? APPROVER : null,
    closedAtUtc: status === 'Closed' ? '2026-09-02T09:00:00Z' : null,
    isOwnProposal: false,
  }
}

const SEPTEMBER = period(PERIOD, '2026-09-01', '2026-09-30', 'Open')
const AUGUST = period(OTHER_PERIOD, '2026-08-01', '2026-08-31', 'Open')

function periodPage(items: readonly unknown[], nextCursor: string | null = null) {
  return { items, nextCursor }
}

const APPROVER_WITH_PERIODS = [ACCOUNTING_CAPABILITY.normalDraftApprove, ACCOUNTING_CAPABILITY.periodsList]

describe('normal journal approval interaction', () => {
  it('freezes the period and primary action so rapid clicks produce one command', async () => {
    let release: ((response: Response) => void) | undefined
    const pending = new Promise<Response>(resolve => { release = resolve })
    const recorded = installFetch({
      capabilities: APPROVER_WITH_PERIODS,
      respond: (url, init) => {
        if (url.includes('/accounting/periods')) return json(periodPage([SEPTEMBER]))
        if (url.endsWith(`/normal-journal-drafts/${DRAFT}`) && (init?.method ?? 'GET') === 'GET') return json(draft())
        if (url.endsWith(`/normal-journal-drafts/${DRAFT}/approval`) && init?.method === 'POST') return pending
        return undefined
      },
    })
    renderAt(normalDraftApprovalPath(DRAFT))
    const choice = await screen.findByLabelText('Onay dönemi')
    await waitFor(() => expect((choice as HTMLSelectElement).value).toBe(PERIOD))
    const approve = screen.getByRole('button', { name: 'Normal taslağı onayla' })

    fireEvent.click(approve)
    fireEvent.click(approve)

    await waitFor(() => expect(requestsFor(recorded, '/approval', 'POST')).toHaveLength(1))
    expect((choice as HTMLSelectElement).disabled).toBe(true)
    expect((approve as HTMLButtonElement).disabled).toBe(true)
    release?.(json(draft({ status: 'Approved', version: 2, approvedByUserId: ACTOR,
      approvedAtUtc: '2026-09-24T14:00:00Z', periodId: PERIOD, postedJournalId: DRAFT })))
    await screen.findByText('Onaylandı')
  })

  it('retries an unknown result with the exact frozen key and body', async () => {
    let approvals = 0
    const recorded = installFetch({
      capabilities: APPROVER_WITH_PERIODS,
      respond: (url, init) => {
        if (url.includes('/accounting/periods')) return json(periodPage([SEPTEMBER]))
        if (url.endsWith(`/normal-journal-drafts/${DRAFT}`) && (init?.method ?? 'GET') === 'GET') return json(draft())
        if (url.endsWith(`/normal-journal-drafts/${DRAFT}/approval`) && init?.method === 'POST') {
          approvals += 1
          if (approvals === 1) throw new TypeError('network')
          return json(draft({ status: 'Approved', version: 2, approvedByUserId: ACTOR,
            approvedAtUtc: '2026-09-24T14:00:00Z', periodId: PERIOD, postedJournalId: DRAFT }))
        }
        return undefined
      },
    })
    renderAt(normalDraftApprovalPath(DRAFT))
    const choice = await screen.findByLabelText('Onay dönemi')
    await waitFor(() => expect((choice as HTMLSelectElement).value).toBe(PERIOD))
    fireEvent.click(screen.getByRole('button', { name: 'Normal taslağı onayla' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Aynı isteği yeniden gönder' }))
    await screen.findByText('Onaylandı')

    const commands = requestsFor(recorded, '/approval', 'POST')
    expect(commands).toHaveLength(2)
    expect(commands[1].headers['Idempotency-Key']).toBe(commands[0].headers['Idempotency-Key'])
    expect(commands[1].body).toEqual(commands[0].body)
  })
})

describe('normal journal approval period (BLG-05)', () => {
  it('names open periods by their date range and preselects the one holding the accounting date', async () => {
    const recorded = installFetch({
      capabilities: APPROVER_WITH_PERIODS,
      respond: (url, init) => {
        if (url.includes('/accounting/periods')) return json(periodPage([SEPTEMBER, AUGUST]))
        if (url.endsWith(`/normal-journal-drafts/${DRAFT}`) && (init?.method ?? 'GET') === 'GET') return json(draft())
        if (url.endsWith(`/normal-journal-drafts/${DRAFT}/approval`) && init?.method === 'POST') {
          return json(draft({ status: 'Approved', version: 2, approvedByUserId: ACTOR,
            approvedAtUtc: '2026-09-24T14:00:00Z', periodId: PERIOD, postedJournalId: DRAFT }))
        }
        return undefined
      },
    })
    renderAt(normalDraftApprovalPath(DRAFT))
    const choice = await screen.findByLabelText('Onay dönemi') as HTMLSelectElement
    await waitFor(() => expect(choice.value).toBe(PERIOD))
    expect(screen.getByRole('option', { name: '2026-09-01 – 2026-09-30 (taslağın muhasebe tarihi bu dönemde)' })).toBeTruthy()
    expect(screen.getByRole('option', { name: '2026-08-01 – 2026-08-31' })).toBeTruthy()
    // No technical id is asked for or shown.
    expect(screen.queryByLabelText('Açık dönem kimliği')).toBeNull()
    expect(document.body.textContent).not.toContain(PERIOD)

    fireEvent.click(screen.getByRole('button', { name: 'Normal taslağı onayla' }))
    await screen.findByText('Onaylandı')
    const [command] = requestsFor(recorded, '/approval', 'POST')
    expect(command.body).toMatchObject({ periodId: PERIOD, expectedVersion: 1 })
  })

  it('offers only open periods, and waits for a choice when none holds the accounting date', async () => {
    const recorded = installFetch({
      capabilities: APPROVER_WITH_PERIODS,
      respond: (url, init) => {
        if (url.includes('/accounting/periods')) {
          return json(periodPage([AUGUST, period(PROPOSED_PERIOD, '2026-09-01', '2026-09-30', 'Proposed'),
            period(CLOSED_PERIOD, '2026-07-01', '2026-07-31', 'Closed')]))
        }
        if (url.endsWith(`/normal-journal-drafts/${DRAFT}`) && (init?.method ?? 'GET') === 'GET') return json(draft())
        return undefined
      },
    })
    renderAt(normalDraftApprovalPath(DRAFT))
    const choice = await screen.findByLabelText('Onay dönemi') as HTMLSelectElement
    await screen.findByRole('option', { name: '2026-08-01 – 2026-08-31' })
    expect([...choice.options].map((option) => option.value)).toEqual(['', OTHER_PERIOD])
    expect(choice.value).toBe('')
    expect((screen.getByRole('button', { name: 'Normal taslağı onayla' }) as HTMLButtonElement).disabled).toBe(true)
    expect(requestsFor(recorded, '/approval', 'POST')).toHaveLength(0)
  })

  it('says so and offers no approval without the period list, never a typed id', async () => {
    const recorded = installFetch({
      capabilities: [ACCOUNTING_CAPABILITY.normalDraftApprove],
      respond: (url, init) => {
        if (url.endsWith(`/normal-journal-drafts/${DRAFT}`) && (init?.method ?? 'GET') === 'GET') return json(draft())
        return undefined
      },
    })
    renderAt(normalDraftApprovalPath(DRAFT))
    await screen.findByText(/muhasebe dönemlerini görme yetkisi gerekir/)
    expect(screen.queryByRole('textbox')).toBeNull()
    expect((screen.getByRole('button', { name: 'Normal taslağı onayla' }) as HTMLButtonElement).disabled).toBe(true)
    expect(requestsFor(recorded, '/accounting/periods', 'GET')).toHaveLength(0)
  })

  it('re-reads the open periods and clears the choice when the chosen period closed meanwhile', async () => {
    let periodReads = 0
    installFetch({
      capabilities: APPROVER_WITH_PERIODS,
      respond: (url, init) => {
        if (url.includes('/accounting/periods')) {
          periodReads += 1
          // The second read shows September closed by someone else; only August is still open.
          return json(periodPage(periodReads === 1 ? [SEPTEMBER, AUGUST]
            : [period(PERIOD, '2026-09-01', '2026-09-30', 'Closed'), AUGUST]))
        }
        if (url.endsWith(`/normal-journal-drafts/${DRAFT}`) && (init?.method ?? 'GET') === 'GET') return json(draft())
        if (url.endsWith(`/normal-journal-drafts/${DRAFT}/approval`) && init?.method === 'POST') {
          return json({ code: 'accounting_period_closed' }, 422)
        }
        return undefined
      },
    })
    renderAt(normalDraftApprovalPath(DRAFT))
    const choice = await screen.findByLabelText('Onay dönemi') as HTMLSelectElement
    await waitFor(() => expect(choice.value).toBe(PERIOD))
    fireEvent.click(screen.getByRole('button', { name: 'Normal taslağı onayla' }))

    await screen.findByText(/Seçilen dönem bu sırada kapandı/)
    await waitFor(() => expect(periodReads).toBe(2))
    const fresh = await screen.findByLabelText('Onay dönemi') as HTMLSelectElement
    await waitFor(() => expect([...fresh.options].map((option) => option.value)).toEqual(['', OTHER_PERIOD]))
    expect(fresh.value).toBe('')
  })

  it('says a failed later page and loads it with the same button on retry', async () => {
    let laterReads = 0
    installFetch({
      capabilities: APPROVER_WITH_PERIODS,
      respond: (url, init) => {
        if (url.includes('/accounting/periods') && url.includes('cursor=')) {
          laterReads += 1
          return laterReads === 1 ? json({ status: 503 }, 503) : json(periodPage([AUGUST]))
        }
        if (url.includes('/accounting/periods')) return json(periodPage([SEPTEMBER], 'page-2'))
        if (url.endsWith(`/normal-journal-drafts/${DRAFT}`) && (init?.method ?? 'GET') === 'GET') return json(draft())
        return undefined
      },
    })
    renderAt(normalDraftApprovalPath(DRAFT))
    const more = await screen.findByRole('button', { name: 'Daha eski dönemleri yükle' })
    fireEvent.click(more)
    expect((await screen.findByText('Daha eski dönemler yüklenemedi. Aynı düğmeyle yeniden deneyin.')).getAttribute('role')).toBe('alert')
    // The first page and its choice survive the failure.
    expect((screen.getByLabelText('Onay dönemi') as HTMLSelectElement).value).toBe(PERIOD)

    fireEvent.click(screen.getByRole('button', { name: 'Daha eski dönemleri yükle' }))
    await screen.findByRole('option', { name: '2026-08-01 – 2026-08-31' })
    expect(screen.queryByText(/Daha eski dönemler yüklenemedi/)).toBeNull()
    expect(screen.queryByRole('button', { name: 'Daha eski dönemleri yükle' })).toBeNull()
    expect(laterReads).toBe(2)
  })

  it('starts again from the first page when the server no longer accepts the cursor', async () => {
    let firstReads = 0
    const recorded = installFetch({
      capabilities: APPROVER_WITH_PERIODS,
      respond: (url, init) => {
        if (url.includes('/accounting/periods') && url.includes('cursor=')) return json({ code: 'invalid_cursor' }, 409)
        if (url.includes('/accounting/periods')) {
          firstReads += 1
          return json(firstReads === 1 ? periodPage([SEPTEMBER], 'stale') : periodPage([SEPTEMBER, AUGUST]))
        }
        if (url.endsWith(`/normal-journal-drafts/${DRAFT}`) && (init?.method ?? 'GET') === 'GET') return json(draft())
        return undefined
      },
    })
    renderAt(normalDraftApprovalPath(DRAFT))
    fireEvent.click(await screen.findByRole('button', { name: 'Daha eski dönemleri yükle' }))
    expect((await screen.findByRole('status')).textContent).toBe('Dönem listesi bu arada değişti; liste baştan yüklendi.')
    const choice = screen.getByLabelText('Onay dönemi') as HTMLSelectElement
    await waitFor(() => expect([...choice.options].map((option) => option.value)).toEqual(['', PERIOD, OTHER_PERIOD]))
    expect(firstReads).toBe(2)
    // Restarted from the first page: no further cursor is offered, and the stale one was sent once only.
    expect(screen.queryByRole('button', { name: 'Daha eski dönemleri yükle' })).toBeNull()
    expect(requestsFor(recorded, 'cursor=stale', 'GET')).toHaveLength(1)
  })

  it('clears a choice the restarted list no longer shows, so the approval sends only a visible period', async () => {
    let firstReads = 0
    const recorded = installFetch({
      capabilities: APPROVER_WITH_PERIODS,
      respond: (url, init) => {
        if (url.includes('/accounting/periods') && url.includes('cursor=page-2')) return json(periodPage([AUGUST], 'page-3'))
        if (url.includes('/accounting/periods') && url.includes('cursor=')) return json({ code: 'invalid_cursor' }, 409)
        if (url.includes('/accounting/periods')) {
          firstReads += 1
          return json(periodPage([SEPTEMBER], firstReads === 1 ? 'page-2' : null))
        }
        if (url.endsWith(`/normal-journal-drafts/${DRAFT}`) && (init?.method ?? 'GET') === 'GET') return json(draft())
        return undefined
      },
    })
    renderAt(normalDraftApprovalPath(DRAFT))
    fireEvent.click(await screen.findByRole('button', { name: 'Daha eski dönemleri yükle' }))
    await screen.findByRole('option', { name: '2026-08-01 – 2026-08-31' })
    const choice = screen.getByLabelText('Onay dönemi') as HTMLSelectElement
    fireEvent.change(choice, { target: { value: OTHER_PERIOD } })
    expect(choice.value).toBe(OTHER_PERIOD)

    fireEvent.click(screen.getByRole('button', { name: 'Daha eski dönemleri yükle' }))
    await screen.findByRole('status')
    await waitFor(() => expect(firstReads).toBe(2))
    // August's page is gone; the hidden choice is dropped and the one period holding the date is offered again.
    await waitFor(() => expect([...choice.options].map((option) => option.value)).toEqual(['', PERIOD]))
    await waitFor(() => expect(choice.value).toBe(PERIOD))
    expect(requestsFor(recorded, '/approval', 'POST')).toHaveLength(0)
  })

  it('keys the period and draft reads by the shell namespace, so a fenced 403 read is never served again', async () => {
    let capabilityReads = 0
    let periodReads = 0
    const recorded = installFetch({
      capabilities: APPROVER_WITH_PERIODS,
      capabilityGeneration: () => (capabilityReads += 1) === 1 ? 'acc-cap-gen-1' : 'acc-cap-gen-2',
      respond: (url, init) => {
        if (url.includes('/accounting/periods')) {
          periodReads += 1
          return periodReads === 1 ? json({ status: 403 }, 403) : json(periodPage([SEPTEMBER]))
        }
        if (url.endsWith(`/normal-journal-drafts/${DRAFT}`) && (init?.method ?? 'GET') === 'GET') return json(draft())
        return undefined
      },
    })
    const { queryClient, router } = renderAt(normalDraftApprovalPath(DRAFT))
    // The 403 is reported: the shell strips the snapshot and the gated page closes.
    await screen.findByText(/Bulunamadı/)
    expect(screen.queryByLabelText('Onay dönemi')).toBeNull()
    // The next entry verifies a FRESH snapshot (a new generation, the same grant).
    await act(async () => { await router.navigate(ACCOUNTING_ROUTE.journalsList) })
    await act(async () => { await router.navigate(normalDraftApprovalPath(DRAFT)) })
    const choice = await screen.findByLabelText('Onay dönemi') as HTMLSelectElement
    await waitFor(() => expect(choice.value).toBe(PERIOD))
    expect(periodReads).toBe(2)
    expect(capabilityReads).toBeGreaterThanOrEqual(2)
    expect(requestsFor(recorded, '/accounting/periods', 'GET').length).toBe(periodReads)

    // Every accounting read of this page is namespace-first, under the current generation only.
    const keys = queryClient.getQueryCache().getAll().map((query) => query.queryKey)
    const pageKeys = keys.filter((key) => key.includes('normal-journal-approval-periods') || key.includes('normal-journal-draft'))
    expect(pageKeys.length).toBeGreaterThanOrEqual(2)
    for (const key of pageKeys) {
      expect(typeof key[0]).toBe('string')
      const fields = JSON.parse(key[0] as string) as unknown[]
      expect(fields).toContain('acc-cap-gen-2')
      expect(fields).not.toContain('acc-cap-gen-1')
    }
  })
})

describe('normal journal draft accounts (BLG-05b)', () => {
  function accounts(overrides: Record<string, unknown> = {}, rows?: readonly unknown[]) {
    return {
      draftId: DRAFT, version: 1, accountPlanSourceVersion: 'mikro-v1', accountPlanSourceSha256: 'a'.repeat(64),
      accounts: rows ?? [
        { lineNumber: 1, accountId: ACCOUNT_1, accountCode: '100', accountName: 'Kasa' },
        { lineNumber: 2, accountId: ACCOUNT_2, accountCode: '120', accountName: 'Alıcılar' },
      ],
      ...overrides,
    }
  }

  function install(answer: () => Response | Promise<Response>) {
    return installFetch({
      capabilities: APPROVER_WITH_PERIODS,
      respond: (url, init) => {
        if (url.endsWith(`/normal-journal-drafts/${DRAFT}/accounts`)) return answer()
        if (url.includes('/accounting/periods')) return json(periodPage([SEPTEMBER]))
        if (url.endsWith(`/normal-journal-drafts/${DRAFT}`) && (init?.method ?? 'GET') === 'GET') return json(draft())
        return undefined
      },
    })
  }

  it('names each line by the draft\'s frozen plan as code and name, never as an id', async () => {
    const recorded = install(() => json(accounts()))
    renderAt(normalDraftApprovalPath(DRAFT))
    expect(await screen.findByText('100 — Kasa')).toBeTruthy()
    expect(screen.getByText('120 — Alıcılar')).toBeTruthy()
    expect(document.body.textContent).not.toContain(ACCOUNT_1)
    expect(document.body.textContent).not.toContain(ACCOUNT_2)
    expect(requestsFor(recorded, `/normal-journal-drafts/${DRAFT}/accounts`, 'GET')).toHaveLength(1)
  })

  it('says the name is unavailable when the frozen plan does not hold the account', async () => {
    install(() => json(accounts({}, [
      { lineNumber: 1, accountId: ACCOUNT_1, accountCode: '100', accountName: 'Kasa' },
      { lineNumber: 2, accountId: ACCOUNT_2, accountCode: null, accountName: null },
    ])))
    renderAt(normalDraftApprovalPath(DRAFT))
    expect(await screen.findByText('100 — Kasa')).toBeTruthy()
    expect(screen.getByText('Hesap adı bulunamadı')).toBeTruthy()
    expect(document.body.textContent).not.toContain(ACCOUNT_2)
  })

  it.each([
    ['another draft', accounts({ draftId: 'a0000000-0000-4000-8000-0000000000ff' })],
    ['another version', accounts({ version: 2 })],
    ['another plan version', accounts({ accountPlanSourceVersion: 'mikro-v2' })],
    ['another plan hash', accounts({ accountPlanSourceSha256: 'b'.repeat(64) })],
    ['another account on a line', accounts({}, [
      { lineNumber: 1, accountId: ACCOUNT_2, accountCode: '100', accountName: 'Kasa' },
      { lineNumber: 2, accountId: ACCOUNT_2, accountCode: '120', accountName: 'Alıcılar' },
    ])],
    ['another line number', accounts({}, [
      { lineNumber: 2, accountId: ACCOUNT_1, accountCode: '100', accountName: 'Kasa' },
      { lineNumber: 2, accountId: ACCOUNT_2, accountCode: '120', accountName: 'Alıcılar' },
    ])],
    ['a missing line', accounts({}, [{ lineNumber: 1, accountId: ACCOUNT_1, accountCode: '100', accountName: 'Kasa' }])],
  ])('refuses an answer for %s and shows no name from it', async (_case, answer) => {
    install(() => json(answer))
    renderAt(normalDraftApprovalPath(DRAFT))
    await waitFor(() => expect(screen.getAllByText('Hesap adı okunamadı')).toHaveLength(2))
    expect(screen.queryByText('100 — Kasa')).toBeNull()
    expect(screen.queryByText('120 — Alıcılar')).toBeNull()
    expect(screen.getByRole('alert').getAttribute('data-state')).toBe('malformed-response')
  })

  it('refuses a half-named account (code without name)', async () => {
    install(() => json(accounts({}, [
      { lineNumber: 1, accountId: ACCOUNT_1, accountCode: '100', accountName: null },
      { lineNumber: 2, accountId: ACCOUNT_2, accountCode: '120', accountName: 'Alıcılar' },
    ])))
    renderAt(normalDraftApprovalPath(DRAFT))
    await waitFor(() => expect(screen.getAllByText('Hesap adı okunamadı')).toHaveLength(2))
    expect(screen.queryByText('120 — Alıcılar')).toBeNull()
  })

  it('says a failed read as such, not as a missing name, and reads again with the retry', async () => {
    let reads = 0
    const recorded = install(() => (reads += 1) === 1 ? json({ status: 503 }, 503) : json(accounts()))
    renderAt(normalDraftApprovalPath(DRAFT))
    await waitFor(() => expect(screen.getAllByText('Hesap adı okunamadı')).toHaveLength(2))
    expect(screen.queryByText('Hesap adı bulunamadı')).toBeNull()
    const alert = screen.getByRole('alert')
    expect(alert.getAttribute('data-state')).toBe('service-unavailable')
    expect(alert.textContent).toContain('taslak satırlarının hesap adları')
    fireEvent.click(screen.getByRole('button', { name: 'Tekrar dene' }))
    expect(await screen.findByText('100 — Kasa')).toBeTruthy()
    expect(screen.queryByRole('alert')).toBeNull()
    expect(requestsFor(recorded, `/normal-journal-drafts/${DRAFT}/accounts`, 'GET')).toHaveLength(2)
  })

  it('marks the lines busy while the names load', async () => {
    let release: (response: Response) => void = () => {}
    install(() => new Promise<Response>((resolve) => { release = resolve }))
    renderAt(normalDraftApprovalPath(DRAFT))
    expect(await screen.findAllByText('Hesap adı yükleniyor…')).toHaveLength(2)
    expect(screen.getByRole('table').getAttribute('aria-busy')).toBe('true')
    await act(async () => release(json(accounts())))
    expect(await screen.findByText('100 — Kasa')).toBeTruthy()
    expect(screen.getByRole('table').getAttribute('aria-busy')).toBe('false')
  })

  it('offers to read the draft again when the draft changed under the names read (409)', async () => {
    let draftReads = 0
    const recorded = installFetch({
      capabilities: APPROVER_WITH_PERIODS,
      respond: (url, init) => {
        if (url.endsWith(`/normal-journal-drafts/${DRAFT}/accounts`)) {
          return draftReads === 1 ? json({ code: 'accounting_version_conflict' }, 409) : json(accounts({ version: 2 }))
        }
        if (url.includes('/accounting/periods')) return json(periodPage([SEPTEMBER]))
        if (url.endsWith(`/normal-journal-drafts/${DRAFT}`) && (init?.method ?? 'GET') === 'GET') {
          draftReads += 1
          return json(draft({ version: draftReads }))
        }
        return undefined
      },
    })
    renderAt(normalDraftApprovalPath(DRAFT))
    expect((await screen.findByRole('alert')).getAttribute('data-state')).toBe('conflict')
    fireEvent.click(screen.getByRole('button', { name: 'Taslağı yeniden oku' }))
    expect(await screen.findByText('100 — Kasa')).toBeTruthy()
    expect(draftReads).toBe(2)
    expect(requestsFor(recorded, `/normal-journal-drafts/${DRAFT}/accounts`, 'GET')).toHaveLength(2)
  })

  it('reports a 403 on the accounts read to the shell boundary, which closes the screen', async () => {
    install(() => json({ status: 403 }, 403))
    renderAt(normalDraftApprovalPath(DRAFT))
    await screen.findByText(/Bulunamadı/)
    expect(screen.queryByText('Normal taslağı onayla')).toBeNull()
  })
})
