/**
 * WP13 — "PDF indir" on the purchase order detail: the server-rendered PDF is saved under the server's file name; loading,
 * forbidden, not found, changed, too large and failed are told apart; nothing is saved from an answer that is not a PDF.
 * Component evidence with SENTETIK data (the real round trip is the backend's HTTP acceptance).
 */

import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { PurchaseOrderPdfAction } from './PurchaseOrderPdfAction'
import { purchaseOrderPdfPath } from './purchaseOrderPdf'
import { PURCHASE_ORDER_PDF_TEXT as T } from './purchaseOrderDetailText'

const security = vi.hoisted(() => ({ capture: vi.fn(() => ({ token: 'SENTETIK' })), report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => security }))

const ORDER = '11111111-1111-4111-8111-111111111111'
const COMPANY = '22222222-2222-4222-8222-222222222222'
const FILE_NAME = 'Satın_Alma_Siparişi_PO-2026-000042_SENTETIK.pdf'
const DISPOSITION = `attachment; filename=Sat_n_Alma.pdf; filename*=UTF-8''${encodeURIComponent(FILE_NAME)}`

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
  security.report.mockClear()
})

function deferred<T>() {
  let resolve!: (value: T) => void
  const promise = new Promise<T>((done) => { resolve = done })
  return { promise, resolve }
}

const json = (body: unknown, status: number) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/problem+json' } })

function pdf(headers: Record<string, string> = { 'Content-Disposition': DISPOSITION }) {
  return new Response(new Uint8Array([0x25, 0x50, 0x44, 0x46, 0x2d, 0x31]), {
    status: 200,
    headers: { 'Content-Type': 'application/pdf', ...headers },
  })
}

/** Captures what would be saved: the object URL's blob and the anchor's download name; nothing navigates. */
function captureSaves() {
  const createObjectURL = vi.fn((_blob: Blob) => 'blob:purchase-order-pdf')
  const revokeObjectURL = vi.fn()
  vi.stubGlobal('URL', Object.assign(URL, { createObjectURL, revokeObjectURL }))
  const downloads: string[] = []
  vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) {
    downloads.push(this.download)
  })
  return { createObjectURL, downloads }
}

function renderAction(documentNumber: string | null = 'PO-2026-000042') {
  return render(<PurchaseOrderPdfAction orderId={ORDER} companyId={COMPANY} documentNumber={documentNumber} />)
}

