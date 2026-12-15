import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient } from '@tanstack/react-query'
import { RouterProvider, createMemoryRouter } from 'react-router'
import { ShellProvider } from '../shell/ShellProvider'
import { shellRoutes } from '../shell/router'
import { SHELL_CAPABILITY_CONTRACT_VERSION } from '../shell/api'
import { AI_PANEL_CAPABILITY } from './aiCapabilities'
import { AI_TEXT } from './aiText'
import { DIGITAL_TEAM_STATUS_LABEL, DIGITAL_TEAM_TEXT as T } from './digitalTeamText'

const A_ID = 'aaaaaaaa-0000-0000-0000-000000000001'
const USER_A = '11111111-1111-1111-1111-111111111111'
const READY = { availability: 'ready', panelAvailable: true, tools: [] }

function json(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
}

const agent = (over: Record<string, unknown> = {}) => ({
  agentId: 'sales-order-assistant', displayName: 'Satış Sipariş Asistanı', cardVersion: '1',
  responsiblePermission: 'sales.drafts.create', triggers: ['UserMessage'], allowedToolIds: ['sales.order-draft.v1'],
  autonomy: ['Draft'], status: 'agent_off', useNormalForm: true, heldByCurrentUser: true, ...over,
})

function installFetch(agents: () => Response) {
  const fetchMock = vi.fn(async (input: RequestInfo | URL, _init?: RequestInit) => {
    const url = typeof input === 'string' ? input : input.toString()
    if (url.includes('/identity/me')) {
      return json({ userId: USER_A, displayName: 'SENTETIK Kullanıcı', email: 'test@example.com', allowedCompanyIds: [A_ID],
        mustChangePassword: false, localCredentialVersion: null, authenticationSessionBinding: `v1.${'a1'.repeat(32)}` })
    }
    if (url.includes('/organization/companies')) return json([{ id: A_ID, code: 'GDC', legalName: 'SENTETIK A', isPlaceholder: true }])
    if (url.includes('/shell/capabilities')) {
      return json({ contractVersion: SHELL_CAPABILITY_CONTRACT_VERSION, generation: 'gen-a-1', capabilities: [AI_PANEL_CAPABILITY] })
    }
    if (url.endsWith('/ai/capabilities')) return json(READY)
    if (url.endsWith('/ai/agents')) return agents()
    throw new Error(`unexpected fetch: ${url}`)
  })
  vi.stubGlobal('fetch', fetchMock)
  return fetchMock
}

async function openTeam() {
  const router = createMemoryRouter(shellRoutes, { initialEntries: ['/'] })
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } })
  render(<ShellProvider queryClient={queryClient}><RouterProvider router={router} /></ShellProvider>)
  await userEvent.click(await screen.findByRole('button', { name: AI_TEXT.toggle }))
  const panel = screen.getByRole('complementary', { name: AI_TEXT.panelLabel })
  await userEvent.click(await within(panel).findByRole('button', { name: T.tab }))
  return panel
}

beforeEach(() => {
  try { window.localStorage.clear() } catch { /* ignore */ }
  vi.stubGlobal('navigator', { onLine: true })
})
afterEach(() => {
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

describe('AI-D82 Dijital Ekip', () => {
  it('lists only the agents the user holds, with their state (S14 / AI-D87)', async () => {
    const fetchMock = installFetch(() => json({ contractVersion: 'ai-agents.v1', aiOn: true, agents: [
      agent(),
      agent({ agentId: 'purchasing-assistant', displayName: 'Satınalma Asistanı', status: 'security_tests_missing', heldByCurrentUser: false }),
    ] }))
    const panel = await openTeam()
    const list = await within(panel).findByRole('list', { name: T.heading })
    const sales = within(list).getByRole('listitem', { name: 'Satış Sipariş Asistanı' })
    expect(within(sales).getByText(DIGITAL_TEAM_STATUS_LABEL.agent_off)).toBeTruthy()
    expect(within(sales).getByText('sales.drafts.create')).toBeTruthy()
    // An agent the user does not hold is not shown at all.
    expect(within(panel).queryByText('Satınalma Asistanı')).toBeNull()
    expect(within(list).getAllByRole('listitem')).toHaveLength(1)
    expect(within(panel).queryByText(T.aiOff)).toBeNull()
    expect(within(panel).getByText(T.notRecordedYet)).toBeTruthy()
    // Read-only: no control turns an agent on.
    expect(within(sales).queryAllByRole('button')).toHaveLength(0)
    const read = fetchMock.mock.calls.find(([input]) => String(input).endsWith('/ai/agents'))
    expect(read).toBeDefined()
    expect((read![1]!.headers as Record<string, string>)['X-Company-Id']).toBe(A_ID)
  })

  it('says so when no agent is open to the user', async () => {
    installFetch(() => json({ contractVersion: 'ai-agents.v1', aiOn: true, agents: [agent({ heldByCurrentUser: false })] }))
    const panel = await openTeam()
    expect(await within(panel).findByText(T.empty)).toBeTruthy()
    expect(within(panel).queryByRole('listitem')).toBeNull()
  })

  it('says AI is off when it is', async () => {
    installFetch(() => json({ contractVersion: 'ai-agents.v1', aiOn: false, agents: [agent({ status: 'ai_off' })] }))
    const panel = await openTeam()
    expect(await within(panel).findByText(T.aiOff)).toBeTruthy()
  })

  it('a malformed answer shows the malformed state, not cards', async () => {
    installFetch(() => json({ contractVersion: 'ai-agents.v1', aiOn: true, agents: [agent({ autonomy: [] })] }))
    const panel = await openTeam()
    expect(await within(panel).findByText(/Beklenmeyen yanıt/)).toBeTruthy()
    expect(within(panel).getByRole('button', { name: 'Tekrar dene' })).toBeTruthy()
    expect(within(panel).queryByRole('listitem')).toBeNull()
  })

  it('a server error offers a retry and draws no cards', async () => {
    installFetch(() => json({ status: 503 }, 503))
    const panel = await openTeam()
    expect(await within(panel).findByText(/Servis geçici olarak kullanılamıyor/)).toBeTruthy()
    expect(within(panel).getByRole('button', { name: 'Tekrar dene' })).toBeTruthy()
    expect(within(panel).queryByRole('listitem')).toBeNull()
  })
})
