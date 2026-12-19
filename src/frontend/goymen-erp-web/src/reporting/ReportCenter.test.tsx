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
