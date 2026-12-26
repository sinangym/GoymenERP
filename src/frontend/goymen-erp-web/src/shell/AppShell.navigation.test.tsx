import { afterEach, describe, expect, it, vi } from 'vitest'
import { useEffect } from 'react'
import { act, cleanup, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient } from '@tanstack/react-query'
import { RouterProvider, createMemoryRouter } from 'react-router'
import { ShellProvider } from './ShellProvider'
import { useShellDispatch } from './shellContext'
import { AppShell } from './AppShell'
import { settingsCategoryRoutes } from './settingsCategoryRoutes'
import { SHELL_CAPABILITY_CONTRACT_VERSION } from './api'
import { CAPABILITY, CAPABILITY_ROUTE, type CapabilityId } from './capabilities'
import {
  CAPABILITY_NAV_LABEL,
  NAV_CAPABILITIES,
  NAV_GROUPS,
  NAV_HOME,
  NAV_TEXT,
  type NavEntryId,
  NAV_HUBS,
  REPORTS_NAV_LABEL,
  SETTINGS_CATEGORIES,
  WORK_NAV_LABEL,
  hubEntry,
  settingsCategoryPath,
  placedEntries,
  type ReportsNavEntry,
  type WorkNavEntry,
} from './navigation'
import { WORK_MY_TASKS_CAPABILITIES, WORK_NAV_PATH } from '../work/workNav'
import { PRICE_LIST_CAPABILITY, PRICE_LIST_ROUTE } from '../product/priceLists/capabilities'
import { PRICE_LIST_TEXT } from '../product/priceLists/priceListText'
import { REPORTING_ROUTE } from '../reporting/reportingContract'
import { drawnGroups } from './navEntries'
import { PALETTE_TEXT } from './commandPalette/paletteText'
import { AI_TEXT } from '../ai/aiText'
import { fixtureContext } from './fixtures'
import { initialShellState, type ShellState } from './shellState'

const COMPANY = 'aaaaaaaa-0000-0000-0000-000000000001'
const USER = '11111111-1111-1111-1111-111111111111'
const NAV_NAME = 'Modül navigasyonu'
const ACTIVE_HINT = NAV_TEXT.activeGroupHint

function json(body: unknown): Response {
  return new Response(JSON.stringify(body), {
    status: 200,
    headers: { 'Content-Type': 'application/json' },
  })
}

function installFetch(granted: readonly string[]) {
  vi.stubGlobal('navigator', { onLine: true })
  vi.stubGlobal('fetch', vi.fn(async (input: RequestInfo | URL) => {
    const url = String(input)
    if (url.includes('/identity/me')) {
      return json({
        userId: USER,
        displayName: 'Kullanici A',
        email: null,
        allowedCompanyIds: [COMPANY],
        mustChangePassword: false, localCredentialVersion: null, authenticationSessionBinding: null,
      })
    }
    if (url.includes('/organization/companies')) {
      return json([{ id: COMPANY, code: 'GDC', legalName: 'Goymen A', isPlaceholder: false }])
    }
    if (url.includes('/shell/capabilities')) {
      return json({
        contractVersion: SHELL_CAPABILITY_CONTRACT_VERSION,
        generation: 'gen-navigation',
        capabilities: granted,
      })
    }
    throw new Error(`unexpected fetch ${url}`)
  }))
}

/** A phone (`true`) or a desktop (`false`) as far as the shell's media query is concerned. */
function stubViewport(compact: boolean) {
  const viewport = { compact }
  const listeners = new Set<() => void>()
  vi.stubGlobal('matchMedia', vi.fn((query: string) => ({
    get matches() {
      return viewport.compact
    },
    media: query,
    onchange: null,
    addEventListener: (_type: string, listener: () => void) => listeners.add(listener),
    removeEventListener: (_type: string, listener: () => void) => listeners.delete(listener),
    addListener: () => {},
    removeListener: () => {},
    dispatchEvent: () => false,
  })))
  return {
    /** Turns the window into a phone or a desktop, as a rotation or a resize would. */
    resize(next: boolean) {
      viewport.compact = next
      act(() => {
        for (const listener of [...listeners]) listener()
      })
    },
  }
}

async function mountShell(path: string, granted: readonly string[]) {
  installFetch(granted)
  const router = createMemoryRouter([
    {
      path: '/',
      element: <AppShell />,
      children: [
        { path: CAPABILITY_ROUTE[CAPABILITY.salesDraftsList].slice(1), element: <h1>Siparis listesi</h1> },
        { path: CAPABILITY_ROUTE[CAPABILITY.salesDraftsCreate].slice(1), element: <h1>Yeni siparis</h1> },
        { path: PRICE_LIST_ROUTE.list.slice(1), element: <h1>{PRICE_LIST_TEXT.listHeading}</h1> },
        { path: 'sonda', element: <DispatchProbe /> },
        // Menü dilimi 6d: the real Ayarlar category pages, with their own gates.
        ...settingsCategoryRoutes,
        // Any other page: the sidebar is under test, not the screens it opens.
        { path: '*', element: <h1>Diger sayfa</h1> },
      ],
    },
  ], { initialEntries: [path] })
  const queryClient = new QueryClient({
    defaultOptions: { queries: { retry: false, staleTime: 30_000 } },
  })
  render(
    <ShellProvider queryClient={queryClient}>
      <RouterProvider router={router} />
    </ShellProvider>,
  )
  await screen.findByText('Kullanici A', undefined, { timeout: 5000 })
  return router
}

async function renderShell(path: string, granted: readonly string[]) {
  await mountShell(path, granted)
  return screen.getByRole('navigation', { name: NAV_NAME })
}

/** A group's header button. Its name carries the active-page hint when the open page is in it. */
const groupButton = (scope: HTMLElement, label: string) =>
  within(scope).getByRole('button', { name: new RegExp(`^${label}(${ACTIVE_HINT})?$`) })

const isWorkNav = (entry: NavEntryId): entry is WorkNavEntry => entry in WORK_NAV_LABEL
const isReportsNav = (entry: NavEntryId): entry is ReportsNavEntry => entry in REPORTS_NAV_LABEL
const categoryOf = (entry: NavEntryId) => NAV_HUBS.find((category) => hubEntry(category.id) === entry)

const labelOf = (entry: NavEntryId): string => {
  if (isWorkNav(entry)) return WORK_NAV_LABEL[entry]
  if (isReportsNav(entry)) return REPORTS_NAV_LABEL[entry]
  const category = categoryOf(entry)
  if (category) return category.label
  return entry === PRICE_LIST_CAPABILITY.list ? PRICE_LIST_TEXT.listHeading : CAPABILITY_NAV_LABEL[entry as CapabilityId]
}

const routeOf = (entry: NavEntryId): string => {
  if (isWorkNav(entry)) return WORK_NAV_ROUTE_OF[entry]
  if (isReportsNav(entry)) return REPORTING_ROUTE.center
  const category = categoryOf(entry)
  if (category) return category.path
  return entry === PRICE_LIST_CAPABILITY.list ? PRICE_LIST_ROUTE.list : CAPABILITY_ROUTE[entry as CapabilityId]
}

const WORK_NAV_ROUTE_OF: Readonly<Record<WorkNavEntry, string>> = {
  'work.nav.approvals': WORK_NAV_PATH.approvals,
  'work.nav.tasks': WORK_NAV_PATH.tasks,
  'work.nav.notifications': WORK_NAV_PATH.notifications,
}

// Menü dilimi 6a: the Work pages are drawn by their routes' own gates; `work.tasks.mine` opens Görevlerim.
const ALL_GRANTED = [...Object.values(CAPABILITY), PRICE_LIST_CAPABILITY.list, ...WORK_MY_TASKS_CAPABILITIES]

// The stylesheet as written: jsdom applies no CSS, so a rule the browser depends on is read as source
// (the `src/logistics/capabilities.test.ts` precedent). Vitest runs from the web package.
const nodeProcess = (globalThis as unknown as {
  readonly process: { readonly cwd: () => string; readonly getBuiltinModule: (name: string) => unknown }
}).process
const nodeFs = nodeProcess.getBuiltinModule('node:fs') as { readFileSync(path: string, encoding: 'utf8'): string }
const shellCss = nodeFs.readFileSync(`${nodeProcess.cwd()}/src/shell/AppShell.module.css`, 'utf8')

