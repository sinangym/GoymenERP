import type { ComponentProps } from 'react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { act, cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { RouterProvider, createMemoryRouter } from 'react-router'
import { CariTaxIdentityPanel } from './CariTaxIdentityPanel'
import { TAX_IDENTITY_TEXT } from './taxIdentity'
import { resetPendingTaxIdentityAttempts } from './pendingTaxIdentityAttempt'
import { ShellDispatchContext } from '../shell/shellContext'
import {
  COUNTERPARTY_CONTRACT_HEADER,
  COUNTERPARTY_CONTRACT_VERSION,
  beginContractRead,
  recordContractRead,
  resetContractReadiness,
} from './clientContract'

const authBoundary = vi.hoisted(() => {
  const snapshot = {
    actorId: 'actor-a',
    sessionEpoch: 1,
    companyId: 'aaaaaaaa-0000-0000-0000-000000000001',
    committedContextRevision: 1,
    requestFenceGeneration: 1,
    capabilityGeneration: 1,
    namespace: 'ns-test',
  }
  return { snapshot, capture: vi.fn(() => snapshot), report: vi.fn() }
})

vi.mock('../shell/useAuthBoundary', () => ({
  useAuthBoundary: () => ({ capture: authBoundary.capture, report: authBoundary.report }),
}))

const PARTY = '11111111-1111-1111-1111-111111111111'
const OTHER = '22222222-2222-2222-2222-222222222222'
const COMPANY = 'aaaaaaaa-0000-0000-0000-000000000001'
const REQUEST = '33333333-3333-3333-3333-333333333333'
const NAMESPACE = 'ns-test'
const CONTRACT = { origin: '/api/v1', namespace: NAMESPACE }

interface Call {
  readonly method: string
  readonly url: string
  readonly headers: Record<string, string>
  readonly body: unknown
}

type Handler = (call: Call) => Response | Promise<Response>

function json(body: unknown, status = 200, ack = true): Response {
  return new Response(body === null ? null : JSON.stringify(body), {
    status,
    headers: {
      'Content-Type': status >= 400 ? 'application/problem+json' : 'application/json',
      ...(ack ? { [COUNTERPARTY_CONTRACT_HEADER]: COUNTERPARTY_CONTRACT_VERSION } : {}),
    },
  })
}

const noContent = () =>
  new Response(null, { status: 204, headers: { [COUNTERPARTY_CONTRACT_HEADER]: COUNTERPARTY_CONTRACT_VERSION } })

function taxView(over: Record<string, unknown> = {}) {
  return {
    partyId: PARTY,
    companyId: COMPANY,
    version: '1',
    taxIdentityNumber: null,
    kind: null,
    duplicates: [],
    pendingChange: null,
    lastDecidedChange: null,
    viewer: { canUpdate: true, canApprove: false, isRequesterOfPending: false, isRequesterOfPendingForeignChange: false },
    taxOffice: null, foreignTaxCountryCode: null, foreignTaxNumber: null, foreignDuplicates: [],
    pendingForeignChange: null, lastDecidedForeignChange: null,
    ...over,
  }
}

const pendingChange = {
  id: REQUEST,
  status: 'pending',
  currentTaxIdentityNumber: '1234567890',
  proposedTaxIdentityNumber: '9876543217',
  proposedKind: 'vkn',
  reason: 'Vergi levhası yenilendi',
  requestedBy: 'maker',
  requestedAtUtc: '2026-09-30T10:00:00+00:00',
  decidedBy: null,
  decidedAtUtc: null,
  decisionNote: null,
  proposedDuplicates: [],
}

function install(handler: Handler) {
  const calls: Call[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const call: Call = {
        method: init?.method ?? 'GET',
        url: typeof input === 'string' ? input : input.toString(),
        headers: (init?.headers as Record<string, string> | undefined) ?? {},
        body: typeof init?.body === 'string' ? JSON.parse(init.body) : null,
      }
      calls.push(call)
      return handler(call)
    }),
  )
  return calls
}

type Callbacks = Pick<ComponentProps<typeof CariTaxIdentityPanel>, 'onApplied' | 'onUnresolvedChange'>
function renderPanel(props: Callbacks = {}) {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } })
  const router = createMemoryRouter(
    [
      {
        path: '*',
        element: <TaxIdentityPanelHarness {...props} />,
      },
    ],
    { initialEntries: [`/cari/${PARTY}`] },
  )
  return render(
    <QueryClientProvider client={queryClient}>
      <ShellDispatchContext.Provider value={() => undefined}>
        <RouterProvider router={router} />
      </ShellDispatchContext.Provider>
    </QueryClientProvider>,
  )
}

function TaxIdentityPanelHarness(props: Callbacks) {
  return (
    <CariTaxIdentityPanel
      partyId={PARTY}
      companyId={COMPANY}
      namespace={NAMESPACE}
      contractContext={CONTRACT}
      {...props}
    />
  )
}

const puts = (calls: readonly Call[]) => calls.filter((call) => call.method === 'PUT')

beforeEach(() => {
  authBoundary.capture.mockReset()
  authBoundary.capture.mockImplementation(() => authBoundary.snapshot)
  authBoundary.report.mockClear()
  vi.stubGlobal('navigator', { onLine: true })
  resetContractReadiness()
  // The card's own detail read opened the write gate for this context.
  beginContractRead(CONTRACT)
  recordContractRead(CONTRACT, { status: 200, bodyValidated: true, ack: COUNTERPARTY_CONTRACT_VERSION })
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
  resetContractReadiness()
  resetPendingTaxIdentityAttempts()
})

