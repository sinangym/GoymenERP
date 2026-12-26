import { useLayoutEffect, useRef, useState, useSyncExternalStore, type FormEvent } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useShellState } from '../../shell/shellContext'
import { contextKey, contextKeyString, hasCapability, type ShellState } from '../../shell/shellState'
import { StateBlock } from '../../shell/StateBlock'
import { classifyOutcome } from '../../shell/uiState'
import { useAuthBoundary } from '../../shell/useAuthBoundary'
import { Button } from '../../ui/Button'
import { Field } from '../../ui/Field'
import { PRODUCT_CAPABILITY, PRODUCT_DECIDE_PURPOSE_PROFILE_CAPABILITY, PRODUCT_PROPOSE_PURPOSE_PROFILE_CAPABILITY } from '../capabilities'
import { isBoundUuid } from '../wireGuards'
import styles from '../ProductDetailPage.module.css'
import { decidePurpose, fetchPurpose, proposePurpose } from './api'
import {
  beginPurposeAttempt, finishPurposeAttempt, leavePurposeAttempt, purposeAttempt, purposeAttemptFrozen, purposeBinding,
  subscribePurposeAttempt, type PurposeCommandRequest,
} from './attempt'
import {
  PURPOSE_REASON_MAXIMUM, ROLE_KEYS, allowedClasses, purposeRule, samePurposeId, type PurchasePurpose, type PurposeProfile, type PurposeRoles,
  type PurposeView, type RoleKey,
} from './contract'
import { PURPOSE_TEXT as T } from './text'

// eslint-disable-next-line no-control-regex -- a reason may not carry control characters (server rule).
const CONTROL = /[\u0000-\u001f\u007f-\u009f]/
const canonical = (text: string) => { const value = text.trim(); return value !== '' && value.length <= PURPOSE_REASON_MAXIMUM && !CONTROL.test(value) ? value : null }
const ROLE_LABEL: Record<RoleKey, string> = {
  purchasable: T.purchasable, sellable: T.sellable, productionInput: T.productionInput, productionOutput: T.productionOutput,
}
const REFUSAL_TEXT: Record<string, string> = {
  product_purpose_profile_self_decision: T.selfDecision,
  product_purpose_profile_pending_exists: T.pendingExists,
  product_purpose_profile_role_derived: T.derivedRole,
  product_purpose_profile_work_centers_not_supported: T.workCentersNotSupported,
  product_purpose_profile_purchase_purpose_mismatch: T.purposeMismatch,
  product_purpose_profile_resale_requires_purchasable_and_sellable: T.resaleRequiresPurchasableAndSellable,
  product_purpose_profile_card_is_draft: T.draftCard,
}
/** V6 / B (26 Dec): an unevaluated role is never turned into "Hayır" silently; the form and the decision name them. */
const becomesNo = (current: PurposeRoles, proposed: { readonly [K in RoleKey]: boolean | null }) =>
  ROLE_KEYS.filter((key) => current[key] === null && proposed[key] === false)
function BecomesNo({ keys }: { readonly keys: readonly RoleKey[] }) {
  return keys.length === 0 ? null : <p role="status" className={styles.note}>{T.savedAsNo}{keys.map((key) => ROLE_LABEL[key]).join(', ')}</p>
}
const purposeLabel = (value: PurchasePurpose) => value === 1 ? T.purposeProduction : value === 2 ? T.purposeTrade : T.purposeDecide

export function PurposeProfilePanel({ companyId, productId, queryNamespace }: {
  readonly companyId: string; readonly productId: string; readonly queryNamespace: string
}) {
  const shell = useShellState()
  const context = contextKey(shell)
  const actualCompany = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  if (context === null || actualCompany === null) return <StateBlock subject={T.subject} state={{ kind: 'no-authorized-company' }} />
  if (!hasCapability(shell, PRODUCT_CAPABILITY.productsDetail)) return <StateBlock subject={T.subject} state={{ kind: 'forbidden' }} />
  if (!isBoundUuid(companyId) || !isBoundUuid(productId) || !samePurposeId(companyId, actualCompany) || queryNamespace !== contextKeyString(context)) {
    return <StateBlock subject={T.subject} state={{ kind: 'stale-rejected' }} />
  }
  const canPropose = hasCapability(shell, PRODUCT_PROPOSE_PURPOSE_PROFILE_CAPABILITY)
  const canDecide = hasCapability(shell, PRODUCT_DECIDE_PURPOSE_PROFILE_CAPABILITY)
  return <PurposePanel key={JSON.stringify([queryNamespace, shell.sessionEpoch, shell.routeEntryGeneration, shell.requestFenceGeneration, canPropose, canDecide, productId])}
    companyId={companyId} productId={productId} namespace={queryNamespace} shell={shell} canPropose={canPropose} canDecide={canDecide} />
}

