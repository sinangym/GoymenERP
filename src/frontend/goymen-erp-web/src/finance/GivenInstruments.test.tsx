/**
 * P2-f1b given instrument screens — issue, list, detail, the server-offered next steps, the one-key payment, the
 * return, refusals in the user's words and redaction. Component/DOM evidence only (the real API and SQL are the
 * backend acceptance tests).
 */

import { describe, expect, it, vi } from 'vitest'
import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { GivenInstrumentIssueForm, GivenInstrumentRegister } from './GivenInstruments'
import {
  GIVEN_ACCOUNT,
  GIVEN_BANK,
  GIVEN_COMPANY,
  GIVEN_CURRENCY,
  GIVEN_ID,
  GIVEN_PARTY,
  givenBody,
  givenDetailBody,
  givenMovementBody,
} from './givenInstrumentFixtures'
import { MESSAGE, REGISTER_EMPTY, REGISTER_TITLE, REGISTER_UNAVAILABLE } from './givenInstrumentText'
import { PURPOSE_FIELD, PURPOSE_LABEL } from './outgoingPaymentPurposeText'
import { AMOUNT_REDACTED } from './financeText'
import { NO_REPLY, bankPage, body, found, recordingPort, renderFinance, succeeded } from './testHarness'

const PANEL = 'Kendi çekimiz · SENTETIK-VCEK-1'

function registerPort(detail: () => Record<string, unknown>, list?: () => Record<string, unknown>[]) {
  return recordingPort((method, scope) => {
    if (method === 'listBankAccounts') return found(bankPage(scope.companyId))
    if (method === 'listGivenInstruments') {
      return found({ companyId: scope.companyId, items: list?.() ?? [givenBody()], nextCursor: null })
    }
    if (method === 'givenInstrumentDetail') return found(detail())
    return NO_REPLY
  })
}

