import { LEDGER_MIKRO_NOTICE } from './partyLedgerText'
/**
 * The first-release party ledger (cari hesap ekstresi): the decoder's fail-closed rules and the screen — rows per
 * currency with the server's running balance from zero (OPEN-018), totals, every row's link to its source, redaction,
 * the refusals, and the user path: open the ledger from a party account, pick a range, open a row's source, come back
 * to the same range. Component evidence only (SENTETIK); the browser evidence is fin01's FIN01-07.
 */

import { describe, expect, it, vi } from 'vitest'
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter, Route, Routes, useNavigate } from 'react-router'
import { ShellDispatchContext, ShellStateContext } from '../shell/shellContext'
import { FinancePortProvider } from './financePort'
import { AMOUNT_REDACTED } from './financeText'
import { partyLedgerPath } from './capabilities'
import { PartyLedger } from './PartyLedger'
import { decodePartyLedgerAnswer } from './partyLedgerContract'
import { IDS, LEDGER_ACCOUNT, LEDGER_PARTY, ledgerBody } from './partyLedgerFixtures'
import {
  LEDGER_EMPTY,
  LEDGER_FORBIDDEN,
  LEDGER_NO_CARRY_FORWARD,
  LEDGER_OPEN,
  LEDGER_RANGE_INVALID,
  LEDGER_SHOW,
  LEDGER_TOO_MANY,
  LEDGER_UNAVAILABLE,
} from './partyLedgerText'
import { ReceiptDraftPage, ReceiptListPage } from './ReceiptPages'
import { COMPANY_A, body, found, recordingPort, renderFinance, shellFor } from './testHarness'

const RANGE = { from: '2026-09-01', to: '2026-09-30' }
/** A range the default (this month up to today) can never equal, so choosing it always makes one history entry. */
const ROUTE_RANGE = { from: '2025-01-01', to: '2025-12-31' }

function ledger(options: Parameters<typeof ledgerBody>[0] = {}) {
  return ledgerBody(options) as unknown as Record<string, unknown>
}

function currencies(value: Record<string, unknown>) {
  return value.currencies as Record<string, unknown>[]
}

function entries(value: Record<string, unknown>, index = 0) {
  return currencies(value)[index].entries as Record<string, unknown>[]
}

