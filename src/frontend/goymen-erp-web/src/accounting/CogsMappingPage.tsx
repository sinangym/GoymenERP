import { useEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { StateBlock } from '../shell/StateBlock'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString } from '../shell/shellState'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { MappingRowCells, MappingRowHeads, MappingWarnings, MissingMappings, PrepareMapping } from './PostingMappingEditor'
import { ProductAccountPanel } from './ProductAccountPanel'
import type { MappingEdits } from './postingMappingRows'
import { POSTING_MAPPING_TEXT as T } from './postingMappingText'
import { fetchPostingMappingWorkspace, sendPostingMapping, type PostingMapping, type PostingMappingAttempt,
  type PostingMappingOutcome, type PostingMappingWorkspace } from './postingMappingApi'
import styles from './Accounting.module.css'

export function CogsMappingPage({ canPrepare = false, canActivate = false }: { readonly canPrepare?: boolean; readonly canActivate?: boolean }) {
  const shell = useShellState(); const context = contextKey(shell); const namespace = context === null ? null : contextKeyString(context)
  return <Page key={`${namespace}:${shell.routeEntryGeneration}:${canPrepare}:${canActivate}`} namespace={namespace}
    canPrepare={canPrepare} canActivate={canActivate} />
}
function Page({ namespace, canPrepare, canActivate }: { readonly namespace: string | null; readonly canPrepare: boolean; readonly canActivate: boolean }) {
  const shell = useShellState(); const boundary = useAuthBoundary()
  const company = shell.activeContext?.companyId ?? ''; const actor = shell.activeContext?.userId ?? ''
  const single = namespace !== null && company !== '' && shell.activeContext?.scopeMode === 'single'
  const [attempt, setAttempt] = useState<PostingMappingAttempt | null>(null); const [outcome, setOutcome] = useState<PostingMappingOutcome | null>(null)
  const [edits, setEdits] = useState<MappingEdits>(new Map()); const [date, setDate] = useState('')
  const [sending, setSending] = useState(false); const inFlight = useRef(false); const mounted = useRef(true)
  useEffect(() => { mounted.current = true; return () => { mounted.current = false } }, [])
  const query = useQuery({ queryKey: [namespace, shell.routeEntryGeneration, 'accounting-posting-mapping-workspace'], enabled: single,
    queryFn: async ({ signal }) => { const security = boundary.capture(); const answer = await fetchPostingMappingWorkspace(company, signal)
      if (answer.type === 'http' && [401, 403].includes(answer.status)) boundary.report(answer.status as 401 | 403, security)
      return answer } })
  const frozen = sending || outcome?.type === 'unknown'
  const send = async (next: PostingMappingAttempt, retry = false) => {
    if (!single || inFlight.current || outcome?.type === 'unknown' && !retry || next.kind === 'prepare' && !canPrepare || next.kind === 'activate' && !canActivate) return
    inFlight.current = true; setSending(true); setAttempt(next); setOutcome(null)
    try { const security = boundary.capture(); const answer = await sendPostingMapping(company, next, actor)
      if (answer.type === 'refused' && [401, 403].includes(answer.status)) boundary.report(answer.status as 401 | 403, security)
      if (mounted.current) { setOutcome(answer)
        if (answer.type === 'applied' && next.kind === 'prepare') { setEdits(new Map()); setDate('') }
        if (answer.type === 'applied' || answer.type === 'refused' && answer.status === 409) void query.refetch() }
    } finally { inFlight.current = false; if (mounted.current) setSending(false) }
  }
  const state = (query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<PostingMappingWorkspace>
  return <section className={styles.page} aria-labelledby="cogs-mapping-title"><h1 id="cogs-mapping-title">{T.title}</h1><p>{T.intro}</p>
    {!single ? <StateBlock state={{ kind: 'no-authorized-company' }} subject={T.subject} />
      : state.kind !== 'ready' ? <StateBlock state={state} subject={T.subject} onRetry={() => void query.refetch()} />
        : <><button type="button" disabled={frozen} onClick={() => void query.refetch()}>{T.refresh}</button>
          {state.data.accountPlanState === 'Unavailable' ? <p role="alert">{T.unavailable}</p> : null}
          <MissingMappings company={company} scope={`${namespace}:${shell.routeEntryGeneration}`} active={state.data.active?.rows ?? []} />
          <h2>{T.active}</h2>{state.data.active === null ? <p>{T.noActive}</p> : <Mapping record={state.data.active} accounts={state.data.accounts} />}
          {canPrepare ? <PrepareMapping workspace={state.data} disabled={frozen} edits={edits} onEdits={setEdits} date={date} onDate={setDate} send={send} /> : null}
          <h2>{T.prepared}</h2>{state.data.prepared.length === 0 ? <p>{T.noPrepared}</p>
            : state.data.prepared.map(record => <article key={record.mappingVersion}><Mapping record={record} accounts={state.data.accounts} />
              {canActivate ? record.preparedByUserId.toLowerCase() === actor.toLowerCase() ? <p>{T.self}</p>
                : <button type="button" disabled={frozen || state.data.accountPlanState !== 'Available'} onClick={() => void send({ kind: 'activate',
                  key: crypto.randomUUID(), mappingVersion: record.mappingVersion, request: { expectedVersion: record.version,
                    expectedActiveMappingVersion: state.data.active?.mappingVersion ?? 0 } })}>{T.activate}</button> : null}
            </article>)}
          <ProductAccountPanel company={company} actor={actor} namespace={`${namespace}:${shell.routeEntryGeneration}`} accounts={state.data.accounts}
            canPrepare={canPrepare} canActivate={canActivate} /></>}
    {outcome?.type === 'unknown' ? <div role="alert"><p>{T.unknown}</p><button type="button" disabled={sending || attempt === null}
      onClick={() => attempt !== null && void send(attempt, true)}>{T.retry}</button></div> : null}
    {outcome?.type === 'refused' ? <p role="alert">{outcome.exportRow ? T.exportRefused : outcome.status === 409 ? T.conflict : T.refused} ({outcome.status})</p> : null}
    {outcome?.type === 'applied' ? <p role="status">{T.done}</p> : null}
  </section>
}
function Mapping({ record, accounts }: { readonly record: PostingMapping; readonly accounts: PostingMappingWorkspace['accounts'] }) {
  return <><p>{T.version}: {record.mappingVersion} · {T.date}: {record.effectiveFrom}</p>
    <div className={styles.tableWrap}><table aria-label={T.title} className={styles.table}><thead><tr><MappingRowHeads /></tr></thead>
      <tbody>{record.rows.map((row, index) => <tr key={index}><MappingRowCells row={row} /><td>{row.accountCode}</td></tr>)}</tbody></table></div>
    {record.status === 'Prepared' ? <MappingWarnings rows={record.rows} accounts={accounts} /> : null}</>
}
