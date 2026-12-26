import { useRef, useState, type FormEvent } from 'react'
import { Link } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { useShellState } from '../../shell/shellContext'
import { contextKey, contextKeyString, hasCapability, type ShellState } from '../../shell/shellState'
import { StateBlock } from '../../shell/StateBlock'
import { classifyOutcome } from '../../shell/uiState'
import { useAuthBoundary } from '../../shell/useAuthBoundary'
import { Button } from '../../ui/Button'
import { Field } from '../../ui/Field'
import { PRODUCT_CAPABILITY, PRODUCT_DECIDE_PURPOSE_PROFILE_CAPABILITY, PRODUCT_PROPOSE_PURPOSE_PROFILE_CAPABILITY, productDetailPath } from '../capabilities'
import styles from '../ProductDetailPage.module.css'
import { decidePurpose, proposePurpose, type PurposeCommandOutcome } from '../purposeProfile/api'
import { PURPOSE_REASON_MAXIMUM, ROLE_KEYS, type PurchasePurpose, type ProposeRequest, type DecideRequest, type RoleKey } from '../purposeProfile/contract'
import { PURPOSE_TEXT as P } from '../purposeProfile/text'
import { fetchMappingPage } from './api'
import type { MappingRow, MissingKey } from './contract'
import { proposalFor } from './proposal'
import { MAPPING_TEXT as T } from './text'

// eslint-disable-next-line no-control-regex -- a reason may not carry control characters (server rule).
const CONTROL = /[\u0000-\u001f\u007f-\u009f]/
const canonical = (text: string) => { const value = text.trim(); return value !== '' && value.length <= PURPOSE_REASON_MAXIMUM && !CONTROL.test(value) ? value : null }
const purposeLabel = (value: PurchasePurpose) => value === 1 ? P.purposeProduction : value === 2 ? P.purposeTrade : P.purposeDecide
const MISSING_LABEL: Record<MissingKey, string> = { defaultPurchasePurpose: T.missingDefault, workCenters: T.missingCenters }
const QUANTITY_COLUMNS = [T.rawMaterial, T.inProgress, T.finished, T.trade, T.inReview] as const

/** One stored attempt per card: the same key and body are re-sent while the outcome is unknown (never a new key). */
type Attempt =
  | { readonly kind: 'propose'; readonly productId: string; readonly key: string; readonly body: ProposeRequest; readonly outcome: PurposeCommandOutcome | null }
  | { readonly kind: 'decide'; readonly productId: string; readonly proposalId: string; readonly key: string; readonly body: DecideRequest; readonly outcome: PurposeCommandOutcome | null }

export function PurposeMappingPage() {
  const shell = useShellState()
  const context = contextKey(shell)
  const company = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  if (context === null || company === null) return <StateBlock subject={T.subject} state={{ kind: 'no-authorized-company' }} />
  if (!hasCapability(shell, PRODUCT_CAPABILITY.productsList)) return <StateBlock subject={T.subject} state={{ kind: 'forbidden' }} />
  const canPropose = hasCapability(shell, PRODUCT_PROPOSE_PURPOSE_PROFILE_CAPABILITY)
  const canDecide = hasCapability(shell, PRODUCT_DECIDE_PURPOSE_PROFILE_CAPABILITY)
  const namespace = contextKeyString(context)
  return <MappingList key={JSON.stringify([namespace, shell.sessionEpoch, shell.routeEntryGeneration, shell.requestFenceGeneration, canPropose, canDecide])}
    companyId={company} namespace={namespace} shell={shell} canPropose={canPropose} canDecide={canDecide} />
}

