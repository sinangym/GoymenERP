/** Synthetic component sources. These do not claim endpoint, SQL, grant or browser acceptance. */
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { cleanup, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { contextKey, contextKeyString, initialShellState, type ShellState } from '../../shell/shellState'
import { fetchPostingMarks, fetchProductAccounts, proposeProductAccounts } from './api'
import { fetchAccountPlan } from '../../accounting/accountPlanApi'
import { ACCOUNTING_CAPABILITY } from '../../accounting/capabilities'
import userEvent from '@testing-library/user-event'
import { decodeProductAccounts } from './contract'
import { FAMILY, PRODUCT, SERVER_ENDED, SERVER_RULE } from './testFixtures'
import { ACCOUNTS_READ_CAPABILITY, ProductAccountsTab } from './ProductAccountsTab'
import { ACCOUNTS_TEXT as T, refusalText, waitingText } from './text'

const COMPANY = '55555555-0000-4000-8000-000000000001'
const security = vi.hoisted(() => ({ capture: vi.fn(() => ({ actorId: 'synthetic-actor' })), report: vi.fn() }))
let currentShell: ShellState
vi.mock('../../shell/shellContext', () => ({ useShellState: () => currentShell }))
vi.mock('../../shell/useAuthBoundary', () => ({ useAuthBoundary: () => security }))
vi.mock('./api', () => ({ fetchProductAccounts: vi.fn(), fetchPostingMarks: vi.fn(), proposeProductAccounts: vi.fn() }))
vi.mock('../../accounting/accountPlanApi', () => ({ fetchAccountPlan: vi.fn() }))
const clients: QueryClient[] = []
function shell(capabilities: string[]) {
  currentShell = { ...initialShellState, phase: 'idle', sessionEpoch: 1, committedContextRevision: 1,
    activeContext: { userId: '44444444-0000-4000-8000-000000000009', scopeMode: 'single', companyId: COMPANY, capabilityGeneration: 'g1', capabilities } }
}
function mount() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } }); clients.push(client)
  render(<QueryClientProvider client={client}><ProductAccountsTab companyId={COMPANY} productId={PRODUCT} familyId={FAMILY}
    queryNamespace={contextKeyString(contextKey(currentShell)!)} /></QueryClientProvider>)
}
beforeEach(() => {
  vi.clearAllMocks()
  shell([ACCOUNTS_READ_CAPABILITY])
  vi.mocked(fetchProductAccounts).mockResolvedValue({ type: 'ok-single', data: decodeProductAccounts(SERVER_RULE, PRODUCT)! })
})
afterEach(() => { cleanup(); clients.splice(0).forEach((client) => client.clear()) })

