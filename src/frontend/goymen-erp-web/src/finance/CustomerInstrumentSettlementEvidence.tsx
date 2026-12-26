/**
 * FNS-D276 — the endorsee's collection is verified with a document:
 *
 * - `SettlementEvidenceFields`: the evidence block of a settlement (single status change and every item of the bulk
 *   "paid" list): a closed document kind, its reference, its date and — for "other" — a description. The screen only
 *   spares the user a refused request; the server checks the dates and refuses a document already used (409
 *   `endorsement_evidence_reused`).
 * - `SettlementReviewsPanel`: the open Finance reviews of revoked settlements (used / unused part, reason), read-only;
 *   amounts only as the server discloses them.
 *
 * There is no "Finance enters a manual collection" path for an endorsed instrument: the only way an endorsement counts is
 * this verified settlement.
 */

import { StateBlock } from '../shell/StateBlock'
import { WithCurrencyCodes, currencyShown } from './currencyCodes'
import {
  EVIDENCE_DESCRIPTION_MAX,
  EVIDENCE_REFERENCE_MAX,
  SETTLEMENT_EVIDENCE_KINDS,
  decodeCustomerInstrumentSettlementReviewPage,
  type CustomerInstrumentSettlementEvidence,
  type CustomerInstrumentSettlementEvidenceKind,
} from './customerInstrumentContract'
import { EVIDENCE, EVIDENCE_KIND_LABEL, KIND_LABEL, REVIEW } from './customerInstrumentText'
import { isDateOnly } from './dateOnly'
import { useFinanceRead } from './financePort'
import { amountShown, amountText } from './sourceView'
import styles from './Finance.module.css'

/** What the user typed; turned into a request block only when complete. */
export interface EvidenceDraft {
  readonly kind: string
  readonly reference: string
  readonly documentOn: string
  readonly description: string
}

export const EMPTY_EVIDENCE: EvidenceDraft = { kind: '', reference: '', documentOn: '', description: '' }

function evidenceKindOf(value: string): CustomerInstrumentSettlementEvidenceKind | null {
  return (SETTLEMENT_EVIDENCE_KINDS as readonly string[]).includes(value)
    ? value as CustomerInstrumentSettlementEvidenceKind
    : null
}

/** The request block, or the reason it cannot be sent yet (in the user's words). */
export function evidenceOf(draft: EvidenceDraft):
  | { readonly ok: true; readonly evidence: CustomerInstrumentSettlementEvidence }
  | { readonly ok: false; readonly message: string } {
  const kind = evidenceKindOf(draft.kind)
  const reference = draft.reference.trim()
  const description = draft.description.trim()
  if (kind === null || reference.length === 0 || reference.length > EVIDENCE_REFERENCE_MAX || !isDateOnly(draft.documentOn)) {
    return { ok: false, message: EVIDENCE.required }
  }
  if (kind === 'Other' && description.length === 0) return { ok: false, message: EVIDENCE.descriptionRequired }
  if (description.length > EVIDENCE_DESCRIPTION_MAX) return { ok: false, message: EVIDENCE.required }
  return {
    ok: true,
    evidence: {
      kind,
      reference,
      documentOn: draft.documentOn,
      ...(description.length === 0 ? {} : { description }),
    },
  }
}

