/** AG-020: the order and quote lines say why ADET is missing; a refused unit has its own Turkish text. SENTETIK, component evidence. */
import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { PIECE_UNIT_ID, PIECE_UNIT_NOT_OFFERED_TEXT, UNSUPPORTED_ORDER_UNIT_CODE, UNSUPPORTED_ORDER_UNIT_TEXT, pieceUnitNote } from './pieceUnitText'
import { ORDER_DRAFT_TEXT, createFieldErrorText } from './salesText'
import { POOL_TEXT, poolProblemText } from './poolText'
import type { UseReferenceOptions } from './referenceSource'
import { COMPANY_A, OPTIONS_A, PRODUCT, installFetch, renderSalesApp } from './testHarness'
import { installPoolFetch } from './poolFixtures'
import { renderPool } from './poolTestHarness'
import { resetPendingPoolAttempts } from './pendingPoolAttempts'

const kg = OPTIONS_A.products[0].orderUnits[0]
const withPiece: UseReferenceOptions = (companyId) =>
  companyId === COMPANY_A
    ? {
        status: 'ready',
        options: { ...OPTIONS_A, products: [{ ...OPTIONS_A.products[0], orderUnits: [kg, { ...kg, unitId: PIECE_UNIT_ID, code: 'ADET', label: 'ADET' }] }] },
      }
    : { status: 'unavailable' }
const noCall = (call: { method: string; url: string }) => {
  throw new Error(`unexpected ${call.method} ${call.url}`)
}

afterEach(() => {
  cleanup()
  resetPendingPoolAttempts()
  vi.unstubAllGlobals()
})

describe('the piece unit note', () => {
  it('is silent without a product and when the piece unit is offered', () => {
    expect(pieceUnitNote([])).toBeNull()
    expect(pieceUnitNote([kg, { unitId: PIECE_UNIT_ID }])).toBeNull()
    expect(pieceUnitNote([kg])).toBe(PIECE_UNIT_NOT_OFFERED_TEXT)
  })

  it('gives the refused order unit its own text on both screens', () => {
    expect(createFieldErrorText(UNSUPPORTED_ORDER_UNIT_CODE)).toBe(UNSUPPORTED_ORDER_UNIT_TEXT)
    expect(poolProblemText(UNSUPPORTED_ORDER_UNIT_CODE)).toBe(UNSUPPORTED_ORDER_UNIT_TEXT)
  })

  it('describes the order line unit field once a product without ADET is chosen', async () => {
    installFetch()
    renderSalesApp('/satis/siparisler/yeni')
    const product = await screen.findByLabelText(ORDER_DRAFT_TEXT.field.product)
    expect(screen.queryByText(PIECE_UNIT_NOT_OFFERED_TEXT)).toBeNull()
    await userEvent.selectOptions(product, PRODUCT)
    const unit = screen.getByLabelText(ORDER_DRAFT_TEXT.field.orderUnit)
    expect(document.getElementById(unit.getAttribute('aria-describedby') ?? '')?.textContent).toBe(PIECE_UNIT_NOT_OFFERED_TEXT)
  })

  it('says nothing on the order line when ADET is offered', async () => {
    installFetch()
    renderSalesApp('/satis/siparisler/yeni', withPiece)
    await userEvent.selectOptions(await screen.findByLabelText(ORDER_DRAFT_TEXT.field.product), PRODUCT)
    expect(screen.getByRole('option', { name: 'ADET' })).toBeTruthy()
    expect(screen.queryByText(PIECE_UNIT_NOT_OFFERED_TEXT)).toBeNull()
  })

  it('describes the quote and the request line unit field', async () => {
    installPoolFetch(noCall)
    renderPool('/satis/teklifler/yeni')
    await userEvent.selectOptions(await screen.findByLabelText(POOL_TEXT.form.product), PRODUCT)
    const unit = screen.getByLabelText(POOL_TEXT.form.unit)
    expect(document.getElementById(unit.getAttribute('aria-describedby') ?? '')?.textContent).toBe(PIECE_UNIT_NOT_OFFERED_TEXT)
    cleanup()

    renderPool('/satis/talepler/yeni')
    await userEvent.selectOptions(await screen.findByLabelText(POOL_TEXT.form.product), PRODUCT)
    const requestUnit = screen.getByLabelText(POOL_TEXT.form.unit)
    expect(document.getElementById(requestUnit.getAttribute('aria-describedby') ?? '')?.textContent).toBe(PIECE_UNIT_NOT_OFFERED_TEXT)
  })
})
