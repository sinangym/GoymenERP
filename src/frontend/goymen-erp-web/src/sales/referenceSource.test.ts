import { act, renderHook, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { fetchAccountOptions, fetchContactInformationOptions, fetchCurrencyOptions, fetchProductOptions } from './api'
import {
  useHttpContactInformation,
  useHttpCurrencyOptions,
  useHttpProductOptions,
  useHttpReferenceOptions,
} from './referenceSource'

const COMPANY = '99999999-9999-9999-9999-999999999999'
const PARTY = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa'
const ACCOUNT = 'bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb'
const CURRENCY = '33333333-3333-3333-3333-333333333333'
const PROFILE = 'cccccccc-1111-4111-8111-000000000401'
const ADDRESS = 'aaaaaaaa-1111-4111-8111-000000000401'
const CONTACT = 'bbbbbbbb-1111-4111-8111-000000000401'
const PRODUCT = '77777777-7777-4777-8777-777777777777'
const UNIT = '88888888-8888-4888-8888-888888888888'
const DATE = '2026-09-13'

const ACCOUNTS_BODY = {
  companyId: COMPANY,
  accounts: [{ partyId: PARTY, companyAccountId: ACCOUNT, label: 'ACME · Ana hesap', partyVersion: '3', accountVersion: '2' }],
  nextCursor: null,
}
const currencyRow = (effectiveOn: string) => ({
  companyId: COMPANY,
  effectiveOn,
  currencyId: CURRENCY,
  code: 'TRY',
  label: 'TRY',
  profileId: PROFILE,
  profileVersion: '3',
})
const CURRENCIES_BODY = { companyId: COMPANY, effectiveOn: DATE, currencies: [currencyRow(DATE)] }
const PRODUCTS_BODY = {
  items: [{
    productId: PRODUCT,
    productVersion: '7',
    code: 'PRD-7',
    name: 'Bant',
    orderUnits: [{ unitId: UNIT, code: 'kg', profileId: PROFILE, profileVersion: '3' }],
  }],
  searchWindowFull: true,
}
const CONTACT_BODY = {
  companyId: COMPANY,
  partyId: PARTY,
  companyAccountId: ACCOUNT,
  accountVersion: '2',
  addresses: [
    {
      id: ADDRESS,
      version: '4',
      purpose: 'delivery',
      text: 'Sanayi Cad. 1, Kocaeli, TR',
      countryCode: 'TR',
      line1: 'Sanayi Cad. 1',
      line2: null,
      city: 'Kocaeli',
      district: null,
      postalCode: null,
    },
  ],
  contacts: [{ id: CONTACT, version: '2', displayName: 'Ayşe Yükleme', jobTitle: null, purpose: 'delivery' }],
}

function respond(status: number, body: unknown) {
  const calls: { url: string; init: RequestInit }[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (url: string, init: RequestInit) => {
      calls.push({ url, init })
      return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
    }),
  )
  return calls
}

/** One answer per route, chosen by the request path; the real app reads several lists at once. */
function respondBy(routes: Record<string, { status: number; body: unknown }>) {
  const calls: { url: string; init: RequestInit }[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (url: string, init: RequestInit) => {
      calls.push({ url, init })
      const path = new URL(url, 'http://x').pathname
      const answer = routes[path]
      if (answer === undefined) throw new TypeError(`no route for ${url}`)
      return new Response(JSON.stringify(answer.body), { status: answer.status, headers: { 'Content-Type': 'application/json' } })
    }),
  )
  return calls
}

afterEach(() => vi.unstubAllGlobals())