describe('Z-01 Hesaplar tab', () => {
  it('shows each role with its account or why it waits, sends the card family, and names a not-applicable role', async () => {
    mount()
    expect(await screen.findAllByText('150.02', { selector: 'td' })).toHaveLength(2) // the role row and its rule row
    expect(screen.getAllByText(`${T.undefinedAccount} — ${waitingText('accounting_product_account_rule_missing')}`)).toHaveLength(2)
    expect(screen.getByText(`${T.undefinedAccount} — ${waitingText('accounting_product_account_role_not_applicable')}`)).toBeTruthy()
    expect(screen.getAllByText(T.statusApproved)).toHaveLength(2)
    expect(screen.getByText(T.writesPending)).toBeTruthy()
    expect(screen.queryByRole('button')).toBeNull()
    expect(fetchProductAccounts).toHaveBeenCalledWith(COMPANY, PRODUCT, FAMILY, expect.anything())
  })

  it('shows a superseded rule as replaced, not as rejected', async () => {
    vi.mocked(fetchProductAccounts).mockResolvedValue({ type: 'ok-single', data: decodeProductAccounts(SERVER_ENDED, PRODUCT)! })
    mount()
    expect(await screen.findByText(T.statusSuperseded)).toBeTruthy()
    expect(screen.queryByText(T.statusRejected)).toBeNull()
    expect(screen.getByText(T.effectEnded)).toBeTruthy()
  })

  it('stays out of the card without the mapping read capability and sends no request', () => {
    shell([])
    mount()
    expect(screen.queryByText(T.heading)).toBeNull()
    expect(fetchProductAccounts).not.toHaveBeenCalled()
  })

  it('proposes one line with a picked posting account and re-sends an unknown outcome with the same key', async () => {
    shell([ACCOUNTS_READ_CAPABILITY, ACCOUNTING_CAPABILITY.postingMappingsPrepare, ACCOUNTING_CAPABILITY.accountPlan])
    vi.mocked(fetchAccountPlan).mockResolvedValue({ type: 'ok-single', data: { source: { packageId: 'p', catalogVersion: 1, accountPlanSourceVersion: 'v',
      accountsSourceSha256: 'a'.repeat(64), activatedAtUtc: null, accountCount: 3 },
      accounts: [{ accountId: '22222222-0000-4000-8000-000000000150', code: '150', name: 'Ana' },
        { accountId: '22222222-0000-4000-8000-000000000001', code: '150.01', name: 'SENTETIK Hammadde' },
        { accountId: '22222222-0000-4000-8000-000000000153', code: '153.01', name: 'Ticari' }] } })
    vi.mocked(fetchPostingMarks).mockResolvedValue([])
    vi.mocked(proposeProductAccounts).mockResolvedValueOnce({ type: 'unknown' })
      .mockResolvedValueOnce({ type: 'refused', status: 422, code: 'accounting_product_account_wrong_class', field: 'lines[0].accountId' })
    mount()
    await screen.findByText(T.proposeHeading)
    const picker = await screen.findByLabelText(T.accountPick)
    expect([...(picker as HTMLSelectElement).options].map((option) => option.textContent)).toEqual(['—', `150.01 · SENTETIK Hammadde (${T.notVerified})`])
    await userEvent.selectOptions(picker, '22222222-0000-4000-8000-000000000001')
    await userEvent.type(screen.getByLabelText(T.reason), 'SENTETIK')
    await userEvent.click(screen.getByRole('button', { name: T.send }))
    const [company, product, reason, lines, key] = vi.mocked(proposeProductAccounts).mock.calls[0]
    expect([company, product, reason, lines]).toEqual([COMPANY, PRODUCT, 'SENTETIK',
      [{ productId: PRODUCT, role: '150', effect: 'Account', validFrom: '2027-03-01', accountId: '22222222-0000-4000-8000-000000000001' }]])
    expect(await screen.findByText(T.unknownSend)).toBeTruthy()
    // While the answer is unclear the fields are frozen: the same body goes again under the same key.
    expect((screen.getByLabelText(T.reason) as HTMLInputElement).disabled).toBe(true)
    expect((screen.getByLabelText(T.accountPick) as HTMLSelectElement).disabled).toBe(true)
    await userEvent.click(screen.getByRole('button', { name: T.retry }))
    expect(vi.mocked(proposeProductAccounts).mock.calls[1][4]).toBe(key)
    expect(await screen.findByText(refusalText('accounting_product_account_wrong_class'))).toBeTruthy()
  })

  it('offers no proposal without the prepare capability', async () => {
    mount()
    await screen.findAllByText('150.02', { selector: 'td' })
    expect(screen.queryByText(T.proposeHeading)).toBeNull()
  })

  it('keeps the form and its message on screen while the card is read again after a proposal', async () => {
    shell([ACCOUNTS_READ_CAPABILITY, ACCOUNTING_CAPABILITY.postingMappingsPrepare])
    let release: (() => void) | null = null
    vi.mocked(fetchProductAccounts).mockResolvedValueOnce({ type: 'ok-single', data: decodeProductAccounts(SERVER_RULE, PRODUCT)! })
      .mockImplementationOnce(() => new Promise((resolve) => { release = () => resolve({ type: 'ok-single', data: decodeProductAccounts(SERVER_RULE, PRODUCT)! }) }))
    vi.mocked(proposeProductAccounts).mockResolvedValue({ type: 'applied', rules: [], replayed: false })
    mount()
    await userEvent.selectOptions(await screen.findByLabelText(T.effect), 'NotApplicable')
    await userEvent.type(screen.getByLabelText(T.reason), 'SENTETIK')
    await userEvent.click(screen.getByRole('button', { name: T.send }))
    expect(await screen.findByText(T.sent)).toBeTruthy()
    // The re-read is in flight: the table and the form (with its message) stay.
    expect(screen.getAllByText('150.02', { selector: 'td' })).toHaveLength(2)
    expect(screen.getByText(T.sent)).toBeTruthy()
    release!()
    expect(await screen.findByText(T.sent)).toBeTruthy()
  })

  it('keeps an unclear proposal through a failed re-read of the card and sends it again with the same key', async () => {
    shell([ACCOUNTS_READ_CAPABILITY, ACCOUNTING_CAPABILITY.postingMappingsPrepare])
    vi.mocked(fetchProductAccounts).mockResolvedValueOnce({ type: 'ok-single', data: decodeProductAccounts(SERVER_RULE, PRODUCT)! })
      .mockResolvedValueOnce({ type: 'http', status: 503, body: null })
      .mockResolvedValue({ type: 'ok-single', data: decodeProductAccounts(SERVER_RULE, PRODUCT)! })
    vi.mocked(proposeProductAccounts).mockResolvedValueOnce({ type: 'unknown' }).mockResolvedValueOnce({ type: 'applied', rules: [], replayed: true })
    const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } }); clients.push(client)
    render(<QueryClientProvider client={client}><ProductAccountsTab companyId={COMPANY} productId={PRODUCT} familyId={FAMILY}
      queryNamespace={contextKeyString(contextKey(currentShell)!)} /></QueryClientProvider>)
    await userEvent.selectOptions(await screen.findByLabelText(T.effect), 'NotApplicable')
    await userEvent.type(screen.getByLabelText(T.reason), 'SENTETIK')
    await userEvent.click(screen.getByRole('button', { name: T.send }))
    expect(await screen.findByText(T.unknownSend)).toBeTruthy()
    // The card is read again and that read fails: the form is replaced by a state block.
    await client.refetchQueries()
    await waitFor(() => expect(screen.queryByLabelText(T.reason)).toBeNull())
    await client.refetchQueries()
    // The form comes back with the same values, frozen, offering the same proposal again.
    const reason = await screen.findByLabelText(T.reason) as HTMLInputElement
    expect(reason.disabled).toBe(true)
    expect(reason.value).toBe('SENTETIK')
    await userEvent.click(screen.getByRole('button', { name: T.retry }))
    await waitFor(() => expect(proposeProductAccounts).toHaveBeenCalledTimes(2))
    const [first, second] = vi.mocked(proposeProductAccounts).mock.calls
    expect(second).toEqual(first)
  })
})
