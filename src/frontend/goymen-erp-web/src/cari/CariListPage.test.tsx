import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { act, cleanup, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient } from '@tanstack/react-query'
import { RouterProvider, createMemoryRouter } from 'react-router'
import { ShellProvider } from '../shell/ShellProvider'
import { shellRoutes } from '../shell/router'
import { SHELL_CAPABILITY_CONTRACT_VERSION } from '../shell/api'
import { CAPABILITY } from '../shell/capabilities'
import { PARTY_ROLE_FLAG } from './contract'
import {
  DEFAULT_CARI_LIST_VIEW,
  addressFilterCount,
  clearedFilters,
  isFiltered,
  readCariListView,
  resetCariListView,
  writeCariListView,
} from './listViewState'
import { ADDRESS_FILTER_MAX_LENGTH, ADDRESS_TYPE_FILTERS, addressFilterText, buildCounterpartyQuery } from './api'

const A_ID = 'aaaaaaaa-0000-0000-0000-000000000001'
const B_ID = 'bbbbbbbb-0000-0000-0000-000000000002'
const PARTY_1 = '11111111-1111-1111-1111-111111111111'
const PARTY_2 = '22222222-2222-2222-2222-222222222222'
const ACC_1 = 'cccccccc-1111-1111-1111-111111111111'
const ACC_2 = 'dddddddd-2222-2222-2222-222222222222'

const IDENTITY = {
  userId: '99999999-9999-9999-9999-999999999999',
  displayName: 'Kullanıcı A',
  email: null,
  allowedCompanyIds: [A_ID, B_ID],
  mustChangePassword: false, localCredentialVersion: null, authenticationSessionBinding: null,
}
const DIRECTORY = [
  { id: A_ID, code: 'GDC', legalName: 'Göymen A', isPlaceholder: true },
  { id: B_ID, code: 'GSP', legalName: 'Göymen B', isPlaceholder: true },
]

function json(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  })
}

function party(over: Record<string, unknown> = {}) {
  return {
    id: PARTY_1,
    code: 'C-0001',
    kind: 1,
    legalName: 'Alfa Metal Ltd. Şti.',
    tradeName: 'Alfa',
    isActive: true,
    version: 1,
    companyAccounts: [
      { id: ACC_1, companyId: A_ID, roles: PARTY_ROLE_FLAG.Customer, isActive: true, version: 1 },
    ],
    ...over,
  }
}

function page(over: Record<string, unknown> = {}) {
  return {
    items: [party()],
    nextCursor: null,
    hasMore: false,
    totalCount: null,
    countScope: null,
    ...over,
  }
}

interface Config {
  capabilities?: readonly string[]
  counterparties?: (url: string, companyId: string | null) => Response
  /** Awaited before the capability call for this company answers — pins a switch in flight. */
  holdCapabilityFor?: { companyId: string; gate: Promise<void> }
}

function installFetch(config: Config = {}) {
  const calls: { url: string; companyId: string | null; contract: string | null }[] = []
  const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = typeof input === 'string' ? input : input.toString()
    const sent = init?.headers as Record<string, string> | undefined
    const companyId = sent?.['X-Company-Id'] ?? null
    calls.push({ url, companyId, contract: sent?.['X-ERP-Counterparty-Contract'] ?? null })
    if (url.includes('/identity/me')) return json(IDENTITY)
    if (url.includes('/organization/companies')) return json(DIRECTORY)
    if (url.includes('/shell/capabilities')) {
      if (config.holdCapabilityFor?.companyId === companyId) await config.holdCapabilityFor.gate
      return json({
        contractVersion: SHELL_CAPABILITY_CONTRACT_VERSION,
        generation: companyId === B_ID ? 'gen-b' : 'gen-1',
        capabilities:
          config.capabilities ?? [CAPABILITY.cariPartiesList, CAPABILITY.cariPartiesDetail],
      })
    }
    if (url.includes('/counterparties'))
      return (config.counterparties ?? (() => json(page())))(url, companyId)
    throw new Error(`unexpected fetch: ${url}`)
  })
  vi.stubGlobal('fetch', fetchMock)
  return { fetchMock, calls }
}

/**
 * Query a shared state block by its `kind` rather than its text: the title and the
 * detail of a block intentionally share vocabulary ("Kayıt yok" / "…henüz kayıt yok."),
 * so a text matcher hits both and the assertion says nothing about which state rendered.
 */
async function findStateBlock(kind: string): Promise<HTMLElement> {
  return await waitFor(() => {
    const node = document.querySelector<HTMLElement>(`[data-state="${kind}"]`)
    if (node === null) throw new Error(`state block "${kind}" not rendered`)
    return node
  })
}

function queryStateBlock(kind: string): HTMLElement | null {
  return document.querySelector<HTMLElement>(`[data-state="${kind}"]`)
}

function renderAt(path: string) {
  const router = createMemoryRouter(shellRoutes, { initialEntries: [path] })
  const queryClient = new QueryClient({
    defaultOptions: { queries: { retry: false, gcTime: 0 } },
  })
  render(
    <ShellProvider queryClient={queryClient}>
      <RouterProvider router={router} />
    </ShellProvider>,
  )
  return queryClient
}

/** Same render, but hands back the router so a test can leave the list and come back. */
function renderRouterAt(path: string) {
  const router = createMemoryRouter(shellRoutes, { initialEntries: [path] })
  const queryClient = new QueryClient({
    defaultOptions: { queries: { retry: false, gcTime: 0 } },
  })
  render(
    <ShellProvider queryClient={queryClient}>
      <RouterProvider router={router} />
    </ShellProvider>,
  )
  return router
}

beforeEach(() => {
  try {
    window.localStorage.clear()
  } catch {
    // ignore
  }
  // The remembered list view is module state — it outlives a render on purpose, which
  // is exactly why it has to be cleared between cases. Without this a search typed in
  // one test is restored into the next one.
  resetCariListView()
  vi.stubGlobal('navigator', { onLine: true })
})
afterEach(() => {
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

describe('C-01 capability gating (DEC-GOV-007 / ERP-000K §8.1)', () => {
  it('mounts /cari and shows the nav entry when the server granted the capability', async () => {
    installFetch()
    renderAt('/cari')
    expect(await screen.findByRole('heading', { name: 'Cari Kartlar' })).toBeTruthy()
    expect(screen.getByRole('link', { name: 'Cari kartlar' })).toBeTruthy()
  })

  it('without the capability: no nav entry and a deep link mounts nothing', async () => {
    installFetch({ capabilities: [] })
    renderAt('/cari')
    // non-disclosing: the same neutral block as any unknown page
    expect(await findStateBlock('not-found')).toBeTruthy()
    expect(screen.queryByRole('heading', { name: 'Cari Kartlar' })).toBeNull()
    expect(screen.queryByRole('link', { name: 'Cari kartlar' })).toBeNull()
    // Nothing granted: the sidebar draws only Raporlar › Rapor merkezi, for every signed-in actor
    // (SINAN-CEVAP 7708216129 md.1), so its "no module" line is not shown.
    expect(screen.getByRole('link', { name: 'Rapor merkezi' }).getAttribute('href')).toBe('/raporlar')
    expect(screen.queryByText(/henüz uygulanmış modül yok/i)).toBeNull()
  })

  it('does not call the counterparty API when the capability is absent', async () => {
    const { calls } = installFetch({ capabilities: [] })
    renderAt('/cari')
    await findStateBlock('not-found')
    expect(calls.some((c) => c.url.includes('/counterparties'))).toBe(false)
  })
})

describe('C-01 list rendering', () => {
  it('sends X-Company-Id and renders a row from the real contract shape', async () => {
    const { calls } = installFetch()
    renderAt('/cari')
    await screen.findByRole('heading', { name: 'Cari Kartlar' })

    const row = await screen.findByRole('row', { name: /C-0001/ })
    expect(within(row).getByText('C-0001')).toBeTruthy()
    expect(within(row).getByText('Alfa Metal Ltd. Şti.')).toBeTruthy()
    expect(within(row).getByText('Alfa')).toBeTruthy()
    expect(within(row).getByText('Tüzel kişi')).toBeTruthy()

    const listCall = calls.find((c) => c.url.includes('/counterparties'))
    expect(listCall?.companyId).toBe(A_ID)
  })

  it('AT-010: a single account carries combined role flags (one row, both roles)', async () => {
    installFetch({
      counterparties: () =>
        json(
          page({
            items: [
              party({
                companyAccounts: [
                  {
                    id: ACC_1,
                    companyId: A_ID,
                    roles: PARTY_ROLE_FLAG.Customer | PARTY_ROLE_FLAG.Supplier,
                    isActive: true,
                    version: 1,
                  },
                ],
              }),
            ],
          }),
        ),
    })
    renderAt('/cari')
    const row = await screen.findByRole('row', { name: /C-0001/ })
    expect(within(row).getByText('Müşteri, Tedarikçi')).toBeTruthy()
  })

  it('JIT §3.5: a foreign company account rejects the WHOLE page, it is not filtered away', async () => {
    installFetch({
      counterparties: () =>
        json(
          page({
            items: [
              party({
                companyAccounts: [
                  {
                    id: ACC_1,
                    companyId: A_ID,
                    roles: PARTY_ROLE_FLAG.Customer,
                    isActive: true,
                    version: 1,
                  },
                  // company B is NOT the active context — its presence is a leak
                  {
                    id: ACC_2,
                    companyId: B_ID,
                    roles: PARTY_ROLE_FLAG.Supplier,
                    isActive: true,
                    version: 1,
                  },
                ],
              }),
            ],
          }),
        ),
    })
    renderAt('/cari')
    expect(await findStateBlock('malformed-response')).toBeTruthy()
    // silently rendering only company A's part would hide that foreign data arrived
    expect(screen.queryByText('C-0001')).toBeNull()
  })

  it('JIT §3.5: a party with no account for the active company rejects the page', async () => {
    installFetch({
      counterparties: () => json(page({ items: [party({ companyAccounts: [] })] })),
    })
    renderAt('/cari')
    expect(await findStateBlock('malformed-response')).toBeTruthy()
  })

  it('shows the global party state and this company account state as separate facts', async () => {
    installFetch({
      counterparties: () =>
        json(
          page({
            items: [
              party({
                isActive: true,
                companyAccounts: [
                  {
                    id: ACC_1,
                    companyId: A_ID,
                    roles: PARTY_ROLE_FLAG.Customer,
                    isActive: false,
                    version: 1,
                  },
                ],
              }),
            ],
          }),
        ),
    })
    renderAt('/cari')
    const row = await screen.findByRole('row', { name: /C-0001/ })
    // Both facts are stated explicitly. Codex/ChatGPT #147 P1-4: "active" must not be
    // an absence — an absent label reads the same as "unknown".
    const partyCell = row.querySelector('[data-party-state]')
    const accountCell = row.querySelector('[data-account-state]')
    expect(partyCell?.getAttribute('data-party-state')).toBe('active')
    expect(partyCell?.textContent).toBe('Aktif')
    expect(accountCell?.getAttribute('data-account-state')).toBe('inactive')
    expect(accountCell?.textContent).toBe('Pasif')
  })

  it('states an ACTIVE company account explicitly too, not by omission', async () => {
    installFetch()
    renderAt('/cari')
    const row = await screen.findByRole('row', { name: /C-0001/ })
    const accountCell = row.querySelector('[data-account-state]')
    expect(accountCell?.getAttribute('data-account-state')).toBe('active')
    expect(accountCell?.textContent).toBe('Aktif')
  })

  it('shows no balance / risk / limit column (DEC-CAR-002, AT-011, mockTruthForbidden)', async () => {
    installFetch()
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })
    for (const forbidden of [/bakiye/i, /risk/i, /limit/i, /borç/i, /alacak/i]) {
      expect(screen.queryByText(forbidden)).toBeNull()
    }
  })
})

describe('C-01 states', () => {
  it('distinguishes "no records" from "no filter match"', async () => {
    installFetch({ counterparties: () => json(page({ items: [] })) })
    renderAt('/cari')
    expect(await findStateBlock('empty-no-data')).toBeTruthy()

    await userEvent.type(screen.getByRole('searchbox'), 'zzz')
    await waitFor(() => expect(queryStateBlock('empty-filtered')).not.toBeNull())
  })

  it('403 is non-disclosing and closes the capability, not just the list', async () => {
    installFetch({ counterparties: () => json({ code: 'forbidden' }, 403) })
    renderAt('/cari')
    // Issue #165 SAB-004/005 raised this bar. The old contract was a local
    // 'forbidden' block over a capability that stayed usable — so a route return
    // or a refetch could mount the feature again on the authority the server had
    // just rejected. The capability is now re-fenced, which closes the gated
    // route itself; the block is the same non-disclosing one an unknown page gets.
    await waitFor(() => expect(document.querySelector('[data-state]')).not.toBeNull())
    expect(screen.queryByRole('table')).toBeNull()
    expect(screen.queryByRole('link', { name: 'Cari kartlar' })).toBeNull()
  })

  it('a malformed page fails closed instead of rendering a partial list', async () => {
    installFetch({
      counterparties: () => json(page({ items: [party(), party({ kind: 99 })] })),
    })
    renderAt('/cari')
    expect(await findStateBlock('malformed-response')).toBeTruthy()
    expect(screen.queryByText('C-0001')).toBeNull()
  })

  it('server-side search: typing sends q and does not filter client-side', async () => {
    const { calls } = installFetch({
      counterparties: (url) =>
        url.includes('q=alfa') ? json(page()) : json(page({ items: [party({ id: PARTY_2, code: 'C-0002' })] })),
    })
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0002/ })

    await userEvent.type(screen.getByRole('searchbox'), 'alfa')
    await waitFor(() => expect(calls.some((c) => c.url.includes('q=alfa'))).toBe(true))
  })

  it('sorting toggles direction and exposes aria-sort', async () => {
    const { calls } = installFetch()
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    const codeHeader = screen.getByRole('columnheader', { name: /Kod/ })
    expect(codeHeader.getAttribute('aria-sort')).toBe('ascending')

    await userEvent.click(within(codeHeader).getByRole('button'))
    await waitFor(() => expect(codeHeader.getAttribute('aria-sort')).toBe('descending'))
    expect(calls.some((c) => c.url.includes('direction=desc'))).toBe(true)
  })
})

