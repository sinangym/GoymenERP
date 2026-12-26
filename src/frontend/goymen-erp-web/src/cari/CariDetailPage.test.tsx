import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { cleanup, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient } from '@tanstack/react-query'
import { RouterProvider, createMemoryRouter } from 'react-router'
import { ShellProvider } from '../shell/ShellProvider'
import { shellRoutes } from '../shell/router'
import { SHELL_CAPABILITY_CONTRACT_VERSION } from '../shell/api'
import { CAPABILITY } from '../shell/capabilities'
import { PARTY_ROLE_FLAG } from './contract'

const A_ID = 'aaaaaaaa-0000-0000-0000-000000000001'
const B_ID = 'bbbbbbbb-0000-0000-0000-000000000002'
const PARTY = '11111111-1111-1111-1111-111111111111'
const ACC = 'cccccccc-1111-1111-1111-111111111111'
const B_ACC = 'dddddddd-2222-2222-2222-222222222222'

const IDENTITY = {
  userId: '99999999-9999-9999-9999-999999999999',
  displayName: 'Kullanıcı A',
  email: null,
  allowedCompanyIds: [A_ID, B_ID],
  mustChangePassword: false, localCredentialVersion: null, authenticationSessionBinding: null,
}
const DIRECTORY = [
  { id: A_ID, code: 'GDC', legalName: 'Göymen Demir Çelik', isPlaceholder: false },
  { id: B_ID, code: 'GSP', legalName: 'Göymen Sac Profil', isPlaceholder: false },
]

function json(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  })
}

function detail(over: Record<string, unknown> = {}) {
  return {
    id: PARTY,
    code: 'CAR-000001',
    kind: 1,
    legalName: 'Örnek Metal Sanayi ve Ticaret A.Ş.',
    tradeName: 'Örnek Metal',
    isActive: true,
    version: '3',
    companyAccounts: [
      {
        id: ACC,
        companyId: A_ID,
        roles: PARTY_ROLE_FLAG.Customer | PARTY_ROLE_FLAG.Supplier,
        isActive: true,
        version: '2',
        externalIntegrationCode: null, externalPurchaseIntegrationCode: null,
      },
    ],
    ...over,
  }
}

interface Config {
  capabilities?: readonly string[]
  detail?: (companyId: string | null, url: string) => Response
}

function installFetch(config: Config = {}) {
  const calls: { url: string; companyId: string | null }[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === 'string' ? input : input.toString()
      const companyId =
        (init?.headers as Record<string, string> | undefined)?.['X-Company-Id'] ?? null
      calls.push({ url, companyId })
      if (url.includes('/identity/me')) return json(IDENTITY)
      if (url.includes('/organization/companies')) return json(DIRECTORY)
      if (url.includes('/shell/capabilities'))
        return json({
          contractVersion: SHELL_CAPABILITY_CONTRACT_VERSION,
          generation: `gen-${companyId?.slice(-1) ?? 'x'}`,
          // The detail is a separate grant (#182). The default here holds BOTH because
          // these cases are about the screen's content; the grant matrix is exercised
          // explicitly in the capability tests below.
          capabilities:
            config.capabilities ?? [CAPABILITY.cariPartiesList, CAPABILITY.cariPartiesDetail],
        })
      if (/\/counterparties\/[^?]+/.test(url))
        return (config.detail ?? (() => json(detail())))(companyId, url)
      if (url.includes('/counterparties'))
        return json({ items: [], nextCursor: null, hasMore: false, totalCount: null, countScope: null })
      throw new Error(`unexpected fetch: ${url}`)
    }),
  )
  return { calls }
}

function renderAt(path: string) {
  const router = createMemoryRouter(shellRoutes, { initialEntries: [path] })
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } })
  render(
    <ShellProvider queryClient={queryClient}>
      <RouterProvider router={router} />
    </ShellProvider>,
  )
  return { queryClient, router }
}

