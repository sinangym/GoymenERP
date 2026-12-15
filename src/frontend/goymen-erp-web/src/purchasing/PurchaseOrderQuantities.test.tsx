/**
 * hubvogal H-12: the purchase order's kilogram totals, per-unit quantities and receipt badge. Every figure is the
 * server's exact text; nothing is converted, added or compared on screen (S-3). SENTETIK data only.
 */
import { cleanup, render, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it } from 'vitest'
import { KilogramTotals, PurchaseOrderQuantityTotals, ReceiptBadge } from './PurchaseOrderQuantities'
import { ORDER_LIST_TEXT, ORDER_QUANTITY_TOTALS_TEXT as T, PURCHASE_ORDER_RECEIPT_LABEL } from './purchasingText'
import { PURCHASE_ORDER_RECEIPT_TONE } from './purchaseOrderStatus'
import type { PurchaseOrderQuantityTotal, PurchaseOrderReceiptState } from './contract'

const KG = 'a2000000-0000-4000-8000-000000000001'
const KG2 = 'a2000000-0000-4000-8000-000000000002'
const PIECE = 'a2000000-0000-4000-8000-000000000003'
const total = (unitId: string, unitKind: PurchaseOrderQuantityTotal['unitKind'], ordered: string, accepted = '0', remaining = ordered):
  PurchaseOrderQuantityTotal => ({ unitId, unitKind, ordered, accepted, remaining })

afterEach(cleanup)

describe('H-12 purchase order quantities', () => {
  it('shows the server\'s kilogram total as sent, and "—" when the read carries none', () => {
    const { container, rerender } = render(<KilogramTotals order={{ quantityTotals: [total(KG, 'Kilogram', '1250.500'), total(PIECE, 'Piece', '40')] }} />)
    expect(container.textContent).toBe('1250.500')
    rerender(<KilogramTotals order={{ quantityTotals: [total(PIECE, 'Piece', '40')] }} />)
    expect(container.textContent).toBe(ORDER_LIST_TEXT.quantityUnavailable)
    rerender(<KilogramTotals order={{}} />)
    expect(container.textContent).toBe(ORDER_LIST_TEXT.quantityUnavailable)
  })

  it('keeps two kilogram units as two values; it never adds them up', () => {
    const { container } = render(<KilogramTotals order={{ quantityTotals: [total(KG, 'Kilogram', '10'), total(KG2, 'Kilogram', '5')] }} />)
    expect(container.textContent).toBe('10 · 5')
    expect(container.textContent).not.toContain('15')
  })

  it('names every receipt state in Turkish with its tone; no state is shown as "—" unless the read has none', () => {
    for (const state of ['None', 'Partial', 'Complete', 'ClosedShort'] as const satisfies readonly PurchaseOrderReceiptState[]) {
      const { container, unmount } = render(<ReceiptBadge state={state} />)
      expect(container.textContent).toContain(PURCHASE_ORDER_RECEIPT_LABEL[state])
      unmount()
    }
    expect(PURCHASE_ORDER_RECEIPT_TONE).toEqual({ None: 'neutral', Partial: 'info', Complete: 'success', ClosedShort: 'warning' })
    const { container } = render(<ReceiptBadge state={undefined} />)
    expect(container.textContent).toBe(ORDER_LIST_TEXT.quantityUnavailable)
  })

  it('lists each unit\'s ordered, accepted and remaining text in its own row, with the receipt badge', () => {
    render(<PurchaseOrderQuantityTotals receiptState="Partial"
      totals={[total(KG, 'Kilogram', '1000.000', '400.000', '600.000'), total(PIECE, 'Piece', '40', '0', '40')]} />)
    const section = screen.getByTestId('purchase-order-quantity-totals')
    expect(section.textContent).toContain(PURCHASE_ORDER_RECEIPT_LABEL.Partial)
    const rows = within(section).getAllByRole('row').slice(1)
    expect(rows.map((row) => [within(row).getByRole('rowheader').textContent, ...within(row).getAllByRole('cell').map((cell) => cell.textContent)]))
      .toEqual([[T.kind.Kilogram, '1000.000', '400.000', '600.000'], [T.kind.Piece, '40', '0', '40']])
  })

  it('draws nothing when the read carries no totals', () => {
    render(<PurchaseOrderQuantityTotals totals={undefined} receiptState={undefined} />)
    expect(screen.queryByTestId('purchase-order-quantity-totals')).toBeNull()
  })

  it('draws nothing unless both fields are there: totals without a receipt state, or a receipt state without totals (#1372 review)', () => {
    const { rerender } = render(<PurchaseOrderQuantityTotals totals={[total(KG, 'Kilogram', '10')]} receiptState={undefined} />)
    expect(screen.queryByTestId('purchase-order-quantity-totals')).toBeNull()
    rerender(<PurchaseOrderQuantityTotals totals={undefined} receiptState="Complete" />)
    expect(screen.queryByTestId('purchase-order-quantity-totals')).toBeNull()
  })
})
