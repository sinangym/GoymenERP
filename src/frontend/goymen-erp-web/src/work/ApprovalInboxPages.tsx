/**
 * D-05 "Onaylarım" — the approval inbox: the native approvals waiting for the signed-in actor in the committed company,
 * read through the Work read (#639/#644/#645), one connected source at a time, each record opening its owner's own
 * screen. Connected: Finance official-invoice-import batches (Finance's approval screen, #640 `?approvalId=`), Sales
 * order drafts awaiting internal approval (the Sales order screen, `/satis/siparisler/{draftId}`, and — SAT-D243, one
 * record in two views — the same row on S-06 `/satis/onaylar?onay={draftId}`), and Inventory
 * stock-count differences and stock scraps awaiting their decision (#667; the label's own screen, `/stok/etiket/{labelId}`,
 * where the count/scrap panel decides).
 *
 * Read only. There is no approve button here and no approval rule: who sees a record, what may be approved and how
 * (authority, separation of duties, versions) all stay with the owner. A source is listed only for the owner's own
 * approve capability; no shared permission is introduced. The page says plainly which sources are connected.
 *
 * Each source is its own list — its own rows, cursor, errors and late answers. Switching the source (or the company or
 * actor) remounts the list, so nothing of one source is ever shown under another.
 */

import { useCallback, useEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link, useParams, useSearchParams } from 'react-router'
import { fetchApprovalDetail, fetchApprovalPage } from './approvalInboxApi'
import { mergeUnreadable } from './approvalInboxContract'
import type {
  ApprovalItem,
  FinanceApprovalItem,
  InventoryApprovalItem,
  InventoryStockCountApprovalItem,
  InventoryStockScrapApprovalItem,
  StockScrapQuantity,
  SalesApprovalItem,
  ApprovalKind,
  UnreadableApprovalItem,
} from './approvalInboxContract'
import {
  APPROVAL_KIND_TEXT,
  APPROVAL_SOURCES,
  APPROVALS_TEXT as T,
  SOURCE_PARAM,
  WORK_QUEUE_TEXT,
  WORK_ROUTE,
  approvalDetailRoute,
  formatInstant,
  formatSignedKg,
  sourceOfKind,
  type ApprovalSource,
} from './workText'
import { custodianText, formatKg, ownerText } from '../inventory/stockPositionText'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability, type ShellState } from '../shell/shellState'
import { StateBlock } from '../shell/StateBlock'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import styles from './Work.module.css'
import { GM_JOURNAL_COLUMNS, GeneralManagerJournalDetail, GeneralManagerJournalRows } from './GeneralManagerJournalRows'
import { isGmJournalKind, type GmJournalApprovalItem } from './gmJournalDecisionContract'

function useBoundCompany() {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  return { shell, namespace, companyId }
}

const grantedSources = (shell: ShellState) => APPROVAL_SOURCES.filter((source) => hasCapability(shell, source.capability))

const sourceListPath = (source: ApprovalSource) =>
  `${WORK_ROUTE.approvals}?${new URLSearchParams({ [SOURCE_PARAM]: source.token }).toString()}`

function PilotScope() {
  return <div className={styles.scope}>
    <p>{T.pilotScope}</p>
    <p>{T.nativeOnly}</p>
  </div>
}

/**
 * The record's own screen, when the actor holds that screen's own capability; otherwise no link is drawn. The target
 * is built from the verified item itself (its approval id, or for Inventory its label id) — never from the address.
 */
function NativeLink({ source, item, className }: { readonly source: ApprovalSource; readonly item: ApprovalItem; readonly className?: string }) {
  const shell = useShellState()
  if (item.kind !== source.kind || !hasCapability(shell, source.nativeCapability)) return null
  return <Link className={className} to={source.nativePath(item)}>{source.openNative}</Link>
}

/**
 * The owner module's own approval queue on this same record (SAT-D243: Sales approvals are listed both here, under the
 * "Satış" source, and on S-06 `/satis/onaylar`). Drawn only with that queue route's own capability.
 */
function QueueLink({ source, item, className }: { readonly source: ApprovalSource; readonly item: ApprovalItem; readonly className?: string }) {
  const shell = useShellState()
  const queue = source.queue
  if (queue === undefined || item.kind !== source.kind || !hasCapability(shell, queue.capability)) return null
  return <Link className={className} to={queue.path(item)}>{queue.label}</Link>
}