function PurposePanel({ companyId, productId, namespace, shell, canPropose, canDecide }: {
  readonly companyId: string; readonly productId: string; readonly namespace: string; readonly shell: ShellState
  readonly canPropose: boolean; readonly canDecide: boolean
}) {
  const boundary = useAuthBoundary()
  const queryClient = useQueryClient()
  const binding = purposeBinding(shell, productId)
  const attempt = useSyncExternalStore((listener) => subscribePurposeAttempt(binding, listener), () => purposeAttempt(binding), () => purposeAttempt(null))
  const frozen = purposeAttemptFrozen(attempt)
  const alive = useRef(false)
  const [editing, setEditing] = useState(false)
  useLayoutEffect(() => {
    alive.current = true
    return () => { alive.current = false; leavePurposeAttempt(binding) }
  }, [binding])
  const query = useQuery({
    queryKey: [namespace, shell.routeEntryGeneration, shell.requestFenceGeneration, 'product-purpose-profile', productId],
    retry: false, staleTime: 0, refetchOnMount: 'always',
    queryFn: async ({ signal }) => {
      const security = boundary.capture()
      const result = await fetchPurpose(companyId, productId, signal)
      if (result.type === 'http') boundary.report(result.status, security)
      return result
    },
  })
  const allowed = (request: PurposeCommandRequest) => request.kind === 'propose' ? canPropose : canDecide
  async function send(request: PurposeCommandRequest) {
    if (!allowed(request)) return
    const snapshot = beginPurposeAttempt(binding, companyId, productId, request)
    if (snapshot === null) return
    const security = boundary.capture()
    const result = snapshot.request.kind === 'propose'
      ? await proposePurpose(snapshot.companyId, snapshot.productId, snapshot.request.body, snapshot.key)
      : await decidePurpose(snapshot.companyId, snapshot.productId, snapshot.request.proposalId, snapshot.request.body, snapshot.key)
    if (result.type === 'refused') boundary.report(result.status, security)
    if (!alive.current) return
    finishPurposeAttempt(snapshot, result)
    if (result.type === 'applied') {
      void queryClient.invalidateQueries({ queryKey: [namespace, shell.routeEntryGeneration, 'product-history', productId], exact: true })
    }
    if (result.type === 'applied' || (result.type === 'refused' && (result.status === 409 || result.status === 404)
      && !purposeAttemptFrozen(purposeAttempt(binding)))) {
      setEditing(false)
      void query.refetch()
    }
  }
  const view = query.data?.type === 'ok-single' && !query.isFetching ? query.data.data : null
  const readState = query.isFetching ? { kind: 'initial-loading' as const } : classifyOutcome(query.data ?? { type: 'loading' })
  const userId = shell.activeContext?.userId ?? null
  const refusal = attempt.phase === 'failed' && !attempt.unresolved ? attempt : null
  return <section className={styles.section} aria-labelledby={`purpose-heading-${productId}`}>
    <h2 id={`purpose-heading-${productId}`}>{T.heading}</h2>
    <p className={styles.note}>{T.shared}</p>
    {attempt.phase === 'sending' ? <p role="status">{T.sending}</p> : null}
    {attempt.phase === 'completed' ? <p role="status" className={styles.activationSuccess}>{attempt.result.isReplay ? T.replayed : T.saved}</p> : null}
    {attempt.phase === 'unknown' || (attempt.phase === 'failed' && attempt.unresolved) ? <div>
      <p role="alert">{T.unknown}</p>
      <StateBlock subject={T.subject} state={attempt.phase === 'unknown' ? { kind: attempt.reason } : classifyOutcome({ type: 'http', status: attempt.status })} />
      {attempt.phase === 'failed' ? <p>{T.unknownRefusal}</p> : null}
      {allowed(attempt.snapshot.request) ? <Button type="button" onClick={() => void send(attempt.snapshot.request)}>{T.retry}</Button> : <p>{T.restoreAuthority}</p>}
    </div> : null}
    {refusal !== null ? (
      refusal.code !== null && REFUSAL_TEXT[refusal.code] !== undefined ? <p role="alert" className={styles.fieldError}>{REFUSAL_TEXT[refusal.code]}</p>
        : refusal.status === 400 || refusal.status === 422 ? <p role="alert" className={styles.fieldError}>{T.refused}</p>
        : <StateBlock subject={T.subject} state={classifyOutcome({ type: 'http', status: refusal.status })} />
    ) : null}
    {view === null ? <StateBlock subject={T.subject} state={readState} onRetry={() => void query.refetch()} /> : <>
      <CurrentFacts view={view} />
      {view.isDraft ? <p className={styles.note}>{T.draftCard}</p> : null}
      {view.pending !== null ? <div aria-label={T.pending}>
        <h3>{T.pending}</h3>
        <ProposalFacts profile={view.pending.profile} />
        <BecomesNo keys={becomesNo(view.roles, view.pending.profile.roles)} />
        <p><strong>{T.proposedReason}:</strong> {view.pending.reason}</p>
        {userId !== null && samePurposeId(view.pending.proposedBy, userId) ? <p className={styles.note}>{T.ownProposal}</p>
          : canDecide ? <DecisionForm key={view.pending.proposalId} frozen={frozen}
            onDecide={(decision, reason) => void send({ kind: 'decide', proposalId: view.pending!.proposalId, body: { decision, reason } })} />
            : null}
      </div> : null}
      {!canPropose && !canDecide ? <p className={styles.note}>{T.readOnly}</p> : null}
      {canPropose && view.pending === null && !view.isDraft ? editing
        ? <ProposalForm key={JSON.stringify([view.productVersion, view.profileVersion])} view={view} frozen={frozen}
          onPropose={(body) => void send({ kind: 'propose', body })} onCancel={() => setEditing(false)} />
        : <Button type="button" disabled={frozen} onClick={() => setEditing(true)}>{T.propose}</Button> : null}
    </>}
  </section>
}

