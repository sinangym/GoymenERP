import { describe, expect, it } from 'vitest'
import { matchRoutes } from 'react-router'
import {
  CARI_OPENING_APPROVE_CAPABILITY,
  CARI_OPENING_PREPARE_CAPABILITY,
  CARI_OPENING_ROUTE,
  cariOpeningBatchStatusPath,
} from '../cari/openingBatchRoute'
import { NAV_CAPABILITIES } from './AppShell'
import { CAPABILITY, CAPABILITY_NAV_LABEL, CAPABILITY_ROUTE } from './capabilities'
import { NAV_GROUPS, placedEntries } from './navigation'
import { shellRoutes } from './router'

/**
 * P2-c (YOL-D51): the shell mirrors the Counterparty provider 1.10 declarations exactly (capability id, route), mounts the
 * preparer's upload and stored batch under the prepare capability and the approver's queue under its own, and draws each
 * once, in Ayarlar's "İlk kurulum ve veri aktarımı" section after the opening stock entries.
 */
describe('shell ↔ Cari opening batch contract', () => {
  const capabilityOf = (path: string) =>
    (matchRoutes(shellRoutes, path)?.at(-1)?.route.element as { props?: { capability?: string } } | undefined)?.props?.capability

  it('mirrors the provider ids and routes and draws one entry each after the opening stock', () => {
    expect(CAPABILITY.cariOpeningBatchesPrepare).toBe(CARI_OPENING_PREPARE_CAPABILITY)
    expect(CAPABILITY.cariOpeningBatchesApprove).toBe(CARI_OPENING_APPROVE_CAPABILITY)
    expect(CAPABILITY_ROUTE[CAPABILITY.cariOpeningBatchesPrepare]).toBe(CARI_OPENING_ROUTE.home)
    expect(CAPABILITY_ROUTE[CAPABILITY.cariOpeningBatchesApprove]).toBe(CARI_OPENING_ROUTE.approvals)
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.cariOpeningBatchesPrepare]).toBe('Cari açılış dosyası')
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.cariOpeningBatchesApprove]).toBe('Cari açılış onayları')
    for (const id of [CARI_OPENING_PREPARE_CAPABILITY, CARI_OPENING_APPROVE_CAPABILITY]) {
      expect(NAV_CAPABILITIES.filter((item) => item === id)).toHaveLength(1)
      expect(NAV_GROUPS.filter((group) => placedEntries(group).includes(id)).map((group) => group.id)).toEqual(['settings'])
    }
    expect(NAV_GROUPS.find((group) => group.id === 'cari')?.entries).not.toContain(CARI_OPENING_PREPARE_CAPABILITY)
  })

  it('never reads acilis as a party id and gates each route on its own capability', () => {
    const home = matchRoutes(shellRoutes, CARI_OPENING_ROUTE.home)?.at(-1)
    expect(home?.route.path).toBe(CARI_OPENING_ROUTE.home.slice(1))
    expect(home?.params.partyId).toBeUndefined()
    expect(capabilityOf(CARI_OPENING_ROUTE.home)).toBe(CARI_OPENING_PREPARE_CAPABILITY)
    const status = matchRoutes(shellRoutes, cariOpeningBatchStatusPath('BATCH-1'))?.at(-1)
    expect(status?.params.batchId).toBe('BATCH-1')
    expect(status?.params.partyId).toBeUndefined()
    expect(capabilityOf(cariOpeningBatchStatusPath('BATCH-1'))).toBe(CARI_OPENING_PREPARE_CAPABILITY)
    // The approver's queue needs only the approve name, never the preparer's.
    expect(matchRoutes(shellRoutes, CARI_OPENING_ROUTE.approvals)?.at(-1)?.params.partyId).toBeUndefined()
    expect(capabilityOf(CARI_OPENING_ROUTE.approvals)).toBe(CARI_OPENING_APPROVE_CAPABILITY)
    // An ordinary party id still reaches the Cari detail.
    expect(capabilityOf('/cari/PARTY-1')).toBe(CAPABILITY.cariPartiesDetail)
  })
})
