/**
 * İP-15 / FNS-D142 component cases — Finans > Masraf beyanlarım / Masraf beyanları (Sinan #1189 7874130749).
 *
 * COMPONENT/DOM EVIDENCE ONLY: `fetch` is stubbed with SENTETIK fixtures; the real API, SQL and audit are the backend's
 * expense claim tests. Established here: the states (loading, empty, unavailable with retry, off-contract, ungranted
 * route, no linked employee), the own route sending no employee and the manage route sending the chosen one, invalid
 * input held back, a receipt picked from the saved draft's documents and sent with its exact version and hash, submit and
 * withdraw bodies with the expected version, the same Idempotency-Key on retry after an unknown outcome, and the stale
 * refusal that re-reads the claim.
 */

import { afterEach, describe, expect, it, vi } from 'vitest'
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient } from '@tanstack/react-query'
import { RouterProvider, createMemoryRouter } from 'react-router'
import { ShellProvider } from '../shell/ShellProvider'
import { AppShell } from '../shell/AppShell'
import { COMPANY_A, IDENTITY, commands, installFetch, json, problem } from '../settings/testHarness'
import { financeRoutes } from './financeRoutes'
import { FINANCE_CAPABILITY, FINANCE_ROUTE } from './capabilities'
import { EXPENSE_CLAIM_TEXT as T, expenseClaimRefusalText } from './expenseClaimText'

const CLAIM = 'eeeeeeee-0000-4000-8000-000000000001'
const EMPLOYEE = 'eeeeeeee-0000-4000-8000-000000000002'
const OTHER_EMPLOYEE = 'eeeeeeee-0000-4000-8000-000000000003'
const ITEM = 'eeeeeeee-0000-4000-8000-000000000004'
const LINE = 'eeeeeeee-0000-4000-8000-000000000005'
const TRY = 'eeeeeeee-0000-4000-8000-000000000006'
const DOCUMENT = 'eeeeeeee-0000-4000-8000-000000000007'
const HASH = 'A'.repeat(64)

afterEach(() => {
  vi.unstubAllGlobals()
  document.body.innerHTML = ''
})

function renderAt(path: string) {
  const router = createMemoryRouter([{ path: '/', element: <AppShell />, children: financeRoutes }], { initialEntries: [path] })
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } })
  render(
    <ShellProvider queryClient={queryClient}>
      <RouterProvider router={router} />
    </ShellProvider>,
  )
}

const get = (init: RequestInit | undefined) => (init?.method ?? 'GET') === 'GET'
const isList = (url: string, init: RequestInit | undefined) => get(init) && url.endsWith('/finance/expense-claims')
const isChoices = (url: string, init: RequestInit | undefined) => get(init) && url.endsWith('/finance/expense-claims/choices')
const isDetail = (url: string, init: RequestInit | undefined) => get(init) && url.endsWith(`/finance/expense-claims/${CLAIM}`)
const isDocuments = (url: string, init: RequestInit | undefined) => get(init) && url.includes('/documents?ownerKind=finance.expense-claim')
const isSave = (url: string, init: RequestInit | undefined) => init?.method === 'POST' && url.endsWith('/finance/expense-claims/drafts')
const isAction = (action: string) => (url: string, init: RequestInit | undefined) =>
  init?.method === 'POST' && url.endsWith(`/finance/expense-claims/${CLAIM}/${action}`)

const choices = (canManage: boolean) => ({
  canManage,
  employees: canManage
    ? [{ id: EMPLOYEE, code: 'SENT-1', name: 'SENTETIK Çalışan' }, { id: OTHER_EMPLOYEE, code: 'SENT-2', name: 'SENTETIK İkinci' }]
    : [{ id: EMPLOYEE, code: 'SENT-1', name: 'SENTETIK Çalışan' }],
  expenseItems: [{ id: ITEM, code: 'YOL', name: 'SENTETIK Yol' }],
  costCenters: [{ id: LINE, code: 'H1', name: 'SENTETIK Hat' }],
  currencies: [{ id: TRY, code: 'TRY', name: 'Türk lirası' }],
})