/**
 * This screen resolves through four SEQUENTIAL round-trips — identity, directory,
 * capability, then the detail itself. Testing Library's 1s default is not a
 * generous budget for that under parallel test load, and the flake it produced
 * was a timeout, not a wrong assertion. Raising the ceiling does not weaken any
 * check; it stops the suite teaching everyone to re-run until green.
 */
const CHAIN = { timeout: 5000 } as const

function factValue(label: string): string | null {
  const dt = [...document.querySelectorAll('dt')].find((n) => n.textContent === label)
  return dt?.nextElementSibling?.textContent ?? null
}

async function findStateBlock(kind: string): Promise<HTMLElement> {
  return await waitFor(() => {
    const node = document.querySelector<HTMLElement>(`[data-state="${kind}"]`)
    if (node === null) throw new Error(`state block "${kind}" not rendered`)
    return node
  }, CHAIN)
}

beforeEach(() => {
  try {
    window.localStorage.clear()
  } catch {
    // ignore
  }
  vi.stubGlobal('navigator', { onLine: true })
})
afterEach(() => {
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

describe('C-03 core summary (spec §5.1)', () => {
  it('renders exactly the accepted fields from the real contract shape', async () => {
    const { calls } = installFetch()
    renderAt(`/cari/${PARTY}`)

    expect(await screen.findByRole('heading', { name: /Örnek Metal Sanayi/ }, CHAIN)).toBeTruthy()
    expect(factValue('Cari kodu')).toBe('CAR-000001')
    expect(factValue('Hukuki unvan')).toBe('Örnek Metal Sanayi ve Ticaret A.Ş.')
    expect(factValue('Ticari unvan')).toBe('Örnek Metal')
    expect(factValue('Tür')).toBe('Tüzel kişi')
    expect(factValue('Geçmiş ticari sınıflandırma')).toBe('Müşteri, Tedarikçi')

    // The company is named from the shell DIRECTORY, not from the record — the
    // response carries only an id. That is a second query, so it can resolve after
    // the detail does; until it has, the field honestly shows a dash rather than
    // guessing a name from the id.
    await waitFor(() => {
      expect(factValue('Aktif şirket')).toBe('Göymen Demir Çelik (GDC)')
    }, CHAIN)

    const call = calls.find((c) => /\/counterparties\/[^?]+/.test(c.url))
    expect(call?.companyId).toBe(A_ID)
  })

  it('puts each fact under the thing it is about: shared identity vs this account', async () => {
    installFetch()
    renderAt(`/cari/${PARTY}`)
    await screen.findByRole('heading', { name: /Örnek Metal Sanayi/ }, CHAIN)

    const identity = document.querySelector('[data-section="identity"]')
    const account = document.querySelector('[data-section="account"]')
    expect(identity).toBeTruthy()
    expect(account).toBeTruthy()
    expect(identity?.querySelector('h2')?.textContent).toBe('Kimlik')
    expect(account?.querySelector('h2')?.textContent).toBe('Bu şirketteki hesap')

    const labels = (root: Element | null) =>
      [...(root?.querySelectorAll('dt') ?? [])].map((node) => node.textContent)
    // One Party is shared by every authorized company; the account under it belongs to
    // one of them. A fact filed under the wrong one is misinformation, not layout.
    expect(labels(identity)).toEqual(['Cari kodu', 'Hukuki unvan', 'Ticari unvan', 'Tür', 'Taraf durumu'])
    expect(labels(account)).toEqual([
      'Aktif şirket', 'Şirket hesabı durumu', 'Geçmiş ticari sınıflandırma', 'Mikro satış (müşteri) kodu',
      'Mikro alış (tedarikçi) kodu',
    ])

    // The global state stays out of the company section and vice versa: a passive
    // account must never be readable as a passive counterparty.
    expect(identity?.querySelector('[data-party-state]')).toBeTruthy()
    expect(identity?.querySelector('[data-account-state]')).toBeNull()
    expect(account?.querySelector('[data-account-state]')).toBeTruthy()
    expect(account?.querySelector('[data-party-state]')).toBeNull()
  })

  it('keeps the global Party state and the company account state separate', async () => {
    installFetch({
      detail: () =>
        json(
          detail({
            isActive: true,
            companyAccounts: [
              { id: ACC, companyId: A_ID, roles: PARTY_ROLE_FLAG.Customer, isActive: false, version: '2', externalIntegrationCode: null, externalPurchaseIntegrationCode: null },
            ],
          }),
        ),
    })
    renderAt(`/cari/${PARTY}`)
    await screen.findByRole('heading', { name: /Örnek Metal/ }, CHAIN)
    expect(factValue('Taraf durumu')).toBe('Aktif')
    expect(factValue('Şirket hesabı durumu')).toBe('Pasif')
  })

  it('shows the KIM-D60 accounting program code on the company account and says when none is entered', async () => {
    installFetch({
      detail: () => json(detail({
        companyAccounts: [{ id: ACC, companyId: A_ID, roles: PARTY_ROLE_FLAG.Customer, isActive: true, version: '2',
          externalIntegrationCode: 'SENTETIK-120.01.001', externalPurchaseIntegrationCode: 'SENTETIK-320.01.001' }],
      })),
    })
    renderAt(`/cari/${PARTY}`)
    await screen.findByRole('heading', { name: /Örnek Metal/ }, CHAIN)
    expect(factValue('Mikro satış (müşteri) kodu')).toBe('SENTETIK-120.01.001')
    // KIM-D92: the purchase (supplier) code of the same account beside it.
    expect(factValue('Mikro alış (tedarikçi) kodu')).toBe('SENTETIK-320.01.001')
    const account = document.querySelector('[data-section="account"]')
    expect(account?.querySelector('[data-integration-code="present"]')).toBeTruthy()
    expect(account?.querySelector('[data-purchase-integration-code="present"]')).toBeTruthy()
    expect(document.querySelector('[data-section="identity"]')?.textContent).not.toContain('SENTETIK-320.01.001')
    expect(document.querySelector('[data-section="identity"]')?.textContent).not.toContain('SENTETIK-120.01.001')
  })

  it('states an absent accounting program code instead of leaving the line empty', async () => {
    installFetch({ detail: () => json(detail()) })
    renderAt(`/cari/${PARTY}`)
    await screen.findByRole('heading', { name: /Örnek Metal/ }, CHAIN)
    expect(factValue('Mikro satış (müşteri) kodu')).toBe('Girilmemiş')
    expect(factValue('Mikro alış (tedarikçi) kodu')).toBe('Girilmemiş')
    expect(document.querySelector('[data-integration-code="absent"]')).toBeTruthy()
    expect(document.querySelector('[data-purchase-integration-code="absent"]')).toBeTruthy()
  })

  it('offers the KIM-D72 Mikro code editor only under its own control, seeded from the account read', async () => {
    installFetch({
      capabilities: [CAPABILITY.cariPartiesList, CAPABILITY.cariPartiesDetail, 'cari.accounts.integration-code.update'],
      detail: () => json(detail({
        companyAccounts: [{ id: ACC, companyId: A_ID, roles: PARTY_ROLE_FLAG.Customer, isActive: true, version: '7',
          externalIntegrationCode: 'SENTETIK-120.01.001', externalPurchaseIntegrationCode: 'SENTETIK-320.01.001' }],
      })),
    })
    renderAt(`/cari/${PARTY}`)
    await screen.findByRole('heading', { name: /Örnek Metal/ }, CHAIN)
    const field = screen.getByLabelText('Mikro satış kodunu değiştir') as HTMLInputElement
    expect(field.value).toBe('SENTETIK-120.01.001')
    // KIM-D92: the purchase code has its own editor under the same control, seeded from its own field.
    const purchase = screen.getByLabelText('Mikro alış kodunu değiştir') as HTMLInputElement
    expect(purchase.value).toBe('SENTETIK-320.01.001')
    // It belongs to the selected company's account, not to the shared identity.
    expect(document.querySelector('[data-section="account"]')?.contains(field)).toBe(true)
    expect(document.querySelector('[data-section="account"]')?.contains(purchase)).toBe(true)

    cleanup()
    // The basic edit capability does not open it (KIM-D72: a separate permission).
    installFetch({
      capabilities: [CAPABILITY.cariPartiesList, CAPABILITY.cariPartiesDetail, 'cari.accounts.contact.update'],
    })
    renderAt(`/cari/${PARTY}`)
    await screen.findByRole('heading', { name: /Örnek Metal/ }, CHAIN)
    expect(screen.queryByLabelText('Mikro satış kodunu değiştir')).toBeNull()
    expect(screen.queryByLabelText('Mikro alış kodunu değiştir')).toBeNull()
    expect(document.querySelector('[data-testid="cari-integration-code-editor"]')).toBeNull()
    expect(document.querySelector('[data-testid="cari-purchase-integration-code-editor"]')).toBeNull()
  })

  it('draws the FNS-D121 IBAN panel only with its read control and never asks for the list without it', async () => {
    const ibans = (companyId: string | null, url: string) => url.includes('/ibans')
      ? json({ companyId, partyId: PARTY, ibans: [], requests: [] })
      : json(detail())
    const granted = installFetch({
      capabilities: [CAPABILITY.cariPartiesList, CAPABILITY.cariPartiesDetail, 'cari.party-ibans.read'],
      detail: ibans,
    })
    renderAt(`/cari/${PARTY}`)
    await screen.findByRole('heading', { name: /Örnek Metal/ }, CHAIN)
    expect(await screen.findByText('Bu cari için IBAN kaydı yok.', {}, CHAIN)).toBeTruthy()
    // Read without manage: the list is drawn, the add form is not.
    expect(screen.queryByRole('button', { name: 'IBAN ekle' })).toBeNull()
    expect(granted.calls.some((call) => call.url.includes('/ibans'))).toBe(true)

    cleanup()
    const ungranted = installFetch({ capabilities: [CAPABILITY.cariPartiesList, CAPABILITY.cariPartiesDetail], detail: ibans })
    renderAt(`/cari/${PARTY}`)
    await screen.findByRole('heading', { name: /Örnek Metal/ }, CHAIN)
    expect(document.querySelector('[data-section="party-ibans"]')).toBeNull()
    expect(screen.queryByText('IBAN listesini görme yetkiniz yok.')).toBeNull()
    expect(ungranted.calls.some((call) => call.url.includes('/ibans'))).toBe(false)
  })

  it('offers the contact editor only where the server granted its capability', async () => {
    /**
     * A button whose only function is to fail is worse than no button. The API
     * re-authorizes the basic update on every request regardless — this gate decides
     * what the card OFFERS, and an ungranted editor is simply not advertised.
     */
    installFetch({
      capabilities: [CAPABILITY.cariPartiesList, CAPABILITY.cariPartiesDetail, 'cari.accounts.contact.update'],
    })
    renderAt(`/cari/${PARTY}`)
    await screen.findByRole('heading', { name: /Örnek Metal/ }, CHAIN)
    const link = screen.getByRole('link', { name: 'İletişim ve adres bilgilerini düzenle' })
    expect(link.getAttribute('href')).toBe(`/cari/${PARTY}/bilgiler`)
    // It lives with the account, not with the shared identity: what it edits belongs to
    // this company alone.
    expect(document.querySelector('[data-section="account"]')?.contains(link)).toBe(true)

    cleanup()
    installFetch({ capabilities: [CAPABILITY.cariPartiesList, CAPABILITY.cariPartiesDetail] })
    renderAt(`/cari/${PARTY}`)
    await screen.findByRole('heading', { name: /Örnek Metal/ }, CHAIN)
    expect(screen.queryByRole('link', { name: 'İletişim ve adres bilgilerini düzenle' })).toBeNull()
  })

  it('opens only this company account ledger through the advertised Finance route', async () => {
    installFetch({
      capabilities: [
        CAPABILITY.cariPartiesDetail,
        CAPABILITY.financePartyLedgerCari,
      ],
    })
    const { router } = renderAt(`/cari/${PARTY}`)
    await screen.findByRole('heading', { name: /Örnek Metal/ }, CHAIN)

    const link = screen.getByRole('link', { name: 'Cari hesap ekstresini aç' })
    expect(document.querySelector('[data-section="account"]')?.contains(link)).toBe(true)
    expect(link.getAttribute('href')).toBe(
      `/cari/hesap-takibi?ekstreCari=${PARTY}&ekstreHesap=${ACC}`,
    )
    await userEvent.click(link)
    await waitFor(() => {
      expect(router.state.location.pathname).toBe('/cari/hesap-takibi')
      expect(router.state.location.search).toBe(`?ekstreCari=${PARTY}&ekstreHesap=${ACC}`)
    }, CHAIN)
  })

  it('offers the Finance entries for this company account only under their own capabilities', async () => {
    installFetch({
      capabilities: [CAPABILITY.cariPartiesDetail, CAPABILITY.financeReceiptsDraft, CAPABILITY.financeManualBankPaymentsCreate],
    })
    renderAt(`/cari/${PARTY}`)
    await screen.findByRole('heading', { name: /Örnek Metal/ }, CHAIN)
    const actions = screen.getByRole('navigation', { name: 'Finans işlemleri' })
    expect(document.querySelector('[data-section="account"]')?.contains(actions)).toBe(true)
    expect(screen.getByRole('link', { name: 'Tahsilat taslağı' }).getAttribute('href'))
      .toBe(`/finans/tahsilatlar/yeni?partyId=${PARTY}&companyAccountId=${ACC}`)
    expect(screen.getByRole('link', { name: 'Çek/senet al' }).getAttribute('href'))
      .toBe(`/finans/tahsilatlar/yeni?partyId=${PARTY}&companyAccountId=${ACC}&arac=cek`)
    expect(screen.getByRole('link', { name: 'Giden ödeme' }).getAttribute('href'))
      .toBe(`/finans/odemeler/yeni?partyId=${PARTY}&companyAccountId=${ACC}`)
    expect(screen.queryByRole('link', { name: 'Verilen çek' })).toBeNull()

    cleanup()
    installFetch({ capabilities: [CAPABILITY.cariPartiesDetail] })
    renderAt(`/cari/${PARTY}`)
    await screen.findByRole('heading', { name: /Örnek Metal/ }, CHAIN)
    expect(screen.queryByRole('navigation', { name: 'Finans işlemleri' })).toBeNull()
  })

  it('does not advertise the ledger without the party-ledger (Cari) capability', async () => {
    installFetch({ capabilities: [CAPABILITY.cariPartiesDetail] })
    renderAt(`/cari/${PARTY}`)
    await screen.findByRole('heading', { name: /Örnek Metal/ }, CHAIN)
    expect(screen.queryByRole('link', { name: 'Cari hesap ekstresini aç' })).toBeNull()
  })

  it('does not link a missing or foreign-company account', async () => {
    for (const companyAccounts of [
      [],
      [{ id: ACC, companyId: B_ID, roles: PARTY_ROLE_FLAG.Customer, isActive: true, version: '2' }],
    ]) {
      cleanup()
      installFetch({
        capabilities: [CAPABILITY.cariPartiesDetail, CAPABILITY.financePartyLedgerCari],
        detail: () => json(detail({ companyAccounts })),
      })
      renderAt(`/cari/${PARTY}`)
      expect(await findStateBlock('malformed-response')).toBeTruthy()
      expect(screen.queryByRole('link', { name: 'Cari hesap ekstresini aç' })).toBeNull()
      expect(document.body.textContent).not.toContain('Örnek Metal')
    }
  })

  it('rebinds the ledger link to the freshly read account after a company switch', async () => {
    const { calls } = installFetch({
      capabilities: [CAPABILITY.cariPartiesDetail, CAPABILITY.financePartyLedgerCari],
      detail: (companyId) => json(detail({
        companyAccounts: [{
          id: companyId === B_ID ? B_ACC : ACC,
          companyId: companyId === B_ID ? B_ID : A_ID,
          roles: PARTY_ROLE_FLAG.Customer,
          isActive: true,
          version: '2',
          externalIntegrationCode: null, externalPurchaseIntegrationCode: null,
        }],
      })),
    })
    renderAt(`/cari/${PARTY}`)
    const oldLink = await screen.findByRole('link', { name: 'Cari hesap ekstresini aç' }, CHAIN)
    expect(oldLink.getAttribute('href')).toContain(`ekstreHesap=${ACC}`)

    await userEvent.selectOptions(screen.getByRole('combobox', { name: 'Şirket' }), B_ID)
    await waitFor(() => {
      const link = screen.getByRole('link', { name: 'Cari hesap ekstresini aç' })
      expect(link.getAttribute('href')).toBe(
        `/cari/hesap-takibi?ekstreCari=${PARTY}&ekstreHesap=${B_ACC}`,
      )
      expect(calls.some((call) => call.companyId === B_ID && call.url.includes(`/counterparties/${PARTY}`))).toBe(true)
    }, CHAIN)
    expect(document.querySelector(`a[href*="ekstreHesap=${ACC}"]`)).toBeNull()
  })

  it('shows no balance, risk, limit, stock or order field (mockTruthForbidden)', async () => {
    installFetch()
    renderAt(`/cari/${PARTY}`)
    await screen.findByRole('heading', { name: /Örnek Metal/ }, CHAIN)
    const text = document.body.textContent ?? ''
    for (const forbidden of ['Bakiye', 'Risk', 'Limit', 'Stok', 'Sipariş', 'Açık kalem', 'Teminat']) {
      expect(text).not.toContain(forbidden)
    }
    // and no empty placeholder pretending a value exists but is zero
    expect(text).not.toMatch(/\b0,00\b/)
  })

  it('omits the trade name when it adds nothing', async () => {
    installFetch({ detail: () => json(detail({ tradeName: null })) })
    renderAt(`/cari/${PARTY}`)
    await screen.findByRole('heading', { name: /Örnek Metal/ }, CHAIN)
    expect(factValue('Ticari unvan')).toBeNull()
  })
})

describe('C-03 non-disclosure (spec §6)', () => {
  it('a 404 reveals nothing — not the id, not a partial name, not a heading', async () => {
    installFetch({ detail: () => json({ code: 'not_found', title: 'Bulunamadı' }, 404) })
    renderAt(`/cari/${PARTY}`)

    expect(await findStateBlock('not-found')).toBeTruthy()
    const text = document.body.textContent ?? ''
    // The heading must stay generic: naming the record would confirm it exists.
    expect(screen.getByRole('heading', { name: 'Cari 360' })).toBeTruthy()
    expect(text).not.toContain(PARTY)
    expect(text).not.toContain('Örnek Metal')
  })

  it('a foreign-company account rejects the WHOLE record, not just a field', async () => {
    installFetch({
      detail: () =>
        json(
          detail({
            companyAccounts: [
              { id: ACC, companyId: B_ID, roles: PARTY_ROLE_FLAG.Customer, isActive: true, version: '2', externalIntegrationCode: null, externalPurchaseIntegrationCode: null },
            ],
          }),
        ),
    })
    renderAt(`/cari/${PARTY}`)
    expect(await findStateBlock('malformed-response')).toBeTruthy()
    // Showing the legal name while rejecting its account would leak the record.
    expect(document.body.textContent).not.toContain('Örnek Metal')
  })

  it('without the capability, a deep link mounts nothing and calls no API', async () => {
    const { calls } = installFetch({ capabilities: [] })
    renderAt(`/cari/${PARTY}`)
    await findStateBlock('not-found')
    expect(screen.queryByRole('heading', { name: 'Cari 360' })).toBeNull()
    expect(calls.some((c) => /\/counterparties\//.test(c.url))).toBe(false)
  })
})

describe('C-03 context binding (spec §6)', () => {
  it('a company switch does not carry the old Cari name into the new context', async () => {
    installFetch({
      detail: (companyId) =>
        companyId === A_ID
          ? json(detail())
          : json({ code: 'not_found', title: 'Bulunamadı' }, 404),
    })
    renderAt(`/cari/${PARTY}`)
    await screen.findByRole('heading', { name: /Örnek Metal/ }, CHAIN)

    await userEvent.selectOptions(screen.getByRole('combobox', { name: 'Şirket' }), B_ID)

    // The name lives in the heading here, so a stale render would put one
    // company's counterparty under another company's label.
    await findStateBlock('not-found')
    expect(document.body.textContent).not.toContain('Örnek Metal')
    expect(screen.getByRole('heading', { name: 'Cari 360' })).toBeTruthy()
  })

  it('offers a way back to the list from every state', async () => {
    installFetch({ detail: () => json({ code: 'not_found' }, 404) })
    renderAt(`/cari/${PARTY}`)
    await findStateBlock('not-found')
    const back = screen.getByRole('link', { name: /listesine dön/ })
    expect(back.getAttribute('href')).toBe('/cari')
  })

  // The other direction, and it is the one the normal-runtime slice creates: C-03 is published
  // BEFORE C-01, so a card can exist while `/cari` is not a mounted route. An unguarded return
  // would then land the user on the shell's neutral not-found block from a control that promises
  // the opposite — the M-04 row-link defect. Pinned both ways, because a one-way pin passes just as
  // well when the link is never drawn at all.
  it('offers NO way back when the list is not published, and the card still works', async () => {
    installFetch({ capabilities: [CAPABILITY.cariPartiesDetail] })
    renderAt(`/cari/${PARTY}`)
    await screen.findByRole('heading', { name: /Örnek Metal/ }, CHAIN)

    expect(screen.queryByRole('link', { name: /listesine dön/ })).toBeNull()
    expect(document.querySelectorAll('a[href="/cari"]')).toHaveLength(0)
  })
})

describe('C-03 accessibility', () => {
  it('one heading, definition list semantics, reachable back link', async () => {
    installFetch()
    renderAt(`/cari/${PARTY}`)
    await screen.findByRole('heading', { name: /Örnek Metal/ }, CHAIN)

    expect(document.querySelectorAll('h1')).toHaveLength(1)
    const list = document.querySelector('dl')
    expect(list).not.toBeNull()
    expect(within(list as HTMLElement).getAllByRole('term').length).toBeGreaterThan(4)
    expect(screen.getByRole('link', { name: /listesine dön/ })).toBeTruthy()
  })

  it('a passive state is not signalled by colour alone', async () => {
    installFetch({
      detail: () =>
        json(
          detail({
            isActive: false,
            companyAccounts: [
              { id: ACC, companyId: A_ID, roles: PARTY_ROLE_FLAG.Customer, isActive: false, version: '2', externalIntegrationCode: null, externalPurchaseIntegrationCode: null },
            ],
          }),
        ),
    })
    renderAt(`/cari/${PARTY}`)
    await screen.findByRole('heading', { name: /Örnek Metal/ }, CHAIN)
    expect(factValue('Taraf durumu')).toBe('Pasif')
    expect(factValue('Şirket hesabı durumu')).toBe('Pasif')
  })
})

describe('C-03 capability matrix — the detail is a SEPARATE grant (#182)', () => {
  // Codex required this matrix on #172: holding the list must not imply holding
  // the detail, and the reserved static paths must not be swallowed by the param
  // route. Each case asserts the REQUEST COUNT as well as the render, because
  // "did not display it" and "did not ask for it" are different guarantees and
  // only the second one is authorization.

  it('list-only: the detail route closes and no detail read is issued', async () => {
    const { calls } = installFetch({ capabilities: [CAPABILITY.cariPartiesList] })
    renderAt(`/cari/${PARTY}`)

    expect(await findStateBlock('not-found')).toBeTruthy()
    expect(screen.queryByRole('heading', { name: /Cari 360/i })).toBeNull()
    expect(
      calls.some((c) => c.url.includes(`/counterparties/${PARTY}`)),
      'a detail read was issued without the detail capability',
    ).toBe(false)
  })

  it('detail-only: the detail opens even without the list grant', async () => {
    // The two grants are independent in both directions. If the detail silently
    // required the list, the frontend would be narrowing a grant the server made.
    installFetch({ capabilities: [CAPABILITY.cariPartiesDetail] })
    renderAt(`/cari/${PARTY}`)

    expect(await screen.findByRole('heading', { name: /Cari 360/i })).toBeTruthy()
  })

  it('both: the detail opens', async () => {
    installFetch({
      capabilities: [CAPABILITY.cariPartiesList, CAPABILITY.cariPartiesDetail],
    })
    renderAt(`/cari/${PARTY}`)
    expect(await screen.findByRole('heading', { name: /Cari 360/i })).toBeTruthy()
  })

  it('none: the detail route closes non-disclosingly and asks for nothing', async () => {
    const { calls } = installFetch({ capabilities: [] })
    renderAt(`/cari/${PARTY}`)

    expect(await findStateBlock('not-found')).toBeTruthy()
    expect(calls.some((c) => c.url.includes('/counterparties'))).toBe(false)
  })

  it('reserved static paths are not read as a party id', async () => {
    // `/cari/yeni` and `/cari/sirkete-bagla` are declared by the server and not
    // implemented here. Without a reserved route ahead of `:partyId`, the detail
    // screen mounts and issues a read for a record that cannot exist.
    for (const path of ['/cari/yeni', '/cari/sirkete-bagla']) {
      cleanup()
      const { calls } = installFetch({
        capabilities: [CAPABILITY.cariPartiesList, CAPABILITY.cariPartiesDetail],
      })
      renderAt(path)

      expect(await findStateBlock('not-found'), `${path} did not close`).toBeTruthy()
      expect(
        calls.some((c) => c.url.includes('/counterparties/')),
        `${path} was read as a party id`,
      ).toBe(false)
    }
  })
})

describe('C-03 a counterparty with no commercial role (ILK_DILIM §7)', () => {
  it('renders the record and states that the field is not required', async () => {
    installFetch({
      detail: () =>
        json(
          detail({
            companyAccounts: [
              { id: ACC, companyId: A_ID, roles: 0, isActive: true, version: '2', externalIntegrationCode: null, externalPurchaseIntegrationCode: null },
            ],
          }),
        ),
    })
    renderAt(`/cari/${PARTY}`)

    // The heading proves the whole record resolved: before the decoder accepted 0,
    // a role-less counterparty was `malformed` and this screen showed an error.
    await screen.findByRole('heading', { name: /Örnek Metal Sanayi/ })
    expect(factValue('Geçmiş ticari sınıflandırma')).toBe('Ticari rol yok — bu alan zorunlu değil')
  })

  it('does not present the absence as a gap in the record', async () => {
    installFetch({
      detail: () =>
        json(
          detail({
            companyAccounts: [
              { id: ACC, companyId: A_ID, roles: 0, isActive: true, version: '2', externalIntegrationCode: null, externalPurchaseIntegrationCode: null },
            ],
          }),
        ),
    })
    renderAt(`/cari/${PARTY}`)
    await screen.findByRole('heading', { name: /Örnek Metal Sanayi/ })

    const facts = document.querySelector('dl')?.textContent ?? ''
    expect(facts).not.toMatch(/eksik|belirtilmemiş|sınıflandırılmamış|yetkisiz/i)
    // The two state facts are unchanged by it — no role is not passive.
    expect(factValue('Taraf durumu')).toBe('Aktif')
    expect(factValue('Şirket hesabı durumu')).toBe('Aktif')
  })

  it('still fails closed on an unknown role bit', async () => {
    installFetch({
      detail: () =>
        json(
          detail({
            companyAccounts: [
              { id: ACC, companyId: A_ID, roles: 16, isActive: true, version: '2', externalIntegrationCode: null, externalPurchaseIntegrationCode: null },
            ],
          }),
        ),
    })
    renderAt(`/cari/${PARTY}`)

    expect(await findStateBlock('malformed-response')).toBeTruthy()
  })
})