describe('party ledger decoder', () => {

  it('M-01: says the invoice vouchers are in Mikro and this balance is not the official one', async () => {
    expect(LEDGER_MIKRO_NOTICE).toBe('Fatura fişleri Mikro\'dadır; bu mizan resmî bakiye değildir.')
  })
  it('accepts the server shape, a fully redacted ledger and the two refusal markers', () => {
    expect(decodePartyLedgerAnswer(ledger(), COMPANY_A).ok).toBe(true)
    expect(decodePartyLedgerAnswer(ledger({ redacted: true }), COMPANY_A).ok).toBe(true)
    expect(decodePartyLedgerAnswer({ partyLedgerRefusal: 'TooManyEntries' }, COMPANY_A))
      .toEqual({ ok: true, value: { kind: 'refused', refusal: 'TooManyEntries' } })
    expect(decodePartyLedgerAnswer({ partyLedgerRefusal: 'Invalid' }, COMPANY_A).ok).toBe(true)
    expect(decodePartyLedgerAnswer({ partyLedgerRefusal: 'Other' }, COMPANY_A).ok).toBe(false)
  })

  it('refuses another company, a carried-in balance, a crossed column and a row outside the range', () => {
    expect(decodePartyLedgerAnswer(ledger(), 'bbbbbbbb-0000-4000-8000-000000000002').ok).toBe(false)
    expect(decodePartyLedgerAnswer({ ...ledger(), carryForward: 'Opening' }, COMPANY_A).ok).toBe(false)
    const crossed = ledger()
    entries(crossed)[1].side = 'Debit'
    expect(decodePartyLedgerAnswer(crossed, COMPANY_A).ok).toBe(false)
    const outside = ledger()
    entries(outside)[0].occurredOn = '2026-08-31'
    expect(decodePartyLedgerAnswer(outside, COMPANY_A).ok).toBe(false)
    const unordered = ledger()
    entries(unordered)[1].occurredOn = '2026-09-02'
    expect(decodePartyLedgerAnswer(unordered, COMPANY_A).ok).toBe(false)
  })

  it('refuses a withheld amount with a side or digits, a closing balance that is not the last row, and loose links', () => {
    const sided = ledger({ redacted: true })
    ;(entries(sided)[0].runningBalance as Record<string, unknown>).side = 'Debit'
    expect(decodePartyLedgerAnswer(sided, COMPANY_A).ok).toBe(false)
    const digits = ledger({ redacted: true })
    entries(digits)[0].amount = { disclosure: 'Redacted', money: { amount: '1000.00', currencyId: 'x' } }
    expect(decodePartyLedgerAnswer(digits, COMPANY_A).ok).toBe(false)
    const closing = ledger()
    currencies(closing)[0].closingBalance = { side: 'Debit', amount: { disclosure: 'Visible', money: { amount: '1.00', currencyId: currencies(closing)[0].currencyId } } }
    expect(decodePartyLedgerAnswer(closing, COMPANY_A).ok).toBe(false)
    const reversalWithoutOriginal = ledger()
    entries(reversalWithoutOriginal)[2].reversesSourceId = null
    expect(decodePartyLedgerAnswer(reversalWithoutOriginal, COMPANY_A).ok).toBe(false)
    const openItemWithoutDocument = ledger()
    entries(openItemWithoutDocument)[0].documentId = null
    expect(decodePartyLedgerAnswer(openItemWithoutDocument, COMPANY_A).ok).toBe(false)
    const zeroSided = ledger()
    currencies(zeroSided)[1].debitTotal = { disclosure: 'Visible', money: { amount: '0.00', currencyId: currencies(zeroSided)[1].currencyId } }
    expect(decodePartyLedgerAnswer(zeroSided, COMPANY_A).ok).toBe(true)
    const duplicate = ledger()
    currencies(duplicate).push(currencies(duplicate)[0])
    expect(decodePartyLedgerAnswer(duplicate, COMPANY_A).ok).toBe(false)
  })

  it('accepts a payable open item only in the credit column, with its invoice document (MOD-15)', () => {
    const payable = () => {
      const body = ledger({ withUsd: true })
      const usd = currencies(body)[1].entries as Record<string, unknown>[]
      Object.assign(usd[0], { kind: 'PayableOpenItem', documentId: IDS.document, dueOn: '2026-10-12' })
      return { body, usd }
    }
    expect(decodePartyLedgerAnswer(payable().body, COMPANY_A).ok).toBe(true)
    const debit = payable()
    debit.usd[0].side = 'Debit'
    expect(decodePartyLedgerAnswer(debit.body, COMPANY_A).ok).toBe(false)
    const noDocument = payable()
    noDocument.usd[0].documentId = null
    expect(decodePartyLedgerAnswer(noDocument.body, COMPANY_A).ok).toBe(false)
  })
})

describe('party ledger company card rows (KK-1b)', () => {
  /** The USD block's receipt (credit) turned into a card payment's cancellation; the payment row itself is a debit. */
  const card = (kind: string, patch: Record<string, unknown> = {}) => {
    const body = ledger({ withUsd: true })
    const usd = currencies(body)[1].entries as Record<string, unknown>[]
    const spend = usd[0].entryId
    Object.assign(usd[0], { kind, sourceId: spend, reversesSourceId: kind === 'CompanyCardPaymentCancellation' ? spend : null }, patch)
    return body
  }

  it('accepts a card payment cancellation as credit naming the card spend, and refuses it as debit or without the spend', () => {
    expect(decodePartyLedgerAnswer(card('CompanyCardPaymentCancellation'), COMPANY_A).ok).toBe(true)
    expect(decodePartyLedgerAnswer(card('CompanyCardPaymentCancellation', { side: 'Debit' }), COMPANY_A).ok).toBe(false)
    expect(decodePartyLedgerAnswer(card('CompanyCardPaymentCancellation', { reversesSourceId: null }), COMPANY_A).ok).toBe(false)
    expect(decodePartyLedgerAnswer(card('CompanyCardPaymentCancellation', { documentId: IDS.document }), COMPANY_A).ok).toBe(false)
  })

  it('refuses a card payment in the credit column (it closes the supplier debt: debit)', () => {
    expect(decodePartyLedgerAnswer(card('CompanyCardPayment'), COMPANY_A).ok).toBe(false)
  })
})

