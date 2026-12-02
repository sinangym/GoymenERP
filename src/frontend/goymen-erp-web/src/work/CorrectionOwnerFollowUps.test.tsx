import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router'
import { CorrectionOwnerFollowUps } from './CorrectionOwnerFollowUps'
import { decodeCorrectionFollowUps, CORRECTION_FOLLOW_UP_PATH } from './correctionOwnerFollowUpApi'
import { CORRECTION_FOLLOW_UP_TEXT as T } from './correctionOwnerFollowUpText'

const scope = vi.hoisted(() => ({ companyId: 'aaaaaaaa-0000-4000-8000-000000000001', actor: 'actor-a', epoch: 1, allowed: true }))
vi.mock('../shell/shellContext', () => ({ useShellState: () => ({ activeContext: { scopeMode: 'single', companyId: scope.companyId } }) }))
vi.mock('../shell/shellState', () => ({ hasCapability: () => scope.allowed }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({
  capture: () => ({ actorId: scope.actor, companyId: scope.companyId, sessionEpoch: scope.epoch }), report: vi.fn(),
}) }))
const id = (n: number) => `a1430000-0000-4000-8000-${n.toString().padStart(12, '0')}`
const item = { proposalId: id(1), sourceJournalId: id(2), correctionJournalId: id(3), sourceReference: id(1).slice(0, 8),
  waitingSinceUtc: '2026-11-29T08:00:00Z', state: 'ExternalProofPending', link: `/muhasebe/mali-siniflandirma?duzeltme=${id(1)}` }
const page = () => ({ companyId: scope.companyId, items: [item], nextOffset: null })
const json = (value: unknown) => new Response(JSON.stringify(value), { headers: { 'Content-Type': 'application/json' } })
function mount() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } })
  const tree = () => <QueryClientProvider client={client}><MemoryRouter>
    <CorrectionOwnerFollowUps companyId={scope.companyId} namespace="actual-owner-context" generation={1} />
  </MemoryRouter></QueryClientProvider>
  const result = render(tree())
  return () => result.rerender(tree())
}
beforeEach(() => { scope.companyId = 'aaaaaaaa-0000-4000-8000-000000000001'; scope.actor = 'actor-a'; scope.epoch = 1; scope.allowed = true })
afterEach(() => { cleanup(); vi.unstubAllGlobals() })
it('requires exact company, native pending state, actual link, unique records and bounded continuation', () => {
  expect(decodeCorrectionFollowUps(page(), scope.companyId, 0)).toEqual(page())
  for (const delta of [{ companyId: id(9) }, { items: [item, item] }, { items: [{ ...item, amount: '12' }] },
    { items: [{ ...item, state: 'Verified' }] }, { items: [{ ...item, link: 'https://example.test' }] },
    { items: [{ ...item, waitingSinceUtc: '2026-02-30T08:00:00Z' }] }, { nextOffset: 1 }]) {
    expect(decodeCorrectionFollowUps({ ...page(), ...delta }, scope.companyId, 0)).toBeNull()
  }
  expect(decodeCorrectionFollowUps({ ...page(), items: [], nextOffset: 20 }, scope.companyId, 0)?.nextOffset).toBe(20)
})
it('reads only current authorized owner follow-ups and links to native classification without mutating', async () => {
  const fetch = vi.fn(async (_url: RequestInfo | URL, _init?: RequestInit) => json(page()))
  vi.stubGlobal('fetch', fetch); mount()
  const link = await screen.findByRole('link', { name: T.open })
  expect(link.getAttribute('href')).toBe(item.link)
  expect(screen.getByText(T.pending)).toBeTruthy()
  expect(screen.queryByText(/tamamlandı|doğrulandı/i)).toBeNull()
  expect(fetch).toHaveBeenCalledTimes(1)
  expect(String(fetch.mock.calls[0]?.[0])).toContain(CORRECTION_FOLLOW_UP_PATH)
  expect(fetch.mock.calls[0]?.[1]?.method).toBeUndefined()
  expect(fetch.mock.calls[0]?.[1]?.headers).toMatchObject({ 'X-Company-Id': scope.companyId })
})
it('does not fetch or display under missing current classification capability', async () => {
  scope.allowed = false
  const fetch = vi.fn(); vi.stubGlobal('fetch', fetch); mount()
  await act(async () => {})
  expect(fetch).not.toHaveBeenCalled()
  expect(screen.queryByRole('region', { name: T.heading })).toBeNull()
})
it('uses exact continuation and reloads first owner window independently', async () => {
  const urls: string[] = []
  vi.stubGlobal('fetch', vi.fn(async (url: string) => {
    urls.push(String(url))
    return json(String(url).endsWith('offset=0') ? { ...page(), items: [], nextOffset: 20 } : page())
  }))
  mount(); await screen.findByText(T.emptyPage)
  fireEvent.click(screen.getByRole('button', { name: T.next }))
  await screen.findByRole('link', { name: T.open })
  expect(urls[1]).toContain('offset=20')
  fireEvent.click(screen.getByRole('button', { name: T.refresh }))
  await screen.findByText(T.emptyPage)
  expect(urls[2]).toContain('offset=0')
})
it.each(['actor', 'company', 'session'])('discards old in-flight and displayed data when %s binding changes', async changed => {
  let release!: (value: Response) => void
  const oldPage = page()
  let calls = 0
  vi.stubGlobal('fetch', vi.fn(() => ++calls === 1 ? new Promise<Response>(resolve => { release = resolve })
    : Promise.resolve(json({ companyId: scope.companyId, items: [], nextOffset: null }))))
  const rerender = mount()
  await waitFor(() => expect(calls).toBe(1))
  if (changed === 'actor') scope.actor = 'actor-b'
  if (changed === 'company') scope.companyId = 'bbbbbbbb-0000-4000-8000-000000000002'
  if (changed === 'session') scope.epoch++
  rerender()
  await screen.findByText(T.empty)
  await act(async () => { release(json(oldPage)); await Promise.resolve() })
  expect(screen.queryByRole('link', { name: T.open })).toBeNull()
  expect(screen.getByText(T.empty)).toBeTruthy()
})

it('hides already released data immediately when the authenticated owner changes', async () => {
  let calls = 0
  vi.stubGlobal('fetch', vi.fn(async () => json(++calls === 1 ? page() : { companyId: scope.companyId, items: [], nextOffset: null })))
  const rerender = mount()
  await screen.findByRole('link', { name: T.open })
  scope.actor = 'new-owner'
  rerender()
  expect(screen.queryByRole('link', { name: T.open })).toBeNull()
  await screen.findByText(T.empty)
})
