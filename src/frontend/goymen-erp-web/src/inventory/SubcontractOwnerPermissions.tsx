import { useId, useState, type ReactNode } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router'
import { fetchCounterpartyDetail } from '../cari/detailApi'
import { serviceOrderPath } from '../purchasing/serviceOrderContract'
import { poolNotice, usePoolAttempt } from '../sales/poolAttempt'
import { parseQuantityInput } from '../sales/wirePrimitives'
import { CAPABILITY } from '../shell/capabilities'
import { StateBlock } from '../shell/StateBlock'
import { useShellState } from '../shell/shellContext'
import { hasCapability } from '../shell/shellState'
import { classifyOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { Field } from '../ui/Field'
import styles from './inventory.module.css'
import { fetchOwnerPermissions, fetchWaitingOwnerPermissions, OWNER_PERMISSION_DECIDE_CAPABILITY, OWNER_PERMISSION_WRITE_CAPABILITY, ownerPermissionCommandPath,
  sendOwnerPermissionCommand, type OwnerPermission, type OwnerPermissionCommand } from './subcontractOwnerPermissionApi'
import { OWNER_PERMISSION_TEXT as T } from './subcontractOwnerPermissionText'
import type { SubcontractShipmentOwner } from './subcontractShipmentApi'

/** A customer by its code and name; without them the user is told so and never sees an internal id. */
function PartyNameText({ companyId, partyId }: { readonly companyId: string; readonly partyId: string }) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const canRead = hasCapability(shell, CAPABILITY.cariPartiesDetail)
  const query = useQuery({ queryKey: ['inventory-party-name', companyId, partyId, shell.sessionEpoch, shell.routeEntryGeneration], enabled: canRead, retry: false,
    queryFn: async ({ signal }) => {
      const security = boundary.capture()
      const result = await fetchCounterpartyDetail(partyId, companyId, signal)
      if (result.type === 'http') boundary.report(result.status, security)
      return result
    } })
  if (!canRead) return <>{T.partyNoRead}</>
  if (query.isPending) return <>{T.partyLoading}</>
  return query.data?.type === 'ok-single' ? <>{query.data.data.code} · {query.data.data.legalName}</> : <>{T.partyUnread}</>
}

function useOwnerPermissionAttempt(scope: string, onDone: () => void) {
  const boundary = useAuthBoundary()
  return usePoolAttempt<OwnerPermissionCommand, OwnerPermission>(scope, async (snapshot) => {
    const security = boundary.capture()
    const outcome = await sendOwnerPermissionCommand(snapshot.payload, { companyId: snapshot.companyId, idempotencyKey: snapshot.key })
    if (outcome.type === 'http') boundary.report(outcome.status, security)
    return outcome
  }, (next) => { if (next.phase === 'completed') onDone() }, { values: null })
}
type Attempt = ReturnType<typeof useOwnerPermissionAttempt>
const send = (attempt: Attempt, command: OwnerPermissionCommand) => {
  if (attempt.frozen) return
  if (attempt.state.phase === 'completed' || attempt.state.phase === 'failed') attempt.reset()
  attempt.submit(ownerPermissionCommandPath(command), command)
}

function Notice({ attempt }: { readonly attempt: Attempt }) {
  const notice = poolNotice(attempt.state, { noun: T.subject, onRecord: true, blockedChange: attempt.blockedChange, completed: T.done })
  const refusal = attempt.state.phase === 'failed' && attempt.state.unresolvedSince === undefined ? T.refusal(attempt.state.problem?.code) : null
  return <>{refusal !== null ? <p role="alert">{refusal}</p> : notice === null ? null : <p role={notice.role}>{notice.message}</p>}
    {notice?.offerRetry ? <div className={styles.actions}><Button type="button" onClick={attempt.retry}>{T.retry}</Button>
      <Button type="button" onClick={attempt.leave}>{T.leave}</Button></div> : null}</>
}

