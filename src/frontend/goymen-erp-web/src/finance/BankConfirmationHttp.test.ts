import { afterEach, describe, expect, it, vi } from 'vitest'
import { decideConfirmation } from './BankConfirmationHttp'
import { BANK_CONFIRMATION_TEXT as T } from './BankConfirmationText'

const COMPANY = '44444444-4444-4444-8444-444444444444'
const ID = '11111111-1111-4111-8111-111111111111'
const json = (status: number, body: unknown, type = 'application/json') =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': type } })
const decide = (key: string) => decideConfirmation(COMPANY, key, { confirmationId: ID, expectedVersion: '1', confirm: true, reason: null })
const ruleRefusal = { outcome: 'Denied', resource: null, code: 'finance_bank_confirmation_actor_excluded', replayed: false,
  originalCorrelationId: null }

describe('bank confirmation commands (S02 final head)', () => {
  afterEach(() => { vi.unstubAllGlobals() })

  it('answers the two-person rule refusal (422, Denied) with its code and keeps a missing permission (403) a refusal', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => json(422, ruleRefusal)))
    expect(await decide('k1')).toEqual({ kind: 'answered', result: ruleRefusal })
    expect(T.codes.finance_bank_confirmation_actor_excluded)
      .toBe('Bu hareketi hazırlayan, onaylayan veya numarasını giren kişi banka teyidini veremez.')

    // A Denied answer with another code, or with 200, is not this contract.
    vi.stubGlobal('fetch', vi.fn(async () => json(422, { ...ruleRefusal, code: 'other' })))
    expect(await decide('k2')).toEqual({ kind: 'unknown' })
    vi.stubGlobal('fetch', vi.fn(async () => json(200, ruleRefusal)))
    expect(await decide('k3')).toEqual({ kind: 'unknown' })

    vi.stubGlobal('fetch', vi.fn(async () => json(403, { status: 403, code: 'forbidden' }, 'application/problem+json')))
    expect(await decide('k4')).toEqual({ kind: 'refused', status: 403 })
    expect(T.forbidden).toBe('Yetkiniz yok.')
  })
})
