import { useId, useState } from 'react'
import { Link } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { useShellState } from '../shell/shellContext'
import { capabilityFailClosed, contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useScopedCommandAttempt, type AttemptStatus } from '../settings/useCommandAttempt'
import { Button } from '../ui/Button'
import { WORK_CAPABILITY } from './capabilities'
import { fetchStuckDeliveries, requeueStuckDelivery } from './outboxStuckDeliveriesApi'
import {
  STUCK_DELIVERIES_PAGE_SIZE, STUCK_DELIVERIES_REASON_MAX, STUCK_DELIVERIES_ROUTE, groupByEvent, isRequeueStuckDelivery,
  type StuckDelivery, type StuckDeliveryPage, type WaitingEvent,
} from './outboxStuckDeliveriesContract'
import { STUCK_DELIVERIES_TEXT as T } from './outboxStuckDeliveriesText'
import styles from './Work.module.css'

/**
 * AG-064 "Takılan teslimler" (W-OUTBOX-01): the dispatcher state, the events nobody receives (how many wait, since when) and the
 * stuck deliveries with a single-row "Yeniden işle" (required reason, the shown version as expected version, one
 * Idempotency-Key per attempt). Behind Work's `work.outbox.stuck-deliveries` (permission `work.outbox.requeue`); the server
 * re-authorizes the read and the command. A count the server could not read is "bilinmiyor", never zero.
 */
export function StuckDeliveriesPage() {
  const shell = useShellState()
  const context = contextKey(shell)
  return <StuckDeliveriesBody key={`${context === null ? 'no-context' : contextKeyString(context)}:${shell.routeEntryGeneration}`} />
}

const instantText = (value: string) => new Date(value).toLocaleString('tr-TR')
const Instant = ({ value }: { readonly value: string }) => <time dateTime={value}>{instantText(value)}</time>

function StuckDeliveriesBody() {
  const shell = useShellState()
  const context = contextKey(shell)
  const namespace = context === null ? null : contextKeyString(context)
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  const boundary = useAuthBoundary()
  const [skip, setSkip] = useState(0)
  // The requeued row leaves the "Yeniden işle" form when the list is read again, so the confirmation is kept here.
  const [notice, setNotice] = useState<string | null>(null)
  const query = useQuery({
    queryKey: [namespace, shell.routeEntryGeneration, 'work-outbox-stuck-deliveries', skip],
    enabled: namespace !== null && companyId !== null && !capabilityFailClosed(shell),
    queryFn: async ({ signal }) => {
      const captured = boundary.capture()
      const answer = await fetchStuckDeliveries(companyId!, skip, STUCK_DELIVERIES_PAGE_SIZE, signal)
      if (answer.type === 'http') boundary.report(answer.status, captured)
      return answer
    },
  })
  if (capabilityFailClosed(shell) || companyId === null) return <StateBlock state={{ kind: 'no-authorized-company' }} subject={T.subject} />
  const page = query.data?.type === 'ok-single' ? query.data.data : null
  const refresh = () => void query.refetch()
  // inceleme: the answer is the delivery as it stands; the dispatcher may already have delivered it or failed it again.
  const requeued = (replayed: boolean, row: StuckDelivery) => {
    setNotice(replayed ? T.replayed : row.state === 'Delivered' ? T.requeuedDelivered : row.state === 'Poisoned' ? T.requeuedPoisonedAgain : T.requeued)
    refresh()
  }
  return <section className={styles.page} aria-labelledby="work-outbox-heading">
    <h1 id="work-outbox-heading">{T.heading}</h1>
    <p>{T.scope}</p>
    {notice === null ? null : <p role="status" data-testid="work-outbox-notice">{notice}</p>}
    {page === null
      ? <StateBlock state={query.data === undefined ? { kind: 'initial-loading' } : classifyOutcome(query.data) as RemoteViewState<unknown>}
          subject={T.subject} onRetry={refresh} />
      : <>
          <Dispatcher page={page} />
          <Waiting events={page.unsubscribedEvents} />
          <Stuck page={page} companyId={companyId} refresh={refresh} requeued={requeued} />
          <nav className={styles.actions} aria-label={T.heading}>
            <Button type="button" size="sm" variant="secondary" onClick={refresh}>{T.refresh}</Button>
            <Button type="button" size="sm" variant="secondary" disabled={skip === 0}
              onClick={() => setSkip(Math.max(0, skip - STUCK_DELIVERIES_PAGE_SIZE))}>{T.previous}</Button>
            <Button type="button" size="sm" variant="secondary" disabled={skip + page.items.length >= page.total}
              onClick={() => setSkip(skip + STUCK_DELIVERIES_PAGE_SIZE)}>{T.next}</Button>
          </nav>
        </>}
  </section>
}