function PermissionTable({ companyId, caption, items, action }: {
  readonly companyId: string; readonly caption: string; readonly items: readonly OwnerPermission[]; readonly action?: (item: OwnerPermission) => ReactNode
}) {
  return <div className={styles.tableWrap}><table><caption>{caption}</caption>
    <thead><tr>{[T.customer, T.quantity, T.document, T.reason, ...(action === undefined ? [T.status] : [T.order, T.action])].map((name) => <th key={name} scope="col">{name}</th>)}</tr></thead>
    <tbody>{items.map((item) => <tr key={item.permissionId}>
      <th scope="row"><PartyNameText companyId={companyId} partyId={item.ownerPartyId} /></th><td>{T.kg(item.quantityKg)}</td><td>{item.document ?? '—'}</td><td>{item.reason}</td>
      {action === undefined ? <td>{T.statusName(item.status)}{item.decisionReason === null ? null : <><br />{item.decisionReason}</>}</td>
        : <><td><Link to={serviceOrderPath(item.subcontractOrderId)}>{T.openOrder}</Link></td><td>{action(item)}</td></>}
    </tr>)}</tbody></table></div>
}

/** On a shipment: what each customer permitted for this order, and a permission that is still missing. */
export function ShipmentOwnerPermissions({ companyId, orderId, owners, onChanged }: {
  readonly companyId: string; readonly orderId: string; readonly owners: readonly SubcontractShipmentOwner[]; readonly onChanged: () => void
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const id = useId()
  const [draft, setDraft] = useState({ owner: '', kilograms: '', document: '', reason: '' })
  const [invalid, setInvalid] = useState(false)
  const query = useQuery({ queryKey: ['subcontract-owner-permissions', companyId, orderId, shell.sessionEpoch, shell.routeEntryGeneration], enabled: owners.length > 0, retry: false,
    queryFn: async ({ signal }) => {
      const security = boundary.capture()
      const outcome = await fetchOwnerPermissions(companyId, orderId, signal)
      if (outcome.type === 'http') boundary.report(outcome.status, security)
      return outcome
    } })
  const attempt = useOwnerPermissionAttempt('inventory.subcontract-owner-permission.record', () => {
    setDraft({ owner: '', kilograms: '', document: '', reason: '' }); void query.refetch(); onChanged()
  })
  if (owners.length === 0) return null
  // This stands inside the dispatch form, so it is not a form of its own and Enter must not send the goods.
  function record() {
    const kilograms = parseQuantityInput(draft.kilograms)
    const reason = draft.reason.trim()
    const owner = owners.length === 1 ? owners[0]!.ownerPartyId : draft.owner
    const valid = owner !== '' && kilograms.ok && kilograms.value !== '0' && reason !== ''
    setInvalid(!valid)
    if (valid) send(attempt, { kind: 'record', body: { permissionId: crypto.randomUUID(), subcontractOrderId: orderId, ownerPartyId: owner, quantityKg: kilograms.value,
      document: draft.document.trim() === '' ? null : draft.document.trim(), reason } })
  }
  const set = (patch: Partial<typeof draft>) => setDraft((current) => ({ ...current, ...patch }))
  return <section aria-labelledby={id}><h4 id={id}>{T.heading}</h4><p>{T.help}</p>
    <div className={styles.tableWrap}><table><caption>{T.caption}</caption>
      <thead><tr>{[T.customer, T.permitted, T.waiting, T.sent, T.sending, T.missing].map((name) => <th key={name} scope="col">{name}</th>)}</tr></thead>
      <tbody>{owners.map((owner) => <tr key={owner.ownerPartyId}><th scope="row"><PartyNameText companyId={companyId} partyId={owner.ownerPartyId} /></th>
        {[owner.permittedKg, owner.waitingKg, owner.previouslySentKg, owner.sendingKg, owner.missingKg].map((value, index) => <td key={index}>{T.kg(value)}</td>)}</tr>)}</tbody></table></div>
    {owners.every((owner) => owner.missingKg === '0') ? <p role="status">{T.covered}</p> : <p role="alert">{T.notCovered}</p>}
    {query.data?.type !== 'ok-single' ? <StateBlock subject={T.subject} onRetry={() => void query.refetch()}
      state={query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })} />
      : query.data.data.items.length === 0 ? <p>{T.none}</p> : <>{query.data.data.windowFull ? <p role="status">{T.windowFull}</p> : null}
        <PermissionTable companyId={companyId} caption={T.listCaption} items={query.data.data.items} /></>}
    <Notice attempt={attempt} />
    {!hasCapability(shell, OWNER_PERMISSION_WRITE_CAPABILITY) ? null : <fieldset disabled={attempt.frozen}
      onKeyDown={(event) => { if (event.key === 'Enter' && event.target instanceof HTMLInputElement) event.preventDefault() }}><legend>{T.record}</legend>
      {owners.length === 1 ? null : <Field label={T.customer}>{(control) => <select {...control} value={draft.owner} onChange={(event) => set({ owner: event.target.value })}>
        <option value="">{T.choose}</option>
        {owners.map((owner) => <option key={owner.ownerPartyId} value={owner.ownerPartyId}><PartyNameText companyId={companyId} partyId={owner.ownerPartyId} /></option>)}</select>}</Field>}
      <Field label={T.quantity}>{(control) => <input {...control} inputMode="decimal" value={draft.kilograms} onChange={(event) => set({ kilograms: event.target.value })} />}</Field>
      <Field label={T.document}>{(control) => <input {...control} maxLength={128} value={draft.document} onChange={(event) => set({ document: event.target.value })} />}</Field>
      <Field label={T.reason}>{(control) => <textarea {...control} maxLength={1000} value={draft.reason} onChange={(event) => set({ reason: event.target.value })} />}</Field>
      {invalid ? <p role="alert">{T.invalid}</p> : null}
      <Button type="button" onClick={record}>{T.save}</Button></fieldset>}
  </section>
}