describe('party ledger invoice cancellation rows (F2b)', () => {
  /** The USD block's receipt turned into the reversal of a cancelled invoice's open item. */
  const cancelled = (kind: string, side: 'Debit' | 'Credit') => {
    const body = ledger({ withUsd: true })
    const usd = currencies(body)[1].entries as Record<string, unknown>[]
    const item = usd[0].entryId
    Object.assign(usd[0], { kind, side, sourceId: item, reversesSourceId: item, documentId: IDS.document })
    if (side === 'Debit') {
      Object.assign(currencies(body)[1], {
        debitTotal: { disclosure: 'Visible', money: { amount: '75.50', currencyId: currencies(body)[1].currencyId } },
        creditTotal: { disclosure: 'Visible', money: { amount: '0.00', currencyId: currencies(body)[1].currencyId } },
      })
    }
    return { body, usd }
  }

  it('accepts a sales cancellation as credit and a purchase cancellation as debit, each naming the reversed item', () => {
    expect(decodePartyLedgerAnswer(cancelled('OpenItemCancellation', 'Credit').body, COMPANY_A).ok).toBe(true)
    const payable = cancelled('PayableOpenItemCancellation', 'Debit')
    payable.usd[0].runningBalance = { side: 'Debit', amount: payable.usd[0].amount }
    currencies(payable.body)[1].closingBalance = payable.usd[0].runningBalance
    expect(decodePartyLedgerAnswer(payable.body, COMPANY_A).ok).toBe(true)
  })

  it('refuses a crossed column, a missing invoice, a due date or a reversal of another item', () => {
    const crossed = cancelled('OpenItemCancellation', 'Credit')
    crossed.usd[0].side = 'Debit'
    expect(decodePartyLedgerAnswer(crossed.body, COMPANY_A).ok).toBe(false)
    const noDocument = cancelled('OpenItemCancellation', 'Credit')
    noDocument.usd[0].documentId = null
    expect(decodePartyLedgerAnswer(noDocument.body, COMPANY_A).ok).toBe(false)
    const due = cancelled('OpenItemCancellation', 'Credit')
    due.usd[0].dueOn = '2026-10-01'
    expect(decodePartyLedgerAnswer(due.body, COMPANY_A).ok).toBe(false)
    const other = cancelled('OpenItemCancellation', 'Credit')
    other.usd[0].reversesSourceId = IDS.openItem
    expect(decodePartyLedgerAnswer(other.body, COMPANY_A).ok).toBe(false)
    const unlinked = cancelled('OpenItemCancellation', 'Credit')
    unlinked.usd[0].reversesSourceId = null
    expect(decodePartyLedgerAnswer(unlinked.body, COMPANY_A).ok).toBe(false)
  })

  it('shows the reversal as its own row with the cancelled invoice reference', async () => {
    const { body } = cancelled('OpenItemCancellation', 'Credit')
    const { container } = renderLedger(found(body))
    await waitFor(() => expect(container.querySelectorAll('table[data-ledger-currency]')).toHaveLength(2))
    const reversal = row(container, 'OpenItemCancellation')
    expect(within(reversal).getByRole('rowheader').textContent).toBe('Satış faturası iptali (ters kayıt)')
    expect(reversal.textContent).toContain('…000000d1')
    expect(within(reversal).queryAllByRole('link')).toEqual([])
  })
})

describe('party ledger payment reversal row (API-23)', () => {
  const proposalId = 'e7000000-0000-4000-8000-0000000000a7'
  /** The USD block's receipt turned into the counter entry of an approved payment reversal. */
  const reversed = () => {
    const body = ledger({ withUsd: true })
    const usd = currencies(body)[1].entries as Record<string, unknown>[]
    Object.assign(usd[0], { kind: 'ManualBankPaymentReversal', sourceId: proposalId, reversesSourceId: IDS.payment })
    return { body, usd }
  }

  it('accepts it only in the credit column and only with the reversed payment', () => {
    expect(decodePartyLedgerAnswer(reversed().body, COMPANY_A).ok).toBe(true)
    const crossed = reversed()
    crossed.usd[0].side = 'Debit'
    expect(decodePartyLedgerAnswer(crossed.body, COMPANY_A).ok).toBe(false)
    const unlinked = reversed()
    unlinked.usd[0].reversesSourceId = null
    expect(decodePartyLedgerAnswer(unlinked.body, COMPANY_A).ok).toBe(false)
  })

  it('shows its own row and opens the reversed payment, not the proposal', async () => {
    const { container } = renderLedger(found(reversed().body))
    await waitFor(() => expect(container.querySelectorAll('table[data-ledger-currency]')).toHaveLength(2))
    const reversal = row(container, 'ManualBankPaymentReversal')
    expect(within(reversal).getByRole('rowheader').textContent).toBe('Ödeme ters kaydı')
    expect(within(reversal).queryAllByRole('link').map((link) => link.getAttribute('href')))
      .toEqual([`/finans/odemeler/${IDS.payment}`])
  })
})

