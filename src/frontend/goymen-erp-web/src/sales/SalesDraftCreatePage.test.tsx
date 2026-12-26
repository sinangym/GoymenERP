/**
 * S-03 create screen in the real shell, with REAL pending requests (deferred promises
 * resolved by the test). Component evidence, NOT_ENV: the answers are #257's own
 * example bodies, not a server.
 */

import { CERTIFICATE_REQUEST_LABEL } from '../ui/certificateRequest'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { act, cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import createResponseRaw from './examples/create-response.json?raw'
import replayResponseRaw from './examples/replay-response.json?raw'
import errorProductRaw from './examples/error-product.json?raw'
import errorReplayRaw from './examples/error-replay.json?raw'
import { resetPendingDrafts } from './pendingDrafts'
import { unavailableReferenceSource, type UseContactInformation, type UseCurrencyOptions, type UseReferenceOptions } from './referenceSource'
import { SALES_CAPABILITY, SALES_PRICE_WRITE_CAPABILITY } from './capabilities'
import { ORDER_FIELD, istanbulToday } from './orderDraftForm'
import { AI_DOCUMENT_DRAFT_STATE_KEY } from '../ai/documentDraftContract'
import { DOCUMENT_DRAFT_OWNER_TEXT as DOCUMENT } from '../ai/documentDraftOwnerText'
import { draftBody, draftField } from '../test/aiDocumentDraftFixture'
import { HEADER_REVISION_TEXT as H, ORDER_DRAFT_TEXT as T, ORDER_TAX_TEXT } from './salesText'
import {
  ACCOUNT,
  HARNESS_USER_ID,
  ALL_SALES,
  ADDRESS,
  ADDRESS_TEXT,
  COMPANY_A,
  COMPANY_B,
  CONTACT,
  CONTACT_NAME,
  CURRENCIES_A,
  CURRENCY,
  KG,
  OPTIONS_A,
  OTHER_ACCOUNT,
  PARTY,
  PRODUCT,
  controlledSource,
  deferred,
  installFetch,
  json,
  renderSalesApp,
  useHeaderOnlySource,
} from './testHarness'

const PATH = '/satis/siparisler/yeni'

afterEach(() => {
  cleanup()
  resetPendingDrafts()
  try {
    window.localStorage.clear()
  } catch {
    // no storage here
  }
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

const formVisible = () => waitFor(() => screen.getByRole('heading', { name: T.heading }))
const saveButton = () => screen.getByRole('button', { name: T.save })

/** Screen review C4: the customer is one search-and-choose box (ui/SearchPicker). */
const customerBox = () => screen.getByRole('combobox', { name: T.field.customer }) as HTMLInputElement
const chosenAccountKey = () => customerBox().getAttribute('data-value')
const accountList = () => screen.getByRole('listbox', { name: T.references.accountPicker.listLabel, hidden: true })
const listedAccounts = () => within(accountList()).queryAllByRole('option').map((option) => option.textContent)
async function chooseAccount(key: string) {
  await userEvent.click(customerBox())
  await userEvent.keyboard('{ArrowDown}')
  const option = within(accountList()).getAllByRole('option').find((candidate) => candidate.getAttribute('data-value') === key)
  if (option === undefined) throw new Error(`no customer option ${key}`)
  await userEvent.click(option)
}

/** Fills the form a person would fill to send #257's example request (1000 kg, 400 + 600). */
async function fillExample(slices: readonly string[] = ['400', '600']) {
  await formVisible()
  await chooseAccount(`${PARTY}|${ACCOUNT}`)
  fireEvent.change(screen.getByLabelText(T.field.businessDate), { target: { value: '2026-09-13' } })
  await userEvent.selectOptions(screen.getByLabelText(T.field.currency), CURRENCY)
  await userEvent.selectOptions(screen.getByLabelText(T.field.product), PRODUCT)
  await userEvent.type(screen.getByLabelText(T.field.quantity), '1000')
  await userEvent.selectOptions(screen.getByLabelText(T.field.orderUnit), KG)
  // The line's date and delivery slices are optional details: a person opens them first.
  await userEvent.click(screen.getByRole('button', { name: 'Termin ve açıklama' }))
  fireEvent.change(screen.getByLabelText(T.field.lineDeliveryDate), { target: { value: '2026-09-20' } })
  for (const [index, quantity] of slices.entries()) {
    await userEvent.click(screen.getByRole('button', { name: T.addSlice }))
    await userEvent.type(screen.getByLabelText(`${index + 1}. ${T.field.sliceQuantity}`), quantity)
    fireEvent.change(screen.getByLabelText(`${index + 1}. ${T.field.sliceDate}`), {
      target: { value: index === 0 ? '2026-09-20' : '2026-09-22' },
    })
  }
}

/** Rewrites the example answer so it describes the ids THIS form minted. */
function answerFor(raw: string, body: string | null): string {
  const sent = JSON.parse(body as string)
  const answer = JSON.parse(raw)
  answer.detail.lines[0].lineId = sent.lines[0].lineId
  answer.detail.lines[0].requestedDeliverySlices = sent.lines[0].requestedDeliverySlices
  // UI-14: the server keeps the price texts verbatim and discloses them to a price reader.
  for (const member of ['unitPrice', 'priceUnitId', 'discountPercent']) answer.detail.lines[0][member] = sent.lines[0][member]
  return JSON.stringify(answer)
}

const switchedTo = (companyId: string) =>
  waitFor(() => {
    const picker = screen.getByLabelText('Şirket') as HTMLSelectElement
    expect(picker.disabled).toBe(false)
    expect(picker.value).toBe(companyId)
  })

describe('mounting', () => {
  it('a new order starts with today (Europe/Istanbul) as its date and the guidance in help bubbles', async () => {
    installFetch()
    renderSalesApp(PATH)
    await formVisible()
    expect((screen.getByLabelText(T.field.businessDate) as HTMLInputElement).value).toBe(istanbulToday())
    const help = screen.getByText(T.references.accountPickerHint)
    expect(help.hidden).toBe(true)
    await userEvent.click(screen.getByRole('button', { name: `Yardım: ${T.field.customer}` }))
    expect(help.hidden).toBe(false)
    expect(screen.getByText(T.summary.noEffects).hidden).toBe(true)
  })

  it('help bubbles in a legend stay out of the group name and describe the group instead', async () => {
    installFetch({ capabilities: [...ALL_SALES, SALES_PRICE_WRITE_CAPABILITY] })
    renderSalesApp(PATH)
    await fillExample()
    const describedText = (element: HTMLElement) =>
      (element.getAttribute('aria-describedby') ?? '').split(' ').map((id) => document.getElementById(id)?.textContent ?? '').join(' ')
    const groups: ReadonlyArray<readonly [string, string]> = [
      [T.pricing.legend, T.pricing.help],
      [H.dueTerms, H.dueTermsHint],
      [ORDER_TAX_TEXT.buyerTaxLegend, ORDER_TAX_TEXT.buyerSituationHint],
    ]
    for (const [name, hint] of groups) {
      const group = screen.getAllByRole('group', { name })[0]
      expect(group.getAttribute('aria-labelledby'), name).not.toBeNull()
      expect(describedText(group), name).toContain(hint)
    }
    expect(screen.queryAllByRole('group', { name: /Yardım:/ })).toHaveLength(0)
  })

  it('names the buyer tax group apart from its situation field, so the same words are not read twice', async () => {
    installFetch({ capabilities: [...ALL_SALES, SALES_PRICE_WRITE_CAPABILITY] })
    renderSalesApp(PATH)
    await fillExample()
    const group = screen.getAllByRole('group', { name: ORDER_TAX_TEXT.buyerTaxLegend })[0]
    expect(within(group).getByLabelText(ORDER_TAX_TEXT.buyerSituationLabel)).toBeTruthy()
    expect(ORDER_TAX_TEXT.buyerTaxLegend).not.toBe(ORDER_TAX_TEXT.buyerSituationLabel)
    expect(screen.queryAllByRole('group', { name: ORDER_TAX_TEXT.buyerSituationLabel })).toHaveLength(0)
  })

  it('mounts nothing and calls nothing without the create capability', async () => {
    const fetch = installFetch({ capabilities: [SALES_CAPABILITY.draftsList] })
    renderSalesApp(PATH)
    await waitFor(() => expect(screen.getByText('Bulunamadı — sayfa')).toBeTruthy())
    expect(fetch.salesCalls()).toHaveLength(0)
  })

  it('fails closed without a selection source: no form, no guessed choices, no send', async () => {
    const fetch = installFetch()
    renderSalesApp(PATH, unavailableReferenceSource)
    await formVisible()
    expect(screen.getByText(T.referencesUnavailable)).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.save })).toBeNull()
    expect(fetch.salesCalls()).toHaveLength(0)
  })
})

