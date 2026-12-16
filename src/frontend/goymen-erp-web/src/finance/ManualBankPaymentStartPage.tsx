import { useMemo, useState } from 'react'
import { fetchCounterparties } from '../cari/api'
import { CariQuickCreate } from '../cari/CariQuickCreate'
import { findQuickCreatedOffer } from '../cari/quickCreateSelection'
import type { CounterpartyListItem } from '../cari/contract'
import { PartyPicker, type PartyPickerSelection } from '../cari/PartyPicker'
import { partyPickerLabel } from '../cari/partyPickerText'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { StateBlock } from '../shell/StateBlock'
import { decodeBankAccountMasterPage, type BankAccountMasterItem } from './bankAccountContract'
import { draftContextRequestFor } from './draftContext'
import { useDraftContext, useFinanceRead } from './financePort'
import { financePartyLabel } from './partyLabel'
import { MANUAL_BANK_PAYMENT_START_TEXT } from './partyFinanceEntryText'
import {
  CASH_ACCOUNTS_SUBJECT,
  CASH_ACCOUNT_FIELD,
  CASH_PAYMENT_START_INTRO,
  CASH_PAYMENT_TITLE,
  NO_USABLE_CASH_ACCOUNT,
  TREASURY_KIND_FIELD,
  TREASURY_KIND_LABEL,
} from './cashTreasuryText'
import { useCashTreasuryAccounts } from './useCashTreasuryAccounts'

export interface ManualBankPaymentEntryContext {
  readonly partyId: string
  readonly companyAccountId: string
  readonly treasuryAccountId: string
  readonly currencyId: string
  readonly profileId: string
  readonly profileVersion: string
  /** E-35 / FNS-D206: present only when the person chose Kasa and the server answered a cash context. */
  readonly treasuryKind?: 'Cash'
}

/**
 * The outgoing payment's start: the Cari account (Cari's search box, or the account the Cari card opened the page for),
 * the paying bank account and the date. The draft-context read validates the three together and gives the money
 * profile; only its canonical answer continues to the form.
 */
