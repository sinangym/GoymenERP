/**
 * MFG-02 order list — component/DOM tests through the real shell, gate and fence, over synthetic
 * fixtures. NOT real-API, real-SQL or browser acceptance (the `mfg` browser suite covers the round
 * trip), and never reported as such.
 */

import { afterEach, describe, expect, it, vi } from 'vitest'
import { act, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import {
  COMPANY_B,
  LIST_CAPABILITIES,
  ORDER,
  installFetch,
  json,
  orderList,
  orderSummary,
  problem,
  renderAt,
  requestsFor,
  type RecordedRequest,
} from './testHarness'
import { MANUFACTURING_CAPABILITY } from './capabilities'

const PATH = '/uretim/emirler'
const SECOND = 'd0000000-0000-4000-8000-00000000000b'

function stub(
  options: { pages?: Array<() => Response>; capabilities?: readonly string[] } = {},
): { recorded: RecordedRequest[] } {
  const pages = options.pages ?? [() => json(orderList())]
  let index = 0
  const recorded = installFetch({
    capabilities: options.capabilities ?? LIST_CAPABILITIES,
    respond: (url) => {
      if (!url.includes('/manufacturing/orders')) return undefined
      const respond = pages[Math.min(index, pages.length - 1)]
      index += 1
      return respond()
    },
  })
  return { recorded }
}

const lists = (recorded: RecordedRequest[]) => requestsFor(recorded, '/manufacturing/orders', 'GET')

afterEach(() => {
  vi.unstubAllGlobals()
})

describe('order list', () => {
  it('shows each order as the server summarised it, and no balance or label it does not carry', async () => {
    stub({
      pages: [
        () =>
          json(
            orderList([
              orderSummary({ target: { basis: 'GoodOutputMass', kg: '900' } }),
              orderSummary({
                orderId: SECOND,
                status: 'Closed',
                version: 6,
                plannedRollCount: 1,
                plannedInputKg: '1000.125',
                closedAtUtc: '2026-09-19T10:00:00.000Z',
              }),
            ]),
          ),
      ],
    })
    renderAt(PATH)

    const open = await screen.findByRole('row', { name: new RegExp(ORDER.slice(-8)) })
    expect(within(open).getByText('Açık')).toBeTruthy()
    expect(within(open).getByText('2000')).toBeTruthy()
    expect(within(open).getByText('İyi ürün kütlesi: 900 kg')).toBeTruthy()

    const closed = await screen.findByRole('row', { name: new RegExp(SECOND.slice(-8)) })
    expect(within(closed).getByText('Kapalı')).toBeTruthy()
    // The kilogram text is the server's, lossless and unrounded.
    expect(within(closed).getByText('1000.125')).toBeTruthy()
    expect(within(closed).getByText('Hedef yok')).toBeTruthy()

    // The list carries no balance, no difference and no label; the id is a labelled technical reference.
    expect(screen.queryByText(/Kütle farkı/)).toBeNull()
    expect(screen.queryByText(ORDER)).toBeNull()
    expect(screen.getByText(/etiketleri ürün\/etiket okumasıyla gelecek/)).toBeTruthy()
  })

  it('links one order for a holder of the order screen’s own capability', async () => {
    stub()
    renderAt(PATH)
    const link = await screen.findByRole('link', { name: new RegExp(ORDER.slice(-8)) })
    expect(link.getAttribute('href')).toBe(`/uretim/emir/${ORDER}`)
  })

  it('shows the row without a link when only the list is granted', async () => {
    stub({ capabilities: [MANUFACTURING_CAPABILITY.orderList] })
    renderAt(PATH)
    await screen.findByRole('row', { name: new RegExp(ORDER.slice(-8)) })
    expect(screen.queryByRole('link', { name: new RegExp(ORDER.slice(-8)) })).toBeNull()
  })

  it('shows exactly one in-list create action only for the plan-create capability', async () => {
    stub({ capabilities: [...LIST_CAPABILITIES, MANUFACTURING_CAPABILITY.planCreate] })
    renderAt(PATH)
    await screen.findByRole('row', { name: new RegExp(ORDER.slice(-8)) })
    const actions = screen.getAllByRole('link', { name: 'Yeni üretim planı' })
    expect(actions).toHaveLength(1)
    expect(actions[0].getAttribute('href')).toBe('/uretim/plan/yeni')
  })

  it('draws no create action when the plan-create capability is absent', async () => {
    stub()
    renderAt(PATH)
    await screen.findByRole('row', { name: new RegExp(ORDER.slice(-8)) })
    expect(screen.queryByRole('link', { name: 'Yeni üretim planı' })).toBeNull()
  })

  it('links to the plan list exactly once, only for the plan-list capability', async () => {
    stub({ capabilities: [...LIST_CAPABILITIES, MANUFACTURING_CAPABILITY.planList] })
    renderAt(PATH)
    await screen.findByRole('row', { name: new RegExp(ORDER.slice(-8)) })
    // The plan list has no sidebar entry: this in-list link is the only way to it from here.
    const links = screen.getAllByRole('link', { name: 'Üretim planları' })
    expect(links).toHaveLength(1)
    expect(links[0].getAttribute('href')).toBe('/uretim/planlar')
  })

  it('draws no plan-list link when the plan-list capability is absent', async () => {
    stub({ capabilities: [...LIST_CAPABILITIES, MANUFACTURING_CAPABILITY.planCreate] })
    renderAt(PATH)
    await screen.findByRole('row', { name: new RegExp(ORDER.slice(-8)) })
    // Holding plan create does not imply the list: the create link is there, the list link is not.
    expect(screen.getByRole('link', { name: 'Yeni üretim planı' })).toBeTruthy()
    expect(screen.queryByRole('link', { name: 'Üretim planları' })).toBeNull()
  })

  it('sends the server’s own cursor back unchanged and appends the next page once', async () => {
    const user = userEvent.setup()
    const { recorded } = stub({
      pages: [
        () => json(orderList([orderSummary()], 'CURSOR-1')),
        () => json(orderList([orderSummary({ orderId: SECOND })], null)),
      ],
    })
    renderAt(PATH)
    await screen.findByRole('row', { name: new RegExp(ORDER.slice(-8)) })

    await user.click(screen.getByRole('button', { name: 'Sonraki sayfayı yükle' }))
    await screen.findByRole('row', { name: new RegExp(SECOND.slice(-8)) })
    expect(await screen.findByText('Liste sonu.')).toBeTruthy()

    const second = lists(recorded)[1]
    expect(second.url).toContain('cursor=CURSOR-1')
    // The first row is still there, once.
    expect(screen.getAllByRole('row', { name: new RegExp(ORDER.slice(-8)) })).toHaveLength(1)
  })

  it('keeps the rows already shown when the next page fails, and retries the SAME cursor', async () => {
    const user = userEvent.setup()
    const { recorded } = stub({
      pages: [
        () => json(orderList([orderSummary()], 'CURSOR-1')),
        () => problem(503, { code: 'service_unavailable' }),
        () => json(orderList([orderSummary({ orderId: SECOND })], null)),
      ],
    })
    renderAt(PATH)
    await screen.findByRole('row', { name: new RegExp(ORDER.slice(-8)) })
    await user.click(screen.getByRole('button', { name: 'Sonraki sayfayı yükle' }))

    expect(await screen.findByText('Sonraki sayfa okunamadı; yukarıdaki satırlar yerinde kaldı.')).toBeTruthy()
    expect(screen.getByRole('row', { name: new RegExp(ORDER.slice(-8)) })).toBeTruthy()

    await user.click(screen.getByRole('button', { name: 'Tekrar dene' }))
    await screen.findByRole('row', { name: new RegExp(SECOND.slice(-8)) })
    const [, failed, retried] = lists(recorded)
    expect(retried.url).toBe(failed.url)
  })

  it('asks the server for the status it was given and starts the list again', async () => {
    const user = userEvent.setup()
    const { recorded } = stub({
      pages: [() => json(orderList([orderSummary()], 'CURSOR-1')), () => json(orderList([], null))],
    })
    renderAt(PATH)
    await screen.findByRole('row', { name: new RegExp(ORDER.slice(-8)) })

    await user.selectOptions(screen.getByLabelText('Durum'), 'Closed')
    await waitFor(() => expect(lists(recorded).length).toBeGreaterThan(1))
    const filtered = lists(recorded)[1]
    expect(filtered.url).toContain('status=Closed')
    // A filter restarts the list: the previous page's cursor is not carried over.
    expect(filtered.url).not.toContain('cursor=')
  })

  it('never adds a late next page of the previous status to the filtered list, and says nothing matched', async () => {
    const user = userEvent.setup()
    let answerLate: (response: Response) => void = () => undefined
    const late = new Promise<Response>((resolve) => { answerLate = resolve })
    installFetch({
      capabilities: LIST_CAPABILITIES,
      respond: (url) => {
        if (!url.includes('/manufacturing/orders')) return undefined
        if (url.includes('cursor=')) return late
        return json(url.includes('status=Closed') ? orderList([], null) : orderList([orderSummary()], 'CURSOR-1'))
      },
    })
    renderAt(PATH)
    await user.click(await screen.findByRole('button', { name: 'Sonraki sayfayı yükle' }))
    await user.selectOptions(screen.getByLabelText('Durum'), 'Closed')
    await waitFor(() => expect(document.querySelector('[data-state="empty-filtered"]')).toBeTruthy())

    await act(async () => { answerLate(json(orderList([orderSummary({ orderId: SECOND })], 'CURSOR-2'))) })
    expect(screen.queryByRole('row', { name: new RegExp(SECOND.slice(-8)) })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Sonraki sayfayı yükle' })).toBeNull()
  })

  it('loads the next page of the new status although a page of the previous one never answered', async () => {
    const user = userEvent.setup()
    installFetch({
      capabilities: LIST_CAPABILITIES,
      respond: (url) => {
        if (!url.includes('/manufacturing/orders')) return undefined
        if (url.includes('cursor=CLOSED-1')) return json(orderList([orderSummary({ orderId: SECOND, status: 'Closed', closedAtUtc: '2026-09-19T10:00:00.000Z' })], null))
        if (url.includes('cursor=')) return new Promise<Response>(() => undefined)
        return json(url.includes('status=Closed')
          ? orderList([orderSummary({ status: 'Closed', closedAtUtc: '2026-09-19T10:00:00.000Z' })], 'CLOSED-1')
          : orderList([orderSummary()], 'CURSOR-1'))
      },
    })
    renderAt(PATH)
    await user.click(await screen.findByRole('button', { name: 'Sonraki sayfayı yükle' }))
    await user.selectOptions(screen.getByLabelText('Durum'), 'Closed')
    await user.click(await screen.findByRole('button', { name: 'Sonraki sayfayı yükle' }))
    expect(await screen.findByRole('row', { name: new RegExp(SECOND.slice(-8)) })).toBeTruthy()
  })

  it('a company switch shows only the new company, even when a page of the old one answers late', async () => {
    const OTHER = 'd0000000-0000-4000-8000-00000000000c'
    const user = userEvent.setup()
    let answerLate: (response: Response) => void = () => undefined
    const recorded = installFetch({
      capabilities: LIST_CAPABILITIES,
      respond: (url, init) => {
        if (!url.includes('/manufacturing/orders')) return undefined
        if ((init?.headers as Record<string, string> | undefined)?.['X-Company-Id'] === COMPANY_B) return json(orderList([orderSummary({ orderId: OTHER })], null))
        if (url.includes('cursor=')) return new Promise<Response>((resolve) => { answerLate = resolve })
        return json(orderList([orderSummary()], 'CURSOR-1'))
      },
    })
    renderAt(PATH)
    await user.click(await screen.findByRole('button', { name: 'Sonraki sayfayı yükle' }))
    await user.selectOptions(screen.getByLabelText('Şirket'), COMPANY_B)
    await screen.findByRole('row', { name: new RegExp(OTHER.slice(-8)) })
    await act(async () => { answerLate(json(orderList([orderSummary({ orderId: SECOND })], 'CURSOR-2'))) })

    expect(screen.queryByRole('row', { name: new RegExp(ORDER.slice(-8)) })).toBeNull()
    expect(screen.queryByRole('row', { name: new RegExp(SECOND.slice(-8)) })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Sonraki sayfayı yükle' })).toBeNull()
    expect(lists(recorded).at(-1)?.url).not.toContain('cursor=')
  })

  it('says so when the company has no order', async () => {
    stub({ pages: [() => json(orderList([], null))] })
    renderAt(PATH)
    expect(await screen.findByText('Bu görünümde henüz kayıt yok.')).toBeTruthy()
  })

  it('shows no table at all when the answer does not match the contract', async () => {
    stub({ pages: [() => json({ orders: [{ orderId: 'not-a-guid' }], nextCursor: null })] })
    renderAt(PATH)
    // Fail closed: a body that does not match the contract is not half-shown. The block is matched by its
    // own state attribute, because its title text is rendered beside the subject in one paragraph.
    await waitFor(() => expect(document.querySelector('[data-state="malformed-response"]')).not.toBeNull())
    expect(screen.queryByRole('table')).toBeNull()
  })
})
