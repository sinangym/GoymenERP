import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { FiscalClassificationPanel } from './FiscalClassificationPanel'
const f = vi.hoisted(() => ({ allowed: true, company: 'aaaaaaaa-0000-0000-0000-000000000001', actor: 'SENTETIK-actor-a', generation: 1, read: vi.fn(), write: vi.fn(), report: vi.fn() }))
vi.mock('../shell/shellContext', () => ({ useShellState: () => ({ activeContext: { companyId: f.company, userId: f.actor, scopeMode: 'single' }, routeEntryGeneration: f.generation }) }))
vi.mock('../shell/shellState', () => ({ hasCapability: () => f.allowed }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => ({ generation: 1 }), report: f.report }) }))
vi.mock('./fiscalClassificationApi', async importOriginal => ({ ...await importOriginal<typeof import('./fiscalClassificationApi')>(), fetchFiscalWorkspace: f.read, recordFiscalShares: f.write }))
const source = 'aaaaaaaa-0000-0000-0000-000000000002'; const sourceLine = 'aaaaaaaa-0000-0000-0000-000000000003'
const workspace = () => ({ type: 'ok-single', data: { companyId: f.company, nextOffset: null, lines: [{ sourceId: source, sourceLineId: sourceLine,
  sourceInvoiceNumber: 'SENTETIK-ALIS-2026', sourceLineNumber: 4, sourceVersion: '3', admissionVersion: '2', classificationVersion: '0', unitId: source, unitProfileId: sourceLine,
  unitProfileVersion: '7', quantityScale: 3, sourceQuantity: '10', state: 'AdmissionWaiting', shares: [{ purpose: 'resale', quantity: '10' }] }] } })
const clients: QueryClient[] = []
function mount() { const client = new QueryClient({ defaultOptions: { queries: { retry: false } } }); clients.push(client)
  return render(<QueryClientProvider client={client}><FiscalClassificationPanel namespace="SENTETIK" /></QueryClientProvider>) }