function MappingList({ companyId, namespace, shell, canPropose, canDecide }: {
  readonly companyId: string; readonly namespace: string; readonly shell: ShellState; readonly canPropose: boolean; readonly canDecide: boolean
}) {
  const boundary = useAuthBoundary()
  const [cursors, setCursors] = useState<readonly (string | null)[]>([null])
  const after = cursors[cursors.length - 1]
  const [selected, setSelected] = useState<ReadonlySet<string>>(new Set())
  const [purpose, setPurpose] = useState<PurchasePurpose | ''>('')
  const [reason, setReason] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [attempts, setAttempts] = useState<readonly Attempt[]>([])
  const [sending, setSending] = useState(false)
  const [skipped, setSkipped] = useState<ReadonlySet<string>>(new Set())
  const sendingRef = useRef(false)
  const query = useQuery({
    queryKey: [namespace, shell.routeEntryGeneration, shell.requestFenceGeneration, 'product-purpose-mapping', after],
    retry: false, staleTime: 0, refetchOnMount: 'always',
    queryFn: async ({ signal }) => {
      const security = boundary.capture()
      const result = await fetchMappingPage(companyId, after, signal)
      if (result.type === 'http') boundary.report(result.status, security)
      return result
    },
  })
  const page = query.data?.type === 'ok-single' && !query.isFetching ? query.data.data : null
  const rows = page?.items ?? []
  const attemptOf = (productId: string) => attempts.find((attempt) => attempt.productId === productId) ?? null

  async function run(list: readonly Attempt[]) {
    if (sendingRef.current || list.length === 0) return
    sendingRef.current = true; setSending(true)
    const done: Attempt[] = []
    let stopped = false
    for (const attempt of list) {
      // inceleme: a 401/403 stops the loop; the rest stay unsent (outcome null) and can be sent again later.
      if (stopped) { done.push({ ...attempt, outcome: null }); continue }
      const security = boundary.capture()
      const outcome = attempt.kind === 'propose'
        ? await proposePurpose(companyId, attempt.productId, attempt.body, attempt.key)
        : await decidePurpose(companyId, attempt.productId, attempt.proposalId, attempt.body, attempt.key)
      if (outcome.type === 'refused') boundary.report(outcome.status, security)
      if (outcome.type === 'refused' && (outcome.status === 401 || outcome.status === 403)) stopped = true
      done.push({ ...attempt, outcome })
    }
    sendingRef.current = false; setSending(false)
    // An unclear attempt of another card is never dropped by a new action: its key is the only safe way to send it again.
    setAttempts((current) => [...current.filter((old) => !done.some((item) => item.productId === old.productId)), ...done])
    if (done.some((attempt) => attempt.outcome !== null && attempt.outcome.type !== 'unknown')) { setSelected(new Set()); void query.refetch() }
  }

  /** A card with an unclear attempt waits for that attempt to be sent again (same key); no second key is made for it. */
  const unclearFor = (productId: string) => attempts.some((attempt) => attempt.productId === productId && attempt.outcome?.type === 'unknown')

  function propose(event: FormEvent) {
    event.preventDefault()
    const text = canonical(reason)
    const chosen = rows.filter((row) => selected.has(row.productId))
    if (!canPropose || purpose === '' || text === null || chosen.length === 0) { setError(T.required); return }
    const prepared = chosen.map((row) => ({ row, request: proposalFor(row, purpose, text) }))
    const blocked = prepared.find((item) => typeof item.request === 'string')
    if (blocked !== undefined) { setError(`${blocked.row.code}: ${blocked.request === 'purposeNotAllowed' ? T.purposeNotAllowed : T.notProposable}`); return }
    setError(null)
    setSkipped(new Set(prepared.filter(({ row }) => unclearFor(row.productId)).map(({ row }) => row.productId)))
    void run(prepared.filter(({ row }) => !unclearFor(row.productId)).map(({ row, request }) => ({ kind: 'propose', productId: row.productId,
      key: crypto.randomUUID(), body: request as ProposeRequest, outcome: null })))
  }

  function decide(decision: 1 | 2) {
    const text = canonical(reason)
    // D P2: only a proposal whose content is on the screen is approved; the server refuses a stale one (409).
    const picked = rows.filter((row) => selected.has(row.productId))
    const chosen = picked.filter((row) => row.pending !== null && !unclearFor(row.productId))
    if (!canDecide || text === null || chosen.length === 0) { setError(T.decisionRequired); return }
    setError(null)
    // inceleme: a selected card without a proposal (or with an unclear attempt) is named as skipped, not silently dropped.
    setSkipped(new Set(picked.filter((row) => !chosen.includes(row)).map((row) => row.productId)))
    void run(chosen.map((row) => ({ kind: 'decide', productId: row.productId, proposalId: row.pending!.proposalId, key: crypto.randomUUID(),
      body: { decision, reason: text }, outcome: null })))
  }

  const unknown = attempts.filter((attempt) => attempt.outcome === null || attempt.outcome.type === 'unknown')
  const readState = query.isFetching ? { kind: 'initial-loading' as const } : classifyOutcome(query.data ?? { type: 'loading' })
  return <section className={styles.section} aria-labelledby="purpose-mapping-heading">
    <h1 id="purpose-mapping-heading">{T.heading}</h1>
    <p className={styles.note}>{T.intro}</p>
    <p className={styles.note}>{T.unreadableHint}</p>
    {page === null ? <StateBlock subject={T.subject} state={readState} /> : rows.length === 0 ? <p>{T.empty}</p> : <>
      <table aria-label={T.heading}>
        <thead><tr>
          {(canPropose || canDecide) && <th scope="col">{T.select}</th>}
          <th scope="col">{T.code}</th><th scope="col">{T.name}</th><th scope="col">{T.state}</th><th scope="col">{T.purpose}</th>
          <th scope="col">{T.workCenters}</th><th scope="col">{T.accounts}</th><th scope="col">{T.missing}</th><th scope="col">{T.pending}</th>
          {QUANTITY_COLUMNS.map((label) => <th scope="col" key={label}>{`${label} — ${T.quantities}`}</th>)}
          <th scope="col">{T.openCard}</th>
        </tr></thead>
        <tbody>{rows.map((row) => {
          const attempt = attemptOf(row.productId)
          return <tr key={row.productId}>
            {(canPropose || canDecide) && <td><input type="checkbox" aria-label={`${T.select}: ${row.code}`} checked={selected.has(row.productId)}
              disabled={sending} onChange={(event) => setSelected((current) => {
                const next = new Set(current); if (event.target.checked) next.add(row.productId); else next.delete(row.productId); return next })} /></td>}
            <td>{row.code}</td><td>{row.name}</td><td>{row.isDraft ? T.draft : T.active}</td>
            <td>{row.defaultPurchasePurpose === null ? P.unsetShort : purposeLabel(row.defaultPurchasePurpose)}</td>
            <td>{row.workCenters.length}</td><td>{T.unreadable}</td>
            <td>{row.missing.length === 0 ? T.none : row.missing.map((key) => MISSING_LABEL[key]).join(', ')}</td>
            <td>{row.pending === null ? T.none : <ProposalSummary row={row} />}
              {attempt !== null && <span role="status"> ({attemptText(attempt, row)})</span>}
              {attempt === null && skipped.has(row.productId) && <span role="status"> ({T.rowSkipped})</span>}</td>
            {QUANTITY_COLUMNS.map((label) => <td key={label}>{T.unreadable}</td>)}
            <td><Link to={productDetailPath(row.productId)}>{T.openCard}</Link></td>
          </tr>
        })}</tbody>
      </table>
      <p>
        {cursors.length > 1 && <Button type="button" onClick={() => { setSelected(new Set()); setCursors([null]) }}>{T.first}</Button>}
        {page.nextAfter !== null && <Button type="button" onClick={() => { setSelected(new Set()); setCursors((current) => [...current, page.nextAfter]) }}>{T.more}</Button>}
      </p>
    </>}
    {!canPropose && !canDecide ? <p className={styles.note}>{T.readOnly}</p> : <form onSubmit={propose} aria-label={T.bulkPropose}>
      <Field label={T.reason} help={T.reasonHelp}>
        {(props) => <input {...props} value={reason} maxLength={PURPOSE_REASON_MAXIMUM} onChange={(event) => setReason(event.target.value)} />}
      </Field>
      {canPropose && <fieldset><legend>{T.bulkPropose}</legend>
        <label>{P.purpose}
          <select value={purpose} onChange={(event) => setPurpose(event.target.value === '' ? '' : Number(event.target.value) as PurchasePurpose)}>
            <option value="">{P.unsetShort}</option>
            {([1, 2, 3] as const).map((value) => <option key={value} value={value}>{purposeLabel(value)}</option>)}
          </select>
        </label>
        <p className={styles.note}>{P.workCentersKept}</p>
        <Button type="submit" disabled={sending}>{T.submitPropose}</Button>
      </fieldset>}
      {canDecide && <fieldset><legend>{T.bulkDecide}</legend>
        <Button type="button" disabled={sending || !rows.some((row) => selected.has(row.productId) && row.pending !== null)}
          onClick={() => decide(1)}>{T.approve}</Button>
        <Button type="button" disabled={sending} onClick={() => decide(2)}>{T.reject}</Button>
      </fieldset>}
      {error !== null && <p role="alert">{error}</p>}
      {sending && <p role="status">{P.sending}</p>}
      {unknown.length > 0 && <Button type="button" disabled={sending} onClick={() => void run(unknown)}>{T.retry}</Button>}
    </form>}
  </section>
}

