/**
 * İP-15 / FNS-D142 component cases — Ayarlar > Organizasyon > Çalışanlar (ORG-07; Sinan #1189 7874130749).
 *
 * COMPONENT/DOM EVIDENCE ONLY: `fetch` is stubbed with SENTETIK fixtures; the real API, SQL and audit are the backend's
 * Organization employee tests. Established here: the states (loading, empty with no suggested value, unavailable with
 * retry, an off-contract answer, an ungranted route), what is SENT (company header, Idempotency-Key, exact body with the
 * expected version, the picked user), the user picker (search, pick, unlink, unavailable), invalid input held back, the
 * same key on retry after an unknown outcome, and the stale refusal that closes the form and re-reads.
 */

import { afterEach, describe, expect, it, vi } from 'vitest'
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient } from '@tanstack/react-query'
import { RouterProvider, createMemoryRouter } from 'react-router'
import { ShellProvider } from '../shell/ShellProvider'
import { AppShell } from '../shell/AppShell'
import { COMPANY_A, IDENTITY, commands, installFetch, json, noContent, problem } from '../settings/testHarness'
import { organizationRoutes } from './organizationRoutes'
import { ORGANIZATION_CAPABILITY } from './capabilities'
import { EMPLOYEE_TEXT as T, employeeRefusalText } from './employeeText'

const PATH = '/ayarlar/organizasyon/calisanlar'
const EMPLOYEE = 'dddddddd-0000-4000-8000-00000000003a'
const USER = 'dddddddd-0000-4000-8000-00000000003b'

function reset() {
  vi.unstubAllGlobals()
  document.body.innerHTML = ''
}

afterEach(reset)

function renderAt(path: string) {
  const router = createMemoryRouter([{ path: '/', element: <AppShell />, children: organizationRoutes }], { initialEntries: [path] })
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } })
  render(
    <ShellProvider queryClient={queryClient}>
      <RouterProvider router={router} />
    </ShellProvider>,
  )
}

const isList = (url: string, init: RequestInit | undefined) => (init?.method ?? 'GET') === 'GET' && url.endsWith('/organization/employees')
const isUsers = (url: string, init: RequestInit | undefined) =>
  (init?.method ?? 'GET') === 'GET' && url.includes('/organization/employees/user-choices')
const isCreate = (url: string, init: RequestInit | undefined) => init?.method === 'POST' && url.endsWith('/organization/employees')
const isVersion = (url: string, init: RequestInit | undefined) =>
  init?.method === 'POST' && /\/organization\/employees\/[0-9a-f-]+\/versions$/.test(url)

const employee = () => ({
  id: EMPLOYEE,
  code: 'SOF-01',
  name: 'SENTETIK Şoför',
  userId: USER,
  userDisplayName: 'SENTETIK Kullanıcı',
  active: true,
  version: '2',
  recordedBy: IDENTITY.userId,
  recordedAtUtc: '2026-12-19T09:00:00+00:00',
})

function install(respond: (url: string, init: RequestInit | undefined) => Response | Promise<Response> | undefined) {
  return installFetch({ capabilities: [ORGANIZATION_CAPABILITY.employees], respond })
}