describe('saving — one key per snapshot, real pending requests', () => {
  it('shows company and the un-priced, un-approved state; a double click sends ONE request; 201 completes', async () => {
    const pending = deferred<Response>()
    const fetch = installFetch({ onCreate: () => pending.promise })
    renderSalesApp(PATH)
    await fillExample()

    const summary = screen.getByRole('region', { name: T.summary.heading })
    expect(within(summary).getByText(/GDC — Göymen A/)).toBeTruthy()
    expect(within(summary).getByText(T.summary.notPriced)).toBeTruthy()
    expect(within(summary).getByText(T.summary.notApproved)).toBeTruthy()
    expect(screen.getByTestId('sales-line-editor-1-unplanned').textContent).toContain('0')

    await userEvent.click(saveButton())
    await userEvent.click(saveButton())
    expect(await screen.findByText(T.attempt.submitting)).toBeTruthy()
    expect(fetch.salesCalls()).toHaveLength(1)

    const [call] = fetch.salesCalls()
    expect(call.companyId).toBe(COMPANY_A)
    expect(call.idempotencyKey).toMatch(/^[0-9a-f]{32}$/)
    const body = JSON.parse(call.body as string)
    expect(body).not.toHaveProperty('companyId')
    expect(body.lines[0]).toMatchObject({ expectedProductVersion: '7', quantity: '1000', unitPrice: null })
    expect(body.lines[0].requestedDeliverySlices.map((s: { quantity: string }) => s.quantity)).toEqual(['400', '600'])

    await act(async () => pending.resolve(json(answerFor(createResponseRaw, call.body), 201)))
    expect(await screen.findByRole('heading', { name: T.attempt.completed })).toBeTruthy()
    expect(screen.getByText(/SO-2026-0001 · Rev\.0/)).toBeTruthy()
    expect(screen.queryByText(T.attempt.replayed)).toBeNull()
  })

  it('two submits in the same tick, before any re-render, still send ONE request', async () => {
    const pending = deferred<Response>()
    const fetch = installFetch({ onCreate: () => pending.promise })
    renderSalesApp(PATH)
    await fillExample()
    const form = saveButton().closest('form') as HTMLFormElement
    // Both events are handled before React re-renders, so the disabled button cannot help:
    // only the synchronous in-flight marker stands between one click and two orders.
    act(() => {
      form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }))
      form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }))
    })
    await screen.findByText(T.attempt.submitting)
    expect(fetch.salesCalls()).toHaveLength(1)
    const [call] = fetch.salesCalls()
    await act(async () => pending.resolve(json(answerFor(createResponseRaw, call.body), 201)))
    await screen.findByRole('heading', { name: T.attempt.completed })
  })

  it('an unknown outcome retries the SAME key, company and body; the 201 replay (header) completes once', async () => {
    const fetch = installFetch({
      onCreate: (attempt, call) =>
        attempt === 1
          ? Promise.reject(new TypeError('Failed to fetch'))
          : json(answerFor(replayResponseRaw, call.body), 201, { 'Idempotency-Replayed': 'true' }),
    })
    renderSalesApp(PATH)
    await fillExample()
    await userEvent.click(saveButton())

    const notice = await screen.findByText(T.attempt.unknown)
    expect(notice).toBeTruthy()
    // No reload advice anywhere on the screen while the outcome is unknown.
    expect(document.body.textContent).not.toMatch(/yeniden yükle|sayfayı yenile/i)

    await userEvent.click(screen.getByRole('button', { name: T.attempt.retry }))
    expect(await screen.findByRole('heading', { name: T.attempt.completed })).toBeTruthy()
    expect(screen.getByText(T.attempt.replayed)).toBeTruthy()

    const [first, second] = fetch.salesCalls()
    expect(fetch.salesCalls()).toHaveLength(2)
    expect(second.idempotencyKey).toBe(first.idempotencyKey)
    expect(second.companyId).toBe(first.companyId)
    expect(second.body).toBe(first.body)
  })

  it('while the outcome is unknown, a CHANGED form is not sent under a new key', async () => {
    const fetch = installFetch({ onCreate: () => json('{}', 503) })
    renderSalesApp(PATH)
    await fillExample()
    await userEvent.click(saveButton())
    await screen.findByText(T.attempt.unknown)

    const quantity = screen.getByLabelText(T.field.quantity)
    await userEvent.clear(quantity)
    await userEvent.type(quantity, '1100')
    await userEvent.click(saveButton())

    expect(await screen.findByText(T.attempt.unknownChangedBlocked)).toBeTruthy()
    expect(fetch.salesCalls()).toHaveLength(1)

    // Leaving explicitly is the person's decision; only then does a changed form get a new key.
    await userEvent.click(screen.getByRole('button', { name: T.attempt.abandon }))
    await userEvent.click(saveButton())
    await waitFor(() => expect(fetch.salesCalls()).toHaveLength(2))
    const [first, second] = fetch.salesCalls()
    expect(second.idempotencyKey).not.toBe(first.idempotencyKey)
    // The line identity minted when the row was added is the same in both bodies.
    expect(JSON.parse(second.body as string).lines[0].lineId).toBe(JSON.parse(first.body as string).lines[0].lineId)
  })

  it('a 409 answering the retry does not say the first send was not saved', async () => {
    installFetch({
      onCreate: (attempt) => (attempt === 1 ? Promise.reject(new TypeError('lost')) : json(errorReplayRaw, 409)),
    })
    renderSalesApp(PATH)
    await fillExample()
    await userEvent.click(saveButton())
    await screen.findByText(T.attempt.unknown)
    await userEvent.click(screen.getByRole('button', { name: T.attempt.retry }))

    expect(await screen.findByText(T.attempt.refusedAfterUnknown)).toBeTruthy()
    expect(screen.queryByText(/taslak kaydedilmedi/i)).toBeNull()
    expect(screen.getByRole('button', { name: T.attempt.retry })).toBeTruthy()
  })
})

describe('refusals and validation', () => {
  it('a 422 places the owner’s product error on the line it names, and keeps what was typed', async () => {
    installFetch({ onCreate: () => json(errorProductRaw, 422) })
    renderSalesApp(PATH)
    await fillExample()
    await userEvent.click(saveButton())

    const product = await waitFor(() => {
      const field = screen.getByLabelText(T.field.product)
      expect(field.getAttribute('aria-invalid')).toBe('true')
      return field
    })
    const described = document.getElementById(product.getAttribute('aria-describedby') as string)
    expect(described?.textContent).toBe('Bu ürün satışa kullanılabilir değil.')
    expect(screen.getByText(T.errorSummary)).toBeTruthy()
    expect((screen.getByLabelText(T.field.quantity) as HTMLInputElement).value).toBe('1000')
    expect(screen.getByText(/Taslak kaydedilmedi\. İşaretli alanları düzeltin\./)).toBeTruthy()
  })

  it('SAT-D71: an order date before the server business day is placed on the date field in Turkish, keeping what was typed', async () => {
    installFetch({
      onCreate: () =>
        json(
          JSON.stringify({
            status: 422,
            title: 'validation_failed',
            code: 'validation_failed',
            errors: [{ field: 'businessDate', code: 'sales_business_date_before_business_day' }],
          }),
          422,
        ),
    })
    renderSalesApp(PATH)
    await fillExample()
    await userEvent.click(saveButton())

    const date = await waitFor(() => {
      const field = screen.getByLabelText(T.field.businessDate)
      expect(field.getAttribute('aria-invalid')).toBe('true')
      return field
    })
    const described = (date.getAttribute('aria-describedby') ?? '').split(' ').map((id) => document.getElementById(id)?.textContent)
    expect(described).toContain('Sipariş tarihi bugünden önce olamaz; bugünü ya da ileri bir tarihi seçin. Bugün, sunucunun İstanbul saatine göre iş günüdür.')
    expect((screen.getByLabelText(T.field.quantity) as HTMLInputElement).value).toBe('1000')
  })

  it('after a lost POST, an invalid field does not claim the draft was not sent', async () => {
    const fetch = installFetch({ onCreate: () => Promise.reject(new TypeError('lost')) })
    renderSalesApp(PATH)
    await fillExample()
    await userEvent.click(saveButton())
    await screen.findByText(T.attempt.unknown)

    await userEvent.clear(screen.getByLabelText(T.field.quantity))
    await userEvent.click(saveButton())

    expect(await screen.findByText(T.errorSummaryUnresolved)).toBeTruthy()
    expect(screen.queryByText(T.errorSummary)).toBeNull()
    expect(document.body.textContent).not.toMatch(/gönderilmedi|kaydedilmedi[.;]/)
    expect(fetch.salesCalls()).toHaveLength(1)
  })

  it('a field 422 answering the same-key retry of a lost POST does not claim the draft was not sent', async () => {
    installFetch({
      onCreate: (attempt) => (attempt === 1 ? Promise.reject(new TypeError('lost')) : json(errorProductRaw, 422)),
    })
    renderSalesApp(PATH)
    await fillExample()
    await userEvent.click(saveButton())
    await screen.findByText(T.attempt.unknown)
    await userEvent.click(screen.getByRole('button', { name: T.attempt.retry }))

    expect(await screen.findByText(T.errorSummaryUnresolved)).toBeTruthy()
    await waitFor(() => expect(screen.getByLabelText(T.field.product).getAttribute('aria-invalid')).toBe('true'))
    expect(screen.getByText(T.attempt.refusedAfterUnknown)).toBeTruthy()
    expect(document.body.textContent).not.toMatch(/gönderilmedi|kaydedilmedi[.;]/)
  })

  it('400 + 700 on a 1000 line is refused before anything is sent, and the summary takes focus', async () => {
    const fetch = installFetch({ onCreate: () => json('{}', 500) })
    renderSalesApp(PATH)
    await fillExample(['400', '700'])
    await userEvent.click(saveButton())

    expect(await screen.findByText(T.validation.slicesExceedOrder, { selector: 'a' })).toBeTruthy()
    await waitFor(() => expect(document.activeElement?.textContent).toContain(T.errorSummary))
    expect(fetch.salesCalls()).toHaveLength(0)
  })

  it('400 + 400 shows 200 as unplanned, not delivered', async () => {
    installFetch()
    renderSalesApp(PATH)
    await fillExample(['400', '400'])
    const hint = screen.getByTestId('sales-line-editor-1-unplanned').textContent ?? ''
    expect(hint).toContain(T.unplanned('200'))
    expect(hint).toContain(T.unplannedNote)
  })
})

