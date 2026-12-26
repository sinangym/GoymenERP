import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, render, screen } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { decodeLabelLotTrace } from './labelLotTraceApi'
import { LabelLotTracePanel } from './LabelLotTracePanel'
import { LABEL_LOT_TRACE_TEXT as T } from './labelLotTraceText'

const COMPANY = '11111111-1111-4111-8111-111111111111'
const LABEL = '22222222-2222-4222-8222-222222222222'
const auth = vi.hoisted(() => ({ capture: vi.fn(() => ({ token: 1 })), report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => auth }))

const source = { lotId: COMPANY, labelId: LABEL, labelCode: 'SENTETIK-RULO-1', productId: COMPANY, heatNumber: 'SENTETIK-D1', coilNumber: null, acceptanceId: COMPANY,
  originCountryCode: 'TR', declaredQuality: 'S235JR', traceHold: null, lotTraceVersion: '2' }
const trace = (...sources: unknown[]) => ({ labelId: LABEL, complete: true, sources })
let answer: Response

function mount() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
  return render(<QueryClientProvider client={client}><LabelLotTracePanel labelId={LABEL} labelVersion="3" companyId={COMPANY} namespace="SENTETIK" /></QueryClientProvider>)
}
const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

beforeEach(() => { auth.report.mockClear(); vi.stubGlobal('fetch', vi.fn(async () => answer.clone())) })
afterEach(() => { cleanup(); vi.unstubAllGlobals() })

describe('LabelLotTracePanel', () => {
  it('names the origin, the declaration and what each source waits for', async () => {
    answer = json(trace(source, { ...source, labelId: COMPANY, labelCode: 'SENTETIK-RULO-2', originCountryCode: null, declaredQuality: null, traceHold: 'DocumentsPending' },
      { ...source, labelId: '33333333-3333-4333-8333-333333333333', labelCode: 'SENTETIK-RULO-3', originCountryCode: 'DE', traceHold: 'QualityControlPending' }))
    mount()
    const cells = (await screen.findAllByRole('row')).slice(1).map((row) => [...row.children].map((cell) => cell.textContent))
    expect(cells).toEqual([
      ['SENTETIK-RULO-1', 'SENTETIK-D1', T.none, 'Türkiye', 'S235JR', T.usable],
      ['SENTETIK-RULO-2', 'SENTETIK-D1', T.none, T.unknown, T.unknown, T.hold('DocumentsPending')],
      ['SENTETIK-RULO-3', 'SENTETIK-D1', T.none, 'Almanya', 'S235JR', T.hold('QualityControlPending')],
    ])
    expect([T.hold('DocumentsPending'), T.hold('QualityControlPending')].map((text) => text.split(':')[0])).toEqual(['Belge bekleniyor', 'Kalite kontrolü bekleniyor'])
  })

  it('says why nothing is listed', async () => {
    answer = json(trace())
    mount()
    expect(await screen.findByText(T.noSource)).toBeTruthy()
    cleanup()
    answer = json({ ...trace(), complete: false })
    mount()
    expect(await screen.findByText(T.tooMany)).toBeTruthy()
  })

  it('reports a lost authority and offers another try when the server is not available', async () => {
    answer = json({}, 403)
    mount()
    await vi.waitFor(() => expect(auth.report).toHaveBeenCalledWith(403, { token: 1 }))
    cleanup()
    answer = json({}, 503)
    mount()
    expect(await screen.findByRole('button')).toBeTruthy()
  })

  it('refuses an answer it does not know', () => {
    expect(decodeLabelLotTrace(trace(source), LABEL)).not.toBeNull()
    for (const wrong of [trace({ ...source, extra: 1 }), trace({ ...source, originCountryCode: 'Tr' }), trace({ ...source, traceHold: 'Other' }),
      trace({ ...source, lotTraceVersion: 2 }), { ...trace(source), labelId: COMPANY }, { ...trace(source), complete: false }, { labelId: LABEL, sources: [] }]) {
      expect(decodeLabelLotTrace(wrong, LABEL)).toBeNull()
    }
  })
})
