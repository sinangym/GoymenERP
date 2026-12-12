/**
 * F-04 Banka Hesapları — list, approval control and propose form, with real pending promises.
 * Component evidence; SENTETIK/NOT_ENV; no API/SQL/browser.
 */

import { describe, expect, it } from 'vitest'
import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { MemoryRouter } from 'react-router'
import type { ReactNode } from 'react'
import { BankAccountProposePage } from './BankAccountProposePage'
import { BankAccountsPage } from './BankAccountsPage'
import {
  APPROVE,
  APPROVED_NOTICE,
  APPROVE_CONFIRM,
  BANK_CARD,
  BANK_CODE_SET_LINK,
  BANK_ELIGIBILITY,
  BANK_IBAN_CHANGE_APPROVE,
  BANK_IBAN_CHANGE_LINK,
  BANK_OWN_PROPOSAL,
  BANK_PENDING_IBAN_NOTICE,
  BANK_PENDING_IBAN_OWN,
  BANK_PROPOSE_LINK,
  BANK_STATE_APPROVED,
  BANK_STATE_PENDING,
  IBAN_CHANGE_APPROVED,
  IBAN_CHANGE_NEW,
  IBAN_CHANGE_PROPOSED,
  IBAN_CHANGE_REASON,
  IBAN_CHANGE_SUBMIT,
  PROPOSED_NOTICE,
  PROPOSE_BANK,
  PROPOSE_CODE,
  PROPOSE_CURRENCY,
  PROPOSE_CURRENCY_PLACEHOLDER,
  PROPOSE_ERROR,
  PROPOSE_NAME,
  PROPOSE_NO_CANDIDATES,
  PROPOSE_SUBMIT,
  PROPOSE_TYPE,
  CODE_SET_CURRENT,
  CODE_SET_DONE,
  CODE_SET_ERROR,
  CODE_SET_NEW,
  CODE_SET_SUBMIT,
  bankPendingIban,
  bankPendingIbanReason,
  currencyFallback,
} from './bankAccountText'
import { FINANCE_CAPABILITY } from './capabilities'
import { RESEND_SAME, UNKNOWN_TITLE, issueText } from './financeText'
import {
  COMPANY_A,
  NO_REPLY,
  bankAccount,
  bankAccountCard,
  body,
  failedOutcome,
  found,
  recordingPort,
  renderFinance,
  shellFor,
  type ApprovalCall,
  type ReadResponder,
} from './testHarness'

const PENDING = 'aaaaaaaa-0000-4000-8000-0000000000b1'
const OWN = 'aaaaaaaa-0000-4000-8000-0000000000b2'
const APPROVED = 'aaaaaaaa-0000-4000-8000-0000000000b3'
const TRY = 'cccccccc-0000-4000-8000-0000000000c1'
const USD = 'cccccccc-0000-4000-8000-0000000000c2'
const CURRENT_IBAN = 'TR330006100519786457841326'
const PROPOSED_IBAN = 'TR120006200519786457841327'

const account = (id: string, name: string, active: boolean, version = '1') =>
  bankAccount(COMPANY_A, { id, currencyId: TRY, displayName: name, isActive: active, isUsableForReceipt: active, version })

const MASTER = {
  companyId: COMPANY_A,
  items: [
    { account: account(APPROVED, 'SENTETIK Onaylı', true, '2'), isOwnProposal: false, card: bankAccountCard(), isOwnPendingIbanProposal: false },
    { account: account(OWN, 'SENTETIK Benim', false), isOwnProposal: true, card: bankAccountCard({ moneyEligibility: 'NotEligible', iban: null }), isOwnPendingIbanProposal: false },
    { account: account(PENDING, 'SENTETIK Bekleyen', false), isOwnProposal: false, card: bankAccountCard({ moneyEligibility: 'Undeclared' }), isOwnPendingIbanProposal: false },
  ],
}

