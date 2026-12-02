import { useEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { StateBlock } from '../shell/StateBlock'
import { useShellState } from '../shell/shellContext'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { hasCapability } from '../shell/shellState'
import { ACCOUNTING_CAPABILITY } from './capabilities'
import { fetchFiscalWorkspace, fiscalAttempt, recordFiscalShares, type FiscalAttempt, type FiscalOutcome, type FiscalWorkspace } from './fiscalClassificationApi'
import { FISCAL_CLASSIFICATION_TEXT as T } from './fiscalClassificationText'
import styles from './Accounting.module.css'

export function FiscalClassificationPanel({ namespace }: { readonly namespace: string }) {
  const shell = useShellState(); const boundary = useAuthBoundary()
  const company = shell.activeContext?.companyId ?? ''
  const allowed = company !== '' && shell.activeContext?.scopeMode === 'single' && hasCapability(shell, ACCOUNTING_CAPABILITY.fiscalClassificationsManage)
  const [offset, setOffset] = useState(0); const [selected, setSelected] = useState<string | null>(null)
  const [production, setProduction] = useState(''); const [resale, setResale] = useState('')
  const [attempt, setAttempt] = useState<FiscalAttempt | null>(null); const [outcome, setOutcome] = useState<FiscalOutcome | null>(null)
  const [invalid, setInvalid] = useState(false); const [sending, setSending] = useState(false)
  const mounted = useRef(true); const inFlight = useRef(false)
  const binding = JSON.stringify([namespace, shell.routeEntryGeneration, company, shell.activeContext?.userId ?? '', allowed])
  const currentBinding = useRef(binding); currentBinding.current = binding
  useEffect(() => { mounted.current = true; return () => { mounted.current = false } }, [])
  const query = useQuery({ queryKey: [namespace, shell.routeEntryGeneration, 'accounting-fiscal-workspace', offset], enabled: allowed,
    queryFn: async ({ signal }) => { const captured = boundary.capture(); const result = await fetchFiscalWorkspace(company, offset, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, captured)
      return result } })
  const state = (query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<FiscalWorkspace>
  const row = state.kind === 'ready' ? state.data.lines.find(x => `${x.sourceId}:${x.sourceLineId}` === selected) : undefined
  const frozen = sending || outcome?.type === 'unknown'
  const send = async (next: FiscalAttempt) => {
    if (!allowed || inFlight.current) return
    inFlight.current = true; setSending(true); setAttempt(next); setOutcome(null)
    const submittedBinding = binding
    try {
      const captured = boundary.capture(); const answer = await recordFiscalShares(company, next)
      if (!mounted.current || currentBinding.current !== submittedBinding) return
      if (answer.type === 'unknown' && answer.status !== undefined) boundary.report(answer.status, captured)
      if (mounted.current) {
        setOutcome(answer)
        if (answer.type === 'acknowledged' || answer.type === 'refused' && answer.status === 409) { setSelected(null); await query.refetch() }
      }
    } finally { inFlight.current = false; if (mounted.current) setSending(false) }
  }
  if (!allowed) return null
  return <section aria-labelledby="fiscal-classification-title"><h2 id="fiscal-classification-title">{T.title}</h2><p>{T.scope}</p>
    {state.kind !== 'ready' ? <StateBlock state={state} subject={T.subject} onRetry={frozen ? undefined : () => void query.refetch()} /> : <>
      <button type="button" disabled={frozen} onClick={() => { setSelected(null); void query.refetch() }}>{T.refresh}</button>
      {state.data.lines.length === 0 ? <p>{T.empty}</p> : <div className={styles.tableWrap}><table className={styles.table} aria-label={T.title}>
        <thead><tr><th scope="col">{T.invoice}</th><th scope="col">{T.line}</th><th scope="col">{T.quantity}</th><th scope="col">{T.state}</th><th scope="col">{T.action}</th></tr></thead><tbody>
          {state.data.lines.map(line => <tr key={`${line.sourceId}:${line.sourceLineId}`}><td>{line.sourceInvoiceNumber ?? T.missingInvoice}<details><summary>{T.evidence}</summary>
              <p className={styles.mono}>{line.sourceId} / {line.sourceLineId}</p><p>{T.approvedUnit}: {line.unitId}</p></details></td>
            <td>{line.sourceLineNumber ?? T.missingLine}</td>
            <td>{line.sourceQuantity}</td><td>{T.states[line.state]}</td><td><button type="button" disabled={frozen} onClick={() => {
              setSelected(`${line.sourceId}:${line.sourceLineId}`); setProduction(line.shares.find(x => x.purpose === 'production-input')?.quantity.replace('.', ',') ?? '')
              setResale(line.shares.find(x => x.purpose === 'resale')?.quantity.replace('.', ',') ?? ''); setOutcome(null); setAttempt(null); setInvalid(false)
            }}>{T.select}</button></td></tr>)}
        </tbody></table></div>}
      {row === undefined ? null : <form onSubmit={event => { event.preventDefault(); if (frozen) return
        const next = fiscalAttempt(row, production, resale, crypto.randomUUID()); setInvalid(next === null); if (next !== null) void send(next)
      }}><p>{T.note}</p><p>{T.quantity}: {row.sourceQuantity}</p>
        <label>{T.production}<input inputMode="decimal" value={production} disabled={frozen} onChange={event => setProduction(event.target.value)} /></label>
        <label>{T.resale}<input inputMode="decimal" value={resale} disabled={frozen} onChange={event => setResale(event.target.value)} /></label>
        <button type="submit" disabled={frozen}>{T.save}</button>{invalid ? <p role="alert">{T.invalid}</p> : null}
      </form>}
      {offset > 0 ? <button type="button" disabled={frozen} onClick={() => { setSelected(null); setOffset(0) }}>{T.back}</button> : null}
      {state.data.nextOffset === null ? null : <button type="button" disabled={frozen} onClick={() => { setSelected(null); setOffset(state.data.nextOffset ?? 0) }}>{T.next}</button>}
    </>}
    {outcome?.type === 'unknown' ? <div role="alert"><p>{T.unknown}</p><button type="button" disabled={sending || attempt === null}
      onClick={() => { if (attempt !== null) void send(attempt) }}>{T.retry}</button></div> : null}
    {outcome?.type === 'refused' ? <p role="alert">{T.refused} ({outcome.status})</p> : null}
    {outcome?.type === 'acknowledged' ? <p role="status">{T.done}</p> : null}
  </section>
}