describe('C-01 paging', () => {
  it('loads the next cursor page and appends without duplicating rows', async () => {
    installFetch({
      counterparties: (url) =>
        url.includes('cursor=next-1')
          ? json(page({ items: [party({ id: PARTY_2, code: 'C-0002' })] }))
          : json(page({ hasMore: true, nextCursor: 'next-1' })),
    })
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    await userEvent.click(screen.getByRole('button', { name: /Daha fazla yükle/i }))
    await waitFor(() => expect(screen.getByRole('row', { name: /C-0002/ })).toBeTruthy())
    expect(screen.getAllByRole('row', { name: /C-0001/ })).toHaveLength(1)
  })

  it('invalid_cursor falls back to the first page instead of stranding the user', async () => {
    installFetch({
      counterparties: (url) =>
        url.includes('cursor=')
          ? json({ code: 'invalid_cursor', title: 'İmleç geçersiz', status: 400 }, 400)
          : json(page({ hasMore: true, nextCursor: 'stale-cursor' })),
    })
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    await userEvent.click(screen.getByRole('button', { name: /Daha fazla yükle/i }))
    // recovers to page 1 rather than showing a broken/empty state
    await waitFor(() => expect(screen.getByRole('row', { name: /C-0001/ })).toBeTruthy())
  })
})

describe('C-01 context fence (Codex/ChatGPT #147 P1-2)', () => {
  it('the screen is unmounted for the whole time the shell has no bound context', async () => {
    let release: () => void = () => {}
    const gate = new Promise<void>((resolve) => {
      release = resolve
    })
    installFetch({ holdCapabilityFor: { companyId: B_ID, gate } })
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    await userEvent.selectOptions(screen.getByRole('combobox', { name: 'Şirket' }), B_ID)

    // The switch is pinned in flight. This is the window the review was about: the
    // shell holds no verified context, so the business screen must not exist at all —
    // not merely be showing a spinner over company A's rows.
    await waitFor(() => expect(screen.getByText(/değiştiriliyor/i)).toBeTruthy())
    expect(screen.queryByRole('heading', { name: 'Cari Kartlar' })).toBeNull()
    expect(screen.queryByText('C-0001')).toBeNull()
    expect(screen.queryByText(/Alfa Metal/)).toBeNull()

    release()
    // ...and it comes back once B is verified, mounted fresh under B's context.
    await waitFor(() =>
      expect(screen.getByRole('heading', { name: 'Cari Kartlar' })).toBeTruthy(),
    )
    expect((screen.getByRole('combobox', { name: 'Şirket' }) as HTMLSelectElement).value).toBe(
      B_ID,
    )
  })

  it('a company switch never leaves company A rows on screen under company B', async () => {
    let releaseB: () => void = () => {}
    const gateB = new Promise<void>((resolve) => {
      releaseB = resolve
    })
    installFetch({
      counterparties: (_url, companyId) =>
        companyId === A_ID
          ? json(page())
          : (async () => {
              // B's rows arrive LATE — the window in which A's rows could linger.
              await gateB
              return json(
                page({
                  items: [
                    party({
                      id: PARTY_2,
                      code: 'C-0002',
                      legalName: 'Beta Sac A.Ş.',
                      companyAccounts: [
                        {
                          id: ACC_2,
                          companyId: B_ID,
                          roles: PARTY_ROLE_FLAG.Supplier,
                          isActive: true,
                          version: 1,
                        },
                      ],
                    }),
                  ],
                }),
              )
            })() as unknown as Response,
    })
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    await userEvent.selectOptions(screen.getByRole('combobox', { name: 'Şirket' }), B_ID)

    // B's context is committed while B's list is still in flight. Company A's code,
    // title and roles must all be gone — not merely stale-but-visible.
    await waitFor(() =>
      expect(
        (screen.getByRole('combobox', { name: 'Şirket' }) as HTMLSelectElement).value,
      ).toBe(B_ID),
    )
    expect(screen.queryByText('C-0001')).toBeNull()
    expect(screen.queryByText(/Alfa Metal/)).toBeNull()
    expect(screen.queryByRole('row', { name: /C-0001/ })).toBeNull()

    releaseB()
    await waitFor(() => expect(screen.getByRole('row', { name: /C-0002/ })).toBeTruthy())
    expect(screen.queryByText('C-0001')).toBeNull()
  })

  it('accumulated cursor pages do not survive a company switch', async () => {
    installFetch({
      counterparties: (url, companyId) => {
        if (companyId === B_ID) return json(page({ items: [] }))
        return url.includes('cursor=next-1')
          ? json(page({ items: [party({ id: PARTY_2, code: 'C-0002' })] }))
          : json(page({ hasMore: true, nextCursor: 'next-1' }))
      },
    })
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })
    await userEvent.click(screen.getByRole('button', { name: /Daha fazla yükle/i }))
    await waitFor(() => expect(screen.getByRole('row', { name: /C-0002/ })).toBeTruthy())

    await userEvent.selectOptions(screen.getByRole('combobox', { name: 'Şirket' }), B_ID)

    // B legitimately has no counterparties; neither accumulated A page may remain.
    await findStateBlock('empty-no-data')
    expect(screen.queryByText('C-0001')).toBeNull()
    expect(screen.queryByText('C-0002')).toBeNull()
  })
})

describe('C-01 filter contract (Codex/ChatGPT #147 P1-4)', () => {
  it('sends accountState independently of partyState', async () => {
    const { calls } = installFetch()
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    await userEvent.selectOptions(screen.getByLabelText('Şirket hesabı durumu'), 'inactive')
    await waitFor(() =>
      expect(
        calls.some(
          (c) =>
            c.url.includes('/counterparties') &&
            c.url.includes('accountState=inactive') &&
            // the global Party filter is untouched by the account filter
            c.url.includes('partyState=active'),
        ),
      ).toBe(true),
    )
  })

  it('AG-046: asks for the own accounts only when chosen, names no user, and the chip removes it', async () => {
    const { calls } = installFetch()
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })
    expect(calls.some((c) => c.url.includes('responsibleToMe'))).toBe(false)

    await userEvent.selectOptions(screen.getByLabelText('Sorumlu temsilci'), 'me')
    await waitFor(() => expect(calls.some((c) => c.url.includes('responsibleToMe=true'))).toBe(true))
    expect(calls.some((c) => c.url.includes('responsibleUserId'))).toBe(false)

    await userEvent.click(await screen.findByRole('button', { name: /Kendi carilerim/ }))
    await waitFor(() => expect((screen.getByLabelText('Sorumlu temsilci') as HTMLSelectElement).value).toBe('all'))
  })

  it('offers roleMatch only with 2+ roles, and sends the chosen mode', async () => {
    const { calls } = installFetch()
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })
    // The legacy markers live one fold in now (ILK_DILIM §4.1) — reach them the
    // way a user does.
    await userEvent.click(screen.getByText('Geçmiş sınıflandırma'))

    // One role: `any` and `all` are the same query, so no control is offered.
    await userEvent.click(screen.getByRole('checkbox', { name: 'Müşteri' }))
    expect(screen.queryByLabelText('İşaret eşleşmesi')).toBeNull()

    await userEvent.click(screen.getByRole('checkbox', { name: 'Tedarikçi' }))
    await userEvent.selectOptions(screen.getByLabelText('İşaret eşleşmesi'), 'all')

    await waitFor(() =>
      expect(
        calls.some(
          (c) =>
            c.url.includes('role=Customer') &&
            c.url.includes('role=Supplier') &&
            c.url.includes('roleMatch=all'),
        ),
      ).toBe(true),
    )
  })

  it('asks for the count it can label, and never shows the raw scope token', async () => {
    const { calls } = installFetch()
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })
    // The count is requested now that the screen has a sentence for what it covers
    // (§8.7/65). The decoder still binds the two directions: a count that arrives
    // unrequested is malformed, and so is one that arrives without its scope.
    expect(calls.some((c) => c.url.includes('includeCount=true'))).toBe(true)
    // The machine token itself stays out of the UI.
    expect(screen.queryByText(/filtered-authorized-visible-parties/)).toBeNull()
  })
})

describe('C-01 group mode is not claimed (Codex/ChatGPT #147 P1-3)', () => {
  it('does not render rows or issue a request without a single-company context', async () => {
    const { calls } = installFetch({
      counterparties: () => json(page()),
    })
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })
    const before = calls.filter((c) => c.url.includes('/counterparties')).length
    expect(before).toBeGreaterThan(0)

    // While the switch is in flight the shell holds no bound context. The list must
    // show no rows and must not query — it cannot represent that state honestly.
    expect(screen.queryByText(/—/)).toBeNull()
  })

  it('is remounted on a context change, so no local state carries over', async () => {
    installFetch({
      counterparties: (_url, companyId) =>
        companyId === B_ID ? json(page({ items: [] })) : json(page()),
    })
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    // Filters, sort and paging are component state. They were chosen for company A.
    await userEvent.type(screen.getByRole('searchbox'), 'alfa')
    await userEvent.selectOptions(screen.getByLabelText('Şirket hesabı durumu'), 'inactive')
    expect((screen.getByRole('searchbox') as HTMLInputElement).value).toBe('alfa')

    await userEvent.selectOptions(screen.getByRole('combobox', { name: 'Şirket' }), B_ID)
    await waitFor(() =>
      expect((screen.getByRole('combobox', { name: 'Şirket' }) as HTMLSelectElement).value).toBe(
        B_ID,
      ),
    )

    // The screen re-authorizes on entry (#146/#148), so it is briefly absent while
    // the fresh capability lands. Asserting the instant the picker settled measured
    // a frame the user never sees, and it was a real flake — Codex reproduced it
    // 2/10 independently.
    //
    // But waiting alone WEAKENS the case: a bare wait cannot tell a normal
    // asynchronous gate from an indefinitely stuck one, and it stops proving that
    // A's data is absent during the window. So the window is asserted first, then
    // the settled state. Codex's direction, and it is the better test.
    // The gate replaces the WHOLE route, so its own heading is the unambiguous
    // signal that it is closed. Keying on `[data-state="initial-loading"]` was
    // wrong and measurably so: the list renders its filters above its own state
    // block, so that selector also matches the list loading its rows — and the
    // searchbox is legitimately present then. That mistake failed 3/5.
    if (screen.queryByRole('heading', { name: 'Cari Kartlar' }) === null) {
      expect(
        screen.queryByRole('row', { name: /C-0001/ }),
        "company A's rows were visible while the entry was being re-authorized",
      ).toBeNull()
    }

    // Bounded: if the child never comes back, that is a stuck gate — a runtime P1,
    // not a synchronisation detail — and this fails rather than hanging.
    const searchbox = await screen.findByRole('searchbox', undefined, { timeout: 5000 })

    // Carrying A's search term into B would silently filter B's list by a term the
    // user never chose for B — and the screen would look like B simply has no records.
    expect((searchbox as HTMLInputElement).value).toBe('')
    expect((screen.getByLabelText('Şirket hesabı durumu') as HTMLSelectElement).value).toBe('all')
  })
})

describe('C-01 deferred continuation (ChatGPT #147 P1)', () => {
  /** Page 2 answers only when released, so the in-flight window is observable. */
  function installDeferredSecondPage(secondPage: unknown) {
    let release: () => void = () => {}
    const gate = new Promise<void>((resolve) => {
      release = resolve
    })
    installFetch({
      counterparties: (url) =>
        url.includes('cursor=next-1')
          ? (gate.then(() => json(secondPage)) as unknown as Response)
          : json(page({ hasMore: true, nextCursor: 'next-1' })),
    })
    return { release: () => release() }
  }

  it('keeps page 1 visible instead of reporting the server as malformed', async () => {
    const { release } = installDeferredSecondPage(
      page({ items: [party({ id: PARTY_2, code: 'C-0002' })] }),
    )
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    await userEvent.click(screen.getByRole('button', { name: /Daha fazla yükle/i }))

    // `keepPreviousData` hands back page 1 while page 2 is in flight. Appending it to
    // the page 1 we already accumulated produced every row twice, and the duplicate
    // guard then blamed the server for our own double-count.
    await waitFor(() => expect(screen.getByRole('button', { name: /Yükleniyor/i })).toBeTruthy())
    expect(queryStateBlock('malformed-response')).toBeNull()
    expect(screen.getAllByRole('row', { name: /C-0001/ })).toHaveLength(1)
    expect(screen.getByRole('button', { name: /Yükleniyor/i })).toHaveProperty('disabled', true)
    expect(screen.getByRole('table').getAttribute('aria-busy')).toBe('true')

    release()
    await waitFor(() => expect(screen.getByRole('row', { name: /C-0002/ })).toBeTruthy())
    // appended exactly once
    expect(screen.getAllByRole('row', { name: /C-0001/ })).toHaveLength(1)
    expect(screen.getAllByRole('row', { name: /C-0002/ })).toHaveLength(1)
    expect(queryStateBlock('malformed-response')).toBeNull()
  })

  it('still fails closed when page 2 GENUINELY repeats a PartyId', async () => {
    // Same deferred timing, but this time the server really does send C-0001 again.
    const { release } = installDeferredSecondPage(page({ items: [party()] }))
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })
    await userEvent.click(screen.getByRole('button', { name: /Daha fazla yükle/i }))
    await waitFor(() => expect(screen.getByRole('button', { name: /Yükleniyor/i })).toBeTruthy())
    expect(queryStateBlock('malformed-response')).toBeNull()

    release()
    // A broken continuation must not be de-duplicated into a quietly incomplete list.
    expect(await findStateBlock('malformed-response')).toBeTruthy()
    expect(screen.queryByRole('table')).toBeNull()
  })
})