/** For whoever approves subcontract orders: the permissions that wait, of one order or of all. */
export function WaitingOwnerPermissions({ companyId, orderId }: { readonly companyId: string; readonly orderId?: string }) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const id = useId()
  const canDecide = hasCapability(shell, OWNER_PERMISSION_DECIDE_CAPABILITY)
  const query = useQuery({ queryKey: ['subcontract-owner-permissions-waiting', companyId, shell.sessionEpoch, shell.routeEntryGeneration], enabled: canDecide, retry: false,
    queryFn: async ({ signal }) => {
      const security = boundary.capture()
      const outcome = await fetchWaitingOwnerPermissions(companyId, signal)
      if (outcome.type === 'http') boundary.report(outcome.status, security)
      return outcome
    } })
  const attempt = useOwnerPermissionAttempt('inventory.subcontract-owner-permission.decide', () => void query.refetch())
  if (!canDecide) return null
  const items = query.data?.type === 'ok-single' ? query.data.data.items.filter((item) => orderId === undefined || item.subcontractOrderId.toLowerCase() === orderId.toLowerCase()) : null
  return <section aria-labelledby={id} className={styles.supplySection}><h2 id={id}>{T.waitingHeading}</h2><p>{T.help}</p><Notice attempt={attempt} />
    {items === null ? <StateBlock subject={T.subject} onRetry={() => void query.refetch()}
      state={query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })} />
      : items.length === 0 ? <p>{T.none}</p> : <>{query.data?.type === 'ok-single' && query.data.data.windowFull ? <p role="status">{T.windowFull}</p> : null}
        <PermissionTable companyId={companyId} caption={T.waitingHeading} items={items} action={(item) => item.isOwnRecord ? T.ownRecord
          : <Decision frozen={attempt.frozen} onDecide={(approve, reason) => send(attempt, { kind: 'decide', permissionId: item.permissionId, body: { approve, reason } })} />} /></>}
  </section>
}

function Decision({ frozen, onDecide }: { readonly frozen: boolean; readonly onDecide: (approve: boolean, reason: string) => void }) {
  const [reason, setReason] = useState('')
  return <><input aria-label={T.decisionReason} placeholder={T.decisionReason} maxLength={1000} value={reason} disabled={frozen} onChange={(event) => setReason(event.target.value)} />
    <Button type="button" disabled={frozen || reason.trim() === ''} onClick={() => onDecide(true, reason.trim())}>{T.approve}</Button>
    <Button type="button" disabled={frozen || reason.trim() === ''} onClick={() => onDecide(false, reason.trim())}>{T.reject}</Button></>
}