describe('Employees — reads', () => {
  it('shows the loading state while the read is open', async () => {
    install((url, init) => (isList(url, init) ? new Promise<Response>(() => undefined) : undefined))
    renderAt(PATH)
    await waitFor(() => expect(document.querySelector('[data-state="initial-loading"]')).not.toBeNull())
  })

  it('reads with the company header and shows code, name, linked user and status', async () => {
    const recorded = install((url, init) =>
      isList(url, init) ? json({ employees: [employee(), { ...employee(), id: 'dddddddd-0000-4000-8000-00000000003c', code: 'MUH-01', userId: null, userDisplayName: null, active: false }] }) : undefined,
    )
    renderAt(PATH)
    const table = await screen.findByRole('table', { name: T.caption })
    const row = within(table).getByText('SOF-01').closest('tr') as HTMLTableRowElement
    expect(within(row).getByText('SENTETIK Kullanıcı')).toBeTruthy()
    expect(within(row).getByText(T.active)).toBeTruthy()
    const other = within(table).getByText('MUH-01').closest('tr') as HTMLTableRowElement
    expect(within(other).getByText(T.inactive)).toBeTruthy()
    const reads = recorded.filter((request) => request.url.includes('/organization/employees'))
    expect(reads).toHaveLength(1)
    expect(reads[0].headers['X-Company-Id']).toBe(COMPANY_A)
    expect(commands(recorded)).toEqual([])
  })

  it('says a linked user whose name could not be read is still linked', async () => {
    install((url, init) => (isList(url, init) ? json({ employees: [{ ...employee(), userDisplayName: null }] }) : undefined))
    renderAt(PATH)
    expect(await screen.findByText(T.userNameUnavailable)).toBeTruthy()
  })

  it('says an empty list is empty and suggests nothing', async () => {
    install((url, init) => (isList(url, init) ? json({ employees: [] }) : undefined))
    renderAt(PATH)
    expect(await screen.findByText(T.empty)).toBeTruthy()
  })

  it('offers a retry when the source is unavailable', async () => {
    const user = userEvent.setup()
    let reads = 0
    install((url, init) => {
      if (!isList(url, init)) return undefined
      reads += 1
      return reads === 1 ? problem(503, { code: 'organization_employee_unavailable' }) : json({ employees: [employee()] })
    })
    renderAt(PATH)
    await user.click(await screen.findByRole('button', { name: 'Tekrar dene' }))
    expect(await screen.findByRole('table', { name: T.caption })).toBeTruthy()
  })

  it('shows nothing of an off-contract answer', async () => {
    const good = employee()
    for (const body of [
      { employees: [{ ...good, code: 'sof 1' }] },
      { employees: [{ ...good, active: 'true' }] },
      { employees: [{ ...good, phone: '000' }] },
      { employees: [good, { ...good, id: 'dddddddd-0000-4000-8000-00000000003d' }] },
      { employees: [{ ...good, version: 2 }] },
      { employees: [{ ...good, userId: null }] },
    ]) {
      install((url, init) => (isList(url, init) ? json(body) : undefined))
      renderAt(PATH)
      await waitFor(() => expect(document.querySelector('[data-state="malformed-response"]')).not.toBeNull())
      reset()
    }
  })

  it('an ungranted screen calls nothing', async () => {
    const recorded = installFetch({ capabilities: [ORGANIZATION_CAPABILITY.companyTaxId], respond: () => json({ employees: [] }) })
    renderAt(PATH)
    await waitFor(() => expect(recorded.some((request) => request.url.endsWith('/shell/capabilities'))).toBe(true))
    await new Promise((resolve) => setTimeout(resolve, 20))
    expect(recorded.some((request) => request.url.includes('/organization/employees'))).toBe(false)
  })
})

