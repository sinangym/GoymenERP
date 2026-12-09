/**
 * Menü dilimi 6c (Sinan 8 Dec 2026, #1189 SINAN-CEVAP 7531741765; UX report §2.1 (5), §2.4): the toolbar's "+ Yeni"
 * menu. It offers exactly the command palette's context-free create screens (`PALETTE_CREATE_CAPABILITIES`), each only
 * while the snapshot carries the capability its route gate checks, and nothing while the snapshot is unresolved. It only
 * navigates; the opened screen and the backend authorize again. Creation still lives in each list too (K5).
 *
 * SAT-D8: a customer return has no menu entry of its own, so "Yeni müşteri iadesi" is not offered here (it stays reachable
 * from the return list and the palette's search of screens is unaffected).
 */
import { capabilityFailClosed, hasCapability, type ShellState } from './shellState'
import { CAPABILITY, CAPABILITY_ROUTE } from './capabilities'
import { PALETTE_CREATE_CAPABILITIES, type PaletteCreateCapability } from './commandPalette/paletteCommands'
import { PALETTE_CREATE_LABEL } from './commandPalette/paletteText'

export interface NewMenuItem {
  readonly capability: PaletteCreateCapability
  readonly label: string
  readonly path: string
}

const NOT_IN_NEW_MENU: ReadonlySet<PaletteCreateCapability> = new Set([CAPABILITY.salesCustomerReturnsCreate])

export function newMenuItems(state: ShellState): NewMenuItem[] {
  if (capabilityFailClosed(state)) return []
  return PALETTE_CREATE_CAPABILITIES
    .filter((capability) => !NOT_IN_NEW_MENU.has(capability) && hasCapability(state, capability))
    .map((capability) => ({ capability, label: PALETTE_CREATE_LABEL[capability], path: CAPABILITY_ROUTE[capability] }))
}
