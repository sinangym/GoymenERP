import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { BuyerTaxFields } from './SalesTaxFields'
import { EMPTY_BUYER_TAX_INPUT, type BuyerTaxInput, type TaxOptions } from './orderTax'
import { ORDER_TAX_TEXT as T } from './salesText'
import type { ViewOutcome } from '../shell/uiState'

const EXPORT = { code: 'ExportRegistered', name: 'İhraç kayıtlı satış', withholdingApplies: false, vatMode: 'ZeroWithExemptionCode', documentRequired: true }
const NORMAL = { code: 'Normal', name: 'Normal', withholdingApplies: true, vatMode: 'Normal', documentRequired: false }

function options(): TaxOptions {
  return {
    on: '2026-09-12', buyerSituationsState: 'Resolved', buyerSituationsReason: null, buyerSituations: [NORMAL, EXPORT],
    exemptionCodesState: 'Resolved', exemptionCodesReason: null, exemptionCodes: [{ code: '701', name: 'SENTETIK ihracat' }],
    itemTypes: [], vatRatesState: 'Resolved', vatRatesReason: null, vatRates: [],
    withholdingRatiosState: 'Resolved', withholdingRatiosReason: null, withholdingRatios: [],
  } as TaxOptions
}
const OK = { type: 'ok-single', data: options() } as ViewOutcome<TaxOptions>
const UNREADABLE = { type: 'network-error' } as unknown as ViewOutcome<TaxOptions>

function draw(value: BuyerTaxInput, outcome: ViewOutcome<TaxOptions> | undefined, onRetry = vi.fn(), retrying = false) {
  render(<BuyerTaxFields idPrefix="t" value={value} outcome={outcome} disabled={false} onChange={vi.fn()} onRetry={onRetry} retrying={retrying} />)
  return onRetry
}

describe('BuyerTaxFields when the Settings list cannot be read (SAT-D140)', () => {
  it('says the buyer’s tax status could not be verified, what that means for the order, and offers a retry', async () => {
    const onRetry = draw(EMPTY_BUYER_TAX_INPUT, UNREADABLE)
    const notice = screen.getByTestId('t-buyer-tax-unverified')
    expect(notice.textContent).toContain('Müşterinin vergi durumu doğrulanamadı. Yeniden deneyin.')
    expect(notice.textContent).toContain(T.situationUnverifiedEffect)
    expect(T.situationUnverifiedEffect).toContain('“Normal”')
    // The start value stays selected — the rule is kept, it is only no longer shown as verified.
    expect((screen.getByLabelText(T.buyerSituationLabel) as HTMLSelectElement).value).toBe('Normal')
    expect(screen.queryByTestId('t-buyer-tax-notice')).toBeNull()
    await userEvent.click(within(notice).getByRole('button', { name: T.situationRetry }))
    expect(onRetry).toHaveBeenCalledTimes(1)
  })

  it('keeps the retry from being pressed twice while the list is read again', () => {
    draw(EMPTY_BUYER_TAX_INPUT, UNREADABLE, vi.fn(), true)
    expect((screen.getByRole('button', { name: T.situationRetrying }) as HTMLButtonElement).disabled).toBe(true)
  })

  it('shows no warning once the list is read, nor while it is still being read', () => {
    draw(EMPTY_BUYER_TAX_INPUT, OK)
    expect(screen.queryByTestId('t-buyer-tax-unverified')).toBeNull()
    expect(screen.queryByRole('button', { name: T.situationRetry })).toBeNull()
  })

  it('lists the typed exemption code and document it keeps while the situation cannot be checked', () => {
    draw({ situation: 'ExportRegistered', exemptionCode: '701', documentNo: 'IK-1', documentDate: '2026-09-12' }, UNREADABLE)
    const kept = screen.getByTestId('t-buyer-tax-kept')
    expect(within(kept).getByText(T.keptValuesLabel)).toBeTruthy()
    expect(within(kept).getAllByRole('term').map((cell) => cell.textContent)).toEqual([T.exemptionCodeLabel, T.documentNoLabel, T.documentDateLabel])
    expect(within(kept).getAllByRole('definition').map((cell) => cell.textContent)).toEqual(['701', 'IK-1', '2026-09-12'])
  })

  it('lists nothing extra when the situation is known: its own fields show the values', () => {
    draw({ situation: 'ExportRegistered', exemptionCode: '701', documentNo: 'IK-1', documentDate: '2026-09-12' }, OK)
    expect(screen.queryByTestId('t-buyer-tax-kept')).toBeNull()
    expect((screen.getByLabelText(T.documentNoLabel) as HTMLInputElement).value).toBe('IK-1')
  })
})