const claim = (over: Record<string, unknown> = {}) => ({
  id: CLAIM,
  employeeId: EMPLOYEE,
  employeeCode: 'SENT-1',
  employeeName: 'SENTETIK Çalışan',
  currencyId: TRY,
  description: 'SENTETIK gezi',
  status: 'Draft',
  total: '12.5',
  version: '1',
  preparedBy: IDENTITY.userId,
  preparedAtUtc: '2026-12-19T09:00:00+00:00',
  submittedAtUtc: null,
  lines: [{ lineNo: 1, expenseItemId: ITEM, costCenterId: LINE, spentOn: '2026-12-01', amount: '12.5', description: 'SENTETIK taksi', receipt: null }],
  ...over,
})

const summary = (over: Record<string, unknown> = {}) => {
  const { description: _d, preparedBy: _p, submittedAtUtc: _s, lines: _l, ...rest } = claim(over)
  return rest
}

const documents = () => ({
  items: [{
    id: DOCUMENT, companyId: COMPANY_A, ownerKind: 'finance.expense-claim', ownerId: CLAIM, versionNo: 1, fileName: 'fis.pdf',
    contentType: 'application/pdf', sizeBytes: 10, sha256: HASH.toLowerCase(), scanState: 'Clean', downloadable: true,
    uploadedBy: IDENTITY.userId, uploadedAtUtc: '2026-12-19T09:10:00+00:00',
  }],
  canUpload: true,
  canLink: true,
  limits: { maximumBytes: 1000, extensions: ['.pdf'], contentTypes: ['application/pdf'] },
})

const result = (over: Record<string, unknown> = {}) => ({ outcome: 'Succeeded', resource: claim(over), code: null, replayed: false, originalCorrelationId: 'SENTETIK' })

function install(capability: string, respond: (url: string, init: RequestInit | undefined) => Response | Promise<Response> | undefined) {
  return installFetch({ capabilities: [capability], respond })
}

