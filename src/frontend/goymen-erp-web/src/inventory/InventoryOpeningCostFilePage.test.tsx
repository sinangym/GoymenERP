/** Synthetic component sources. These do not claim endpoint, SQL, grant or browser acceptance. */
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { cleanup, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router'
import { InventoryOpeningCostFilePage } from './InventoryOpeningCostFilePage'
import { previewOpeningCostFile } from './openingCostFile'
import { OPENING_COST_FILE_TEXT as T, openingCostFileIssueText } from './openingCostFileText'

const scenario = vi.hoisted(() => ({ companyId: 'aaaaaaaa-0000-4000-8000-000000000001' as string | null, report: vi.fn() }))
vi.mock('./openingCostFile', async (original) => ({ ...(await original<typeof import('./openingCostFile')>()), previewOpeningCostFile: vi.fn() }))
vi.mock('./openingBatchApi', async (original) => ({ ...(await original<typeof import('./openingBatchApi')>()), readFileAsBase64: vi.fn(async () => 'U0VOVEVUSUs=') }))
vi.mock('../shell/shellContext', () => ({
  useShellState: () => ({ sessionEpoch: 1, routeEntryGeneration: 1,
    activeContext: scenario.companyId === null ? null : { scopeMode: 'single', companyId: scenario.companyId } }),
}))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => ({ generation: 1 }), report: scenario.report }) }))

const file = () => new File(['mikroStockCode,stockClass,locationCode,quantityKg,unitCostPerKg,basis\n'], 'acilis.csv', { type: 'text/csv' })
async function choose() {
  render(<MemoryRouter><InventoryOpeningCostFilePage /></MemoryRouter>)
  await userEvent.upload(screen.getByLabelText(T.fileLabel), file())
  await userEvent.click(screen.getByRole('button', { name: T.previewAction }))
}
beforeEach(() => { scenario.companyId = 'aaaaaaaa-0000-4000-8000-000000000001'; scenario.report.mockReset(); vi.mocked(previewOpeningCostFile).mockReset() })
afterEach(() => cleanup())

describe('Z-05 opening cost file preview screen', () => {
  it('lists every faulty line with its number and says the file cannot go to approval', async () => {
    vi.mocked(previewOpeningCostFile).mockResolvedValue({ type: 'previewed', preview: { fileId: '11111111-1111-5111-8111-111111111111',
      sha256: 'a'.repeat(64), lineCount: 3, acceptable: false,
      lines: [{ lineNumber: 2, mikroStockCode: 'MK-1', stockClass: null, locationCode: 'DEPO-1', quantityKg: '10.000', unitCostPerKg: '5', basis: 'SENTETIK' }],
      issues: [{ lineNumber: 3, field: 'unitCostPerKg', code: 'inventory_opening_cost_file_unit_cost_invalid' },
        { lineNumber: 4, field: 'mikroStockCode', code: 'inventory_opening_cost_file_duplicate_position' }] } })
    await choose()
    expect((await screen.findByRole('status')).textContent).toBe(T.notAcceptable(2))
    expect(screen.getByText(openingCostFileIssueText('inventory_opening_cost_file_unit_cost_invalid'))).toBeTruthy()
    expect(screen.getByText(openingCostFileIssueText('inventory_opening_cost_file_duplicate_position'))).toBeTruthy()
    expect(vi.mocked(previewOpeningCostFile).mock.calls[0]).toEqual(['aaaaaaaa-0000-4000-8000-000000000001', 'acilis.csv', 'U0VOVEVUSUs='])
  })

  it('reports a refused authority to the boundary and needs a single company', async () => {
    vi.mocked(previewOpeningCostFile).mockResolvedValue({ type: 'refused', status: 403, code: null })
    await choose()
    expect((await screen.findByRole('alert')).textContent).toContain('yetki')
    expect(scenario.report).toHaveBeenCalledWith(403, { generation: 1 })
    cleanup()
    scenario.companyId = null
    render(<MemoryRouter><InventoryOpeningCostFilePage /></MemoryRouter>)
    expect(screen.getByRole('alert').textContent).toBe(T.noCompany)
  })
})
