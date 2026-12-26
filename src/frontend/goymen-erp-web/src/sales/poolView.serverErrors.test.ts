/**
 * SAT-D541 on the quote create (S-01): the server's line rule codes read in the order form's own Turkish words on the line's row
 * (`lines[i]`), never as the generic server field error; an unknown code keeps the generic text.
 */
import { describe, expect, it } from 'vitest'
import { poolLineRowId } from './poolForm'
import { POOL_TEXT } from './poolText'
import { serverFieldErrors } from './poolView'
import { createFieldErrorText } from './salesText'

describe('quote create server field errors', () => {
  it('names a price unit that is not the order unit on the line, in Turkish', () => {
    const errors = serverFieldErrors({ errors: [{ field: 'lines[0]', code: 'sales_price_unit_not_order_unit' }] }, [{ lineId: 'line-1' }])
    expect(errors[poolLineRowId('line-1')]).toBe(createFieldErrorText('sales_price_unit_not_order_unit'))
    expect(errors[poolLineRowId('line-1')]).toContain('sipariş birimi')
  })

  it('keeps the generic text for a code it does not know', () => {
    const errors = serverFieldErrors({ errors: [{ field: 'lines[0]', code: 'sales_unknown_rule' }] }, [{ lineId: 'line-1' }])
    expect(errors[poolLineRowId('line-1')]).toBe(POOL_TEXT.form.serverFieldError)
  })
})
