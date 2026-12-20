/**
 * İP-17 K1c — Muhasebe → Mikro aktarım (Sinan karar 7, orkestrasyon R18).
 *
 * THE RULES THAT SHAPE THIS FILE
 *  - Tabs are the server's statuses: Hazır / Kuyruk (eksik) / Dosyada / Mikro'da / Reddedildi. Every list is the server's
 *    read; nothing is evaluated, summed or guessed here.
 *  - A queued row shows its reason, the related account / Cari (only when the server shows them to this viewer) and who
 *    completes it. "Eksik bilgiyi tamamla" is a link ONLY where the shell publishes the target for this viewer (today the
 *    Cari card's Mikro code control); otherwise the action is not shown and the reason is.
 *  - Going to the source first writes `?sekme=kuyruk&fis=<journal>&sirket=<company>` into this screen's URL, so coming back
 *    lands on the same company and the same journal (any position, by id). On the way back the server re-evaluates that one
 *    row with its current version (`…/reevaluation`); a different active company is refused here without a request.
 *  - Hazır: the user selects and creates the package. A refusal (a row lost its eligibility after the selection) is never a
 *    partial package: the dropped row is shown with its new status and a NEW selection is required.
 *  - Commands carry one Idempotency-Key; an unknown outcome keeps it (pending store) until the same request is re-sent.
 *  - Görme ve yazma ayrı: writes need the `accounting.mikro-export.manage` control; reading needs only the route.
 */

import { useCallback, useEffect, useRef, useState, type ReactNode } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useNavigate, useSearchParams } from 'react-router'
import { Button } from '../ui/Button'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { INTEGRATION_CODE_CAPABILITY } from '../cari/integrationCode'
import { ACCOUNTING_CAPABILITY } from './capabilities'
import styles from './Accounting.module.css'
import {
  createMikroBatch,
  fetchMikroBatch,
  fetchMikroRow,
  fetchMikroRows,
  prepareMikroRows,
  reevaluateMikroRow,
  type MikroBatchSelection,
  type MikroCommandOutcome,
} from './mikroExportApi'
import {
  completionTarget,
  refusedRowIndex,
  type MikroBatch,
  type MikroRowDetail,
  type MikroRowDetailPage,
  type MikroRowStatus,
} from './mikroExportContract'
import { MIKRO_REASON_LABEL, MIKRO_RESOLUTION_TEXT, MIKRO_STATUS_LABEL, MIKRO_TEXT as T } from './mikroExportText'
import { mikroPendingKey, recallMikroPending, releaseMikroPending, reserveMikroPending } from './pendingMikroExportCommands'
import { newId } from './usePeriodCommand'

const TABS: readonly { readonly status: MikroRowStatus; readonly param: string }[] = [
  { status: 'Ready', param: 'hazir' },
  { status: 'Queued', param: 'kuyruk' },
  { status: 'InFile', param: 'dosyada' },
  { status: 'InMikro', param: 'mikroda' },
  { status: 'Rejected', param: 'reddedildi' },
]

const statusOf = (param: string | null): MikroRowStatus => TABS.find(tab => tab.param === param)?.status ?? 'Ready'
const paramOf = (status: MikroRowStatus): string => TABS.find(tab => tab.status === status)?.param ?? 'hazir'

type Notice = { readonly tone: 'ok' | 'warn' | 'error'; readonly text: string; readonly resend?: () => void }

export function MikroExportPage() {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  // Remounted per context: one company's rows, selection or pending keys never show under another.
  return <MikroExport key={namespace ?? 'no-context'} namespace={namespace} />
}

function failureText(outcome: MikroCommandOutcome<unknown>): string {
  if (outcome.type === 'unknown') return T.unknown
  if (outcome.type === 'applied') return T.replayed
  switch (outcome.failure.kind) {
    case 'forbidden':
    case 'unauthenticated':
      return T.forbidden
    case 'not-found':
      return T.notFound
    case 'validation':
    case 'unsupported-media':
      return T.validation
    case 'conflict':
      if (outcome.failure.code === 'accounting_version_conflict') return T.versionConflict
      if (outcome.failure.code === 'accounting_concurrent_change') return T.concurrent
      if (outcome.failure.code === 'idempotency_conflict') return T.idempotencyConflict
      return T.stateConflict
  }
}

