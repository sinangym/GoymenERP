/**
 * L-02 in the real shell: the rows the summary carries and nothing more, the server-side status
 * filter, the continuation, the detail link only with the detail grant, the create link only with
 * the create grant, a closed route without the grant. Component evidence, NOT_ENV.
 */

import { afterEach, describe, expect, it, vi } from 'vitest'
import { act, cleanup, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { LOGISTICS_CAPABILITY } from './capabilities'
import { INSTRUCTION_LIST_TEXT, NOTHING_YET_TEXT } from './logisticsText'
import {
  CANCELLED_INSTRUCTION,
  COMPANY_B,
  FORBIDDEN_MONEY_WORDS,
  INSTRUCTION,
  READ_ONLY_LOGISTICS,
  installFetch,
  instructionSummary,
  json,
  renderLogisticsApp,
} from './testHarness'

afterEach(() => {
  cleanup()
  // The chosen company outlives a case; the next one starts from the default.
  window.localStorage.clear()
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

describe('L-02 Yükleme Talimatları', () => {
  it('lists the company’s instructions with the status badge, links the detail, and shows no money word', async () => {
    const harness = installFetch({ onList: () => json({ items: [instructionSummary()], nextCursor: null }) })
    renderLogisticsApp('/lojistik/yukleme-talimatlari')
    await screen.findByTestId(`logistics-row-${INSTRUCTION}`)
    expect(screen.getByTestId(`logistics-row-status-${INSTRUCTION}`).textContent).toBe('Taslak')
    expect(screen.getByRole('link', { name: INSTRUCTION }).getAttribute('href')).toBe(`/lojistik/yukleme-talimatlari/${INSTRUCTION}`)
    expect(screen.getByRole('link', { name: INSTRUCTION_LIST_TEXT.newInstruction })).toBeTruthy()
    expect(screen.getByText(INSTRUCTION_LIST_TEXT.end)).toBeTruthy()
    const listCall = harness.logisticsCalls()[0]
    expect(listCall.url).toBe('/api/v1/logistics/loading-instructions?pageSize=50')
    for (const word of FORBIDDEN_MONEY_WORDS) expect(document.body.textContent).not.toContain(word)
  })

  it('the status filter is the server’s and restarts the list', async () => {
    const urls: string[] = []
    installFetch({
      onList: (url) => {
        urls.push(url)
        return json({ items: url.includes('status=Issued') ? [instructionSummary({ status: 'Issued' })] : [instructionSummary()], nextCursor: null })
      },
    })
    renderLogisticsApp('/lojistik/yukleme-talimatlari')
    await screen.findByTestId(`logistics-row-${INSTRUCTION}`)
    await userEvent.selectOptions(screen.getByLabelText(INSTRUCTION_LIST_TEXT.filter), 'Issued')
    await waitFor(() => expect(urls.at(-1)).toContain('status=Issued'))
    await waitFor(() => expect(screen.getByTestId(`logistics-row-status-${INSTRUCTION}`).textContent).toBe('Yükleme talimatı verildi'))
  })

  it('F-020: a cancelled instruction is a row like any other, shown as "İptal edildi", and the filter offers it', async () => {
    const urls: string[] = []
    const other = 'cccccccc-cccc-cccc-cccc-ccccccccccc2'
    installFetch({
      onList: (url) => {
        urls.push(url)
        return json({ items: [instructionSummary(), instructionSummary({ id: other, ...CANCELLED_INSTRUCTION })], nextCursor: null })
      },
    })
    renderLogisticsApp('/lojistik/yukleme-talimatlari')
    await screen.findByTestId(`logistics-row-${other}`)
    expect(screen.getByTestId(`logistics-row-status-${other}`).textContent).toBe('İptal edildi')
    expect(screen.getByTestId(`logistics-row-status-${INSTRUCTION}`).textContent).toBe('Taslak')
    await userEvent.selectOptions(screen.getByLabelText(INSTRUCTION_LIST_TEXT.filter), 'Cancelled')
    await waitFor(() => expect(urls.at(-1)).toContain('status=Cancelled'))
  })

  it('LOJ-D17: a cancelled row whose loaded goods have no unload weighing carries the "İndirme kaydı yok" mark; no other row does', async () => {
    const missing = 'cccccccc-cccc-cccc-cccc-ccccccccccc2'
    const recorded = 'cccccccc-cccc-cccc-cccc-ccccccccccc3'
    const notLoaded = 'cccccccc-cccc-cccc-cccc-ccccccccccc4'
    installFetch({
      onList: () => json({
        items: [
          instructionSummary(),
          instructionSummary({ id: missing, ...CANCELLED_INSTRUCTION, unloadRecord: 'Missing' }),
          instructionSummary({ id: recorded, ...CANCELLED_INSTRUCTION, unloadRecord: 'Recorded' }),
          instructionSummary({ id: notLoaded, ...CANCELLED_INSTRUCTION }),
        ],
        nextCursor: null,
      }),
    })
    renderLogisticsApp('/lojistik/yukleme-talimatlari')
    await screen.findByTestId(`logistics-row-${missing}`)
    expect(screen.getByTestId(`logistics-row-unload-missing-${missing}`).textContent).toBe(INSTRUCTION_LIST_TEXT.unloadMissing)
    // The cancel stays valid: the row is still "İptal edildi".
    expect(screen.getByTestId(`logistics-row-status-${missing}`).textContent).toBe('İptal edildi')
    for (const id of [INSTRUCTION, recorded, notLoaded]) expect(screen.queryByTestId(`logistics-row-unload-missing-${id}`)).toBeNull()
  })

  it('LOJ-D17: a live row carrying an unload mark is not shown as a list: the answer is refused whole', async () => {
    installFetch({ onList: () => json({ items: [instructionSummary({ status: 'Issued', unloadRecord: 'Missing' })], nextCursor: null }) })
    renderLogisticsApp('/lojistik/yukleme-talimatlari')
    await screen.findByText(/Beklenmeyen yanıt/)
    expect(screen.queryByTestId(`logistics-row-${INSTRUCTION}`)).toBeNull()
  })

  it('F-020: a Cancelled row without its cancel facts is not shown as a list: the answer is refused whole', async () => {
    installFetch({ onList: () => json({ items: [instructionSummary(), instructionSummary({ id: 'cccccccc-cccc-cccc-cccc-ccccccccccc2', status: 'Cancelled' })], nextCursor: null }) })
    renderLogisticsApp('/lojistik/yukleme-talimatlari')
    await screen.findByText(/Beklenmeyen yanıt/)
    expect(screen.queryByTestId(`logistics-row-${INSTRUCTION}`)).toBeNull()
  })

  it('an unknown status in one row is not shown as a list: the answer is refused whole', async () => {
    installFetch({ onList: () => json({ items: [instructionSummary(), instructionSummary({ id: 'cccccccc-cccc-cccc-cccc-ccccccccccc2', status: 'Voided' })], nextCursor: null }) })
    renderLogisticsApp('/lojistik/yukleme-talimatlari')
    await screen.findByText(/Beklenmeyen yanıt/)
    expect(screen.queryByTestId(`logistics-row-${INSTRUCTION}`)).toBeNull()
  })

  it('AG-006: an empty page with a cursor is not "no record"; the list goes on and says it is empty only at its end', async () => {
    const pages: Record<string, unknown> = {
      first: { items: [], nextCursor: 'c2' }, c2: { items: [], nextCursor: 'c3' }, c3: { items: [instructionSummary()], nextCursor: null },
    }
    installFetch({ onList: (url) => json(pages[new URL(url, 'http://x').searchParams.get('cursor') ?? 'first']) })
    renderLogisticsApp('/lojistik/yukleme-talimatlari')
    expect(await screen.findByText(NOTHING_YET_TEXT)).toBeTruthy()
    expect(screen.queryByText(/Kayıt yok/)).toBeNull()
    await userEvent.click(screen.getByRole('button', { name: INSTRUCTION_LIST_TEXT.loadMore }))
    await waitFor(() => expect(screen.getByRole('button', { name: INSTRUCTION_LIST_TEXT.loadMore }).hasAttribute('disabled')).toBe(false))
    expect(screen.getByText(NOTHING_YET_TEXT)).toBeTruthy()
    await userEvent.click(screen.getByRole('button', { name: INSTRUCTION_LIST_TEXT.loadMore }))
    await screen.findByTestId(`logistics-row-${INSTRUCTION}`)
    expect(screen.queryByText(NOTHING_YET_TEXT)).toBeNull()
  })

  it('AG-006: a list that ends without a row says "Kayıt yok"', async () => {
    installFetch({ onList: (url) => json({ items: [], nextCursor: url.includes('cursor=') ? null : 'c2' }) })
    renderLogisticsApp('/lojistik/yukleme-talimatlari')
    await userEvent.click(await screen.findByRole('button', { name: INSTRUCTION_LIST_TEXT.loadMore }))
    expect(await screen.findByText(/Kayıt yok/)).toBeTruthy()
    expect(screen.queryByRole('button', { name: INSTRUCTION_LIST_TEXT.loadMore })).toBeNull()
  })

  it('a failed next page keeps the rows shown and offers the same cursor again', async () => {
    let pages = 0
    installFetch({
      onList: (url) => {
        pages += 1
        if (!url.includes('cursor=')) return json({ items: [instructionSummary()], nextCursor: 'c2' })
        return pages === 2 ? json({ status: 503, title: 'Service Unavailable' }, 503) : json({ items: [instructionSummary({ id: 'cccccccc-cccc-cccc-cccc-ccccccccccc2' })], nextCursor: null })
      },
    })
    renderLogisticsApp('/lojistik/yukleme-talimatlari')
    await screen.findByTestId(`logistics-row-${INSTRUCTION}`)
    await userEvent.click(screen.getByRole('button', { name: INSTRUCTION_LIST_TEXT.loadMore }))
    await screen.findByText(INSTRUCTION_LIST_TEXT.nextPageFailed)
    expect(screen.getByTestId(`logistics-row-${INSTRUCTION}`)).toBeTruthy()
  })

  it('never adds a late next page of the previous status to the filtered list', async () => {
    const LATE = 'cccccccc-cccc-cccc-cccc-ccccccccccc2'
    let answerLate: (response: Response) => void = () => undefined
    const late = new Promise<Response>((resolve) => { answerLate = resolve })
    installFetch({
      onList: (url) => {
        if (url.includes('cursor=')) return late
        return url.includes('status=Issued')
          ? json({ items: [instructionSummary({ status: 'Issued' })], nextCursor: null })
          : json({ items: [instructionSummary()], nextCursor: 'c2' })
      },
    })
    renderLogisticsApp('/lojistik/yukleme-talimatlari')
    await userEvent.click(await screen.findByRole('button', { name: INSTRUCTION_LIST_TEXT.loadMore }))
    await userEvent.selectOptions(screen.getByLabelText(INSTRUCTION_LIST_TEXT.filter), 'Issued')
    await waitFor(() => expect(screen.getByTestId(`logistics-row-status-${INSTRUCTION}`).textContent).toBe('Yükleme talimatı verildi'))

    await act(async () => { answerLate(json({ items: [instructionSummary({ id: LATE })], nextCursor: 'c3' })) })
    expect(screen.queryByTestId(`logistics-row-${LATE}`)).toBeNull()
    expect(screen.getByText(INSTRUCTION_LIST_TEXT.end)).toBeTruthy()
  })

  it('loads the next page of the new status although a page of the previous one never answered', async () => {
    const NEXT = 'cccccccc-cccc-cccc-cccc-ccccccccccc3'
    installFetch({
      onList: (url) => {
        if (url.includes('cursor=issued-2')) return json({ items: [instructionSummary({ id: NEXT, status: 'Issued' })], nextCursor: null })
        if (url.includes('cursor=')) return new Promise<Response>(() => undefined)
        return url.includes('status=Issued')
          ? json({ items: [instructionSummary({ status: 'Issued' })], nextCursor: 'issued-2' })
          : json({ items: [instructionSummary()], nextCursor: 'c2' })
      },
    })
    renderLogisticsApp('/lojistik/yukleme-talimatlari')
    await userEvent.click(await screen.findByRole('button', { name: INSTRUCTION_LIST_TEXT.loadMore }))
    await userEvent.selectOptions(screen.getByLabelText(INSTRUCTION_LIST_TEXT.filter), 'Issued')
    await userEvent.click(await screen.findByRole('button', { name: INSTRUCTION_LIST_TEXT.loadMore }))
    expect(await screen.findByTestId(`logistics-row-${NEXT}`)).toBeTruthy()
  })

  it('a company switch shows only the new company, even when a page of the old one answers late', async () => {
    const LATE = 'cccccccc-cccc-cccc-cccc-ccccccccccc4'
    const OTHER = 'cccccccc-cccc-cccc-cccc-ccccccccccc5'
    let answerLate: (response: Response) => void = () => undefined
    const harness = installFetch({
      onList: (url, companyId) => {
        if (companyId === COMPANY_B) return json({ items: [instructionSummary({ id: OTHER, companyId: COMPANY_B })], nextCursor: null })
        if (url.includes('cursor=')) return new Promise<Response>((resolve) => { answerLate = resolve })
        return json({ items: [instructionSummary()], nextCursor: 'c2' })
      },
    })
    renderLogisticsApp('/lojistik/yukleme-talimatlari')
    await userEvent.click(await screen.findByRole('button', { name: INSTRUCTION_LIST_TEXT.loadMore }))
    await userEvent.selectOptions(screen.getByLabelText('Şirket'), COMPANY_B)
    await screen.findByTestId(`logistics-row-${OTHER}`)
    await act(async () => { answerLate(json({ items: [instructionSummary({ id: LATE })], nextCursor: 'c3' })) })

    expect(screen.queryByTestId(`logistics-row-${INSTRUCTION}`)).toBeNull()
    expect(screen.queryByTestId(`logistics-row-${LATE}`)).toBeNull()
    expect(screen.getByText(INSTRUCTION_LIST_TEXT.end)).toBeTruthy()
    const last = harness.logisticsCalls().at(-1)
    expect(last?.companyId).toBe(COMPANY_B)
    expect(last?.url).not.toContain('cursor=')
  })

  it('without the create grant there is no create link; without the list grant the route is closed', async () => {
    installFetch({ capabilities: READ_ONLY_LOGISTICS, onList: () => json({ items: [instructionSummary()], nextCursor: null }) })
    renderLogisticsApp('/lojistik/yukleme-talimatlari')
    await screen.findByTestId(`logistics-row-${INSTRUCTION}`)
    expect(screen.queryByRole('link', { name: INSTRUCTION_LIST_TEXT.newInstruction })).toBeNull()
    cleanup()
    vi.unstubAllGlobals()
    const harness = installFetch({ capabilities: [LOGISTICS_CAPABILITY.instructionsDetail] })
    renderLogisticsApp('/lojistik/yukleme-talimatlari')
    await waitFor(() => expect(harness.calls.some((call) => call.url.includes('/shell/capabilities'))).toBe(true))
    await waitFor(() => expect(screen.queryByRole('heading', { name: INSTRUCTION_LIST_TEXT.heading })).toBeNull())
    expect(harness.logisticsCalls()).toHaveLength(0)
  })
})
