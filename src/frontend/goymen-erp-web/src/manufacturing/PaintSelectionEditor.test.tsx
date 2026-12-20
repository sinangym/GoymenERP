import { useState } from 'react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { PaintSelectionEditor } from './PaintSelectionEditor'
import { PAINT_SELECTION_TEXT as T } from './paintSelectionText'
import type { PlanProcessSpecView } from './contract'
const boundary = vi.hoisted(() => ({ capture: () => ({}), report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => boundary }))
const company = '10000000-0000-0000-0000-000000000001'
const product = { productId: '20000000-0000-0000-0000-000000000002', productVersion: '12', membershipVersion: '3', sourceVersion: 'source:3', code: 'PNT', name: 'Boya' }
const supplier = { partyId: '30000000-0000-0000-0000-000000000003', companyAccountId: '40000000-0000-0000-0000-000000000004', partyVersion: '4', accountVersion: '5', code: 'TED', name: 'Tedarikçi' }
const catalog = { companyId: company, products: [product], suppliers: [supplier], colors: [], supplierSearchWindowFull: false }
afterEach(() => { cleanup(); vi.unstubAllGlobals(); vi.clearAllMocks() })
describe('paint selection editor', () => {
  it('rejects an unexpected successful status even with a valid catalog body', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify(catalog), { status: 201 })))
    render(<PaintSelectionEditor companyId={company} value={null} disabled={false} onChange={vi.fn()} />)
    expect(await screen.findByRole('alert')).toHaveProperty('textContent', T.unavailable)
    expect(screen.queryByRole('combobox')).toBeNull()
  })
  it('selects neither the first product nor supplier automatically and carries their actual versions after explicit choices', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify(catalog))))
    const change = vi.fn()
    render(<PaintSelectionEditor companyId={company} value={null} disabled={false} onChange={change} />)
    const products = await screen.findByRole('combobox', { name: T.product })
    expect((products as HTMLSelectElement).value).toBe('')
    expect((screen.getByRole('combobox', { name: T.supplier }) as HTMLSelectElement).value).toBe('')
    expect(change).not.toHaveBeenCalled()
    fireEvent.change(products, { target: { value: product.productId } })
    fireEvent.change(screen.getByRole('combobox', { name: T.supplier }), { target: { value: supplier.companyAccountId } })
    expect(change).toHaveBeenLastCalledWith(expect.objectContaining({ paintSelection: {
      productId: product.productId, productVersion: '12', membershipVersion: '3', productSourceVersion: 'source:3',
      supplierPartyId: supplier.partyId, supplierCompanyAccountId: supplier.companyAccountId,
      supplierPartyVersion: '4', supplierAccountVersion: '5', colorId: null, colorVersion: null,
    } }))
  })
  it('keeps failures distinct from an empty catalog and does not expose options after a company change', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValueOnce(new Response(JSON.stringify(catalog))).mockImplementationOnce(() => new Promise(() => {})))
    const mounted = render(<PaintSelectionEditor companyId={company} value={null} disabled={false} onChange={vi.fn()} />)
    await screen.findByRole('combobox', { name: T.product })
    mounted.rerender(<PaintSelectionEditor companyId={product.productId} value={null} disabled={false} onChange={vi.fn()} />)
    expect(screen.queryByRole('combobox', { name: T.product })).toBeNull()
    expect(screen.getByRole('status').textContent).toBe(T.loading)
  })
  it('shows unavailable and unauthorized sources without substituting an empty successful selection', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValueOnce(new Response('{}', { status: 503 })).mockResolvedValueOnce(new Response('{}', { status: 403 })))
    render(<PaintSelectionEditor companyId={company} value={null} disabled={false} onChange={vi.fn()} />)
    expect(await screen.findByRole('alert')).toHaveProperty('textContent', T.unavailable)
    expect(screen.queryByRole('combobox')).toBeNull()
    fireEvent.click(screen.getByRole('button', { name: T.retry }))
    await waitFor(() => expect(screen.getByRole('alert').textContent).toBe(T.denied))
    expect(boundary.report).toHaveBeenCalledWith(403, expect.anything())
  })
})