export function ManualBankPaymentStartPage({
  companyId,
  onContinue,
  initialParty = null,
}: {
  readonly companyId: string
  readonly onContinue: (entry: ManualBankPaymentEntryContext) => void
  /** The account the Cari card opened the page for; the user may still choose another one. */
  readonly initialParty?: PartyPickerSelection | null
}) {
  const boundary = useAuthBoundary()
  const [quickUnresolved, setQuickUnresolved] = useState(false)
  const [party, setParty] = useState<PartyPickerSelection | null>(initialParty)
  /** The name of a party chosen outside the box (quick create); the box names its own choices. */
  const [createdLabel, setCreatedLabel] = useState<string | null>(null)
  const [treasuryKind, setTreasuryKind] = useState<'Bank' | 'Cash'>('Bank')
  const [treasuryAccountId, setTreasuryAccountId] = useState('')
  const cash = treasuryKind === 'Cash'
  const cashAccounts = useCashTreasuryAccounts(cash)
  const [occurredOn, setOccurredOn] = useState('')
  const banks = useFinanceRead(
    'manual-bank-payment-start-bank-accounts',
    [],
    (port, scope, signal) => port.listBankAccountMaster(scope, signal),
    decodeBankAccountMasterPage,
  )

  const bankItems = banks.state.kind === 'ready'
    ? banks.state.data.items.filter(eligibleTreasuryAccount).map((item) => item.account)
    : []
  const accountItems: readonly { readonly id: string; readonly displayName: string }[] = cash
    ? (cashAccounts.state.kind === 'ready' ? cashAccounts.state.data : [])
    : bankItems
  const request = useMemo(
    () => party === null
      ? null
      : draftContextRequestFor(
          treasuryAccountId,
          { partyId: party.partyId, companyAccountId: party.companyAccountId },
          occurredOn,
          treasuryKind,
        ),
    [occurredOn, party, treasuryAccountId, treasuryKind],
  )
  const canonical = useDraftContext(request)
  // A party chosen outside the box is named by quick create's own answer, else by the validated context's label.
  const knownLabel = createdLabel
    ?? (canonical.state.kind === 'ready' ? financePartyLabel(canonical.state.context.party) : null)

  const submit = () => {
    if (quickUnresolved || canonical.state.kind !== 'ready') return
    const value = canonical.state.context
    onContinue({
      partyId: value.party.partyId,
      companyAccountId: value.party.companyAccountId,
      treasuryAccountId: value.bankAccount.id,
      currencyId: value.currency.currencyId,
      profileId: value.currency.profile.reference.profileId,
      profileVersion: value.currency.profile.reference.version,
      ...(value.treasuryKind === 'Cash' ? { treasuryKind: 'Cash' as const } : {}),
    })
  }

  return (
    <section aria-labelledby="manual-bank-payment-start-title">
      <h1 id="manual-bank-payment-start-title">{cash ? CASH_PAYMENT_TITLE : 'Yeni giden banka ödemesi'}</h1>
      <p>{cash ? CASH_PAYMENT_START_INTRO : 'Cari hesabı, ödeme bankası ve işlem tarihini seçin. Para profili sunucudan doğrulanır.'}</p>

      {cash ? (
        cashAccounts.state.kind !== 'ready' ? (
          <StateBlock state={cashAccounts.state} subject={CASH_ACCOUNTS_SUBJECT} onRetry={cashAccounts.refetch} />
        ) : accountItems.length === 0 ? (
          <p role="status">{NO_USABLE_CASH_ACCOUNT}</p>
        ) : null
      ) : banks.state.kind !== 'ready' ? (
        <StateBlock state={banks.state} subject="ödeme banka hesapları" onRetry={banks.refetch} />
      ) : bankItems.length === 0 ? (
        <p role="status">Ödemeye uygun onaylı banka hesabı yok.</p>
      ) : null}

      <form onSubmit={(event) => { event.preventDefault(); submit() }}>
        <PartyPicker id="manual-payment-party" companyId={companyId} label={MANUAL_BANK_PAYMENT_START_TEXT.party}
          value={party} knownLabel={knownLabel} disabled={quickUnresolved} testId="manual-payment-party-picker"
          onChange={(choice) => { setCreatedLabel(null); setParty(choice) }} />
        <CariQuickCreate onUnresolvedChange={setQuickUnresolved} initialRoles={0} onCreated={async (record, signal) => {
          if (record.account.companyId !== companyId) return false
          const security = boundary.capture()
          const found = await findQuickCreatedOffer(signal, async cursor => {
            const result = await fetchCounterparties({ mode: 'single', companyId }, {
              partyState: 'active', accountState: 'active', sort: 'legalName', direction: 'asc', pageSize: 100,
              q: record.code, cursor,
            }, signal)
            if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, security)
            return result.type === 'ok-single' ? result.data : null
          }, item => activePartyAccount(item) && item.id === record.id && item.companyAccounts[0].id === record.account.id)
          if (found === null || signal.aborted) return false
          setCreatedLabel(partyPickerLabel(found))
          setParty({ partyId: found.id, companyAccountId: found.companyAccounts[0].id })
          return true
        }} />
        <p>
          <label htmlFor="manual-payment-treasury-kind">{TREASURY_KIND_FIELD}</label>{' '}
          <select id="manual-payment-treasury-kind" value={treasuryKind}
            onChange={(event) => {
              const next = event.target.value
              if (next !== 'Bank' && next !== 'Cash') return
              // Another book is another account list: the chosen account starts over.
              setTreasuryKind(next)
              setTreasuryAccountId('')
            }}>
            <option value="Bank">{TREASURY_KIND_LABEL.Bank}</option>
            <option value="Cash">{TREASURY_KIND_LABEL.Cash}</option>
          </select>
        </p>
        <p>
          <label htmlFor="manual-payment-bank">{cash ? CASH_ACCOUNT_FIELD : 'Banka hesabı'}</label>{' '}
          <select id="manual-payment-bank" value={treasuryAccountId}
            onChange={(event) => setTreasuryAccountId(event.target.value)}>
            <option value="">Seçiniz</option>
            {accountItems.map((item) => (
              <option key={item.id} value={item.id}>{item.displayName}</option>
            ))}
          </select>
        </p>
        <p>
          <label htmlFor="manual-payment-date">İşlem tarihi</label>{' '}
          <input id="manual-payment-date" type="date" value={occurredOn}
            onChange={(event) => setOccurredOn(event.target.value)} />
        </p>

        {canonical.state.kind === 'loading' ? <p role="status">Ödeme bağlamı doğrulanıyor...</p> : null}
        {request !== null && canonical.state.kind !== 'loading' && canonical.state.kind !== 'ready' ? (
          <p role="alert">Seçilen ödeme bağlamı doğrulanamadı; kayıt formu açılmadı.</p>
        ) : null}
        <button type="submit" disabled={quickUnresolved || canonical.state.kind !== 'ready'}>Ödeme formuna devam et</button>
      </form>
    </section>
  )
}

function activePartyAccount(item: CounterpartyListItem): boolean {
  return item.isActive && item.companyAccounts.length === 1 && item.companyAccounts[0].isActive
}

function eligibleTreasuryAccount(item: BankAccountMasterItem): boolean {
  return item.account.isActive
    && item.account.isUsableForReceipt
    && item.card.moneyEligibility === 'Eligible'
    && item.card.iban !== null
}
