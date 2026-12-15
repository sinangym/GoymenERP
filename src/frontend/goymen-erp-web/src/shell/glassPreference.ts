/**
 * Premium Glass A-PG4 (SINAN-CEVAP #1189, 10 Dec 2026 — C-PG1: the switch is visible to everyone from day one).
 * Default ON since SINAN-CEVAP #1189 7699096055 md.4 (14 Dec 2026): Premium Glass is the default look and the user can
 * turn it off from the user menu. The viewer's own choice, kept in this browser only: `goy.ui.glass` = `off` | `soft`.
 * Only a saved `off` turns it off; anything else (missing, unknown, unreadable storage) is the default `soft`. `data-goy-glass` is set on <html> only for `soft`;
 * themes/glass.css does the rest and falls back to solid on the user's transparency, contrast and colour settings.
 */
export type GlassPreference = 'off' | 'soft'

export const GLASS_PREFERENCE_KEY = 'goy.ui.glass'
const ATTRIBUTE = 'data-goy-glass'

export function readGlassPreference(): GlassPreference {
  try {
    return window.localStorage.getItem(GLASS_PREFERENCE_KEY) === 'off' ? 'off' : 'soft'
  } catch {
    return 'soft'
  }
}

export function applyGlassPreference(preference: GlassPreference, root: HTMLElement = document.documentElement): void {
  if (preference === 'soft') root.setAttribute(ATTRIBUTE, 'soft')
  else root.removeAttribute(ATTRIBUTE)
}

/** Saves and applies the choice. A storage failure never blocks it: the look still changes for this page. */
export function writeGlassPreference(preference: GlassPreference): void {
  try {
    window.localStorage.setItem(GLASS_PREFERENCE_KEY, preference)
  } catch {
    // preference only
  }
  applyGlassPreference(preference)
}