describe('fetchAccountOptions — the real accounts list, strictly decoded', () => {
  it('reads the first page under the company header and keeps only the option fields', async () => {
    const calls = respond(200, ACCOUNTS_BODY)
    const outcome = await fetchAccountOptions(COMPANY)
    expect(outcome).toEqual({ type: 'ready', accounts: [{ partyId: PARTY, companyAccountId: ACCOUNT, label: 'ACME · Ana hesap' }], nextCursor: null })
    expect(calls[0].url).toBe('/api/v1/sales/references/accounts?pageSize=50')
    expect((calls[0].init.headers as Record<string, string>)['X-Company-Id']).toBe(COMPANY)
  })

  it.each([
    ['another company', { companyId: '11111111-1111-1111-1111-111111111111', accounts: [], nextCursor: null }],
    ['a nil party id', { companyId: COMPANY, accounts: [{ partyId: '00000000-0000-0000-0000-000000000000', companyAccountId: ACCOUNT, label: 'x' }], nextCursor: null }],
    ['a blank label', { companyId: COMPANY, accounts: [{ partyId: PARTY, companyAccountId: ACCOUNT, label: ' ' }], nextCursor: null }],
    ['no accounts array', { companyId: COMPANY, nextCursor: null }],
  ])('%s is malformed, never an option', async (_, body) => {
    respond(200, body)
    expect((await fetchAccountOptions(COMPANY)).type).toBe('malformed')
  })

  it('carries the real refusal status and code', async () => {
    respond(503, { code: 'service_unavailable', status: 503, title: 'x' })
    expect(await fetchAccountOptions(COMPANY)).toEqual({ type: 'http', status: 503, code: 'service_unavailable' })
    respond(403, { code: 'forbidden', status: 403, title: 'x' })
    expect(await fetchAccountOptions(COMPANY)).toEqual({ type: 'http', status: 403, code: 'forbidden' })
  })
})

describe('SALES-A2a: fetchCurrencyOptions — the real currencies list for a business date', () => {
  it('reads the list for the date under the company header and keeps the option fields', async () => {
    const calls = respond(200, CURRENCIES_BODY)
    const outcome = await fetchCurrencyOptions(DATE, COMPANY)
    expect(outcome).toEqual({ type: 'ready', data: [{ currencyId: CURRENCY, code: 'TRY', profileId: PROFILE, profileVersion: '3' }] })
    expect(calls[0].url).toBe('/api/v1/sales/references/currencies?effectiveOn=2026-09-13')
    expect((calls[0].init.headers as Record<string, string>)['X-Company-Id']).toBe(COMPANY)
  })

  it('an empty list is "none offered", not a failure; another date or company is malformed', async () => {
    respond(200, { companyId: COMPANY, effectiveOn: DATE, currencies: [] })
    expect(await fetchCurrencyOptions(DATE, COMPANY)).toEqual({ type: 'ready', data: [] })
    respond(200, CURRENCIES_BODY)
    expect((await fetchCurrencyOptions('2026-09-14', COMPANY)).type).toBe('malformed')
    expect((await fetchCurrencyOptions(DATE, '11111111-1111-1111-1111-111111111111')).type).toBe('malformed')
  })

  it('carries the real refusal status and code, and a lost request as network', async () => {
    respond(400, { code: 'validation_failed', status: 400, title: 'x' })
    expect(await fetchCurrencyOptions(DATE, COMPANY)).toEqual({ type: 'http', status: 400, code: 'validation_failed' })
    vi.stubGlobal('fetch', vi.fn(async () => Promise.reject(new TypeError('lost'))))
    expect((await fetchCurrencyOptions(DATE, COMPANY)).type).toBe('network')
  })
})

describe('Product E1: the bounded operational candidate read', () => {
  it('sends the date, fixed limit and trimmed server search; strictly maps owner versions and unit profiles', async () => {
    const calls = respond(200, PRODUCTS_BODY)
    const outcome = await fetchProductOptions(DATE, COMPANY, undefined, '  BANT  ')
    expect(outcome).toEqual({
      type: 'ready',
      data: {
        items: [{
          productId: PRODUCT,
          productVersion: '7',
          code: 'PRD-7',
          name: 'Bant',
          label: 'PRD-7 — Bant',
          orderUnits: [{ unitId: UNIT, code: 'kg', label: 'kg', profileId: PROFILE, profileVersion: '3' }],
        }],
        searchWindowFull: true,
      },
    })
    expect(calls[0].url).toBe('/api/v1/sales/references/products?effectiveOn=2026-09-13&limit=25&q=BANT')
    expect(calls[0].init.cache).toBe('no-store')
  })

  it('rejects extra candidate members and exposes a public refusal without candidate data', async () => {
    respond(200, { ...PRODUCTS_BODY, privateOwnerDetail: 'x' })
    expect((await fetchProductOptions(DATE, COMPANY)).type).toBe('malformed')
    respond(503, { code: 'service_unavailable', status: 503, title: 'x' })
    expect(await fetchProductOptions(DATE, COMPANY)).toEqual({ type: 'http', status: 503, code: 'service_unavailable' })
  })

  it('retries the exact company/date/search after a network failure', async () => {
    let attempts = 0
    vi.stubGlobal('fetch', vi.fn(async () => {
      attempts += 1
      if (attempts === 1) throw new TypeError('lost')
      return new Response(JSON.stringify(PRODUCTS_BODY), { status: 200, headers: { 'Content-Type': 'application/json' } })
    }))
    const { result } = renderHook(() => useHttpProductOptions(COMPANY, DATE, 'Bant'))
    await waitFor(() => expect(result.current.status).toBe('unavailable'))
    act(() => {
      if (result.current.status === 'unavailable') result.current.retry()
    })
    await waitFor(() => expect(result.current.status).toBe('ready'))
    expect(attempts).toBe(2)
  })
})

