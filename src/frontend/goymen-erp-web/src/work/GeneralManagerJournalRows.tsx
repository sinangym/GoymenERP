/**
 * WRK-03 slice 3 (KLN-D129, KLN-D136) — the General Manager journal rows of Onaylarım, decided on the row.
 *
 * Each row is one Work inbox item (journal reversal or normal draft / virman waiting for the General Manager) and reads its
 * own preview: the owner's waiting cycle — total debit with its currency code, the source document, the proposer and the
 * first approver with the time, and `canDecide`. Every fact is the server's; the amount is formatted only.
 *
 *  - Approve / Reject only when `canDecide`. Reject asks for a reason (required, at most 500 characters; a blank one is
 *    refused here and nothing is sent). The command sends `expectedVersion` = the preview's version and an
 *    `Idempotency-Key`; an unknown outcome keeps that key, so "resend" can only replay it.
 *  - An excluded person sees no button, only the owner's reason (four-eyes) and any lockout.
 *  - A preview that cannot be read (503, broken answer, no network…) closes only that row: "Ayrıntı şu an okunamadı", no
 *    button; the list and the other rows stay.
 *
 * The separate General Manager screen (`GeneralManagerReversalsPage`) stays: one record, two views.
 */

import { useState, type ReactNode } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router'
import { ACCOUNTING_CAPABILITY, journalReversalApprovalPath } from '../accounting/capabilities'
import { shortRef } from '../accounting/accountingText'
import { formatDecimalTextTr } from '../finance/decimalText'
import { useScopedCommandAttempt } from '../settings/useCommandAttempt'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { fetchGmJournalPreview, sendGmJournalDecision } from './gmJournalDecisionApi'
import {
  GM_JOURNAL_REASON_MAX,
  GM_JOURNAL_REVERSAL_KIND,
  gmJournalRowLink,
  isGmJournalDecisionRequest,
  validGmJournalRejectionReason,
  type GmJournalApprovalItem,
  type GmJournalDecisionRequest,
  type GmJournalDecisionResult,
  type GmJournalFacts,
  type GmJournalKind,
  type GmJournalPreview,
} from './gmJournalDecisionContract'
import { GM_JOURNAL_TEXT as T, gmCannotDecideText, gmRecordKindText } from './gmJournalText'
import { formatInstant, type ApprovalSource } from './workText'
import styles from './Work.module.css'

/** The table's column count; an unreadable item spans the whole row. */
export const GM_JOURNAL_COLUMNS = 8

function useCompany() {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  return { shell, namespace, companyId }
}

function usePreview(kind: GmJournalKind, id: string) {
  const { shell, namespace, companyId } = useCompany()
  const boundary = useAuthBoundary()
  return useQuery({
    queryKey: [namespace ?? 'no-context', shell.routeEntryGeneration, 'work-gm-journal-preview', kind, id],
    enabled: namespace !== null && companyId !== null,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchGmJournalPreview(companyId as string, kind, id, signal)
      if (outcome.type === 'http') boundary.report(outcome.status, snapshot)
      return outcome
    },
  })
}

export function GeneralManagerJournalRows({ rows, source }: {
  readonly rows: readonly GmJournalApprovalItem[]
  readonly source: ApprovalSource
}) {
  return <>
    <thead><tr>
      <th scope="col">{T.document}</th>
      <th scope="col">{T.waitingSince}</th>
      <th scope="col" className={styles.numeric}>{T.amount}</th>
      <th scope="col">{T.sourceDocument}</th>
      <th scope="col">{T.proposedBy}</th>
      <th scope="col">{T.firstApproval}</th>
      <th scope="col">{T.decision}</th>
      <th scope="col">{T.record}</th>
    </tr></thead>
    <tbody>{rows.map((row) => <GmJournalRow key={row.approvalId} item={row} source={source} />)}</tbody>
  </>
}

