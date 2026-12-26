import { describe, expect, it } from 'vitest'

import { openingCutoffChangeCodes, openingCutoffChangeText } from './openingCutoffChangeText'

const refusal = { code: openingCutoffChangeCodes.datedRecords, count: 3, earliestOn: '2027-01-04', latestOn: '2027-01-20' }

describe('openingCutoffChangeText', () => {
  it('names the count and the earliest and latest day of the records in the way', () => {
    const text = openingCutoffChangeText(refusal)
    expect(text).toContain('3 finans kaydı var. En eski kayıt 04.01.2027, en yeni kayıt 20.01.2027.')
  })

  it('names one day once and no day when none was kept', () => {
    expect(openingCutoffChangeText({ ...refusal, count: 1, latestOn: '2027-01-04' })).toContain('Kayıt tarihi: 04.01.2027.')
    expect(openingCutoffChangeText({ ...refusal, earliestOn: null, latestOn: null })).not.toMatch(/En eski|Kayıt tarihi/)
  })

  it('has its own text for approved openings and none for a foreign code', () => {
    expect(openingCutoffChangeText({ code: openingCutoffChangeCodes.approvedOpenings, count: 2, earliestOn: null, latestOn: null })).toContain(
      '2 açılış kaydı mevcut kesim gününe göre onaylandı',
    )
    expect(openingCutoffChangeText({ ...refusal, code: 'baska_kod' })).toBeNull()
  })
})
