import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { CostComparisonPanel } from './CostComparisonPanel'
import { decodeCostComparison } from './costComparisonApi'

const company = 'b0757000-0000-4000-8000-000000000001'; const entrant = 'b0757000-0000-4000-8000-000000000002'; const controller = 'b0757000-0000-4000-8000-000000000003'
const report = vi.hoisted(() => vi.fn()); const dispatch = vi.hoisted(() => vi.fn())
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => 'SENTETIK', report }) }))
vi.mock('../shell/shellContext', () => ({ useShellDispatch: () => dispatch }))
vi.mock('../product/UnresolvedExitGuard', () => ({ UnresolvedExitGuard: () => <p>SENTETIK çıkış koruması</p> }))
const row = (role: string, patch: Record<string, unknown> = {}) => ({ role, erp: null, mikro: null, difference: null, explained: '0.00', unexplained: null, state: 'source-missing',
  notes: [{ code: 'source-missing', count: null, amount: null }], reasons: [], ...patch })
const sold = (patch: Record<string, unknown> = {}) => row('621', { erp: '12000.00', state: 'not-entered', notes: [{ code: 'class-waiting', count: 2, amount: '-50.00' }], ...patch })
const view = (patch: Record<string, unknown> = {}, last = sold()) => ({ companyId: company, fromMonth: '2026-10-01', toMonth: '2026-10-01', sequence: 0, erpFingerprint: 'a'.repeat(64),
  rows: [...['150', '151', '152', '153', '620'].map(role => row(role)), last], entered: null, controlled: null, ...patch })
const entered = { actorUserId: entrant, atUtc: '2026-11-02T08:00:00Z', note: null }
const answered = (state = 'awaiting-control', patch: Record<string, unknown> = {}) => view({ sequence: 1, entered, ...patch },
  sold({ mikro: '12000.00', difference: '0.00', unexplained: '0.00', state, notes: [] }))
const mount = async (answers: readonly { body: unknown; status?: number }[], who = entrant) => {
  let turn = 0; const fetch = vi.fn(async (_url: string, _init?: RequestInit) => { const next = answers[Math.min(turn++, answers.length - 1)]
    return new Response(JSON.stringify(next.body), { status: next.status ?? 200, headers: { 'Content-Type': 'application/json' } }) }); vi.stubGlobal('fetch', fetch)
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><CostComparisonPanel company={company} actor={who} namespace="SENTETIK" canEnter canControl /></QueryClientProvider>)
  expect(fetch).not.toHaveBeenCalled()
  fireEvent.change(screen.getByLabelText('İlk ay'), { target: { value: '2026-10' } }); fireEvent.click(screen.getByRole('button', { name: 'Karşılaştır' }))
  await screen.findByRole('table'); return fetch
}
const sent = (fetch: Awaited<ReturnType<typeof mount>>, turn: number) => JSON.parse(fetch.mock.calls[turn][1]!.body as string) as Record<string, unknown>
afterEach(() => { cleanup(); vi.unstubAllGlobals(); report.mockClear(); dispatch.mockClear() })