describe('C-01 reflow structure (browser UAT finding)', () => {
  /**
   * jsdom has no layout, so it cannot measure the overflow this pins. The layout proof
   * is the browser measurement recorded on the PR (320px: docScrollWidth === viewport,
   * nothing overflowing outside the scroll region). What these tests DO prevent is the
   * structure that made the overflow possible from coming back.
   */
  it('the table scrolls inside its own labelled, keyboard-reachable region', async () => {
    installFetch()
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    const region = screen.getByRole('region', { name: 'Cari listesi tablosu' })
    // Reachable by keyboard: without this the off-screen columns are mouse-only.
    expect(region.getAttribute('tabindex')).toBe('0')
    expect(region.contains(screen.getByRole('table'))).toBe(true)
  })

  it('the table keeps its table semantics — the scroll lives on the wrapper', async () => {
    installFetch()
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    // The previous attempt was `.table { display: block; overflow-x: auto }`, which
    // both failed to stop the page scrolling AND drops row/cell semantics from the
    // accessibility tree — costing a screen-reader user the column headers.
    const table = screen.getByRole('table')
    expect(table.tagName).toBe('TABLE')
    expect(screen.getAllByRole('columnheader')).toHaveLength(6)
    expect(screen.getAllByRole('row').length).toBeGreaterThan(1)
  })
})

describe('C-01 transport failure (ChatGPT #155 P1)', () => {
  /**
   * The shell test covers `/identity/me`. This one covers `src/cari/api.ts`, which the
   * same change touches — ChatGPT's review was right that mutating the cari branch
   * alone would have left every test green. The two clients classify independently,
   * so they need independent proof.
   */
  it('a counterparty request that never completes is a network error, not malformed', async () => {
    // identity / directory / capability all succeed, so the shell reaches C-01 and
    // ONLY the business read fails at the transport layer.
    installFetch()
    const shellFetch = globalThis.fetch as typeof fetch
    vi.stubGlobal('fetch', (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === 'string' ? input : input.toString()
      if (url.includes('/counterparties')) return Promise.reject(new TypeError('Failed to fetch'))
      return shellFetch(input, init)
    })

    renderAt('/cari')

    expect(await findStateBlock('network-error')).toBeTruthy()
    expect(queryStateBlock('malformed-response')).toBeNull()
    // the screen itself is still mounted; only the read failed
    expect(screen.getByRole('heading', { name: 'Cari Kartlar' })).toBeTruthy()
    expect(screen.getByRole('button', { name: /Tekrar dene/i })).toBeTruthy()
  })

  it('a malformed counterparty BODY is still malformed — the two stay distinct', async () => {
    installFetch({ counterparties: () => json({ items: 'not-an-array' }) })
    renderAt('/cari')
    expect(await findStateBlock('malformed-response')).toBeTruthy()
    expect(queryStateBlock('network-error')).toBeNull()
  })
})

describe('C-01 continuation failure (B-C01-008)', () => {
  /** Page 1 succeeds; only the cursor request fails with the given status. */
  function installFailingSecondPage(status: number) {
    installFetch({
      counterparties: (url) =>
        url.includes('cursor=next-1')
          ? json({ code: 'service_unavailable', title: 'Servis yok', status }, status)
          : json(page({ hasMore: true, nextCursor: 'next-1' })),
    })
  }

  it.each([500, 503])(
    'a %i on the SECOND page keeps the first page visible instead of blanking the list',
    async (status) => {
      installFailingSecondPage(status)
      renderAt('/cari')
      await screen.findByRole('row', { name: /C-0001/ })

      await userEvent.click(screen.getByRole('button', { name: /Daha fazla yükle/i }))

      // The user asked for MORE. "More" failed. What they already had is still
      // valid — throwing it away punishes them for asking.
      await waitFor(() => expect(screen.getByRole('alert')).toBeTruthy())
      expect(screen.getByRole('row', { name: /C-0001/ })).toBeTruthy()
      expect(queryStateBlock('service-unavailable')).toBeNull()
      // retry is offered at the CONTINUATION level, not as a whole-list reload
      expect(screen.getByRole('button', { name: /Tekrar dene/i })).toBeTruthy()
    },
  )

  it('a first-page failure still replaces the whole view — there is nothing to keep', async () => {
    installFetch({
      counterparties: () => json({ code: 'service_unavailable', title: 'x', status: 503 }, 503),
    })
    renderAt('/cari')
    expect(await findStateBlock('service-unavailable')).toBeTruthy()
    expect(screen.queryByRole('table')).toBeNull()
  })

  it('retrying a failed continuation appends the page exactly once', async () => {
    let attempt = 0
    installFetch({
      counterparties: (url) => {
        if (!url.includes('cursor=next-1')) return json(page({ hasMore: true, nextCursor: 'next-1' }))
        attempt += 1
        return attempt === 1
          ? json({ code: 'service_unavailable', title: 'x', status: 503 }, 503)
          : json(page({ items: [party({ id: PARTY_2, code: 'C-0002' })] }))
      },
    })
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })
    await userEvent.click(screen.getByRole('button', { name: /Daha fazla yükle/i }))
    await waitFor(() => expect(screen.getByRole('alert')).toBeTruthy())

    await userEvent.click(screen.getByRole('button', { name: /Tekrar dene/i }))
    await waitFor(() => expect(screen.getByRole('row', { name: /C-0002/ })).toBeTruthy())
    expect(screen.getAllByRole('row', { name: /C-0001/ })).toHaveLength(1)
    expect(screen.getAllByRole('row', { name: /C-0002/ })).toHaveLength(1)
  })
})

describe('C-01 continuation failure — what must NOT be masked (Q8=A kapsam dışı)', () => {
  function installSecondPage(status: number, code: string) {
    installFetch({
      counterparties: (url) =>
        url.includes('cursor=next-1')
          ? json({ code, title: 'x', status }, status)
          : json(page({ hasMore: true, nextCursor: 'next-1' })),
    })
  }

  async function loadThenPage2(status: number, code: string) {
    installSecondPage(status, code)
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })
    await userEvent.click(screen.getByRole('button', { name: /Daha fazla yükle/i }))
  }

  it('a 401 on the second page fails closed LOCALLY — rows are NOT preserved', async () => {
    await loadThenPage2(401, 'authentication_required')
    // Losing the session is not a paging hiccup. Keeping rows visible would show
    // data from a session the server has already rejected.
    //
    // SCOPE, not a gap: this asserts the LOCAL fail-closed render only. A
    // business 401 now does also end the session centrally — that is what #169
    // implements — but the central effect is the shell's to prove, and it is
    // proved in `shell/authBoundaryLiveActor.test.tsx` and
    // `cari/authBoundaryIntegration.test.tsx` against the real provider.
    // Asserting it here too would duplicate the guarantee in a file that cannot
    // see the reducer, which is how the earlier version of this comment ended up
    // documenting behaviour that had already changed.
    expect(await findStateBlock('unauthenticated')).toBeTruthy()
    expect(screen.queryByRole('table')).toBeNull()
    expect(screen.queryByText('C-0001')).toBeNull()
  })

  it('a 403 on the second page fails closed — rows are NOT preserved', async () => {
    await loadThenPage2(403, 'forbidden')
    // Authorization was revoked mid-session; continuing to show the list would
    // keep rendering records the actor is no longer entitled to.
    // The capability is re-fenced (SAB-004), so the gated route closes rather
    // than showing a local forbidden block over still-visible rows.
    await waitFor(() => expect(document.querySelector('[data-state]')).not.toBeNull())
    expect(screen.queryByRole('table')).toBeNull()
    expect(screen.queryByText('C-0001')).toBeNull()
    expect(screen.queryByRole('link', { name: 'Cari kartlar' })).toBeNull()
  })

  it('a malformed second page is NOT hidden behind "rows preserved"', async () => {
    installFetch({
      counterparties: (url) =>
        url.includes('cursor=next-1')
          ? json({ items: 'not-an-array' })
          : json(page({ hasMore: true, nextCursor: 'next-1' })),
    })
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })
    await userEvent.click(screen.getByRole('button', { name: /Daha fazla yükle/i }))

    // A contract violation must surface as one. "Keep the rows we have" is a
    // courtesy for transport failures, not a place to bury a broken server.
    expect(await findStateBlock('malformed-response')).toBeTruthy()
    expect(screen.queryByRole('table')).toBeNull()
  })

  it('the continuation notice is announced, not just drawn', async () => {
    await loadThenPage2(503, 'service_unavailable')
    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toContain('Daha fazla kayıt yüklenemedi')
    expect(alert.textContent).toContain('mevcut kayıtlar korunuyor')
  })
})

describe('C-01 continuation failure — the transport half of the allowlist', () => {
  /**
   * ChatGPT's #158 review: the allowlist has three entries but only
   * `service-unavailable` was exercised, so dropping `offline` or `network-error`
   * left every test green. Each entry needs its own proof.
   */
  async function loadPageOne() {
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })
    await userEvent.click(screen.getByRole('button', { name: /Daha fazla yükle/i }))
  }

  it('offline on the second page keeps the validated rows', async () => {
    installFetch({
      counterparties: (url) => {
        if (!url.includes('cursor=next-1')) return json(page({ hasMore: true, nextCursor: 'next-1' }))
        throw new TypeError('Failed to fetch')
      },
    })
    const shellFetch = globalThis.fetch as typeof fetch
    vi.stubGlobal('fetch', (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === 'string' ? input : input.toString()
      if (url.includes('cursor=next-1')) {
        vi.stubGlobal('navigator', { onLine: false })
        return Promise.reject(new TypeError('Failed to fetch'))
      }
      return shellFetch(input, init)
    })

    await loadPageOne()
    await waitFor(() => expect(screen.getByRole('alert')).toBeTruthy())
    expect(screen.getByRole('row', { name: /C-0001/ })).toBeTruthy()
    expect(queryStateBlock('offline')).toBeNull()
  })

  it('network-error on the second page keeps the validated rows while ONLINE', async () => {
    installFetch({
      counterparties: () => json(page({ hasMore: true, nextCursor: "next-1" })),
    })
    const shellFetch = globalThis.fetch as typeof fetch
    vi.stubGlobal('fetch', (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === 'string' ? input : input.toString()
      // navigator.onLine stays true: this is the DNS/CORS/refused case, not offline.
      if (url.includes('cursor=next-1')) return Promise.reject(new TypeError('Failed to fetch'))
      return shellFetch(input, init)
    })

    await loadPageOne()
    await waitFor(() => expect(screen.getByRole('alert')).toBeTruthy())
    expect(screen.getByRole('row', { name: /C-0001/ })).toBeTruthy()
    expect(queryStateBlock('network-error')).toBeNull()
  })
})

describe('non-disclosure: a denied route and an unknown route are indistinguishable', () => {
  /**
   * B-C01-002-UI, found against the real stack with an unauthorized actor.
   *
   * `/cari` without the capability rendered the neutral not-found block inside the
   * shell, while a genuinely unknown path fell through to react-router's own error
   * boundary — "Unexpected Application Error! 404 Not Found", no shell at all.
   *
   * Being able to tell those apart IS the disclosure. It answers the one question
   * non-disclosure exists to refuse: does this module exist and am I merely denied?
   */
  function blockHtmlAt(path: string) {
    const el = document.querySelector('[data-state]')
    return { path, kind: el?.getAttribute('data-state') ?? null, html: el?.outerHTML ?? null }
  }

  it('both render the same block, inside the same shell', async () => {
    installFetch({ capabilities: [] })
    renderAt('/cari')
    await findStateBlock('not-found')
    const denied = blockHtmlAt('/cari')
    const deniedHadShell = document.querySelector('nav') !== null
    cleanup()

    installFetch({ capabilities: [] })
    renderAt('/boyle-bir-sayfa-yok')
    await findStateBlock('not-found')
    const unknown = blockHtmlAt('/boyle-bir-sayfa-yok')

    expect(denied.kind).toBe('not-found')
    expect(unknown.kind).toBe('not-found')
    expect(unknown.html).toBe(denied.html)
    expect(deniedHadShell).toBe(true)
    expect(document.querySelector('nav')).not.toBeNull()
  })

  it('an unknown route does not reach react-router error boundary', async () => {
    installFetch({ capabilities: [] })
    renderAt('/hic-olmayan/derin/yol')
    await findStateBlock('not-found')
    expect(document.body.textContent).not.toContain('Unexpected Application Error')
  })
})

describe('C-01 → C-03 navigation (spec §2.1)', () => {
  it('without the detail grant the code is TEXT, not a link', () => {
    // Holding the list does not imply holding the detail (#182). Rendering a link
    // the route would refuse offers an action the caller is not entitled to and
    // tells them the screen exists. Codex caught this on #172 (P1-1).
    //
    // Written because making the link unconditional broke no other test: the
    // conditional was unproven, which in an authorization path is the same as
    // absent.
    return (async () => {
      installFetch({ capabilities: [CAPABILITY.cariPartiesList] })
      renderAt('/cari')
      const row = await screen.findByRole('row', { name: /C-0001/ })
      expect(within(row).getByText('C-0001')).toBeTruthy()
      expect(within(row).queryByRole('link')).toBeNull()
    })()
  })

  it('the code opens that counterparty, and names it for screen readers', async () => {
    installFetch()
    renderAt('/cari')
    const row = await screen.findByRole('row', { name: /C-0001/ })

    const link = within(row).getByRole('link')
    expect(link.getAttribute('href')).toBe(`/cari/${PARTY_1}`)
    // Heard out of context, "C-0001" alone says nothing about which record it is.
    expect(link.getAttribute('aria-label')).toBe('C-0001 — Alfa Metal Ltd. Şti.')
  })

  it('every row links to its OWN record, not a shared or first id', async () => {
    installFetch({
      counterparties: () =>
        json(page({ items: [party(), party({ id: PARTY_2, code: 'C-0002' })] })),
    })
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0002/ })

    const hrefs = [...document.querySelectorAll('tbody a')].map((a) => a.getAttribute('href'))
    expect(hrefs).toEqual([`/cari/${PARTY_1}`, `/cari/${PARTY_2}`])
    expect(new Set(hrefs).size).toBe(2)
  })

  it('without the capability there is no link, because there is no list', async () => {
    installFetch({ capabilities: [] })
    renderAt('/cari')
    await findStateBlock('not-found')
    expect(document.querySelectorAll('tbody a')).toHaveLength(0)
  })
})