describe('party ledger endorsement rows (P2-f1a)', () => {
  /** The USD block's receipt (credit) turned into an endorsement row of the customer instrument. */
  const endorsed = (kind: string, reverses: boolean) => {
    const body = ledger({ withUsd: true })
    const usd = currencies(body)[1].entries as Record<string, unknown>[]
    Object.assign(usd[0], { kind, sourceId: IDS.instrument, instrumentId: IDS.instrument,
      reversesSourceId: reverses ? IDS.instrument : null })
    return { body, usd }
  }

  it('accepts the customer side as credit and the supplier dishonour as credit, each linked to the instrument', () => {
    expect(decodePartyLedgerAnswer(endorsed('CustomerInstrumentEndorsement', false).body, COMPANY_A).ok).toBe(true)
    expect(decodePartyLedgerAnswer(endorsed('EndorsedInstrumentToSupplierReversal', true).body, COMPANY_A).ok).toBe(true)
    // The supplier side of the endorsement and the customer's reversal are debits: crossed here.
    expect(decodePartyLedgerAnswer(endorsed('EndorsedInstrumentToSupplier', false).body, COMPANY_A).ok).toBe(false)
    expect(decodePartyLedgerAnswer(endorsed('CustomerInstrumentEndorsementReversal', true).body, COMPANY_A).ok).toBe(false)
    const unlinked = endorsed('CustomerInstrumentEndorsement', false)
    unlinked.usd[0].instrumentId = null
    expect(decodePartyLedgerAnswer(unlinked.body, COMPANY_A).ok).toBe(false)
    const notReversing = endorsed('EndorsedInstrumentToSupplierReversal', false)
    expect(decodePartyLedgerAnswer(notReversing.body, COMPANY_A).ok).toBe(false)
  })

  it('shows its own row and opens the endorsed instrument in the portfolio', async () => {
    const { container } = renderLedger(found(endorsed('CustomerInstrumentEndorsement', false).body))
    await waitFor(() => expect(container.querySelectorAll('table[data-ledger-currency]')).toHaveLength(2))
    const endorsement = row(container, 'CustomerInstrumentEndorsement')
    expect(within(endorsement).getByRole('rowheader').textContent).toBe('Müşteri çeki/senedi ciro edildi (alacak kapandı)')
    expect(within(endorsement).queryAllByRole('link').map((link) => link.getAttribute('href')))
      .toEqual([`/finans/musteri-cek-senetleri?cekSenet=${IDS.instrument}`])
  })
})

describe('party ledger opening balance rows (FIN-S9)', () => {
  const openingId = 'e8000000-0000-4000-8000-0000000000a8'
  /** The USD block's credit receipt turned into an opening row of the given credit-column kind. */
  const opening = (kind: string, reversesSourceId: string | null) => {
    const body = ledger({ withUsd: true })
    const usd = currencies(body)[1].entries as Record<string, unknown>[]
    Object.assign(usd[0], { kind, sourceId: openingId, reversesSourceId })
    return { body, usd }
  }

  it('accepts a credit opening and a debit opening\'s reversal in the credit column, the reversal naming the opening', () => {
    expect(decodePartyLedgerAnswer(opening('OpeningBalanceCredit', null).body, COMPANY_A).ok).toBe(true)
    expect(decodePartyLedgerAnswer(opening('OpeningBalanceDebitReversal', openingId).body, COMPANY_A).ok).toBe(true)
  })

  it('refuses a crossed column, a linked opening and a reversal of another source', () => {
    const crossed = opening('OpeningBalanceDebit', null)
    expect(decodePartyLedgerAnswer(crossed.body, COMPANY_A).ok).toBe(false)
    expect(decodePartyLedgerAnswer(opening('OpeningBalanceCredit', openingId).body, COMPANY_A).ok).toBe(false)
    expect(decodePartyLedgerAnswer(opening('OpeningBalanceDebitReversal', null).body, COMPANY_A).ok).toBe(false)
    expect(decodePartyLedgerAnswer(opening('OpeningBalanceDebitReversal', IDS.payment).body, COMPANY_A).ok).toBe(false)
  })

  it('shows the opening as its own row by reference without a link', async () => {
    const { container } = renderLedger(found(opening('OpeningBalanceCredit', null).body))
    await waitFor(() => expect(container.querySelectorAll('table[data-ledger-currency]')).toHaveLength(2))
    const shown = row(container, 'OpeningBalanceCredit')
    expect(within(shown).getByRole('rowheader').textContent).toBe('Açılış bakiyesi (alacak)')
    expect(shown.textContent).toContain('…000000a8')
    expect(within(shown).queryAllByRole('link')).toEqual([])
  })
})

