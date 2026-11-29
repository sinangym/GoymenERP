import { cleanup, render, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { createMemoryRouter, MemoryRouter, RouterProvider } from 'react-router'
import { QueryClient } from '@tanstack/react-query'
import { ShellProvider } from '../shell/ShellProvider'
import { AppShell } from '../shell/AppShell'
import { COMPANY_A, IDENTITY, installFetch, json } from '../settings/testHarness'
import { ExceptionHome, ExceptionSection } from './ExceptionHome'
import { EXCEPTION_HOME_TEXT as T } from './exceptionHomeText'

afterEach(() => { cleanup(); vi.unstubAllGlobals(); vi.restoreAllMocks(); sessionStorage.clear(); Object.assign(IDENTITY, { authenticationSessionBinding: null }) })
describe('WP10 exception home', () => {
  it('honestly shows unavailable and forbidden sources without any zero counter', () => {
    render(<MemoryRouter><ExceptionSection title={T.orphans} section={{ state: 'Forbidden', knownCount: null, timingUnknownCount: null, hasMore: false, items: [] }}/>
      <ExceptionSection title={T.tasks} section={{ state: 'Unavailable', knownCount: null, timingUnknownCount: null, hasMore: false, items: [] }}/></MemoryRouter>)
    expect(screen.getByText(T.forbidden)).toBeTruthy()
    expect(screen.getByText(T.unavailable)).toBeTruthy()
    expect(screen.queryByText(T.count, { exact: false })).toBeNull()
    expect(screen.queryByRole('link')).toBeNull()
  })
  it('labels bounded counts and unknown calendar separately, and only links actual native owner records', () => {
    render(<MemoryRouter><ExceptionSection title={T.approvals} section={{ state: 'Partial', knownCount: 1, timingUnknownCount: 2, hasMore: true,
      items: [{ kind: 'sales.order-draft.v1', itemId: 'cccccccc-0000-4000-8000-000000000001', title: 'SENTETIK sipariş',
        link: '/onaylarim/sales.order-draft.v1/cccccccc-0000-4000-8000-000000000001', dueAtUtc: '2026-11-28T09:00:00Z', ruleVersion: '7',
        awaitingPermission: 'sales.orders.approve', sourceVersion: null }] }}/></MemoryRouter>)
    expect(screen.getByText(T.partial)).toBeTruthy()
    expect(screen.getByText(`${T.unknown} 2`)).toBeTruthy()
    expect(screen.getByRole('link', { name: T.next }).getAttribute('href')).toContain('/onaylarim/sales.order-draft.v1/')
    expect(screen.queryByRole('button')).toBeNull()
  })
  it('uses current company native read and preserves the default closed flag instead of empty success', async () => {
    const closed = { state: 'Disabled', knownCount: null, hasMore: false, timingUnknownCount: null, items: [] }
    const calls = installFetch({ capabilities: [], respond: url => url.endsWith('/work/exception-home')
      ? json({ companyId: COMPANY_A, state: 'Disabled', generatedAtUtc: '2026-11-29T09:00:00Z', overdueApprovals: closed, orphanedApprovals: closed, overdueTasks: closed }) : undefined })
    const router = createMemoryRouter([{ path: '/', element: <AppShell/>, children: [{ index: true, element: <ExceptionHome/> }] }])
    const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } })
    render(<ShellProvider queryClient={client}><RouterProvider router={router}/></ShellProvider>)
    await screen.findByText(T.disabled)
    const section = screen.getByRole('heading', { name: T.heading }).parentElement!
    expect(within(section).queryByText(T.count, { exact: false })).toBeNull()
    const read = calls.find(call => call.url.endsWith('/work/exception-home'))!
    expect(read.headers['X-Company-Id']).toBe(COMPANY_A)
    expect(read.method).toBe('GET')
    expect(calls.some(call => call.method !== 'GET')).toBe(false)
  })
})