describe('GivenInstrumentRegister', () => {
  it('lists the given instruments and opens one', async () => {
    const onSelect = vi.fn()
    const { port } = registerPort(() => givenDetailBody())
    renderFinance(<GivenInstrumentRegister selectedId={null} onSelect={onSelect} />, { port, router: true })
    const row = (await screen.findByRole('rowheader', { name: 'SENTETIK-VCEK-1' })).closest('tr') as HTMLElement
    within(row).getByText('Kendi çekimiz')
    within(row).getByText('Verildi')
    within(row).getByText('1.500,00')
    fireEvent.click(within(row).getByRole('button', { name: 'Aç: SENTETIK-VCEK-1' }))
    expect(onSelect).toHaveBeenCalledWith(GIVEN_ID)
  })

  it('distinguishes empty, forbidden, unavailable and malformed answers', async () => {
    const empty = registerPort(() => givenDetailBody(), () => [])
    const first = renderFinance(<GivenInstrumentRegister selectedId={null} onSelect={() => {}} />,
      { port: empty.port, router: true })
    await screen.findByText(REGISTER_EMPTY)
    first.unmount()

    const unavailable = recordingPort(() => body({ outcome: 'Unavailable', resource: null }))
    const second = renderFinance(<GivenInstrumentRegister selectedId={null} onSelect={() => {}} />,
      { port: unavailable.port, router: true })
    await screen.findByText(REGISTER_UNAVAILABLE)
    second.unmount()

    const malformed = recordingPort((method, scope) => method === 'listGivenInstruments'
      ? found({ companyId: scope.companyId, items: [givenBody({ status: 'Bounced' })], nextCursor: null })
      : NO_REPLY)
    const third = renderFinance(<GivenInstrumentRegister selectedId={null} onSelect={() => {}} />,
      { port: malformed.port, router: true })
    await waitFor(() => expect(screen.queryByRole('rowheader', { name: 'SENTETIK-VCEK-1' })).toBeNull())
    await waitFor(() => expect(malformed.reads.length).toBeGreaterThan(0))
    expect(screen.getByRole('heading', { name: REGISTER_TITLE })).toBeTruthy()
    third.unmount()

    const denied = recordingPort(() => body({ outcome: 'Denied', resource: null }))
    renderFinance(<GivenInstrumentRegister selectedId={null} onSelect={() => {}} />, { port: denied.port, router: true })
    await waitFor(() => expect(denied.reads.length).toBeGreaterThan(0))
    expect(screen.queryByRole('rowheader', { name: 'SENTETIK-VCEK-1' })).toBeNull()
  })

  it('an actor without the amount grant sees no digits and no step the server did not offer', async () => {
    const redacted = givenBody({ amount: { disclosure: 'Redacted', money: null } })
    const { port } = registerPort(() => givenDetailBody(redacted, []), () => [redacted])
    const view = renderFinance(<GivenInstrumentRegister selectedId={GIVEN_ID} onSelect={() => {}} />, { port, router: true })
    await screen.findByRole('region', { name: PANEL })
    expect(screen.getAllByText(AMOUNT_REDACTED).length).toBe(2)
    expect(view.container.textContent).not.toMatch(/1\.500|1500/)
    expect(screen.queryByRole('button', { name: 'Bankadan ödendi olarak kaydet' })).toBeNull()
  })

  it('pays with one key: an unknown answer keeps it, the retry reuses it, and the paid instrument offers nothing more', async () => {
    let current = givenDetailBody()
    const { port, commands } = registerPort(() => current)
    renderFinance(<GivenInstrumentRegister selectedId={GIVEN_ID} onSelect={() => {}} />, { port, router: true })
    const panel = await screen.findByRole('region', { name: PANEL })
    fireEvent.click(within(panel).getByRole('button', { name: 'Bankadan ödendi olarak kaydet' }))
    const form = within(panel).getByRole('form', { name: 'Bankadan ödendi olarak kaydet' })
    fireEvent.click(within(form).getByRole('button', { name: 'Onayla' }))
    await within(form).findByText(MESSAGE.invalid)
    expect(commands).toHaveLength(0)

    fireEvent.change(within(form).getByLabelText('Ödeme tarihi'), { target: { value: '2026-11-30' } })
    fireEvent.click(within(form).getByRole('button', { name: 'Onayla' }))
    await waitFor(() => expect(commands).toHaveLength(1))
    expect(commands[0].method).toBe('payGivenInstrument')
    expect(commands[0].scope).toEqual({ companyId: GIVEN_COMPANY })
    expect(commands[0].request).toEqual({ instrumentId: GIVEN_ID, expectedVersion: '1', paidOn: '2026-11-30', valueOn: null })
    await commands[0].resolve(NO_REPLY)
    await within(form).findByText(MESSAGE.unknown)

    fireEvent.click(within(form).getByRole('button', { name: 'Onayla' }))
    await waitFor(() => expect(commands).toHaveLength(2))
    expect(commands[1].key).toBe(commands[0].key)
    const paid = givenBody({ status: 'Paid', version: '2', statusChangedOn: '2026-11-30' })
    current = givenDetailBody(paid, [], [givenMovementBody(),
      givenMovementBody({ version: '2', fromStatus: 'Issued', toStatus: 'Paid', occurredOn: '2026-11-30' })])
    await commands[1].resolve(succeeded(paid, true))
    await screen.findByText(`Bankadan ödendi olarak kaydet: ${MESSAGE.done}`)
    await within(panel).findByText('Verildi → Ödendi', { exact: false })
    expect(within(panel).queryByRole('button', { name: 'Bankadan ödendi olarak kaydet' })).toBeNull()
  })

  it('returns with exactly the server contract and shows a refusal in the user\'s words', async () => {
    const { port, commands } = registerPort(() => givenDetailBody())
    renderFinance(<GivenInstrumentRegister selectedId={GIVEN_ID} onSelect={() => {}} />, { port, router: true })
    const panel = await screen.findByRole('region', { name: PANEL })
    fireEvent.click(within(panel).getByRole('button', { name: 'İade alındı olarak kaydet' }))
    const form = within(panel).getByRole('form', { name: 'İade alındı olarak kaydet' })
    fireEvent.change(within(form).getByLabelText('İşlem tarihi'), { target: { value: '2026-09-01' } })
    fireEvent.change(within(form).getByLabelText('Not (opsiyonel)'), { target: { value: ' SENTETIK iade ' } })
    fireEvent.click(within(form).getByRole('button', { name: 'Onayla' }))
    await waitFor(() => expect(commands).toHaveLength(1))
    expect(commands[0].method).toBe('changeGivenInstrumentStatus')
    expect(commands[0].request).toEqual({
      instrumentId: GIVEN_ID, expectedVersion: '1', transition: 'Return', occurredOn: '2026-09-01', note: 'SENTETIK iade',
    })
    await commands[0].resolve(body({
      outcome: 'ValidationFailed', resource: null, isReplay: false, originalCorrelationId: 'SENTETIK-1',
      issues: [{ field: 'occurredOn', code: 'given_instrument_date_before_previous_movement' }],
    }))
    await within(form).findByText('İşlem reddedildi: Tarih önceki hareketten önce olamaz.')
    within(panel).getAllByText('Verildi')
  })

  it('a stale version is a conflict, not a success', async () => {
    const { port, commands } = registerPort(() => givenDetailBody())
    renderFinance(<GivenInstrumentRegister selectedId={GIVEN_ID} onSelect={() => {}} />, { port, router: true })
    const panel = await screen.findByRole('region', { name: PANEL })
    fireEvent.click(within(panel).getByRole('button', { name: 'İptal et' }))
    const form = within(panel).getByRole('form', { name: 'İptal et' })
    fireEvent.change(within(form).getByLabelText('İşlem tarihi'), { target: { value: '2026-10-05' } })
    fireEvent.click(within(form).getByRole('button', { name: 'Onayla' }))
    await waitFor(() => expect(commands).toHaveLength(1))
    await commands[0].resolve(body({
      outcome: 'VersionConflict', resource: null, isReplay: false, originalCorrelationId: 'SENTETIK-1',
      issues: [{ field: 'expectedVersion', code: 'version_conflict' }],
    }))
    await within(form).findByText(MESSAGE.conflict)
  })
})