describe('AT-009 VKN/TCKN on the Cari card', () => {
  it('refuses an invalid number on the client, warns about a duplicate, saves on the explicit second click and re-reads', async () => {
    let stored: string | null = null
    const calls = install((call) => {
      if (call.method === 'POST' && call.url.endsWith('/duplicates')) {
        return json({
          taxIdentityNumber: '1234567890',
          kind: 'vkn',
          duplicates: [{ partyId: OTHER, code: 'CAR-000002', legalName: 'Örnek Şube', accountIsActive: true }],
        })
      }
      if (call.method === 'GET') {
        return json(
          stored === null
            ? taxView()
            : taxView({
                version: '2',
                taxIdentityNumber: stored,
                kind: 'vkn',
                duplicates: [{ partyId: OTHER, code: 'CAR-000002', legalName: 'Örnek Şube', accountIsActive: true }],
              }),
        )
      }
      stored = (call.body as { taxIdentityNumber: string }).taxIdentityNumber
      return noContent()
    })
    renderPanel()
    const user = userEvent.setup()

    expect(await screen.findByText('Girilmemiş')).toBeTruthy()
    const input = screen.getByLabelText('VKN (10 hane) veya TCKN (11 hane)')
    await user.type(input, '1234567891')
    await user.click(screen.getByRole('button', { name: 'Kaydet' }))
    expect(await screen.findByText('VKN geçersiz: kontrol hanesi tutmuyor.')).toBeTruthy()
    expect(calls.filter((call) => call.url.includes('/duplicates'))).toHaveLength(0)
    expect(puts(calls)).toHaveLength(0)

    await user.clear(input)
    await user.type(input, '1234567890')
    await user.click(screen.getByRole('button', { name: 'Kaydet' }))
    expect(await screen.findByText('Aynı numara bu şirketin başka cari kartında da kayıtlı')).toBeTruthy()
    expect(screen.getByRole('link', { name: 'CAR-000002 — Örnek Şube' }).getAttribute('href')).toBe(`/cari/${OTHER}`)
    expect(puts(calls)).toHaveLength(0)

    await user.click(screen.getByRole('button', { name: 'Uyarıya rağmen kaydet' }))
    await waitFor(() => expect(puts(calls)).toHaveLength(1))
    const [put] = puts(calls)
    expect(put.url).toBe(`/api/v1/counterparties/${PARTY}/tax-identity`)
    expect(put.body).toEqual({ taxIdentityNumber: '1234567890', expectedVersion: '1' })
    expect(put.headers['X-Company-Id']).toBe(COMPANY)
    expect(put.headers['Idempotency-Key']).toMatch(/\S/)
    expect(await screen.findByText('Numara kaydedildi.')).toBeTruthy()
    // The re-read, not the request, is what the card shows.
    await waitFor(() =>
      expect(document.querySelector('[data-tax-identity="1234567890"]')).not.toBeNull(),
    )
    expect(document.querySelector('[data-state="tax-identity-duplicate"]')).not.toBeNull()
  })

  it('offers a change request for an existing number, never a direct overwrite, and sends the reason', async () => {
    const calls = install((call) => {
      if (call.method === 'POST' && call.url.endsWith('/duplicates')) {
        return json({ taxIdentityNumber: '9876543217', kind: 'vkn', duplicates: [] })
      }
      if (call.method === 'GET') {
        return json(taxView({ version: '2', taxIdentityNumber: '1234567890', kind: 'vkn' }))
      }
      return noContent()
    })
    renderPanel()
    const user = userEvent.setup()
    await screen.findByText('1234567890')
    expect(screen.queryByLabelText('VKN (10 hane) veya TCKN (11 hane)')).toBeNull()
    await user.click(screen.getByRole('button', { name: 'Numara değişikliği talep et' }))
    await user.type(screen.getByLabelText('Yeni VKN / TCKN'), '9876543217')
    await user.click(screen.getByRole('button', { name: 'Onaya gönder' }))
    expect(await screen.findByText('Değişiklik için gerekçe yazın (en çok 1000 karakter).')).toBeTruthy()
    await user.type(screen.getByLabelText('Değişiklik gerekçesi'), 'Tüzel kişiliğe geçiş')
    await user.click(screen.getByRole('button', { name: 'Onaya gönder' }))
    await waitFor(() => expect(puts(calls)).toHaveLength(1))
    expect(puts(calls)[0].url).toBe(`/api/v1/counterparties/${PARTY}/tax-identity/change-request`)
    expect(puts(calls)[0].body).toEqual({
      proposedTaxIdentityNumber: '9876543217',
      reason: 'Tüzel kişiliğe geçiş',
      expectedVersion: '2',
    })
    expect(await screen.findByText(/Değişiklik talebi onaya gönderildi/)).toBeTruthy()
  })

  it('shows the proposer their pending request without any decision control', async () => {
    const calls = install(() =>
      json(
        taxView({
          version: '2',
          taxIdentityNumber: '1234567890',
          kind: 'vkn',
          pendingChange,
          viewer: { canUpdate: true, canApprove: true, isRequesterOfPending: true, isRequesterOfPendingForeignChange: false },
          taxOffice: null, foreignTaxCountryCode: null, foreignTaxNumber: null, foreignDuplicates: [],
          pendingForeignChange: null, lastDecidedForeignChange: null,
        }),
      ),
    )
    renderPanel()
    expect(await screen.findByText('Onay bekleyen değişiklik')).toBeTruthy()
    expect(screen.getByText(/Bu talebi siz açtınız/)).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Onayla' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Reddet' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Numara değişikliği talep et' })).toBeNull()
    expect(puts(calls)).toHaveLength(0)
  })

  it('lets another person approve, and says so plainly when the server refuses', async () => {
    let refuse = true
    const calls = install((call) => {
      if (call.method === 'GET') {
        return json(
          taxView({
            version: '2',
            taxIdentityNumber: '1234567890',
            kind: 'vkn',
            pendingChange,
            viewer: { canUpdate: false, canApprove: true, isRequesterOfPending: false, isRequesterOfPendingForeignChange: false },
            taxOffice: null, foreignTaxCountryCode: null, foreignTaxNumber: null, foreignDuplicates: [],
            pendingForeignChange: null, lastDecidedForeignChange: null,
          }),
        )
      }
      if (refuse) {
        refuse = false
        return json({ code: 'tax_identity_self_decision', status: 409 }, 409)
      }
      return noContent()
    })
    renderPanel()
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: 'Onayla' }))
    expect(await screen.findByText('Kendi açtığınız talebi onaylayamaz veya reddedemezsiniz.')).toBeTruthy()
    await user.type(screen.getByLabelText('Karar notu (isteğe bağlı)'), 'Levha görüldü')
    await user.click(screen.getByRole('button', { name: 'Onayla' }))
    await waitFor(() => expect(puts(calls)).toHaveLength(2))
    const decision = puts(calls)[1]
    expect(decision.url).toBe(`/api/v1/counterparties/${PARTY}/tax-identity/change-request/decision`)
    expect(decision.body).toEqual({
      changeRequestId: REQUEST,
      decision: 'approve',
      note: 'Levha görüldü',
      expectedVersion: '2',
    })
    // A definite refusal ended the first attempt: the next one has its own key.
    expect(puts(calls)[0].headers['Idempotency-Key']).not.toBe(decision.headers['Idempotency-Key'])
    expect(await screen.findByText('Değişiklik onaylandı; yeni numara kaydedildi.')).toBeTruthy()
  })

  it('does not name the retry button when a fresh read no longer allows the resend (#1381 review)', async () => {
    let reads = 0
    const calls = install((call) => {
      if (call.method === 'POST' && call.url.endsWith('/duplicates')) {
        return json({ taxIdentityNumber: '10000000146', kind: 'tckn', duplicates: [] })
      }
      if (call.method === 'GET') {
        reads += 1
        const viewer = { canUpdate: reads === 1, canApprove: false, isRequesterOfPending: false, isRequesterOfPendingForeignChange: false }
        return json(taxView({ viewer }))
      }
      throw new TypeError('network down')
    })
    const first = renderPanel()
    const user = userEvent.setup()
    await user.type(await screen.findByLabelText('VKN (10 hane) veya TCKN (11 hane)'), '10000000146')
    await user.click(screen.getByRole('button', { name: 'Kaydet' }))
    await screen.findByRole('button', { name: TAX_IDENTITY_TEXT.retrySame })
    // The card is opened again: the kept attempt meets a fresh read that no longer allows the resend.
    first.unmount()
    renderPanel()
    await waitFor(() => expect(reads).toBeGreaterThan(1))
    expect(await screen.findByText(TAX_IDENTITY_TEXT.unknownOutcomeNoRetry)).toBeTruthy()
    expect(screen.queryByText(TAX_IDENTITY_TEXT.unknownOutcome)).toBeNull()
    expect(screen.queryByRole('button', { name: TAX_IDENTITY_TEXT.retrySame })).toBeNull()
    expect(puts(calls)).toHaveLength(1)
  })

  it('keeps the same key for an explicit retry after an answer it could not read', async () => {
    let firstPut = true
    let stored = false
    let reads = 0
    const calls = install((call) => {
      if (call.method === 'POST' && call.url.endsWith('/duplicates')) {
        return json({ taxIdentityNumber: '10000000146', kind: 'tckn', duplicates: [] })
      }
      if (call.method === 'GET') {
        reads += 1
        return json(
          stored
            ? taxView({ version: '2', taxIdentityNumber: '10000000146', kind: 'tckn' })
            : taxView(),
        )
      }
      if (firstPut) {
        firstPut = false
        throw new TypeError('network down')
      }
      stored = true
      return noContent()
    })
    renderPanel()
    const user = userEvent.setup()
    const input = await screen.findByLabelText('VKN (10 hane) veya TCKN (11 hane)')
    await user.type(input, '10000000146')
    await user.click(screen.getByRole('button', { name: 'Kaydet' }))
    await screen.findByText(TAX_IDENTITY_TEXT.unknownOutcome)
    await user.clear(input)
    await user.type(input, '1234567890')
    const frozenSubmit = screen.getByRole('button', { name: 'Kaydet' })
    expect(frozenSubmit.hasAttribute('disabled')).toBe(true)
    await user.click(frozenSubmit)
    expect(puts(calls)).toHaveLength(1)
    await user.click(await screen.findByRole('button', { name: 'Aynı işlemi yeniden gönder' }))
    await waitFor(() => expect(puts(calls)).toHaveLength(2))
    expect(puts(calls)[0].headers['Idempotency-Key']).toBe(puts(calls)[1].headers['Idempotency-Key'])
    expect(puts(calls)[1].body).toEqual(puts(calls)[0].body)
    expect(await screen.findByText('Numara kaydedildi.')).toBeTruthy()
    await waitFor(() => expect(reads).toBeGreaterThan(1))
  })

  it('reports a denied tax read through the shell boundary with the snapshot captured before the request', async () => {
    const captured: Array<typeof authBoundary.snapshot> = []
    authBoundary.capture.mockImplementation(() => {
      const snapshot = { ...authBoundary.snapshot, requestFenceGeneration: captured.length + 1 }
      captured.push(snapshot)
      return snapshot
    })
    let snapshotAtRequest: typeof authBoundary.snapshot | undefined
    install(() => {
      snapshotAtRequest = captured.at(-1)
      return json({ code: 'forbidden', status: 403 }, 403, false)
    })
    renderPanel()
    const panel = await screen.findByTestId('cari-tax-identity')
    await waitFor(() => expect(panel.getAttribute('data-state')).toBe('error'))
    expect(snapshotAtRequest).toBeDefined()
    expect(authBoundary.report).toHaveBeenCalledWith(403, snapshotAtRequest)
  })

  it('offers no form to a reader without the grant', async () => {
    install(() =>
      json(taxView({ viewer: { canUpdate: false, canApprove: false, isRequesterOfPending: false, isRequesterOfPendingForeignChange: false } })),
    )
    renderPanel()
    expect(await screen.findByText('Girilmemiş')).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Kaydet' })).toBeNull()
  })
})


