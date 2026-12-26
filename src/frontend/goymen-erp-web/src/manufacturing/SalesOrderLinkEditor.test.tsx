import { afterEach, describe, expect, it, vi } from 'vitest'
import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MANUFACTURING_CAPABILITY } from './capabilities'
import { changePlanSalesOrderLink } from './planCommandApi'
import { SALES_ORDER_LINK_TEXT as T, salesOrderLinkFailureText } from './salesOrderLinkText'
import { APPROVER, COMPANY_A, PLAN, installFetch, json, plan, problem, renderAt, requestsFor } from './testHarness'
import { SALES_CAPABILITY } from '../sales/capabilities'
import { SALES_READ_CONTRACT_HEADER, SALES_READ_CONTRACT_PARTY_DISPLAY } from '../sales/contract'
import listResponse from '../sales/examples/list-response.json'
import detailResponse from '../sales/examples/detail-response.json'

// SENTETIK: Sales' own example answers, moved to the harness company and approved.
const PARTY = {
  partyId: listResponse.items[0].partyId, code: 'SEN-1', legalName: 'Sentetik Müşteri', tradeName: null,
}
const APPROVED = { ...listResponse.items[0], companyId: COMPANY_A, approvalState: 'Approved' }
const ORDER_ID = APPROVED.id
const LINE_ID = detailResponse.lines[0].lineId
const OTHER_LINE = '66666666-6666-6666-6666-666666666667'
const LIST = { items: [{ ...APPROVED, partyDisplay: PARTY }], nextCursor: null }
const DETAIL = {
  ...detailResponse,
  draft: APPROVED,
  approval: {
    submittedBy: 'SENTETIK-1', submittedAtUtc: '2026-09-13T10:00:00Z', decidedBy: 'SENTETIK-2',
    decidedAtUtc: '2026-09-13T11:00:00Z', rejectionReason: null,
  },
  partyDisplay: PARTY,
}
const SALES = [SALES_CAPABILITY.draftsList, SALES_CAPABILITY.draftsDetail]
const EDIT = [MANUFACTURING_CAPABILITY.planDetail, MANUFACTURING_CAPABILITY.planEdit]

const link = (salesOrderLineId = LINE_ID) => ({
  salesOrderId: ORDER_ID,
  salesOrderLineId,
  customerPartyId: PARTY.partyId,
  customerAccountId: APPROVED.companyAccountId,
  productId: detailResponse.lines[0].productId,
  lineRevision: 0,
  linkedBy: APPROVER,
  linkedAtUtc: '2026-12-22T09:00:00Z',
})

const salesHeaders = { [SALES_READ_CONTRACT_HEADER]: SALES_READ_CONTRACT_PARTY_DISPLAY }

function install(options: {
  readonly capabilities: readonly string[]
  readonly read: () => unknown
  readonly write?: (body: unknown) => Response
  readonly list?: () => Response
}) {
  return installFetch({
    capabilities: [...options.capabilities],
    respond: (url, init) => {
      if (url.endsWith(`/manufacturing/plans/${PLAN}`) && init?.method !== 'POST') return json(options.read())
      if (url.endsWith(`/manufacturing/plans/${PLAN}/sales-order-link`) && init?.method === 'POST') {
        return options.write?.(JSON.parse(init.body as string))
      }
      if (url.includes(`/sales/drafts/${ORDER_ID}`)) return json(DETAIL, 200, salesHeaders)
      if (url.includes('/sales/drafts?')) return options.list?.() ?? json(LIST, 200, salesHeaders)
      return undefined
    },
  })
}

const linkRequests = (recorded: Parameters<typeof requestsFor>[0]) =>
  requestsFor(recorded, `/manufacturing/plans/${PLAN}/sales-order-link`, 'POST')

async function pickLine(user: ReturnType<typeof userEvent.setup>, opener: string) {
  await user.click(await screen.findByRole('button', { name: opener }))
  await user.selectOptions(await screen.findByLabelText(T.order), ORDER_ID)
  await user.selectOptions(await screen.findByLabelText(T.line), LINE_ID)
}

afterEach(() => {
  vi.unstubAllGlobals()
})

