import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { act, cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { initialShellState, type ShellState } from '../shell/shellState'
import { SALES_CAPABILITY, SALES_CUSTOMER_ACCEPTANCE_RECORD_CAPABILITY } from './capabilities'
import { SalesOrderSignedApprovals } from './SalesOrderSignedApprovals'
import { SIGNED_APPROVAL_TEXT as T } from './signedApprovalText'
import type { SignedApprovals } from './signedApproval'
import { deferred } from './testHarness'
const mocks = vi.hoisted(() => ({ state: null as ShellState | null, read: vi.fn(), send: vi.fn(), documents: vi.fn(), report: vi.fn() }))
vi.mock('../shell/shellContext', () => ({ useShellState: () => mocks.state }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => ({ actor: mocks.state?.activeContext?.userId, session: mocks.state?.sessionEpoch, company: mocks.state?.activeContext?.companyId, generation: mocks.state?.activeContext?.capabilityGeneration }), report: mocks.report }) }))
vi.mock('./signedApproval', async original => ({ ...await original<typeof import('./signedApproval')>(), fetchSignedApprovals: mocks.read, sendSignedApproval: mocks.send }))
vi.mock('../documents/api', async original => ({ ...await original<typeof import('../documents/api')>(), fetchDocuments: mocks.documents }))
const ORDER = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa', DOC = 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb', COMPANY = '99999999-9999-9999-9999-999999999999', HASH = 'a'.repeat(64)
const empty: SignedApprovals = { orderId: ORDER, orderVersion: '4', orderRevision: 'Rev.1', signedApprovalReceived: false, customerAccepted: false, active: null, items: [] }
const clean = { id: DOC, companyId: COMPANY, ownerKind: 'sales.order', ownerId: ORDER, versionNo: 2, sha256: HASH, fileName: 'Müşteri imzalı.pdf', contentType: 'application/pdf', scanState: 'Clean', downloadable: true, sizeBytes: 100, uploadedBy: 'user', uploadedAtUtc: '2026-11-29T12:00:00Z' }
const props = { orderId: ORDER, companyId: COMPANY, namespace: 'scope-a', entryGeneration: 1, onRecorded: vi.fn() }
function mount() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, refetchOnWindowFocus: false } } })
  const node = () => <QueryClientProvider client={client}><SalesOrderSignedApprovals {...props} /></QueryClientProvider>
  const result = render(node()); return { ...result, refresh: () => result.rerender(node()), client }
}
beforeEach(() => {
  mocks.state = { ...initialShellState, phase: 'idle', activeContext: { userId: 'actor-a', scopeMode: 'single', companyId: COMPANY, capabilityGeneration: 'g1', capabilities: [SALES_CAPABILITY.draftsDetail, SALES_CUSTOMER_ACCEPTANCE_RECORD_CAPABILITY] } }
  mocks.read.mockResolvedValue({ type: 'ok-single', data: empty })
  mocks.documents.mockResolvedValue({ type: 'ok-single', data: { items: [clean], canUpload: false, canLink: false, limits: { maximumBytes: 1000, extensions: ['.pdf'], contentTypes: ['application/pdf'] } } })
})
afterEach(() => { cleanup(); vi.clearAllMocks() })
async function open() { await userEvent.click(screen.getByRole('button', { name: T.open })); await screen.findByRole('combobox', { name: T.document }) }
async function select() { await waitFor(() => expect(screen.getByRole('option', { name: /Müşteri imzalı/ })).toBeTruthy()); await userEvent.selectOptions(screen.getByRole('combobox'), `${DOC}:2:${HASH}`) }
describe('WP13 native signed form', () => {
  it('opens lazily and binds the selected immutable document version to the single owner command', async () => {
    mocks.send.mockResolvedValue({ type: 'succeeded', data: empty })
    mount(); expect(mocks.read).not.toHaveBeenCalled(); await open(); await select()
    await userEvent.click(screen.getByRole('button', { name: T.record }))
    await screen.findByText(T.saved)
    expect(mocks.send).toHaveBeenCalledTimes(1)
    expect(mocks.send.mock.calls[0][1].payload).toEqual({ documentId: DOC, expectedOrderVersion: '4', expectedDocumentVersionNo: 2, expectedDocumentSha256: HASH })
  })
  it('offers no raw-id entry and excludes unscanned or unrelated file types', async () => {
    mocks.documents.mockResolvedValue({ type: 'ok-single', data: { items: [{ ...clean, downloadable: false, scanState: 'NotScanned' }, { ...clean, id: COMPANY, contentType: 'text/plain' }] } })
    mount(); await open(); expect(screen.queryByRole('textbox')).toBeNull()
    expect((screen.getByRole('button', { name: T.record }) as HTMLButtonElement).disabled).toBe(true)
  })
  it('keeps document read refusal separate from acceptance authority', async () => {
    mocks.documents.mockResolvedValue({ type: 'http', status: 403 })
    mount(); await open(); expect((screen.getByRole('combobox') as HTMLSelectElement).disabled).toBe(true)
    expect(mocks.send).not.toHaveBeenCalled()
  })
  it('keeps the same native key and frozen proof after an unknown outcome', async () => {
    mocks.send.mockResolvedValue({ type: 'network-error' })
    mount(); await open(); await select(); await userEvent.click(screen.getByRole('button', { name: T.record }))
    await screen.findByText(T.unknown); await userEvent.click(screen.getByRole('button', { name: T.retry }))
    await waitFor(() => expect(mocks.send).toHaveBeenCalledTimes(2))
    expect(mocks.send.mock.calls[1][1]).toEqual(mocks.send.mock.calls[0][1])
    expect(screen.queryByRole('button', { name: T.reset })).toBeNull()
  })
  it('does not automatically resend a changed document/version refusal', async () => {
    mocks.send.mockResolvedValue({ type: 'http', status: 409, problem: null })
    mount(); await open(); await select(); await userEvent.click(screen.getByRole('button', { name: T.record }))
    await screen.findByText(T.changed); expect(mocks.send).toHaveBeenCalledTimes(1)
    expect((screen.getByRole('combobox') as HTMLSelectElement).value).toBe('')
  })
  it('drops late success after a session replacement and never refreshes the departed order', async () => {
    const answer = deferred<Awaited<ReturnType<typeof import('./signedApproval')['sendSignedApproval']>>>()
    mocks.send.mockReturnValue(answer.promise)
    const view = mount(); await open(); await select(); await userEvent.click(screen.getByRole('button', { name: T.record }))
    mocks.state = { ...mocks.state!, sessionEpoch: 2 }; view.refresh()
    await act(async () => answer.resolve({ type: 'succeeded', data: empty }))
    expect(screen.queryByText(T.saved)).toBeNull(); expect(props.onRecorded).not.toHaveBeenCalled()
  })
  it('retains an unknown outcome if capability is revoked while the write is in flight', async () => {
    const answer = deferred<Awaited<ReturnType<typeof import('./signedApproval')['sendSignedApproval']>>>()
    mocks.send.mockReturnValue(answer.promise)
    const view = mount(); await open(); await select(); await userEvent.click(screen.getByRole('button', { name: T.record }))
    mocks.state = { ...mocks.state!, activeContext: { ...mocks.state!.activeContext!, capabilityGeneration: 'g2', capabilities: [SALES_CAPABILITY.draftsDetail] } }; view.refresh()
    await act(async () => answer.resolve({ type: 'succeeded', data: empty }))
    await screen.findByText(T.unknown); expect(props.onRecorded).not.toHaveBeenCalled()
    expect((screen.getByRole('button', { name: T.retry }) as HTMLButtonElement).disabled).toBe(true)
  })
  it('records reason and exact active-record version on withdrawal without a second customer command', async () => {
    const active = { id: 'cccccccc-cccc-cccc-cccc-cccccccccccc', orderId: ORDER, orderRevision: 'Rev.0', documentId: DOC, documentVersionNo: 2, documentSha256: HASH, state: 'Active', version: '7', recordedBy: 'user', recordedAtUtc: '2026-11-29T12:00:00Z', deactivationKind: null, deactivatedBy: null, deactivatedAtUtc: null, deactivationReason: null, supersededById: null }
    mocks.read.mockResolvedValue({ type: 'ok-single', data: { ...empty, active, items: [active] } })
    mocks.send.mockResolvedValue({ type: 'succeeded', data: empty })
    mount(); await open(); await screen.findByText(T.old)
    await userEvent.type(screen.getByRole('textbox', { name: T.reason }), 'Yanlış belge')
    await userEvent.click(screen.getByRole('button', { name: T.withdraw }))
    await screen.findByText(T.saved)
    expect(mocks.send.mock.calls[0][1]).toMatchObject({ path: `/sales/drafts/${ORDER}/signed-approvals/${active.id}/deactivation`, payload: { expectedVersion: '7', reason: 'Yanlış belge' } })
    expect(mocks.send).toHaveBeenCalledTimes(1)
  })
})