describe('party ledger cross-currency rows (FX-D)', () => {
  const allocationId = 'e9000000-0000-4000-8000-0000000000a9'
  /** The USD block's credit receipt turned into one credit-column side of a cross-currency allocation. */
  const conversion = (kind: string, reversesSourceId: string | null) => {
    const body = ledger({ withUsd: true })
    const usd = currencies(body)[1].entries as Record<string, unknown>[]
    Object.assign(usd[0], { kind, entryId: allocationId, reversesSourceId })
    return { body, usd }
  }

  it('accepts a conversion credit and a released conversion\'s credit, the reversal naming the allocation', () => {
    expect(decodePartyLedgerAnswer(conversion('CurrencyConversionCredit', null).body, COMPANY_A).ok).toBe(true)
    expect(decodePartyLedgerAnswer(conversion('CurrencyConversionReversalCredit', allocationId).body, COMPANY_A).ok)
      .toBe(true)
  })

  it('refuses a crossed column, a linked conversion and an unlinked reversal', () => {
    expect(decodePartyLedgerAnswer(conversion('CurrencyConversionDebit', null).body, COMPANY_A).ok).toBe(false)
    expect(decodePartyLedgerAnswer(conversion('CurrencyConversionCredit', allocationId).body, COMPANY_A).ok).toBe(false)
    expect(decodePartyLedgerAnswer(conversion('CurrencyConversionReversalCredit', null).body, COMPANY_A).ok).toBe(false)
  })

  it('shows the conversion as its own row with its Turkish label', async () => {
    const { container } = renderLedger(found(conversion('CurrencyConversionCredit', null).body))
    await waitFor(() => expect(container.querySelectorAll('table[data-ledger-currency]')).toHaveLength(2))
    const shown = row(container, 'CurrencyConversionCredit')
    expect(within(shown).getByRole('rowheader').textContent).toBe('Farklı para birimiyle kapama (alacak)')
  })
})

function renderLedger(reply: ReturnType<typeof found>, onRange = vi.fn()) {
  const { port, reads } = recordingPort(() => reply)
  const view = renderFinance(
    <PartyLedger partyId={LEDGER_PARTY} companyAccountId={LEDGER_ACCOUNT} range={RANGE} onRange={onRange} />,
    { port, router: true },
  )
  return { ...view, reads, onRange }
}

function row(container: HTMLElement, sourceKind: string): HTMLElement {
  return container.querySelector(`[data-ledger-kind="${sourceKind}"]`) as HTMLElement
}

