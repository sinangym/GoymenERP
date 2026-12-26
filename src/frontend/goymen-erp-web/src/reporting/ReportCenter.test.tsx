import { afterEach, describe, expect, it, vi } from 'vitest'
import { act, cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient } from '@tanstack/react-query'
import { RouterProvider, createMemoryRouter } from 'react-router'
import { ShellProvider } from '../shell/ShellProvider'
import { AppShell } from '../shell/AppShell'
import { COMPANY_A, installFetch, json } from '../settings/testHarness'
import { reportingRoutes } from './reportingRoutes'
import { REPORTING_TEXT as T } from './reportingText'
import { AUDITOR_PACKAGE_PATH } from './reportingContract'

afterEach(() => { cleanup(); vi.unstubAllGlobals(); vi.restoreAllMocks() })

function mount(path: string) {
  const router = createMemoryRouter([{ path: '/', element: <AppShell />, children: reportingRoutes }], { initialEntries: [path] })
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } })
  render(<ShellProvider queryClient={queryClient}><RouterProvider router={router} /></ShellProvider>)
}

const LABEL = '1a000000-0000-4000-8000-000000000001'
const agingDefinition = {
  id: 'stock-aging', ownerModule: 'inventory', canExport: true,
  parameters: [
    { id: 'asOf', kind: 'date', required: true, choices: [], minimum: null, maximum: null },
  ],
  columns: [{ id: 'labelCode', kind: 'text' }, { id: 'labelId', kind: 'identifier' }, { id: 'physicalKg', kind: 'number' }, { id: 'bucket', kind: 'text' }],
}
const catalog = (reports: unknown[], canBuildAuditorPackage = false) => ({ companyId: COMPANY_A, reports, canBuildAuditorPackage })
const table = {
  companyId: COMPANY_A, reportId: 'stock-aging', parameters: { asOf: '2026-11-22' },
  columns: ['labelCode', 'labelId', 'physicalKg', 'bucket'], rows: [['SENTETIK-ETK-1', LABEL, '1250.5', '0-30']], page: 1, pageSize: 50, hasMore: false,
  summary: [{ id: 'bucketKg:0-30', value: '1250.5' }, { id: 'pageTotalKg', value: '1250.5' }], sourceStatuses: [], generatedAtUtc: '2026-11-22T09:00:00Z',
}
const noViews = { companyId: COMPANY_A, reportId: 'stock-aging', items: [] }

it.each(['report', 'auditor'] as const)('does not save a late %s blob after its authorized screen has left', async (kind) => {
  const createObjectURL = vi.fn(() => 'blob:departed-report')
  vi.stubGlobal('URL', Object.assign(URL, { createObjectURL, revokeObjectURL: vi.fn() }))
  let releaseBlob!: (value: Blob) => void
  const pendingBlob = new Promise<Blob>(resolve => { releaseBlob = resolve })
  const readBlob = vi.fn(() => pendingBlob)
  installFetch({ capabilities: [], respond: (url) => {
    if (url.endsWith('/reporting/reports')) return json(catalog([agingDefinition], true))
    if (url.includes('/reporting/saved-views?')) return json(noViews)
    if (url.includes('/reporting/reports/stock-aging?')) return json(table)
    if (url.includes('/exports') || url.endsWith(AUDITOR_PACKAGE_PATH)) {
      const response = new Response('SENTETIK', { status: 200, headers: {
        'Content-Type': kind === 'report' ? 'text/csv' : 'application/zip' } })
      response.blob = readBlob
      return response
    }
    return undefined
  } })
  mount(kind === 'report' ? '/raporlar/stock-aging' : '/raporlar/denetci-paketi')
  const user = userEvent.setup()
  if (kind === 'report') {
    await user.type(await screen.findByLabelText(/Ölçüm tarihi/), '2026-11-22')
    await user.click(screen.getByRole('button', { name: T.run }))
    await screen.findByText('SENTETIK-ETK-1')
    await user.click(screen.getByRole('button', { name: T.exportCsv }))
  } else {
    await user.type(await screen.findByLabelText(T.auditorFrom), '2026-11-01')
    await user.type(screen.getByLabelText(T.auditorTo), '2026-11-22')
    await user.click(screen.getByRole('button', { name: T.auditorBuild }))
  }
  await waitFor(() => expect(readBlob).toHaveBeenCalledOnce())
  cleanup()
  await act(async () => { releaseBlob(new Blob(['SENTETIK'])); await pendingBlob })
  expect(createObjectURL).not.toHaveBeenCalled()
})
const problem = (status: number, code: string) => new Response(JSON.stringify({ status, code }), { status, headers: { 'Content-Type': 'application/problem+json' } })