/**
 * What a source's list must remember while another source is shown (#647 K2 P2): that it was CLOSED by a terminal
 * next-page answer, and which first-page read generation it is on. Kept here, above the per-source remount, so going to
 * the other source and back neither reopens a closed list from the query cache nor falls back to the first page read
 * before a restart: a closed list stays closed — and reads nothing — until the user restarts it with a fresh first page.
 * Keyed by context AND source; a new context starts clean.
 */
interface SourceMemory {
  readonly generation: number
  readonly closed: RemoteViewState<unknown> | null
}

export function ApprovalInboxPage() {
  const { shell, namespace } = useBoundCompany()
  const [searchParams] = useSearchParams()
  const [memory, setMemory] = useState<Readonly<Record<string, SourceMemory>>>({})
  const granted = grantedSources(shell)
  const chosen = granted.find((one) => one.token === searchParams.get(SOURCE_PARAM)) ?? null
  const source = chosen ?? granted[0] ?? null
  if (source === null) return <StateBlock state={{ kind: 'not-found' }} subject="sayfa" />
  // A source the user picked among several is a filter: its empty list says "no match", not "nothing waits".
  const filtered = chosen !== null && granted.length > 1
  const memoryKey = `${namespace ?? 'no-context'}::${source.kind}`
  const remembered = memory[memoryKey] ?? { generation: 0, closed: null }
  return <section className={`${styles.page} ${styles.inboxPage}`} aria-labelledby="work-approvals-heading">
    <header className={styles.header}>
      <h1 id="work-approvals-heading">{T.heading}</h1>
      <PilotScope />
      {/* B-25: the same pending approvals of every connected source in one list. */}
      <p><Link to={WORK_ROUTE.queue}>{WORK_QUEUE_TEXT.openQueue}</Link></p>
    </header>
    {granted.length > 1
      ? <nav aria-label={T.sources} className={styles.sources}>
        {granted.map((one) => <Link key={one.kind} to={sourceListPath(one)} aria-current={one === source ? 'page' : undefined}
          className={one === source ? styles.sourceCurrent : styles.source}>{one.label}</Link>)}
      </nav>
      : null}
    {/* Remounted per context AND per source: rows, cursors, errors and late answers never cross either. */}
    <SourceInbox key={memoryKey} source={source} filtered={filtered} generation={remembered.generation} closed={remembered.closed}
      onClosed={(state, generation) => setMemory((all) => {
        // Only a closure of the generation this source is on now: a late answer of an older read (#647 K2 delta P2)
        // can neither close a recovered list nor roll its generation back.
        const current = all[memoryKey] ?? { generation: 0, closed: null }
        return current.generation === generation ? { ...all, [memoryKey]: { generation, closed: state } } : all
      })}
      onRestart={() => setMemory((all) => ({ ...all, [memoryKey]: { generation: (all[memoryKey]?.generation ?? 0) + 1, closed: null } }))} />
  </section>
}

/**
 * A next page that fails only for now (no response, offline, 5xx) leaves the rows already shown, which were verified,
 * and retries the SAME cursor. Any other answer — one that does not verify (another company, another kind or state,
 * a broken body), or an authority/record refusal — closes the list: the earlier rows and their links are no longer
 * shown as the current result, the cursor is dropped, and the only way on is a fresh first page.
 */
const TRANSIENT_CONTINUATION: ReadonlySet<RemoteViewState<unknown>['kind']> = new Set(['offline', 'network-error', 'service-unavailable'])

