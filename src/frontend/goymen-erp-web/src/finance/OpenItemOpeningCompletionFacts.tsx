import { useQuery } from '@tanstack/react-query'
import { useShellState } from '../shell/shellContext'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import type { OpenItemOpeningCompletion, OpenItemOpeningCompletions } from './OpenItemOpeningBatchContract'
import { fetchOpenItemOpeningCompletions } from './OpenItemOpeningBatchHttp'
import { OPEN_ITEM_OPENING_COMPLETION_TEXT as C } from './OpenItemOpeningBatchText'
import { formatDecimalTextTr } from './decimalText'
import styles from '../cari/CariOpeningBatch.module.css'

function amount(value: string, currency: string): string {
  return `${formatDecimalTextTr(value) ?? value} ${currency}`
}

/**
 * kural: one completion line as the server states it — the completed document, the declared paid amount (and the
 * contradiction with the paid amount the opening record implies), the opening open amount, the amount to add and the
 * resulting total. Amounts are the server's exact texts, only regrouped; nothing is computed here.
 */
export function OpenItemOpeningCompletionFacts({ item }: { readonly item: OpenItemOpeningCompletion }) {
  const cur = item.currencyCode
  return <div data-part="completion" aria-label={C.title(item.lineNumber, item.documentNumber)}>
    <p>{C.title(item.lineNumber, item.documentNumber)}</p>
    <dl className={styles.facts}>
      <div><dt>{C.documentAmount}</dt><dd>{amount(item.documentAmount, cur)}</dd></div>
      <div><dt>{C.paidBeforeCutoff}</dt><dd>{amount(item.paidBeforeCutoff, cur)}</dd></div>
      <div><dt>{C.openingOpenAmount}</dt><dd>{amount(item.openingOpenAmount, cur)}</dd></div>
      <div><dt>{C.amountToAdd}</dt><dd>{amount(item.amountToAdd, cur)}</dd></div>
      <div><dt>{C.resultingTotal}</dt><dd>{amount(item.resultingTotal, cur)}</dd></div>
      {item.openingOpenToday === null || item.openingOpenToday === item.openingOpenAmount ? null
        : <div><dt>{C.openingOpenToday}</dt><dd>{amount(item.openingOpenToday, cur)}</dd></div>}
      <div><dt>{C.evidence}</dt><dd>{item.paidEvidence}</dd></div>
    </dl>
    <p role="note">{C.contradiction(formatDecimalTextTr(item.impliedPaidAtOpening) ?? item.impliedPaidAtOpening,
      formatDecimalTextTr(item.paidBeforeCutoff) ?? item.paidBeforeCutoff, cur)}</p>
  </div>
}

/**
 * kural (rule B): the approver acknowledges each completion line separately — one checkbox per line with its figures, no
 * "select all". The parent sends the checked line numbers with the approval; the server refuses an incomplete set.
 */
export function OpenItemOpeningCompletionAcknowledgement({ companyId, namespace, batchId, checked, busy, onChange }: {
  readonly companyId: string; readonly namespace: string; readonly batchId: string; readonly checked: readonly number[]
  readonly busy: boolean; readonly onChange: (all: readonly number[], checked: readonly number[]) => void
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const query = useQuery({
    queryKey: ['open-item-opening-completions', namespace, batchId, shell.routeEntryGeneration],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const result = await fetchOpenItemOpeningCompletions(companyId, batchId, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, snapshot)
      if (result.type === 'ok-single') onChange(result.data.items.map((item) => item.lineNumber), [])
      return result
    },
  })
  const state = (query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<OpenItemOpeningCompletions>
  if (state.kind !== 'ready') return <StateBlock state={state} subject={C.subject} onRetry={() => void query.refetch()} />
  const items = state.data.items
  if (items.length === 0) return null
  const all = items.map((item) => item.lineNumber)
  return <div className={styles.warningCard} aria-label={C.acknowledgeTitle} data-part="completion-acknowledgement">
    <h4>{C.acknowledgeTitle}</h4>
    <p>{C.acknowledgeIntro}</p>
    {items.map((item) => <div key={item.lineNumber}>
      <OpenItemOpeningCompletionFacts item={item} />
      <label><input type="checkbox" checked={checked.includes(item.lineNumber)} disabled={busy}
        onChange={() => onChange(all, checked.includes(item.lineNumber)
          ? checked.filter((number) => number !== item.lineNumber)
          : [...checked, item.lineNumber].sort((a, b) => a - b))} />
        {C.acknowledgeLine(item.lineNumber)}</label>
    </div>)}
  </div>
}