describe('AG-041 plan sales order link', () => {
  it('shows the stored link to a reader and draws no link control without the edit capability', async () => {
    install({ capabilities: [MANUFACTURING_CAPABILITY.planDetail, ...SALES], read: () => plan({ salesOrderLink: link(), salesOrderLinkRevision: 1 }) })
    renderAt(`/uretim/plan/${PLAN}`)

    expect(await screen.findByText(LINE_ID)).toBeTruthy()
    for (const name of [T.link, T.move, T.remove]) expect(screen.queryByRole('button', { name })).toBeNull()
  })

  it('links the chosen line of an approved order with the versions it read, then shows the re-read link', async () => {
    const user = userEvent.setup()
    let stored = plan({ version: 2 })
    const recorded = install({
      capabilities: [...EDIT, ...SALES],
      read: () => stored,
      write: () => {
        stored = plan({ version: 2, salesOrderLink: link(), salesOrderLinkRevision: 1 })
        return json(stored)
      },
    })
    renderAt(`/uretim/plan/${PLAN}`)

    await pickLine(user, T.link)
    await user.click(screen.getByRole('button', { name: T.save }))

    expect(await screen.findByText(T.linkedRefreshed)).toBeTruthy()
    expect(screen.getByText(LINE_ID)).toBeTruthy()
    const sent = linkRequests(recorded)
    expect(sent).toHaveLength(1)
    expect(sent[0].headers['Idempotency-Key']).toMatch(/^[0-9a-f-]{36}$/i)
    expect(sent[0].body).toEqual({
      expectedVersion: 2, expectedLinkRevision: 0, salesOrderId: ORDER_ID, salesOrderLineId: LINE_ID,
    })
    expect(recorded.some((request) => request.url.includes('approvalState=Approved'))).toBe(true)
  })

  it('removes the link by sending neither id, also without the Sales read', async () => {
    const user = userEvent.setup()
    let stored = plan({ salesOrderLink: link(), salesOrderLinkRevision: 1 })
    const recorded = install({
      capabilities: EDIT,
      read: () => stored,
      write: () => {
        stored = plan({ salesOrderLinkRevision: 2 })
        return json(stored)
      },
    })
    renderAt(`/uretim/plan/${PLAN}`)

    await user.click(await screen.findByRole('button', { name: T.remove }))

    expect(await screen.findByText(T.removedRefreshed)).toBeTruthy()
    expect(screen.getByText('Bağlı sipariş satırı yok')).toBeTruthy()
    expect(screen.getByText(T.noOrderAccess)).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.link })).toBeNull()
    expect(linkRequests(recorded)[0].body).toEqual({
      expectedVersion: 1, expectedLinkRevision: 1, salesOrderId: null, salesOrderLineId: null,
    })
  })

  it('warns about a moved link, records nothing and shows the link the other user made', async () => {
    const user = userEvent.setup()
    let stored = plan()
    const recorded = install({
      capabilities: [...EDIT, ...SALES],
      read: () => stored,
      write: () => {
        stored = plan({ salesOrderLink: link(OTHER_LINE), salesOrderLinkRevision: 1 })
        return problem(409, { code: 'manufacturing_plan_sales_order_link_changed' })
      },
    })
    renderAt(`/uretim/plan/${PLAN}`)

    await pickLine(user, T.link)
    await user.click(screen.getByRole('button', { name: T.save }))

    const warning = await screen.findByText((text) =>
      text.includes(salesOrderLinkFailureText(409, 'manufacturing_plan_sales_order_link_changed')))
    expect(warning.getAttribute('role')).toBe('alert')
    expect(await screen.findByText(OTHER_LINE)).toBeTruthy()
    expect(linkRequests(recorded)).toHaveLength(1)
  })

  it('re-sends an unknown link change with the same key and body', async () => {
    const user = userEvent.setup()
    let stored = plan()
    let attempts = 0
    const recorded = install({
      capabilities: [...EDIT, ...SALES],
      read: () => stored,
      write: () => {
        attempts += 1
        if (attempts === 1) throw new TypeError('connection lost')
        stored = plan({ salesOrderLink: link(), salesOrderLinkRevision: 1 })
        return json(stored, 200, { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'corr-link-1' })
      },
    })
    renderAt(`/uretim/plan/${PLAN}`)

    await pickLine(user, T.link)
    await user.click(screen.getByRole('button', { name: T.save }))
    expect(await screen.findByText(T.unknown)).toBeTruthy()
    await user.click(screen.getByRole('button', { name: 'Aynı isteği yeniden gönder' }))

    expect(await screen.findByText(T.linkedRefreshed)).toBeTruthy()
    const [first, second] = linkRequests(recorded)
    expect([second.headers['Idempotency-Key'], second.body]).toEqual([first.headers['Idempotency-Key'], first.body])
  })

  it('keeps the save closed for the line already linked', async () => {
    const user = userEvent.setup()
    install({ capabilities: [...EDIT, ...SALES], read: () => plan({ salesOrderLink: link(), salesOrderLinkRevision: 1 }) })
    renderAt(`/uretim/plan/${PLAN}`)

    await pickLine(user, T.move)
    expect(screen.getByText(T.unchanged)).toBeTruthy()
    expect((screen.getByRole('button', { name: T.save }) as HTMLButtonElement).disabled).toBe(true)
  })

  it.each([
    ['an empty list', () => json({ items: [], nextCursor: null }, 200, salesHeaders), T.noOrders],
    ['a cancelled order only', () => json({ ...LIST, items: [{ ...LIST.items[0], state: 'Cancelled' }] }, 200, salesHeaders), T.noOrders],
    ['an unavailable list', () => problem(503), 'Tekrar dene'],
    ['a malformed list', () => json({ items: 'x' }, 200, salesHeaders), 'Tekrar dene'],
  ])('says so for %s and offers no order', async (_case, list, text) => {
    const user = userEvent.setup()
    install({ capabilities: [...EDIT, ...SALES], read: () => plan(), list })
    renderAt(`/uretim/plan/${PLAN}`)

    await user.click(await screen.findByRole('button', { name: T.link }))
    expect(await screen.findByText(text)).toBeTruthy()
    expect(screen.queryByLabelText(T.order)).toBeNull()
  })

  it('draws no link control on a cancelled plan', async () => {
    install({
      capabilities: [...EDIT, ...SALES],
      read: () => plan({
        status: 'Cancelled', version: 2,
        cancellation: { reason: 'Vazgecildi', cancelledByUserId: APPROVER, cancelledAtUtc: '2026-11-12T09:00:00Z' },
      }),
    })
    renderAt(`/uretim/plan/${PLAN}`)

    expect(await screen.findByText('Bağlı sipariş satırı yok')).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.link })).toBeNull()
  })

  it('names every refusal the endpoint declares', () => {
    for (const code of [
      'manufacturing_plan_cancelled', 'manufacturing_plan_sales_order_link_order_closed',
      'manufacturing_plan_sales_order_link_no_change', 'manufacturing_plan_sales_order_party_mismatch',
      'manufacturing_plan_sales_order_line_not_approved', 'manufacturing_plan_sales_order_line_not_found',
      'manufacturing_plan_customer_goods_require_subcontract_order',
    ]) expect(salesOrderLinkFailureText(422, code)).not.toContain(code)
  })

  it.each([
    ['a moved plan version', { version: 2, salesOrderLink: link(), salesOrderLinkRevision: 1 }],
    ['an unmoved link revision', { salesOrderLink: link(), salesOrderLinkRevision: 2 }],
    ['another line', { salesOrderLink: link(OTHER_LINE), salesOrderLinkRevision: 1 }],
    ['no link', { salesOrderLink: null, salesOrderLinkRevision: 1 }],
  ])('treats an answer with %s as unknown, never applied', async (_case, overrides) => {
    vi.stubGlobal('fetch', vi.fn(async () => json(plan(overrides))))
    expect(await changePlanSalesOrderLink(COMPANY_A, PLAN, {
      kind: 'sales-order-link', idempotencyKey: '30000000-0000-4000-8000-0000000000e1', expectedVersion: 1,
      expectedLinkRevision: 0, line: { salesOrderId: ORDER_ID, salesOrderLineId: LINE_ID },
    })).toEqual({ type: 'unknown', reason: 'undecodable' })
  })
})