it('reports only a definite applied command to its caller and clears unresolved after the native acknowledgement',async()=>{
 const onApplied=vi.fn(),onUnresolvedChange=vi.fn()
 const calls=install(call=>call.method==='GET'?json(taxView()):call.method==='POST'
  ?json({taxIdentityNumber:'1234567890',kind:'vkn',duplicates:[]}):noContent())
 renderPanel({onApplied,onUnresolvedChange});await screen.findByText('Girilmemiş')
 expect(onApplied).not.toHaveBeenCalled()
 await userEvent.type(screen.getByLabelText(TAX_IDENTITY_TEXT.inputLabel),'1234567890')
 await userEvent.click(screen.getByRole('button',{name:TAX_IDENTITY_TEXT.save}));await screen.findByText(TAX_IDENTITY_TEXT.saved)
 expect(puts(calls)).toHaveLength(1);expect(onApplied).toHaveBeenCalledTimes(1)
 expect(onUnresolvedChange).toHaveBeenCalledWith(true)
 await waitFor(()=>expect(onUnresolvedChange).toHaveBeenLastCalledWith(false))
})

it('retains the native result but never calls a departed caller after unmount while the command is in flight',async()=>{
 let resolve!: (response:Response)=>void
 const response=new Promise<Response>(done=>{resolve=done}),onApplied=vi.fn()
 const calls=install(call=>call.method==='GET'?json(taxView()):call.method==='POST'
  ?json({taxIdentityNumber:'1234567890',kind:'vkn',duplicates:[]}):response)
 const mounted=renderPanel({onApplied});await screen.findByText('Girilmemiş')
 await userEvent.type(screen.getByLabelText(TAX_IDENTITY_TEXT.inputLabel),'1234567890')
 await userEvent.click(screen.getByRole('button',{name:TAX_IDENTITY_TEXT.save}));await waitFor(()=>expect(puts(calls)).toHaveLength(1))
 mounted.unmount();await act(async()=>{resolve(noContent());await response})
 expect(onApplied).not.toHaveBeenCalled()
})