/** The shell's dispatch, captured by a page so a test can raise a gate (a 401) while the drawer is open. */
const probe: { dispatch: ReturnType<typeof useShellDispatch> | null } = { dispatch: null }
function DispatchProbe() {
  const dispatch = useShellDispatch()
  useEffect(() => {
    probe.dispatch = dispatch
  }, [dispatch])
  return <h1>Sonda</h1>
}

afterEach(() => {
  cleanup()
  try {
    window.localStorage?.clear()
    window.sessionStorage?.clear()
  } catch {
    // The Node test host may not expose storage; the shell does not require it for these cases.
  }
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

describe('AppShell navigation reachability and active leaf', () => {
  it('keeps Sales create reachable but out of the sidebar, with the list leaf inactive', async () => {
    const navigation = await renderShell(CAPABILITY_ROUTE[CAPABILITY.salesDraftsCreate], [
      CAPABILITY.salesDraftsList,
      CAPABILITY.salesDraftsCreate,
    ])

    const list = within(navigation).getByRole('link', {
      name: CAPABILITY_NAV_LABEL[CAPABILITY.salesDraftsList],
    })
    expect(list.getAttribute('aria-current')).toBeNull()
    expect(screen.getByRole('heading', { level: 1, name: 'Yeni siparis' })).toBeTruthy()
    expect(
      within(navigation).queryAllByRole('link')
        .some((link) => link.getAttribute('href') === CAPABILITY_ROUTE[CAPABILITY.salesDraftsCreate]),
    ).toBe(false)
    expect(
      within(navigation).getAllByRole('link')
        .filter((link) => link.getAttribute('aria-current') === 'page'),
    ).toEqual([])
  })

  it('publishes unordered acceptance only under its standalone capability without requiring the order-list menu', async () => {
    const capability = CAPABILITY.purchasingUnorderedAcceptanceRecord
    const navigation = await renderShell('/', [capability])
    const link = within(navigation).getByRole('link', { name: 'Siparişsiz kabul' })
    expect(link.getAttribute('href')).toBe('/satinalma/siparissiz-kabul')
    expect(within(navigation).queryByRole('link', { name: CAPABILITY_NAV_LABEL[CAPABILITY.purchasingOrdersList] })).toBeNull()
  })

  it('does not expose unordered acceptance through an ordinary order-list capability', async () => {
    const navigation = await renderShell('/', [CAPABILITY.purchasingOrdersList])
    expect(within(navigation).queryByRole('link', { name: 'Siparişsiz kabul' })).toBeNull()
  })

  it('publishes the existing price-list owner capability as one exact, authorized menu path', async () => {
    const navigation = await renderShell(PRICE_LIST_ROUTE.list, [PRICE_LIST_CAPABILITY.list])

    const link = within(navigation).getByRole('link', { name: PRICE_LIST_TEXT.listHeading })
    expect(link.getAttribute('href')).toBe(PRICE_LIST_ROUTE.list)
    expect(link.getAttribute('aria-current')).toBe('page')
  })

  it('does not disclose the price-list menu path without its own capability', async () => {
    const navigation = await renderShell('/', [])
    expect(within(navigation).queryByRole('link', { name: PRICE_LIST_TEXT.listHeading })).toBeNull()
  })

  it('draws the home link, then every group in order with exactly its entries, on the home page', async () => {
    // Every id the shell knows plus the price list's own: only the definitions may decide what shows.
    const navigation = await renderShell('/', ALL_GRANTED)

    expect(within(navigation).getAllByRole('button').map((button) => button.textContent))
      .toEqual(NAV_GROUPS.map((group) => group.label))
    const drawn = within(navigation).getAllByRole('link')
      .map((link) => [link.textContent, link.getAttribute('href')])
    expect(drawn).toEqual([
      [NAV_HOME.label, NAV_HOME.path],
      ...NAV_GROUPS.flatMap((group) => group.entries.map((entry) => [
        labelOf(entry),
        routeOf(entry),
      ])),
    ])
    // The home link is the open page here, and it is the only one.
    expect(within(navigation).getAllByRole('link').filter((link) => link.getAttribute('aria-current') === 'page')
      .map((link) => link.textContent)).toEqual([NAV_HOME.label])
  })
})

describe('Menü dilimi 6e: work-area hubs', () => {
  it('draws Muhasebe › Maliyet düzeltmeleri for one granted correction screen, and its page lists only the granted ones', async () => {
    const granted = [CAPABILITY.accountingPurchaseCostPrepare, CAPABILITY.accountingJournalsList]
    const navigation = await renderShell('/', granted)
    const accounting = groupButton(navigation, 'Muhasebe').parentElement!.querySelector('ul')!
    expect([...accounting.children].map((item) => item.textContent)).toEqual([
      CAPABILITY_NAV_LABEL[CAPABILITY.accountingJournalsList], 'Maliyet düzeltmeleri',
    ])
    cleanup()
    await mountShell('/muhasebe/maliyet-duzeltmeleri', granted)
    const page = await screen.findByRole('region', { name: 'Maliyet düzeltmeleri' })
    expect(within(page).getByText('Muhasebe')).toBeTruthy()
    expect(within(page).getAllByRole('link').map((link) => link.getAttribute('href')))
      .toEqual([CAPABILITY_ROUTE[CAPABILITY.accountingPurchaseCostPrepare]])
    expect(within(page).getByText(NAV_TEXT.hubIntro)).toBeTruthy()
    expect(within(page).queryByText(NAV_TEXT.settingsCategoryIntro)).toBeNull()
  })
})

describe('Menü dilimi 6c: "+ Yeni" and the narrowed sidebar', () => {
  it('"+ Yeni" lists only the granted create screens, opens with the keyboard and closes on Escape', async () => {
    await mountShell('/', [CAPABILITY.salesDraftsList, CAPABILITY.salesDraftsCreate, CAPABILITY.cariPartiesCreate,
      CAPABILITY.salesCustomerReturnsCreate])
    const button = screen.getByRole('button', { name: NAV_TEXT.newMenuButton })
    expect(button.getAttribute('aria-expanded')).toBe('false')
    await userEvent.click(button)
    const menu = screen.getByRole('menu', { name: NAV_TEXT.newMenuLabel })
    const items = within(menu).getAllByRole('menuitem').map((item) => [item.textContent, item.getAttribute('href')])
    // KLN-D126: no customer return entry, even with its create capability.
    expect(items).toEqual([
      ['Yeni cari kart', CAPABILITY_ROUTE[CAPABILITY.cariPartiesCreate]],
      ['Yeni satış siparişi taslağı', CAPABILITY_ROUTE[CAPABILITY.salesDraftsCreate]],
    ])
    expect(document.activeElement).toBe(within(menu).getAllByRole('menuitem')[0])
    await userEvent.keyboard('{ArrowDown}')
    expect(document.activeElement).toBe(within(menu).getAllByRole('menuitem')[1])
    await userEvent.keyboard('{Escape}')
    expect(screen.queryByRole('menu')).toBeNull()
    expect(document.activeElement).toBe(button)
  })

  it('"+ Yeni" items are not tab stops: Tab or Shift+Tab closes the menu and focus returns to the button, never the body', async () => {
    await mountShell('/', [CAPABILITY.salesDraftsList, CAPABILITY.salesDraftsCreate, CAPABILITY.cariPartiesCreate])
    await userEvent.click(screen.getByRole('button', { name: NAV_TEXT.newMenuButton }))
    const menu = screen.getByRole('menu', { name: NAV_TEXT.newMenuLabel })
    for (const item of within(menu).getAllByRole('menuitem')) expect(item.getAttribute('tabindex')).toBe('-1')
    const button = screen.getByRole('button', { name: NAV_TEXT.newMenuButton })
    await userEvent.keyboard('{Tab}')
    expect(screen.queryByRole('menu')).toBeNull()
    expect(document.activeElement).toBe(button)
    await userEvent.click(button)
    await userEvent.keyboard('{Shift>}{Tab}{/Shift}')
    expect(screen.queryByRole('menu')).toBeNull()
    expect(document.activeElement).toBe(button)
  })

  it('draws no "+ Yeni" without a create capability', async () => {
    await mountShell('/', [CAPABILITY.salesDraftsList])
    expect(screen.queryByRole('button', { name: NAV_TEXT.newMenuButton })).toBeNull()
  })

  it('narrows the sidebar to named icons, and choosing a group widens it with that group open', async () => {
    const navigation = await renderShell('/', [CAPABILITY.salesDraftsList, CAPABILITY.cariPartiesList])
    await userEvent.click(screen.getByRole('button', { name: NAV_TEXT.collapseSidebar }))
    const widen = screen.getByRole('button', { name: NAV_TEXT.expandSidebar })
    expect(widen.getAttribute('aria-expanded')).toBe('false')
    expect(window.sessionStorage.getItem('goymen.shell.sidebar-collapsed.v1')).toBe('1')
    // In the narrow rail no group list is shown, so no group announces itself as expanded.
    for (const group of within(navigation).getAllByRole('button')) expect(group.getAttribute('aria-expanded')).toBe('false')
    // Each group button keeps its name while its label is hidden.
    await userEvent.click(within(navigation).getByRole('button', { name: 'Cari' }))
    expect(screen.getByRole('button', { name: NAV_TEXT.collapseSidebar }).getAttribute('aria-expanded')).toBe('true')
    expect(window.sessionStorage.getItem('goymen.shell.sidebar-collapsed.v1')).toBeNull()
    expect(within(navigation).getByRole('button', { name: 'Cari' }).getAttribute('aria-expanded')).toBe('true')
  })
})

describe('Menü dilimi 6a: Çalışma Merkezi', () => {
  it('draws Onaylarım for an inbox approve capability alone, with Bildirimlerim next to it', async () => {
    const navigation = await renderShell('/', ['logistics.plan-excess.work-decision'])
    // SINAN-CEVAP 7708216129 md.1: Raporlar is drawn for every signed-in actor, after the granted work areas.
    expect(within(navigation).getAllByRole('button').map((button) => button.textContent))
      .toEqual(['Çalışma Merkezi', 'Raporlar'])
    const links = within(navigation).getAllByRole('link').map((link) => [link.textContent, link.getAttribute('href')])
    expect(links).toEqual([
      [NAV_HOME.label, NAV_HOME.path],
      ['Onaylarım', WORK_NAV_PATH.approvals],
      ['Bildirimlerim', WORK_NAV_PATH.notifications],
      [REPORTS_NAV_LABEL['reports.nav.center'], REPORTING_ROUTE.center],
    ])
  })

  it('a subheading is a plain list item, never a link, button or tab stop, and is drawn only with a granted entry of its section', async () => {
    const navigation = await renderShell('/', [CAPABILITY.financeOfficialInvoicesApprove])
    const subheading = within(navigation).getByText('Modül onay listeleri')
    expect(subheading.tagName).toBe('LI')
    expect(subheading.querySelector('a, button, [tabindex]')).toBeNull()
    expect(subheading.getAttribute('tabindex')).toBeNull()
    expect(subheading.closest('a, button')).toBeNull()
    cleanup()
    // Only Onaylarım granted: the "Modül onay listeleri" section has no granted entry, so its subheading is not drawn.
    const only = await renderShell('/', ['logistics.plan-excess.work-decision'])
    expect(within(only).queryByText('Modül onay listeleri')).toBeNull()
  })

  it('draws a module approval list under Onaylarım, not in its module', async () => {
    const navigation = await renderShell('/', [CAPABILITY.financeOfficialInvoicesApprove])
    const work = within(navigation).getByRole('button', { name: 'Çalışma Merkezi' })
    expect(work).toBeTruthy()
    expect(within(navigation).queryByRole('button', { name: 'Finans & Hazine' })).toBeNull()
    expect(within(navigation).getByText('Modül onay listeleri')).toBeTruthy()
  })
})

describe('navigation groups are headings, never permissions', () => {
  it('place every sidebar capability in exactly one group, and nothing else but the price list, the Work pages and Rapor merkezi', () => {
    // Menü dilimi 6d: an Ayarlar category stands for its screens; every screen is in exactly one category.
    const placed: NavEntryId[] = NAV_GROUPS.flatMap((group) => [...placedEntries(group)])
    expect(placed.filter((entry) => entry !== PRICE_LIST_CAPABILITY.list && !isWorkNav(entry) && !isReportsNav(entry))
      .toSorted())
      .toEqual([...NAV_CAPABILITIES].toSorted())
    // SINAN-CEVAP 7708216129 md.1: the report centre is placed once, alone, in Raporlar — it is no capability.
    expect(placed.filter(isReportsNav)).toEqual(['reports.nav.center'])
    expect(NAV_GROUPS.find((group) => group.id === 'reports')?.entries).toEqual(['reports.nav.center'])
    expect((NAV_CAPABILITIES as readonly string[]).includes('reports.nav.center')).toBe(false)
    expect(NAV_GROUPS.find((group) => group.id === 'settings')?.entries)
      .toEqual(SETTINGS_CATEGORIES.map((category) => hubEntry(category.id)))
    // Menü dilimi 6a: each Work page is placed once, in Çalışma Merkezi.
    expect(placed.filter(isWorkNav).toSorted()).toEqual(Object.keys(WORK_NAV_LABEL).toSorted())
    expect(NAV_GROUPS.find((group) => group.id === 'work')?.entries.filter(isWorkNav)).toHaveLength(3)
    expect(new Set(placed).size).toBe(placed.length)
    expect(placed.filter((entry) => entry === PRICE_LIST_CAPABILITY.list)).toEqual([PRICE_LIST_CAPABILITY.list])
    // The price list sits under Satış without needing any Sales capability (#590).
    expect(NAV_GROUPS.find((group) => group.entries.includes(PRICE_LIST_CAPABILITY.list))?.label).toBe('Satış')
  })

  it('use the approved work-area order (KLN-D1), with Raporlar right before Ayarlar and no Belgeler group while nothing is published there', () => {
    // SINAN-CEVAP 7708216129 md.1: Raporlar is a drawn heading (… Muhasebe · Raporlar · Ayarlar); Belgeler stays absent.
    expect(NAV_GROUPS.map((group) => group.label)).toEqual([
      'Çalışma Merkezi', 'Satış', 'Satın Alma', 'Üretim', 'Stok & Lojistik', 'Ürün & Hizmet', 'Cari', 'Finans & Hazine', 'Muhasebe',
      'Raporlar', 'Ayarlar',
    ])
    expect(NAV_GROUPS.some((group) => group.label === 'Belgeler')).toBe(false)
    expect(NAV_HOME).toEqual({ label: 'Ana sayfa', path: '/' })
  })

  it('draw a group only around granted entries, and only those entries (plus Raporlar, drawn for every signed-in actor)', async () => {
    const navigation = await renderShell('/', [CAPABILITY.cariPartiesList, CAPABILITY.purchasingOrdersList])

    // SINAN-CEVAP 7708216129 md.1: Raporlar needs no capability; every other group still needs a granted entry.
    expect(within(navigation).getAllByRole('button').map((button) => button.textContent))
      .toEqual(['Satın Alma', 'Cari', 'Raporlar'])
    expect(within(navigation).getAllByRole('link').map((link) => link.textContent)).toEqual([
      NAV_HOME.label,
      CAPABILITY_NAV_LABEL[CAPABILITY.purchasingOrdersList],
      CAPABILITY_NAV_LABEL[CAPABILITY.cariPartiesList],
      REPORTS_NAV_LABEL['reports.nav.center'],
    ])
    // Ungranted siblings stay unnamed: the group is not a key to its other entries.
    expect(within(navigation).queryByRole('link', { name: CAPABILITY_NAV_LABEL[CAPABILITY.cariAccountsLink] })).toBeNull()
    expect(within(navigation).queryByRole('link', { name: CAPABILITY_NAV_LABEL[CAPABILITY.purchasingRequestsList] }))
      .toBeNull()
  })

  it('lists Açık kalemler under Finans & Hazine for the open-item list capability, and never for the detail alone', async () => {
    const navigation = await renderShell('/', [CAPABILITY.financeOpenItemsList, CAPABILITY.financeOpenItemsDetail])

    expect(within(navigation).getAllByRole('button').map((button) => button.textContent))
      .toEqual(['Finans & Hazine', 'Raporlar'])
    const link = within(navigation).getByRole('link', { name: 'Açık kalemler' })
    expect(link.getAttribute('href')).toBe(CAPABILITY_ROUTE[CAPABILITY.financeOpenItemsList])
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.financeOpenItemsDetail]).toBe('')
    const finance = NAV_GROUPS.find((group) => group.id === 'finance')
    expect(finance?.entries).toContain(CAPABILITY.financeOpenItemsList)
    expect(finance?.entries).not.toContain(CAPABILITY.financeOpenItemsDetail)
  })

  it('draws only the home link and Raporlar › Rapor merkezi when nothing is granted (SINAN-CEVAP 7708216129 md.1)', async () => {
    const navigation = await renderShell('/', [])

    // Every capability-gated group stays hidden; Raporlar is the one group drawn for every signed-in actor.
    expect(within(navigation).getAllByRole('button').map((button) => button.textContent)).toEqual(['Raporlar'])
    expect(within(navigation).getAllByRole('link').map((link) => [link.textContent, link.getAttribute('href')]))
      .toEqual([[NAV_HOME.label, NAV_HOME.path], [REPORTS_NAV_LABEL['reports.nav.center'], REPORTING_ROUTE.center]])
    expect(within(navigation).queryByRole('link', { name: PRICE_LIST_TEXT.listHeading })).toBeNull()
    // A drawn group means the sidebar is not empty, so its "no module" line is not shown; the report centre itself says
    // when this company offers no report to the actor.
    expect(within(navigation).queryByText(/henüz uygulanmış modül yok/i)).toBeNull()
  })

  it('draws no Raporlar entry while the capability snapshot is unresolved or unbound (fail-closed)', () => {
    // SINAN-CEVAP 7708216129 md.1 covers signed-in actors with a readable snapshot; a fail-closed shell draws no group.
    // (A snapshot that cannot be read at all mounts no shell: AppShell.test.tsx P1-2.)
    const company = 'aaaaaaaa-0000-0000-0000-0000000000f1'
    const bound = (generation: string | null): ShellState =>
      ({ ...initialShellState, phase: 'idle', activeContext: fixtureContext(company, generation, ALL_GRANTED) })
    expect(drawnGroups(bound(null))).toEqual([])
    expect(drawnGroups(initialShellState)).toEqual([])
    expect(drawnGroups({ ...bound('sentetik-gen'), phase: 'switching' })).toEqual([])
    // The same actor, once the snapshot is bound, gets Raporlar: the fail-closed answer is the snapshot's, not the actor's.
    expect(drawnGroups(bound('sentetik-gen')).map((group) => group.id)).toContain('reports')
  })

  it('gives the price list its own Satış group when no Sales capability is held', async () => {
    const navigation = await renderShell(PRICE_LIST_ROUTE.list, [PRICE_LIST_CAPABILITY.list])

    const sales = groupButton(navigation, 'Satış')
    expect(sales.getAttribute('aria-expanded')).toBe('true')
    expect(within(navigation).getAllByRole('link').map((link) => link.textContent))
      .toEqual([NAV_HOME.label, PRICE_LIST_TEXT.listHeading])
  })
})

