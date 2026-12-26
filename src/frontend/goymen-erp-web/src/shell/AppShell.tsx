/**
 * SHELL-PILOT-01 common shell: dark-navy nav, global toolbar with the company
 * selector, breadcrumb slot, main outlet.
 *
 * Honest scope: NO business feature is mounted (there are none yet). The nav
 * shows only what the server capability snapshot allows — currently nothing —
 * so it renders an explicit "no module available" state, never a mock menu
 * (DEC-GOV-007). Company switch is fenced by the reducer + orchestrator.
 *
 * P1-b (UX v1.2): the sidebar is grouped by work area (`NAV_GROUPS`) and stays in place on every
 * desktop screen. On a phone it is a drawer behind the toolbar's "Menü" button, so a page starts at
 * the top instead of under the whole menu. It is ONE sidebar either way: there is never a second,
 * hidden navigation for the keyboard or a screen reader to find.
 */

import { Fragment, useEffect, useLayoutEffect, useRef, useState, useSyncExternalStore } from 'react'
import { NavLink, Outlet, useLocation } from 'react-router'
import { capabilityFailClosed, hasCapability } from './shellState'
import { useShellDispatch, useShellState } from './shellContext'
import { useShellOrchestrator } from './useShellOrchestrator'
import { StateBlock } from './StateBlock'
import { isLocalAccountMode } from './authMode'
import { LoginPage } from '../identity/LoginPage'
import { ChangePasswordPage } from '../identity/ChangePasswordPage'
import { CompanySetupLink } from '../organization/CompanySetupPage'
import { LogoutControl } from '../identity/LogoutControl'
import { SwitchConfirmDialog } from './SwitchConfirmDialog'
import { GlobalSearchBox } from '../search/GlobalSearchBox'
import { AI_PANEL_ID, AiPanel } from '../ai/AiPanel'
import { openRecordScreen } from '../ai/aiOpenRecordContext'
import { AiWorkRecordProvider } from '../ai/AiWorkRecordContext'
import { AI_TEXT } from '../ai/aiText'
import { NAV_CAPABILITIES, NAV_HOME, NAV_TEXT, type NavGroupId } from './navigation'
import { activeGroupOf } from './activeGroup'
import { drawnGroups } from './navEntries'
import { CommandPalette } from './commandPalette/CommandPalette'
import { NewMenu } from './NewMenu'
import { UserMenu } from './UserMenu'
import { PALETTE_TEXT } from './commandPalette/paletteText'
import { browserStorage } from './commandPalette/recentScreens'
import { useRecentScreenTracker } from './commandPalette/useRecentScreens'
import { TodayRatesChip } from './TodayRates'
import styles from './AppShell.module.css'
import nativeStyles from '../ui/nativeControls.module.css'

/** The nav order is defined in `./navigation`; re-exported for the tests that read it from the shell. */
export { NAV_CAPABILITIES }

/** Below this width the sidebar is a drawer: the width at which the shell already stopped being two columns. */
const COMPACT_VIEWPORT = '(max-width: 767px)'
/** Personel kullanımı (d): from a tablet width down the secondary toolbar commands move behind "Diğer". */
const NARROW_TOOLBAR_VIEWPORT = '(max-width: 1023px)'
const MORE_PANEL_ID = 'shell-toolbar-more'
const SIDEBAR_ID = 'shell-sidebar'

/** Menü dilimi 6c: the narrowed-sidebar choice, per browser session; storage refusal simply means "not narrowed". */
const SIDEBAR_COLLAPSED_KEY = 'goymen.shell.sidebar-collapsed.v1'
function readSidebarCollapsed(): boolean {
  try {
    return window.sessionStorage.getItem(SIDEBAR_COLLAPSED_KEY) === '1'
  } catch {
    return false
  }
}
function writeSidebarCollapsed(value: boolean): void {
  try {
    if (value) window.sessionStorage.setItem(SIDEBAR_COLLAPSED_KEY, '1')
    else window.sessionStorage.removeItem(SIDEBAR_COLLAPSED_KEY)
  } catch {
    // The choice only lasts for this render then.
  }
}

function subscribeCompact(onChange: () => void): () => void {
  if (typeof window.matchMedia !== 'function') return () => {}
  const query = window.matchMedia(COMPACT_VIEWPORT)
  query.addEventListener('change', onChange)
  return () => query.removeEventListener('change', onChange)
}