const ROLE_TEXT: Record<RoleKey, string> = { purchasable: P.purchasable, sellable: P.sellable, productionInput: P.productionInput,
  productionOutput: P.productionOutput }

const yesNo = (value: boolean | null) => value === null ? P.unsetShort : value ? P.yes : P.no

/**
 * What a bulk approver approves: the card's roles today and the proposed values, each change written
 * "Evet → Hayır" (the four roles and the resale flag), the purpose, the customer-goods flag and the reason.
 */
function ProposalSummary({ row }: { readonly row: MappingRow }) {
  const proposal = row.pending!
  const profile = proposal.profile
  const today = ROLE_KEYS.map((key) => `${ROLE_TEXT[key]} ${yesNo(row.roles[key])}`)
  const changes = [
    ...ROLE_KEYS.filter((key) => row.roles[key] !== profile.roles[key])
      .map((key) => `${ROLE_TEXT[key]}: ${yesNo(row.roles[key])} → ${yesNo(profile.roles[key])}`),
    ...(row.boughtForResale !== profile.boughtForResale ? [`${P.boughtForResale}: ${yesNo(row.boughtForResale)} → ${yesNo(profile.boughtForResale)}`] : []),
  ]
  return <div aria-label={`${P.pending}: ${row.code}`}>
    <p>{T.rolesToday}: {today.join(', ')} · {P.boughtForResale} {yesNo(row.boughtForResale)}</p>
    <p>{T.changes}: {changes.length === 0 ? T.none : changes.join('; ')}</p>
    <p>{P.purpose}: {purposeLabel(profile.defaultPurchasePurpose)}</p>
    {/* inceleme (26 Dec): the customer-goods flag is approved too, so it is always shown, Yes or No. */}
    <p>{P.customerGoodsProcessing}: {profile.customerGoodsProcessing ? P.yes : P.no}</p>
    <p>{P.proposedReason}: {proposal.reason}</p>
  </div>
}

