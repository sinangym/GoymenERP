import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState, type ViewOutcome } from '../shell/uiState'
import { API_BASE, devHeaders } from './http'
import { isBoundUuid, isInstant } from './contract'
import { isDateOnly } from './dateOnly'
import { isNonNegativeDecimalText, isPositiveDecimalText } from './decimalText'
import { CREDIT_MOVEMENT_TEXT as T, CREDIT_POSTING_TEXT as P } from './creditMovementText'
import { hasExactKeys } from './wireShape'
import { validCreditNonCashSource, type CreditNonCashActual } from './creditMovementApi'

export interface CreditPostingProposal {
  readonly proposalId: string; readonly companyId: string; readonly status: 'AwaitingMapping' | 'ReadyForPreparation'; readonly mappingStatus: 'MappingMissing' | 'MappingDetailsPending' | 'MappingReady'
  readonly mappingVersion: number | null; readonly waitingReasons: readonly string[]; readonly receivedAtUtc: string
  readonly source: { readonly eventId: string; readonly companyId: string; readonly movementId: string; readonly creditAccountId: string; readonly currencyId: string
    readonly kind: keyof typeof T.kinds; readonly sourceDocument: { readonly reference: string; readonly documentDate: string; readonly revision: string }
    readonly transactionDate: string; readonly accountingDate: string; readonly reversesMovementId: string | null
    readonly approvedBy: string; readonly reason: string
    readonly nonCashActual?: CreditNonCashActual | null
    readonly bankEffect: { readonly bankAccountId: string; readonly amount: string; readonly sourceReference: string } | null
    readonly components: readonly { readonly kind: keyof typeof T.components; readonly amount: string; readonly functionalAmount: string | null }[] }
}
const record = (value: unknown): value is Record<string, unknown> => value !== null && typeof value === 'object' && !Array.isArray(value)
const text = (value: unknown): value is string => typeof value === 'string' && value.trim() !== ''
const date = (value: unknown) => typeof value === 'string' && isDateOnly(value)
const reasons = P.reasons
// Exact OpenAPI property sets (CreditMovementProposalListV1 and its nested schemas; every property is required).
const LIST_FIELDS = ['companyId', 'items']
const PROPOSAL_FIELDS = ['companyId', 'mappingStatus', 'mappingVersion', 'proposalId', 'receivedAtUtc', 'source', 'status', 'waitingReasons']
const SOURCE_FIELDS = ['accountingDate', 'approvedBy', 'bankEffect', 'companyId', 'components', 'creditAccountId', 'currencyId', 'eventId',
  'kind', 'movementId', 'reason', 'reversesMovementId', 'sourceDocument', 'transactionDate']
