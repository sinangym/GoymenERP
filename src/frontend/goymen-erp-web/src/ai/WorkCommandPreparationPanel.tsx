import { useEffect, useRef, useState, type FormEvent } from 'react'
import { useShellState } from '../shell/shellContext'
import { capabilityFailClosed, contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { isWellFormedId } from '../identity/capabilities'
import { Button } from '../ui/Button'
import { Field } from '../ui/Field'
import { fetchMyTasks, searchWorkPeople } from '../work/collaborationApi'
import { WORK_LIMITS, WORK_RECORD_TYPES, type WorkPerson, type WorkRecordType, type WorkTask } from '../work/collaborationContract'
import { WORK_CAPABILITY } from '../work/capabilities'
import { AI_PANEL_CAPABILITY } from './aiCapabilities'
import { WORK_COMMAND_TOOLS, workCommandArguments, workCommandRequest, type WorkCommandReply, type WorkCommandResult, type WorkCommandTool } from './workCommandApi'
import { WORK_COMMAND_TEXT as T } from './workCommandText'

export type WorkCommandRecord = { readonly type: WorkRecordType; readonly id: string }
export function WorkCommandPreparationPanel({ companyId, record }: { readonly companyId: string; readonly record?: WorkCommandRecord }) {
  const shell = useShellState(), context = contextKey(shell), boundary = useAuthBoundary()
  if (context === null || capabilityFailClosed(shell) || shell.activeContext?.scopeMode !== 'single'
    || shell.activeContext.companyId !== companyId || !hasCapability(shell, AI_PANEL_CAPABILITY)) return null
  const binding = JSON.stringify([contextKeyString(context), shell.routeEntryGeneration, boundary.capture(), record?.type, record?.id])
  return <Body key={binding} companyId={companyId} actorId={shell.activeContext.userId} binding={binding} record={record} />
}
const sameFields = (left: Record<string, string | null>, right: Record<string, string | null>) => Object.keys(left).length === Object.keys(right).length && Object.entries(left).every(([key, value]) => right[key] === value)
const terminal = (result: WorkCommandResult) => ['Executed', 'Rejected', 'Invalidated', 'Refused', 'Invalid', 'NotFound', 'Disabled', 'Unavailable'].includes(result.status)
function Body({ companyId, actorId, binding, record }: { readonly companyId: string; readonly actorId: string; readonly binding: string; readonly record?: WorkCommandRecord }) {
  const shell = useShellState(), boundary = useAuthBoundary()
  const createAllowed = hasCapability(shell, WORK_CAPABILITY.assignTask), completeAllowed = hasCapability(shell, WORK_CAPABILITY.myTasks)
  const [family, setFamily] = useState<keyof typeof WORK_COMMAND_TOOLS>(createAllowed ? 'create' : completeAllowed ? 'complete' : 'note')
  const [people, setPeople] = useState<readonly WorkPerson[]>([]), [tasks, setTasks] = useState<readonly WorkTask[]>([])
  const [partial, setPartial] = useState(false), [loading, setLoading] = useState(false), [search, setSearch] = useState(''), [refresh, setRefresh] = useState(0)
  const [title, setTitle] = useState(''), [details, setDetails] = useState(''), [assignee, setAssignee] = useState(''), [due, setDue] = useState(''), [body, setBody] = useState(''), [taskId, setTaskId] = useState('')
  const [result, setResult] = useState<WorkCommandResult | null>(null), [busy, setBusy] = useState(false), [unknown, setUnknown] = useState(false), [notice, setNotice] = useState<string | null>(null)
  const [retainedId, setRetainedId] = useState<string | null>(null), [storageFailed, setStorageFailed] = useState(false)
  const [reviewScope, setReviewScope] = useState<'own' | 'second'>('own'), [secondReference, setSecondReference] = useState(''), [password, setPassword] = useState('')
  const storage = `goymen.ai.work-command.v1:${binding}`
  const alive = useRef(true), sequence = useRef(0)
  const active = useRef({ binding, companyId, actorId })
  active.current = { binding, companyId, actorId }
  useEffect(() => { alive.current = true; return () => { alive.current = false } }, [])
  function current(ticket: number) { return alive.current && ticket === sequence.current && active.current.binding === binding && active.current.companyId === companyId && active.current.actorId === actorId }
  function retain(id: string | null, scope = reviewScope) {
    setRetainedId(id)
    try { if (id === null) sessionStorage.removeItem(storage); else sessionStorage.setItem(storage, scope === 'own' ? id : JSON.stringify({ id, scope })) }
    catch { setStorageFailed(true); setNotice(T.storage) }
  }
  function receive(reply: WorkCommandReply, existingId: string | null, scope = reviewScope) {
    if (reply.type !== 'ok') { setResult(null); setUnknown(existingId !== null); setNotice(reply.type === 'http' && (reply.status === 401 || reply.status === 403) ? T.forbidden : T.unavailable); return }
    // A denied read says nothing about a previously admitted command's outcome. Keep only its
    // recovery reference, never stale human facts, until the owner supplies a definitive receipt.
    const unresolvedRead = existingId !== null && (['Disabled', 'Unavailable', 'NotFound'].includes(reply.data.status)
      || reply.data.status === 'Refused' && !reply.data.isReplay)
    setReviewScope(scope); setResult(reply.data); setUnknown(unresolvedRead || reply.data.status === 'Unknown')
    if (unresolvedRead) { setNotice(T.unresolved); return }
    if (reply.data.preview) retain(reply.data.preview.previewId, scope)
    if (terminal(reply.data) || scope === 'second' && reply.data.status === 'SecondApproved') retain(null)
  }
  async function review(id = retainedId, scope = reviewScope, recovering = true) {
    if (!id || busy) return
    const ticket = ++sequence.current, snapshot = boundary.capture(); setBusy(true); setNotice(null)
    const answer = await workCommandRequest(companyId, `/${encodeURIComponent(id)}${scope === 'second' ? '/second-review' : ''}`)
    if (!current(ticket)) return
    setBusy(false); if (answer.type === 'http') boundary.report(answer.status, snapshot)
    if (answer.type === 'ok' && answer.data.preview && answer.data.preview.previewId !== id) { receive({ type: 'unknown' }, id); return }
    receive(answer, recovering ? id : null, scope)
  }
  useEffect(() => {
    let id: string | null = null
    try { id = sessionStorage.getItem(storage) } catch { setStorageFailed(true); setNotice(T.storage) }
    let scope: 'own' | 'second' = 'own'
    if (id?.startsWith('{')) { try { const saved = JSON.parse(id); id = saved.scope === 'second' ? saved.id : null; scope = 'second' } catch { id = null } }
    if (typeof id === 'string' && isWellFormedId(id) && id !== '00000000-0000-0000-0000-000000000000') { setRetainedId(id); setUnknown(true); setNotice(T.restored); setReviewScope(scope); void review(id, scope) }
    // One mount is one exact actor/company/route binding; it is replaced when that binding changes.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])
  useEffect(() => {
    const controller = new AbortController(), snapshot = boundary.capture()
    setPeople([]); setTasks([]); setPartial(false); setLoading(true)
    void (async () => {
      if (family === 'create' && createAllowed) {
        const answer = await searchWorkPeople(companyId, search, controller.signal)
        if (controller.signal.aborted) return
        if (answer.type === 'http') boundary.report(answer.status, snapshot)
        if (answer.type === 'ok-single') { setPeople(answer.data.people); setPartial(answer.data.hasMore) }
        else setNotice(T.unavailable)
      } else if (family === 'complete' && completeAllowed) {
        const answer = await fetchMyTasks(companyId, false, controller.signal)
        if (controller.signal.aborted) return
        if (answer.type === 'http') boundary.report(answer.status, snapshot)
        if (answer.type === 'ok-single') { setTasks(answer.data.items.filter(task => task.status === 'open' && task.assigneeUserId === actorId)); setPartial(answer.data.hasMore) }
        else setNotice(T.unavailable)
      }
      if (!controller.signal.aborted) setLoading(false)
    })()
    return () => controller.abort()
  }, [family, refresh, companyId, actorId, createAllowed, completeAllowed, boundary, search])
  const locked = busy || unknown || storageFailed || result !== null && !terminal(result)
  async function prepare(event: FormEvent) {
    event.preventDefault(); if (locked) return
    let toolId: WorkCommandTool; let fields: Record<string, string | null>
    if (family === 'create') {
      const person = people.find(row => row.userId === assignee), date = new Date(due)
      if (!createAllowed || !person || !title.trim() || !Number.isFinite(date.valueOf())) return
      toolId = WORK_COMMAND_TOOLS.create; fields = { title, details: details.trim() ? details : null, assigneeUserId: person.userId, dueAtUtc: date.toISOString(), recordType: record?.type ?? null, recordId: record?.id ?? null }
    } else if (family === 'note') {
      if (!record || !WORK_RECORD_TYPES.includes(record.type) || !body.trim()) return
      toolId = WORK_COMMAND_TOOLS.note; fields = { recordType: record.type, recordId: record.id, body }
    } else {
      const task = tasks.find(row => row.id === taskId && row.status === 'open' && row.assigneeUserId === actorId)
      if (!completeAllowed || !task) return
      toolId = WORK_COMMAND_TOOLS.complete; fields = { taskId: task.id, expectedVersion: task.version }
    }
    const ticket = ++sequence.current, snapshot = boundary.capture(); setBusy(true); setNotice(null)
    const reply = await workCommandRequest(companyId, '/preview', { question: T.question, toolId, argumentsJson: JSON.stringify(fields) })
    if (!current(ticket)) return
    setBusy(false); if (reply.type === 'http') boundary.report(reply.status, snapshot)
    if (reply.type === 'ok' && reply.data.preview) {
      const returned = workCommandArguments(reply.data.preview.toolId, reply.data.preview.canonicalCommandJson)
      if (reply.data.preview.toolId !== toolId || returned === null || !sameFields(returned, fields)) { receive({ type: 'unknown' }, null); return }
    }
    receive(reply, null, 'own')
  }
  async function act(action: 'approve' | 'execute' | 'reject' | 'second-approve') {
    const preview = result?.preview
    if (busy || unknown || storageFailed || !preview || action === 'second-approve' && (reviewScope !== 'second' || !password || result?.status !== 'Approved' || !result.approvalId) || action === 'execute' && (reviewScope !== 'own' || (preview.requiresSecondApproval || preview.requiresStepUp) && result?.status !== 'SecondApproved') || action === 'execute' && (!result?.approvalId || result.status !== 'Approved' && result.status !== 'SecondApproved')) return
    const ticket = ++sequence.current, snapshot = boundary.capture(); setBusy(true); setNotice(null)
    // The immutable server preview ID/hash and approval ID are reused; edited form inputs never enter execution.
    const request = action === 'second-approve' ? { previewHash: preview.previewHash, approvalId: result!.approvalId, password } : action === 'execute' ? { previewHash: preview.previewHash, approvalId: result!.approvalId } : { previewHash: preview.previewHash }
    setPassword('')
    const reply = await workCommandRequest(companyId, `/${preview.previewId}/${action}`, request)
    if (!current(ticket)) return
    setBusy(false); if (reply.type === 'http') boundary.report(reply.status, snapshot)
    if (reply.type === 'ok' && reply.data.preview && (reply.data.preview.previewId !== preview.previewId
      || reply.data.preview.previewHash !== preview.previewHash || reply.data.preview.toolId !== preview.toolId
      || reply.data.preview.canonicalCommandJson !== preview.canonicalCommandJson)) { receive({ type: 'unknown' }, preview.previewId); return }
    receive(reply, preview.previewId)
  }
  const preview = result?.preview, fields = preview ? workCommandArguments(preview.toolId, preview.canonicalCommandJson) : null
  return <section aria-label={T.heading}><h3>{T.heading}</h3><p>{T.scope}</p><p>{T.sourceOnly}</p>
    <form onSubmit={event => { event.preventDefault(); if (!busy && !retainedId && isWellFormedId(secondReference)) void review(secondReference, 'second', false) }}><fieldset disabled={busy || retainedId !== null}>
      <Field label={T.secondReference}>{props => <input {...props} value={secondReference} onChange={event => setSecondReference(event.target.value)} />}</Field>
      <Button type="submit" disabled={!isWellFormedId(secondReference)}>{T.secondReview}</Button>
    </fieldset></form>
    <form onSubmit={event => void prepare(event)}><fieldset disabled={locked}>
      <Field label={T.family}>{props => <select {...props} value={family} onChange={event => { setFamily(event.target.value as typeof family); setAssignee(''); setTaskId(''); setNotice(null) }}>
        {createAllowed && <option value="create">{T.create}</option>}<option value="note">{T.note}</option>{completeAllowed && <option value="complete">{T.complete}</option>}
      </select>}</Field>
      {family === 'create' && <>
        <Field label={T.title}>{props => <input {...props} value={title} onChange={event => setTitle(event.target.value)} maxLength={WORK_LIMITS.taskTitle} required />}</Field>
        <Field label={T.details}>{props => <textarea {...props} value={details} onChange={event => setDetails(event.target.value)} maxLength={WORK_LIMITS.taskDetails} />}</Field>
        <Field label={T.assignee}>{props => <select {...props} value={assignee} onChange={event => setAssignee(event.target.value)} required><option value="">{T.choose}</option>{people.map(person => <option key={person.userId} value={person.userId}>{person.displayName}</option>)}</select>}</Field>
        <Field label={T.personSearch}>{props => <input {...props} value={search} onChange={event => setSearch(event.target.value)} maxLength={WORK_LIMITS.peopleQuery} />}</Field>
        <Field label={T.due}>{props => <input {...props} type="datetime-local" value={due} onChange={event => setDue(event.target.value)} required />}</Field>
      </>}
      {family === 'note' && (record ? <Field label={T.body}>{props => <textarea {...props} value={body} onChange={event => setBody(event.target.value)} maxLength={WORK_LIMITS.noteBody} required />}</Field> : <p>{T.noRecord}</p>)}
      {family === 'complete' && <Field label={T.task}>{props => <select {...props} value={taskId} onChange={event => setTaskId(event.target.value)} required><option value="">{T.choose}</option>{tasks.map(task => <option key={task.id} value={task.id}>{task.title}</option>)}</select>}</Field>}
      {partial && <p>{T.partial}</p>}<Button type="submit" disabled={locked || loading || family === 'note' && !record}>{T.prepare}</Button>
    </fieldset></form>
    {busy && <p role="status">{T.busy}</p>}{notice && <p role="alert">{notice}</p>}{unknown && <p role="status">{T.unknown}</p>}
    {result && !unknown && <p role="status">{T.status[result.status]}</p>}
    {preview && fields && <section aria-label={T.preview}><h4>{T.preview}</h4><dl>{Object.entries(fields).map(([key, value]) => <div key={key}><dt>{T.fields[key as keyof typeof T.fields]}</dt><dd>{value ?? '—'}</dd></div>)}
      <dt>{T.expires}</dt><dd>{preview.expiresAtUtc}</dd><dt>{T.hash}</dt><dd>{preview.previewHash}</dd></dl>
      {(preview.requiresSecondApproval || preview.requiresStepUp) && <p>{T.second}</p>}
      {reviewScope === 'own' && result?.status === 'Previewed' && !unknown && <><Button type="button" disabled={busy || storageFailed} onClick={() => void act('approve')}>{T.approve}</Button><Button type="button" disabled={busy || storageFailed} onClick={() => void act('reject')}>{T.reject}</Button></>}
      <Field label={T.shareReference}>{props => <input {...props} readOnly value={preview.previewId} />}</Field>
      {reviewScope === 'second' && result?.status === 'Approved' && !unknown && <form onSubmit={event => { event.preventDefault(); void act('second-approve') }}><fieldset disabled={busy || storageFailed}>
        <Field label={T.password}>{props => <input {...props} type="password" autoComplete="current-password" value={password} onChange={event => setPassword(event.target.value)} />}</Field>
        <Button type="submit" disabled={!password}>{T.secondApprove}</Button>
      </fieldset></form>}
      {reviewScope === 'own' && (result?.status === 'Approved' || result?.status === 'SecondApproved') && !unknown && <Button type="button" disabled={busy || storageFailed || (preview.requiresSecondApproval || preview.requiresStepUp) && result.status !== 'SecondApproved'} onClick={() => void act('execute')}>{T.execute}</Button>}
    </section>}
    {retainedId && <Button type="button" disabled={busy} onClick={() => void review()}>{T.review}</Button>}
    {result && (terminal(result) || reviewScope === 'second' && result.status === 'SecondApproved') && !unknown && !storageFailed && <Button type="button" onClick={() => { setResult(null); setUnknown(false); setNotice(null); setReviewScope('own'); setPassword(''); setSecondReference(''); setTaskId(''); setRefresh(value => value + 1) }}>{T.reset}</Button>}
  </section>
}