function MikroExport({ namespace }: { readonly namespace: string | null }) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  const [params, setParams] = useSearchParams()
  const companyId = shell.activeContext?.companyId ?? null
  const actorId = shell.activeContext?.userId ?? null
  const singleCompany = (shell.activeContext?.scopeMode ?? 'single') === 'single' && companyId !== null
  const canManage = hasCapability(shell, ACCOUNTING_CAPABILITY.mikroExportManage)
  const canEditCariCode = hasCapability(shell, INTEGRATION_CODE_CAPABILITY)
  const status = statusOf(params.get('sekme'))
  const returnJournal = params.get('fis')
  const returnCompany = params.get('sirket')
  const queryKey = [namespace ?? 'no-context', shell.routeEntryGeneration, 'accounting-mikro-export', status] as const

  const query = useQuery({
    queryKey,
    enabled: namespace !== null && singleCompany,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchMikroRows(companyId ?? '', status, 0, signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, snapshot)
      return outcome
    },
  })

  const [more, setMore] = useState<readonly MikroRowDetail[]>([])
  const [nextOffset, setNextOffset] = useState<number | null | undefined>(undefined)
  const [moreFailed, setMoreFailed] = useState(false)
  const [selected, setSelected] = useState<ReadonlySet<string>>(new Set())
  const [dropped, setDropped] = useState<readonly MikroRowDetail[]>([])
  const [notice, setNotice] = useState<Notice | null>(null)
  const [busy, setBusy] = useState(false)
  const [prepareCursor, setPrepareCursor] = useState<string | null>(null)
  const [openBatch, setOpenBatch] = useState<string | null>(null)

  const refresh = useCallback(async () => {
    setMore([])
    setNextOffset(undefined)
    setMoreFailed(false)
    await queryClient.invalidateQueries({ queryKey: [namespace ?? 'no-context', shell.routeEntryGeneration, 'accounting-mikro-export'] })
  }, [queryClient, namespace, shell.routeEntryGeneration])

  const switchTab = (next: MikroRowStatus) => {
    setSelected(new Set())
    setMore([])
    setNextOffset(undefined)
    setMoreFailed(false)
    setOpenBatch(null)
    const copy = new URLSearchParams(params)
    copy.set('sekme', paramOf(next))
    setParams(copy, { replace: true })
  }

  if (!singleCompany) {
    return (
      <Frame>
        <StateBlock state={{ kind: 'no-authorized-company' }} subject={T.singleCompany} />
      </Frame>
    )
  }

  const prepareKey = mikroPendingKey('prepare', shell.sessionEpoch, actorId, companyId)
  const batchKey = mikroPendingKey('batch', shell.sessionEpoch, actorId, companyId)
  const pendingPrepare = recallMikroPending<string | null>(prepareKey)
  const pendingBatch = recallMikroPending<MikroBatchSelection>(batchKey)
  const frozen = busy || pendingPrepare !== null || pendingBatch !== null

  const runPrepare = async (key: string, cursor: string | null) => {
    reserveMikroPending(prepareKey, { idempotencyKey: key, request: cursor })
    setBusy(true)
    const outcome = await prepareMikroRows(companyId, cursor, key)
    setBusy(false)
    if (outcome.type === 'unknown') {
      setNotice({ tone: 'error', text: T.unknown, resend: () => void runPrepare(key, cursor) })
      return
    }
    releaseMikroPending(prepareKey, key)
    if (outcome.type === 'applied') {
      const result = outcome.value
      setPrepareCursor(result.hasMore ? result.nextAfterJournalId : null)
      setNotice({
        tone: 'ok',
        text: `${T.prepared(result.created, result.ready, result.queued, result.reevaluated)} ${result.hasMore ? T.prepareMore : T.prepareDone}`,
      })
    } else {
      setNotice({ tone: 'error', text: outcome.failure.kind === 'forbidden' ? T.prepareForbidden : failureText(outcome) })
    }
    await refresh()
  }

  const runBatch = async (key: string, selection: MikroBatchSelection) => {
    reserveMikroPending(batchKey, { idempotencyKey: key, request: selection })
    setBusy(true)
    const outcome = await createMikroBatch(companyId, selection, key)
    setBusy(false)
    if (outcome.type === 'unknown') {
      setNotice({ tone: 'error', text: T.unknown, resend: () => void runBatch(key, selection) })
      return
    }
    releaseMikroPending(batchKey, key)
    setSelected(new Set())
    if (outcome.type === 'applied') {
      setDropped([])
      setNotice({ tone: 'ok', text: `${T.batchCreated(outcome.value.entryCount)}${outcome.replayed ? ` ${T.replayed}` : ''}` })
      await refresh()
      return
    }
    // No partial package: find the dropped row(s), show their new status and ask for a new selection.
    const index = outcome.failure.kind === 'conflict' ? refusedRowIndex(outcome.failure.field) : null
    await refresh()
    const fresh = await fetchMikroRows(companyId, 'Ready', 0)
    const readyNow = fresh.type === 'ok-single' ? new Map(fresh.data.items.map(item => [item.row.journalId, item.row.version])) : null
    const lost = index !== null && selection.rows[index] !== undefined
      ? [selection.rows[index].journalId]
      : selection.rows.filter(row => readyNow !== null && readyNow.get(row.journalId) !== row.expectedVersion).map(row => row.journalId)
    const details: MikroRowDetail[] = []
    for (const journalId of lost.slice(0, 5)) {
      const detail = await fetchMikroRow(companyId, journalId)
      if (detail.type === 'ok-single') details.push(detail.data)
    }
    setDropped(details)
    setNotice({ tone: 'warn', text: outcome.failure.kind === 'conflict' ? T.batchRefused : failureText(outcome) })
  }

  const runReevaluate = async (detail: MikroRowDetail) => {
    const slot = mikroPendingKey('reevaluate', shell.sessionEpoch, actorId, companyId, detail.row.journalId)
    const key = recallMikroPending<string>(slot)?.idempotencyKey ?? newId()
    reserveMikroPending(slot, { idempotencyKey: key, request: detail.row.version })
    setBusy(true)
    const outcome = await reevaluateMikroRow(companyId, detail.row.journalId, detail.row.version, key)
    setBusy(false)
    if (outcome.type === 'unknown') {
      setNotice({ tone: 'error', text: T.unknown, resend: () => void runReevaluate(detail) })
      return
    }
    releaseMikroPending(slot, key)
    setNotice(outcome.type === 'applied'
      ? { tone: 'ok', text: outcome.value.status === 'Ready' ? T.returnReady : T.returnStillMissing }
      : { tone: 'error', text: failureText(outcome) })
    await refresh()
  }

  // Going to the source: this screen's URL first names the company and the journal, so the way back lands on them.
  const completeAt = (detail: MikroRowDetail, target: string) => {
    const copy = new URLSearchParams(params)
    copy.set('sekme', 'kuyruk')
    copy.set('fis', detail.row.journalId)
    copy.set('sirket', companyId)
    setParams(copy, { replace: true })
    void navigate(target)
  }

  const closeReturn = () => {
    const copy = new URLSearchParams(params)
    copy.delete('fis')
    copy.delete('sirket')
    setParams(copy, { replace: true })
  }

  const state = (query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })) as
    RemoteViewState<MikroRowDetailPage>

  const loadMore = async (offset: number) => {
    setMoreFailed(false)
    const snapshot = boundary.capture()
    const outcome = await fetchMikroRows(companyId, status, offset)
    if (outcome.type === 'ok-single') {
      setMore(current => [...current, ...outcome.data.items.filter(item => !current.some(row => row.row.journalId === item.row.journalId))])
      setNextOffset(outcome.data.nextOffset)
    } else {
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, snapshot)
      setMoreFailed(true)
    }
  }

  const toolbar = (
    <div className={styles.actions}>
      {canManage ? (
        <Button type="button" variant="secondary" disabled={frozen}
          onClick={() => void runPrepare(newId(), prepareCursor)}>
          {prepareCursor === null ? T.prepare : T.prepareContinue}
        </Button>
      ) : null}
    </div>
  )

  const noticeBlock = notice === null ? null : (
    <div role={notice.tone === 'error' ? 'alert' : 'status'}
      className={notice.tone === 'ok' ? styles.noticeOk : notice.tone === 'warn' ? styles.noticeWarn : styles.noticeError}>
      <p>{notice.text}</p>
      {notice.resend !== undefined ? (
        <Button type="button" variant="primary" disabled={busy} onClick={notice.resend}>{T.resend}</Button>
      ) : null}
    </div>
  )

  const tabs = (
    <div role="tablist" aria-label={T.tabsLabel} className={styles.actions}>
      {TABS.map(tab => (
        <Button key={tab.status} type="button" role="tab" aria-selected={tab.status === status}
          variant={tab.status === status ? 'primary' : 'ghost'} onClick={() => switchTab(tab.status)}>
          {MIKRO_STATUS_LABEL[tab.status]}
        </Button>
      ))}
    </div>
  )

  const returnPanel = returnJournal === null ? null : (
    <ReturnPanel key={`${returnJournal}:${returnCompany ?? ''}`} journalId={returnJournal} returnCompany={returnCompany}
      companyId={companyId} actorId={actorId} sessionEpoch={shell.sessionEpoch} canManage={canManage} onSettled={refresh}
      onClose={closeReturn} />
  )

  if (state.kind !== 'ready') {
    return (
      <Frame>
        {tabs}
        {toolbar}
        {noticeBlock}
        {returnPanel}
        <StateBlock state={state} subject={T.subject} onRetry={() => void query.refetch()} />
      </Frame>
    )
  }

  const rows = [...state.data.items, ...more.filter(item => !state.data.items.some(row => row.row.journalId === item.row.journalId))]
  const offset = nextOffset === undefined ? state.data.nextOffset : nextOffset
  const selection: MikroBatchSelection = {
    batchId: '',
    rows: rows.filter(item => selected.has(item.row.journalId))
      .map(item => ({ journalId: item.row.journalId, expectedVersion: item.row.version })),
  }

  return (
    <Frame>
      {tabs}
      {toolbar}
      {noticeBlock}
      {returnPanel}
      {dropped.length > 0 ? (
        <ul className={styles.noticeWarn} aria-label={T.droppedRow}>
          {dropped.map(item => (
            <li key={item.row.journalId} data-dropped={item.row.journalId}>
              {T.droppedRow}: {item.source.documentNo ?? item.row.journalId} — {T.droppedNow(MIKRO_STATUS_LABEL[item.row.status])}
              {item.row.queueReason !== null ? ` (${MIKRO_REASON_LABEL[item.row.queueReason]})` : null}
            </li>
          ))}
        </ul>
      ) : null}
      {status === 'Ready' && canManage ? (
        <div className={styles.actions}>
          <span>{T.selectionCount(selection.rows.length)}</span>
          <Button type="button" variant="primary" disabled={frozen || selection.rows.length === 0}
            onClick={() => {
              setDropped([])
              setNotice(null)
              void runBatch(newId(), { batchId: newId(), rows: selection.rows })
            }}>
            {T.createBatch}
          </Button>
        </div>
      ) : null}
      {rows.length === 0 ? (
        <StateBlock state={{ kind: 'empty-no-data' }} subject={T.subject} />
      ) : (
        <div className={styles.tableWrap}>
          <table className={styles.table}>
            <caption className={styles.visuallyHidden}>{T.tableCaption(MIKRO_STATUS_LABEL[status])}</caption>
            <thead>
              <tr>
                {status === 'Ready' && canManage ? <th scope="col">{T.columnSelect}</th> : null}
                <th scope="col">{T.columnDate}</th>
                <th scope="col">{T.columnJournal}</th>
                <th scope="col">{T.columnSource}</th>
                {status === 'Queued' ? <th scope="col">{T.columnReason}</th> : null}
                <th scope="col">{T.columnRelated}</th>
                {status === 'InFile' || status === 'InMikro' ? <th scope="col">{T.columnBatch}</th> : null}
                {status === 'InMikro' ? <th scope="col">{T.columnMikroNo}</th> : null}
                {status === 'Rejected' ? <th scope="col">{T.columnRejection}</th> : null}
                {status === 'Queued' ? <th scope="col">{T.columnAction}</th> : null}
              </tr>
            </thead>
            <tbody>
              {rows.map(item => (
                <Row key={item.row.journalId} item={item} status={status} canManage={canManage} canEditCariCode={canEditCariCode}
                  frozen={frozen} selected={selected.has(item.row.journalId)} highlighted={returnJournal === item.row.journalId}
                  onToggle={(on) => setSelected(current => {
                    const next = new Set(current)
                    if (on) next.add(item.row.journalId); else next.delete(item.row.journalId)
                    return next
                  })}
                  onComplete={(target) => completeAt(item, target)} onReevaluate={() => void runReevaluate(item)}
                  onBatch={(batchId) => setOpenBatch(current => (current === batchId ? null : batchId))} openBatch={openBatch} />
              ))}
            </tbody>
          </table>
        </div>
      )}
      {openBatch !== null ? <BatchPanel companyId={companyId} batchId={openBatch} /> : null}
      {offset !== null ? (
        <div className={styles.actions}>
          {moreFailed ? <p role="alert">{T.moreFailed}</p> : null}
          <Button type="button" variant="ghost" onClick={() => void loadMore(offset)}>{moreFailed ? T.retryMore : T.more}</Button>
        </div>
      ) : null}
    </Frame>
  )
}