function GmJournalRow({ item, source }: { readonly item: GmJournalApprovalItem; readonly source: ApprovalSource }) {
  const preview = usePreview(item.kind, item.approvalId)
  const outcome = preview.data
  const ready = outcome?.type === 'ok-single' ? outcome.data : null
  const facts = ready?.facts ?? null
  return <tr data-approval-id={item.approvalId} data-kind={item.kind}
    data-preview={outcome === undefined ? 'loading' : ready === null ? 'unavailable' : facts === null ? 'decided' : 'ready'}>
    <td data-label={T.document}>{item.documentLabel}</td>
    <td data-label={T.waitingSince}><time dateTime={item.waitingSinceUtc}>{formatInstant(item.waitingSinceUtc)}</time></td>
    {outcome === undefined
      ? <td colSpan={5} className={styles.muted} aria-busy="true">{T.previewLoading}</td>
      : ready === null
        ? <td colSpan={5} role="status" data-testid="gm-journal-row-unavailable">
          <strong>{T.previewUnavailable}</strong> <span className={styles.muted}>{T.previewUnavailableHelp}</span>
          <UnavailablePointer item={item} source={source} />
        </td>
        : facts === null
          ? <td colSpan={5} className={styles.muted}>{T.notWaiting}</td>
          : <>
            <td className={styles.numeric} data-label={T.amount}><Amount facts={facts} /></td>
            <td data-label={T.sourceDocument}><SourceDocument facts={facts} /></td>
            <td data-label={T.proposedBy}><Person id={facts.proposedBy} /></td>
            <td data-label={T.firstApproval}><FirstApproval facts={facts} /></td>
            <td data-label={T.decision}>
              <GmJournalDecision preview={ready} facts={facts} onReload={() => void preview.refetch()} />
            </td>
          </>}
    <td className={styles.actions} data-label={T.record}><GmJournalLinks item={item} source={source} /></td>
  </tr>
}

/**
 * Where an unreadable row can still be handled: the existing General Manager screen for a reversal, the draft's own page
 * for a normal draft, each under that route's own capability.
 */
function UnavailablePointer({ item, source }: { readonly item: GmJournalApprovalItem; readonly source: ApprovalSource }) {
  const shell = useShellState()
  if (!hasCapability(shell, source.nativeCapability)) return null
  const reversal = item.kind === GM_JOURNAL_REVERSAL_KIND
  return <p data-testid="gm-journal-row-pointer">
    {reversal ? T.previewUnavailableReversalPointer : T.previewUnavailableDraftPointer}{' '}
    <Link to={item.link}>{reversal ? T.previewUnavailableReversalLink : T.previewUnavailableDraftLink}</Link>
  </p>
}

/** The server's total debit text with its currency code, formatted for reading only (never recomputed). */
function Amount({ facts }: { readonly facts: GmJournalFacts }) {
  return <span data-total={facts.totalDebit}>
    {formatDecimalTextTr(facts.totalDebit) ?? facts.totalDebit}{' '}
    {facts.currencyCode ?? <span className={styles.muted} title={facts.currencyId}>{T.currencyUnknown}</span>}
  </span>
}

function SourceDocument({ facts }: { readonly facts: GmJournalFacts }) {
  return <span data-source-document={facts.sourceDocumentId}>
    <span title={facts.sourceDocumentId}>{shortRef(facts.sourceDocumentId)}</span>
    {facts.financeRejectionEventId === null ? null
      : <> · <span title={facts.financeRejectionEventId}>{T.financeRejection} {shortRef(facts.financeRejectionEventId)}</span></>}
  </span>
}

const Person = ({ id }: { readonly id: string }) => <span title={id} data-person={id}>{shortRef(id)}</span>

function FirstApproval({ facts }: { readonly facts: GmJournalFacts }) {
  return <span data-first-approved-by={facts.firstApprovedBy}>
    <span title={facts.firstApprovedBy}>{shortRef(facts.firstApprovedBy)}</span>{' · '}
    <time dateTime={facts.firstApprovedAtUtc}>{formatInstant(facts.firstApprovedAtUtc)}</time>
  </span>
}

/**
 * "Ayrıntıya git": the row's own verified link (the GM reversal screen, or the draft's detail) under that route's own
 * capability. A reversal also opens its proposal approval page, only for a user holding that page's capability.
 */
function GmJournalLinks({ item, source }: { readonly item: GmJournalApprovalItem; readonly source: ApprovalSource }) {
  const shell = useShellState()
  return <>
    {hasCapability(shell, source.nativeCapability) ? <Link to={item.link}>{source.openNative}</Link> : null}
    {item.kind === GM_JOURNAL_REVERSAL_KIND && hasCapability(shell, ACCOUNTING_CAPABILITY.journalReversalApprove)
      ? <Link to={journalReversalApprovalPath(item.approvalId)}>{T.openProposal}</Link> : null}
  </>
}