describe('desktop groups open and close (UX v1.2)', () => {
  const GRANTS = [CAPABILITY.salesDraftsList, CAPABILITY.cariPartiesList, CAPABILITY.cariAccountsLink]

  it('opens only the open page’s group, marks it, and keeps exactly one active leaf', async () => {
    const navigation = await renderShell(CAPABILITY_ROUTE[CAPABILITY.salesDraftsList], GRANTS)

    const sales = within(navigation).getByRole('button', { name: `Satış${ACTIVE_HINT}` })
    expect(sales.getAttribute('aria-expanded')).toBe('true')
    expect(groupButton(navigation, 'Cari').getAttribute('aria-expanded')).toBe('false')
    // A closed group's entries are out of the tree, not merely out of sight.
    expect(within(navigation).queryByRole('link', { name: CAPABILITY_NAV_LABEL[CAPABILITY.cariPartiesList] })).toBeNull()
    expect(within(navigation).getAllByRole('link').filter((link) => link.getAttribute('aria-current') === 'page')
      .map((link) => link.textContent)).toEqual([CAPABILITY_NAV_LABEL[CAPABILITY.salesDraftsList]])
    // The header is a heading, not a link: it never carries aria-current.
    expect(sales.getAttribute('aria-current')).toBeNull()
  })

  it('opens the group of a page below an entry, with no active leaf there (#590)', async () => {
    const navigation = await renderShell(CAPABILITY_ROUTE[CAPABILITY.salesDraftsCreate], [
      ...GRANTS,
      CAPABILITY.salesDraftsCreate,
    ])

    expect(within(navigation).getByRole('button', { name: `Satış${ACTIVE_HINT}` }).getAttribute('aria-expanded'))
      .toBe('true')
    expect(within(navigation).queryAllByRole('link').filter((link) => link.getAttribute('aria-current') === 'page'))
      .toEqual([])
  })

  it('opens the group of a record page below its list entry', async () => {
    const navigation = await renderShell('/cari/7b1c0f2e-0000-4a00-8000-000000000003', GRANTS)

    expect(within(navigation).getByRole('button', { name: `Cari${ACTIVE_HINT}` }).getAttribute('aria-expanded'))
      .toBe('true')
    expect(groupButton(navigation, 'Satış').getAttribute('aria-expanded')).toBe('false')
  })

  it('opens a work area by its first path segment only when exactly one group owns it', async () => {
    // `/uretim/planlar` lies under no entry; only Üretim has an entry under `/uretim`.
    const manufacturing = await renderShell('/uretim/planlar', [...GRANTS, CAPABILITY.manufacturingOrdersList])
    expect(within(manufacturing).getByRole('button', { name: `Üretim${ACTIVE_HINT}` }).getAttribute('aria-expanded'))
      .toBe('true')
    expect(groupButton(manufacturing, 'Satış').getAttribute('aria-expanded')).toBe('false')
    cleanup()

    // KLN-D1: every `/lojistik/…` entry is now in Stok & Lojistik (the purchase operations list moved there from
    // Satın Alma), so the first segment has exactly one owner and that group opens. Before, the segment was shared
    // and no work area was claimed; the rule is unchanged, only the placement.
    const logistics = await renderShell('/lojistik/bilinmeyen', [
      CAPABILITY.logisticsOperationsPurchase,
      CAPABILITY.logisticsOperationsSales,
    ])
    expect(within(logistics).queryAllByRole('button', { name: new RegExp(ACTIVE_HINT) }).map((button) => button.textContent))
      .toEqual(['Stok & Lojistik'])
  })

  it('opening another group closes the open one, and a header click closes its own group', async () => {
    const user = userEvent.setup()
    const navigation = await renderShell(CAPABILITY_ROUTE[CAPABILITY.salesDraftsList], GRANTS)

    await user.click(groupButton(navigation, 'Cari'))
    expect(groupButton(navigation, 'Cari').getAttribute('aria-expanded')).toBe('true')
    expect(groupButton(navigation, 'Satış').getAttribute('aria-expanded')).toBe('false')
    expect(within(navigation).getByRole('link', { name: CAPABILITY_NAV_LABEL[CAPABILITY.cariAccountsLink] })).toBeTruthy()
    expect(within(navigation).queryByRole('link', { name: CAPABILITY_NAV_LABEL[CAPABILITY.salesDraftsList] })).toBeNull()

    await user.click(groupButton(navigation, 'Cari'))
    expect(groupButton(navigation, 'Cari').getAttribute('aria-expanded')).toBe('false')
    expect(within(navigation).queryByRole('link', { name: CAPABILITY_NAV_LABEL[CAPABILITY.cariPartiesList] })).toBeNull()
  })

  it('forgets a header choice when the page changes, so Back finds its own group open again', async () => {
    const user = userEvent.setup()
    const router = await mountShell(CAPABILITY_ROUTE[CAPABILITY.salesDraftsList], GRANTS)
    const navigation = screen.getByRole('navigation', { name: NAV_NAME })

    await user.click(groupButton(navigation, 'Cari'))
    await user.click(within(navigation).getByRole('link', { name: CAPABILITY_NAV_LABEL[CAPABILITY.cariPartiesList] }))
    expect(router.state.location.pathname).toBe(CAPABILITY_ROUTE[CAPABILITY.cariPartiesList])
    await act(() => router.navigate(-1))

    expect(router.state.location.pathname).toBe(CAPABILITY_ROUTE[CAPABILITY.salesDraftsList])
    expect(within(navigation).getByRole('button', { name: `Satış${ACTIVE_HINT}` }).getAttribute('aria-expanded'))
      .toBe('true')
    expect(groupButton(navigation, 'Cari').getAttribute('aria-expanded')).toBe('false')
    expect(within(navigation).getByRole('link', { name: CAPABILITY_NAV_LABEL[CAPABILITY.salesDraftsList] })
      .getAttribute('aria-current')).toBe('page')
  })

  it('keeps every group open on the home page, where no work area is open', async () => {
    const navigation = await renderShell('/', GRANTS)

    // Satış, Cari and Raporlar (drawn for every signed-in actor, SINAN-CEVAP 7708216129 md.1).
    expect(within(navigation).getAllByRole('button').map((button) => button.textContent))
      .toEqual(['Satış', 'Cari', 'Raporlar'])
    expect(within(navigation).getAllByRole('button').map((button) => button.getAttribute('aria-expanded')))
      .toEqual(['true', 'true', 'true'])
    // No group claims the home page.
    expect(within(navigation).queryAllByRole('button', { name: new RegExp(ACTIVE_HINT) })).toEqual([])
  })

  it('closing one open header on the home page leaves the other groups open', async () => {
    const user = userEvent.setup()
    const navigation = await renderShell('/', GRANTS)

    await user.click(groupButton(navigation, 'Satış'))
    expect(groupButton(navigation, 'Satış').getAttribute('aria-expanded')).toBe('false')
    expect(groupButton(navigation, 'Cari').getAttribute('aria-expanded')).toBe('true')
  })

  it('is no keyboard trap on a desktop: Tab leaves the sidebar after its last control', async () => {
    const user = userEvent.setup()
    const navigation = await renderShell(CAPABILITY_ROUTE[CAPABILITY.salesDraftsList], GRANTS)

    // Raporlar (drawn for every signed-in actor, SINAN-CEVAP 7708216129 md.1) is the last header, closed on a Satış page.
    const last = groupButton(navigation, 'Raporlar')
    expect(last.getAttribute('aria-expanded')).toBe('false')
    last.focus()
    await user.tab()
    expect(navigation.contains(document.activeElement)).toBe(false)
    expect(document.activeElement).toBe(screen.getByRole('combobox', { name: 'Şirket' }))
  })

  it('hands focus to "Menü" when a narrowing window hides the sidebar it was in', async () => {
    const viewport = stubViewport(false)
    const navigation = await renderShell(CAPABILITY_ROUTE[CAPABILITY.salesDraftsList], GRANTS)
    within(navigation).getByRole('link', { name: CAPABILITY_NAV_LABEL[CAPABILITY.salesDraftsList] }).focus()

    viewport.resize(true)

    expect(screen.queryByRole('navigation', { name: NAV_NAME })).toBeNull()
    expect(document.activeElement).toBe(screen.getByRole('button', { name: NAV_TEXT.menuButton }))
  })

  it('pins the rule that lets `hidden` hide the sidebar and closed groups in a browser', () => {
    // jsdom applies no CSS, so the tests above prove only the accessibility tree. In a browser the
    // sidebar's own `display: flex` beats the user agent's `[hidden]` rule unless this rule exists.
    expect(shellCss).toMatch(/\.sidebar\[hidden\],\s*\.groupList\[hidden\]\s*\{\s*display:\s*none;/)
  })

  it('names each header’s list and is the only navigation landmark on a desktop', async () => {
    const navigation = await renderShell('/', GRANTS)

    for (const button of within(navigation).getAllByRole('button')) {
      const list = document.getElementById(button.getAttribute('aria-controls') ?? '')
      expect(list?.tagName).toBe('UL')
      expect(navigation.contains(list)).toBe(true)
    }
    expect(screen.getAllByRole('navigation')).toEqual([navigation])
    expect(screen.queryByRole('button', { name: NAV_TEXT.menuButton })).toBeNull()
    expect(screen.queryByRole('dialog')).toBeNull()
  })
})

describe('phone menu drawer (UX v1.2)', () => {
  const GRANTS = [CAPABILITY.salesDraftsList, CAPABILITY.cariPartiesList, PRICE_LIST_CAPABILITY.list]

  async function renderPhone(path: string, granted: readonly string[] = GRANTS) {
    const viewport = stubViewport(true)
    const router = await mountShell(path, granted)
    return { router, viewport, menu: screen.getByRole('button', { name: NAV_TEXT.menuButton }) }
  }

  const drawer = () => screen.getByRole('dialog', { name: NAV_TEXT.drawer })
  const shellBody = () => screen.getByRole('main').parentElement as HTMLElement

  it('keeps the closed menu out of the accessibility tree: no navigation landmark, no entries', async () => {
    const { menu } = await renderPhone(CAPABILITY_ROUTE[CAPABILITY.salesDraftsList])

    expect(screen.queryByRole('navigation', { name: NAV_NAME })).toBeNull()
    expect(screen.queryByRole('link', { name: CAPABILITY_NAV_LABEL[CAPABILITY.salesDraftsList] })).toBeNull()
    expect(menu.getAttribute('aria-expanded')).toBe('false')
    expect(menu.getAttribute('aria-controls')).toBe('shell-sidebar')
    expect(screen.getByRole('heading', { level: 1, name: 'Siparis listesi' })).toBeTruthy()
    expect(shellBody().hasAttribute('inert')).toBe(false)
  })

  it('opens as a modal dialog holding the one navigation, focused on the open page, with the page inert', async () => {
    const user = userEvent.setup()
    const { menu } = await renderPhone(CAPABILITY_ROUTE[CAPABILITY.salesDraftsList])

    await user.click(menu)

    const dialog = drawer()
    expect(dialog.getAttribute('aria-modal')).toBe('true')
    expect(menu.getAttribute('aria-expanded')).toBe('true')
    const navigation = within(dialog).getByRole('navigation', { name: NAV_NAME })
    expect(screen.getAllByRole('navigation')).toEqual([navigation])
    const current = within(navigation).getByRole('link', { name: CAPABILITY_NAV_LABEL[CAPABILITY.salesDraftsList] })
    await waitFor(() => expect(document.activeElement).toBe(current))
    expect(shellBody().hasAttribute('inert')).toBe(true)
    expect(screen.getByRole('link', { name: 'Ana içeriğe geç', hidden: true }).hasAttribute('inert')).toBe(true)
    // UX v1.2: on a phone the signed-in name is at the foot of the drawer, not in the toolbar.
    expect(within(dialog).getByText('Kullanici A')).toBeTruthy()
  })

  it('focuses its close button when the open page has no entry of its own', async () => {
    const user = userEvent.setup()
    const { menu } = await renderPhone(CAPABILITY_ROUTE[CAPABILITY.salesDraftsCreate], [
      ...GRANTS,
      CAPABILITY.salesDraftsCreate,
    ])

    await user.click(menu)
    await waitFor(() =>
      expect(document.activeElement).toBe(within(drawer()).getByRole('button', { name: NAV_TEXT.closeDrawer })))
  })

  it('closes on Escape and on its close button, returning focus to "Menü" each time', async () => {
    const user = userEvent.setup()
    const { menu } = await renderPhone(CAPABILITY_ROUTE[CAPABILITY.salesDraftsList])

    await user.click(menu)
    await waitFor(() => expect(drawer().contains(document.activeElement)).toBe(true))
    await user.keyboard('{Escape}')
    expect(screen.queryByRole('dialog')).toBeNull()
    await waitFor(() => expect(document.activeElement).toBe(menu))
    expect(menu.getAttribute('aria-expanded')).toBe('false')
    expect(shellBody().hasAttribute('inert')).toBe(false)

    await user.click(menu)
    await user.click(within(drawer()).getByRole('button', { name: NAV_TEXT.closeDrawer }))
    expect(screen.queryByRole('dialog')).toBeNull()
    await waitFor(() => expect(document.activeElement).toBe(menu))
  })

  it('closes when the backdrop is clicked', async () => {
    const user = userEvent.setup()
    const { menu } = await renderPhone(CAPABILITY_ROUTE[CAPABILITY.salesDraftsList])

    await user.click(menu)
    const backdrop = drawer().nextElementSibling as HTMLElement
    expect(backdrop.getAttribute('aria-hidden')).toBe('true')
    await user.click(backdrop)
    expect(screen.queryByRole('dialog')).toBeNull()
    await waitFor(() => expect(document.activeElement).toBe(menu))
  })

  it('keeps Tab and Shift+Tab inside the drawer', async () => {
    const user = userEvent.setup()
    const { menu } = await renderPhone(CAPABILITY_ROUTE[CAPABILITY.salesDraftsList])

    await user.click(menu)
    const dialog = drawer()
    const close = within(dialog).getByRole('button', { name: NAV_TEXT.closeDrawer })
    // In document order: the close button first, the last group header last (Raporlar, closed here; it is drawn for
    // every signed-in actor, SINAN-CEVAP 7708216129 md.1).
    const reachable = [...within(dialog).getAllByRole('button'), ...within(dialog).getAllByRole('link')]
      .toSorted((a, b) => (a.compareDocumentPosition(b) & Node.DOCUMENT_POSITION_FOLLOWING ? -1 : 1))
    expect(reachable[0]).toBe(close)
    const last = reachable[reachable.length - 1]
    expect(last).toBe(groupButton(dialog, 'Raporlar'))
    expect(last.getAttribute('aria-expanded')).toBe('false')

    last.focus()
    await user.tab()
    expect(document.activeElement).toBe(close)
    await user.tab({ shift: true })
    expect(document.activeElement).toBe(last)
  })

  it('closes after an entry is chosen and moves focus to the new page’s content', async () => {
    const user = userEvent.setup()
    const { router, menu } = await renderPhone(CAPABILITY_ROUTE[CAPABILITY.salesDraftsList])

    await user.click(menu)
    await user.click(within(drawer()).getByRole('link', { name: PRICE_LIST_TEXT.listHeading }))

    expect(router.state.location.pathname).toBe(PRICE_LIST_ROUTE.list)
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(screen.getByRole('heading', { level: 1, name: PRICE_LIST_TEXT.listHeading })).toBeTruthy()
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('main')))
    expect(shellBody().hasAttribute('inert')).toBe(false)
  })

  it('is no keyboard trap while closed: Tab moves on from "Menü" into the page', async () => {
    const user = userEvent.setup()
    const { menu } = await renderPhone(CAPABILITY_ROUTE[CAPABILITY.salesDraftsList])

    menu.focus()
    await user.tab()
    expect(document.activeElement).toBe(screen.getByRole('combobox', { name: 'Şirket' }))
  })

  it('locks the page’s scroll only while open, keeping its scrollbar gutter', async () => {
    const user = userEvent.setup()
    const { menu } = await renderPhone(CAPABILITY_ROUTE[CAPABILITY.salesDraftsList])

    await user.click(menu)
    expect(document.documentElement.style.overflow).toBe('hidden')
    expect(document.documentElement.style.scrollbarGutter).toBe('stable')
    await user.keyboard('{Escape}')
    expect(document.documentElement.style.overflow).toBe('')
    expect(document.documentElement.style.scrollbarGutter).toBe('')
  })

  it('closes when the page changes underneath it (Back, a redirect)', async () => {
    const user = userEvent.setup()
    const { router, menu } = await renderPhone(CAPABILITY_ROUTE[CAPABILITY.salesDraftsList])

    await user.click(menu)
    await act(() => router.navigate(PRICE_LIST_ROUTE.list))

    expect(screen.queryByRole('dialog')).toBeNull()
    expect(shellBody().hasAttribute('inert')).toBe(false)
    expect(document.documentElement.style.overflow).toBe('')
  })

  it('closes, and releases the page, when a gate (a 401) replaces the shell', async () => {
    const user = userEvent.setup()
    const { menu } = await renderPhone('/sonda')

    await user.click(menu)
    expect(document.documentElement.style.overflow).toBe('hidden')
    act(() => probe.dispatch?.({ type: 'SESSION_INVALIDATED' }))

    expect(screen.queryByRole('dialog')).toBeNull()
    expect(screen.queryByRole('navigation', { name: NAV_NAME })).toBeNull()
    expect(document.documentElement.style.overflow).toBe('')
  })

  it('reopens on the open page’s entry even after another group was opened in it', async () => {
    const user = userEvent.setup()
    const { menu } = await renderPhone(CAPABILITY_ROUTE[CAPABILITY.salesDraftsList])

    await user.click(menu)
    await user.click(groupButton(drawer(), 'Cari'))
    expect(within(drawer()).queryByRole('link', { name: CAPABILITY_NAV_LABEL[CAPABILITY.salesDraftsList] })).toBeNull()
    await user.click(within(drawer()).getByRole('button', { name: NAV_TEXT.closeDrawer }))
    await waitFor(() => expect(document.activeElement).toBe(menu))

    await user.click(menu)
    const current = within(drawer()).getByRole('link', { name: CAPABILITY_NAV_LABEL[CAPABILITY.salesDraftsList] })
    await waitFor(() => expect(document.activeElement).toBe(current))
    await user.keyboard('{Escape}')
    expect(screen.queryByRole('dialog')).toBeNull()
  })

  it('answers Escape and Tab even when focus has fallen out of the drawer', async () => {
    const user = userEvent.setup()
    const { menu } = await renderPhone(CAPABILITY_ROUTE[CAPABILITY.salesDraftsList])

    await user.click(menu)
    const close = within(drawer()).getByRole('button', { name: NAV_TEXT.closeDrawer })
    ;(document.activeElement as HTMLElement).blur()
    expect(document.activeElement).toBe(document.body)
    await user.tab()
    expect(document.activeElement).toBe(close)

    ;(document.activeElement as HTMLElement).blur()
    await user.keyboard('{Escape}')
    expect(screen.queryByRole('dialog')).toBeNull()
    await waitFor(() => expect(document.activeElement).toBe(menu))
  })

  it('becomes the sidebar again when the window widens, without dropping focus', async () => {
    const user = userEvent.setup()
    const { viewport, menu } = await renderPhone(CAPABILITY_ROUTE[CAPABILITY.salesDraftsCreate], [
      ...GRANTS,
      CAPABILITY.salesDraftsCreate,
    ])

    await user.click(menu)
    await waitFor(() =>
      expect(document.activeElement).toBe(within(drawer()).getByRole('button', { name: NAV_TEXT.closeDrawer })))
    viewport.resize(false)

    expect(screen.queryByRole('dialog')).toBeNull()
    expect(screen.getByRole('navigation', { name: NAV_NAME })).toBeTruthy()
    expect(screen.queryByRole('button', { name: NAV_TEXT.menuButton })).toBeNull()
    // The create page has no entry of its own, so focus goes to its content rather than to nowhere.
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('main')))
    expect(shellBody().hasAttribute('inert')).toBe(false)
    expect(document.documentElement.style.overflow).toBe('')
  })

  it('keeps focus on the open page’s entry when the window widens with focus there', async () => {
    const user = userEvent.setup()
    const { viewport, menu } = await renderPhone(CAPABILITY_ROUTE[CAPABILITY.salesDraftsList])

    await user.click(menu)
    const current = within(drawer()).getByRole('link', { name: CAPABILITY_NAV_LABEL[CAPABILITY.salesDraftsList] })
    await waitFor(() => expect(document.activeElement).toBe(current))
    viewport.resize(false)

    expect(screen.queryByRole('dialog')).toBeNull()
    expect(document.activeElement).toBe(current)
  })

  it('shows only granted entries and groups in the drawer, as on a desktop', async () => {
    const user = userEvent.setup()
    const { menu } = await renderPhone('/', [CAPABILITY.cariPartiesList])

    await user.click(menu)
    const navigation = within(drawer()).getByRole('navigation', { name: NAV_NAME })
    // SINAN-CEVAP 7708216129 md.1: Raporlar is drawn for every signed-in actor, in the drawer as on a desktop.
    expect(within(navigation).getAllByRole('button').map((button) => button.textContent)).toEqual(['Cari', 'Raporlar'])
    expect(within(navigation).getAllByRole('link').map((link) => link.textContent))
      .toEqual([NAV_HOME.label, CAPABILITY_NAV_LABEL[CAPABILITY.cariPartiesList], REPORTS_NAV_LABEL['reports.nav.center']])
    expect(within(navigation).queryByRole('link', { name: PRICE_LIST_TEXT.listHeading })).toBeNull()
  })
})