describe('company context', () => {
  it('an untouched new order (only today as its date) switches company without asking', async () => {
    installFetch()
    renderSalesApp(PATH)
    await formVisible()
    expect((screen.getByLabelText(T.field.businessDate) as HTMLInputElement).value).toBe(istanbulToday())
    await userEvent.selectOptions(screen.getByLabelText('Şirket'), COMPANY_B)
    await switchedTo(COMPANY_B)
    expect(screen.queryByRole('dialog')).toBeNull()
  })

  it('a new order whose date was moved off today asks before the company switch', async () => {
    installFetch()
    renderSalesApp(PATH)
    await formVisible()
    fireEvent.change(screen.getByLabelText(T.field.businessDate), { target: { value: '2099-01-02' } })
    await userEvent.selectOptions(screen.getByLabelText('Şirket'), COMPANY_B)
    const dialog = await waitFor(() => screen.getByRole('dialog'))
    expect(within(dialog).getByRole('button', { name: 'Değişiklikleri bırak' })).toBeTruthy()
  })

  it('a late answer for company A paints nothing in company B', async () => {
    const pending = deferred<Response>()
    const fetch = installFetch({ onCreate: () => pending.promise })
    renderSalesApp(PATH)
    await fillExample()
    await userEvent.click(saveButton())
    await screen.findByText(T.attempt.submitting)

    // The unresolved send makes the switch ASK; the person chooses to leave.
    await userEvent.selectOptions(screen.getByLabelText('Şirket'), COMPANY_B)
    const dialog = await waitFor(() => screen.getByRole('dialog'))
    await userEvent.click(within(dialog).getByRole('button', { name: 'Değişiklikleri bırak' }))
    await switchedTo(COMPANY_B)
    await waitFor(() => expect(screen.getByText(T.referencesUnavailable)).toBeTruthy())

    const [call] = fetch.salesCalls()
    await act(async () => pending.resolve(json(answerFor(createResponseRaw, call.body), 201)))

    // B shows no success, no toast, and no write was unlocked by A's answer.
    expect(screen.queryByText(T.attempt.completed)).toBeNull()
    expect(screen.queryByText(/SO-2026-0001/)).toBeNull()
    expect(screen.getByText(T.referencesUnavailable)).toBeTruthy()
    expect(fetch.salesCalls()).toHaveLength(1)

    // Back in A the answer is not lost: the draft exists, and A says so — once, without a resend.
    await userEvent.selectOptions(screen.getByLabelText('Şirket'), COMPANY_A)
    await switchedTo(COMPANY_A)
    expect(await screen.findByRole('heading', { name: T.attempt.completed })).toBeTruthy()
    expect(fetch.salesCalls()).toHaveLength(1)
  })
})

/** Rewrites the example answer so it describes the ids AND the owner references THIS form sent. */
function answerWithReferences(raw: string, body: string | null): string {
  const sent = JSON.parse(body as string)
  const answer = JSON.parse(answerFor(raw, body))
  answer.detail.deliveryAddress = sent.deliveryAddress
  answer.detail.contact = sent.contact
  return JSON.stringify(answer)
}

