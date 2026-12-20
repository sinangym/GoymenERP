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
 *    lands on the same company and the same journal (any position, by id). On the way back the journal is only READ; the
 *    re-evaluation (`…/reevaluation`, with the version read) is the user's click, never automatic on opening the link
 *    (#K1c review A P3-5). A link naming no company or another active company is refused here without a request.
 *  - Hazır: the user selects and creates the package. A refusal (a row lost its eligibility after the selection) is never a
 *    partial package: the dropped row is shown with its new status, a way to its tab and its re-evaluation, and a NEW
 *    selection is required. A selected journal this list does not show stays counted apart and can be unselected.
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
import { CAPABILITY } from '../shell/capabilities'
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
  sourceTarget,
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

/** Rows of a refused package read back one by one (a technical bound, not a policy). */
const MIKRO_DROPPED_READ_LIMIT = 50

/**
 * The lifetime fence of a mounted screen part (#K1c review A P3-3): one AbortController per mount, aborted on unmount; a
 * company switch remounts the screen (keyed by the context namespace), so a request of the old company is aborted and a
 * later one of a closed screen is never sent (the transport checks the signal before it fetches). Read only in handlers.
 */
const ENDED = AbortSignal.abort()

function useLifetimeSignal(): () => AbortSignal {
  const lifetime = useRef<AbortController | null>(null)
  useEffect(() => {
    const controller = new AbortController()
    lifetime.current = controller
    return () => controller.abort()
  }, [])
  return useCallback(() => lifetime.current?.signal ?? ENDED, [])
}

const statusOf = (param: string | null): MikroRowStatus => TABS.find(tab => tab.param === param)?.status ?? 'Ready'
const paramOf = (status: MikroRowStatus): string => TABS.find(tab => tab.status === status)?.param ?? 'hazir'

type Notice = { readonly tone: 'ok' | 'warn' | 'error'; readonly text: string; readonly resend?: () => void; readonly restored?: boolean }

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

/** A selected Ready row: the version it was selected at and its label, kept apart from the loaded pages. */
interface Selected {
  readonly expectedVersion: string
  readonly label: string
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
  const canOpenReceipt = hasCapability(shell, CAPABILITY.financeReceiptsDetail)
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
  // The selection is the user's, not a page's: journal → the version it was selected at (#1499 K1c review B P2-1).
  const [selected, setSelected] = useState<ReadonlyMap<string, Selected>>(new Map())
  const [dropped, setDropped] = useState<readonly MikroRowDetail[]>([])
  // The refusal named no row and not every selected journal could be read back: the dropped list may be incomplete.
  const [droppedIncomplete, setDroppedIncomplete] = useState<{ readonly read: number; readonly total: number } | null>(null)
  const [notice, setNotice] = useState<Notice | null>(null)
  const [busy, setBusy] = useState(false)
  const [prepareCursor, setPrepareCursor] = useState<string | null>(null)
  const [openBatch, setOpenBatch] = useState<string | null>(null)
  // A later page belongs to the tab and list read it was asked for: a switch or a refresh makes it stale (review B P2-2).
  const pageGeneration = useRef(0)
  const lifetime = useLifetimeSignal()

  const refresh = useCallback(async () => {
    pageGeneration.current++
    setMore([])
    setNextOffset(undefined)
    setMoreFailed(false)
    await queryClient.invalidateQueries({ queryKey: [namespace ?? 'no-context', shell.routeEntryGeneration, 'accounting-mikro-export'] })
  }, [queryClient, namespace, shell.routeEntryGeneration])

  const switchTab = (next: MikroRowStatus) => {
    pageGeneration.current++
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
    const outcome = await prepareMikroRows(companyId, cursor, key, lifetime())
    if (lifetime().aborted) return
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

  // The rows of a refused selection that are no longer selectable as selected: each selected journal is read by its id (not
  // from a loaded page); one that left Ready or changed its version is shown (review B P3-4).
  // At most MIKRO_DROPPED_READ_LIMIT journals are read; a larger selection or a failed read is said, never hidden (review A P3-3).
  const droppedFrom = async (selection: MikroBatchSelection, index: number | null) => {
    const candidates = index !== null && selection.rows[index] !== undefined ? [selection.rows[index]] : selection.rows
    const rows: MikroRowDetail[] = []
    let read = 0
    for (const candidate of candidates.slice(0, MIKRO_DROPPED_READ_LIMIT)) {
      const answer = await fetchMikroRow(companyId, candidate.journalId, lifetime())
      if (lifetime().aborted) break
      if (answer.type !== 'ok-single') continue
      read++
      if (index !== null || answer.data.row.status !== 'Ready' || answer.data.row.version !== candidate.expectedVersion) rows.push(answer.data)
    }
    // The count names the real selection size, even when only the refused row was read (K1d review P3).
    return { rows, incomplete: read < candidates.length ? { read, total: selection.rows.length } : null }
  }

  const runBatch = async (key: string, selection: MikroBatchSelection) => {
    reserveMikroPending(batchKey, { idempotencyKey: key, request: selection })
    setBusy(true)
    const outcome = await createMikroBatch(companyId, selection, key, lifetime())
    if (lifetime().aborted) return
    setBusy(false)
    if (outcome.type === 'unknown') {
      setNotice({ tone: 'error', text: T.unknown, resend: () => void runBatch(key, selection) })
      return
    }
    releaseMikroPending(batchKey, key)
    // The selection settled either way; the user is told what became of it.
    setSelected(new Map())
    if (outcome.type === 'applied') {
      setDropped([])
      setDroppedIncomplete(null)
      setNotice({ tone: 'ok', text: `${T.batchCreated(outcome.value.entryCount)}${outcome.replayed ? ` ${T.replayed}` : ''}` })
      await refresh()
      return
    }
    // No partial package: show the dropped row(s) with their new status and ask for a new selection.
    const index = outcome.failure.kind === 'conflict' ? refusedRowIndex(outcome.failure.field) : null
    await refresh()
    const found = outcome.failure.kind === 'conflict' ? await droppedFrom(selection, index) : { rows: [], incomplete: null }
    if (lifetime().aborted) return
    setDropped(found.rows)
    setDroppedIncomplete(found.incomplete)
    setNotice({ tone: 'warn', text: outcome.failure.kind === 'conflict' ? T.batchRefused : failureText(outcome) })
  }

  // `onApplied` runs only when the server applied the re-evaluation (also after a re-send of an unknown outcome).
  const runReevaluate = async (detail: MikroRowDetail, onApplied?: () => void) => {
    const slot = mikroPendingKey('reevaluate', shell.sessionEpoch, actorId, companyId, detail.row.journalId)
    // An unknown earlier attempt is re-sent as it was: the same key AND the same frozen version (review B P3-1).
    const pending = recallMikroPending<string>(slot)
    const key = pending?.idempotencyKey ?? newId()
    const version = pending?.request ?? detail.row.version
    reserveMikroPending(slot, { idempotencyKey: key, request: version })
    setBusy(true)
    const outcome = await reevaluateMikroRow(companyId, detail.row.journalId, version, key, lifetime())
    if (lifetime().aborted) return
    setBusy(false)
    if (outcome.type === 'unknown') {
      setNotice({ tone: 'error', text: T.unknown, resend: () => void runReevaluate(detail, onApplied) })
      return
    }
    releaseMikroPending(slot, key)
    if (outcome.type === 'applied') onApplied?.()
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
    const generation = pageGeneration.current
    const asked = status
    setMoreFailed(false)
    const snapshot = boundary.capture()
    const outcome = await fetchMikroRows(companyId, asked, offset, lifetime())
    // A page answered for another tab or an older list is dropped, never written into the current one.
    if (generation !== pageGeneration.current) return
    if (outcome.type === 'ok-single') {
      const items = outcome.data.items.filter(item => item.row.status === asked)
      setMore(current => [...current, ...items.filter(item => !current.some(row => row.row.journalId === item.row.journalId))])
      setNextOffset(outcome.data.nextOffset)
    } else {
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, snapshot)
      setMoreFailed(true)
    }
  }

  // A command left unknown before a remount is still pending: its re-send is offered again (review B P3-2).
  const restored: Notice | null = notice !== null || busy || (pendingBatch === null && pendingPrepare === null) ? null
    : { tone: 'error', text: T.unknown, restored: true }
  const shownNotice = notice ?? restored
  const resendPending = () => {
    if (pendingBatch !== null) void runBatch(pendingBatch.idempotencyKey, pendingBatch.request)
    else if (pendingPrepare !== null) void runPrepare(pendingPrepare.idempotencyKey, pendingPrepare.request)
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

  const noticeBlock = shownNotice === null ? null : (
    <div role={shownNotice.tone === 'error' ? 'alert' : 'status'}
      className={shownNotice.tone === 'ok' ? styles.noticeOk : shownNotice.tone === 'warn' ? styles.noticeWarn : styles.noticeError}>
      <p>{shownNotice.text}</p>
      {shownNotice.resend !== undefined || shownNotice.restored === true ? (
        <Button type="button" variant="primary" disabled={busy}
          onClick={() => (shownNotice.resend !== undefined ? shownNotice.resend() : resendPending())}>{T.resend}</Button>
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

  const rows = [...state.data.items, ...more.filter(item => item.row.status === status
    && !state.data.items.some(row => row.row.journalId === item.row.journalId))]
  const offset = nextOffset === undefined ? state.data.nextOffset : nextOffset
  const selection: MikroBatchSelection = {
    batchId: '',
    rows: [...selected.entries()].map(([journalId, item]) => ({ journalId, expectedVersion: item.expectedVersion })),
  }
  // #K1c review B P3-1: selected journals this list does not show stay counted and can be taken out of the selection here.
  const hiddenSelection = [...selected.entries()].filter(([journalId]) => !rows.some(item => item.row.journalId === journalId))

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
              {T.droppedRow}: {journalLabel(item)} — {T.droppedNow(MIKRO_STATUS_LABEL[item.row.status])}
              {item.row.queueReason !== null ? ` (${MIKRO_REASON_LABEL[item.row.queueReason]})` : null}
              {' '}
              {item.row.status !== status ? (
                <Button type="button" variant="ghost" size="sm" aria-label={T.droppedGoToRow(journalLabel(item), MIKRO_STATUS_LABEL[item.row.status])}
                  onClick={() => switchTab(item.row.status)}>
                  {T.droppedGoTo(MIKRO_STATUS_LABEL[item.row.status])}
                </Button>
              ) : null}
              {canManage && (item.row.status === 'Ready' || item.row.status === 'Queued') ? (
                <Button type="button" variant="ghost" size="sm" disabled={frozen} aria-label={T.droppedReevaluateRow(journalLabel(item))}
                  onClick={() => {
                    // K1d review P3: the dropped row leaves the list only once its re-evaluation is applied.
                    void runReevaluate(item, () =>
                      setDropped(current => current.filter(other => other.row.journalId !== item.row.journalId)))
                  }}>
                  {T.reevaluate}
                </Button>
              ) : null}
            </li>
          ))}
        </ul>
      ) : null}
      {droppedIncomplete !== null ? (
        <p role="alert" data-dropped-incomplete={droppedIncomplete.total}>
          {T.droppedIncomplete(droppedIncomplete.read, droppedIncomplete.total)}
        </p>
      ) : null}
      {status === 'Ready' && canManage ? (
        <div className={styles.actions}>
          <span data-selection-count={selection.rows.length}>{T.selectionCount(selection.rows.length)}</span>
          {hiddenSelection.length > 0 ? (
            <span data-hidden-selection-count={hiddenSelection.length}>{T.hiddenSelectionCount(hiddenSelection.length)}</span>
          ) : null}
          <Button type="button" variant="primary" disabled={frozen || selection.rows.length === 0}
            onClick={() => {
              setDropped([])
              setDroppedIncomplete(null)
              setNotice(null)
              void runBatch(newId(), { batchId: newId(), rows: selection.rows })
            }}>
            {T.createBatch}
          </Button>
        </div>
      ) : null}
      {status === 'Ready' && canManage && hiddenSelection.length > 0 ? (
        <ul className={styles.noticeWarn} aria-label={T.hiddenSelection}>
          {hiddenSelection.map(([journalId, item]) => (
            <li key={journalId} data-hidden-selected={journalId}>
              {T.hiddenSelectedRow(item.label)}{' '}
              <Button type="button" variant="ghost" size="sm" aria-label={T.unselectRow(item.label)} disabled={frozen}
                onClick={() => setSelected(current => {
                  const next = new Map(current)
                  next.delete(journalId)
                  return next
                })}>
                {T.unselect}
              </Button>
            </li>
          ))}
        </ul>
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
                  canOpenReceipt={canOpenReceipt}
                  frozen={frozen} selected={selected.has(item.row.journalId)} highlighted={returnJournal === item.row.journalId}
                  onToggle={(on) => setSelected(current => {
                    const next = new Map(current)
                    if (on) next.set(item.row.journalId, { expectedVersion: item.row.version, label: journalLabel(item) })
                    else next.delete(item.row.journalId)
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
  readonly canOpenReceipt: boolean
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
    </>
  )
}

function Row(props: RowProps) {
  const { item, status } = props
  const resolution = item.resolution === null ? null : MIKRO_RESOLUTION_TEXT[item.resolution]
  const target = completionTarget(item, props.canEditCariCode)
  const source = sourceTarget(item, props.canOpenReceipt)
  // K1d review P3: with the source link the row's way on is that link; the "no authorized path" texts are not drawn next to it.
  const sourceLink = source?.kind === 'link'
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
          {sourceLink ? <p className={styles.help} data-source-owner="true">{T.sourceOwner}</p>
            : resolution !== null ? <p className={styles.help}>{resolution.owner}</p> : null}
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
            ) : !sourceLink && resolution?.noPath !== null && resolution?.noPath !== undefined ? (
              <p className={styles.help} data-no-path={item.resolution ?? ''}>{resolution.noPath}</p>
            ) : null}
            {source?.kind === 'link' ? (
              <Button type="button" variant="secondary" size="sm" disabled={props.frozen} onClick={() => props.onComplete(source.path)}>
                {T.openSource}
              </Button>
            ) : source?.kind === 'no-permission' ? (
              <p className={styles.help} data-source-no-permission="true">{T.sourceNoPermission}</p>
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
  | { readonly phase: 'read'; readonly detail: MikroRowDetail; readonly text: string | null }
  | { readonly phase: 'reevaluating' }
  | { readonly phase: 'read-failed'; readonly state: RemoteViewState<MikroRowDetail> }
  | { readonly phase: 'command-failed'; readonly text: string; readonly retry: boolean }

/**
 * The way back from the source: the link must name the company and it must be the active one (review B P3-3); the journal
 * is read, and the re-evaluation is the user's click (never an automatic write on opening a link).
 */
function ReturnPanel(props: ReturnProps) {
  const sameCompany = props.returnCompany !== null && props.returnCompany.toLowerCase() === props.companyId.toLowerCase()
  const [state, setState] = useState<ReturnState>({ phase: 'reading' })
  const started = useRef(false)
  const lifetime = useLifetimeSignal()
  const boundary = useAuthBoundary()
  const { journalId, companyId, canManage, onSettled, actorId, sessionEpoch } = props

  const read = useCallback(async (text: string | null) => {
    setState({ phase: 'reading' })
    const snapshot = boundary.capture()
    const answer = await fetchMikroRow(companyId, journalId, lifetime())
    if (lifetime().aborted) return
    if (answer.type !== 'ok-single') {
      if (answer.type === 'http' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, snapshot)
      setState({ phase: 'read-failed', state: classifyOutcome(answer) as RemoteViewState<MikroRowDetail> })
      return
    }
    setState({ phase: 'read', detail: answer.data, text })
  }, [boundary, companyId, journalId, lifetime])

  useEffect(() => {
    if (!sameCompany || started.current) return
    started.current = true
    void read(null)
  }, [sameCompany, read])

  const reevaluate = async (detail: MikroRowDetail) => {
    setState({ phase: 'reevaluating' })
    const slot = mikroPendingKey('reevaluate', sessionEpoch, actorId, companyId, journalId)
    const pending = recallMikroPending<string>(slot)
    const key = pending?.idempotencyKey ?? newId()
    const version = pending?.request ?? detail.row.version
    reserveMikroPending(slot, { idempotencyKey: key, request: version })
    const outcome = await reevaluateMikroRow(companyId, journalId, version, key, lifetime())
    if (lifetime().aborted) return
    if (outcome.type === 'unknown') {
      setState({ phase: 'command-failed', text: T.returnUnknown, retry: true })
      return
    }
    releaseMikroPending(slot, key)
    await onSettled()
    if (outcome.type === 'failed') {
      setState({ phase: 'command-failed', text: failureText(outcome), retry: false })
      return
    }
    await read(outcome.value.status === 'Ready' ? T.returnReady : T.returnStillMissing)
  }

  let body: ReactNode
  if (props.returnCompany === null) body = <p role="alert">{T.returnNoCompany}</p>
  else if (!sameCompany) body = <p role="alert">{T.returnOtherCompany}</p>
  else if (state.phase === 'reading') body = <p role="status">{T.returnReading}</p>
  else if (state.phase === 'reevaluating') body = <p role="status">{T.returnReevaluating}</p>
  else if (state.phase === 'read-failed') body = <StateBlock state={state.state} subject={T.subject} onRetry={() => void read(null)} />
  else if (state.phase === 'command-failed') {
    body = (
      <>
        <p role="alert">{state.text}</p>
        {state.retry ? <Button type="button" variant="primary" onClick={() => void read(null)}>{T.returnReread}</Button> : null}
      </>
    )
  } else {
    const detail = state.detail
    const reason = detail.row.queueReason
    const open = detail.row.status === 'Ready' || detail.row.status === 'Queued'
    body = (
      <div data-return-status={detail.row.status}>
        {state.text !== null ? <p role="status">{state.text}</p> : null}
        <p>
          {MIKRO_STATUS_LABEL[detail.row.status]}
          {reason !== null ? ` — ${MIKRO_REASON_LABEL[reason]}` : null}
        </p>
        {detail.resolution !== null ? <p className={styles.help}>{MIKRO_RESOLUTION_TEXT[detail.resolution].owner}</p> : null}
        {!open ? <p className={styles.help}>{T.returnNotOpen}</p>
          : canManage ? (
            <Button type="button" variant="primary" onClick={() => void reevaluate(detail)}>{T.reevaluate}</Button>
          ) : <p className={styles.help}>{T.returnNoManage}</p>}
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
