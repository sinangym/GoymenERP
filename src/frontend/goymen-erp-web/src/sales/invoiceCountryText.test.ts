import { describe, expect, it } from 'vitest'
import { SALES_PROBLEM_CODE } from './contract'
import { problemCodeText } from './salesText'

describe('SAT-D540 customer country refusals', () => {
  it('tells the user which of the three cases stopped the invoice', () => {
    const texts = [
      SALES_PROBLEM_CODE.invoiceExportCustomerBlocked,
      SALES_PROBLEM_CODE.invoiceCustomerCountryMissing,
      SALES_PROBLEM_CODE.invoiceCustomerCountryUnreadable,
    ].map((code) => problemCodeText(code))

    expect(new Set(texts).size).toBe(3)
    expect(texts[0]).toContain('Yurt dışı')
  })
})