export function SettlementEvidenceFields({
  idPrefix,
  legend,
  draft,
  onChange,
  readOnly = false,
}: {
  readonly idPrefix: string
  readonly legend: string
  readonly draft: EvidenceDraft
  readonly onChange: (draft: EvidenceDraft) => void
  readonly readOnly?: boolean
}) {
  const set = (patch: Partial<EvidenceDraft>) => onChange({ ...draft, ...patch })
  const other = draft.kind === 'Other'
  return (
    <fieldset className={styles.form}>
      <legend>{legend}</legend>
      <div className={styles.field}>
        <label htmlFor={`${idPrefix}-kind`}>{EVIDENCE.kind}</label>
        <select id={`${idPrefix}-kind`} value={draft.kind} aria-required="true" disabled={readOnly}
          onChange={(event) => set({ kind: event.target.value })}>
          <option value="">{EVIDENCE.kindPlaceholder}</option>
          {SETTLEMENT_EVIDENCE_KINDS.map((kind) => <option key={kind} value={kind}>{EVIDENCE_KIND_LABEL[kind]}</option>)}
        </select>
      </div>
      <div className={styles.field}>
        <label htmlFor={`${idPrefix}-reference`}>{EVIDENCE.reference}</label>
        <input id={`${idPrefix}-reference`} value={draft.reference} aria-required="true" maxLength={EVIDENCE_REFERENCE_MAX}
          readOnly={readOnly} onChange={(event) => set({ reference: event.target.value })} />
      </div>
      <div className={styles.field}>
        <label htmlFor={`${idPrefix}-date`}>{EVIDENCE.documentOn}</label>
        <input id={`${idPrefix}-date`} type="date" value={draft.documentOn} aria-required="true" readOnly={readOnly}
          onChange={(event) => set({ documentOn: event.target.value })} />
      </div>
      <div className={styles.field}>
        <label htmlFor={`${idPrefix}-description`}>{other ? EVIDENCE.description : EVIDENCE.descriptionOptional}</label>
        <input id={`${idPrefix}-description`} value={draft.description} aria-required={other ? 'true' : undefined}
          maxLength={EVIDENCE_DESCRIPTION_MAX} readOnly={readOnly}
          onChange={(event) => set({ description: event.target.value })} />
      </div>
    </fieldset>
  )
}

export function SettlementReviewsPanel() {
  const list = useFinanceRead('customer-instrument-settlement-reviews', [],
    (port, scope, signal) => port.customerInstrumentSettlementReviews(scope, signal),
    (resource, companyId) => decodeCustomerInstrumentSettlementReviewPage(resource, companyId))

  // Without the portfolio grant there is no list at all (as the portfolio itself).
  if (list.state.kind === 'forbidden') return null

  const body = (() => {
    if (list.state.kind !== 'ready') {
      return <StateBlock state={list.state} subject={REVIEW.subject} onRetry={list.refetch} />
    }
    const page = list.state.data
    if (page.items.length === 0) return <p role="status">{REVIEW.empty}</p>
    return (
      <>
        <WithCurrencyCodes>
          {(codes) => (
            <table>
              <caption>{REVIEW.caption}</caption>
              <thead>
                <tr>
                  <th scope="col">{REVIEW.columnSerial}</th>
                  <th scope="col">{REVIEW.columnKind}</th>
                  <th scope="col">{REVIEW.columnRevokedOn}</th>
                  <th scope="col">{REVIEW.columnFace}</th>
                  <th scope="col">{REVIEW.columnUsed}</th>
                  <th scope="col">{REVIEW.columnUnused}</th>
                  <th scope="col">{REVIEW.columnCurrency}</th>
                  <th scope="col">{REVIEW.columnReason}</th>
                  <th scope="col">{REVIEW.columnBy}</th>
                </tr>
              </thead>
              <tbody>
                {page.items.map((item) => (
                  <tr key={item.id} data-status={item.status}>
                    <th scope="row">{item.serialNumber}</th>
                    <td>{KIND_LABEL[item.kind]}</td>
                    <td>{item.revokedOn}</td>
                    <td>{amountText(amountShown(item.faceAmount))}</td>
                    <td>{amountText(amountShown(item.usedAmount))}</td>
                    <td>{amountText(amountShown(item.unusedAmount))}</td>
                    <td>{currencyShown(item.currencyId, codes)}</td>
                    <td>{item.reason}</td>
                    <td>{item.recordedBy}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </WithCurrencyCodes>
        {page.windowFull ? <p role="note">{REVIEW.windowFull}</p> : null}
      </>
    )
  })()

  return (
    <section aria-label={REVIEW.title} className={styles.detail}>
      <h2>{REVIEW.title}</h2>
      <p className={styles.notice}>{REVIEW.notice}</p>
      {body}
    </section>
  )
}