/**
 * NAV-OPENING-01 (coordinator allocation 2026-10-10): the opening stock count is first set-up and data transfer, not
 * daily stock work, so its one sidebar entry moved from Ürün ve stok to Ayarlar as "Açılış stokları". The route
 * (`/stok/acilis` and its children), its capability and every screen stay as they were.
 */
describe('NAV-OPENING-01: Açılış stokları under Ayarlar', () => {
  const OPENING = CAPABILITY.inventoryOpeningStockRecord
  const OPENING_PATH = CAPABILITY_ROUTE[OPENING]
  const OPENING_LABEL = 'Açılış stokları'
  const SETUP_LABEL = 'İlk kurulum ve veri aktarımı'
  const SETUP_PATH = settingsCategoryPath('setup')

  it('has exactly one placement, in Ayarlar › İlk kurulum ve veri aktarımı (the last category); none in Stok & Lojistik or Ürün & Hizmet', () => {
    expect(OPENING_PATH).toBe('/stok/acilis')
    expect(CAPABILITY_NAV_LABEL[OPENING]).toBe(OPENING_LABEL)
    expect(NAV_CAPABILITIES.filter((entry) => entry === OPENING)).toHaveLength(1)
    const owners = NAV_GROUPS.filter((group) => placedEntries(group).includes(OPENING))
    expect(owners.map((group) => group.label)).toEqual(['Ayarlar'])
    // P2-b/P2-c (YOL-D51) and menü dilimi 6b: the opening batch approvals, the Cari opening file and its approvals and
    // the Finance opening balances share the set-up category; menü dilimi 6d: it is Ayarlar's last category.
    const setup = SETTINGS_CATEGORIES.filter((category) => category.entries.some((entry) => entry === OPENING))
    expect(setup.map((category) => category.id)).toEqual(['setup'])
    expect(SETTINGS_CATEGORIES.at(-1)?.id).toBe('setup')
    expect(setup[0].entries).toEqual([OPENING, CAPABILITY.inventoryOpeningBatchApprove, CAPABILITY.inventoryOpeningCostFilePreview,
      CAPABILITY.cariOpeningBatchesPrepare, CAPABILITY.cariOpeningBatchesApprove, CAPABILITY.financeOpeningBalancesList])
    expect(NAV_GROUPS.find((group) => group.id === 'product')?.entries)
      .toEqual([CAPABILITY.productItemsList, CAPABILITY.productPaintMemberships])
    expect(NAV_GROUPS.find((group) => group.id === 'stock-logistics')?.entries)
      .toContain(CAPABILITY.inventoryStockPositionsList)
    expect(NAV_GROUPS.find((group) => group.id === 'stock-logistics')?.entries).not.toContain(OPENING)
  })
  it('draws Ayarlar with only the set-up category for an actor holding just the opening-stock capability (no admin gate)', async () => {
    const navigation = await renderShell('/', [OPENING])

    // Raporlar is drawn for every signed-in actor (SINAN-CEVAP 7708216129 md.1); it sits right before Ayarlar.
    expect(within(navigation).getAllByRole('button').map((button) => button.textContent)).toEqual(['Raporlar', 'Ayarlar'])
    expect(within(navigation).getAllByRole('link').map((link) => [link.textContent, link.getAttribute('href')]))
      .toEqual([[NAV_HOME.label, NAV_HOME.path], [REPORTS_NAV_LABEL['reports.nav.center'], REPORTING_ROUTE.center],
        [SETUP_LABEL, SETUP_PATH]])
    expect(within(navigation).queryByRole('button', { name: /^Stok & Lojistik/ })).toBeNull()
  })

  it('lists on the set-up category page exactly the granted set-up screens, each linking to its own route', async () => {
    await mountShell(SETUP_PATH, [OPENING, CAPABILITY.cariOpeningBatchesPrepare])
    const page = await screen.findByRole('region', { name: SETUP_LABEL })
    expect(within(page).getByText(NAV_TEXT.settingsCategoryIntro)).toBeTruthy()
    expect(within(page).queryByText(NAV_TEXT.hubIntro)).toBeNull()
    expect(within(page).getAllByRole('link').map((link) => [link.textContent, link.getAttribute('href')])).toEqual([
      [OPENING_LABEL, OPENING_PATH],
      [CAPABILITY_NAV_LABEL[CAPABILITY.cariOpeningBatchesPrepare], CAPABILITY_ROUTE[CAPABILITY.cariOpeningBatchesPrepare]],
    ])
  })

  it('shows the neutral not-found block on a category page whose screens are all ungranted', async () => {
    await mountShell(SETUP_PATH, [CAPABILITY.organizationSitesList])
    expect(await screen.findByText('Bulunamadı — sayfa')).toBeTruthy()
    expect(screen.queryByRole('region', { name: SETUP_LABEL })).toBeNull()
  })
  it('is absent without its capability, even with every other Ayarlar, Stok & Lojistik and Ürün & Hizmet entry', async () => {
    const navigation = await renderShell('/', [
      CAPABILITY.organizationSitesList, CAPABILITY.organizationWorkCentersList, CAPABILITY.identityAssignmentsList,
      CAPABILITY.productItemsList, CAPABILITY.inventoryStockPositionsList,
    ])

    expect(within(navigation).queryByRole('link', { name: OPENING_LABEL })).toBeNull()
    expect(within(navigation).queryByRole('link', { name: SETUP_LABEL })).toBeNull()
    expect(within(navigation).queryByRole('link', { name: 'Stok Açılışı' })).toBeNull()
    expect(within(navigation).getAllByRole('button').map((button) => button.textContent))
      .toEqual(['Stok & Lojistik', 'Ürün & Hizmet', 'Raporlar', 'Ayarlar'])
  })
  it('opens Ayarlar on /stok/acilis and every child, with no leaf claiming to be that page', async () => {
    const granted = [OPENING, CAPABILITY.inventoryStockPositionsList, CAPABILITY.organizationSitesList]
    // Menü dilimi 6d: the opening pages belong to Ayarlar through the set-up category; the category link is the
    // current page only on the category page itself (#590: a parent link never claims a child page).
    for (const page of [OPENING_PATH, '/stok/acilis/yeni', '/stok/acilis/COUNT-1']) {
      const below = await renderShell(page, granted)
      expect(within(below).getByRole('button', { name: `Ayarlar${ACTIVE_HINT}` }).getAttribute('aria-expanded')).toBe('true')
      expect(groupButton(below, 'Stok & Lojistik').getAttribute('aria-expanded')).toBe('false')
      expect(within(below).getAllByRole('link').filter((link) => link.getAttribute('aria-current') === 'page')).toEqual([])
      cleanup()
    }
    const category = await renderShell(SETUP_PATH, granted)
    expect(within(category).getAllByRole('link').filter((link) => link.getAttribute('aria-current') === 'page')
      .map((link) => [link.textContent, link.getAttribute('href')])).toEqual([[SETUP_LABEL, SETUP_PATH]])
    cleanup()

    // The stock positions keep their own group and active leaf.
    const positions = await renderShell(CAPABILITY_ROUTE[CAPABILITY.inventoryStockPositionsList], granted)
    expect(within(positions).getByRole('button', { name: `Stok & Lojistik${ACTIVE_HINT}` }).getAttribute('aria-expanded')).toBe('true')
    expect(groupButton(positions, 'Ayarlar').getAttribute('aria-expanded')).toBe('false')
  })
  const SUBHEADING = SETUP_LABEL
  const POSITIONS = CAPABILITY.inventoryStockPositionsList
  const activeGroups = (scope: HTMLElement) =>
    within(scope).queryAllByRole('button', { name: new RegExp(ACTIVE_HINT) }).map((button) => button.textContent)
  /** Stock pages under no sidebar entry: a label card, its sub-page, the company movement timeline, the shortage warning. */
  const STOCK_DETAIL_PAGES = ['/stok/etiket/LBL-1', '/stok/etiket/LBL-1/hareketler', '/stok/hareketler', '/stok/eksik-uyarilari']

  it('gives every non-opening stock page to Stok & Lojistik through the authorised stock entry, for both-capability and positions-only actors', async () => {
    for (const granted of [[OPENING, POSITIONS], [POSITIONS], [OPENING, POSITIONS, CAPABILITY.organizationSitesList]]) {
      for (const page of STOCK_DETAIL_PAGES) {
        const navigation = await renderShell(page, granted)
        expect(activeGroups(navigation), `${page} with ${granted.join(',')}`).toEqual(['Stok & Lojistik'])
        expect(groupButton(navigation, 'Stok & Lojistik').getAttribute('aria-expanded')).toBe('true')
        // The page is nobody's own leaf, and opening stock is not one of the daily stock leaves.
        expect(within(navigation).getAllByRole('link').filter((link) => link.getAttribute('aria-current') === 'page')).toEqual([])
        cleanup()
      }
    }
  })

  it('claims no work area for those pages when the stock entry is not granted: a heading is never the owner', async () => {
    // Opening-only: Ayarlar is drawn and its entry lives under `/stok`, but it does not own the other stock pages.
    for (const page of STOCK_DETAIL_PAGES) {
      const openingOnly = await renderShell(page, [OPENING, CAPABILITY.productItemsList])
      expect(activeGroups(openingOnly), page).toEqual([])
      // Raporlar is drawn for every signed-in actor (SINAN-CEVAP 7708216129 md.1) and claims no stock page either.
      expect(within(openingOnly).getAllByRole('button').map((button) => button.textContent))
        .toEqual(['Ürün & Hizmet', 'Raporlar', 'Ayarlar'])
      cleanup()
    }
    // No stock capability at all: nothing stock-related is drawn or claimed.
    const unauthorised = await renderShell('/stok/etiket/LBL-1', [CAPABILITY.cariPartiesList])
    expect(activeGroups(unauthorised)).toEqual([])
    expect(within(unauthorised).getAllByRole('button').map((button) => button.textContent)).toEqual(['Cari', 'Raporlar'])
    expect(within(unauthorised).queryByText(SUBHEADING)).toBeNull()
  })

  it('keeps /stok/acilis and every child with Ayarlar for each profile that holds the opening entry', async () => {
    for (const granted of [[OPENING], [OPENING, POSITIONS]]) {
      for (const page of [OPENING_PATH, '/stok/acilis/yeni', '/stok/acilis/COUNT-1']) {
        const navigation = await renderShell(page, granted)
        expect(activeGroups(navigation), `${page} with ${granted.join(',')}`).toEqual(['Ayarlar'])
        cleanup()
      }
    }
  })

  it('draws Ayarlar as categories only: each category once, only with a granted screen, and no screen link', async () => {
    const listOf = (scope: HTMLElement) =>
      [...groupButton(scope, 'Ayarlar').parentElement!.querySelector('ul')!.children].map((item) => item.textContent)
    const navigation = await renderShell('/', [OPENING, CAPABILITY.organizationSitesList, CAPABILITY.organizationWorkCentersList,
      CAPABILITY.settingsTaxMaster, CAPABILITY.identityAuditList, POSITIONS])
    expect(listOf(navigation)).toEqual(['Şirket ve organizasyon', 'Vergi', 'Sistem yönetimi', SETUP_LABEL])
    expect(within(navigation).queryByRole('link', { name: OPENING_LABEL })).toBeNull()
    expect(within(navigation).queryByRole('link', { name: 'Denetim kaydı' })).toBeNull()
    // It is not drawn in Stok & Lojistik, whose daily leaves do not include opening stock.
    const stock = groupButton(navigation, 'Stok & Lojistik').parentElement!.querySelector('ul')!
    expect([...stock.children].map((item) => item.textContent)).toEqual([CAPABILITY_NAV_LABEL[POSITIONS]])
  })
  it('keeps every category page path distinct and static', () => {
    const paths = SETTINGS_CATEGORIES.map((category) => category.path)
    expect(new Set(paths).size).toBe(SETTINGS_CATEGORIES.length)
    for (const path of paths) expect(path).toMatch(/^\/ayarlar\/kategori\/[a-z-]+$/)
    expect(SETTINGS_CATEGORIES).toHaveLength(10)
  })
  it('keeps the keyboard order: Tab goes from the previous Ayarlar category straight to the set-up category', async () => {
    const user = userEvent.setup()
    const navigation = await renderShell(OPENING_PATH, [OPENING, CAPABILITY.organizationSitesList])
    within(navigation).getByRole('link', { name: 'Şirket ve organizasyon' }).focus()
    await user.tab()
    expect(document.activeElement).toBe(within(navigation).getByRole('link', { name: SETUP_LABEL }))
  })
  it('shows the same categories in the phone drawer', async () => {
    stubViewport(true)
    await mountShell('/', [OPENING, POSITIONS])
    const user = userEvent.setup()
    await user.click(screen.getByRole('button', { name: NAV_TEXT.menuButton }))
    const drawerNav = within(screen.getByRole('dialog', { name: NAV_TEXT.drawer })).getByRole('navigation', { name: NAV_NAME })
    const list = groupButton(drawerNav, 'Ayarlar').parentElement!.querySelector('ul')!
    expect([...list.children].map((item) => item.textContent)).toEqual([SETUP_LABEL])
  })
  it('pins the stylesheet rule that draws the label without cutting it', () => {
    const rule = /\.subheading \{([^}]*)\}/.exec(shellCss)?.[1] ?? ''
    expect(rule).toMatch(/padding:/)
    expect(rule).not.toMatch(/overflow:\s*hidden|text-overflow|white-space:\s*nowrap|display:\s*none/)
  })

  it('is reachable from the phone menu under Ayarlar through its category, and choosing it closes the drawer', async () => {
    stubViewport(true)
    const router = await mountShell('/', [OPENING, CAPABILITY.productItemsList])
    const user = userEvent.setup()
    await user.click(screen.getByRole('button', { name: NAV_TEXT.menuButton }))
    const drawerNav = within(screen.getByRole('dialog', { name: NAV_TEXT.drawer })).getByRole('navigation', { name: NAV_NAME })
    expect(within(drawerNav).getAllByRole('button').map((button) => button.textContent))
      .toEqual(['Ürün & Hizmet', 'Raporlar', 'Ayarlar'])
    await user.click(within(drawerNav).getByRole('link', { name: SETUP_LABEL }))
    await waitFor(() => expect(router.state.location.pathname).toBe(SETUP_PATH))
    await waitFor(() => expect(screen.queryByRole('dialog', { name: NAV_TEXT.drawer })).toBeNull())
    const page = await screen.findByRole('region', { name: SETUP_LABEL })
    await user.click(within(page).getByRole('link', { name: OPENING_LABEL }))
    await waitFor(() => expect(router.state.location.pathname).toBe(OPENING_PATH))
  })
})

