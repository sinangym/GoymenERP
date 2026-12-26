import { useState } from 'react'
import { Link } from 'react-router'
import { useShellState } from '../shell/shellContext'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { INVENTORY_OPENING_ROUTE } from './capabilities'
import { readFileAsBase64 } from './openingBatchApi'
import { OPENING_COST_FILE_MAXIMUM_BYTES, previewOpeningCostFile, type OpeningCostFilePreview } from './openingCostFile'
import { OPENING_COST_FILE_TEXT as T, openingCostFileIssueText, openingCostFileProblemText } from './openingCostFileText'
import styles from './inventory.module.css'

/** Z-05 opening cost file preview: reads and checks a file on the server; stores nothing. */
export function InventoryOpeningCostFilePage() {
  const shell = useShellState()
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  if (companyId === null) return <div className={styles.page}><p role="alert">{T.noCompany}</p></div>
  return <CostFilePreview key={`${companyId}::${shell.sessionEpoch}`} companyId={companyId} />
}

function CostFilePreview({ companyId }: { readonly companyId: string }) {
  const boundary = useAuthBoundary()
  const [chosen, setChosen] = useState<File | null>(null)
  const [busy, setBusy] = useState(false)
  const [preview, setPreview] = useState<OpeningCostFilePreview | null>(null)
  const [message, setMessage] = useState<string | null>(null)

  async function run() {
    setMessage(null); setPreview(null)
    if (chosen === null) { setMessage(T.fileRequired); return }
    if (chosen.size > OPENING_COST_FILE_MAXIMUM_BYTES) { setMessage(T.fileTooLarge); return }
    setBusy(true)
    const snapshot = boundary.capture()
    let content: string
    try { content = await readFileAsBase64(chosen) } catch { setBusy(false); setMessage(T.fileUnreadable); return }
    const outcome = await previewOpeningCostFile(companyId, chosen.name, content)
    setBusy(false)
    if (outcome.type === 'previewed') { setPreview(outcome.preview); return }
    if (outcome.type === 'refused') {
      if (outcome.status === 401 || outcome.status === 403) boundary.report(outcome.status, snapshot)
      setMessage(openingCostFileProblemText(outcome.status, outcome.code)); return
    }
    setMessage(T.previewUnknown)
  }

  return <div className={styles.page}>
    <header className={styles.header}>
      <div><p className={styles.eyebrow}>{T.eyebrow}</p><h1>{T.title}</h1></div>
      <Link to={INVENTORY_OPENING_ROUTE.home}>{T.homeLink}</Link>
    </header>
    <p>{T.intro}</p>
    <p>{T.columns}</p>
    <p>{T.pending}</p>
    <form className={styles.form} onSubmit={(event) => { event.preventDefault(); void run() }}>
      <label>{T.fileLabel}
        <input type="file" accept=".csv,text/csv" disabled={busy}
          onChange={(event) => { setChosen(event.target.files?.[0] ?? null); setPreview(null); setMessage(null) }} />
      </label>
      <div className={styles.actions}><button type="submit" disabled={busy}>{busy ? T.previewing : T.previewAction}</button></div>
    </form>
    {message === null ? null : <p className={styles.error} role="alert">{message}</p>}
    {preview === null ? null : <section aria-label={T.previewTitle}>
      <h2>{T.previewTitle}</h2>
      <p role="status">{preview.acceptable ? T.acceptable : T.notAcceptable(preview.issues.length)}</p>
      <dl className={styles.facts}>
        <div><dt>{T.lineCount}</dt><dd>{preview.lineCount}</dd></div>
        <div><dt>{T.fileId}</dt><dd className={styles.mono}>{preview.fileId}</dd></div>
      </dl>
      <p>{T.fileIdHelp}</p>
      {preview.issues.length === 0 ? null : <>
        <h3>{T.issuesTitle}</h3>
        <div className={styles.tableWrap}><table aria-label={T.issuesTitle}><thead><tr>
          <th scope="col">{T.lineColumn}</th><th scope="col">{T.fieldColumn}</th><th scope="col">{T.problemColumn}</th></tr></thead><tbody>
          {preview.issues.map((issue, index) => <tr key={`${issue.lineNumber}-${issue.field}-${index}`}>
            <td>{issue.lineNumber}</td><td>{issue.field}</td><td>{openingCostFileIssueText(issue.code)}</td></tr>)}
        </tbody></table></div>
      </>}
      {preview.lines.length === 0 ? null : <>
        <h3>{T.linesTitle}</h3>
        <div className={styles.tableWrap}><table aria-label={T.linesTitle}><thead><tr>
          <th scope="col">{T.lineColumn}</th><th scope="col">{T.codeColumn}</th><th scope="col">{T.classColumn}</th>
          <th scope="col">{T.locationColumn}</th><th scope="col">{T.kgColumn}</th><th scope="col">{T.costColumn}</th><th scope="col">{T.basisColumn}</th>
        </tr></thead><tbody>
          {preview.lines.map((line) => <tr key={line.lineNumber}><td>{line.lineNumber}</td><td>{line.mikroStockCode}</td>
            <td>{line.stockClass ?? T.noClass}</td><td>{line.locationCode}</td><td>{line.quantityKg}</td><td>{line.unitCostPerKg}</td><td>{line.basis}</td></tr>)}
        </tbody></table></div>
      </>}
    </section>}
  </div>
}
