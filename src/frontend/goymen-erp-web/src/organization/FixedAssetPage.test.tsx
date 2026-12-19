/**
 * İP-15 / FNS-D146 component cases — Ayarlar > Organizasyon > Demirbaş kartları (ORG-06).
 *
 * COMPONENT/DOM EVIDENCE ONLY: `fetch` is stubbed with SENTETIK fixtures; the real API, SQL and audit are the backend's
 * Organization fixed asset tests. Established here: the states (loading, empty with no suggested value, unavailable with
 * retry, an off-contract answer, an ungranted route), what is SENT (company header, Idempotency-Key, exact body with the
 * expected version and status), invalid input held back, the same key on retry after an unknown outcome, the replay
 * notice, and the stale refusal that closes the form and re-reads.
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
import { FIXED_ASSET_STATUS_LABEL, FIXED_ASSET_TEXT as T } from './fixedAssetText'

const PATH = '/ayarlar/organizasyon/demirbaslar'
const CARD = 'cccccccc-0000-4000-8000-00000000002a'
const LOCATION = 'cccccccc-0000-4000-8000-00000000002b'
const CLASS = 'cccccccc-0000-4000-8000-00000000002c'
const TRY_ID = 'cccccccc-0000-4000-8000-00000000002d'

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

const isList = (url: string, init: RequestInit | undefined) =>
  (init?.method ?? 'GET') === 'GET' && url.endsWith('/organization/fixed-assets')
const isChoices = (url: string, init: RequestInit | undefined) =>
  (init?.method ?? 'GET') === 'GET' && url.endsWith('/organization/fixed-assets/choices')
const isCreate = (url: string, init: RequestInit | undefined) => init?.method === 'POST' && url.endsWith('/organization/fixed-assets')
const isVersion = (url: string, init: RequestInit | undefined) =>
  init?.method === 'POST' && /\/organization\/fixed-assets\/[0-9a-f-]+\/versions$/.test(url)

const card = () => ({
  id: CARD,
  number: 'DMB-000001',
  name: 'SENTETIK Forklift',
  locationId: LOCATION,
  locationCode: 'SYN-DEPO',
  locationName: 'SENTETIK depo',
  classId: CLASS,
  custodian: 'SENTETIK Kişi',
  serialNumber: 'SN-1',
  mikroCode: null,
  status: 'InUse',
  acquiredOn: '2026-12-01',
  acquisitionAmount: '1250.5',
  acquisitionCurrencyId: TRY_ID,
  acquisitionCurrencyCode: 'TRY',
  version: '2',
  recordedBy: IDENTITY.userId,
  recordedAtUtc: '2026-12-19T09:00:00+00:00',
})
const choices = () => ({
  locations: [{ id: LOCATION, code: 'SYN-DEPO', name: 'SENTETIK depo' }],
  classesAvailable: true,
  classes: [{ id: CLASS, code: 'TASIT', name: 'SENTETIK Taşıt' }],
  currencies: [{ id: TRY_ID, code: 'TRY', name: 'Türk lirası' }],
})

function install(respond: (url: string, init: RequestInit | undefined) => Response | Promise<Response> | undefined) {
  return installFetch({
    capabilities: [ORGANIZATION_CAPABILITY.fixedAssets],
    respond: (url, init) => respond(url, init) ?? (isChoices(url, init) ? json(choices()) : undefined),
  })
}

describe('Fixed assets — reads', () => {
  it('shows the loading state while the read is open', async () => {
    install((url, init) => (isList(url, init) ? new Promise<Response>(() => undefined) : undefined))
    renderAt(PATH)
    await waitFor(() => expect(document.querySelector('[data-state="initial-loading"]')).not.toBeNull())
  })

  it('reads with the company header and shows the card with its class, location and status', async () => {
    const recorded = install((url, init) => (isList(url, init) ? json({ fixedAssets: [card()] }) : undefined))
    renderAt(PATH)
    const table = await screen.findByRole('table', { name: T.caption })
    const row = within(table).getByText('DMB-000001').closest('tr') as HTMLTableRowElement
    expect(within(row).getByText('SENTETIK Taşıt')).toBeTruthy()
    expect(within(row).getByText('SYN-DEPO — SENTETIK depo')).toBeTruthy()
    expect(within(row).getByText(FIXED_ASSET_STATUS_LABEL.InUse)).toBeTruthy()
    expect(within(row).getByText('2026-12-01 · 1250.5 TRY')).toBeTruthy()
    const reads = recorded.filter((request) => request.url.includes('/organization/fixed-assets'))
    expect(reads).toHaveLength(2)
    for (const read of reads) expect(read.headers['X-Company-Id']).toBe(COMPANY_A)
    expect(commands(recorded)).toEqual([])
  })

  it('says an empty list is empty and suggests nothing', async () => {
    install((url, init) => (isList(url, init) ? json({ fixedAssets: [] }) : undefined))
    renderAt(PATH)
    expect(await screen.findByText(T.empty)).toBeTruthy()
  })

  it('offers a retry when the source is unavailable', async () => {
    const user = userEvent.setup()
    let reads = 0
    install((url, init) => {
      if (!isList(url, init)) return undefined
      reads += 1
      return reads === 1 ? problem(503, { code: 'organization_fixed_asset_unavailable' }) : json({ fixedAssets: [card()] })
    })
    renderAt(PATH)
    await user.click(await screen.findByRole('button', { name: 'Tekrar dene' }))
    expect(await screen.findByRole('table', { name: T.caption })).toBeTruthy()
  })

  it('shows nothing of an off-contract answer', async () => {
    const good = card()
    for (const body of [
      { fixedAssets: [{ ...good, number: 'DMB-1' }] },
      { fixedAssets: [{ ...good, status: 'Lost' }] },
      { fixedAssets: [{ ...good, amount: '100' }] },
      { fixedAssets: [good, { ...good, number: 'DMB-000002' }] },
      { fixedAssets: [{ ...good, version: 2 }] },
      { fixedAssets: [{ ...good, acquisitionAmount: 1250.5 }] },
      { fixedAssets: [{ ...good, acquisitionCurrencyId: null }] },
      { fixedAssets: [{ ...good, acquiredOn: null }] },
    ]) {
      install((url, init) => (isList(url, init) ? json(body) : undefined))
      renderAt(PATH)
      await waitFor(() => expect(document.querySelector('[data-state="malformed-response"]')).not.toBeNull())
      reset()
    }
  })

  it('an ungranted screen calls nothing', async () => {
    const recorded = installFetch({ capabilities: [ORGANIZATION_CAPABILITY.companyTaxId], respond: () => json({ fixedAssets: [] }) })
    renderAt(PATH)
    await waitFor(() => expect(recorded.some((request) => request.url.endsWith('/shell/capabilities'))).toBe(true))
    await new Promise((resolve) => setTimeout(resolve, 20))
    expect(recorded.some((request) => request.url.includes('/organization/fixed-assets'))).toBe(false)
  })
})

describe('Fixed assets — commands', () => {
  it('holds back an amount without a currency or date', async () => {
    const user = userEvent.setup()
    const recorded = install((url, init) => (isList(url, init) ? json({ fixedAssets: [] }) : undefined))
    renderAt(PATH)
    await user.click(await screen.findByRole('button', { name: T.add }))
    await user.type(screen.getByLabelText(T.nameLabel, { exact: false }), 'SENTETIK')
    await user.selectOptions(screen.getByLabelText(T.locationLabel, { exact: false }), LOCATION)
    await user.type(screen.getByLabelText(T.amountLabel, { exact: false }), '100')
    await user.type(screen.getByLabelText(T.reasonLabel, { exact: false }), 'SENTETIK')
    await user.click(screen.getByRole('button', { name: T.save }))
    expect(await screen.findByText(T.amountInvalid)).toBeTruthy()
    expect(commands(recorded)).toEqual([])
  })

  it('opens a card from empty fields and sends exactly what was chosen', async () => {
    const user = userEvent.setup()
    const recorded = install((url, init) => (isList(url, init) ? json({ fixedAssets: [] }) : isCreate(url, init) ? noContent() : undefined))
    renderAt(PATH)
    await user.click(await screen.findByRole('button', { name: T.add }))
    const name = screen.getByLabelText(T.nameLabel, { exact: false }) as HTMLInputElement
    expect(name.value).toBe('')
    await user.type(name, '  SENTETIK Kamyonet  ')
    await user.selectOptions(screen.getByLabelText(T.locationLabel, { exact: false }), LOCATION)
    await user.selectOptions(screen.getByLabelText(T.classLabel, { exact: false }), CLASS)
    await user.type(screen.getByLabelText(T.custodianLabel, { exact: false }), ' SENTETIK Kişi ')
    await user.type(screen.getByLabelText(T.acquiredOnLabel, { exact: false }), '2026-12-10')
    await user.type(screen.getByLabelText(T.amountLabel, { exact: false }), '1250.50')
    await user.selectOptions(screen.getByLabelText(T.currencyLabel, { exact: false }), TRY_ID)
    await user.type(screen.getByLabelText(T.reasonLabel, { exact: false }), 'SENTETIK alış')
    await user.click(screen.getByRole('button', { name: T.save }))

    expect(await screen.findByText(T.saved)).toBeTruthy()
    const [command] = commands(recorded)
    expect(command.url).toMatch(/\/organization\/fixed-assets$/)
    expect(command.body).toEqual({
      name: 'SENTETIK Kamyonet',
      locationId: LOCATION,
      classId: CLASS,
      custodian: 'SENTETIK Kişi',
      serialNumber: null,
      mikroCode: null,
      reason: 'SENTETIK alış',
      acquiredOn: '2026-12-10',
      acquisitionAmount: '1250.50',
      acquisitionCurrencyId: TRY_ID,
    })
    expect(command.headers['X-Company-Id']).toBe(COMPANY_A)
    expect(command.headers['Idempotency-Key']).toMatch(/.+/)
  })

  it('holds back a card without a location', async () => {
    const user = userEvent.setup()
    const recorded = install((url, init) => (isList(url, init) ? json({ fixedAssets: [] }) : undefined))
    renderAt(PATH)
    await user.click(await screen.findByRole('button', { name: T.add }))
    await user.type(screen.getByLabelText(T.nameLabel, { exact: false }), 'SENTETIK')
    await user.type(screen.getByLabelText(T.reasonLabel, { exact: false }), 'SENTETIK')
    const form = screen.getByRole('button', { name: T.save }).closest('form') as HTMLFormElement
    form.noValidate = true
    await user.click(screen.getByRole('button', { name: T.save }))
    expect(await screen.findByText(T.invalid)).toBeTruthy()
    expect(commands(recorded)).toEqual([])
  })

  it('records a disposal with the stored version and keeps the same key for a retry after an unknown outcome', async () => {
    const user = userEvent.setup()
    let attempts = 0
    const recorded = install((url, init) => {
      if (isList(url, init)) return json({ fixedAssets: [card()] })
      if (!isVersion(url, init)) return undefined
      attempts += 1
      return attempts === 1 ? problem(503) : noContent({ 'Idempotency-Replayed': 'true' })
    })
    renderAt(PATH)
    await user.click(await screen.findByRole('button', { name: `DMB-000001: ${T.edit}` }))
    expect((screen.getByLabelText(T.nameLabel, { exact: false }) as HTMLInputElement).value).toBe('SENTETIK Forklift')
    await user.selectOptions(screen.getByLabelText(T.statusLabel, { exact: false }), 'Disposed')
    await user.type(screen.getByLabelText(T.reasonLabel, { exact: false }), 'SENTETIK elden çıkarma')
    await user.click(screen.getByRole('button', { name: T.save }))
    expect(await screen.findByText(T.unknownOutcome)).toBeTruthy()
    await user.click(screen.getByRole('button', { name: T.retrySame }))
    expect(await screen.findByText(T.savedReplay)).toBeTruthy()

    const sent = commands(recorded)
    expect(sent).toHaveLength(2)
    expect(sent[1].headers['Idempotency-Key']).toBe(sent[0].headers['Idempotency-Key'])
    expect(sent[0].url).toMatch(new RegExp(`/organization/fixed-assets/${CARD}/versions$`))
    expect(sent[0].body).toEqual({
      name: 'SENTETIK Forklift',
      locationId: LOCATION,
      classId: CLASS,
      custodian: 'SENTETIK Kişi',
      serialNumber: 'SN-1',
      mikroCode: null,
      reason: 'SENTETIK elden çıkarma',
      acquiredOn: '2026-12-01',
      acquisitionAmount: '1250.5',
      acquisitionCurrencyId: TRY_ID,
      expectedVersion: '2',
      status: 'Disposed',
    })
  })

  it('closes the form and reads again after a version conflict', async () => {
    const user = userEvent.setup()
    let reads = 0
    install((url, init) => {
      if (isList(url, init)) {
        reads += 1
        return json({ fixedAssets: [card()] })
      }
      return isVersion(url, init) ? problem(409, { code: 'organization_fixed_asset_version_conflict' }) : undefined
    })
    renderAt(PATH)
    await user.click(await screen.findByRole('button', { name: `DMB-000001: ${T.edit}` }))
    await user.type(screen.getByLabelText(T.reasonLabel, { exact: false }), 'SENTETIK')
    await user.click(screen.getByRole('button', { name: T.save }))
    expect(await screen.findByText(T.staleReloaded)).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.save })).toBeNull()
    await waitFor(() => expect(reads).toBeGreaterThanOrEqual(2))
  })
})
