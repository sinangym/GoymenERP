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
import { DIGITAL_TEAM_STATUS_LABEL, DIGITAL_TEAM_TEXT as T, DIGITAL_TEAM_TRIGGER_LABEL } from './digitalTeamText'
import { DIGITAL_TEAM_PAGE_SIZE } from './digitalTeamPaging'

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
    expect(within(panel).queryByRole('navigation', { name: T.pagerLabel })).toBeNull()
  })

  it('says AI is off when it is', async () => {
    installFetch(() => json({ contractVersion: 'ai-agents.v1', aiOn: false, agents: [agent({ status: 'ai_off' })] }))
    const panel = await openTeam()
    expect(await within(panel).findByText(T.aiOff)).toBeTruthy()
    const desk = within(panel).getByRole('listitem', { name: 'Satış Sipariş Asistanı' })
    expect(within(desk).getByText(DIGITAL_TEAM_STATUS_LABEL.ai_off)).toBeTruthy()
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

  describe('office view (15 Dec 2026)', () => {
    const desks = (count: number, over: (index: number) => Record<string, unknown> = () => ({})) =>
      Array.from({ length: count }, (_, index) => agent({
        agentId: `agent-${String(index + 1).padStart(2, '0')}`, displayName: `SENTETIK Ajan ${index + 1}`, ...over(index),
      }))
    const team = (agents: unknown[]) => () => json({ contractVersion: 'ai-agents.v1', aiOn: true, agents })

    it('shows one page and no pager when the held agents fit on a page', async () => {
      installFetch(team(desks(DIGITAL_TEAM_PAGE_SIZE)))
      const panel = await openTeam()
      const floor = await within(panel).findByRole('list', { name: T.heading })
      expect(within(floor).getAllByRole('listitem')).toHaveLength(DIGITAL_TEAM_PAGE_SIZE)
      expect(within(panel).queryByRole('navigation', { name: T.pagerLabel })).toBeNull()
      expect(within(panel).queryByText(T.pageStatus(1, 1))).toBeNull()
    })

    it('pages the desks with Önceki / Sonraki, disabled at the ends', async () => {
      const total = DIGITAL_TEAM_PAGE_SIZE * 2 + 2
      installFetch(team(desks(total)))
      const panel = await openTeam()
      const floor = await within(panel).findByRole('list', { name: T.heading })
      const pager = within(panel).getByRole('navigation', { name: T.pagerLabel })
      const previous = within(pager).getByRole('button', { name: T.previousPage }) as HTMLButtonElement
      const next = within(pager).getByRole('button', { name: T.nextPage }) as HTMLButtonElement
      expect(within(pager).getByText(T.pageStatus(1, 3))).toBeTruthy()
      expect(previous.disabled).toBe(true)
      expect(next.disabled).toBe(false)
      expect(within(floor).getAllByRole('listitem')).toHaveLength(DIGITAL_TEAM_PAGE_SIZE)
      expect(within(floor).getByRole('listitem', { name: 'SENTETIK Ajan 1' })).toBeTruthy()

      await userEvent.click(next)
      expect(within(pager).getByText(T.pageStatus(2, 3))).toBeTruthy()
      expect(within(floor).queryByRole('listitem', { name: 'SENTETIK Ajan 1' })).toBeNull()
      expect(within(floor).getByRole('listitem', { name: `SENTETIK Ajan ${DIGITAL_TEAM_PAGE_SIZE + 1}` })).toBeTruthy()
      expect(previous.disabled).toBe(false)

      await userEvent.click(next)
      expect(within(pager).getByText(T.pageStatus(3, 3))).toBeTruthy()
      expect(within(floor).getAllByRole('listitem')).toHaveLength(2)
      expect(next.disabled).toBe(true)

      await userEvent.click(previous)
      await userEvent.click(previous)
      expect(within(pager).getByText(T.pageStatus(1, 3))).toBeTruthy()
      expect(previous.disabled).toBe(true)
      expect(within(pager).getByText(T.pageStatus(1, 3)).getAttribute('aria-live')).toBe('polite')
    })

    it('filters by heldByCurrentUser before paging', async () => {
      // Twelve agents, half of them not held: the six held ones fit on one page and the others never appear.
      installFetch(team(desks(DIGITAL_TEAM_PAGE_SIZE * 2, (index) => ({ heldByCurrentUser: index % 2 === 0 }))))
      const panel = await openTeam()
      const floor = await within(panel).findByRole('list', { name: T.heading })
      expect(within(floor).getAllByRole('listitem')).toHaveLength(DIGITAL_TEAM_PAGE_SIZE)
      expect(within(panel).queryByRole('navigation', { name: T.pagerLabel })).toBeNull()
      expect(within(floor).getByRole('listitem', { name: 'SENTETIK Ajan 1' })).toBeTruthy()
      expect(within(floor).queryByRole('listitem', { name: 'SENTETIK Ajan 2' })).toBeNull()
    })

    it('every desk carries its own status lamp label, permission and details', async () => {
      // With AI on the server sends open / agent_off / security_tests_missing (ai_off is covered by the AI-off test).
      const statuses = ['open', 'agent_off', 'security_tests_missing'] as const
      installFetch(team(desks(statuses.length, (index) => ({ status: statuses[index], useNormalForm: statuses[index] !== 'open' }))))
      const panel = await openTeam()
      const floor = await within(panel).findByRole('list', { name: T.heading })
      statuses.forEach((status, index) => {
        const desk = within(floor).getByRole('listitem', { name: `SENTETIK Ajan ${index + 1}` })
        expect(desk.getAttribute('data-agent-status')).toBe(status)
        expect(within(desk).getByText(DIGITAL_TEAM_STATUS_LABEL[status])).toBeTruthy()
        expect(within(desk).getByText('sales.drafts.create')).toBeTruthy()
        const details = desk.querySelector('details')
        expect(details).not.toBeNull()
        expect(within(details!).getByText(T.details)).toBeTruthy()
        expect(within(details!).getByText(DIGITAL_TEAM_TRIGGER_LABEL.UserMessage)).toBeTruthy()
        expect(within(details!).getByText('sales.order-draft.v1')).toBeTruthy()
        // Read-only: no control on a desk.
        expect(within(desk).queryAllByRole('button')).toHaveLength(0)
      })
    })
  })
})