describe('SALES-A2a: fetchContactInformationOptions — the chosen account’s addresses and contacts', () => {
  it('reads the account’s lists under the company header and keeps the option fields', async () => {
    const calls = respond(200, CONTACT_BODY)
    const outcome = await fetchContactInformationOptions(PARTY, ACCOUNT, COMPANY)
    expect(outcome).toEqual({
      type: 'ready',
      data: {
        partyId: PARTY,
        companyAccountId: ACCOUNT,
        accountVersion: '2',
        addresses: [{ id: ADDRESS, version: '4', purpose: 'delivery', text: 'Sanayi Cad. 1, Kocaeli, TR' }],
        contacts: [{ id: CONTACT, version: '2', displayName: 'Ayşe Yükleme', jobTitle: null, purpose: 'delivery' }],
      },
    })
    expect(calls[0].url).toBe(`/api/v1/sales/references/contact-information?partyId=${PARTY}&companyAccountId=${ACCOUNT}`)
    expect((calls[0].init.headers as Record<string, string>)['X-Company-Id']).toBe(COMPANY)
  })

  it('an answer about another account is malformed; a code-less 404 keeps its status', async () => {
    respond(200, CONTACT_BODY)
    expect((await fetchContactInformationOptions(PARTY, '11111111-1111-1111-1111-111111111111', COMPANY)).type).toBe('malformed')
    respond(404, { status: 404, title: 'Not Found' })
    expect(await fetchContactInformationOptions(PARTY, ACCOUNT, COMPANY)).toEqual({ type: 'http', status: 404, code: null })
  })
})

describe('SALES-A2a: useHttpCurrencyOptions — one read per company and date', () => {
  it('is idle without a real date, loading while pending, then the owner’s list; another date is read again', async () => {
    const calls = respond(200, CURRENCIES_BODY)
    const { result, rerender } = renderHook(({ date }) => useHttpCurrencyOptions(COMPANY, date), { initialProps: { date: '' } })
    expect(result.current).toEqual({ status: 'idle' })
    expect(calls).toHaveLength(0)
    rerender({ date: DATE })
    expect(result.current).toEqual({ status: 'loading' })
    await waitFor(() => expect(result.current.status).toBe('ready'))
    expect(result.current.status === 'ready' && result.current.data.map((c) => c.code)).toEqual(['TRY'])
    rerender({ date: '2026-09-14' })
    expect(result.current).toEqual({ status: 'loading' })
    await waitFor(() => expect(calls).toHaveLength(2))
    expect(calls[1].url).toBe('/api/v1/sales/references/currencies?effectiveOn=2026-09-14')
  })

  it('a failing read is unavailable with its reason, and its retry reads again', async () => {
    const calls = respond(503, { code: 'service_unavailable', status: 503, title: 'x' })
    const { result } = renderHook(() => useHttpCurrencyOptions(COMPANY, DATE))
    await waitFor(() => expect(result.current.status).toBe('unavailable'))
    expect(result.current.status === 'unavailable' && result.current.reason).toBe('http-503:service_unavailable')
    act(() => {
      if (result.current.status === 'unavailable') result.current.retry()
    })
    await waitFor(() => expect(calls).toHaveLength(2))
  })
})

describe('SALES-A2a: useHttpContactInformation — one read per chosen account', () => {
  it('is idle until an account is chosen, then the owner’s lists', async () => {
    const calls = respond(200, CONTACT_BODY)
    const { result, rerender } = renderHook(({ account }) => useHttpContactInformation(COMPANY, PARTY, account), {
      initialProps: { account: '' },
    })
    expect(result.current).toEqual({ status: 'idle' })
    expect(calls).toHaveLength(0)
    rerender({ account: ACCOUNT })
    await waitFor(() => expect(result.current.status).toBe('ready'))
    expect(result.current.status === 'ready' && result.current.data.addresses[0].text).toBe('Sanayi Cad. 1, Kocaeli, TR')
  })

  it('a lost request is unavailable as network', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => Promise.reject(new TypeError('lost'))))
    const { result } = renderHook(() => useHttpContactInformation(COMPANY, PARTY, ACCOUNT))
    await waitFor(() => expect(result.current.status).toBe('unavailable'))
    expect(result.current.status === 'unavailable' && result.current.reason).toBe('network')
  })
})