function SourceInbox({ source, filtered, generation, closed, onClosed, onRestart }: {
  readonly source: ApprovalSource
  /** The source was picked among several (`?kaynak=`): an empty list is the filtered-empty state. */
  readonly filtered: boolean
  /** A restart is a new read of the first page under a new key: nothing of the closed list is shown while it loads. */
  readonly generation: number
  /** Set by a terminal next-page answer; survives a source switch (see `SourceMemory`). */
  readonly closed: RemoteViewState<unknown> | null
  readonly onClosed: (state: RemoteViewState<unknown>, generation: number) => void
  readonly onRestart: () => void
}) {
  const { shell, namespace, companyId } = useBoundCompany()
  const boundary = useAuthBoundary()
  const first = useQuery({
    queryKey: [namespace ?? 'no-context', shell.routeEntryGeneration, 'work-approvals', source.kind, 'first', generation],
    // A closed list reads nothing and serves nothing from the cache until the user restarts it.
    enabled: namespace !== null && companyId !== null && closed === null,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchApprovalPage(source.kind, null, companyId as string, signal)
      if (outcome.type === 'http') boundary.report(outcome.status, snapshot)
      return outcome
    },
  })
  const [more, setMore] = useState<readonly ApprovalItem[]>([])
  const [moreUnreadable, setMoreUnreadable] = useState<readonly UnreadableApprovalItem[]>([])
  const [cursor, setCursor] = useState<string | null | undefined>(undefined)
  const [continuation, setContinuation] = useState<'idle' | 'loading' | RemoteViewState<unknown>>('idle')
  const loadingRef = useRef(false)
  // Bumped by a restart and on unmount: a next-page answer of a list that was restarted or left is dropped.
  const attemptRef = useRef(0)
  useEffect(() => {
    const attempts = attemptRef
    return () => {
      attempts.current += 1
    }
  }, [])
  const firstPage = first.data?.type === 'ok-single' ? first.data.data : null
  const nextCursor = cursor === undefined ? (firstPage?.nextCursor ?? null) : cursor

  const loadMore = useCallback(async () => {
    if (loadingRef.current || nextCursor === null || companyId === null) return
    loadingRef.current = true
    const attempt = attemptRef.current
    setContinuation('loading')
    const snapshot = boundary.capture()
    const outcome = await fetchApprovalPage(source.kind, nextCursor, companyId)
    if (attempt !== attemptRef.current) return
    loadingRef.current = false
    if (outcome.type === 'http') boundary.report(outcome.status, snapshot)
    if (outcome.type === 'ok-single') {
      setMore((rows) => {
        const seen = new Set([...(firstPage?.items ?? []), ...rows].map((row) => row.approvalId))
        return [...rows, ...outcome.data.items.filter((row) => !seen.has(row.approvalId))]
      })
      setMoreUnreadable((rows) => mergeUnreadable([...(firstPage?.unreadable ?? []), ...rows], outcome.data.unreadable).slice(firstPage?.unreadable.length ?? 0))
      setCursor(outcome.data.nextCursor)
      setContinuation('idle')
      return
    }
    const state = classifyOutcome(outcome) as RemoteViewState<unknown>
    if (state.kind === 'stale-rejected') {
      setContinuation('idle')
    } else if (TRANSIENT_CONTINUATION.has(state.kind)) {
      setContinuation(state)
    } else {
      setContinuation('idle')
      onClosed(state, generation)
    }
  }, [boundary, companyId, firstPage, generation, nextCursor, onClosed, source.kind])

  const restart = () => {
    attemptRef.current += 1
    loadingRef.current = false
    setMore([])
    setMoreUnreadable([])
    setCursor(undefined)
    setContinuation('idle')
    onRestart()
  }

  // Closed first: a remount after a source switch must not paint the cached first page of a closed list.
  if (closed !== null) {
    return <>
      <div role="alert" data-testid="work-approvals-closed">
        <p>{T.listClosed}</p>
        <StateBlock state={closed} subject={source.subject} />
      </div>
      <button type="button" onClick={restart}>{T.restart}</button>
    </>
  }

  if (firstPage === null) {
    const state: RemoteViewState<unknown> = first.data === undefined
      ? { kind: 'initial-loading' }
      : classifyOutcome(first.data) as RemoteViewState<unknown>
    return <StateBlock state={state} subject={source.subject} onRetry={() => void first.refetch()} />
  }

  const rows = [...firstPage.items, ...more]
  const unreadable = [...firstPage.unreadable, ...moreUnreadable]
  return <>
    {rows.length === 0 && unreadable.length === 0
      ? <StateBlock state={{ kind: filtered ? 'empty-filtered' : 'empty-no-data' }} subject={source.subject} />
      : <div className={`${styles.tableWrap} ${styles.inboxTableWrap}`} tabIndex={0} role="region" aria-label={source.caption}>
        <table className={`${styles.table} ${styles.inboxTable}`} data-testid="work-approvals-table" data-kind={source.kind}>
          <caption className={styles.caption}>{source.caption}</caption>
          <SourceRows rows={rows} source={source} />
          <UnreadableRows rows={unreadable} kind={source.kind} />
        </table>
      </div>}
    {rows.length === 0 && unreadable.length === 0 ? null : <div className={styles.continuation}>
      {typeof continuation === 'object'
        ? <div role="alert">
          <p>{T.nextPageFailed}</p>
          <StateBlock state={continuation} subject={source.subject} onRetry={() => void loadMore()} />
        </div>
        : nextCursor === null
          ? <p className={styles.muted}>{T.end}</p>
          : <button type="button" onClick={() => void loadMore()} disabled={continuation === 'loading'}
            aria-busy={continuation === 'loading'}>
            {continuation === 'loading' ? T.loadingMore : T.loadMore}
          </button>}
    </div>}
  </>
}

