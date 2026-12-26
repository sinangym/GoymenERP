import { fireEvent, render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { DispatchTransportPanel } from './DispatchTransportPanel'
import { decodeDispatchTransport } from './dispatchTransportApi'
import { DISPATCH_TRANSPORT_TEXT as T } from './logisticsText'

const companyId = '11111111-1111-1111-1111-111111111111'
const noteId = '22222222-2222-2222-2222-222222222222'
const empty = { dispatchNoteId: noteId, version: '0', canChange: true, vehiclePlate: null, trailerPlate: null, carrierName: null,
  driverName: null, driverPhoneMasked: null, driverNationalIdMasked: null, recordedBy: null, recordedAtUtc: null }
const saved = { ...empty, version: '1', vehiclePlate: '34ABC123', driverPhoneMasked: '*******1234', driverNationalIdMasked: '*******0146',
  recordedBy: 'SENTETIK', recordedAtUtc: '2026-12-24T08:00:00Z' }
const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status })
const open = () => {
  render(<DispatchTransportPanel companyId={companyId} dispatchNoteId={noteId} draft={false} />)
  fireEvent.click(screen.getByRole('button', { name: T.open }))
}

describe('DispatchTransportPanel', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('repeats an unconfirmed record with the same key and body, then shows only masked numbers', async () => {
    const fetch = vi.fn().mockResolvedValueOnce(json(200, empty)).mockResolvedValueOnce(json(503, {}))
      .mockResolvedValueOnce(json(200, {})).mockResolvedValueOnce(json(200, saved))
    vi.stubGlobal('fetch', fetch)
    open()
    fireEvent.change(await screen.findByLabelText(T.fields.vehiclePlate), { target: { value: '34 ABC 123' } })
    fireEvent.change(screen.getByLabelText(T.fields.driverNationalId), { target: { value: '10000000146' } })
    fireEvent.click(screen.getByRole('button', { name: T.submit }))
    fireEvent.click(await screen.findByRole('button', { name: T.retry }))

    expect(await screen.findByText('*******0146')).toBeTruthy()
    expect(screen.queryByDisplayValue('10000000146')).toBeNull()
    const [, first] = fetch.mock.calls[1]
    const [, second] = fetch.mock.calls[2]
    expect(second.body).toBe(first.body)
    expect(second.headers['Idempotency-Key']).toBe(first.headers['Idempotency-Key'])
    expect(JSON.parse(first.body)).toEqual({ expectedVersion: '0', vehiclePlate: '34 ABC 123', trailerPlate: null, carrierName: null,
      driverName: null, driverPhone: null, keepDriverPhone: false, driverNationalId: '10000000146', keepDriverNationalId: false })
  })

  it('keeps the stored numbers unless the person chooses to replace one, and explains a refusal', async () => {
    const fetch = vi.fn().mockResolvedValueOnce(json(200, saved))
      .mockResolvedValueOnce(json(422, { code: 'validation_failed', errors: [{ field: 'driverPhone', code: 'logistics_dispatch_transport_phone_invalid' }] }))
    vi.stubGlobal('fetch', fetch)
    open()
    fireEvent.click(await screen.findByLabelText(T.keep(T.fields.driverPhone, '*******1234')))
    fireEvent.change(screen.getByLabelText(T.fields.driverPhone), { target: { value: '12' } })
    fireEvent.click(screen.getByRole('button', { name: T.submit }))

    expect(await screen.findByText(T.refusals.logistics_dispatch_transport_phone_invalid)).toBeTruthy()
    expect(JSON.parse(fetch.mock.calls[1][1].body)).toMatchObject({ expectedVersion: '1', driverPhone: '12', keepDriverPhone: false,
      driverNationalId: null, keepDriverNationalId: true })
  })

  it('warns on a draft without a click while the plate, driver or carrier is missing, and not once they are there', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValueOnce(json(200, saved)).mockResolvedValueOnce(json(200, { ...saved, driverName: 'SENTETIK Sofor', carrierName: 'SENTETIK Nakliyat' })))
    const view = render(<DispatchTransportPanel companyId={companyId} dispatchNoteId={noteId} draft />)
    expect(await screen.findByText(T.missing([T.fields.driverName, T.fields.carrierName]))).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.submit })).toBeNull()

    fireEvent.click(screen.getByRole('button', { name: T.open }))
    expect(await screen.findByRole('button', { name: T.submit })).toBeTruthy()
    expect(screen.queryByText(/^Eksik taşıma bilgisi/)).toBeNull()
    view.unmount()
  })

  it('says so when a draft could not be read, instead of showing no warning', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValueOnce(json(503, {})))
    render(<DispatchTransportPanel companyId={companyId} dispatchNoteId={noteId} draft />)
    expect(await screen.findByText(T.failed)).toBeTruthy()
  })

  it('offers no form once the note is no longer a draft', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValueOnce(json(200, { ...saved, canChange: false })))
    open()
    expect(await screen.findByText(T.closed)).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.submit })).toBeNull()
  })

  it('refuses a malformed answer, another note and an unmasked number', () => {
    expect(decodeDispatchTransport(saved, noteId)).not.toBeNull()
    expect(decodeDispatchTransport(saved, companyId)).toBeNull()
    expect(decodeDispatchTransport({ ...saved, driverNationalIdMasked: '10000000146' }, noteId)).toBeNull()
    expect(decodeDispatchTransport({ ...saved, extra: 1 }, noteId)).toBeNull()
  })
})
