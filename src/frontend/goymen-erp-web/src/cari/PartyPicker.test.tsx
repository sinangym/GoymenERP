/**
 * The shared Cari account search-and-choose box: the server's search (`q`), the active company only, a chosen account
 * reported with its name, distinct failure states and the auth boundary. Component evidence only (SENTETIK).
 */

import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { useState } from 'react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { PartyPicker, type PartyPickerChoice, type PartyPickerSelection } from './PartyPicker'
import { PARTY_PICKER_TEXT as T } from './partyPickerText'

const COMPANY = 'aaaaaaaa-0000-4000-8000-000000000001'
const PARTY = 'cccccccc-0000-4000-8000-000000000003'
const ACCOUNT = 'dddddddd-0000-4000-8000-000000000004'
const PARTY_2 = 'eeeeeeee-0000-4000-8000-000000000005'
const ACCOUNT_2 = 'ffffffff-0000-4000-8000-000000000006'

const boundary = vi.hoisted(() => ({ capture: vi.fn(() => ({ token: 1 })), report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => boundary }))
vi.mock('../shell/shellContext', async (original) => ({
  ...await original<typeof import('../shell/shellContext')>(),
  useShellState: () => ({ activeContext: { userId: 'u', scopeMode: 'single', companyId: COMPANY }, routeEntryGeneration: 0 }),
}))
vi.mock('../shell/shellState', async (original) => ({
  ...await original<typeof import('../shell/shellState')>(),
  contextKey: () => ['u', 'single', COMPANY, 'g', '0'],
}))

const row = (id: string, account: string, code: string, legalName: string, extra: Record<string, unknown> = {}) => ({
  id, code, kind: 1, legalName, tradeName: null, isActive: true, version: 1,
  companyAccounts: [{ id: account, companyId: COMPANY, roles: 1, isActive: true, version: 1 }],
  ...extra,
})

function serve(answer: (url: string) => Response) {
  const fetchMock = vi.fn(async (url: string) => answer(url))
  vi.stubGlobal('fetch', fetchMock)
  return fetchMock
}

const page = (items: unknown[], hasMore = false) => new Response(JSON.stringify({
  items, nextCursor: hasMore ? 'next' : null, hasMore, totalCount: null, countScope: null,
}), { status: 200, headers: { 'Content-Type': 'application/json' } })

function Harness({ initial = null, knownLabel, onChange }: {
  readonly initial?: PartyPickerSelection | null
  readonly knownLabel?: string
  readonly onChange?: (choice: PartyPickerChoice | null) => void
}) {
  const [value, setValue] = useState<PartyPickerSelection | null>(initial)
  return <PartyPicker companyId={COMPANY} value={value} knownLabel={knownLabel} testId="picker"
    onChange={(choice) => { setValue(choice); onChange?.(choice) }} />
}

function renderPicker(node: React.ReactNode) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
  return render(<QueryClientProvider client={client}>{node}</QueryClientProvider>)
}

