import { fireEvent, render, screen, waitFor } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { FinancePortProvider } from './financePort'

// SINAN-CEVAP R21: the list reads cash account names from the cash account master read (mocked here; SENTETIK).
const cashAccounts = vi.hoisted(() => vi.fn())
vi.mock('./cashAccountHttp', () => ({ fetchCashAccountMaster: cashAccounts }))
import type { ManualBankPaymentView } from './manualBankPaymentContract'
import type { FinanceReceiptPort } from './port'
import { bankAccount, found, renderFinance, shellFor } from './testHarness'
import { MANUAL_BANK_PAYMENT_LIST_TEXT, MANUAL_BANK_PAYMENT_STATUS_LABEL, MANUAL_BANK_PAYMENT_SUBMISSION_TEXT,
  MANUAL_PAYMENT_RESULT_CONFIRMATION } from './manualBankPaymentText'
import { BANK_NAME_UNAVAILABLE, MANUAL_BANK_PAYMENT_SETTLEMENT_TEXT } from './financeText'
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

function view(status: 'Draft' | 'Submitted' | 'Approved' | 'Recorded', submittedBy = 'maker') {
  return {
    id: PAYMENT, companyId: COMPANY, status,
    linkedDocument: null,
    preparation: {
      partyId: PARTY, companyAccountId: ACCOUNT, treasuryAccountId: BANK,
      money: { amount: '1250.50', currencyId: CURRENCY }, profile: { profileId: PROFILE, version: '1' },
      occurredOn: '2026-09-23', valueOn: null, bankReference: null, description: 'SENTETIK', purpose: 'SupplierPayment' as const,
    },
    preparedBy: 'maker', preparedAtUtc: '2026-09-23T18:00:00Z',
    approvedBy: status === 'Draft' || status === 'Submitted' ? null : 'checker',
    approvedAtUtc: status === 'Draft' || status === 'Submitted' ? null : '2026-09-23T18:10:00Z',
    recordedBy: status === 'Recorded' ? 'checker' : null, recordedAtUtc: status === 'Recorded' ? '2026-09-23T18:20:00Z' : null,
    // A sent draft keeps the synthetic version 1 so the approve request below carries it.
    bankResultConfirmed: status === 'Recorded',
    version: status === 'Draft' || status === 'Submitted' ? '1' : status === 'Approved' ? '2' : '3',
    ...(status === 'Draft' ? {} : { submittedBy, submittedAtUtc: '2026-09-23T18:05:00Z' }),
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
    const detail = vi.fn(async () => ({ kind: 'body' as const, body: { outcome: 'Found', resource: view('Submitted') } }))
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

describe('manual bank payment submission (Kontrol ettim ve onaya gönder)', () => {
  it('sends a draft for approval at its version and shows it as sent; no approval on a draft', async () => {
    const detail = vi.fn(async () => ({ kind: 'body' as const, body: { outcome: 'Found', resource: view('Draft') } }))
    const submit = vi.fn(async () => success(view('Submitted', 'maker') as ManualBankPaymentView))
    render(<FinancePortProvider port={provider({ manualBankPaymentDetail: detail, submitManualBankPayment: submit })}>
      <ManualBankPaymentDetailPage companyId={COMPANY} actorId="maker" paymentId={PAYMENT}
        canEdit canApprove canRecord={false} onOpen={() => undefined} />
    </FinancePortProvider>)
    await screen.findByText(MANUAL_BANK_PAYMENT_STATUS_LABEL.Draft)
    expect(screen.queryByRole('button', { name: 'Onayla' })).toBeNull()
    fireEvent.click(screen.getByRole('button', { name: MANUAL_BANK_PAYMENT_SUBMISSION_TEXT.action }))
    await waitFor(() => expect(submit).toHaveBeenCalledWith(
      { companyId: COMPANY }, expect.any(String), { paymentId: PAYMENT, expectedVersion: '1' },
    ))
    await screen.findByText(MANUAL_BANK_PAYMENT_SUBMISSION_TEXT.done)
    expect(screen.getByText(MANUAL_BANK_PAYMENT_STATUS_LABEL.Submitted)).toBeTruthy()
    expect(screen.queryByRole('button', { name: MANUAL_BANK_PAYMENT_SUBMISSION_TEXT.action })).toBeNull()
    // The preparer who sent it does not see an approve button.
    expect(screen.queryByRole('button', { name: 'Onayla' })).toBeNull()
  })

  it('keeps the submission key on an unknown outcome and retries the same body', async () => {
    const detail = vi.fn(async () => ({ kind: 'body' as const, body: { outcome: 'Found', resource: view('Draft') } }))
    const submit = vi.fn().mockResolvedValueOnce({ kind: 'no-reply' })
      .mockResolvedValueOnce(success(view('Submitted', 'maker') as ManualBankPaymentView))
    render(<FinancePortProvider port={provider({ manualBankPaymentDetail: detail, submitManualBankPayment: submit })}>
      <ManualBankPaymentDetailPage companyId={COMPANY} actorId="maker" paymentId={PAYMENT}
        canEdit canApprove={false} canRecord={false} onOpen={() => undefined} />
    </FinancePortProvider>)
    fireEvent.click(await screen.findByRole('button', { name: MANUAL_BANK_PAYMENT_SUBMISSION_TEXT.action }))
    fireEvent.click(await screen.findByRole('button', { name: MANUAL_BANK_PAYMENT_SETTLEMENT_TEXT.retry }))
    await screen.findByText(MANUAL_BANK_PAYMENT_SUBMISSION_TEXT.done)
    expect(submit.mock.calls[1][1]).toBe(submit.mock.calls[0][1])
    expect(submit.mock.calls[1][2]).toBe(submit.mock.calls[0][2])
  })

  it('hides approval from the user who sent the draft and shows it to another checker', async () => {
    const detail = vi.fn(async () => ({ kind: 'body' as const, body: { outcome: 'Found', resource: view('Submitted', 'sender') } }))
    const sender = render(<FinancePortProvider port={provider({ manualBankPaymentDetail: detail })}>
      <ManualBankPaymentDetailPage companyId={COMPANY} actorId="sender" paymentId={PAYMENT}
        canEdit={false} canApprove canRecord={false} onOpen={() => undefined} />
    </FinancePortProvider>)
    await screen.findByText(MANUAL_BANK_PAYMENT_STATUS_LABEL.Submitted)
    expect(screen.getByText('sender')).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Onayla' })).toBeNull()
    sender.unmount()
    render(<FinancePortProvider port={provider({ manualBankPaymentDetail: detail })}>
      <ManualBankPaymentDetailPage companyId={COMPANY} actorId="checker" paymentId={PAYMENT}
        canEdit={false} canApprove canRecord={false} onOpen={() => undefined} />
    </FinancePortProvider>)
    await screen.findByRole('button', { name: 'Onayla' })
  })

  it('warns that editing a sent draft takes it back to draft', async () => {
    const detail = vi.fn(async () => ({ kind: 'body' as const, body: { outcome: 'Found', resource: view('Submitted') } }))
    render(<FinancePortProvider port={provider({ manualBankPaymentDetail: detail })}>
      <ManualBankPaymentDetailPage companyId={COMPANY} actorId="maker" paymentId={PAYMENT}
        canEdit canApprove={false} canRecord={false} onOpen={() => undefined} />
    </FinancePortProvider>)
    fireEvent.click(await screen.findByRole('button', { name: 'Düzenle' }))
    expect(screen.getByText(MANUAL_BANK_PAYMENT_SUBMISSION_TEXT.editReturnsToDraft)).toBeTruthy()
  })

  it('offers sending only to the preparer, not to another holder of the draft permission (R18 decision 13)', async () => {
    const detail = vi.fn(async () => ({ kind: 'body' as const, body: { outcome: 'Found', resource: view('Draft') } }))
    const submit = vi.fn()
    render(<FinancePortProvider port={provider({ manualBankPaymentDetail: detail, submitManualBankPayment: submit })}>
      <ManualBankPaymentDetailPage companyId={COMPANY} actorId="editor" paymentId={PAYMENT}
        canEdit canApprove canRecord={false} onOpen={() => undefined} />
    </FinancePortProvider>)
    await screen.findByText(MANUAL_BANK_PAYMENT_STATUS_LABEL.Draft)
    expect(screen.getByRole('button', { name: 'Düzenle' })).toBeTruthy()
    expect(screen.queryByRole('button', { name: MANUAL_BANK_PAYMENT_SUBMISSION_TEXT.action })).toBeNull()
    expect(submit).not.toHaveBeenCalled()
  })

  it('shows the server refusal when the sender is not the preparer', async () => {
    const detail = vi.fn(async () => ({ kind: 'body' as const, body: { outcome: 'Found', resource: view('Draft') } }))
    const submit = vi.fn(async () => ({ kind: 'body' as const, body: {
      outcome: 'ValidationFailed', resource: null, isReplay: false, originalCorrelationId: 'SENTETIK',
      issues: [{ field: 'paymentId', code: 'payment_submitter_not_preparer' }],
    } }))
    render(<FinancePortProvider port={provider({ manualBankPaymentDetail: detail, submitManualBankPayment: submit })}>
      <ManualBankPaymentDetailPage companyId={COMPANY} actorId="maker" paymentId={PAYMENT}
        canEdit canApprove={false} canRecord={false} onOpen={() => undefined} />
    </FinancePortProvider>)
    fireEvent.click(await screen.findByRole('button', { name: MANUAL_BANK_PAYMENT_SUBMISSION_TEXT.action }))
    await screen.findByText(MANUAL_BANK_PAYMENT_SUBMISSION_TEXT.notPreparer)
    expect(screen.getByText(MANUAL_BANK_PAYMENT_STATUS_LABEL.Draft)).toBeTruthy()
  })
})

describe('record confirmation by book (R17 decision 11)', () => {
  function approvedOf(kind: 'Bank' | 'Cash') {
    const base = view('Approved')
    return kind === 'Cash' ? { ...base, preparation: { ...base.preparation, treasuryKind: 'Cash' as const } } : base
  }

  it.each([['Bank', MANUAL_PAYMENT_RESULT_CONFIRMATION.Bank], ['Cash', MANUAL_PAYMENT_RESULT_CONFIRMATION.Cash]] as const)(
    'asks %s for its own unchecked confirmation before the record', async (kind, label) => {
      const detail = vi.fn(async () => ({ kind: 'body' as const, body: { outcome: 'Found', resource: approvedOf(kind) } }))
      render(<FinancePortProvider port={provider({ manualBankPaymentDetail: detail })}>
        <ManualBankPaymentDetailPage companyId={COMPANY} actorId="checker" paymentId={PAYMENT}
          canEdit={false} canApprove={false} canRecord onOpen={() => undefined} />
      </FinancePortProvider>)
      const box = await screen.findByLabelText(label) as HTMLInputElement
      expect(box.checked).toBe(false)
      expect(screen.getByRole('button', { name: 'Kesin kaydet' })).toHaveProperty('disabled', true)
      const other = kind === 'Cash' ? MANUAL_PAYMENT_RESULT_CONFIRMATION.Bank : MANUAL_PAYMENT_RESULT_CONFIRMATION.Cash
      expect(screen.queryByLabelText(other)).toBeNull()
    })
})

describe('payment list continuation and narrowing (R21, AG-058-54)', () => {
  const id = (n: number) => `${String(n).padStart(8, '0')}-0000-4000-8000-000000000000`
  const row = (n: number, kind: 'Bank' | 'Cash' = 'Bank') => {
    const base = { ...view('Draft'), id: id(n) }
    return kind === 'Cash' ? { ...base, preparation: { ...base.preparation, treasuryKind: 'Cash' as const } } : base
  }
  const page = (items: unknown[], nextCursor: string | null) => ({ kind: 'body' as const, body: {
    outcome: 'Found', resource: { companyId: COMPANY, items, nextCursor },
  } })
  const banks = async () => found({ companyId: COMPANY, items: [bankAccount(COMPANY, { id: BANK, currencyId: CURRENCY })] })

  it('loads the next page with the server cursor, keeps every row once and hides the button at the end', async () => {
    const first = Array.from({ length: 50 }, (_, index) => row(index + 1))
    const list = vi.fn()
      .mockResolvedValueOnce(page(first, 'SENTETIK-cursor-1'))
      .mockResolvedValueOnce(page([row(50), row(51)], null))
    renderFinance(<ManualBankPaymentListPage companyId={COMPANY} onOpen={() => undefined} />, {
      port: provider({ listManualBankPayments: list, listBankAccounts: banks }), shell: shellFor(COMPANY),
    })
    const table = await screen.findByRole('table', { name: MANUAL_BANK_PAYMENT_LIST_TEXT.caption })
    expect(table.querySelectorAll('tbody tr')).toHaveLength(50)
    // SINAN-CEVAP S21: the page names both books.
    expect(screen.getByRole('heading', { level: 1, name: 'Giden banka ve kasa ödemeleri' })).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: MANUAL_BANK_PAYMENT_LIST_TEXT.more }))
    await waitFor(() => expect(table.querySelectorAll('tbody tr')).toHaveLength(51))
    expect(list.mock.calls[1][1]).toEqual({ cursor: 'SENTETIK-cursor-1', mine: false, status: null })
    expect(table.querySelector(`[data-payment="${id(51)}"]`)).not.toBeNull()
    expect(screen.queryByRole('button', { name: MANUAL_BANK_PAYMENT_LIST_TEXT.more })).toBeNull()
  })

  it('keeps the loaded rows and offers the same page again when the next page fails', async () => {
    const list = vi.fn()
      .mockResolvedValueOnce(page([row(1)], 'SENTETIK-cursor-1'))
      .mockResolvedValueOnce({ kind: 'no-reply' as const })
      .mockResolvedValueOnce(page([row(2)], null))
    renderFinance(<ManualBankPaymentListPage companyId={COMPANY} onOpen={() => undefined} />, {
      port: provider({ listManualBankPayments: list, listBankAccounts: banks }), shell: shellFor(COMPANY),
    })
    fireEvent.click(await screen.findByRole('button', { name: MANUAL_BANK_PAYMENT_LIST_TEXT.more }))
    await screen.findByText(MANUAL_BANK_PAYMENT_LIST_TEXT.moreFailed)
    fireEvent.click(screen.getByRole('button', { name: MANUAL_BANK_PAYMENT_LIST_TEXT.more }))
    const table = screen.getByRole('table', { name: MANUAL_BANK_PAYMENT_LIST_TEXT.caption })
    await waitFor(() => expect(table.querySelectorAll('tbody tr')).toHaveLength(2))
    expect(list.mock.calls[2][1]).toEqual(list.mock.calls[1][1])
  })

  it('narrows on the server to my prepared payments and one status, and says when nothing matches', async () => {
    const list = vi.fn()
      .mockResolvedValueOnce(page([row(1)], null))
      .mockResolvedValueOnce(page([row(1)], null))
      .mockResolvedValueOnce(page([], null))
    renderFinance(<ManualBankPaymentListPage companyId={COMPANY} onOpen={() => undefined} />, {
      port: provider({ listManualBankPayments: list, listBankAccounts: banks }), shell: shellFor(COMPANY),
    })
    await screen.findByRole('table', { name: MANUAL_BANK_PAYMENT_LIST_TEXT.caption })
    fireEvent.click(screen.getByLabelText(MANUAL_BANK_PAYMENT_LIST_TEXT.filter.mine))
    await waitFor(() => expect(list).toHaveBeenCalledTimes(2))
    expect(list.mock.calls[1][1]).toEqual({ cursor: null, mine: true, status: null })
    fireEvent.change(screen.getByLabelText(MANUAL_BANK_PAYMENT_LIST_TEXT.filter.status), { target: { value: 'Draft' } })
    await screen.findByText(MANUAL_BANK_PAYMENT_LIST_TEXT.emptyFiltered)
    expect(list.mock.calls[2][1]).toEqual({ cursor: null, mine: true, status: 'Draft' })
  })

  it('names a cash row by its cash account, not by the bank list', async () => {
    const list = vi.fn(async () => page([row(1, 'Cash')], null))
    cashAccounts.mockResolvedValue({ type: 'ok-single', data: { companyId: COMPANY, items: [{
      account: { id: BANK, companyId: COMPANY, currencyId: CURRENCY, displayName: 'SENTETIK Ana Kasa', status: 'Active',
        isActive: true, rejectionReason: null, pendingChange: null, version: '2' },
      isOwnProposal: false, isOwnPendingChange: false,
    }] } })
    renderFinance(<ManualBankPaymentListPage companyId={COMPANY} onOpen={() => undefined} />, {
      port: provider({ listManualBankPayments: list, listBankAccounts: banks }), shell: shellFor(COMPANY),
    })
    const table = await screen.findByRole('table', { name: MANUAL_BANK_PAYMENT_LIST_TEXT.caption })
    await waitFor(() => expect(table.textContent).toContain(`${MANUAL_BANK_PAYMENT_LIST_TEXT.cashAccountPrefix}SENTETIK Ana Kasa`))
    expect(table.textContent).not.toContain('SENTETIK Banka Hesabı')
  })

  it('drops a continuation that is still loading when the filter changes and frees the button for the new filter', async () => {
    let release: (value: unknown) => void = () => undefined
    const pending = new Promise((resolve) => { release = resolve })
    const list = vi.fn()
      .mockResolvedValueOnce(page([row(1)], 'SENTETIK-cursor-1'))
      .mockImplementationOnce(() => pending)
      .mockResolvedValueOnce(page([row(3)], 'SENTETIK-cursor-mine'))
      .mockResolvedValueOnce(page([row(4)], null))
    renderFinance(<ManualBankPaymentListPage companyId={COMPANY} onOpen={() => undefined} />, {
      port: provider({ listManualBankPayments: list, listBankAccounts: banks }), shell: shellFor(COMPANY),
    })
    fireEvent.click(await screen.findByRole('button', { name: MANUAL_BANK_PAYMENT_LIST_TEXT.more }))
    await screen.findByRole('button', { name: MANUAL_BANK_PAYMENT_LIST_TEXT.moreBusy })
    fireEvent.click(screen.getByLabelText(MANUAL_BANK_PAYMENT_LIST_TEXT.filter.mine))
    const more = await screen.findByRole('button', { name: MANUAL_BANK_PAYMENT_LIST_TEXT.more })
    expect(more).toHaveProperty('disabled', false)
    release(page([row(2)], null))
    fireEvent.click(more)
    const table = screen.getByRole('table', { name: MANUAL_BANK_PAYMENT_LIST_TEXT.caption })
    await waitFor(() => expect(table.querySelector(`[data-payment="${id(4)}"]`)).not.toBeNull())
    expect(table.querySelector(`[data-payment="${id(2)}"]`)).toBeNull()
    expect(list.mock.calls[3][1]).toEqual({ cursor: 'SENTETIK-cursor-mine', mine: true, status: null })
  })
})
