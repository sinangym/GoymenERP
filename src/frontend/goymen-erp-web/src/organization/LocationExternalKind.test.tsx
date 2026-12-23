/** K04-2 — the kind of an external warehouse on its card. Fixtures through the real shell; not real-API acceptance. SENTETIK. */
import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ORGANIZATION_CAPABILITY } from './capabilities'
import { decodeExternalKindChanges, decodeLocation } from './contract'
import { EXTERNAL_KIND_TEXT as T } from './organizationText'
import { LOC_GAZ, READ_CAPABILITIES, SITE_GAZ, installFetch, json, location, noContent, renderAt } from './testHarness'

const PATH = `/ayarlar/organizasyon/lokasyon/${LOC_GAZ}`
const change = { locationVersion: 2, previousKind: null, kind: 'Storage', changedBy: 'SENTETIK-yetkili', changedAtUtc: '2026-12-23T10:00:00Z', reason: 'SENTETIK depolama' }

function stub(options: { capabilities?: readonly string[]; external?: boolean } = {}) {
  let chosen = false
  return installFetch({
    capabilities: options.capabilities ?? [...READ_CAPABILITIES, ORGANIZATION_CAPABILITY.locationEdit],
    respond: (url, init) => {
      if (init?.method === 'PUT' && url.endsWith(`/organization/locations/${LOC_GAZ}/external-kind`)) { chosen = true; return noContent() }
      if (url.endsWith('/external-kind-changes')) return json(chosen ? [change] : [])
      if (url.includes(`/organization/locations/${LOC_GAZ}`)) return json(location(LOC_GAZ, SITE_GAZ, 'SYN-DIS', 'Dış depo',
        { isExternal: options.external ?? true, version: chosen ? 2 : 1, ...(chosen ? { externalKind: 'Storage' } : {}) }))
      return undefined
    },
  })
}

afterEach(() => { vi.unstubAllGlobals() })

describe('external warehouse kind (K04-2)', () => {
  it('says that goods wait while no kind is chosen, saves the choice and lists who changed it from what', async () => {
    const recorded = stub()
    renderAt(PATH)
    expect(await screen.findByText(T.undecidedNote)).toBeTruthy()
    await userEvent.click(screen.getByRole('button', { name: T.choose }))
    expect(screen.queryByLabelText('Kod')).toBeNull()
    await userEvent.selectOptions(screen.getByLabelText(T.kind), 'Storage')
    await userEvent.type(screen.getByLabelText('Gerekçe'), 'SENTETIK depolama')
    await userEvent.click(screen.getByRole('button', { name: 'Kaydet' }))

    expect(await screen.findByText('SENTETIK-yetkili')).toBeTruthy()
    expect(screen.queryByText(T.undecidedNote)).toBeNull()
    const row = screen.getByText('SENTETIK-yetkili').closest('tr')!
    expect([...row.querySelectorAll('td')].map((cell) => cell.textContent)).toEqual(
      ['23.12.2026 13:00:00', T.undecided, T.storage, 'SENTETIK-yetkili', 'SENTETIK depolama'])
    expect(recorded.find((request) => request.method === 'PUT')!.body).toEqual({ kind: 'Storage', expectedVersion: '1', reason: 'SENTETIK depolama' })
  })

  it('shows the kind but no choice without the edit right, and neither on an own warehouse', async () => {
    stub({ capabilities: READ_CAPABILITIES })
    renderAt(PATH)
    expect(await screen.findByText(T.undecidedNote)).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.choose })).toBeNull()
    cleanup()
    stub({ external: false })
    renderAt(PATH)
    await screen.findByText('SYN-DIS')
    expect(screen.queryByText(T.kind)).toBeNull()
  })

  it('refuses a kind it does not know', () => {
    const card = location(LOC_GAZ, SITE_GAZ, 'SYN', 'X', { isExternal: true, externalKind: 'Storage' })
    expect(decodeLocation(card)?.externalKind).toBe('Storage')
    expect(decodeLocation({ ...card, externalKind: 'Depot' })).toBeNull()
    expect(decodeLocation({ ...card, isExternal: false })).toBeNull()
    expect(decodeExternalKindChanges([change])).toEqual([change])
    expect(decodeExternalKindChanges([{ ...change, previousKind: 'Storage' }])).toBeNull()
  })
})
