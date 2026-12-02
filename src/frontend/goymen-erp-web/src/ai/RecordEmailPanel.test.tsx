import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { RecordEmailPanel } from './RecordEmailPanel'
import { RECORD_EMAIL_TEXT as T } from './recordEmailText'
import { fetchEmailRecipient, prepareEmail, readEmail, approveEmail, type EmailPrepare } from './recordEmailApi'
const company = 'aaaaaaaa-0000-4000-8000-000000000001'
const party = '11111111-1111-4111-8111-111111111111'
const account = '22222222-2222-4222-8222-222222222222'
const recipient = { partyId: party, accountId: account, accountVersion: '9007199254740993', address: 'synthetic@example.invalid' }
vi.mock('../shell/shellContext', () => ({ useShellState: () => ({ phase: 'idle', activeContext: {
  userId: 'synthetic', scopeMode: 'single', companyId: 'aaaaaaaa-0000-4000-8000-000000000001', capabilityGeneration: 'SENTETIK-1', capabilities: [] } }) }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => ({ actorId: 'synthetic', companyId: 'aaaaaaaa-0000-4000-8000-000000000001' }), report: vi.fn() }) }))
vi.mock('./recordEmailApi', () => ({ fetchEmailRecipient: vi.fn(), prepareEmail: vi.fn(), readEmail: vi.fn(), approveEmail: vi.fn() }))
afterEach(() => { cleanup(); vi.resetAllMocks() })
function preview(body: EmailPrepare) {
  return { ...body, companyId: company, version: '1', previewHash: 'a'.repeat(64), contentDigest: 'b'.repeat(64),
    expiresAtUtc: '2026-11-29T09:15:00+00:00', vault: { documentId: account, versionNo: 1, sha256: 'c'.repeat(64) },
    recipients: [recipient], queued: false }
}
describe('actual record email control', () => {
  it.each(['sales.order', 'purchasing.purchase-order'] as const)('binds %s to the actual record and its owner-provided party without granting list read', async ownerKind => {
    const user = userEvent.setup()
    vi.mocked(fetchEmailRecipient).mockResolvedValue({ type: 'ok', value: recipient })
    vi.mocked(prepareEmail).mockImplementation(async (_company, body) => ({ type: 'ok', value: preview(body) }))
    const recordId = '33333333-3333-4333-8333-333333333333'
    render(<RecordEmailPanel companyId={company} ownerKind={ownerKind} ownerId={recordId} recipientPartyId={party} documents={[]} />)
    await user.click(await screen.findByRole('button', { name: T.open }))
    expect(vi.mocked(fetchEmailRecipient).mock.calls[0].slice(0, 2)).toEqual([company, party])
    expect(screen.queryByRole('button', { name: T.searchRecipients })).toBeNull()
    await user.type(screen.getByRole('textbox', { name: T.subject }), 'SENTETIK')
    await user.type(screen.getByRole('textbox', { name: T.body }), 'SENTETIK')
    await user.click(screen.getByRole('button', { name: T.preview }))
    await screen.findByRole('button', { name: T.approve })
    expect(vi.mocked(prepareEmail).mock.calls[0][1]).toMatchObject({ ownerKind, ownerId: recordId,
      recipients: [{ partyId: party, accountId: account, accountVersion: recipient.accountVersion }] })
    expect(approveEmail).not.toHaveBeenCalled()
  })
  it('offers no send control without actual authorized recipient proof', async () => {
    vi.mocked(fetchEmailRecipient).mockResolvedValue({ type: 'http', status: 403 })
    render(<RecordEmailPanel companyId={company} ownerId={party} documents={[]} />)
    await waitFor(() => expect(fetchEmailRecipient).toHaveBeenCalledOnce())
    expect(screen.queryByRole('button', { name: T.open })).toBeNull()
    expect(prepareEmail).not.toHaveBeenCalled()
  })
  it('uses the registered address and keeps original preview key and payload after lost reply', async () => {
    const user = userEvent.setup()
    vi.mocked(fetchEmailRecipient).mockResolvedValue({ type: 'ok', value: recipient })
    vi.mocked(prepareEmail).mockResolvedValueOnce({ type: 'unknown' }).mockImplementation(async (_company, body) =>
      ({ type: 'ok', value: preview(body) }))
    render(<RecordEmailPanel companyId={company} ownerId={party} documents={[]} />)
    await user.click(await screen.findByRole('button', { name: T.open }))
    await user.type(screen.getByRole('textbox', { name: T.subject }), 'SENTETIK')
    await user.type(screen.getByRole('textbox', { name: T.body }), '<script>SENTETIK</script>')
    await user.click(screen.getByRole('button', { name: T.preview }))
    expect((await screen.findByRole('alert')).textContent).toContain(T.unknown)
    expect(screen.queryByRole('button', { name: T.approve })).toBeNull()
    await user.click(screen.getByRole('button', { name: T.retryPreview }))
    await screen.findByRole('button', { name: T.approve })
    const [first, second] = vi.mocked(prepareEmail).mock.calls
    expect(second[1]).toBe(first[1])
    expect(second[2]).toBe(first[2])
    expect(first[1].ownerId).toBe(party)
    expect(first[1].recipients).toEqual([{ partyId: party, accountId: account, accountVersion: recipient.accountVersion }])
    expect(document.querySelector('script')).toBeNull()
    expect(approveEmail).not.toHaveBeenCalled()
  })
  it('unknown approval only looks up the original operation and shows queue admission as queue', async () => {
    const user = userEvent.setup()
    vi.mocked(fetchEmailRecipient).mockResolvedValue({ type: 'ok', value: recipient })
    vi.mocked(prepareEmail).mockImplementation(async (_company, body) => ({ type: 'ok', value: preview(body) }))
    vi.mocked(approveEmail).mockResolvedValue({ type: 'http', status: 503 })
    vi.mocked(readEmail).mockImplementation(async (_company, body) => ({ type: 'ok', value: { ...preview(body), queued: true, version: '2' } }))
    render(<RecordEmailPanel companyId={company} ownerId={party} documents={[]} />)
    await user.click(await screen.findByRole('button', { name: T.open }))
    await user.type(screen.getByRole('textbox', { name: T.subject }), 'SENTETIK')
    await user.type(screen.getByRole('textbox', { name: T.body }), 'SENTETIK')
    await user.click(screen.getByRole('button', { name: T.preview }))
    await user.click(await screen.findByRole('button', { name: T.approve }))
    expect((await screen.findByRole('alert')).textContent).toContain(T.unknown)
    expect(screen.queryByRole('button', { name: T.reset })).toBeNull()
    await user.click(await screen.findByRole('button', { name: T.retry }))
    expect((await screen.findByRole('status')).textContent).toContain(T.queued)
    expect(approveEmail).toHaveBeenCalledOnce()
    expect(readEmail).toHaveBeenCalledWith(company, vi.mocked(prepareEmail).mock.calls[0][1])
  })
})