const CANDIDATES = {
  companyId: COMPANY_A,
  items: [
    { currencyId: USD, code: 'USD', displayLabel: 'SENTETIK Dolar' },
    { currencyId: TRY, code: 'TRY', displayLabel: 'SENTETIK Lira' },
  ],
}

const ibanMaster = (isOwnPendingIbanProposal: boolean) => ({
  companyId: COMPANY_A,
  items: [
    {
      account: account(APPROVED, 'SENTETIK Onayli IBAN', true, '3'),
      isOwnProposal: false,
      card: bankAccountCard({
        iban: CURRENT_IBAN,
        pendingIbanChange: {
          iban: PROPOSED_IBAN,
          proposedBy: 'SENTETIK-proposer',
          proposedAtUtc: '2026-09-21T10:00:00Z',
          reason: 'SENTETIK banka gecisi',
        },
      }),
      isOwnPendingIbanProposal,
    },
  ],
})

function responder(master: unknown = MASTER, candidates: unknown = CANDIDATES): ReadResponder {
  return (method) => {
    if (method === 'listBankAccountMaster') return found(master)
    if (method === 'bankAccountCurrencyCandidates') return found(candidates)
    return NO_REPLY
  }
}

const routed = (ui: ReactNode) => <MemoryRouter>{ui}</MemoryRouter>
const row = (name: string) => screen.getByRole('row', { name: new RegExp(name) })

