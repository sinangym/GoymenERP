/**
 * FNS-D276 — the endorsee's collection verified with a document on the portfolio screen: the single
 * settlement sends its evidence block (and refuses to leave without it), the revoked settlement needs its reason, the
 * verified step shows its document, the Finance review list (loading / empty / refused / unavailable / malformed) and the
 * strict decoders. Component/DOM and decoder evidence only; SENTETIK data.
 */

import { describe, expect, it } from 'vitest'
import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { CustomerInstrumentPortfolio } from './CustomerInstruments'
import { SettlementReviewsPanel, evidenceOf } from './CustomerInstrumentSettlementEvidence'
import {
  decodeCustomerInstrumentDetail,
  decodeCustomerInstrumentSettlementReviewPage,
  decodeSettlementEvidence,
} from './customerInstrumentContract'
import {
  INSTRUMENT_COMPANY,
  INSTRUMENT_CURRENCY,
  INSTRUMENT_ID,
  SUPPLIER_ACCOUNT,
  SUPPLIER_PARTY,
  detailBody,
  instrumentBody,
  movementBody,
} from './customerInstrumentFixtures'
import { EVIDENCE, EVIDENCE_KIND_LABEL, ISSUE_TEXT, REVIEW, REVOKE } from './customerInstrumentText'
import { NO_REPLY, bankPage, body, found, recordingPort, renderFinance } from './testHarness'
import type { AmountView } from './contract'
import { amountShown, amountText } from './sourceView'

const PANEL = 'Müşteri çeki · SENTETIK-CEK-1'
const SETTLE = 'Ciro edilen evrakın tahsilini belgeyle teyit et'
const REVOKE_LABEL = 'Tahsil teyidini geri al (karşılıksız döndü)'
const REVIEW_ID = 'e1000000-0000-4000-8000-00000000000e'

function endorsed(overrides: Record<string, unknown> = {}) {
  return instrumentBody({ status: 'Endorsed', version: '2', statusChangedOn: '2026-09-26', endorseePartyId: SUPPLIER_PARTY,
    endorseeCompanyAccountId: SUPPLIER_ACCOUNT, ...overrides })
}

function money(amount: string) {
  return { disclosure: 'Visible', money: { amount, currencyId: INSTRUMENT_CURRENCY } }
}

function review(overrides: Record<string, unknown> = {}) {
  return {
    id: REVIEW_ID, companyId: INSTRUMENT_COMPANY, instrumentId: INSTRUMENT_ID, kind: 'Cheque', serialNumber: 'SENTETIK-CEK-1',
    partyId: 'c5000000-0000-4000-8000-000000000005', companyAccountId: 'c6000000-0000-4000-8000-000000000006',
    currencyId: INSTRUMENT_CURRENCY, faceAmount: money('100000'), usedAmount: money('80000'), unusedAmount: money('20000'),
    reason: 'SENTETIK banka karşılıksız bildirdi', revokedOn: '2026-11-02', status: 'Open', recordedBy: 'SENTETIK-finance',
    recordedAtUtc: '2026-11-02T09:00:00+00:00',
    ...overrides,
  }
}

function portfolioPort(detail: () => Record<string, unknown>) {
  return recordingPort((method, scope) => {
    if (method === 'listBankAccounts') return found(bankPage(scope.companyId))
    if (method === 'listCustomerInstruments') return found({ companyId: scope.companyId, items: [instrumentBody()], nextCursor: null })
    if (method === 'customerInstrumentDetail') return found(detail())
    return NO_REPLY
  })
}

