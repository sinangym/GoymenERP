/** KIM-D74: manual creation takes either the domestic VKN/TCKN or the foreign identity (country + optional number), never both. */
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { cleanup, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ALL_CARI_CAPABILITIES, CHAIN, LEGAL_NAME, PARTY, installFetch, json, mutationView, renderAt } from './commandPageHarness'
import { CAPABILITY } from '../shell/capabilities'
import { resetPendingTaxIdentityAttempts } from './pendingTaxIdentityAttempt'
import { validateCreateForm } from './createForm'

const CAPS = ALL_CARI_CAPABILITIES.filter((c) => c !== CAPABILITY.cariPartiesDetail && c !== CAPABILITY.cariAccountsLink)

beforeEach(() => vi.stubGlobal('navigator', { onLine: true }))
afterEach(() => { cleanup(); resetPendingTaxIdentityAttempts(); vi.unstubAllGlobals(); vi.restoreAllMocks() })

async function fill(user: ReturnType<typeof userEvent.setup>) {
  await screen.findByRole('heading', { name: 'Yeni Cari' }, CHAIN)
  await user.selectOptions(screen.getByLabelText('Cari türü'), '1')
  await user.type(screen.getByLabelText('Hukuki ad'), LEGAL_NAME)
  await user.click(screen.getByRole('checkbox', { name: 'Müşteri' }))
}
function foreignProbe(duplicates: unknown[]) {
  const native = globalThis.fetch
  const calls: unknown[] = []
  vi.stubGlobal('fetch', vi.fn((input: RequestInfo | URL, init?: RequestInit) => {
    if (String(input).endsWith('/counterparties/foreign-tax-identity/duplicates')) {
      calls.push(JSON.parse(String(init?.body)))
      return Promise.resolve(json({ countryCode: 'DE', taxNumber: 'DE123456789', duplicates }))
    }
    return native(input, init)
  }))
  return calls
}

describe('KIM-D74 form validation', () => {
  it('sends only the foreign pair when foreign is chosen, even if a domestic number was typed before', () => {
    const result = validateCreateForm({ kind: 1, legalName: 'A', tradeName: '', roles: 0, taxIdentityNumber: '1234567890',
      identityKind: 'foreign', foreignCountry: 'de', foreignNumber: ' DE123456789 ' })
    expect(result.ok).toBe(true)
    if (!result.ok) return
    expect(result.payload.taxIdentityNumber).toBeUndefined()
    expect(result.payload.foreignTaxCountryCode).toBe('DE')
    expect(result.payload.foreignTaxNumber).toBe('DE123456789')
  })
  it('refuses a foreign number without a country', () => {
    const result = validateCreateForm({ kind: 1, legalName: 'A', tradeName: '', roles: 0, identityKind: 'foreign', foreignCountry: '', foreignNumber: 'X1' })
    expect(result.ok).toBe(false)
    if (result.ok) return
    expect(result.errors.foreignCountry).toBeTruthy()
  })
})

describe('KIM-D74 create screen', () => {
  it('a foreign country alone creates atomically without a duplicate probe', async () => {
    const user = userEvent.setup()
    const log = installFetch({ capabilities: CAPS, create: () => json(mutationView({ version: '2' }), 201) })
    const probes = foreignProbe([])
    renderAt('/cari/yeni'); await fill(user)
    await user.click(screen.getByRole('radio', { name: 'Yurt dışı (ülke + numara)' }))
    expect(screen.queryByLabelText('VKN / TCKN (isteğe bağlı)')).toBeNull()
    await user.type(screen.getByLabelText('Ülke kodu (iki harf)'), 'de')
    await user.click(screen.getByRole('button', { name: 'Cari oluştur' }))
    await waitFor(() => expect(log.creates()).toHaveLength(1))
    expect(log.creates()[0].body).toMatchObject({ foreignTaxCountryCode: 'DE' })
    expect(log.creates()[0].body).not.toHaveProperty('taxIdentityNumber')
    expect(log.creates()[0].body).not.toHaveProperty('foreignTaxNumber')
    expect(probes).toHaveLength(0)
  })
  it('the same country + number on another card warns first, and the confirmed second submit creates', async () => {
    const user = userEvent.setup()
    const log = installFetch({ capabilities: CAPS, create: () => json(mutationView({ version: '2' }), 201) })
    const probes = foreignProbe([{ partyId: PARTY, code: 'C-1', legalName: 'Mevcut yurt dışı cari', accountIsActive: true }])
    renderAt('/cari/yeni'); await fill(user)
    await user.click(screen.getByRole('radio', { name: 'Yurt dışı (ülke + numara)' }))
    await user.type(screen.getByLabelText('Ülke kodu (iki harf)'), 'DE')
    await user.type(screen.getByLabelText('Yurt dışı vergi numarası (isteğe bağlı)'), 'DE123456789')
    await user.click(screen.getByRole('button', { name: 'Cari oluştur' }))
    expect(await screen.findByText(/Mevcut yurt dışı cari/)).toBeTruthy()
    expect(log.creates()).toHaveLength(0)
    expect(probes).toEqual([{ countryCode: 'DE', taxNumber: 'DE123456789' }])
    await user.click(screen.getByRole('button', { name: 'Uyarıya rağmen cari oluştur' }))
    await waitFor(() => expect(log.creates()).toHaveLength(1))
    expect(log.creates()[0].body).toMatchObject({ foreignTaxCountryCode: 'DE', foreignTaxNumber: 'DE123456789' })
  })
})
