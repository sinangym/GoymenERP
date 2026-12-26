import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { OfficialCancellationDeclarationPanel } from './OfficialCancellationDeclarationPanel'
import { CANCELLATION_DECLARATION_TEXT as T } from './officialCancellationDeclarationText'
import { resetPendingPoolAttempts } from './pendingPoolAttempts'

const auth = vi.hoisted(() => ({ capture: vi.fn(() => ({ token: 1 })), report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => auth }))
const company = '11111111-1111-4111-8111-111111111111'
vi.mock('../shell/shellContext', async original => ({ ...await original<typeof import('../shell/shellContext')>(),
  useShellState: () => ({ sessionEpoch: 1, routeEntryGeneration: 0, requestFenceGeneration: 0, committedContextRevision: 1,
    activeContext: { scopeMode: 'single', companyId: '11111111-1111-4111-8111-111111111111', userId: 'SENTETIK-user', capabilityGeneration: '1', capabilities: [] } }),
  useShellDispatch: () => vi.fn() }))

const invoice = '0c2d5b0e-6f2a-4a53-9d40-1d5a0f3a9b11'
const declarationId = '6f9619ff-8b86-4d01-b42d-00cf4fc964ff'
const answer = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
const stored = (viewerEntered: boolean) => ({ declarationId, invoiceId: invoice, cancelledOn: '2026-12-23',
  documentReference: 'SENTETIK-DOC', status: 'Entered', version: '1', viewerEntered })

afterEach(() => { cleanup(); resetPendingPoolAttempts(); vi.unstubAllGlobals() })

describe('two-person cancellation declaration', () => {
  it('enters with a date and a document, and does not offer the enterer a confirmation', async () => {
    const posts: string[] = []
    vi.stubGlobal('fetch', vi.fn(async (_url: string, init: RequestInit = {}) => {
      if (init.method !== 'POST') return answer({ status: 404 }, 404)
      posts.push(init.body as string)
      return answer(stored(true))
    }))
    render(<OfficialCancellationDeclarationPanel kind="Normal" invoiceId={invoice} companyId={company} />)
    const save = await screen.findByRole('button', { name: T.enter })
    expect((save as HTMLButtonElement).disabled).toBe(true)
    fireEvent.change(screen.getByLabelText(T.cancelledOn), { target: { value: '2026-12-23' } })
    fireEvent.change(screen.getByLabelText(T.documentReference), { target: { value: 'SENTETIK-DOC' } })
    fireEvent.click(save)
    await screen.findByText(T.ownEntry)
    expect(screen.queryByRole('button', { name: T.confirm })).toBeNull()
    expect(JSON.parse(posts[0])).toEqual({ cancelledOn: '2026-12-23', documentReference: 'SENTETIK-DOC' })
  })

  it('lets another person confirm the entered version', async () => {
    const posts: [string, string][] = []
    vi.stubGlobal('fetch', vi.fn(async (url: string, init: RequestInit = {}) => {
      if (init.method !== 'POST') return answer(stored(false))
      posts.push([url, init.body as string])
      return answer({ ...stored(false), status: 'Confirmed', version: '2' })
    }))
    render(<OfficialCancellationDeclarationPanel kind="Normal" invoiceId={invoice} companyId={company} />)
    fireEvent.click(await screen.findByRole('button', { name: T.confirm }))
    await screen.findByText(T.confirmed)
    expect(posts[0][0]).toContain(`/official-cancellation-declarations/${declarationId}/confirmation`)
    expect(JSON.parse(posts[0][1])).toEqual({ expectedVersion: '1' })
  })
})