describe('SALES-A2a — delivery address, contact and the currencies list', () => {
  it('submits the server product search and keeps an already selected candidate visible across result windows', async () => {
    const searches: string[] = []
    const searching: UseReferenceOptions = (companyId, _businessDate, _accountSearch = '', productSearch = '') => {
      searches.push(productSearch)
      const products = productSearch === 'başka' ? [] : OPTIONS_A.products
      return companyId === COMPANY_A
        ? { status: 'ready', options: { ...OPTIONS_A, products }, productOffer: { items: products, searchWindowFull: productSearch === '' } }
        : { status: 'unavailable' }
    }
    installFetch()
    renderSalesApp(PATH, searching)
    await formVisible()
    fireEvent.change(screen.getByLabelText(T.field.businessDate), { target: { value: '2026-09-13' } })
    await waitFor(() => expect(screen.getByTestId('sales-product-window-full')).toBeTruthy())
    await userEvent.selectOptions(screen.getByLabelText(T.field.product), PRODUCT)

    await userEvent.type(screen.getByTestId('sales-product-search'), 'başka')
    await userEvent.click(screen.getByTestId('sales-product-search-button'))
    await waitFor(() => expect(searches).toContain('başka'))
    expect((screen.getByLabelText(T.field.product) as HTMLSelectElement).value).toBe(PRODUCT)
    expect(Array.from((screen.getByLabelText(T.field.product) as HTMLSelectElement).options).map((option) => option.value)).toContain(PRODUCT)
  })

  it('never silently upgrades a selected owner version when the same product returns at a newer version', async () => {
    const refreshed = { ...OPTIONS_A.products[0], productVersion: '8' }
    const versioned: UseReferenceOptions = (companyId, _businessDate, _accountSearch = '', productSearch = '') => {
      const products = productSearch === 'yenile' ? [refreshed] : OPTIONS_A.products
      return companyId === COMPANY_A
        ? { status: 'ready', options: { ...OPTIONS_A, products }, productOffer: { items: products, searchWindowFull: false } }
        : { status: 'unavailable' }
    }
    installFetch()
    renderSalesApp(PATH, versioned)
    await formVisible()
    fireEvent.change(screen.getByLabelText(T.field.businessDate), { target: { value: '2026-09-13' } })
    await userEvent.selectOptions(screen.getByLabelText(T.field.product), PRODUCT)

    await userEvent.type(screen.getByTestId('sales-product-search'), 'yenile')
    await userEvent.click(screen.getByTestId('sales-product-search-button'))
    const product = screen.getByLabelText(T.field.product) as HTMLSelectElement
    await waitFor(() => expect(product.value).toBe(''))
    const errorId = product.getAttribute('aria-describedby')
    expect(errorId).not.toBeNull()
    expect(document.getElementById(errorId as string)?.textContent).toBe(T.validation.productNotOffered)
  })

  it('offers the chosen account’s addresses and contacts, and sends the chosen ones as id + owner version', async () => {
    const pending = deferred<Response>()
    const fetch = installFetch({ onCreate: () => pending.promise })
    renderSalesApp(PATH)
    await formVisible()
    // Before an account is chosen nothing is asked and nothing is offered.
    expect(screen.getByTestId('sales-delivery-status').textContent).toBe(T.references.deliveryIdle)
    expect((screen.getByTestId('sales-delivery-address-select') as HTMLSelectElement).disabled).toBe(true)
    await fillExample()

    const address = screen.getByLabelText(T.field.deliveryAddress) as HTMLSelectElement
    expect(Array.from(address.options).map((o) => o.textContent)).toEqual([T.notChosen, ADDRESS_TEXT])
    await userEvent.selectOptions(address, ADDRESS)
    const contact = screen.getByLabelText(T.field.deliveryContact) as HTMLSelectElement
    expect(Array.from(contact.options).map((o) => o.textContent)).toEqual([T.notChosen, `${CONTACT_NAME} · Sevkiyat`])
    await userEvent.selectOptions(contact, CONTACT)
    expect(screen.queryByTestId('sales-delivery-status')).toBeNull()

    await userEvent.click(saveButton())
    await screen.findByText(T.attempt.submitting)
    const [call] = fetch.salesCalls()
    const body = JSON.parse(call.body as string)
    expect(body.deliveryAddress).toEqual({ id: ADDRESS, expectedVersion: '4' })
    expect(body.contact).toEqual({ id: CONTACT, expectedVersion: '2' })
    expect(body).toMatchObject({ responsible: null, paymentTerms: null, sourceStrategy: null, package: null })
    // Identities and versions only: no address text or name leaves the browser.
    expect(call.body).not.toContain('Sanayi')
    expect(call.body).not.toContain(CONTACT_NAME)

    // The answer reflects the references by value, so the attempt completes.
    await act(async () => pending.resolve(json(answerWithReferences(createResponseRaw, call.body), 201)))
    expect(await screen.findByRole('heading', { name: T.attempt.completed })).toBeTruthy()
  })

  it('the chosen account stays shown and is sent when a search page no longer carries it (#361)', async () => {
    // A ready source whose accounts page honours the search term, like the server's `q`.
    const searching: UseReferenceOptions = (companyId, _businessDate, accountSearch = '') =>
      companyId === COMPANY_A
        ? { status: 'ready', options: { ...OPTIONS_A, accounts: OPTIONS_A.accounts.filter((a) => accountSearch === '' || a.label.includes(accountSearch)) } }
        : { status: 'unavailable' }
    const fetch = installFetch({ onCreate: () => deferred<Response>().promise })
    renderSalesApp(PATH, searching)
    await fillExample()
    await chooseAccount(`${PARTY}|${OTHER_ACCOUNT}`)
    // A search that matches only the A account: the page is [A]; the chosen B is merged back in, still chosen.
    await userEvent.clear(customerBox())
    await userEvent.type(customerBox(), 'A hesabı{Enter}')
    await waitFor(() => expect(listedAccounts()).toEqual(['ABC Demir — A hesabı', 'ABC Demir — B hesabı']))
    await userEvent.keyboard('{Escape}')
    expect(chosenAccountKey()).toBe(`${PARTY}|${OTHER_ACCOUNT}`)
    expect(customerBox().value).toBe('ABC Demir — B hesabı')
    // Choosing A from the searched page drops the merged B option: only the page and the current choice are offered.
    await chooseAccount(`${PARTY}|${ACCOUNT}`)
    await userEvent.keyboard('{ArrowDown}')
    expect(listedAccounts()).toEqual(['ABC Demir — A hesabı'])
    await userEvent.keyboard('{Escape}')
    // Back to B through its own search, then a search excluding it again: B is shown, and the submit carries B.
    await userEvent.clear(customerBox())
    await userEvent.type(customerBox(), 'B hesabı{Enter}')
    // (A is the current choice now, so it is the one merged in beside the page's B.)
    await waitFor(() => expect(listedAccounts()).toEqual(['ABC Demir — B hesabı', 'ABC Demir — A hesabı']))
    await userEvent.click(within(accountList()).getByRole('option', { name: 'ABC Demir — B hesabı' }))
    await userEvent.clear(customerBox())
    await userEvent.type(customerBox(), 'A hesabı{Enter}')
    await waitFor(() => expect(listedAccounts()).toEqual(['ABC Demir — A hesabı', 'ABC Demir — B hesabı']))
    await userEvent.keyboard('{Escape}')
    expect(chosenAccountKey()).toBe(`${PARTY}|${OTHER_ACCOUNT}`)
    // The submit carries B and is not refused as "no longer offered".
    await userEvent.click(saveButton())
    await screen.findByText(T.attempt.submitting)
    expect(document.getElementById(`${ORDER_FIELD.customer}-error`)).toBeNull()
    const body = JSON.parse(fetch.salesCalls()[0].body as string)
    expect(body).toMatchObject({ partyId: PARTY, companyAccountId: OTHER_ACCOUNT })
  })

  it('on the ready path, says the list is being read while a new term is read, and offers the continuation (#1294 review N1, N4)', async () => {
    let searching = false
    const loadMore = vi.fn()
    const source: UseReferenceOptions = (companyId) =>
      companyId === COMPANY_A
        ? {
            status: 'ready',
            options: OPTIONS_A,
            accountsOffer: { items: OPTIONS_A.accounts, nextCursor: searching ? null : 'c2', loadingMore: false, moreFailed: null, loadMore, searching },
          }
        : { status: 'unavailable' }
    installFetch({ onCreate: () => deferred<Response>().promise })
    renderSalesApp(PATH, source)
    await fillExample()
    await userEvent.click(screen.getByTestId('sales-customer-more'))
    expect(loadMore).toHaveBeenCalledTimes(1)
    // A new term is sent (Enter); the source now answers with the old page, marked as being searched.
    searching = true
    await userEvent.type(customerBox(), 'Demir{Enter}')
    await waitFor(() => expect(within(accountList()).queryAllByRole('option')).toHaveLength(0))
    expect(screen.getAllByRole('status').some((node) => node.textContent === T.references.accountPicker.loading)).toBe(true)
    // The old page has no continuation while the new term is read; "end of list" would be wrong then.
    expect(screen.queryByTestId('sales-customer-more-status')).toBeNull()
  })

  it('says when a new customer term cannot be read and offers to search again, keeping the form (#1294 review N3)', async () => {
    const retrySearch = vi.fn()
    const source: UseReferenceOptions = (companyId) =>
      companyId === COMPANY_A
        ? {
            status: 'ready',
            options: OPTIONS_A,
            accountsOffer: { items: OPTIONS_A.accounts, nextCursor: null, loadingMore: false, moreFailed: null, loadMore: vi.fn(), searchFailed: 'http-503', retrySearch },
          }
        : { status: 'unavailable' }
    installFetch({ onCreate: () => deferred<Response>().promise })
    renderSalesApp(PATH, source)
    await fillExample()
    const failed = screen.getByTestId('sales-customer-search-failed')
    expect(failed.getAttribute('role')).toBe('alert')
    expect(failed.textContent).toContain(T.references.accountsSearchFailed)
    // Personel kullanımı (e): the status is not in the sentence; it is folded under the support detail.
    expect(failed.querySelector('details code')?.textContent).toBe('http-503')
    expect(failed.childNodes[0].textContent).toBe(T.references.accountsSearchFailed)
    expect(T.references.accountsSearchFailed).not.toMatch(/503|http/)
    expect(screen.queryByTestId('sales-customer-more-status')).toBeNull()
    expect(customerBox()).toBeTruthy()
    await userEvent.click(within(failed).getByRole('button', { name: T.references.accountsSearchRetry }))
    expect(retrySearch).toHaveBeenCalledTimes(1)
  })

  it('sends null when nothing is chosen; choosing another account clears the chosen references', async () => {
    const fetch = installFetch({ onCreate: () => deferred<Response>().promise })
    renderSalesApp(PATH)
    await fillExample()
    await userEvent.selectOptions(screen.getByLabelText(T.field.deliveryAddress), ADDRESS)
    await userEvent.selectOptions(screen.getByLabelText(T.field.deliveryContact), CONTACT)

    await chooseAccount(`${PARTY}|${OTHER_ACCOUNT}`)
    const address = screen.getByLabelText(T.field.deliveryAddress) as HTMLSelectElement
    expect(address.value).toBe('')
    // The other account lists nothing: the selects say so and cannot be chosen from.
    expect(address.disabled).toBe(true)
    expect(address.options[0].textContent).toBe(T.references.noAddress)
    expect((screen.getByLabelText(T.field.deliveryContact) as HTMLSelectElement).options[0].textContent).toBe(T.references.noContact)

    await chooseAccount(`${PARTY}|${ACCOUNT}`)
    expect((screen.getByLabelText(T.field.deliveryAddress) as HTMLSelectElement).value).toBe('')
    await userEvent.click(saveButton())
    await screen.findByText(T.attempt.submitting)
    const body = JSON.parse(fetch.salesCalls()[0].body as string)
    expect(body.deliveryAddress).toBeNull()
    expect(body.contact).toBeNull()
  })

  it('a contact-information read that fails says so with its reason and a retry; the form is not withheld', async () => {
    const retry = vi.fn()
    const failing: UseContactInformation = (_companyId, partyId) =>
      partyId === '' ? { status: 'idle' } : { status: 'unavailable', reason: 'http-503:service_unavailable', retry }
    installFetch()
    renderSalesApp(PATH, controlledSource, { contactInformation: failing })
    await formVisible()
    await chooseAccount(`${PARTY}|${ACCOUNT}`)

    expect(screen.getByTestId('sales-delivery-status').textContent).toContain(
      T.references.deliveryUnavailable('http-503:service_unavailable'),
    )
    await userEvent.click(screen.getByTestId('sales-contact-information-retry'))
    expect(retry).toHaveBeenCalledTimes(1)
    expect((screen.getByLabelText(T.field.deliveryAddress) as HTMLSelectElement).disabled).toBe(true)
    expect(saveButton()).toBeTruthy()
  })

  it('with a deliberately partial source: the header is real and lines stay withheld with the measured reason', async () => {
    const asked: string[] = []
    const currencies: UseCurrencyOptions = (companyId, effectiveOn) => {
      asked.push(effectiveOn)
      if (effectiveOn === '') return { status: 'idle' }
      return { status: 'ready', data: companyId === COMPANY_A && effectiveOn === '2026-09-13' ? CURRENCIES_A : [] }
    }
    const fetch = installFetch()
    renderSalesApp(PATH, useHeaderOnlySource, { currencies })
    await formVisible()

    expect(screen.getByTestId('sales-lines-withheld').textContent).toContain(T.references.linesWithheld)
    expect(screen.getByTestId('sales-references-missing').textContent).toContain(
      'satışa uygun ürünler ve birimler (bu ekrana henüz bağlanmadı)',
    )
    expect(screen.queryByRole('button', { name: T.save })).toBeNull()
    expect(screen.queryByLabelText(T.field.product)).toBeNull()
    expect(customerBox()).toBeTruthy()

    // The date starts as today; with no date the currencies are not read yet.
    fireEvent.change(screen.getByLabelText(T.field.businessDate), { target: { value: '' } })
    const currency = screen.getByTestId('sales-currency-select') as HTMLSelectElement
    await waitFor(() => expect(currency.disabled).toBe(true))
    expect(screen.getByTestId('sales-currency-status').textContent).toBe(T.references.currencyIdle)

    fireEvent.change(screen.getByLabelText(T.field.businessDate), { target: { value: '2026-09-13' } })
    await waitFor(() => expect(currency.disabled).toBe(false))
    expect(Array.from(currency.options).map((o) => o.textContent)).toEqual([T.choose, 'TRY'])
    expect(screen.queryByTestId('sales-currency-status')).toBeNull()
    await userEvent.selectOptions(currency, CURRENCY)
    expect(currency.value).toBe(CURRENCY)

    // Another date lists nothing: the chosen currency is cleared and the field says so.
    fireEvent.change(screen.getByLabelText(T.field.businessDate), { target: { value: '2026-09-14' } })
    await waitFor(() => expect(currency.value).toBe(''))
    expect(screen.getByTestId('sales-currency-status').textContent).toBe(T.references.currencyEmpty)
    expect(document.getElementById(`${ORDER_FIELD.currency}-error`)?.textContent).toBe(T.validation.currencyNotOffered)
    expect(asked).toContain('2026-09-13')
    expect(asked).toContain('2026-09-14')
    expect(fetch.salesCalls()).toHaveLength(0)
  })

  it('a currencies read that fails is said beside the select, with a retry', async () => {
    const retry = vi.fn()
    const failing: UseCurrencyOptions = (_companyId, effectiveOn) =>
      effectiveOn === '' ? { status: 'idle' } : { status: 'unavailable', reason: 'network', retry }
    installFetch()
    renderSalesApp(PATH, useHeaderOnlySource, { currencies: failing })
    await formVisible()
    fireEvent.change(screen.getByLabelText(T.field.businessDate), { target: { value: '2026-09-13' } })

    expect(await screen.findByTestId('sales-currency-retry')).toBeTruthy()
    expect(screen.getByTestId('sales-currency-status').textContent).toContain(T.references.currencyUnavailable('network'))
    expect((screen.getByTestId('sales-currency-select') as HTMLSelectElement).disabled).toBe(true)
    await userEvent.click(screen.getByTestId('sales-currency-retry'))
    expect(retry).toHaveBeenCalledTimes(1)
  })
})