describe('the monthly comparison with Mikro', () => {
  it('shows a figure that was not entered as such, never as zero, and says what the ERP figure misses', async () => {
    const fetch = await mount([{ body: view() }]); const table = screen.getByRole('table'); expect(fetch.mock.calls[0][0]).toContain('fromMonth=2026-10-01&toMonth=2026-10-01')
    const last = within(table).getAllByRole('row')[6].textContent
    expect(last).toContain('12.000,00'); expect(last).toContain('girilmedi'); expect(last).toContain('2 satırın 620 mi 621 mi olduğu belli değil'); expect(last).toContain('(-50,00 TL)')
    expect(within(table).getAllByRole('row')[1].textContent).toContain('ERP kaynağı yok')
  })
  it('sends the typed figures once, an empty one as null, and keeps the form when the server refuses', async () => {
    const fetch = await mount([{ body: view() }, { body: { code: 'accounting_version_conflict' }, status: 409 }, { body: view() }, { body: answered() }, { body: answered() }])
    fireEvent.click(screen.getByRole('button', { name: 'Mikro tutarlarını gir' })); expect(screen.getByText('SENTETIK çıkış koruması')).toBeTruthy()
    expect(dispatch).toHaveBeenCalledWith({ type: 'DIRTY_SET', scope: 'accounting.cost-comparison' })
    fireEvent.change(screen.getByLabelText('621 Mikro tutarı'), { target: { value: '12.000' } }); fireEvent.click(screen.getByRole('button', { name: 'Kaydet' }))
    expect(screen.getByText(/binlik noktası koymadan/)).toBeTruthy(); expect(fetch).toHaveBeenCalledTimes(1)
    fireEvent.change(screen.getByLabelText('621 Mikro tutarı'), { target: { value: '12000,5' } }); fireEvent.click(screen.getByRole('button', { name: '621 için açıklama ekle' }))
    fireEvent.click(screen.getByRole('button', { name: 'Kaydet' })); expect(screen.getByText(/sıfırdan farklı/)).toBeTruthy(); expect(fetch).toHaveBeenCalledTimes(1)
    fireEvent.change(screen.getByLabelText('Tutar (TL)'), { target: { value: '-0,50' } }); fireEvent.change(screen.getByLabelText('Açıklama'), { target: { value: ' SENTETIK işçilik ' } })
    fireEvent.click(screen.getByRole('button', { name: 'Kaydet' })); expect((await screen.findByRole('alert')).textContent).toContain('Başka biri bu ayları değiştirdi')
    const body = sent(fetch, 1); expect(body).toMatchObject({ fromMonth: '2026-10-01', toMonth: '2026-10-01', expectedSequence: 0 })
    expect((body.lines as unknown[])[0]).toEqual({ role: '150', amount: null, reasons: [] })
    expect((body.lines as unknown[])[5]).toEqual({ role: '621', amount: '12000.5', reasons: [{ kind: 'labour-overhead', amount: '-0.50', text: 'SENTETIK işçilik' }] })
    expect((screen.getByLabelText('621 Mikro tutarı') as HTMLInputElement).value).toBe('12000,5')
    await vi.waitFor(() => expect(fetch).toHaveBeenCalledTimes(3)); fireEvent.click(screen.getByRole('button', { name: 'Kaydet' }))
    expect(await screen.findByText('Kaydedildi.')).toBeTruthy(); expect(screen.queryByLabelText('621 Mikro tutarı')).toBeNull()
  })
  it('never lets the one who entered control, and controls against the figures that are on the screen', async () => {
    await mount([{ body: answered() }]); expect(screen.getByText(/Kendi girdiğiniz tutarları/)).toBeTruthy(); expect(screen.queryByRole('button', { name: 'Kontrol edildi' })).toBeNull(); cleanup()
    const done = answered('matched', { sequence: 2, controlled: { ...entered, actorUserId: controller } })
    const fetch = await mount([{ body: answered() }, { body: done }, { body: done }], controller); fireEvent.click(screen.getByRole('button', { name: 'Kontrol edildi' }))
    expect(await screen.findByText('Tuttu')).toBeTruthy(); expect(sent(fetch, 1)).toEqual({ fromMonth: '2026-10-01', toMonth: '2026-10-01', expectedSequence: 1, erpFingerprint: 'a'.repeat(64), note: null })
  })
  it('keeps an unanswered command and sends exactly the same one again', async () => {
    const fetch = await mount([{ body: answered() }, { body: {}, status: 500 }, { body: answered('matched', { sequence: 2, controlled: { ...entered, actorUserId: controller } }) }], controller)
    fireEvent.click(screen.getByRole('button', { name: 'Kontrol edildi' })); fireEvent.click(await screen.findByRole('button', { name: 'Aynı işlemi yeniden gönder' }))
    await screen.findByText('Kaydedildi.'); expect(fetch.mock.calls[2][1]).toEqual(fetch.mock.calls[1][1])
  })
  it.each([{ companyId: entrant }, { fromMonth: '2026-09-01' }, { sequence: 1 }, { erpFingerprint: 'x' }, { rows: [] }, { extra: 1 }, { sequence: 2, entered, controlled: entered },
    { rows: view({}, sold({ state: 'matched', mikro: '12000.00', difference: '0.00', unexplained: '0.00' })).rows }, { rows: view({}, sold({ difference: '0.00' })).rows }])(
    'refuses an answer it cannot trust: %o', patch => expect(decodeCostComparison(JSON.parse(JSON.stringify(view(patch))), company, '2026-10-01', '2026-10-01')).toBeNull())
})