describe('Expense claims — reads', () => {
  it('shows the loading state while the read is open', async () => {
    install(FINANCE_CAPABILITY.expenseClaimsOwn, (url, init) => (isList(url, init) ? new Promise<Response>(() => undefined) : isChoices(url, init) ? json(choices(false)) : undefined))
    renderAt(FINANCE_ROUTE.expenseClaimsOwn)
    await waitFor(() => expect(document.querySelector('[data-state="initial-loading"]')).not.toBeNull())
  })

  it('lists the claims with the company header and sends no command', async () => {
    const recorded = install(FINANCE_CAPABILITY.expenseClaims, (url, init) =>
      isList(url, init) ? json({ claims: [summary(), summary({ id: 'eeeeeeee-0000-4000-8000-0000000000aa', status: 'Submitted', employeeCode: 'SENT-2' })] })
        : isChoices(url, init) ? json(choices(true)) : undefined)
    renderAt(FINANCE_ROUTE.expenseClaims)
    const table = await screen.findByRole('table', { name: T.caption })
    const row = within(table).getByText('SENT-1 — SENTETIK Çalışan').closest('tr') as HTMLTableRowElement
    expect(within(row).getByText(T.status.Draft)).toBeTruthy()
    expect(within(row).getByText('12.5 TRY')).toBeTruthy()
    expect(within(table).getByText(T.status.Submitted)).toBeTruthy()
    const reads = recorded.filter((request) => request.url.includes('/finance/expense-claims'))
    expect(reads.every((request) => request.headers['X-Company-Id'] === COMPANY_A)).toBe(true)
    expect(commands(recorded)).toEqual([])
  })

  it('says an empty list is empty and tells a user without a linked employee whom to ask', async () => {
    install(FINANCE_CAPABILITY.expenseClaimsOwn, (url, init) =>
      isList(url, init) ? json({ claims: [] }) : isChoices(url, init) ? json({ ...choices(false), employees: [] }) : undefined)
    renderAt(FINANCE_ROUTE.expenseClaimsOwn)
    expect(await screen.findByText(T.empty)).toBeTruthy()
    expect(screen.getByText(T.noOwnEmployee)).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.add })).toBeNull()
  })

  it('offers a retry when the source is unavailable', async () => {
    const user = userEvent.setup()
    let reads = 0
    install(FINANCE_CAPABILITY.expenseClaimsOwn, (url, init) => {
      if (isChoices(url, init)) return json(choices(false))
      if (!isList(url, init)) return undefined
      reads += 1
      return reads === 1 ? problem(503) : json({ claims: [] })
    })
    renderAt(FINANCE_ROUTE.expenseClaimsOwn)
    await user.click(await screen.findByRole('button', { name: 'Tekrar dene' }))
    expect(await screen.findByText(T.empty)).toBeTruthy()
  })

  it('shows nothing of an off-contract answer', async () => {
    for (const body of [
      { claims: [{ ...summary(), total: '1e3' }] },
      { claims: [{ ...summary(), status: 'Paid' }] },
      { claims: [summary(), summary()] },
      { claims: [{ ...summary(), extra: 1 }] },
    ]) {
      install(FINANCE_CAPABILITY.expenseClaimsOwn, (url, init) => (isList(url, init) ? json(body) : isChoices(url, init) ? json(choices(false)) : undefined))
      renderAt(FINANCE_ROUTE.expenseClaimsOwn)
      await waitFor(() => expect(document.querySelector('[data-state="malformed-response"]')).not.toBeNull())
      expect(screen.queryByRole('table', { name: T.caption })).toBeNull()
      vi.unstubAllGlobals()
      document.body.innerHTML = ''
    }
  })

  it('keeps the manage route closed to a user who only holds the own claims name', async () => {
    const recorded = install(FINANCE_CAPABILITY.expenseClaimsOwn, () => undefined)
    renderAt(FINANCE_ROUTE.expenseClaims)
    await waitFor(() => expect(recorded.some((request) => request.url.endsWith('/shell/capabilities'))).toBe(true))
    await waitFor(() => expect(document.querySelector('[data-state="not-found"]')).not.toBeNull())
    expect(recorded.some((request) => request.url.includes('/finance/expense-claims'))).toBe(false)
  })
})