describe('F-04 list', () => {
  it('shows each account with its state and offers the approval only on another person\'s proposal', async () => {
    const { port, reads } = recordingPort(responder())
    renderFinance(routed(<BankAccountsPage />), {
      port,
      shell: shellFor(COMPANY_A, 1, [FINANCE_CAPABILITY.bankAccountsList, FINANCE_CAPABILITY.bankAccountsApprove]),
    })

    await screen.findByText('SENTETIK Bekleyen')
    expect(within(row('SENTETIK Onaylı')).getByText(BANK_STATE_APPROVED)).toBeTruthy()
    expect(within(row('SENTETIK Benim')).getByText(BANK_OWN_PROPOSAL)).toBeTruthy()
    expect(within(row('SENTETIK Benim')).queryByRole('button', { name: new RegExp(APPROVE) })).toBeNull()
    expect(within(row('SENTETIK Bekleyen')).getByText(BANK_STATE_PENDING)).toBeTruthy()
    expect(within(row('SENTETIK Bekleyen')).getByText(BANK_ELIGIBILITY.Undeclared)).toBeTruthy()
    expect(within(row('SENTETIK Bekleyen')).getByRole('button', { name: `${APPROVE}: SENTETIK Bekleyen` })).toBeTruthy()
    // Not a proposer: no candidate read, no propose link, the currency's identity instead of a guessed code.
    expect(reads.map((read) => read.method)).not.toContain('bankAccountCurrencyCandidates')
    expect(screen.queryByText(BANK_PROPOSE_LINK)).toBeNull()
    expect(within(row('SENTETIK Onaylı')).getByText(currencyFallback(TRY))).toBeTruthy()
  })

  it('without the approval control published, no row offers it', async () => {
    const { port } = recordingPort(responder())
    renderFinance(routed(<BankAccountsPage />), { port, shell: shellFor(COMPANY_A, 1, [FINANCE_CAPABILITY.bankAccountsList]) })
    await screen.findByText('SENTETIK Bekleyen')
    expect(screen.queryByRole('button', { name: new RegExp(APPROVE) })).toBeNull()
  })

  it('a proposer sees the codes from Settings\' candidates and the propose link', async () => {
    const { port } = recordingPort(responder())
    renderFinance(routed(<BankAccountsPage />), {
      port,
      shell: shellFor(COMPANY_A, 1, [FINANCE_CAPABILITY.bankAccountsList, FINANCE_CAPABILITY.bankAccountsPropose]),
    })
    await waitFor(() => expect(within(row('SENTETIK Onaylı')).getByText('TRY')).toBeTruthy())
    expect(screen.getByText(BANK_PROPOSE_LINK)).toBeTruthy()
  })

  it('an approval sends the row\'s version once, then re-reads the list', async () => {
    const { port, commands, reads } = recordingPort(responder())
    renderFinance(routed(<BankAccountsPage />), {
      port,
      shell: shellFor(COMPANY_A, 1, [FINANCE_CAPABILITY.bankAccountsList, FINANCE_CAPABILITY.bankAccountsApprove]),
    })
    fireEvent.click(await screen.findByRole('button', { name: `${APPROVE}: SENTETIK Bekleyen` }))
    fireEvent.click(screen.getByRole('button', { name: APPROVE_CONFIRM }))

    expect(commands).toHaveLength(1)
    expect(commands[0].method).toBe('approveBankAccount')
    expect(commands[0].request as ApprovalCall).toEqual({ accountId: PENDING, body: { expectedVersion: '1' } })
    const listReads = () => reads.filter((read) => read.method === 'listBankAccountMaster').length
    const before = listReads()
    await commands[0].resolve(
      body({ outcome: 'Succeeded', resource: account(PENDING, 'SENTETIK Bekleyen', true, '2'), isReplay: false, originalCorrelationId: 'SENTETIK-1', issues: [] }),
    )
    expect(await screen.findByText(APPROVED_NOTICE)).toBeTruthy()
    await waitFor(() => expect(listReads()).toBe(before + 1))
    expect(commands).toHaveLength(1)
  })

  it('an unknown approval is frozen and re-sent only with the same key', async () => {
    const { port, commands } = recordingPort(responder())
    renderFinance(routed(<BankAccountsPage />), {
      port,
      shell: shellFor(COMPANY_A, 1, [FINANCE_CAPABILITY.bankAccountsList, FINANCE_CAPABILITY.bankAccountsApprove]),
    })
    fireEvent.click(await screen.findByRole('button', { name: `${APPROVE}: SENTETIK Bekleyen` }))
    fireEvent.click(screen.getByRole('button', { name: APPROVE_CONFIRM }))
    await commands[0].resolve(NO_REPLY)

    expect(await screen.findByText(UNKNOWN_TITLE)).toBeTruthy()
    expect((screen.getByRole('button', { name: `${APPROVE}: SENTETIK Bekleyen` }) as HTMLButtonElement).disabled).toBe(true)
    fireEvent.click(screen.getByRole('button', { name: RESEND_SAME }))
    expect(commands).toHaveLength(2)
    expect(commands[1].key).toBe(commands[0].key)
  })

  it('shows a pending IBAN separately and keeps the current approved IBAN effective', async () => {
    const { port, commands } = recordingPort(responder(ibanMaster(true)))
    renderFinance(routed(<BankAccountsPage />), {
      port,
      shell: shellFor(COMPANY_A, 1, [
        FINANCE_CAPABILITY.bankAccountsList,
        FINANCE_CAPABILITY.bankAccountsPropose,
        FINANCE_CAPABILITY.bankAccountsApprove,
      ]),
    })

    const accountRow = await screen.findByRole('row', { name: /SENTETIK Onayli IBAN/ })
    expect(accountRow.textContent).toContain(`${BANK_CARD.iban}: ${CURRENT_IBAN}`)
    // YOL-D118: an account proposed without a code says so instead of showing a blank.
    expect(accountRow.textContent).toContain(`${BANK_CARD.code}: ${BANK_CARD.noCode}`)
    expect(within(accountRow).getByText(bankPendingIban(PROPOSED_IBAN))).toBeTruthy()
    expect(within(accountRow).getByText(bankPendingIbanReason('SENTETIK banka gecisi'))).toBeTruthy()
    expect(within(accountRow).getByText(BANK_PENDING_IBAN_NOTICE)).toBeTruthy()
    expect(within(accountRow).getByText(BANK_PENDING_IBAN_OWN)).toBeTruthy()
    expect(within(accountRow).queryByRole('button', { name: BANK_IBAN_CHANGE_APPROVE })).toBeNull()
    expect(within(accountRow).queryByRole('button', { name: BANK_IBAN_CHANGE_LINK })).toBeNull()
    expect(commands).toHaveLength(0)
  })

  it('a different checker approves the pending IBAN with the row version and re-reads', async () => {
    const { port, commands, reads } = recordingPort(responder(ibanMaster(false)))
    renderFinance(routed(<BankAccountsPage />), {
      port,
      shell: shellFor(COMPANY_A, 1, [FINANCE_CAPABILITY.bankAccountsList, FINANCE_CAPABILITY.bankAccountsApprove]),
    })

    fireEvent.click(await screen.findByRole('button', { name: BANK_IBAN_CHANGE_APPROVE }))
    expect(commands).toHaveLength(1)
    expect(commands[0]).toMatchObject({
      method: 'approveBankAccountIbanChange',
      request: { accountId: APPROVED, body: { expectedVersion: '3' } },
    })
    const before = reads.filter((read) => read.method === 'listBankAccountMaster').length
    await commands[0].resolve(
      body({
        outcome: 'Succeeded',
        resource: account(APPROVED, 'SENTETIK Onayli IBAN', true, '4'),
        isReplay: false,
        originalCorrelationId: 'SENTETIK-iban-approval',
        issues: [],
      }),
    )
    expect(await screen.findByText(IBAN_CHANGE_APPROVED)).toBeTruthy()
    await waitFor(() => expect(reads.filter((read) => read.method === 'listBankAccountMaster')).toHaveLength(before + 1))
  })

  it('proposes a trimmed IBAN change without replacing the displayed approved value', async () => {
    const { port, commands } = recordingPort(responder({
      companyId: COMPANY_A,
      items: [{
        account: account(APPROVED, 'SENTETIK Onayli IBAN', true, '2'),
        isOwnProposal: false,
        card: bankAccountCard({ iban: CURRENT_IBAN, pendingIbanChange: null }),
        isOwnPendingIbanProposal: false,
      }],
    }))
    renderFinance(routed(<BankAccountsPage />), {
      port,
      shell: shellFor(COMPANY_A, 1, [FINANCE_CAPABILITY.bankAccountsList, FINANCE_CAPABILITY.bankAccountsPropose]),
    })

    const accountRow = await screen.findByRole('row', { name: /SENTETIK Onayli IBAN/ })
    fireEvent.click(within(accountRow).getByRole('button', { name: BANK_IBAN_CHANGE_LINK }))
    fireEvent.change(within(accountRow).getByLabelText(IBAN_CHANGE_NEW), { target: { value: ` ${PROPOSED_IBAN} ` } })
    fireEvent.change(within(accountRow).getByLabelText(IBAN_CHANGE_REASON), { target: { value: ' SENTETIK banka gecisi ' } })
    fireEvent.click(within(accountRow).getByRole('button', { name: IBAN_CHANGE_SUBMIT }))

    expect(commands).toHaveLength(1)
    expect(commands[0]).toMatchObject({
      method: 'proposeBankAccountIbanChange',
      request: {
        accountId: APPROVED,
        body: { expectedVersion: '2', iban: PROPOSED_IBAN, reason: 'SENTETIK banka gecisi' },
      },
    })
    expect(accountRow.textContent).toContain(`${BANK_CARD.iban}: ${CURRENT_IBAN}`)
    await commands[0].resolve(
      body({
        outcome: 'Succeeded',
        resource: account(APPROVED, 'SENTETIK Onayli IBAN', true, '3'),
        isReplay: false,
        originalCorrelationId: 'SENTETIK-iban-proposal',
        issues: [],
      }),
    )
    expect(await screen.findByText(IBAN_CHANGE_PROPOSED)).toBeTruthy()
  })
})