const REFUSAL_TEXT: Record<string, string> = {
  product_purpose_profile_self_decision: P.selfDecision,
  product_purpose_profile_pending_exists: P.pendingExists,
  product_purpose_profile_role_derived: P.derivedRole,
  product_purpose_profile_work_centers_not_supported: P.workCentersNotSupported,
  product_purpose_profile_purchase_purpose_mismatch: P.purposeMismatch,
  product_purpose_profile_resale_requires_purchasable_and_sellable: P.resaleRequiresPurchasableAndSellable,
  product_purpose_profile_card_is_draft: P.draftCard,
  product_purpose_profile_already_decided: T.alreadyDecided,
  product_purpose_profile_version_conflict: T.versionConflict,
  product_purpose_profile_proposal_not_found: T.proposalGone,
}

/** inceleme: what happened to this card, in words: done, not done and why, still waiting, or unclear. */
function attemptText(attempt: Attempt, row: MappingRow): string {
  const outcome = attempt.outcome
  if (outcome === null) return T.rowNotSent
  if (outcome.type === 'unknown') return T.rowUnknown
  if (outcome.type === 'applied') {
    if (attempt.kind === 'propose') return outcome.data.isReplay ? T.rowReplayed : T.rowSent
    if (outcome.data.profile.pending !== null) return T.rowWaiting
    return attempt.body.decision === 1 ? T.rowApproved : T.rowRejected
  }
  const reason = outcome.status === 403 ? T.forbidden : outcome.status === 401 ? T.signedOut
    : (outcome.code === null ? undefined : REFUSAL_TEXT[outcome.code]) ?? T.unknownReason
  // Someone else decided: the card read again tells whether it still waits.
  const state = row.pending !== null ? ` — ${T.rowWaiting}` : ''
  return `${outcome.terminalReplay ? T.storedAnswer : ''}${T.rowNotDone}: ${reason}${state}`
}