/** The rows of ONE source: only items of that source's own kind are drawn, each by its kind's own columns. */
function SourceRows({ rows, source }: { readonly rows: readonly ApprovalItem[]; readonly source: ApprovalSource }) {
  switch (source.kind) {
    case 'finance.official-invoice-import.v1':
      return <FinanceRows rows={rows.filter((row): row is FinanceApprovalItem => row.kind === source.kind)} source={source} />
    case 'sales.order-draft.v1':
      return <SalesRows rows={rows.filter((row): row is SalesApprovalItem => row.kind === source.kind)} source={source} />
    case 'inventory.stock-count.v1':
      return <StockCountRows rows={rows.filter((row): row is InventoryStockCountApprovalItem => row.kind === source.kind)} source={source} />
    case 'inventory.stock-scrap.v1':
      return <StockScrapRows rows={rows.filter((row): row is InventoryStockScrapApprovalItem => row.kind === source.kind)} source={source} />
    case 'accounting.journal-reversal-general-manager.v1':
    case 'accounting.normal-journal-draft-general-manager.v1':
      return <GeneralManagerJournalRows rows={rows.filter((row): row is GmJournalApprovalItem => row.kind === source.kind)} source={source} />
  }
}

/** Each kind's own column count, so an unreadable item spans its table's whole row. */
const COLUMNS: { readonly [K in ApprovalKind]: number } = {
  'finance.official-invoice-import.v1': 5,
  'sales.order-draft.v1': 6,
  'inventory.stock-count.v1': 8,
  'inventory.stock-scrap.v1': 8,
  'accounting.journal-reversal-general-manager.v1': GM_JOURNAL_COLUMNS,
  'accounting.normal-journal-draft-general-manager.v1': GM_JOURNAL_COLUMNS,
}

/**
 * The page's items this screen could not read: named as such, with no fact, no link and no decision, after the readable
 * rows. The readable rows stay usable; a broken page (envelope, company, repeated id) still closes the whole list.
 */
function UnreadableRows({ rows, kind }: { readonly rows: readonly UnreadableApprovalItem[]; readonly kind: ApprovalKind }) {
  if (rows.length === 0) return null
  return <tbody data-testid="work-approvals-unreadable">{rows.map((row, index) =>
    <tr key={row.approvalId ?? `unreadable-${index}-${row.position}`} data-unreadable="true">
      <td colSpan={COLUMNS[kind]} className={styles.muted}>{T.unreadableRow}</td>
    </tr>)}</tbody>
}

function RecordLinks({ source, item }: { readonly source: ApprovalSource; readonly item: ApprovalItem }) {
  return <td className={styles.actions} data-label={T.record}>
    <Link to={approvalDetailRoute(source.kind, item.approvalId)}>{T.openDetail}</Link>
    <NativeLink source={source} item={item} />
    <QueueLink source={source} item={item} />
  </td>
}

