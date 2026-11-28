import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { RecordEmailPanel } from './RecordEmailPanel'
import { fetchEmailRecipient, classifyArchivedEmail, prepareEmail, approveEmail } from './recordEmailApi'
import { INCOMING_EMAIL_TEXT as T } from './incomingEmailText'
const company = 'aaaaaaaa-0000-4000-8000-000000000001'
const owner = '11111111-1111-4111-8111-111111111111'
const document = '22222222-2222-4222-8222-222222222222'
vi.mock('../shell/shellContext', () => ({ useShellState: () => ({ phase: 'idle', activeContext: {
  userId: 'SENTETIK', scopeMode: 'single', companyId: 'aaaaaaaa-0000-4000-8000-000000000001', capabilityGeneration: 'SENTETIK-1', capabilities: [] } }) }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => ({ actorId: 'SENTETIK' }), report: vi.fn() }) }))
vi.mock('./recordEmailApi', () => ({ fetchEmailRecipient: vi.fn(), classifyArchivedEmail: vi.fn(), prepareEmail: vi.fn(), readEmail: vi.fn(), approveEmail: vi.fn() }))
afterEach(() => { cleanup(); vi.resetAllMocks() })
it('reads actual incoming archive without opening a send form or resolving an outgoing recipient', async () => {
  const user = userEvent.setup()
  vi.mocked(fetchEmailRecipient).mockResolvedValue({ type: 'http', status: 404 })
  vi.mocked(classifyArchivedEmail).mockResolvedValue({ type: 'ok', value: { companyId: company, ownerKind: 'counterparty.party',
    ownerId: owner, source: { documentId: document, versionNo: 1, sha256: 'a'.repeat(64) }, messageId: owner,
    contentDigest: 'b'.repeat(64), classification: 3 } })
  render(<RecordEmailPanel companyId={company} ownerId={owner} documents={[{
    id: document, companyId: company, ownerKind: 'counterparty.party', ownerId: owner, versionNo: 1,
    fileName: 'SENTETIK.goymen-email', contentType: 'application/vnd.goymenerp.record-email+json', sizeBytes: 100,
    sha256: 'a'.repeat(64), scanState: 'Clean', downloadable: true, uploadedBy: 'SENTETIK', uploadedAtUtc: '2026-11-29T09:00:00+00:00',
  }]} />)
  expect(screen.queryByRole('textbox')).toBeNull()
  await user.click(screen.getByRole('button', { name: T.classify }))
  expect((await screen.findByRole('status')).textContent).toContain(T.classifications[3])
  expect(prepareEmail).not.toHaveBeenCalled()
  expect(approveEmail).not.toHaveBeenCalled()
})
