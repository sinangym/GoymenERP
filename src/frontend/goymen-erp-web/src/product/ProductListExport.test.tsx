import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import type { ReactElement } from 'react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { DEFAULT_PRODUCT_LIST_VIEW } from './listViewState'
import { PriceListListExport } from './priceLists/PriceListListExport'
import { ProductListExport } from './ProductListExport'

vi.mock('../shell/shellContext', () => ({ useShellState: () => ({}) }))
vi.mock('../shell/shellState', () => ({ contextKey: () => null, contextKeyString: () => '' }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => 'SENTETIK', report: () => {} }) }))
afterEach(() => { cleanup(); vi.unstubAllGlobals() })

const COMPANY = '58000000-0000-4000-8000-000000000001'

async function sent(button: ReactElement) {
  const fetchMock = vi.fn(async (_url: string, _init: RequestInit) => new Response(null, { status: 403 }))
  vi.stubGlobal('fetch', fetchMock)
  render(button)
  fireEvent.click(screen.getByRole('button', { name: 'Excel’e aktar' }))
  await screen.findByText(/yetkiniz yok/)
  const [url, init] = fetchMock.mock.calls[0]
  expect(init).toMatchObject({ method: 'POST', headers: { 'X-Company-Id': COMPANY } })
  return new URL(url, 'http://sentetik.invalid')
}

describe('Product list exports (AG-039)', () => {
  it('sends every filter and the sort the product list shows, without paging', async () => {
    const url = await sent(<ProductListExport companyId={COMPANY} view={{
      ...DEFAULT_PRODUCT_LIST_VIEW, q: ' SENTETIK ', lifecycle: 'Active', roles: ['purchasable', 'sellable'], roleMatch: 'all',
      completeness: 'Incomplete', sort: 'name', direction: 'desc', pageSize: 10,
    }} />)
    expect(url.pathname).toMatch(/\/products\/export$/)
    expect(Object.fromEntries(url.searchParams)).toEqual({
      q: 'SENTETIK', lifecycle: 'Active', roles: 'purchasable,sellable', roleMatch: 'all', completeness: 'Incomplete', sort: 'name',
      direction: 'desc', format: 'xlsx',
    })
  })

  it('sends only the sort of an untouched product list', async () => {
    const url = await sent(<ProductListExport companyId={COMPANY} view={DEFAULT_PRODUCT_LIST_VIEW} />)
    expect([...url.searchParams.keys()]).toEqual(['sort', 'direction', 'format'])
  })

  it('asks for the price lists without a filter', async () => {
    const url = await sent(<PriceListListExport companyId={COMPANY} />)
    expect(url.pathname).toMatch(/\/price-lists\/export$/)
    expect([...url.searchParams.keys()]).toEqual(['format'])
  })
})
