import { useState } from 'react'
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { afterEach, expect, it, vi } from 'vitest'
import { CriticalRoleRequestPreparationPanel } from './CriticalRoleRequestPreparationPanel'
import { AssignmentForm } from './AccessGrantPanel'
import { decodeCriticalRequestHandoff, type CriticalRequestHandoff } from './criticalRoleRequestPreparation'
import { CRITICAL_REQUEST_PREPARATION_TEXT as T, ROLE_ASSIGNMENT_FORM_PREPARATION_TEXT as O, ROLE_CAPABILITY_IMPACT_TEXT as I } from './criticalRoleRequestPreparationText'
import { ACCESS_GRANT_TEXT as G } from './identityText'
const context = vi.hoisted(() => ({ company: '11111111-1111-4111-8111-111111111111', actor: '22222222-2222-4222-8222-222222222222', epoch: 0 }))
vi.mock('../shell/shellContext', () => ({ useShellState: () => ({ phase: 'idle', sessionEpoch: context.epoch, routeEntryGeneration: 1, committedContextRevision: 1, requestFenceGeneration: 1,
  activeContext: { userId: context.actor, companyId: context.company, scopeMode: 'single', capabilityGeneration: 'SYN', capabilities: ['identity.roles.detail', 'identity.roles.manage'] } }) }))
const boundary = vi.hoisted(() => ({ capture: () => 'Synthetic', report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => boundary }))
vi.mock('../shell/useShellOrchestrator', () => ({ useCompanyDirectory: () => [] }))
const target = '33333333-3333-4333-8333-333333333333', role = '44444444-4444-4444-8444-444444444444'
const roles = [{ roleId: role, code: 'SYN-C', name: 'SENTETIK critical', isSystem: false, isActive: true, permissionCount: 1, holderCount: 1, effectiveHolderCount: 1, isCritical: true }]
const handoff = (): CriticalRequestHandoff => ({ proposal: { userId: target, roleId: role, reason: 'SENTETIK gerekçe', validFromUtc: '2099-12-01T09:00:00.1234567+00:00', validUntilUtc: null }, source: { companyId: context.company, actorId: context.actor, sourceSha256: 'a'.repeat(64),
  targetAssignments: [{ assignmentId: '55555555-5555-4555-8555-555555555555', version: '9007199254740993' }], otherEffectiveRoleHolderCount: 1,
  impact: { companyId: context.company, userId: target, roleId: role, currentPermissionCodes: [], requestedRolePermissionCodes: [{ code: 'identity.assignments.read', isCritical: true }], addedPermissionCodes: ['identity.assignments.read'], alreadyHeldCodes: [], roleHasCriticalPermissions: true, hasSegregationOfDutiesConflict: null, expandsScope: true } } })
