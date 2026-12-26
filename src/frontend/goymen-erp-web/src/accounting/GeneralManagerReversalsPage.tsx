/**
 * S26b "Genel Müdür ters kayıt onayları" — a MENU route (`accounting.journal-reversals.general-manager`, permission
 * `accounting.journal.gm-approve`), not an Onaylarım item and with no menu count.
 *
 * The list shows the reversal proposals that passed Accounting's first approval and wait for the General Manager.
 * Every column is the server's; the amount is the server's decimal text, formatted only. One row opens its detail,
 * where the General Manager approves (the server posts the reversal journal) or rejects with a required reason (the
 * proposal stays unresolved; a Finance rejection returns to the Accounting list for a new proposal).
 *
 * `canDecide` is a hint: false for the proposer, the first approver, the Finance rejecter and the recorder (four-eyes
 * rule), who get the written reason and no buttons. The server re-checks every decision; its 403 is a COMMAND refusal
 * shown as the same written reason, while a 403 on the LIST read closes the route (the house auth-boundary pattern).
 *
 * Command discipline (ADR-011): one frozen snapshot (`Idempotency-Key`) per attempt; an unknown outcome (no answer,
 * 5xx — a 503 means the General Manager rule was unreadable —, undecodable success) keeps the snapshot outside the
 * component and offers only "send the same again"; a definite refusal unfreezes the detail and the next attempt mints
 * a new key. After a decision, a version conflict, "not awaiting" or "not found", the list is read again.
 *
 * sözleşme 1c5e51b1 örnekleriyle test edildi; canlı uçla karşılaştırma bekliyor.
 */

import { useEffect, useRef, useState, type ReactNode } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router'
import { StateBlock } from '../shell/StateBlock'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { formatDecimalTextTr } from '../finance/decimalText'
import { ACCOUNTING_CAPABILITY, financeRejectionRowPath, journalReversalApprovalPath } from './capabilities'
import { shortRef } from './accountingText'
import {
  FINANCE_REJECTION_REVERSAL_KIND,
  GM_REVERSAL_LIST_MAX,
  validateGmRejectionReason,
  type GmDecision,
  type GmReversalList,
  type GmReversalProposal,
} from './gmReversalContract'
import {
  fetchGmReversals,
  pendingGmDecisionKey,
  recallPendingGmDecision,
  releasePendingGmDecision,
  reservePendingGmDecision,
  sendGmDecision,
  type GmDecisionFailure,
  type GmDecisionSnapshot,
  type GmDecisionUnknownReason,
} from './gmReversalApi'
import { JOURNAL_REVERSAL_REASON_MAX, sameGuid } from './journalReversalContract'
import { GM_REVERSAL_TEXT as T, GM_UNKNOWN_REASON_TEXT, gmDecisionFailureText, gmKindLabel } from './gmReversalText'
import { formatInstant } from './financeRejectionText'
import styles from './Accounting.module.css'

const newId = () => crypto.randomUUID()

/** A page-level notice: it outlives the detail, whose row may leave the list after the re-read. */
type Notice =
  | { readonly kind: 'approved'; readonly replayed: boolean }
  | { readonly kind: 'rejected'; readonly replayed: boolean; readonly financeRejection: boolean }
  | { readonly kind: 'refused'; readonly failure: GmDecisionFailure }

/** Definite refusals after which the row is stale: the list is read again and the detail closes. */
const RELOADING: ReadonlySet<GmDecisionFailure['kind']> = new Set(['version-conflict', 'not-awaiting', 'awaiting', 'not-found', 'concurrent-change'])

export function GeneralManagerReversalsPage() {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  return <GeneralManagerReversals key={`${namespace ?? 'no-context'}:${shell.routeEntryGeneration}`} namespace={namespace} />
}