describe('Employees — commands', () => {
  it('adds an employee from empty fields with a picked user and sends exactly that', async () => {
    const user = userEvent.setup()
    const recorded = install((url, init) => {
      if (isList(url, init)) return json({ employees: [] })
      if (isUsers(url, init)) return json({ users: [{ id: USER, displayName: 'SENTETIK Kullanıcı' }], hasMore: true })
      return isCreate(url, init) ? noContent() : undefined
    })
    renderAt(PATH)
    await user.click(await screen.findByRole('button', { name: T.add }))
    const code = screen.getByLabelText(T.codeLabel, { exact: false }) as HTMLInputElement
    expect(code.value).toBe('')
    expect(screen.getByText(T.userNone)).toBeTruthy()
    await user.type(code, 'SOF-01')
    await user.type(screen.getByLabelText(T.nameLabel, { exact: false }), '  SENTETIK Şoför  ')
    await user.type(screen.getByLabelText(T.userSearchLabel, { exact: false }), 'SENTETIK')
    await user.click(screen.getByRole('button', { name: T.userSearch }))
    expect(await screen.findByText(T.userHasMore)).toBeTruthy()
    await user.click(screen.getByRole('button', { name: `SENTETIK Kullanıcı: ${T.userPick}` }))
    expect(screen.getByText(T.userSelected('SENTETIK Kullanıcı'))).toBeTruthy()
    await user.type(screen.getByLabelText(T.reasonLabel, { exact: false }), 'SENTETIK işe giriş')
    await user.click(screen.getByRole('button', { name: T.save }))

    expect(await screen.findByText(T.saved)).toBeTruthy()
    const search = recorded.find((request) => request.url.includes('/user-choices'))
    expect(search?.url).toMatch(/\/organization\/employees\/user-choices\?query=SENTETIK$/)
    expect(search?.headers['X-Company-Id']).toBe(COMPANY_A)
    const [command] = commands(recorded)
    expect(command.url).toMatch(/\/organization\/employees$/)
    expect(command.body).toEqual({ code: 'SOF-01', name: 'SENTETIK Şoför', userId: USER, reason: 'SENTETIK işe giriş' })
    expect(command.headers['X-Company-Id']).toBe(COMPANY_A)
    expect(command.headers['Idempotency-Key']).toMatch(/.+/)
  })

  it('holds back a bad code and says the user list is unavailable without blocking the form', async () => {
    const user = userEvent.setup()
    const recorded = install((url, init) => {
      if (isList(url, init)) return json({ employees: [] })
      return isUsers(url, init) ? problem(503, { code: 'organization_employee_unavailable' }) : undefined
    })
    renderAt(PATH)
    await user.click(await screen.findByRole('button', { name: T.add }))
    await user.type(screen.getByLabelText(T.codeLabel, { exact: false }), 'sof 1')
    expect(await screen.findByText(T.codeError)).toBeTruthy()
    await user.click(screen.getByRole('button', { name: T.userSearch }))
    expect(await screen.findByText(T.userSearchFailed)).toBeTruthy()
    await user.type(screen.getByLabelText(T.nameLabel, { exact: false }), 'SENTETIK')
    await user.type(screen.getByLabelText(T.reasonLabel, { exact: false }), 'SENTETIK')
    await user.click(screen.getByRole('button', { name: T.save }))
    expect(commands(recorded)).toEqual([])
  })

  it('shows the server refusal for a user linked elsewhere', async () => {
    const user = userEvent.setup()
    install((url, init) => {
      if (isList(url, init)) return json({ employees: [] })
      if (isUsers(url, init)) return json({ users: [{ id: USER, displayName: 'SENTETIK Kullanıcı' }], hasMore: false })
      return isCreate(url, init) ? problem(409, { code: 'organization_employee_user_already_linked' }) : undefined
    })
    renderAt(PATH)
    await user.click(await screen.findByRole('button', { name: T.add }))
    await user.type(screen.getByLabelText(T.codeLabel, { exact: false }), 'SOF-02')
    await user.type(screen.getByLabelText(T.nameLabel, { exact: false }), 'SENTETIK')
    await user.click(screen.getByRole('button', { name: T.userSearch }))
    await user.click(await screen.findByRole('button', { name: `SENTETIK Kullanıcı: ${T.userPick}` }))
    await user.type(screen.getByLabelText(T.reasonLabel, { exact: false }), 'SENTETIK')
    await user.click(screen.getByRole('button', { name: T.save }))
    expect(await screen.findByText(employeeRefusalText(409, 'organization_employee_user_already_linked'))).toBeTruthy()
  })

  it('deactivates and unlinks with the stored version and keeps the same key for a retry after an unknown outcome', async () => {
    const user = userEvent.setup()
    let attempts = 0
    const recorded = install((url, init) => {
      if (isList(url, init)) return json({ employees: [employee()] })
      if (!isVersion(url, init)) return undefined
      attempts += 1
      return attempts === 1 ? problem(503) : noContent({ 'Idempotency-Replayed': 'true' })
    })
    renderAt(PATH)
    await user.click(await screen.findByRole('button', { name: `SOF-01: ${T.edit}` }))
    expect((screen.getByLabelText(T.nameLabel, { exact: false }) as HTMLInputElement).value).toBe('SENTETIK Şoför')
    expect(screen.getByText(T.userSelected('SENTETIK Kullanıcı'))).toBeTruthy()
    await user.click(screen.getByRole('button', { name: T.userUnlink }))
    await user.click(screen.getByLabelText(T.activeLabel))
    await user.type(screen.getByLabelText(T.reasonLabel, { exact: false }), 'SENTETIK ayrılış')
    await user.click(screen.getByRole('button', { name: T.save }))
    expect(await screen.findByText(T.unknownOutcome)).toBeTruthy()
    await user.click(screen.getByRole('button', { name: T.retrySame }))
    expect(await screen.findByText(T.savedReplay)).toBeTruthy()

    const sent = commands(recorded)
    expect(sent).toHaveLength(2)
    expect(sent[1].headers['Idempotency-Key']).toBe(sent[0].headers['Idempotency-Key'])
    expect(sent[0].url).toMatch(new RegExp(`/organization/employees/${EMPLOYEE}/versions$`))
    expect(sent[0].body).toEqual({ expectedVersion: '2', name: 'SENTETIK Şoför', userId: null, active: false, reason: 'SENTETIK ayrılış' })
  })

  it('closes the form and reads again after a version conflict', async () => {
    const user = userEvent.setup()
    let reads = 0
    install((url, init) => {
      if (isList(url, init)) {
        reads += 1
        return json({ employees: [employee()] })
      }
      return isVersion(url, init) ? problem(409, { code: 'organization_employee_version_conflict' }) : undefined
    })
    renderAt(PATH)
    await user.click(await screen.findByRole('button', { name: `SOF-01: ${T.edit}` }))
    await user.type(screen.getByLabelText(T.reasonLabel, { exact: false }), 'SENTETIK')
    await user.click(screen.getByRole('button', { name: T.save }))
    expect(await screen.findByText(T.staleReloaded)).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.save })).toBeNull()
    await waitFor(() => expect(reads).toBeGreaterThanOrEqual(2))
  })
})