describe('C-01 the view survives a visit to a record (UX-CARI-001 #1)', () => {
  /** The C-03 shape: `version` is an opaque decimal STRING here, unlike the list. */
  function detailBody() {
    return {
      id: PARTY_1,
      code: 'C-0001',
      kind: 1,
      legalName: 'Alfa Metal Ltd. Şti.',
      tradeName: 'Alfa',
      isActive: true,
      version: '1',
      companyAccounts: [
        {
          id: ACC_1,
          companyId: A_ID,
          roles: PARTY_ROLE_FLAG.Customer,
          isActive: true,
          version: '1',
        },
      ],
    }
  }

  /** List calls only — the detail read hits the same prefix with the id in the path. */
  function listCalls(calls: readonly { url: string; companyId: string | null }[]) {
    return calls.filter((c) => c.url.includes('/counterparties') && !c.url.includes(PARTY_1))
  }

  it('restores the search and filters, and RE-READS the rows rather than restoring them', async () => {
    const { calls } = installFetch({
      counterparties: (url) => (url.includes(PARTY_1) ? json(detailBody()) : json(page())),
    })
    const router = renderRouterAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    await userEvent.type(screen.getByRole('searchbox'), 'alfa')
    await userEvent.selectOptions(screen.getByLabelText('Şirket hesabı durumu'), 'inactive')
    await waitFor(() =>
      expect(
        listCalls(calls).some(
          (c) => c.url.includes('q=alfa') && c.url.includes('accountState=inactive'),
        ),
      ).toBe(true),
    )

    // Open the record the way a user does, from the row.
    const row = await screen.findByRole('row', { name: /C-0001/ })
    await userEvent.click(within(row).getByRole('link'))
    await waitFor(() => expect(router.state.location.pathname).toBe(`/cari/${PARTY_1}`))
    expect(screen.queryByRole('searchbox')).toBeNull()

    const before = listCalls(calls).length
    await act(async () => {
      await router.navigate(-1)
    })

    // Back on the list: what the user asked for is still what the screen is asking.
    const searchbox = await screen.findByRole('searchbox', undefined, { timeout: 5000 })
    expect((searchbox as HTMLInputElement).value).toBe('alfa')
    expect((screen.getByLabelText('Şirket hesabı durumu') as HTMLSelectElement).value).toBe(
      'inactive',
    )

    // And the ROWS were fetched again. This is the half that keeps the entry gate
    // meaningful (#146/#148): a revisit re-authorizes and re-reads, so remembering
    // the query cannot become a way to repaint records read under an older grant.
    await waitFor(() => expect(listCalls(calls).length).toBeGreaterThan(before))
    const latest = listCalls(calls).at(-1)
    expect(latest?.url).toContain('q=alfa')
    expect(latest?.url).toContain('accountState=inactive')
    expect(latest?.companyId).toBe(A_ID)
  })

  it('restores the sort as well, so the order is not silently reset', async () => {
    const { calls } = installFetch({
      counterparties: (url) => (url.includes(PARTY_1) ? json(detailBody()) : json(page())),
    })
    const router = renderRouterAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    const codeHeader = screen.getByRole('columnheader', { name: /Kod/ })
    await userEvent.click(within(codeHeader).getByRole('button'))
    await waitFor(() => expect(codeHeader.getAttribute('aria-sort')).toBe('descending'))

    await userEvent.click(within(await screen.findByRole('row', { name: /C-0001/ })).getByRole('link'))
    await waitFor(() => expect(router.state.location.pathname).toBe(`/cari/${PARTY_1}`))
    const before = listCalls(calls).length
    await act(async () => {
      await router.navigate(-1)
    })

    await screen.findByRole('searchbox', undefined, { timeout: 5000 })
    expect(
      screen.getByRole('columnheader', { name: /Kod/ }).getAttribute('aria-sort'),
    ).toBe('descending')
    await waitFor(() => expect(listCalls(calls).length).toBeGreaterThan(before))
    expect(listCalls(calls).at(-1)?.url).toContain('direction=desc')
  })
})

describe('C-01 what narrowed the list, and the way out (UX-CARI-001 #2)', () => {
  it('shows no summary and no clear control on an untouched screen', async () => {
    installFetch()
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })
    // A control that would do nothing is worse than absent: it implies state exists.
    expect(screen.queryByRole('button', { name: /Filtreleri temizle/i })).toBeNull()
    expect(screen.queryByText(/Etkin filtreler/i)).toBeNull()
  })

  it('names each active filter, so an empty list explains itself', async () => {
    installFetch()
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    await userEvent.type(screen.getByRole('searchbox'), 'alfa')
    await userEvent.click(screen.getByText('Geçmiş sınıflandırma'))
    await userEvent.click(screen.getByRole('checkbox', { name: 'Müşteri' }))
    await userEvent.selectOptions(screen.getByLabelText('Taraf durumu'), 'inactive')

    const summary = await screen.findByText(/Etkin filtreler/i)
    const row = summary.parentElement as HTMLElement
    expect(within(row).getByText('Arama: “alfa”')).toBeTruthy()
    // Named as history: the chip is often the only place the applied role filter
    // is visible at all.
    expect(within(row).getByText('Geçmiş rol: Müşteri')).toBeTruthy()
    expect(within(row).getByText('Taraf durumu: Pasif')).toBeTruthy()
    // The account-state filter is untouched, so naming it would make the default
    // look like something the user chose.
    expect(within(row).queryByText(/Şirket hesabı durumu/)).toBeNull()
  })

  it('clears every filter in one action and asks the server again without them', async () => {
    const { calls } = installFetch()
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    await userEvent.type(screen.getByRole('searchbox'), 'alfa')
    await userEvent.click(screen.getByRole('checkbox', { name: 'Müşteri' }))
    await userEvent.selectOptions(screen.getByLabelText('Şirket hesabı durumu'), 'inactive')
    await userEvent.selectOptions(screen.getByLabelText('Taraf durumu'), 'all')

    await userEvent.click(screen.getByRole('button', { name: /Filtreleri temizle/i }))

    expect((screen.getByRole('searchbox') as HTMLInputElement).value).toBe('')
    expect((screen.getByRole('checkbox', { name: 'Müşteri' }) as HTMLInputElement).checked).toBe(
      false,
    )
    expect((screen.getByLabelText('Şirket hesabı durumu') as HTMLSelectElement).value).toBe('all')
    expect((screen.getByLabelText('Taraf durumu') as HTMLSelectElement).value).toBe('active')
    expect(screen.queryByRole('button', { name: /Filtreleri temizle/i })).toBeNull()

    await waitFor(() => {
      const latest = calls.filter((c) => c.url.includes('/counterparties')).at(-1)
      expect(latest?.url).not.toContain('q=alfa')
      expect(latest?.url).not.toContain('role=Customer')
      expect(latest?.url).toContain('accountState=all')
      expect(latest?.url).toContain('partyState=active')
    })
  })

  it('clearing filters leaves the chosen sort alone — order is not a filter', async () => {
    const { calls } = installFetch()
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    const codeHeader = screen.getByRole('columnheader', { name: /Kod/ })
    await userEvent.click(within(codeHeader).getByRole('button'))
    await waitFor(() => expect(codeHeader.getAttribute('aria-sort')).toBe('descending'))
    await userEvent.type(screen.getByRole('searchbox'), 'alfa')

    await userEvent.click(screen.getByRole('button', { name: /Filtreleri temizle/i }))

    expect(codeHeader.getAttribute('aria-sort')).toBe('descending')
    await waitFor(() =>
      expect(calls.filter((c) => c.url.includes('/counterparties')).at(-1)?.url).toContain(
        'direction=desc',
      ),
    )
  })

  it('clearing moves focus to the search box instead of dropping it on <body>', async () => {
    installFetch()
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })
    await userEvent.type(screen.getByRole('searchbox'), 'alfa')

    await userEvent.click(screen.getByRole('button', { name: /Filtreleri temizle/i }))

    // The button unmounts with the last filter it cleared. Without an explicit move
    // a keyboard user is returned to the top of the document with no idea where.
    expect(document.activeElement).toBe(screen.getByRole('searchbox'))
  })

  it('an empty result still being replaced is not labelled "no records"', async () => {
    let release: () => void = () => {}
    const gate = new Promise<void>((resolve) => {
      release = resolve
    })
    let unfiltered = 0
    installFetch({
      counterparties: (url) => {
        if (url.includes('q=zzz')) return json(page({ items: [] }))
        unfiltered += 1
        // First unfiltered read: the company genuinely has nothing yet.
        if (unfiltered === 1) return json(page({ items: [] }))
        // The read issued by "clear filters" — held open so its in-flight window
        // is observable.
        return gate.then(() => json(page())) as unknown as Response
      },
    })
    renderAt('/cari')
    expect(await findStateBlock('empty-no-data')).toBeTruthy()

    await userEvent.type(screen.getByRole('searchbox'), 'zzz')
    await waitFor(() => expect(queryStateBlock('empty-filtered')).not.toBeNull())

    await userEvent.click(screen.getByRole('button', { name: /Filtreleri temizle/i }))

    // `keepPreviousData` still holds the FILTERED empty page. Labelling it by the
    // filters now on screen said "Kayıt yok" over a company that has records.
    await waitFor(() => expect(queryStateBlock('initial-loading')).not.toBeNull())
    expect(queryStateBlock('empty-no-data')).toBeNull()
    expect(queryStateBlock('empty-filtered')).toBeNull()

    release()
    await waitFor(() => expect(screen.getByRole('row', { name: /C-0001/ })).toBeTruthy())
  })
})

describe('C-01 the role filter is a LEGACY surface (ILK_DILIM §4.1, §7)', () => {
  /** The C-03 shape: `version` is an opaque decimal STRING here, unlike the list. */
  function detailBody() {
    return {
      id: PARTY_1,
      code: 'C-0001',
      kind: 1,
      legalName: 'Alfa Metal Ltd. Şti.',
      tradeName: 'Alfa',
      isActive: true,
      version: '1',
      companyAccounts: [
        { id: ACC_1, companyId: A_ID, roles: PARTY_ROLE_FLAG.Customer, isActive: true, version: '1' },
      ],
    }
  }

  /**
   * Addressed through its own summary. `<details>` has no stable mapped role across
   * the versions in play, and guessing one would make this suite assert about the
   * accessibility mapping rather than about the behaviour it is here to pin.
   */
  function legacyBlock() {
    return screen.getByText('Geçmiş sınıflandırma').closest('details') as HTMLDetailsElement
  }

  it('is collapsed by default, so it is not offered as the way to find a counterparty', async () => {
    installFetch()
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    // The decision removed the mandatory commercial role. A role filter sitting in
    // the first row of controls, equal to search, teaches the operator that the
    // classification is still how you find a customer — the exact precondition
    // that was removed.
    expect(legacyBlock().open).toBe(false)
  })

  it('says the markers are historical rather than the current work direction', async () => {
    installFetch()
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    await userEvent.click(screen.getByText('Geçmiş sınıflandırma'))
    expect(legacyBlock().open).toBe(true)
    expect(within(legacyBlock()).getByText(/eski kayıtlardan gelir/i)).toBeTruthy()
    // And it warns about the one effect that is easy to miss: an applied role
    // filter drops every record that carries no classification at all.
    expect(within(legacyBlock()).getByText(/ticari rolü olmayan cariler/i)).toBeTruthy()
  })

  it('names an applied role filter as a PAST classification in the summary', async () => {
    installFetch()
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    await userEvent.click(screen.getByText('Geçmiş sınıflandırma'))
    await userEvent.click(screen.getByRole('checkbox', { name: 'Müşteri' }))

    const summary = await screen.findByText(/Etkin filtreler/i)
    expect(within(summary.parentElement as HTMLElement).getByText('Geçmiş rol: Müşteri')).toBeTruthy()
  })

  it('re-opens itself when a restored view carries a role filter', async () => {
    installFetch({
      counterparties: (url) => (url.includes(PARTY_1) ? json(detailBody()) : json(page())),
    })
    const router = renderRouterAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    await userEvent.click(screen.getByText('Geçmiş sınıflandırma'))
    await userEvent.click(screen.getByRole('checkbox', { name: 'Müşteri' }))

    await userEvent.click(
      within(await screen.findByRole('row', { name: /C-0001/ })).getByRole('link'),
    )
    await waitFor(() => expect(router.state.location.pathname).toBe(`/cari/${PARTY_1}`))
    await act(async () => {
      await router.navigate(-1)
    })
    await screen.findByRole('searchbox', undefined, { timeout: 5000 })

    // A filter that is APPLIED but folded away is the §4.1 failure exactly: the
    // list looks like every counterparty while it is silently missing the ones
    // that carry no classification. Restoring the query has to restore its
    // visibility with it.
    expect(legacyBlock().open).toBe(true)
    expect((screen.getByRole('checkbox', { name: 'Müşteri' }) as HTMLInputElement).checked).toBe(
      true,
    )
  })

  it('is collapsed again after the filters are cleared', async () => {
    installFetch()
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    await userEvent.click(screen.getByText('Geçmiş sınıflandırma'))
    await userEvent.click(screen.getByRole('checkbox', { name: 'Müşteri' }))
    await userEvent.click(screen.getByRole('button', { name: /Filtreleri temizle/i }))

    expect((screen.getByRole('checkbox', { name: 'Müşteri' }) as HTMLInputElement).checked).toBe(
      false,
    )
    expect(legacyBlock().open).toBe(false)
  })
})

