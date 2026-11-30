import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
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
  return { companyId: company, status, reasonCode: null, approvalId: status === 'Approved' || status === 'SecondApproved' || status === 'Executed' ? approval : null,
    resultVersion: status === 'Executed' ? '1' : null, isReplay: false, preview: { previewId, previewHash: 'a'.repeat(64), toolId: WORK_COMMAND_TOOLS.note,
      toolVersion: '1', targetKind: 'work.record-note', targetId: parent, targetVersion: 'append:' + 'b'.repeat(64), canonicalCommandJson: JSON.stringify({ recordType: 'sales-order-draft', recordId: parent, body: 'SENTETIK' }),
      differenceJson: '{}', expiresAtUtc: '2026-12-01T08:00:00Z', requiresSecondApproval: true, requiresStepUp: true } }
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
      .mockResolvedValueOnce({ type: 'ok', data: noteResult('Approved') }).mockResolvedValueOnce({ type: 'ok', data: noteResult('SecondApproved') }).mockResolvedValueOnce({ type: 'ok', data: noteResult('Executed') })
    render(<WorkCommandPreparationPanel companyId={company} record={record} />)
    const user = await notePreview()
    expect(workCommandRequest).toHaveBeenCalledOnce()
    expect(JSON.parse((vi.mocked(workCommandRequest).mock.calls[0][2] as { argumentsJson: string }).argumentsJson)).toEqual({ recordType: record.type, recordId: parent, body: 'SENTETIK' })
    await user.click(screen.getByRole('button', { name: T.approve }))
    expect((await screen.findByRole('button', { name: T.execute }) as HTMLButtonElement).disabled).toBe(true)
    await user.click(screen.getByRole('button', { name: T.review }))
    await user.click(await screen.findByRole('button', { name: T.execute }))
    await screen.findByText(T.status.Executed)
    expect(vi.mocked(workCommandRequest).mock.calls[3].slice(0, 3)).toEqual([company, `/${previewId}/execute`, { previewHash: 'a'.repeat(64), approvalId: approval }])
    expect(fetchMyTasks).not.toHaveBeenCalled(); expect(searchWorkPeople).not.toHaveBeenCalled()
  })
  it('creates a preview only from actual company people selection without implicit execution', async () => {
    state.capabilities.push('work.tasks.assign')
    vi.mocked(searchWorkPeople).mockResolvedValue({ type: 'ok-single', data: { companyId: company, people: [{ userId: actor, displayName: 'SENTETIK KİŞİ' }], hasMore: false } })
    vi.mocked(workCommandRequest).mockResolvedValue({ type: 'http', status: 503 })
    render(<WorkCommandPreparationPanel companyId={company} />)
    const user = userEvent.setup()
    await screen.findByRole('option', { name: 'SENTETIK KİŞİ' })
    await user.selectOptions(screen.getByRole('combobox', { name: T.assignee }), actor)
    await user.type(screen.getByRole('textbox', { name: T.title }), 'SENTETIK')
    fireEvent.change(screen.getByLabelText(T.due), { target: { value: '2026-12-01T10:00' } })
    await user.click(screen.getByRole('button', { name: T.prepare }))
    await waitFor(() => expect(workCommandRequest).toHaveBeenCalledOnce())
    const request = vi.mocked(workCommandRequest).mock.calls[0][2] as { toolId: string; argumentsJson: string }
    expect(request.toolId).toBe(WORK_COMMAND_TOOLS.create)
    const fields = JSON.parse(request.argumentsJson)
    expect(fields).toEqual({ title: 'SENTETIK', details: null, assigneeUserId: actor, dueAtUtc: new Date('2026-12-01T10:00').toISOString(), recordType: null, recordId: null })
    expect(screen.queryByRole('button', { name: T.execute })).toBeNull()
  })
  it('prepares only a genuine assigned open task and preserves its exact native long version', async () => {
    state.capabilities.push('work.tasks.mine')
    const task = { id: parent, companyId: company, recordType: null, recordId: null, title: 'SENTETIK AÇIK GÖREV', details: null,
      assignerUserId: actor, assignerDisplayName: 'SENTETIK', assigneeUserId: actor, assigneeDisplayName: 'SENTETIK', dueAtUtc: '2026-12-01T08:00:00Z',
      status: 'open' as const, version: '9007199254740993', createdAtUtc: '2026-11-29T08:00:00Z', closedAtUtc: null, closedByUserId: null, cancelReason: null }
    vi.mocked(fetchMyTasks).mockResolvedValue({ type: 'ok-single', data: { companyId: company, hasMore: false, items: [task, { ...task, id: approval, title: 'BAŞKASININ GÖREVİ', assigneeUserId: approval }] } })
    vi.mocked(workCommandRequest).mockResolvedValue({ type: 'http', status: 503 })
    render(<WorkCommandPreparationPanel companyId={company} />)
    const user = userEvent.setup()
    await screen.findByRole('option', { name: task.title })
    expect(screen.queryByRole('option', { name: 'BAŞKASININ GÖREVİ' })).toBeNull()
    await user.selectOptions(screen.getByRole('combobox', { name: T.task }), parent)
    await user.click(screen.getByRole('button', { name: T.prepare }))
    await waitFor(() => expect(workCommandRequest).toHaveBeenCalledOnce())
    const request = vi.mocked(workCommandRequest).mock.calls[0][2] as { toolId: string; argumentsJson: string }
    expect(request.toolId).toBe(WORK_COMMAND_TOOLS.complete)
    expect(JSON.parse(request.argumentsJson)).toEqual({ taskId: parent, expectedVersion: '9007199254740993' })
    expect(screen.queryByRole('button', { name: T.execute })).toBeNull()
  })
  it('after an unknown execution only reads the original durable preview across remount', async () => {
    vi.mocked(workCommandRequest).mockResolvedValueOnce({ type: 'ok', data: noteResult() }).mockResolvedValueOnce({ type: 'ok', data: noteResult('Approved') })
      .mockResolvedValueOnce({ type: 'ok', data: noteResult('SecondApproved') }).mockResolvedValueOnce({ type: 'unknown' }).mockResolvedValueOnce({ type: 'unknown' }).mockResolvedValueOnce({ type: 'ok', data: noteResult('Executed') })
    const view = render(<WorkCommandPreparationPanel companyId={company} record={record} />)
    const user = await notePreview(); await user.click(screen.getByRole('button', { name: T.approve })); await user.click(screen.getByRole('button', { name: T.review })); await user.click(await screen.findByRole('button', { name: T.execute }))
    await screen.findByText(T.unknown)
    expect(screen.queryByRole('button', { name: T.execute })).toBeNull()
    view.unmount(); render(<WorkCommandPreparationPanel companyId={company} record={record} />)
    await waitFor(() => expect(workCommandRequest).toHaveBeenCalledTimes(5))
    expect((screen.getByRole('button', { name: T.prepare }) as HTMLButtonElement).disabled).toBe(true)
    await user.click(screen.getByRole('button', { name: T.review }))
    await screen.findByText(T.status.Executed)
    expect(vi.mocked(workCommandRequest).mock.calls.slice(4).map(call => call.slice(0, 3))).toEqual([[company, `/${previewId}`], [company, `/${previewId}`]])
  })
  it('uses the authorized second-human read and own password without persisting the password or enabling execution', async () => {
    vi.mocked(workCommandRequest).mockResolvedValueOnce({ type:'ok',data:noteResult('Approved') })
      .mockResolvedValueOnce({ type:'ok',data:noteResult('SecondApproved') })
    render(<WorkCommandPreparationPanel companyId={company} record={record} />)
    const user=userEvent.setup()
    await user.type(screen.getByRole('textbox',{name:T.secondReference}),previewId)
    await user.click(screen.getByRole('button',{name:T.secondReview}))
    const input=await screen.findByLabelText(T.password)
    expect(input.getAttribute('type')).toBe('password')
    await user.type(input,'SyntheticOnly!Password')
    await user.click(screen.getByRole('button',{name:T.secondApprove}))
    await screen.findByText(T.status.SecondApproved)
    expect(vi.mocked(workCommandRequest).mock.calls.map(call=>call.slice(0,3))).toEqual([
      [company,`/${previewId}/second-review`],
      [company,`/${previewId}/second-approve`,{previewHash:'a'.repeat(64),approvalId:approval,password:'SyntheticOnly!Password'}],
    ])
    expect(Object.values(sessionStorage).join('')).not.toContain('SyntheticOnly!Password')
    expect(screen.queryByRole('button',{name:T.execute})).toBeNull()
    expect(screen.queryByLabelText(T.password)).toBeNull()
  })
  it.each(['permission_missing','session_invalid','owner_failed'])('preserves unresolved original recovery reference after own read refusal %s and remount',async reasonCode=>{
    vi.mocked(workCommandRequest).mockResolvedValueOnce({type:'ok',data:noteResult()})
      .mockResolvedValueOnce({type:'ok',data:noteResult('Approved')})
      .mockResolvedValueOnce({type:'ok',data:noteResult('SecondApproved')})
      .mockResolvedValueOnce({type:'unknown'})
      .mockResolvedValue({type:'ok',data:{companyId:company,status:'Refused',reasonCode,preview:null,approvalId:null,resultVersion:null,isReplay:false}})
    const view=render(<WorkCommandPreparationPanel companyId={company} record={record}/>),user=await notePreview()
    await user.click(screen.getByRole('button',{name:T.approve}));await user.click(screen.getByRole('button',{name:T.review}))
    await user.click(await screen.findByRole('button',{name:T.execute}));await screen.findByText(T.unknown)
    await user.click(screen.getByRole('button',{name:T.review}));await screen.findByText(T.unresolved)
    expect(Object.values(sessionStorage)).toContain(previewId)
    expect(screen.queryByRole('region',{name:T.preview})).toBeNull()
    expect(screen.queryByRole('button',{name:T.reset})).toBeNull()
    expect((screen.getByRole('button',{name:T.prepare}) as HTMLButtonElement).disabled).toBe(true)
    view.unmount();render(<WorkCommandPreparationPanel companyId={company} record={record}/>)
    await screen.findByText(T.unresolved);expect(Object.values(sessionStorage)).toContain(previewId)
    expect((screen.getByRole('button',{name:T.prepare}) as HTMLButtonElement).disabled).toBe(true)
    expect(screen.queryByRole('button',{name:T.execute})).toBeNull()
    expect(vi.mocked(workCommandRequest).mock.calls.filter(call=>call[1].endsWith('/execute'))).toHaveLength(1)
    expect(vi.mocked(workCommandRequest).mock.calls.filter(call=>call[1].endsWith('/preview'))).toHaveLength(1)
    expect(vi.mocked(workCommandRequest).mock.calls.slice(4).every(call=>call[1]===`/${previewId}`&&call[2]===undefined)).toBe(true)
  })
  it.each([false,true])('releases an original refused attempt only with verified native replay provenance=%s',async isReplay=>{
    vi.mocked(workCommandRequest).mockResolvedValueOnce({type:'ok',data:noteResult()})
      .mockResolvedValueOnce({type:'ok',data:noteResult('Approved')})
      .mockResolvedValueOnce({type:'ok',data:noteResult('SecondApproved')})
      .mockResolvedValueOnce({type:'unknown'})
      .mockResolvedValueOnce({type:'ok',data:{companyId:company,status:'Refused',reasonCode:'synthetic_native_version_conflict',preview:null,approvalId:null,resultVersion:null,isReplay}})
    render(<WorkCommandPreparationPanel companyId={company} record={record}/>);const user=await notePreview()
    await user.click(screen.getByRole('button',{name:T.approve}));await user.click(screen.getByRole('button',{name:T.review}))
    await user.click(await screen.findByRole('button',{name:T.execute}));await screen.findByText(T.unknown)
    await user.click(screen.getByRole('button',{name:T.review}))
    if(isReplay){
      await screen.findByText(T.status.Refused);expect(Object.values(sessionStorage)).not.toContain(previewId)
      expect(screen.queryByText(T.unknown)).toBeNull();expect(screen.getByRole('button',{name:T.reset})).toBeTruthy()
    }else{
      await screen.findByText(T.unresolved);expect(Object.values(sessionStorage)).toContain(previewId)
      expect(screen.queryByRole('button',{name:T.reset})).toBeNull()
      expect((screen.getByRole('button',{name:T.prepare}) as HTMLButtonElement).disabled).toBe(true)
    }
    expect(screen.queryByRole('button',{name:T.execute})).toBeNull()
    expect(vi.mocked(workCommandRequest).mock.calls.filter(call=>call[1].endsWith('/execute'))).toHaveLength(1)
    expect(vi.mocked(workCommandRequest).mock.calls.at(-1)?.slice(0,3)).toEqual([company,`/${previewId}`])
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