beforeEach(() => { vi.clearAllMocks(); f.allowed = true; f.company = 'aaaaaaaa-0000-0000-0000-000000000001'; f.actor = 'SENTETIK-actor-a'; f.generation = 1; f.read.mockResolvedValue(workspace()); f.write.mockResolvedValue({ type: 'acknowledged' }) })
afterEach(() => { cleanup(); clients.splice(0).forEach(c => c.clear()) })
describe('owned waiting invoice classification action', () => {
  it('uses actual source selection, exact quantity text and current versions without editable GUIDs', async () => {
    mount(); fireEvent.click(await screen.findByRole('button', { name: 'Miktar paylarını düzenle' }))
    expect(screen.getByText('SENTETIK-ALIS-2026')).not.toBeNull()
    expect(screen.getByText('4', { selector: 'td' })).not.toBeNull()
    expect(screen.getAllByRole('textbox')).toHaveLength(2)
    fireEvent.change(screen.getByLabelText('Üretim girdisi miktarı'), { target: { value: '6' } })
    fireEvent.change(screen.getByLabelText('Ticari satış miktarı'), { target: { value: '4' } })
    fireEvent.click(screen.getByRole('button', { name: 'Payları kaydet' }))
    await waitFor(() => expect(f.write).toHaveBeenCalledTimes(1))
    const body = f.write.mock.calls[0][1].body as string
    expect(body).toContain(`"sourceId":"${source}"`); expect(body).toContain(`"sourceLineId":"${sourceLine}"`)
    expect(body).toContain('"expectedAdmissionVersion":2'); expect(body).toContain('"expectedClassificationVersion":0')
    expect(body).toContain('"purpose":"production-input","quantity":6'); expect(body).toContain('"purpose":"resale","quantity":4')
    await waitFor(() => expect(f.read).toHaveBeenCalledTimes(2))
  })
  it('freezes edits and resends the same key and body after an unknown result', async () => {
    f.write.mockResolvedValueOnce({ type: 'unknown' }).mockResolvedValueOnce({ type: 'acknowledged' })
    mount(); fireEvent.click(await screen.findByRole('button', { name: 'Miktar paylarını düzenle' }))
    fireEvent.click(screen.getByRole('button', { name: 'Payları kaydet' }))
    const retry = await screen.findByRole('button', { name: 'Aynı isteği yeniden gönder' })
    expect(screen.getByLabelText('Ticari satış miktarı').hasAttribute('disabled')).toBe(true)
    fireEvent.click(retry); await waitFor(() => expect(f.write).toHaveBeenCalledTimes(2))
    expect(f.write.mock.calls[1]).toEqual(f.write.mock.calls[0])
  })
  it('uses the current unposted voucher proof and blocks another edit until the owner refresh completes', async () => {
    const original = workspace()
    original.data.lines[0] = { ...original.data.lines[0], state: 'AwaitingPosting', voucherId: source, voucherVersion: '9007199254740995' } as typeof original.data.lines[0]
    let refresh!: (value: ReturnType<typeof workspace>) => void
    f.read.mockResolvedValueOnce(original).mockImplementationOnce(() => new Promise(resolve => { refresh = resolve }))
    mount(); fireEvent.click(await screen.findByRole('button', { name: 'Miktar paylarını düzenle' }))
    fireEvent.click(screen.getByRole('button', { name: 'Payları kaydet' }))
    await waitFor(() => expect(f.read).toHaveBeenCalledTimes(2))
    expect(f.write.mock.calls[0][1].body).toContain('"expectedVoucherVersion":9007199254740995')
    expect(screen.getByRole('button', { name: 'Miktar paylarını düzenle' }).hasAttribute('disabled')).toBe(true)
    await act(async () => { refresh(workspace()) })
    await waitFor(() => expect(screen.getByRole('button', { name: 'Miktar paylarını düzenle' }).hasAttribute('disabled')).toBe(false))
  })
  it('does not read or mutate without the explicit control capability', () => {
    f.allowed = false; mount(); expect(f.read).not.toHaveBeenCalled(); expect(f.write).not.toHaveBeenCalled()
    expect(screen.queryByRole('heading')).toBeNull()
  })
  it.each(['actor', 'route', 'company', 'revocation'])('does not project or refresh an old command result after retained-component %s drift', async fault => {
    let complete!: (value: { type: 'acknowledged' }) => void
    f.write.mockImplementationOnce(() => new Promise(resolve => { complete = resolve }))
    const view = mount(); fireEvent.click(await screen.findByRole('button', { name: 'Miktar paylarını düzenle' }))
    fireEvent.click(screen.getByRole('button', { name: 'Payları kaydet' }))
    await waitFor(() => expect(f.write).toHaveBeenCalledTimes(1))
    if (fault === 'actor') f.actor = 'SENTETIK-actor-b'
    if (fault === 'route') f.generation = 2
    if (fault === 'company') f.company = 'bbbbbbbb-0000-0000-0000-000000000001'
    if (fault === 'revocation') f.allowed = false
    // Retain the component on purpose: production also keys it by context and route generation.
    view.rerender(<QueryClientProvider client={clients[clients.length - 1]}><FiscalClassificationPanel namespace="SENTETIK" /></QueryClientProvider>)
    const readsBeforeRelease = f.read.mock.calls.length
    await act(async () => { complete({ type: 'acknowledged' }) })
    expect(screen.queryByText('İstek alındı; güncel sınıflandırma yeniden okunuyor.')).toBeNull()
    expect(f.read.mock.calls.length).toBe(readsBeforeRelease)
    expect(f.report).not.toHaveBeenCalled()
  })
  it('reports a fresh owner-read denial and exposes no source editor', async () => {
    f.read.mockResolvedValue({ type: 'http', status: 403, body: {} }); mount()
    await waitFor(() => expect(f.report).toHaveBeenCalledWith(403, { generation: 1 }))
    expect(screen.queryByRole('button', { name: 'Miktar paylarını düzenle' })).toBeNull()
  })
})
