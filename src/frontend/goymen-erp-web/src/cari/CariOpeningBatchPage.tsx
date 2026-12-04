import { useState } from 'react'
import { Link } from 'react-router'
import { useShellState } from '../shell/shellContext'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import {
  CARI_OPENING_MAXIMUM_FILE_BYTES,
  previewCariOpeningBatch,
  readCariFileAsBase64,
  submitCariOpeningBatch,
  type CariOpeningBatchFile,
} from './openingBatchApi'
import type { CariOpeningBatchIssue, CariOpeningBatchPreview, CariOpeningBatchView } from './openingBatchContract'
import { CariOpeningIssueTable } from './CariOpeningBatchParts'
import { cariOpeningBatchStatusPath } from './openingBatchRoute'
import { CARI_OPENING_TEXT as T, cariOpeningFieldText, cariOpeningIssueText, cariOpeningProblemText } from './openingBatchText'
import styles from './CariOpeningBatch.module.css'

/**
 * P2-c (YOL-D51, YOL-D54): the preparer's Cari opening file. Preview writes nothing and shows the plan (new Cari, link an
 * existing Cari to this company, map to the account it already has), the blocking issues and the warnings; submit sends the
 * same bytes bound to the hash the preview showed, under one idempotency key kept until the answer is known.
 */
export function CariOpeningBatchPage() {
  const shell = useShellState()
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  if (companyId === null) {
    return <div className={styles.page}><p role="alert">{T.noCompany}</p></div>
  }
  return <CariOpeningUpload key={`${companyId}::${shell.sessionEpoch}`} companyId={companyId} />
}

type Phase =
  | { readonly kind: 'idle' }
  | { readonly kind: 'previewing' }
  | { readonly kind: 'previewed'; readonly file: CariOpeningBatchFile; readonly preview: CariOpeningBatchPreview }
  | { readonly kind: 'submitting'; readonly file: CariOpeningBatchFile; readonly preview: CariOpeningBatchPreview; readonly key: string }
  | { readonly kind: 'unknown'; readonly file: CariOpeningBatchFile; readonly preview: CariOpeningBatchPreview; readonly key: string }
  | { readonly kind: 'submitted'; readonly batch: CariOpeningBatchView; readonly replayed: boolean }

