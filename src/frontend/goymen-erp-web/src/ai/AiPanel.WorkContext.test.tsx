import { act, cleanup, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient } from '@tanstack/react-query'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { ShellProvider } from '../shell/ShellProvider'
import { AppShell } from '../shell/AppShell'
import { workRoutes } from '../work/workRoutes'
import { COMPANY_A, IDENTITY, installFetch, json, problem } from '../settings/testHarness'
import { AI_PANEL_CAPABILITY } from './aiCapabilities'
import { AI_TEXT } from './aiText'

const itemId = 'cccccccc-0000-4000-8000-0000000000f1'
const kind = 'finance.cash-account.v1'
const capability = 'finance.cash-account.work-decision'
const ownerPath = `/work/decisions/${kind}/${itemId}`
const route = `/onaylarim/${kind}/${itemId}`
const preview = { companyId: COMPANY_A, kind, itemId, documentLabel: 'SENTETIK kasa', sourceVersion: '9007199254740993',
  pending: true, approvalReasonRequired: false, references: [], rules: [] }
const ready = { availability: 'ready', panelAvailable: true,
  tools: [{ toolId: 'work.approval-evidence.v1', version: '1', ownerModule: 'Work', dataClass: 'Confidential' },
    { toolId: 'test.broad-summary.v1', version: '1', ownerModule: 'test', dataClass: 'Internal' }] }
const cannotAnswer = { outcome: 'cannot_answer', toolResults: [], answer: null }
function mount(client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0, staleTime: 0 } } })) {
  const router = createMemoryRouter([{ path: '/', element: <AppShell/>, children: workRoutes }], { initialEntries: [route] })
  render(<ShellProvider queryClient={client}><RouterProvider router={router}/></ShellProvider>)
  return { client, router }
}
async function openPanel() {
  await userEvent.click(await screen.findByRole('button', { name: AI_TEXT.toggle }))
  return screen.getByRole('complementary', { name: AI_TEXT.panelLabel })
}
afterEach(() => { cleanup(); vi.unstubAllGlobals(); vi.restoreAllMocks(); sessionStorage.clear(); Object.assign(IDENTITY, { authenticationSessionBinding: null }) })

describe('B1 global Work native preview handoff', () => {
  it('sends only the actual preview owner identity and exact version through the existing common Ask', async () => {
    const calls = installFetch({ capabilities: [capability, AI_PANEL_CAPABILITY], respond: (url) => {
      if (url.includes(ownerPath)) return json(preview)
      if (url.endsWith('/ai/capabilities')) return json(ready)
      if (url.endsWith('/ai/ask')) return json(cannotAnswer)
      return undefined
    } })
    mount()
    await screen.findByText(preview.documentLabel, { exact: false })
    const panel = await openPanel()
    await userEvent.type(await within(panel).findByRole('textbox', { name: AI_TEXT.questionLabel }), 'Bu onay neden bekliyor?')
    expect(within(panel).queryByLabelText(AI_TEXT.toolLabel)).toBeNull()
    expect(within(panel).queryByLabelText(AI_TEXT.argumentsLabel)).toBeNull()
    await userEvent.click(within(panel).getByRole('button', { name: AI_TEXT.submit }))
    await within(panel).findByText(AI_TEXT.cannotAnswer)
    const requests = calls.filter(call => call.url.endsWith('/ai/ask'))
    expect(requests).toHaveLength(1)
    expect(requests[0]!.headers['X-Company-Id']).toBe(COMPANY_A)
    expect(requests[0]!.body).toEqual({ question: 'Bu onay neden bekliyor?', openRecordContext: {
      targetKind: 'work.approval', targetId: itemId, workApproval: { kind, expectedOwnerVersion: preview.sourceVersion },
    } })
  })
  it('blocks broad ERP fallback without native owner access while retaining explicit general mode', async () => {
    const calls = installFetch({ capabilities: [AI_PANEL_CAPABILITY], respond: url => url.endsWith('/ai/capabilities') ? json(ready) : undefined })
    mount()
    const panel = await openPanel()
    await within(panel).findByText(AI_TEXT.recordContextUnavailable)
    expect(within(panel).queryByRole('textbox')).toBeNull()
    expect(calls.some(call => call.url.includes(ownerPath))).toBe(false)
    await userEvent.click(within(panel).getByRole('button', { name: AI_TEXT.generalMode }))
    expect(await within(panel).findByRole('textbox', { name: AI_TEXT.questionLabel })).toBeTruthy()
    await userEvent.click(within(panel).getByRole('button', { name: AI_TEXT.erpMode }))
    await within(panel).findByText(AI_TEXT.recordContextUnavailable)
    expect(calls.some(call => call.url.endsWith('/ai/ask'))).toBe(false)
  })
  it('withdraws the current context during owner refresh and never releases a late answer after proof loss', async () => {
    let ownerReads = 0
    let resolveOwner: (response: Response) => void = () => {}
    let resolveAnswer: (response: Response) => void = () => {}
    const calls = installFetch({ capabilities: [capability, AI_PANEL_CAPABILITY], respond: url => {
      if (url.includes(ownerPath)) return ++ownerReads === 1 ? json(preview) : new Promise<Response>(resolve => { resolveOwner = resolve })
      if (url.endsWith('/ai/capabilities')) return json(ready)
      if (url.endsWith('/ai/ask')) return new Promise<Response>(resolve => { resolveAnswer = resolve })
      return undefined
    } })
    const { client } = mount()
    await screen.findByText(preview.documentLabel, { exact: false })
    const panel = await openPanel()
    await userEvent.type(await within(panel).findByRole('textbox', { name: AI_TEXT.questionLabel }), 'Eski bağlam')
    await userEvent.click(within(panel).getByRole('button', { name: AI_TEXT.submit }))
    await waitFor(() => expect(calls.filter(call => call.url.endsWith('/ai/ask'))).toHaveLength(1))
    await act(async () => { void client.invalidateQueries({ predicate: query => query.queryKey.includes('work-decision') }) })
    await within(panel).findByText(AI_TEXT.recordContextUnavailable)
    await act(async () => { resolveAnswer(json(cannotAnswer)); resolveOwner(problem(404)) })
    await within(panel).findByText(AI_TEXT.recordContextUnavailable)
    expect(within(panel).queryByText(AI_TEXT.cannotAnswer)).toBeNull()
    expect(within(panel).queryByRole('textbox')).toBeNull()
    expect(calls.filter(call => call.url.endsWith('/ai/ask'))).toHaveLength(1)
  })
})