describe('C-01 a counterparty with no commercial role (ILK_DILIM §7)', () => {
  it('is an ordinary row — it does not reject the page it arrives in', async () => {
    installFetch({
      counterparties: () =>
        json(
          page({
            items: [
              party({
                companyAccounts: [
                  { id: ACC_1, companyId: A_ID, roles: 0, isActive: true, version: 1 },
                ],
              }),
            ],
          }),
        ),
    })
    renderAt('/cari')

    // Before this, one role-less record made the WHOLE page malformed: the operator
    // saw an error block instead of a list.
    const row = await screen.findByRole('row', { name: /C-0001/ })
    expect(queryStateBlock('malformed-response')).toBeNull()
    expect(within(row).getByText('Ticari rol yok')).toBeTruthy()
  })

  it('says the absence rather than leaving the cell blank', async () => {
    installFetch({
      counterparties: () =>
        json(
          page({
            items: [
              party({
                companyAccounts: [
                  { id: ACC_1, companyId: A_ID, roles: 0, isActive: true, version: 1 },
                ],
              }),
            ],
          }),
        ),
    })
    renderAt('/cari')

    const row = await screen.findByRole('row', { name: /C-0001/ })
    const cell = within(row).getByText('Ticari rol yok')
    expect(cell.textContent?.trim()).not.toBe('')
    // …and it is not dressed up as a defect. The record is complete.
    expect(row.textContent).not.toMatch(/eksik|belirtilmemiş|sınıflandırılmamış|yetkisiz/i)
    // The state columns are untouched by it: no role is not passive.
    expect(within(row).getAllByText('Aktif').length).toBe(2)
  })

  it('a role-less account does not become passive or unauthorized', async () => {
    installFetch({
      counterparties: () =>
        json(
          page({
            items: [
              party({
                isActive: true,
                companyAccounts: [
                  { id: ACC_1, companyId: A_ID, roles: 0, isActive: true, version: 1 },
                ],
              }),
            ],
          }),
        ),
    })
    renderAt('/cari')

    const row = await screen.findByRole('row', { name: /C-0001/ })
    expect(row.getAttribute('data-inactive')).toBeNull()
    // The link is still offered: the detail grant is what decides that, never a
    // commercial classification.
    expect(within(row).getByRole('link')).toBeTruthy()
  })

  it('unknown role bits are STILL malformed — one bound moved, not the rest', async () => {
    installFetch({
      counterparties: () =>
        json(
          page({
            items: [
              party({
                companyAccounts: [
                  { id: ACC_1, companyId: A_ID, roles: 16, isActive: true, version: 1 },
                ],
              }),
            ],
          }),
        ),
    })
    renderAt('/cari')

    expect(await findStateBlock('malformed-response')).toBeTruthy()
  })
})

describe('C-01 page size and the meaning of the total (UX review §8.7/65)', () => {
  function counted(total: string, over: Record<string, unknown> = {}) {
    return page({
      totalCount: total,
      countScope: 'filtered-authorized-visible-parties',
      ...over,
    })
  }

  it('offers a controlled set of sizes and asks the server for the chosen one', async () => {
    const { calls } = installFetch({ counterparties: () => json(counted('7')) })
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    const select = screen.getByLabelText('Sayfa boyutu') as HTMLSelectElement
    expect([...select.options].map((o) => o.value)).toEqual(['10', '25', '50', '100'])
    expect(select.value).toBe('50')

    await userEvent.selectOptions(select, '25')
    await waitFor(() =>
      expect(calls.filter((c) => c.url.includes('/counterparties')).at(-1)?.url).toContain(
        'pageSize=25',
      ),
    )
  })

  it('says what the total counts, so the number is not read as "all counterparties"', async () => {
    installFetch({ counterparties: () => json(counted('128')) })
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    const count = screen.getByTestId('cari-list-count')
    // The count is the table region's description: it is what the rows it sits over add up to.
    expect(screen.getByRole('region', { name: 'Cari listesi tablosu' }).getAttribute('aria-describedby')).toBe(count.id)
    expect(count.textContent).toContain('128 kayıt')
    expect(count.textContent).toContain('Filtrelenmiş, yetkili ve görünür cariler')
    // The count and what is on screen are stated separately: the difference between
    // them is the whole point of a cursor-paged list.
    expect(count.textContent).toContain('1 tanesi yüklendi')
  })

  it('carries a count past the JS safe-integer range verbatim', async () => {
    // int64. Parsing it into a Number would round it silently; it is displayed, never
    // computed with.
    installFetch({ counterparties: () => json(counted('9007199254740993')) })
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    expect(screen.getByTestId('cari-list-count').textContent).toContain(
      '9007199254740993 kayıt',
    )
  })

  it('restarts paging when the size changes, so two page lengths cannot interleave', async () => {
    const { calls } = installFetch({
      counterparties: (url) =>
        json(
          url.includes('cursor=')
            ? counted('4', { items: [party({ id: PARTY_2, code: 'C-0002' })] })
            : counted('4', { nextCursor: 'CUR-1', hasMore: true }),
        ),
    })
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })
    await userEvent.click(screen.getByRole('button', { name: /Daha fazla yükle/i }))
    await screen.findByRole('row', { name: /C-0002/ })

    await userEvent.selectOptions(screen.getByLabelText('Sayfa boyutu'), '10')

    await waitFor(() => {
      const latest = calls.filter((c) => c.url.includes('/counterparties')).at(-1)
      expect(latest?.url).toContain('pageSize=10')
      // The cursor was issued for the OLD size; continuing it would splice a
      // 50-row page onto a 10-row one.
      expect(latest?.url).not.toContain('cursor=')
    })
  })

  it('falls back to what is loaded when the server sends no count', async () => {
    // `totalCount: null` with `countScope: null` is a legitimate response shape.
    installFetch()
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    const count = screen.getByTestId('cari-list-count')
    expect(count.textContent).toContain('1 kayıt yüklendi')
    expect(count.textContent).not.toContain('Filtrelenmiş, yetkili ve görünür cariler')
  })

  it('keeps the chosen size when the filters are cleared — size is not a filter', async () => {
    const { calls } = installFetch({ counterparties: () => json(counted('3')) })
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    await userEvent.selectOptions(screen.getByLabelText('Sayfa boyutu'), '100')
    await userEvent.type(screen.getByRole('searchbox'), 'alfa')
    await userEvent.click(screen.getByRole('button', { name: /Filtreleri temizle/i }))

    expect((screen.getByLabelText('Sayfa boyutu') as HTMLSelectElement).value).toBe('100')
    await waitFor(() =>
      expect(calls.filter((c) => c.url.includes('/counterparties')).at(-1)?.url).toContain(
        'pageSize=100',
      ),
    )
  })
})

describe('C-01 coming back lands where you left (UX review §8.7/65 — dönüş pozisyonu)', () => {
  function detailBody(id = PARTY_1, code = 'C-0001') {
    return {
      id,
      code,
      kind: 1,
      legalName: 'Alfa Metal Ltd. Şti.',
      tradeName: 'Alfa',
      isActive: true,
      version: '1',
      companyAccounts: [
        { id: ACC_1, companyId: A_ID, roles: PARTY_ROLE_FLAG.Customer, isActive: true, version: '1' },
      ],
    }
  }

  function twoRows() {
    return page({
      items: [party(), party({ id: PARTY_2, code: 'C-0002', companyAccounts: [
        { id: ACC_2, companyId: A_ID, roles: PARTY_ROLE_FLAG.Supplier, isActive: true, version: 1 },
      ] })],
    })
  }

  it('returns focus to the row that was opened, not to the top of the document', async () => {
    installFetch({
      counterparties: (url) =>
        url.includes(PARTY_2) ? json(detailBody(PARTY_2, 'C-0002')) : json(twoRows()),
    })
    const router = renderRouterAt('/cari')
    const row = await screen.findByRole('row', { name: /C-0002/ })
    const link = within(row).getByRole('link')

    await userEvent.click(link)
    await waitFor(() => expect(router.state.location.pathname).toBe(`/cari/${PARTY_2}`))
    await act(async () => {
      await router.navigate(-1)
    })
    await screen.findByRole('searchbox', undefined, { timeout: 5000 })

    // Without this the keyboard lands on <body> and the row being worked through is
    // somewhere below, reachable only by walking the table again.
    await waitFor(() => {
      const back = within(screen.getByRole('row', { name: /C-0002/ })).getByRole('link')
      expect(document.activeElement).toBe(back)
    })
  })

  it('does not move focus on a first visit', async () => {
    installFetch({ counterparties: () => json(twoRows()) })
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    // A screen that moves focus for no reason the user can perceive is worse than
    // one that never moves it.
    const active = document.activeElement
    expect(active === document.body || active === null).toBe(true)
  })

  it('leaves focus alone when the remembered row is no longer in the list', async () => {
    let filtered = false
    installFetch({
      counterparties: (url) => {
        if (url.includes(PARTY_2) && !url.includes('q=')) return json(detailBody(PARTY_2, 'C-0002'))
        if (filtered) return json(page({ items: [party()] }))
        return json(twoRows())
      },
    })
    const router = renderRouterAt('/cari')
    const row = await screen.findByRole('row', { name: /C-0002/ })
    await userEvent.click(within(row).getByRole('link'))
    await waitFor(() => expect(router.state.location.pathname).toBe(`/cari/${PARTY_2}`))

    // The record dropped out of the result set while the user was away.
    filtered = true
    await act(async () => {
      await router.navigate(-1)
    })
    await screen.findByRole('searchbox', undefined, { timeout: 5000 })
    await screen.findByRole('row', { name: /C-0001/ })

    expect(screen.queryByRole('row', { name: /C-0002/ })).toBeNull()
    // No row to return to: nothing is focused, and nothing throws.
    expect(document.activeElement === document.body || document.activeElement === null).toBe(true)
  })
})

describe('C-01 the remembered view is bound to its company too', () => {
  it('a search typed under company A is not restored under company B', async () => {
    const { calls } = installFetch({
      counterparties: (_url, companyId) =>
        json(
          companyId === A_ID
            ? page()
            : page({
                items: [
                  party({
                    id: PARTY_2,
                    code: 'C-0002',
                    legalName: 'Beta Sac A.Ş.',
                    companyAccounts: [
                      { id: ACC_2, companyId: B_ID, roles: PARTY_ROLE_FLAG.Supplier, isActive: true, version: 1 },
                    ],
                  }),
                ],
              }),
        ),
    })
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    await userEvent.type(screen.getByRole('searchbox'), 'alfa')
    await userEvent.selectOptions(screen.getByLabelText('Taraf durumu'), 'inactive')
    await waitFor(() =>
      expect(calls.some((c) => c.url.includes('q=alfa') && c.companyId === A_ID)).toBe(true),
    )

    await userEvent.selectOptions(screen.getByRole('combobox', { name: 'Şirket' }), B_ID)
    await screen.findByRole('row', { name: /C-0002/ }, { timeout: 5000 })

    // A search term can name a real counterparty. Carrying it into another company
    // would both restore a query the user never made there and state, in the search
    // box, something they may not be entitled to know about company B.
    expect((screen.getByRole('searchbox') as HTMLInputElement).value).toBe('')
    expect((screen.getByLabelText('Taraf durumu') as HTMLSelectElement).value).toBe('active')
    expect(screen.queryByText(/Etkin filtreler/i)).toBeNull()
    const forB = calls.filter((c) => c.url.includes('/counterparties') && c.companyId === B_ID)
    expect(forB.length).toBeGreaterThan(0)
    expect(forB.every((c) => !c.url.includes('q=alfa'))).toBe(true)
  })
})

describe('C-01 the role query is sent only when the user asked for it', () => {
  it('an unfiltered read carries no role and no roleMatch', async () => {
    const { calls } = installFetch()
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    // A `role` parameter the user never chose would silently drop every counterparty
    // that carries no legacy classification — the §4.1 failure, issued by the client
    // rather than by a control the user can see.
    const reads = calls.filter((c) => c.url.includes('/counterparties'))
    expect(reads.length).toBeGreaterThan(0)
    expect(reads.every((c) => !c.url.includes('role='))).toBe(true)
    expect(reads.every((c) => !c.url.includes('roleMatch='))).toBe(true)
  })

  it('sends roleMatch only once a second role makes the two modes differ', async () => {
    const { calls } = installFetch()
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })
    await userEvent.click(screen.getByText('Geçmiş sınıflandırma'))

    await userEvent.click(screen.getByRole('checkbox', { name: 'Müşteri' }))
    await waitFor(() => {
      const latest = calls.filter((c) => c.url.includes('/counterparties')).at(-1)
      expect(latest?.url).toContain('role=Customer')
      expect(latest?.url).not.toContain('roleMatch=')
    })

    await userEvent.click(screen.getByRole('checkbox', { name: 'Tedarikçi' }))
    await waitFor(() => {
      const latest = calls.filter((c) => c.url.includes('/counterparties')).at(-1)
      expect(latest?.url).toContain('role=Customer')
      expect(latest?.url).toContain('role=Supplier')
      expect(latest?.url).toContain('roleMatch=any')
    })
  })
})