const DOCUMENT_FIELDS = ['documentDate', 'reference', 'revision']
const COMPONENT_FIELDS = ['amount', 'functionalAmount', 'kind']
const BANK_EFFECT_FIELDS = ['amount', 'bankAccountId', 'sourceReference']
export function decodeCreditPostingProposals(value: unknown, company: string): readonly CreditPostingProposal[] | null {
  if (!record(value) || !hasExactKeys(value, LIST_FIELDS) || value.companyId !== company || !Array.isArray(value.items)) return null
  const ids = new Set<string>()
  for (const row of value.items) {
    if (!record(row) || !hasExactKeys(row, PROPOSAL_FIELDS) || !isBoundUuid(row.proposalId) || ids.has(row.proposalId) || row.companyId !== company || !['AwaitingMapping', 'ReadyForPreparation'].includes(row.status as string)
      || !['MappingMissing', 'MappingDetailsPending', 'MappingReady'].includes(row.mappingStatus as string) || !isInstant(row.receivedAtUtc)
      || !Array.isArray(row.waitingReasons) || row.waitingReasons.some(x => typeof x !== 'string' || !Object.hasOwn(reasons, x))) return null
    if (row.mappingStatus === 'MappingDetailsPending' ? !Number.isSafeInteger(row.mappingVersion) || (row.mappingVersion as number) < 1 : row.mappingVersion !== null) return null
    if (row.status === 'ReadyForPreparation' ? row.mappingStatus !== 'MappingReady' || row.waitingReasons.length !== 0
      : row.mappingStatus === 'MappingReady' || row.waitingReasons.length === 0) return null
    const source = row.source
    if (!record(source) || !hasExactKeys(source, SOURCE_FIELDS, ['nonCashActual']) || source.companyId !== company || source.eventId !== row.proposalId || !isBoundUuid(source.movementId)
      || !isBoundUuid(source.creditAccountId) || !isBoundUuid(source.currencyId) || typeof source.kind !== 'string' || !Object.hasOwn(T.kinds, source.kind)
      || !record(source.sourceDocument) || !hasExactKeys(source.sourceDocument, DOCUMENT_FIELDS) || !text(source.sourceDocument.reference) || !date(source.sourceDocument.documentDate) || !text(source.sourceDocument.revision)
      || !date(source.transactionDate) || !date(source.accountingDate) || source.reversesMovementId !== null && source.reversesMovementId !== source.movementId
      || !text(source.approvedBy) || !text(source.reason) || source.reversesMovementId !== null && source.kind !== 'OpeningBalance'
      || !Array.isArray(source.components) || source.components.length === 0 || source.components.some(x => !record(x) || !hasExactKeys(x, COMPONENT_FIELDS) || typeof x.kind !== 'string'
        || !Object.hasOwn(T.components, x.kind) || !isNonNegativeDecimalText(x.amount) || x.functionalAmount !== null && !isNonNegativeDecimalText(x.functionalAmount))) return null
    if (new Set(source.components.map(x => x.kind)).size !== source.components.length) return null
    if (source.bankEffect !== null && (!record(source.bankEffect) || !hasExactKeys(source.bankEffect, BANK_EFFECT_FIELDS) || !isBoundUuid(source.bankEffect.bankAccountId)
      || !isNonNegativeDecimalText(source.bankEffect.amount) || !/[1-9]/.test(source.bankEffect.amount)
      || !text(source.bankEffect.sourceReference) || !['Drawdown', 'Repayment', 'NonCashCompensation', 'NonCashRepayment'].includes(source.kind))) return null
    if (!validCreditNonCashSource(source.kind, source.nonCashActual, source.bankEffect)
      || source.kind === 'NonCashCompensation' && !source.components.some(x => x.kind === 'principal' && isPositiveDecimalText(x.amount))
      || source.kind === 'NonCashRepayment' && record(source.nonCashActual) && record(source.nonCashActual.originalDebt)
        && source.nonCashActual.originalDebt.compensationMovementId === source.movementId) return null
    ids.add(row.proposalId)
  }
  return value.items as unknown as CreditPostingProposal[]
}
export async function fetchCreditPostingProposals(company: string, signal: AbortSignal): Promise<ViewOutcome<readonly CreditPostingProposal[]>> {
  try { const response = await fetch(`${API_BASE}/accounting/credit-movement-proposals`, { headers: { ...devHeaders(), 'X-Company-Id': company }, cache: 'no-store', signal })
    const body: unknown = await response.json().catch(() => null)
    if (response.status !== 200) return { type: 'http', status: response.status, body }
    const data = decodeCreditPostingProposals(body, company); return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
  } catch { return signal.aborted ? { type: 'fence-stale' } : navigator.onLine ? { type: 'network-error' } : { type: 'offline' } }
}
export function CreditAccountingProposalsPanel({ company, accountId, namespace }: { readonly company: string; readonly accountId: string; readonly namespace: string }) {
  const [opened, setOpened] = useState(false)
  const query = useQuery({ queryKey: [namespace, 'credit-accounting-proposals'], enabled: opened, queryFn: ({ signal }) => fetchCreditPostingProposals(company, signal) })
  const state = (query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<readonly CreditPostingProposal[]>
  const rows = state.kind === 'ready' ? state.data.filter(x => x.source.creditAccountId === accountId) : []
  return <section><button type="button" onClick={() => { setOpened(true); if (opened) void query.refetch() }}>{P.show}</button>
    {opened ? state.kind !== 'ready' ? <StateBlock state={state} subject={P.subject} onRetry={() => void query.refetch()} /> : rows.length === 0
      ? <p>{P.empty}</p> : rows.map(row => <article key={row.proposalId}>
        <h4>{T.kinds[row.source.kind]} · {row.source.sourceDocument.reference}</h4><p>{row.status === 'ReadyForPreparation' ? P.ready : P.waiting}</p>
        {row.source.reversesMovementId ? <p>{P.reversal}</p> : null}
        <ul>{row.waitingReasons.map(code => <li key={code}>{reasons[code as keyof typeof reasons]}</li>)}</ul>
        <ul>{row.source.components.map(part => <li key={part.kind}>{T.components[part.kind]}: {part.amount} · {P.functional}: {part.functionalAmount ?? T.unknownTl}</li>)}</ul>
        {row.source.nonCashActual ? <><p>{T.nonCashNotice}</p><dl>
          <dt>{T.nonCashFields.occurrenceReference}</dt><dd>{row.source.nonCashActual.occurrenceReference}</dd>
          <dt>{T.nonCashFields.funding}</dt><dd>{row.source.nonCashActual.funding === null ? T.absent : T.funding[row.source.nonCashActual.funding]}</dd>
          <dt>{T.nonCashFields.principalSettledAtCompensation}</dt><dd>{row.source.nonCashActual.principalSettledAtCompensation ?? T.absent}</dd>
          <dt>{T.nonCashFields.compensationMovementId}</dt><dd>{row.source.nonCashActual.originalDebt?.compensationMovementId ?? T.absent}</dd>
          <dt>{T.nonCashFields.expectedCompensationVersion}</dt><dd>{row.source.nonCashActual.originalDebt?.expectedCompensationVersion ?? T.absent}</dd>
        </dl></> : null}
      </article>) : null}
  </section>
}