function refusalText(status: number, code: string | null): string {
  switch (status) {
    case 400: return T.invalid
    case 401: return T.unauthenticated
    case 403: return T.forbidden
    case 404: return T.notFound
    case 409: return T.conflict
    case 415: return T.unsupported
    case 422:
      // Only the owner's maker/checker codes are the four-eyes rule; any reason this screen does not know keeps the general text.
      if (code === 'accounting_journal_reversal_maker_checker_required' || code === 'accounting_normal_journal_draft_maker_checker_required')
        return T.excludedRefused
      return code === 'accounting_journal_tl_equivalent_missing' ? T.tlEquivalentMissing : T.refusedOther(status, code)
    default: return T.refusedOther(status, code)
  }
}

/** The decision controls of one waiting cycle: buttons only when the owner says the caller can decide. */
function GmJournalDecision({ preview, facts, onReload }: {
  readonly preview: GmJournalPreview
  readonly facts: GmJournalFacts
  readonly onReload: () => void
}) {
  const { companyId } = useCompany()
  const attempt = useScopedCommandAttempt<GmJournalDecisionRequest, GmJournalDecisionResult>(
    `work-gm-journal:${preview.kind}:${preview.itemId}`,
    (payload, key) => sendGmJournalDecision(companyId as string, preview.kind, preview.itemId, payload, key),
    isGmJournalDecisionRequest)
  const [rejecting, setRejecting] = useState(false)
  const [reason, setReason] = useState('')
  const [reasonError, setReasonError] = useState(false)
  const status = attempt.status

  if (status.kind === 'applied') {
    return <p role="status" data-testid="gm-journal-outcome" data-state={status.data.state}>
      {status.replayed ? T.replayed : status.data.state === 'Approved' ? T.approved : T.rejected}
    </p>
  }
  if (status.kind === 'unknown') {
    return <div role="alert" data-testid="gm-journal-unknown">
      <p><strong>{T.unknownTitle}</strong></p>
      <p>{T.unknownHelp}</p>
      {status.kind === 'unknown' && status.edited === true ? <p>{T.unknownEdited}</p> : null}
      <Button type="button" onClick={() => void attempt.retry()}>{T.resend}</Button>
    </div>
  }
  if (!facts.canDecide) {
    return <div data-testid="gm-journal-excluded">
      <p><strong>{T.cannotDecideTitle}</strong></p>
      {facts.cannotDecideReason === null ? null : <p>{gmCannotDecideText(facts.cannotDecideReason)}</p>}
      {facts.lockoutReason === null ? null : <p>{T.lockoutNoEligibleApprover}</p>}
    </div>
  }

  const busy = status.kind === 'busy'
  const send = (approve: boolean) => {
    if (!approve && !validGmJournalRejectionReason(reason)) {
      setReasonError(true)
      return
    }
    setReasonError(false)
    void attempt.run({ expectedVersion: preview.sourceVersion, approve, reason: approve ? null : reason.trim() })
  }
  const reasonId = `gm-journal-reason-${preview.itemId}`
  return <div data-testid="gm-journal-decision">
    {status.kind === 'refused'
      ? <div role="alert" data-testid="gm-journal-refused" data-status={status.status}>
        <p>{refusalText(status.status, status.code)}</p>
        {status.status === 409 && preview.kind !== GM_JOURNAL_REVERSAL_KIND ? <p>{T.conflictDraft}</p> : null}
        {status.status === 409 ? <Button type="button" onClick={onReload}>{T.reload}</Button> : null}
      </div>
      : null}
    {facts.lockoutReason === null ? null : <p className={styles.muted}>{T.lockoutNoEligibleApprover}</p>}
    {rejecting
      ? <div>
        <label htmlFor={reasonId}>{T.rejectReason}</label>
        <textarea id={reasonId} value={reason} aria-invalid={reasonError} aria-describedby={`${reasonId}-help`}
          onChange={(event) => setReason(event.target.value)} rows={3} />
        <p id={`${reasonId}-help`} className={styles.muted}>{T.rejectReasonHelp} {reason.trim().length}/{GM_JOURNAL_REASON_MAX}</p>
        {reasonError ? <p role="alert" data-testid="gm-journal-reason-error">{T.reasonRequired}</p> : null}
        <div className={styles.actions}>
          <Button type="button" variant="danger" disabled={busy} onClick={() => send(false)}>{busy ? T.busy : T.sendReject}</Button>
          <Button type="button" variant="ghost" disabled={busy} onClick={() => { setRejecting(false); setReasonError(false) }}>{T.cancel}</Button>
        </div>
      </div>
      : <div className={styles.actions}>
        <Button type="button" variant="primary" disabled={busy} onClick={() => send(true)}>{busy ? T.busy : T.approve}</Button>
        <Button type="button" disabled={busy} onClick={() => setRejecting(true)}>{T.reject}</Button>
      </div>}
    <p className={styles.muted}>{T.serverRechecks}</p>
  </div>
}