// AG-181 (BOYAMA): SENTETIK values. The four plan-entered quantities are filled and kept on first selection, on
// re-selection and on edit; the screen computes no parts, area or litres (the server calculator does).
const otherProduct = { ...product, productId: '20000000-0000-0000-0000-000000000005', productVersion: '7', membershipVersion: '1', sourceVersion: 'source:1', code: 'PNT2', name: 'Boya 2' }
const twoProducts = { ...catalog, products: [product, otherProduct] }
function Host({ initial, spy }: { initial: PlanProcessSpecView | null; spy: (value: PlanProcessSpecView) => void }) {
  const [value, setValue] = useState(initial)
  return <PaintSelectionEditor companyId={company} value={value} disabled={false} onChange={next => { spy(next); setValue(next) }} />
}
const box = (name: string) => screen.getByRole('textbox', { name }) as HTMLInputElement
const type = (name: string, text: string) => fireEvent.change(box(name), { target: { value: text } })
const lastSpec = (spy: ReturnType<typeof vi.fn>) => spy.mock.calls[spy.mock.calls.length - 1][0] as PlanProcessSpecView
function enterFour() {
  type(T.packageCount, '10'); type(T.piecesPerPackage, '50'); type(T.pieceLengthMm, '6000'); type(T.perimeterMm, '200')
}
const four = { packageCount: 10, piecesPerPackage: 50, pieceLengthMm: '6000', perimeterMm: '200' }