describe('KIM-D62/D65 tax office and foreign identity on the Cari card', () => {
  it('shows the stored tax office and the foreign identity, and saves a trimmed tax office under its own command', async () => {
    let office: string | null = 'SENTETIK Kadıköy VD'
    let version = 2
    const calls = install((call) => {
      if (call.method === 'GET') {
        return json(taxView({
          version: String(version), taxIdentityNumber: '1234567890', kind: 'vkn', taxOffice: office,
          foreignTaxCountryCode: 'DE', foreignTaxNumber: 'SENTETIK-DE-1',
        }))
      }
      office = (call.body as { taxOffice: string | null }).taxOffice
      version += 1
      return noContent()
    })
    renderPanel()
    const user = userEvent.setup()

    await waitFor(() => expect(document.querySelector('[data-tax-office="SENTETIK Kadıköy VD"]')).not.toBeNull())
    expect(document.querySelector('[data-foreign-tax-identity="DE"]')?.textContent).toBe('DE SENTETIK-DE-1')
    const input = screen.getByLabelText('Vergi dairesi (boş bırakılırsa silinir)')
    const save = screen.getByRole('button', { name: 'Vergi dairesini kaydet' })
    // The stored value is not a change: nothing to send.
    expect((save as HTMLButtonElement).disabled).toBe(true)

    await user.clear(input)
    await user.type(input, '  SENTETIK Moda VD  ')
    await user.click(screen.getByRole('button', { name: 'Vergi dairesini kaydet' }))
    await waitFor(() => expect(puts(calls)).toHaveLength(1))
    const [put] = puts(calls)
    expect(put.url).toBe(`/api/v1/counterparties/${PARTY}/tax-office`)
    expect(put.body).toEqual({ expectedVersion: '2', taxOffice: 'SENTETIK Moda VD' })
    expect(put.headers['Idempotency-Key']).toMatch(/\S/)
    expect(put.headers['X-Company-Id']).toBe(COMPANY)
    expect(await screen.findByText('Vergi dairesi kaydedildi.')).toBeTruthy()
    // The re-read, not the request, is what the card shows.
    await waitFor(() => expect(document.querySelector('[data-tax-office="SENTETIK Moda VD"]')).not.toBeNull())
  })

  it('clears with a blank field and refuses an over-long value on the client', async () => {
    const calls = install((call) => call.method === 'GET'
      ? json(taxView({ version: '3', taxIdentityNumber: '1234567890', kind: 'vkn', taxOffice: 'SENTETIK VD' }))
      : noContent())
    renderPanel()
    const user = userEvent.setup()
    const input = await screen.findByLabelText('Vergi dairesi (boş bırakılırsa silinir)')

    await user.clear(input)
    await user.type(input, 'V'.repeat(101))
    await user.click(screen.getByRole('button', { name: 'Vergi dairesini kaydet' }))
    expect(await screen.findByText('Vergi dairesi en çok 100 karakter olabilir.')).toBeTruthy()
    expect(puts(calls)).toHaveLength(0)

    await user.clear(input)
    await user.click(screen.getByRole('button', { name: 'Vergi dairesini kaydet' }))
    await waitFor(() => expect(puts(calls)).toHaveLength(1))
    expect(puts(calls)[0].body).toEqual({ expectedVersion: '3', taxOffice: null })
  })

  it('offers no tax office form before a number and says why; a reader without the grant sees only the value', async () => {
    install(() => json(taxView()))
    renderPanel()
    expect(await screen.findByText('Vergi dairesi, vergi/kimlik numarası girildikten sonra yazılabilir.')).toBeTruthy()
    expect(screen.queryByLabelText('Vergi dairesi (boş bırakılırsa silinir)')).toBeNull()
    expect(document.querySelector('[data-tax-office]')).toBeNull()
    cleanup()

    install(() => json(taxView({
      taxIdentityNumber: '1234567890', kind: 'vkn', taxOffice: 'SENTETIK VD',
      viewer: { canUpdate: false, canApprove: false, isRequesterOfPending: false, isRequesterOfPendingForeignChange: false },
    })))
    renderPanel()
    await waitFor(() => expect(document.querySelector('[data-tax-office="SENTETIK VD"]')).not.toBeNull())
    expect(screen.queryByLabelText('Vergi dairesi (boş bırakılırsa silinir)')).toBeNull()
    expect(screen.queryByText('Vergi dairesi, vergi/kimlik numarası girildikten sonra yazılabilir.')).toBeNull()
  })

  it('re-reads after a tax_office_requires_tax_identity refusal and shows its own text', async () => {
    let reads = 0
    const calls = install((call) => {
      if (call.method === 'GET') {
        reads += 1
        return json(taxView({ version: '2', taxIdentityNumber: '1234567890', kind: 'vkn' }))
      }
      return json({ code: 'tax_office_requires_tax_identity' }, 409)
    })
    renderPanel()
    const user = userEvent.setup()
    const input = await screen.findByLabelText('Vergi dairesi (boş bırakılırsa silinir)')
    await user.type(input, 'SENTETIK VD')
    await user.click(screen.getByRole('button', { name: 'Vergi dairesini kaydet' }))
    expect(await screen.findByText(/Vergi dairesi yalnız vergi\/kimlik numarası olan cariye yazılır/)).toBeTruthy()
    expect(puts(calls)).toHaveLength(1)
    await waitFor(() => expect(reads).toBeGreaterThan(1))
  })
})