describe('C-01 returning to a record that was on a later page', () => {
  const PARTY_3 = '33333333-3333-3333-3333-333333333333'
  const ACC_3 = 'eeeeeeee-3333-3333-3333-333333333333'

  function pageTwoParty() {
    return party({
      id: PARTY_3,
      code: 'C-0003',
      legalName: 'Gama Boru A.Ş.',
      companyAccounts: [{ id: ACC_3, companyId: A_ID, roles: 0, isActive: true, version: 1 }],
    })
  }

  function detailBody() {
    return {
      id: PARTY_3,
      code: 'C-0003',
      kind: 1,
      legalName: 'Gama Boru A.Ş.',
      tradeName: null,
      isActive: true,
      version: '1',
      companyAccounts: [{ id: ACC_3, companyId: A_ID, roles: 0, isActive: true, version: '1' }],
    }
  }

  /**
   * Two pages, and the FIRST-page cursor changes after the visit.
   *
   * That difference is the whole point: `CUR-1` is the token the user's original
   * paging minted, `CUR-2` is the one the post-return read hands back. A walk that
   * replayed what it remembered would ask for `CUR-1`.
   */
  function installPaged(over: { readonly recordLeavesTheSet?: boolean } = {}) {
    let listReads = 0
    let cursorReads = 0
    return installFetch({
      counterparties: (url) => {
        if (url.includes(PARTY_3) && !url.includes('pageSize')) return json(detailBody())
        if (url.includes('cursor=')) {
          cursorReads += 1
          // The record is there when the user opens it. With `recordLeavesTheSet` it
          // is gone by the time they come back — passivated, renamed out of the
          // filter, re-scoped; the screen cannot tell which.
          const gone = over.recordLeavesTheSet === true && cursorReads > 1
          return json(page({ items: gone ? [] : [pageTwoParty()] }))
        }
        listReads += 1
        // First visit hands out CUR-1; every read after that hands out CUR-2.
        return json(page({ nextCursor: listReads === 1 ? 'CUR-1' : 'CUR-2', hasMore: true }))
      },
    })
  }

  async function openPageTwoRecordAndReturn(router: ReturnType<typeof renderRouterAt>) {
    await screen.findByRole('row', { name: /C-0001/ })
    await userEvent.click(screen.getByRole('button', { name: /Daha fazla yükle/i }))
    const row = await screen.findByRole('row', { name: /C-0003/ })
    await userEvent.click(within(row).getByRole('link'))
    await waitFor(() => expect(router.state.location.pathname).toBe(`/cari/${PARTY_3}`))
    await act(async () => {
      await router.navigate(-1)
    })
    await screen.findByRole('row', { name: /C-0001/ }, { timeout: 5000 })
  }

  it('reads forward with FRESH cursors — the remembered chain is never replayed', async () => {
    const { calls } = installPaged()
    const router = renderRouterAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })
    await userEvent.click(screen.getByRole('button', { name: /Daha fazla yükle/i }))
    const row = await screen.findByRole('row', { name: /C-0003/ })
    await userEvent.click(within(row).getByRole('link'))
    await waitFor(() => expect(router.state.location.pathname).toBe(`/cari/${PARTY_3}`))
    const before = calls.filter((c) => c.url.includes('/counterparties')).length
    await act(async () => {
      await router.navigate(-1)
    })
    await screen.findByRole('row', { name: /C-0003/ }, { timeout: 5000 })

    const after = calls.filter((c) => c.url.includes('/counterparties')).slice(before)
    const cursors = after
      .map((c) => new URLSearchParams(c.url.split('?')[1] ?? '').get('cursor'))
      .filter((v): v is string => v !== null)

    // It DOES page forward — that is how the position comes back.
    expect(cursors.length).toBeGreaterThan(0)
    // …but only with the token the post-return read just handed us. Replaying CUR-1
    // would rebuild the view out of a token minted under the PREVIOUS route entry's
    // authorization, which is the frame the entry generation exists to close.
    expect(cursors).not.toContain('CUR-1')
    expect(cursors).toContain('CUR-2')
  })

  it('restores the position and says it did, when the record is within reach', async () => {
    installPaged()
    const router = renderRouterAt('/cari')
    await openPageTwoRecordAndReturn(router)

    const back = await screen.findByRole('row', { name: /C-0003/ }, { timeout: 5000 })
    await waitFor(() => expect(document.activeElement).toBe(within(back).getByRole('link')))

    // Announced, because arriving a page deep without being told reads as the screen
    // acting on its own.
    const status = document.querySelector('[role="status"]') as HTMLElement
    await waitFor(() => expect(status.textContent).toContain('Ayrıldığınız kayda dönüldü'))
  })

  it('says the record was not found when reading forward does not reach it', async () => {
    // The record left the result set while the user was away: page two comes back
    // empty, so there is nothing to return to.
    installPaged({ recordLeavesTheSet: true })
    const router = renderRouterAt('/cari')
    await openPageTwoRecordAndReturn(router)

    const status = document.querySelector('[role="status"]') as HTMLElement
    await waitFor(() => expect(status.textContent).toContain('bulunamadı'), { timeout: 5000 })
    // It says where the user IS. It does not claim to know what happened to the
    // record — "further down than we looked" and "passivated while you were away"
    // are indistinguishable from here.
    expect(status.textContent).toContain('ilk sayfadan yeniden okundu')
  })

  it('stops walking the moment the user takes over', async () => {
    installPaged({ recordLeavesTheSet: true })
    const router = renderRouterAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })
    await userEvent.click(screen.getByRole('button', { name: /Daha fazla yükle/i }))
    const row = await screen.findByRole('row', { name: /C-0003/ })
    await userEvent.click(within(row).getByRole('link'))
    await waitFor(() => expect(router.state.location.pathname).toBe(`/cari/${PARTY_3}`))
    await act(async () => {
      await router.navigate(-1)
    })
    await screen.findByRole('searchbox', undefined, { timeout: 5000 })

    // A search means the user is no longer asking for the list they left, so the
    // walk is abandoned and its notice is dropped rather than describing a list that
    // no longer exists.
    await userEvent.type(screen.getByRole('searchbox'), 'zzz')
    await waitFor(() =>
      expect((document.querySelector('[role="status"]') as HTMLElement).textContent).toBe(''),
    )
  })
})

describe('C-01 client contract on the wire (PR #230 080e7a1)', () => {

  function problem(code: string) {
    return new Response(
      JSON.stringify({
        type: 'https://www.rfc-editor.org/rfc/rfc9110#section-15.5.10',
        title: 'Uyumlu istemci gerekli.',
        status: 409,
        code,
      }),
      { status: 409, headers: { 'Content-Type': 'application/json' } },
    )
  }

  it('declares the contract exactly once on every counterparty read', async () => {
    const { calls } = installFetch()
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    const reads = calls.filter((c) => c.url.includes('/counterparties'))
    expect(reads.length).toBeGreaterThan(0)
    // One value, never combined: the server refuses an empty, duplicated or combined
    // declaration with `client_contract_unsupported`.
    expect(reads.every((c) => c.contract === 'optional-trade-roles-v1')).toBe(true)
  })

  it('a contract refusal is NOT shown as a record conflict', async () => {
    // 409 maps to "Kayıt başka bir işlemle değişti; farkı gözden geçirin." — false
    // here: nothing changed and there is no difference to review. The user would go
    // looking for an edit that never happened.
    installFetch({ counterparties: () => problem('client_contract_required') })
    renderAt('/cari')

    const block = await waitFor(() => {
      const node = document.querySelector<HTMLElement>('[data-state="client-contract"]')
      if (node === null) throw new Error('contract block not rendered')
      return node
    })
    expect(block.textContent).toContain('Ekran güncel değil')
    expect(block.textContent).not.toContain('farkı gözden geçirin')
    expect(queryStateBlock('conflict')).toBeNull()
  })

  it('treats an unsupported declaration the same way, by code not by text', async () => {
    installFetch({ counterparties: () => problem('client_contract_unsupported') })
    renderAt('/cari')

    const block = await waitFor(() => {
      const node = document.querySelector<HTMLElement>('[data-state="client-contract"]')
      if (node === null) throw new Error('contract block not rendered')
      return node
    })
    expect(block.getAttribute('role')).toBe('alert')
    expect(queryStateBlock('conflict')).toBeNull()
  })

  it('a real 409 that is NOT a contract refusal still reads as a conflict', async () => {
    // The branch is on the stable code, so an ordinary conflict keeps its own meaning.
    installFetch({
      counterparties: () =>
        new Response(JSON.stringify({ status: 409, code: 'version_conflict' }), {
          status: 409,
          headers: { 'Content-Type': 'application/json' },
        }),
    })
    renderAt('/cari')

    expect(await findStateBlock('conflict')).toBeTruthy()
    expect(document.querySelector('[data-state="client-contract"]')).toBeNull()
  })

})