function FinanceRows({ rows, source }: { readonly rows: readonly FinanceApprovalItem[]; readonly source: ApprovalSource }) {
  return <>
    <thead><tr>
      <th scope="col">{T.kind}</th>
      <th scope="col">{T.submittedBy}</th>
      <th scope="col">{T.submittedAt}</th>
      <th scope="col" className={styles.numeric}>{T.itemCount}</th>
      <th scope="col">{T.record}</th>
    </tr></thead>
    <tbody>{rows.map((row) => <tr key={row.approvalId} data-approval-id={row.approvalId}>
      <td data-label={T.kind}>{APPROVAL_KIND_TEXT[row.kind]}</td>
      <td data-label={T.submittedBy}>{row.submittedBy}</td>
      <td data-label={T.submittedAt}>{formatInstant(row.submittedAtUtc)}</td>
      <td className={styles.numeric} data-label={T.itemCount}>{row.itemCount}</td>
      <RecordLinks source={source} item={row} />
    </tr>)}</tbody>
  </>
}

function SalesRows({ rows, source }: { readonly rows: readonly SalesApprovalItem[]; readonly source: ApprovalSource }) {
  return <>
    <thead><tr>
      <th scope="col">{T.documentNo}</th>
      <th scope="col">{T.revision}</th>
      <th scope="col">{T.submittedBy}</th>
      <th scope="col">{T.submittedAt}</th>
      <th scope="col">{T.ownDraft}</th>
      <th scope="col">{T.record}</th>
    </tr></thead>
    <tbody>{rows.map((row) => <tr key={row.approvalId} data-approval-id={row.approvalId}>
      <td data-label={T.documentNo}>{row.documentNo}</td>
      <td data-label={T.revision}>{row.revision}</td>
      <td data-label={T.submittedBy}>{row.submittedBy}</td>
      <td data-label={T.submittedAt}>{formatInstant(row.submittedAtUtc)}</td>
      <td data-label={T.ownDraft}>{row.isOwnDraft ? T.ownDraftYes : '—'}</td>
      <RecordLinks source={source} item={row} />
    </tr>)}</tbody>
  </>
}

/**
 * Inventory rows. The label is named by the readable code Inventory publishes under contract 2.0 (#683); the row and the
 * label screen's link stay bound to the label id. Kilograms are the producer's own text in Turkish digits, never summed.
 */
function StockCountRows({ rows, source }: { readonly rows: readonly InventoryStockCountApprovalItem[]; readonly source: ApprovalSource }) {
  return <>
    <thead><tr>
      <th scope="col">{T.labelCode}</th>
      <th scope="col" className={styles.numeric}>{T.bookKg}</th>
      <th scope="col" className={styles.numeric}>{T.countedKg}</th>
      <th scope="col" className={styles.numeric}>{T.differenceKg}</th>
      <th scope="col">{T.reason}</th>
      <th scope="col">{T.submittedBy}</th>
      <th scope="col">{T.submittedAt}</th>
      <th scope="col">{T.record}</th>
    </tr></thead>
    <tbody>{rows.map((row) => <tr key={row.approvalId} data-approval-id={row.approvalId} data-label-id={row.labelId}>
      <td className={styles.code} data-label={T.labelCode}>{row.labelCode}</td>
      <td className={styles.numeric} data-label={T.bookKg}>{formatKg(row.bookKg)}</td>
      <td className={styles.numeric} data-label={T.countedKg}>{formatKg(row.countedKg)}</td>
      <td className={styles.numeric} data-label={T.differenceKg}>{formatSignedKg(row.differenceKg)}</td>
      <td data-label={T.reason}>{row.reason}</td>
      <td data-label={T.submittedBy}>{row.submittedBy}</td>
      <td data-label={T.submittedAt}>{formatInstant(row.submittedAtUtc)}</td>
      <RecordLinks source={source} item={row} />
    </tr>)}</tbody>
  </>
}

/** One scrap quantity in Turkish digits with its own unit: "6 kg", or the server's unit code ("4 adet", "3,25 m"). */
function scrapQuantityText(quantity: StockScrapQuantity, which: 'book' | 'scrap' | 'remaining'): string {
  const value = formatKg(quantity[which])
  return `${value} ${quantity.measure === 'kg' ? T.unitKg : quantity.unitCode}`
}