describe('PartyLedger', () => {
  it('shows each currency apart with the server balances from zero, the totals and each row\'s source', async () => {
    const { container, reads } = renderLedger(found(ledgerBody()))
    await waitFor(() => expect(container.querySelectorAll('table[data-ledger-currency]')).toHaveLength(2))
    expect(screen.getByText(LEDGER_NO_CARRY_FORWARD)).toBeTruthy()
    expect(reads.find((read) => read.method === 'partyLedger')?.request)
      .toEqual({ partyId: LEDGER_PARTY, companyAccountId: LEDGER_ACCOUNT, ...RANGE })

    const tl = container.querySelector('table[data-ledger-currency^="c7"]') as HTMLElement
    const texts = (element: HTMLElement) => within(element).getAllByRole('cell').map((cell) => cell.textContent)
    expect(texts(row(tl, 'OpenItem'))).toEqual(['10.09.2026', expect.stringContaining('…000000d1'), '10.10.2026',
      '1.000,00', '', '1.000,00 (B)'])
    expect(texts(row(tl, 'ManualReceipt'))).toEqual(['15.09.2026', expect.any(String), '', '', '400,00', '600,00 (B)'])
    expect(texts(row(tl, 'CustomerInstrumentCollection')).slice(-2)).toEqual(['1.200,00', '150,00 (A)'])
    const totals = tl.querySelector('[data-ledger-totals]') as HTMLElement
    expect(within(totals).getAllByRole('cell').map((cell) => cell.textContent)).toEqual(['1.450,00', '1.600,00', ''])
    expect((tl.querySelector('[data-ledger-closing] td') as HTMLElement).textContent).toBe('150,00 (A)')

    // Every row opens its source on the existing screens; the open item has none yet and is shown by reference.
    const hrefs = (kind: string) => within(row(tl, kind)).queryAllByRole('link').map((link) => link.getAttribute('href'))
    expect(hrefs('ManualReceipt')).toEqual([`/finans/tahsilatlar/${IDS.receipt}`])
    expect(hrefs('ManualReceiptReversal')).toEqual([`/finans/tahsilatlar/${IDS.reversal}`, `/finans/tahsilatlar/${IDS.receipt}`])
    expect(hrefs('CustomerInstrumentCollection'))
      .toEqual([`/finans/musteri-cek-senetleri?cekSenet=${IDS.instrument}`, `/finans/tahsilatlar/${IDS.collection}`])
    expect(hrefs('ManualBankPayment')).toEqual([`/finans/odemeler/${IDS.payment}`])
    expect(hrefs('OpenItem')).toEqual([])
  })

  it('without the amount grant shows the rows but no digit and no balance side', async () => {
    const { container } = renderLedger(found(ledgerBody({ redacted: true })))
    await waitFor(() => expect(container.querySelectorAll('[data-ledger-entry]')).toHaveLength(6))
    expect(container.querySelectorAll('[data-amount-kind="visible"]')).toHaveLength(0)
    expect(screen.getAllByText(AMOUNT_REDACTED).length).toBeGreaterThanOrEqual(6 * 2 + 2 * 3)
    const tables = [...container.querySelectorAll('table')].map((table) => table.textContent ?? '')
    tables.forEach((text) => {
      expect(text).not.toMatch(/\(B\)|\(A\)/)
      expect(text).not.toMatch(/1\.000,00|400,00|150,00|75,50/)
    })
  })

  it('names each refusal and the empty range', async () => {
    const tooMany = renderLedger(found({ partyLedgerRefusal: 'TooManyEntries' }))
    await screen.findByText(LEDGER_TOO_MANY)
    tooMany.unmount()
    const denied = renderLedger(body({ outcome: 'Denied', resource: null }))
    await screen.findByText(LEDGER_FORBIDDEN)
    denied.unmount()
    const unavailable = renderLedger(body({ outcome: 'Unavailable', resource: null }))
    await screen.findByText(LEDGER_UNAVAILABLE)
    unavailable.unmount()
    renderLedger(found({ ...ledgerBody(), currencies: [] }))
    await screen.findByText(LEDGER_EMPTY)
  })

  it('asks once for a valid range and refuses a reversed one without asking', async () => {
    const { onRange } = renderLedger(found(ledgerBody()))
    fireEvent.change(screen.getByLabelText('Başlangıç tarihi'), { target: { value: '2026-09-16' } })
    fireEvent.change(screen.getByLabelText('Bitiş tarihi'), { target: { value: '2026-09-24' } })
    fireEvent.click(screen.getByRole('button', { name: 'Ekstreyi göster' }))
    expect(onRange).toHaveBeenCalledTimes(1)
    expect(onRange).toHaveBeenCalledWith({ from: '2026-09-16', to: '2026-09-24' })
    fireEvent.change(screen.getByLabelText('Başlangıç tarihi'), { target: { value: '2026-09-30' } })
    fireEvent.change(screen.getByLabelText('Bitiş tarihi'), { target: { value: '2026-09-01' } })
    fireEvent.click(screen.getByRole('button', { name: 'Ekstreyi göster' }))
    expect(onRange).toHaveBeenCalledTimes(1)
    expect(screen.getByRole('alert').textContent).toBe(LEDGER_RANGE_INVALID)
  })
})

function DetailStandIn() {
  const navigate = useNavigate()
  return (
    <section>
      <h1>Tahsilat ayrıntısı</h1>
      <button type="button" onClick={() => navigate(-1)}>Geri</button>
    </section>
  )
}

