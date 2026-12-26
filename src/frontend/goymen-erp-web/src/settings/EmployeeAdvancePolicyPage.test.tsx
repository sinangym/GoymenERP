import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { COMPANY_A, commands, installFetch, json, noContent, problem, renderAt } from './testHarness'
import { SETTINGS_CAPABILITY } from './capabilities'
import { ADVANCE_POLICY_TEXT as T } from './employeeAdvancePolicyText'
afterEach(() => { cleanup(); vi.unstubAllGlobals(); vi.restoreAllMocks() })
const TRY = '11111111-1111-4111-8111-111111111111'
const READ = '/settings/company-policies/employee-advance'
const currencies = [{ currencyId: TRY, code: 'TRY', displayLabel: 'Türk lirası' }]
describe('İP-15 3b-1 employee advance policy screen (S28.2)', () => {
  it('shows a missing policy, preselects nothing and keeps the same command on an unknown response', async () => {
    let count = 0
    const calls = installFetch({ capabilities: [SETTINGS_CAPABILITY.employeeAdvancePolicy], respond: (url, init) => {
      if (url.endsWith(READ)) return json({ companyId: COMPANY_A, currencyId: null, limit: null, openDays: null, version: '0', history: [], currencies })
      if (url.endsWith(READ + '/versions') && init?.method === 'POST') return ++count === 1 ? problem(503) : noContent({ 'Idempotency-Replayed': 'true' })
      return undefined
    } })
    renderAt('/ayarlar/calisan-avansi')
    const user = userEvent.setup()
    expect(await screen.findByText(T.missing)).toBeTruthy()
    await user.click(screen.getByRole('button', { name: T.edit }))
    expect(screen.getByLabelText(T.currency)).toHaveProperty('value', '')
    expect(screen.getByLabelText(T.limit)).toHaveProperty('value', '')
    expect(screen.getByLabelText(T.openDays)).toHaveProperty('value', '')
    await user.selectOptions(screen.getByLabelText(T.currency), TRY)
    await user.type(screen.getByLabelText(T.limit), '10000')
    await user.type(screen.getByLabelText(T.openDays), '30')
    await user.type(screen.getByLabelText(T.reason), 'SENTETIK avans ayarı')
    await user.click(screen.getByRole('button', { name: T.save }))
    expect(await screen.findByRole('alert')).toHaveProperty('textContent', T.unknown)
    await user.click(screen.getByRole('button', { name: T.retry }))
    await screen.findByText(T.replay)
    const sent = commands(calls)
    expect(sent).toHaveLength(2)
    expect(sent[0].body).toEqual({ expectedVersion: '0', currencyId: TRY, limit: '10000', openDays: 30, reason: 'SENTETIK avans ayarı' })
    expect(sent[1].body).toEqual(sent[0].body)
    expect(sent[1].headers['Idempotency-Key']).toBe(sent[0].headers['Idempotency-Key'])
  })

  it('refuses to send a zero, rounded-looking or out-of-range value', async () => {
    const calls = installFetch({ capabilities: [SETTINGS_CAPABILITY.employeeAdvancePolicy], respond: (url) => url.endsWith(READ)
      ? json({ companyId: COMPANY_A, currencyId: null, limit: null, openDays: null, version: '0', history: [], currencies }) : undefined })
    renderAt('/ayarlar/calisan-avansi')
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: T.edit }))
    await user.selectOptions(screen.getByLabelText(T.currency), TRY)
    await user.type(screen.getByLabelText(T.reason), 'SENTETIK')
    for (const [limit, days] of [['0', '30'], ['10000.0', '30'], ['10000', '0'], ['10000', '367'], ['-5', '30']]) {
      await user.clear(screen.getByLabelText(T.limit)); await user.type(screen.getByLabelText(T.limit), limit)
      await user.clear(screen.getByLabelText(T.openDays)); await user.type(screen.getByLabelText(T.openDays), days)
      expect(screen.getByRole('button', { name: T.save })).toHaveProperty('disabled', true)
    }
    expect(commands(calls)).toHaveLength(0)
  })

  it('shows the recorded policy and its history from the server', async () => {
    installFetch({ capabilities: [SETTINGS_CAPABILITY.employeeAdvancePolicy], respond: (url) => url.endsWith(READ) ? json({
      companyId: COMPANY_A, currencyId: TRY, limit: '12500.5', openDays: 30, version: '2', currencies,
      history: [
        { version: '2', currencyId: TRY, limit: '12500.5', openDays: 30, recordedBy: 'SENTETIK', recordedAtUtc: '2026-12-22T10:00:00Z', reason: 'SENTETIK ikinci' },
        { version: '1', currencyId: TRY, limit: '10000', openDays: 30, recordedBy: 'SENTETIK', recordedAtUtc: '2026-12-21T10:00:00Z', reason: 'SENTETIK ilk' },
      ] }) : undefined })
    renderAt('/ayarlar/calisan-avansi')
    expect((await screen.findAllByText('12500.5')).length).toBeGreaterThan(0)
    expect(screen.getByText('SENTETIK ilk')).toBeTruthy()
  })

  it('stays closed without the capability', async () => {
    const calls = installFetch({ capabilities: [], respond: () => undefined })
    renderAt('/ayarlar/calisan-avansi')
    expect((await screen.findAllByText(/bulunamadı|bulunmuyor|erişilemiyor/i)).length).toBeGreaterThan(0)
    expect(calls.some((call) => call.url.endsWith(READ))).toBe(false)
  })
})