/**
 * The detail of one General Manager journal record (`/onaylarim/{kind}/{id}`): the same preview, facts and decision as the
 * row. A preview that cannot be read shows its state; nothing is decided from it.
 */
export function GeneralManagerJournalDetail({ source, approvalId, backLink }: {
  readonly source: ApprovalSource
  readonly approvalId: string
  readonly backLink: ReactNode
}) {
  const kind = source.kind as GmJournalKind
  const preview = usePreview(kind, approvalId)
  const outcome = preview.data
  const shell = useShellState()
  if (outcome === undefined || outcome.type !== 'ok-single') {
    return <section className={styles.page} aria-label={source.subject}>
      {backLink}
      {outcome === undefined
        ? <StateBlock state={{ kind: 'initial-loading' }} subject={source.subject} />
        : <div role="status" data-testid="gm-journal-detail-unavailable">
          <p><strong>{T.previewUnavailable}</strong></p>
          <StateBlock state={classifyOutcome(outcome)} subject={source.subject} onRetry={() => void preview.refetch()} />
        </div>}
    </section>
  }
  const ready = outcome.data
  const facts = ready.facts
  return <article className={styles.page} aria-labelledby="gm-journal-heading">
    {backLink}
    <header className={styles.header}><h1 id="gm-journal-heading">{source.detailHeading}</h1></header>
    {facts === null
      ? <p>{T.notWaiting}</p>
      : <>
        <dl className={styles.facts} data-testid="gm-journal-facts">
          <div><dt>{T.document}</dt><dd>{ready.documentLabel}</dd></div>
          <div><dt>{T.recordKind}</dt><dd>{gmRecordKindText(facts.recordKind)}</dd></div>
          <div><dt>{T.amount}</dt><dd><Amount facts={facts} /></dd></div>
          <div><dt>{T.accountingDate}</dt><dd>{facts.accountingDate}</dd></div>
          <div><dt>{T.transactionDate}</dt><dd>{facts.transactionDate}</dd></div>
          {facts.reason === null ? null : <div><dt>{T.reason}</dt><dd>{facts.reason}</dd></div>}
          <div><dt>{T.sourceDocument}</dt><dd><SourceDocument facts={facts} /></dd></div>
          <div><dt>{T.proposedBy}</dt><dd><Person id={facts.proposedBy} /></dd></div>
          <div><dt>{T.firstApproval}</dt><dd><FirstApproval facts={facts} /></dd></div>
          <div><dt>{T.version}</dt><dd>{ready.sourceVersion}</dd></div>
        </dl>
        <GmJournalDecision preview={ready} facts={facts} onReload={() => void preview.refetch()} />
      </>}
    <p className={styles.actions}>
      {hasCapability(shell, source.nativeCapability) ? <Link className={styles.primaryLink} to={gmRowLinkOf(ready)}>{source.openNative}</Link> : null}
      {kind === GM_JOURNAL_REVERSAL_KIND && hasCapability(shell, ACCOUNTING_CAPABILITY.journalReversalApprove)
        ? <Link to={journalReversalApprovalPath(approvalId)}>{T.openProposal}</Link> : null}
    </p>
  </article>
}

const gmRowLinkOf = (preview: GmJournalPreview) => gmJournalRowLink(preview.kind, preview.itemId)
