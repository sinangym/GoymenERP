import type { OutputOwnershipSnapshot } from './issuedOwnership'
import { OUTPUT_INVENTORY_TEXT } from './manufacturingText'
import styles from './OrderDetailPage.module.css'

function partyLabel(kind: 'Company' | 'Counterparty', id: string, companyId: string): string {
  if (kind === 'Company') {
    return id === companyId ? OUTPUT_INVENTORY_TEXT.partyThisCompany : OUTPUT_INVENTORY_TEXT.partyCompany
  }
  return OUTPUT_INVENTORY_TEXT.partyCounterparty
}

/**
 * The derived issued ownership, READ-ONLY: the output command carries exactly these values, and nothing on this
 * screen can change them. Shown so the person sees whose material and whose custody the new label will record.
 */
export function IssuedOwnershipFacts({
  snapshot,
  companyId,
  testId,
}: {
  readonly snapshot: OutputOwnershipSnapshot
  readonly companyId: string
  readonly testId: string
}) {
  return (
    <div data-testid={testId}>
      <p className={styles.help}>{OUTPUT_INVENTORY_TEXT.issuedOwnershipHeading}</p>
      <dl>
        <div>
          <dt>{OUTPUT_INVENTORY_TEXT.owner}</dt>
          <dd>
            {partyLabel(snapshot.ownerKind, snapshot.ownerId, companyId)}{' '}
            <span className={styles.mono} data-party="owner" data-kind={snapshot.ownerKind}>{snapshot.ownerId}</span>
          </dd>
        </div>
        <div>
          <dt>{OUTPUT_INVENTORY_TEXT.custodian}</dt>
          <dd>
            {partyLabel(snapshot.custodianKind, snapshot.custodianId, companyId)}{' '}
            <span className={styles.mono} data-party="custodian" data-kind={snapshot.custodianKind}>
              {snapshot.custodianId}
            </span>
          </dd>
        </div>
      </dl>
    </div>
  )
}
