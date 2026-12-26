/** KIM-D63 synthetic component checks; no endpoint, SQL or grant acceptance. */
import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, render, screen } from '@testing-library/react'
import { CariDraftActivationPanel } from './CariDraftActivationPanel'
import { DRAFT_TEXT } from './draftText'
import { activateDraft, decodeCompleteness } from './draftActivation'
import userEvent from '@testing-library/user-event'

vi.mock('./draftActivation', async (original) => ({ ...(await original<typeof import('./draftActivation')>()), activateDraft: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => ({}), report: vi.fn() }) }))
const PARTY = '22222222-2222-2222-2222-222222222222'
const COMPANY = '11111111-1111-1111-1111-111111111111'
function answer(body: unknown) {
  vi.stubGlobal('fetch', vi.fn(() => Promise.resolve(new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } }))))
}
afterEach(() => { cleanup(); vi.unstubAllGlobals() })

describe('KIM-D63 draft card panel', () => {
  it('decodes only a consistent completeness answer', () => {
    expect(decodeCompleteness({ outcome: 2, state: 1, partyVersion: '2', missing: ['address', 'activation'] })).not.toBeNull()
    expect(decodeCompleteness({ outcome: 1, state: 1, partyVersion: '2', missing: ['address'] })).toBeNull()
    expect(decodeCompleteness({ outcome: 2, state: 1, partyVersion: '2', missing: ['unknown'] })).toBeNull()
  })

  it('lists the gaps of a draft and offers no activation while it is incomplete', async () => {
    answer({ outcome: 2, state: 1, partyVersion: '2', missing: ['address', 'activation'] })
    render(<CariDraftActivationPanel partyId={PARTY} companyId={COMPANY} canActivate contractContext={null} />)
    expect(await screen.findByText(DRAFT_TEXT.draft)).toBeTruthy()
    expect(screen.getByText(DRAFT_TEXT.field.address)).toBeTruthy()
    expect(screen.queryByRole('button', { name: DRAFT_TEXT.activate })).toBeNull()
  })

  it('offers the activation only under the closed control for a complete draft', async () => {
    answer({ outcome: 2, state: 1, partyVersion: '3', missing: ['activation'] })
    const { unmount } = render(<CariDraftActivationPanel partyId={PARTY} companyId={COMPANY} canActivate={false} contractContext={null} />)
    expect(await screen.findByText(DRAFT_TEXT.draft)).toBeTruthy()
    expect(screen.queryByRole('button', { name: DRAFT_TEXT.activate })).toBeNull()
    unmount()
    render(<CariDraftActivationPanel partyId={PARTY} companyId={COMPANY} canActivate contractContext={null} />)
    expect(await screen.findByRole('button', { name: DRAFT_TEXT.activate })).toBeTruthy()
  })

  it('never calls an active card usable while it misses a field', async () => {
    answer({ outcome: 2, state: 2, partyVersion: '5', missing: ['address'] })
    render(<CariDraftActivationPanel partyId={PARTY} companyId={COMPANY} canActivate contractContext={null} />)
    expect(await screen.findByText(DRAFT_TEXT.activeIncomplete)).toBeTruthy()
    expect(screen.queryByText(DRAFT_TEXT.active)).toBeNull()
    expect(screen.getByText(DRAFT_TEXT.field.address)).toBeTruthy()
    expect(screen.queryByRole('button', { name: DRAFT_TEXT.activate })).toBeNull()
  })

  it('calls a complete active card usable', async () => {
    answer({ outcome: 1, state: 2, partyVersion: '5', missing: [] })
    render(<CariDraftActivationPanel partyId={PARTY} companyId={COMPANY} canActivate contractContext={null} />)
    expect(await screen.findByText(DRAFT_TEXT.active)).toBeTruthy()
  })

  it('resends the same request after an unclear answer and says "complete the gaps" only on a real 422', async () => {
    answer({ outcome: 2, state: 1, partyVersion: '3', missing: ['activation'] })
    vi.mocked(activateDraft).mockReset()
    vi.mocked(activateDraft).mockResolvedValueOnce({ type: 'network-error' })
      .mockResolvedValueOnce({ type: 'http', status: 409, code: null, body: null })
    const contract = {} as never
    render(<CariDraftActivationPanel partyId={PARTY} companyId={COMPANY} canActivate contractContext={contract} />)
    await userEvent.type(await screen.findByLabelText(new RegExp(DRAFT_TEXT.reason)), 'SENTETIK')
    await userEvent.click(screen.getByRole('button', { name: DRAFT_TEXT.activate }))
    expect(await screen.findByText(DRAFT_TEXT.unclear)).toBeTruthy()
    await userEvent.click(screen.getByRole('button', { name: DRAFT_TEXT.retry }))
    expect(await screen.findByText(DRAFT_TEXT.conflict)).toBeTruthy()
    expect(screen.queryByText(DRAFT_TEXT.refused)).toBeNull()
    const [first, second] = vi.mocked(activateDraft).mock.calls
    expect(second[0].idempotencyKey).toBe(first[0].idempotencyKey)
    expect(second.slice(1, 4)).toEqual(first.slice(1, 4))
  })
})
