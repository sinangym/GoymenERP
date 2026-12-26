/**
 * S9a "Ters fiş bekleyen Finans retleri" (FNS-D224/D235/D236/D237).
 *
 * A Finance rejection of a recorded transaction reaches Accounting once. Every column is the server's: the
 * source, who rejected, when, the reversal day, the reason, the status, the review reason and the proposal with its
 * own status. Nothing is computed here. Contract: #1441's 1c5e51b1 summary (sözleşme 1c5e51b1 örnekleriyle test
 * edildi; canlı uçla karşılaştırma bekliyor).
 *
 *  - WaitingOriginal:   the original journal is not committed yet — no action.
 *  - NoOriginalJournal: the transaction has no journal; no reversal is needed — no action.
 *  - WaitingPeriod:     the rejection day's period is closed or missing — the accountant picks an OPEN period and
 *                       dates inside it and proposes the reversal (the list's propose-reversal control, plus the
 *                       period list for the open periods). The proposal waits for ANOTHER person's approval.
 *  - WaitingReview:     Accounting must review (several committed journals, or the system closed the proposal):
 *                       the accountant picks the journal to reverse from the server's candidates (never a free-text
 *                       id), then the period and dates as above.
 *  - ReversalRejected:  the General Manager rejected the reversal; a new proposal can be opened.
 *  - Proposed:          the proposal waits for approval; its link opens the existing approval screen when granted.
 *  - anything else:     "İnceleme bekliyor / tanınmayan durum", no action.
 *
 * Command discipline (ADR-011): one frozen snapshot (client proposal id + `Idempotency-Key`) per attempt; an unknown
 * outcome keeps the snapshot (outside the component) and offers only "send the same again"; a definite refusal
 * unfreezes the form and the next attempt mints a new key. On 201 the list is read again.
 */

import { useEffect, useRef, useState, type ChangeEvent, type FormEvent, type ReactNode } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router'
import { StateBlock } from '../shell/StateBlock'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { fetchPeriods } from './api'
import { ACCOUNTING_CAPABILITY, ACCOUNTING_ROUTE, journalReversalApprovalPath } from './capabilities'
import { FINANCE_REJECTION_LIST_MAX } from './financeRejectionContract'
import type { PeriodPage, PeriodView } from './contract'
import { ALL_JOURNALS, shortRef } from './accountingText'
import {
  financeRejectionRequest,
  validateFinanceRejectionForm,
  type FinanceRejection,
  type FinanceRejectionCandidates,
  type FinanceRejectionForm,
  type FinanceRejectionFormIssue,
  type FinanceRejectionList,
} from './financeRejectionContract'
import {
  fetchFinanceRejectionCandidates,
  fetchFinanceRejections,
  pendingFinanceRejectionKey,
  recallPendingFinanceRejection,
  releasePendingFinanceRejection,
  reservePendingFinanceRejection,
  sendFinanceRejectionProposal,
  type FinanceRejectionFailure,
  type FinanceRejectionSnapshot,
  type FinanceRejectionUnknownReason,
} from './financeRejectionApi'
import { JOURNAL_REVERSAL_REASON_MAX, sameGuid } from './journalReversalContract'
import {
  FINANCE_REJECTION_FORM_ISSUE,
  FINANCE_REJECTION_PROPOSAL_STATUS_LABEL,
  FINANCE_REJECTION_TEXT as T,
  PERIOD_UNAVAILABLE_REASON,
  UNKNOWN_REASON_TEXT,
  candidateKindLabel,
  financeRejectionFailureText,
  financeRejectionStatusView,
  formatInstant,
  sourceKindLabel,
} from './financeRejectionText'
import { formatDecimalTextTr } from '../finance/decimalText'
import styles from './Accounting.module.css'

const newId = () => crypto.randomUUID()

/** The statuses the accountant may act on; every other one (including an unknown) offers no action. */
const proposable = (row: FinanceRejection) =>
  row.status === 'WaitingPeriod' || row.status === 'WaitingReview' || row.status === 'ReversalRejected'