interface RowProps {
  readonly item: MikroRowDetail
  readonly status: MikroRowStatus
  readonly canManage: boolean
  readonly canEditCariCode: boolean
  readonly frozen: boolean
  readonly selected: boolean
  readonly highlighted: boolean
  readonly openBatch: string | null
  readonly onToggle: (on: boolean) => void
  readonly onComplete: (target: string) => void
  readonly onReevaluate: () => void
  readonly onBatch: (batchId: string) => void
}

function journalLabel(item: MikroRowDetail): string {
  return item.source.documentNo ?? item.row.journalId
}

function Related({ item }: { readonly item: MikroRowDetail }) {
  return (
    <>
      {item.partyVisible ? (
        item.party !== null ? (
          <p data-party={item.party.partyId}>{T.partyLabel(item.party.role)}: <span className={styles.mono}>{item.party.partyId}</span></p>
        ) : item.row.queueReason === 'counterparty_unresolved' ? <p>{T.partyUnknown}</p> : null
      ) : <p className={styles.help}>{T.partyHidden}</p>}
      {item.accountsVisible ? (
        item.accounts.map(account => (
          <p key={account.accountId} data-account={account.accountId}>
            {account.code === null ? `${account.accountId} — ${T.accountNoCode}` : `${account.code} ${account.name ?? ''}`}
          </p>
        ))
      ) : <p className={styles.help}>{T.accountsHidden}</p>}
      {item.warnings.includes('counterparty_not_verified') ? (
        <p className={styles.noticeWarn} data-warning="counterparty_not_verified">{T.warningUncoded}</p>
      ) : null}
    </>
  )
}

