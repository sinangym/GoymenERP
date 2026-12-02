import { useState } from 'react'
import { Link } from 'react-router'
import { useShellState } from '../shell/shellContext'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { INVENTORY_OPENING_ROUTE, inventoryOpeningBatchPath } from './capabilities'
import {
  OPENING_BATCH_MAXIMUM_FILE_BYTES,
  previewOpeningBatch,
  readFileAsBase64,
  submitOpeningBatch,
  type OpeningBatchFile,
} from './openingBatchApi'
import { isDateOnly, type OpeningBatchIssue, type OpeningBatchPreview, type OpeningBatchView } from './openingBatchContract'
import { OPENING_BATCH_TEXT as T, openingBatchFieldText, openingBatchIssueText, openingBatchProblemText } from './openingBatchText'
import styles from './inventory.module.css'

/**
 * P2-b (YOL-D51, YOL-D54): the preparer's upload. Preview writes nothing; submit sends the same bytes bound to the hash
 * the preview showed, under one idempotency key kept until the answer is known (a lost answer is resent with it).
 */
export function InventoryOpeningBatchPage() {
  const shell = useShellState()
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  if (companyId === null) {
    return <div className={styles.page}><p role="alert">Yetkili tek şirket bağlamı seçilmeden açılış stoku kullanılamaz.</p></div>
  }
  return <OpeningBatchUpload key={`${companyId}::${shell.sessionEpoch}`} companyId={companyId} />
}

type Phase =
  | { readonly kind: 'idle' }
  | { readonly kind: 'previewing' }
  | { readonly kind: 'previewed'; readonly file: OpeningBatchFile; readonly preview: OpeningBatchPreview }
  | { readonly kind: 'submitting'; readonly file: OpeningBatchFile; readonly preview: OpeningBatchPreview; readonly key: string }
  | { readonly kind: 'unknown'; readonly file: OpeningBatchFile; readonly preview: OpeningBatchPreview; readonly key: string }
  | { readonly kind: 'submitted'; readonly batch: OpeningBatchView; readonly replayed: boolean }