describe('toolbar on a narrow screen (Personel kullanımı d)', () => {
  const rule = (selector: string) => shellCss.slice(shellCss.indexOf(`${selector} {`), shellCss.indexOf('}', shellCss.indexOf(`${selector} {`)))

  it('keeps the company picker at a readable width and lets it take the next row instead of shrinking to a letter', () => {
    expect(rule('.companyPicker')).toMatch(/min-width:\s*min\(16rem, 100%\)/)
    // It grows to the name on a wide toolbar (a fixed basis cut the name at 1024–1366 px in the browser evidence).
    expect(rule('.companyPicker')).toMatch(/flex:\s*1 1 auto/)
    expect(rule('.toolbar')).toMatch(/flex-wrap:\s*wrap/)
  })

  it('puts the secondary commands behind "Diğer", opens them, and closes them with Escape back on the button', async () => {
    stubViewport(true)
    await mountShell('/', [])
    const user = userEvent.setup()
    const more = screen.getByRole('button', { name: NAV_TEXT.moreCommandsLabel })
    expect(more.getAttribute('aria-expanded')).toBe('false')
    expect(screen.getByTestId('shell-toolbar-secondary').hidden).toBe(true)
    expect(screen.queryByRole('button', { name: new RegExp(PALETTE_TEXT.open) })).toBeNull()
    // The primary commands stay in the row: the company picker and the user menu.
    expect(screen.getByRole('combobox', { name: 'Şirket' })).toBeTruthy()
    await user.click(more)
    expect(more.getAttribute('aria-expanded')).toBe('true')
    expect(screen.getByRole('button', { name: new RegExp(PALETTE_TEXT.open) })).toBeTruthy()
    expect(screen.getByRole('button', { name: AI_TEXT.toggle })).toBeTruthy()
    await user.keyboard('{Tab}')
    await user.keyboard('{Escape}')
    expect(more.getAttribute('aria-expanded')).toBe('false')
    expect(document.activeElement).toBe(more)
  })

  it('shows no "Diğer" on a wide screen: the commands stay in the row as before', async () => {
    stubViewport(false)
    await mountShell('/', [])
    expect(screen.queryByRole('button', { name: NAV_TEXT.moreCommandsLabel })).toBeNull()
    expect(screen.getByTestId('shell-toolbar-secondary').hidden).toBe(false)
    expect(screen.getByRole('button', { name: AI_TEXT.toggle })).toBeTruthy()
  })
})
