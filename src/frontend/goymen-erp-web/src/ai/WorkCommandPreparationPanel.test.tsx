import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { act, cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { WorkCommandPreparationPanel } from './WorkCommandPreparationPanel'
import { WORK_COMMAND_TEXT as T } from './workCommandText'
import { WORK_COMMAND_TOOLS, workCommandRequest, type WorkCommandReply, type WorkCommandResult } from './workCommandApi'
import { fetchMyTasks, searchWorkPeople } from '../work/collaborationApi'
const company = '11111111-1111-4111-8111-111111111111', actor = '22222222-2222-4222-8222-222222222222'
const parent = '33333333-3333-4333-8333-333333333333', previewId = '44444444-4444-4444-8444-444444444444', approval = '55555555-5555-4555-8555-555555555555'
const state = vi.hoisted(() => ({ companyId: '11111111-1111-4111-8111-111111111111', generation: 1, capabilities: ['ai.panel.use'] as string[] }))
const boundary = vi.hoisted(() => ({ capture: () => 'SENTETIK', report: vi.fn() }))
vi.mock('../shell/shellContext', () => ({ useShellState: () => ({ activeContext: { userId: '22222222-2222-4222-8222-222222222222', companyId: state.companyId, scopeMode: 'single' }, routeEntryGeneration: state.generation }) }))
vi.mock('../shell/shellState', () => ({ capabilityFailClosed: () => false, contextKey: () => state.companyId, contextKeyString: (key: string) => key, hasCapability: (_shell: unknown, name: string) => state.capabilities.includes(name) }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => boundary }))
vi.mock('../work/collaborationApi', () => ({ fetchMyTasks: vi.fn(), searchWorkPeople: vi.fn() }))
vi.mock('./workCommandApi', async importOriginal => ({ ...await importOriginal<typeof import('./workCommandApi')>(), workCommandRequest: vi.fn() }))
beforeEach(() => { sessionStorage.clear(); state.companyId = company; state.generation = 1; state.capabilities = ['ai.panel.use'] })
afterEach(() => { cleanup(); vi.resetAllMocks(); sessionStorage.clear() })
function noteResult(status: WorkCommandResult['status'] = 'Previewed'): WorkCommandResult {
  return { companyId: company, status, reasonCode: null, approvalId: status === 'Approved' || status === 'Executed' ? approval : null,
    resultVersion: status === 'Executed' ? '1' : null, isReplay: false, preview: { previewId, previewHash: 'a'.repeat(64), toolId: WORK_COMMAND_TOOLS.note,
      toolVersion: '1', targetKind: 'work.record-note', targetId: parent, targetVersion: 'append:' + 'b'.repeat(64), canonicalCommandJson: JSON.stringify({ recordType: 'sales-order-draft', recordId: parent, body: 'SENTETIK' }),
      differenceJson: '{}', expiresAtUtc: '2026-12-01T08:00:00Z', requiresSecondApproval: false, requiresStepUp: false } }
}
async function notePreview() {
  const user = userEvent.setup()
  await user.type(screen.getByRole('textbox', { name: T.body }), 'SENTETIK')
  await user.click(screen.getByRole('button', { name: T.prepare }))
  await screen.findByRole('button', { name: T.approve })
  return user
}
const record = { type: 'sales-order-draft' as const, id: parent }
describe('three native Work commands require concrete human review', () => {
  it('does not ask for manual record IDs or expose note preparation without a real record', () => {
    render(<WorkCommandPreparationPanel companyId={company} />)
    expect(screen.getByText(T.noRecord)).not.toBeNull()
    expect((screen.getByRole('button', { name: T.prepare }) as HTMLButtonElement).disabled).toBe(true)
    expect(workCommandRequest).not.toHaveBeenCalled()
  })
  it('binds the actual parent and uses separate human approval and execution with original hash', async () => {
    vi.mocked(workCommandRequest).mockResolvedValueOnce({ type: 'ok', data: noteResult() })
      .mockResolvedValueOnce({ type: 'ok', data: noteResult('Approved') }).mockResolvedValueOnce({ type: 'ok', data: noteResult('Executed') })
    render(<WorkCommandPreparationPanel companyId={company} record={record} />)
    const user = await notePreview()
    expect(workCommandRequest).toHaveBeenCalledOnce()
    expect(JSON.parse((vi.mocked(workCommandRequest).mock.calls[0][2] as { argumentsJson: string }).argumentsJson)).toEqual({ recordType: record.type, recordId: parent, body: 'SENTETIK' })
    await user.click(screen.getByRole('button', { name: T.approve }))
    await user.click(await screen.findByRole('button', { name: T.execute }))
    await screen.findByText(T.status.Executed)
    expect(vi.mocked(workCommandRequest).mock.calls[2].slice(0, 3)).toEqual([company, `/${previewId}/execute`, { previewHash: 'a'.repeat(64), approvalId: approval }])
    expect(fetchMyTasks).not.toHaveBeenCalled(); expect(searchWorkPeople).not.toHaveBeenCalled()
  })
  it('after an unknown execution only reads the original durable preview across remount', async () => {
    vi.mocked(workCommandRequest).mockResolvedValueOnce({ type: 'ok', data: noteResult() }).mockResolvedValueOnce({ type: 'ok', data: noteResult('Approved') })
      .mockResolvedValueOnce({ type: 'unknown' }).mockResolvedValueOnce({ type: 'unknown' }).mockResolvedValueOnce({ type: 'ok', data: noteResult('Executed') })
    const view = render(<WorkCommandPreparationPanel companyId={company} record={record} />)
    const user = await notePreview(); await user.click(screen.getByRole('button', { name: T.approve })); await user.click(await screen.findByRole('button', { name: T.execute }))
    await screen.findByText(T.unknown)
    expect(screen.queryByRole('button', { name: T.execute })).toBeNull()
    view.unmount(); render(<WorkCommandPreparationPanel companyId={company} record={record} />)
    await waitFor(() => expect(workCommandRequest).toHaveBeenCalledTimes(4))
    expect((screen.getByRole('button', { name: T.prepare }) as HTMLButtonElement).disabled).toBe(true)
    await user.click(screen.getByRole('button', { name: T.review }))
    await screen.findByText(T.status.Executed)
    expect(vi.mocked(workCommandRequest).mock.calls.slice(3).map(call => call.slice(0, 3))).toEqual([[company, `/${previewId}`], [company, `/${previewId}`]])
  })
  it('does not display or act on a late preview after company or route binding changes', async () => {
    let resolve!: (result: WorkCommandReply) => void
    vi.mocked(workCommandRequest).mockReturnValueOnce(new Promise(done => { resolve = done }))
    const view = render(<WorkCommandPreparationPanel companyId={company} record={record} />), user = userEvent.setup()
    await user.type(screen.getByRole('textbox', { name: T.body }), 'SENTETIK'); await user.click(screen.getByRole('button', { name: T.prepare }))
    state.generation++
    view.rerender(<WorkCommandPreparationPanel companyId={company} record={record} />)
    await act(async () => resolve({ type: 'ok', data: noteResult() }))
    expect(screen.queryByRole('button', { name: T.approve })).toBeNull()
    expect(sessionStorage.length).toBe(0)
    state.companyId = parent; view.rerender(<WorkCommandPreparationPanel companyId={company} record={record} />)
    expect(screen.queryByRole('heading', { name: T.heading })).toBeNull()
  })
})