describe('F-04 propose', () => {
  it('offers Settings\' candidates as given with nothing preselected, and sends exactly the proposal', async () => {
    const { port, commands } = recordingPort(responder())
    renderFinance(routed(<BankAccountProposePage />), { port })

    const select = (await screen.findByLabelText(PROPOSE_CURRENCY)) as HTMLSelectElement
    expect(select.value).toBe('')
    expect(Array.from(select.options).map((option) => option.textContent)).toEqual([
      PROPOSE_CURRENCY_PLACEHOLDER,
      'USD — SENTETIK Dolar',
      'TRY — SENTETIK Lira',
    ])

    // Nothing chosen: refused locally, nothing sent.
    fireEvent.change(screen.getByLabelText(PROPOSE_NAME), { target: { value: 'SENTETIK Ana' } })
    fireEvent.click(screen.getByRole('button', { name: PROPOSE_SUBMIT }))
    expect(screen.getByText(PROPOSE_ERROR.currencyRequired)).toBeTruthy()
    expect(commands).toHaveLength(0)

    fireEvent.change(screen.getByLabelText(PROPOSE_BANK), { target: { value: 'SENTETIK Banka' } })
    fireEvent.change(screen.getByLabelText(PROPOSE_TYPE), { target: { value: 'SENTETIK Vadesiz' } })
    fireEvent.change(select, { target: { value: TRY } })
    fireEvent.click(screen.getByRole('button', { name: PROPOSE_SUBMIT }))
    expect(commands).toHaveLength(1)
    expect(commands[0].method).toBe('proposeBankAccount')
    expect(commands[0].request).toEqual({
      displayName: 'SENTETIK Ana',
      currencyId: TRY,
      bankName: 'SENTETIK Banka',
      accountType: 'SENTETIK Vadesiz',
      moneyMovementEligible: false,
      branchName: null,
      branchCode: null,
      iban: null,
      accountNumber: null,
      code: null,
    })

    await commands[0].resolve(
      body({ outcome: 'Succeeded', resource: account(PENDING, 'SENTETIK Ana', false), isReplay: false, originalCorrelationId: 'SENTETIK-1', issues: [] }),
    )
    expect(await screen.findByText(PROPOSED_NOTICE)).toBeTruthy()
    // The form is closed: a second proposal cannot be sent from it.
    expect(screen.queryByRole('button', { name: PROPOSE_SUBMIT })).toBeNull()
  })

  it('sends the optional bank account code trimmed and leaves its rule to the server (YOL-D118)', async () => {
    const { port, commands } = recordingPort(responder())
    renderFinance(routed(<BankAccountProposePage />), { port })
    fireEvent.change(await screen.findByLabelText(PROPOSE_NAME), { target: { value: 'SENTETIK Ana' } })
    fireEvent.change(screen.getByLabelText(new RegExp(`^${PROPOSE_CODE}`)), { target: { value: ' snt-bnk-01 ' } })
    fireEvent.change(screen.getByLabelText(PROPOSE_BANK), { target: { value: 'SENTETIK Banka' } })
    fireEvent.change(screen.getByLabelText(PROPOSE_TYPE), { target: { value: 'SENTETIK Vadesiz' } })
    fireEvent.change(screen.getByLabelText(PROPOSE_CURRENCY), { target: { value: TRY } })
    fireEvent.click(screen.getByRole('button', { name: PROPOSE_SUBMIT }))
    expect(commands).toHaveLength(1)
    expect(commands[0].request).toEqual(expect.objectContaining({ code: 'snt-bnk-01' }))
  })

  it.each([
    ['bank_account_code_taken', 'codeTaken'],
    ['bank_account_code_invalid', 'codeInvalid'],
  ] as const)('shows the server\'s %s refusal at the code field until the code is edited (YOL-D118)', async (issue, error) => {
    const { port, commands } = recordingPort(responder())
    renderFinance(routed(<BankAccountProposePage />), { port })
    fireEvent.change(await screen.findByLabelText(PROPOSE_NAME), { target: { value: 'SENTETIK Ana' } })
    const codeInput = screen.getByLabelText(new RegExp(`^${PROPOSE_CODE}`)) as HTMLInputElement
    fireEvent.change(codeInput, { target: { value: 'SNT-BNK-01' } })
    fireEvent.change(screen.getByLabelText(PROPOSE_BANK), { target: { value: 'SENTETIK Banka' } })
    fireEvent.change(screen.getByLabelText(PROPOSE_TYPE), { target: { value: 'SENTETIK Vadesiz' } })
    fireEvent.change(screen.getByLabelText(PROPOSE_CURRENCY), { target: { value: TRY } })
    fireEvent.click(screen.getByRole('button', { name: PROPOSE_SUBMIT }))
    expect(commands).toHaveLength(1)
    expect(codeInput.getAttribute('aria-invalid')).toBe('false')

    await commands[0].resolve(failedOutcome('ValidationFailed', { issues: [{ field: 'code', code: issue }] }))

    // The field itself carries the server's answer, described by the message next to it.
    const fieldError = await screen.findByText(PROPOSE_ERROR[error])
    expect(codeInput.getAttribute('aria-invalid')).toBe('true')
    expect(codeInput.getAttribute('aria-describedby')).toBe(fieldError.id)
    // The command panel still tells the refusal as a whole.
    expect(screen.getByRole('alert').textContent).toContain(issueText(issue))
    // Nothing was proposed: the form stays open.
    expect(screen.queryByText(PROPOSED_NOTICE)).toBeNull()

    // Editing the code clears the field's message; the server decides again on the next attempt.
    fireEvent.change(codeInput, { target: { value: 'SNT-BNK-02' } })
    expect(screen.queryByText(PROPOSE_ERROR[error])).toBeNull()
    expect(codeInput.getAttribute('aria-invalid')).toBe('false')
  })

  it('does not put another member\'s refusal on the code field (YOL-D118)', async () => {
    const { port, commands } = recordingPort(responder())
    renderFinance(routed(<BankAccountProposePage />), { port })
    fireEvent.change(await screen.findByLabelText(PROPOSE_NAME), { target: { value: 'SENTETIK Ana' } })
    const codeInput = screen.getByLabelText(new RegExp(`^${PROPOSE_CODE}`)) as HTMLInputElement
    fireEvent.change(codeInput, { target: { value: 'SNT-BNK-01' } })
    fireEvent.change(screen.getByLabelText(PROPOSE_BANK), { target: { value: 'SENTETIK Banka' } })
    fireEvent.change(screen.getByLabelText(PROPOSE_TYPE), { target: { value: 'SENTETIK Vadesiz' } })
    fireEvent.change(screen.getByLabelText(PROPOSE_CURRENCY), { target: { value: TRY } })
    fireEvent.click(screen.getByRole('button', { name: PROPOSE_SUBMIT }))
    await commands[0].resolve(failedOutcome('ValidationFailed', { issues: [{ field: 'iban', code: 'bank_account_code_taken' }] }))
    expect(await screen.findByRole('alert')).toBeTruthy()
    expect(codeInput.getAttribute('aria-invalid')).toBe('false')
    expect(screen.queryByText(PROPOSE_ERROR.codeTaken)).toBeNull()
  })

  it('shows the stored code on the card line (YOL-D118)', async () => {
    const { port } = recordingPort(responder({
      companyId: COMPANY_A,
      items: [{
        account: bankAccount(COMPANY_A, { displayName: 'SENTETIK Kodlu' }),
        isOwnProposal: false,
        card: bankAccountCard({ code: 'SNT-BNK-01' }),
        isOwnPendingIbanProposal: false,
      }],
    }))
    renderFinance(routed(<BankAccountsPage />), { port, shell: shellFor(COMPANY_A, 1, [FINANCE_CAPABILITY.bankAccountsList]) })
    const accountRow = await screen.findByRole('row', { name: /SENTETIK Kodlu/ })
    expect(accountRow.textContent).toContain(`${BANK_CARD.code}: SNT-BNK-01`)
  })

  it('refuses a name with surrounding spaces before sending', async () => {
    const { port, commands } = recordingPort(responder())
    renderFinance(routed(<BankAccountProposePage />), { port })
    fireEvent.change(await screen.findByLabelText(PROPOSE_NAME), { target: { value: ' SENTETIK ' } })
    fireEvent.change(screen.getByLabelText(PROPOSE_CURRENCY), { target: { value: TRY } })
    fireEvent.click(screen.getByRole('button', { name: PROPOSE_SUBMIT }))
    expect(screen.getByText(PROPOSE_ERROR.nameSpaces)).toBeTruthy()
    expect(commands).toHaveLength(0)
  })

  it('says so when the company has no currency candidates', async () => {
    const { port } = recordingPort(responder(MASTER, { companyId: COMPANY_A, items: [] }))
    renderFinance(routed(<BankAccountProposePage />), { port })
    expect(await screen.findByText(PROPOSE_NO_CANDIDATES)).toBeTruthy()
    expect(screen.queryByRole('button', { name: PROPOSE_SUBMIT })).toBeNull()
  })
})

