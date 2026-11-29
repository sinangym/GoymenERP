import { afterEach, expect, it, vi } from 'vitest'
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient } from '@tanstack/react-query'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { AppShell } from '../shell/AppShell'
import { CapabilityRoute } from '../shell/CapabilityRoute'
import { ShellProvider } from '../shell/ShellProvider'
import { COMPANY_A, COMPANY_B, IDENTITY, installFetch, json } from '../settings/testHarness'
import { AI_PANEL_CAPABILITY } from '../ai/aiCapabilities'
import { AI_FEEDBACK_TEXT as FEEDBACK } from '../ai/aiFeedbackText'
import { WorkApprovalEvidenceSummary } from './WorkApprovalEvidenceSummary'
import { WORK_APPROVAL_EVIDENCE_TEXT as T } from './workApprovalEvidenceText'

const itemId = 'cccccccc-0000-4000-8000-000000000001', answerId = 'dddddddd-0000-4000-8000-000000000002'
const toolId = 'work.approval-evidence.v1', targetKind = 'work.approval', kind = 'finance.cash-account.v1'
const digest = 'sha256:' + 'a'.repeat(64), text = 'SENTETIK yalnız kaynak kodu açıklaması'
const ready = { availability: 'ready', panelAvailable: true, tools: [{ toolId, version: '1', ownerModule: 'Work', dataClass: 'Confidential' }] }
const content = {
  owner: { companyId: COMPANY_A, module: 'finance', kind, itemId, ownerVersion: '7', pending: true,
    waitingSinceUtc: '2026-11-28T08:00:00Z', awaitingPermission: 'finance.cash-accounts.approve', ruleCodes: ['finance.rule'], referenceRoles: ['party'] },
  durationAvailable: false, duration: null, numericRuleEvidenceIncluded: false, freeTextIncluded: false, recommendationEnabled: false,
}
function reply() {
  const source = { targetKind, targetId: itemId, title: 'Onay kaydının kaynak kanıtı', sourceVersion: digest, asOfUtc: '2026-11-29T08:00:00Z', dataClass: 'Confidential' }
  return { outcome: 'answered', toolResults: [{ toolId, toolVersion: '1', outcome: 'succeeded', contentJson: JSON.stringify(content), source }],
    answer: { text, answerId, modelDeployment: 'SENTETIK-local', policyVersion: 'SENTETIK-policy',
      citations: [{ toolId, toolVersion: '1', targetKind, targetId: itemId, title: source.title, sourceVersion: digest, asOfUtc: source.asOfUtc }] } }
}
function install(answer: () => Response | Promise<Response> = () => json(reply()), ai: unknown = ready) {
  return installFetch({ capabilities: [AI_PANEL_CAPABILITY], respond: (url, init) => {
    if (url.endsWith('/ai/capabilities')) return json(ai)
    if (url.endsWith('/ai/ask') && init?.method === 'POST') return answer()
    if (url.includes(`/ai/answers/${answerId}/feedback`)) return json({ answerId, version: '0', kind: null, reasonCode: null })
    return undefined
  } })
}
function mount(ownerKind: string = kind) {
  const router = createMemoryRouter([{ path: '/', element: <AppShell />, children: [
    { path: 'evidence', element: <CapabilityRoute capability={[AI_PANEL_CAPABILITY]}><WorkApprovalEvidenceSummary companyId={COMPANY_A} kind={ownerKind} itemId={itemId} expectedVersion="7" /></CapabilityRoute> },
    { path: 'next', element: <CapabilityRoute capability={[AI_PANEL_CAPABILITY]}><WorkApprovalEvidenceSummary companyId={COMPANY_A} kind={kind} itemId={itemId} expectedVersion="8" /></CapabilityRoute> },
  ] }], { initialEntries: ['/evidence'] })
  render(<ShellProvider queryClient={new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0, staleTime: 0 } } })}><RouterProvider router={router} /></ShellProvider>)
  return router
}
afterEach(() => { cleanup(); vi.unstubAllGlobals(); vi.restoreAllMocks(); sessionStorage.clear(); Object.assign(IDENTITY, { authenticationSessionBinding: null }) })