describe('Verified endorsement settlement (FNS-D276)', () => {
  it('sends the settlement with its document and refuses to send it without one', async () => {
    const { port, commands } = portfolioPort(() => detailBody(endorsed(), ['Dishonour', 'SettleEndorsement'],
      [movementBody(), movementBody({ version: '2', fromStatus: 'InPortfolio', toStatus: 'Endorsed', occurredOn: '2026-09-26' })]))
    renderFinance(<CustomerInstrumentPortfolio selectedId={INSTRUMENT_ID} onSelect={() => {}} />, { port, router: true })
    const panel = await screen.findByRole('region', { name: PANEL })
    fireEvent.click(within(panel).getByRole('button', { name: SETTLE }))
    const form = within(panel).getByRole('form', { name: SETTLE })
    within(form).getByText(EVIDENCE.notice)
    fireEvent.change(within(form).getByLabelText('İşlem tarihi'), { target: { value: '2026-10-20' } })
    fireEvent.click(within(form).getByRole('button', { name: 'Onayla' }))
    await within(form).findByText(EVIDENCE.required)
    expect(commands).toHaveLength(0)

    const group = within(form).getByRole('group', { name: EVIDENCE.legend })
    fireEvent.change(within(group).getByLabelText(EVIDENCE.kind), { target: { value: 'Other' } })
    fireEvent.change(within(group).getByLabelText(EVIDENCE.reference), { target: { value: ' SENTETIK-YAZI-7 ' } })
    fireEvent.change(within(group).getByLabelText(EVIDENCE.documentOn), { target: { value: '2026-10-18' } })
    fireEvent.click(within(form).getByRole('button', { name: 'Onayla' }))
    // "Other" needs its description.
    await within(form).findByText(EVIDENCE.descriptionRequired)
    expect(commands).toHaveLength(0)
    fireEvent.change(within(group).getByLabelText(EVIDENCE.description), { target: { value: 'SENTETIK noter yazısı' } })
    fireEvent.click(within(form).getByRole('button', { name: 'Onayla' }))
    await waitFor(() => expect(commands).toHaveLength(1))
    expect(commands[0].method).toBe('changeCustomerInstrumentStatus')
    expect(commands[0].request).toEqual({
      instrumentId: INSTRUMENT_ID, expectedVersion: '2', transition: 'SettleEndorsement', occurredOn: '2026-10-20',
      treasuryAccountId: null, note: null,
      evidence: { kind: 'Other', reference: 'SENTETIK-YAZI-7', documentOn: '2026-10-18', description: 'SENTETIK noter yazısı' },
    })

    // The reused document's 409 is said in the user's words.
    await commands[0].resolve(body({ outcome: 'VersionConflict', resource: null, isReplay: false,
      originalCorrelationId: 'SENTETIK-corr', issues: [{ field: 'evidence.reference', code: 'endorsement_evidence_reused' }] }))
    await within(form).findByText(ISSUE_TEXT.endorsement_evidence_reused, { exact: false })
  })

  it('needs a reason to revoke a verified settlement and shows the verified step\'s document', async () => {
    const settled = endorsed({ status: 'EndorsementSettled', version: '3', statusChangedOn: '2026-10-20' })
    const { port, commands } = portfolioPort(() => detailBody(settled, ['RevokeEndorsementSettlement'], [
      movementBody(),
      movementBody({ version: '2', fromStatus: 'InPortfolio', toStatus: 'Endorsed', occurredOn: '2026-09-26' }),
      movementBody({ version: '3', fromStatus: 'Endorsed', toStatus: 'EndorsementSettled', occurredOn: '2026-10-20',
        evidence: { kind: 'BankStatementLine', reference: 'SENTETIK-EKSTRE-1', documentOn: '2026-10-19' } }),
    ]))
    renderFinance(<CustomerInstrumentPortfolio selectedId={INSTRUMENT_ID} onSelect={() => {}} />, { port, router: true })
    const panel = await screen.findByRole('region', { name: PANEL })
    within(panel).getByText(EVIDENCE.shown(EVIDENCE_KIND_LABEL.BankStatementLine, 'SENTETIK-EKSTRE-1', '2026-10-19'),
      { exact: false })
    fireEvent.click(within(panel).getByRole('button', { name: REVOKE_LABEL }))
    const form = within(panel).getByRole('form', { name: REVOKE_LABEL })
    within(form).getByText(REVOKE.notice)
    fireEvent.change(within(form).getByLabelText('İşlem tarihi'), { target: { value: '2026-11-02' } })
    fireEvent.click(within(form).getByRole('button', { name: 'Onayla' }))
    await within(form).findByText(REVOKE.reasonRequired)
    expect(commands).toHaveLength(0)
    fireEvent.change(within(form).getByLabelText(REVOKE.reason), { target: { value: 'SENTETIK banka karşılıksız bildirdi' } })
    fireEvent.click(within(form).getByRole('button', { name: 'Onayla' }))
    await waitFor(() => expect(commands).toHaveLength(1))
    expect(commands[0].request).toEqual({
      instrumentId: INSTRUMENT_ID, expectedVersion: '3', transition: 'RevokeEndorsementSettlement', occurredOn: '2026-11-02',
      treasuryAccountId: null, note: 'SENTETIK banka karşılıksız bildirdi',
    })
  })
})

