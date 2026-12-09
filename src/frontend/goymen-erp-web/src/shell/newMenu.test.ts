// Menü dilimi 6c: "+ Yeni" offers nothing while the capability snapshot is unresolved, and only granted create screens
// once it is (KLN-D126: never the customer return).
import { describe, expect, it } from 'vitest'
import { CAPABILITY, CAPABILITY_ROUTE } from './capabilities'
import { fixtureContext } from './fixtures'
import { newMenuItems } from './newMenu'
import { initialShellState, type ShellState } from './shellState'

const COMPANY = 'aaaaaaaa-0000-0000-0000-00000000000d'
const CREATES = [CAPABILITY.cariPartiesCreate, CAPABILITY.salesDraftsCreate, CAPABILITY.salesCustomerReturnsCreate]

const bound = (generation: string | null): ShellState =>
  ({ ...initialShellState, phase: 'idle', activeContext: fixtureContext(COMPANY, generation, CREATES) })

describe('newMenuItems', () => {
  it('is empty before any context is bound', () => {
    expect(newMenuItems(initialShellState)).toEqual([])
  })

  it('is empty while the capability snapshot has no generation (fail-closed), even with create capabilities listed', () => {
    expect(newMenuItems(bound(null))).toEqual([])
  })

  it('lists only the granted create screens once resolved, never the customer return', () => {
    expect(newMenuItems(bound('sentetik-gen')).map((item) => item.path)).toEqual([
      CAPABILITY_ROUTE[CAPABILITY.cariPartiesCreate],
      CAPABILITY_ROUTE[CAPABILITY.salesDraftsCreate],
    ])
  })
})