function Row(props: RowProps) {
  const { item, status } = props
  const resolution = item.resolution === null ? null : MIKRO_RESOLUTION_TEXT[item.resolution]
  const target = completionTarget(item, props.canEditCariCode)
  return (
    <tr data-journal={item.row.journalId} data-highlighted={props.highlighted ? 'true' : undefined}
      aria-current={props.highlighted ? 'true' : undefined}>
      {status === 'Ready' && props.canManage ? (
        <td>
          <input type="checkbox" aria-label={T.selectRow(journalLabel(item))} checked={props.selected} disabled={props.frozen}
            onChange={(event) => props.onToggle(event.target.checked)} />
        </td>
      ) : null}
      <td>{item.row.accountingDate}</td>
      <td>
        <span className={styles.mono}>{journalLabel(item)}</span>
        <p className={styles.help}>{T.journalKind[item.row.journalKind]}</p>
      </td>
      <td>{item.row.sourceKind}</td>
      {status === 'Queued' ? (
        <td data-reason={item.row.queueReason ?? ''}>
          {item.row.queueReason === null ? null : MIKRO_REASON_LABEL[item.row.queueReason]}
          {resolution !== null ? <p className={styles.help}>{resolution.owner}</p> : null}
        </td>
      ) : null}
      <td><Related item={item} /></td>
      {status === 'InFile' || status === 'InMikro' ? (
        <td>
          {item.row.batchId !== null ? (
            <Button type="button" variant="ghost" size="sm" onClick={() => props.onBatch(item.row.batchId ?? '')}>
              {props.openBatch === item.row.batchId ? T.hideBatch : T.viewBatch}
            </Button>
          ) : null}
        </td>
      ) : null}
      {status === 'InMikro' ? <td className={styles.mono}>{item.row.mikroVoucherNo}</td> : null}
      {status === 'Rejected' ? <td>{item.row.rejectionReason}</td> : null}
      {status === 'Queued' ? (
        <td>
          <div className={styles.actions}>
            {target !== null ? (
              <Button type="button" variant="primary" size="sm" disabled={props.frozen} onClick={() => props.onComplete(target)}>
                {T.complete}
              </Button>
            ) : resolution?.noPath !== null && resolution?.noPath !== undefined ? (
              <p className={styles.help} data-no-path={item.resolution ?? ''}>{resolution.noPath}</p>
            ) : null}
            {props.canManage ? (
              <Button type="button" variant="ghost" size="sm" disabled={props.frozen} onClick={props.onReevaluate}>{T.reevaluate}</Button>
            ) : null}
          </div>
        </td>
      ) : null}
    </tr>
  )
}

