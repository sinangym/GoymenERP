/**
 * E-06: "Kopyala" beside a document number. Writes the number as shown to the system clipboard; a browser without the
 * clipboard API, or one that refuses the write, gets a short text telling the user to copy it by hand. Nothing is sent to the
 * server.
 */
import { useState } from 'react'
import { ORDER_DETAIL_TEXT as T } from './salesText'
import { Button } from '../ui/Button'
import styles from './SalesDraftDetailPage.module.css'

type CopyState = 'idle' | 'copied' | 'failed'

export function CopyDocumentNumber({ documentNo }: { readonly documentNo: string }) {
  const [state, setState] = useState<CopyState>('idle')

  async function copy() {
    const clipboard = typeof navigator === 'undefined' ? undefined : navigator.clipboard
    if (clipboard === undefined || typeof clipboard.writeText !== 'function') {
      setState('failed')
      return
    }
    try {
      await clipboard.writeText(documentNo)
      setState('copied')
    } catch {
      setState('failed')
    }
  }

  return (
    <span className={styles.copyControl}>
      <Button
        type="button"
        variant="ghost"
        size="sm"
        aria-label={T.copyDocumentNoLabel(documentNo)}
        onClick={() => void copy()}
        data-testid="sales-document-no-copy"
      >
        {T.copyDocumentNo}
      </Button>
      <span role="status" className={styles.copyStatus} data-testid="sales-document-no-copy-status">
        {state === 'copied' ? T.copiedDocumentNo : state === 'failed' ? T.copyDocumentNoFailed : ''}
      </span>
    </span>
  )
}
