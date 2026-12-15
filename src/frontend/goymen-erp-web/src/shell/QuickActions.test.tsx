/**
 * H-11 (hubvogal): the home quick actions row. Each gated link only for an actor who may open its screen.
 * "Raporlar" is drawn for every signed-in actor whose capability snapshot is readable, whatever the report catalogue
 * lists (SINAN-CEVAP 7708216129 md.1); the report centre says when nothing is readable. Fail-closed: no row.
 * SENTETIK data only.
 */
import { cleanup, render, screen, within } from '@testing-library/react'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

const fakes = vi.hoisted(() => ({ capabilities: new Set<string>(), reports: [] as unknown[], failClosed: false }))

vi.mock('./shellContext', () => ({
  useShellState: () => ({ activeContext: { companyId: 'c0000000-0000-4000-8000-0000000000a1', scopeMode: 'single' } }),
}))
vi.mock('./shellState', async (original) => ({
  ...await original<typeof import('./shellState')>(),
  capabilityFailClosed: () => fakes.failClosed,
  hasCapability: (_state: unknown, capability: string) => !fakes.failClosed && fakes.capabilities.has(capability),
}))
vi.mock('../reporting/useReportCatalog', () => ({
  useReportCatalog: () => ({ catalog: { companyId: 'c0000000-0000-4000-8000-0000000000a1', reports: fakes.reports, canBuildAuditorPackage: false } }),
}))

import { QuickActions } from './QuickActions'
import { QUICK_ACTIONS_TEXT as T } from './quickActionsText'
import { CAPABILITY, CAPABILITY_ROUTE } from './capabilities'
import { SALES_POOL_CAPABILITY_ID, SALES_POOL_ROUTE } from '../sales/capabilities'
import { APPROVAL_SOURCES, WORK_ROUTE } from '../work/workText'
import { WORK_INBOX_CAPABILITIES } from '../work/workInboxKinds'
import { REPORTING_ROUTE } from '../reporting/reportingContract'

beforeEach(() => { fakes.capabilities.clear(); fakes.reports = []; fakes.failClosed = false })
afterEach(cleanup)

const renderRow = () => render(<MemoryRouter><QuickActions /></MemoryRouter>)
const links = () => within(screen.getByRole('navigation', { name: T.label })).getAllByRole('link')
  .map((link) => [link.textContent, link.getAttribute('href')])

describe('H-11 home quick actions', () => {
  it('draws only Raporlar when the actor may open no gated action (SINAN-CEVAP 7708216129 md.1)', () => {
    renderRow()
    expect(screen.getByTestId('home-quick-actions')).toBeTruthy()
    expect(links()).toEqual([[T.reports, REPORTING_ROUTE.center]])
  })

  it('draws every action the actor may open, in order, each to its own screen', () => {
    fakes.capabilities.add(SALES_POOL_CAPABILITY_ID.quotesCreate)
    fakes.capabilities.add(CAPABILITY.salesDraftsCreate)
    fakes.capabilities.add(APPROVAL_SOURCES[0].capability)
    fakes.reports = [{ id: 'SENTETIK-report' }]
    renderRow()
    expect(links()).toEqual([
      [T.newQuote, SALES_POOL_ROUTE.quoteCreate],
      [T.newOrder, CAPABILITY_ROUTE[CAPABILITY.salesDraftsCreate]],
      [T.approvals, WORK_ROUTE.approvals],
      [T.reports, REPORTING_ROUTE.center],
    ])
  })

  it('shows only the actions granted: an order creator sees only "Yeni satış siparişi" (and the ungated Raporlar)', () => {
    fakes.capabilities.add(CAPABILITY.salesDraftsCreate)
    renderRow()
    expect(links()).toEqual([
      [T.newOrder, CAPABILITY_ROUTE[CAPABILITY.salesDraftsCreate]],
      [T.reports, REPORTING_ROUTE.center],
    ])
  })

  it('opens the Work inbox for Onaylarım when the actor holds only an inbox kind, like the home entry', () => {
    fakes.capabilities.add(WORK_INBOX_CAPABILITIES[0])
    renderRow()
    expect(links()).toEqual([[T.approvals, WORK_ROUTE.queue], [T.reports, REPORTING_ROUTE.center]])
  })

  it('shows Raporlar even when the catalogue lists no report: the report centre says so (SINAN-CEVAP 7708216129 md.1)', () => {
    fakes.reports = []
    fakes.capabilities.add(CAPABILITY.salesDraftsCreate)
    renderRow()
    expect(links().filter(([label]) => label === T.reports)).toEqual([[T.reports, REPORTING_ROUTE.center]])
  })

  it('draws nothing while the capability snapshot is unresolved (fail-closed)', () => {
    fakes.capabilities.add(CAPABILITY.salesDraftsCreate)
    fakes.reports = [{ id: 'SENTETIK-report' }]
    fakes.failClosed = true
    renderRow()
    expect(screen.queryByTestId('home-quick-actions')).toBeNull()
  })

  it('draws no row and no Raporlar link for a fail-closed actor holding nothing (SINAN-CEVAP 7708216129 md.1 is for readable snapshots)', () => {
    fakes.failClosed = true
    renderRow()
    expect(screen.queryByTestId('home-quick-actions')).toBeNull()
    expect(screen.queryByRole('link', { name: T.reports })).toBeNull()
  })
})
