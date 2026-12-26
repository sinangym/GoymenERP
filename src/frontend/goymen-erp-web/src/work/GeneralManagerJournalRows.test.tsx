/**
 * WRK-03 slice 3 (KLN-D129, KLN-D136): the General Manager journal rows of Onaylarım, decided on the row. The real shell
 * over a stubbed Work inbox, preview and decision. Synthetic data (SENTETIK). Server authority, four-eyes and SQL evidence
 * stay with the backend tests.
 */

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { cleanup, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient } from '@tanstack/react-query'
import { RouterProvider, createMemoryRouter } from 'react-router'
import { ShellProvider } from '../shell/ShellProvider'
import { shellRoutes } from '../shell/router'
import { SHELL_CAPABILITY_CONTRACT_VERSION } from '../shell/api'
import { ACCOUNTING_CAPABILITY } from '../accounting/capabilities'
import { GM_JOURNAL_REVERSAL_KIND, GM_NORMAL_JOURNAL_DRAFT_KIND, type GmJournalKind } from './gmJournalDecisionContract'
import { GM_JOURNAL_TEXT as T, gmCannotDecideText } from './gmJournalText'
import {
  GM_COMPANY, GM_DRAFT, GM_FIRST_APPROVER, GM_PROPOSAL, GM_PROPOSER, GM_SOURCE_JOURNAL,
  gmFacts, gmInbox, gmInboxItem, gmInboxSource, gmPreview, gmResult,
} from './gmJournalFixtures'

const USER = '11111111-1111-1111-1111-111111111111'
const GM = ACCOUNTING_CAPABILITY.journalReversalGeneralManager
const REVERSALS = '/onaylarim?kaynak=genel-mudur-ters-kayit'
const DRAFTS = '/onaylarim?kaynak=genel-mudur-normal-fis'
const SECOND = 'd1000000-0000-4000-8000-0000000000a2'

function json(body: unknown, status = 200, headers: Record<string, string> = {}): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...headers } })
}

interface Call { readonly url: string; readonly method: string; readonly headers: Record<string, string>; readonly body: unknown }

interface Served {
  readonly inbox?: () => Response
  readonly preview?: (kind: GmJournalKind, id: string) => Response
  readonly decide?: (kind: GmJournalKind, id: string, body: unknown, call: number) => Response
}

function installFetch(granted: readonly string[], served: Served = {}) {
  const calls: Call[] = []
  let decisions = 0
  vi.stubGlobal('fetch', vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = String(input)
    const headers = (init?.headers ?? {}) as Record<string, string>
    const method = (init?.method ?? 'GET').toUpperCase()
    const body = typeof init?.body === 'string' ? JSON.parse(init.body) : null
    calls.push({ url, method, headers, body })
    if (url.includes('/identity/me')) return json({ userId: USER, displayName: 'Genel Müdür', email: null, allowedCompanyIds: [GM_COMPANY], mustChangePassword: false, localCredentialVersion: null, authenticationSessionBinding: null })
    if (url.includes('/organization/companies')) return json([{ id: GM_COMPANY, code: 'GDC', legalName: 'Göymen A', isPlaceholder: false }])
    if (url.includes('/shell/capabilities')) return json({ contractVersion: SHELL_CAPABILITY_CONTRACT_VERSION, generation: 'gen-1', capabilities: granted })
    if (url.includes('/work/inbox')) {
      return (served.inbox ?? (() => json(gmInbox(
        [gmInboxItem(GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL), gmInboxItem(GM_NORMAL_JOURNAL_DRAFT_KIND, GM_DRAFT)],
        [gmInboxSource(GM_JOURNAL_REVERSAL_KIND), gmInboxSource(GM_NORMAL_JOURNAL_DRAFT_KIND)]))))()
    }
    const decision = /\/work\/decisions\/([^/]+)\/([^/?]+)/.exec(url)
    if (decision !== null) {
      const kind = decodeURIComponent(decision[1]!) as GmJournalKind
      const id = decodeURIComponent(decision[2]!)
      if (method === 'POST') {
        decisions += 1
        return (served.decide ?? ((k, i, b) => json(gmResult(k, i, (b as { approve: boolean }).approve ? 'Approved' : 'Rejected'))))(kind, id, body, decisions)
      }
      return (served.preview ?? ((k, i) => json(gmPreview(k, i))))(kind, id)
    }
    return json({ code: 'unavailable' }, 503)
  }))
  return { calls, posts: () => calls.filter((call) => call.method === 'POST' && call.url.includes('/work/decisions/')) }
}

