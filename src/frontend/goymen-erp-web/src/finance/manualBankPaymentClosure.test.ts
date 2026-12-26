import { describe, expect, it } from 'vitest'
import { decodeManualBankPaymentView } from './manualBankPaymentContract'

const COMPANY = '11111111-1111-4111-8111-111111111111'

function request(overrides: Record<string, unknown> = {}) {
  return {
    id: '22222222-2222-4222-8222-222222222222',
    companyId: COMPANY,
    status: 'Draft',
    linkedDocument: null,
    preparation: {
      partyId: '33333333-3333-4333-8333-333333333333',
      companyAccountId: '44444444-4444-4444-8444-444444444444',
      treasuryAccountId: '55555555-5555-4555-8555-555555555555',
      money: { amount: '1000.00', currencyId: '66666666-6666-4666-8666-666666666666' },
      profile: { profileId: '77777777-7777-4777-8777-777777777777', version: '1' },
      occurredOn: '2026-12-23',
      valueOn: null,
      bankReference: null,
      description: 'SENTETIK iade',
      purpose: 'CustomerAdvanceRefund',
    },
    preparedBy: 'synthetic-maker',
    preparedAtUtc: '2026-12-23T08:00:00Z',
    approvedBy: null,
    approvedAtUtc: null,
    recordedBy: null,
    recordedAtUtc: null,
    bankResultConfirmed: false,
    version: '2',
    ...overrides,
  }
}

describe('Para iadesi iptal / ret: manual payment closure decoder', () => {
  it('reads a draft cancelled by its preparer and an approved one cancelled with a reason', () => {
    const draft = decodeManualBankPaymentView(request({ status: 'Cancelled',
      closure: { closedBy: 'synthetic-maker', closedAtUtc: '2026-12-23T09:00:00Z', reason: null } }), COMPANY)
    expect(draft.ok && draft.value.closure?.closedBy).toBe('synthetic-maker')
    const approved = decodeManualBankPaymentView(request({ status: 'Cancelled', approvedBy: 'synthetic-checker',
      approvedAtUtc: '2026-12-23T08:30:00Z',
      closure: { closedBy: 'synthetic-maker', closedAtUtc: '2026-12-23T09:00:00Z', reason: 'SENTETIK talimat yok' } }), COMPANY)
    expect(approved.ok).toBe(true)
  })

  it('reads a draft rejected by another person with a reason', () => {
    const rejected = decodeManualBankPaymentView(request({ status: 'Rejected',
      closure: { closedBy: 'synthetic-checker', closedAtUtc: '2026-12-23T09:00:00Z', reason: 'SENTETIK yanlış cari' } }), COMPANY)
    expect(rejected.ok && rejected.value.status).toBe('Rejected')
  })

  it('refuses a closure that breaks the rules: missing, by the wrong person, without a reason, or on an open request', () => {
    const bad = [
      request({ status: 'Cancelled' }),
      request({ status: 'Cancelled', closure: { closedBy: 'synthetic-checker', closedAtUtc: '2026-12-23T09:00:00Z', reason: null } }),
      request({ status: 'Cancelled', approvedBy: 'synthetic-checker', approvedAtUtc: '2026-12-23T08:30:00Z',
        closure: { closedBy: 'synthetic-maker', closedAtUtc: '2026-12-23T09:00:00Z', reason: null } }),
      request({ status: 'Rejected', closure: { closedBy: 'synthetic-maker', closedAtUtc: '2026-12-23T09:00:00Z', reason: 'x' } }),
      request({ status: 'Rejected', closure: { closedBy: 'synthetic-checker', closedAtUtc: '2026-12-23T09:00:00Z', reason: null } }),
      request({ closure: { closedBy: 'synthetic-maker', closedAtUtc: '2026-12-23T09:00:00Z', reason: null } }),
      request({ status: 'Cancelled', closure: { closedBy: 'synthetic-maker', closedAtUtc: '2026-12-23T09:00:00Z', reason: '  ' } }),
    ]
    for (const value of bad) expect(decodeManualBankPaymentView(value, COMPANY).ok).toBe(false)
  })
})
