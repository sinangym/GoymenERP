import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router'
import { SourceVouchersPage } from './SourceVouchersPage'
import { decodeExpenseVatClaim } from './expenseVatApi'
import { originalVoucherLabel } from './sourceVoucherText'

const company = 'b0438000-0000-4000-8000-000000000001'; const actor = 'b0438000-0000-4000-8000-000000000002'
const state = vi.hoisted(() => ({ draft: true }))
vi.mock('../shell/shellContext', () => ({ useShellState: () => ({ routeEntryGeneration: 1,
  activeContext: { companyId: 'b0438000-0000-4000-8000-000000000001', userId: 'b0438000-0000-4000-8000-000000000002', scopeMode: 'single' } }) }))
vi.mock('../shell/shellState', () => ({ contextKey: () => 'SENTETIK', contextKeyString: (key: string) => key, hasCapability: () => state.draft }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => 'SENTETIK', report: vi.fn() }) }))
const id = (tail: string) => `b0438000-0000-4000-8000-0000000000${tail}`
const line = (patch: Record<string, unknown> = {}) => ({ lineNo: 1, expenseItemId: id('f1'), spentOn: '2026-12-21', amount: '3000', hasDepartment: true,
  receiptDocumentId: null, vatRates: [{ code: '10', name: 'KDV %10', fullVat: '272.73' }, { code: '20', name: 'KDV %20', fullVat: '500' }], ...patch })
const claim = (document: string, patch: Record<string, unknown> = {}) => ({ companyId: company, sourceDocumentId: document, documentKind: 'expense-claim-offset',
  documentDate: '2026-12-23', amount: '4200', vatWarningTolerance: '0.01', lines: [line(), line({ lineNo: 2, expenseItemId: id('f2'), amount: '1200' })], ...patch })
const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
const drafted = (document: string) => json({ sourceDocumentId: document, outcome: 'drafted', reasonCode: 'admitted', voucherDraftId: id('dd') })
function open(document: string, posts: (Response | Error)[], view: unknown = claim(document), items: unknown[] = []) {
  const sent: { readonly url: string; readonly key: string; readonly body: unknown }[] = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    if (init?.method === 'POST') { sent.push({ url, key: (init.headers as Record<string, string>)['Idempotency-Key'], body: JSON.parse(init.body as string) })
      const next = posts.shift()!; if (next instanceof Error) throw next; return next }
    if (url.endsWith('/expense-vat')) return json(view)
    if (url.endsWith('/source-vouchers')) return json({ companyId: company, items, waiting: [{ sourceDocumentId: document, documentKind: 'expense-claim-offset', invoiceId: id('aa'),
      finalizedVersion: 1, reasonCode: 'expense_vat_pending', attemptCount: 1, firstAttemptedAtUtc: '2026-12-23T09:00:00Z', lastAttemptedAtUtc: '2026-12-23T09:00:00Z' }] })
    return json({}, 403) }))
  render(<MemoryRouter><QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><SourceVouchersPage mode="approve" /></QueryClientProvider></MemoryRouter>)
  return sent
}
const split = async () => { fireEvent.click(await screen.findByRole('button', { name: /^KDV ayır/ })); await screen.findByRole('button', { name: 'Fişi hazırla' }) }
const rate = (at: number, value: string) => fireEvent.change(screen.getAllByLabelText('KDV oranı')[at], { target: { value } })
const amount = (at: number, value: string) => fireEvent.change(screen.getAllByLabelText('KDV tutarı')[at], { target: { value } })
const submit = () => fireEvent.click(screen.getByRole('button', { name: 'Fişi hazırla' }))
afterEach(() => { cleanup(); vi.unstubAllGlobals(); state.draft = true })

