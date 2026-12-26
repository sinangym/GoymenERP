/** ASSUMPTION-GECDEVIR-1: the "Geç devir son günü" section of `/ayarlar/finans-acilis-donemi`, real shell + stubbed fetch (SENTETIK). */

import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { COMPANY_A, COMPANY_B, commands, installFetch, json, noContent, problem, renderAt } from './testHarness'
import { SETTINGS_CAPABILITY } from './capabilities'
import { decodeFinanceOpeningLateTransfer, isLastDay } from './financeOpeningLateTransferContract'
import { FINANCE_OPENING_LATE_TRANSFER_TEXT as T } from './financeOpeningLateTransferText'
import { FINANCE_OPENING_PERIOD_TEXT } from './financeOpeningPeriodText'

const BASE = '/settings/company-policies/finance-opening-late-transfer-last-day'
const PERIOD = '/settings/company-policies/finance-opening-period'
const PATH = '/ayarlar/finans-acilis-donemi'
const decided = () => ({ companyId: COMPANY_A, lastDay: '2027-01-15', decidedDefaultLastDay: '2027-01-15', version: '0', versions: [] as unknown[] })
const recorded = () => ({
  companyId: COMPANY_A, lastDay: '2027-01-10', decidedDefaultLastDay: '2027-01-15', version: '1', versions: [
    { version: '1', lastDay: '2027-01-10', recordedBy: 'SENTETIK Yönetici', recordedAtUtc: '2026-12-24T07:00:00+00:00', reason: 'SENTETIK erken' },
  ] as unknown[],
})

afterEach(() => { cleanup(); vi.unstubAllGlobals(); vi.restoreAllMocks() })

function serve(lastDay: (url: string, init: RequestInit | undefined) => Response | Promise<Response> | undefined) {
  return installFetch({ capabilities: [SETTINGS_CAPABILITY.financeOpeningPeriod], respond: (url, init) => {
    if (url.endsWith(PERIOD)) return json({ companyId: COMPANY_A, state: 1, version: '1', versions: [
      { version: '1', open: true, recordedBy: 'SENTETIK', recordedAtUtc: '2026-12-01T10:00:00Z', reason: 'SENTETIK' }] })
    return lastDay(url, init)
  } })
}
const section = () => screen.findByTestId('finance-opening-late-transfer')

describe('decodeFinanceOpeningLateTransfer', () => {
  it('accepts the decided default and a recorded version', () => {
    expect(decodeFinanceOpeningLateTransfer(decided(), COMPANY_A)?.lastDay).toBe('2027-01-15')
    expect(decodeFinanceOpeningLateTransfer(recorded(), COMPANY_A)?.versions[0]?.lastDay).toBe('2027-01-10')
  })

  it.each([
    ['an extra member', { ...decided(), extra: 1 }],
    ['a missing member', Object.fromEntries(Object.entries(decided()).filter(([name]) => name !== 'decidedDefaultLastDay'))],
    ['another company', { ...decided(), companyId: COMPANY_B }],
    ['version 0 off the default', { ...decided(), lastDay: '2027-01-20' }],
    ['version 0 with history', { ...decided(), versions: recorded().versions }],
    ['a day not in force', { ...recorded(), lastDay: '2027-01-11' }],
    ['an impossible day', { ...recorded(), lastDay: '2027-02-30', versions: [{ ...(recorded().versions[0] as object), lastDay: '2027-02-30' }] }],
    ['a day outside the bounds', { ...recorded(), lastDay: '2031-01-01', versions: [{ ...(recorded().versions[0] as object), lastDay: '2031-01-01' }] }],
    ['a history row without its reason', { ...recorded(), versions: [{ ...(recorded().versions[0] as object), reason: ' ' }] }],
    ['an instant as the day', { ...recorded(), lastDay: '2027-01-10T00:00:00Z' }],
  ])('refuses %s', (_, raw) => {
    expect(decodeFinanceOpeningLateTransfer(raw, COMPANY_A)).toBeNull()
  })

  it('reads only real days within 01.01.2026–31.12.2030', () => {
    expect([isLastDay('2026-01-01'), isLastDay('2030-12-31'), isLastDay('2025-12-31'), isLastDay('2028-02-29'), isLastDay('2027-02-29')])
      .toEqual([true, true, false, true, false])
  })
})

