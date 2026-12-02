import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { QueryClient } from '@tanstack/react-query'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { ShellProvider } from '../shell/ShellProvider'
import { AppShell } from '../shell/AppShell'
import { COMPANY_A, COMPANY_B, IDENTITY, installFetch, json, problem } from '../settings/testHarness'
import { PURCHASING_CAPABILITY } from '../purchasing/capabilities'
import { OwnerFollowUpsSection } from './OwnerFollowUpsSection'
import { OWNER_FOLLOW_UP_TEXT as T } from './ownerFollowUpText'
import { decodeOwnerFollowUps, OWNER_FOLLOW_UP_PATH } from './ownerFollowUpApi'

const invoiceId = 'e1430000-0000-4000-8000-000000000001'
const lineId = 'e1430000-0000-4000-8000-000000000002'
const acceptanceId = 'e1430000-0000-4000-8000-000000000003'
const acceptanceLineId = 'e1430000-0000-4000-8000-000000000004'
const item = { invoiceId, invoiceLineId: lineId, invoiceVersion: '9007199254740993', invoiceLineNumber: 1,
  invoiceNumber: 'SENTETIK-NOPO', acceptanceId, acceptanceLineId, acceptanceVersion: '9223372036854775807', recordedAtUtc: '2026-11-28T18:00:00Z' }
const page = { companyId: COMPANY_A, items: [item], nextCursor: null }
function mount() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0, staleTime: 0 } } })
  const router = createMemoryRouter([{ path: '/', element: <AppShell />, children: [{ path: 'follow-up-test',
    element: <><p>SENTETIK normal Work</p><OwnerFollowUpsSection /></> }] }], { initialEntries: ['/follow-up-test'] })
  render(<ShellProvider queryClient={client}><RouterProvider router={router} /></ShellProvider>)
}
afterEach(() => { cleanup(); vi.unstubAllGlobals(); vi.restoreAllMocks(); sessionStorage.clear(); Object.assign(IDENTITY, { authenticationSessionBinding: null }) })

describe('approval-free owner follow-up wire', () => {
  it('retains versions as exact text and permits an empty bounded continuation page', () => {
    expect(decodeOwnerFollowUps(page, COMPANY_A)?.items[0].invoiceVersion).toBe('9007199254740993')
    expect(decodeOwnerFollowUps(page, COMPANY_A)?.items[0].acceptanceVersion).toBe('9223372036854775807')
    expect(decodeOwnerFollowUps({ ...page, items: [], nextCursor: 'c291cmNl' }, COMPANY_A)?.nextCursor).toBe('c291cmNl')
  })
  it.each([
    { companyId: COMPANY_B }, { items: [{ ...item, invoiceVersion: 9007199254740993 }] },
    { items: [{ ...item, invoiceVersion: '9223372036854775808' }] }, { items: [{ ...item, amount: '100' }] },
    { items: [{ ...item, assigneeUserId: acceptanceId }] }, { items: [{ ...item, recordedAtUtc: '2026-02-30T18:00:00Z' }] },
    { items: [item, item] }, { items: [{ ...item, invoiceLineNumber: 0 }] }, { nextCursor: 'fake cursor' },
    { dueAtUtc: null },
  ])('rejects foreign, lossy, duplicated or broadened owner data %#', delta => {
    expect(decodeOwnerFollowUps({ ...page, ...delta }, COMPANY_A)).toBeNull()
  })
})
it('shows current owner work and only an already-authorized native invoice link without a mutation', async () => {
  const calls = installFetch({ capabilities: [PURCHASING_CAPABILITY.invoiceDetail], respond: url => url.endsWith(OWNER_FOLLOW_UP_PATH) ? json(page) : undefined })
  mount()
  const region = await screen.findByRole('region', { name: T.heading })
  await within(region).findByText(item.invoiceNumber + ' · ' + T.line + ' 1')
  expect(within(region).getByRole('link', { name: T.open }).getAttribute('href')).toBe(`/satinalma/faturalar/${invoiceId}`)
  expect(within(region).getByText(new RegExp(item.invoiceVersion))).toBeTruthy()
  expect(within(region).queryByText(/TL|Öde|Onayla|Tamamla/)).toBeNull()
  expect(calls.filter(call => call.url.endsWith(OWNER_FOLLOW_UP_PATH))).toHaveLength(1)
  expect(calls.find(call => call.url.endsWith(OWNER_FOLLOW_UP_PATH))!.headers['X-Company-Id']).toBe(COMPANY_A)
  expect(calls.some(call => call.method === 'POST')).toBe(false)
})
it('keeps genuine Decide-only information while withholding the general invoice link without its capability', async () => {
  installFetch({ capabilities: [], respond: url => url.endsWith(OWNER_FOLLOW_UP_PATH) ? json(page) : undefined }); mount()
  await screen.findByText(T.noInvoiceAccess)
  expect(screen.queryByRole('link', { name: T.open })).toBeNull()
  expect(screen.getByText('SENTETIK normal Work')).toBeTruthy()
})
it('removes previously displayed work on late 403 without disabling normal Work', async () => {
  let reads = 0
  installFetch({ capabilities: [], respond: url => url.endsWith(OWNER_FOLLOW_UP_PATH) ? ++reads === 1 ? json(page) : problem(403) : undefined }); mount()
  await screen.findByText(T.noInvoiceAccess)
  fireEvent.click(screen.getByRole('button', { name: T.refresh }))
  await waitFor(() => expect(screen.queryByRole('region', { name: T.heading })).toBeNull())
  expect(screen.getByText('SENTETIK normal Work')).toBeTruthy()
  expect(screen.queryByText(item.invoiceNumber)).toBeNull()
})
it('keeps an empty filtered page distinct and sends the original opaque continuation cursor', async () => {
  const calls = installFetch({ capabilities: [], respond: url => url.endsWith(OWNER_FOLLOW_UP_PATH)
    ? json({ ...page, items: [], nextCursor: 'c291cmNl' }) : url.includes(`${OWNER_FOLLOW_UP_PATH}?cursor=`) ? json(page) : undefined }); mount()
  await screen.findByText(T.emptyPage); expect(screen.queryByText(T.empty)).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: T.next })); await screen.findByText(T.noInvoiceAccess)
  expect(calls.some(call => call.url.endsWith(`${OWNER_FOLLOW_UP_PATH}?cursor=c291cmNl`))).toBe(true)
  expect(calls.some(call => call.method === 'POST')).toBe(false)
})
it('shows source failure independently and supports fresh owner reload', async () => {
  let reads = 0
  installFetch({ capabilities: [], respond: url => url.endsWith(OWNER_FOLLOW_UP_PATH) ? ++reads === 1 ? problem(503) : json({ ...page, items: [] }) : undefined }); mount()
  await waitFor(() => expect(document.querySelector('[data-state="service-unavailable"]')).not.toBeNull())
  expect(screen.getByText('SENTETIK normal Work')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: T.refresh })); await screen.findByText(T.empty)
})