describe('GivenInstrumentIssueForm', () => {
  it('issues a cheque with the exact contract (tr-TR amount, the bank account\'s currency) and links to the register', async () => {
    const { port, commands } = recordingPort((method, scope) =>
      method === 'listBankAccounts' ? found(bankPage(scope.companyId)) : NO_REPLY)
    renderFinance(<GivenInstrumentIssueForm party={{ partyId: GIVEN_PARTY, companyAccountId: GIVEN_ACCOUNT }} />,
      { port, router: true })

    fireEvent.click(await screen.findByRole('button', { name: 'Tedarikçiye ver' }))
    await screen.findByText(MESSAGE.invalid)
    expect(commands).toHaveLength(0)

    fireEvent.change(screen.getByLabelText('Seri / belge no'), { target: { value: ' SENTETIK-VCEK-9 ' } })
    await waitFor(() => expect((screen.getByLabelText('Banka hesabı (ödenecek hesap)') as HTMLSelectElement).disabled)
      .toBe(false))
    fireEvent.change(screen.getByLabelText('Banka hesabı (ödenecek hesap)'), { target: { value: GIVEN_BANK } })
    fireEvent.change(screen.getByLabelText('Vade tarihi'), { target: { value: '2026-11-30' } })
    fireEvent.change(screen.getByLabelText('Veriliş tarihi'), { target: { value: '2026-10-01' } })
    fireEvent.change(screen.getByLabelText('Nominal tutar'), { target: { value: '1500,50' } })
    fireEvent.change(screen.getByLabelText(PURPOSE_FIELD.label), { target: { value: 'SupplierPayment' } })
    fireEvent.click(screen.getByRole('button', { name: 'Tedarikçiye ver' }))

    await waitFor(() => expect(commands).toHaveLength(1))
    expect(commands[0].method).toBe('issueGivenInstrument')
    expect(commands[0].request).toEqual({
      kind: 'Cheque', partyId: GIVEN_PARTY, companyAccountId: GIVEN_ACCOUNT, bankAccountId: GIVEN_BANK,
      serialNumber: 'SENTETIK-VCEK-9', dueOn: '2026-11-30', issuedOn: '2026-10-01',
      money: { amount: '1500.50', currencyId: GIVEN_CURRENCY }, description: null, purpose: 'SupplierPayment',
    })
    await commands[0].resolve(succeeded(givenBody({ serialNumber: 'SENTETIK-VCEK-9',
      amount: { disclosure: 'Visible', money: { amount: '1500.50', currencyId: GIVEN_CURRENCY } } })))
    await screen.findByText('Tedarikçiye verildi — tedarikçi borcu kapandı.')
    expect(screen.getByRole('link', { name: 'Listede aç' }).getAttribute('href'))
      .toBe(`/finans/verilen-cek-senetleri?verilenCek=${GIVEN_ID}`)
  })

  it('a payee that is not a supplier is refused in the user\'s words and the key is retired', async () => {
    const { port, commands } = recordingPort((method, scope) =>
      method === 'listBankAccounts' ? found(bankPage(scope.companyId)) : NO_REPLY)
    renderFinance(<GivenInstrumentIssueForm party={{ partyId: GIVEN_PARTY, companyAccountId: GIVEN_ACCOUNT }} />,
      { port, router: true })
    fireEvent.change(await screen.findByLabelText('Tür'), { target: { value: 'PromissoryNote' } })
    fireEvent.change(screen.getByLabelText('Seri / belge no'), { target: { value: 'SENTETIK-VSNT-1' } })
    await waitFor(() => expect((screen.getByLabelText('Banka hesabı (ödenecek hesap)') as HTMLSelectElement).disabled)
      .toBe(false))
    fireEvent.change(screen.getByLabelText('Banka hesabı (ödenecek hesap)'), { target: { value: GIVEN_BANK } })
    fireEvent.change(screen.getByLabelText('Vade tarihi'), { target: { value: '2026-12-15' } })
    fireEvent.change(screen.getByLabelText('Veriliş tarihi'), { target: { value: '2026-10-01' } })
    fireEvent.change(screen.getByLabelText('Nominal tutar'), { target: { value: '250' } })
    fireEvent.change(screen.getByLabelText(PURPOSE_FIELD.label), { target: { value: 'SupplierAdvance' } })
    fireEvent.click(screen.getByRole('button', { name: 'Tedarikçiye ver' }))
    await waitFor(() => expect(commands).toHaveLength(1))
    expect(commands[0].request).toMatchObject({ kind: 'PromissoryNote', money: { amount: '250' }, purpose: 'SupplierAdvance' })
    await commands[0].resolve(body({
      outcome: 'ValidationFailed', resource: null, isReplay: false, originalCorrelationId: 'SENTETIK-1',
      issues: [{ field: 'companyAccountId', code: 'given_instrument_payee_not_supplier' }],
    }))
    await screen.findByText('İşlem reddedildi: Cari hesap tedarikçi değil; çek/senet yalnız tedarikçiye verilir.')
    fireEvent.click(screen.getByRole('button', { name: 'Tedarikçiye ver' }))
    await waitFor(() => expect(commands).toHaveLength(2))
    expect(commands[1].key).not.toBe(commands[0].key)
  })

  // FNS-D166: the outgoing payment purpose is required, never preselected, and refused in the user's words.
  async function fillAllButPurpose() {
    fireEvent.change(await screen.findByLabelText('Seri / belge no'), { target: { value: 'SENTETIK-VCEK-7' } })
    await waitFor(() => expect((screen.getByLabelText('Banka hesabı (ödenecek hesap)') as HTMLSelectElement).disabled)
      .toBe(false))
    fireEvent.change(screen.getByLabelText('Banka hesabı (ödenecek hesap)'), { target: { value: GIVEN_BANK } })
    fireEvent.change(screen.getByLabelText('Vade tarihi'), { target: { value: '2026-11-30' } })
    fireEvent.change(screen.getByLabelText('Veriliş tarihi'), { target: { value: '2026-10-01' } })
    fireEvent.change(screen.getByLabelText('Nominal tutar'), { target: { value: '100' } })
  }

  it('offers the three purposes with none preselected and sends nothing until one is chosen', async () => {
    const { port, commands } = recordingPort((method, scope) =>
      method === 'listBankAccounts' ? found(bankPage(scope.companyId)) : NO_REPLY)
    renderFinance(<GivenInstrumentIssueForm party={{ partyId: GIVEN_PARTY, companyAccountId: GIVEN_ACCOUNT }} />,
      { port, router: true })
    await fillAllButPurpose()
    const select = screen.getByLabelText(PURPOSE_FIELD.label) as HTMLSelectElement
    expect(select.value).toBe('')
    expect(within(select).getAllByRole('option').map((option) => option.textContent)).toEqual([
      PURPOSE_FIELD.placeholder, PURPOSE_LABEL.SupplierPayment, PURPOSE_LABEL.SupplierAdvance,
      PURPOSE_LABEL.CustomerAdvanceRefund,
    ])
    expect([PURPOSE_LABEL.SupplierPayment, PURPOSE_LABEL.SupplierAdvance, PURPOSE_LABEL.CustomerAdvanceRefund])
      .toEqual(['Fatura ödemesi', 'Tedarikçiye avans', 'Müşteri avans iadesi'])

    fireEvent.click(screen.getByRole('button', { name: 'Tedarikçiye ver' }))
    const error = await screen.findByText('Ödemenin amacını seçin.')
    expect(error.id).toBe('given-purpose-error')
    expect(select.getAttribute('aria-invalid')).toBe('true')
    expect(select.getAttribute('aria-describedby')).toBe('given-purpose-error')
    expect(commands).toHaveLength(0)

    fireEvent.change(select, { target: { value: 'CustomerAdvanceRefund' } })
    expect(screen.queryByText('Ödemenin amacını seçin.')).toBeNull()
    expect(select.getAttribute('aria-invalid')).toBeNull()
    fireEvent.click(screen.getByRole('button', { name: 'Tedarikçiye ver' }))
    await waitFor(() => expect(commands).toHaveLength(1))
    expect(commands[0].request).toMatchObject({ serialNumber: 'SENTETIK-VCEK-7', purpose: 'CustomerAdvanceRefund' })
  })

  it.each([
    ['finance_outgoing_purpose_required', 'İşlem reddedildi: Ödemenin amacını seçin.'],
    ['finance_outgoing_purpose_invalid', 'İşlem reddedildi: Seçilen ödeme amacı geçerli değil.'],
  ])('a 422 refusal %s of the purpose is shown in the user\'s words', async (code, text) => {
    const { port, commands } = recordingPort((method, scope) =>
      method === 'listBankAccounts' ? found(bankPage(scope.companyId)) : NO_REPLY)
    renderFinance(<GivenInstrumentIssueForm party={{ partyId: GIVEN_PARTY, companyAccountId: GIVEN_ACCOUNT }} />,
      { port, router: true })
    await fillAllButPurpose()
    fireEvent.change(screen.getByLabelText(PURPOSE_FIELD.label), { target: { value: 'SupplierPayment' } })
    fireEvent.click(screen.getByRole('button', { name: 'Tedarikçiye ver' }))
    await waitFor(() => expect(commands).toHaveLength(1))
    await commands[0].resolve(body({
      outcome: 'ValidationFailed', resource: null, isReplay: false, originalCorrelationId: 'SENTETIK-1',
      issues: [{ field: 'purpose', code }],
    }))
    await screen.findByText(text)
    expect(screen.queryByText(code, { exact: false })).toBeNull()
  })
})
