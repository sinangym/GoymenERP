/**
 * Screen review UX-07: menu labels are written in sentence case ("Satış siparişleri", not "Satış
 * Siparişleri"). Only the first word starts with a capital; an abbreviation written in capitals
 * (KDV, SMM) never matches, and the module name after an em dash keeps its capital. The menu group headings
 * ("Finans & Hazine", "Satın Alma") are module names and are not covered.
 */
import { describe, expect, it } from 'vitest'
import { CAPABILITY_NAV_LABEL, SETTINGS_CATEGORIES, WORK_AREA_HUBS, WORK_NAV_LABEL } from './navigation'

function midLabelCapitals(label: string): string[] {
  // After an em dash the label names a module ("Operasyon işleri — Satın alma"); that name keeps its capital.
  const [head] = label.split(' — ')
  return head
    .split(/\s+/)
    .slice(1)
    .filter((word) => /^\p{Lu}\p{Ll}/u.test(word))
}

describe('Menu labels use sentence case (UX-07)', () => {
  const labels = [
    ...Object.values(CAPABILITY_NAV_LABEL),
    ...Object.values(WORK_NAV_LABEL),
    ...[...SETTINGS_CATEGORIES, ...WORK_AREA_HUBS].map((hub) => hub.label),
  ].filter((label) => label !== '')

  it('reads the menu labels', () => {
    expect(labels.length).toBeGreaterThan(50)
  })

  it('no label capitalises a word after the first', () => {
    expect(labels.flatMap((label) => midLabelCapitals(label).map((word) => `${label}: ${word}`))).toEqual([])
  })
})
