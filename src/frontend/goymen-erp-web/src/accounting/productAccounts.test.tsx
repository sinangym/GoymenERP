import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { ProductAccountPanel } from './ProductAccountPanel'
import { decodeAccountPostingMarks, decodeProductAccountRules } from './productAccountApi'

const id = (tail: string) => `b0741000-0000-4000-8000-0000000000${tail}`
const company = id('01'), actor = id('02'), other = id('03')
const report = vi.hoisted(() => vi.fn())
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => 'SENTETIK', report }) }))
const proposal = { reason: 'SENTETIK gerekçe', status: 'Proposed', version: 1, proposedByUserId: other, proposedAtUtc: '2026-12-24T08:00:00Z', decidedByUserId: null, decidedAtUtc: null, decisionNote: null }
const rule = (patch: Record<string, unknown> = {}) => ({ id: id('a1'), ...proposal, productId: id('11'), role: '150', locationId: null, branchId: null, effect: 'Account',
  accountId: id('21'), accountCode: '150.01', validFrom: '2027-01-01', accountVerified: false, ...patch })
const mark = (patch: Record<string, unknown> = {}) => ({ id: id('b1'), ...proposal, accountId: id('21'), accountCode: '150.01', isClosed: true, ...patch })
type Call = { url: string; init?: RequestInit }
const mount = ({ rules = [rule()] as unknown[], marks = [] as unknown[], post = () => new Response('{}', { status: 500 }), readStatus = 200, canActivate = true } = {}) => {
  const calls: Call[] = []
  vi.stubGlobal('fetch', vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = String(input); calls.push({ url, init })
    if (init?.method === 'POST') return post()
    if (url.endsWith('/product-accounts/pending')) return Response.json({ rules }, { status: readStatus })
    if (url.endsWith('/account-posting-marks')) return Response.json({ marks }, { status: readStatus })
    return new Response('{}', { status: 404 })
  }))
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><ProductAccountPanel company={company} actor={actor} namespace="SENTETIK"
    accounts={[{ accountId: id('21'), code: '150.01', name: 'SENTETIK hammadde' }]} canPrepare canActivate={canActivate} /></QueryClientProvider>)
  fireEvent.click(screen.getByRole('button', { name: 'Ürün hesaplarını göster' }))
  return calls
}
const posted = (calls: Call[]) => calls.filter(call => call.init?.method === 'POST')
afterEach(() => { cleanup(); vi.unstubAllGlobals(); report.mockClear() })

describe('product account decisions', () => {
  it('approves only the chosen lines of a group and leaves the own proposal to somebody else', async () => {
    const second = rule({ id: id('a2'), role: '152', effect: 'NotApplicable', accountId: null, accountCode: null, accountVerified: null })
    const own = rule({ id: id('a3'), role: '153', proposedByUserId: actor })
    const calls = mount({ rules: [rule(), second, own], post: () => Response.json({ rules: [rule({ status: 'Approved', version: 2, decidedByUserId: actor, decidedAtUtc: '2026-12-24T09:00:00Z' })] }) })
    const boxes = await screen.findAllByRole('checkbox')
    expect(boxes).toHaveLength(2); expect(screen.getByText('Sizin öneriniz; başka bir yetkili karar verir.')).toBeTruthy()
    expect(screen.getAllByText('150.01 (hesap doğrulanmadı)')).toHaveLength(2); expect(screen.getByText('Bu rol uygulanmaz; işlem bekler')).toBeTruthy()
    fireEvent.click(boxes[0]); fireEvent.click(screen.getByRole('button', { name: 'Seçilenleri onayla' }))
    expect(await screen.findByText('İşlem kaydedildi.')).toBeTruthy()
    expect(posted(calls)).toHaveLength(1); expect(posted(calls)[0].url).toMatch(/\/product-accounts\/decision$/)
    expect(JSON.parse(String(posted(calls)[0].init?.body))).toEqual({ lines: [{ id: id('a1'), expectedVersion: 1, approve: true }] })
  })
  it('sends an unclear command again under the same key and opens nothing new meanwhile', async () => {
    let first = true
    const calls = mount({ rules: [], post: () => { if (first) { first = false; return new Response('', { status: 502 }) } return Response.json({ marks: [mark()] }, { status: 201 }) } })
    fireEvent.change(await screen.findByLabelText('Hesap'), { target: { value: id('21') } }); fireEvent.change(screen.getByLabelText('Durum'), { target: { value: 'closed' } })
    fireEvent.change(screen.getByLabelText('Gerekçe'), { target: { value: ' SENTETIK ' } }); fireEvent.click(screen.getByRole('button', { name: 'Öneriyi gönder' }))
    const retry = await screen.findByRole('button', { name: 'Aynı işlemi tekrar gönder' })
    expect((screen.getByRole('button', { name: 'Yenile' }) as HTMLButtonElement).disabled).toBe(true)
    fireEvent.click(retry); expect(await screen.findByText('İşlem kaydedildi.')).toBeTruthy()
    const keys = posted(calls).map(call => new Headers(call.init?.headers).get('Idempotency-Key')); expect(keys).toHaveLength(2); expect(keys[0]).toBe(keys[1])
    expect(JSON.parse(String(posted(calls)[0].init?.body))).toEqual({ lines: [{ accountId: id('21'), isClosed: true }], reason: 'SENTETIK' })
  })
  it('names the refusal, reports a refused read and shows no choice without the authority', async () => {
    mount({ marks: [mark()], rules: [], post: () => Response.json({ code: 'accounting_product_account_not_pending' }, { status: 409 }) })
    fireEvent.click(await screen.findByRole('checkbox')); fireEvent.click(screen.getByRole('button', { name: 'Seçilenleri reddet' }))
    expect(await screen.findByText(/Bu öneri için karar zaten verilmiş/)).toBeTruthy()
    cleanup(); mount({ canActivate: false }); expect(await screen.findByText('150.01 (hesap doğrulanmadı)')).toBeTruthy(); expect(screen.queryByRole('checkbox')).toBeNull()
    cleanup(); mount({ readStatus: 403 }); await waitFor(() => expect(report).toHaveBeenCalledWith(403, 'SENTETIK'))
  })
  it.each([{ role: '157' }, { effect: 'Other' }, { accountId: null }, { accountVerified: null }, { locationId: id('31'), branchId: id('32') }, { validFrom: '01.01.2027' }, { extra: 1 },
    { status: 'Approved' }, { status: 'Approved', decidedByUserId: other, decidedAtUtc: '2026-12-24T09:00:00Z' }, { version: 0 }])('refuses a rule it cannot trust: %o', patch => {
    expect(decodeProductAccountRules({ rules: [rule()] })).toHaveLength(1); expect(decodeProductAccountRules({ rules: [rule(patch)] })).toBeNull()
  })
  it('refuses a mark it cannot trust', () => {
    expect(decodeAccountPostingMarks({ marks: [mark()] })).toHaveLength(1)
    for (const marks of [[mark(), mark()], [mark({ isClosed: 'yes' })], [mark({ accountCode: ' ' })], null]) expect(decodeAccountPostingMarks({ marks })).toBeNull()
  })
})