const json = (raw: unknown, status = 200) => new Response(JSON.stringify(raw), { status, headers: { 'Content-Type': 'application/json' } })
const finish = vi.fn()
function Flow({ ordinary = false }: { readonly ordinary?: boolean }) {
  const currentRoles = ordinary ? roles.map(x => ({ ...x, isCritical: false })) : roles
  const [draft, setDraft] = useState<CriticalRequestHandoff | null>(null)
  return <><CriticalRoleRequestPreparationPanel ordinaryForm={ordinary} company={context.company} userId={target} roles={currentRoles} disabled={draft !== null} prepared={setDraft} />
    {draft && <AssignmentForm company={context.company} user={{ userId: target, displayName: 'SENTETIK target' }} roles={currentRoles} initialRoleId={role} preparedRequest={ordinary ? undefined : draft} preparedAssignmentForm={ordinary ? draft : undefined} finish={finish} />}</>
}
function show(ordinary = false) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } })
  const page = () => <QueryClientProvider client={client}><Flow ordinary={ordinary} /></QueryClientProvider>
  const view = render(page()); return { ...view, refresh: () => view.rerender(page()) }
}
async function generateAndOpen() {
  await screen.findByLabelText(T.role); fireEvent.change(screen.getByLabelText(T.role), { target: { value: role } })
  fireEvent.change(screen.getByLabelText(T.question), { target: { value: 'SENTETIK gerekçeyle talep. 2099-12-01T09:00:00.1234567+00:00' } })
  fireEvent.click(screen.getByRole('button', { name: T.prepare })); await screen.findByRole('button', { name: T.open })
  fireEvent.click(screen.getByRole('button', { name: T.open })); await screen.findByText(T.handoff)
}
afterEach(() => { cleanup(); vi.unstubAllGlobals(); vi.clearAllMocks(); context.epoch = 0 })
it('passes a verified draft to the existing human request only, preserving exact validity and the original unknown-result replay', async () => {
  const writes: { url: string; key: string | null; body: unknown }[] = []; let previews = 0
  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    if (url.endsWith('/ai/capabilities')) return json({ availability: 'ready', panelAvailable: true, tools: [] })
    if (url.endsWith('/from-text')) return json(handoff())
    if (url.endsWith('/preview')) { previews++; return json(handoff()) }
    expect(url).toContain('/identity/access/grant-requests'); expect(url).not.toContain('/assignments')
    writes.push({ url, key: new Headers(init?.headers).get('Idempotency-Key'), body: JSON.parse(String(init?.body)) })
    return writes.length === 1 ? json({}, 503) : json({ id: '66666666-6666-4666-8666-666666666666', version: '1', status: 'Pending', roleAssignmentId: null }, 201)
  }))
  show(); await generateAndOpen(); expect(writes).toHaveLength(0)
  expect(screen.getByLabelText(G.reason)).toHaveProperty('value', handoff().proposal.reason)
  fireEvent.click(screen.getByRole('button', { name: G.request })); await screen.findByText(G.unknown)
  expect(previews).toBe(2); expect(writes[0].body).toEqual(handoff().proposal)
  fireEvent.click(screen.getByRole('button', { name: G.retry })); await waitFor(() => expect(writes).toHaveLength(2))
  expect(previews).toBe(2); expect(writes[1].key).toBe(writes[0].key); expect(writes[1].body).toEqual(writes[0].body)
})
it('refuses a changed owner source before human submission without sending an assignment or pending request', async () => {
  let previews = 0; const native = vi.fn()
  vi.stubGlobal('fetch', vi.fn(async (url: string) => {
    if (url.endsWith('/ai/capabilities')) return json({ availability: 'ready', panelAvailable: true, tools: [] })
    if (url.endsWith('/from-text')) return json(handoff())
    if (url.endsWith('/preview')) return ++previews === 1 ? json(handoff()) : json({}, 503)
    native(); return json({}, 500)
  }))
  show(); await generateAndOpen(); fireEvent.click(screen.getByRole('button', { name: G.request }))
  await waitFor(() => expect(finish).toHaveBeenCalledWith(G.versionConflict)); expect(native).not.toHaveBeenCalled()
})
it('does not release a late language result into another session', async () => {
  let release: ((response: Response) => void) | undefined
  const pending = new Promise<Response>(resolve => { release = resolve })
  vi.stubGlobal('fetch', vi.fn(async (url: string) => url.endsWith('/ai/capabilities') ? json({ availability: 'ready', panelAvailable: true, tools: [] }) : pending))
  const view = show(); await screen.findByLabelText(T.role)
  fireEvent.change(screen.getByLabelText(T.role), { target: { value: role } }); fireEvent.change(screen.getByLabelText(T.question), { target: { value: 'SENTETIK talep' } })
  fireEvent.click(screen.getByRole('button', { name: T.prepare })); await waitFor(() => expect(vi.mocked(fetch).mock.calls.some(([url]) => String(url).endsWith('/from-text'))).toBe(true))
  context.epoch++; view.refresh(); await act(async () => { release?.(json(handoff())); await pending })
  expect(screen.queryByRole('button', { name: T.open })).toBeNull(); expect(screen.queryByText(T.handoff)).toBeNull()
})
it.each(['ordinary', 'foreign', 'lossy-version', 'extra'])('does not accept a %s handoff as authority', change => {
  const raw = handoff()
  const value: unknown = change === 'ordinary' ? { ...raw, source: { ...raw.source, impact: { ...raw.source.impact, roleHasCriticalPermissions: false } } }
    : change === 'foreign' ? { ...raw, source: { ...raw.source, companyId: target } }
    : change === 'lossy-version' ? { ...raw, source: { ...raw.source, targetAssignments: [{ assignmentId: target, version: 9007199254740992 }] } }
    : { ...raw, assign: true }
  expect(decodeCriticalRequestHandoff(value, context.company, context.actor, target, role)).toBeNull()
})

it('prepares an ordinary human form without any native write until the human submits the existing assign command', async () => {
  const raw = handoff(); const ordinary = { ...raw, source: { ...raw.source, impact: { ...raw.source.impact, roleHasCriticalPermissions: false, requestedRolePermissionCodes: [{ code: 'sales.drafts.read', isCritical: false }], addedPermissionCodes: ['sales.drafts.read'] } } }
  const writes: string[] = []
  vi.stubGlobal('fetch', vi.fn(async (url: string) => {
    if (url.endsWith('/ai/capabilities')) return json({ availability: 'ready', panelAvailable: true, tools: [] })
    if (url.endsWith('/from-text') || url.endsWith('/preview')) { expect(url).toContain('/role-assignment-forms/'); return json(ordinary) }
    writes.push(url); expect(url).toContain('/identity/access/assignments'); expect(url).not.toContain('/grant-requests'); return json({}, 503)
  }))
  show(true); await screen.findByLabelText(O.role)
  fireEvent.change(screen.getByLabelText(O.role), { target: { value: role } })
  fireEvent.change(screen.getByLabelText(O.question), { target: { value: 'SENTETIK normal form 2099-12-01T09:00:00.1234567+00:00' } })
  fireEvent.click(screen.getByRole('button', { name: O.prepare })); await screen.findByRole('button', { name: O.open })
  fireEvent.click(screen.getByRole('button', { name: O.open })); await screen.findByText(O.handoff)
  expect(writes).toHaveLength(0)
  fireEvent.click(screen.getByRole('button', { name: G.assign })); await screen.findByText(G.unknown)
  expect(writes).toHaveLength(1)
})
it('ordinary decoder refuses a Critical source and accepts only the actual non-Critical impact', () => {
  expect(decodeCriticalRequestHandoff(handoff(), context.company, context.actor, target, role, false)).toBeNull()
  const raw = handoff(); const ordinary = { ...raw, source: { ...raw.source, impact: { ...raw.source.impact, roleHasCriticalPermissions: false, requestedRolePermissionCodes: [{ code: 'sales.drafts.read', isCritical: false }], addedPermissionCodes: ['sales.drafts.read'] } } }
  expect(decodeCriticalRequestHandoff(ordinary, context.company, context.actor, target, role, false)).not.toBeNull()
})

