import type { OpeningBatchView } from './openingBatchContract'
import { OPENING_BATCH_STATUS_TEXT, OPENING_BATCH_TEXT as T, openingBatchIssueText } from './openingBatchText'
import styles from './inventory.module.css'

/** The stored batch as facts; every value is the server's decoded record, nothing is recomputed. */
export function OpeningBatchFacts({ batch }: { readonly batch: OpeningBatchView }) {
  return <dl className={styles.facts}>
    <div><dt>{T.statusLabel}</dt><dd>{OPENING_BATCH_STATUS_TEXT[batch.status]}</dd></div>
    <div><dt>{T.fileNameLabel}</dt><dd>{batch.fileName}</dd></div>
    <div><dt>{T.countedOnLabel}</dt><dd>{batch.countedOn}</dd></div>
    <div><dt>{T.linesLabel}</dt><dd>{batch.lineCount}</dd></div>
    <div><dt>{T.totalKgLabel}</dt><dd>{batch.totalKg}</dd></div>
    <div><dt>{T.hashLabel}</dt><dd className={styles.mono}>{batch.contentSha256}</dd></div>
    <div><dt>{T.submittedByLabel}</dt><dd className={styles.mono}>{batch.submittedBy}</dd></div>
    <div><dt>{T.submittedAtLabel}</dt><dd>{batch.submittedAtUtc}</dd></div>
    {batch.decidedBy === null ? null : <div><dt>{T.decidedByLabel}</dt><dd className={styles.mono}>{batch.decidedBy}</dd></div>}
    {batch.decidedAtUtc === null ? null : <div><dt>{T.decidedAtLabel}</dt><dd>{batch.decidedAtUtc}</dd></div>}
    {batch.decisionReason === null ? null : <div><dt>{T.reasonLabel}</dt><dd>{batch.decisionReason}</dd></div>}
    {batch.status === 'Approved' ? <div><dt>{T.appliedLabel}</dt><dd>{batch.appliedPieces} / {batch.lineCount - batch.excludedPieces}</dd></div> : null}
    {batch.excludedPieces > 0 ? <div><dt>{T.excludedLabel}</dt><dd>{batch.excludedPieces}</dd></div> : null}
    {batch.applyFailureCode === null ? null : <div><dt>{T.applyFailureLabel}</dt><dd>{openingBatchIssueText(batch.applyFailureCode)}</dd></div>}
  </dl>
}
