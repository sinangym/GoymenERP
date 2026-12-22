import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import type { ReactElement } from 'react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { WorkCenterListExport } from '../organization/WorkCenterListExport'
import { InstructionListExport } from '../logistics/InstructionListExport'
import { PurchasingListExport } from '../purchasing/PurchasingListExport'
import { ReferenceListExport } from '../settings/ReferenceListExport'
import { SalesListExport } from '../sales/SalesListExport'
import { ManufacturingListExport } from '../manufacturing/ManufacturingListExport'

const COMPANY = '58000000-0000-4000-8000-000000000001'
const LOCATION = '58000000-0000-4000-8000-000000000002'

vi.mock('../shell/shellContext', () => ({ useShellState: () => ({ activeContext: { scopeMode: 'single', companyId: '58000000-0000-4000-8000-000000000001' } }) }))
vi.mock('../shell/shellState', () => ({ contextKey: () => null, contextKeyString: () => '' }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => 'SENTETIK', report: () => {} }) }))
afterEach(() => { cleanup(); vi.unstubAllGlobals() })

async function sent(button: ReactElement) {
  const fetchMock = vi.fn(async (_url: string, _init: RequestInit) => new Response(null, { status: 403 }))
  vi.stubGlobal('fetch', fetchMock)
  render(button)
  fireEvent.click(screen.getByRole('button', { name: 'Excel’e aktar' }))
  await screen.findByText(/yetkiniz yok/)
  const [url, init] = fetchMock.mock.calls[0]
  expect(init).toMatchObject({ method: 'POST', headers: { 'X-Company-Id': COMPANY } })
  return url.slice(url.indexOf('/api/v1') + '/api/v1'.length)
}

describe('List exports (AG-039)', () => {
  it.each([
    [<ManufacturingListExport companyId={COMPANY} list="orders" status="Open" />, '/manufacturing/orders/export?status=Open&format=xlsx'],
    [<ManufacturingListExport companyId={COMPANY} list="plans" status={null} />, '/manufacturing/plans/export?format=xlsx'],
    [<ManufacturingListExport companyId={COMPANY} list="scrap-prices" year={2026} />, '/manufacturing/scrap-prices/export?year=2026&format=xlsx'],
    [<WorkCenterListExport locationId={null} />, '/organization/work-centers/export?format=xlsx'],
    [<WorkCenterListExport locationId={LOCATION} />, `/organization/work-centers/export?locationId=${LOCATION}&format=xlsx`],
    [<InstructionListExport companyId={COMPANY} status="Issued" />, '/logistics/loading-instructions/export?status=Issued&format=xlsx'],
    [<PurchasingListExport companyId={COMPANY} list="requests" status="Draft" />, '/purchasing/requests/export?status=Draft&format=xlsx'],
    [<PurchasingListExport companyId={COMPANY} list="orders" status="Approved" supplierPartyId={LOCATION} />,
      `/purchasing/orders/export?status=Approved&supplierPartyId=${LOCATION}&format=xlsx`],
    [<ReferenceListExport companyId={COMPANY} list="scrapKind" />, '/settings/reference-lists/scrap-kinds/export?format=xlsx'],
    [<SalesListExport list="orders" filter="PendingApproval" />, '/sales/drafts/export?approvalState=PendingApproval&format=xlsx'],
    [<SalesListExport list="quotes" filter="Open" />, '/sales/quotes/export?state=Open&format=xlsx'],
    [<SalesListExport list="requests" filter={null} />, '/sales/requests/export?format=xlsx'],
    [<SalesListExport list="invoices" filter={null} />, '/sales/invoices/list-export?format=xlsx'],
    [<SalesListExport list="returns" filter={LOCATION} />, `/sales/customer-returns/export?invoiceId=${LOCATION}&format=xlsx`],
    [<SalesListExport list="dispatches" filter="Approved" />, '/sales/dispatches/export?state=Approved&format=xlsx'],
  ])('sends the filter the list is showing', async (button, expected) => {
    expect(await sent(button)).toBe(expected)
  })
})