/**
 * SALES-DS-CREATE-01: the same create behaviour on the GOY-DS layout — short named sections with the required choices
 * first, the optional details behind a visible toggle that never hides an entered value or an error, and the full party
 * and product before saving.
 */
describe('GOY-DS layout (SALES-DS-CREATE-01)', () => {
  const LONG_CUSTOMER =
    'SENTETIK Uzun Unvanlı Demir Çelik Sanayi ve Ticaret Anonim Şirketi — İstanbul Anadolu Yakası Merkez Şubesi cari hesabı'
  const LONG_PRODUCT =
    'PRF-40X40 — Sıcak haddelenmiş S235JR kalite kare kutu profil 40x40x3 mm, 6000 mm boy, galvaniz kaplamalı, paketli sevk'
  const longNames: UseReferenceOptions = (companyId) =>
    companyId === COMPANY_A
      ? {
          status: 'ready',
          options: {
            ...OPTIONS_A,
            accounts: [{ partyId: PARTY, companyAccountId: ACCOUNT, label: LONG_CUSTOMER }],
            products: [{ ...OPTIONS_A.products[0], label: LONG_PRODUCT }],
          },
        }
      : { status: 'unavailable' }

  const headerMore = () => screen.getByRole('button', { name: 'Termin ve not' })
  const lineMore = () => screen.getByRole('button', { name: 'Termin ve açıklama' })
  const pageForm = () => customerBox().closest('form') as HTMLFormElement
  const labelsInOrder = () => Array.from(pageForm().querySelectorAll('label')).map((label) => label.textContent)

  it('has one title, short named sections and the required choices before anything optional', async () => {
    installFetch()
    renderSalesApp(PATH)
    await formVisible()

    expect(screen.getAllByRole('heading', { level: 1 }).map((h) => h.textContent)).toEqual([T.heading])
    // Personel kullanımı (e): "Satış siparişi" with its status in words, the customer called a customer.
    expect(T.heading).toBe('Satış siparişi')
    expect(document.querySelector('header [data-tone]')?.textContent).toBe('Taslak')
    expect(T.field.customer).toBe('Müşteri')
    expect([T.addLine, T.save]).toEqual(['Ürün ekle', 'Taslağı kaydet'])
    expect(screen.queryByText(/Cari ve şirket hesabı/)).toBeNull()
    expect(screen.getAllByRole('heading', { level: 2 }).map((h) => h.textContent)).toEqual([
      'Müşteri', 'Sipariş ve teslimat', T.field.lines, T.summary.heading,
    ])
    // Every visible field keeps its own label; the optional details are not drawn until asked for.
    expect(labelsInOrder()).toEqual([
      T.field.customer, T.field.businessDate, T.field.currency,
      // MOD-03 → Sales (SAT-D140): the buyer tax situation follows the due terms in the order section.
      T.field.deliveryAddress, T.field.deliveryContact, ORDER_TAX_TEXT.buyerSituationLabel,
      // SAT-D175 (EK25): the "fason hizmet" flag opens the lines section (before the product search it narrows).
      T.subcontract.toggle, T.references.productSearch,
      T.field.product, T.field.quantity, T.field.orderUnit,
      // SAT-D556: the line's certificate request, a required-looking choice that starts on "Belirtilmedi".
      CERTIFICATE_REQUEST_LABEL,
    ])
    expect(screen.queryByLabelText(T.field.requestedDeliveryDate)).toBeNull()
    expect(screen.queryByLabelText(T.field.note)).toBeNull()
    expect(screen.queryByLabelText(T.field.lineDeliveryDate)).toBeNull()
    expect(screen.queryByLabelText(T.field.lineNote)).toBeNull()
    expect(screen.queryByRole('group', { name: T.field.slices })).toBeNull()
    expect(headerMore().getAttribute('aria-expanded')).toBe('false')
    expect(lineMore().getAttribute('aria-expanded')).toBe('false')

    // Exactly one submit; every other control states its type, so none submits by accident.
    const buttons = Array.from(pageForm().querySelectorAll('button'))
    expect(buttons.every((button) => button.hasAttribute('type'))).toBe(true)
    expect(buttons.filter((button) => button.getAttribute('type') === 'submit').map((b) => b.textContent)).toEqual([T.save])
    // No record identity is printed on the screen: ids stay in the option values.
    for (const id of [PARTY, ACCOUNT, PRODUCT, KG, COMPANY_A]) expect(document.body.textContent).not.toContain(id)
  })

  it('opens the optional header details from the keyboard, keeps what was entered when closed and sends it', async () => {
    const pending = deferred<Response>()
    const fetch = installFetch({ onCreate: () => pending.promise })
    renderSalesApp(PATH)
    await fillExample()

    headerMore().focus()
    await userEvent.keyboard('{Enter}')
    expect(headerMore().getAttribute('aria-expanded')).toBe('true')
    const panel = document.getElementById(headerMore().getAttribute('aria-controls') as string) as HTMLElement
    expect(within(panel).getByLabelText(T.field.requestedDeliveryDate)).toBeTruthy()
    fireEvent.change(screen.getByLabelText(T.field.requestedDeliveryDate), { target: { value: '2026-09-25' } })
    await userEvent.type(screen.getByLabelText(T.field.note), 'Kapıda teslim')

    // Closed again: the fields leave the screen, and the toggle says what they hold.
    await userEvent.click(headerMore())
    expect(headerMore().getAttribute('aria-expanded')).toBe('false')
    expect(screen.queryByLabelText(T.field.note)).toBeNull()
    expect(screen.getByTestId('sales-create-header-more').textContent).toContain(`${T.field.requestedDeliveryDate}: 25.09.2026 · not var`)

    await userEvent.click(saveButton())
    await screen.findByText(T.attempt.submitting)
    const body = JSON.parse(fetch.salesCalls()[0].body as string)
    expect(body.requestedDeliveryDate).toBe('2026-09-25')
    expect(body.note).toBe('Kapıda teslim')
  })

  it('a closed line detail says what it holds, and opens by itself when a field inside is refused', async () => {
    const fetch = installFetch({ onCreate: () => json('{}', 500) })
    renderSalesApp(PATH)
    await formVisible()
    await chooseAccount(`${PARTY}|${ACCOUNT}`)
    fireEvent.change(screen.getByLabelText(T.field.businessDate), { target: { value: '2026-09-13' } })
    await userEvent.selectOptions(screen.getByLabelText(T.field.currency), CURRENCY)
    await userEvent.selectOptions(screen.getByLabelText(T.field.product), PRODUCT)
    await userEvent.type(screen.getByLabelText(T.field.quantity), '1000')
    await userEvent.selectOptions(screen.getByLabelText(T.field.orderUnit), KG)

    // A slice with a quantity and no date, then the detail is closed over it.
    await userEvent.click(lineMore())
    await userEvent.click(screen.getByRole('button', { name: T.addSlice }))
    await userEvent.type(screen.getByLabelText(`1. ${T.field.sliceQuantity}`), '400')
    await userEvent.click(lineMore())
    expect(lineMore().getAttribute('aria-expanded')).toBe('false')
    expect(screen.queryByLabelText(`1. ${T.field.sliceQuantity}`)).toBeNull()
    expect(screen.getByTestId('sales-line-editor-1-more').textContent).toContain('1 termin dilimi')

    await userEvent.click(saveButton())
    // Nothing was sent; the refused field is back on the screen with its message, and reachable from the summary.
    const date = await screen.findByLabelText(`1. ${T.field.sliceDate}`)
    expect(lineMore().getAttribute('aria-expanded')).toBe('true')
    expect(date.getAttribute('aria-invalid')).toBe('true')
    expect(document.getElementById(date.getAttribute('aria-describedby') as string)?.textContent).toBe(T.validation.sliceDateRequired)
    await userEvent.click(screen.getByRole('link', { name: T.validation.sliceDateRequired }))
    expect(document.activeElement).toBe(date)
    expect(fetch.salesCalls()).toHaveLength(0)
    // While the error stands the detail cannot be closed over it.
    await userEvent.click(lineMore())
    expect(screen.getByLabelText(`1. ${T.field.sliceDate}`)).toBeTruthy()
  })

  it('a refused optional header field opens its closed detail and shows the message', async () => {
    const fetch = installFetch({ onCreate: () => json('{}', 500) })
    renderSalesApp(PATH)
    await fillExample()
    await userEvent.click(headerMore())
    fireEvent.change(screen.getByLabelText(T.field.note), { target: { value: 'x'.repeat(4001) } })
    await userEvent.click(headerMore())
    expect(screen.queryByLabelText(T.field.note)).toBeNull()

    await userEvent.click(saveButton())
    const note = await screen.findByLabelText(T.field.note)
    expect(note.getAttribute('aria-invalid')).toBe('true')
    expect(document.getElementById(`${ORDER_FIELD.note}-error`)?.textContent).toBe(T.validation.noteTooLong)
    expect(fetch.salesCalls()).toHaveLength(0)
  })

  it('shows the whole party and product, with the quantity and unit, before saving', async () => {
    installFetch()
    renderSalesApp(PATH, longNames)
    await formVisible()
    const summary = screen.getByRole('region', { name: T.summary.heading })
    // Nothing chosen yet is said as such — never a first option taken as a choice.
    expect(within(summary).getByTestId('sales-summary-customer').textContent).toBe(T.notChosen)
    expect(within(summary).getByTestId('sales-summary-lines').textContent).toBe(T.notChosen)

    await chooseAccount(`${PARTY}|${ACCOUNT}`)
    fireEvent.change(screen.getByLabelText(T.field.businessDate), { target: { value: '2026-09-13' } })
    await userEvent.selectOptions(screen.getByLabelText(T.field.product), PRODUCT)
    await userEvent.type(screen.getByLabelText(T.field.quantity), '1.250,5')
    await userEvent.selectOptions(screen.getByLabelText(T.field.orderUnit), KG)

    // The full names as the owners gave them — not shortened, and not left to a tooltip.
    const customer = within(summary).getByTestId('sales-summary-customer')
    expect(customer.textContent).toBe(LONG_CUSTOMER)
    expect(customer.hasAttribute('title')).toBe(false)
    const lines = within(summary).getAllByRole('listitem')
    // The quantity is the text as typed with its unit: nothing rounded, regrouped or dropped.
    expect(lines.map((line) => line.textContent)).toEqual([`${LONG_PRODUCT} · 1.250,5 kg`])
    expect(within(summary).getByText(/GDC — Göymen A/)).toBeTruthy()
    expect(within(summary).getByText(T.summary.notPriced)).toBeTruthy()
    expect(within(summary).getByText(T.summary.notApproved)).toBeTruthy()
  })

  it('with the lines withheld the product search stays usable and the summary lists no lines', async () => {
    installFetch()
    renderSalesApp(PATH, useHeaderOnlySource)
    await formVisible()
    expect(screen.getByTestId('sales-lines-withheld').getAttribute('role')).toBe('status')
    expect(screen.getByTestId('sales-lines-withheld').getAttribute('data-tone')).toBe('unknown')
    expect(screen.getByLabelText(T.references.productSearch)).toBeTruthy()
    expect(screen.queryByTestId('sales-summary-lines')).toBeNull()
    expect(screen.queryByRole('button', { name: 'Termin ve açıklama' })).toBeNull()
    expect(screen.getAllByRole('heading', { level: 2 }).map((h) => h.textContent)).toEqual([
      'Müşteri', 'Sipariş ve teslimat', T.field.lines, T.summary.heading,
    ])
  })

  it('names each remove control by its row, and removing a line keeps the others', async () => {
    installFetch()
    renderSalesApp(PATH)
    await formVisible()
    await userEvent.click(screen.getByRole('button', { name: T.addLine }))
    expect(screen.getAllByRole('group', { name: /^\d+\. satır$/ })).toHaveLength(2)
    await userEvent.type(within(screen.getByTestId('sales-line-editor-2')).getByLabelText(T.field.quantity), '7')
    await userEvent.click(screen.getByRole('button', { name: `1. satır: ${T.removeLine}` }))
    expect(screen.getAllByRole('group', { name: /^\d+\. satır$/ })).toHaveLength(1)
    expect((screen.getByLabelText(T.field.quantity) as HTMLInputElement).value).toBe('7')
  })

  it('the page stylesheet uses design-system tokens only and lets every fieldset and control shrink on a phone', () => {
    // The stylesheet as written (a module import would only give the generated class names).
    const nodeProcess = (globalThis as unknown as { process: { cwd(): string; getBuiltinModule(name: string): unknown } }).process
    const fs = nodeProcess.getBuiltinModule('node:fs') as { readFileSync(path: string, encoding: 'utf8'): string }
    const path = nodeProcess.getBuiltinModule('node:path') as { resolve(...segments: string[]): string }
    const pageCss = fs.readFileSync(path.resolve(nodeProcess.cwd(), 'src/sales/SalesDraftCreatePage.module.css'), 'utf8')
    const rule = (selector: string) => {
      // The rule that starts a line with exactly this selector (not one that merely ends with it).
      const at = pageCss.indexOf(`
${selector} {`)
      expect(at, selector).toBeGreaterThanOrEqual(0)
      return pageCss.slice(at, pageCss.indexOf('}', at))
    }
    // No literal colour, and no pixel font size outside the tokens.
    expect(pageCss).not.toMatch(/#[0-9a-fA-F]{3,8}\b|rgba?\(|hsla?\(/)
    // A fieldset cannot be narrower than its content unless it is told so; a long option must not widen the page.
    expect(rule('.frame')).toContain('min-width: 0')
    expect(pageCss.slice(pageCss.indexOf('.line,\n.slices {'))).toContain('min-width: 0')
    expect(rule('.control')).toContain('max-width: 100%')
    expect(rule('.control')).toContain('min-width: 0')
    // Every grid on the page is bound to its container, never to its widest child.
    for (const selector of ['.page', '.form', '.frame', '.lines', '.more', '.morePanel', '.summaryFacts']) {
      expect(rule(selector), selector).toContain('grid-template-columns: minmax(0, 1fr)')
    }
    // The whole name is wrapped where it is confirmed, never clipped.
    expect(rule('.summaryFacts dd')).toContain('overflow-wrap: anywhere')
    expect(pageCss).not.toMatch(/text-overflow:\s*ellipsis|line-clamp/)
    expect(pageCss).toMatch(/@media \(max-width: 479px\)/)
  })
})

describe('UI-14 — price entry on the new order', () => {
  const PRICE_WRITE = [...ALL_SALES, SALES_PRICE_WRITE_CAPABILITY]
  const unitPrice = () => screen.getByLabelText(T.field.unitPrice) as HTMLInputElement

  async function fillPrice(price: string, discount = '') {
    await userEvent.type(unitPrice(), price)
    await userEvent.selectOptions(screen.getByLabelText(T.field.priceUnit), KG)
    if (discount !== '') await userEvent.type(screen.getByLabelText(T.field.discountPercent), discount)
  }

  it('renders no price field without the shell’s price-write control, and sends no price', async () => {
    const fetch = installFetch({ onCreate: () => json('{}', 503) })
    renderSalesApp(PATH)
    await fillExample()
    expect(screen.queryByLabelText(T.field.unitPrice)).toBeNull()
    expect(screen.queryByLabelText(T.field.priceUnit)).toBeNull()
    expect(screen.queryByLabelText(T.field.discountPercent)).toBeNull()
    await userEvent.click(saveButton())
    await screen.findByText(T.attempt.unknown)
    const body = JSON.parse(fetch.salesCalls()[0].body as string)
    expect(body.lines[0]).toMatchObject({ unitPrice: null, priceUnitId: null, discountPercent: null })
  })

  it('with the control: sends the typed price, the chosen offered unit and the discount as decimal text; no total is shown', async () => {
    const pending = deferred<Response>()
    const fetch = installFetch({ capabilities: PRICE_WRITE, onCreate: () => pending.promise })
    renderSalesApp(PATH)
    await fillExample()
    const group = screen.getByRole('group', { name: T.pricing.legend })
    expect(group.getAttribute('aria-describedby')).toBeTruthy()
    // The price unit is chosen from what the Product owner offers for the line's product — never pre-selected.
    const unitSelect = within(group).getByLabelText(T.field.priceUnit) as HTMLSelectElement
    expect(unitSelect.value).toBe('')
    expect(Array.from(unitSelect.options).map((option) => option.value)).toEqual(['', KG])
    await fillPrice('1250,50', '12,5')

    const summary = screen.getByRole('region', { name: T.summary.heading })
    expect(within(summary).getByText(T.summary.pricesEntered)).toBeTruthy()
    expect(within(summary).getByTestId('sales-summary-lines').textContent).toContain(T.summary.priceFact('1250,50', 'kg'))
    expect(within(summary).queryByText(T.summary.notPriced)).toBeNull()
    // No amount, net or total is derived on the screen (SAT-D11; API-03 / UI-15 bring the server's totals).
    // 1250,50 less 12,5 % is 1094,1875 a kg, 1 094 187,5 for the line: neither appears anywhere.
    expect(document.body.textContent).not.toMatch(/1\.?094|1094/)

    await userEvent.click(saveButton())
    await waitFor(() => expect(fetch.salesCalls()).toHaveLength(1))
    const body = JSON.parse(fetch.salesCalls()[0].body as string)
    expect(body.lines[0]).toMatchObject({ unitPrice: '1250.5', priceUnitId: KG, discountPercent: '12.5' })
    await act(async () => pending.resolve(json(answerFor(createResponseRaw, fetch.salesCalls()[0].body), 201)))
    await screen.findByRole('heading', { name: T.attempt.completed })
  })

  it('refuses a price without its unit before anything is sent, on the field, from the summary link', async () => {
    const fetch = installFetch({ capabilities: PRICE_WRITE, onCreate: () => json('{}', 500) })
    renderSalesApp(PATH)
    await fillExample()
    await userEvent.type(unitPrice(), '10')
    await userEvent.click(saveButton())
    const link = await screen.findByText(T.validation.priceUnitRequired, { selector: 'a' })
    await userEvent.click(link)
    expect(document.activeElement).toBe(screen.getByLabelText(T.field.priceUnit))
    expect(screen.getByLabelText(T.field.priceUnit).getAttribute('aria-invalid')).toBe('true')
    expect(fetch.salesCalls()).toHaveLength(0)
  })

  it('a 422 on lines[0].unitPrice (money-profile scale) is placed on the price field and keeps what was typed', async () => {
    installFetch({
      capabilities: PRICE_WRITE,
      onCreate: () =>
        json(
          {
            status: 422,
            title: 'validation_failed',
            code: 'validation_failed',
            correlationId: 'ui14-scale',
            errors: [{ field: 'lines[0].unitPrice', code: 'sales_price_scale_exceeded' }],
          },
          422,
        ),
    })
    renderSalesApp(PATH)
    await fillExample()
    await fillPrice('1,1234567')
    await userEvent.click(saveButton())
    await waitFor(() => expect(unitPrice().getAttribute('aria-invalid')).toBe('true'))
    const described = (unitPrice().getAttribute('aria-describedby') ?? '').split(' ').map((id) => document.getElementById(id)?.textContent)
    expect(described).toContain('Birim fiyat para biriminin onaylı ondalık basamak sayısını aşıyor; fiyat yuvarlanmaz.')
    expect(unitPrice().value).toBe('1,1234567')
  })

  it('an unknown outcome retries the priced body under the SAME key', async () => {
    const fetch = installFetch({
      capabilities: PRICE_WRITE,
      onCreate: (attempt, call) =>
        attempt === 1 ? Promise.reject(new TypeError('Failed to fetch')) : json(answerFor(createResponseRaw, call.body), 201),
    })
    renderSalesApp(PATH)
    await fillExample()
    await fillPrice('99')
    await userEvent.click(saveButton())
    await screen.findByText(T.attempt.unknown)
    await userEvent.click(screen.getByRole('button', { name: T.attempt.retry }))
    await screen.findByRole('heading', { name: T.attempt.completed })
    const [first, second] = fetch.salesCalls()
    expect(second.idempotencyKey).toBe(first.idempotencyKey)
    expect(second.body).toBe(first.body)
    expect(JSON.parse(second.body as string).lines[0]).toMatchObject({ unitPrice: '99', priceUnitId: KG })
  })

  it('a writer without price READ: the withheld answer still completes the attempt (no endless unknown)', async () => {
    const withheld = (body: string | null) => {
      const answer = JSON.parse(answerFor(createResponseRaw, body))
      Object.assign(answer.detail.lines[0], { unitPrice: null, priceUnitId: null, discountPercent: null, priceDisclosure: 'Withheld' })
      return JSON.stringify(answer)
    }
    const fetch = installFetch({ capabilities: PRICE_WRITE, onCreate: (_attempt, call) => json(withheld(call.body), 201) })
    renderSalesApp(PATH)
    await fillExample()
    await fillPrice('10')
    await userEvent.click(saveButton())
    await screen.findByRole('heading', { name: T.attempt.completed })
    expect(fetch.salesCalls()).toHaveLength(1)
  })
})

describe('SAT-D123 — due terms ("vade") typed at create', () => {
  it('sends no due terms by default, and a mixed plan with each instalment’s own type when one is typed', async () => {
    const pending = deferred<Response>()
    const fetch = installFetch({ onCreate: () => pending.promise })
    renderSalesApp(PATH)
    await formVisible()
    await fillExample()
    const editor = screen.getByTestId('sales-create-due-terms')
    expect(within(editor).getByText(H.noDueTerms)).toBeTruthy()

    await userEvent.click(within(editor).getByRole('button', { name: H.addDueTerms }))
    const first = within(editor).getByRole('group', { name: H.instalment(1) })
    await userEvent.selectOptions(within(first).getByLabelText(H.basis), 'OrderDate')
    await userEvent.type(within(first).getByLabelText(H.daysAfter), '30')
    await userEvent.type(within(first).getByLabelText(H.sharePercent), '40')
    await userEvent.click(within(editor).getByRole('button', { name: H.addInstalment }))
    const second = within(editor).getByRole('group', { name: H.instalment(2) })
    await userEvent.selectOptions(within(second).getByLabelText(H.basis), 'ShipmentDate')
    await userEvent.type(within(second).getByLabelText(H.daysAfter), '60')
    await userEvent.type(within(second).getByLabelText(H.sharePercent), '60')

    await userEvent.click(saveButton())
    await screen.findByText(T.attempt.submitting)
    const [call] = fetch.salesCalls().filter((candidate) => candidate.method === 'POST')
    expect(JSON.parse(call.body as string).dueTerms).toEqual({ instalments: [
      { sequenceNo: 1, basis: 'OrderDate', daysAfter: 30, sharePercent: '40' },
      { sequenceNo: 2, basis: 'ShipmentDate', daysAfter: 60, sharePercent: '60' },
    ] })
  })

  it('sends dueTerms null when no plan is typed, and refuses a malformed row before anything is sent', async () => {
    const pending = deferred<Response>()
    const fetch = installFetch({ onCreate: () => pending.promise })
    renderSalesApp(PATH)
    await formVisible()
    await fillExample()
    const editor = screen.getByTestId('sales-create-due-terms')
    await userEvent.click(within(editor).getByRole('button', { name: H.addDueTerms }))
    await userEvent.type(within(editor).getByLabelText(H.daysAfter), 'otuz')
    await userEvent.type(within(editor).getByLabelText(H.sharePercent), '100')
    await userEvent.click(saveButton())
    expect(await within(editor).findByRole('alert')).toBeTruthy()
    expect(within(editor).getByRole('alert').textContent).toBe(H.localError({ kind: 'days', row: 1 }))
    expect(fetch.salesCalls().filter((call) => call.method === 'POST')).toHaveLength(0)

    await userEvent.click(within(editor).getByRole('button', { name: H.removeDueTerms }))
    await userEvent.click(saveButton())
    await screen.findByText(T.attempt.submitting)
    const [call] = fetch.salesCalls().filter((candidate) => candidate.method === 'POST')
    expect(JSON.parse(call.body as string).dueTerms).toBeNull()
  })
})

// Native Cari form/attempt behavior is covered by CariQuickCreate.test; these cases exercise the caller's owner read.
// proje kuralı (C review, 23 Dec): the company the created account answers for is set per case; the real component's decoder
// already refuses a foreign account, so the form's own company check is reached only through this stub.
const quickCompany = vi.hoisted(() => ({ id: null as string | null }))
vi.mock('../cari/CariQuickCreate', () => ({ CariQuickCreate: ({ initialRoles, onCreated }: { initialRoles: number; onCreated: (record: import('../cari/mutationContract').CounterpartyMutationResult, signal: AbortSignal) => Promise<boolean> }) =>
  <button type="button" onClick={() => void onCreated({
    id: 'aaaabbbb-1111-4111-8111-111111111111', code: 'CAR-NEW', kind: 1, legalName: 'Yeni Cari', tradeName: null, isActive: true, version: '1',
    account: { id: 'aaaabbbb-2222-4222-8222-222222222222', companyId: quickCompany.id ?? COMPANY_A, roles: initialRoles, isActive: true, version: '1' },
  }, new AbortController().signal)}>Quick test create</button> }))

describe('inline customer creation owner selection', () => {
  it.each([true, false])('keeps the sales form and selects the created account only when the owner confirms eligibility: %s', async eligible => {
    installFetch()
    const original = globalThis.fetch
    const offers = vi.fn(async () => json({ companyId: COMPANY_A, accounts: eligible ? [{ partyId: 'aaaabbbb-1111-4111-8111-111111111111', companyAccountId: 'aaaabbbb-2222-4222-8222-222222222222', label: 'Yeni müşteri' }] : [], nextCursor: null }))
    vi.stubGlobal('fetch', vi.fn((input: RequestInfo | URL, init?: RequestInit) => String(input).includes('/sales/references/accounts') ? offers() : original(input, init)))
    renderSalesApp(PATH)
    await formVisible()
    await chooseAccount(`${PARTY}|${ACCOUNT}`)
    fireEvent.change(screen.getByLabelText(T.field.businessDate), { target: { value: '2026-09-13' } })
    await userEvent.type(screen.getByLabelText(T.field.quantity), '420')
    await userEvent.click(screen.getByRole('button', { name: 'Quick test create' }))
    await waitFor(() => expect(offers).toHaveBeenCalledTimes(1))
    await waitFor(() => expect(chosenAccountKey()).toBe(eligible ? 'aaaabbbb-1111-4111-8111-111111111111|aaaabbbb-2222-4222-8222-222222222222' : `${PARTY}|${ACCOUNT}`))
    expect((screen.getByLabelText(T.field.businessDate) as HTMLInputElement).value).toBe('2026-09-13')
    expect((screen.getByLabelText(T.field.quantity) as HTMLInputElement).value).toBe('420')
  })

  it('never selects or even looks up an account the create answered in another company', async () => {
    installFetch()
    const original = globalThis.fetch
    const offers = vi.fn(async () => json({ companyId: COMPANY_A, accounts: [{ partyId: 'aaaabbbb-1111-4111-8111-111111111111', companyAccountId: 'aaaabbbb-2222-4222-8222-222222222222', label: 'Yeni müşteri' }], nextCursor: null }))
    vi.stubGlobal('fetch', vi.fn((input: RequestInfo | URL, init?: RequestInit) => String(input).includes('q=CAR-NEW') ? offers() : original(input, init)))
    quickCompany.id = '99999999-0000-4000-8000-0000000000bb'
    try {
      renderSalesApp(PATH)
      await formVisible()
      await chooseAccount(`${PARTY}|${ACCOUNT}`)
      await userEvent.click(screen.getByRole('button', { name: 'Quick test create' }))
      await new Promise((resolve) => setTimeout(resolve, 50))
      expect(offers).not.toHaveBeenCalled()
      expect(chosenAccountKey()).toBe(`${PARTY}|${ACCOUNT}`)
    } finally {
      quickCompany.id = null
    }
  })
})


it('consumes a session-bound AI draft only through the native human form and never sends or substitutes the company account', async () => {
  const native = installFetch({ capabilities: ALL_SALES })
  const transport = globalThis.fetch
  const sessionBinding = `v1.${'b1'.repeat(32)}`
  vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit) => {
    const answer = await transport(input, init)
    return String(input).includes('/identity/me') ? json({ ...await answer.json(), authenticationSessionBinding: sessionBinding }) : answer
  })
  const app = renderSalesApp(PATH)
  await formVisible()
  const raw = draftBody({ draftKind: 'sales-order', openIn: { ownerModule: 'Sales', screenCode: 'sales.drafts.create' } })
  const source = { ...raw, counterparty: { ...raw.counterparty, matchedPartyId: PARTY }, lines: raw.lines.map(line => ({ ...line,
    matchedProductId: PRODUCT, matchedProductVersion: OPTIONS_A.products[0].productVersion,
    productCode: draftField('productCode', OPTIONS_A.products[0].code), unit: draftField('unit', OPTIONS_A.products[0].orderUnits[0].code),
    wallThickness: draftField('wallThickness', null, 'unverified', 'missing'),
  })) }
  const context = { companyId: COMPANY_A, actorId: HARNESS_USER_ID, sessionEpoch: 0, sessionBinding }
  await act(() => app.router.navigate(PATH, { state: { [AI_DOCUMENT_DRAFT_STATE_KEY]: { ...context, draft: source } } }))
  await userEvent.click(await screen.findByRole('button', { name: DOCUMENT.date }))
  expect((screen.getByLabelText(T.field.businessDate) as HTMLInputElement).value).toBe('2026-11-20')
  expect(chosenAccountKey()).toBe('')
  await chooseAccount(`${PARTY}|${ACCOUNT}`)
  await userEvent.selectOptions(screen.getByLabelText(T.field.currency), CURRENCY)
  await userEvent.click(screen.getByRole('button', { name: DOCUMENT.lines }))
  expect((screen.getByLabelText(T.field.product) as HTMLSelectElement).value).toBe(PRODUCT)
  expect((screen.getByLabelText(T.field.quantity) as HTMLInputElement).value).toBe('10')
  expect((screen.getByLabelText(T.field.orderUnit) as HTMLSelectElement).value).toBe(KG)
  expect(chosenAccountKey()).toBe(`${PARTY}|${ACCOUNT}`)
  expect(native.salesCalls().filter(call => call.method === 'POST')).toHaveLength(0)
  // Browser history can outlive a login; a handoff from another native session is never consumed.
  await act(() => app.router.navigate(PATH, { state: { [AI_DOCUMENT_DRAFT_STATE_KEY]: { ...context, sessionBinding: 'other-session', draft: source } } }))
  expect(screen.queryByRole('region', { name: DOCUMENT.heading })).toBeNull()
  expect(native.salesCalls().filter(call => call.method === 'POST')).toHaveLength(0)
})

