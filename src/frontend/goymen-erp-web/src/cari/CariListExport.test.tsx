import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { CariListExport } from './CariListExport'
import { DEFAULT_CARI_LIST_VIEW } from './listViewState'

vi.mock('../shell/shellContext', () => ({ useShellState: () => ({}) }))
const granted = vi.hoisted(() => ({ capabilities: ['cari.parties.list', 'cari.parties.export'] }))
vi.mock('../shell/shellState', () => ({
  contextKey: () => null, contextKeyString: () => '', hasCapability: (_shell: unknown, id: string) => granted.capabilities.includes(id),
}))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => 'SENTETIK', report: () => {} }) }))
afterEach(() => { cleanup(); vi.unstubAllGlobals(); granted.capabilities = ['cari.parties.list', 'cari.parties.export'] })

const COMPANY = '58000000-0000-4000-8000-000000000001'

async function sent(view: Parameters<typeof CariListExport>[0]['view']) {
  const fetchMock = vi.fn(async (_url: string, _init: RequestInit) => new Response(null, { status: 403 }))
  vi.stubGlobal('fetch', fetchMock)
  render(<CariListExport companyId={COMPANY} view={view} />)
  fireEvent.click(screen.getByRole('button', { name: 'Excel’e aktar' }))
  await screen.findByText(/yetkiniz yok/)
  const [url, init] = fetchMock.mock.calls[0]
  return { url: new URL(url, 'http://sentetik.invalid'), init }
}

describe('Cari list export (AG-039)', () => {
  it('sends every filter and the sort the list shows, without paging, under the same client contract', async () => {
    const { url, init } = await sent({
      ...DEFAULT_CARI_LIST_VIEW, q: ' SENTETIK ', kind: 'LegalEntity', roles: ['Customer', 'Supplier'], roleMatch: 'all', addressCity: 'Ankara',
      addressType: 'delivery', partyState: 'all', accountState: 'inactive', responsibleToMe: true, sort: 'legalName', direction: 'desc',
    })
    expect(url.pathname).toMatch(/\/counterparties\/export$/)
    expect([...url.searchParams]).toEqual([
      ['q', 'SENTETIK'], ['kind', 'LegalEntity'], ['role', 'Customer'], ['role', 'Supplier'], ['roleMatch', 'all'], ['addressCity', 'Ankara'],
      ['addressType', 'delivery'], ['partyState', 'all'], ['accountState', 'inactive'], ['responsibleToMe', 'true'], ['sort', 'legalName'],
      ['direction', 'desc'], ['format', 'xlsx'],
    ])
    expect(init).toMatchObject({ method: 'POST', headers: { 'X-Company-Id': COMPANY, 'X-ERP-Counterparty-Contract': 'optional-trade-roles-v1' } })
  })

  it('is not drawn for a person who may read the list but not export it (KLN-D158)', () => {
    granted.capabilities = ['cari.parties.list']
    const { container } = render(<CariListExport companyId={COMPANY} view={DEFAULT_CARI_LIST_VIEW} />)
    expect(container.innerHTML).toBe('')
  })

  it('sends only the defaults of an untouched list', async () => {
    const { url } = await sent(DEFAULT_CARI_LIST_VIEW)
    expect([...url.searchParams.keys()]).toEqual(['partyState', 'accountState', 'sort', 'direction', 'format'])
  })
})