/** A host without `matchMedia` (the jsdom test host) is a desktop. */
function readCompact(): boolean {
  return typeof window.matchMedia === 'function' && window.matchMedia(COMPACT_VIEWPORT).matches
}

function subscribeNarrowToolbar(onChange: () => void): () => void {
  if (typeof window.matchMedia !== 'function') return () => {}
  const query = window.matchMedia(NARROW_TOOLBAR_VIEWPORT)
  query.addEventListener('change', onChange)
  return () => query.removeEventListener('change', onChange)
}

function readNarrowToolbar(): boolean {
  return typeof window.matchMedia === 'function' && window.matchMedia(NARROW_TOOLBAR_VIEWPORT).matches
}

const FOCUSABLE = 'a[href], button:not([disabled])'

/** The sidebar's link to the open page, when it is in an open group (a closed group's links are hidden). */
function visibleCurrentEntry(sidebar: HTMLElement | null): HTMLElement | null {
  const current = sidebar?.querySelector<HTMLElement>('[aria-current="page"]') ?? null
  return current !== null && current.closest('[hidden]') === null ? current : null
}

/** UX v1.2 icons: decorative, so they are hidden from assistive technology. */
const ICON_PATHS: Record<NavGroupId | 'home' | 'menu' | 'close' | 'chevron', string> = {
  work: 'M5 3.5h10.5L19 7v13.5H5zM15 3.5V7h4M8.5 11h7M8.5 14.5h7M8.5 18h4',
  home: 'M3 11l9-7 9 7v9a1 1 0 0 1-1 1h-5v-6H9v6H4a1 1 0 0 1-1-1z',
  sales: 'M3 4h2l2.2 10.2a1 1 0 0 0 1 .8h8.6a1 1 0 0 0 1-.8L20 7H6.3M8.1 19a1.4 1.4 0 1 0 2.8 0a1.4 1.4 0 1 0-2.8 0M15.1 19a1.4 1.4 0 1 0 2.8 0a1.4 1.4 0 1 0-2.8 0',
  purchasing: 'M4 13h4l1.5 2.5h5L16 13h4M5.5 5h13L20 13v6H4v-6z',
  product: 'M3 7.5L12 3l9 4.5-9 4.5zM3 7.5v9L12 21l9-4.5v-9M12 12v9',
  manufacturing: 'M3 20V9l5 4V9l5 4V5h6v15zM2 20h20',
  'stock-logistics': 'M2 6h12v10H2zM14 10h4l3 3v3h-7M4.7 18a1.8 1.8 0 1 0 3.6 0a1.8 1.8 0 1 0-3.6 0M15.2 18a1.8 1.8 0 1 0 3.6 0a1.8 1.8 0 1 0-3.6 0',
  cari: 'M5.5 8a3.5 3.5 0 1 0 7 0a3.5 3.5 0 1 0-7 0M2.5 20a6.5 6.5 0 0 1 13 0M16 4.6a3.5 3.5 0 0 1 0 6.8M18.5 14.5a5.5 5.5 0 0 1 3 5.5',
  finance: 'M4.5 6h15a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2h-15a2 2 0 0 1-2-2v-8a2 2 0 0 1 2-2zM9.4 12a2.6 2.6 0 1 0 5.2 0a2.6 2.6 0 1 0-5.2 0M6 9.5v5M18 9.5v5',
  accounting: 'M5 3.5h10.5L19 7v13.5H5zM15 3.5V7h4M8.5 11h7M8.5 14.5h7M8.5 18h4',
  // A bar chart: axis and three bars.
  reports: 'M4 4v16h16M8 16v-4M12 16V8M16 16v-6',
  settings: 'M4 6h9M17 6h3M4 12h3M11 12h9M4 18h11M19 18h1M13 6a2 2 0 1 0 4 0a2 2 0 1 0-4 0M7 12a2 2 0 1 0 4 0a2 2 0 1 0-4 0M15 18a2 2 0 1 0 4 0a2 2 0 1 0-4 0',
  menu: 'M4 6h16M4 12h16M4 18h16',
  close: 'M6 6l12 12M18 6L6 18',
  chevron: 'M9 6l6 6-6 6',
}

function Icon({ name, className }: { name: keyof typeof ICON_PATHS; className?: string }) {
  return (
    <svg
      className={className ? `${styles.icon} ${className}` : styles.icon}
      viewBox="0 0 24 24"
      aria-hidden="true"
      focusable="false"
    >
      <path d={ICON_PATHS[name]} />
    </svg>
  )
}