async function renderAt(path: string) {
  const router = createMemoryRouter(shellRoutes, { initialEntries: [path] })
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
  render(<ShellProvider queryClient={queryClient}><RouterProvider router={router} /></ShellProvider>)
  await screen.findByText('Genel Müdür', undefined, { timeout: 5000 })
  return router
}

const rowOf = async (id: string) => {
  await waitFor(() => expect(document.querySelector(`tr[data-approval-id="${id}"]`)).not.toBeNull(), { timeout: 5000 })
  const row = document.querySelector<HTMLTableRowElement>(`tr[data-approval-id="${id}"]`)!
  await waitFor(() => expect(row.dataset.preview).not.toBe('loading'), { timeout: 5000 })
  return row
}

beforeEach(() => {
  window.sessionStorage.clear()
  window.localStorage.clear()
  vi.stubGlobal('navigator', { onLine: true })
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

describe('General Manager journal rows in Onaylarım', () => {
  it('shows the server amount with its currency code, source document, proposer and first approver with time', async () => {
    installFetch([GM])
    await renderAt(REVERSALS)
    const row = await rowOf(GM_PROPOSAL)
    expect(row.dataset.preview).toBe('ready')
    expect(within(row).getByText(/1\.234,50/).textContent).toContain('TRY')
    expect(row.querySelector('[data-total]')?.getAttribute('data-total')).toBe('1234.50')
    expect(row.querySelector('[data-source-document]')?.getAttribute('data-source-document')).toBe(GM_SOURCE_JOURNAL)
    expect(row.querySelector('[data-person]')?.getAttribute('data-person')).toBe(GM_PROPOSER)
    expect(row.querySelector('[data-first-approved-by]')?.getAttribute('data-first-approved-by')).toBe(GM_FIRST_APPROVER)
    expect(row.querySelector('time[datetime="2026-12-18T07:00:00Z"]')).not.toBeNull()
    expect(within(row).getByRole('button', { name: T.approve })).toBeTruthy()
    expect(within(row).getByRole('button', { name: T.reject })).toBeTruthy()
  })

  it('links the reversal row to the General Manager screen, and the proposal page only with its own capability', async () => {
    installFetch([GM])
    await renderAt(REVERSALS)
    let row = await rowOf(GM_PROPOSAL)
    expect(within(row).getByRole('link', { name: T.openReversals }).getAttribute('href')).toBe('/muhasebe/genel-mudur-ters-kayit-onaylari')
    expect(within(row).queryByRole('link', { name: T.openProposal })).toBeNull()
    cleanup()
    installFetch([GM, ACCOUNTING_CAPABILITY.journalReversalApprove])
    await renderAt(REVERSALS)
    row = await rowOf(GM_PROPOSAL)
    expect(within(row).getByRole('link', { name: T.openProposal }).getAttribute('href')).toBe(`/muhasebe/ters-kayit-onay/${GM_PROPOSAL}`)
  })

  it('links the normal draft row to its detail under the draft detail capability', async () => {
    installFetch([GM, ACCOUNTING_CAPABILITY.normalDraftDetail])
    await renderAt(DRAFTS)
    const row = await rowOf(GM_DRAFT)
    expect(within(row).getByRole('link', { name: T.openDraft }).getAttribute('href')).toBe(`/muhasebe/normal-fisler/${GM_DRAFT}`)
    expect(within(row).queryByRole('link', { name: T.openProposal })).toBeNull()
  })

  it('shows no button to an excluded person, only the four-eyes reason and the lockout', async () => {
    installFetch([GM], { preview: (k, i) => json(gmPreview(k, i, gmFacts(k, i, {
      canDecide: false, cannotDecideReason: 'excluded_actor:first_approver', lockoutReason: 'no_eligible_approver' }))) })
    await renderAt(REVERSALS)
    const row = await rowOf(GM_PROPOSAL)
    expect(within(row).queryByRole('button')).toBeNull()
    expect(within(row).getByText(gmCannotDecideText('excluded_actor:first_approver'))).toBeTruthy()
    expect(within(row).getByText(T.lockoutNoEligibleApprover)).toBeTruthy()
  })

  it('approves with the preview version and an Idempotency-Key, and shows the decided outcome', async () => {
    const fetches = installFetch([GM])
    await renderAt(REVERSALS)
    const row = await rowOf(GM_PROPOSAL)
    await userEvent.click(within(row).getByRole('button', { name: T.approve }))
    await within(row).findByText(T.approved)
    const [post] = fetches.posts()
    expect(post!.url).toContain(`/work/decisions/${encodeURIComponent(GM_JOURNAL_REVERSAL_KIND)}/${GM_PROPOSAL}`)
    expect(post!.body).toEqual({ expectedVersion: '2', approve: true, reason: null })
    expect(post!.headers['Idempotency-Key']).toMatch(/^[0-9a-f-]{36}$/)
    expect(post!.headers['X-Company-Id']).toBe(GM_COMPANY)
    expect(within(row).queryByRole('button', { name: T.approve })).toBeNull()
  })

  it('refuses a blank rejection reason here and sends nothing; a reason is sent trimmed', async () => {
    const fetches = installFetch([GM])
    await renderAt(REVERSALS)
    const row = await rowOf(GM_PROPOSAL)
    await userEvent.click(within(row).getByRole('button', { name: T.reject }))
    await userEvent.type(within(row).getByLabelText(T.rejectReason), '   ')
    await userEvent.click(within(row).getByRole('button', { name: T.sendReject }))
    expect(within(row).getByTestId('gm-journal-reason-error').textContent).toBe(T.reasonRequired)
    expect(fetches.posts()).toHaveLength(0)
    await userEvent.type(within(row).getByLabelText(T.rejectReason), 'SENTETIK ret  ')
    await userEvent.click(within(row).getByRole('button', { name: T.sendReject }))
    await within(row).findByText(T.rejected)
    expect(fetches.posts()[0]!.body).toEqual({ expectedVersion: '2', approve: false, reason: 'SENTETIK ret' })
  })

  it('refuses a reason over 500 characters here', async () => {
    const fetches = installFetch([GM])
    await renderAt(REVERSALS)
    const row = await rowOf(GM_PROPOSAL)
    await userEvent.click(within(row).getByRole('button', { name: T.reject }))
    const input = within(row).getByLabelText(T.rejectReason)
    await userEvent.click(input)
    await userEvent.paste('x'.repeat(501))
    await userEvent.click(within(row).getByRole('button', { name: T.sendReject }))
    expect(within(row).getByTestId('gm-journal-reason-error')).toBeTruthy()
    expect(fetches.posts()).toHaveLength(0)
  })

  it('shows the server refusal of a reason (400 work_decision_invalid)', async () => {
    installFetch([GM], { decide: () => json({ code: 'work_decision_invalid' }, 400) })
    await renderAt(REVERSALS)
    const row = await rowOf(GM_PROPOSAL)
    await userEvent.click(within(row).getByRole('button', { name: T.reject }))
    await userEvent.type(within(row).getByLabelText(T.rejectReason), 'SENTETIK')
    await userEvent.click(within(row).getByRole('button', { name: T.sendReject }))
    expect((await within(row).findByTestId('gm-journal-refused')).textContent).toContain(T.invalid)
  })

  it('shows a replay as already recorded when the replay headers agree with the body', async () => {
    installFetch([GM], { decide: (k, i) => json(gmResult(k, i, 'Approved', true), 200,
      { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'corr-gm-1' }) })
    await renderAt(REVERSALS)
    const row = await rowOf(GM_PROPOSAL)
    await userEvent.click(within(row).getByRole('button', { name: T.approve }))
    expect((await within(row).findByTestId('gm-journal-outcome')).textContent).toBe(T.replayed)
  })

  it('keeps the same key after an unknown outcome so the resend replays it', async () => {
    const fetches = installFetch([GM], { decide: (k, i, _b, call) => call === 1 ? json({}, 503)
      : json(gmResult(k, i, 'Approved', true), 200, { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'corr-gm-1' }) })
    await renderAt(REVERSALS)
    const row = await rowOf(GM_PROPOSAL)
    await userEvent.click(within(row).getByRole('button', { name: T.approve }))
    await within(row).findByTestId('gm-journal-unknown')
    await userEvent.click(within(row).getByRole('button', { name: T.resend }))
    expect((await within(row).findByTestId('gm-journal-outcome')).textContent).toBe(T.replayed)
    const [first, second] = fetches.posts()
    expect(second!.headers['Idempotency-Key']).toBe(first!.headers['Idempotency-Key'])
    expect(second!.body).toEqual(first!.body)
  })

  it('treats a replay whose headers disagree with the body as an unknown outcome', async () => {
    installFetch([GM], { decide: (k, i) => json(gmResult(k, i, 'Approved', true)) })
    await renderAt(REVERSALS)
    const row = await rowOf(GM_PROPOSAL)
    await userEvent.click(within(row).getByRole('button', { name: T.approve }))
    expect(await within(row).findByTestId('gm-journal-unknown')).toBeTruthy()
  })

  it('shows the conflict state on 409 and reads the preview again on request', async () => {
    const fetches = installFetch([GM], { decide: () => json({ title: 'Conflict' }, 409) })
    await renderAt(REVERSALS)
    const row = await rowOf(GM_PROPOSAL)
    await userEvent.click(within(row).getByRole('button', { name: T.approve }))
    const refused = await within(row).findByTestId('gm-journal-refused')
    expect(refused.dataset.status).toBe('409')
    expect(refused.textContent).toContain(T.conflict)
    expect(refused.textContent).not.toContain(T.conflictDraft)
    const before = fetches.calls.filter((call) => call.method === 'GET' && call.url.includes(GM_PROPOSAL)).length
    await userEvent.click(within(row).getByRole('button', { name: T.reload }))
    await waitFor(() => expect(fetches.calls.filter((call) => call.method === 'GET' && call.url.includes(GM_PROPOSAL)).length).toBe(before + 1))
  })

  it('K-114: a 409 on a draft also says that the opening check may have stopped it and where its reason is', async () => {
    installFetch([GM, ACCOUNTING_CAPABILITY.normalDraftDetail], { decide: () => json({ title: 'Conflict' }, 409) })
    await renderAt(DRAFTS)
    const row = await rowOf(GM_DRAFT)
    await userEvent.click(within(row).getByRole('button', { name: T.approve }))
    const refused = await within(row).findByTestId('gm-journal-refused')
    expect(refused.textContent).toContain(T.conflict)
    expect(refused.textContent).toContain(T.conflictDraft)
    expect(within(row).getByRole('link', { name: T.openDraft }).getAttribute('href')).toBe(`/muhasebe/normal-fisler/${GM_DRAFT}`)
  })

  it('inceleme: a 403 decision answer crosses the authority boundary: the not-found state, no outcome and no resend', async () => {
    const fetches = installFetch([GM], { decide: () => json({ code: 'forbidden' }, 403) })
    await renderAt(REVERSALS)
    const row = await rowOf(GM_PROPOSAL)
    await userEvent.click(within(row).getByRole('button', { name: T.approve }))
    await waitFor(() => expect(document.querySelector('[data-state="not-found"]')).not.toBeNull())
    expect(screen.queryByTestId('gm-journal-outcome')).toBeNull()
    expect(screen.queryByTestId('gm-journal-unknown')).toBeNull()
    expect(screen.queryByRole('button', { name: T.resend })).toBeNull()
    expect(fetches.posts()).toHaveLength(1)
  })

  it('inceleme: a 503 decision answer is an unknown outcome on that row (resend, no decided state)', async () => {
    installFetch([GM], { decide: () => json({ code: 'unavailable' }, 503) })
    await renderAt(REVERSALS)
    const row = await rowOf(GM_PROPOSAL)
    await userEvent.click(within(row).getByRole('button', { name: T.approve }))
    const unknown = await within(row).findByTestId('gm-journal-unknown')
    expect(unknown.textContent).toContain(T.unknownTitle)
    expect(within(unknown).getByRole('button', { name: T.resend })).toBeTruthy()
    expect(within(row).queryByTestId('gm-journal-outcome')).toBeNull()
    expect(within(row).queryByTestId('gm-journal-refused')).toBeNull()
  })

  it.each([
    ['accounting_journal_reversal_maker_checker_required', T.excludedRefused],
    ['accounting_normal_journal_draft_maker_checker_required', T.excludedRefused],
    ['accounting_journal_tl_equivalent_missing', T.tlEquivalentMissing],
    ['accounting_period_closed', T.refusedOther(422, 'accounting_period_closed')],
    [undefined, T.refusedOther(422, 'work_decision_rejected')],
  ])('shows the owner\'s own reason on a 422 decision (%s), never four-eyes for another rule', async (owner, text) => {
    installFetch([GM], { decide: () => json({ code: 'work_decision_rejected', ownerCode: owner }, 422) })
    await renderAt(REVERSALS)
    const row = await rowOf(GM_PROPOSAL)
    await userEvent.click(within(row).getByRole('button', { name: T.approve }))
    const refused = (await within(row).findByTestId('gm-journal-refused')).textContent
    expect(refused).toContain(text)
    if (text !== T.excludedRefused) expect(refused).not.toContain(T.excludedRefused)
  })

  it('closes only the row whose preview answers 503: no button there, the list and the other rows stay', async () => {
    installFetch([GM], {
      inbox: () => json(gmInbox([gmInboxItem(GM_JOURNAL_REVERSAL_KIND, GM_PROPOSAL), gmInboxItem(GM_JOURNAL_REVERSAL_KIND, SECOND)],
        [gmInboxSource(GM_JOURNAL_REVERSAL_KIND)])),
      preview: (k, i) => i === GM_PROPOSAL ? json({ code: 'unavailable' }, 503) : json(gmPreview(k, i)),
    })
    await renderAt(REVERSALS)
    const broken = await rowOf(GM_PROPOSAL)
    const fine = await rowOf(SECOND)
    expect(broken.dataset.preview).toBe('unavailable')
    expect(within(broken).getByText(T.previewUnavailable)).toBeTruthy()
    expect(within(broken).queryByRole('button')).toBeNull()
    expect(within(fine).getByRole('button', { name: T.approve })).toBeTruthy()
    expect(document.querySelector('[data-testid="work-approvals-closed"]')).toBeNull()
  })

  it('points an unreadable reversal row to the General Manager screen, and a draft row only to its own page', async () => {
    installFetch([GM, ACCOUNTING_CAPABILITY.normalDraftDetail, ACCOUNTING_CAPABILITY.journalReversalApprove],
      { preview: () => json({ code: 'unavailable' }, 503) })
    await renderAt(REVERSALS)
    const reversal = await rowOf(GM_PROPOSAL)
    const pointer = within(reversal).getByTestId('gm-journal-row-pointer')
    expect(pointer.textContent).toContain(T.previewUnavailableReversalPointer)
    expect(within(pointer).getByRole('link', { name: T.previewUnavailableReversalLink }).getAttribute('href'))
      .toBe('/muhasebe/genel-mudur-ters-kayit-onaylari')
    cleanup()
    installFetch([GM, ACCOUNTING_CAPABILITY.normalDraftDetail], { preview: () => json({ code: 'unavailable' }, 503) })
    await renderAt(DRAFTS)
    const draft = await rowOf(GM_DRAFT)
    const draftPointer = within(draft).getByTestId('gm-journal-row-pointer')
    expect(draftPointer.textContent).toContain(T.previewUnavailableDraftPointer)
    expect(within(draftPointer).getAllByRole('link').map((link) => link.getAttribute('href'))).toEqual([`/muhasebe/normal-fisler/${GM_DRAFT}`])
    expect(within(draft).queryByRole('button')).toBeNull()
  })

  it('closes only the row whose preview is broken (malformed answer)', async () => {
    installFetch([GM], { preview: (k, i) => json({ ...gmPreview(k, i), extra: true }) })
    await renderAt(REVERSALS)
    const row = await rowOf(GM_PROPOSAL)
    expect(row.dataset.preview).toBe('unavailable')
    expect(within(row).queryByRole('button')).toBeNull()
  })

  it('shows the list unavailable when the inbox source of the kind is not Ready', async () => {
    installFetch([GM], { inbox: () => json(gmInbox([], [gmInboxSource(GM_JOURNAL_REVERSAL_KIND, 'Unavailable')])) })
    await renderAt(REVERSALS)
    await waitFor(() => expect(document.querySelector('[data-state="service-unavailable"]')).not.toBeNull(), { timeout: 5000 })
    expect(document.querySelector('tr[data-approval-id]')).toBeNull()
  })

  it('opens the detail of a record with the same facts and decision', async () => {
    installFetch([GM])
    await renderAt(`/onaylarim/${GM_JOURNAL_REVERSAL_KIND}/${GM_PROPOSAL}`)
    const facts = await screen.findByTestId('gm-journal-facts', undefined, { timeout: 5000 })
    expect(within(facts).getByText(/1\.234,50/)).toBeTruthy()
    expect(screen.getByRole('button', { name: T.approve })).toBeTruthy()
    expect(screen.getByRole('link', { name: T.openReversals }).getAttribute('href')).toBe('/muhasebe/genel-mudur-ters-kayit-onaylari')
  })
})
