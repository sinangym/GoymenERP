/**
 * AT-024 ("Kısmi teslimat sipariş kalanını doğru tutar"): per order line the shipped, delivered and remaining quantity,
 * as the server answers it from the delivery owner's RECORDED deliveries (Logistics). Read under the draft read, mounted
 * only after the parent detail was read in the same context, and read afresh every time the order is opened (no cache
 * across mounts: `gcTime` 0), so a delivery recorded in Logistics shows on the next open. Quantities stay decimal text —
 * nothing is computed here. No completion, tolerance or warning is derived (OPEN-004 is open). A body that does not
 * describe exactly this detail (version, lines, units, quantities) is not shown as numbers.
 * SAT-S11 (B-33): "Sevk eden" — the shippers Logistics names for the line, shown as received; "Bilinmiyor" when a
 * shipment names nobody (never a partial list), "—" when nothing is shipped yet.
 * AT-055: under it, the Logistics dispatch-note drafts of this order's shipments, linked to their instruction (SalesDraftDispatchNotes).
 * H-8 / YOL-D143 (Sinan, #1189 7873662869): two more columns — "Açık kalan (sevk edilecek)" (API-41's open remainder) and "Hazır
 * (tahsis)" (the active physical allocation; S17, Sinan 20 Dec 2026, KARARLAR.md @ 3fa2db1f: in the allocation's own unit, kg,
 * adet and metre side by side, never converted or summed) — the same figures as Raporlar → Sevkiyat raporu, from their own read
 * (`…/shipment-status`, same draft read). They are joined to the rows by line id (a join, not a formula); while that read is
 * pending, refused, failed or malformed the two cells say so ("Okunamadı", never 0) and the rest of the table stands.
 */
import { useId } from 'react'
import { useQuery } from '@tanstack/react-query'
import { fetchDraftDeliveryProgress, fetchDraftShipmentStatus } from './api'
import { SALES_CAPABILITY } from './capabilities'
import type { DraftDetail, ShipmentStatusLine } from './contract'
import { ORDER_DETAIL_TEXT } from './salesText'
import { SalesDraftDispatchNotes } from './SalesDraftDispatchNotes'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { formatDecimalTextTr } from '../finance/decimalText'
import styles from './SalesPages.module.css'

const T = ORDER_DETAIL_TEXT.deliveryProgress