it('never converts a prepared ordinary form into a Critical direct assignment or a request after role classification changes', () => {
  const raw = handoff(); const ordinary: CriticalRequestHandoff = { ...raw, source: { ...raw.source, impact: { ...raw.source.impact, roleHasCriticalPermissions: false, requestedRolePermissionCodes: [{ code: 'sales.drafts.read', isCritical: false }], addedPermissionCodes: ['sales.drafts.read'] } } }
  const native = vi.fn(); vi.stubGlobal('fetch', native)
  render(<AssignmentForm company={context.company} user={{ userId: target, displayName: 'SENTETIK target' }} roles={roles} preparedAssignmentForm={ordinary} finish={finish} />)
  const submit = screen.getByRole('button', { name: G.request })
  expect(submit).toHaveProperty('disabled', true)
  fireEvent.click(submit); expect(native).not.toHaveBeenCalled()
})

it('reads canonical prerequisite candidates lazily without submitting a native request or claiming effective access', async () => {
  const native = vi.fn()
  vi.stubGlobal('fetch', vi.fn(async (url: string) => {
    if (url.endsWith('/ai/capabilities')) return json({ availability: 'ready', panelAvailable: true, tools: [] })
    if (url.endsWith('/from-text')) return json(handoff())
    if (url.endsWith('/capability-prerequisites')) return json({ roleSourceSha256: handoff().source.sourceSha256, registryRevision: 'actual-registry', projectionSha256: 'b'.repeat(64), candidates: [] })
    native(); return json({}, 500)
  }))
  show(); await screen.findByLabelText(T.role)
  fireEvent.change(screen.getByLabelText(T.role), { target: { value: role } }); fireEvent.change(screen.getByLabelText(T.question), { target: { value: 'SENTETIK' } })
  fireEvent.click(screen.getByRole('button', { name: T.prepare })); await screen.findByRole('button', { name: I.read })
  expect(vi.mocked(fetch).mock.calls.some(([url]) => String(url).endsWith('/capability-prerequisites'))).toBe(false)
  fireEvent.click(screen.getByRole('button', { name: I.read })); await screen.findByText(I.none)
  expect(screen.getByText(I.notice)).toBeTruthy(); expect(native).not.toHaveBeenCalled()
})
it('discards a late prerequisite projection after a session boundary change', async () => {
  let release: ((value: Response) => void) | undefined
  const pending = new Promise<Response>(resolve => { release = resolve })
  vi.stubGlobal('fetch', vi.fn(async (url: string) => {
    if (url.endsWith('/ai/capabilities')) return json({ availability: 'ready', panelAvailable: true, tools: [] })
    if (url.endsWith('/from-text')) return json(handoff())
    return pending
  }))
  const view = show(); await screen.findByLabelText(T.role)
  fireEvent.change(screen.getByLabelText(T.role), { target: { value: role } }); fireEvent.change(screen.getByLabelText(T.question), { target: { value: 'SENTETIK' } })
  fireEvent.click(screen.getByRole('button', { name: T.prepare })); await screen.findByRole('button', { name: I.read })
  fireEvent.click(screen.getByRole('button', { name: I.read }))
  await waitFor(() => expect(vi.mocked(fetch).mock.calls.some(([url]) => String(url).endsWith('/capability-prerequisites'))).toBe(true))
  context.epoch++; view.refresh()
  await act(async () => { release?.(json({ roleSourceSha256: handoff().source.sourceSha256, registryRevision: 'actual', projectionSha256: 'b'.repeat(64), candidates: [] })); await pending })
  expect(screen.queryByText(I.none)).toBeNull()
})

it('refuses a handoff with no native target assignment version proof', () => {
  const raw = handoff()
  expect(decodeCriticalRequestHandoff({ ...raw, source: { ...raw.source, targetAssignments: [] } }, context.company, context.actor, target, role)).toBeNull()
})