describe('/ayarlar/finans-acilis-donemi — geç devir son günü', () => {
  it('shows the decided default with no history and saves an earlier day with the expected version, a reason and an Idempotency-Key', async () => {
    let saved = false
    const calls = serve((url, init) => {
      if (url.endsWith(`${BASE}/versions`) && init?.method === 'POST') { saved = true; return noContent() }
      if (url.endsWith(BASE)) return json(saved ? recorded() : decided())
      return undefined
    })
    renderAt(PATH)
    const lastDay = await section()
    await waitFor(() => expect(lastDay.textContent).toContain(`${T.current}: 15.01.2027 (${T.decidedDefault})`))
    expect(within(lastDay).getByText(T.empty)).toBeTruthy()
    const user = userEvent.setup()
    await user.click(within(lastDay).getByRole('button', { name: T.edit }))
    // Nothing is preselected; without a valid day nothing can be sent.
    const input = within(lastDay).getByLabelText(T.newValue) as HTMLInputElement
    expect(input.value).toBe('')
    await user.type(within(lastDay).getByLabelText(T.reason), 'SENTETIK erken kapanış')
    expect(within(lastDay).getByRole('button', { name: T.save })).toHaveProperty('disabled', true)
    fireEvent.change(input, { target: { value: '2027-01-10' } })
    expect(within(lastDay).getByLabelText(T.preview).textContent).toContain('15.01.2027 → 10.01.2027')
    expect(within(lastDay).getByLabelText(T.preview).textContent).toContain(T.effect)
    await user.click(within(lastDay).getByRole('button', { name: T.save }))
    expect(await within(lastDay).findByText(T.saved)).toBeTruthy()
    await waitFor(() => expect(lastDay.textContent).toContain(`${T.current}: 10.01.2027`))
    expect(within(lastDay).getByRole('table', { name: T.history }).textContent).toContain('SENTETIK Yönetici')
    const sent = commands(calls)
    expect(sent).toHaveLength(1)
    expect(sent[0].url).toBe(`/api/v1${BASE}/versions`)
    expect(sent[0].body).toEqual({ expectedVersion: '0', lastDay: '2027-01-10', reason: 'SENTETIK erken kapanış' })
    expect(sent[0].headers['Idempotency-Key']).toBeTruthy()
    expect(sent[0].headers['X-Company-Id']).toBe(COMPANY_A)
  })

  it('keeps the same key and payload after an unknown outcome and reports a version conflict (409)', async () => {
    let posts = 0
    const calls = serve((url, init) => {
      if (url.endsWith(`${BASE}/versions`) && init?.method === 'POST') {
        posts += 1
        return posts === 1 ? problem(503) : problem(409, { code: 'settings_company_policy_version_conflict' })
      }
      if (url.endsWith(BASE)) return json(decided())
      return undefined
    })
    renderAt(PATH)
    const lastDay = await section()
    const user = userEvent.setup()
    await user.click(await within(lastDay).findByRole('button', { name: T.edit }))
    fireEvent.change(within(lastDay).getByLabelText(T.newValue), { target: { value: '2027-01-31' } })
    await user.type(within(lastDay).getByLabelText(T.reason), 'SENTETIK geç')
    await user.click(within(lastDay).getByRole('button', { name: T.save }))
    expect(await within(lastDay).findByRole('alert')).toHaveProperty('textContent', T.unknown)
    await user.click(within(lastDay).getByRole('button', { name: T.retry }))
    expect(await within(lastDay).findByText(T.conflict)).toBeTruthy()
    const sent = commands(calls)
    expect(sent).toHaveLength(2)
    expect(sent[1].body).toEqual(sent[0].body)
    expect(sent[1].headers['Idempotency-Key']).toBe(sent[0].headers['Idempotency-Key'])
  })

  it('shows the loading state while the read is pending', async () => {
    serve((url) => url.endsWith(BASE) ? new Promise<Response>(() => undefined) : undefined)
    renderAt(PATH)
    const lastDay = await section()
    await waitFor(() => expect(lastDay.querySelector('[data-state="initial-loading"]')).not.toBeNull())
  })

  it.each([
    ['service-unavailable', () => problem(503)],
    ['malformed-response', () => json({ companyId: COMPANY_A })],
  ])('shows the %s state without hiding the opening period', async (kind, served) => {
    serve((url) => url.endsWith(BASE) ? served() : undefined)
    renderAt(PATH)
    const lastDay = await section()
    await waitFor(() => expect(lastDay.querySelector(`[data-state="${kind}"]`)).not.toBeNull())
    expect(await screen.findByText(`${FINANCE_OPENING_PERIOD_TEXT.state}: ${FINANCE_OPENING_PERIOD_TEXT.open}`)).toBeTruthy()
  })
})