function OpeningBatchUpload({ companyId }: { readonly companyId: string }) {
  const boundary = useAuthBoundary()
  const [chosen, setChosen] = useState<File | null>(null)
  const [countedOn, setCountedOn] = useState('')
  const [phase, setPhase] = useState<Phase>({ kind: 'idle' })
  const [message, setMessage] = useState<string | null>(null)
  const [refusedIssues, setRefusedIssues] = useState<readonly OpeningBatchIssue[]>([])

  function reset(next: () => void) {
    next()
    setMessage(null)
    setRefusedIssues([])
    if (phase.kind === 'previewed') setPhase({ kind: 'idle' })
  }

  async function preview() {
    setMessage(null)
    setRefusedIssues([])
    if (chosen === null || !isDateOnly(countedOn)) { setMessage(T.fileRequired); return }
    if (chosen.size > OPENING_BATCH_MAXIMUM_FILE_BYTES) { setMessage(T.fileTooLarge); return }
    setPhase({ kind: 'previewing' })
    const snapshot = boundary.capture()
    let contentBase64: string
    try {
      contentBase64 = await readFileAsBase64(chosen)
    } catch {
      setPhase({ kind: 'idle' })
      setMessage(T.fileUnreadable)
      return
    }
    const file: OpeningBatchFile = { fileName: chosen.name, countedOn, contentBase64 }
    const outcome = await previewOpeningBatch(companyId, file)
    if (outcome.type === 'previewed') { setPhase({ kind: 'previewed', file, preview: outcome.preview }); return }
    setPhase({ kind: 'idle' })
    if (outcome.type === 'refused') {
      if (outcome.status === 401 || outcome.status === 403) boundary.report(outcome.status, snapshot)
      setMessage(openingBatchProblemText(outcome.status, outcome.code))
      return
    }
    setMessage(T.unknownOutcome)
  }

  async function submit(file: OpeningBatchFile, previewed: OpeningBatchPreview, key: string) {
    setMessage(null)
    setRefusedIssues([])
    setPhase({ kind: 'submitting', file, preview: previewed, key })
    const snapshot = boundary.capture()
    const outcome = await submitOpeningBatch(companyId, file, previewed.contentSha256, key)
    if (outcome.type === 'applied') { setPhase({ kind: 'submitted', batch: outcome.response, replayed: outcome.replayed }); return }
    if (outcome.type === 'unknown') { setPhase({ kind: 'unknown', file, preview: previewed, key }); setMessage(T.unknownOutcome); return }
    if (outcome.status === 401 || outcome.status === 403) boundary.report(outcome.status, snapshot)
    setPhase({ kind: 'previewed', file, preview: previewed })
    setRefusedIssues(outcome.issues)
    setMessage(openingBatchProblemText(outcome.status, outcome.code))
  }

  const busy = phase.kind === 'previewing' || phase.kind === 'submitting'
  const shown = phase.kind === 'previewed' || phase.kind === 'submitting' || phase.kind === 'unknown' ? phase : null
  const issues = refusedIssues.length > 0 ? refusedIssues : shown?.preview.issues ?? []

  return <div className={styles.page}>
    <header className={styles.header}>
      <div><p className={styles.eyebrow}>{T.eyebrow}</p><h1>{T.uploadTitle}</h1></div>
      <Link to={INVENTORY_OPENING_ROUTE.home}>{T.homeLink}</Link>
    </header>
    <p>{T.uploadIntro}</p>
    {phase.kind === 'submitted'
      ? <section className={styles.successCard} role="status">
        <h2>{T.submittedTitle}</h2>
        {phase.replayed ? <p>{T.submittedReplay}</p> : null}
        <p>{phase.batch.fileName} · {phase.batch.lineCount} satır · {phase.batch.totalKg} kg</p>
        <Link className={styles.primaryLink} to={inventoryOpeningBatchPath(phase.batch.batchId)}>{T.openBatch}</Link>
      </section>
      : <form className={styles.form} onSubmit={(event) => { event.preventDefault(); void preview() }}>
        <label>{T.fileLabel}
          <input type="file" accept=".csv,text/csv" disabled={busy || phase.kind === 'unknown'}
            onChange={(event) => reset(() => setChosen(event.target.files?.[0] ?? null))} />
        </label>
        <label>{T.countedOnLabel}
          <input type="date" value={countedOn} disabled={busy || phase.kind === 'unknown'}
            onChange={(event) => reset(() => setCountedOn(event.target.value))} />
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
        <div><dt>{T.countedOnLabel}</dt><dd>{shown.preview.countedOn}</dd></div>
        <div><dt>{T.linesLabel}</dt><dd>{shown.preview.lineCount}</dd></div>
        <div><dt>{T.totalKgLabel}</dt><dd>{shown.preview.totalKg}</dd></div>
        <div><dt>{T.hashLabel}</dt><dd className={styles.mono}>{shown.preview.contentSha256}</dd></div>
      </dl>
      {shown.preview.locations.length === 0 ? null : <>
        <h3>{T.locationsTitle}</h3>
        <div className={styles.tableWrap}><table aria-label={T.locationsTitle}><thead><tr><th scope="col">{T.locationColumn}</th><th scope="col">{T.piecesColumn}</th><th scope="col">{T.kgColumn}</th></tr></thead><tbody>
          {shown.preview.locations.map((location) => <tr key={location.locationCode}><td>{location.locationCode}</td><td>{location.pieces}</td><td>{location.totalKg}</td></tr>)}
        </tbody></table></div>
      </>}
      <h3>{T.issuesTitle}</h3>
      {issues.length === 0
        ? <p role="status">{T.noIssues}</p>
        : <div className={styles.tableWrap}><table aria-label={T.issuesTitle}><thead><tr><th scope="col">{T.lineColumn}</th><th scope="col">{T.fieldColumn}</th><th scope="col">{T.reasonColumn}</th></tr></thead><tbody>
          {issues.map((item) => <tr key={`${item.lineNumber}:${item.field}:${item.code}`}><td>{item.lineNumber}</td><td>{openingBatchFieldText(item.field)}</td><td>{openingBatchIssueText(item.code)}</td></tr>)}
        </tbody></table></div>}
      <div className={styles.actions}>
        {shown.kind === 'unknown'
          ? <button type="button" onClick={() => void submit(shown.file, shown.preview, shown.key)}>{T.resendAction}</button>
          : <button type="button" disabled={shown.kind === 'submitting' || issues.length > 0}
            onClick={() => void submit(shown.file, shown.preview, globalThis.crypto.randomUUID())}>
            {shown.kind === 'submitting' ? T.submitting : T.submitAction}
          </button>}
      </div>
    </section>}
  </div>
}
