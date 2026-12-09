// Menü dilimi 6b (KLN-D125): where the moved entries sit, and which group a moved route highlights. A move back would
// turn this red.
import { describe, expect, it } from 'vitest'
import { CAPABILITY, CAPABILITY_ROUTE } from './capabilities'
import { fixtureContext } from './fixtures'
import { activeGroupOf } from './activeGroup'
import { drawnGroups } from './navEntries'
import { NAV_GROUPS, SETTINGS_CATEGORIES } from './navigation'
import { initialShellState, type ShellState } from './shellState'

const COMPANY = 'aaaaaaaa-0000-0000-0000-00000000000c'
const MOVED = [
  { capability: CAPABILITY.financeCreditLimitsList, group: 'cari', subheading: 'Risk' },
  { capability: CAPABILITY.financeCollateralsList, group: 'cari', subheading: undefined },
  { capability: CAPABILITY.purchasingUnorderedAcceptanceRecord, group: 'stock-logistics', subheading: undefined },
] as const

const groupOf = (capability: string) => NAV_GROUPS.filter((group) => (group.entries as readonly string[]).includes(capability))

describe('KLN-D125 placements', () => {
  it('the opening balances close the "İlk kurulum ve veri aktarımı" category of Ayarlar (menü dilimi 6d)', () => {
    const holding = SETTINGS_CATEGORIES.filter((category) => category.entries.includes(CAPABILITY.financeOpeningBalancesList))
    expect(holding.map((category) => category.id)).toEqual(['setup'])
    expect(holding[0].entries.at(-1)).toBe(CAPABILITY.financeOpeningBalancesList)
    expect(groupOf(CAPABILITY.financeOpeningBalancesList)).toEqual([])
  })

  it('each moved entry sits in exactly its new group', () => {
    for (const { capability, group } of MOVED) {
      expect(groupOf(capability).map((g) => g.id), capability).toEqual([group])
    }
  })

  it('credit limits open the "Risk" subheading of Cari, collaterals follow right after', () => {
    const cari = NAV_GROUPS.find((group) => group.id === 'cari')
    expect(cari?.subheadings?.[CAPABILITY.financeCreditLimitsList]).toBe('Risk')
    const entries = (cari?.entries ?? []) as readonly string[]
    expect(entries.indexOf(CAPABILITY.financeCollateralsList)).toBe(entries.indexOf(CAPABILITY.financeCreditLimitsList) + 1)
  })

  it('a moved route highlights its new group', () => {
    const state: ShellState = {
      ...initialShellState,
      phase: 'idle',
      activeContext: fixtureContext(COMPANY, 'sentetik-gen', MOVED.map((m) => m.capability)),
    }
    const groups = drawnGroups(state)
    for (const { capability, group } of MOVED) {
      expect(activeGroupOf(groups, CAPABILITY_ROUTE[capability]), capability).toBe(group)
    }
  })
})
