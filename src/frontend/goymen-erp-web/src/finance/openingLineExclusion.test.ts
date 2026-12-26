import { describe, expect, it } from 'vitest'
import { instrumentOpeningIssueText, instrumentOpeningFieldText } from './InstrumentOpeningBatchText'
import { openItemOpeningFieldText, openItemOpeningIssueText } from './OpenItemOpeningBatchText'
import { decodeOpeningLineExclusion, openingLineExclusionText } from './openingLineExclusion'

const exclusion = { reason: 'SENTETIK açılışta vardı', excludedBy: 'sentetik-onaylayan', excludedAtUtc: '2027-01-10T21:30:00+00:00' }

describe('an opening line taken out by the approver', () => {
  it('shows its reason, person and Istanbul day', () => {
    const decoded = decodeOpeningLineExclusion(exclusion, 'Excluded')
    expect(decoded).toEqual(exclusion)
    const text = openingLineExclusionText(decoded!)
    expect(text).toContain('Çıkarıldı: SENTETIK açılışta vardı (sentetik-onaylayan, ')
    // 21:30 UTC is already the next day in Istanbul.
    expect(text).toContain('11.01.2027 00:30')
  })

  it('is absent on a line that was not taken out', () => {
    expect(decodeOpeningLineExclusion(null, 'Pending')).toBeNull()
    expect(decodeOpeningLineExclusion(null, 'Excluded')).toBeNull()
  })

  it.each([
    [undefined, 'Excluded'], ['metin', 'Excluded'], [[], 'Excluded'], [{ ...exclusion, extra: 1 }, 'Excluded'],
    [{ ...exclusion, reason: ' ' }, 'Excluded'], [{ ...exclusion, excludedBy: null }, 'Excluded'],
    [{ ...exclusion, excludedAtUtc: '2027-01-10' }, 'Excluded'], [{ reason: 'x', excludedBy: 'y' }, 'Excluded'],
    [exclusion, 'Applied'], [exclusion, 'Pending'],
  ])('refuses an unreadable answer %#', (value, state) => {
    expect(decodeOpeningLineExclusion(value, state)).toBeUndefined()
  })

  it('names a line that waits for its ledger day in both file screens', () => {
    for (const field of [openItemOpeningFieldText, instrumentOpeningFieldText]) expect(field('ledgerOn')).toBe('Defter günü')
    for (const code of ['opening_ledger_decision_required', 'opening_ledger_period_not_open', 'opening_ledger_day_not_after_cutoff'])
      for (const text of [openItemOpeningIssueText, instrumentOpeningIssueText]) expect(text(code)).not.toBe(code)
  })
})
