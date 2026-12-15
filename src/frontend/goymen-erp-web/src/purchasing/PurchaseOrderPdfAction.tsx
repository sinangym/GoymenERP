/**
 * WP13 (DALGA_PLANI_v2 1.14) — "PDF indir" on the purchase order detail. One read of `GET …/purchasing/orders/{id}/pdf`,
 * saved under the server's file name. The screen chooses nothing about the content: the server prints the order as it
 * reads it now and decides by the caller's price read whether prices and totals appear. States: idle, loading (the button
 * is busy and says so), saved (a polite status line), and a problem — forbidden (403, also reported to the shell),
 * not found in this company (404), changed meanwhile (409, try again), too long for one PDF (422
 * `purchase_order_pdf_too_large`, no retry) or failed (any other answer, offline or a body that is not a PDF; try again).
 * Same pattern as the Sales order PDF action (`sales/SalesOrderPdfAction`).
 */

import { useEffect, useLayoutEffect, useId, useRef, useState } from 'react'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { saveOrderPdf } from '../sales/orderPdf'
import { downloadPurchaseOrderPdf, PURCHASE_ORDER_PDF_TOO_LARGE } from './purchaseOrderPdf'
import { PURCHASE_ORDER_PDF_TEXT as T } from './purchaseOrderDetailText'
import styles from './PurchaseOrderPdfAction.module.css'

type Problem = 'forbidden' | 'notFound' | 'changed' | 'tooLarge' | 'failed'

type State =
  | { readonly kind: 'idle' }
  | { readonly kind: 'loading' }
  | { readonly kind: 'saved'; readonly fileName: string }
  | { readonly kind: 'problem'; readonly problem: Problem }

const PROBLEM_TEXT: Record<Problem, string> = {
  forbidden: T.forbidden,
  notFound: T.notFound,
  changed: T.changed,
  tooLarge: T.tooLarge,
  failed: T.failed,
}

function problemOf(status: number, code: string | null): Problem {
  if (status === 403) return 'forbidden'
  if (status === 404) return 'notFound'
  if (status === 409) return 'changed'
  if (status === 422 && code === PURCHASE_ORDER_PDF_TOO_LARGE) return 'tooLarge'
  return 'failed'
}

type Props = {
  readonly orderId: string
  readonly companyId: string
  readonly documentNumber: string | null
}

export function PurchaseOrderPdfAction(props: Props) {
  return <PdfActionBody key={JSON.stringify([props.orderId, props.companyId])} {...props} />
}

function PdfActionBody({ orderId, companyId, documentNumber }: Props) {
  const boundary = useAuthBoundary()
  const noteId = useId()
  const context = JSON.stringify([orderId, companyId])
  const current = useRef(context)
  useLayoutEffect(() => { current.current = context }, [context])
  const [state, setState] = useState<State>({ kind: 'idle' })
  const inFlight = useRef<AbortController | null>(null)

  // Leaving the page abandons the read; nothing is saved for a page that is gone.
  useEffect(() => () => { inFlight.current?.abort(); inFlight.current = null }, [context])

  const loading = state.kind === 'loading'

  async function download() {
    if (inFlight.current !== null) return
    const captured = current.current
    const controller = new AbortController()
    inFlight.current = controller
    setState({ kind: 'loading' })
    const snapshot = boundary.capture()
    const outcome = await downloadPurchaseOrderPdf(orderId, companyId, controller.signal)
    if (captured !== current.current || inFlight.current !== controller || controller.signal.aborted || outcome.type === 'aborted') return
    inFlight.current = null
    if (outcome.type === 'ok') {
      const fileName = outcome.fileName ?? T.fallbackFileName(documentNumber)
      saveOrderPdf(outcome.blob, fileName)
      setState({ kind: 'saved', fileName })
      return
    }
    if (outcome.type === 'refused' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, snapshot)
    setState({ kind: 'problem', problem: outcome.type === 'refused' ? problemOf(outcome.status, outcome.code) : 'failed' })
  }

  const retryable = state.kind === 'problem' && (state.problem === 'changed' || state.problem === 'failed')

  return (
    <div className={styles.action} data-testid="purchase-order-pdf" data-pdf-state={state.kind === 'problem' ? state.problem : state.kind}>
      <Button
        type="button"
        size="sm"
        onClick={() => void download()}
        disabled={loading}
        aria-busy={loading}
        aria-describedby={noteId}
        data-testid="purchase-order-pdf-download"
      >
        {loading ? T.preparing : T.download}
      </Button>
      <p id={noteId} className={styles.note}>{T.note}</p>
      <p role="status" className={styles.status} data-testid="purchase-order-pdf-status">
        {loading ? T.preparing : state.kind === 'saved' ? T.saved(state.fileName) : ''}
      </p>
      {state.kind === 'problem' ? (
        <div role="alert" className={styles.problem} data-testid="purchase-order-pdf-problem">
          <p>{PROBLEM_TEXT[state.problem]}</p>
          {retryable ? (
            <Button type="button" size="sm" variant="ghost" onClick={() => void download()}>
              {T.retry}
            </Button>
          ) : null}
        </div>
      ) : null}
    </div>
  )
}
