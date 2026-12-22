import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { RouterProvider, createMemoryRouter } from 'react-router'
import { CariResponsiblePanel } from './CariResponsiblePanel'
import { RESPONSIBLE_TEXT as T, decodeAccountResponsible, decodeResponsibleCandidates } from './accountResponsible'
import { ShellDispatchContext } from '../shell/shellContext'
import {
  COUNTERPARTY_CONTRACT_HEADER,
  COUNTERPARTY_CONTRACT_VERSION,
  beginContractRead,
  recordContractRead,
  resetContractReadiness,
} from './clientContract'

const authBoundary = vi.hoisted(() => {
  const snapshot = { actorId: 'actor-a', namespace: 'ns-test' }
  return { snapshot, capture: vi.fn(() => snapshot), report: vi.fn() }
})

vi.mock('../shell/useAuthBoundary', () => ({
  useAuthBoundary: () => ({ capture: authBoundary.capture, report: authBoundary.report }),
}))

const PARTY = '11111111-1111-1111-1111-111111111111'
const COMPANY = 'aaaaaaaa-0000-0000-0000-000000000001'
const ACCOUNT = '44444444-4444-4444-4444-444444444444'
const AYSE = '55555555-5555-4555-8555-555555555555'
const MERT = '66666666-6666-4666-8666-666666666666'
const CONTRACT = { origin: '/api/v1', namespace: 'ns-test' }

interface Call {
  readonly method: string
  readonly url: string
  readonly headers: Record<string, string>
  readonly body: unknown
}

const ack = { [COUNTERPARTY_CONTRACT_HEADER]: COUNTERPARTY_CONTRACT_VERSION }
const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...ack } })
const noContent = () => new Response(null, { status: 204, headers: ack })

const person = (userId: string, displayName: string | null, isActiveInCompany: boolean | null) => ({
  userId,
  displayName,
  isActiveInCompany,
})
const candidates = (hasMore = false) => ({
  items: [
    { userId: AYSE, displayName: 'SENTETİK Ayşe' },
    { userId: MERT, displayName: 'SENTETİK Mert' },
  ],
  hasMore,
})
const account = (over: Record<string, unknown> = {}) => ({
  partyId: PARTY,
  accountId: ACCOUNT,
  companyId: COMPANY,
  version: '1',
  accountIsActive: true,
  responsible: null,
  viewer: { canAssign: true },
  ...over,
})

function install(handler: (call: Call) => Response | Promise<Response>) {
  const calls: Call[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const call: Call = {
        method: init?.method ?? 'GET',
        url: typeof input === 'string' ? input : input.toString(),
        headers: (init?.headers as Record<string, string> | undefined) ?? {},
        body: typeof init?.body === 'string' ? JSON.parse(init.body) : null,
      }
      calls.push(call)
      return handler(call)
    }),
  )
  return calls
}

function renderPanel() {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } })
  const router = createMemoryRouter(
    [
      {
        path: '*',
        element: (
          <CariResponsiblePanel
            partyId={PARTY}
            companyId={COMPANY}
            namespace="ns-test"
            contractContext={CONTRACT}
          />
        ),
      },
    ],
    { initialEntries: [`/cari/${PARTY}`] },
  )
  render(
    <QueryClientProvider client={queryClient}>
      <ShellDispatchContext.Provider value={() => undefined}>
        <RouterProvider router={router} />
      </ShellDispatchContext.Provider>
    </QueryClientProvider>,
  )
}

const puts = (calls: readonly Call[]) => calls.filter((call) => call.method === 'PUT')
const isCandidates = (call: Call) => call.url.includes('/responsible-candidates')

beforeEach(() => {
  authBoundary.report.mockClear()
  vi.stubGlobal('navigator', { onLine: true })
  resetContractReadiness()
  beginContractRead(CONTRACT)
  recordContractRead(CONTRACT, { status: 200, bodyValidated: true, ack: COUNTERPARTY_CONTRACT_VERSION })
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
  resetContractReadiness()
})