function CariOpeningUpload({ companyId }: { readonly companyId: string }) {
  const boundary = useAuthBoundary()
  const [chosen, setChosen] = useState<File | null>(null)
  const [phase, setPhase] = useState<Phase>({ kind: 'idle' })
  const [message, setMessage] = useState<string | null>(null)
  const [refusedIssues, setRefusedIssues] = useState<readonly CariOpeningBatchIssue[]>([])

  function choose(file: File | null) {
    setChosen(file)
    setMessage(null)
    setRefusedIssues([])
    if (phase.kind === 'previewed') setPhase({ kind: 'idle' })
  }

  async function preview() {
    setMessage(null)
    setRefusedIssues([])
    if (chosen === null) { setMessage(T.fileRequired); return }
    if (chosen.size > CARI_OPENING_MAXIMUM_FILE_BYTES) { setMessage(T.fileTooLarge); return }
    setPhase({ kind: 'previewing' })
    const snapshot = boundary.capture()
    let contentBase64: string
    try {
      contentBase64 = await readCariFileAsBase64(chosen)
    } catch {
      setPhase({ kind: 'idle' })
      setMessage(T.fileUnreadable)
      return
    }
    const file: CariOpeningBatchFile = { fileName: chosen.name, contentBase64 }
    const outcome = await previewCariOpeningBatch(companyId, file)
    if (outcome.type === 'previewed') { setPhase({ kind: 'previewed', file, preview: outcome.preview }); return }
    setPhase({ kind: 'idle' })
    if (outcome.type === 'refused') {
      if (outcome.status === 401 || outcome.status === 403) boundary.report(outcome.status, snapshot)
      setMessage(cariOpeningProblemText(outcome.status, outcome.code))
      return
    }
    setMessage(T.unknownOutcome)
  }

  async function submit(file: CariOpeningBatchFile, previewed: CariOpeningBatchPreview, key: string) {
    setMessage(null)
    setRefusedIssues([])
    setPhase({ kind: 'submitting', file, preview: previewed, key })
    const snapshot = boundary.capture()
    const outcome = await submitCariOpeningBatch(companyId, file, previewed.contentSha256, key)
    if (outcome.type === 'applied') { setPhase({ kind: 'submitted', batch: outcome.response, replayed: outcome.replayed }); return }
    if (outcome.type === 'unknown') { setPhase({ kind: 'unknown', file, preview: previewed, key }); setMessage(T.unknownOutcome); return }
    if (outcome.status === 401 || outcome.status === 403) boundary.report(outcome.status, snapshot)
    setPhase({ kind: 'previewed', file, preview: previewed })
    setRefusedIssues(outcome.issues)
    setMessage(cariOpeningProblemText(outcome.status, outcome.code))
  }

  const busy = phase.kind === 'previewing' || phase.kind === 'submitting'
  const shown = phase.kind === 'previewed' || phase.kind === 'submitting' || phase.kind === 'unknown' ? phase : null
  const issues = refusedIssues.length > 0 ? refusedIssues : shown?.preview.issues ?? []

  return <div className={styles.page}>
    <header className={styles.header}>
      <div><p className={styles.eyebrow}>{T.eyebrow}</p><h1>{T.uploadTitle}</h1></div>
    </header>
    <p>{T.uploadIntro}</p>
    {phase.kind === 'submitted'
      ? <section className={styles.successCard} role="status">
        <h2>{T.submittedTitle}</h2>
        {phase.replayed ? <p>{T.submittedReplay}</p> : null}
        <p>{phase.batch.fileName} · {T.groupsSummary(phase.batch.lineCount, phase.batch.groupCount)}</p>
        <Link className={styles.primaryLink} to={cariOpeningBatchStatusPath(phase.batch.batchId)}>{T.openBatch}</Link>
      </section>
      : <form className={styles.form} onSubmit={(event) => { event.preventDefault(); void preview() }}>
        <label>{T.fileLabel}
          <input type="file" accept=".csv,text/csv" disabled={busy || phase.kind === 'unknown'}
            onChange={(event) => choose(event.target.files?.[0] ?? null)} />
        </label>
        <div className={styles.actions}>
          <button type="submit" disabled={busy || phase.kind === 'unknown'}>{phase.kind === 'previewing' ? T.previewing : T.previewAction}</button>
        </div>
      </form>}
    {message === null ? null : <p className={styles.error} role="alert">{message}</p>}
    {shown === null ? null : <section aria-label={T.previewTitle}>
      <h2>{T.previewTitle}</h2>
      <dl className={styles.facts}>
        <div><dt>{T.fileNameLabel}</dt><dd>{shown.preview.fileName}</dd></div>
        <div><dt>{T.linesLabel}</dt><dd>{shown.preview.lineCount}</dd></div>
        <div><dt>{T.groupsLabel}</dt><dd>{shown.preview.groupCount}</dd></div>
        <div><dt>{T.createLabel}</dt><dd>{shown.preview.createCount}</dd></div>
        <div><dt>{T.linkLabel}</dt><dd>{shown.preview.linkCount}</dd></div>
        <div><dt>{T.mapLabel}</dt><dd>{shown.preview.mapCount}</dd></div>
        <div><dt>{T.hashLabel}</dt><dd className={styles.mono}>{shown.preview.contentSha256}</dd></div>
      </dl>
      <h3>{T.issuesTitle}</h3>
      {issues.length === 0 ? <p role="status">{T.noIssues}</p> : <CariOpeningIssueTable issues={issues} label={T.issuesTitle} />}
      {shown.preview.warnings.length === 0 ? null : <>
        <h3>{T.warningsTitle}</h3>
        <div className={styles.tableWrap}><table aria-label={T.warningsTitle}><thead><tr>
          <th scope="col">{T.lineColumn}</th><th scope="col">{T.fieldColumn}</th><th scope="col">{T.warningColumn}</th>
          <th scope="col">{T.partyColumn}</th>
        </tr></thead><tbody>
          {shown.preview.warnings.map((item) => <tr key={`${item.lineNumber}:${item.field}:${item.code}:${item.partyCode ?? ''}`}>
            <td>{item.lineNumber}</td><td>{cariOpeningFieldText(item.field)}</td><td>{cariOpeningIssueText(item.code)}</td>
            <td className={styles.mono}>{item.partyCode ?? T.noTaxIdentity}</td>
          </tr>)}
        </tbody></table></div>
      </>}
      <div className={styles.actions}>
        {shown.kind === 'unknown'
          ? <button type="button" onClick={() => void submit(shown.file, shown.preview, shown.key)}>{T.resendAction}</button>
          : <button type="button" disabled={shown.kind === 'submitting' || issues.length > 0 || shown.preview.lineCount === 0}
            onClick={() => void submit(shown.file, shown.preview, globalThis.crypto.randomUUID())}>
            {shown.kind === 'submitting' ? T.submitting : T.submitAction}
          </button>}
      </div>
    </section>}
  </div>
}
