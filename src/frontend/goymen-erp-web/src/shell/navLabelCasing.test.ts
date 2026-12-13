/**
 * Screen review UX-07: menu labels are written in sentence case ("Satış siparişleri", not "Satış
 * Siparişleri"). Only the first word starts with a capital, except words that are always written
 * that way: proper names, abbreviations (a whole word in capitals never matches), the module name after a dash and the
 * "Cari"/"Resmî" terms used as names.
 */
import { describe, expect, it } from 'vitest'
import { CAPABILITY_NAV_LABEL, WORK_NAV_LABEL } from './navigation'

/** Words that keep their capital in the middle of a label. */
const ALWAYS_CAPITALISED = new Set(['Cari', 'Resmî'])

function midLabelCapitals(label: string): string[] {
  // After an em dash the label names a module ("Operasyon işleri — Satın alma"); that name keeps its capital.
  const [head] = label.split(' — ')
  return head
    .split(/\s+/)
    .slice(1)
    .filter((word) => /^\p{Lu}\p{Ll}/u.test(word) && !ALWAYS_CAPITALISED.has(word))
}

describe('Menu labels use sentence case (UX-07)', () => {
  const labels = [...Object.values(CAPABILITY_NAV_LABEL), ...Object.values(WORK_NAV_LABEL)].filter((label) => label !== '')

  it('reads the menu labels', () => {
    expect(labels.length).toBeGreaterThan(50)
  })

  it('no label capitalises a word after the first', () => {
    expect(labels.flatMap((label) => midLabelCapitals(label).map((word) => `${label}: ${word}`))).toEqual([])
  })
})