describe('AG-046 responsible person on the Cari card', () => {
  it('assigns a person with the account version and one key, then shows what the server re-read', async () => {
    let assigned: string | null = null
    const calls = install((call) => {
      if (isCandidates(call)) return json(candidates())
      if (call.method === 'PUT') {
        assigned = (call.body as { responsibleUserId: string }).responsibleUserId
        return noContent()
      }
      return json(
        assigned === null ? account() : account({ version: '2', responsible: person(assigned, 'SENTETİK Mert', true) }),
      )
    })
    renderPanel()
    expect(await screen.findByText(T.none)).toBeTruthy()
    await userEvent.selectOptions(await screen.findByLabelText(T.selectLabel), MERT)
    await userEvent.click(screen.getByRole('button', { name: T.save }))

    expect(await screen.findByText(T.assigned)).toBeTruthy()
    await waitFor(() => expect(document.querySelector(`[data-responsible="${MERT}"]`)).not.toBeNull())
    expect(puts(calls)).toHaveLength(1)
    expect(puts(calls)[0].body).toEqual({ expectedVersion: '1', responsibleUserId: MERT })
    expect(puts(calls)[0].headers['Idempotency-Key']).toBeTruthy()
  })

  it('clears with an explicit null and marks a passive person, who is never offered to others', async () => {
    const calls = install((call) => {
      if (isCandidates(call)) return json({ items: [{ userId: AYSE, displayName: 'SENTETİK Ayşe' }], hasMore: false })
      if (call.method === 'PUT') return noContent()
      return json(account({ version: '4', responsible: person(MERT, 'SENTETİK Mert', false) }))
    })
    renderPanel()
    expect((await screen.findAllByText('SENTETİK Mert (pasif)')).length).toBeGreaterThan(0)
    await userEvent.selectOptions(await screen.findByLabelText(T.selectLabel), '')
    await userEvent.click(screen.getByRole('button', { name: T.save }))
    expect(await screen.findByText(T.cleared)).toBeTruthy()
    expect(puts(calls)[0].body).toEqual({ expectedVersion: '4', responsibleUserId: null })
  })

  it('searches on the server and says when more people match', async () => {
    const calls = install((call) => (isCandidates(call) ? json(candidates(true)) : json(account())))
    renderPanel()
    expect(await screen.findByText(T.hasMore)).toBeTruthy()
    await userEvent.type(screen.getByLabelText(T.searchLabel), 'Ayşe{Enter}')
    await waitFor(() => expect(calls.some((call) => call.url.endsWith(`?q=${encodeURIComponent('Ayşe')}`))).toBe(true))
    expect(puts(calls)).toHaveLength(0)
  })

  it('without the assign grant shows the person only and never reads the people list', async () => {
    const calls = install(() =>
      json(account({ viewer: { canAssign: false }, responsible: person(AYSE, 'SENTETİK Ayşe', true) })),
    )
    renderPanel()
    expect(await screen.findByText('SENTETİK Ayşe')).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.save })).toBeNull()
    expect(calls.some(isCandidates)).toBe(false)
  })

  it('says the name could not be read instead of showing the person as active or missing', async () => {
    install(() => json(account({ viewer: { canAssign: false }, responsible: person(AYSE, null, null) })))
    renderPanel()
    expect(await screen.findByText(T.nameUnavailable)).toBeTruthy()
    expect(screen.queryByText(T.none)).toBeNull()
  })

  it('names the refusal of a person who is no longer active in the company', async () => {
    install((call) => {
      if (isCandidates(call)) return json(candidates())
      return call.method === 'PUT' ? json({ status: 422, code: 'responsible_user_not_eligible' }, 422) : json(account())
    })
    renderPanel()
    await userEvent.selectOptions(await screen.findByLabelText(T.selectLabel), AYSE)
    await userEvent.click(screen.getByRole('button', { name: T.save }))
    expect(await screen.findByText(/etkin kullanıcısı değil/)).toBeTruthy()
  })

  it('refuses a 403 read and an answer for another company or with a half-known person', async () => {
    install(() => json({ status: 403 }, 403))
    renderPanel()
    expect(await screen.findByText(T.forbidden)).toBeTruthy()

    const expected = { partyId: PARTY, companyId: COMPANY }
    expect(decodeAccountResponsible(account(), expected)).not.toBeNull()
    expect(decodeAccountResponsible(account({ companyId: ACCOUNT }), expected)).toBeNull()
    expect(decodeAccountResponsible(account({ responsible: person(AYSE, 'X', null) }), expected)).toBeNull()
    expect(decodeResponsibleCandidates({ items: [{ userId: AYSE, displayName: '' }], hasMore: false })).toBeNull()
  })
})
