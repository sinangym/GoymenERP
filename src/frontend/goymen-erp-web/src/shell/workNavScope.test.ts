// Menü dilimi 6a: Bildirimlerim is a single-company page. In a group-wide scope it is not drawn, and Çalışma Merkezi
// still shows the entries the actor is granted (here Onaylarım).
import { describe, expect, it } from 'vitest'
import { fixtureContext } from './fixtures'
import { drawnGroups } from './navEntries'
import { NAV_GROUPS } from './navigation'
import { initialShellState, type ShellState } from './shellState'
import { WORK_NAV_PATH } from '../work/workNav'

const COMPANY = 'aaaaaaaa-0000-0000-0000-00000000000b'
const APPROVE = 'logistics.plan-excess.work-decision'

function stateIn(scopeMode: 'single' | 'group'): ShellState {
  return { ...initialShellState, phase: 'idle', activeContext: { ...fixtureContext(COMPANY, 'sentetik-gen', [APPROVE]), scopeMode } }
}

const workPaths = (state: ShellState) =>
  drawnGroups(state).find((group) => group.id === 'work')?.leaves.map((leaf) => leaf.path) ?? []

describe('Bildirimlerim follows the single-company scope', () => {
  it('is drawn next to Onaylarım in a single-company scope', () => {
    expect(workPaths(stateIn('single'))).toEqual([WORK_NAV_PATH.approvals, WORK_NAV_PATH.notifications])
  })

  it('is not drawn in a group-wide scope; Onaylarım still is', () => {
    expect(workPaths(stateIn('group'))).toEqual([WORK_NAV_PATH.approvals])
  })

  it('never draws Çalışma Merkezi from Bildirimlerim alone', () => {
    const empty: ShellState = { ...initialShellState, phase: 'idle', activeContext: fixtureContext(COMPANY, 'sentetik-gen', []) }
    expect(drawnGroups(empty).find((group) => group.id === 'work')).toBeUndefined()
  })
})

describe('Çalışma Merkezi subheadings', () => {
  it('the legal deadlines and work rules sit under their own subheading, not under "Görevler ve bildirimler"', () => {
    const work = NAV_GROUPS.find((group) => group.id === 'work')
    expect(work?.subheadings?.['settings.legal-deadlines.read']).toBe('Süreler ve kurallar')
    const entries = work?.entries ?? []
    expect(entries.indexOf('settings.legal-deadlines.read')).toBeGreaterThan(entries.indexOf('work.nav.notifications'))
    expect(entries.indexOf('work.delegations.manage')).toBeGreaterThan(entries.indexOf('settings.legal-deadlines.read'))
  })
})