interface ReturnProps {
  readonly journalId: string
  readonly returnCompany: string | null
  readonly companyId: string
  readonly actorId: string | null
  readonly sessionEpoch: number
  readonly canManage: boolean
  readonly onSettled: () => Promise<void>
  readonly onClose: () => void
}

type ReturnState =
  | { readonly phase: 'reading' }
  | { readonly phase: 'reevaluating' }
  | { readonly phase: 'done'; readonly detail: MikroRowDetail; readonly text: string }
  | { readonly phase: 'read-failed'; readonly state: RemoteViewState<MikroRowDetail> }
  | { readonly phase: 'command-failed'; readonly text: string; readonly retry: boolean }

/** The way back from the source: same company, same journal, re-evaluated once with its current version. */
function ReturnPanel(props: ReturnProps) {
  const otherCompany = props.returnCompany !== null && props.returnCompany.toLowerCase() !== props.companyId.toLowerCase()
  const [state, setState] = useState<ReturnState>({ phase: 'reading' })
  const started = useRef(false)
  const boundary = useAuthBoundary()
  const { journalId, companyId, canManage, onSettled, actorId, sessionEpoch } = props

  const run = useCallback(async () => {
    setState({ phase: 'reading' })
    const snapshot = boundary.capture()
    const first = await fetchMikroRow(companyId, journalId)
    if (first.type !== 'ok-single') {
      if (first.type === 'http' && (first.status === 401 || first.status === 403)) boundary.report(first.status, snapshot)
      setState({ phase: 'read-failed', state: classifyOutcome(first) as RemoteViewState<MikroRowDetail> })
      return
    }
    const row = first.data.row
    if (row.status !== 'Ready' && row.status !== 'Queued') {
      setState({ phase: 'done', detail: first.data, text: T.returnNotOpen })
      return
    }
    if (!canManage) {
      setState({ phase: 'done', detail: first.data, text: T.returnNoManage })
      return
    }
    setState({ phase: 'reevaluating' })
    const slot = mikroPendingKey('reevaluate', sessionEpoch, actorId, companyId, journalId)
    const pending = recallMikroPending<string>(slot)
    const key = pending?.idempotencyKey ?? newId()
    const version = pending?.request ?? row.version
    reserveMikroPending(slot, { idempotencyKey: key, request: version })
    const outcome = await reevaluateMikroRow(companyId, journalId, version, key)
    if (outcome.type === 'unknown') {
      setState({ phase: 'command-failed', text: T.unknown, retry: true })
      return
    }
    releaseMikroPending(slot, key)
    if (outcome.type === 'failed') {
      setState({ phase: 'command-failed', text: failureText(outcome), retry: false })
      await onSettled()
      return
    }
    const after = await fetchMikroRow(companyId, journalId)
    await onSettled()
    if (after.type !== 'ok-single') {
      setState({ phase: 'read-failed', state: classifyOutcome(after) as RemoteViewState<MikroRowDetail> })
      return
    }
    setState({ phase: 'done', detail: after.data, text: after.data.row.status === 'Ready' ? T.returnReady : T.returnStillMissing })
  }, [boundary, companyId, journalId, canManage, onSettled, actorId, sessionEpoch])

  useEffect(() => {
    if (otherCompany || started.current) return
    started.current = true
    void run()
  }, [otherCompany, run])

  let body: ReactNode
  if (otherCompany) body = <p role="alert">{T.returnOtherCompany}</p>
  else if (state.phase === 'reading') body = <p role="status">{T.returnReading}</p>
  else if (state.phase === 'reevaluating') body = <p role="status">{T.returnReevaluating}</p>
  else if (state.phase === 'read-failed') body = <StateBlock state={state.state} subject={T.subject} onRetry={() => void run()} />
  else if (state.phase === 'command-failed') {
    body = (
      <>
        <p role="alert">{state.text}</p>
        {state.retry ? <Button type="button" variant="primary" onClick={() => void run()}>{T.resend}</Button> : null}
      </>
    )
  } else {
    const reason = state.detail.row.queueReason
    body = (
      <div data-return-status={state.detail.row.status}>
        <p role="status">{state.text}</p>
        <p>
          {MIKRO_STATUS_LABEL[state.detail.row.status]}
          {reason !== null ? ` — ${MIKRO_REASON_LABEL[reason]}` : null}
        </p>
        {state.detail.resolution !== null ? <p className={styles.help}>{MIKRO_RESOLUTION_TEXT[state.detail.resolution].owner}</p> : null}
      </div>
    )
  }

  return (
    <section aria-labelledby="mikro-return-title" className={styles.form} data-return-journal={props.journalId}>
      <h2 id="mikro-return-title">{T.returnHeading}</h2>
      {body}
      <Button type="button" variant="ghost" size="sm" onClick={props.onClose}>{T.returnClose}</Button>
    </section>
  )
}

