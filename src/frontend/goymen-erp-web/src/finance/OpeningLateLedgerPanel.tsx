import { useQuery } from '@tanstack/react-query'
import { useEffect, useRef, useState } from 'react'
import { useShellState } from '../shell/shellContext'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { claimOpenItemOpeningKey, releaseOpenItemOpeningKey, type OpenItemOpeningKeyBinding } from './OpenItemOpeningBatchHttp'
import type {
  OpeningLateLedgerBatchKind,
  OpeningLateLedgerDecision,
  OpeningLateLedgerView,
  OpeningLateLedgerWaitingLine,
} from './OpeningLateLedgerContract'
import {
  decideOpeningLateLedger,
  fetchOpeningLateLedger,
  openingLateLedgerKeyStoreKey,
  proposeOpeningLateLedger,
  type OpeningLateLedgerAnswer,
  type OpeningLateLedgerProposal,
  type OpeningLateLedgerUnknownReason,
} from './OpeningLateLedgerHttp'
import {
  OPENING_LATE_LEDGER_STATUS_TEXT,
  OPENING_LATE_LEDGER_TEXT as T,
  openingLateLedgerDay,
  openingLateLedgerDeadlineText,
  openingLateLedgerInstant,
  openingLateLedgerIstanbulDay,
  openingLateLedgerProblemText,
  openingLedgerWaitingText,
} from './OpeningLateLedgerText'
import styles from '../cari/CariOpeningBatch.module.css'

export interface OpeningLateLedgerPanelProps {
  readonly binding: OpenItemOpeningKeyBinding
  readonly namespace: string
  readonly batchKind: OpeningLateLedgerBatchKind
  readonly batchId: string
  /** `finance.opening-balances.propose` */
  readonly canPropose: boolean
  /** `finance.opening-balances.approve` */
  readonly canDecide: boolean
  /** Called after a recorded decision, so that the batch's own screen can be read again. */
  readonly onDecided?: () => void
  /** Called after recorded proposals, so that a list of waiting batches can be read again. */
  readonly onProposed?: () => void
}

/**
 * FNS-D310: the one screen for late opening lines of one approved batch, of either kind. The preparer
 * picks waiting lines and writes one day and one reason; each line is sent as its own proposal and gets its own record
 *. Another person approves or rejects them one by one, also after the last day for late documents. Which lines
 * wait, whether that day has passed and whether the month is open are the server's answers. Nothing here writes a line: the approver
 * continues the batch in its own screen.
 */
export function OpeningLateLedgerPanel(props: OpeningLateLedgerPanelProps) {
  const shell = useShellState()
  if (!props.canPropose && !props.canDecide) return null
  return <LateLedger key={`${props.namespace}|${props.batchKind}|${props.batchId}|${shell.routeEntryGeneration}`} {...props}
    generation={shell.routeEntryGeneration} />
}

type Command =
  | { readonly kind: 'propose'; readonly proposal: OpeningLateLedgerProposal }
  | { readonly kind: 'decide'; readonly decisionId: string; readonly lineNumber: number; readonly answer: OpeningLateLedgerAnswer }

/** The commands of one click, one per line, sent one after another; `done` of them are recorded. */
interface Run { readonly commands: readonly Command[]; readonly done: number }

type Attempt =
  | { readonly kind: 'idle' }
  | { readonly kind: 'sending'; readonly run: Run }
  | { readonly kind: 'unknown'; readonly run: Run; readonly key: string; readonly reason: OpeningLateLedgerUnknownReason }
  | { readonly kind: 'refused'; readonly message: string }
  | { readonly kind: 'done'; readonly count: number; readonly status: OpeningLateLedgerDecision['status']; readonly replayed: boolean }

const lineOf = (command: Command) => command.kind === 'propose' ? command.proposal.lineNumber : command.lineNumber

function doneText(count: number, status: OpeningLateLedgerDecision['status']): string {
  if (status === 'Approved') return T.approvedResult
  return status === 'Rejected' ? T.rejectedResult : T.proposedResult(count)
}