describe('KIM-D73 foreign tax identity entry on the Cari card', () => {
  const T = TAX_IDENTITY_TEXT
  const PROBE_URL = '/api/v1/counterparties/foreign-tax-identity/duplicates'
  const duplicate = { partyId: OTHER, code: 'CAR-000002', legalName: 'SENTETIK Diger Cari', accountIsActive: true }
  const probes = (calls: readonly Call[]) => calls.filter((call) => call.method === 'POST' && call.url === PROBE_URL)

  it('checks the pair, then enters it as the server stores it with the party version and re-reads the card', async () => {
    let stored: { country: string; number: string } | null = null
    const calls = install((call) => {
      if (call.method === 'GET') {
        return json(taxView(stored === null
          ? {}
          : { version: '2', foreignTaxCountryCode: stored.country, foreignTaxNumber: stored.number }))
      }
      if (call.method === 'POST') {
        const body = call.body as { countryCode: string; taxNumber: string }
        return json({ countryCode: body.countryCode, taxNumber: body.taxNumber, duplicates: [] })
      }
      const body = call.body as { countryCode: string; taxNumber: string }
      stored = { country: body.countryCode, number: body.taxNumber }
      return noContent()
    })
    renderPanel()
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: T.foreignOpen }))
    await user.type(screen.getByLabelText(T.foreignCountryLabel), ' de ')
    await user.type(screen.getByLabelText(T.foreignNumberLabel), '  SENTETIK-DE-7 ')
    await user.click(screen.getByRole('button', { name: T.foreignSave }))

    expect(await screen.findByText(T.foreignSaved)).toBeTruthy()
    expect(probes(calls)[0].body).toEqual({ countryCode: 'DE', taxNumber: 'SENTETIK-DE-7' })
    expect(probes(calls)[0].headers['X-Company-Id']).toBe(COMPANY)
    const [put] = puts(calls)
    expect(put.url).toBe(`/api/v1/counterparties/${PARTY}/foreign-tax-identity`)
    expect(put.body).toEqual({ expectedVersion: '1', countryCode: 'DE', taxNumber: 'SENTETIK-DE-7' })
    expect(put.headers['Idempotency-Key']).toMatch(/\S/)
    // The re-read is what the card shows; a stored identity offers no entry, only the note.
    await waitFor(() =>
      expect(document.querySelector('[data-foreign-tax-identity="DE"]')?.textContent).toBe('DE SENTETIK-DE-7'))
    expect(screen.queryByRole('button', { name: T.foreignOpen })).toBeNull()
    expect(screen.getByText(T.foreignChangeNote)).toBeTruthy()
  })

  it('shows the same pair on another card as a warning and saves only after the explicit second click', async () => {
    const calls = install((call) => {
      if (call.method === 'GET') return json(taxView())
      if (call.method === 'POST') return json({ countryCode: 'DE', taxNumber: 'SENTETIK-DE-7', duplicates: [duplicate] })
      return noContent()
    })
    renderPanel()
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: T.foreignOpen }))
    await user.type(screen.getByLabelText(T.foreignCountryLabel), 'DE')
    await user.type(screen.getByLabelText(T.foreignNumberLabel), 'SENTETIK-DE-7')
    await user.click(screen.getByRole('button', { name: T.foreignSave }))

    expect(await screen.findByText(T.foreignDuplicateTitle)).toBeTruthy()
    expect(screen.getByRole('link', { name: /CAR-000002/ }).getAttribute('href')).toBe(`/cari/${OTHER}`)
    expect(puts(calls)).toHaveLength(0)

    await user.click(screen.getByRole('button', { name: T.saveAnyway }))
    await waitFor(() => expect(puts(calls)).toHaveLength(1))
    expect(probes(calls)).toHaveLength(1)
  })

  it('refuses TR, a missing country, a placeholder or an over-long number on the client and sends nothing', async () => {
    const calls = install(() => json(taxView()))
    renderPanel()
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: T.foreignOpen }))
    const country = screen.getByLabelText(T.foreignCountryLabel)
    const number = screen.getByLabelText(T.foreignNumberLabel)
    const save = () => user.click(screen.getByRole('button', { name: T.foreignSave }))

    await user.type(country, 'tr')
    await user.type(number, '1234567890')
    await save()
    expect(await screen.findByText(T.foreignCountryInvalid)).toBeTruthy()
    expect(country.getAttribute('aria-invalid')).toBe('true')

    await user.clear(country)
    await save()
    expect(await screen.findByText(T.foreignCountryRequired)).toBeTruthy()

    // KIM-D77: a placeholder is never a foreign tax number.
    await user.type(country, 'DE')
    await user.clear(number)
    await user.type(number, '1111111111')
    await save()
    expect(await screen.findByText(T.foreignNumberPlaceholder)).toBeTruthy()
    expect(number.getAttribute('aria-invalid')).toBe('true')

    await user.clear(number)
    await user.click(number)
    await user.paste('9'.repeat(51))
    await save()
    expect(await screen.findByText(T.foreignNumberTooLong)).toBeTruthy()
    expect(probes(calls)).toHaveLength(0)
    expect(puts(calls)).toHaveLength(0)
  })

  it('KIM-D77: enters the country alone with a null number and no look-up, and shows the number as unknown', async () => {
    let stored: string | null = null
    const calls = install((call) => {
      if (call.method === 'GET') {
        return json(taxView(stored === null
          ? {}
          : { version: '2', foreignTaxCountryCode: stored, foreignTaxNumber: null }))
      }
      if (call.method === 'POST') return json({ code: 'unexpected' }, 500)
      stored = (call.body as { countryCode: string }).countryCode
      return noContent()
    })
    renderPanel()
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: T.foreignOpen }))
    await user.type(screen.getByLabelText(T.foreignCountryLabel), ' gb ')
    await user.type(screen.getByLabelText(T.foreignNumberLabel), '   ')
    await user.click(screen.getByRole('button', { name: T.foreignSave }))

    expect(await screen.findByText(T.foreignSaved)).toBeTruthy()
    expect(probes(calls)).toHaveLength(0)
    const [put] = puts(calls)
    expect(put.body).toEqual({ expectedVersion: '1', countryCode: 'GB', taxNumber: null })
    await waitFor(() =>
      expect(document.querySelector('[data-foreign-tax-identity="GB"]')?.textContent).toBe(`GB (${T.foreignNumberUnknown})`))
    expect(document.querySelector('[data-foreign-tax-number="none"]')).not.toBeNull()
    // The card now offers to add the number directly; the stored country changes only by a request (KIM-D80).
    expect(screen.getByRole('button', { name: T.foreignAddNumberOpen })).toBeTruthy()
    expect(screen.queryByLabelText(T.foreignCountryLabel)).toBeNull()
    expect(screen.getByRole('button', { name: T.foreignRequestOpen })).toBeTruthy()
    expect(screen.getByText(T.foreignChangeNote)).toBeTruthy()
  })

  it('KIM-D77: a card with a lone country adds only the number, looked up first, under the stored country', async () => {
    const calls = install((call) => {
      if (call.method === 'GET') return json(taxView({ foreignTaxCountryCode: 'GB', foreignTaxNumber: null }))
      if (call.method === 'POST') return json({ countryCode: 'GB', taxNumber: 'SENTETIK-GB-1', duplicates: [] })
      return noContent()
    })
    renderPanel()
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: T.foreignAddNumberOpen }))
    expect(screen.queryByLabelText(T.foreignCountryLabel)).toBeNull()
    expect(document.querySelector('[data-state="foreign-tax-identity-stored-country"]')?.textContent)
      .toBe(`${T.foreignStoredCountryLabel}: GB`)
    const save = () => user.click(screen.getByRole('button', { name: T.foreignAddNumberSave }))
    await save()
    expect(await screen.findByText(T.foreignNumberRequired)).toBeTruthy()
    expect(puts(calls)).toHaveLength(0)

    await user.type(screen.getByLabelText(T.foreignNumberToAddLabel), ' SENTETIK-GB-1 ')
    await save()
    await waitFor(() => expect(puts(calls)).toHaveLength(1))
    expect(probes(calls)[0].body).toEqual({ countryCode: 'GB', taxNumber: 'SENTETIK-GB-1' })
    expect(puts(calls)[0].body).toEqual({ expectedVersion: '1', countryCode: 'GB', taxNumber: 'SENTETIK-GB-1' })
  })

  it('says a failed look-up out loud and still lets the user save with the explicit click', async () => {
    const calls = install((call) => {
      if (call.method === 'GET') return json(taxView())
      if (call.method === 'POST') return json({ code: 'unexpected' }, 500)
      return noContent()
    })
    renderPanel()
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: T.foreignOpen }))
    await user.type(screen.getByLabelText(T.foreignCountryLabel), 'FR')
    await user.type(screen.getByLabelText(T.foreignNumberLabel), 'SENTETIK-FR-1')
    await user.click(screen.getByRole('button', { name: T.foreignSave }))
    expect(await screen.findByText(/Mükerrer kontrolü yapılamadı/)).toBeTruthy()
    expect(puts(calls)).toHaveLength(0)
    await user.click(screen.getByRole('button', { name: T.saveAnyway }))
    await waitFor(() => expect(puts(calls)).toHaveLength(1))
    expect(puts(calls)[0].body).toEqual({ expectedVersion: '1', countryCode: 'FR', taxNumber: 'SENTETIK-FR-1' })
  })

  it('re-reads after a stored identity refusal and names it; the card warns about the stored pair on another card', async () => {
    let reads = 0
    const calls = install((call) => {
      if (call.method === 'GET') {
        reads += 1
        return json(taxView(reads === 1
          ? {}
          : { version: '2', foreignTaxCountryCode: 'DE', foreignTaxNumber: 'SENTETIK-DE-7', foreignDuplicates: [duplicate] }))
      }
      if (call.method === 'POST') return json({ countryCode: 'DE', taxNumber: 'SENTETIK-DE-8', duplicates: [] })
      return json({ code: 'foreign_tax_identity_change_requires_approval', status: 409 }, 409)
    })
    renderPanel()
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: T.foreignOpen }))
    await user.type(screen.getByLabelText(T.foreignCountryLabel), 'DE')
    await user.type(screen.getByLabelText(T.foreignNumberLabel), 'SENTETIK-DE-8')
    await user.click(screen.getByRole('button', { name: T.foreignSave }))

    expect(await screen.findByText(/kayıtlı bir yurt dışı vergi kimliği var/)).toBeTruthy()
    await waitFor(() => expect(reads).toBeGreaterThan(1))
    expect(await screen.findByText(T.foreignDuplicateTitle)).toBeTruthy()
    expect(document.querySelector('[data-state="foreign-tax-identity-duplicate"]')).not.toBeNull()
    expect(screen.queryByRole('button', { name: T.foreignOpen })).toBeNull()
    expect(puts(calls)).toHaveLength(1)
  })

  it('offers no foreign entry to a reader without the update grant', async () => {
    install(() => json(taxView({ viewer: { canUpdate: false, canApprove: false, isRequesterOfPending: false, isRequesterOfPendingForeignChange: false } })))
    renderPanel()
    expect(await screen.findByText(T.none)).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.foreignOpen })).toBeNull()
    expect(screen.queryByText(T.foreignChangeNote)).toBeNull()
  })
})