describe('paint quantities (AG-181)', () => {
  it('fills the four quantities on first selection, whichever is entered first', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify(catalog))))
    const spy = vi.fn()
    render(<Host initial={null} spy={spy} />)
    const products = await screen.findByRole('combobox', { name: T.product })
    enterFour()
    expect(lastSpec(spy)).toMatchObject(four)
    expect(lastSpec(spy).paintSelection).toBeUndefined()
    fireEvent.change(products, { target: { value: product.productId } })
    fireEvent.change(screen.getByRole('combobox', { name: T.supplier }), { target: { value: supplier.companyAccountId } })
    expect(lastSpec(spy)).toMatchObject({ ...four, paintSelection: expect.objectContaining({ productId: product.productId, supplierCompanyAccountId: supplier.companyAccountId }) })
    expect(box(T.packageCount).value).toBe('10')
    expect(box(T.perimeterMm).value).toBe('200')
  })
  it('fills the quantities after the selection without dropping the selection', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify(catalog))))
    const spy = vi.fn()
    render(<Host initial={null} spy={spy} />)
    fireEvent.change(await screen.findByRole('combobox', { name: T.product }), { target: { value: product.productId } })
    fireEvent.change(screen.getByRole('combobox', { name: T.supplier }), { target: { value: supplier.companyAccountId } })
    const selection = lastSpec(spy).paintSelection
    expect(selection).toBeDefined()
    enterFour()
    expect(lastSpec(spy)).toMatchObject(four)
    expect(lastSpec(spy).paintSelection).toEqual(selection)
  })
  it('keeps the quantities on re-selection, on clearing a choice and on choosing again', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify(twoProducts))))
    const spy = vi.fn()
    render(<Host initial={null} spy={spy} />)
    const products = await screen.findByRole('combobox', { name: T.product })
    fireEvent.change(products, { target: { value: product.productId } })
    fireEvent.change(screen.getByRole('combobox', { name: T.supplier }), { target: { value: supplier.companyAccountId } })
    enterFour()
    fireEvent.change(products, { target: { value: otherProduct.productId } })
    expect(lastSpec(spy)).toMatchObject({ ...four, paintSelection: expect.objectContaining({ productId: otherProduct.productId, productVersion: '7' }) })
    fireEvent.change(screen.getByRole('combobox', { name: T.supplier }), { target: { value: '' } })
    expect(lastSpec(spy)).toMatchObject(four)
    expect(lastSpec(spy).paintSelection).toBeUndefined()
    fireEvent.change(screen.getByRole('combobox', { name: T.supplier }), { target: { value: supplier.companyAccountId } })
    expect(lastSpec(spy)).toMatchObject({ ...four, paintSelection: expect.objectContaining({ productId: otherProduct.productId }) })
    expect([box(T.packageCount).value, box(T.piecesPerPackage).value, box(T.pieceLengthMm).value, box(T.perimeterMm).value]).toEqual(['10', '50', '6000', '200'])
  })
  it('shows a stored plan\'s quantities on edit and changes only the edited one', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify(catalog))))
    const stored: PlanProcessSpecView = { packageCount: 10, piecesPerPackage: 50, pieceLengthMm: '6000', unitKg: '1.234', perimeterMm: '200.5',
      targetThicknessMm: null, paintDescription: null, paintColorCode: 'RAL', paintSelection: {
        productId: product.productId, productVersion: '12', membershipVersion: '3', productSourceVersion: 'source:3',
        supplierPartyId: supplier.partyId, supplierCompanyAccountId: supplier.companyAccountId, supplierPartyVersion: '4', supplierAccountVersion: '5',
        colorId: null, colorVersion: null } }
    const spy = vi.fn()
    render(<Host initial={stored} spy={spy} />)
    await screen.findByRole('combobox', { name: T.product })
    expect([box(T.packageCount).value, box(T.piecesPerPackage).value, box(T.pieceLengthMm).value, box(T.perimeterMm).value]).toEqual(['10', '50', '6000', '200,5'])
    expect(spy).not.toHaveBeenCalled()
    type(T.packageCount, '12')
    expect(lastSpec(spy)).toEqual({ ...stored, packageCount: 12 })
    type(T.perimeterMm, '210,250')
    expect(lastSpec(spy)).toEqual({ ...stored, packageCount: 12, perimeterMm: '210.25' })
    fireEvent.change(screen.getByRole('combobox', { name: T.product }), { target: { value: product.productId } })
    expect(lastSpec(spy)).toMatchObject({ packageCount: 12, piecesPerPackage: 50, pieceLengthMm: '6000', perimeterMm: '210.25', unitKg: '1.234' })
  })
  it('refuses a dot, zero or fraction instead of sending a misread value, and says so', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify(catalog))))
    const spy = vi.fn()
    render(<Host initial={null} spy={spy} />)
    await screen.findByRole('combobox', { name: T.product })
    type(T.pieceLengthMm, '6.000')
    expect(lastSpec(spy).pieceLengthMm).toBeNull()
    expect(box(T.pieceLengthMm).value).toBe('6.000')
    expect(box(T.pieceLengthMm).getAttribute('aria-invalid')).toBe('true')
    expect(screen.getByRole('alert').textContent).toBe(T.invalidMeasure)
    type(T.pieceLengthMm, '6000')
    expect(lastSpec(spy).pieceLengthMm).toBe('6000')
    type(T.packageCount, '0')
    expect(lastSpec(spy).packageCount).toBeNull()
    expect(screen.getByRole('alert').textContent).toBe(T.invalidCount)
    type(T.piecesPerPackage, '2,5')
    expect(lastSpec(spy).piecesPerPackage).toBeNull()
  })
  it('computes no parts, area or litres on screen and keeps the litre and cost exclusion visible', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify(catalog))))
    const spy = vi.fn()
    const mounted = render(<Host initial={null} spy={spy} />)
    await screen.findByRole('combobox', { name: T.product })
    enterFour()
    // 10 × 50 = 500 parts, 600 m², 26,40 L are the server's; none of them is derived here.
    for (const derived of ['500', '600', '26,40', '26,4', '3000']) expect(mounted.container.textContent).not.toContain(derived)
    expect(Object.keys(lastSpec(spy)).sort()).toEqual(['packageCount', 'paintColorCode', 'paintDescription', 'perimeterMm', 'pieceLengthMm',
      'piecesPerPackage', 'targetThicknessMm', 'unitKg'])
    expect(screen.getByText(T.litresNote)).toBeTruthy()
    expect(screen.getByText(T.quantitiesHelp)).toBeTruthy()
  })
  it('keeps the stored paint, supplier and colour versions when only a quantity is edited, even if the catalog moved on', async () => {
    const color = { id: '50000000-0000-0000-0000-000000000005', version: '2', code: 'RAL9010', name: 'Beyaz' }
    const newer = { ...catalog, products: [{ ...product, productVersion: '13' }], suppliers: [{ ...supplier, accountVersion: '6' }], colors: [{ ...color, version: '3' }] }
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify(newer))))
    const stored: PlanProcessSpecView = { packageCount: 10, piecesPerPackage: 50, pieceLengthMm: '6000', unitKg: null, perimeterMm: '200',
      targetThicknessMm: null, paintDescription: null, paintColorCode: null, paintSelection: {
        productId: product.productId, productVersion: '12', membershipVersion: '3', productSourceVersion: 'source:3',
        supplierPartyId: supplier.partyId, supplierCompanyAccountId: supplier.companyAccountId, supplierPartyVersion: '4', supplierAccountVersion: '5',
        colorId: color.id, colorVersion: '2' } }
    const spy = vi.fn()
    render(<Host initial={stored} spy={spy} />)
    await screen.findByRole('combobox', { name: T.product })
    // The newer catalog is named as stale; the editor never re-versions the stored selection on its own.
    expect(screen.getByRole('alert').textContent).toBe(T.stale)
    expect(spy).not.toHaveBeenCalled()
    type(T.piecesPerPackage, '40')
    expect(lastSpec(spy)).toEqual({ ...stored, piecesPerPackage: 40 })
    expect((screen.getByRole('combobox', { name: T.color }) as HTMLSelectElement).value).toBe(color.id)
  })
  it('keeps the colour and the quantities when the paint product is chosen again', async () => {
    const color = { id: '50000000-0000-0000-0000-000000000005', version: '2', code: 'RAL9010', name: 'Beyaz' }
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify({ ...twoProducts, colors: [color] }))))
    const spy = vi.fn()
    render(<Host initial={null} spy={spy} />)
    const products = await screen.findByRole('combobox', { name: T.product })
    fireEvent.change(products, { target: { value: product.productId } })
    fireEvent.change(screen.getByRole('combobox', { name: T.supplier }), { target: { value: supplier.companyAccountId } })
    fireEvent.change(screen.getByRole('combobox', { name: T.color }), { target: { value: color.id } })
    enterFour()
    fireEvent.change(products, { target: { value: otherProduct.productId } })
    expect(lastSpec(spy)).toMatchObject({ ...four, paintSelection: expect.objectContaining({ colorId: color.id, colorVersion: '2', productId: otherProduct.productId }) })
  })
  it('reports validity to the page: false while a typed quantity is invalid, true once fixed', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify(catalog))))
    const validity = vi.fn()
    function ValidityHost() {
      const [value, setValue] = useState<PlanProcessSpecView | null>(null)
      return <PaintSelectionEditor companyId={company} value={value} disabled={false} onChange={setValue} onValidityChange={validity} />
    }
    render(<ValidityHost />)
    await screen.findByRole('combobox', { name: T.product })
    expect(validity).toHaveBeenLastCalledWith(true)
    type(T.perimeterMm, '6.000')
    expect(validity).toHaveBeenLastCalledWith(false)
    type(T.perimeterMm, '6000')
    expect(validity).toHaveBeenLastCalledWith(true)
    type(T.packageCount, '0')
    expect(validity).toHaveBeenLastCalledWith(false)
    type(T.packageCount, '')
    expect(validity).toHaveBeenLastCalledWith(true)
    type(T.pieceLengthMm, '1234567890123')
    expect(validity).toHaveBeenLastCalledWith(false)
    type(T.pieceLengthMm, '123456789012,125')
    expect(validity).toHaveBeenLastCalledWith(true)
    type(T.piecesPerPackage, '2147483648')
    expect(validity).toHaveBeenLastCalledWith(false)
  })
})
