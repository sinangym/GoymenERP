import { StateBlock } from '../shell/StateBlock'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString } from '../shell/shellState'
import { FiscalCorrectionPanel } from './FiscalCorrectionPanel'
import { FiscalClassificationPanel } from './FiscalClassificationPanel'
import { FISCAL_CLASSIFICATION_TEXT as T } from './fiscalClassificationText'
import styles from './Accounting.module.css'

/** A narrow Accounting workspace: no general queue, account plan or journal read is requested. */
export function FiscalClassificationPage() {
  const shell = useShellState(); const context = contextKey(shell)
  const namespace = context === null ? null : contextKeyString(context)
  const single = namespace !== null && shell.activeContext?.scopeMode === 'single' && shell.activeContext.companyId !== null
  return <section className={styles.page} aria-labelledby="fiscal-classification-page-title">
    <h1 id="fiscal-classification-page-title">{T.pageTitle}</h1>
    {!single || namespace === null ? <StateBlock state={{ kind: 'no-authorized-company' }} subject={T.subject} />
      : <><p role="note">{T.mikroNote}</p><FiscalClassificationPanel key={`${namespace}:${shell.routeEntryGeneration}`} namespace={namespace} /><FiscalCorrectionPanel /></>}
  </section>
}
