import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { useShellState } from '../shell/shellContext'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { CARI_OPENING_LINES_PER_PAGE, fetchCariOpeningBatchLines } from './openingBatchApi'
import type { CariOpeningBatchIssue, CariOpeningBatchLines, CariOpeningBatchView } from './openingBatchContract'
import {
  CARI_OPENING_ACTION_TEXT,
  CARI_OPENING_LINE_STATE_TEXT,
  CARI_OPENING_ROLE_TEXT,
  CARI_OPENING_STATUS_TEXT,
  CARI_OPENING_TEXT as T,
  cariOpeningFieldText,
  cariOpeningIssueText,
} from './openingBatchText'
import styles from './CariOpeningBatch.module.css'

/** The stored batch as facts; every value is the server's decoded record, nothing is recomputed. */
export function CariOpeningBatchFacts({ batch }: { readonly batch: CariOpeningBatchView }) {
  return <dl className={styles.facts}>
    <div><dt>{T.statusLabel}</dt><dd>{CARI_OPENING_STATUS_TEXT[batch.status]}</dd></div>
    <div><dt>{T.fileNameLabel}</dt><dd>{batch.fileName}</dd></div>
    <div><dt>{T.linesLabel}</dt><dd>{batch.lineCount}</dd></div>
    <div><dt>{T.groupsLabel}</dt><dd>{batch.groupCount}</dd></div>
    <div><dt>{T.createLabel}</dt><dd>{batch.createCount}</dd></div>
    <div><dt>{T.linkLabel}</dt><dd>{batch.linkCount}</dd></div>
    <div><dt>{T.mapLabel}</dt><dd>{batch.mapCount}</dd></div>
    <div><dt>{T.warningCountLabel}</dt><dd>{batch.warningCount}</dd></div>
    <div><dt>{T.hashLabel}</dt><dd className={styles.mono}>{batch.contentSha256}</dd></div>
    <div><dt>{T.submittedByLabel}</dt><dd className={styles.mono}>{batch.submittedBy}</dd></div>
    <div><dt>{T.submittedAtLabel}</dt><dd>{batch.submittedAtUtc}</dd></div>
    {batch.decidedBy === null ? null : <div><dt>{T.decidedByLabel}</dt><dd className={styles.mono}>{batch.decidedBy}</dd></div>}
    {batch.decidedAtUtc === null ? null : <div><dt>{T.decidedAtLabel}</dt><dd>{batch.decidedAtUtc}</dd></div>}
    {batch.decisionReason === null ? null : <div><dt>{T.reasonLabel}</dt><dd>{batch.decisionReason}</dd></div>}
    {batch.status === 'Approved' ? <div><dt>{T.appliedLabel}</dt><dd>{batch.appliedLines} / {batch.lineCount - batch.excludedLines}</dd></div> : null}
    {batch.excludedLines > 0 ? <div><dt>{T.excludedLabel}</dt><dd>{batch.excludedLines}</dd></div> : null}
    {batch.applyFailureCode === null ? null : <div><dt>{T.applyFailureLabel}</dt><dd>{cariOpeningIssueText(batch.applyFailureCode)}</dd></div>}
  </dl>
}

/** Line, field and reason of refused or blocked lines. */
export function CariOpeningIssueTable({ issues, label }: { readonly issues: readonly CariOpeningBatchIssue[]; readonly label: string }) {
  return <div className={styles.tableWrap}><table aria-label={label}><thead><tr>
    <th scope="col">{T.lineColumn}</th><th scope="col">{T.fieldColumn}</th><th scope="col">{T.reasonColumn}</th>
  </tr></thead><tbody>
    {issues.map((item) => <tr key={`${item.lineNumber}:${item.field}:${item.code}`}>
      <td>{item.lineNumber}</td><td>{cariOpeningFieldText(item.field)}</td><td>{cariOpeningIssueText(item.code)}</td>
    </tr>)}
  </tbody></table></div>
}

/**
 * The batch's lines a page at a time: what each line does (open a new Cari, link an existing one to this company or map it
 * to the account it already has), the Cari it points at when visible, and its state. The preparer reads `lines`, the
 * approver `review/lines`; a page is never recomputed from another.
 */
export function CariOpeningBatchLinesPanel({ companyId, namespace, batch, forDecision }: {
  readonly companyId: string; readonly namespace: string; readonly batch: CariOpeningBatchView; readonly forDecision: boolean
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const [offset, setOffset] = useState(0)
  const page = useQuery({
    queryKey: ['cari-opening-batch-lines', namespace, batch.batchId, batch.version, forDecision, offset, shell.routeEntryGeneration],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchCariOpeningBatchLines(companyId, batch.batchId, forDecision, offset, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      return result
    },
  })
  const state = (page.isPending ? { kind: 'initial-loading' } : classifyOutcome(page.data ?? { type: 'malformed' })) as RemoteViewState<CariOpeningBatchLines>
  return <section aria-label={T.linesTitle}>
    <h3>{T.linesTitle}</h3>
    {state.kind !== 'ready'
      ? <StateBlock state={state} subject={T.linesSubject} onRetry={() => void page.refetch()} />
      : <>
        <div className={styles.tableWrap}><table aria-label={T.linesTitle}><thead><tr>
          <th scope="col">{T.lineColumn}</th><th scope="col">{T.sourceColumn}</th><th scope="col">{T.legalNameColumn}</th>
          <th scope="col">{T.taxIdColumn}</th><th scope="col">{T.rolesColumn}</th><th scope="col">{T.integrationCodeColumn}</th>
          <th scope="col">{T.actionNameColumn}</th><th scope="col">{T.partyColumn}</th><th scope="col">{T.stateColumn}</th>
          <th scope="col">{T.warningColumn}</th>
        </tr></thead><tbody>
          {state.data.items.map((line) => <tr key={line.lineNumber}>
            <td>{line.lineNumber}</td><td>{`${line.sourceSystem} · ${line.sourceId}`}</td><td>{line.legalName}</td>
            <td className={styles.mono}>{line.taxIdentityNumber
              ?? (line.foreignCountryCode === null ? T.noTaxIdentity : T.foreignIdentity(line.foreignCountryCode))}</td>
            <td>{line.roles.map((role) => CARI_OPENING_ROLE_TEXT[role]).join(', ')}</td>
            <td>{line.integrationCode ?? T.noTaxIdentity}</td>
            <td>{CARI_OPENING_ACTION_TEXT[line.action]}</td>
            <td className={styles.mono}>{line.partyCode ?? T.noTaxIdentity}</td>
            <td>{CARI_OPENING_LINE_STATE_TEXT[line.state]}</td>
            <td>{line.warnings.length === 0 ? T.noTaxIdentity : <ul>{line.warnings.map((code) => <li key={code}>{cariOpeningIssueText(code)}</li>)}</ul>}</td>
          </tr>)}
        </tbody></table></div>
        <div className={styles.pager}>
          <span role="status">{state.data.items.length === 0 ? null
            : T.pageSummary(state.data.offset + 1, state.data.offset + state.data.items.length, state.data.total)}</span>
          <button type="button" disabled={offset === 0} onClick={() => setOffset(Math.max(0, offset - CARI_OPENING_LINES_PER_PAGE))}>
            {T.previousPage}
          </button>
          <button type="button" disabled={state.data.offset + state.data.items.length >= state.data.total}
            onClick={() => setOffset(offset + CARI_OPENING_LINES_PER_PAGE)}>{T.nextPage}</button>
        </div>
      </>}
  </section>
}