function StockScrapRows({ rows, source }: { readonly rows: readonly InventoryStockScrapApprovalItem[]; readonly source: ApprovalSource }) {
  return <>
    <thead><tr>
      <th scope="col">{T.labelCode}</th>
      <th scope="col" className={styles.numeric}>{T.scrapBook}</th>
      <th scope="col" className={styles.numeric}>{T.scrapQuantity}</th>
      <th scope="col" className={styles.numeric}>{T.scrapRemaining}</th>
      <th scope="col">{T.reason}</th>
      <th scope="col">{T.submittedBy}</th>
      <th scope="col">{T.submittedAt}</th>
      <th scope="col">{T.record}</th>
    </tr></thead>
    <tbody>{rows.map((row) => <tr key={row.approvalId} data-approval-id={row.approvalId} data-label-id={row.labelId}>
      <td className={styles.code} data-label={T.labelCode}>{row.labelCode}</td>
      <td className={styles.numeric} data-label={T.scrapBook}>{scrapQuantityText(row.quantity, 'book')}</td>
      <td className={styles.numeric} data-label={T.scrapQuantity}>{scrapQuantityText(row.quantity, 'scrap')}</td>
      <td className={styles.numeric} data-label={T.scrapRemaining}>{scrapQuantityText(row.quantity, 'remaining')}</td>
      <td data-label={T.reason}>{row.reason}</td>
      <td data-label={T.submittedBy}>{row.submittedBy}</td>
      <td data-label={T.submittedAt}>{formatInstant(row.submittedAtUtc)}</td>
      <RecordLinks source={source} item={row} />
    </tr>)}</tbody>
  </>
}

/** The label and position facts a count and a scrap share, in the stock screen's own words for owner and holder. */
function InventoryFacts({ item, companyId }: { readonly item: InventoryApprovalItem; readonly companyId: string }) {
  return <>
    <div><dt>{T.labelCode}</dt><dd data-label-id={item.labelId}>{item.labelCode}</dd></div>
    <div><dt>{T.status}</dt><dd>{T.statusPending}</dd></div>
    {item.kind === 'inventory.stock-count.v1'
      ? <>
        <div><dt>{T.bookKg}</dt><dd>{formatKg(item.bookKg)}</dd></div>
        <div><dt>{T.countedKg}</dt><dd>{formatKg(item.countedKg)}</dd></div>
        <div><dt>{T.differenceKg}</dt><dd>{formatSignedKg(item.differenceKg)}</dd></div>
      </>
      : <>
        <div><dt>{T.scrapBook}</dt><dd>{scrapQuantityText(item.quantity, 'book')}</dd></div>
        <div><dt>{T.scrapQuantity}</dt><dd>{scrapQuantityText(item.quantity, 'scrap')}</dd></div>
        <div><dt>{T.scrapRemaining}</dt><dd>{scrapQuantityText(item.quantity, 'remaining')}</dd></div>
      </>}
    <div><dt>{T.reason}</dt><dd>{item.reason}</dd></div>
    <div><dt>{T.block}</dt><dd>{item.block === 'Blocked' ? T.blockBlocked : T.blockFree}</dd></div>
    <div><dt>{T.owner}</dt><dd>{ownerText(item.ownerKind, item.ownerId, companyId)}</dd></div>
    <div><dt>{T.custodian}</dt><dd>{custodianText(item.custodianKind, item.custodianId, companyId)}</dd></div>
    <div><dt>{T.labelVersion}</dt><dd>{item.labelVersion}</dd></div>
    <div><dt>{T.submittedBy}</dt><dd>{item.submittedBy}</dd></div>
    <div><dt>{T.submittedAt}</dt><dd>{formatInstant(item.submittedAtUtc)}</dd></div>
  </>
}

export function ApprovalInboxDetailPage() {
  const { shell, namespace } = useBoundCompany()
  const { kind, approvalId } = useParams()
  const source = sourceOfKind(kind ?? '')
  // A kind that is not connected, or one whose owner capability this actor lacks, is the neutral block — nothing read.
  if (source === null || !hasCapability(shell, source.capability) || (approvalId ?? '').length === 0) {
    return <StateBlock state={{ kind: 'not-found' }} subject="sayfa" />
  }
  // WRK-03: a General Manager journal record is read through its preview and decided there, as on its row.
  if (isGmJournalKind(source.kind)) return <GeneralManagerJournalDetail key={`${namespace ?? 'no-context'}:${source.kind}:${approvalId ?? ''}`}
    source={source} approvalId={approvalId ?? ''} backLink={<Link className={styles.backLink} to={sourceListPath(source)}>← {T.backToList}</Link>} />
  return <ApprovalDetail key={`${namespace ?? 'no-context'}:${source.kind}:${approvalId ?? ''}`}
    source={source} approvalId={approvalId ?? ''} />
}