it('accepts the native legal-name approval permission vocabulary without granting access', async () => {
  const legalKind = 'counterparty.legal-name-change.v1'
  const value = reply()
  value.toolResults[0]!.contentJson = JSON.stringify({ ...content, owner: { ...content.owner,
    module: 'counterparty', kind: legalKind, awaitingPermission: 'counterparties.legal_name.approve' } })
  const calls = install(() => json(value)); mount(legalKind)
  fireEvent.click(await screen.findByRole('button', { name: T.request }))
  expect(await screen.findByText(text)).toBeTruthy()
  expect(calls.filter(call => call.url.endsWith('/ai/ask'))[0]!.body).toEqual({ question: T.question,
    openRecordContext: { targetKind, targetId: itemId, workApproval: { kind: legalKind, expectedOwnerVersion: '7' } } })
})

it('binds actual owner kind and lossless version, uses the same gateway answer and real feedback receipt', async () => {
  const calls = install(); mount()
  fireEvent.click(await screen.findByRole('button', { name: T.request }))
  expect(await screen.findByText(text)).toBeTruthy()
  expect(await screen.findByRole('region', { name: FEEDBACK.heading })).toBeTruthy()
  const asks = calls.filter(call => call.url.endsWith('/ai/ask'))
  expect(asks).toHaveLength(1)
  expect(asks[0]!.headers['X-Company-Id']).toBe(COMPANY_A)
  expect(asks[0]!.body).toEqual({ question: T.question, openRecordContext: { targetKind, targetId: itemId, workApproval: { kind, expectedOwnerVersion: '7' } } })
  expect(calls.filter(call => call.method === 'POST')).toHaveLength(1)
})

it.each(['company', 'kind', 'version', 'free-text', 'recommendation', 'numeric-values', 'receipt', 'citation'])('withholds unsupported or mismatched proof: %s', async fault => {
  const value = reply()
  const changed = { ...content, owner: { ...content.owner } }
  if (fault === 'company') changed.owner.companyId = COMPANY_B
  if (fault === 'kind') changed.owner.kind = 'finance.bank-account.v1'
  if (fault === 'version') changed.owner.ownerVersion = '8'
  if (fault === 'free-text') changed.freeTextIncluded = true
  if (fault === 'recommendation') changed.recommendationEnabled = true
  if (fault === 'numeric-values') value.toolResults[0]!.contentJson = JSON.stringify({ ...changed, amount: '100' })
  else value.toolResults[0]!.contentJson = JSON.stringify(changed)
  if (fault === 'receipt') value.answer.answerId = '00000000-0000-0000-0000-000000000000'
  if (fault === 'citation') value.answer.citations[0]!.sourceVersion = 'sha256:' + 'b'.repeat(64)
  const calls = install(() => json(value)); mount()
  fireEvent.click(await screen.findByRole('button', { name: T.request }))
  expect(await screen.findByText(T.stale)).toBeTruthy()
  expect(screen.queryByText(text)).toBeNull()
  expect(calls.some(call => call.url.includes('/ai/answers/'))).toBe(false)
})

it('does not let a late answer for the old owner version appear on the refreshed record', async () => {
  let release!: (response: Response) => void
  install(() => new Promise(resolve => { release = resolve }))
  const router = mount()
  fireEvent.click(await screen.findByRole('button', { name: T.request }))
  await waitFor(() => expect(typeof release).toBe('function'))
  await act(async () => { await router.navigate('/next'); release(json(reply())) })
  await screen.findByRole('button', { name: T.request })
  expect(screen.queryByText(text)).toBeNull()
  expect(screen.queryByRole('button', { name: T.pending })).toBeNull()
})

it('keeps the native decision independent when the AI tool is not activated', async () => {
  const calls = install(undefined, { availability: 'disabled', panelAvailable: false, tools: [] }); mount()
  expect(await screen.findByText(T.unavailable)).toBeTruthy()
  expect(calls.some(call => call.url.endsWith('/ai/ask'))).toBe(false)
})
