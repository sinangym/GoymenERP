import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ExportButton } from './ExportButton'
import { LIST_EXPORT_TEXT as T } from './listExport'

vi.mock('../shell/shellContext', () => ({ useShellState: () => ({}) }))
vi.mock('../shell/shellState', () => ({ contextKey: () => null, contextKeyString: () => '' }))
const boundary = vi.hoisted(() => ({ capture: vi.fn(() => 'SENTETIK-boundary'), report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => boundary }))
const save = vi.hoisted(() => vi.fn())
vi.mock('../sales/orderPdf', async (original) => ({ ...(await original<object>()), saveOrderPdf: save }))

const COMPANY = '58000000-0000-4000-8000-000000000001'
const SPREADSHEET = 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet'
const show = (filters = 'q=SENTETIK&kind=1') =>
  render(<ExportButton companyId={COMPANY} path="/counterparties/export" filters={new URLSearchParams(filters)} />)
const press = () => fireEvent.click(screen.getByRole('button'))
const file = (type = SPREADSHEET) => new Response('SENTETIK', {
  status: 200, headers: { 'Content-Type': type, 'Content-Disposition': 'attachment; filename=cariler-1.xlsx' },
})

beforeEach(() => { vi.stubGlobal('fetch', vi.fn()) })
afterEach(() => { cleanup(); vi.unstubAllGlobals(); vi.clearAllMocks() })

describe('ExportButton (AG-039)', () => {
  it('sends the filters of the list with the company and saves the file under the server name', async () => {
    vi.mocked(fetch).mockResolvedValue(file())
    show()
    press()
    expect(await screen.findByText(T.saved('cariler-1.xlsx'))).toBeTruthy()
    const [url, init] = vi.mocked(fetch).mock.calls[0]
    expect(String(url)).toMatch(/\/counterparties\/export\?q=SENTETIK&kind=1&format=xlsx$/)
    expect(init).toMatchObject({ method: 'POST', headers: { 'X-Company-Id': COMPANY } })
    expect(save).toHaveBeenCalledExactlyOnceWith(expect.anything(), 'cariler-1.xlsx')
  })

  it.each([
    [403, null, T.forbidden], [401, null, T.signedOut], [422, 'list_export_too_large', T.tooLarge], [422, 'other', T.failed], [503, null, T.failed],
  ])('shows refusal %i (%s) in words, reports it to the boundary and saves nothing', async (status, code, text) => {
    vi.mocked(fetch).mockResolvedValue(new Response(code === null ? null : JSON.stringify({ code }), { status }))
    show()
    press()
    expect(await screen.findByText(text)).toBeTruthy()
    expect(boundary.report).toHaveBeenCalledWith(status, 'SENTETIK-boundary')
    expect(save).not.toHaveBeenCalled()
  })

  it('says a list\'s own row limit for the too-large refusal when the list gives one, and the general words otherwise', async () => {
    const own = 'SENTETIK: bu liste tek dosyada en çok 200 satır verir; süzün.'
    vi.mocked(fetch).mockResolvedValue(new Response(JSON.stringify({ code: 'list_export_too_large' }), { status: 422 }))
    render(<ExportButton companyId={COMPANY} path="/sales/customer-returns/export" filters={new URLSearchParams()} tooLargeMessage={own} />)
    press()
    expect(await screen.findByText(own)).toBeTruthy()
    vi.mocked(fetch).mockResolvedValue(new Response(JSON.stringify({ code: 'other' }), { status: 422 }))
    press()
    expect(await screen.findByText(T.failed)).toBeTruthy()
  })

  it('does not save an answer that is not the spreadsheet, and says so when no answer arrives', async () => {
    vi.mocked(fetch).mockResolvedValueOnce(file('text/html')).mockRejectedValueOnce(new Error('SENTETIK'))
    show()
    press()
    expect(await screen.findByText(T.failed)).toBeTruthy()
    press()
    await waitFor(() => expect(fetch).toHaveBeenCalledTimes(2))
    expect(await screen.findByText(T.failed)).toBeTruthy()
    expect(save).not.toHaveBeenCalled()
  })

  it('asks once while a file is being prepared and drops it when the list is left', async () => {
    let answer: (response: Response) => void = () => {}
    vi.mocked(fetch).mockReturnValue(new Promise((resolve) => { answer = resolve }))
    const view = show()
    press()
    expect(screen.getByRole('button', { name: T.busy }).hasAttribute('disabled')).toBe(true)
    press()
    expect(fetch).toHaveBeenCalledTimes(1)
    view.unmount()
    expect(vi.mocked(fetch).mock.calls[0][1]?.signal?.aborted).toBe(true)
    answer(file())
    await Promise.resolve()
    await new Promise((resolve) => setTimeout(resolve, 0))
    expect(save).not.toHaveBeenCalled()
  })
})