beforeEach(() => {
  boundary.report.mockClear()
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

describe('PartyPicker', () => {
  it('asks the active company for active accounts, searches on the server and reports the chosen account', async () => {
    const user = userEvent.setup()
    const fetchMock = serve((url) => url.includes('q=Ikinci')
      ? page([row(PARTY_2, ACCOUNT_2, 'C-200', 'SENTETIK Ikinci', { tradeName: 'Iki' })])
      : page([row(PARTY, ACCOUNT, 'C-100', 'SENTETIK Alici')]))
    const onChange = vi.fn()
    renderPicker(<Harness onChange={onChange} />)

    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(1))
    const [firstUrl, firstInit] = fetchMock.mock.calls[0] as unknown as [string, RequestInit]
    expect((firstInit.headers as Record<string, string>)['X-Company-Id']).toBe(COMPANY)
    expect(firstUrl).toContain('partyState=active')
    expect(firstUrl).toContain('accountState=active')
    expect(firstUrl).not.toContain('q=')

    const box = screen.getByRole('combobox', { name: T.label })
    await user.type(box, 'Ikinci{Enter}')
    await waitFor(() => expect(fetchMock.mock.calls.some((call) => String(call[0]).includes('q=Ikinci'))).toBe(true))
    await user.click(await screen.findByRole('option', { name: 'C-200 - SENTETIK Ikinci (Iki)' }))

    expect(onChange).toHaveBeenLastCalledWith({ partyId: PARTY_2, companyAccountId: ACCOUNT_2, label: 'C-200 - SENTETIK Ikinci (Iki)' })
    expect((box as HTMLInputElement).value).toBe('C-200 - SENTETIK Ikinci (Iki)')
    expect(box.getAttribute('data-value')).toBe(`${PARTY_2}|${ACCOUNT_2}`)
  })

  it('offers no passive account', async () => {
    const user = userEvent.setup()
    serve(() => page([
      row(PARTY, ACCOUNT, 'C-100', 'SENTETIK Aktif'),
      row(PARTY_2, ACCOUNT_2, 'C-200', 'SENTETIK Pasif', {
        companyAccounts: [{ id: ACCOUNT_2, companyId: COMPANY, roles: 1, isActive: false, version: 1 }],
      }),
    ]))
    renderPicker(<Harness />)
    await user.click(screen.getByRole('combobox', { name: T.label }))
    expect(await screen.findByRole('option', { name: 'C-100 - SENTETIK Aktif' })).toBeTruthy()
    expect(screen.queryByRole('option', { name: 'C-200 - SENTETIK Pasif' })).toBeNull()
  })

  it('says when the server has more accounts than one page', async () => {
    serve(() => page([row(PARTY, ACCOUNT, 'C-100', 'SENTETIK Alici')], true))
    renderPicker(<Harness />)
    expect(await screen.findByText(T.more)).toBeTruthy()
  })

  it('names a value set from outside by its known name, or as the kept account when none is known', async () => {
    serve(() => page([]))
    const view = renderPicker(<Harness initial={{ partyId: PARTY, companyAccountId: ACCOUNT }} knownLabel="C-100 - Bilinen" />)
    await waitFor(() => expect((screen.getByRole('combobox') as HTMLInputElement).value).toBe('C-100 - Bilinen'))
    view.unmount()
    renderPicker(<Harness initial={{ partyId: PARTY, companyAccountId: ACCOUNT }} />)
    await waitFor(() => expect((screen.getByRole('combobox') as HTMLInputElement).value).toBe(T.kept))
  })

  it('clears the choice when the text is deleted', async () => {
    const user = userEvent.setup()
    serve(() => page([row(PARTY, ACCOUNT, 'C-100', 'SENTETIK Alici')]))
    const onChange = vi.fn()
    renderPicker(<Harness initial={{ partyId: PARTY, companyAccountId: ACCOUNT }} onChange={onChange} />)
    const box = screen.getByRole('combobox') as HTMLInputElement
    await waitFor(() => expect(box.value).toBe('C-100 - SENTETIK Alici'))
    await user.clear(box)
    await user.tab()
    expect(onChange).toHaveBeenLastCalledWith(null)
  })

  it.each([
    [401, true, false],
    [403, true, false],
    [503, false, true],
  ])('shows a distinct state for a list answered %i', async (status, reported, retry) => {
    const fetchMock = serve(() => new Response(JSON.stringify({}), { status }))
    renderPicker(<Harness />)
    await waitFor(() => expect(document.querySelector('[data-state]')).not.toBeNull())
    expect(boundary.report).toHaveBeenCalledTimes(reported ? 1 : 0)
    const button = screen.queryByRole('button', { name: /tekrar/i })
    expect(button !== null).toBe(retry)
    if (button !== null) {
      await userEvent.setup().click(button)
      await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(2))
    }
  })

  it('treats a body that does not match the contract as an unexpected answer', async () => {
    serve(() => new Response(JSON.stringify({ items: 'x' }), { status: 200, headers: { 'Content-Type': 'application/json' } }))
    renderPicker(<Harness />)
    expect(await screen.findByText(/Beklenmeyen yanıt/)).toBeTruthy()
  })
})