describe('KIM-D79 one kind of tax identity on the Cari card', () => {
  const T = TAX_IDENTITY_TEXT

  it('offers no foreign entry beside a VKN/TCKN and says why', async () => {
    install(() => json(taxView({ version: '2', taxIdentityNumber: '1234567890', kind: 'vkn' })))
    renderPanel()
    expect(await screen.findByText(T.kindNoteDomestic)).toBeTruthy()
    expect(document.querySelector('[data-state="tax-identity-kind-domestic"]')).not.toBeNull()
    expect(screen.queryByRole('button', { name: T.foreignOpen })).toBeNull()
    expect(screen.queryByText(T.foreignChangeNote)).toBeNull()
  })

  it('offers no VKN/TCKN entry beside a foreign identity, nor the tax office note, and says why', async () => {
    install(() => json(taxView({ version: '2', foreignTaxCountryCode: 'GB', foreignTaxNumber: null })))
    renderPanel()
    expect(await screen.findByText(T.kindNoteForeign)).toBeTruthy()
    expect(screen.queryByLabelText('VKN (10 hane) veya TCKN (11 hane)')).toBeNull()
    expect(document.querySelector('[data-state="tax-office-needs-number"]')).toBeNull()
    // KIM-D78: the number may still be added to the stored country.
    expect(screen.getByRole('button', { name: T.foreignAddNumberOpen })).toBeTruthy()
  })

  it('re-reads after a tax_identity_kind_conflict refusal and names it in Turkish', async () => {
    let reads = 0
    const calls = install((call) => {
      if (call.method === 'GET') {
        reads += 1
        return json(taxView(reads === 1 ? {} : { version: '2', taxIdentityNumber: '1234567890', kind: 'vkn' }))
      }
      if (call.method === 'POST') return json({ countryCode: 'DE', taxNumber: 'SENTETIK-DE-9', duplicates: [] })
      return json({ code: 'tax_identity_kind_conflict', status: 409 }, 409)
    })
    renderPanel()
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: T.foreignOpen }))
    await user.type(screen.getByLabelText(T.foreignCountryLabel), 'DE')
    await user.type(screen.getByLabelText(T.foreignNumberLabel), 'SENTETIK-DE-9')
    await user.click(screen.getByRole('button', { name: T.foreignSave }))

    expect(await screen.findByText(T.refusal.tax_identity_kind_conflict)).toBeTruthy()
    await waitFor(() => expect(reads).toBeGreaterThan(1))
    expect(await screen.findByText(T.kindNoteDomestic)).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.foreignOpen })).toBeNull()
    expect(puts(calls)).toHaveLength(1)
  })
})