describe('Expense claims — commands', () => {
  it('saves an own draft without naming the employee and holds back an invalid amount', async () => {
    const user = userEvent.setup()
    const recorded = install(FINANCE_CAPABILITY.expenseClaimsOwn, (url, init) =>
      isList(url, init) ? json({ claims: [] }) : isChoices(url, init) ? json(choices(false))
        : isSave(url, init) ? json(result()) : isDetail(url, init) ? json(claim()) : undefined)
    renderAt(FINANCE_ROUTE.expenseClaimsOwn)
    await user.click(await screen.findByRole('button', { name: T.add }))
    expect(screen.getByText(T.ownEmployee('SENT-1 — SENTETIK Çalışan'))).toBeTruthy()
    await user.selectOptions(screen.getByLabelText(T.currencyLabel), TRY)
    await user.type(screen.getByLabelText(T.descriptionLabel), 'SENTETIK gezi')
    await user.selectOptions(screen.getByLabelText(T.itemLabel), ITEM)
    await user.selectOptions(screen.getByLabelText(T.costCenterLabel), LINE)
    await user.type(screen.getByLabelText(T.dateLabel), '2026-12-01')
    await user.type(screen.getByLabelText(T.amountLabel), '12,5')
    await user.type(screen.getByLabelText(T.lineDescriptionLabel), 'SENTETIK taksi')
    expect(screen.getByText(T.amountError)).toBeTruthy()
    await user.click(screen.getByRole('button', { name: T.save }))
    expect(commands(recorded)).toEqual([])
    await user.clear(screen.getByLabelText(T.amountLabel))
    await user.type(screen.getByLabelText(T.amountLabel), '12.5')
    await user.click(screen.getByRole('button', { name: T.save }))
    expect(await screen.findByText(T.saved)).toBeTruthy()
    const [command] = commands(recorded)
    expect(command.headers['X-Company-Id']).toBe(COMPANY_A)
    expect(command.headers['Idempotency-Key']).toMatch(/.+/)
    expect(command.body).toEqual({
      claimId: expect.stringMatching(/^[0-9a-f-]{36}$/),
      expectedVersion: null,
      employeeId: null,
      currencyId: TRY,
      description: 'SENTETIK gezi',
      lines: [{ expenseItemId: ITEM, costCenterId: LINE, spentOn: '2026-12-01', amount: '12.5', description: 'SENTETIK taksi', receipt: null }],
    })
  })

  it('lets finance choose the employee', async () => {
    const user = userEvent.setup()
    const recorded = install(FINANCE_CAPABILITY.expenseClaims, (url, init) =>
      isList(url, init) ? json({ claims: [] }) : isChoices(url, init) ? json(choices(true))
        : isSave(url, init) ? json(result({ employeeId: OTHER_EMPLOYEE })) : isDetail(url, init) ? json(claim()) : undefined)
    renderAt(FINANCE_ROUTE.expenseClaims)
    await user.click(await screen.findByRole('button', { name: T.add }))
    await user.selectOptions(screen.getByLabelText(T.employeeLabel), OTHER_EMPLOYEE)
    await user.selectOptions(screen.getByLabelText(T.currencyLabel), TRY)
    await user.type(screen.getByLabelText(T.descriptionLabel), 'SENTETIK gezi')
    await user.selectOptions(screen.getByLabelText(T.itemLabel), ITEM)
    await user.selectOptions(screen.getByLabelText(T.costCenterLabel), LINE)
    await user.type(screen.getByLabelText(T.dateLabel), '2026-12-01')
    await user.type(screen.getByLabelText(T.amountLabel), '3')
    await user.type(screen.getByLabelText(T.lineDescriptionLabel), 'SENTETIK')
    await user.click(screen.getByRole('button', { name: T.save }))
    await screen.findByText(T.saved)
    expect((commands(recorded)[0].body as { employeeId: string }).employeeId).toBe(OTHER_EMPLOYEE)
  })

  it('pins a receipt from the saved draft with its exact version and hash, then submits with the expected version', async () => {
    const user = userEvent.setup()
    const recorded = install(FINANCE_CAPABILITY.expenseClaimsOwn, (url, init) => {
      if (isList(url, init)) return json({ claims: [summary()] })
      if (isChoices(url, init)) return json(choices(false))
      if (isDetail(url, init)) return json(claim())
      if (isDocuments(url, init)) return json(documents())
      if (isSave(url, init)) return json(result({ version: '2', lines: [{ ...claim().lines[0], receipt: { documentId: DOCUMENT, versionNo: 1, sha256: HASH } }] }))
      if (isAction('submit')(url, init)) return json(result({ version: '3', status: 'Submitted', submittedAtUtc: '2026-12-19T10:00:00+00:00' }))
      return undefined
    })
    renderAt(FINANCE_ROUTE.expenseClaimsOwn)
    await user.click(await screen.findByRole('button', { name: `SENT-1: ${T.open}` }))
    const receipt = await screen.findByLabelText(T.receiptLabel)
    await waitFor(() => expect(within(receipt).getByText(T.receiptOption('fis.pdf', 1))).toBeTruthy())
    await user.selectOptions(receipt, `${DOCUMENT}|1|${HASH}`)
    await user.click(screen.getByRole('button', { name: T.save }))
    await screen.findByText(T.saved)
    expect((commands(recorded)[0].body as { expectedVersion: string; lines: { receipt: unknown }[] }).expectedVersion).toBe('1')
    expect((commands(recorded)[0].body as { lines: { receipt: unknown }[] }).lines[0].receipt).toEqual({ documentId: DOCUMENT, versionNo: 1, sha256: HASH })
    await user.type(await screen.findByLabelText(T.submitReasonLabel), 'SENTETIK gönder')
    await user.click(screen.getByRole('button', { name: T.submit }))
    await screen.findByText(T.submitted)
    const submit = commands(recorded).find((request) => request.url.endsWith('/submit'))
    expect(submit?.body).toEqual({ claimId: CLAIM, expectedVersion: '1', reason: 'SENTETIK gönder' })
  })

  it('keeps the same key for a retry after an unknown outcome', async () => {
    const user = userEvent.setup()
    let attempts = 0
    const recorded = install(FINANCE_CAPABILITY.expenseClaimsOwn, (url, init) => {
      if (isList(url, init)) return json({ claims: [summary({ status: 'Submitted' })] })
      if (isChoices(url, init)) return json(choices(false))
      if (isDetail(url, init)) return json(claim({ status: 'Submitted', submittedAtUtc: '2026-12-19T10:00:00+00:00' }))
      if (isAction('withdraw')(url, init)) {
        attempts += 1
        return attempts === 1 ? problem(503) : json(result({ status: 'Withdrawn' }), 200, { 'Idempotency-Replayed': 'true' })
      }
      return undefined
    })
    renderAt(FINANCE_ROUTE.expenseClaimsOwn)
    await user.click(await screen.findByRole('button', { name: `SENT-1: ${T.open}` }))
    await user.type(await screen.findByLabelText(T.withdrawReasonLabel), 'SENTETIK vazgeç')
    await user.click(screen.getByRole('button', { name: T.withdraw }))
    expect(await screen.findByText(T.unknownOutcome)).toBeTruthy()
    await user.click(screen.getByRole('button', { name: T.retrySame }))
    expect(await screen.findByText(T.savedReplay)).toBeTruthy()
    const sent = commands(recorded)
    expect(sent).toHaveLength(2)
    expect(sent[1].headers['Idempotency-Key']).toBe(sent[0].headers['Idempotency-Key'])
  })

  it('returns a first-approved claim to draft with a reason and the expected version', async () => {
    const user = userEvent.setup()
    const recorded = install(FINANCE_CAPABILITY.expenseClaimsOwn, (url, init) => {
      if (isList(url, init)) return json({ claims: [summary({ status: 'FirstApproved' })] })
      if (isChoices(url, init)) return json(choices(false))
      if (isDetail(url, init)) return json(claim({ status: 'FirstApproved', submittedAtUtc: '2026-12-19T10:00:00+00:00' }))
      if (isAction('return-to-draft')(url, init)) return json(result({ status: 'Draft' }))
      return undefined
    })
    renderAt(FINANCE_ROUTE.expenseClaimsOwn)
    await user.click(await screen.findByRole('button', { name: `SENT-1: ${T.open}` }))
    await user.click(await screen.findByRole('radio', { name: T.returnToDraft }))
    expect(screen.getByText(T.returnToDraftNote)).toBeTruthy()
    await user.type(screen.getByLabelText(T.returnToDraftReasonLabel), 'SENTETIK matris değişti')
    await user.click(screen.getByRole('button', { name: T.returnToDraft }))
    await screen.findByText(T.returnedToDraft)
    const sent = commands(recorded).find((request) => request.url.endsWith('/return-to-draft'))
    expect(sent?.body).toEqual({ claimId: CLAIM, expectedVersion: '1', reason: 'SENTETIK matris değişti' })
  })

  it('re-reads the claim after a stale refusal', async () => {
    const user = userEvent.setup()
    let details = 0
    install(FINANCE_CAPABILITY.expenseClaimsOwn, (url, init) => {
      if (isList(url, init)) return json({ claims: [summary()] })
      if (isChoices(url, init)) return json(choices(false))
      if (isDetail(url, init)) {
        details += 1
        return json(claim())
      }
      if (isSave(url, init)) return json({ outcome: 'VersionConflict', resource: null, code: null }, 409)
      return undefined
    })
    renderAt(FINANCE_ROUTE.expenseClaimsOwn)
    await user.click(await screen.findByRole('button', { name: `SENT-1: ${T.open}` }))
    await user.click(await screen.findByRole('button', { name: T.save }))
    expect(await screen.findByText(expenseClaimRefusalText(409, null))).toBeTruthy()
    await waitFor(() => expect(details).toBe(2))
  })
})