function RoleFacts({ roles }: { readonly roles: PurposeRoles }) {
  return <>{ROLE_KEYS.map((key) => <div key={key}><dt>{ROLE_LABEL[key]}</dt><dd>{roles[key] === null ? T.notEvaluated : roles[key] ? T.yes : T.no}</dd></div>)}</>
}

function CurrentFacts({ view }: { readonly view: PurposeView }) {
  return <dl>
    <RoleFacts roles={view.roles} />
    <div><dt>{T.boughtForResale}</dt><dd>{view.boughtForResale === null ? T.unsetShort : view.boughtForResale ? T.yes : T.no}</dd></div>
    <div><dt>{T.customerGoodsProcessing}</dt><dd>{view.customerGoodsProcessing === null ? T.unsetShort : view.customerGoodsProcessing ? T.yes : T.no}</dd></div>
    <div><dt>{T.purpose}</dt><dd>{view.defaultPurchasePurpose === null ? T.unset : purposeLabel(view.defaultPurchasePurpose)}</dd></div>
    <div><dt>{T.allowed}</dt><dd>{view.allowedClasses.length === 0 ? T.allowedNone
      : view.allowedClasses.map((value) => value === 1 ? T.classProduction : T.classTrade).join(', ')}</dd></div>
    <div><dt>{T.workCenters}</dt><dd>{view.workCenters.length}</dd></div>
  </dl>
}

function ProposalFacts({ profile }: { readonly profile: PurposeProfile }) {
  return <dl>
    <RoleFacts roles={profile.roles} />
    <div><dt>{T.boughtForResale}</dt><dd>{profile.boughtForResale ? T.yes : T.no}</dd></div>
    <div><dt>{T.customerGoodsProcessing}</dt><dd>{profile.customerGoodsProcessing ? T.yes : T.no}</dd></div>
    <div><dt>{T.purpose}</dt><dd>{purposeLabel(profile.defaultPurchasePurpose)}</dd></div>
    <div><dt>{T.allowed}</dt><dd>{allowedClasses(profile.roles, profile.boughtForResale).length === 0 ? T.allowedNone
      : allowedClasses(profile.roles, profile.boughtForResale).map((value) => value === 1 ? T.classProduction : T.classTrade).join(', ')}</dd></div>
  </dl>
}