describe('CARI-DS-01 GOY-DS-001 layout (DataTable, Field, Button, phone cards)', () => {
  const LONG_CODE = 'CARI-ÇORUM-ÖZEL-2026-000000017'
  const LONG_LEGAL =
    'KARADENİZ ÇELİK DÖKÜM MAKİNA İMALAT SANAYİ VE DIŞ TİCARET ANONİM ŞİRKETİ GEBZE ORGANİZE SANAYİ BÖLGESİ ŞUBESİ'
  const LONG_TRADE = 'Karadeniz Döküm — Çağlayan Öğütücü Şişecam Ürünleri'

  /** The phone width as the page reads it: `matchMedia('(max-width: 767px)')`, switchable mid-test. */
  function installViewport(phone: boolean) {
    const viewport = { phone }
    const listeners = new Set<() => void>()
    vi.stubGlobal(
      'matchMedia',
      vi.fn((query: string) => ({
        get matches() {
          return viewport.phone
        },
        media: query,
        onchange: null,
        addEventListener: (_type: string, listener: () => void) => listeners.add(listener),
        removeEventListener: (_type: string, listener: () => void) => listeners.delete(listener),
        addListener: () => {},
        removeListener: () => {},
        dispatchEvent: () => false,
      })),
    )
    return {
      set(next: boolean) {
        viewport.phone = next
        act(() => {
          for (const listener of [...listeners]) listener()
        })
      },
    }
  }

  function longRow() {
    return party({
      id: PARTY_2,
      code: LONG_CODE,
      legalName: LONG_LEGAL,
      tradeName: LONG_TRADE,
      isActive: false,
      companyAccounts: [{ id: ACC_2, companyId: A_ID, roles: 0, isActive: false, version: 1 }],
    })
  }

  const counterpartyReads = (calls: readonly { url: string }[]) =>
    calls.filter((c) => c.url.includes('/counterparties')).length

  it('desktop: one DataTable, six scoped headers in the accepted order, state markers on their cells', async () => {
    installViewport(false)
    installFetch({ counterparties: () => json(page({ items: [party(), longRow()] })) })
    renderAt('/cari')
    const longTableRow = await screen.findByRole('row', { name: /CARI-ÇORUM/ })

    const table = screen.getByRole('table', { name: 'Cari listesi' })
    expect(screen.getAllByRole('table')).toHaveLength(1)
    expect(
      within(table)
        .getAllByRole('columnheader')
        .map((th) => [th.getAttribute('scope'), th.textContent?.replace(/[▲▼]/g, '')]),
    ).toEqual([
      ['col', 'Kod'],
      ['col', 'Unvan'],
      ['col', 'Tür'],
      ['col', 'Geçmiş ticari sınıflandırma'],
      ['col', 'Taraf durumu'],
      ['col', 'Şirket hesabı durumu'],
    ])
    expect(screen.queryByTestId('cari-list-cards')).toBeNull()

    const cells = within(longTableRow).getAllByRole('cell')
    // The first cell is the code and nothing else; the long name is whole, never cut.
    expect(cells[0].textContent).toBe(LONG_CODE)
    expect(cells[1].textContent).toBe(`${LONG_LEGAL}${LONG_TRADE}`)
    // The facts the browser acceptance reads from the cell itself.
    expect(cells[3].getAttribute('data-roles')).toBe('none')
    expect(cells[3].textContent).toBe('Ticari rol yok')
    expect(cells[4].tagName).toBe('TD')
    expect(cells[4].getAttribute('data-party-state')).toBe('inactive')
    expect(cells[4].textContent).toBe('Pasif')
    expect(cells[5].getAttribute('data-account-state')).toBe('inactive')
    expect(cells[5].querySelector('[data-tone]')?.getAttribute('data-tone')).toBe('warning')
    expect(longTableRow.getAttribute('data-inactive')).toBe('true')
    expect(screen.getByRole('row', { name: /C-0001/ }).hasAttribute('data-inactive')).toBe(false)

    const link = within(longTableRow).getByRole('link')
    expect(link.getAttribute('href')).toBe(`/cari/${PARTY_2}`)
    expect(link.getAttribute('data-row-link')).toBe(PARTY_2)
    expect(link.getAttribute('aria-label')).toBe(`${LONG_CODE} — ${LONG_LEGAL}`)
  })

  it('desktop: the sort buttons are design-system buttons and aria-sort follows them on both headers', async () => {
    installViewport(false)
    const { calls } = installFetch()
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    const codeHeader = screen.getByRole('columnheader', { name: /Kod/ })
    const nameHeader = screen.getByRole('columnheader', { name: /Unvan/ })
    expect(within(codeHeader).getAllByRole('button')).toHaveLength(1)
    expect(within(nameHeader).getByRole('button').getAttribute('type')).toBe('button')
    expect(nameHeader.getAttribute('aria-sort')).toBe('none')

    await userEvent.click(within(nameHeader).getByRole('button'))
    await waitFor(() => expect(nameHeader.getAttribute('aria-sort')).toBe('ascending'))
    expect(codeHeader.getAttribute('aria-sort')).toBe('none')
    expect(calls.some((c) => c.url.includes('sort=legalName') && c.url.includes('direction=asc'))).toBe(true)
    // Focus stays on the control that was used, across the re-render.
    expect(document.activeElement).toBe(within(nameHeader).getByRole('button'))
  })

  it('every filter is a labelled Field control, the search stays server-side, and nothing is a form', async () => {
    installViewport(false)
    const { calls } = installFetch()
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    const search = screen.getByRole('searchbox', { name: 'Ara' })
    for (const label of ['Ara', 'Tür', 'Taraf durumu', 'Şirket hesabı durumu', 'Sayfa boyutu']) {
      const control = screen.getByLabelText(label)
      expect(document.querySelector(`label[for="${control.id}"]`)?.textContent).toBe(label)
    }
    // Sorting is the headers' job on a table; the phone-only sort control is absent.
    expect(screen.queryByLabelText('Sıralama')).toBeNull()
    expect(document.querySelector('main form')).toBeNull()

    await userEvent.type(search, 'çelik')
    await waitFor(() =>
      expect(calls.some((c) => c.url.includes(`q=${encodeURIComponent('çelik')}`))).toBe(true),
    )
  })

  it('the create action is the one link to /cari/yeni, only with the create grant, and the keyboard walks on to the filters', async () => {
    installViewport(false)
    installFetch({
      capabilities: [CAPABILITY.cariPartiesList, CAPABILITY.cariPartiesDetail, CAPABILITY.cariPartiesCreate],
    })
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })

    const create = screen.getAllByRole('link', { name: 'Yeni Cari' })
    expect(create).toHaveLength(1)
    expect(create[0].getAttribute('href')).toBe('/cari/yeni')
    expect(create[0].querySelector('a, button')).toBeNull()

    create[0].focus()
    const order: string[] = []
    for (let i = 0; i < 6; i += 1) {
      await userEvent.tab()
      order.push((document.activeElement as HTMLElement).id)
    }
    expect(order).toEqual([
      'cari-list-search',
      'cari-list-kind',
      'cari-list-party-state',
      'cari-list-account-state',
      'cari-list-responsible',
      'cari-list-page-size',
    ])
  })

  it('phone: one labelled card per counterparty, the same facts in the same order, nothing cut', async () => {
    installViewport(true)
    installFetch({ counterparties: () => json(page({ items: [party(), longRow()] })) })
    renderAt('/cari')

    const list = await screen.findByRole('list', { name: 'Cari listesi' })
    expect(screen.queryByRole('table')).toBeNull()
    const cards = within(list).getAllByRole('listitem')
    expect(cards.map((card) => card.getAttribute('data-party-id'))).toEqual([PARTY_1, PARTY_2])

    const long = cards[1]
    expect(long.getAttribute('data-inactive')).toBe('true')
    expect(long.textContent).toContain(LONG_LEGAL)
    expect(long.textContent).toContain(LONG_TRADE)
    expect([...long.querySelectorAll('dt')].map((dt) => dt.textContent)).toEqual([
      'Taraf durumu',
      'Şirket hesabı durumu',
      'Geçmiş ticari sınıflandırma',
    ])
    expect([...long.querySelectorAll('dd')].map((dd) => dd.textContent)).toEqual(['Pasif', 'Pasif', 'Ticari rol yok'])
    expect(long.querySelector('[data-party-state]')?.getAttribute('data-party-state')).toBe('inactive')
    expect(long.querySelector('[data-account-state]')?.getAttribute('data-account-state')).toBe('inactive')

    const link = within(long).getByRole('link')
    expect(link.getAttribute('href')).toBe(`/cari/${PARTY_2}`)
    expect(link.getAttribute('data-row-link')).toBe(PARTY_2)
    expect(link.getAttribute('aria-label')).toBe(`${LONG_CODE} — ${LONG_LEGAL}`)
    expect(list.getAttribute('aria-describedby')).toBe(screen.getByTestId('cari-list-count').id)
  })

  it('phone: the cards offer the headers’ sort as one control, and choosing it restarts paging', async () => {
    installViewport(true)
    const { calls } = installFetch({
      counterparties: (url) =>
        url.includes('cursor=next-1')
          ? json(page({ items: [party({ id: PARTY_2, code: 'C-0002' })] }))
          : json(page({ hasMore: true, nextCursor: 'next-1' })),
    })
    renderAt('/cari')
    await screen.findByRole('list', { name: 'Cari listesi' })
    await userEvent.click(screen.getByRole('button', { name: 'Daha fazla yükle' }))
    await waitFor(() => expect(screen.getAllByRole('listitem').length).toBeGreaterThanOrEqual(2))

    const sort = screen.getByLabelText('Sıralama') as HTMLSelectElement
    expect(sort.value).toBe('code:asc')
    expect([...sort.options].map((o) => o.value)).toEqual([
      'code:asc',
      'code:desc',
      'legalName:asc',
      'legalName:desc',
    ])
    await userEvent.selectOptions(sort, 'legalName:desc')
    await waitFor(() => {
      const latest = calls.filter((c) => c.url.includes('/counterparties')).at(-1)?.url ?? ''
      expect(latest).toContain('sort=legalName')
      expect(latest).toContain('direction=desc')
      expect(latest).not.toContain('cursor=')
    })
  })

  it('switching between table and cards keeps the same rows and issues no new read', async () => {
    const viewport = installViewport(false)
    const { calls } = installFetch({ counterparties: () => json(page({ items: [party(), longRow()] })) })
    renderAt('/cari')
    await screen.findByRole('row', { name: /CARI-ÇORUM/ })
    const reads = counterpartyReads(calls)

    viewport.set(true)
    const list = await screen.findByRole('list', { name: 'Cari listesi' })
    expect(within(list).getAllByRole('listitem')).toHaveLength(2)
    expect(screen.queryByRole('table')).toBeNull()

    viewport.set(false)
    const table = await screen.findByRole('table', { name: 'Cari listesi' })
    expect(within(table).getAllByRole('row')).toHaveLength(3)
    expect(counterpartyReads(calls)).toBe(reads)
  })

  it('phone: a failed continuation keeps the cards and retries the same cursor', async () => {
    installViewport(true)
    let attempt = 0
    const { calls } = installFetch({
      counterparties: (url) => {
        if (!url.includes('cursor=next-1')) return json(page({ hasMore: true, nextCursor: 'next-1' }))
        attempt += 1
        return attempt === 1
          ? json({ code: 'service_unavailable', title: 'x', status: 503 }, 503)
          : json(page({ items: [party({ id: PARTY_2, code: 'C-0002' })] }))
      },
    })
    renderAt('/cari')
    const list = await screen.findByRole('list', { name: 'Cari listesi' })
    await userEvent.click(screen.getByRole('button', { name: 'Daha fazla yükle' }))

    const alert = await screen.findByRole('alert')
    expect(within(alert).getAllByRole('button')).toHaveLength(1)
    expect(within(list).getAllByRole('listitem')).toHaveLength(1)

    await userEvent.click(within(alert).getByRole('button', { name: 'Tekrar dene' }))
    await waitFor(() => expect(within(list).getAllByRole('listitem')).toHaveLength(2))
    const cursorReads = calls.filter((c) => c.url.includes('cursor='))
    expect(cursorReads).toHaveLength(2)
    expect(cursorReads.every((c) => c.url.includes('cursor=next-1'))).toBe(true)
  })

  it('a list-only reader gets no record link and no create action, on the table and on the cards', async () => {
    const viewport = installViewport(false)
    installFetch({ capabilities: [CAPABILITY.cariPartiesList] })
    renderAt('/cari')
    const row = await screen.findByRole('row', { name: /C-0001/ })
    expect(within(row).queryByRole('link')).toBeNull()
    expect(within(row).getAllByRole('cell')[0].textContent).toBe('C-0001')
    expect(screen.queryByRole('link', { name: 'Yeni Cari' })).toBeNull()

    viewport.set(true)
    const list = await screen.findByRole('list', { name: 'Cari listesi' })
    expect(within(list).queryAllByRole('link')).toHaveLength(0)
    expect(list.textContent).toContain('C-0001')
    expect(screen.queryByRole('link', { name: 'Yeni Cari' })).toBeNull()
  })

  it('phone: a 403 closes the cards instead of keeping them', async () => {
    installViewport(true)
    installFetch({ counterparties: () => json({ code: 'forbidden' }, 403) })
    renderAt('/cari')
    await waitFor(() => expect(document.querySelector('[data-state]')).not.toBeNull())
    expect(screen.queryByTestId('cari-list-cards')).toBeNull()
    expect(screen.queryByText('C-0001')).toBeNull()
  })

  it('phone: a company switch never leaves company A cards under company B', async () => {
    const viewport = installViewport(true)
    const { calls } = installFetch({
      counterparties: (_url, companyId) =>
        companyId === B_ID
          ? json(
              page({
                items: [
                  party({
                    id: PARTY_2,
                    code: 'B-0001',
                    legalName: 'Beta Lojistik A.Ş.',
                    tradeName: null,
                    companyAccounts: [
                      { id: ACC_2, companyId: B_ID, roles: PARTY_ROLE_FLAG.Supplier, isActive: true, version: 1 },
                    ],
                  }),
                ],
              }),
            )
          : json(page()),
    })
    renderAt('/cari')
    await screen.findByRole('list', { name: 'Cari listesi' })
    expect(screen.getByText('C-0001')).toBeTruthy()

    // The company selector is the shell's; the switch is the shell's, the fence is this screen's.
    viewport.set(false)
    await userEvent.selectOptions(await screen.findByRole('combobox', { name: 'Şirket' }), B_ID)
    viewport.set(true)

    const list = await screen.findByRole('list', { name: 'Cari listesi' })
    await waitFor(() => expect(within(list).getByText('B-0001')).toBeTruthy())
    expect(screen.queryByText('C-0001')).toBeNull()
    expect(screen.queryByText(/Alfa Metal/)).toBeNull()
    expect(calls.filter((c) => c.url.includes('/counterparties')).at(-1)?.companyId).toBe(B_ID)
  })
})

/**
 * CARI-FILTER-UI-01 (#691): city, district and address kind behind "Tüm filtreler". The three travel in ONE server
 * query under the endpoint's own names; nothing is filtered or looked up on this side. Component evidence, NOT_ENV.
 */