it('keeps a date the person chose: the AI document date button stays off once the date is moved off today', async () => {
  installFetch({ capabilities: ALL_SALES })
  const transport = globalThis.fetch
  const sessionBinding = `v1.${'b1'.repeat(32)}`
  vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit) => {
    const answer = await transport(input, init)
    return String(input).includes('/identity/me') ? json({ ...await answer.json(), authenticationSessionBinding: sessionBinding }) : answer
  })
  const app = renderSalesApp(PATH)
  await formVisible()
  fireEvent.change(screen.getByLabelText(T.field.businessDate), { target: { value: '2099-01-02' } })
  const source = draftBody({ draftKind: 'sales-order', openIn: { ownerModule: 'Sales', screenCode: 'sales.drafts.create' } })
  const context = { companyId: COMPANY_A, actorId: HARNESS_USER_ID, sessionEpoch: 0, sessionBinding }
  await act(() => app.router.navigate(PATH, { state: { [AI_DOCUMENT_DRAFT_STATE_KEY]: { ...context, draft: source } } }))
  const button = await screen.findByRole('button', { name: DOCUMENT.date }) as HTMLButtonElement
  expect(button.disabled).toBe(true)
  expect((screen.getByLabelText(T.field.businessDate) as HTMLInputElement).value).toBe('2099-01-02')
})
