import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { StateBlock } from '../shell/StateBlock'
import { useShellState } from '../shell/shellContext'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { fetchOpeningStockPurposes, sendOpeningStockPurposes, type OpeningStockPurposeChoice } from './openingStockPurposeApi'
import type { OpeningStockPurposeList } from './openingStockPurposeContract'
import { OPENING_STOCK_PURPOSE_SCREEN_TEXT as P, openingStockCodeStatusText, openingStockPurposeText } from './openingJournalText'
import styles from './Accounting.module.css'

/**
 * YOL-D151: the bulk purpose choice per Mikro stock code. The person picks a purpose (FNS-D149's two purchase purposes) for
 * each code; the server answers the account from the active mapping. Only changed rows are sent, each with the version the
 * person saw ("0" new), under one idempotency key kept until an answer is known.
 */
export function OpeningStockPurposesPanel({ namespace, companyId }: { readonly namespace: string; readonly companyId: string }) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const query = useQuery({
    queryKey: [namespace, shell.routeEntryGeneration, 'accounting', 'opening-stock-purposes', companyId],
    retry: false,
    queryFn: async ({ signal }) => {
      const captured = boundary.capture()
      const answer = await fetchOpeningStockPurposes(companyId, signal)
      if (answer.type === 'http' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, captured)
      return answer
    },
  })
  const [chosen, setChosen] = useState<Record<string, string>>({})
  const [pendingKey, setPendingKey] = useState<string | null>(null)
  const [sending, setSending] = useState(false)
  const [message, setMessage] = useState<{ readonly ok: boolean; readonly text: string } | null>(null)
  const state = (query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<OpeningStockPurposeList>

  const changes = (list: OpeningStockPurposeList): OpeningStockPurposeChoice[] => list.items
    .filter(item => chosen[item.mikroCode] !== undefined && chosen[item.mikroCode] !== '' && chosen[item.mikroCode] !== item.purpose)
    .map(item => ({ mikroCode: item.mikroCode, purpose: chosen[item.mikroCode], expectedVersion: item.version }))

  async function save(list: OpeningStockPurposeList) {
    const items = changes(list)
    if (items.length === 0) {
      setMessage({ ok: false, text: P.nothingChanged })
      return
    }
    const key = pendingKey ?? crypto.randomUUID()
    setPendingKey(key)
    setSending(true)
    const captured = boundary.capture()
    const outcome = await sendOpeningStockPurposes(companyId, key, items)
    setSending(false)
    if (outcome.type === 'unknown') {
      // The answer is unknown: the same key is kept so a retry replays instead of choosing twice.
      setMessage({ ok: false, text: P.unknown })
      return
    }
    setPendingKey(null)
    if (outcome.type === 'saved') {
      setChosen({})
      setMessage({ ok: true, text: outcome.replayed ? P.replayed : P.saved(outcome.items.length) })
    } else if (outcome.type === 'conflict') {
      setMessage({ ok: false, text: outcome.code === 'accounting_opening_stock_purpose_unchanged' ? P.unchanged : P.conflict })
    } else {
      if (outcome.status === 401 || outcome.status === 403) boundary.report(outcome.status, captured)
      setMessage({ ok: false, text: P.refused(outcome.status) })
    }
    void query.refetch()
  }

  return <section aria-label={P.title}>
    <h2>{P.title}</h2>
    <p className={styles.help}>{P.help}</p>
    {state.kind !== 'ready' ? <StateBlock state={state} subject={P.subject} onRetry={() => void query.refetch()} />
      : state.data.items.length === 0 ? <p role="status" className={styles.help}>{P.empty}</p> : <>
        <div className={styles.tableWrap}><table className={styles.table}>
          <caption>{P.title}</caption>
          <thead><tr><th scope="col">{P.code}</th><th scope="col" className={styles.amount}>{P.amount}</th><th scope="col">{P.purpose}</th><th scope="col">{P.account}</th>
            <th scope="col">{P.status}</th></tr></thead>
          <tbody>{state.data.items.map(item => <tr key={item.mikroCode}>
            <td>{item.mikroCode}</td><td className={styles.amount}>{item.amount ?? '—'}</td>
            <td><select aria-label={`${P.purpose} ${item.mikroCode}`} disabled={sending}
              value={chosen[item.mikroCode] ?? item.purpose ?? ''}
              onChange={event => setChosen(current => ({ ...current, [item.mikroCode]: event.target.value }))}>
              {item.purpose === null ? <option value="">{P.choose}</option> : null}
              {state.data.purposes.map(purpose => <option key={purpose} value={purpose}>{openingStockPurposeText(purpose)}</option>)}
            </select></td>
            <td>{item.accountCode ?? '—'}</td><td>{openingStockCodeStatusText(item.status)}</td>
          </tr>)}</tbody>
        </table></div>
        {state.data.unattributed.length === 0 ? null : <div role="status" className={styles.noticeWarn}><ul>
          {state.data.unattributed.map(position => <li key={`${position.locationId}:${position.productId}`}>
            {P.unattributed(position.productId, position.locationId)}</li>)}</ul></div>}
        <button type="button" disabled={sending} onClick={() => void save(state.data)}>{sending ? P.saving : P.save}</button>
      </>}
    {message === null ? null : <p role={message.ok ? 'status' : 'alert'} className={message.ok ? styles.noticeOk : styles.noticeWarn}>{message.text}</p>}
  </section>
}
