/**
 * İP-15 / FNS-D145 component cases — Ayarlar > Masraf merkezleri.
 *
 * COMPONENT/DOM EVIDENCE ONLY: `fetch` is stubbed with SENTETIK fixtures; the real API, SQL and audit are the backend's
 * Settings cost center tests. What these cases establish: the states (loading, empty with no suggested row, unavailable with
 * retry, an off-contract answer, an ungranted route), what is SENT (company header, Idempotency-Key, the exact body with the
 * level, parent and expected version), invalid input held back, the same key on a retry after an unknown outcome, the replay
 * notice, the stale refusal that closes the form and re-reads, and a "department has active lines" refusal kept in the form.
 */

import { afterEach, describe, expect, it, vi } from 'vitest'
import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { COMPANY_A, IDENTITY, commands, installFetch, json, noContent, problem, renderAt } from './testHarness'
import { SETTINGS_CAPABILITY } from './capabilities'
import { COST_CENTER_DEPARTMENT_KIND_LABEL, COST_CENTER_TEXT as T } from './costCenterText'

const PATH = '/ayarlar/masraf-merkezleri'
const DEPT = 'cccccccc-0000-4000-8000-00000000001a'
const LINE = 'cccccccc-0000-4000-8000-00000000001b'
const DEPT_2 = 'cccccccc-0000-4000-8000-00000000001c'

function reset() {
  vi.unstubAllGlobals()
  document.body.innerHTML = ''
}

afterEach(reset)

const isRead = (url: string, init: RequestInit | undefined) =>
  (init?.method ?? 'GET') === 'GET' && url.endsWith('/settings/cost-centers')
const isCreate = (url: string, init: RequestInit | undefined) => init?.method === 'POST' && url.endsWith('/settings/cost-centers')
const isVersion = (url: string, init: RequestInit | undefined) =>
  init?.method === 'POST' && /\/settings\/cost-centers\/[0-9a-f-]+\/versions$/.test(url)

function row(id: string, level: 'Department' | 'Line', parentId: string | null, code: string, name: string, active = true, version = '1') {
  const departmentKind = level === 'Department' ? (code === 'URETIM' ? 'Production' : 'Management') : null
  return { id, level, departmentKind, parentId, code, name, active, version, recordedBy: IDENTITY.userId, recordedAtUtc: '2026-12-19T09:00:00+00:00' }
}

const view = () => ({
  costCenters: [
    row(DEPT, 'Department', null, 'URETIM', 'SENTETIK Üretim', true, '2'),
    row(LINE, 'Line', DEPT, 'HAT-1', 'SENTETIK Hat 1'),
    row(DEPT_2, 'Department', null, 'YONETIM', 'SENTETIK Yönetim', false),
  ],
})

function install(respond: (url: string, init: RequestInit | undefined) => Response | Promise<Response> | undefined) {
  return installFetch({ capabilities: [SETTINGS_CAPABILITY.costCenters], respond })
}

