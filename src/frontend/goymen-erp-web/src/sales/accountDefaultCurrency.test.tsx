/**
 * #1189 7657376509 item 7: a new order or quote starts in the chosen customer's currency (its credit-limit currency, else
 * the company's functional currency); the person may change it, and a hand-picked currency is never overwritten.
 * Component evidence (NOT_ENV); SENTETIK identities only.
 */

import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { decodeAccountDefaultCurrency } from './contract'
import { resetPendingDrafts } from './pendingDrafts'
import { resetPendingPoolAttempts } from './pendingPoolAttempts'
import type { UseAccountDefaultCurrency, UseReferenceOptions } from './referenceSource'
import { ORDER_DRAFT_TEXT as T } from './salesText'
import { POOL_TEXT } from './poolText'
import { ACCOUNT, COMPANY_A, CURRENCY, OPTIONS_A, OTHER_ACCOUNT, PARTY, installFetch, renderSalesApp } from './testHarness'
import { REQUEST_ID, installPoolFetch, json, requestDetail } from './poolFixtures'
import { renderPool } from './poolTestHarness'

/** SENTETIK: a second currency of the synthetic company, offered beside the harness's one. */
const SECOND_CURRENCY = 'dddddddd-1111-4111-8111-000000000401'
const PATH = '/satis/siparisler/yeni'

