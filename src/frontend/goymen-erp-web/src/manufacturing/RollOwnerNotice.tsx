import { useQuery } from '@tanstack/react-query'
import { fetchCounterpartyDetail } from '../cari/detailApi'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import type { RollOwner } from './rollOwner'
import { ROLL_OWNER_TEXT as T } from './rollOwnerText'
import styles from './OrderDetailPage.module.css'

/** The chosen roll's owner in large, coloured AND written form; with `confirming` it also asks the one question before the save. */
export function RollOwnerNotice({ owner, companyId, confirming, onConfirm, onCancel }: {
  readonly owner: RollOwner | null
  readonly companyId: string
  readonly confirming: boolean
  readonly onConfirm: () => void
  readonly onCancel: () => void
}) {
  const boundary = useAuthBoundary()
  const partyId = owner?.kind === 'Counterparty' ? owner.id : null
  const party = useQuery({
    queryKey: ['manufacturing-roll-owner-party', companyId, partyId],
    enabled: partyId !== null,
    queryFn: async ({ signal }) => {
      const security = boundary.capture()
      const outcome = await fetchCounterpartyDetail(partyId ?? '', companyId, signal)
      // A recorder may lack the Cari read; that 403 only leaves the name out and never closes the production form.
      if (outcome.type === 'http' && outcome.status === 401) boundary.report(401, security)
      return outcome
    },
  })
  const own = owner?.kind === 'Company' && owner.id.toLowerCase() === companyId.toLowerCase()
  const text = owner === null ? T.unknown
    : own ? T.own
      : partyId === null ? T.otherCompany
        : T.customer(party.data?.type === 'ok-single' ? party.data.data.legalName
          : party.isPending ? T.customerNameLoading : T.customerNameUnavailable(partyId))
  return (
    <section aria-label={T.region} className={own ? styles.ownerOwn : styles.ownerOther} data-owner={own ? 'own' : 'other'}>
      <p className={styles.ownerName} role="status">{text}</p>
      <p className={styles.help}>{T.mixedHelp}</p>
      {confirming ? (
        <div role="group" aria-label={T.confirmQuestion}>
          <p>{T.confirmQuestion}</p>
          <div className={styles.actions}>
            <Button type="button" variant="primary" autoFocus onClick={onConfirm}>{T.confirm}</Button>
            <Button type="button" onClick={onCancel}>{T.cancel}</Button>
          </div>
        </div>
      ) : null}
    </section>
  )
}
