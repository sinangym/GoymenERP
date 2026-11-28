import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { IncomingArchivedEmailPanel } from './IncomingArchivedEmailPanel'
import { classifyArchivedEmail } from './recordEmailApi'
import { INCOMING_EMAIL_TEXT as T } from './incomingEmailText'
import type { DocumentRow } from '../documents/contract'
const company = 'aaaaaaaa-0000-4000-8000-000000000001'
const owner = '11111111-1111-4111-8111-111111111111'
const document = '22222222-2222-4222-8222-222222222222'
const source = { documentId: document, versionNo: 7, sha256: 'a'.repeat(64) }
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => ({ actorId: 'SENTETIK', companyId: 'aaaaaaaa-0000-4000-8000-000000000001' }), report: vi.fn() }) }))
vi.mock('./recordEmailApi', () => ({ classifyArchivedEmail: vi.fn() }))
afterEach(() => { cleanup(); vi.resetAllMocks() })
function row(override: Partial<DocumentRow> = {}): DocumentRow {
  return { id: document, companyId: company, ownerKind: 'counterparty.party', ownerId: owner, versionNo: 7,
    fileName: 'SENTETIK.goymen-email', contentType: 'application/vnd.goymenerp.record-email+json', sizeBytes: 300,
    sha256: source.sha256, scanState: 'Clean', downloadable: true, uploadedBy: 'SENTETIK',
    uploadedAtUtc: '2026-11-29T09:00:00+00:00', ...override }
}
describe('actual archived email classification control', () => {
  it('selects actual owner version without a text GUID address or instruction input', async () => {
    const user = userEvent.setup()
    vi.mocked(classifyArchivedEmail).mockResolvedValue({ type: 'ok', value: { companyId: company, ownerKind: 'counterparty.party',
      ownerId: owner, source, messageId: owner, contentDigest: 'b'.repeat(64), classification: 3 } })
    render(<IncomingArchivedEmailPanel companyId={company} ownerId={owner} documents={[row()]} />)
    expect(screen.queryByRole('textbox')).toBeNull()
    await user.click(screen.getByRole('button', { name: T.classify }))
    expect((await screen.findByRole('status')).textContent).toContain(T.classifications[3])
    expect(classifyArchivedEmail).toHaveBeenCalledWith(company, owner, source)
  })
  it('does not offer foreign unscanned or non-email documents', () => {
    render(<IncomingArchivedEmailPanel companyId={company} ownerId={owner}
      documents={[row({ ownerId: document }), row({ downloadable: false }), row({ contentType: 'application/pdf' })]} />)
    expect(screen.queryByRole('button')).toBeNull()
    expect(classifyArchivedEmail).not.toHaveBeenCalled()
  })
  it('unconfigured local classifier is explicit unavailable rather than a successful classification', async () => {
    const user = userEvent.setup()
    vi.mocked(classifyArchivedEmail).mockResolvedValue({ type: 'http', status: 503 })
    render(<IncomingArchivedEmailPanel companyId={company} ownerId={owner} documents={[row()]} />)
    await user.click(screen.getByRole('button', { name: T.classify }))
    await waitFor(() => expect(screen.getByRole('alert').textContent).toContain(T.unavailable))
    expect(screen.queryByRole('status')).toBeNull()
  })
})