describe('F-04 bank account code (YOL-D118, SINAN-CEVAP 7660186861 md.3 "Tek adımda")', () => {
  const proposer = () => shellFor(COMPANY_A, 1, [FINANCE_CAPABILITY.bankAccountsList, FINANCE_CAPABILITY.bankAccountsPropose])
  const openCodeForm = async (name: string) => {
    fireEvent.click(await screen.findByRole('button', { name: `${BANK_CODE_SET_LINK}: ${name}` }))
    return screen.getByLabelText(CODE_SET_NEW) as HTMLInputElement
  }
  const listReads = (reads: readonly { method: string }[]) => reads.filter((read) => read.method === 'listBankAccountMaster').length

  it('is not offered to a caller who may not propose bank accounts', async () => {
    const { port } = recordingPort(responder())
    renderFinance(routed(<BankAccountsPage />), {
      port,
      shell: shellFor(COMPANY_A, 1, [FINANCE_CAPABILITY.bankAccountsList, FINANCE_CAPABILITY.bankAccountsApprove]),
    })
    await screen.findByText('SENTETIK Bekleyen')
    expect(screen.queryByRole('button', { name: new RegExp(BANK_CODE_SET_LINK) })).toBeNull()
  })

  it('is offered on approved and pending accounts and sends the trimmed code with the row version in one step', async () => {
    const { port, commands, reads } = recordingPort(responder())
    renderFinance(routed(<BankAccountsPage />), { port, shell: proposer() })
    await screen.findByText('SENTETIK Bekleyen')
    expect(within(row('SENTETIK Bekleyen')).getByRole('button', { name: `${BANK_CODE_SET_LINK}: SENTETIK Bekleyen` })).toBeTruthy()

    const input = await openCodeForm('SENTETIK Onaylı')
    expect(screen.getByText(CODE_SET_CURRENT(null))).toBeTruthy()
    // Nothing entered: refused locally, nothing sent.
    fireEvent.click(screen.getByRole('button', { name: CODE_SET_SUBMIT }))
    expect(screen.getByText(CODE_SET_ERROR.codeRequired)).toBeTruthy()
    expect(input.getAttribute('aria-invalid')).toBe('true')
    expect(commands).toHaveLength(0)

    fireEvent.change(input, { target: { value: ' snt-bnk-01 ' } })
    expect(screen.queryByText(CODE_SET_ERROR.codeRequired)).toBeNull()
    fireEvent.click(screen.getByRole('button', { name: CODE_SET_SUBMIT }))
    expect(commands).toHaveLength(1)
    expect(commands[0]).toMatchObject({
      method: 'setBankAccountCode',
      request: { accountId: APPROVED, body: { expectedVersion: '2', code: 'snt-bnk-01' } },
    })
    const before = listReads(reads)
    await commands[0].resolve(
      body({ outcome: 'Succeeded', resource: account(APPROVED, 'SENTETIK Onaylı', true, '3'), isReplay: false, originalCorrelationId: 'SENTETIK-code', issues: [] }),
    )
    expect(await screen.findByText(CODE_SET_DONE)).toBeTruthy()
    // The list is the server's: re-read once, never a locally patched card.
    await waitFor(() => expect(listReads(reads)).toBe(before + 1))
  })

  it.each([
    ['bank_account_code_taken', 'codeTaken'],
    ['bank_account_code_invalid', 'codeInvalid'],
    ['bank_account_code_unchanged', 'codeUnchanged'],
    ['bank_account_code_required', 'codeRequired'],
  ] as const)('shows the server\'s %s refusal at the code field until the code is edited', async (issue, error) => {
    const { port, commands } = recordingPort(responder())
    renderFinance(routed(<BankAccountsPage />), { port, shell: proposer() })
    const input = await openCodeForm('SENTETIK Bekleyen')
    fireEvent.change(input, { target: { value: 'SNT-BNK-01' } })
    fireEvent.click(screen.getByRole('button', { name: CODE_SET_SUBMIT }))
    expect(commands[0].request).toEqual({ accountId: PENDING, body: { expectedVersion: '1', code: 'SNT-BNK-01' } })

    await commands[0].resolve(failedOutcome('ValidationFailed', { issues: [{ field: 'code', code: issue }] }))

    const message = await screen.findByText(CODE_SET_ERROR[error])
    // The form was frozen while the command was in flight; the field is the one on screen now, with the code kept.
    const field = screen.getByLabelText(CODE_SET_NEW) as HTMLInputElement
    expect(field.value).toBe('SNT-BNK-01')
    expect(field.getAttribute('aria-invalid')).toBe('true')
    expect(field.getAttribute('aria-describedby')).toBe(message.id)
    expect(screen.getByRole('alert').textContent).toContain(issueText(issue))
    fireEvent.change(field, { target: { value: 'SNT-BNK-02' } })
    expect(screen.queryByText(CODE_SET_ERROR[error])).toBeNull()
    expect(field.getAttribute('aria-invalid')).toBe('false')
  })

  it('a stale version is refused by the server and the list is re-read', async () => {
    const { port, commands, reads } = recordingPort(responder())
    renderFinance(routed(<BankAccountsPage />), { port, shell: proposer() })
    const input = await openCodeForm('SENTETIK Onaylı')
    fireEvent.change(input, { target: { value: 'SNT-BNK-01' } })
    fireEvent.click(screen.getByRole('button', { name: CODE_SET_SUBMIT }))
    const before = listReads(reads)
    await commands[0].resolve(
      failedOutcome('VersionConflict', { issues: [{ field: 'expectedVersion', code: 'version_conflict' }] }),
    )
    expect((await screen.findByRole('alert')).textContent).toContain(issueText('version_conflict'))
    await waitFor(() => expect(listReads(reads)).toBe(before + 1))
    expect(screen.queryByText(CODE_SET_DONE)).toBeNull()
  })

  it('an unknown answer freezes the control and is re-sent only with the same key', async () => {
    const { port, commands } = recordingPort(responder())
    renderFinance(routed(<BankAccountsPage />), { port, shell: proposer() })
    const input = await openCodeForm('SENTETIK Onaylı')
    fireEvent.change(input, { target: { value: 'SNT-BNK-01' } })
    fireEvent.click(screen.getByRole('button', { name: CODE_SET_SUBMIT }))
    await commands[0].resolve(NO_REPLY)

    expect(await screen.findByText(UNKNOWN_TITLE)).toBeTruthy()
    const opener = screen.getByRole('button', { name: `${BANK_CODE_SET_LINK}: SENTETIK Onaylı` }) as HTMLButtonElement
    expect(opener.disabled).toBe(true)
    fireEvent.click(screen.getByRole('button', { name: RESEND_SAME }))
    expect(commands).toHaveLength(2)
    expect(commands[1].key).toBe(commands[0].key)
    expect(commands[1].request).toEqual(commands[0].request)
  })
})
