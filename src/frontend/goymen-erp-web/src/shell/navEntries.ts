/**
 * The sidebar's granted entries, computed from the committed capability snapshot. Moved here unchanged from
 * `AppShell.tsx` (W1-B, DALGA_PLANI_v2 1.3) so the sidebar and the command palette read ONE rule: the palette offers
 * exactly the screens the sidebar draws, never a screen the sidebar would hide (DEC-GOV-007, ERP-000K §8.1).
 */

import { capabilityFailClosed, hasCapability, type ShellState } from './shellState'
import { PRICE_LIST_CAPABILITY, PRICE_LIST_ROUTE } from '../product/priceLists/capabilities'
import { PRICE_LIST_TEXT } from '../product/priceLists/priceListText'
import { CAPABILITY_ROUTE } from './capabilities'
import {
  CAPABILITY_NAV_LABEL,
  NAV_GROUPS,
  NAV_PURPOSE_CAPABILITIES,
  NAV_HUBS,
  REPORTS_NAV_LABEL,
  WORK_NAV_LABEL,
  hubEntry,
  type NavEntryId,
  type NavGroup,
  type NavHub,
  type ReportsNavEntry,
  type SettingsCategory,
  type SettingsCategoryNavEntry,
  type WorkNavEntry,
} from './navigation'
import { WORK_MY_TASKS_CAPABILITIES, WORK_NAV_PATH, WORK_QUEUE_CAPABILITIES } from '../work/workNav'
import type { DrawnGroup, NavLeaf } from './activeGroup'
import { REPORTING_ROUTE } from '../reporting/reportingContract'

const WORK_NAV_ROUTE: Readonly<Record<WorkNavEntry, string>> = {
  'work.nav.approvals': WORK_NAV_PATH.approvals,
  'work.nav.tasks': WORK_NAV_PATH.tasks,
  'work.nav.notifications': WORK_NAV_PATH.notifications,
}

const isWorkNavEntry = (entry: NavEntryId): entry is WorkNavEntry => entry in WORK_NAV_ROUTE

const REPORTS_NAV_ROUTE: Readonly<Record<ReportsNavEntry, string>> = { 'reports.nav.center': REPORTING_ROUTE.center }

const isReportsNavEntry = (entry: NavEntryId): entry is ReportsNavEntry => entry in REPORTS_NAV_ROUTE

/** SINAN-CEVAP 7708216129 md.1: drawn for every signed-in actor whose capability snapshot is readable; no permission. */
const reportsEntryGranted = (state: ShellState): boolean => !capabilityFailClosed(state)

const CATEGORY_BY_ENTRY: ReadonlyMap<NavEntryId, SettingsCategory> =
  new Map(NAV_HUBS.map((category) => [hubEntry(category.id), category]))

const isCategoryEntry = (entry: NavEntryId): entry is SettingsCategoryNavEntry => CATEGORY_BY_ENTRY.has(entry)

/** A capability entry is granted when one of its purposes is (`NAV_PURPOSE_CAPABILITIES`, else the entry itself). */
function capabilityEntryGranted(entry: NavEntryId, state: ShellState): boolean {
  const purposes = NAV_PURPOSE_CAPABILITIES[entry] ?? [entry]
  return purposes.some((purpose) => hasCapability(state, purpose))
}

/**
 * Menü dilimi 6d/6e: a hub's granted screens (an Ayarlar category or a work-area hub), in its order — what its page
 * lists and the palette offers. Empty when none is granted; the hub is then not drawn and its page shows the neutral
 * not-found block.
 */
export function hubLeaves(hub: NavHub, state: ShellState): NavLeaf[] {
  return hub.entries.filter((entry) => capabilityEntryGranted(entry, state)).map((entry) => leafOf(entry))
}

/**
 * A Work page is drawn exactly when its route would open: the inbox and the tasks by their route gates' own capability
 * sets; the notifications (an ungated, recipient-only page, like the home page's entry) in a single-company context.
 * The notifications page is never a reason to draw a group: it joins Çalışma Merkezi only next to a granted entry
 * (`grantedLeaves`), so an actor granted nothing still sees no group (DEC-GOV-007) and keeps the home page's link.
 */
const UNGATED_ENTRIES: ReadonlySet<NavEntryId> = new Set<NavEntryId>(['work.nav.notifications'])

function workEntryGranted(entry: WorkNavEntry, state: ShellState): boolean {
  if (entry === 'work.nav.notifications') return state.activeContext?.scopeMode === 'single'
  const capabilities = entry === 'work.nav.approvals' ? WORK_QUEUE_CAPABILITIES : WORK_MY_TASKS_CAPABILITIES
  return capabilities.some((capability) => hasCapability(state, capability))
}

function leafOf(entry: NavEntryId): NavLeaf {
  if (isWorkNavEntry(entry)) return { key: entry, path: WORK_NAV_ROUTE[entry], label: WORK_NAV_LABEL[entry] }
  if (isReportsNavEntry(entry)) return { key: entry, path: REPORTS_NAV_ROUTE[entry], label: REPORTS_NAV_LABEL[entry] }
  if (isCategoryEntry(entry)) {
    const category = CATEGORY_BY_ENTRY.get(entry) as SettingsCategory
    return { key: entry, path: category.path, label: category.label }
  }
  // #590: the price list is drawn on its OWN capability, with its own route and heading.
  if (entry === PRICE_LIST_CAPABILITY.list) {
    return { key: entry, path: PRICE_LIST_ROUTE.list, label: PRICE_LIST_TEXT.listHeading }
  }
  return { key: entry, path: CAPABILITY_ROUTE[entry], label: CAPABILITY_NAV_LABEL[entry] }
}

/**
 * A group's granted leaves. A subheading opens a section at the entry that declares it, and the section runs to the
 * next declaring entry (KLN-D2: Ana Veriler, Sistem Yönetimi). The label is drawn above the section's FIRST GRANTED
 * entry, so an actor holding only a later entry of a section still sees which section it is in. A section with no
 * granted entry draws no label: a subheading is never drawn on its own.
 */
function grantedLeaves(group: NavGroup, state: ShellState): NavLeaf[] {
  const leaves: NavLeaf[] = []
  let pending: string | undefined
  for (const entry of group.entries) {
    const declared = group.subheadings?.[entry]
    if (declared !== undefined) pending = declared
    let childPaths: readonly string[] | undefined
    if (isWorkNavEntry(entry)) {
      if (!workEntryGranted(entry, state)) continue
    } else if (isReportsNavEntry(entry)) {
      if (!reportsEntryGranted(state)) continue
    } else if (isCategoryEntry(entry)) {
      const children = hubLeaves(CATEGORY_BY_ENTRY.get(entry) as SettingsCategory, state)
      if (children.length === 0) continue
      // The category owns its screens' pages for the active-group rule (they are not sidebar entries any more).
      childPaths = children.map((child) => child.path)
    } else if (!capabilityEntryGranted(entry, state)) {
      continue
    }
    leaves.push({ ...leafOf(entry), subheading: pending, ...(childPaths ? { childPaths } : {}) })
    pending = undefined
  }
  return leaves.every((leaf) => UNGATED_ENTRIES.has(leaf.key)) ? [] : leaves
}

/** The groups this actor sees: each with only its granted entries, and none left empty. */
export function drawnGroups(state: ShellState): DrawnGroup[] {
  return NAV_GROUPS.map((group) => ({ id: group.id, label: group.label, leaves: grantedLeaves(group, state) }))
    .filter((group) => group.leaves.length > 0)
}