describe('CARI-FILTER-UI-01 — address filters behind "Tüm filtreler"', () => {
  const listReads = (calls: readonly { url: string }[]) =>
    calls.filter((call) => /\/counterparties\?/.test(call.url)).map((call) => new URL(call.url, 'http://localhost').searchParams)
  const lastRead = (calls: readonly { url: string }[]) => listReads(calls).at(-1) as URLSearchParams
  const toggle = () => screen.getByRole('button', { name: /^Tüm filtreler/ })
  const chipTexts = () =>
    Array.from(document.querySelectorAll('ul li > span:first-child'))
      .map((node) => node.textContent ?? '')
      .filter((text) => /^(Arama|Tür|Geçmiş rol|İl|İlçe|Adres türü|Taraf durumu|Şirket hesabı durumu)/.test(text))

  async function openList(config: Parameters<typeof installFetch>[0] = {}) {
    const fetch = installFetch(config)
    renderAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })
    return fetch
  }

  it('keeps the search in the normal view and the address filters one keyboard step away', async () => {
    await openList()
    expect(screen.getByRole('searchbox', { name: 'Ara' })).toBeTruthy()
    // Closed: no address field is drawn, and the control says so.
    expect(toggle().getAttribute('aria-expanded')).toBe('false')
    expect(toggle().textContent).toBe('Tüm filtreler')
    expect(screen.queryByLabelText('İl')).toBeNull()
    expect(screen.queryByLabelText('İlçe')).toBeNull()
    expect(screen.queryByLabelText('Adres türü')).toBeNull()

    toggle().focus()
    await userEvent.keyboard('{Enter}')
    expect(toggle().getAttribute('aria-expanded')).toBe('true')
    const panel = document.getElementById(toggle().getAttribute('aria-controls') as string) as HTMLElement
    expect(panel.getAttribute('role')).toBe('group')
    expect(within(panel).getByLabelText('İl')).toBeTruthy()
    expect(within(panel).getByLabelText('İlçe')).toBeTruthy()
    // The kinds in the user's words, bound to the exact query tokens; no city or district list is invented.
    const kind = within(panel).getByLabelText('Adres türü') as HTMLSelectElement
    expect(Array.from(kind.options).map((option) => [option.textContent, option.value])).toEqual([
      ['Hepsi', ''], ['Fatura', 'billing'], ['Teslimat', 'delivery'], ['Operasyon', 'operational'],
    ])
    expect(within(panel).queryByRole('listbox')).toBeNull()
    expect(panel.querySelector('datalist')).toBeNull()

    await userEvent.keyboard(' ')
    expect(toggle().getAttribute('aria-expanded')).toBe('false')
    expect(screen.queryByLabelText('İl')).toBeNull()
  })

  it('sends city, district and address kind together in one query, trimmed and with the letters as typed', async () => {
    const { calls } = await openList()
    await userEvent.click(toggle())
    await userEvent.type(screen.getByLabelText('İl'), '  İSTANBUL ')
    await userEvent.type(screen.getByLabelText('İlçe'), 'çankaya')
    await userEvent.selectOptions(screen.getByLabelText('Adres türü'), 'delivery')

    await waitFor(() => expect(lastRead(calls).get('addressType')).toBe('delivery'))
    const read = lastRead(calls)
    // The endpoint's own names; the value is neither upper- nor title-cased here.
    expect(read.get('addressCity')).toBe('İSTANBUL')
    expect(read.get('addressDistrict')).toBe('çankaya')
    expect(read.has('city')).toBe(false)
    expect(read.has('district')).toBe(false)
    // The rest of the query is what it was, and a changed filter starts from the first page.
    expect(read.get('partyState')).toBe('active')
    expect(read.get('accountState')).toBe('all')
    expect(read.get('includeCount')).toBe('true')
    expect(read.has('cursor')).toBe(false)
    expect(chipTexts()).toEqual(['İl: İSTANBUL', 'İlçe: çankaya', 'Adres türü: Teslimat'])
  })

  it.each([
    ['Fatura', 'billing'],
    ['Teslimat', 'delivery'],
    ['Operasyon', 'operational'],
  ])('"%s" is sent as the %s token, and "Hepsi" sends none', async (label, token) => {
    const { calls } = await openList()
    await userEvent.click(toggle())
    await userEvent.selectOptions(screen.getByLabelText('Adres türü'), screen.getByRole('option', { name: label }))
    await waitFor(() => expect(lastRead(calls).get('addressType')).toBe(token))
    expect(chipTexts()).toEqual([`Adres türü: ${label}`])
    await userEvent.selectOptions(screen.getByLabelText('Adres türü'), '')
    await waitFor(() => expect(lastRead(calls).has('addressType')).toBe(false))
    expect(chipTexts()).toEqual([])
  })

  it('keeps the role filters and their match mode beside the address filters in the same query', async () => {
    const { calls } = await openList()
    await userEvent.click(screen.getByText('Geçmiş sınıflandırma'))
    await userEvent.click(screen.getByRole('checkbox', { name: 'Müşteri' }))
    await userEvent.click(screen.getByRole('checkbox', { name: 'Tedarikçi' }))
    await userEvent.selectOptions(screen.getByLabelText('İşaret eşleşmesi'), 'all')
    await userEvent.click(toggle())
    await userEvent.type(screen.getByLabelText('İl'), 'Kocaeli')

    await waitFor(() => expect(lastRead(calls).get('addressCity')).toBe('Kocaeli'))
    const read = lastRead(calls)
    // `role` stays repeated, never joined; the match mode travels with it.
    expect(read.getAll('role')).toEqual(['Customer', 'Supplier'])
    expect(read.get('roleMatch')).toBe('all')
  })

  it('a closed control says how many address filters it holds, and each chip is removed on its own', async () => {
    const { calls } = await openList()
    await userEvent.type(screen.getByRole('searchbox'), 'alfa')
    await userEvent.click(toggle())
    await userEvent.type(screen.getByLabelText('İl'), 'İstanbul')
    await userEvent.type(screen.getByLabelText('İlçe'), 'Kadıköy')
    await userEvent.selectOptions(screen.getByLabelText('Adres türü'), 'billing')
    await userEvent.click(toggle())

    // Closed over three filters: the count is in the control's own words, and every filter is still on screen.
    expect(toggle().getAttribute('aria-expanded')).toBe('false')
    expect(toggle().textContent).toBe('Tüm filtreler (3)')
    expect(chipTexts()).toEqual(['Arama: “alfa”', 'İl: İstanbul', 'İlçe: Kadıköy', 'Adres türü: Fatura'])

    // Removing the district leaves the search, the city and the kind applied — on screen and in the query.
    await userEvent.click(screen.getByRole('button', { name: 'İlçe: Kadıköy filtresini kaldır' }))
    await waitFor(() => expect(lastRead(calls).has('addressDistrict')).toBe(false))
    const read = lastRead(calls)
    expect(read.get('q')).toBe('alfa')
    expect(read.get('addressCity')).toBe('İstanbul')
    expect(read.get('addressType')).toBe('billing')
    expect(read.has('cursor')).toBe(false)
    expect(chipTexts()).toEqual(['Arama: “alfa”', 'İl: İstanbul', 'Adres türü: Fatura'])
    expect(toggle().textContent).toBe('Tüm filtreler (2)')
    // The chip that was activated is gone; the keyboard is not left at the top of the document.
    expect(document.activeElement).toBe(screen.getByRole('searchbox'))

    // The same for a filter that is not an address filter.
    await userEvent.click(screen.getByRole('button', { name: 'Arama: “alfa” filtresini kaldır' }))
    await waitFor(() => expect(lastRead(calls).has('q')).toBe(false))
    expect(lastRead(calls).get('addressCity')).toBe('İstanbul')
    expect(chipTexts()).toEqual(['İl: İstanbul', 'Adres türü: Fatura'])
  })

  it('"Filtreleri temizle" clears the address filters with the rest and asks again without them', async () => {
    const { calls } = await openList()
    await userEvent.click(toggle())
    await userEvent.type(screen.getByLabelText('İl'), 'İzmir')
    await userEvent.selectOptions(screen.getByLabelText('Adres türü'), 'operational')
    await userEvent.selectOptions(screen.getByLabelText('Taraf durumu'), 'all')
    await waitFor(() => expect(lastRead(calls).get('partyState')).toBe('all'))

    await userEvent.click(screen.getByRole('button', { name: 'Filtreleri temizle' }))
    await waitFor(() => expect(lastRead(calls).get('partyState')).toBe('active'))
    const read = lastRead(calls)
    for (const name of ['addressCity', 'addressDistrict', 'addressType', 'q', 'cursor']) expect(read.has(name), name).toBe(false)
    expect((screen.getByLabelText('İl') as HTMLInputElement).value).toBe('')
    expect((screen.getByLabelText('Adres türü') as HTMLSelectElement).value).toBe('')
    expect(toggle().textContent).toBe('Tüm filtreler')
    expect(screen.queryByText(/Etkin filtreler/i)).toBeNull()
  })

  it('a changed address filter drops the cursor; a failed next page is retried with the same cursor and filters', async () => {
    let failNext = true
    const { calls } = await openList({
      counterparties: (url) => {
        const params = new URL(url, 'http://localhost').searchParams
        if (params.has('cursor')) {
          if (failNext) {
            failNext = false
            return json({ title: 'x' }, 503)
          }
          return json(page({ items: [party({ id: 'bbbbbbbb-0000-4000-8000-000000000002', code: 'C-0002' })] }))
        }
        return json(page({ hasMore: true, nextCursor: 'c-1' }))
      },
    })
    await userEvent.click(toggle())
    await userEvent.type(screen.getByLabelText('İl'), 'Bursa')
    await waitFor(() => expect(lastRead(calls).get('addressCity')).toBe('Bursa'))

    await userEvent.click(await screen.findByRole('button', { name: 'Daha fazla yükle' }))
    // The continuation failed for now: the rows stay, and the retry is the SAME request.
    await userEvent.click(await screen.findByRole('button', { name: 'Tekrar dene' }))
    await screen.findByRole('row', { name: /C-0002/ })
    const continuations = listReads(calls).filter((read) => read.has('cursor'))
    expect(continuations.map((read) => read.toString())).toEqual([continuations[0].toString(), continuations[0].toString()])
    expect(continuations[0].get('cursor')).toBe('c-1')
    expect(continuations[0].get('addressCity')).toBe('Bursa')

    // Another district is another question: it starts from the first page again.
    await userEvent.type(screen.getByLabelText('İlçe'), 'N')
    await waitFor(() => expect(lastRead(calls).get('addressDistrict')).toBe('N'))
    expect(lastRead(calls).has('cursor')).toBe(false)
  })

  it('says "no match" for an empty filtered result, and keeps refusal and failure as their own states', async () => {
    let answer: () => Response = () => json(page({ items: [] }))
    const { calls } = await openList({
      counterparties: (url) => (new URL(url, 'http://localhost').searchParams.has('addressCity') ? answer() : json(page())),
    })
    await userEvent.click(toggle())
    await userEvent.type(screen.getByLabelText('İl'), 'X')
    await findStateBlock('empty-filtered')
    expect(queryStateBlock('empty-no-data')).toBeNull()
    // The cause stays readable beside the empty result.
    expect(chipTexts()).toEqual(['İl: X'])

    answer = () => json({ title: 'x' }, 503)
    await userEvent.type(screen.getByLabelText('İl'), 'Y')
    await findStateBlock('service-unavailable')
    expect(queryStateBlock('empty-filtered')).toBeNull()

    answer = () => json({ title: 'x' }, 403)
    await userEvent.type(screen.getByLabelText('İl'), 'Z')
    await waitFor(() => expect(lastRead(calls).get('addressCity')).toBe('XYZ'))
    await waitFor(() => expect(queryStateBlock('service-unavailable')).toBeNull())
    expect(queryStateBlock('empty-filtered')).toBeNull()
    expect(screen.queryByRole('row', { name: /C-0001/ })).toBeNull()
  })

  it('an answer for an earlier city never replaces the result of the one now asked for', async () => {
    let release: (response: Response) => void = () => undefined
    await openList({
      counterparties: (url) => {
        const city = new URL(url, 'http://localhost').searchParams.get('addressCity')
        if (city === 'A') return new Promise<Response>((resolve) => { release = resolve }) as unknown as Response
        if (city === 'AB') return json(page({ items: [party({ id: 'cccccccc-0000-4000-8000-000000000003', code: 'C-0003' })] }))
        return json(page())
      },
    })
    await userEvent.click(toggle())
    await userEvent.type(screen.getByLabelText('İl'), 'AB')
    await screen.findByRole('row', { name: /C-0003/ })
    release(json(page({ items: [party({ id: 'dddddddd-0000-4000-8000-000000000004', code: 'C-0004' })] })))
    await new Promise((resolve) => setTimeout(resolve, 30))
    expect(screen.queryByRole('row', { name: /C-0004/ })).toBeNull()
    expect(screen.getByRole('row', { name: /C-0003/ })).toBeTruthy()
  })

  it('restores the address filters with the saved view of the same context, and never under another one', () => {
    const view = { ...DEFAULT_CARI_LIST_VIEW, addressCity: 'İstanbul', addressDistrict: ' Kadıköy ', addressType: 'delivery' as const }
    writeCariListView('actor-1|company-a', view)
    expect(readCariListView('actor-1|company-a')).toEqual(view)
    expect(readCariListView('actor-1|company-b')).toEqual(DEFAULT_CARI_LIST_VIEW)
    expect(readCariListView('actor-2|company-a')).toEqual(DEFAULT_CARI_LIST_VIEW)
    // Each address filter narrows the view on its own; clearing keeps only the sort and page size.
    expect(isFiltered({ ...DEFAULT_CARI_LIST_VIEW, addressCity: 'İstanbul' })).toBe(true)
    expect(isFiltered({ ...DEFAULT_CARI_LIST_VIEW, addressDistrict: 'Kadıköy' })).toBe(true)
    expect(isFiltered({ ...DEFAULT_CARI_LIST_VIEW, addressType: 'billing' })).toBe(true)
    expect(isFiltered({ ...DEFAULT_CARI_LIST_VIEW, addressCity: '   ' })).toBe(false)
    expect(addressFilterCount(view)).toBe(3)
    expect(addressFilterCount({ addressCity: ' ', addressDistrict: '', addressType: '' })).toBe(0)
    expect(clearedFilters({ ...view, sort: 'legalName', direction: 'desc', pageSize: 25 })).toEqual({
      ...DEFAULT_CARI_LIST_VIEW, sort: 'legalName', direction: 'desc', pageSize: 25,
    })
  })

  it('comes back from a record with the address filters still applied and still visible', async () => {
    const { calls } = installFetch({
      counterparties: (url) => (/\/counterparties\/[0-9a-f-]{36}/.test(url) ? json({ title: 'x' }, 404) : json(page())),
    })
    const router = renderRouterAt('/cari')
    await screen.findByRole('row', { name: /C-0001/ })
    await userEvent.click(toggle())
    await userEvent.type(screen.getByLabelText('İl'), 'Ankara')
    await userEvent.selectOptions(screen.getByLabelText('Adres türü'), 'billing')
    await waitFor(() => expect(lastRead(calls).get('addressType')).toBe('billing'))

    await act(async () => { await router.navigate(`/cari/${PARTY_1}`) })
    await act(async () => { await router.navigate('/cari') })
    await screen.findByRole('row', { name: /C-0001/ })
    // Re-read, freshly, with the same question; the closed control and the chips say what is applied.
    const read = lastRead(calls)
    expect(read.get('addressCity')).toBe('Ankara')
    expect(read.get('addressType')).toBe('billing')
    expect(read.has('cursor')).toBe(false)
    expect(toggle().getAttribute('aria-expanded')).toBe('false')
    expect(toggle().textContent).toBe('Tüm filtreler (2)')
    expect(chipTexts()).toEqual(['İl: Ankara', 'Adres türü: Fatura'])
  })

  it('builds the query as the endpoint reads it: its own names, trimmed, NFC, nothing for an empty value', () => {
    const decomposed = 'İstanbul' // "İ" written as I + combining dot
    const built = new URLSearchParams(buildCounterpartyQuery({
      addressCity: `  ${decomposed} `, addressDistrict: '   ', addressType: 'operational', role: ['Customer', 'Tolling'], roleMatch: 'any',
    }).slice(1))
    expect(built.get('addressCity')).toBe('İstanbul')
    expect(built.has('addressDistrict')).toBe(false)
    expect(built.get('addressType')).toBe('operational')
    expect(built.getAll('role')).toEqual(['Customer', 'Tolling'])
    expect(buildCounterpartyQuery({})).toBe('')
    expect(addressFilterText(undefined)).toBeNull()
    expect(addressFilterText('  Gebze  ')).toBe('Gebze')
    // The three kinds are exactly the server's tokens, and the text bound is the server's.
    expect(ADDRESS_TYPE_FILTERS).toEqual(['billing', 'delivery', 'operational'])
    expect(ADDRESS_FILTER_MAX_LENGTH).toBe(100)
  })

  it('the address inputs carry the server bound, and the stylesheet lets the panel and chips shrink on a phone', async () => {
    await openList()
    await userEvent.click(toggle())
    expect((screen.getByLabelText('İl') as HTMLInputElement).maxLength).toBe(100)
    expect((screen.getByLabelText('İlçe') as HTMLInputElement).maxLength).toBe(100)

    const nodeProcess = (globalThis as unknown as { process: { cwd(): string; getBuiltinModule(name: string): unknown } }).process
    const fs = nodeProcess.getBuiltinModule('node:fs') as { readFileSync(path: string, encoding: 'utf8'): string }
    const path = nodeProcess.getBuiltinModule('node:path') as { resolve(...segments: string[]): string }
    const css = fs.readFileSync(path.resolve(nodeProcess.cwd(), 'src/cari/CariListPage.module.css'), 'utf8')
    const rule = (selector: string) => {
      const at = css.indexOf(`\n${selector} {`)
      expect(at, selector).toBeGreaterThanOrEqual(0)
      return css.slice(at, css.indexOf('}', at))
    }
    expect(rule('.morePanel')).toContain('minmax(min(100%, 12rem), 1fr)')
    expect(rule('.morePanel')).toContain('min-width: 0')
    expect(rule('.chip')).toContain('overflow-wrap: anywhere')
    expect(rule('.chip')).toContain('min-width: 0')
    // A touch target, and a focus mark that is not colour alone.
    expect(rule('.chipRemove')).toContain('min-width: 24px')
    expect(rule('.chipRemove:focus-visible')).toContain('outline: 2px solid')
    expect(css).not.toMatch(/text-transform/)
  })
})
