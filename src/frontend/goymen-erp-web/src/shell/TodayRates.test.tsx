/**
 * H-11 (hubvogal): the top-bar rate chip and the home rate card. Every number is the server's resolution text, a
 * currency without an approved rate shows "—" (never an older or default rate), and nothing is drawn for an actor who
 * may not read rates. SENTETIK data only.
 */
import { cleanup, render, screen, waitFor, within } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

const COMPANY = 'c0000000-0000-4000-8000-0000000000a1'
const TRY = 'e2000000-0000-4000-8000-0000000000a1'
const USD = 'e2000000-0000-4000-8000-0000000000a2'
const EUR = 'e2000000-0000-4000-8000-0000000000a3'

const fakes = vi.hoisted(() => ({ capabilities: new Set<string>(), report: vi.fn(), resolve: vi.fn(), scopeMode: 'single' as 'single' | 'group' }))

vi.mock('./shellContext', () => ({
  useShellState: () => ({
    activeContext: fakes.scopeMode === 'single'
      ? { companyId: 'c0000000-0000-4000-8000-0000000000a1', scopeMode: 'single', userId: 'SENTETIK-user' }
      : { scopeMode: 'group', userId: 'SENTETIK-user' },
    routeEntryGeneration: 1, sessionEpoch: 1,
  }),
}))
vi.mock('./shellState', async (original) => ({
  ...await original<typeof import('./shellState')>(),
  contextKey: () => ({}),
  contextKeyString: () => 'SENTETIK-user:SENTETIK-company',
  capabilityFailClosed: () => false,
  hasCapability: (_state: unknown, capability: string) => fakes.capabilities.has(capability),
}))
vi.mock('./useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => ({}), report: fakes.report }) }))
vi.mock('../settings/exchangeRateApi', () => ({ fetchExchangeRateResolution: fakes.resolve }))

import { TodayRatesCard, TodayRatesChip } from './TodayRates'
import { TODAY_RATES_TEXT as T } from './todayRatesText'
import { CAPABILITY } from './capabilities'
import { decodeResolution, todayInIstanbul } from '../settings/exchangeRateContract'

let client: QueryClient
beforeEach(() => {
  client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
  fakes.capabilities.clear()
  fakes.scopeMode = 'single'
})
afterEach(() => { cleanup(); client.clear(); vi.clearAllMocks() })

const renderBoth = () => render(
  <QueryClientProvider client={client}><MemoryRouter><TodayRatesChip /><TodayRatesCard /></MemoryRouter></QueryClientProvider>,
)

const RECORD = 'f1000000-0000-4000-8000-0000000000a1'

/** A wire answer, decoded by the real decoder, so a fixture the server could not send fails here. */
function wire(raw: Record<string, unknown>) {
  const decoded = decodeResolution(raw, todayInIstanbul(), raw.currencyCode as string)
  if (decoded === null) throw new Error('fixture is not a valid resolution wire answer')
  return { type: 'ok-single', data: decoded }
}
function base(code: string) {
  return {
    rateDay: todayInIstanbul(), sourceCurrencyId: code === 'USD' ? USD : EUR, targetCurrencyId: TRY, currencyCode: code,
    source: 'Tcmb', halfDayRuleApplied: false, previousFullBusinessDay: null,
  }
}
function resolvedRate(code: string, sellingRate: string, extra: { halfDayRuleApplied?: boolean; bulletinDate?: string } = {}) {
  return wire({
    ...base(code), state: 'Resolved', halfDayRuleApplied: extra.halfDayRuleApplied ?? false,
    previousFullBusinessDay: extra.halfDayRuleApplied ? '2026-12-11' : null, bulletinDate: extra.bulletinDate ?? '2026-12-13',
    sellingRate, provenance: 'Official', recordId: RECORD, recordVersion: '1', code: null, stoppedAt: null,
  })
}
function unavailableRate(code: string) {
  return wire({
    ...base(code), state: 'Unavailable', bulletinDate: null, sellingRate: null, provenance: null, recordId: null,
    recordVersion: null, code: 'exchange_rate_not_available', stoppedAt: null,
  })
}
function answer(byCode: Record<string, unknown>) {
  fakes.resolve.mockImplementation(async (_company: string, _day: string, code: string) => byCode[code])
}

describe('H-11 today rates', () => {
  it('draws nothing and reads nothing for an actor who may not read rates', async () => {
    answer({ USD: resolvedRate('USD', '34.5678'), EUR: resolvedRate('EUR', '36.1234') })
    renderBoth()
    await new Promise((resolve) => setTimeout(resolve, 20))
    expect(screen.queryByTestId('today-rates-chip')).toBeNull()
    expect(screen.queryByTestId('today-rates-card')).toBeNull()
    expect(fakes.resolve).not.toHaveBeenCalled()
  })

  it('draws nothing and reads nothing in a group scope, even with the read: there is no single company to ask (#1363 review)', async () => {
    fakes.capabilities.add(CAPABILITY.settingsExchangeRates)
    fakes.scopeMode = 'group'
    answer({ USD: resolvedRate('USD', '34.5678'), EUR: resolvedRate('EUR', '36.1234') })
    renderBoth()
    await new Promise((resolve) => setTimeout(resolve, 20))
    expect(screen.queryByTestId('today-rates-chip')).toBeNull()
    expect(screen.queryByTestId('today-rates-card')).toBeNull()
    expect(fakes.resolve).not.toHaveBeenCalled()
  })

  it('asks the server for today\'s USD and EUR resolution and prints its text in Turkish decimals', async () => {
    fakes.capabilities.add(CAPABILITY.settingsExchangeRates)
    answer({ USD: resolvedRate('USD', '34.5678'), EUR: resolvedRate('EUR', '1036.1234') })
    renderBoth()
    const chip = await screen.findByTestId('today-rates-chip')
    expect(fakes.resolve.mock.calls.map((call) => [call[0], call[1], call[2]]))
      .toEqual([[COMPANY, todayInIstanbul(), 'USD'], [COMPANY, todayInIstanbul(), 'EUR']])
    expect(chip.getAttribute('href')).toBe('/ayarlar/kurlar')
    // The bulletin day is written beside the rates (H-11).
    expect(within(chip).getByTestId('today-rates-chip-day').textContent).toBe('13.12')
    expect(within(chip).getByText('34,5678')).toBeTruthy()
    expect(within(chip).getByText('1.036,1234')).toBeTruthy()
    expect(chip.getAttribute('aria-label')).toBe(`${T.chipLabel} (${T.bulletinOf('13.12.2026')}): USD/TRY 34,5678, EUR/TRY 1.036,1234`)

    const card = screen.getByTestId('today-rates-card')
    const usd = card.querySelector('[data-currency="USD"]') as HTMLElement
    expect(within(usd).getByText('USD/TRY')).toBeTruthy()
    expect(within(usd).getByText('34,5678')).toBeTruthy()
    expect(usd.textContent).toContain(T.bulletinOf('13.12.2026'))
  })

  it('shows "—" for a currency the server could not resolve, never an older or default rate', async () => {
    fakes.capabilities.add(CAPABILITY.settingsExchangeRates)
    answer({ USD: resolvedRate('USD', '34.5678'), EUR: unavailableRate('EUR') })
    renderBoth()
    const chip = await screen.findByTestId('today-rates-chip')
    expect((chip.querySelector('[data-currency="EUR"]') as HTMLElement).textContent).toBe(`EUR${T.unavailable}`)
    const eur = screen.getByTestId('today-rates-card').querySelector('[data-currency="EUR"]') as HTMLElement
    expect(eur.textContent).toContain(T.unavailable)
    expect(eur.textContent).toContain(T.none)
    expect(eur.querySelector('[role="alert"]')).toBeNull()
  })

  it('names the half-day rule when the server applied it', async () => {
    fakes.capabilities.add(CAPABILITY.settingsExchangeRates)
    answer({ USD: resolvedRate('USD', '34.5678', { halfDayRuleApplied: true, bulletinDate: '2026-12-11' }), EUR: resolvedRate('EUR', '36.1234') })
    renderBoth()
    await screen.findByTestId('today-rates-chip')
    const usd = screen.getByTestId('today-rates-card').querySelector('[data-currency="USD"]') as HTMLElement
    expect(usd.textContent).toContain(T.bulletinOf('11.12.2026'))
    expect(usd.textContent).toContain(T.halfDay)
  })

  it('hides both when the server refuses the read (403), and reports the status to the auth boundary', async () => {
    fakes.capabilities.add(CAPABILITY.settingsExchangeRates)
    answer({ USD: { type: 'http', status: 403 }, EUR: { type: 'http', status: 403 } })
    renderBoth()
    await waitFor(() => expect(fakes.report).toHaveBeenCalledWith(403, {}))
    expect(screen.queryByTestId('today-rates-chip')).toBeNull()
    expect(screen.queryByTestId('today-rates-card')).toBeNull()
  })

  it('a read that fails shows a quiet "Kur yok" for that currency, no error box; the other currency still shows', async () => {
    fakes.capabilities.add(CAPABILITY.settingsExchangeRates)
    answer({ USD: { type: 'http', status: 503 }, EUR: resolvedRate('EUR', '36.1234') })
    renderBoth()
    const chip = await screen.findByTestId('today-rates-chip')
    expect((chip.querySelector('[data-currency="USD"]') as HTMLElement).textContent).toBe(`USD${T.unavailable}`)
    expect((chip.querySelector('[data-currency="EUR"]') as HTMLElement).textContent).toBe('EUR36,1234')
    const card = screen.getByTestId('today-rates-card')
    expect((card.querySelector('[data-currency="USD"]') as HTMLElement).textContent).toContain(T.none)
    expect(card.querySelector('[role="alert"]')).toBeNull()
    expect(card.querySelector('[data-state]')).toBeNull()
  })

  it('a query that throws shows the card\'s quiet "Kur yok" and no chip', async () => {
    fakes.capabilities.add(CAPABILITY.settingsExchangeRates)
    fakes.resolve.mockRejectedValue(new Error('SENTETIK network down'))
    renderBoth()
    expect((await screen.findByTestId('today-rates-none')).textContent).toBe(T.none)
    expect(screen.queryByTestId('today-rates-chip')).toBeNull()
    expect(screen.getByTestId('today-rates-card').querySelector('[role="alert"]')).toBeNull()
  })
})