function BatchPanel({ companyId, batchId }: { readonly companyId: string; readonly batchId: string }) {
  const boundary = useAuthBoundary()
  const query = useQuery({
    queryKey: ['accounting-mikro-export-batch', companyId, batchId],
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchMikroBatch(companyId, batchId, signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, snapshot)
      return outcome
    },
  })
  const state = (query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })) as
    RemoteViewState<MikroBatch>
  if (state.kind !== 'ready') return <StateBlock state={state} subject={T.batchHeading} onRetry={() => void query.refetch()} />
  const batch = state.data
  return (
    <section aria-labelledby="mikro-batch-title" className={styles.form} data-batch={batch.batchId}>
      <h2 id="mikro-batch-title">{T.batchHeading}: <span className={styles.mono}>{batch.batchId}</span></h2>
      <p>{T.batchSha}: <span className={styles.mono}>{batch.canonicalSha256}</span></p>
      <p>{T.batchEntries(batch.entryCount)}</p>
      <table className={styles.table}>
        <caption className={styles.visuallyHidden}>{T.batchCaption}</caption>
        <thead>
          <tr>
            <th scope="col">{T.columnDate}</th>
            <th scope="col">{T.columnJournal}</th>
            <th scope="col">{T.columnSource}</th>
          </tr>
        </thead>
        <tbody>
          {batch.entries.map(entry => (
            <tr key={entry.journalId}>
              <td>{entry.accountingDate}</td>
              <td className={styles.mono}>{entry.sourceDocumentNo ?? entry.journalId}</td>
              <td>{entry.sourceKind}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </section>
  )
}

function Frame({ children }: { readonly children: ReactNode }) {
  return (
    <section aria-labelledby="accounting-mikro-export-title" className={styles.page}>
      <h1 id="accounting-mikro-export-title">{T.title}</h1>
      <p className={styles.help}>{T.intro}</p>
      {children}
    </section>
  )
}
