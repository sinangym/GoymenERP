import { fireEvent, render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { CustomerReturnSendBacks } from './CustomerReturnSendBacks'
import { decodeSendBackList } from './customerReturnSendBackApi'
import { CUSTOMER_RETURN_SEND_BACK_TEXT as T } from './logisticsText'

const companyId = '11111111-1111-1111-1111-111111111111'
const returnId = '22222222-2222-2222-2222-222222222222'
const list = { customerReturnId: returnId, returnStatus: 'Rejected', returnQuantity: '40', unit: 'Kilogram', sentBackQuantity: '0',
  returnPieceCount: null, documents: [] }
const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status })

describe('CustomerReturnSendBacks', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('records a departure and repeats an unconfirmed one with the same key and body', async () => {
    const fetch = vi.fn()
      .mockResolvedValueOnce(json(200, list))
      .mockResolvedValueOnce(json(503, {}))
      .mockResolvedValueOnce(json(201, {}))
      .mockResolvedValueOnce(json(200, { ...list, sentBackQuantity: '25' }))
    vi.stubGlobal('fetch', fetch)
    render(<CustomerReturnSendBacks companyId={companyId} customerReturnId={returnId} />)
    fireEvent.click(screen.getByRole('button', { name: T.open }))
    fireEvent.change(await screen.findByLabelText(T.quantity(T.kilogram)), { target: { value: '25' } })
    fireEvent.change(screen.getByLabelText(T.reason), { target: { value: 'SENTETIK neden' } })
    fireEvent.change(screen.getByLabelText(T.occurredAt), { target: { value: '2026-12-20T10:00' } })
    fireEvent.click(screen.getByRole('button', { name: T.submit }))
    fireEvent.click(await screen.findByRole('button', { name: T.retry }))

    expect(await screen.findByText(T.saved)).toBeTruthy()
    expect(await screen.findByText(T.totals('40', '25', T.kilogram))).toBeTruthy()
    const [, first] = fetch.mock.calls[1]
    const [, second] = fetch.mock.calls[2]
    expect(second.body).toBe(first.body)
    expect(second.headers['Idempotency-Key']).toBe(first.headers['Idempotency-Key'])
  })

  it.each([['12.500', '5', 'quantity'], ['1.250', '5', 'quantity'], ['5', '12.500', 'measuredKg'], ['5', '1.250', 'measuredKg']])(
    'never sends an ambiguous number (%s, %s)', async (quantity, measured, field) => {
      const fetch = vi.fn().mockResolvedValueOnce(json(200, { ...list, returnStatus: 'Approved', unit: 'Piece' })).mockResolvedValue(json(201, {}))
      vi.stubGlobal('fetch', fetch)
      render(<CustomerReturnSendBacks companyId={companyId} customerReturnId={returnId} />)
      fireEvent.click(screen.getByRole('button', { name: T.open }))
      const amount = await screen.findByLabelText(T.quantity(T.piece))
      fireEvent.change(amount, { target: { value: quantity } })
      fireEvent.change(screen.getByLabelText(T.measuredKg), { target: { value: measured } })
      fireEvent.change(screen.getByLabelText(T.reason), { target: { value: 'SENTETIK neden' } })
      fireEvent.change(screen.getByLabelText(T.occurredAt), { target: { value: '2026-12-20T10:00' } })
      fireEvent.click(screen.getByRole('button', { name: T.submit }))
      expect((await screen.findByRole('alert')).textContent).toBe(`${field === 'quantity' ? T.quantity(T.piece) : T.measuredKg}: ${T.numberAmbiguous}`)
      expect(fetch).toHaveBeenCalledTimes(1)

      // The same number written the Turkish way without the dot goes out exactly as meant.
      fireEvent.change(field === 'quantity' ? amount : screen.getByLabelText(T.measuredKg), { target: { value: '12500,5' } })
      fireEvent.click(screen.getByRole('button', { name: T.submit }))
      expect(await screen.findByText(T.saved)).toBeTruthy()
      expect(JSON.parse(fetch.mock.calls[1][1].body)).toMatchObject(field === 'quantity' ? { quantity: '12500.5', measuredKg: '5' }
        : { quantity: '5', measuredKg: '12500.5' })
    })

  it.each([401, 403, 423])('keeps the key of an unconfirmed departure when its repeat is answered %d', async (status) => {
    const fetch = vi.fn()
      .mockResolvedValueOnce(json(200, list))
      .mockRejectedValueOnce(new TypeError('SENTETIK'))
      .mockResolvedValueOnce(json(status, { code: 'SENTETIK' }))
      .mockResolvedValueOnce(json(201, {}))
      .mockResolvedValueOnce(json(200, { ...list, sentBackQuantity: '10' }))
    vi.stubGlobal('fetch', fetch)
    render(<CustomerReturnSendBacks companyId={companyId} customerReturnId={returnId} />)
    fireEvent.click(screen.getByRole('button', { name: T.open }))
    fireEvent.change(await screen.findByLabelText(T.quantity(T.kilogram)), { target: { value: '10' } })
    fireEvent.change(screen.getByLabelText(T.reason), { target: { value: 'SENTETIK neden' } })
    fireEvent.change(screen.getByLabelText(T.occurredAt), { target: { value: '2026-12-20T10:00' } })
    fireEvent.click(screen.getByRole('button', { name: T.submit }))
    fireEvent.click(await screen.findByRole('button', { name: T.retry }))
    await vi.waitFor(() => expect(fetch).toHaveBeenCalledTimes(3))
    await vi.waitFor(() => expect((screen.getByRole('button', { name: T.retry }) as HTMLButtonElement).disabled).toBe(false))
    expect((screen.getByRole('button', { name: T.submit }) as HTMLButtonElement).disabled).toBe(true)
    fireEvent.click(screen.getByRole('button', { name: T.retry }))
    expect(await screen.findByText(T.saved)).toBeTruthy()
    const sent = fetch.mock.calls.slice(1, 4).map(([, init]) => [init.body, init.headers['Idempotency-Key']])
    expect(sent[1]).toEqual(sent[0])
    expect(sent[2]).toEqual(sent[0])
  })

  it('lets a first departure that is stopped (423) be written again', async () => {
    const fetch = vi.fn().mockResolvedValueOnce(json(200, list)).mockResolvedValueOnce(json(423, { code: 'SENTETIK' }))
    vi.stubGlobal('fetch', fetch)
    render(<CustomerReturnSendBacks companyId={companyId} customerReturnId={returnId} />)
    fireEvent.click(screen.getByRole('button', { name: T.open }))
    fireEvent.change(await screen.findByLabelText(T.quantity(T.kilogram)), { target: { value: '10' } })
    fireEvent.change(screen.getByLabelText(T.reason), { target: { value: 'SENTETIK neden' } })
    fireEvent.change(screen.getByLabelText(T.occurredAt), { target: { value: '2026-12-20T10:00' } })
    fireEvent.click(screen.getByRole('button', { name: T.submit }))
    expect(await screen.findByText(T.refused)).toBeTruthy()
    expect((screen.getByRole('button', { name: T.submit }) as HTMLButtonElement).disabled).toBe(false)
  })

  it('refuses a list with a missing field', () => {
    expect(decodeSendBackList(list)).not.toBeNull()
    const { returnPieceCount: _dropped, ...short } = list
    expect(decodeSendBackList(short)).toBeNull()
    expect(decodeSendBackList({ ...list, sentBackQuantity: 'x' })).toBeNull()
  })
})
