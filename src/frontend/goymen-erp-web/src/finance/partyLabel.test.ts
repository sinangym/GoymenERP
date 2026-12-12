import { describe, expect, it } from 'vitest'
import { financePartyLabel } from './partyLabel'

describe('financePartyLabel', () => {
  it('labels a party as code - legal name, with the trade name in brackets when there is one', () => {
    expect(financePartyLabel({ code: 'CAR-000101', legalName: 'SENTETIK ALFA', tradeName: null })).toBe('CAR-000101 - SENTETIK ALFA')
    expect(financePartyLabel({ code: 'CAR-000101', legalName: 'SENTETIK ALFA', tradeName: 'SENTETIK A' }))
      .toBe('CAR-000101 - SENTETIK ALFA (SENTETIK A)')
  })

  it('treats a blank trade name as none, so the label never ends in empty brackets', () => {
    for (const tradeName of ['', ' ', '\t ']) {
      expect(financePartyLabel({ code: 'CAR-000101', legalName: 'SENTETIK ALFA', tradeName })).toBe('CAR-000101 - SENTETIK ALFA')
    }
  })
})