export function AppShell() {
  const state = useShellState()
  const dispatch = useShellDispatch()
  const {
    identity,
    directory,
    identityState,
    directoryState,
    bootstrapping,
    bootstrapFailure,
    switchFailure,
    sessionInvalid,
    sessionMismatch,
    retry,
    loginNotice,
    completeLogin,
    completeLogout,
  } = useShellOrchestrator()
  const localAccount = isLocalAccountMode()
  // The states in which no shell is drawn, in order. Computed before the hooks below so the drawer
  // can never stay "open" (focus, inert page, scroll lock) behind one of them.
  const gate = (() => {
    // 401 anywhere — session is dead. Terminal until a real sign-in: in local-account mode (ID-1F) the sign-in screen
    // is the way out; in any other mode there is no sign-in flow in this client and the state stays terminal.
    if (sessionInvalid || identityState.kind === 'unauthenticated') {
      if (localAccount) {
        return (
          <main id="main-content" tabIndex={-1}>
            <LoginPage notice={loginNotice} onSignedIn={completeLogin} />
          </main>
        )
      }
      return <StateBlock state={{ kind: 'unauthenticated' }} subject="oturum" />
    }

    // Codex #139 P1-1: the authenticated actor no longer matches the bound context.
    // M01.3 r6 (K3-A #728/6191815033): or the same actor is in another server session —
    // the binding of the latest identity answer is not the one the context was committed
    // with. This is a SYNCHRONOUS gate on purpose — the reset runs in an effect, which is
    // one paint too late, and that paint would have shown the new user the previous user's
    // company, nav and capabilities, or the previous session's pending create/revise retry
    // and save controls, which could still send that session's command. Nothing
    // context-bound — no route, no control — may render below this line.
    if (sessionMismatch) {
      return <StateBlock state={{ kind: 'initial-loading' }} subject="oturum" />
    }

    // The forced-password flow precedes directory loading: those reads are forbidden for this session.
    if (localAccount && identity?.mustChangePassword && identity.localCredentialVersion !== null) {
      return (
        <main id="main-content" tabIndex={-1}>
          <ChangePasswordPage
            key={`${identity.userId}:${identity.authenticationSessionBinding}:${identity.localCredentialVersion}`}
            expectedVersion={identity.localCredentialVersion}
            onChanged={completeLogin}
            onSignedOut={completeLogout}
          />
        </main>
      )
    }

    // Directory / identity problems block the whole shell — fail closed.
    if (identityState.kind === 'initial-loading') {
      return <StateBlock state={{ kind: 'initial-loading' }} subject="oturum" />
    }
    if (identityState.kind !== 'ready') {
      return <StateBlock state={identityState} subject="kimlik" onRetry={retry} />
    }
    if (directoryState.kind === 'initial-loading') {
      return <StateBlock state={{ kind: 'initial-loading' }} subject="oturum" />
    }
    if (directoryState.kind === 'no-authorized-company' || directoryState.kind === 'empty-no-data') {
      return <><StateBlock state={{ kind: 'no-authorized-company' }} subject="şirket" />
        {identity && <CompanySetupLink key={`${identity.userId}:${identity.authenticationSessionBinding}:${state.sessionEpoch}`} binding={`${identity.userId}:${identity.authenticationSessionBinding}:${state.sessionEpoch}`} />}</>
    }
    if (directoryState.kind !== 'ready') {
      return <StateBlock state={directoryState} subject="şirket dizini" onRetry={retry} />
    }

    // Bootstrap could not reach a verified company context — retryable, no shell yet.
    if (bootstrapFailure) {
      return (
        <StateBlock
          state={{ kind: 'service-unavailable' }}
          subject="şirket bağlamı kurulamadı"
          onRetry={retry}
        />
      )
    }

    // P2-1: identity + directory resolved, context still being established — this is
    // loading, not "no authorized company".
    if (bootstrapping && state.phase === 'no-active-company') {
      return <StateBlock state={{ kind: 'initial-loading' }} subject="şirket bağlamı" />
    }
    return null
  })()
  const { pathname } = useLocation()
  const aiRecordScreen = openRecordScreen(pathname)
  const aiRecordAllowed = aiRecordScreen !== null
    && state.routeEntryKey === pathname
    && state.routeEntryGeneration === state.verifiedEntryGeneration
    && hasCapability(state, aiRecordScreen.detailCapability)
  const compact = useSyncExternalStore(subscribeCompact, readCompact, () => false)
  const narrowToolbar = useSyncExternalStore(subscribeNarrowToolbar, readNarrowToolbar, () => false)
  // The "Diğer" panel stays open while a command it holds is in use, so the palette and the AI panel can hand the focus back.
  const [moreOpen, setMoreOpen] = useState(false)
  const moreButtonRef = useRef<HTMLButtonElement>(null)

  const groups = drawnGroups(state)
  const activeGroup = activeGroupOf(groups, pathname)
  // On a work-area page only that area's group is open (UX v1.2). With no work area open — the home
  // page — every group the actor has is open, so the whole menu is one look away and the sidebar
  // keeps offering every entry it offered before grouping. ASSUMPTION (P1-b), reversible here alone.
  const defaultExpanded: readonly NavGroupId[] = activeGroup ? [activeGroup] : groups.map((group) => group.id)
  // A user's open/close choice lasts until the page changes; every page starts from its own default,
  // including the one Back returns to.
  const [toggled, setToggled] = useState<{ readonly path: string; readonly open: readonly NavGroupId[] } | null>(null)
  if (toggled !== null && toggled.path !== pathname) setToggled(null)
  const expanded = toggled?.path === pathname ? toggled.open : defaultExpanded

  // The drawer belongs to the page it was opened on and only exists on a compact screen with a shell,
  // so a page change, a widening window or a gate (401, actor change, bootstrap) closes it.
  const [drawerPath, setDrawerPath] = useState<string | null>(null)
  if (drawerPath !== null && (drawerPath !== pathname || !compact || gate !== null)) setDrawerPath(null)
  const drawerOpen = drawerPath !== null

  // Menü dilimi 6c: the desktop sidebar can be narrowed to its icons; the choice lasts for this browser session only.
  const [collapsedChoice, setCollapsedChoice] = useState(readSidebarCollapsed)
  const collapsed = collapsedChoice && !compact
  const setCollapsed = (next: boolean) => {
    setCollapsedChoice(next)
    writeSidebarCollapsed(next)
  }

  // Focus lands somewhere safe when the dirty-switch dialog closes (ERP-000K
  // §13.8): back on the company picker when the user stays, on the main region
  // when the switch proceeds and the picker is disabled for its duration.
  const companySelectRef = useRef<HTMLSelectElement>(null)
  const mainRef = useRef<HTMLElement>(null)
  const previousPhaseRef = useRef(state.phase)
  useEffect(() => {
    const previous = previousPhaseRef.current
    previousPhaseRef.current = state.phase
    if (previous !== 'confirming-switch' || state.phase === 'confirming-switch') return
    if (state.phase === 'idle') companySelectRef.current?.focus()
    else mainRef.current?.focus()
  }, [state.phase])

  // The drawer is modal (UX v1.2): opening it moves focus to the open page's entry, or to its close
  // button when the page has none; closing returns focus to "Menü" — or to the new page's content
  // when the drawer closed because an entry was chosen, or to the sidebar's open entry (else the
  // content) when a widening window turned the drawer back into the sidebar.
  const sidebarRef = useRef<HTMLDivElement>(null)
  const menuButtonRef = useRef<HTMLButtonElement>(null)
  const closeButtonRef = useRef<HTMLButtonElement>(null)
  const focusMainOnCloseRef = useRef(false)
  const drawerWasOpenRef = useRef(false)
  useEffect(() => {
    const wasOpen = drawerWasOpenRef.current
    drawerWasOpenRef.current = drawerOpen
    if (drawerOpen && !wasOpen) {
      ;(visibleCurrentEntry(sidebarRef.current) ?? closeButtonRef.current)?.focus()
    } else if (!drawerOpen && wasOpen) {
      if (focusMainOnCloseRef.current) mainRef.current?.focus()
      else if (compact) menuButtonRef.current?.focus()
      else if (!sidebarRef.current?.contains(document.activeElement)) {
        ;(visibleCurrentEntry(sidebarRef.current) ?? mainRef.current)?.focus()
      }
      focusMainOnCloseRef.current = false
    }
  }, [drawerOpen, compact])

  // Escape and Tab belong to the drawer wherever focus is, so neither is ever lost to the page behind.
  useEffect(() => {
    if (!drawerOpen) return
    const onKeyDown = (event: KeyboardEvent) => {
      const drawer = sidebarRef.current
      if (!drawer) return
      if (event.key === 'Escape') {
        event.preventDefault()
        setDrawerPath(null)
        return
      }
      if (event.key !== 'Tab') return
      // The page behind the drawer is inert, so the next stop after its last control is the browser.
      const focusable = Array.from(drawer.querySelectorAll<HTMLElement>(FOCUSABLE)).filter(
        (element) => element.closest('[hidden]') === null,
      )
      if (focusable.length === 0) return
      const first = focusable[0]
      const last = focusable[focusable.length - 1]
      const active = document.activeElement
      if (!drawer.contains(active)) {
        event.preventDefault()
        ;(event.shiftKey ? last : first).focus()
      } else if (event.shiftKey && active === first) {
        event.preventDefault()
        last.focus()
      } else if (!event.shiftKey && active === last) {
        event.preventDefault()
        first.focus()
      }
    }
    document.addEventListener('keydown', onKeyDown)
    return () => document.removeEventListener('keydown', onKeyDown)
  }, [drawerOpen])

  // Narrowing the window while focus is in the sidebar hides it; hand focus to "Menü" instead of losing it.
  // A layout effect: it must run before the browser recalculates styles and drops focus from the hidden link.
  useLayoutEffect(() => {
    if (compact && sidebarRef.current?.contains(document.activeElement)) menuButtonRef.current?.focus()
  }, [compact])

  // The page behind an open drawer does not scroll, and does not shift sideways where a scrollbar goes.
  useEffect(() => {
    if (!drawerOpen) return
    const root = document.documentElement
    const previous = { overflow: root.style.overflow, gutter: root.style.scrollbarGutter }
    root.style.overflow = 'hidden'
    root.style.scrollbarGutter = 'stable'
    return () => {
      root.style.overflow = previous.overflow
      root.style.scrollbarGutter = previous.gutter
    }
  }, [drawerOpen])

  // Plan AI-5: the AI panel belongs to the company it was opened in. A company switch or a gate closes it, so
  // no panel state survives into another CompanyContext (ERP-000J §16).
  const aiToggleRef = useRef<HTMLButtonElement>(null)
  const [aiCompany, setAiCompany] = useState<string | null>(null)
  const activeCompanyId = state.activeContext?.companyId ?? null
  if (aiCompany !== null && (aiCompany !== activeCompanyId || gate !== null)) setAiCompany(null)
  const aiOpen = aiCompany !== null
  const closeAi = () => setAiCompany(null)

  // W1-B: the command palette belongs to the session and company it was opened in. A company switch, a gate, the
  // drawer or the dirty-switch dialog closes it, so no option computed for one context survives into another.
  const paletteContext = `${state.sessionEpoch}:${activeCompanyId ?? ''}`
  const [paletteFor, setPaletteFor] = useState<string | null>(null)
  if (paletteFor !== null && (paletteFor !== paletteContext || gate !== null || drawerOpen || state.phase === 'confirming-switch')) {
    setPaletteFor(null)
  }
  const paletteOpen = paletteFor !== null
  const paletteButtonRef = useRef<HTMLButtonElement>(null)
  const paletteOpenerRef = useRef<HTMLElement | null>(null)
  const focusMainOnPaletteCloseRef = useRef(false)
  const paletteWasOpenRef = useRef(false)
  const paletteAllowed = gate === null && !drawerOpen && state.phase !== 'confirming-switch'
  const openPalette = () => {
    if (!paletteAllowed) return
    paletteOpenerRef.current = document.activeElement instanceof HTMLElement ? document.activeElement : null
    setPaletteFor(paletteContext)
  }
  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if (!(event.ctrlKey || event.metaKey) || event.altKey || event.shiftKey || event.key.toLocaleLowerCase('en-US') !== 'k') return
      if (!paletteAllowed) return
      event.preventDefault()
      if (paletteFor !== null) {
        setPaletteFor(null)
        return
      }
      paletteOpenerRef.current = document.activeElement instanceof HTMLElement ? document.activeElement : null
      setPaletteFor(paletteContext)
    }
    document.addEventListener('keydown', onKeyDown)
    return () => document.removeEventListener('keydown', onKeyDown)
  }, [paletteAllowed, paletteFor, paletteContext])
  // Closing returns focus where it was (or to "Komutlar"); choosing a screen hands focus to the new page's content.
  useEffect(() => {
    const wasOpen = paletteWasOpenRef.current
    paletteWasOpenRef.current = paletteOpen
    if (paletteOpen || !wasOpen) return
    const opener = paletteOpenerRef.current
    paletteOpenerRef.current = null
    if (focusMainOnPaletteCloseRef.current) mainRef.current?.focus()
    else if (opener !== null && opener.isConnected && opener !== document.body) opener.focus()
    else paletteButtonRef.current?.focus()
    focusMainOnPaletteCloseRef.current = false
  }, [paletteOpen])
  useRecentScreenTracker(state, pathname, browserStorage)

  if (gate) return gate

  const switching = state.phase === 'switching'
  // Asking is not switching: the verified context is unchanged while the user
  // decides, so the outlet — and the dirty form in it — stays mounted underneath
  // the dialog. Unmounting here would destroy the very state "Kal" preserves.
  const confirming = state.phase === 'confirming-switch'
  const featuresClosed = capabilityFailClosed(state)

  const toggleGroup = (id: NavGroupId) => {
    // A narrowed sidebar shows no entries: choosing a group widens it with that group open.
    if (collapsed) {
      setCollapsed(false)
      setToggled({ path: pathname, open: [id] })
      return
    }
    // Opening a group closes the others, as in UX v1.2; closing one leaves the rest as they are.
    const open = expanded.includes(id) ? expanded.filter((group) => group !== id) : [id]
    setToggled({ path: pathname, open })
  }
  const openDrawer = () => {
    // Every opening starts from the page's own default, so its entry is in an open group and focusable.
    setToggled(null)
    setDrawerPath(pathname)
  }
  const closeDrawer = () => setDrawerPath(null)
  const chooseEntry = () => {
    if (!drawerOpen) return
    focusMainOnCloseRef.current = true
    closeDrawer()
  }
  const linkClass = ({ isActive }: { isActive: boolean }) => (isActive ? styles.navLinkActive : styles.navLink)

  return (
    <div className={collapsed ? `${styles.shell} ${styles.shellCollapsed}` : styles.shell}>
      <a className={styles.skipLink} href="#main-content" inert={drawerOpen || paletteOpen}>
        Ana içeriğe geç
      </a>

      <div
        id={SIDEBAR_ID}
        ref={sidebarRef}
        className={drawerOpen ? `${styles.sidebar} ${styles.drawer}` : collapsed ? `${styles.sidebar} ${styles.sidebarCollapsed}` : styles.sidebar}
        hidden={compact && !drawerOpen}
        role={drawerOpen ? 'dialog' : undefined}
        aria-modal={drawerOpen ? true : undefined}
        aria-label={drawerOpen ? NAV_TEXT.drawer : undefined}
        inert={paletteOpen || undefined}
      >
        <div className={styles.brand}>
          <span className={styles.brandName}>Göymen ERP</span>
          {!compact ? (
            <button
              type="button"
              className={styles.collapseButton}
              aria-label={collapsed ? NAV_TEXT.expandSidebar : NAV_TEXT.collapseSidebar}
              aria-expanded={!collapsed}
              aria-controls={SIDEBAR_ID}
              onClick={() => setCollapsed(!collapsed)}
              data-testid="shell-sidebar-collapse"
            >
              <Icon name="menu" />
            </button>
          ) : null}
          {drawerOpen ? (
            <button
              type="button"
              ref={closeButtonRef}
              className={styles.closeButton}
              aria-label={NAV_TEXT.closeDrawer}
              onClick={closeDrawer}
            >
              <Icon name="close" />
            </button>
          ) : null}
        </div>
        <nav className={styles.nav} aria-label="Modül navigasyonu">
          <ul className={styles.navList}>
            <li>
              <NavLink
                to={NAV_HOME.path}
                end
                className={({ isActive }) => (isActive ? styles.topLinkActive : styles.topLink)}
                onClick={chooseEntry}
                aria-label={collapsed ? NAV_HOME.label : undefined}
              >
                <Icon name="home" />
                <span className={styles.topLinkText}>{NAV_HOME.label}</span>
              </NavLink>
            </li>
            {/* DEC-GOV-007 / ERP-000K §8.1: an entry appears only when the server granted
                the capability AND the frontend has an implementation for it. No inert item,
                and a group is drawn only around at least one such entry. */}
            {groups.map((group) => {
              const open = expanded.includes(group.id)
              const listId = `nav-group-${group.id}`
              const active = group.id === activeGroup
              return (
                <li key={group.id} className={active ? styles.groupActive : undefined}>
                  <button
                    type="button"
                    className={styles.groupButton}
                    aria-expanded={!collapsed && open}
                    aria-controls={listId}
                    // A name, not hidden text: a browser reads the flex label and an extra span as
                    // separate blocks ("Satış , açık…"). It still begins with the visible label.
                    aria-label={active ? `${group.label}${NAV_TEXT.activeGroupHint}` : collapsed ? group.label : undefined}
                    title={collapsed ? group.label : undefined}
                    onClick={() => toggleGroup(group.id)}
                  >
                    <Icon name={group.id} />
                    <span className={styles.groupLabel}>{group.label}</span>
                    <Icon name="chevron" className={styles.chevron} />
                  </button>
                  <ul id={listId} className={styles.groupList} hidden={!open}>
                    {group.leaves.map((leaf) => (
                      <Fragment key={leaf.key}>
                        {/* NAV-OPENING-01 / KLN-D2: words above the entry — not a link, not focusable, no control. */}
                        {leaf.subheading
                          ? <li className={styles.subheading} data-nav-subheading={leaf.key}>{leaf.subheading}</li>
                          : null}
                        <li>
                          <NavLink to={leaf.path} end className={linkClass} onClick={chooseEntry}>
                            {leaf.label}
                          </NavLink>
                        </li>
                      </Fragment>
                    ))}
                  </ul>
                </li>
              )
            })}
          </ul>
          {groups.length === 0 ? (
            <p className={styles.navEmpty}>
              {featuresClosed
                ? 'Yetenek bilgisi çözülene kadar modül gösterilmez.'
                : 'Bu şirket bağlamında henüz uygulanmış modül yok.'}
            </p>
          ) : null}
        </nav>
        {drawerOpen ? <div className={styles.sidebarFoot}>{identity ? identity.displayName : '…'}</div> : null}
      </div>
      {drawerOpen ? <div className={styles.backdrop} aria-hidden="true" onClick={closeDrawer} /> : null}

      {paletteOpen ? (
        <CommandPalette
          storage={browserStorage}
          onClose={() => setPaletteFor(null)}
          onNavigate={() => {
            focusMainOnPaletteCloseRef.current = true
            setPaletteFor(null)
          }}
        />
      ) : null}

      <div className={styles.body} inert={drawerOpen || paletteOpen}>
        <header className={styles.toolbar}>
          {compact ? (
            <button
              type="button"
              ref={menuButtonRef}
              className={styles.menuButton}
              aria-expanded={drawerOpen}
              aria-controls={SIDEBAR_ID}
              onClick={openDrawer}
            >
              <Icon name="menu" />
              {NAV_TEXT.menuButton}
            </button>
          ) : null}

          <label className={styles.companyPicker}>
            <span className={styles.companyPickerLabel}>Şirket</span>
            <select
              ref={companySelectRef}
              value={state.activeContext?.companyId ?? ''}
              disabled={switching || state.phase !== 'idle'}
              onChange={(event) => {
                const companyId = event.target.value
                if (companyId && companyId !== state.activeContext?.companyId) {
                  dispatch({
                    type: 'REQUEST_SWITCH',
                    target: { scopeMode: 'single', companyId },
                  })
                }
              }}
            >
              {/* ERP-000K §13.7: with no bound context the picker must not keep showing
                  a previous or in-flight target. An explicit empty option makes
                  value="" match a real option instead of leaving a stale selection. */}
              {state.activeContext === null ? <option value="">—</option> : null}
              {directory.map((company) => (
                <option key={company.id} value={company.id}>
                  {company.legalName}
                  {company.isPlaceholder ? ' (geçici)' : ''}
                </option>
              ))}
            </select>
          </label>

          {/* AT-002: the global search box; it renders only with a searchable owner list grant. */}
          <GlobalSearchBox />
          {/* Menü dilimi 6c: "+ Yeni" offers the palette's create screens the actor may open. */}
          <NewMenu />
          {narrowToolbar ? (
            <button
              type="button"
              ref={moreButtonRef}
              className={styles.moreButton}
              aria-expanded={moreOpen}
              aria-controls={MORE_PANEL_ID}
              aria-label={NAV_TEXT.moreCommandsLabel}
              onClick={() => setMoreOpen(!moreOpen)}
              data-testid="shell-toolbar-more"
            >
              {NAV_TEXT.moreCommands}
            </button>
          ) : null}
          {/* Personel kullanımı (d): the same secondary commands; on a narrow toolbar they sit in the "Diğer" panel. */}
          <div
            id={MORE_PANEL_ID}
            className={narrowToolbar ? styles.morePanel : styles.secondaryCommands}
            hidden={narrowToolbar && !moreOpen}
            onKeyDown={(event) => {
              if (narrowToolbar && event.key === 'Escape') {
                setMoreOpen(false)
                moreButtonRef.current?.focus()
              }
            }}
            data-testid="shell-toolbar-secondary"
          >
            {/* W1-B: the command palette's visible entry point; Ctrl+K / ⌘K opens the same dialog. */}
            <button
              type="button"
              ref={paletteButtonRef}
              className={styles.paletteButton}
              aria-haspopup="dialog"
              aria-expanded={paletteOpen}
              aria-keyshortcuts="Control+K Meta+K"
              onClick={openPalette}
            >
              {PALETTE_TEXT.open}
              <kbd className={styles.paletteShortcut} aria-hidden="true">{PALETTE_TEXT.shortcutHint}</kbd>
            </button>
            {/* H-11: today's approved USD/EUR selling rates, read-only, for an actor who may read rates. */}
            <TodayRatesChip />
            {identity && <CompanySetupLink key={`${identity.userId}:${identity.authenticationSessionBinding}:${state.sessionEpoch}`} binding={`${identity.userId}:${identity.authenticationSessionBinding}:${state.sessionEpoch}`} />}

            {/* Plan AI-5: the AI panel toggle is on every page; the panel itself is honest about AI being off. */}
            <button
              type="button"
              ref={aiToggleRef}
              className={styles.aiToggle}
              aria-expanded={aiOpen}
              aria-controls={aiOpen ? AI_PANEL_ID : undefined}
              disabled={activeCompanyId === null}
              onClick={() => setAiCompany(aiOpen ? null : activeCompanyId)}
            >
              {AI_TEXT.toggle}
            </button>
          </div>

          {/* A-PG4: the user menu; its panel holds the "Görünüm: Cam efekti" switch (on by default, #1189 7699096055 md.4). */}
          <UserMenu displayName={identity ? identity.displayName : null} />
          {localAccount ? <LogoutControl onSignedOut={completeLogout} /> : null}
        </header>

        {switchFailure ? (
          <div className={styles.switchFailure} role="alert">
            Şirket değiştirilemedi; önceki şirkette kalındı.{' '}
            <button type="button" onClick={retry}>
              Tekrar dene
            </button>
          </div>
        ) : null}

        {confirming ? (
          <SwitchConfirmDialog
            targetCompanyLabel={
              directory.find((company) => company.id === state.pendingTarget?.companyId)
                ?.legalName ?? null
            }
            onStay={() => dispatch({ type: 'CONFIRM_SWITCH_STAY' })}
            onDiscard={() => dispatch({ type: 'CONFIRM_SWITCH_DISCARD' })}
          />
        ) : null}

        {/* inert mirrors the body's: the work area (page + AI panel) is behind an open drawer too. */}
        <AiWorkRecordProvider>
        <div className={styles.workArea} inert={drawerOpen}>
        <main id="main-content" className={`${styles.main} ${nativeStyles.nativeBase}`} tabIndex={-1} ref={mainRef}>
          {switching ? (
            <StateBlock
              state={{ kind: 'initial-loading' }}
              subject={
                state.pendingTarget?.companyId ? 'şirket değiştiriliyor' : 'şirket bağlamı'
              }
            />
          ) : state.phase === 'no-active-company' ? (
            <StateBlock state={{ kind: 'no-authorized-company' }} subject="şirket" />
          ) : (
            <Outlet />
          )}
        </main>
        {aiOpen ? <AiPanel onClose={closeAi} returnFocusRef={aiToggleRef} routeKey={pathname} recordScreen={aiRecordScreen} recordAllowed={aiRecordAllowed} /> : null}
        </div>
        </AiWorkRecordProvider>
      </div>
    </div>
  )
}