describe('report centre', () => {
  it('lists only the reports the server returns for the active company and the auditor package when allowed', async () => {
    const calls = installFetch({ capabilities: [], respond: (url) => url.endsWith('/reporting/reports') ? json(catalog([agingDefinition], true)) : undefined })
    mount('/raporlar')
    expect(await screen.findByRole('link', { name: T.reports['stock-aging'] })).toBeTruthy()
    expect(screen.getByRole('link', { name: T.auditorOpen })).toBeTruthy()
    expect(screen.queryByRole('link', { name: T.reports.otif })).toBeNull()
    expect(calls.filter((call) => call.url.includes('/reporting/')).every((call) => call.headers['X-Company-Id'] === COMPANY_A)).toBe(true)
  })

  it('shows the empty state when nothing may be opened', async () => {
    installFetch({ capabilities: [], respond: (url) => url.endsWith('/reporting/reports') ? json(catalog([])) : undefined })
    mount('/raporlar')
    expect(await screen.findByText(T.noReports)).toBeTruthy()
  })

  it('answers a report the actor may not open like an unknown page and reads no rows', async () => {
    const calls = installFetch({ capabilities: [], respond: (url) => url.endsWith('/reporting/reports') ? json(catalog([agingDefinition])) : undefined })
    mount('/raporlar/intercompany')
    await waitFor(() => expect(calls.some((call) => call.url.endsWith('/reporting/reports'))).toBe(true))
    await waitFor(() => expect(screen.queryByRole('heading', { level: 1 })).toBeNull())
    expect(calls.some((call) => call.url.includes('/reporting/reports/intercompany'))).toBe(false)
  })

  it('runs the report with the typed parameters, renders server numbers and page-only summary, and exports through the server', async () => {
    const createObjectURL = vi.fn((_blob: Blob) => 'blob:report')
    const revokeObjectURL = vi.fn()
    vi.stubGlobal('URL', Object.assign(URL, { createObjectURL, revokeObjectURL }))
    const calls = installFetch({ capabilities: [], respond: (url, init) => {
      if (url.endsWith('/reporting/reports')) return json(catalog([agingDefinition]))
      if (url.includes('/reporting/saved-views?')) return json(noViews)
      if (url.includes('/reporting/reports/stock-aging/exports') && init?.method === 'POST') {
        return new Response('Etiket\r\n', { status: 200, headers: { 'Content-Type': 'text/csv; charset=utf-8', 'Content-Disposition': "attachment; filename=stock-aging.csv" } })
      }
      if (url.includes('/reporting/reports/stock-aging?')) return json(table)
      return undefined
    } })
    mount('/raporlar/stock-aging')
    const user = userEvent.setup()
    await screen.findByRole('heading', { level: 1, name: T.reports['stock-aging'] })
    await user.type(screen.getByLabelText(/Ölçüm tarihi/), '2026-11-22')
    await user.click(screen.getByRole('button', { name: T.run }))
    expect(await screen.findByText('SENTETIK-ETK-1')).toBeTruthy()
    expect(screen.getByText(T.pageOnly)).toBeTruthy()
    expect(screen.getByText(`${T.bucketPrefix}0-30`)).toBeTruthy()
    const run = calls.find((call) => call.url.includes('/reporting/reports/stock-aging?'))!
    expect(run.url).toContain('asOf=2026-11-22')
    await user.click(screen.getByRole('button', { name: T.exportCsv }))
    expect(await screen.findByText(T.exported)).toBeTruthy()
    const exported = calls.find((call) => call.url.includes('/exports'))!
    expect(exported.body).toEqual({ format: 'csv', parameters: { asOf: '2026-11-22' }, page: 1, pageSize: 50,
      columns: ['labelCode', 'labelId', 'physicalKg', 'bucket'] })
    expect(createObjectURL).toHaveBeenCalledOnce()
  })

  it('names the base-unit stock positions the server left out of the kilogram aging (YOL-D45) instead of hiding them', async () => {
    installFetch({ capabilities: [], respond: (url) => {
      if (url.endsWith('/reporting/reports')) return json(catalog([agingDefinition]))
      if (url.includes('/reporting/saved-views?')) return json(noViews)
      if (url.includes('/reporting/reports/stock-aging?')) return json({ ...table, sourceStatuses: [{ id: 'baseUnitPositionsNotAged', value: '2' }] })
      return undefined
    } })
    mount('/raporlar/stock-aging')
    const user = userEvent.setup()
    await screen.findByRole('heading', { level: 1, name: T.reports['stock-aging'] })
    await user.type(screen.getByLabelText(/Ölçüm tarihi/), '2026-11-22')
    await user.click(screen.getByRole('button', { name: T.run }))
    expect(await screen.findByText('SENTETIK-ETK-1')).toBeTruthy()
    expect(screen.getByRole('heading', { level: 2, name: T.sourceStatus })).toBeTruthy()
    const term = screen.getByText(T.summaryLabels.baseUnitPositionsNotAged)
    expect(term.tagName).toBe('DT')
    expect(term.nextElementSibling?.textContent).toBe('2')
  })

  it('names a not-connected source instead of showing an empty report', async () => {
    installFetch({ capabilities: [], respond: (url) => {
      if (url.endsWith('/reporting/reports')) return json(catalog([{ ...agingDefinition, id: 'otif', parameters: [] }]))
      if (url.includes('/reporting/saved-views?')) return json({ ...noViews, reportId: 'otif' })
      if (url.includes('/reporting/reports/otif?')) return problem(503, 'reporting_source_not_connected')
      return undefined
    } })
    mount('/raporlar/otif')
    await userEvent.setup().click(await screen.findByRole('button', { name: T.run }))
    expect(await screen.findByRole('alert')).toHaveProperty('textContent', T.problems.reporting_source_not_connected)
    expect(screen.queryByRole('table')).toBeNull()
  })

  it('KLN-D126: shows every customer return read-only with the Sales state text and the server amount, and offers no new return', async () => {
    const RETURN_ID = '7e000000-0000-4000-8000-000000000001'
    const PARTY = '9a000000-0000-4000-8000-000000000001'
    const CURRENCY = '9c000000-0000-4000-8000-000000000001'
    const returnsDefinition = {
      id: 'customer-returns', ownerModule: 'sales', canExport: true,
      parameters: [
        { id: 'from', kind: 'date', required: true, choices: [], minimum: null, maximum: null },
        { id: 'to', kind: 'date', required: true, choices: [], minimum: null, maximum: null },
      ],
      columns: [
        { id: 'customerDocumentNo', kind: 'text' }, { id: 'customerDocumentDate', kind: 'date' }, { id: 'originalDocumentNo', kind: 'text' },
        { id: 'partyId', kind: 'identifier' }, { id: 'state', kind: 'text' }, { id: 'currencyId', kind: 'identifier' },
        { id: 'lineTotalAmount', kind: 'number' }, { id: 'isShipmentLinked', kind: 'flag' }, { id: 'needsReview', kind: 'flag' },
        { id: 'lineCount', kind: 'number' }, { id: 'createdAt', kind: 'instant' }, { id: 'customerReturnId', kind: 'identifier' },
      ],
    }
    const returnsTable = {
      companyId: COMPANY_A, reportId: 'customer-returns', parameters: { from: '2026-11-01', to: '2026-11-30' },
      columns: returnsDefinition.columns.map((column) => column.id),
      rows: [['SENTETIK-MIF-1', '2026-11-07', 'SENTETIK-FTR-1', PARTY, 'PendingApproval', CURRENCY, '240.00', 'true', 'false', '1',
        '2026-11-07T08:00:00Z', RETURN_ID]],
      page: 1, pageSize: 50, hasMore: false, summary: [{ id: 'pageRows', value: '1' }], sourceStatuses: [], generatedAtUtc: '2026-11-22T09:00:00Z',
    }
    const calls = installFetch({ capabilities: [], respond: (url) => {
      if (url.endsWith('/reporting/reports')) return json(catalog([returnsDefinition]))
      if (url.includes('/reporting/saved-views?')) return json({ ...noViews, reportId: 'customer-returns' })
      if (url.includes('/reporting/reports/customer-returns?')) return json(returnsTable)
      return undefined
    } })
    mount('/raporlar')
    expect(await screen.findByRole('link', { name: 'Müşteri iadeleri' })).toBeTruthy()
    expect(screen.getByText(T.descriptions['customer-returns'])).toBeTruthy()
    cleanup()

    mount('/raporlar/customer-returns')
    const user = userEvent.setup()
    await screen.findByRole('heading', { level: 1, name: 'Müşteri iadeleri' })
    expect(screen.getByText(T.descriptions['customer-returns'])).toBeTruthy()
    await user.type(screen.getByLabelText(/Başlangıç/), '2026-11-01')
    await user.type(screen.getByLabelText(/Bitiş/), '2026-11-30')
    await user.click(screen.getByRole('button', { name: T.run }))
    expect(await screen.findByText('SENTETIK-MIF-1')).toBeTruthy()
    expect(screen.getByText('Onay bekliyor')).toBeTruthy()
    expect(screen.getByText('240.00')).toBeTruthy()
    expect(screen.getByRole('columnheader', { name: T.columnLabels.customerDocumentNo })).toBeTruthy()
    // The return id never leaves a selection (the server appends it too).
    expect(screen.getByRole('checkbox', { name: T.columnLabels.customerReturnId })).toHaveProperty('disabled', true)
    // Read-only: nothing on the screen starts a return and nothing is written but the read.
    expect(screen.queryByRole('link', { name: /Yeni/ })).toBeNull()
    expect(calls.filter((call) => call.method === 'POST')).toHaveLength(0)
    const run = calls.find((call) => call.url.includes('/reporting/reports/customer-returns?'))!
    expect(run.url).toContain('from=2026-11-01')
    expect(run.url).toContain('to=2026-11-30')
  })

  it('YOL-D143: lists every party account per currency read-only with server totals, side texts, an empty TL figure and a marked account', async () => {
    const ACCOUNT_A = '55000000-0000-4000-8000-000000000101'
    const ACCOUNT_B = '55000000-0000-4000-8000-000000000102'
    const ACCOUNT_C = '55000000-0000-4000-8000-000000000103'
    const PARTY_A = '53000000-0000-4000-8000-000000000101'
    const PARTY_B = '53000000-0000-4000-8000-000000000102'
    const PARTY_C = '53000000-0000-4000-8000-000000000103'
    const TRY = '9e60dcf0-f4bd-5bca-b464-f9a2db98e31a'
    const USD = '9c000000-0000-4000-8000-000000000102'
    const balancesDefinition = {
      id: 'party-balances', ownerModule: 'finance', canExport: true, parameters: [],
      columns: [
        { id: 'partyCode', kind: 'text' }, { id: 'partyName', kind: 'text' }, { id: 'companyAccountId', kind: 'identifier' },
        { id: 'partyId', kind: 'identifier' }, { id: 'currencyId', kind: 'identifier' }, { id: 'debitTotal', kind: 'number' },
        { id: 'creditTotal', kind: 'number' }, { id: 'balance', kind: 'number' }, { id: 'balanceSide', kind: 'text' },
        { id: 'tryEquivalent', kind: 'number' }, { id: 'tryEquivalentSide', kind: 'text' }, { id: 'tryEquivalentState', kind: 'text' },
        { id: 'tryRateDay', kind: 'date' }, { id: 'calculation', kind: 'text' },
      ],
    }
    const balancesTable = {
      companyId: COMPANY_A, reportId: 'party-balances', parameters: {}, columns: balancesDefinition.columns.map((column) => column.id),
      rows: [
        ['CAR-000001', 'SENTETIK Cari A', ACCOUNT_A, PARTY_A, TRY, '250.50', '1000', '749.50', 'Credit', '749.50', 'Credit', 'Calculated', '2026-12-19', 'Calculated'],
        ['CAR-000001', 'SENTETIK Cari A', ACCOUNT_A, PARTY_A, USD, '100.005', '40', '60.005', 'Debit', null, null, 'Unavailable', '2026-12-19', 'Calculated'],
        ['CAR-000002', 'SENTETIK Cari B', ACCOUNT_B, PARTY_B, null, '0', '0', '0', 'Zero', '0.00', 'Zero', 'Calculated', '2026-12-19', 'Calculated'],
        ['CAR-000003', 'SENTETIK Cari C', ACCOUNT_C, PARTY_C, null, null, null, null, null, null, null, null, null, 'TooManyFacts'],
      ],
      page: 1, pageSize: 50, hasMore: false,
      summary: [{ id: 'accounts', value: '3' }, { id: 'accountsNotCalculated', value: '1' }, { id: 'pageRows', value: '4' }],
      sourceStatuses: [], generatedAtUtc: '2026-12-19T09:00:00Z',
    }
    const calls = installFetch({ capabilities: [], respond: (url) => {
      if (url.endsWith('/reporting/reports')) return json(catalog([balancesDefinition]))
      if (url.includes('/reporting/saved-views?')) return json({ ...noViews, reportId: 'party-balances' })
      if (url.includes('/reporting/reports/party-balances?')) return json(balancesTable)
      return undefined
    } })
    mount('/raporlar')
    expect(await screen.findByRole('link', { name: 'Cari bakiye listesi' })).toBeTruthy()
    expect(screen.getByText(T.descriptions['party-balances'])).toBeTruthy()
    cleanup()

    mount('/raporlar/party-balances')
    const user = userEvent.setup()
    await screen.findByRole('heading', { level: 1, name: 'Cari bakiye listesi' })
    await user.click(screen.getByRole('button', { name: T.run }))
    expect(await screen.findByText('100.005')).toBeTruthy()
    // Server texts as sent; each currency its own row; no sum across currencies on the screen.
    expect(screen.getAllByRole('row')).toHaveLength(5)
    expect(screen.getAllByText('749.50')).toHaveLength(2)
    expect(screen.getAllByText('Alacak').length).toBeGreaterThanOrEqual(2)
    expect(screen.getByText('Borç')).toBeTruthy()
    expect(screen.getAllByText('Sıfır').length).toBeGreaterThanOrEqual(2)
    expect(screen.getByText(T.cellValueLabels['party-balances'].tryEquivalentState.Unavailable)).toBeTruthy()
    expect(screen.getByText(T.cellValueLabels['party-balances'].calculation.TooManyFacts)).toBeTruthy()
    // An empty cell of this report is empty by design (no currency, no TL figure), never "bilinmiyor".
    expect(screen.queryByText(T.unknownCell)).toBeNull()
    expect(screen.getAllByText(T.emptyCellLabels['party-balances']).length).toBeGreaterThan(0)
    expect(screen.getByRole('columnheader', { name: T.columnLabels.debitTotal })).toBeTruthy()
    expect(screen.getByRole('columnheader', { name: T.columnLabels.tryEquivalent })).toBeTruthy()
    expect(screen.getByText(T.summaryLabels.accountsNotCalculated)).toBeTruthy()
    // Account and currency never leave a selection (the server appends them too).
    expect(screen.getByRole('checkbox', { name: T.columnLabels.companyAccountId })).toHaveProperty('disabled', true)
    expect(screen.getByRole('checkbox', { name: T.columnLabels.currencyId })).toHaveProperty('disabled', true)
    expect(calls.filter((call) => call.method === 'POST')).toHaveLength(0)
  })

  it('YOL-D143: names a company over the account bound instead of showing a cut list', async () => {
    installFetch({ capabilities: [], respond: (url) => {
      if (url.endsWith('/reporting/reports')) return json(catalog([{ ...agingDefinition, id: 'party-balances', ownerModule: 'finance', parameters: [] }]))
      if (url.includes('/reporting/saved-views?')) return json({ ...noViews, reportId: 'party-balances' })
      if (url.includes('/reporting/reports/party-balances')) return problem(503, 'reporting_source_too_many_accounts')
      return undefined
    } })
    mount('/raporlar/party-balances')
    await userEvent.setup().click(await screen.findByRole('button', { name: T.run }))
    expect(await screen.findByRole('alert')).toHaveProperty('textContent', T.problems.reporting_source_too_many_accounts)
    expect(screen.queryByRole('table')).toBeNull()
  })

  it('YOL-D144: shows the ready stock with the server cards in kg, pieces and per base unit, highlighted allocated rows and a named link to each order', async () => {
    const LABEL_A = '56000000-0000-4000-8000-000000000101'
    const LABEL_B = '56000000-0000-4000-8000-000000000102'
    const PRODUCT = '56000000-0000-4000-8000-000000000201'
    const LOCATION = '56000000-0000-4000-8000-000000000301'
    const ORDER = '56000000-0000-4000-8000-000000000501'
    const LINE = '56000000-0000-4000-8000-000000000601'
    const ALLOCATION = '56000000-0000-4000-8000-000000000401'
    const LABEL_M = '56000000-0000-4000-8000-000000000103'
    const LABEL_P = '56000000-0000-4000-8000-000000000104'
    const ORDER_M = '56000000-0000-4000-8000-000000000502'
    const ALLOCATION_M = '56000000-0000-4000-8000-000000000402'
    const ids = ['rowKind', 'labelCode', 'labelId', 'productId', 'locationId', 'allocated', 'physicalKg', 'allocatedKg', 'availableKg', 'blockedKg',
      'pieceState', 'physicalPieces', 'allocatedPieces', 'availablePieces', 'blockedPieces', 'unitCode', 'physicalQuantity', 'allocatedQuantity',
      'availableQuantity', 'blockedQuantity', 'demandKind', 'salesOrderId', 'salesOrderLineId', 'allocationId',
      'ownership', 'ownerKind', 'ownerId', 'ownerCode', 'ownerName', 'availableState']
    const kinds: Record<string, string> = { labelId: 'identifier', productId: 'identifier', locationId: 'identifier', allocated: 'flag',
      salesOrderId: 'identifier', salesOrderLineId: 'identifier', allocationId: 'identifier', rowKind: 'text', labelCode: 'text', pieceState: 'text',
      demandKind: 'text', unitCode: 'text', ownership: 'text', ownerKind: 'text', ownerId: 'identifier', ownerCode: 'text', ownerName: 'text', availableState: 'text' }
    const none5 = [null, null, null, null, null]
    // AG-038: every row carries its owner; the customer's (emanet) goods are a third-party row of their own.
    const own = ['Own', 'Company', COMPANY_A, null, null, null]
    const LABEL_C = '56000000-0000-4000-8000-000000000105'
    const CUSTOMER = '56000000-0000-4000-8000-000000000801'
    const readyDefinition = { id: 'ready-stock', ownerModule: 'inventory', canExport: true, parameters: [],
      columns: ids.map((id) => ({ id, kind: kinds[id] ?? 'number' })) }
    const readyTable = {
      companyId: COMPANY_A, reportId: 'ready-stock', parameters: {}, columns: ids,
      rows: [
        ['Label', 'SENTETIK-RS-001', LABEL_A, PRODUCT, LOCATION, 'false', '7', '0', '7', '0', 'NotTracked', null, null, null, null, ...none5, null, null, null, null, ...own],
        ['Label', 'SENTETIK-RS-002', LABEL_B, PRODUCT, LOCATION, 'true', '12.125', '4.5', '5.625', '2', 'Tracked', '10', '3', '5', '2', ...none5, null, null, null, null, ...own],
        ['Allocation', 'SENTETIK-RS-002', LABEL_B, PRODUCT, LOCATION, 'true', null, '4.5', null, null, null, null, '3', null, null, ...none5, 'sales.order-line', ORDER, LINE, ALLOCATION, ...own],
        ['BaseUnitLabel', 'SENTETIK-RS-002M', LABEL_M, PRODUCT, LOCATION, 'true', null, null, null, null, null, null, null, null, null, 'm', '15', '4', '8.5', '2.5', null, null, null, null, ...own],
        ['Allocation', 'SENTETIK-RS-002M', LABEL_M, PRODUCT, LOCATION, 'true', null, null, null, null, null, null, null, null, null, 'm', null, '4', null, null, 'sales.order-line', ORDER_M, LINE, ALLOCATION_M, ...own],
        ['BaseUnitLabel', 'SENTETIK-RS-004', LABEL_P, PRODUCT, LOCATION, 'false', null, null, null, null, null, null, null, null, null, 'adet', '10', '0', '10', '0', null, null, null, null, ...own],
        // URT-D22: a broken 50 kg sales allocation on the customer's goods — listed, its free quantity not calculable (empty, not 0).
        ['Label', 'SENTETIK-RS-CUS', LABEL_C, PRODUCT, LOCATION, 'true', '400', '50', null, '0', 'NotTracked', null, null, null, null, ...none5, null, null, null, null,
          'ThirdParty', 'Counterparty', CUSTOMER, 'SYN-C-001', 'SENTETIK Müşteri A.Ş.', 'SalesAllocationOnThirdParty'],
      ],
      page: 1, pageSize: 50, hasMore: false,
      summary: [
        { id: 'readyPhysicalKg', value: '19.125' }, { id: 'readyAllocatedKg', value: '4.5' }, { id: 'readyAvailableKg', value: '12.625' },
        { id: 'readyBlockedKg', value: '2' }, { id: 'readyPhysicalPieces', value: '10' }, { id: 'readyAllocatedPieces', value: '3' },
        { id: 'readyAvailablePieces', value: '5' }, { id: 'readyBlockedPieces', value: '2' },
        { id: 'readyPhysicalBase:adet', value: '10' }, { id: 'readyAllocatedBase:adet', value: '0' }, { id: 'readyAvailableBase:adet', value: '10' },
        { id: 'readyBlockedBase:adet', value: '0' }, { id: 'readyPhysicalBase:m', value: '15' }, { id: 'readyAllocatedBase:m', value: '4' },
        { id: 'readyAvailableBase:m', value: '8.5' }, { id: 'readyBlockedBase:m', value: '2.5' },
        { id: 'readyThirdPartyPhysicalKg', value: '400' }, { id: 'readyThirdPartyAllocatedKg', value: '50' },
        { id: 'readyThirdPartyBlockedKg', value: '0' }, { id: 'readyThirdPartyAvailableIncomplete', value: '1' },
        { id: 'labels', value: '5' }, { id: 'thirdPartyLabels', value: '1' },
        { id: 'allocatedLabels', value: '2' }, { id: 'pieceTrackedLabels', value: '1' }, { id: 'pieceIncompleteLabels', value: '0' },
        { id: 'baseUnitLabels', value: '2' }, { id: 'pageRows', value: '7' },
      ],
      sourceStatuses: [], generatedAtUtc: '2026-12-19T09:00:00Z',
    }
    const calls = installFetch({ capabilities: [], respond: (url) => {
      if (url.endsWith('/reporting/reports')) return json(catalog([readyDefinition]))
      if (url.includes('/reporting/saved-views?')) return json({ ...noViews, reportId: 'ready-stock' })
      if (url.includes('/reporting/reports/ready-stock?')) return json(readyTable)
      return undefined
    } })
    mount('/raporlar/ready-stock')
    const user = userEvent.setup()
    await screen.findByRole('heading', { level: 1, name: 'Hazır stok' })
    expect(screen.getByText(T.descriptions['ready-stock'])).toBeTruthy()
    // The description says what is listed: kilogram labels and base-unit labels in their own units, never converted.
    expect(T.descriptions['ready-stock']).toContain('kendi birimleriyle')
    expect(T.descriptions['ready-stock']).toContain('çevrilmez')
    // AG-038: the description says the own cards are the company's own goods and customer / fason / emanet goods stay apart.
    expect(T.descriptions['ready-stock']).toContain('yalnız şirketin kendi malını')
    expect(T.descriptions['ready-stock']).toContain('kendi stoğumuza eklenmez')
    await user.click(screen.getByRole('button', { name: T.run }))
    await screen.findByText('SENTETIK-RS-001')

    // The four cards in kg, then in pieces, then per base unit (the unit the server names): the server's values, in card order,
    // as a list of cards (not recomputed, units never added together).
    const cards = screen.getByRole('list', { name: T.summaryCardTitles['ready-stock'] }).querySelectorAll('li')
    expect([...cards].map((card) => card.textContent)).toEqual([
      'Fiziksel (kg) 19.125', 'Tahsisli (kg) 4.5', 'Kullanılabilir (kg) 12.625', 'Bloklu (kg) 2',
      'Fiziksel (adet) 10', 'Tahsisli (adet) 3', 'Kullanılabilir (adet) 5', 'Bloklu (adet) 2',
      'Fiziksel (adet, temel birimli) 10', 'Tahsisli (adet, temel birimli) 0', 'Kullanılabilir (adet, temel birimli) 10', 'Bloklu (adet, temel birimli) 0',
      'Fiziksel (m, temel birimli) 15', 'Tahsisli (m, temel birimli) 4', 'Kullanılabilir (m, temel birimli) 8.5', 'Bloklu (m, temel birimli) 2.5',
    ])
    // AG-038: the customer's 400 kg is a separate, titled card group — never in "our stock" and never added to it (no 1,400 anywhere).
    expect(screen.getByRole('heading', { level: 3, name: T.summaryCardTitles['ready-stock'] })).toBeTruthy()
    const group = T.summaryCardGroups['ready-stock'][0]
    expect(screen.getByRole('heading', { level: 3, name: group.title })).toBeTruthy()
    expect([...screen.getByRole('list', { name: group.title }).querySelectorAll('li')].map((card) => card.textContent)).toEqual([
      'Fiziksel (kg) 400', 'Tahsisli (kg) 50', 'Bloklu (kg) 0', `${T.summaryLabels.readyThirdPartyAvailableIncomplete} 1`,
    ])
    // URT-D22: the third-party free total is withheld and said to be incomplete; the own free total is untouched.
    expect(T.summaryLabels.readyThirdPartyAvailableIncomplete).toContain('eksik')
    expect(screen.queryByText('1400')).toBeNull()
    expect(screen.queryByText(T.summaryLabels.readyThirdPartyPhysicalKg, { selector: 'dt' })).toBeNull()
    expect(screen.getByText(T.summaryLabels.thirdPartyLabels)).toBeTruthy()
    // The cards are the whole report's: the page-only note is replaced; the other counts stay a list.
    expect(screen.getByText(T.summaryScope['ready-stock'])).toBeTruthy()
    expect(screen.queryByText(T.pageOnly)).toBeNull()
    expect(screen.getByText(T.summaryLabels.pieceIncompleteLabels)).toBeTruthy()
    expect(T.summaryScope['ready-stock']).toContain('Sayfadaki satır hariç')
    expect(screen.getByText(T.summaryLabels.baseUnitLabels)).toBeTruthy()
    expect(screen.queryByText(T.sourceStatus)).toBeNull()

    // Allocated rows are highlighted and say so in text; a free row is not.
    const rows = screen.getAllByRole('row').slice(1)
    expect(rows.map((row) => row.getAttribute('data-highlighted'))).toEqual([null, 'true', 'true', 'true', 'true', null, 'true'])
    // AG-038: every row shows its owner; the customer's row names the customer as Counterparty presents it.
    expect(screen.getAllByText(T.cellValueLabels['ready-stock'].ownership.Own)).toHaveLength(6)
    expect(rows[6].textContent).toContain(T.cellValueLabels['ready-stock'].ownership.ThirdParty)
    expect(rows[6].textContent).toContain(T.cellValueLabels['ready-stock'].ownerKind.Counterparty)
    expect(rows[6].textContent).toContain('SENTETIK Müşteri A.Ş.')
    // The broken row carries its reason; its free cell is empty, never 0.
    expect(rows[6].textContent).toContain('Hesaplanamadı: müşteri malına satış tahsisi var')
    expect([...rows[6].querySelectorAll('td')].map((cell) => cell.textContent)[8]).toBe(T.emptyCellLabels['ready-stock'])
    expect(screen.getAllByText(T.rowHighlights['ready-stock'].text, { selector: 'strong' })).toHaveLength(5)
    expect(rows[0].textContent).toContain(T.flagFalse)
    // Each allocation row links to its sales order, on the allocation tab with the label searched; each link's accessible name
    // carries its label code, so the links are told apart.
    const link = screen.getByRole('link', { name: T.cellLinkName(T.cellLinks['ready-stock'].salesOrderId, 'SENTETIK-RS-002') })
    expect(link.getAttribute('href')).toBe(`/satis/siparisler/${ORDER}?sekme=tahsis&etiket=SENTETIK-RS-002`)
    const metreLink = screen.getByRole('link', { name: `${T.cellLinks['ready-stock'].salesOrderId} — SENTETIK-RS-002M` })
    expect(metreLink.getAttribute('href')).toBe(`/satis/siparisler/${ORDER_M}?sekme=tahsis&etiket=SENTETIK-RS-002M`)
    expect(screen.getAllByRole('link').filter((item) => item.textContent === T.cellLinks['ready-stock'].salesOrderId)).toHaveLength(2)
    // A base-unit label shows its own unit and quantities; its kilogram cells stay empty (never converted).
    expect(rows[3].textContent).toContain(T.cellValueLabels['ready-stock'].rowKind.BaseUnitLabel)
    expect([...rows[3].querySelectorAll('td')].map((cell) => cell.textContent).slice(15, 20)).toEqual(['m', '15', '4', '8.5', '2.5'])
    expect([...rows[3].querySelectorAll('td')].map((cell) => cell.textContent).slice(6, 10)).toEqual(['—', '—', '—', '—'])
    expect(screen.getAllByText(T.cellValueLabels['ready-stock'].rowKind.Allocation)).toHaveLength(2)
    expect(screen.getAllByText(T.cellValueLabels['ready-stock'].demandKind['sales.order-line'])).toHaveLength(2)
    expect(screen.getAllByText(T.cellValueLabels['ready-stock'].pieceState.NotTracked)).toHaveLength(2)
    // Empty by design (no order on a label row, no pieces on a kg-only label), never "bilinmiyor".
    expect(screen.queryByText(T.unknownCell)).toBeNull()
    expect(screen.getAllByText(T.emptyCellLabels['ready-stock']).length).toBeGreaterThan(0)
    // The highlight flag is a required column: it cannot be hidden, so a highlighted row always shows its text.
    for (const id of ['rowKind', 'labelId', 'allocated', 'allocationId', 'ownership']) {
      expect(screen.getByRole('checkbox', { name: T.columnLabels[id] })).toHaveProperty('disabled', true)
    }
    expect(calls.filter((call) => call.method === 'POST')).toHaveLength(0)
  })

  it('YOL-D144: names a company over the label bound instead of showing a cut list', async () => {
    installFetch({ capabilities: [], respond: (url) => {
      if (url.endsWith('/reporting/reports')) return json(catalog([{ ...agingDefinition, id: 'ready-stock', parameters: [] }]))
      if (url.includes('/reporting/saved-views?')) return json({ ...noViews, reportId: 'ready-stock' })
      if (url.includes('/reporting/reports/ready-stock')) return problem(503, 'reporting_source_too_many_labels')
      return undefined
    } })
    mount('/raporlar/ready-stock')
    await userEvent.setup().click(await screen.findByRole('button', { name: T.run }))
    expect(await screen.findByRole('alert')).toHaveProperty('textContent', T.problems.reporting_source_too_many_labels)
    expect(screen.queryByRole('table')).toBeNull()
  })

  it('YOL-D143 / S17: the shipment report shows ordered, shipped, remaining and the allocated stock in its own units apart, links each order and names unmeasured lines', async () => {
    const ORDER_A = '57000000-0000-4000-8000-000000000501'
    const ORDER_B = '57000000-0000-4000-8000-000000000502'
    const PARTY = '57000000-0000-4000-8000-000000000101'
    const ACCOUNT = '57000000-0000-4000-8000-000000000201'
    const PRODUCT = '57000000-0000-4000-8000-000000000301'
    const ids = ['orderNumber', 'orderId', 'orderDate', 'requestedDeliveryDate', 'partyCode', 'partyName', 'partyId', 'companyAccountId', 'lineNumber',
      'salesOrderLineId', 'productCode', 'productName', 'productId', 'unitCode', 'orderedQuantity', 'shippedQuantity', 'remainingQuantity', 'readyQuantities',
      'readyAllocationCount', 'readyState', 'awaitingAcceptanceQuantity', 'completedWithinTolerance', 'measureState']
    const kinds: Record<string, string> = { orderNumber: 'text', orderId: 'identifier', orderDate: 'date', requestedDeliveryDate: 'date', partyCode: 'text',
      partyName: 'text', partyId: 'identifier', companyAccountId: 'identifier', salesOrderLineId: 'identifier', productCode: 'text', productName: 'text',
      productId: 'identifier', unitCode: 'text', readyQuantities: 'text', readyState: 'text', completedWithinTolerance: 'flag', measureState: 'text' }
    const definition = { id: 'shipments', ownerModule: 'sales', canExport: true, parameters: [], columns: ids.map((id) => ({ id, kind: kinds[id] ?? 'number' })) }
    const shipmentTable = {
      companyId: COMPANY_A, reportId: 'shipments', parameters: {}, columns: ids,
      rows: [
        ['SENTETIK-SS-1', ORDER_A, '2026-12-01', '2026-12-10', 'CAR-SYN', 'SENTETIK Cari A.Ş.', PARTY, ACCOUNT, '1', '57000000-0000-4000-8000-000000000601',
          'SYN-PRD', 'SENTETIK profil', PRODUCT, 'adet', '40', '10', '30', '125.5 kg · 12 adet', '3', 'Allocated', '0', 'false', 'Measured'],
        ['SENTETIK-SS-2', ORDER_B, null, null, 'CAR-SYN', 'SENTETIK Cari A.Ş.', PARTY, ACCOUNT, '1', '57000000-0000-4000-8000-000000000602',
          'SYN-PRD', 'SENTETIK profil', PRODUCT, 'kg', null, null, null, null, null, 'Unreadable', null, 'false', 'TolerancePolicyUnavailable'],
      ],
      page: 1, pageSize: 50, hasMore: false,
      summary: [
        { id: 'shipmentOrders', value: '2' }, { id: 'shipmentLines', value: '2' }, { id: 'unmeasuredLines', value: '1' }, { id: 'readyLines', value: '1' },
        { id: 'readyKgTotal', value: '125.5' }, { id: 'readyUnreadableLines', value: '1' }, { id: 'pageRows', value: '2' },
      ],
      sourceStatuses: [], generatedAtUtc: '2026-12-19T09:00:00Z',
    }
    const calls = installFetch({ capabilities: [], respond: (url) => {
      if (url.endsWith('/reporting/reports')) return json(catalog([definition]))
      if (url.includes('/reporting/saved-views?')) return json({ ...noViews, reportId: 'shipments' })
      if (url.includes('/reporting/reports/shipments?')) return json(shipmentTable)
      return undefined
    } })
    mount('/raporlar/shipments')
    const user = userEvent.setup()
    await screen.findByRole('heading', { level: 1, name: 'Sevkiyat raporu' })
    expect(screen.getByText(T.descriptions.shipments)).toBeTruthy()
    await user.click(screen.getByRole('button', { name: T.run }))
    await screen.findByText('SENTETIK-SS-1')

    // Headers say what each figure is; S17: the allocated stock is one column in its
    // own units — the header names no unit, and the cell lists kg and adet apart exactly as the server (and the export) writes it.
    for (const id of ['orderedQuantity', 'shippedQuantity', 'remainingQuantity', 'readyQuantities', 'readyState']) {
      expect(screen.getByRole('columnheader', { name: T.columnLabels[id] })).toBeTruthy()
    }
    expect(T.columnLabels.readyQuantities).toBe('Hazır (tahsis)')
    expect(T.columnLabels.readyKg).toBeUndefined()
    const rows = screen.getAllByRole('row').slice(1)
    expect(rows[0].textContent).toContain('adet')
    expect(screen.getByText('125.5 kg · 12 adet')).toBeTruthy()
    expect(rows[0].textContent).toContain(T.cellValueLabels.shipments.readyState.Allocated)
    // An unmeasured line names its reason; its figures are an em dash, never 0 and never "bilinmiyor".
    expect(rows[1].textContent).toContain(T.cellValueLabels.shipments.measureState.TolerancePolicyUnavailable)
    expect(rows[1].textContent).toContain(T.cellValueLabels.shipments.readyState.Unreadable)
    expect(screen.queryByText(T.unknownCell)).toBeNull()
    expect(screen.getAllByText(T.emptyCellLabels.shipments).length).toBeGreaterThan(0)
    // Each line links to its sales order; the order screen measures its own read.
    const links = screen.getAllByRole('link', { name: T.cellLinks.shipments.orderId })
    expect(links.map((link) => link.getAttribute('href'))).toEqual([`/satis/siparisler/${ORDER_A}`, `/satis/siparisler/${ORDER_B}`])
    // The summary is the whole report's (quantities of different units are not added).
    expect(screen.getByText(T.summaryScope.shipments)).toBeTruthy()
    expect(screen.queryByText(T.pageOnly)).toBeNull()
    expect(screen.getByText(T.summaryLabels.readyKgTotal)).toBeTruthy()
    expect(screen.getByText(T.summaryLabels.readyUnreadableLines)).toBeTruthy()
    for (const id of ['orderId', 'salesOrderLineId']) {
      expect(screen.getByRole('checkbox', { name: T.columnLabels[id] })).toHaveProperty('disabled', true)
    }
    expect(calls.filter((call) => call.method === 'POST')).toHaveLength(0)
  })

  it('YOL-D143: names a company over the shipment line bound instead of showing a cut list', async () => {
    installFetch({ capabilities: [], respond: (url) => {
      if (url.endsWith('/reporting/reports')) return json(catalog([{ ...agingDefinition, id: 'shipments', parameters: [] }]))
      if (url.includes('/reporting/saved-views?')) return json({ ...noViews, reportId: 'shipments' })
      if (url.includes('/reporting/reports/shipments')) return problem(503, 'reporting_source_too_many_lines')
      return undefined
    } })
    mount('/raporlar/shipments')
    await userEvent.setup().click(await screen.findByRole('button', { name: T.run }))
    expect(await screen.findByRole('alert')).toHaveProperty('textContent', T.problems.reporting_source_too_many_lines)
    expect(screen.queryByRole('table')).toBeNull()
  })

  it('YOL-D143: the dispatch matrix asks for a period and shows KG, Adet and Metre apart with returns, nets and the server difference, never converted', async () => {
    const KG = 'c5ef643e-a6e8-51f3-89f2-8e68b00cb983'
    const PIECE = '5e0cbe45-61cc-541a-834a-366355de36e5'
    const METRE = '564b68b4-02a8-5e72-af2a-4f5cb9b91702'
    const ids = ['unitKind', 'unitCode', 'unitId', 'salesQuantity', 'customerReturnQuantity', 'salesNetQuantity', 'purchaseAcceptedQuantity',
      'purchaseCorrectedQuantity', 'supplierReturnQuantity', 'purchaseNetQuantity', 'differenceQuantity', 'salesLines', 'customerReturnLines',
      'purchaseReceiptLines', 'purchaseCorrectionLines', 'supplierReturnLines', 'salesRecordedKg', 'salesKgMissingLines', 'purchaseRecordedKg',
      'purchaseKgMissingLines']
    const kinds: Record<string, string> = { unitKind: 'text', unitCode: 'text', unitId: 'identifier' }
    const definition = {
      id: 'dispatch-difference', ownerModule: 'logistics', canExport: true,
      parameters: [
        { id: 'from', kind: 'date', required: true, choices: [], minimum: null, maximum: null },
        { id: 'to', kind: 'date', required: true, choices: [], minimum: null, maximum: null },
      ],
      columns: ids.map((id) => ({ id, kind: kinds[id] ?? 'number' })),
    }
    const matrix = {
      companyId: COMPANY_A, reportId: 'dispatch-difference', parameters: { from: '2026-12-01', to: '2026-12-31' }, columns: ids,
      rows: [
        ['Kilogram', 'kg', KG, '1250.5', '50.5', '1200', '1500', '100', '150', '1250', '50', '1', '1', '2', '1', '1', '1250.5', '0', '1500', '0'],
        ['Piece', 'adet', PIECE, '50', '4', '46', '30', '0', '5', '25', '-21', '2', '1', '1', '0', '1', '812.25', '1', '600', '0'],
        ['Metre', 'm', METRE, '0', '0', '0', '0', '0', '0', '0', '0', '0', '0', '0', '0', '0', '0', '0', '0', '0'],
        // decision: the supplier returns without a quantity in their line's unit — their recorded kg only, nothing else.
        ['UnmeasuredSupplierReturn', 'kg', KG, null, null, null, null, null, '12.5', null, null, null, null, null, null, '1', null, null, null, null],
      ],
      page: 1, pageSize: 50, hasMore: false,
      summary: [
        { id: 'salesNotes', value: '2' }, { id: 'salesLines', value: '3' }, { id: 'purchaseReceiptLines', value: '3' },
        { id: 'purchaseCorrectionLines', value: '1' }, { id: 'customerReturnLines', value: '2' }, { id: 'supplierReturnLines', value: '3' },
        { id: 'supplierReturnUnmeasuredLines', value: '1' }, { id: 'salesRecordedKgTotal', value: '2062.75' }, { id: 'salesKgMissingLines', value: '1' },
        { id: 'purchaseRecordedKgTotal', value: '2100' }, { id: 'purchaseKgMissingLines', value: '0' }, { id: 'pageRows', value: '4' },
      ],
      sourceStatuses: [], generatedAtUtc: '2026-12-19T09:00:00Z',
    }
    const calls = installFetch({ capabilities: [], respond: (url) => {
      if (url.endsWith('/reporting/reports')) return json(catalog([definition]))
      if (url.includes('/reporting/saved-views?')) return json({ ...noViews, reportId: 'dispatch-difference' })
      if (url.includes('/reporting/reports/dispatch-difference?')) return json(matrix)
      return undefined
    } })
    mount('/raporlar/dispatch-difference')
    const user = userEvent.setup()
    await screen.findByRole('heading', { level: 1, name: 'İrsaliye satış/alış/fark' })
    expect(screen.getByText(T.descriptions['dispatch-difference'])).toBeTruthy()
    // #1482 review: the note says subcontract (fason) deliveries are not counted as sales, and that unordered receipts are not read yet.
    expect(T.descriptions['dispatch-difference']).toContain('fason teslim irsaliyeleri (karşı tarafın kendi malı; satış değildir) bu rapora girmez')
    expect(T.descriptions['dispatch-difference']).toContain('Siparişsiz mal kabuller henüz bu rapora dahil değildir')
    await user.type(screen.getByLabelText(/Başlangıç/), '2026-12-01')
    await user.type(screen.getByLabelText(/Bitiş/), '2026-12-31')
    await user.click(screen.getByRole('button', { name: T.run }))
    await screen.findByText('-21')

    // One row per unit kind, named as the decision names them; the difference says its sign convention in its header.
    const rows = screen.getAllByRole('row').slice(1)
    expect(rows.map((row) => row.querySelector('td')?.textContent)).toEqual(['KG', 'Adet', 'Metre', 'Birim miktarı olmayan tedarikçiye iade (kg)'])
    // decision / 7875190992: returns have their own columns; the difference is between the netted totals.
    // The unmeasured returns' row shows its kg and count; its other cells are empty by design ("—"), never "bilinmiyor" or zero.
    expect(rows[3].textContent).toContain('12.5')
    expect(rows[3].textContent).toContain(T.emptyCellLabels['dispatch-difference'])
    expect(rows[3].textContent).not.toContain('-21')
    expect(screen.getByRole('columnheader', { name: 'Fark (Net alış − Net satış)' })).toBeTruthy()
    expect(screen.getByRole('columnheader', { name: 'Müşteri iadesi miktarı' })).toBeTruthy()
    expect(screen.getByRole('columnheader', { name: 'Tedarikçiye iade miktarı' })).toBeTruthy()
    expect(screen.getByRole('columnheader', { name: 'Net satış miktarı (iade düşülmüş)' })).toBeTruthy()
    expect(screen.getByRole('columnheader', { name: 'Net alış miktarı (iade düşülmüş)' })).toBeTruthy()
    expect(screen.getByRole('columnheader', { name: 'Mal kabul kayıtlı kg (brüt)' })).toBeTruthy()
    for (const id of ['salesQuantity', 'customerReturnQuantity', 'salesNetQuantity', 'purchaseAcceptedQuantity', 'purchaseCorrectedQuantity',
      'supplierReturnQuantity', 'purchaseNetQuantity', 'supplierReturnLines', 'salesRecordedKg']) {
      expect(screen.getByRole('columnheader', { name: T.columnLabels[id] })).toBeTruthy()
    }
    // The server's figures are shown as sent (a negative difference stays negative; nothing is recomputed or converted on the screen).
    expect(rows[1].textContent).toContain('-21')
    expect(rows[1].textContent).toContain('46')
    expect(rows[1].textContent).toContain('812.25')
    expect(screen.queryByText(T.unknownCell)).toBeNull()
    // The summary is the whole period's.
    expect(screen.getByText(T.summaryScope['dispatch-difference'])).toBeTruthy()
    expect(screen.queryByText(T.pageOnly)).toBeNull()
    expect(screen.getByText(T.summaryLabels.salesRecordedKgTotal)).toBeTruthy()
    expect(screen.getByText(T.summaryLabels.purchaseKgMissingLines)).toBeTruthy()
    expect(screen.getByText(T.summaryLabels.supplierReturnUnmeasuredLines)).toBeTruthy()
    expect(T.summaryLabels.purchaseRecordedKgTotal).toContain('brüt')
    // #1487 review: the return summaries count lines, as their sibling line summaries say.
    for (const id of ['customerReturnLines', 'supplierReturnLines', 'supplierReturnUnmeasuredLines']) {
      expect(T.summaryLabels[id]).toContain('satırı (dönem)')
    }
    // The description says what is in and out: returns in their own columns, the nets, the difference and the gross kg.
    for (const part of ['Müşteri iadesi', 'Tedarikçiye iade', 'Net satış = Satış − Müşteri iadesi', 'Fark = Net alış − Net satış', 'brüttür',
      "ayrı satırda kayıtlı kg'si ile görünür ve net alıştan düşülmez; tahminle birim çevrimi yapılmaz"]) {
      expect(T.descriptions['dispatch-difference']).toContain(part)
    }
    for (const id of ['unitKind', 'unitId']) {
      expect(screen.getByRole('checkbox', { name: T.columnLabels[id] })).toHaveProperty('disabled', true)
    }
    expect(calls.filter((call) => call.method === 'POST')).toHaveLength(0)
    const run = calls.find((call) => call.url.includes('/reporting/reports/dispatch-difference?'))!
    expect(run.url).toContain('from=2026-12-01')
    expect(run.url).toContain('to=2026-12-31')
  })

  it('YOL-D143: names a period over the dispatch line bound instead of showing a cut matrix', async () => {
    installFetch({ capabilities: [], respond: (url) => {
      if (url.endsWith('/reporting/reports')) return json(catalog([{ ...agingDefinition, id: 'dispatch-difference', parameters: [] }]))
      if (url.includes('/reporting/saved-views?')) return json({ ...noViews, reportId: 'dispatch-difference' })
      if (url.includes('/reporting/reports/dispatch-difference')) return problem(503, 'reporting_source_too_many_lines')
      return undefined
    } })
    mount('/raporlar/dispatch-difference')
    await userEvent.setup().click(await screen.findByRole('button', { name: T.run }))
    expect(await screen.findByRole('alert')).toHaveProperty('textContent', T.problems.reporting_source_too_many_lines)
    expect(T.problems.reporting_source_too_many_lines).toContain('irsaliye')
    expect(screen.queryByRole('table')).toBeNull()
  })

  it('YOL-D144: a report without card or highlight settings keeps the page-only summary list and plain rows', async () => {
    installFetch({ capabilities: [], respond: (url) => {
      if (url.endsWith('/reporting/reports')) return json(catalog([agingDefinition]))
      if (url.includes('/reporting/saved-views?')) return json(noViews)
      if (url.includes('/reporting/reports/stock-aging?')) return json(table)
      return undefined
    } })
    mount('/raporlar/stock-aging')
    const user = userEvent.setup()
    await user.type(await screen.findByLabelText(/Ölçüm tarihi/), '2026-11-22')
    await user.click(screen.getByRole('button', { name: T.run }))
    await screen.findByText('SENTETIK-ETK-1')
    expect(screen.getByText(T.pageOnly)).toBeTruthy()
    expect(screen.queryByRole('list', { name: T.summary })).toBeNull()
    expect(screen.getAllByRole('row').slice(1).every((row) => row.getAttribute('data-highlighted') === null)).toBe(true)
  })

  it('keeps the same idempotency key when a saved-view outcome is unknown and drops it once applied', async () => {
    let attempts = 0
    const calls = installFetch({ capabilities: [], respond: (url, init) => {
      if (url.endsWith('/reporting/reports')) return json(catalog([agingDefinition]))
      if (url.includes('/reporting/saved-views?')) return json(noViews)
      if (url.endsWith('/reporting/saved-views') && init?.method === 'POST') {
        attempts++
        if (attempts === 1) return new Response(null, { status: 503 })
        return new Response(JSON.stringify({ id: 'cccccccc-0000-4000-8000-000000000001', companyId: COMPANY_A, reportId: 'stock-aging', name: 'SENTETIK',
          parameters: {}, columns: ['labelCode', 'labelId', 'physicalKg', 'bucket'], version: '1', isActive: true,
          createdAtUtc: '2026-11-22T09:00:00Z', updatedAtUtc: '2026-11-22T09:00:00Z' }), { status: 201, headers: { 'Content-Type': 'application/json' } })
      }
      return undefined
    } })
    mount('/raporlar/stock-aging')
    const user = userEvent.setup()
    await user.type(await screen.findByLabelText(T.savedViewName), 'SENTETIK')
    await user.click(screen.getByRole('button', { name: T.saveView }))
    expect(await screen.findByText(T.viewUnknown)).toBeTruthy()
    await user.click(screen.getByRole('button', { name: T.saveView }))
    expect(await screen.findByText(T.viewSaved)).toBeTruthy()
    const posts = calls.filter((call) => call.url.endsWith('/reporting/saved-views') && call.method === 'POST')
    expect(posts).toHaveLength(2)
    expect(posts[0].headers['Idempotency-Key']).toBe(posts[1].headers['Idempotency-Key'])
  })
})