function ProposalForm({ view, frozen, onPropose, onCancel }: {
  readonly view: PurposeView; readonly frozen: boolean
  readonly onPropose: (body: Extract<PurposeCommandRequest, { kind: 'propose' }>['body']) => void; readonly onCancel: () => void
}) {
  const [roles, setRoles] = useState<{ [K in RoleKey]: boolean }>(() => ({
    purchasable: view.roles.purchasable === true, sellable: view.roles.sellable === true,
    productionInput: view.roles.productionInput === true, productionOutput: view.roles.productionOutput === true,
  }))
  const [resale, setResale] = useState(view.boughtForResale === true)
  const [customerGoods, setCustomerGoods] = useState(view.customerGoodsProcessing === true)
  const [purpose, setPurpose] = useState(view.defaultPurchasePurpose === null ? '' : String(view.defaultPurchasePurpose))
  const [reason, setReason] = useState('')
  const [error, setError] = useState<string | null>(null)
  // No picker yet: the stored list is carried exactly (the server refuses anything else).
  const workCenters = view.workCenters
  function submit(event: FormEvent) {
    event.preventDefault()
    if (frozen) return
    const chosen = purpose === '1' ? 1 : purpose === '2' ? 2 : purpose === '3' ? 3 : null
    const text = canonical(reason)
    if (chosen === null || text === null) { setError(T.required); return }
    const rule = purposeRule({ roles, boughtForResale: resale, customerGoodsProcessing: customerGoods, defaultPurchasePurpose: chosen, workCenters })
    if (rule !== null) { setError(rule === 'invalid' ? T.refused : T[rule]); return }
    onPropose({ proposalId: crypto.randomUUID(), expectedProductVersion: view.productVersion, expectedProfileVersion: view.profileVersion,
      roles, boughtForResale: resale, customerGoodsProcessing: customerGoods, defaultPurchasePurpose: chosen, workCenters, reason: text })
  }
  return <form aria-label={T.form} onSubmit={submit} className={styles.lifecycleForm}>
    {error === null ? null : <p role="alert" className={styles.fieldError}>{error}</p>}
    <fieldset disabled={frozen}>
      <legend>{T.attributes}</legend>
      {ROLE_KEYS.map((key) => {
        const derived = view.derivedRoles.includes(key)
        return <label key={key}><input type="checkbox" checked={roles[key]} disabled={derived}
          onChange={(event) => { const checked = event.currentTarget.checked; setRoles((current) => ({ ...current, [key]: checked })) }} />
          {' '}{ROLE_LABEL[key]}{derived ? ` (${T.derived})` : ''}</label>
      })}
      <label><input type="checkbox" checked={resale}
        onChange={(event) => { const checked = event.currentTarget.checked; setResale(checked) }} /> {T.boughtForResale}</label>
      <label><input type="checkbox" checked={customerGoods}
        onChange={(event) => { const checked = event.currentTarget.checked; setCustomerGoods(checked) }} /> {T.customerGoodsProcessing}</label>
      <Field label={T.purpose}>{(control) => <select {...control} value={purpose} onChange={(event) => setPurpose(event.currentTarget.value)}>
        <option value="">—</option><option value="1">{T.purposeProduction}</option><option value="2">{T.purposeTrade}</option>
        <option value="3">{T.purposeDecide}</option>
      </select>}</Field>
      <p className={styles.note}>{T.allowedHint}</p>
      {workCenters.length > 0 ? <p className={styles.note}>{T.workCentersKept}</p> : null}
      <BecomesNo keys={becomesNo(view.roles, roles)} />
      <Field label={T.reason} help={T.reasonHelp}>{(control) => <input {...control} type="text" maxLength={PURPOSE_REASON_MAXIMUM}
        value={reason} onChange={(event) => setReason(event.currentTarget.value)} />}</Field>
    </fieldset>
    <div className={styles.lifecycleButtons}>
      <Button type="submit" variant="primary" disabled={frozen}>{T.submit}</Button>
      <Button type="button" disabled={frozen} onClick={onCancel}>{T.cancel}</Button>
    </div>
  </form>
}

function DecisionForm({ frozen, onDecide }: { readonly frozen: boolean; readonly onDecide: (decision: 1 | 2, reason: string) => void }) {
  const [reason, setReason] = useState('')
  const [error, setError] = useState<string | null>(null)
  function decide(decision: 1 | 2) {
    if (frozen) return
    const text = canonical(reason)
    if (text === null) { setError(T.decisionRequired); return }
    onDecide(decision, text)
  }
  return <form aria-label={T.decisionForm} onSubmit={(event) => { event.preventDefault(); decide(1) }} className={styles.lifecycleForm}>
    {error === null ? null : <p role="alert" className={styles.fieldError}>{error}</p>}
    <fieldset disabled={frozen}>
      <Field label={T.decisionReason} help={T.reasonHelp}>{(control) => <input {...control} type="text" maxLength={PURPOSE_REASON_MAXIMUM}
        value={reason} onChange={(event) => setReason(event.currentTarget.value)} />}</Field>
    </fieldset>
    <div className={styles.lifecycleButtons}>
      <Button type="submit" variant="primary" disabled={frozen}>{T.approve}</Button>
      <Button type="button" disabled={frozen} onClick={() => decide(2)}>{T.reject}</Button>
    </div>
  </form>
}
