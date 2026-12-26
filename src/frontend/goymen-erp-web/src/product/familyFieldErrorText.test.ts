// The family rule codes the server sends on `familyId` and `references.*` map to their own Turkish words; an unknown
// code still reaches the field with the general message.
import { describe, expect, it } from 'vitest'
import { FIELD_ERROR_FALLBACK, fieldErrorText } from './productText'

describe('fieldErrorText for family codes', () => {
  it('names the family rule-set and activation refusals in their own words', () => {
    expect(fieldErrorText('family_rule_set_unavailable')).toBe('Bu kartın ailesi bu işlemde kullanılamıyor; ürün ailesini kontrol edin.')
    expect(fieldErrorText('product_family_required_for_activation')).toBe('Stoklu gruptaki kart, ailesi atanmadan aktif yapılamaz.')
    expect(fieldErrorText('family_measures_contradict')).toBe('Bu ölçü kartın diğer ölçüleriyle uyuşmuyor; ölçüleri kontrol edin.')
    expect(fieldErrorText('product_technical_duplicate')).toBe('Aynı ölçü, boy ve kalitede aktif bir kart var; o kartı kullanın.')
  })

  it('keeps the general message for a code it does not know', () => {
    expect(fieldErrorText('sentetik_bilinmeyen_kod')).toBe(FIELD_ERROR_FALLBACK)
  })
})
