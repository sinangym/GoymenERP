/**
 * H-9 (hubvogal, S-3): every line's quantity under its own unit's column. The screen never converts, adds or totals a
 * quantity; a unit the order does not name shows its stored id (TEK-11), never a guessed code. SENTETIK data only.
 */
import { cleanup, render, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it } from 'vitest'
import { LineUnitColumns, orderUnitColumns, type UnitColumnLine } from './LineUnitColumns'
import { ORDER_DETAIL_TEXT } from './salesText'

const T = ORDER_DETAIL_TEXT.unitColumns
const KG = 'a1000000-0000-4000-8000-000000000001'
const PIECE = 'a1000000-0000-4000-8000-000000000002'
const METRE = 'a1000000-0000-4000-8000-000000000003'
const UNNAMED = 'a1000000-0000-4000-8000-000000000004'
const CODES = new Map([[KG, 'KG'], [PIECE, 'ADET'], [METRE, 'MT']])

const line = (lineNo: number, orderUnitId: string, quantity: string): UnitColumnLine => ({
  lineId: `b1000000-0000-4000-8000-00000000000${lineNo}`, lineNo, productCode: `SNT-${lineNo}`,
  productName: `SENTETIK Ürün ${lineNo}`, orderUnitId, quantity,
})

afterEach(cleanup)

describe('H-9 lines by unit', () => {
  it('gives each unit the lines use its own column, in first-use order, named by the order\'s unit code', () => {
    const lines = [line(1, KG, '1250.500'), line(2, PIECE, '40'), line(3, KG, '10'), line(4, METRE, '12.75')]
    expect(orderUnitColumns(lines)).toEqual([KG, PIECE, METRE])
    render(<LineUnitColumns lines={lines} unitCodes={CODES} />)
    const table = within(screen.getByTestId('sales-line-unit-columns')).getByRole('table', { name: T.caption })
    expect(within(table).getAllByRole('columnheader').map((cell) => cell.textContent)).toEqual([T.line, T.product, 'KG', 'ADET', 'MT'])
  })

  it('puts a line\'s quantity, as the server sent it, only in its own unit\'s cell; every other cell is "—"', () => {
    render(<LineUnitColumns lines={[line(1, KG, '1250.500'), line(2, PIECE, '40'), line(4, METRE, '12.75')]} unitCodes={CODES} />)
    const rows = within(screen.getByTestId('sales-line-unit-columns')).getAllByRole('row').slice(1)
    expect(rows.map((row) => within(row).getAllByRole('cell').slice(1).map((cell) => cell.textContent))).toEqual([
      ['1250.500', T.empty, T.empty],
      [T.empty, '40', T.empty],
      [T.empty, T.empty, '12.75'],
    ])
    expect(within(rows[0]).getByRole('rowheader').textContent).toBe('1')
    expect(within(rows[0]).getAllByRole('cell')[0].textContent).toBe('SNT-1 — SENTETIK Ürün 1')
  })

  it('adds nothing up: without the server\'s totals two lines in the same unit stay two values and there is no total row', () => {
    render(<LineUnitColumns lines={[line(1, KG, '10'), line(2, KG, '5')]} unitCodes={CODES} />)
    const region = screen.getByTestId('sales-line-unit-columns')
    expect(within(region).getAllByRole('row')).toHaveLength(3)
    expect(screen.queryByTestId('sales-line-unit-totals')).toBeNull()
    expect(region.textContent).not.toContain('15')
    expect(region.textContent).toContain(T.note)
  })

  it('names a unit the order does not name by its stored id, never a guessed code', () => {
    render(<LineUnitColumns lines={[line(1, UNNAMED, '3')]} unitCodes={CODES} />)
    expect(within(screen.getByRole('table')).getAllByRole('columnheader')[2].textContent).toBe(UNNAMED)
  })

  it('draws the server\'s per-unit totals as a footer row, its text as sent — never a sum made here', () => {
    // The server total deliberately differs from 10 + 5: the row shows the server's answer, not a client sum.
    const totals = [
      { unitId: KG, unitCode: 'KG', dimensionCode: 'MASS', isKilogram: true, quantity: '99.000' },
      { unitId: PIECE, unitCode: 'ADET', dimensionCode: 'COUNT', isKilogram: false, quantity: '40' },
    ]
    render(<LineUnitColumns lines={[line(1, KG, '10'), line(2, KG, '5'), line(3, PIECE, '40')]} unitCodes={CODES} totals={totals} />)
    const row = screen.getByTestId('sales-line-unit-totals')
    expect(within(row).getByRole('rowheader').textContent).toBe(T.totalRow)
    expect(within(row).getAllByRole('cell').map((cell) => cell.textContent)).toEqual(['99.000', '40'])
  })

  it('names a unit the order does not name by the server total\'s code when it has one', () => {
    const totals = [{ unitId: UNNAMED, unitCode: 'MT', dimensionCode: 'LENGTH', isKilogram: false, quantity: '3' }]
    render(<LineUnitColumns lines={[line(1, UNNAMED, '3')]} unitCodes={CODES} totals={totals} />)
    expect(within(screen.getByRole('table')).getAllByRole('columnheader')[2].textContent).toBe('MT')
  })

  it('draws nothing for an order without lines', () => {
    render(<LineUnitColumns lines={[]} unitCodes={CODES} />)
    expect(screen.queryByTestId('sales-line-unit-columns')).toBeNull()
  })
})
