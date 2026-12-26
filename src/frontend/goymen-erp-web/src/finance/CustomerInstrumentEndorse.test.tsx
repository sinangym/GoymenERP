/**
 * P2-f1a (SINAN-CEVAP 7555933914 items 1 and 2) — endorsing a customer cheque to a supplier on the portfolio screen: the
 * server-offered action, the supplier picker (Cari's list, Supplier role, never the instrument's own account), the exact
 * command, one key kept across an unknown answer (and a reload of the same session), the refusal in the user's words and
 * the supplier list's own states. Component/DOM evidence only; SENTETIK data.
 */

import { afterEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { fetchCounterparties } from '../cari/api'
import { CustomerInstrumentPortfolio } from './CustomerInstruments'
import {
  INSTRUMENT_COMPANY,
  INSTRUMENT_ID,
  SUPPLIER_ACCOUNT,
  SUPPLIER_PARTY,
  detailBody,
  instrumentBody,
  movementBody,
} from './customerInstrumentFixtures'
import { ENDORSED_BOUNCED_NOTICE, ENDORSED_NOTICE, ENDORSE_FORM, ISSUE_TEXT, RECEIVE_WARNING_TEXT } from './customerInstrumentText'
import { PURPOSE_FIELD, PURPOSE_LABEL } from './outgoingPaymentPurposeText'
import { NO_REPLY, bankPage, body, found, recordingPort, renderFinance, succeeded } from './testHarness'

vi.mock('../cari/api', () => ({ fetchCounterparties: vi.fn() }))

const CUSTOMER_ACCOUNT = 'c6000000-0000-4000-8000-000000000006'
const PANEL = 'Müşteri çeki · SENTETIK-CEK-1'
const ENDORSE = 'Tedarikçiye ciro et'

function supplierPage() {
  return {
    type: 'ok-single' as const,
    data: {
      items: [
        { id: SUPPLIER_PARTY, code: 'SNT-320', kind: 'Company', legalName: 'SENTETIK Tedarikçi A.Ş.', tradeName: null,
          isActive: true, version: 1,
          companyAccounts: [{ id: SUPPLIER_ACCOUNT, companyId: INSTRUMENT_COMPANY, roles: 2, isActive: true, version: 1 }] },
        // The instrument's own customer account is never offered, even when it also carries the Supplier role.
        { id: 'c5000000-0000-4000-8000-000000000005', code: 'SNT-120', kind: 'Company', legalName: 'SENTETIK Müşteri',
          tradeName: null, isActive: true, version: 1,
          companyAccounts: [{ id: CUSTOMER_ACCOUNT, companyId: INSTRUMENT_COMPANY, roles: 3, isActive: true, version: 1 }] },
        // A customer-only account is not a supplier.
        { id: 'c9000000-0000-4000-8000-000000000009', code: 'SNT-121', kind: 'Company', legalName: 'SENTETIK Yalnız Müşteri',
          tradeName: null, isActive: true, version: 1,
          companyAccounts: [{ id: 'ca000000-0000-4000-8000-00000000000a', companyId: INSTRUMENT_COMPANY, roles: 1,
            isActive: true, version: 1 }] },
      ],
      nextCursor: null, hasMore: false, totalCount: null, countScope: null,
    },
  }
}

function portfolioPort(detail: () => Record<string, unknown>) {
  return recordingPort((method, scope) => {
    if (method === 'listBankAccounts') return found(bankPage(scope.companyId))
    if (method === 'listCustomerInstruments') return found({ companyId: scope.companyId, items: [instrumentBody()], nextCursor: null })
    if (method === 'customerInstrumentDetail') return found(detail())
    if (method === 'customerInstrumentRisk') return NO_REPLY
    return NO_REPLY
  })
}

async function openEndorse() {
  const panel = await screen.findByRole('region', { name: PANEL })
  fireEvent.click(within(panel).getByRole('button', { name: ENDORSE }))
  return { panel, form: within(panel).getByRole('form', { name: ENDORSE }) }
}

afterEach(() => {
  sessionStorage.clear()
  vi.mocked(fetchCounterparties).mockReset()
})

describe('Endorsing a customer instrument (P2-f1a)', () => {
  it('endorses to the chosen supplier with the exact contract and keeps one key across an unknown answer', async () => {
    vi.mocked(fetchCounterparties).mockResolvedValue(supplierPage() as never)
    let current = detailBody(instrumentBody(), ['DepositForCollection', 'Dishonour', 'ReturnToCustomer', 'Collect', 'Endorse'])
    const { port, commands } = portfolioPort(() => current)
    renderFinance(<CustomerInstrumentPortfolio selectedId={INSTRUMENT_ID} onSelect={() => {}} />, { port, router: true })
    const { panel, form } = await openEndorse()

    // Only active Supplier accounts other than the instrument's own one; the read asks the server for suppliers.
    const select = within(form).getByLabelText(ENDORSE_FORM.supplier) as HTMLSelectElement
    await waitFor(() => expect(select.disabled).toBe(false))
    expect(within(select).getAllByRole('option').map((option) => option.textContent))
      .toEqual([ENDORSE_FORM.supplierPlaceholder, 'SNT-320 - SENTETIK Tedarikçi A.Ş.'])
    expect(vi.mocked(fetchCounterparties).mock.calls[0][1]).toMatchObject({ role: ['Supplier'], partyState: 'active',
      accountState: 'active' })
    within(form).getByText(ENDORSE_FORM.currency)

    // Nothing leaves without a supplier and a date.
    fireEvent.click(within(form).getByRole('button', { name: 'Onayla' }))
    await within(form).findByText('Alanları kontrol edin.')
    expect(commands).toHaveLength(0)

    fireEvent.change(select, { target: { value: `${SUPPLIER_PARTY}:${SUPPLIER_ACCOUNT}` } })
    fireEvent.change(within(form).getByLabelText(ENDORSE_FORM.date), { target: { value: '2026-09-26' } })
    fireEvent.change(within(form).getByLabelText('Not (opsiyonel)'), { target: { value: ' SENTETIK ciro ' } })
    fireEvent.change(within(form).getByLabelText(PURPOSE_FIELD.label), { target: { value: 'SupplierPayment' } })
    fireEvent.click(within(form).getByRole('button', { name: 'Onayla' }))
    await waitFor(() => expect(commands).toHaveLength(1))
    expect(commands[0].method).toBe('endorseCustomerInstrument')
    expect(commands[0].scope).toEqual({ companyId: INSTRUMENT_COMPANY })
    expect(commands[0].request).toEqual({
      instrumentId: INSTRUMENT_ID, expectedVersion: '1', endorseePartyId: SUPPLIER_PARTY,
      endorseeCompanyAccountId: SUPPLIER_ACCOUNT, endorsedOn: '2026-09-26', note: 'SENTETIK ciro',
      purpose: 'SupplierPayment',
    })
    // The key is reserved in the session before the request leaves.
    const stored = Object.keys(sessionStorage).filter((key) => key.startsWith('goymen.finance.customer-instrument.endorse.v1:'))
    expect(stored).toHaveLength(1)
    expect(stored[0].endsWith(`:${INSTRUMENT_COMPANY}:${INSTRUMENT_ID}`)).toBe(true)

    await commands[0].resolve(NO_REPLY)
    await within(form).findByText('Sonuç bilinmiyor. Yeni işlem başlatmayın; aynı işlemi yeniden gönderin. Böylece işlem iki kez kaydedilmez.')
    fireEvent.click(within(form).getByRole('button', { name: 'Onayla' }))
    await waitFor(() => expect(commands).toHaveLength(2))
    expect(commands[1].key).toBe(commands[0].key)

    const endorsed = instrumentBody({ status: 'Endorsed', version: '2', statusChangedOn: '2026-09-26',
      endorseePartyId: SUPPLIER_PARTY, endorseeCompanyAccountId: SUPPLIER_ACCOUNT })
    current = detailBody(endorsed, ['Dishonour', 'SettleEndorsement'], [movementBody(), movementBody({ version: '2',
      fromStatus: 'InPortfolio', toStatus: 'Endorsed', occurredOn: '2026-09-26', note: 'SENTETIK ciro' })])
    await commands[1].resolve(succeeded(endorsed, true))
    await screen.findByText(`${ENDORSE}: İşlem kaydedildi.`)
    // A definite answer releases the key.
    expect(Object.keys(sessionStorage).filter((key) => key.startsWith('goymen.finance.customer-instrument.endorse.v1:')))
      .toHaveLength(0)
    await within(panel).findByText(ENDORSED_NOTICE)
    within(panel).getByText('Portföyde → Tedarikçiye ciro edildi', { exact: false })
    expect(within(panel).getByRole('link', { name: ENDORSE_FORM.openSupplier }).getAttribute('href'))
      .toContain(`ekstreHesap=${SUPPLIER_ACCOUNT}`)
    within(panel).getByRole('button', { name: 'Ciro edilen evrakın tahsilini belgeyle teyit et' })
    expect(within(panel).queryByRole('button', { name: ENDORSE })).toBeNull()
  })

  it('a reload of the same session resends the pending endorsement with its reserved key', async () => {
    vi.mocked(fetchCounterparties).mockResolvedValue(supplierPage() as never)
    const current = detailBody(instrumentBody(), ['Endorse'])
    const first = portfolioPort(() => current)
    const view = renderFinance(<CustomerInstrumentPortfolio selectedId={INSTRUMENT_ID} onSelect={() => {}} />,
      { port: first.port, router: true })
    const fill = async () => {
      const { form } = await openEndorse()
      const select = within(form).getByLabelText(ENDORSE_FORM.supplier) as HTMLSelectElement
      await waitFor(() => expect(select.disabled).toBe(false))
      fireEvent.change(select, { target: { value: `${SUPPLIER_PARTY}:${SUPPLIER_ACCOUNT}` } })
      fireEvent.change(within(form).getByLabelText(ENDORSE_FORM.date), { target: { value: '2026-09-26' } })
      fireEvent.change(within(form).getByLabelText(PURPOSE_FIELD.label), { target: { value: 'SupplierAdvance' } })
      fireEvent.click(within(form).getByRole('button', { name: 'Onayla' }))
    }
    await fill()
    await waitFor(() => expect(first.commands).toHaveLength(1))
    await first.commands[0].resolve(NO_REPLY)
    view.unmount()

    const second = portfolioPort(() => current)
    renderFinance(<CustomerInstrumentPortfolio selectedId={INSTRUMENT_ID} onSelect={() => {}} />,
      { port: second.port, router: true })
    await fill()
    await waitFor(() => expect(second.commands).toHaveLength(1))
    expect(second.commands[0].key).toBe(first.commands[0].key)
  })

  it('shows a refusal in the user\'s words and says when the supplier list is empty or unavailable', async () => {
    vi.mocked(fetchCounterparties).mockResolvedValue(supplierPage() as never)
    const { port, commands } = portfolioPort(() => detailBody(instrumentBody(), ['Endorse']))
    const view = renderFinance(<CustomerInstrumentPortfolio selectedId={INSTRUMENT_ID} onSelect={() => {}} />,
      { port, router: true })
    const { form } = await openEndorse()
    const select = within(form).getByLabelText(ENDORSE_FORM.supplier) as HTMLSelectElement
    await waitFor(() => expect(select.disabled).toBe(false))
    fireEvent.change(select, { target: { value: `${SUPPLIER_PARTY}:${SUPPLIER_ACCOUNT}` } })
    fireEvent.change(within(form).getByLabelText(ENDORSE_FORM.date), { target: { value: '2026-09-26' } })
    fireEvent.change(within(form).getByLabelText(PURPOSE_FIELD.label), { target: { value: 'SupplierPayment' } })
    fireEvent.click(within(form).getByRole('button', { name: 'Onayla' }))
    await waitFor(() => expect(commands).toHaveLength(1))
    await commands[0].resolve(body({
      outcome: 'ValidationFailed', resource: null, isReplay: false, originalCorrelationId: 'SENTETIK-1',
      issues: [{ field: 'endorseeCompanyAccountId', code: 'instrument_endorsee_not_supplier' }],
    }))
    await within(form).findByText('İşlem reddedildi: Seçilen cari hesap tedarikçi değil; ciro yalnız tedarikçiye yapılır.')
    view.unmount()

    for (const [answer, text] of [
      [{ type: 'ok-single', data: { items: [], nextCursor: null, hasMore: false, totalCount: null, countScope: null } },
        ENDORSE_FORM.suppliersEmpty],
      // A 401 / 403 is reported to the shell boundary, which owns what happens next (not asserted here).
      [{ type: 'http', status: 503 }, ENDORSE_FORM.suppliersUnavailable],
      [{ type: 'network-error' }, ENDORSE_FORM.suppliersUnavailable],
    ] as const) {
      vi.mocked(fetchCounterparties).mockResolvedValue(answer as never)
      const next = portfolioPort(() => detailBody(instrumentBody(), ['Endorse']))
      const rendered = renderFinance(<CustomerInstrumentPortfolio selectedId={INSTRUMENT_ID} onSelect={() => {}} />,
        { port: next.port, router: true })
      const opened = await openEndorse()
      await within(opened.form).findByText(text, { exact: false })
      expect((within(opened.form).getByLabelText(ENDORSE_FORM.supplier) as HTMLSelectElement).disabled).toBe(true)
      rendered.unmount()
    }
  })

  // FNS-D166: the outgoing payment purpose is required, never preselected, and refused in the user's words.
  async function fillAllButPurpose() {
    const { form } = await openEndorse()
    const select = within(form).getByLabelText(ENDORSE_FORM.supplier) as HTMLSelectElement
    await waitFor(() => expect(select.disabled).toBe(false))
    fireEvent.change(select, { target: { value: `${SUPPLIER_PARTY}:${SUPPLIER_ACCOUNT}` } })
    fireEvent.change(within(form).getByLabelText(ENDORSE_FORM.date), { target: { value: '2026-09-26' } })
    return form
  }

  it('offers the three purposes with none preselected and sends nothing until one is chosen', async () => {
    vi.mocked(fetchCounterparties).mockResolvedValue(supplierPage() as never)
    const { port, commands } = portfolioPort(() => detailBody(instrumentBody(), ['Endorse']))
    renderFinance(<CustomerInstrumentPortfolio selectedId={INSTRUMENT_ID} onSelect={() => {}} />, { port, router: true })
    const form = await fillAllButPurpose()
    const purpose = within(form).getByLabelText(PURPOSE_FIELD.label) as HTMLSelectElement
    expect(purpose.value).toBe('')
    expect(within(purpose).getAllByRole('option').map((option) => option.textContent)).toEqual([
      PURPOSE_FIELD.placeholder, 'Fatura ödemesi', 'Tedarikçiye avans', 'Müşteri avans iadesi',
    ])

    fireEvent.click(within(form).getByRole('button', { name: 'Onayla' }))
    const error = await within(form).findByText('Ödemenin amacını seçin.')
    expect(error.id).toBe('instrument-endorse-purpose-error')
    expect(purpose.getAttribute('aria-invalid')).toBe('true')
    expect(purpose.getAttribute('aria-describedby')).toBe('instrument-endorse-purpose-error')
    expect(commands).toHaveLength(0)
    expect(Object.keys(sessionStorage).filter((key) => key.startsWith('goymen.finance.customer-instrument.endorse.v1:')))
      .toHaveLength(0)

    fireEvent.change(purpose, { target: { value: 'CustomerAdvanceRefund' } })
    expect(within(form).queryByText('Ödemenin amacını seçin.')).toBeNull()
    fireEvent.click(within(form).getByRole('button', { name: 'Onayla' }))
    await waitFor(() => expect(commands).toHaveLength(1))
    expect(commands[0].request).toEqual({
      instrumentId: INSTRUMENT_ID, expectedVersion: '1', endorseePartyId: SUPPLIER_PARTY,
      endorseeCompanyAccountId: SUPPLIER_ACCOUNT, endorsedOn: '2026-09-26', note: null, purpose: 'CustomerAdvanceRefund',
    })
    expect(PURPOSE_LABEL.CustomerAdvanceRefund).toBe('Müşteri avans iadesi')
  })

  it.each([
    ['finance_outgoing_purpose_required', 'İşlem reddedildi: Ödemenin amacını seçin.'],
    ['finance_outgoing_purpose_invalid', 'İşlem reddedildi: Seçilen ödeme amacı geçerli değil.'],
  ])('a 422 refusal %s of the purpose is shown in the user\'s words', async (code, text) => {
    vi.mocked(fetchCounterparties).mockResolvedValue(supplierPage() as never)
    const { port, commands } = portfolioPort(() => detailBody(instrumentBody(), ['Endorse']))
    renderFinance(<CustomerInstrumentPortfolio selectedId={INSTRUMENT_ID} onSelect={() => {}} />, { port, router: true })
    const form = await fillAllButPurpose()
    fireEvent.change(within(form).getByLabelText(PURPOSE_FIELD.label), { target: { value: 'SupplierPayment' } })
    fireEvent.click(within(form).getByRole('button', { name: 'Onayla' }))
    await waitFor(() => expect(commands).toHaveLength(1))
    await commands[0].resolve(body({
      outcome: 'ValidationFailed', resource: null, isReplay: false, originalCorrelationId: 'SENTETIK-1',
      issues: [{ field: 'purpose', code }],
    }))
    await within(form).findByText(text)
    expect(within(form).queryByText(code, { exact: false })).toBeNull()
  })

  it('Soru 9: an endorsement to a passive supplier refused for an unreadable balance says nothing was recorded', async () => {
    vi.mocked(fetchCounterparties).mockResolvedValue(supplierPage() as never)
    const { port, commands } = portfolioPort(() => detailBody(instrumentBody(), ['Endorse']))
    renderFinance(<CustomerInstrumentPortfolio selectedId={INSTRUMENT_ID} onSelect={() => {}} />, { port, router: true })
    const { form } = await openEndorse()
    const select = within(form).getByLabelText(ENDORSE_FORM.supplier) as HTMLSelectElement
    await waitFor(() => expect(select.disabled).toBe(false))
    fireEvent.change(select, { target: { value: `${SUPPLIER_PARTY}:${SUPPLIER_ACCOUNT}` } })
    fireEvent.change(within(form).getByLabelText(ENDORSE_FORM.date), { target: { value: '2026-09-26' } })
    fireEvent.change(within(form).getByLabelText(PURPOSE_FIELD.label), { target: { value: 'SupplierPayment' } })
    fireEvent.click(within(form).getByRole('button', { name: 'Onayla' }))
    await waitFor(() => expect(commands).toHaveLength(1))
    await commands[0].resolve(body({
      outcome: 'ValidationFailed', resource: null, isReplay: false, originalCorrelationId: 'SENTETIK-1',
      issues: [{ field: 'money.amount', code: 'passive_party_open_balance_unavailable' }],
    }))
    await within(form).findByText(`İşlem reddedildi: ${ISSUE_TEXT.passive_party_open_balance_unavailable}`)
    expect(ISSUE_TEXT.passive_party_open_balance_unavailable).toContain('kaydedilmedi')
    expect(within(form).queryByText('alındı', { exact: false })).toBeNull()
    expect(screen.queryByText(RECEIVE_WARNING_TEXT.passive_party_open_balance_unavailable, { exact: false })).toBeNull()
  })

  it('an endorsed cheque that came back unpaid says both sides were reopened', async () => {
    const bounced = instrumentBody({ status: 'Bounced', version: '3', statusChangedOn: '2026-10-20',
      endorseePartyId: SUPPLIER_PARTY, endorseeCompanyAccountId: SUPPLIER_ACCOUNT })
    const { port } = portfolioPort(() => detailBody(bounced, ['ReturnToCustomer']))
    renderFinance(<CustomerInstrumentPortfolio selectedId={INSTRUMENT_ID} onSelect={() => {}} />, { port, router: true })
    const panel = await screen.findByRole('region', { name: PANEL })
    within(panel).getByText(ENDORSED_BOUNCED_NOTICE)
    expect(within(panel).queryByText(ENDORSED_NOTICE)).toBeNull()
  })
})