describe('the ledger on F-02', () => {
  it('opens from the party account, keeps the chosen range across a source and back, and reopens the same', async () => {
    const { port, reads } = recordingPort((method) =>
      method === 'partyLedger' ? found(ledgerBody()) : body({ outcome: 'Unavailable', resource: null }))
    const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } })
    const shell = shellFor(COMPANY_A)
    const draftEntry = `/finans/tahsilatlar/yeni?${new URLSearchParams({ partyId: LEDGER_PARTY, companyAccountId: LEDGER_ACCOUNT })}`
    render(
      <QueryClientProvider client={queryClient}>
        <ShellDispatchContext.Provider value={() => undefined}>
          <ShellStateContext.Provider value={shell}>
            <FinancePortProvider port={port}>
              <MemoryRouter initialEntries={[draftEntry]}>
                <Routes>
                  <Route path="/finans/tahsilatlar" element={<ReceiptListPage />} />
                  <Route path="/finans/tahsilatlar/yeni" element={<ReceiptDraftPage />} />
                  <Route path="/finans/tahsilatlar/:sourceId" element={<DetailStandIn />} />
                </Routes>
              </MemoryRouter>
            </FinancePortProvider>
          </ShellStateContext.Provider>
        </ShellDispatchContext.Provider>
      </QueryClientProvider>,
    )

    // From the party context, "Cari ekstre" opens this account's ledger.
    const open = await screen.findByRole('link', { name: LEDGER_OPEN })
    expect(open.getAttribute('href')).toBe(partyLedgerPath(LEDGER_PARTY, LEDGER_ACCOUNT))
    fireEvent.click(open)
    await screen.findByRole('heading', { level: 1, name: 'Cari ekstre' })

    // Pick the range: one request for exactly it.
    fireEvent.change(screen.getByLabelText('Başlangıç tarihi'), { target: { value: ROUTE_RANGE.from } })
    fireEvent.change(screen.getByLabelText('Bitiş tarihi'), { target: { value: ROUTE_RANGE.to } })
    fireEvent.click(screen.getByRole('button', { name: 'Ekstreyi göster' }))
    await waitFor(() => expect(reads.filter((read) => read.method === 'partyLedger').at(-1)?.request)
      .toEqual({ partyId: LEDGER_PARTY, companyAccountId: LEDGER_ACCOUNT, ...ROUTE_RANGE }))
    const receiptLink = await screen.findByRole('link', { name: new RegExp(`^Tahsilatı aç · ref\\. …${IDS.receipt.slice(-8)}$`) })

    // Open a row's source, then come back: the same range, the same rows.
    fireEvent.click(receiptLink)
    await screen.findByRole('heading', { name: 'Tahsilat ayrıntısı' })
    fireEvent.click(screen.getByRole('button', { name: 'Geri' }))
    await screen.findByRole('heading', { level: 1, name: 'Cari ekstre' })
    expect((screen.getByLabelText('Başlangıç tarihi') as HTMLInputElement).value).toBe(ROUTE_RANGE.from)
    expect((screen.getByLabelText('Bitiş tarihi') as HTMLInputElement).value).toBe(ROUTE_RANGE.to)
    await screen.findByRole('link', { name: new RegExp(`^Tahsilatı aç · ref\\. …${IDS.receipt.slice(-8)}$`) })
    const ledgerReads = reads.filter((read) => read.method === 'partyLedger')
    expect(ledgerReads.at(-1)?.request).toEqual({ partyId: LEDGER_PARTY, companyAccountId: LEDGER_ACCOUNT, ...ROUTE_RANGE })
  })

  it('reopening the ledger address shows the same range; an address without an account reads nothing', async () => {
    const { port, reads } = recordingPort(() => found(ledgerBody()))
    const shell = shellFor(COMPANY_A)
    const address = partyLedgerPath(LEDGER_PARTY, LEDGER_ACCOUNT, ROUTE_RANGE)
    // A fresh client per mount: reopening is a new visit, never an answer kept in memory.
    const tree = (entry: string) => (
      <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } })}>
        <ShellDispatchContext.Provider value={() => undefined}>
          <ShellStateContext.Provider value={shell}>
            <FinancePortProvider port={port}>
              <MemoryRouter initialEntries={[entry]}>
                <Routes>
                  <Route path="/finans/tahsilatlar" element={<ReceiptListPage />} />
                </Routes>
              </MemoryRouter>
            </FinancePortProvider>
          </ShellStateContext.Provider>
        </ShellDispatchContext.Provider>
      </QueryClientProvider>
    )
    const first = render(tree(address))
    await screen.findByRole('link', { name: /^Ödemeyi aç/ })
    first.unmount()
    render(tree(address))
    await screen.findByRole('link', { name: /^Ödemeyi aç/ })
    expect(reads.filter((read) => read.method === 'partyLedger').map((read) => read.request))
      .toEqual([
        { partyId: LEDGER_PARTY, companyAccountId: LEDGER_ACCOUNT, ...ROUTE_RANGE },
        { partyId: LEDGER_PARTY, companyAccountId: LEDGER_ACCOUNT, ...ROUTE_RANGE },
      ])
  })
})

/** AG-029 (FNS-D163/D164/D189/D205): the server's informational TL equivalents at one rate day (SENTETIK). */
function withTry(state: 'Calculated' | 'Unavailable' | 'Withheld') {
  const value = ledger()
  const usd = currencies(value)[1]
  if (state === 'Calculated') {
    ;(usd.entries as Record<string, unknown>[])[0].tryAmount = '3020.00'
    usd.tryEquivalent = { state, rateDay: '2026-09-30', rate: '40.0000', debitTotal: '0', creditTotal: '3020.00',
      openingBalance: null, closingBalance: { side: 'Credit', amount: '3020.00' } }
  } else {
    usd.tryEquivalent = { state, rateDay: '2026-09-29', rate: null, debitTotal: null, creditTotal: null,
      openingBalance: null, closingBalance: null }
  }
  return value
}

