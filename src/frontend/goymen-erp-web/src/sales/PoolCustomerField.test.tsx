// #1297 review P3-1: the request/quote customer box never shows empty over a customer that is set (and would be sent).
import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, render, screen } from '@testing-library/react'
import { PoolCustomerField } from './SalesPoolShared'
import { POOL_TEXT } from './poolText'
import type { PoolOptions } from './poolOptions'

afterEach(cleanup)

const OTHER = { partyId: 'p-SENTETIK-1', companyAccountId: 'a-SENTETIK-1', label: 'SENTETIK Başka Cari' }
const options: PoolOptions = {
  loading: false,
  accounts: [OTHER],
  accountsOffer: null,
  accountsUnavailable: null,
  products: null,
  productsUnavailable: null,
}

describe('PoolCustomerField', () => {
  it('names a customer set from outside that no page lists, and keeps it as the value', () => {
    render(
      <PoolCustomerField options={options} partyId="p-SENTETIK-9" companyAccountId="a-SENTETIK-9" error={undefined}
        disabled={false} onSearch={vi.fn()} onChoose={vi.fn()} />,
    )
    const box = screen.getByRole('combobox', { name: POOL_TEXT.form.customer }) as HTMLInputElement
    expect(box.value).toBe(POOL_TEXT.form.customerKept)
    expect(box.getAttribute('data-value')).toBe('p-SENTETIK-9|a-SENTETIK-9')
  })

  it('does not name half a value (a party without its account; #1316 review)', () => {
    render(
      <PoolCustomerField options={options} partyId="p-SENTETIK-9" companyAccountId="" error={undefined}
        disabled={false} onSearch={vi.fn()} onChoose={vi.fn()} />,
    )
    expect((screen.getByRole('combobox', { name: POOL_TEXT.form.customer }) as HTMLInputElement).value).toBe('')
  })

  it('shows an empty box only when no customer is set', () => {
    render(
      <PoolCustomerField options={options} partyId="" companyAccountId="" error={undefined}
        disabled={false} onSearch={vi.fn()} onChoose={vi.fn()} />,
    )
    expect((screen.getByRole('combobox', { name: POOL_TEXT.form.customer }) as HTMLInputElement).value).toBe('')
  })
})