afterEach(() => {
  cleanup()
  resetPendingDrafts()
  resetPendingPoolAttempts()
  try {
    window.localStorage.clear()
  } catch {
    // no storage here
  }
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

const twoCurrencies: UseReferenceOptions = (companyId) =>
  companyId === COMPANY_A
    ? {
        status: 'ready',
        options: { ...OPTIONS_A, currencies: [...OPTIONS_A.currencies, { currencyId: SECOND_CURRENCY, label: 'SNT' }] },
      }
    : { status: 'unavailable' }

/** Account A: the customer's limit currency (the second one); account B: the company's functional currency. */
const suggesting: UseAccountDefaultCurrency = (companyId, partyId, companyAccountId) => {
  if (companyId === '' || partyId === '' || companyAccountId === '') return { status: 'idle' }
  return companyAccountId === ACCOUNT
    ? { status: 'ready', data: { partyId, companyAccountId, currencyId: SECOND_CURRENCY, source: 'CustomerCreditLimit' } }
    : { status: 'ready', data: { partyId, companyAccountId, currencyId: CURRENCY, source: 'CompanyFunctionalCurrency' } }
}

const failing: UseAccountDefaultCurrency = (companyId, partyId, companyAccountId) =>
  companyId === '' || partyId === '' || companyAccountId === ''
    ? { status: 'idle' }
    : { status: 'unavailable', reason: 'http-503', retry: () => {} }

const currencySelect = () => screen.getByLabelText(T.field.currency) as HTMLSelectElement
const customerBox = () => screen.getByRole('combobox', { name: T.field.customer }) as HTMLInputElement

async function chooseAccount(companyAccountId: string) {
  await userEvent.click(customerBox())
  await userEvent.keyboard('{ArrowDown}')
  const list = screen.getByRole('listbox', { name: T.references.accountPicker.listLabel, hidden: true })
  const key = `${PARTY}|${companyAccountId}`
  const option = within(list).getAllByRole('option').find((candidate) => candidate.getAttribute('data-value') === key)
  if (option === undefined) throw new Error(`no customer option ${key}`)
  await userEvent.click(option)
}

async function openOrder(source: UseAccountDefaultCurrency) {
  installFetch()
  renderSalesApp(PATH, twoCurrencies, { accountDefaultCurrency: source })
  await waitFor(() => screen.getByRole('heading', { name: T.heading }))
}

describe('the account default currency decoder', () => {
  const body = {
    companyId: COMPANY_A,
    partyId: PARTY,
    companyAccountId: ACCOUNT,
    currencyId: SECOND_CURRENCY,
    source: 'CustomerCreditLimit',
  }

  it('keeps the exact answer bound to the company and account it was read for', () => {
    expect(decodeAccountDefaultCurrency(body, COMPANY_A, PARTY, ACCOUNT)).toEqual({
      partyId: PARTY,
      companyAccountId: ACCOUNT,
      currencyId: SECOND_CURRENCY,
      source: 'CustomerCreditLimit',
    })
    expect(decodeAccountDefaultCurrency({ ...body, source: 'CompanyFunctionalCurrency' }, COMPANY_A, PARTY, ACCOUNT)?.source).toBe(
      'CompanyFunctionalCurrency',
    )
  })

  it('refuses another company or account, an unknown source, a missing currency or any extra member', () => {
    expect(decodeAccountDefaultCurrency(body, 'eeeeeeee-1111-4111-8111-000000000401', PARTY, ACCOUNT)).toBeNull()
    expect(decodeAccountDefaultCurrency(body, COMPANY_A, PARTY, OTHER_ACCOUNT)).toBeNull()
    expect(decodeAccountDefaultCurrency({ ...body, source: 'None' }, COMPANY_A, PARTY, ACCOUNT)).toBeNull()
    expect(decodeAccountDefaultCurrency({ ...body, currencyId: null }, COMPANY_A, PARTY, ACCOUNT)).toBeNull()
    expect(decodeAccountDefaultCurrency({ ...body, amount: '1000' }, COMPANY_A, PARTY, ACCOUNT)).toBeNull()
    const { source: _source, ...withoutSource } = body
    expect(decodeAccountDefaultCurrency(withoutSource, COMPANY_A, PARTY, ACCOUNT)).toBeNull()
  })
})

describe('the new order starts in the chosen customer’s currency', () => {
  it('takes the customer’s credit-limit currency and says where it came from', async () => {
    await openOrder(suggesting)
    expect(currencySelect().value).toBe('')
    await chooseAccount(ACCOUNT)
    await waitFor(() => expect(currencySelect().value).toBe(SECOND_CURRENCY))
    expect(screen.getByTestId('sales-currency-default-hint').textContent).toBe(T.references.currencyFromCustomer)
  })

  it('takes the company’s functional currency when the customer has none', async () => {
    await openOrder(suggesting)
    await chooseAccount(OTHER_ACCOUNT)
    await waitFor(() => expect(currencySelect().value).toBe(CURRENCY))
    expect(screen.getByTestId('sales-currency-default-hint').textContent).toBe(T.references.currencyFromCompany)
  })

  it('never overwrites a currency the person chose by hand, not even for another customer', async () => {
    await openOrder(suggesting)
    await userEvent.selectOptions(currencySelect(), CURRENCY)
    await chooseAccount(ACCOUNT)
    await chooseAccount(OTHER_ACCOUNT)
    expect(currencySelect().value).toBe(CURRENCY)
    expect(screen.queryByTestId('sales-currency-default-hint')).toBeNull()
  })

  it('leaves the select empty and blocks nothing when the suggestion cannot be read', async () => {
    await openOrder(failing)
    await chooseAccount(ACCOUNT)
    expect(currencySelect().value).toBe('')
    expect(currencySelect().disabled).toBe(false)
    expect(screen.queryByTestId('sales-currency-default-hint')).toBeNull()
    await userEvent.selectOptions(currencySelect(), SECOND_CURRENCY)
    expect(currencySelect().value).toBe(SECOND_CURRENCY)
  })

  it('follows a customer change while the person has not touched it, and stops once they do', async () => {
    await openOrder(suggesting)
    await chooseAccount(ACCOUNT)
    await waitFor(() => expect(currencySelect().value).toBe(SECOND_CURRENCY))
    await chooseAccount(OTHER_ACCOUNT)
    await waitFor(() => expect(currencySelect().value).toBe(CURRENCY))
    expect(screen.getByTestId('sales-currency-default-hint').textContent).toBe(T.references.currencyFromCompany)

    await userEvent.selectOptions(currencySelect(), SECOND_CURRENCY)
    expect(screen.queryByTestId('sales-currency-default-hint')).toBeNull()
    await chooseAccount(ACCOUNT)
    await chooseAccount(OTHER_ACCOUNT)
    expect(currencySelect().value).toBe(SECOND_CURRENCY)
  })

  it('takes back the previous customer’s suggestion when the next customer’s cannot be read (#1327 review P2-1)', async () => {
    const aOnly: UseAccountDefaultCurrency = (companyId, partyId, companyAccountId) =>
      companyAccountId === ACCOUNT ? suggesting(companyId, partyId, companyAccountId) : failing(companyId, partyId, companyAccountId)
    await openOrder(aOnly)
    await chooseAccount(ACCOUNT)
    await waitFor(() => expect(currencySelect().value).toBe(SECOND_CURRENCY))
    await chooseAccount(OTHER_ACCOUNT)
    await waitFor(() => expect(currencySelect().value).toBe(''))
    expect(screen.queryByTestId('sales-currency-default-hint')).toBeNull()
  })

  it('takes back the previous customer’s suggestion when the next one is not in the currency list', async () => {
    const UNOFFERED = 'dddddddd-1111-4111-8111-000000000499'
    const unoffered: UseAccountDefaultCurrency = (companyId, partyId, companyAccountId) =>
      companyAccountId === ACCOUNT
        ? suggesting(companyId, partyId, companyAccountId)
        : companyId === '' || partyId === '' || companyAccountId === ''
          ? { status: 'idle' }
          : { status: 'ready', data: { partyId, companyAccountId, currencyId: UNOFFERED, source: 'CustomerCreditLimit' } }
    await openOrder(unoffered)
    await chooseAccount(ACCOUNT)
    await waitFor(() => expect(currencySelect().value).toBe(SECOND_CURRENCY))
    await chooseAccount(OTHER_ACCOUNT)
    await waitFor(() => expect(currencySelect().value).toBe(''))
  })
})

describe('the new quote starts in the customer’s currency', () => {
  const functional: UseAccountDefaultCurrency = (companyId, partyId, companyAccountId) =>
    companyId === '' || partyId === '' || companyAccountId === ''
      ? { status: 'idle' }
      : { status: 'ready', data: { partyId, companyAccountId, currencyId: CURRENCY, source: 'CompanyFunctionalCurrency' } }

  it('preselects the suggested currency of the requests’ customer and says where it came from', async () => {
    installPoolFetch((call) => {
      if (call.method === 'GET' && call.url.includes(`/sales/requests/${REQUEST_ID}`)) return json(requestDetail({ state: 'Approved', version: '2' }))
      throw new Error(`unexpected ${call.method} ${call.url}`)
    })
    renderPool(`/satis/teklifler/yeni?talep=${REQUEST_ID}`, undefined, undefined, functional)
    expect(await screen.findByTestId('pool-quote-covered-requests')).toBeTruthy()
    const select = screen.getByLabelText(POOL_TEXT.form.currency) as HTMLSelectElement
    await waitFor(() => expect(select.value).toBe(CURRENCY))
    expect(screen.getByText(POOL_TEXT.form.currencyFromCompany)).toBeTruthy()

    // The person's own choice (even "none") stands; nothing chooses for them again.
    await userEvent.selectOptions(select, '')
    expect(select.value).toBe('')
    expect(screen.queryByText(POOL_TEXT.form.currencyFromCompany)).toBeNull()
  })

  it('leaves the quote currency to the person when the suggestion cannot be read', async () => {
    installPoolFetch((call) => {
      if (call.method === 'GET' && call.url.includes(`/sales/requests/${REQUEST_ID}`)) return json(requestDetail({ state: 'Approved', version: '2' }))
      throw new Error(`unexpected ${call.method} ${call.url}`)
    })
    renderPool(`/satis/teklifler/yeni?talep=${REQUEST_ID}`, undefined, undefined, failing)
    expect(await screen.findByTestId('pool-quote-covered-requests')).toBeTruthy()
    const select = screen.getByLabelText(POOL_TEXT.form.currency) as HTMLSelectElement
    await waitFor(() => expect(select.disabled).toBe(false))
    expect(select.value).toBe('')
  })
})