describe('Cost centers — reads', () => {
  it('shows the loading state while the read is open', async () => {
    install((url, init) => (isRead(url, init) ? new Promise<Response>(() => undefined) : undefined))
    renderAt(PATH)
    await waitFor(() => expect(document.querySelector('[data-state="initial-loading"]')).not.toBeNull())
  })

  it('reads with the company header and shows departments with their lines', async () => {
    const recorded = install((url, init) => (isRead(url, init) ? json(view()) : undefined))
    renderAt(PATH)

    expect(await screen.findByRole('heading', { name: T.title })).toBeTruthy()
    const table = await screen.findByRole('table', { name: T.caption })
    const dept = within(table).getByText('URETIM').closest('tr') as HTMLTableRowElement
    expect(within(dept).getByText(T.departmentOf(COST_CENTER_DEPARTMENT_KIND_LABEL.Production))).toBeTruthy()
    expect(within(dept).getByText(T.active)).toBeTruthy()
    const line = within(table).getByText('HAT-1').closest('tr') as HTMLTableRowElement
    expect(within(line).getByText(T.lineOf('URETIM'))).toBeTruthy()
    const inactive = within(table).getByText('YONETIM').closest('tr') as HTMLTableRowElement
    expect(within(inactive).getByText(T.inactive)).toBeTruthy()
    // A line can be added only under an active department.
    expect(within(dept).getByRole('button', { name: `URETIM: ${T.addLine}` })).toBeTruthy()
    expect(within(inactive).queryByRole('button', { name: `YONETIM: ${T.addLine}` })).toBeNull()

    const reads = recorded.filter((request) => request.url.includes('/settings/cost-centers'))
    expect(reads).toHaveLength(1)
    expect(reads[0].headers['X-Company-Id']).toBe(COMPANY_A)
    expect(commands(recorded)).toEqual([])
  })

  it('says an empty list is empty and suggests nothing', async () => {
    install((url, init) => (isRead(url, init) ? json({ costCenters: [] }) : undefined))
    renderAt(PATH)
    expect(await screen.findByText(T.empty)).toBeTruthy()
    expect(screen.queryByRole('table')).toBeNull()
  })

  it('offers a retry when the source is unavailable, and reads again on it', async () => {
    const user = userEvent.setup()
    let reads = 0
    install((url, init) => {
      if (!isRead(url, init)) return undefined
      reads += 1
      return reads === 1 ? problem(503, { code: 'settings_provider_unavailable' }) : json(view())
    })
    renderAt(PATH)
    await user.click(await screen.findByRole('button', { name: 'Tekrar dene' }))
    expect(await screen.findByRole('table', { name: T.caption })).toBeTruthy()
  })

  it('shows nothing of an off-contract answer', async () => {
    const good = view().costCenters
    const offContract = [
      { costCenters: [good[1], good[0]] },
      { costCenters: [good[0], { ...good[1], parentId: null }] },
      { costCenters: [{ ...good[0], parentId: LINE }] },
      { costCenters: [good[0], { ...good[1], parentId: LINE }] },
      { costCenters: [good[0], { ...good[1], code: 'URETIM' }] },
      { costCenters: [good[0], { ...good[1], id: DEPT }] },
      { costCenters: [{ ...good[0], level: 'Division' }] },
      { costCenters: [{ ...good[0], departmentKind: null }, good[1]] },
      { costCenters: [{ ...good[0], departmentKind: 'Bakim' }, good[1]] },
      { costCenters: [good[0], { ...good[1], departmentKind: 'Sales' }] },
      { costCenters: [{ ...good[0], version: 2 }] },
      { costCenters: [{ ...good[0], extra: true }] },
      { costCenters: good, seeded: true },
    ]
    for (const body of offContract) {
      install((url, init) => (isRead(url, init) ? json(body) : undefined))
      renderAt(PATH)
      await waitFor(() => expect(document.querySelector('[data-state="malformed-response"]')).not.toBeNull())
      expect(screen.queryByRole('table', { name: T.caption })).toBeNull()
      reset()
    }
  })

  it('an ungranted screen calls nothing', async () => {
    const recorded = installFetch({ capabilities: [SETTINGS_CAPABILITY.purchasingReferenceLists], respond: () => json(view()) })
    renderAt(PATH)
    await waitFor(() => expect(recorded.some((request) => request.url.endsWith('/shell/capabilities'))).toBe(true))
    await new Promise((resolve) => setTimeout(resolve, 20))
    expect(recorded.some((request) => request.url.includes('/settings/cost-centers'))).toBe(false)
  })
})