describe('AG-029 party ledger TL equivalents', () => {
  it('decodes a calculated block, a kur yok block, and refuses figures without a rate or rows without a block', () => {
    expect(decodePartyLedgerAnswer(withTry('Calculated'), COMPANY_A).ok).toBe(true)
    expect(decodePartyLedgerAnswer(withTry('Unavailable'), COMPANY_A).ok).toBe(true)
    // "kur yok" never carries a figure, a withheld block needs hidden amounts, a calculated block needs every row's TL.
    const figures = withTry('Unavailable')
    ;(currencies(figures)[1].tryEquivalent as Record<string, unknown>).debitTotal = '1.00'
    expect(decodePartyLedgerAnswer(figures, COMPANY_A).ok).toBe(false)
    expect(decodePartyLedgerAnswer(withTry('Withheld'), COMPANY_A).ok).toBe(false)
    const missingRow = withTry('Calculated')
    delete (entries(missingRow, 1)[0] as Record<string, unknown>).tryAmount
    expect(decodePartyLedgerAnswer(missingRow, COMPANY_A).ok).toBe(false)
    const orphanRow = ledger()
    entries(orphanRow, 1)[0].tryAmount = '1.00'
    expect(decodePartyLedgerAnswer(orphanRow, COMPANY_A).ok).toBe(false)
    const unknownState = withTry('Calculated')
    ;(currencies(unknownState)[1].tryEquivalent as Record<string, unknown>).state = 'Estimated'
    expect(decodePartyLedgerAnswer(unknownState, COMPANY_A).ok).toBe(false)
  })

  it('shows the TL column and the block summary with the rate day, and the USD balance stays in USD', async () => {
    const { container } = renderLedger(found(withTry('Calculated')))
    await waitFor(() => expect(container.querySelector('[data-ledger-try="Calculated"]')).toBeTruthy())
    const usd = container.querySelector(`table[data-ledger-currency="${currencies(ledger())[1].currencyId as string}"]`) as HTMLElement
    expect(within(usd).getByRole('columnheader', { name: 'TL karşılığı' })).toBeTruthy()
    expect((usd.querySelector('[data-ledger-try-amount]') as HTMLElement).textContent).toBe('3.020,00 TL')
    expect((usd.querySelector('[data-ledger-closing] td') as HTMLElement).textContent).toBe('75,50 (A)')
    const summary = container.querySelector('[data-ledger-try="Calculated"]') as HTMLElement
    expect(summary.textContent).toContain('30.09.2026 TCMB döviz satış kuru: 40,0000')
    expect((summary.querySelector('[data-ledger-try-credit]') as HTMLElement).textContent).toBe('3.020,00 TL')
    expect((summary.querySelector('[data-ledger-try-closing]') as HTMLElement).textContent).toBe('3.020,00 TL (A)')
    // The lira block has no TL column of its own.
    const lira = container.querySelector(`table[data-ledger-currency="${currencies(ledger())[0].currencyId as string}"]`) as HTMLElement
    expect(within(lira).queryByRole('columnheader', { name: 'TL karşılığı' })).toBeNull()
  })

  it('says kur yok for a day without a rate and shows no TL figure', async () => {
    const { container } = renderLedger(found(withTry('Unavailable')))
    await waitFor(() => expect(container.querySelector('[data-ledger-try="Unavailable"]')).toBeTruthy())
    expect(screen.getByText(/29\.09\.2026 tarihli kur bulunamadı/)).toBeTruthy()
    expect(container.querySelector('[data-ledger-try-amount]')).toBeNull()
    expect(container.textContent).not.toContain(' TL (')
  })

  it('asks for the chosen rate day only after it is submitted', async () => {
    const { reads } = renderLedger(found(withTry('Calculated')))
    await waitFor(() => expect(reads.some((read) => read.method === 'partyLedger')).toBe(true))
    expect(reads.find((read) => read.method === 'partyLedger')?.request).not.toHaveProperty('rateDay')
    fireEvent.change(screen.getByLabelText('Kur günü'), { target: { value: '2026-09-30' } })
    fireEvent.click(screen.getByRole('button', { name: LEDGER_SHOW }))
    await waitFor(() => expect(reads.filter((read) => read.method === 'partyLedger').at(-1)?.request)
      .toEqual({ partyId: LEDGER_PARTY, companyAccountId: LEDGER_ACCOUNT, ...RANGE, rateDay: '2026-09-30' }))
  })
})