describe('separating the VAT of an expense claim', () => {
  it('sends every line, shows what stays expense and says that another person approves', async () => {
    const sent = open(id('01'), [drafted(id('01'))]); await split()
    expect(screen.queryByRole('button', { name: /Yeniden dene/ })).toBeNull()
    rate(0, '=20'); amount(0, '500,00'); rate(1, 'none')
    expect(screen.getByText('Gidere yazılacak: 2.500,00 TL')).toBeTruthy(); expect(screen.getByText('Gidere yazılacak: 1.200 TL')).toBeTruthy()
    submit(); expect(await screen.findByText(/başka bir muhasebe yetkilisinin onayını bekliyor/)).toBeTruthy()
    expect(sent.map(post => post.body)).toEqual([{ lines: [{ lineNo: 1, vat: [{ vatRateCode: '20', amount: '500.00' }] }, { lineNo: 2, vat: [] }] }])
    expect(sent[0].url).toContain(`/source-vouchers/waiting/${id('01')}/expense-vat`); expect(sent[0].key).toBeTruthy()
  })
  it.each([['500', false], ['500,01', false], ['499,99', false], ['500,02', true], ['50', true]])('warns about an unusual VAT of %s but still sends it: %s', async (typed, warned) => {
    const sent = open(id('13'), [drafted(id('13'))], claim(id('13'), { amount: '3000', lines: [line()] })); await split(); rate(0, '=20'); amount(0, typed)
    expect(screen.queryByText(/KDV 500 TL olur/) !== null).toBe(warned); submit(); await waitFor(() => expect(sent).toHaveLength(1))
  })
  it('takes the warning limit from the server', async () => {
    open(id('15'), [], claim(id('15'), { amount: '3000', vatWarningTolerance: '1', lines: [line()] })); await split(); rate(0, '=20'); amount(0, '501')
    expect(screen.queryByText(/KDV 500 TL olur/)).toBeNull(); amount(0, '501,01'); expect(screen.getByText(/KDV 500 TL olur/)).toBeTruthy()
  })
  it('separates with a new key after the voucher of an unanswered request was sent back', async () => {
    const sent = open(id('16'), [new Error('SENTETIK'), json({}, 409), drafted(id('16'))]); await split(); rate(0, 'none'); rate(1, 'none'); submit()
    fireEvent.click(await screen.findByRole('button', { name: 'Aynı isteği yeniden gönder' })); expect(await screen.findByText(/fiş geri gönderildi/)).toBeTruthy()
    submit(); await screen.findByText(/Masraf fişi hazırlandı/); expect(sent).toHaveLength(3); expect(sent[1].key).toBe(sent[0].key); expect(sent[2].key).not.toBe(sent[0].key)
  })
  it('keeps the document waiting while the rate list of a receipt day is missing', async () => {
    const sent = open(id('14'), [], claim(id('14'), { lines: [line(), line({ lineNo: 2, vatRates: [] })] })); await split(); rate(0, 'none'); rate(1, 'none')
    expect(screen.getByText(/^KDV oran listesi yok/)).toBeTruthy(); const button = screen.getByRole('button', { name: 'Fişi hazırla' }) as HTMLButtonElement
    expect(button.disabled).toBe(true); fireEvent.submit(button.closest('form')!); expect(sent).toHaveLength(0)
  })
  it('takes two rates of one receipt', async () => {
    const sent = open(id('02'), [drafted(id('02'))], claim(id('02'), { amount: '3000', lines: [line()] })); await split()
    rate(0, '=20'); amount(0, '100'); fireEvent.click(screen.getByRole('button', { name: 'Başka oran ekle' })); rate(1, '=10'); amount(1, '50,5')
    expect(screen.getByText('Gidere yazılacak: 2.849,5 TL')).toBeTruthy(); submit(); await waitFor(() => expect(sent).toHaveLength(1))
    expect(sent[0].body).toEqual({ lines: [{ lineNo: 1, vat: [{ vatRateCode: '20', amount: '100' }, { vatRateCode: '10', amount: '50.5' }] }] })
  })
  it.each([['an undecided line', () => rate(0, 'none')], ['VAT that is the whole line', () => { rate(0, '=20'); amount(0, '3000'); rate(1, 'none') }],
    ['a dot as the decimal sign', () => { rate(0, '=20'); amount(0, '1.000'); rate(1, 'none') }], ['a missing amount', () => { rate(0, '=20'); rate(1, 'none') }]])(
    'sends nothing with %s', async (_name, fill) => {
      const sent = open(id('03'), []); await split(); fill(); submit()
      expect(await screen.findByText(/satır tutarından küçük bir KDV tutarı/)).toBeTruthy(); expect(sent).toHaveLength(0)
    })
  it('sends the same key and content again after an unknown answer and freezes the list until then', async () => {
    const sent = open(id('04'), [new Error('SENTETIK'), drafted(id('04'))]); await split(); rate(0, 'none'); rate(1, 'none'); submit()
    const resend = await screen.findByRole('button', { name: 'Aynı isteği yeniden gönder' })
    expect((screen.getByRole('button', { name: /^KDV ayır/ }) as HTMLButtonElement).disabled).toBe(true)
    fireEvent.click(resend); await screen.findByText(/Masraf fişi hazırlandı/); expect(sent).toHaveLength(2); expect(sent[1]).toEqual(sent[0])
  })
  it.each([[() => json({ sourceDocumentId: id('05'), outcome: 'waiting', reasonCode: 'expense_department_pending', voucherDraftId: null }), /kaydedilmedi: Bölüm bekliyor/],
    [() => json({}, 400), /belgeyle uyuşmuyor/], [() => json({}, 409), /başka biri hazırladı/], [() => json({}, 422), /ondalık basamak/]])(
    'keeps the form and explains the answer (%#)', async (post, shown) => {
      open(id('05'), [post()]); await split(); rate(0, 'none'); rate(1, 'none'); submit(); expect(await screen.findByText(shown)).toBeTruthy()
      expect((screen.getAllByLabelText('KDV oranı')[0] as HTMLSelectElement).value).toBe('none')
    })
  it('says what is missing on a line and offers no rate that Settings does not hold', async () => {
    open(id('06'), [], claim(id('06'), { lines: [line({ hasDepartment: false, vatRates: [] })] })); await split()
    for (const shown of [/bölümü belli değil/, /tanımlı değil/, /belge eklenmemiş/]) expect(screen.getByText(shown)).toBeTruthy()
    expect(screen.getAllByRole('option').map(option => option.textContent)).toEqual(['Seçin', 'KDV indirilmez, tamamı gider'])
  })
  it('is not offered without the draft permission', async () => {
    state.draft = false; open(id('07'), []); await screen.findByText(/KDV ayrı yazılmamış/); expect(screen.queryByRole('button', { name: /^KDV ayır/ })).toBeNull()
  })
  const claimVoucher = (document: string, patch: Record<string, unknown> = {}) => ({ id: document, companyId: company, documentKind: 'expense-claim-offset', sourceDocumentId: document, invoiceId: document, finalizedVersion: 1,
      sourceActorId: id('09'), partyId: null, employeeId: id('09'), documentCurrencyId: id('08'), exchangeRate: null, documentDate: '2026-12-23', dueDate: null,
      status: 'AwaitingApproval', version: 1, mappingVersion: 1, periodId: id('08'), journalId: null, approvedBy: null, approvedAtUtc: null, cancellationReason: null,
      officialInvoiceNo: null, functionalPayable: '4200', preparedBy: actor, lines: [{ lineNumber: 1, mappingKey: 'expense', side: 1, accountId: id('08'),
        functionalAmount: '4200', sourceLineNumber: 1, vatRateCode: null, accountCode: null, accountName: null }], ...patch })
  it('does not offer the approval or the return to the person who separated the VAT', async () => {
    open(id('08'), [], undefined, [claimVoucher(id('08'))]); fireEvent.click(await screen.findByRole('button', { name: 'Fişi aç' }))
    expect(screen.getByText(/ayırdığınız masrafın fişini başka/)).toBeTruthy(); expect(screen.queryByRole('button', { name: 'Onayla ve yevmiyeye geçir' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Geri gönder' })).toBeNull()
  })
  it('sends a wrong separation back with its reason and repeats the same request after an unknown answer', async () => {
    const other = claimVoucher(id('11'), { preparedBy: id('0c') })
    const back = { ...other, status: 'Cancelled', version: 2, cancellationReason: 'Geri gönderildi: KDV 700 olmalı' }
    const sent = open(id('11'), [new Error('SENTETIK'), json(back)], undefined, [other]); fireEvent.click(await screen.findByRole('button', { name: 'Fişi aç' }))
    const button = screen.getByRole('button', { name: 'Geri gönder' }) as HTMLButtonElement; expect(button.disabled).toBe(true)
    fireEvent.change(screen.getByLabelText('Geri gönderme gerekçesi'), { target: { value: ' KDV 700 olmalı ' } }); fireEvent.click(button)
    fireEvent.click(await screen.findByRole('button', { name: 'Aynı komutu yeniden gönder' })); await screen.findByText(/Fiş geri gönderildi/)
    expect(sent).toHaveLength(2); expect(sent[1]).toEqual(sent[0])
    expect(sent[0].url.endsWith(`/source-vouchers/${id('11')}/return`)).toBe(true); expect(sent[0].body).toEqual({ expectedVersion: 1, reason: 'KDV 700 olmalı' })
  })
  it('does not offer the return for a voucher that nobody prepares by hand', async () => {
    open(id('12'), [], undefined, [claimVoucher(id('12'), { preparedBy: id('0c'), documentKind: 'employee-advance' })])
    fireEvent.click(await screen.findByRole('button', { name: 'Fişi aç' })); expect(screen.queryByRole('button', { name: 'Geri gönder' })).toBeNull()
  })
  it('refuses a broken, foreign or repeated claim', () => {
    const good = claim(id('10')); expect(decodeExpenseVatClaim(good, company, id('10'))).not.toBeNull()
    for (const bad of [{ ...good, extra: 1 }, { ...good, companyId: actor }, { ...good, sourceDocumentId: actor }, { ...good, lines: [] }, { ...good, lines: [line(), line()] },
      { ...good, amount: 4200 }, { ...good, lines: [line({ vatRates: [{ code: '20', name: 'a', fullVat: '1' }, { code: '20', name: 'b', fullVat: '1' }] })] }, { ...good, lines: [line({ hasDepartment: 'yes' })] }])
      expect(decodeExpenseVatClaim(bad, company, id('10'))).toBeNull()
  })
  it('names a rejected claim payment apart from an advance', () => {
    expect(originalVoucherLabel('closed', 'expense-claim-payment')).toContain('masraf ödemesinin açık fiş taslağı')
    expect(originalVoucherLabel('constructor', 'expense-claim-payment')).toContain('belirlenemedi')
  })
})