function Dispatcher({ page }: { readonly page: StuckDeliveryPage }) {
  const running = page.dispatcherState === 'On'
  return <section className={styles.section} aria-labelledby="work-outbox-dispatcher">
    <h2 id="work-outbox-dispatcher">{T.dispatcherHeading}</h2>
    <p role={running ? 'status' : 'alert'} data-testid="work-outbox-dispatcher-state" data-state={page.dispatcherState}>
      {T.dispatcher[page.dispatcherState]}
    </p>
  </section>
}

function waitingCountText(event: WaitingEvent): string {
  if (event.waitingCount === null) return T.waitingUnknown
  return event.isPartial ? `${T.waitingAtLeast} ${event.waitingCount.toLocaleString('tr-TR')}` : event.waitingCount.toLocaleString('tr-TR')
}

function Waiting({ events }: { readonly events: readonly WaitingEvent[] }) {
  return <section className={styles.section} aria-labelledby="work-outbox-waiting">
    <h2 id="work-outbox-waiting">{T.waitingHeading}</h2>
    {events.length === 0 ? <p>{T.waitingNone}</p> : <ul className={styles.noteList}>{events.map((event) =>
      <li key={`${event.sourceName}|${event.eventType}|${event.schemaVersion}`} data-testid="work-outbox-waiting-event">
        <p className={styles.noteMeta}><code>{event.eventType}</code>{' (v'}{event.schemaVersion}{') · '}{T.source}{' '}<code>{event.sourceName}</code></p>
        <p>{T.waitingCount}: <strong data-testid="work-outbox-waiting-count">{waitingCountText(event)}</strong>{' · '}{T.oldest}{' '}
          {event.oldestOccurredAtUtc === null ? T.oldestUnknown : <Instant value={event.oldestOccurredAtUtc} />}</p>
      </li>)}</ul>}
  </section>
}

interface RowActions { readonly companyId: string; readonly refresh: () => void; readonly requeued: (replayed: boolean, row: StuckDelivery) => void }

function Stuck({ page, ...actions }: { readonly page: StuckDeliveryPage } & RowActions) {
  const whole = page.skip === 0 && page.items.length === page.total
  const groups = groupByEvent(page.items)
  return <section className={styles.section} aria-labelledby="work-outbox-stuck">
    <h2 id="work-outbox-stuck">{T.stuckHeading}</h2>
    <p>{T.stuckTotal} <strong data-testid="work-outbox-stuck-total">{page.total.toLocaleString('tr-TR')}</strong>
      {page.items.length > 0 && !whole ? <>{' · '}{T.pageRange} {page.skip + 1}–{page.skip + page.items.length}</> : null}</p>
    {page.items.length === 0 ? <p>{T.stuckNone}</p> : <>
      <h3>{whole ? T.byEventHeading : T.byEventOnPage}</h3>
      <ul className={styles.noteList}>{groups.map((group) =>
        <li key={`${group.eventType}|${group.schemaVersion}`} data-testid="work-outbox-event-group">
          <code>{group.eventType}</code>{' (v'}{group.schemaVersion}{'): '}<strong>{group.count.toLocaleString('tr-TR')}</strong>{' '}{T.eventCount}
          {' · '}{page.skip === 0 ? T.oldest : T.oldestOnPage}{' '}<Instant value={group.oldestAtUtc} />
        </li>)}</ul>
      <ul className={styles.noteList}>{page.items.map((item) =>
        <li key={`${item.consumerName}|${item.messageId}`} data-testid={`work-outbox-delivery-${item.messageId}`}>
          <Delivery item={item} {...actions} />
        </li>)}</ul>
    </>}
  </section>
}

function Delivery({ item, ...actions }: { readonly item: StuckDelivery } & RowActions) {
  return <>
    <p className={styles.noteMeta}><strong>{T.state[item.state]}</strong>{' · '}<code>{item.eventType}</code>{' (v'}{item.schemaVersion}{')'}</p>
    <p>{T.receiver} <code>{item.consumerName}</code>{' · '}{T.source} <code>{item.sourceName}</code>{' · '}{T.attempts} {item.version}</p>
    <p>{T.firstAttempt} <Instant value={item.firstAttemptAtUtc} />{' · '}{T.lastAttempt} <Instant value={item.lastAttemptAtUtc} />
      {item.lastErrorCode === null ? null : <>{' · '}{T.lastError} <code>{item.lastErrorCode}</code></>}
      {item.requeuedAtUtc === null ? null : <>{' · '}{T.requeuedAt} <Instant value={item.requeuedAtUtc} /></>}</p>
    {item.state === 'Poisoned' ? <Requeue item={item} {...actions} /> : null}
  </>
}