describe('Revoked settlement review list (FNS-D276)', () => {
  it('lists the open reviews with the used and the unused part as the server discloses them', async () => {
    const { port } = recordingPort((method, scope) => method === 'customerInstrumentSettlementReviews'
      ? found({ companyId: scope.companyId, items: [review()], windowFull: true })
      : NO_REPLY)
    renderFinance(<SettlementReviewsPanel />, { port })
    const panel = await screen.findByRole('region', { name: REVIEW.title })
    const table = await within(panel).findByRole('table', { name: REVIEW.caption })
    const cells = within(table).getAllByRole('cell').map((cell) => cell.textContent)
    expect(cells).toContain(amountText(amountShown(money('80000') as AmountView)))
    expect(cells).toContain(amountText(amountShown(money('20000') as AmountView)))
    expect(cells).toContain('SENTETIK banka karşılıksız bildirdi')
    within(panel).getByText(REVIEW.windowFull)
  })

  it('says when there is nothing to review and hides itself without the portfolio grant', async () => {
    const empty = recordingPort((method, scope) => method === 'customerInstrumentSettlementReviews'
      ? found({ companyId: scope.companyId, items: [], windowFull: false })
      : NO_REPLY)
    const view = renderFinance(<SettlementReviewsPanel />, { port: empty.port })
    await screen.findByText(REVIEW.empty)
    view.unmount()

    const denied = recordingPort((method) => method === 'customerInstrumentSettlementReviews'
      ? body({ outcome: 'Denied', resource: null })
      : NO_REPLY)
    renderFinance(<SettlementReviewsPanel />, { port: denied.port })
    await waitFor(() => expect(screen.queryByRole('region', { name: REVIEW.title })).toBeNull())
  })

  it('does not render a malformed list', async () => {
    const { port } = recordingPort((method, scope) => method === 'customerInstrumentSettlementReviews'
      ? found({ companyId: scope.companyId, items: [review({ usedAmount: { disclosure: 'Redacted', money: null } })],
        windowFull: false })
      : NO_REPLY)
    renderFinance(<SettlementReviewsPanel />, { port })
    const panel = await screen.findByRole('region', { name: REVIEW.title })
    await waitFor(() => expect(within(panel).queryByRole('table')).toBeNull())
  })
})

describe('FNS-D276 decoders', () => {
  it('reads a verified settlement step and refuses evidence anywhere else', () => {
    const settledStep = movementBody({ version: '3', fromStatus: 'Endorsed', toStatus: 'EndorsementSettled',
      occurredOn: '2026-10-20', evidence: { kind: 'EndorseeWrittenConfirmation', reference: 'SENTETIK-YAZI-1',
        documentOn: '2026-10-20' } })
    const detail = (step: Record<string, unknown>) => decodeCustomerInstrumentDetail(
      detailBody(endorsed({ status: 'EndorsementSettled', version: '3' }), ['RevokeEndorsementSettlement'], [step]),
      INSTRUMENT_COMPANY)
    const decoded = detail(settledStep)
    expect(decoded.ok && decoded.value.movements[0].evidence?.reference).toBe('SENTETIK-YAZI-1')
    // An earlier (unverified) settlement has none: null, never invented.
    const plain = detail(movementBody({ version: '3', fromStatus: 'Endorsed', toStatus: 'EndorsementSettled' }))
    expect(plain.ok && plain.value.movements[0].evidence).toBeNull()
    // Evidence on another step, dated after the step, an untrimmed reference or "other" without description: refused.
    expect(detail({ ...settledStep, toStatus: 'Bounced' }).ok).toBe(false)
    expect(decodeSettlementEvidence({ kind: 'BankStatementLine', reference: 'X', documentOn: '2026-10-21' }, '2026-10-20'))
      .toBeNull()
    expect(decodeSettlementEvidence({ kind: 'BankStatementLine', reference: ' X', documentOn: '2026-10-20' }, '2026-10-20'))
      .toBeNull()
    expect(decodeSettlementEvidence({ kind: 'Other', reference: 'X', documentOn: '2026-10-20' }, '2026-10-20')).toBeNull()
    expect(decodeSettlementEvidence({ kind: 'Unknown', reference: 'X', documentOn: '2026-10-20' }, '2026-10-20')).toBeNull()
  })

  it('reads the review page strictly', () => {
    const page = (items: readonly unknown[], companyId = INSTRUMENT_COMPANY) =>
      decodeCustomerInstrumentSettlementReviewPage({ companyId, items, windowFull: false }, INSTRUMENT_COMPANY)
    expect(page([review()]).ok).toBe(true)
    // Zero is a real figure for the used / unused part.
    expect(page([review({ usedAmount: money('0'), unusedAmount: money('100000') })]).ok).toBe(true)
    expect(page([review({ status: 'Closed' })]).ok).toBe(false)
    expect(page([review({ extra: 1 })]).ok).toBe(false)
    expect(page([review()], 'bbbbbbbb-0000-4000-8000-000000000002').ok).toBe(false)
    expect(page([review({ unusedAmount: { disclosure: 'Visible', money: { amount: '1', currencyId: SUPPLIER_PARTY } } })]).ok)
      .toBe(false)
  })

  it('builds the request block only when complete (trimmed, description left out when empty)', () => {
    expect(evidenceOf({ kind: 'BankStatementLine', reference: ' A-1 ', documentOn: '2026-10-20', description: ' ' }))
      .toEqual({ ok: true, evidence: { kind: 'BankStatementLine', reference: 'A-1', documentOn: '2026-10-20' } })
    expect(evidenceOf({ kind: '', reference: 'A-1', documentOn: '2026-10-20', description: '' }).ok).toBe(false)
    expect(evidenceOf({ kind: 'BankStatementLine', reference: 'x'.repeat(129), documentOn: '2026-10-20', description: '' }).ok)
      .toBe(false)
  })
})