function GeneralManagerReversals({ namespace }: { readonly namespace: string | null }) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const companyId = shell.activeContext?.companyId ?? null
  const single = (shell.activeContext?.scopeMode ?? 'single') === 'single' && companyId !== null
  const storeKey = pendingGmDecisionKey(shell.sessionEpoch, shell.activeContext?.userId ?? null, companyId)
  const [selected, setSelected] = useState<string | null>(() => recallPendingGmDecision(storeKey)?.proposalId ?? null)
  const [notice, setNotice] = useState<Notice | null>(null)
  const canOpenRejection = hasCapability(shell, ACCOUNTING_CAPABILITY.financeRejectionsList)
  const canOpenProposal = hasCapability(shell, ACCOUNTING_CAPABILITY.journalReversalApprove)

  const query = useQuery({
    queryKey: [namespace ?? 'no-context', shell.routeEntryGeneration, 'accounting-gm-reversals'],
    enabled: namespace !== null && single,
    queryFn: async ({ signal }) => {
      const captured = boundary.capture()
      const outcome = await fetchGmReversals(companyId ?? '', signal)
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
  ) as RemoteViewState<GmReversalList>
  if (state.kind !== 'ready') {
    return (
      <Frame>
        {state.kind === 'service-unavailable' ? (
          <p role="alert" className={styles.noticeWarn} data-gm="service-unavailable">
            {T.serviceUnavailable}
          </p>
        ) : null}
        <StateBlock state={state} subject={T.subject} onRetry={() => void query.refetch()} />
      </Frame>
    )
  }

  const items = state.data.items
  const selectedRow = items.find((item) => sameGuid(item.proposalId, selected)) ?? null
  const settle = (next: Notice) => {
    setNotice(next)
    setSelected(null)
    void query.refetch()
  }

  return (
    <Frame>
      {notice !== null ? <NoticeLine notice={notice} /> : null}
      {items.length >= GM_REVERSAL_LIST_MAX ? (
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
                <th scope="col">{T.columnKind}</th>
                <th scope="col">{T.columnAccountingDate}</th>
                <th scope="col">{T.columnTransactionDate}</th>
                <th scope="col">{T.columnTotal}</th>
                <th scope="col">{T.columnReason}</th>
                <th scope="col">{T.columnProposedBy}</th>
                <th scope="col">{T.columnFirstApproval}</th>
                <th scope="col">{T.columnSource}</th>
                <th scope="col">{T.columnAction}</th>
              </tr>
            </thead>
            <tbody>
              {items.map((row) => (
                <Row
                  key={row.proposalId}
                  row={row}
                  canOpenRejection={canOpenRejection}
                  canOpenProposal={canOpenProposal}
                  onOpen={() => {
                    setNotice(null)
                    setSelected(row.proposalId)
                  }}
                />
              ))}
            </tbody>
          </table>
        </div>
      )}
      {selectedRow !== null ? (
        <Detail
          key={selectedRow.proposalId}
          row={selectedRow}
          companyId={companyId}
          storeKey={storeKey}
          onClose={() => setSelected(null)}
          onSettled={settle}
        />
      ) : null}
    </Frame>
  )
}

function Frame({ children }: { readonly children: ReactNode }) {
  return (
    <section aria-labelledby="gm-reversals-title" className={styles.page}>
      <h1 id="gm-reversals-title">{T.title}</h1>
      <p className={styles.help}>{T.intro}</p>
      {children}
    </section>
  )
}

function NoticeLine({ notice }: { readonly notice: Notice }) {
  if (notice.kind === 'refused') {
    return (
      <p role="alert" className={styles.noticeWarn} data-outcome="refused" data-failure={notice.failure.kind}>
        {gmDecisionFailureText(notice.failure)}
      </p>
    )
  }
  const text = notice.kind === 'approved' ? T.approved : notice.financeRejection ? T.rejectedFinance : T.rejectedOther
  return (
    <p role="status" className={styles.noticeOk} data-outcome={notice.kind}>
      {text}
      {notice.replayed ? ` ${T.replayed}` : ''}
    </p>
  )
}

function Row({
  row,
  canOpenRejection,
  canOpenProposal,
  onOpen,
}: {
  readonly row: GmReversalProposal
  readonly canOpenRejection: boolean
  readonly canOpenProposal: boolean
  readonly onOpen: () => void
}) {
  const label = `${gmKindLabel(row.kind)} ${shortRef(row.proposalId)}`
  return (
    <tr data-proposal={row.proposalId} data-kind={row.kind} data-can-decide={String(row.canDecide)}>
      <td>{gmKindLabel(row.kind)}</td>
      <td>
        <time dateTime={row.accountingDate}>{row.accountingDate}</time>
      </td>
      <td>
        <time dateTime={row.transactionDate}>{row.transactionDate}</time>
      </td>
      <td>
        <Amount row={row} />
      </td>
      <td>{row.reason}</td>
      <td>
        <span className={styles.mono} title={row.proposedBy}>
          {shortRef(row.proposedBy)}
        </span>
      </td>
      <td>
        <span className={styles.mono} title={row.managerApprovedBy}>
          {shortRef(row.managerApprovedBy)}
        </span>
        <br />
        <time dateTime={row.managerApprovedAtUtc}>{formatInstant(row.managerApprovedAtUtc)}</time>
      </td>
      <td>
        <SourceLinks row={row} canOpenRejection={canOpenRejection} canOpenProposal={canOpenProposal} />
      </td>
      <td>
        <Button type="button" size="sm" aria-label={`${T.openFor}: ${label}`} onClick={onOpen}>
          {T.open}
        </Button>
      </td>
    </tr>
  )
}

/**
 * The server's amount text, formatted for reading only. This list carries only `currencyId` (no code): the id is never
 * shown, not even shortened or in a title, so the screen says the currency could not be read. TODO(#1441): when the GM
 * list adds `currencyCode`, show that code here instead of the unreadable note.
 */
function Amount({ row }: { readonly row: GmReversalProposal }) {
  return (
    <span data-total={row.totalDebit}>
      {formatDecimalTextTr(row.totalDebit) ?? row.totalDebit}{' '}
      <span className={styles.help} data-currency="unreadable">
        ({T.currencyUnreadable})
      </span>
    </span>
  )
}

function SourceLinks({
  row,
  canOpenRejection,
  canOpenProposal,
}: {
  readonly row: GmReversalProposal
  readonly canOpenRejection: boolean
  readonly canOpenProposal: boolean
}) {
  return (
    <>
      {row.financeRejectionEventId !== null ? (
        canOpenRejection ? (
          <Link to={financeRejectionRowPath(row.financeRejectionEventId)} data-finance-rejection={row.financeRejectionEventId}>
            {T.financeRejectionLink}
          </Link>
        ) : (
          <span className={styles.mono} title={row.financeRejectionEventId} data-finance-rejection={row.financeRejectionEventId}>
            {T.financeRejectionRef} {shortRef(row.financeRejectionEventId)}
          </span>
        )
      ) : null}
      {canOpenProposal ? (
        <>
          {row.financeRejectionEventId !== null ? <br /> : null}
          <Link to={journalReversalApprovalPath(row.proposalId)}>{T.openProposal}</Link>
        </>
      ) : null}
    </>
  )
}

// ---------------------------------------------------------------------------------
// Detail and the two decisions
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

function Detail({
  row,
  companyId,
  storeKey,
  onClose,
  onSettled,
}: {
  readonly row: GmReversalProposal
  readonly companyId: string | null
  readonly storeKey: string | null
  readonly onClose: () => void
  readonly onSettled: (notice: Notice) => void
}) {
  const boundary = useAuthBoundary()
  const mounted = useMounted()
  const inFlight = useRef(false)
  const [snapshot, setSnapshot] = useState<GmDecisionSnapshot | null>(() => {
    const recalled = recallPendingGmDecision(storeKey)
    return recalled !== null && sameGuid(recalled.proposalId, row.proposalId) ? recalled : null
  })
  // A recalled snapshot is an outcome nobody saw: it is unknown until the same snapshot is sent again.
  const [unknown, setUnknown] = useState<GmDecisionUnknownReason | 'recalled' | null>(() => (snapshot !== null ? 'recalled' : null))
  const [sending, setSending] = useState(false)
  const [failure, setFailure] = useState<GmDecisionFailure | null>(null)
  const [reason, setReason] = useState(() => snapshot?.reason ?? '')
  const [reasonIssue, setReasonIssue] = useState(false)
  const frozen = sending || unknown !== null
  const financeRejection = row.kind === FINANCE_REJECTION_REVERSAL_KIND

  const send = async (next: GmDecisionSnapshot) => {
    if (companyId === null || inFlight.current) return
    inFlight.current = true
    setSending(true)
    setFailure(null)
    setSnapshot(next)
    reservePendingGmDecision(storeKey, next)
    const captured = boundary.capture()
    try {
      const answer = await sendGmDecision(companyId, next)
      if (answer.type !== 'unknown') releasePendingGmDecision(storeKey, next.idempotencyKey)
      // A 401 ends the session (the shell's); a 403 here is a refusal of THIS decision, never a route close.
      if (answer.type === 'failed' && answer.failure.kind === 'unauthenticated') boundary.report(401, captured)
      if (answer.type === 'applied') {
        onSettled(
          next.decision === 'approve'
            ? { kind: 'approved', replayed: answer.replayed }
            : { kind: 'rejected', replayed: answer.replayed, financeRejection: next.financeRejection },
        )
        return
      }
      if (answer.type === 'failed' && RELOADING.has(answer.failure.kind)) {
        onSettled({ kind: 'refused', failure: answer.failure })
        return
      }
      if (!mounted.current) return
      if (answer.type === 'failed') {
        setFailure(answer.failure)
        if (answer.failure.kind === 'validation') setReasonIssue(next.decision === 'reject')
        setUnknown(null)
        setSnapshot(null)
      } else {
        setUnknown(answer.reason)
      }
    } finally {
      inFlight.current = false
      if (mounted.current) setSending(false)
    }
  }

  const decide = (decision: GmDecision) => {
    if (frozen || inFlight.current) return
    if (decision === 'reject' && !validateGmRejectionReason(reason)) {
      setReasonIssue(true)
      return
    }
    setReasonIssue(false)
    void send({
      decision,
      proposalId: row.proposalId,
      expectedVersion: row.version,
      reason: decision === 'reject' ? reason.trim() : null,
      financeRejection,
      idempotencyKey: newId(),
    })
  }

  const reasonId = `gm-reject-reason-${row.proposalId}`
  const reasonErrorId = `${reasonId}-error`

  return (
    <section aria-labelledby="gm-reversal-detail-title" className={styles.page} data-detail={row.proposalId}>
      <h2 id="gm-reversal-detail-title">{T.detailTitle}</h2>
      <dl className={styles.help}>
        <dt>{T.columnKind}</dt>
        <dd data-kind={row.kind}>{gmKindLabel(row.kind)}</dd>
        <dt>{T.proposal}</dt>
        <dd className={styles.mono} title={row.proposalId}>
          {shortRef(row.proposalId)} · {T.version} {row.version}
        </dd>
        <dt>{T.columnAccountingDate}</dt>
        <dd>{row.accountingDate}</dd>
        <dt>{T.columnTransactionDate}</dt>
        <dd>{row.transactionDate}</dd>
        <dt>{T.columnTotal}</dt>
        <dd>
          <Amount row={row} />
        </dd>
        <dt>{T.columnReason}</dt>
        <dd>{row.reason}</dd>
        <dt>{T.columnProposedBy}</dt>
        <dd className={styles.mono} title={row.proposedBy}>
          {shortRef(row.proposedBy)}
        </dd>
        <dt>{T.columnFirstApproval}</dt>
        <dd>
          <span className={styles.mono} title={row.managerApprovedBy}>
            {shortRef(row.managerApprovedBy)}
          </span>{' '}
          <time dateTime={row.managerApprovedAtUtc}>{formatInstant(row.managerApprovedAtUtc)}</time>
        </dd>
      </dl>
      {unknown !== null && snapshot !== null ? (
        <div role="alert" className={styles.noticeWarn} data-outcome="unknown">
          <p className={styles.noticeTitle}>{T.unknownTitle}</p>
          {unknown !== 'recalled' ? <p data-unknown={unknown}>{GM_UNKNOWN_REASON_TEXT[unknown]}</p> : null}
          <p>{T.unknownHelp}</p>
          <Button type="button" disabled={sending} onClick={() => void send(snapshot)}>
            {T.resend}
          </Button>
        </div>
      ) : null}
      {failure !== null && !(failure.kind === 'validation' && reasonIssue) ? (
        <p role="alert" className={styles.error} data-failure={failure.kind}>
          {gmDecisionFailureText(failure)}
        </p>
      ) : null}
      {!row.canDecide ? (
        <p role="note" className={styles.noticeWarn} data-cannot-decide="">
          {T.cannotDecide}
        </p>
      ) : (
        <div className={styles.form}>
          <p className={styles.help}>{T.serverRechecks}</p>
          <label className={styles.control} htmlFor={reasonId}>
            {T.rejectReason}
            <textarea
              id={reasonId}
              value={reason}
              maxLength={JOURNAL_REVERSAL_REASON_MAX}
              disabled={frozen}
              aria-invalid={reasonIssue}
              aria-describedby={reasonIssue ? reasonErrorId : undefined}
              onChange={(event) => setReason(event.target.value)}
            />
          </label>
          {reasonIssue ? (
            <p id={reasonErrorId} role="alert" className={styles.error} data-issue="reason">
              {T.reasonRequired}
            </p>
          ) : null}
          <div className={styles.actions}>
            <Button type="button" variant="primary" disabled={frozen} onClick={() => decide('approve')}>
              {T.approve}
            </Button>
            <Button type="button" variant="danger" disabled={frozen} onClick={() => decide('reject')}>
              {T.reject}
            </Button>
          </div>
        </div>
      )}
      <div className={styles.actions}>
        <Button type="button" variant="ghost" disabled={frozen} onClick={onClose}>
          {T.close}
        </Button>
      </div>
    </section>
  )
}