describe('WP13 purchase order PDF action', () => {
  it('is busy while the server renders, then saves the PDF under the server file name and says so', async () => {
    const saves = captureSaves()
    const answer = deferred<Response>()
    const fetchMock = vi.fn(async (_input: RequestInfo | URL, _init?: RequestInit) => answer.promise)
    vi.stubGlobal('fetch', fetchMock)
    renderAction()

    await userEvent.click(screen.getByRole('button', { name: T.download }))

    const busy = screen.getByRole('button', { name: T.preparing })
    expect(busy.hasAttribute('disabled')).toBe(true)
    expect(busy.getAttribute('aria-busy')).toBe('true')
    expect(screen.getByRole('status').textContent).toBe(T.preparing)
    expect(fetchMock).toHaveBeenCalledTimes(1)
    const [input, init] = fetchMock.mock.calls[0]
    expect(String(input)).toBe(`/api/v1${purchaseOrderPdfPath(ORDER)}`)
    expect(String(input)).toBe(`/api/v1/purchasing/orders/${ORDER}/pdf`)
    expect(init?.method ?? 'GET').toBe('GET')
    expect(init?.headers).toMatchObject({ 'X-Company-Id': COMPANY })

    answer.resolve(pdf())

    await waitFor(() => expect(screen.getByRole('status').textContent).toBe(T.saved(FILE_NAME)))
    expect(saves.downloads).toEqual([FILE_NAME])
    expect(saves.createObjectURL.mock.calls[0][0].size).toBe(6)
    expect(screen.getByRole('button', { name: T.download }).hasAttribute('disabled')).toBe(false)
    expect(screen.queryByRole('alert')).toBeNull()
  })

  it.each([
    [403, null, T.forbidden, false],
    [404, null, T.notFound, false],
    [409, null, T.changed, true],
    [422, 'purchase_order_pdf_too_large', T.tooLarge, false],
    [422, 'something_else', T.failed, true],
    [503, null, T.failed, true],
    [500, 'internal_error', T.failed, true],
  ])('a %i (%s) is told as its own problem, nothing is saved, and only a passing one offers a retry', async (status, code, message, retryable) => {
    const saves = captureSaves()
    vi.stubGlobal('fetch', vi.fn(async () => json(code === null ? { status } : { status, code }, status)))
    renderAction()

    await userEvent.click(screen.getByRole('button', { name: T.download }))

    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toContain(message)
    expect(within(alert).queryByRole('button', { name: T.retry }) !== null).toBe(retryable)
    expect(saves.createObjectURL).not.toHaveBeenCalled()
    expect(saves.downloads).toEqual([])
    expect(security.report).toHaveBeenCalledTimes(status === 403 ? 1 : 0)
  })

  it('a 401 is reported to the shell and saves nothing', async () => {
    const saves = captureSaves()
    vi.stubGlobal('fetch', vi.fn(async () => json({ status: 401, code: 'authentication_required' }, 401)))
    renderAction()

    await userEvent.click(screen.getByRole('button', { name: T.download }))

    expect((await screen.findByRole('alert')).textContent).toContain(T.failed)
    expect(security.report).toHaveBeenCalledWith(401, { token: 'SENTETIK' })
    expect(saves.downloads).toEqual([])
  })

  it('a changed order is fetched again on retry and then saved', async () => {
    const saves = captureSaves()
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(json({ status: 409 }, 409))
      .mockResolvedValueOnce(pdf())
    vi.stubGlobal('fetch', fetchMock)
    renderAction()

    await userEvent.click(screen.getByRole('button', { name: T.download }))
    await userEvent.click(within(await screen.findByRole('alert')).getByRole('button', { name: T.retry }))

    await waitFor(() => expect(saves.downloads).toEqual([FILE_NAME]))
    expect(fetchMock).toHaveBeenCalledTimes(2)
    expect(screen.queryByRole('alert')).toBeNull()
  })

  it('no answer, or a 200 that is not a PDF, is a failure and saves nothing', async () => {
    const saves = captureSaves()
    vi.stubGlobal('fetch', vi.fn(async () => { throw new TypeError('Failed to fetch') }))
    renderAction()
    await userEvent.click(screen.getByRole('button', { name: T.download }))
    expect((await screen.findByRole('alert')).textContent).toContain(T.failed)
    cleanup()

    vi.stubGlobal('fetch', vi.fn(async () => new Response('<html></html>', { status: 200, headers: { 'Content-Type': 'text/html' } })))
    renderAction()
    await userEvent.click(screen.getByRole('button', { name: T.download }))
    expect((await screen.findByRole('alert')).textContent).toContain(T.failed)
    expect(saves.createObjectURL).not.toHaveBeenCalled()
  })

  it('without a server file name the order number names the file', async () => {
    const saves = captureSaves()
    vi.stubGlobal('fetch', vi.fn(async () => pdf({})))
    renderAction()

    await userEvent.click(screen.getByRole('button', { name: T.download }))

    await waitFor(() => expect(saves.downloads).toEqual([T.fallbackFileName('PO-2026-000042')]))
  })

  it('leaving the page abandons the read: the request is aborted and nothing is saved', async () => {
    const saves = captureSaves()
    let signal: AbortSignal | undefined
    const answer = deferred<Response>()
    vi.stubGlobal('fetch', vi.fn(async (_input: RequestInfo | URL, init?: RequestInit) => {
      signal = init?.signal ?? undefined
      return answer.promise
    }))
    const view = renderAction()

    await userEvent.click(screen.getByRole('button', { name: T.download }))
    view.unmount()
    answer.resolve(pdf())
    await Promise.resolve()

    expect(signal?.aborted).toBe(true)
    expect(saves.createObjectURL).not.toHaveBeenCalled()
  })
})

describe('WP13 purchase order PDF route against the published contract', () => {
  const nodeProcess = (globalThis as unknown as {
    readonly process: { readonly cwd: () => string; readonly getBuiltinModule: (name: string) => unknown }
  }).process
  const fs = nodeProcess.getBuiltinModule('node:fs') as { readFileSync(path: string, encoding: 'utf8'): string }
  const path = nodeProcess.getBuiltinModule('node:path') as { resolve(...segments: string[]): string }
  const spec = JSON.parse(fs.readFileSync(path.resolve(nodeProcess.cwd(), '../../../contracts/openapi/goymen-erp-v1.json'), 'utf8')) as {
    readonly paths: Record<string, Record<string, {
      readonly operationId: string
      readonly responses: Record<string, { readonly content?: Record<string, unknown>; readonly 'x-erp-problem-codes'?: readonly string[] }>
    }>>
  }

  it('calls the declared GET, which answers a PDF and names the too-large refusal this screen tells apart', () => {
    const operation = spec.paths[`/api/v1${purchaseOrderPdfPath('{id}').replace(encodeURIComponent('{id}'), '{id}')}`]?.get
    expect(operation?.operationId).toBe('GetPurchaseOrderPdfV1')
    expect(Object.keys(operation?.responses['200'].content ?? {})).toEqual(['application/pdf'])
    expect(operation?.responses['422']['x-erp-problem-codes']).toEqual(['purchase_order_pdf_too_large'])
    expect(Object.keys(operation?.responses ?? {}).sort()).toEqual(['200', '401', '403', '404', '409', '422', '500', '503'])
  })
})