/** Rows whose proposal names the journal from the server's candidates (WaitingPeriod never does). */
const choosesJournal = (row: FinanceRejection) => row.status === 'WaitingReview' || row.status === 'ReversalRejected'

const rowAnchor = (eventId: string) => `finance-rejection-${eventId.toLowerCase()}`

export function FinanceRejectionsPage() {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  return <FinanceRejections key={`${namespace ?? 'no-context'}:${shell.routeEntryGeneration}`} namespace={namespace} />
}

function FinanceRejections({ namespace }: { readonly namespace: string | null }) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const companyId = shell.activeContext?.companyId ?? null
  const single = (shell.activeContext?.scopeMode ?? 'single') === 'single' && companyId !== null
  // The list's own propose-reversal control; the period picker additionally needs the period list (read in the form).
  const canPropose = hasCapability(shell, ACCOUNTING_CAPABILITY.financeRejectionsProposeReversal)
  const canOpenProposal = hasCapability(shell, ACCOUNTING_CAPABILITY.journalReversalApprove)
  const storeKey = pendingFinanceRejectionKey(shell.sessionEpoch, shell.activeContext?.userId ?? null, companyId)
  const [selected, setSelected] = useState<string | null>(() => recallPendingFinanceRejection(storeKey)?.eventId ?? null)
  const [applied, setApplied] = useState<{ readonly replayed: boolean } | null>(null)

  const query = useQuery({
    queryKey: [namespace ?? 'no-context', shell.routeEntryGeneration, 'accounting-finance-rejections'],
    enabled: namespace !== null && single,
    queryFn: async ({ signal }) => {
      const captured = boundary.capture()
      const outcome = await fetchFinanceRejections(companyId ?? '', signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, captured)
      return outcome
    },
  })

  if (!single) {
    return (
      <Frame>
        <StateBlock state={{ kind: 'no-authorized-company' }} subject={T.contextSubject} />
      </Frame>
    )
  }

  const state = (
    query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })
  ) as RemoteViewState<FinanceRejectionList>
  if (state.kind !== 'ready') {
    return (
      <Frame>
        <StateBlock state={state} subject={T.subject} onRetry={() => void query.refetch()} />
      </Frame>
    )
  }

  const items = state.data.items
  const selectedRow = items.find((item) => sameGuid(item.eventId, selected)) ?? null
  const formRow = canPropose && selectedRow !== null && proposable(selectedRow) ? selectedRow : null

  return (
    <Frame>
      {applied !== null ? (
        <p role="status" className={styles.noticeOk} data-outcome="applied">
          {applied.replayed ? T.replayed : T.proposed}
        </p>
      ) : null}
      {items.length >= FINANCE_REJECTION_LIST_MAX ? (
        <p role="note" className={styles.help} data-list="max">
          {T.listMaxNote}
        </p>
      ) : null}
      {items.length === 0 ? (
        <StateBlock state={{ kind: 'empty-no-data' }} subject={T.subject} />
      ) : (
        <div className={styles.tableWrap}>
          <table className={styles.table}>
            <caption className={styles.visuallyHidden}>{T.caption}</caption>
            <thead>
              <tr>
                <th scope="col">{T.columnSource}</th>
                <th scope="col">{T.columnRejectedBy}</th>
                <th scope="col">{T.columnRejectedAt}</th>
                <th scope="col">{T.columnReversalOn}</th>
                <th scope="col">{T.columnReason}</th>
                <th scope="col">{T.columnStatus}</th>
                <th scope="col">{T.columnProposal}</th>
                <th scope="col">{T.columnAction}</th>
              </tr>
            </thead>
            <tbody>
              {items.map((row) => (
                <Row
                  key={row.eventId}
                  row={row}
                  canPropose={canPropose}
                  canOpenProposal={canOpenProposal}
                  parentListed={row.parentEventId !== null && items.some((item) => sameGuid(item.eventId, row.parentEventId))}
                  formOpen={formRow !== null}
                  onPropose={() => {
                    setApplied(null)
                    setSelected(row.eventId)
                  }}
                />
              ))}
            </tbody>
          </table>
        </div>
      )}
      {formRow !== null ? (
        <ProposalForm
          key={formRow.eventId}
          rejection={formRow}
          companyId={companyId}
          storeKey={storeKey}
          namespace={namespace}
          onCancel={() => setSelected(null)}
          onApplied={(replayed) => {
            setSelected(null)
            setApplied({ replayed })
            void query.refetch()
          }}
          onReread={() => void query.refetch()}
        />
      ) : null}
    </Frame>
  )
}

