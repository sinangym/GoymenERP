import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import type { ReactElement } from 'react'
import { logisticsRoutes } from '../logistics/logisticsRoutes'
import { purchasingRoutes } from '../purchasing/purchasingRoutes'
import { salesRoutes } from '../sales/salesRoutes'
import { RecordVisibilityScope } from './RecordVisibilityScope'
import { decodeRecordVisibility } from './recordVisibilityApi'
import { RECORD_VISIBILITY_TEXT as T } from './recordVisibilityText'

const company = 'a0000000-0000-4000-8000-000000000001'
vi.mock('./shellContext', () => ({ useShellDispatch: () => vi.fn(), useShellState: () => ({ phase: 'idle', routeEntryGeneration: 1, sessionEpoch: 0,
  committedContextRevision: 1, activeContext: { companyId: 'a0000000-0000-4000-8000-000000000001', userId: 'SENTETIK', scopeMode: 'single', capabilityGeneration: 'x' } }) }))
const answer = (body: unknown, status = 200) => vi.stubGlobal('fetch', vi.fn(async () => new Response(JSON.stringify(body), { status })))
const mount = (list: string) => render(<QueryClientProvider client={new QueryClient()}>
  <RecordVisibilityScope module="logistics" subject="shipments"><p>{list}</p></RecordVisibilityScope></QueryClientProvider>)
afterEach(() => { cleanup(); vi.unstubAllGlobals() })

describe('record visibility text', () => {
  it.each(['SENTETIK sevkiyat', 'Kayıt yok'])('says the same sentence over a full and an empty list: %s', async list => {
    answer({ companyId: company, narrowedModules: ['logistics'] }); mount(list)
    expect((await screen.findByRole('note')).textContent).toBe('Yalnız kendi kayıtlarınız gösteriliyor. Tüm sevkiyatları görmek için yetki gerekir.')
    expect(screen.getByText(list)).toBeTruthy()
  })
  it('stays silent when this module is not narrowed, whatever the others are', async () => {
    answer({ companyId: company, narrowedModules: ['sales', 'purchasing'] }); mount('SENTETIK')
    await waitFor(() => expect(fetch).toHaveBeenCalled()); await new Promise(resolve => setTimeout(resolve, 0))
    expect(screen.queryByRole('note')).toBeNull()
  })
  it.each([[{}, 503], [{ companyId: company, narrowedModules: ['logistics'], hidden: 3 }, 200]])('never takes a failed or unknown answer as the whole company', async (body, status) => {
    answer(body, status); mount('SENTETIK')
    expect((await screen.findByRole('note')).textContent).toBe(T.unknown)
  })
  it('closes on another company, an unknown module or a repeated one', () => {
    expect(decodeRecordVisibility({ companyId: company, narrowedModules: [] }, company)).toEqual([])
    for (const bad of [{ companyId: 'x', narrowedModules: [] }, { companyId: company, narrowedModules: ['stock'] },
      { companyId: company, narrowedModules: ['sales', 'sales'] }, null, []]) expect(decodeRecordVisibility(bad, company)).toBeNull()
  })
  it('stands over every narrowed list of the three modules and over nothing else', () => {
    const marked = [...salesRoutes, ...purchasingRoutes, ...logisticsRoutes].flatMap(route => {
      const child = (route.element as ReactElement<{ children: ReactElement<{ module: string; subject: string }> }>).props.children
      return child.type === RecordVisibilityScope ? [`${child.props.module}:${child.props.subject}`] : []
    })
    expect(marked.sort()).toEqual(['logistics:planExcess', 'logistics:shipments', 'logistics:shipments', 'logistics:shipments', 'purchasing:additionalCosts',
      'purchasing:incomingInvoices', 'purchasing:purchaseOrders', 'purchasing:purchaseRequests', 'purchasing:serviceOrders', 'sales:approvals',
      'sales:cancellations', 'sales:controlCenter', 'sales:customerReturns', 'sales:dispatches', 'sales:invoiceCandidates', 'sales:quotes',
      'sales:salesInvoices', 'sales:salesOrders', 'sales:salesReports', 'sales:salesRequests'])
  })
})