describe('fetchAccountOptions — the server\'s own search and cursor (#361)', () => {
  it('sends q trimmed and the cursor unchanged, and never both by accident', async () => {
    const calls = respond(200, { ...ACCOUNTS_BODY, nextCursor: 'opaque/+=' })
    const outcome = await fetchAccountOptions(COMPANY, undefined, { q: '  Teslimat  ' })
    expect(calls[0].url).toBe('/api/v1/sales/references/accounts?pageSize=50&q=Teslimat')
    expect(outcome.type === 'ready' && outcome.nextCursor).toBe('opaque/+=')
    await fetchAccountOptions(COMPANY, undefined, { q: 'Teslimat', cursor: 'opaque/+=' })
    expect(calls[1].url).toBe('/api/v1/sales/references/accounts?pageSize=50&q=Teslimat&cursor=opaque%2F%2B%3D')
    await fetchAccountOptions(COMPANY, undefined, { q: '   ' })
    expect(calls[2].url).toBe('/api/v1/sales/references/accounts?pageSize=50')
  })
})

describe('useHttpReferenceOptions — the real source', () => {
  it('re-reads the accounts with the server\'s q when the search changes, and appends the next page with its cursor (#361)', async () => {
    const calls: string[] = []
    const second = { partyId: '11111111-1111-1111-1111-111111111112', companyAccountId: '55555555-5555-5555-5555-555555555552', label: 'ZZ · Teslimat müşterisi' }
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url: string) => {
        calls.push(url)
        const u = new URL(url, 'http://x')
        const body = u.searchParams.get('cursor') === 'c2'
          ? { companyId: COMPANY, accounts: [second], nextCursor: null }
          : u.searchParams.get('q') === 'Teslimat'
            ? { companyId: COMPANY, accounts: [second], nextCursor: null }
            : { ...ACCOUNTS_BODY, nextCursor: 'c2' }
        return new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } })
      }),
    )
    const { result, rerender } = renderHook(({ q }) => useHttpReferenceOptions(COMPANY, '', q), { initialProps: { q: '' } })
    await waitFor(() => expect(result.current.status === 'unavailable' && result.current.header?.accountsOffer.nextCursor).toBe('c2'))
    expect(calls[0]).toBe('/api/v1/sales/references/accounts?pageSize=50')
    // Continuation: the server's cursor, sent back unchanged; the page is appended, nothing re-sorted or filtered.
    act(() => {
      if (result.current.status === 'unavailable') result.current.header?.accountsOffer.loadMore()
    })
    await waitFor(() => expect(result.current.status === 'unavailable' && result.current.header?.accountsOffer.items).toHaveLength(2))
    expect(calls[1]).toBe('/api/v1/sales/references/accounts?pageSize=50&cursor=c2')
    expect(result.current.status === 'unavailable' && result.current.header?.accountsOffer.nextCursor).toBeNull()
    // Search: a new q is a new first page from the server; the previous pages are not kept.
    rerender({ q: 'Teslimat' })
    await waitFor(() => expect(calls[2]).toBe('/api/v1/sales/references/accounts?pageSize=50&q=Teslimat'))
    await waitFor(() => expect(result.current.status === 'unavailable' && result.current.header?.accounts).toEqual([second]))
  })

  it('keeps the last page offered while a new search term of the same company is read, so the form is not torn down (#1294 P1)', async () => {
    const second = { partyId: '11111111-1111-1111-1111-111111111112', companyAccountId: '55555555-5555-5555-5555-555555555552', label: 'ZZ · Teslimat müşterisi' }
    let release: () => void = () => {}
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url: string) => {
        const searched = new URL(url, 'http://x').searchParams.get('q') === 'Teslimat'
        if (searched) await new Promise<void>((resolve) => { release = resolve })
        const body = searched ? { companyId: COMPANY, accounts: [second], nextCursor: null } : { ...ACCOUNTS_BODY, nextCursor: 'c2' }
        return new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } })
      }),
    )
    const { result, rerender } = renderHook(({ q, company }) => useHttpReferenceOptions(company, '', q), { initialProps: { q: '', company: COMPANY } })
    await waitFor(() => expect(result.current.status === 'unavailable' && result.current.header?.accountsOffer.nextCursor).toBe('c2'))
    rerender({ q: 'Teslimat', company: COMPANY })
    // The new term is pending: the previous page is still offered (marked searching), without its continuation.
    const pending = result.current.status === 'unavailable' ? result.current.header?.accountsOffer : undefined
    expect(pending?.items.map((a) => a.label)).toEqual(['ACME · Ana hesap'])
    expect(pending?.searching).toBe(true)
    expect(pending?.nextCursor).toBeNull()
    act(() => release())
    await waitFor(() => expect(result.current.status === 'unavailable' && result.current.header?.accounts).toEqual([second]))
    expect(result.current.status === 'unavailable' && result.current.header?.accountsOffer.searching).toBe(false)
    // Another company is never shown another company's page.
    rerender({ q: '', company: '88888888-8888-4888-8888-888888888888' })
    expect(result.current).toEqual({ status: 'unavailable' })
  })

  it('drops a continuation that answers after another term was typed (#1294 review N2)', async () => {
    const second = { partyId: '11111111-1111-1111-1111-111111111112', companyAccountId: '55555555-5555-5555-5555-555555555552', label: 'ZZ · Teslimat müşterisi' }
    const late = { partyId: '11111111-1111-1111-1111-111111111113', companyAccountId: '55555555-5555-5555-5555-555555555553', label: 'ZZ · Geç sayfa' }
    let releaseMore: () => void = () => {}
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url: string) => {
        const params = new URL(url, 'http://x').searchParams
        if (params.get('cursor') === 'c2') await new Promise<void>((resolve) => { releaseMore = resolve })
        const body = params.get('cursor') === 'c2'
          ? { companyId: COMPANY, accounts: [late], nextCursor: null }
          : params.get('q') === 'Teslimat'
            ? { companyId: COMPANY, accounts: [second], nextCursor: null }
            : { ...ACCOUNTS_BODY, nextCursor: 'c2' }
        return new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } })
      }),
    )
    const { result, rerender } = renderHook(({ q }) => useHttpReferenceOptions(COMPANY, '', q), { initialProps: { q: '' } })
    await waitFor(() => expect(result.current.status === 'unavailable' && result.current.header?.accountsOffer.nextCursor).toBe('c2'))
    act(() => {
      if (result.current.status === 'unavailable') result.current.header?.accountsOffer.loadMore()
    })
    rerender({ q: 'Teslimat' })
    await waitFor(() => expect(result.current.status === 'unavailable' && result.current.header?.accounts).toEqual([second]))
    await act(async () => { releaseMore() })
    const offer = result.current.status === 'unavailable' ? result.current.header?.accountsOffer : undefined
    expect(offer?.items).toEqual([second])
    expect(offer?.searching).toBe(false)
    expect(offer?.loadingMore).toBe(false)
  })

  it('drops a continuation of an earlier read of the same term (X → Y → X; #1297 review P3-2)', async () => {
    const second = { partyId: '11111111-1111-1111-1111-111111111112', companyAccountId: '55555555-5555-5555-5555-555555555552', label: 'ZZ · Teslimat müşterisi' }
    const late = { partyId: '11111111-1111-1111-1111-111111111113', companyAccountId: '55555555-5555-5555-5555-555555555553', label: 'ZZ · Geç sayfa' }
    let releaseMore: () => void = () => {}
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url: string) => {
        const params = new URL(url, 'http://x').searchParams
        if (params.get('cursor') === 'c2') await new Promise<void>((resolve) => { releaseMore = resolve })
        const body = params.get('cursor') === 'c2'
          ? { companyId: COMPANY, accounts: [late], nextCursor: null }
          : params.get('q') === 'Teslimat'
            ? { companyId: COMPANY, accounts: [second], nextCursor: null }
            : { ...ACCOUNTS_BODY, nextCursor: 'c2' }
        return new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } })
      }),
    )
    const { result, rerender } = renderHook(({ q }) => useHttpReferenceOptions(COMPANY, '', q), { initialProps: { q: '' } })
    await waitFor(() => expect(result.current.status === 'unavailable' && result.current.header?.accountsOffer.nextCursor).toBe('c2'))
    act(() => {
      if (result.current.status === 'unavailable') result.current.header?.accountsOffer.loadMore()
    })
    rerender({ q: 'Teslimat' })
    await waitFor(() => expect(result.current.status === 'unavailable' && result.current.header?.accounts).toEqual([second]))
    // Back to the first term: a NEW first page is read and answered while the old continuation is still pending.
    rerender({ q: '' })
    await waitFor(() => expect(result.current.status === 'unavailable' && result.current.header?.accountsOffer.searching).toBe(false))
    await act(async () => { releaseMore() })
    const offer = result.current.status === 'unavailable' ? result.current.header?.accountsOffer : undefined
    expect(offer?.items.map((a) => a.label)).toEqual(['ACME · Ana hesap'])
    expect(offer?.nextCursor).toBe('c2')
    expect(offer?.loadingMore).toBe(false)
  })

  it('keeps the last page with the reason and a retry when a new term cannot be read (#1294 review N3)', async () => {
    const second = { partyId: '11111111-1111-1111-1111-111111111112', companyAccountId: '55555555-5555-5555-5555-555555555552', label: 'ZZ · Teslimat müşterisi' }
    let failSearch = true
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url: string) => {
        const searched = new URL(url, 'http://x').searchParams.get('q') === 'Teslimat'
        if (searched && failSearch) return new Response('{}', { status: 503, headers: { 'Content-Type': 'application/json' } })
        const body = searched ? { companyId: COMPANY, accounts: [second], nextCursor: null } : { ...ACCOUNTS_BODY, nextCursor: null }
        return new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } })
      }),
    )
    const offerOf = (current: ReturnType<typeof useHttpReferenceOptions>) => (current.status === 'unavailable' ? current.header?.accountsOffer : undefined)
    const { result, rerender } = renderHook(({ q }) => useHttpReferenceOptions(COMPANY, '', q), { initialProps: { q: '' } })
    await waitFor(() => expect(offerOf(result.current)?.items.map((a) => a.label)).toEqual(['ACME · Ana hesap']))
    rerender({ q: 'Teslimat' })
    await waitFor(() => expect(offerOf(result.current)?.searchFailed).toBe('http-503'))
    // The form is not torn down: the last page stays offered, without a continuation.
    expect(offerOf(result.current)?.items.map((a) => a.label)).toEqual(['ACME · Ana hesap'])
    expect(offerOf(result.current)?.nextCursor).toBeNull()
    failSearch = false
    act(() => offerOf(result.current)?.retrySearch?.())
    await waitFor(() => expect(offerOf(result.current)?.items).toEqual([second]))
    expect(offerOf(result.current)?.searchFailed).toBeNull()
  })

  it('a term typed after a failed read still shows the last page while it is read (#1294 review N3)', async () => {
    let release: () => void = () => {}
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url: string) => {
        const q = new URL(url, 'http://x').searchParams.get('q')
        if (q === 'Bozuk') return new Response('{}', { status: 503, headers: { 'Content-Type': 'application/json' } })
        if (q === 'Yeni') await new Promise<void>((resolve) => { release = resolve })
        return new Response(JSON.stringify({ ...ACCOUNTS_BODY, nextCursor: null }), { status: 200, headers: { 'Content-Type': 'application/json' } })
      }),
    )
    const offerOf = (current: ReturnType<typeof useHttpReferenceOptions>) => (current.status === 'unavailable' ? current.header?.accountsOffer : undefined)
    const { result, rerender } = renderHook(({ q }) => useHttpReferenceOptions(COMPANY, '', q), { initialProps: { q: '' } })
    await waitFor(() => expect(offerOf(result.current)?.items).toHaveLength(1))
    rerender({ q: 'Bozuk' })
    await waitFor(() => expect(offerOf(result.current)?.searchFailed).toBe('http-503'))
    rerender({ q: 'Yeni' })
    expect(offerOf(result.current)?.searching).toBe(true)
    expect(offerOf(result.current)?.items).toHaveLength(1)
    await act(async () => { release() })
  })

  it('going back to the last good term after a failed one keeps the form while it is read again (#1318 review P2)', async () => {
    let release: () => void = () => {}
    let emptyReads = 0
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url: string) => {
        const q = new URL(url, 'http://x').searchParams.get('q')
        if (q === 'Bozuk') return new Response('{}', { status: 503, headers: { 'Content-Type': 'application/json' } })
        emptyReads += 1
        if (emptyReads === 2) await new Promise<void>((resolve) => { release = resolve })
        return new Response(JSON.stringify({ ...ACCOUNTS_BODY, nextCursor: null }), { status: 200, headers: { 'Content-Type': 'application/json' } })
      }),
    )
    const offerOf = (current: ReturnType<typeof useHttpReferenceOptions>) => (current.status === 'unavailable' ? current.header?.accountsOffer : undefined)
    const { result, rerender } = renderHook(({ q }) => useHttpReferenceOptions(COMPANY, '', q), { initialProps: { q: '' } })
    await waitFor(() => expect(offerOf(result.current)?.items).toHaveLength(1))
    rerender({ q: 'Bozuk' })
    await waitFor(() => expect(offerOf(result.current)?.searchFailed).toBe('http-503'))
    rerender({ q: '' })
    expect(result.current).not.toEqual({ status: 'unavailable' })
    expect(offerOf(result.current)?.searching).toBe(true)
    expect(offerOf(result.current)?.items).toHaveLength(1)
    await act(async () => { release() })
    await waitFor(() => expect(offerOf(result.current)?.searching).toBe(false))
  })

  it('fails closed when the first read of a company fails, and never offers another company\'s page (#1318 review)', async () => {
    const OTHER_COMPANY = '88888888-8888-4888-8888-888888888888'
    vi.stubGlobal(
      'fetch',
      vi.fn(async (_url: string, init?: RequestInit) => {
        const company = (init?.headers as Record<string, string> | undefined)?.['X-Company-Id']
        if (company === OTHER_COMPANY) return new Response('{}', { status: 503, headers: { 'Content-Type': 'application/json' } })
        return new Response(JSON.stringify({ ...ACCOUNTS_BODY, nextCursor: null }), { status: 200, headers: { 'Content-Type': 'application/json' } })
      }),
    )
    const { result, rerender } = renderHook(({ company }) => useHttpReferenceOptions(company, ''), { initialProps: { company: COMPANY } })
    await waitFor(() => expect(result.current.status === 'unavailable' && result.current.header?.accounts).toHaveLength(1))
    rerender({ company: OTHER_COMPANY })
    await waitFor(() => expect(result.current.status === 'unavailable' && result.current.missing?.[0]?.source).toBe('accounts'))
    expect(result.current.status === 'unavailable' && result.current.header).toBeUndefined()
  })

  it('the kept page keeps the pages added with "Daha fazla cari" while another term is read (#1318 review P3-1)', async () => {
    const second = { partyId: '11111111-1111-1111-1111-111111111112', companyAccountId: '55555555-5555-5555-5555-555555555552', label: 'ZZ · İkinci sayfa' }
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url: string) => {
        const params = new URL(url, 'http://x').searchParams
        if (params.get('q') === 'Yeni') await new Promise<void>(() => {})
        const body = params.get('cursor') === 'c2' ? { companyId: COMPANY, accounts: [second], nextCursor: null } : { ...ACCOUNTS_BODY, nextCursor: 'c2' }
        return new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } })
      }),
    )
    const offerOf = (current: ReturnType<typeof useHttpReferenceOptions>) => (current.status === 'unavailable' ? current.header?.accountsOffer : undefined)
    const { result, rerender } = renderHook(({ q }) => useHttpReferenceOptions(COMPANY, '', q), { initialProps: { q: '' } })
    await waitFor(() => expect(offerOf(result.current)?.nextCursor).toBe('c2'))
    act(() => offerOf(result.current)?.loadMore())
    await waitFor(() => expect(offerOf(result.current)?.items).toHaveLength(2))
    rerender({ q: 'Yeni' })
    expect(offerOf(result.current)?.searching).toBe(true)
    expect(offerOf(result.current)?.items).toHaveLength(2)
  })

  it('an old continuation is not added to the kept page of a newer read of the same term (X → Y → X; #1318 review N2)', async () => {
    const late = { partyId: '11111111-1111-1111-1111-111111111113', companyAccountId: '55555555-5555-5555-5555-555555555553', label: 'ZZ · Geç sayfa' }
    let releaseMore: () => void = () => {}
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url: string) => {
        const params = new URL(url, 'http://x').searchParams
        if (params.get('cursor') === 'c2') {
          await new Promise<void>((resolve) => { releaseMore = resolve })
          return new Response(JSON.stringify({ companyId: COMPANY, accounts: [late], nextCursor: null }), { status: 200, headers: { 'Content-Type': 'application/json' } })
        }
        if (params.get('q') === 'Bekle') await new Promise<void>(() => {})
        const body = params.get('q') === 'Teslimat' ? { companyId: COMPANY, accounts: [], nextCursor: null } : { ...ACCOUNTS_BODY, nextCursor: 'c2' }
        return new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } })
      }),
    )
    const offerOf = (current: ReturnType<typeof useHttpReferenceOptions>) => (current.status === 'unavailable' ? current.header?.accountsOffer : undefined)
    const { result, rerender } = renderHook(({ q }) => useHttpReferenceOptions(COMPANY, '', q), { initialProps: { q: '' } })
    await waitFor(() => expect(offerOf(result.current)?.nextCursor).toBe('c2'))
    act(() => offerOf(result.current)?.loadMore())
    rerender({ q: 'Teslimat' })
    await waitFor(() => expect(offerOf(result.current)?.items).toEqual([]))
    rerender({ q: '' })
    await waitFor(() => expect(offerOf(result.current)?.searching).toBe(false))
    expect(offerOf(result.current)?.items).toHaveLength(1)
    // The continuation of the FIRST read of '' answers now: it belongs to an older generation of the same term.
    await act(async () => { releaseMore() })
    expect(offerOf(result.current)?.items).toHaveLength(1)
    // The kept page (shown while another term is read) did not grow either.
    rerender({ q: 'Bekle' })
    expect(offerOf(result.current)?.searching).toBe(true)
    expect(offerOf(result.current)?.items.map((a) => a.label)).toEqual(['ACME · Ana hesap'])
  })

  it('is unavailable until the answer arrives, then names what the owners do not offer and offers the header', async () => {
    respond(200, ACCOUNTS_BODY)
    const { result } = renderHook(() => useHttpReferenceOptions(COMPANY, ''))
    expect(result.current).toEqual({ status: 'unavailable' })
    await waitFor(() => expect(result.current.status === 'unavailable' && result.current.missing).toEqual([]))
    expect(result.current.status === 'unavailable' && result.current.header?.accounts).toEqual([
      { partyId: PARTY, companyAccountId: ACCOUNT, label: 'ACME · Ana hesap' },
    ])
    // No business date yet: the currencies list is not asked for (idle), and it is not "missing".
    expect(result.current.status === 'unavailable' && result.current.header?.currencies).toEqual({ status: 'idle' })
  })

  it('reads the currencies for the business date beside the accounts, and names a failing currencies read', async () => {
    respondBy({
      '/api/v1/sales/references/accounts': { status: 200, body: ACCOUNTS_BODY },
      '/api/v1/sales/references/currencies': { status: 200, body: CURRENCIES_BODY },
      '/api/v1/sales/references/products': { status: 200, body: PRODUCTS_BODY },
    })
    const { result } = renderHook(() => useHttpReferenceOptions(COMPANY, DATE))
    await waitFor(() => expect(result.current.status).toBe('ready'))
    expect(result.current.status === 'ready' && result.current.options.products[0].productVersion).toBe('7')
    vi.unstubAllGlobals()

    respondBy({
      '/api/v1/sales/references/accounts': { status: 200, body: ACCOUNTS_BODY },
      '/api/v1/sales/references/currencies': { status: 503, body: { code: 'service_unavailable', status: 503, title: 'x' } },
      '/api/v1/sales/references/products': { status: 200, body: PRODUCTS_BODY },
    })
    const failing = renderHook(() => useHttpReferenceOptions(COMPANY, DATE))
    await waitFor(() =>
      expect(failing.result.current.status === 'unavailable' && failing.result.current.missing).toEqual([
        { source: 'currencies', reason: 'http-503:service_unavailable' },
      ]),
    )
    // The header is still offered: the accounts are real, and the currency select says why it is empty.
    expect(failing.result.current.status === 'unavailable' && failing.result.current.header?.accounts).toHaveLength(1)
  })

  it('names the accounts answer when the real route refuses, and offers no header', async () => {
    respond(503, { code: 'service_unavailable', status: 503, title: 'x' })
    const { result } = renderHook(() => useHttpReferenceOptions(COMPANY, ''))
    await waitFor(() =>
      expect(result.current.status === 'unavailable' && result.current.missing).toEqual([
        { source: 'accounts', reason: 'http-503:service_unavailable' },
      ]),
    )
    expect(result.current.status === 'unavailable' && result.current.header).toBeUndefined()
  })

  it('offers nothing for an empty company and calls no reference owner', () => {
    const calls = respond(200, { companyId: COMPANY, accounts: [], nextCursor: null })
    const { result } = renderHook(() => useHttpReferenceOptions('', ''))
    expect(result.current).toEqual({ status: 'unavailable' })
    expect(calls).toHaveLength(0)
  })
})