function Frame({ children }: { readonly children: ReactNode }) {
  return (
    <section aria-labelledby="finance-rejections-title" className={styles.page}>
      <h1 id="finance-rejections-title">{T.title}</h1>
      <p className={styles.help}>{T.intro}</p>
      <p role="note" className={styles.noticeWarn} data-maker-checker="note">
        {T.makerCheckerNote}
      </p>
      {children}
      <div className={styles.actions}>
        <Link to={ACCOUNTING_ROUTE.journalsList}>{ALL_JOURNALS}</Link>
      </div>
    </section>
  )
}

function Row({
  row,
  canPropose,
  canOpenProposal,
  parentListed,
  formOpen,
  onPropose,
}: {
  readonly row: FinanceRejection
  readonly canPropose: boolean
  readonly canOpenProposal: boolean
  readonly parentListed: boolean
  readonly formOpen: boolean
  readonly onPropose: () => void
}) {
  const source = `${sourceKindLabel(row.sourceKind)} ${shortRef(row.sourceId)}`
  const view = financeRejectionStatusView(row)
  return (
    <tr id={rowAnchor(row.eventId)} data-event={row.eventId} data-status={row.status} data-proposal-status={row.proposalStatusText ?? ''}>
      <td>
        {sourceKindLabel(row.sourceKind)}
        <br />
        <span className={styles.mono} title={row.sourceId}>
          {shortRef(row.sourceId)}
        </span>
        {row.parentEventId !== null ? (
          <>
            <br />
            <span className={styles.help} data-parent={row.parentEventId}>
              {T.parentEvent}:{' '}
              {parentListed ? (
                <a href={`#${rowAnchor(row.parentEventId)}`} title={row.parentEventId}>
                  {shortRef(row.parentEventId)}
                </a>
              ) : (
                <span className={styles.mono} title={row.parentEventId}>
                  {shortRef(row.parentEventId)}
                </span>
              )}
            </span>
          </>
        ) : null}
      </td>
      <td>
        <span className={styles.mono} title={row.rejectedBy}>
          {shortRef(row.rejectedBy)}
        </span>
        <br />
        <span className={styles.help}>
          {T.recordedBy}{' '}
          <span className={styles.mono} title={row.recordedBy}>
            {shortRef(row.recordedBy)}
          </span>
        </span>
      </td>
      <td>
        <time dateTime={row.rejectedAtUtc}>{formatInstant(row.rejectedAtUtc)}</time>
      </td>
      <td>
        <time dateTime={row.reversalOn}>{row.reversalOn}</time>
      </td>
      <td>{row.reason}</td>
      <td data-status-cell="">
        {view.attention ? (
          <strong className={styles.error} data-attention={row.status === 'ReversalRejected' ? 'reversal-rejected' : 'closed-by-system'}>
            {view.label}
          </strong>
        ) : (
          view.label
        )}
        {view.reviewReason !== null ? (
          <>
            <br />
            <span className={styles.help} data-review-reason="">
              {T.reviewReason}: {view.reviewReason}
              {view.reviewReasonDerived ? <span data-review-reason-derived="">{T.derivedReasonSuffix}</span> : null}
            </span>
          </>
        ) : null}
        {view.reopenable ? <span data-reopenable="">{T.reopenable}</span> : null}
        {row.reviewReasonSource === 'Unknown' ? (
          <>
            <br />
            <span className={styles.help} data-review-reason-source-unknown="">
              {T.unknownReviewReasonSourceRaw}: <span className={styles.mono}>{row.reviewReasonSourceText}</span>
            </span>
          </>
        ) : null}
        {row.rejectedByStep === 'Unknown' ? (
          <>
            <br />
            <span className={styles.help} data-rejected-by-step-unknown="">
              {T.unknownRejectedByStepRaw}: <span className={styles.mono}>{row.rejectedByStepText}</span>
            </span>
          </>
        ) : null}
        {row.status === 'Unknown' ? (
          <>
            <br />
            <span className={styles.help}>
              {T.unknownStatusRaw}: <span className={styles.mono}>{row.statusText}</span>
            </span>
          </>
        ) : null}
      </td>
      <td>
        {row.proposalStatus !== null ? (
          <span className={styles.help} data-proposal-status-label="">
            {T.proposalStatus}: {FINANCE_REJECTION_PROPOSAL_STATUS_LABEL[row.proposalStatus]}
            {row.proposalStatus === 'Unknown' ? (
              <>
                {' '}
                ({T.unknownProposalStatusRaw}: <span className={styles.mono}>{row.proposalStatusText}</span>)
              </>
            ) : null}
            <br />
          </span>
        ) : null}
        {row.proposalId === null ? (
          T.noProposal
        ) : canOpenProposal ? (
          <Link to={journalReversalApprovalPath(row.proposalId)} aria-label={`${T.openProposal}: ${source}`}>
            {T.openProposal}
          </Link>
        ) : (
          <span className={styles.mono} title={row.proposalId}>
            {T.proposalRef} {shortRef(row.proposalId)}
          </span>
        )}
      </td>
      <td>
        {canPropose && proposable(row) && !formOpen ? (
          <Button type="button" size="sm" aria-label={`${T.proposeFor}: ${source}`} onClick={onPropose}>
            {T.propose}
          </Button>
        ) : null}
      </td>
    </tr>
  )
}