function LateLedger({ binding, namespace, batchKind, batchId, canPropose, canDecide, onDecided, onProposed, generation }:
  OpeningLateLedgerPanelProps & { readonly generation: number }) {
  const boundary = useAuthBoundary()
  const [attempt, setAttempt] = useState<Attempt>({ kind: 'idle' })
  const [reviewed, setReviewed] = useState<string | null>(null)
  // A run stops with its screen: the lines not sent yet are not proposed after the person has left.
  const shown = useRef(true)
  useEffect(() => {
    shown.current = true
    return () => { shown.current = false }
  }, [])
  const read = useQuery({
    queryKey: ['opening-late-ledger', namespace, batchKind, batchId, canPropose, generation],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchOpeningLateLedger(binding.companyId, batchKind, batchId, !canPropose, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  const state = (read.isPending ? { kind: 'initial-loading' }
    : classifyOutcome(read.data ?? { type: 'malformed' })) as RemoteViewState<OpeningLateLedgerView>

  function storeKeyOf(command: Command): string | null {
    return openingLateLedgerKeyStoreKey(binding, command.kind,
      command.kind === 'propose' ? `${batchKind}:${batchId}:${command.proposal.lineNumber}` : command.decisionId)
  }

  /** Sends the run from its first unrecorded command; `knownKey` is that command's key when its outcome was unknown. */
  async function send(run: Run, knownKey: string | null) {
    let replayed = false
    for (let done = run.done; done < run.commands.length; done += 1) {
      const command = run.commands[done]
      const storeKey = storeKeyOf(command)
      const key = done === run.done && knownKey !== null ? knownKey : claimOpenItemOpeningKey(storeKey, JSON.stringify(command))
      setAttempt({ kind: 'sending', run: { ...run, done } })
      const snapshot = boundary.capture()
      const outcome = command.kind === 'propose'
        ? await proposeOpeningLateLedger(binding.companyId, command.proposal, key)
        : await decideOpeningLateLedger(binding.companyId, command.decisionId, command.answer, key)
      // The same key is kept for the retry of an unknown outcome: the server answers it once.
      if (outcome.type === 'unknown') {
        if (shown.current) setAttempt({ kind: 'unknown', run: { ...run, done }, key, reason: outcome.reason })
        return
      }
      releaseOpenItemOpeningKey(storeKey, key)
      if (!shown.current) return
      if (outcome.type === 'failed') {
        if (outcome.status === 401 || outcome.status === 403) boundary.report(outcome.status, snapshot)
        setAttempt({ kind: 'refused',
          message: `${T.stoppedAt(lineOf(command), done)} ${openingLateLedgerProblemText(outcome.status, outcome.code)}` })
        break
      }
      replayed ||= outcome.replayed
      if (done + 1 === run.commands.length) {
        setAttempt({ kind: 'done', count: done + 1, status: outcome.decision.status, replayed })
        if (command.kind === 'decide') onDecided?.()
        else onProposed?.()
      }
    }
    // Either way the batch, its lines or its decisions may have moved.
    void read.refetch()
  }

  const busy = attempt.kind === 'sending' || attempt.kind === 'unknown'
  const view = state.kind === 'ready' ? state.data : null
  const open = view?.items.filter((item) => item.status === 'Proposed') ?? []
  const decided = view?.items.filter((item) => item.status !== 'Proposed') ?? []
  const chosen = open.find((item) => item.id === reviewed) ?? open[0]
  return <section className={styles.form} aria-label={T.title} data-part="late-ledger">
    <h3>{T.title}</h3>
    <p>{T.intro}</p>
    {attempt.kind === 'sending' ? <p role="status">{T.sending(attempt.run.done, attempt.run.commands.length)}</p> : null}
    {attempt.kind === 'done'
      ? <p className={styles.successCard} role="status">{doneText(attempt.count, attempt.status)}{attempt.replayed ? ` ${T.replayed}` : ''}</p> : null}
    {attempt.kind === 'refused' ? <p className={styles.error} role="alert">{attempt.message}</p> : null}
    {attempt.kind === 'unknown'
      ? <div className={styles.warningCard} role="alert">
        <p>{attempt.reason === 'offline' ? T.offlineOutcome : T.unknownOutcome}</p>
        {attempt.run.commands.length - attempt.run.done > 1 ? <p>{T.remaining(attempt.run.commands.length - attempt.run.done - 1)}</p> : null}
        <Button type="button" variant="primary" onClick={() => void send(attempt.run, attempt.key)}>{T.resendAction}</Button>
      </div> : null}
    {view === null ? <StateBlock state={state} subject={T.subject} onRetry={() => void read.refetch()} /> : <>
      <p className={view.deadlineState === 'Open' ? undefined : styles.warningCard}>
        {openingLateLedgerDeadlineText(view.deadlineState, view.lastDay)}
      </p>
      {chosen === undefined ? null : <>
        <OpenProposals items={open} chosen={chosen.id} view={view} busy={busy} onReview={setReviewed} />
        <OpenProposal key={chosen.id} proposal={chosen} view={view} own={chosen.proposedBy === binding.actorId} canDecide={canDecide}
          busy={busy} onDecide={(answer) => void send({ done: 0, commands: [{ kind: 'decide', decisionId: chosen.id,
            lineNumber: chosen.lineNumber, answer }] }, null)} />
      </>}
      <Waiting key={`${view.batchVersion}|${view.items.length}`} view={view} busy={busy}
        proposed={new Set(open.map((item) => item.lineNumber))}
        canPropose={canPropose && (view.deadlineState === 'Open' || view.deadlineState === 'Passed')}
        onPropose={(lineNumbers, ledgerOn, reason) => void send({ done: 0, commands: lineNumbers.map((lineNumber) => ({ kind: 'propose',
          proposal: { batchKind, batchId, expectedBatchVersion: view.batchVersion, contentSha256: view.contentSha256, lineNumber,
            ledgerOn, reason, notInOpening: true } })) }, null)} />
      {decided.length === 0 ? null : <History items={decided} />}
    </>}
  </section>
}

const waitingLineOf = (view: OpeningLateLedgerView, lineNumber: number) =>
  view.waitingLines.find((line) => line.lineNumber === lineNumber)

function OpenProposals({ items, chosen, view, busy, onReview }: {
  readonly items: readonly OpeningLateLedgerDecision[]; readonly chosen: string; readonly view: OpeningLateLedgerView
  readonly busy: boolean; readonly onReview: (id: string) => void
}) {
  return <div className={styles.tableWrap}><table aria-label={T.openTitle}><caption>{T.openTitle}</caption><thead><tr>
    <th scope="col">{T.lineColumn}</th><th scope="col">{T.documentColumn}</th><th scope="col">{T.partyNameColumn}</th>
    <th scope="col">{T.amountColumn}</th><th scope="col">{T.ledgerOnLabel}</th><th scope="col">{T.proposedByLabel}</th>
    <th scope="col">{T.reviewColumn}</th>
  </tr></thead><tbody>
    {items.map((item) => {
      const line = waitingLineOf(view, item.lineNumber)
      return <tr key={item.id}>
        <td>{item.lineNumber}</td><td className={styles.mono}>{line?.documentNumber ?? T.noValue}</td><td>{line?.partyName ?? T.noValue}</td>
        <td className={styles.mono}>{line === undefined ? T.noValue : `${line.amount} ${line.currencyCode}`}</td>
        <td>{openingLateLedgerDay(item.ledgerOn)}</td><td className={styles.mono}>{item.proposedBy}</td>
        <td><Button type="button" variant="secondary" disabled={busy || item.id === chosen} aria-label={T.reviewAction(item.lineNumber)}
          onClick={() => onReview(item.id)}>{T.reviewColumn}</Button></td>
      </tr>
    })}
  </tbody></table></div>
}

function OpenProposal({ proposal, view, own, canDecide, busy, onDecide }: {
  readonly proposal: OpeningLateLedgerDecision; readonly view: OpeningLateLedgerView; readonly own: boolean; readonly canDecide: boolean
  readonly busy: boolean; readonly onDecide: (answer: OpeningLateLedgerAnswer) => void
}) {
  const [reason, setReason] = useState('')
  const [hint, setHint] = useState(false)
  const line = waitingLineOf(view, proposal.lineNumber)
  // A list that is cut does not tell whether the line still waits: nobody approves an amount that is not shown.
  const moved = proposal.contentSha256 !== view.contentSha256 || (line === undefined && view.waitingTotal === view.waitingLines.length)
  const unread = !moved && line === undefined

  function decide(approve: boolean) {
    const trimmed = reason.trim()
    if (!approve && trimmed === '') { setHint(true); return }
    setHint(false)
    onDecide({ approve, expectedVersion: proposal.version, reason: approve ? null : trimmed })
  }

  return <div className={styles.form} aria-label={T.openLine(proposal.lineNumber)} role="group">
    <h4>{T.openLine(proposal.lineNumber)}</h4>
    <dl className={styles.facts}>
      <div><dt>{T.documentColumn}</dt><dd className={styles.mono}>{line?.documentNumber ?? T.noValue}</dd></div>
      <div><dt>{T.partyNameColumn}</dt><dd>{line?.partyName ?? T.noValue}</dd></div>
      <div><dt>{T.amountColumn}</dt><dd className={styles.mono}>{line === undefined ? T.noValue : `${line.amount} ${line.currencyCode}`}</dd></div>
      <div><dt>{T.ledgerOnLabel}</dt><dd>{openingLateLedgerDay(proposal.ledgerOn)}</dd></div>
      <div><dt>{T.reasonLabel}</dt><dd>{proposal.reason}</dd></div>
      <div><dt>{T.proposedByLabel}</dt><dd className={styles.mono}>{proposal.proposedBy}</dd></div>
      <div><dt>{T.proposedAtLabel}</dt><dd>{openingLateLedgerInstant(proposal.proposedAtUtc)}</dd></div>
      <div><dt>{T.appliedLastDayLabel}</dt><dd>{openingLateLedgerDay(proposal.appliedLastDay)}</dd></div>
    </dl>
    {openingLateLedgerIstanbulDay(proposal.proposedAtUtc) > proposal.appliedLastDay ? <p className={styles.warningCard}>{T.afterLastDay}</p> : null}
    {moved ? <p className={styles.warningCard}>{T.lineMoved}</p> : null}
    {unread ? <p className={styles.warningCard}>{T.lineUnread}</p> : null}
    {!canDecide ? null : own ? <p>{T.ownProposal}</p> : <>
      <label>{T.decisionReasonLabel}
        <textarea value={reason} maxLength={1000} disabled={busy} onChange={(event) => setReason(event.target.value)} />
      </label>
      {hint ? <p className={styles.error} role="alert">{T.rejectNeedsReason}</p> : null}
      <div className={styles.actions}>
        <Button type="button" variant="primary" disabled={busy || moved || unread} onClick={() => decide(true)}>{T.approveAction}</Button>
        <Button type="button" variant="danger" disabled={busy} onClick={() => decide(false)}>{T.rejectAction}</Button>
      </div>
    </>}
  </div>
}

function Waiting({ view, proposed, canPropose, busy, onPropose }: {
  readonly view: OpeningLateLedgerView; readonly proposed: ReadonlySet<number>; readonly canPropose: boolean; readonly busy: boolean
  readonly onPropose: (lineNumbers: readonly number[], ledgerOn: string, reason: string) => void
}) {
  const [selected, setSelected] = useState<ReadonlySet<number>>(new Set())
  const [ledgerOn, setLedgerOn] = useState('')
  const [reason, setReason] = useState('')
  const [stated, setStated] = useState(false)
  const [hint, setHint] = useState<string | null>(null)
  const lines = view.waitingLines
  if (lines.length === 0) return <p role="status">{T.waitingEmpty}</p>
  const free = lines.map((line) => line.lineNumber).filter((line) => !proposed.has(line))
  const chosen = free.filter((line) => selected.has(line))
  const selecting = canPropose && free.length > 0
  const all = chosen.length === free.length

  function toggle(line: number) {
    const next = new Set(selected)
    if (!next.delete(line)) next.add(line)
    setSelected(next)
  }

  function submit() {
    const missing = chosen.length === 0 ? T.linesRequired : ledgerOn === '' ? T.dayRequired
      : reason.trim() === '' ? T.reasonRequired : stated ? null : T.statementRequired
    setHint(missing)
    if (missing === null) onPropose(chosen, ledgerOn, reason.trim())
  }

  return <>
    <div className={styles.tableWrap}><table aria-label={T.waitingTitle}><caption>{T.waitingTitle}</caption><thead><tr>
      {selecting ? <th scope="col"><label><input type="checkbox" checked={all} disabled={busy}
        onChange={() => setSelected(new Set(all ? [] : free))} /> {T.selectAll}</label></th> : null}
      <th scope="col">{T.lineColumn}</th><th scope="col">{T.documentColumn}</th><th scope="col">{T.partyColumn}</th>
      <th scope="col">{T.partyNameColumn}</th><th scope="col">{T.amountColumn}</th><th scope="col">{T.reasonColumn}</th>
    </tr></thead><tbody>
      {lines.map((line) => <WaitingRow key={line.lineNumber} line={line} selectable={selecting} proposed={proposed.has(line.lineNumber)}
        busy={busy} checked={selected.has(line.lineNumber)} onToggle={toggle} />)}
    </tbody></table></div>
    {view.waitingTotal > lines.length ? <p>{T.waitingMore(lines.length, view.waitingTotal)}</p> : null}
    {!selecting ? null
      : <form className={styles.form} aria-label={T.proposeTitle} noValidate onSubmit={(event) => { event.preventDefault(); submit() }}>
        <h4>{T.proposeTitle}</h4>
        <label>{T.ledgerOnLabel}
          <input type="date" value={ledgerOn} disabled={busy} onChange={(event) => setLedgerOn(event.target.value)} />
        </label>
        <p>{T.ledgerOnHelp}</p>
        <label>{T.reasonLabel}
          <textarea value={reason} maxLength={1000} disabled={busy} onChange={(event) => setReason(event.target.value)} />
        </label>
        <label><input type="checkbox" checked={stated} disabled={busy} onChange={(event) => setStated(event.target.checked)} /> {T.statementLabel}</label>
        {hint === null ? null : <p className={styles.error} role="alert">{hint}</p>}
        <div className={styles.actions}><Button type="submit" variant="primary" disabled={busy}>{T.proposeAction}</Button></div>
      </form>}
  </>
}

function WaitingRow({ line, selectable, proposed, checked, busy, onToggle }: {
  readonly line: OpeningLateLedgerWaitingLine; readonly selectable: boolean; readonly proposed: boolean; readonly checked: boolean; readonly busy: boolean
  readonly onToggle: (line: number) => void
}) {
  return <tr>
    {selectable ? <td>{proposed ? null : <input type="checkbox" aria-label={T.selectLine(line.lineNumber)} checked={checked} disabled={busy}
      onChange={() => onToggle(line.lineNumber)} />}</td> : null}
    <td>{line.lineNumber}</td><td className={styles.mono}>{line.documentNumber}</td><td className={styles.mono}>{line.partyCode}</td>
    <td>{line.partyName}</td><td className={styles.mono}>{`${line.amount} ${line.currencyCode}`}</td>
    <td>{proposed ? T.waitingDecision : openingLedgerWaitingText(line.reasonCode)}</td>
  </tr>
}

function History({ items }: { readonly items: readonly OpeningLateLedgerDecision[] }) {
  return <div className={styles.tableWrap}><table aria-label={T.historyTitle}><caption>{T.historyTitle}</caption><thead><tr>
    <th scope="col">{T.lineColumn}</th><th scope="col">{T.sequenceColumn}</th><th scope="col">{T.ledgerOnLabel}</th>
    <th scope="col">{T.reasonLabel}</th><th scope="col">{T.proposedByLabel}</th><th scope="col">{T.statusColumn}</th>
    <th scope="col">{T.decidedByLabel}</th><th scope="col">{T.decisionReasonColumn}</th>
  </tr></thead><tbody>
    {items.map((item) => <tr key={item.id}>
      <td>{item.lineNumber}</td><td>{item.sequence}</td><td>{openingLateLedgerDay(item.ledgerOn)}</td>
      <td>{item.reason}</td><td className={styles.mono}>{item.proposedBy}</td><td>{OPENING_LATE_LEDGER_STATUS_TEXT[item.status]}</td>
      <td className={styles.mono}>{item.decidedBy ?? T.noValue}</td><td>{item.decisionReason ?? T.noValue}</td>
    </tr>)}
  </tbody></table></div>
}