export function SalesDraftDeliveryProgress({ detail }: { readonly detail: DraftDetail }) {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  const canRead = namespace !== null && companyId !== null && companyId === detail.draft.companyId
    && hasCapability(shell, SALES_CAPABILITY.draftsDetail)
  const boundary = useAuthBoundary()
  const headingId = useId()
  const query = useQuery({
    queryKey: [namespace ?? 'no-context', shell.routeEntryGeneration, 'sales-draft-delivery-progress', detail.draft.id, detail.draft.version],
    enabled: canRead,
    gcTime: 0,
    staleTime: 0,
    retry: false,
    refetchOnWindowFocus: false,
    placeholderData: () => undefined,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchDraftDeliveryProgress(detail, companyId as string, signal)
      if (outcome.type === 'http') boundary.report(outcome.status, snapshot)
      return signal.aborted ? { type: 'fence-stale' as const } : outcome
    },
  })
  const shipment = useQuery({
    queryKey: [namespace ?? 'no-context', shell.routeEntryGeneration, 'sales-draft-shipment-status', detail.draft.id, detail.draft.version],
    enabled: canRead,
    gcTime: 0,
    staleTime: 0,
    retry: false,
    refetchOnWindowFocus: false,
    placeholderData: () => undefined,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchDraftShipmentStatus(detail, companyId as string, signal)
      if (outcome.type === 'http') boundary.report(outcome.status, snapshot)
      return signal.aborted ? { type: 'fence-stale' as const } : outcome
    },
  })
  if (!canRead) return null
  const outcome = query.data
  // null: still reading; 'unreadable': refused, failed or malformed (the cells say so, never 0); else the lines by id.
  const shipmentLines: ReadonlyMap<string, ShipmentStatusLine> | 'unreadable' | null = shipment.data === undefined ? null
    : shipment.data.type === 'ok-single'
      ? new Map(shipment.data.data.lines.map((line) => [line.lineId.toLowerCase(), line]))
      : 'unreadable'
  return (
    <section className={styles.section} aria-labelledby={headingId} data-testid="sales-delivery-progress">
      <h2 id={headingId}>{T.heading}</h2>
      <p className={styles.muted}>{T.note}</p>
      <p className={styles.muted} data-testid="sales-delivery-progress-shipment-note">{T.shipmentNote}</p>
      {outcome?.type === 'ok-single' ? (
        <div className={styles.tableWrap}>
          <table className={styles.table}>
            <caption className={styles.caption}>{T.caption}</caption>
            <thead><tr>
              <th scope="col">{T.lineNo}</th><th scope="col">{T.ordered}</th><th scope="col">{T.shipped}</th>
              <th scope="col">{T.delivered}</th><th scope="col">{T.remaining}</th><th scope="col">{T.excess}</th>
              <th scope="col">{T.invoiced}</th><th scope="col">{T.deliveredNotInvoiced}</th>
              <th scope="col">{T.shippedBy}</th>
              <th scope="col">{T.openRemaining}</th><th scope="col">{T.ready}</th>
            </tr></thead>
            <tbody>{outcome.data.lines.map((line) => (
              <tr key={line.lineId} data-testid={`sales-delivery-progress-line-${line.lineNo}`}>
                <th scope="row">{line.lineNo}</th>
                <td>{line.ordered}</td>
                <td data-testid={`sales-delivery-progress-line-${line.lineNo}-shipped`}>{line.shipped}</td>
                <td data-testid={`sales-delivery-progress-line-${line.lineNo}-delivered`}>{line.delivered}</td>
                <td data-testid={`sales-delivery-progress-line-${line.lineNo}-remaining`}>{line.remaining}</td>
                <td data-testid={`sales-delivery-progress-line-${line.lineNo}-excess`}>{line.excess}</td>
                <td data-testid={`sales-delivery-progress-line-${line.lineNo}-invoiced`}>{line.invoiceProgress?.invoiced ?? T.invoiceUnknown}</td>
                <td data-testid={`sales-delivery-progress-line-${line.lineNo}-uninvoiced`}>{line.invoiceProgress?.deliveredNotInvoiced ?? T.invoiceUnknown}</td>
                <td data-testid={`sales-delivery-progress-line-${line.lineNo}-shipped-by`}>{shippedByText(line.shippedBy)}</td>
                <td data-testid={`sales-delivery-progress-line-${line.lineNo}-open-remaining`}>
                  {openRemainingText(shipmentLines, line.lineId)}
                </td>
                <td data-testid={`sales-delivery-progress-line-${line.lineNo}-ready`}>{readyText(shipmentLines, line.lineId)}</td>
              </tr>
            ))}</tbody>
          </table>
        </div>
      ) : (
        <StateBlock
          state={outcome === undefined ? { kind: 'initial-loading' } : classifyOutcome(outcome)}
          subject={T.subject}
          onRetry={() => void query.refetch()}
        />
      )}
      <SalesDraftDispatchNotes detail={detail} />
    </section>
  )
}

/** SAT-S11: the shippers as received, joined; unknown when not every shipment names one, a dash when nothing is shipped. */
function shippedByText(shippedBy: readonly string[] | null): string {
  if (shippedBy === null) return T.shippedByUnknown
  return shippedBy.length === 0 ? T.shippedByNone : shippedBy.join(', ')
}

type ShipmentLines = ReadonlyMap<string, ShipmentStatusLine> | 'unreadable' | null

/** H-8: the line's status from the separate read, or the cell's own text when it is still reading or unreadable. */
function shipmentLine(lines: ShipmentLines, lineId: string): ShipmentStatusLine | string {
  if (lines === null) return T.shipmentLoading
  if (lines === 'unreadable') return T.shipmentUnreadable
  return lines.get(lineId.toLowerCase()) ?? T.shipmentUnreadable
}

/** H-8: API-41's open remainder as received, in the line's order unit; an unmeasured line names why; outside the report a dash. */
function openRemainingText(lines: ShipmentLines, lineId: string): string {
  const line = shipmentLine(lines, lineId)
  if (typeof line === 'string') return line
  if (line.remainingState === 'Measured' && line.remaining !== null) return T.openRemainingValue(line.remaining, line.unitCode)
  if (line.remainingState === 'Unmeasured' && line.unmeasuredReason !== null) return T.unmeasured[line.unmeasuredReason]
  return line.remainingState === 'NotOpen' ? T.notOpen : T.shipmentUnreadable
}

/**
 * H-8 / S17: the active allocations in their own units as received, side by side ("250,5 kg · 12 adet") — the digits only regrouped
 * for Turkish (never rounded, converted or summed); unknown is "Okunamadı", never 0.
 */
function readyText(lines: ShipmentLines, lineId: string): string {
  const line = shipmentLine(lines, lineId)
  if (typeof line === 'string') return line
  if (line.readyState === 'Allocated' && line.ready !== null && line.ready.length > 0) {
    return line.ready
      .map((entry) => T.readyQuantity(formatDecimalTextTr(entry.quantity) ?? entry.quantity, entry.unitCode))
      .join(T.readySeparator)
  }
  if (line.readyState === 'None') return T.readyNone
  return line.readyState === 'Unreadable' ? T.readyUnreadable : T.shipmentUnreadable
}
