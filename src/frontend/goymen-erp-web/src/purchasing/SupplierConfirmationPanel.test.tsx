import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { act, cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router'
import { initialShellState, type ShellState } from '../shell/shellState'
import { PURCHASING_CAPABILITY } from './capabilities'
import { SupplierConfirmationPanel } from './SupplierConfirmationPanel'
import { SUPPLIER_CONFIRMATION_TEXT as T } from './supplierConfirmationText'
import { deferred } from '../sales/testHarness'
const mocks = vi.hoisted(() => ({ state: null as ShellState | null, read: vi.fn(), preview: vi.fn(), send: vi.fn(), documents: vi.fn(), report: vi.fn() }))
vi.mock('../shell/shellContext', () => ({ useShellState: () => mocks.state }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => ({ actor: mocks.state?.activeContext?.userId, session: mocks.state?.sessionBinding, company: mocks.state?.activeContext?.companyId, generation: mocks.state?.activeContext?.capabilityGeneration }), report: mocks.report }) }))
vi.mock('./supplierConfirmationApi', async original => ({ ...await original<typeof import('./supplierConfirmationApi')>(), fetchSupplierConfirmations: mocks.read, previewSupplierConfirmation: mocks.preview, sendSupplierConfirmation: mocks.send }))
vi.mock('../documents/api', async original => ({ ...await original<typeof import('../documents/api')>(), fetchDocuments: mocks.documents }))
const ORDER = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa', DOC = 'bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb', COMPANY = '99999999-9999-4999-8999-999999999999', HASH = 'a'.repeat(64)
const clean = { id: DOC, companyId: COMPANY, ownerKind: 'purchasing.purchase-order', ownerId: ORDER, versionNo: 2, sha256: HASH, fileName: 'TedarikÃ§i teyidi.pdf', contentType: 'application/pdf', scanState: 'Clean', downloadable: true, sizeBytes: 100, uploadedBy: 'user', uploadedAtUtc: '2026-11-29T12:00:00Z' }
function mount() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, refetchOnWindowFocus: false } } })
  const node = () => <MemoryRouter><QueryClientProvider client={client}><SupplierConfirmationPanel orderId={ORDER} companyId={COMPANY} orderVersion="7" namespace="scope-a" /></QueryClientProvider></MemoryRouter>
  const result = render(node()); return { ...result, refresh: () => result.rerender(node()) }
}
beforeEach(() => {
  sessionStorage.clear()
  mocks.state = { ...initialShellState, phase: 'idle', sessionBinding: 'SENTETIK-native-session', activeContext: { userId: 'actor-a', scopeMode: 'single', companyId: COMPANY, capabilityGeneration: 'g1', capabilities: [PURCHASING_CAPABILITY.orderDetail,PURCHASING_CAPABILITY.supplierConfirmationRecord] } }
  mocks.read.mockResolvedValue({ type: 'ok-single', data: { items: [], hasMore: false } })
  mocks.preview.mockResolvedValue({ type: 'ok-single', data: true })
  mocks.documents.mockResolvedValue({ type: 'ok-single', data: { items: [clean], canUpload: false, canLink: false, limits: { maximumBytes: 1000, extensions: ['.pdf'], contentTypes: ['application/pdf'] } } })
})
afterEach(() => { cleanup(); vi.clearAllMocks() })
async function open() { await userEvent.click(screen.getByRole('button',{ name: T.open })); await screen.findByRole('option',{ name: /TedarikÃ§i teyidi.pdf/ }) }
async function select() { await userEvent.selectOptions(screen.getByRole('combobox'),`${DOC}:2:${HASH}`) }
describe('ALS-D13 B3 human owner confirmation', () => {
  it('requires a separate native preview and human command; selecting a document never confirms automatically', async () => {
    mocks.send.mockResolvedValue({ type: 'applied', data: { kind: 'record', record: {} }, replayed: false })
    mount(); expect(mocks.read).not.toHaveBeenCalled(); await open(); await select()
    expect(mocks.send).not.toHaveBeenCalled(); expect((screen.getByRole('button',{ name: T.record }) as HTMLButtonElement).disabled).toBe(true)
    await userEvent.click(screen.getByRole('button',{ name: T.preview })); await screen.findByText(T.verified)
    expect(mocks.send).not.toHaveBeenCalled(); await userEvent.click(screen.getByRole('button',{ name: T.record })); await screen.findByText(T.saved)
    expect(mocks.send).toHaveBeenCalledTimes(1)
    expect(mocks.send.mock.calls[0][2]).toMatchObject({ kind: 'record', expectedOrderVersion: '7', document: { documentId: DOC,versionNo: 2,sha256: HASH } })
    expect(mocks.send.mock.calls[0][2]).not.toHaveProperty('draft')
  })
  it('retains the original immutable proof and key on unknown/remount without an automatic second POST', async () => {
    mocks.send.mockResolvedValueOnce({ type: 'unknown',reason: 'unexpected',authorityStatus: 403 }).mockResolvedValueOnce({ type: 'refused',status: 409,code: 'version_conflict',companyId: null,groupCode: null,replayed: false }).mockResolvedValueOnce({ type: 'applied',data: { kind: 'record',record: {} },replayed: true })
    const view = mount(); await open(); await select(); await userEvent.click(screen.getByRole('button',{ name: T.preview })); await screen.findByText(T.verified)
    await userEvent.click(screen.getByRole('button',{ name: T.record })); await screen.findByText(T.pending)
    const first = mocks.send.mock.calls[0]; view.unmount(); mount(); await open(); await screen.findByText(T.pending)
    expect(mocks.send).toHaveBeenCalledTimes(1)
    await userEvent.click(screen.getByRole('button',{ name: T.retry })); await waitFor(() => expect(mocks.send).toHaveBeenCalledTimes(2))
    expect(mocks.send.mock.calls[1]).toEqual(first)
    await screen.findByText(T.pending)
    await userEvent.click(screen.getByRole('button',{ name: T.retry })); await screen.findByText(T.saved)
    expect(mocks.send).toHaveBeenCalledTimes(3); expect(mocks.send.mock.calls[2]).toEqual(first)
  })
  it('keeps an initial stale-source refusal definitive and never retries it automatically', async () => {
    mocks.send.mockResolvedValue({ type: 'refused',status: 409,code: 'version_conflict',companyId: null,groupCode: null,replayed: false })
    mount(); await open(); await select(); await userEvent.click(screen.getByRole('button',{ name: T.preview })); await screen.findByText(T.verified)
    await userEvent.click(screen.getByRole('button',{ name: T.record })); await screen.findByText(T.refused)
    expect(screen.queryByText(T.pending)).toBeNull(); expect(screen.queryByRole('button',{ name: T.retry })).toBeNull()
    expect(mocks.send).toHaveBeenCalledTimes(1)
  })
  it('does not release a late preview after the actual company/session boundary changes', async () => {
    const answer = deferred<{ type: 'ok-single';data: true }>(); mocks.preview.mockReturnValue(answer.promise)
    const view = mount(); await open(); await select(); await userEvent.click(screen.getByRole('button',{ name: T.preview }))
    mocks.state = { ...mocks.state!, sessionBinding: 'SENTETIK-new-session', sessionEpoch: 2 }; view.refresh()
    await act(async () => answer.resolve({ type: 'ok-single',data: true }))
    expect(screen.queryByText(T.verified)).toBeNull(); expect(mocks.send).not.toHaveBeenCalled()
  })
})