describe('Cost centers — commands', () => {
  it('adds a department from empty fields and sends exactly what was typed', async () => {
    const user = userEvent.setup()
    let reads = 0
    const recorded = install((url, init) => {
      if (isRead(url, init)) {
        reads += 1
        return json({ costCenters: [] })
      }
      return isCreate(url, init) ? noContent() : undefined
    })
    renderAt(PATH)

    await user.click(await screen.findByRole('button', { name: T.addDepartment }))
    const code = screen.getByLabelText(T.codeLabel, { exact: false }) as HTMLInputElement
    expect(code.value).toBe('')
    const kind = screen.getByLabelText(T.kindLabel, { exact: false }) as HTMLSelectElement
    expect(kind.value).toBe('')
    await user.type(code, 'URETIM')
    await user.type(screen.getByLabelText(T.nameLabel, { exact: false }), '  SENTETIK Üretim  ')
    await user.selectOptions(kind, 'Production')
    await user.type(screen.getByLabelText(T.reasonLabel, { exact: false }), '  SENTETIK gerekçe  ')
    await user.click(screen.getByRole('button', { name: T.save }))

    expect(await screen.findByText(T.saved)).toBeTruthy()
    const [command] = commands(recorded)
    expect(command.url).toMatch(/\/settings\/cost-centers$/)
    expect(command.body).toEqual({
      level: 'Department',
      departmentKind: 'Production',
      parentId: null,
      code: 'URETIM',
      name: 'SENTETIK Üretim',
      reason: 'SENTETIK gerekçe',
    })
    expect(command.headers['X-Company-Id']).toBe(COMPANY_A)
    expect(command.headers['Idempotency-Key']).toMatch(/.+/)
    await waitFor(() => expect(reads).toBeGreaterThanOrEqual(2))
  })

  it('holds back a department without a kind and proposes none', async () => {
    const user = userEvent.setup()
    const recorded = install((url, init) => (isRead(url, init) ? json({ costCenters: [] }) : undefined))
    renderAt(PATH)
    await user.click(await screen.findByRole('button', { name: T.addDepartment }))
    await user.type(screen.getByLabelText(T.codeLabel, { exact: false }), 'URETIM')
    await user.type(screen.getByLabelText(T.nameLabel, { exact: false }), 'SENTETIK Üretim')
    await user.type(screen.getByLabelText(T.reasonLabel, { exact: false }), 'SENTETIK')
    const form = screen.getByRole('button', { name: T.save }).closest('form') as HTMLFormElement
    form.noValidate = true
    await user.click(screen.getByRole('button', { name: T.save }))
    expect(await screen.findByText(T.kindError)).toBeTruthy()
    expect(commands(recorded)).toEqual([])
  })

  it('adds a line under its department', async () => {
    const user = userEvent.setup()
    const recorded = install((url, init) => (isRead(url, init) ? json(view()) : isCreate(url, init) ? noContent() : undefined))
    renderAt(PATH)

    await user.click(await screen.findByRole('button', { name: `URETIM: ${T.addLine}` }))
    expect(screen.getByRole('heading', { name: T.addLineHeading('URETIM') })).toBeTruthy()
    await user.type(screen.getByLabelText(T.codeLabel, { exact: false }), 'HAT-2')
    await user.type(screen.getByLabelText(T.nameLabel, { exact: false }), 'SENTETIK Hat 2')
    await user.type(screen.getByLabelText(T.reasonLabel, { exact: false }), 'SENTETIK')
    await user.click(screen.getByRole('button', { name: T.save }))

    expect(await screen.findByText(T.saved)).toBeTruthy()
    expect(commands(recorded)[0].body).toEqual({
      level: 'Line',
      departmentKind: null,
      parentId: DEPT,
      code: 'HAT-2',
      name: 'SENTETIK Hat 2',
      reason: 'SENTETIK',
    })
  })

  it('holds back an invalid code', async () => {
    const user = userEvent.setup()
    const recorded = install((url, init) => (isRead(url, init) ? json({ costCenters: [] }) : undefined))
    renderAt(PATH)

    await user.click(await screen.findByRole('button', { name: T.addDepartment }))
    await user.type(screen.getByLabelText(T.codeLabel, { exact: false }), 'uretim')
    await user.type(screen.getByLabelText(T.nameLabel, { exact: false }), 'SENTETIK')
    await user.type(screen.getByLabelText(T.reasonLabel, { exact: false }), 'SENTETIK')
    await user.click(screen.getByRole('button', { name: T.save }))

    expect(screen.getByText(T.codeError)).toBeTruthy()
    expect(commands(recorded)).toEqual([])
  })

  it('records a new version with the stored version as the expected one and keeps a busy-department refusal in the form', async () => {
    const user = userEvent.setup()
    const recorded = install((url, init) => {
      if (isRead(url, init)) return json(view())
      return isVersion(url, init) ? problem(409, { code: 'settings_cost_center_has_active_lines' }) : undefined
    })
    renderAt(PATH)

    await user.click(await screen.findByRole('button', { name: `URETIM: ${T.edit}` }))
    const name = screen.getByLabelText(T.nameLabel, { exact: false }) as HTMLInputElement
    expect(name.value).toBe('SENTETIK Üretim')
    await user.click(screen.getByRole('checkbox', { name: T.activeLabel }))
    await user.type(screen.getByLabelText(T.reasonLabel, { exact: false }), 'SENTETIK pasif')
    await user.click(screen.getByRole('button', { name: T.save }))

    expect((await screen.findByRole('alert')).textContent).toMatch(/etkin hat\/tesis var/)
    expect(screen.getByRole('button', { name: T.save })).toBeTruthy()
    const [command] = commands(recorded)
    expect(command.url).toMatch(new RegExp(`/settings/cost-centers/${DEPT}/versions$`))
    expect(command.body).toEqual({ expectedVersion: '2', name: 'SENTETIK Üretim', active: false, reason: 'SENTETIK pasif' })
  })

  it('keeps the same Idempotency-Key for the retry after an unknown outcome and shows the replay notice', async () => {
    const user = userEvent.setup()
    let attempts = 0
    const recorded = install((url, init) => {
      if (isRead(url, init)) return json(view())
      if (!isVersion(url, init)) return undefined
      attempts += 1
      return attempts === 1 ? problem(503) : noContent({ 'Idempotency-Replayed': 'true' })
    })
    renderAt(PATH)

    await user.click(await screen.findByRole('button', { name: `HAT-1: ${T.edit}` }))
    await user.type(screen.getByLabelText(T.reasonLabel, { exact: false }), 'SENTETIK')
    await user.click(screen.getByRole('button', { name: T.save }))
    expect(await screen.findByText(T.unknownOutcome)).toBeTruthy()
    await user.click(screen.getByRole('button', { name: T.retrySame }))

    expect(await screen.findByText(T.savedReplay)).toBeTruthy()
    const sent = commands(recorded)
    expect(sent).toHaveLength(2)
    expect(sent[1].headers['Idempotency-Key']).toBe(sent[0].headers['Idempotency-Key'])
  })

  it('closes the form and reads again after a version conflict', async () => {
    const user = userEvent.setup()
    let reads = 0
    install((url, init) => {
      if (isRead(url, init)) {
        reads += 1
        return json(view())
      }
      return isVersion(url, init) ? problem(409, { code: 'settings_cost_center_version_conflict' }) : undefined
    })
    renderAt(PATH)

    await user.click(await screen.findByRole('button', { name: `HAT-1: ${T.edit}` }))
    await user.type(screen.getByLabelText(T.reasonLabel, { exact: false }), 'SENTETIK')
    await user.click(screen.getByRole('button', { name: T.save }))

    expect(await screen.findByText(T.staleReloaded)).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.save })).toBeNull()
    await waitFor(() => expect(reads).toBeGreaterThanOrEqual(2))
  })
})