function ApprovalDetail({ source, approvalId }: { readonly source: ApprovalSource; readonly approvalId: string }) {
  const { shell, namespace, companyId } = useBoundCompany()
  const boundary = useAuthBoundary()
  const query = useQuery({
    queryKey: [namespace ?? 'no-context', shell.routeEntryGeneration, 'work-approval', source.kind, approvalId],
    enabled: namespace !== null && companyId !== null,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchApprovalDetail(source.kind, approvalId, companyId as string, signal)
      if (outcome.type === 'http') boundary.report(outcome.status, snapshot)
      return outcome
    },
  })
  const backLink = <Link className={styles.backLink} to={sourceListPath(source)}>← {T.backToList}</Link>
  const outcome = query.data
  if (outcome === undefined || outcome.type !== 'ok-single') {
    return <section className={`${styles.page} ${styles.inboxPage}`} aria-label={T.detailSubject}>
      {backLink}
      <StateBlock state={outcome === undefined ? { kind: 'initial-loading' } : classifyOutcome(outcome)}
        subject={T.detailSubject} onRetry={() => void query.refetch()} />
    </section>
  }
  const { item } = outcome.data
  // The answer was decoded as this source's kind; an item of any other kind is not this record and is not drawn.
  if (item.kind !== source.kind) {
    return <section className={`${styles.page} ${styles.inboxPage}`} aria-label={T.detailSubject}>
      {backLink}
      <StateBlock state={{ kind: 'malformed-response' }} subject={T.detailSubject} onRetry={() => void query.refetch()} />
    </section>
  }
  return <article className={`${styles.page} ${styles.inboxPage}`} aria-labelledby="work-approval-heading">
    {backLink}
    <header className={styles.header}>
      <h1 id="work-approval-heading">{source.detailHeading}</h1>
      <PilotScope />
    </header>
    <dl className={styles.facts} data-testid="work-approval-facts" data-kind={item.kind}>
      <div><dt>{T.kind}</dt><dd>{APPROVAL_KIND_TEXT[item.kind]}</dd></div>
      {item.kind === 'inventory.stock-count.v1' || item.kind === 'inventory.stock-scrap.v1'
        ? <InventoryFacts item={item} companyId={companyId as string} />
        : item.kind === 'sales.order-draft.v1'
        ? <>
          <div><dt>{T.documentNo}</dt><dd>{item.documentNo}</dd></div>
          <div><dt>{T.status}</dt><dd>{T.statusPending}</dd></div>
          <div><dt>{T.revision}</dt><dd>{item.revision}</dd></div>
          <div><dt>{T.version}</dt><dd>{item.version}</dd></div>
          <div><dt>{T.submittedBy}</dt><dd>{item.submittedBy}</dd></div>
          <div><dt>{T.submittedAt}</dt><dd>{formatInstant(item.submittedAtUtc)}</dd></div>
          {item.isOwnDraft ? <div><dt>{T.ownDraft}</dt><dd>{T.ownDraftYes}</dd></div> : null}
        </>
        : <>
          <div><dt>{T.status}</dt><dd>{T.statusPending}</dd></div>
          <div><dt>{T.submittedBy}</dt><dd>{item.submittedBy}</dd></div>
          <div><dt>{T.submittedAt}</dt><dd>{formatInstant(item.submittedAtUtc)}</dd></div>
          <div><dt>{T.itemCount}</dt><dd>{item.itemCount}</dd></div>
          <div><dt>{T.templateVersion}</dt><dd>{item.templateVersion}</dd></div>
          <div><dt>{T.batchVersion}</dt><dd>{item.batchVersion}</dd></div>
        </>}
    </dl>
    <p><NativeLink className={styles.primaryLink} source={source} item={item} /></p>
    {source.queue === undefined ? null : <p><QueueLink source={source} item={item} /></p>}
  </article>
}
