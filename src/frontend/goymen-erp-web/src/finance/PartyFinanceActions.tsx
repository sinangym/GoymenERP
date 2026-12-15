/**
 * The Finance entries offered on a Cari account (Cari 360): a new receipt draft, a received customer cheque / note, an
 * issued (given) cheque / note and an outgoing bank payment, each opened with this party account already chosen.
 *
 * Finance owns the routes and their capabilities; each link is offered only when the shell published that route's own
 * capability (a link that exists in order to be refused is worse than none). The target screen reads the account again
 * and the server checks every command; nothing is decided here.
 */

import { Link } from 'react-router'
import { useShellState } from '../shell/shellContext'
import { hasCapability } from '../shell/shellState'
import {
  FINANCE_CAPABILITY,
  givenInstrumentIssuePath,
  manualBankPaymentStartPath,
  receiptDraftPath,
} from './capabilities'
import { PARTY_FINANCE_ACTIONS_TEXT as T } from './partyFinanceEntryText'

export function PartyFinanceActions({
  partyId,
  companyAccountId,
  linkClassName,
}: {
  readonly partyId: string
  readonly companyAccountId: string
  readonly linkClassName?: string
}) {
  const shell = useShellState()
  const canDraftReceipt = hasCapability(shell, FINANCE_CAPABILITY.receiptsDraft)
  const canOpenGiven = hasCapability(shell, FINANCE_CAPABILITY.givenInstrumentsList)
  const canCreatePayment = hasCapability(shell, FINANCE_CAPABILITY.manualBankPaymentsCreate)
  if (!canDraftReceipt && !canOpenGiven && !canCreatePayment) return null
  return (
    <nav aria-label={T.label} data-testid="party-finance-actions">
      {canDraftReceipt ? (
        <>
          <Link className={linkClassName} to={receiptDraftPath(partyId, companyAccountId)}>{T.receiptDraft}</Link>{' '}
          <Link className={linkClassName} to={receiptDraftPath(partyId, companyAccountId, 'cheque')}>
            {T.receiveInstrument}
          </Link>{' '}
        </>
      ) : null}
      {canOpenGiven ? (
        <>
          <Link className={linkClassName} to={givenInstrumentIssuePath(partyId, companyAccountId)}>{T.givenInstrument}</Link>{' '}
        </>
      ) : null}
      {canCreatePayment ? (
        <Link className={linkClassName} to={manualBankPaymentStartPath(partyId, companyAccountId)}>{T.outgoingPayment}</Link>
      ) : null}
    </nav>
  )
}