// ---------------------------------------------------------------------------------
// Open-period proposal (WaitingPeriod)
// ---------------------------------------------------------------------------------

function useMounted() {
  const mounted = useRef(true)
  useEffect(() => {
    mounted.current = true
    return () => {
      mounted.current = false
    }
  }, [])
  return mounted
}

const EMPTY_FORM: FinanceRejectionForm = { journalId: '', periodId: '', transactionDate: '', accountingDate: '', valueDate: '', reason: '' }

function ProposalForm({
  rejection,
  companyId,
  storeKey,
  namespace,
  onCancel,
  onApplied,
  onReread,
}: {
  readonly rejection: FinanceRejection
  readonly companyId: string | null
  readonly storeKey: string | null
  readonly namespace: string | null
  readonly onCancel: () => void
  readonly onApplied: (replayed: boolean) => void
  readonly onReread: () => void
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const mounted = useMounted()
  const inFlight = useRef(false)
  const [snapshot, setSnapshot] = useState<FinanceRejectionSnapshot | null>(() => {
    const recalled = recallPendingFinanceRejection(storeKey)
    return recalled !== null && sameGuid(recalled.eventId, rejection.eventId) ? recalled : null
  })
  // A recalled snapshot is an outcome nobody saw: it is unknown until the same snapshot is sent again.
  const [unknown, setUnknown] = useState<FinanceRejectionUnknownReason | 'recalled' | null>(() => (snapshot !== null ? 'recalled' : null))
  const [sending, setSending] = useState(false)
  const [failure, setFailure] = useState<FinanceRejectionFailure | null>(null)
  const [form, setForm] = useState<FinanceRejectionForm>(() =>
    snapshot === null
      ? EMPTY_FORM
      : {
          journalId: snapshot.request.journalId ?? '',
          periodId: snapshot.request.periodId,
          transactionDate: snapshot.request.transactionDate,
          accountingDate: snapshot.request.accountingDate,
          valueDate: snapshot.request.valueDate ?? '',
          reason: snapshot.request.reason,
        },
  )
  const [issue, setIssue] = useState<FinanceRejectionFormIssue | null>(null)
  // The period picker reads the period list; without that grant the form stays visible, disabled, with the reason.
  const canReadPeriods = hasCapability(shell, ACCOUNTING_CAPABILITY.periodsList)
  const frozen = sending || unknown !== null || !canReadPeriods

  const periods = useQuery({
    queryKey: [namespace ?? 'no-context', shell.routeEntryGeneration, 'accounting-periods'],
    enabled: canReadPeriods && namespace !== null && companyId !== null,
    queryFn: async ({ signal }) => {
      const captured = boundary.capture()
      const outcome = await fetchPeriods(companyId ?? '', null, signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, captured)
      return outcome
    },
  })
  const review = choosesJournal(rejection)
  const candidates = useQuery({
    queryKey: [namespace ?? 'no-context', shell.routeEntryGeneration, 'accounting-finance-rejection-candidates', rejection.eventId],
    enabled: review && namespace !== null && companyId !== null,
    queryFn: async ({ signal }) => {
      const captured = boundary.capture()
      const outcome = await fetchFinanceRejectionCandidates(companyId ?? '', rejection.eventId, signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, captured)
      return outcome
    },
  })
  const [more, setMore] = useState<readonly PeriodView[]>([])
  const [nextCursor, setNextCursor] = useState<string | null | undefined>(undefined)
  const [loadingMore, setLoadingMore] = useState(false)

  const send = async (next: FinanceRejectionSnapshot) => {
    if (companyId === null || inFlight.current) return
    inFlight.current = true
    setSending(true)
    setFailure(null)
    setSnapshot(next)
    reservePendingFinanceRejection(storeKey, next)
    const captured = boundary.capture()
    try {
      const answer = await sendFinanceRejectionProposal(companyId, next)
      if (answer.type !== 'unknown') releasePendingFinanceRejection(storeKey, next.idempotencyKey)
      if (answer.type === 'failed' && answer.failure.kind === 'unauthenticated') boundary.report(401, captured)
      if (answer.type === 'failed' && answer.failure.kind === 'forbidden') boundary.report(403, captured)
      if (!mounted.current) return
      if (answer.type === 'applied') {
        onApplied(answer.replayed)
      } else if (answer.type === 'failed') {
        setFailure(answer.failure)
        setUnknown(null)
        setSnapshot(null)
        // The system closed the proposal and put the rejection back in review: the row changed, read it again.
        if (answer.failure.kind === 'correction-linked') onReread()
      } else {
        setUnknown(answer.reason)
      }
    } finally {
      inFlight.current = false
      if (mounted.current) setSending(false)
    }
  }

  const periodState = (
    !canReadPeriods
      ? { kind: 'ready', data: { items: [], nextCursor: null } }
      : periods.isPending
        ? { kind: 'initial-loading' }
        : classifyOutcome(periods.data ?? { type: 'malformed' })
  ) as RemoteViewState<PeriodPage>
  const loaded = periodState.kind === 'ready' ? [...periodState.data.items, ...more] : []
  const open = loaded.filter((period) => period.status === 'Open')
  const cursor = periodState.kind !== 'ready' ? null : nextCursor === undefined ? periodState.data.nextCursor : nextCursor
  const candidateState = (
    !review
      ? { kind: 'ready', data: null }
      : candidates.isPending
        ? { kind: 'initial-loading' }
        : classifyOutcome(candidates.data ?? { type: 'malformed' })
  ) as RemoteViewState<FinanceRejectionCandidates | null>
  const candidateItems = candidateState.kind === 'ready' ? (candidateState.data?.items ?? []) : []
  // WaitingReview always names the journal. After a rejection the server needs one only when the source has more
  // than one posted journal (the candidates are those journals); with one or none, `journalId` stays null.
  const needsJournal = rejection.status === 'WaitingReview' || (review && candidateItems.length > 1)
  const selectableJournals = needsJournal
    ? candidateItems.filter((candidate) => !candidate.alreadyReversedOrProposed).map((candidate) => candidate.journalId)
    : null
  const periodLabel = (periodId: string) => {
    const known = loaded.find((period) => sameGuid(period.periodId, periodId))
    return known === undefined ? shortRef(periodId) : `${known.startsOn} – ${known.endsOn}`
  }

  const loadMore = async () => {
    if (cursor === null || loadingMore || companyId === null) return
    setLoadingMore(true)
    const captured = boundary.capture()
    const outcome = await fetchPeriods(companyId, cursor)
    if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, captured)
    if (!mounted.current) return
    setLoadingMore(false)
    if (outcome.type === 'ok-single') {
      const seen = new Set(loaded.map((period) => period.periodId))
      setMore((current) => [...current, ...outcome.data.items.filter((period) => !seen.has(period.periodId))])
      setNextCursor(outcome.data.nextCursor)
    }
  }

  const update = (key: keyof FinanceRejectionForm) => (event: ChangeEvent<HTMLInputElement | HTMLTextAreaElement | HTMLSelectElement>) =>
    setForm((current) => ({ ...current, [key]: event.target.value }))

  const submit = (event: FormEvent) => {
    event.preventDefault()
    if (frozen || inFlight.current) return
    const found = validateFinanceRejectionForm(form, open, selectableJournals)
    setIssue(found)
    if (found !== null) return
    void send({ eventId: rejection.eventId, idempotencyKey: newId(), request: financeRejectionRequest(newId(), form, needsJournal) })
  }

  const source = `${sourceKindLabel(rejection.sourceKind)} ${shortRef(rejection.sourceId)}`
  const definiteStale =
    failure?.kind === 'not-waiting' ||
    failure?.kind === 'concurrent-change' ||
    failure?.kind === 'original-unavailable' ||
    failure?.kind === 'correction-linked'

  return (
    <section aria-labelledby="finance-rejection-form-title" className={styles.page} data-form={rejection.eventId}>
      <h2 id="finance-rejection-form-title">{T.formTitle}</h2>
      <p className={styles.help}>
        {T.formFor}: {source} · {T.columnReversalOn} {rejection.reversalOn}
      </p>
      <p className={styles.help}>{T.formHelp}</p>
      {unknown !== null && snapshot !== null ? (
        <div role="alert" className={styles.noticeWarn} data-outcome="unknown">
          <p className={styles.noticeTitle}>{T.unknownTitle}</p>
          {unknown !== 'recalled' ? <p>{UNKNOWN_REASON_TEXT[unknown]}</p> : null}
          <p>{T.unknownHelp}</p>
          <Button type="button" disabled={sending} onClick={() => void send(snapshot)}>
            {T.resend}
          </Button>
        </div>
      ) : null}
      {failure !== null ? (
        <p role="alert" className={styles.error} data-failure={failure.kind}>
          {financeRejectionFailureText(failure)}
        </p>
      ) : null}
      {candidateState.kind !== 'ready' ? (
        <StateBlock state={candidateState} subject={T.candidatesSubject} onRetry={() => void candidates.refetch()} />
      ) : periodState.kind !== 'ready' ? (
        <StateBlock state={periodState} subject={T.periodsSubject} onRetry={() => void periods.refetch()} />
      ) : (
        <form noValidate onSubmit={submit} aria-labelledby="finance-rejection-form-title">
          {!canReadPeriods ? (
            <p role="note" className={styles.noticeWarn} data-periods="forbidden">
              {T.periodsForbidden}
            </p>
          ) : null}
          {needsJournal ? (
            <fieldset className={styles.form} data-candidates={candidateItems.length}>
              <legend>{T.candidatesLegend}</legend>
              <p className={styles.help}>{T.candidatesHelp}</p>
              {candidateItems.length === 0 ? (
                <p className={styles.help} data-candidates="none">
                  {T.candidatesEmpty}
                </p>
              ) : null}
              {candidateItems.map((candidate) => {
                const reasonId = `finance-rejection-candidate-${candidate.journalId}`
                return (
                  <label key={candidate.journalId} className={styles.control} data-journal={candidate.journalId}>
                    <span>
                      <input
                        type="radio"
                        name="finance-rejection-journal"
                        value={candidate.journalId}
                        checked={sameGuid(form.journalId, candidate.journalId)}
                        disabled={frozen || candidate.alreadyReversedOrProposed}
                        aria-describedby={candidate.alreadyReversedOrProposed ? reasonId : undefined}
                        onChange={update('journalId')}
                      />{' '}
                      <span data-kind={candidate.kind}>{candidateKindLabel(candidate.kind)}</span> · {T.candidateAccountingDate}{' '}
                      {candidate.accountingDate} · {candidate.postingPurpose}
                    </span>
                    <span className={styles.help}>
                      {T.candidateTotal} {formatDecimalTextTr(candidate.totalDebit) ?? candidate.totalDebit}{' '}
                      {candidate.currencyCode !== null ? (
                        <span data-currency="code">{candidate.currencyCode}</span>
                      ) : (
                        <span className={styles.mono} data-currency="id" title={T.candidateCurrencyId}>
                          {candidate.currencyId}
                        </span>
                      )}{' '}
                      · {T.candidatePeriod} {periodLabel(candidate.periodId)}
                    </span>
                    {candidate.alreadyReversedOrProposed ? (
                      <span id={reasonId} className={styles.help}>
                        {T.candidateUnavailable}
                      </span>
                    ) : null}
                  </label>
                )
              })}
            </fieldset>
          ) : null}
          <div className={styles.form}>
            <label className={styles.control}>
              {T.period}
              <select value={form.periodId} disabled={frozen} onChange={update('periodId')}>
                <option value="">{T.choosePeriod}</option>
                {loaded.map((period) => (
                  <option key={period.periodId} value={period.periodId} disabled={period.status !== 'Open'}>
                    {period.startsOn} – {period.endsOn}
                    {period.status === 'Open' ? '' : ` (${PERIOD_UNAVAILABLE_REASON[period.status]})`}
                  </option>
                ))}
              </select>
            </label>
            <label className={styles.control}>
              {T.transactionDate}
              <input type="date" value={form.transactionDate} disabled={frozen} onChange={update('transactionDate')} />
            </label>
            <label className={styles.control}>
              {T.accountingDate}
              <input type="date" value={form.accountingDate} disabled={frozen} onChange={update('accountingDate')} />
            </label>
            <label className={styles.control}>
              {T.valueDate}
              <input type="date" value={form.valueDate} disabled={frozen} onChange={update('valueDate')} />
            </label>
            <label className={styles.control}>
              {T.reason}
              <textarea value={form.reason} maxLength={JOURNAL_REVERSAL_REASON_MAX} disabled={frozen} onChange={update('reason')} />
            </label>
          </div>
          {canReadPeriods && open.length === 0 && cursor === null ? (
            <p className={styles.help} data-periods="none-open">
              {T.noOpenPeriod}
            </p>
          ) : null}
          {issue !== null ? (
            <p role="alert" className={styles.error} data-issue={issue}>
              {FINANCE_REJECTION_FORM_ISSUE[issue]}
            </p>
          ) : null}
          <div className={styles.actions}>
            <Button type="submit" variant="primary" disabled={frozen}>
              {T.submit}
            </Button>
            {cursor !== null ? (
              <Button type="button" disabled={loadingMore} onClick={() => void loadMore()}>
                {T.morePeriods}
              </Button>
            ) : null}
            {definiteStale ? (
              <Button type="button" onClick={onReread}>
                {T.reread}
              </Button>
            ) : null}
            <Button type="button" variant="ghost" disabled={sending || unknown !== null} onClick={onCancel}>
              {T.cancel}
            </Button>
          </div>
        </form>
      )}
    </section>
  )
}