function Requeue({ item, companyId, refresh, requeued }: { readonly item: StuckDelivery } & RowActions) {
  const id = useId()
  const [reason, setReason] = useState('')
  const attempt = useScopedCommandAttempt(`work-outbox:requeue:${item.consumerName}:${item.messageId}`,
    (payload, key) => requeueStuckDelivery(companyId, payload, key), isRequeueStuckDelivery)
  const frozen = attempt.status.kind === 'busy' || attempt.hasPendingRetry
  const trimmed = reason.trim()
  const submit = async () => {
    if (trimmed.length === 0 || trimmed.length > STUCK_DELIVERIES_REASON_MAX) return
    const answer = await attempt.run({ consumerName: item.consumerName, messageId: item.messageId, expectedVersion: item.version, reason: trimmed })
    if (answer.type === 'applied') requeued(answer.replayed, answer.data)
    else if (answer.type === 'refused' && answer.status === 409) refresh()
  }
  return <div className={styles.requeueForm}>
    <fieldset disabled={frozen}>
      <label htmlFor={`${id}-reason`}>{T.reason}</label>
      <p id={`${id}-hint`} className={styles.muted}>{T.reasonHint}</p>
      <textarea id={`${id}-reason`} aria-describedby={`${id}-hint`} required maxLength={STUCK_DELIVERIES_REASON_MAX} value={reason}
        onChange={(event) => setReason(event.target.value)} />
      <Button type="button" disabled={trimmed.length === 0} onClick={() => void submit()}>{T.requeue}</Button>
    </fieldset>
    <RequeueState status={attempt.status} retry={() => void attempt.retry().then((answer) => { if (answer.type === 'applied') requeued(answer.replayed, answer.data) })} />
  </div>
}

function refusedText(status: number, code: string | null): string {
  if (status === 409) {
    if (code === 'work_outbox_delivery_not_poisoned') return T.refused.notPoisoned
    if (code === 'work_outbox_version_conflict') return T.refused.versionConflict
    if (code === 'work_outbox_concurrent_change') return T.refused.concurrent
    if (code === 'work_outbox_same_key_payload_mismatch') return T.refused.keyMismatch
  }
  if (status === 400 || status === 422) return T.refused.validation
  if (status === 404) return T.refused.notFound
  if (status === 403) return T.refused.forbidden
  return T.refused.other
}

function RequeueState({ status, retry }: { readonly status: AttemptStatus<StuckDelivery>; readonly retry: () => void }) {
  if (status.kind === 'unknown') return <div role="alert"><p>{T.unknownOutcome}</p><Button type="button" onClick={retry}>{T.retry}</Button></div>
  if (status.kind === 'refused') return <p role="alert">{refusedText(status.status, status.code)}</p>
  // An applied answer is confirmed by the page (`work-outbox-notice`): the row may already have left this form.
  return null
}

/**
 * The home warning: only for a holder of the capability, so whoever may act sees it without opening the menu. Nothing is read
 * or drawn without it. Drawn when the dispatcher is not running, a delivery is stuck, an event without a receiver waits or its
 * count is unknown, and when the state could not be read ("bilinmiyor"); nothing when all runs and nothing waits.
 */
export function StuckDeliveriesHomeWarning() {
  const shell = useShellState()
  const allowed = !capabilityFailClosed(shell) && shell.activeContext?.scopeMode === 'single'
    && hasCapability(shell, WORK_CAPABILITY.outboxStuckDeliveries)
  if (!allowed) return null
  const context = contextKey(shell)
  return <HomeWarning key={`${context === null ? 'no-context' : contextKeyString(context)}:${shell.routeEntryGeneration}`} />
}

function HomeWarning() {
  const shell = useShellState()
  const context = contextKey(shell)
  const namespace = context === null ? null : contextKeyString(context)
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  const boundary = useAuthBoundary()
  const query = useQuery({
    queryKey: [namespace, shell.routeEntryGeneration, 'work-outbox-stuck-deliveries', 'home'],
    enabled: namespace !== null && companyId !== null,
    queryFn: async ({ signal }) => {
      const captured = boundary.capture()
      const answer = await fetchStuckDeliveries(companyId!, 0, 1, signal)
      if (answer.type === 'http') boundary.report(answer.status, captured)
      return answer
    },
  })
  if (query.data === undefined || query.data.type === 'fence-stale') return null
  const page = query.data.type === 'ok-single' ? query.data.data : null
  const lines: string[] = []
  if (page === null) lines.push(T.homeUnknown)
  else {
    if (page.dispatcherState !== 'On') lines.push(page.dispatcherState === 'unknown' ? T.dispatcher.unknown : T.homeStopped)
    if (page.total > 0) lines.push(`${T.homeStuck} ${page.total.toLocaleString('tr-TR')}`)
    if (page.unsubscribedEvents.some((event) => event.waitingCount === null)) lines.push(T.homeUnknown)
    else if (page.unsubscribedEvents.some((event) => event.waitingCount! > 0)) lines.push(T.homeWaiting)
  }
  if (lines.length === 0) return null
  return <section className={styles.home} aria-labelledby="work-outbox-home" data-testid="work-outbox-home-warning">
    <h2 id="work-outbox-home">{T.homeHeading}</h2>
    <div role="alert">{lines.map((line) => <p key={line}>{line}</p>)}</div>
    <Link to={STUCK_DELIVERIES_ROUTE}>{T.homeLink}</Link>
  </section>
}