describe('KIM-D80 change or removal of a stored foreign tax identity on the Cari card', () => {
  const T = TAX_IDENTITY_TEXT
  const PROBE_URL = '/api/v1/counterparties/foreign-tax-identity/duplicates'
  const REQUEST_URL = `/api/v1/counterparties/${PARTY}/foreign-tax-identity/change-request`
  const FOREIGN_REQUEST = '44444444-4444-4444-4444-444444444444'
  const duplicate = { partyId: OTHER, code: 'CAR-000002', legalName: 'SENTETIK Diger Cari', accountIsActive: false }
  const stored = { version: '3', foreignTaxCountryCode: 'DE', foreignTaxNumber: 'SENTETIK-DE-1' }
  const probes = (calls: readonly Call[]) => calls.filter((call) => call.method === 'POST' && call.url === PROBE_URL)
  const viewer = (over: Record<string, boolean> = {}) => ({
    canUpdate: true, canApprove: false, isRequesterOfPending: false, isRequesterOfPendingForeignChange: false, ...over,
  })
  function foreignChange(over: Record<string, unknown> = {}) {
    return {
      id: FOREIGN_REQUEST,
      status: 'pending',
      operation: 'change',
      currentCountryCode: 'DE',
      currentTaxNumber: 'SENTETIK-DE-1',
      proposedCountryCode: 'FR',
      proposedTaxNumber: 'SENTETIK-FR-1',
      reason: 'Yanlış ülke girilmiş',
      requestedBy: 'maker',
      requestedAtUtc: '2026-12-04T10:00:00+00:00',
      decidedBy: null,
      decidedAtUtc: null,
      decisionNote: null,
      proposedDuplicates: [],
      ...over,
    }
  }
  const removal = { operation: 'remove', proposedCountryCode: null, proposedTaxNumber: null }

  it('asks for a reason, refuses the stored identity again, looks the new pair up and sends the change for approval', async () => {
    let requested: Record<string, unknown> | null = null
    const calls = install((call) => {
      if (call.method === 'GET') {
        return json(taxView(requested === null
          ? stored
          : { ...stored, version: '3', pendingForeignChange: foreignChange(), viewer: viewer({ isRequesterOfPendingForeignChange: true }) }))
      }
      if (call.method === 'POST') return json({ countryCode: 'FR', taxNumber: 'SENTETIK-FR-1', duplicates: [] })
      requested = call.body as Record<string, unknown>
      return noContent()
    })
    renderPanel()
    const user = userEvent.setup()
    expect(await screen.findByText(T.foreignChangeNote)).toBeTruthy()
    await user.click(screen.getByRole('button', { name: T.foreignRequestOpen }))
    const country = screen.getByLabelText(T.foreignProposedCountryLabel)
    const number = screen.getByLabelText(T.foreignProposedNumberLabel)
    // The form opens on the stored identity; sending it unchanged, or without a reason, never leaves the form.
    expect((country as HTMLInputElement).value).toBe('DE')
    expect((number as HTMLInputElement).value).toBe('SENTETIK-DE-1')
    await user.click(screen.getByRole('button', { name: T.sendRequest }))
    expect(await screen.findByText(T.reasonRequired)).toBeTruthy()
    await user.type(screen.getByLabelText(T.reasonLabel), '  Yanlış ülke girilmiş ')
    await user.click(screen.getByRole('button', { name: T.sendRequest }))
    expect(await screen.findByText(T.foreignUnchanged)).toBeTruthy()
    await user.clear(country)
    await user.type(country, 'tr')
    await user.click(screen.getByRole('button', { name: T.sendRequest }))
    expect(await screen.findByText(T.foreignCountryInvalid)).toBeTruthy()
    expect(puts(calls)).toHaveLength(0)
    expect(probes(calls)).toHaveLength(0)

    await user.clear(country)
    await user.type(country, ' fr ')
    await user.clear(number)
    await user.type(number, ' SENTETIK-FR-1 ')
    await user.click(screen.getByRole('button', { name: T.sendRequest }))

    expect(await screen.findByText(T.foreignRequested)).toBeTruthy()
    expect(probes(calls)[0].body).toEqual({ countryCode: 'FR', taxNumber: 'SENTETIK-FR-1' })
    const [put] = puts(calls)
    expect(put.url).toBe(REQUEST_URL)
    expect(put.body).toEqual({
      expectedVersion: '3', operation: 'change', countryCode: 'FR', taxNumber: 'SENTETIK-FR-1', reason: 'Yanlış ülke girilmiş',
    })
    expect(put.headers['Idempotency-Key']).toMatch(/\S/)
    // The stored identity does not move; the proposer sees the pending request and no decision control.
    await waitFor(() => expect(document.querySelector('[data-state="foreign-tax-identity-own-request"]')).not.toBeNull())
    expect(document.querySelector('[data-foreign-tax-identity="DE"]')?.textContent).toBe('DE SENTETIK-DE-1')
    expect(document.querySelector('[data-proposed-foreign-tax-identity="FR"]')?.textContent).toBe('FR SENTETIK-FR-1')
    expect(screen.queryByRole('button', { name: 'Onayla' })).toBeNull()
    expect(screen.queryByRole('button', { name: T.foreignRequestOpen })).toBeNull()
  })

  it('asks for a removal with neither a country nor a number and no look-up', async () => {
    const calls = install((call) => (call.method === 'GET' ? json(taxView(stored)) : noContent()))
    renderPanel()
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: T.foreignRequestOpen }))
    await user.click(screen.getByLabelText(T.foreignOperationRemove))
    expect(screen.queryByLabelText(T.foreignProposedCountryLabel)).toBeNull()
    expect(screen.getByText(T.foreignRemovalNote)).toBeTruthy()
    await user.type(screen.getByLabelText(T.reasonLabel), 'Kimlik yanlış cariye girilmiş')
    await user.click(screen.getByRole('button', { name: T.sendRequest }))

    expect(await screen.findByText(T.foreignRequested)).toBeTruthy()
    expect(probes(calls)).toHaveLength(0)
    expect(puts(calls)[0].body).toEqual({
      expectedVersion: '3', operation: 'remove', countryCode: null, taxNumber: null, reason: 'Kimlik yanlış cariye girilmiş',
    })
  })

  it('sends the number of a lone stored country to the direct entry, and warns about a new pair before the second click', async () => {
    const calls = install((call) => {
      if (call.method === 'GET') return json(taxView({ ...stored, foreignTaxNumber: null }))
      if (call.method === 'POST') return json({ countryCode: 'FR', taxNumber: 'SENTETIK-FR-2', duplicates: [duplicate] })
      return noContent()
    })
    renderPanel()
    const user = userEvent.setup()
    // KIM-D78/D84: a lone stored country adds its number only directly; the request never carries it.
    expect(await screen.findByRole('button', { name: T.foreignAddNumberOpen })).toBeTruthy()
    await user.click(screen.getByRole('button', { name: T.foreignRequestOpen }))
    const country = screen.getByLabelText(T.foreignProposedCountryLabel)
    const number = screen.getByLabelText(T.foreignProposedNumberLabel)
    await user.type(number, 'SENTETIK-DE-2')
    await user.type(screen.getByLabelText(T.reasonLabel), 'Ülke yanlış girilmiş')
    await user.click(screen.getByRole('button', { name: T.sendRequest }))
    expect(await screen.findByText(T.foreignNumberEntryIsDirect)).toBeTruthy()
    expect(number.getAttribute('aria-invalid')).toBe('true')
    expect(probes(calls)).toHaveLength(0)
    expect(puts(calls)).toHaveLength(0)

    // A new country with its number stays a request: looked up, warned, sent only after the explicit second click.
    await user.clear(country)
    await user.type(country, 'FR')
    await user.clear(number)
    await user.type(number, 'SENTETIK-FR-2')
    await user.click(screen.getByRole('button', { name: T.sendRequest }))
    expect(screen.queryByText(T.foreignNumberEntryIsDirect)).toBeNull()
    expect(await screen.findByText(T.foreignDuplicateTitle)).toBeTruthy()
    expect(document.querySelector('[data-state="foreign-tax-identity-duplicate-before-save"]')).not.toBeNull()
    expect(puts(calls)).toHaveLength(0)
    await user.click(screen.getByRole('button', { name: T.sendAnyway }))
    await waitFor(() => expect(puts(calls)).toHaveLength(1))
    expect(probes(calls)).toHaveLength(1)
    expect(puts(calls)[0].body).toEqual({
      expectedVersion: '3', operation: 'change', countryCode: 'FR', taxNumber: 'SENTETIK-FR-2', reason: 'Ülke yanlış girilmiş',
    })
  })

  it('re-reads after a foreign_tax_number_entry_is_direct refusal and names it in Turkish', async () => {
    let refused = false
    const calls = install((call) => {
      if (call.method === 'GET') return json(taxView(refused ? { ...stored, foreignTaxNumber: null, version: '4' } : stored))
      if (call.method === 'POST') return json({ countryCode: 'DE', taxNumber: 'SENTETIK-DE-3', duplicates: [] })
      refused = true
      return json({ code: 'foreign_tax_number_entry_is_direct', status: 409 }, 409)
    })
    renderPanel()
    const user = userEvent.setup()
    // The card read a stored number; meanwhile it was emptied, so the server sees a number added to a lone country.
    await user.click(await screen.findByRole('button', { name: T.foreignRequestOpen }))
    const number = screen.getByLabelText(T.foreignProposedNumberLabel)
    await user.clear(number)
    await user.type(number, 'SENTETIK-DE-3')
    await user.type(screen.getByLabelText(T.reasonLabel), 'Numara düzeltildi')
    await user.click(screen.getByRole('button', { name: T.sendRequest }))

    expect(await screen.findByText(T.refusal.foreign_tax_number_entry_is_direct)).toBeTruthy()
    expect(puts(calls)).toHaveLength(1)
    // The fresh read offers the direct entry of the number.
    expect(await screen.findByRole('button', { name: T.foreignAddNumberOpen })).toBeTruthy()
  })

  it('lets another person approve a removal with a note, then shows the decision on the re-read card', async () => {
    let decided = false
    const calls = install((call) => {
      if (call.method === 'GET') {
        return json(taxView(decided
          ? {
              version: '4',
              lastDecidedForeignChange: foreignChange({
                ...removal, status: 'approved', decidedBy: 'checker', decidedAtUtc: '2026-12-04T11:00:00+00:00', decisionNote: 'Belge görüldü',
              }),
              viewer: viewer({ canUpdate: false, canApprove: true }),
            }
          : {
              ...stored,
              pendingForeignChange: foreignChange({ ...removal, proposedDuplicates: [] }),
              viewer: viewer({ canUpdate: false, canApprove: true }),
            }))
      }
      decided = true
      return noContent()
    })
    renderPanel()
    const user = userEvent.setup()
    expect(await screen.findByText(T.foreignPendingTitle)).toBeTruthy()
    expect(document.querySelector('[data-proposed-foreign-tax-identity="remove"]')?.textContent).toBe(T.foreignRemovalProposed)
    await user.type(screen.getByLabelText(T.noteLabel), ' Belge görüldü ')
    await user.click(screen.getByRole('button', { name: 'Onayla' }))

    expect(await screen.findByText(T.foreignRemovalApproved)).toBeTruthy()
    const [put] = puts(calls)
    expect(put.url).toBe(`${REQUEST_URL}/decision`)
    expect(put.body).toEqual({ expectedVersion: '3', changeRequestId: FOREIGN_REQUEST, decision: 'approve', note: 'Belge görüldü' })
    await waitFor(() =>
      expect(document.querySelector('[data-state="foreign-tax-identity-last-approved"]')?.textContent)
        .toBe(`${T.foreignLastApproved}: DE SENTETIK-DE-1 → ${T.foreignRemovalShort} (Belge görüldü)`))
    expect(document.querySelector('[data-foreign-tax-identity]')).toBeNull()
  })

  it('says a stale approval in the foreign identity words and re-reads; a proposed duplicate warns in the request', async () => {
    let reads = 0
    const calls = install((call) => {
      if (call.method === 'GET') {
        reads += 1
        return json(taxView({
          ...stored,
          pendingForeignChange: foreignChange({ proposedDuplicates: [duplicate] }),
          viewer: viewer({ canApprove: true }),
        }))
      }
      return json({ code: 'tax_identity_change_stale', status: 409 }, 409)
    })
    renderPanel()
    const user = userEvent.setup()
    expect(await screen.findByText(T.foreignProposedDuplicateTitle)).toBeTruthy()
    expect(document.querySelector('[data-state="foreign-tax-identity-proposed-duplicate"]')).not.toBeNull()
    // While a request is pending, no second request or direct entry is offered.
    expect(screen.queryByRole('button', { name: T.foreignRequestOpen })).toBeNull()
    await user.click(screen.getByRole('button', { name: 'Reddet' }))

    expect(await screen.findByText(T.foreignRefusal.tax_identity_change_stale)).toBeTruthy()
    expect(screen.queryByText(T.refusal.tax_identity_change_stale)).toBeNull()
    await waitFor(() => expect(reads).toBeGreaterThan(1))
    expect(puts(calls)[0].body).toEqual({ expectedVersion: '3', changeRequestId: FOREIGN_REQUEST, decision: 'reject', note: null })
  })

  it('tells a reader without the approve grant who decides, and offers a reader without the update grant no request', async () => {
    install(() => json(taxView({ ...stored, pendingForeignChange: foreignChange(), viewer: viewer({ canUpdate: false }) })))
    renderPanel()
    expect(await screen.findByText(T.foreignPendingNoApprover)).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Onayla' })).toBeNull()
    cleanup()
    install(() => json(taxView({ ...stored, viewer: viewer({ canUpdate: false }) })))
    renderPanel()
    expect(await screen.findByText('DE SENTETIK-DE-1')).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.foreignRequestOpen })).toBeNull()
    expect(screen.queryByText(T.foreignChangeNote)).toBeNull()
  })
})
