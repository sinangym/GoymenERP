import { fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { FinancePortProvider } from './financePort'
import type { ManualBankPaymentView } from './manualBankPaymentContract'
import type { FinanceReceiptPort } from './port'
import { bankAccount, found, renderFinance, shellFor } from './testHarness'
import { MANUAL_BANK_PAYMENT_LIST_TEXT, MANUAL_BANK_PAYMENT_STATUS_LABEL } from './manualBankPaymentText'
import { BANK_NAME_UNAVAILABLE, MANUAL_BANK_PAYMENT_PURPOSE_TEXT, MANUAL_BANK_PAYMENT_SETTLEMENT_TEXT } from './financeText'
import { createHttpFinancePort } from './httpPort'
import {
  ManualBankPaymentCreatePage,
  ManualBankPaymentDetailPage,
  ManualBankPaymentListPage,
} from './ManualBankPaymentPages'

const COMPANY = '11111111-1111-4111-8111-111111111111'
const PAYMENT = '22222222-2222-4222-8222-222222222222'
const PARTY = '33333333-3333-4333-8333-333333333333'
const ACCOUNT = '44444444-4444-4444-8444-444444444444'
const BANK = '55555555-5555-4555-8555-555555555555'
const CURRENCY = '66666666-6666-4666-8666-666666666666'
const PROFILE = '77777777-7777-4777-8777-777777777777'
const CREATE_ENTRY = {
  partyId: PARTY, companyAccountId: ACCOUNT, treasuryAccountId: BANK, currencyId: CURRENCY,
  profile: { profileId: PROFILE, version: '1' },
}
const CASH_USE_REFUSAL = 'Sevkte kullanılan tutar geçici olarak okunamadı; iade kaydedilmedi. Lütfen tekrar deneyin.'

function view(status: 'Draft' | 'Approved' | 'Recorded') {
  return {
    id: PAYMENT, companyId: COMPANY, status,
    linkedDocument: null,
    preparation: {
      partyId: PARTY, companyAccountId: ACCOUNT, treasuryAccountId: BANK,
      money: { amount: '1250.50', currencyId: CURRENCY }, profile: { profileId: PROFILE, version: '1' },
      occurredOn: '2026-09-23', valueOn: null, bankReference: null, description: 'SENTETIK', purpose: 'SupplierPayment' as const,
    },
    preparedBy: 'maker', preparedAtUtc: '2026-09-23T18:00:00Z',
    approvedBy: status === 'Draft' ? null : 'checker', approvedAtUtc: status === 'Draft' ? null : '2026-09-23T18:10:00Z',
    recordedBy: status === 'Recorded' ? 'checker' : null, recordedAtUtc: status === 'Recorded' ? '2026-09-23T18:20:00Z' : null,
    bankResultConfirmed: status === 'Recorded', version: status === 'Draft' ? '1' : status === 'Approved' ? '2' : '3',
  }
}

function success(resource: ManualBankPaymentView) {
  return { kind: 'body' as const, body: { outcome: 'Succeeded', resource, isReplay: false, originalCorrelationId: 'c', issues: [] } }
}

function provider(methods: Partial<FinanceReceiptPort>) {
  return methods as FinanceReceiptPort
}

describe('manual bank payment pages', () => {
  it.each([
    ['ValidationFailed', 'finance_treasury_balance_insufficient', 'Hesabın güncel bakiyesi bu işlem için yeterli değil; kayıt yapılmadı.'],
    ['Unavailable', 'finance_treasury_balance_unavailable', 'Hesabın güncel bakiyesi doğrulanamadı; kayıt yapılmadı.'],
  ])('keeps the approved payment and explains a %s treasury refusal', async (outcome, code, message) => {
    const detail = vi.fn(async () => ({ kind: 'body' as const, body: { outcome: 'Found', resource: view('Approved') } }))
    const record = vi.fn(async () => ({ kind: 'body' as const, body: {
      outcome, resource: null, isReplay: false, originalCorrelationId: 'SENTETIK',
      issues: [{ field: 'treasuryAccountId', code }],
    } }))
    render(<FinancePortProvider port={provider({ manualBankPaymentDetail: detail, recordManualBankPayment: record })}>
      <ManualBankPaymentDetailPage companyId={COMPANY} actorId="checker" paymentId={PAYMENT}
        canEdit={false} canApprove={false} canRecord onOpen={() => undefined} />
    </FinancePortProvider>)
    const button = await screen.findByRole('button', { name: 'Kesin kaydet' })
    fireEvent.click(screen.getByLabelText('Banka sonucu gerçekleşti'))
    fireEvent.click(button)
    await screen.findByText(message)
    expect(record).toHaveBeenCalledOnce()
    expect(screen.queryByRole('button', { name: 'Kesin kaydı yeniden aç' })).toBeNull()
    expect(screen.getByText(MANUAL_BANK_PAYMENT_STATUS_LABEL.Approved)).toBeDefined()
  })

  it('creates A-now draft without bank reference and opens the saved record', async () => {
    const save = vi.fn(async () => success(view('Draft')))
    const open = vi.fn()
    render(<FinancePortProvider port={provider({ saveManualBankPaymentDraft: save })}>
      <ManualBankPaymentCreatePage companyId={COMPANY} onOpen={open} entry={{
        partyId: PARTY, companyAccountId: ACCOUNT, treasuryAccountId: BANK, currencyId: CURRENCY,
        profile: { profileId: PROFILE, version: '1' },
      }} />
    </FinancePortProvider>)
    fireEvent.change(screen.getByLabelText('Tutar'), { target: { value: '1250,50' } })
    fireEvent.change(screen.getByLabelText('İşlem tarihi'), { target: { value: '2026-09-23' } })
    // SINAN-CEVAP 7545246157: without a purpose nothing is sent.
    fireEvent.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
    await screen.findByText('Ödemenin amacını seçin.')
    expect(save).not.toHaveBeenCalled()
    fireEvent.change(screen.getByLabelText('Ödemenin amacı'), { target: { value: 'CustomerAdvanceRefund' } })
    fireEvent.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))

    await screen.findByRole('heading', { name: 'Giden ödeme taslağı kaydedildi' })
    expect(save).toHaveBeenCalledWith(
      { companyId: COMPANY }, expect.any(String),
      expect.objectContaining({
        preparation: expect.objectContaining({ bankReference: null, purpose: 'CustomerAdvanceRefund' }), linkedDocument: null,
      }),
    )
    fireEvent.click(screen.getByRole('button', { name: 'Kaydı aç' }))
    expect(open).toHaveBeenCalledWith(PAYMENT)
  })

  it('lists the company record and opens it', async () => {
    const open = vi.fn()
    const create = vi.fn()
    const list = vi.fn(async () => ({ kind: 'body' as const, body: {
      outcome: 'Found', resource: { companyId: COMPANY, items: [view('Draft')], nextCursor: null },
    } }))
    renderFinance(<ManualBankPaymentListPage companyId={COMPANY} onOpen={open} onCreate={create} />, {
      port: provider({
        listManualBankPayments: list,
        listBankAccounts: async () => found({ companyId: COMPANY, items: [bankAccount(COMPANY, { id: BANK, currencyId: CURRENCY })] }),
      }),
      shell: shellFor(COMPANY),
    })
    const table = await screen.findByRole('table', { name: MANUAL_BANK_PAYMENT_LIST_TEXT.caption })
    const row = table.querySelector(`[data-payment="${PAYMENT}"]`) as HTMLElement
    expect(row.textContent).toContain('1.250,50')
    expect(row.textContent).toContain(MANUAL_BANK_PAYMENT_STATUS_LABEL.Draft)
    expect(row.textContent).not.toContain('Draft')
    expect(row.textContent).toContain(MANUAL_BANK_PAYMENT_LIST_TEXT.partyReference(PARTY))
    expect(row.textContent).toContain('2026-09-23')
    // The currency is named by its labelled reference for a caller who may not read the candidate codes.
    expect(row.textContent).toContain(`…${CURRENCY.slice(-8)}`)
    await waitFor(() => expect(row.textContent).toContain('SENTETIK Banka Hesabı'))
    expect(screen.getAllByRole('button', { name: 'Yeni' })).toHaveLength(1)
    fireEvent.click(screen.getByRole('button', { name: 'Yeni' }))
    expect(create).toHaveBeenCalledOnce()
    fireEvent.click(screen.getByRole('button', { name: 'Aç' }))
    expect(open).toHaveBeenCalledWith(PAYMENT)
  })

  it('keeps the row and says the bank name is unavailable when the bank-account read fails', async () => {
    const list = vi.fn(async () => ({ kind: 'body' as const, body: {
      outcome: 'Found', resource: { companyId: COMPANY, items: [view('Recorded')], nextCursor: null },
    } }))
    renderFinance(<ManualBankPaymentListPage companyId={COMPANY} onOpen={() => undefined} />, {
      port: provider({ listManualBankPayments: list, listBankAccounts: async () => ({ kind: 'no-reply' as const }) }),
      shell: shellFor(COMPANY),
    })
    const table = await screen.findByRole('table', { name: MANUAL_BANK_PAYMENT_LIST_TEXT.caption })
    await waitFor(() => expect(table.textContent).toContain(BANK_NAME_UNAVAILABLE))
    expect(table.textContent).toContain(MANUAL_BANK_PAYMENT_STATUS_LABEL.Recorded)
  })

  it('offers date pickers and no typed document identity or version on the new payment form', () => {
    render(<FinancePortProvider port={provider({})}>
      <ManualBankPaymentCreatePage companyId={COMPANY} onOpen={() => undefined} entry={{
        partyId: PARTY, companyAccountId: ACCOUNT, treasuryAccountId: BANK, currencyId: CURRENCY,
        profile: { profileId: PROFILE, version: '1' },
      }} />
    </FinancePortProvider>)
    expect(screen.getByLabelText('İşlem tarihi').getAttribute('type')).toBe('date')
    expect(screen.getByLabelText('Valör').getAttribute('type')).toBe('date')
    expect(screen.queryByLabelText(/Belge kimliği/)).toBeNull()
    expect(screen.queryByLabelText(/Belge sürümü/)).toBeNull()
  })

  it('does not offer create from the list without its capability callback', async () => {
    const list = vi.fn(async () => ({ kind: 'body' as const, body: {
      outcome: 'Found', resource: { companyId: COMPANY, items: [], nextCursor: null },
    } }))
    render(<FinancePortProvider port={provider({ listManualBankPayments: list })}>
      <ManualBankPaymentListPage companyId={COMPANY} onOpen={() => undefined} />
    </FinancePortProvider>)

    await screen.findByText('Kayıt yok.')
    expect(screen.queryByRole('button', { name: 'Yeni' })).toBeNull()
  })

  it('requires explicit result confirmation and keeps the terminal reopen action', async () => {
    const detail = vi.fn(async () => ({ kind: 'body' as const, body: { outcome: 'Found', resource: view('Approved') } }))
    const record = vi.fn(async () => success(view('Recorded')))
    const open = vi.fn()
    render(<FinancePortProvider port={provider({ manualBankPaymentDetail: detail, recordManualBankPayment: record })}>
      <ManualBankPaymentDetailPage companyId={COMPANY} actorId="checker" paymentId={PAYMENT}
        canEdit canApprove={false} canRecord onOpen={open} />
    </FinancePortProvider>)
    const recordButton = await screen.findByRole('button', { name: 'Kesin kaydet' })
    expect(screen.queryByRole('button', { name: 'Düzenle' })).toBeNull()
    expect((recordButton as HTMLButtonElement).disabled).toBe(true)
    fireEvent.click(screen.getByLabelText('Banka sonucu gerçekleşti'))
    fireEvent.click(recordButton)
    await screen.findByText('Giden ödeme kesin kaydedildi.')
    expect(record).toHaveBeenCalledWith({ companyId: COMPANY }, expect.any(String), {
      paymentId: PAYMENT, expectedVersion: '2', bankResultConfirmed: true,
    })
    fireEvent.click(screen.getByRole('button', { name: 'Kesin kaydı yeniden aç' }))
    expect(open).toHaveBeenCalledWith(PAYMENT)
    expect(screen.queryByRole('button', { name: 'Düzenle' })).toBeNull()
  })

  it('reopens a draft for complete replacement and clears nullable fields explicitly', async () => {
    const original = {
      ...view('Draft'),
      linkedDocument: { documentId: '88888888-8888-4888-8888-888888888888', version: '4' },
      preparation: {
        ...view('Draft').preparation,
        valueOn: '2026-09-24', bankReference: 'BANK-OLD', description: 'Eski açıklama',
      },
    }
    const updated = {
      ...original,
      version: '2',
      linkedDocument: null,
      preparation: {
        ...original.preparation,
        money: { ...original.preparation.money, amount: '1300.75' },
        occurredOn: '2026-09-25', valueOn: null, bankReference: null, description: null,
      },
    }
    const detail = vi.fn(async () => ({ kind: 'body' as const, body: { outcome: 'Found', resource: original } }))
    const save = vi.fn(async () => success(updated))
    render(<FinancePortProvider port={provider({ manualBankPaymentDetail: detail, saveManualBankPaymentDraft: save })}>
      <ManualBankPaymentDetailPage companyId={COMPANY} actorId="maker" paymentId={PAYMENT}
        canEdit canApprove={false} canRecord={false} onOpen={() => undefined} />
    </FinancePortProvider>)

    fireEvent.click(await screen.findByRole('button', { name: 'Düzenle' }))
    expect((screen.getByLabelText('Tutar') as HTMLInputElement).value).toBe('1250,50')
    fireEvent.change(screen.getByLabelText('Tutar'), { target: { value: '1300,75' } })
    fireEvent.change(screen.getByLabelText('İşlem tarihi'), { target: { value: '2026-09-25' } })
    fireEvent.change(screen.getByLabelText('Valör'), { target: { value: '' } })
    fireEvent.change(screen.getByLabelText('Banka referansı (opsiyonel)'), { target: { value: '' } })
    fireEvent.change(screen.getByLabelText('Açıklama'), { target: { value: '' } })
    // The linked document is not typed: the draft keeps the one the server read.
    expect(screen.queryByLabelText(/Belge kimliği/)).toBeNull()
    expect(screen.getByLabelText('İşlem tarihi').getAttribute('type')).toBe('date')
    fireEvent.click(screen.getByRole('button', { name: 'Değişiklikleri kaydet' }))

    await screen.findByText('Giden ödeme taslağı güncellendi.')
    expect(save).toHaveBeenCalledWith({ companyId: COMPANY }, expect.any(String), {
      paymentId: PAYMENT,
      expectedVersion: '1',
      preparation: {
        partyId: PARTY,
        companyAccountId: ACCOUNT,
        treasuryAccountId: BANK,
        money: { amount: '1300.75', currencyId: CURRENCY },
        profile: { profileId: PROFILE, version: '1' },
        occurredOn: '2026-09-25',
        valueOn: null,
        bankReference: null,
        description: null,
        purpose: 'SupplierPayment',
      },
      linkedDocument: { documentId: '88888888-8888-4888-8888-888888888888', expectedVersion: '4' },
    })
    expect(screen.queryByRole('button', { name: 'Değişiklikleri kaydet' })).toBeNull()
    expect(screen.getByText('1300.75')).toBeTruthy()
  })

  it('freezes and retries an unknown edit with the same body and key, then resets after terminal success', async () => {
    const original = view('Draft')
    const updated = {
      ...original,
      version: '2',
      preparation: { ...original.preparation, money: { ...original.preparation.money, amount: '1300' } },
    }
    const updatedAgain = {
      ...updated,
      version: '3',
      preparation: { ...updated.preparation, money: { ...updated.preparation.money, amount: '1400' } },
    }
    const detail = vi.fn(async () => ({ kind: 'body' as const, body: { outcome: 'Found', resource: original } }))
    const save = vi.fn()
      .mockResolvedValueOnce({ kind: 'no-reply' as const })
      .mockResolvedValueOnce(success(updated))
      .mockResolvedValueOnce(success(updatedAgain))
    render(<FinancePortProvider port={provider({ manualBankPaymentDetail: detail, saveManualBankPaymentDraft: save })}>
      <ManualBankPaymentDetailPage companyId={COMPANY} actorId="maker" paymentId={PAYMENT}
        canEdit canApprove={false} canRecord={false} onOpen={() => undefined} />
    </FinancePortProvider>)

    fireEvent.click(await screen.findByRole('button', { name: 'Düzenle' }))
    fireEvent.change(screen.getByLabelText('Tutar'), { target: { value: '1300' } })
    fireEvent.click(screen.getByRole('button', { name: 'Değişiklikleri kaydet' }))
    await screen.findByText('Sonuç bilinmiyor. Alanları değiştirmeyin, sayfayı yenilemeyin; aynı işlemi yeniden deneyin. Böylece işlem iki kez kaydedilmez.')
    expect((screen.getByLabelText('Tutar') as HTMLInputElement).disabled).toBe(true)
    const [firstScope, firstKey, firstBody] = save.mock.calls[0]

    fireEvent.click(screen.getByRole('button', { name: 'Aynı isteği tekrar dene' }))
    await screen.findByText('Giden ödeme taslağı güncellendi.')
    expect(save.mock.calls[1][0]).toEqual(firstScope)
    expect(save.mock.calls[1][1]).toBe(firstKey)
    expect(save.mock.calls[1][2]).toBe(firstBody)

    fireEvent.click(screen.getByRole('button', { name: 'Düzenle' }))
    fireEvent.change(screen.getByLabelText('Tutar'), { target: { value: '1400' } })
    fireEvent.click(screen.getByRole('button', { name: 'Değişiklikleri kaydet' }))
    await waitFor(() => expect(save).toHaveBeenCalledTimes(3))
    expect(save.mock.calls[2][1]).not.toBe(firstKey)
    expect(save.mock.calls[2][2]).not.toBe(firstBody)
    expect(save.mock.calls[2][2]).toMatchObject({ paymentId: PAYMENT, expectedVersion: '2' })
  })

  it('shows approval only to a non-maker and carries the current version', async () => {
    const detail = vi.fn(async () => ({ kind: 'body' as const, body: { outcome: 'Found', resource: view('Draft') } }))
    const approve = vi.fn(async () => success(view('Approved')))
    render(<FinancePortProvider port={provider({ manualBankPaymentDetail: detail, approveManualBankPayment: approve })}>
      <ManualBankPaymentDetailPage companyId={COMPANY} actorId="checker" paymentId={PAYMENT}
        canEdit={false} canApprove canRecord onOpen={() => undefined} />
    </FinancePortProvider>)
    fireEvent.click(await screen.findByRole('button', { name: 'Onayla' }))
    await waitFor(() => expect(approve).toHaveBeenCalledWith(
      { companyId: COMPANY }, expect.any(String), { paymentId: PAYMENT, expectedVersion: '1' },
    ))
    await screen.findByRole('button', { name: 'Kesin kaydet' })
  })

  it('explains a passive refund held for the shipped prepayment use (503) and keeps the draft', async () => {
    const refund = { ...view('Draft'), preparation: { ...view('Draft').preparation, purpose: 'CustomerAdvanceRefund' as const } }
    const detail = vi.fn(async () => ({ kind: 'body' as const, body: { outcome: 'Found', resource: refund } }))
    const approve = vi.fn(async () => ({ kind: 'body' as const, body: {
      outcome: 'Unavailable', resource: null, isReplay: false, originalCorrelationId: 'SENTETIK',
      issues: [{ field: 'money.amount', code: 'finance_customer_refund_cash_use_unavailable' }],
    } }))
    render(<FinancePortProvider port={provider({ manualBankPaymentDetail: detail, approveManualBankPayment: approve })}>
      <ManualBankPaymentDetailPage companyId={COMPANY} actorId="checker" paymentId={PAYMENT}
        canEdit={false} canApprove canRecord onOpen={() => undefined} />
    </FinancePortProvider>)
    fireEvent.click(await screen.findByRole('button', { name: 'Onayla' }))
    await screen.findByText(CASH_USE_REFUSAL)
    expect(approve).toHaveBeenCalledOnce()
    expect(screen.getByText(MANUAL_BANK_PAYMENT_STATUS_LABEL.Draft)).toBeDefined()
    expect(screen.queryByRole('button', { name: 'Kesin kaydet' })).toBeNull()
  })

  describe('over the HTTP port (stubbed fetch)', () => {
    afterEach(() => {
      vi.unstubAllGlobals()
    })

    function refundDetail() {
      const refund = { ...view('Draft'), preparation: { ...view('Draft').preparation, purpose: 'CustomerAdvanceRefund' as const } }
      return vi.fn(async () => ({ kind: 'body' as const, body: { outcome: 'Found', resource: refund } }))
    }

    function stub503(problem: Record<string, unknown>) {
      const fetchMock = vi.fn(async (_url: string, _init?: RequestInit) => new Response(JSON.stringify(problem),
        { status: 503, headers: { 'Content-Type': 'application/problem+json' } }))
      vi.stubGlobal('fetch', fetchMock)
      return fetchMock
    }

    // Only the commands (POST) are counted: the refund detail also reads its reserved refunds through fetch (GET).
    function posts(fetchMock: ReturnType<typeof stub503>) {
      return fetchMock.mock.calls.filter((call) => call[1]?.method === 'POST')
    }

    function sentKey(fetchMock: ReturnType<typeof stub503>, call: number): string {
      return (posts(fetchMock)[call][1]?.headers as Record<string, string>)['Idempotency-Key']
    }

    it('reads the coded cash-use 503 as a definite refusal and sends the next approval with a new key', async () => {
      const fetchMock = stub503({
        type: 'https://www.rfc-editor.org/rfc/rfc9110#section-15.6.4', title: 'SENTETIK', status: 503,
        code: 'finance_customer_refund_cash_use_unavailable', field: 'money.amount', correlationId: 'SENTETIK-correlation',
      })
      const http = createHttpFinancePort()
      render(<FinancePortProvider port={provider({ manualBankPaymentDetail: refundDetail(),
        approveManualBankPayment: http.approveManualBankPayment })}>
        <ManualBankPaymentDetailPage companyId={COMPANY} actorId="checker" paymentId={PAYMENT}
          canEdit={false} canApprove canRecord onOpen={() => undefined} />
      </FinancePortProvider>)
      fireEvent.click(await screen.findByRole('button', { name: 'Onayla' }))
      await screen.findByText(CASH_USE_REFUSAL)
      expect(screen.queryByText(MANUAL_BANK_PAYMENT_SETTLEMENT_TEXT.unknown)).toBeNull()
      expect(screen.queryByRole('button', { name: MANUAL_BANK_PAYMENT_SETTLEMENT_TEXT.retry })).toBeNull()

      // The refused attempt's key is dropped: sending again is a new attempt.
      fireEvent.click(screen.getByRole('button', { name: 'Onayla' }))
      await waitFor(() => expect(posts(fetchMock)).toHaveLength(2))
      expect(sentKey(fetchMock, 1)).not.toBe(sentKey(fetchMock, 0))
    })

    it.each([
      ['code-less', { type: 'https://www.rfc-editor.org/rfc/rfc9110#section-15.6.4', title: 'SENTETIK', status: 503,
        code: 'service_unavailable', correlationId: 'SENTETIK-correlation' }],
      ['unknown-code', { status: 503, code: 'SENTETIK_unknown_code', field: 'money.amount' }],
      ['cash-use code with an unknown key', { status: 503, code: 'finance_customer_refund_cash_use_unavailable',
        field: 'money.amount', issues: [] }],
    ])('keeps a %s 503 an unknown outcome and retries it with the same key', async (_label, problem) => {
      const fetchMock = stub503(problem)
      const http = createHttpFinancePort()
      render(<FinancePortProvider port={provider({ manualBankPaymentDetail: refundDetail(),
        approveManualBankPayment: http.approveManualBankPayment })}>
        <ManualBankPaymentDetailPage companyId={COMPANY} actorId="checker" paymentId={PAYMENT}
          canEdit={false} canApprove canRecord onOpen={() => undefined} />
      </FinancePortProvider>)
      fireEvent.click(await screen.findByRole('button', { name: 'Onayla' }))
      await screen.findByText(MANUAL_BANK_PAYMENT_SETTLEMENT_TEXT.unknown)
      expect(screen.queryByText(CASH_USE_REFUSAL)).toBeNull()

      fireEvent.click(screen.getByRole('button', { name: MANUAL_BANK_PAYMENT_SETTLEMENT_TEXT.retry }))
      await waitFor(() => expect(posts(fetchMock)).toHaveLength(2))
      expect(sentKey(fetchMock, 1)).toBe(sentKey(fetchMock, 0))
    })

    it('drops the create key after the coded cash-use 503 and keeps it after a code-less 503', async () => {
      const fetchMock = stub503({ status: 503, code: 'finance_customer_refund_cash_use_unavailable', field: 'money.amount' })
      const http = createHttpFinancePort()
      render(<FinancePortProvider port={provider({ saveManualBankPaymentDraft: http.saveManualBankPaymentDraft })}>
        <ManualBankPaymentCreatePage companyId={COMPANY} entry={CREATE_ENTRY} onOpen={() => undefined} />
      </FinancePortProvider>)
      fireEvent.change(screen.getByLabelText('Tutar'), { target: { value: '500' } })
      fireEvent.change(screen.getByLabelText('İşlem tarihi'), { target: { value: '2026-09-23' } })
      fireEvent.change(screen.getByLabelText(MANUAL_BANK_PAYMENT_PURPOSE_TEXT.label),
        { target: { value: 'CustomerAdvanceRefund' } })
      fireEvent.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
      await screen.findByText(CASH_USE_REFUSAL)

      fetchMock.mockImplementation(async () => new Response(JSON.stringify({ status: 503, code: 'service_unavailable' }),
        { status: 503 }))
      fireEvent.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
      await waitFor(() => expect(posts(fetchMock)).toHaveLength(2))
      await waitFor(() => expect(screen.queryByText(CASH_USE_REFUSAL)).toBeNull())
      expect(sentKey(fetchMock, 1)).not.toBe(sentKey(fetchMock, 0))
      fireEvent.click(screen.getByRole('button', { name: 'Taslağı kaydet' }))
      await waitFor(() => expect(posts(fetchMock)).toHaveLength(3))
      expect(sentKey(fetchMock, 2)).toBe(sentKey(fetchMock, 1))
    })
  })

  it('hides approval and record controls without their capabilities', async () => {
    const draftDetail = vi.fn(async () => ({ kind: 'body' as const, body: { outcome: 'Found', resource: view('Draft') } }))
    const draft = render(<FinancePortProvider port={provider({ manualBankPaymentDetail: draftDetail })}>
      <ManualBankPaymentDetailPage companyId={COMPANY} actorId="checker" paymentId={PAYMENT}
        canEdit={false} canApprove={false} canRecord={false} onOpen={() => undefined} />
    </FinancePortProvider>)
    await screen.findByText('1250.50')
    expect(screen.queryByRole('button', { name: 'Onayla' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Düzenle' })).toBeNull()
    draft.unmount()

    const approvedDetail = vi.fn(async () => ({ kind: 'body' as const, body: { outcome: 'Found', resource: view('Approved') } }))
    render(<FinancePortProvider port={provider({ manualBankPaymentDetail: approvedDetail })}>
      <ManualBankPaymentDetailPage companyId={COMPANY} actorId="checker" paymentId={PAYMENT}
        canEdit canApprove={false} canRecord={false} onOpen={() => undefined} />
    </FinancePortProvider>)
    await screen.findByText(MANUAL_BANK_PAYMENT_STATUS_LABEL.Approved)
    expect(screen.queryByLabelText('Banka sonucu gerçekleşti')).toBeNull()
    expect(screen.queryByRole('button', { name: 'Kesin kaydet' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Düzenle' })).toBeNull()
  })
})
