import { useLayoutEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { askAi, fetchAiCapabilities } from '../ai/aiApi'
import { AI_AVAILABILITY, type AiAskAnswer, type AiComposedAnswer } from '../ai/aiContract'
import { AI_PANEL_CAPABILITY } from '../ai/aiCapabilities'
import { AiFeedbackPanel } from '../ai/AiFeedbackPanel'
import { isAiFeedbackAnswerId } from '../ai/aiFeedbackContract'
import { isBoundUuid, isPositiveInt64Text } from '../finance/contract'
import { hasExactKeys } from '../finance/wireShape'
import { useShellState } from '../shell/shellContext'
import { capabilityFailClosed, contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { classifyOutcome, type ViewOutcome } from '../shell/uiState'
import { StateBlock } from '../shell/StateBlock'
import { Button } from '../ui/Button'
import { WORK_SALES_SUMMARY_TEXT, WORK_PURCHASING_SUMMARY_TEXT } from './workSalesSummaryText'

type SummaryKind = 'sales' | 'purchasing'
const SOURCES = {
  sales: { tool: 'sales.draft-summary.v1', target: 'sales.order.draft-summary', owner: 'Sales', read: 'sales.drafts.detail', text: WORK_SALES_SUMMARY_TEXT },
  purchasing: { tool: 'purchasing.order-summary.v1', target: 'purchasing.order.summary', owner: 'Purchasing', read: 'purchasing.orders.detail', text: WORK_PURCHASING_SUMMARY_TEXT },
} as const
const TOOL_VERSION = '1'
const uuid = (value: unknown): value is string => typeof value === 'string' && value.length === 36
  && isBoundUuid(value)
const same = (left: string, right: string) => left.toLowerCase() === right.toLowerCase()
const version = (value: string) => value === value.trim() && isPositiveInt64Text(value)
const exact = (value: unknown, keys: readonly string[]): value is Record<string, unknown> => typeof value === 'object'
  && value !== null && !Array.isArray(value) && hasExactKeys(value as Record<string, unknown>, keys)
const oneOf = (value: unknown, choices: readonly string[]): value is string => typeof value === 'string' && choices.includes(value)
const ownerAxisStates = ['NoSource', 'Unreadable', 'Partial', 'Completed'] as const
function nativeStatusEvidence(value: unknown, approvalState: unknown): boolean {
  return exact(value, ['lifecycle', 'internalApproval', 'customerAcceptance', 'source', 'realization', 'invoicing', 'invoicingGate', 'financialClosure', 'readyToClose'])
    && oneOf(value.lifecycle, ['Draft', 'Active', 'Cancelled', 'Closed'])
    && oneOf(value.internalApproval, ['Preparing', 'PendingApproval', 'Approved', 'Rejected', 'Withdrawn']) && value.internalApproval === approvalState
    && oneOf(value.customerAcceptance, ['NotRequired', 'Pending', 'Accepted', 'Rejected'])
    && oneOf(value.source, ownerAxisStates)
    && oneOf(value.realization, ['NoSource', 'Unreadable', 'PolicyUnavailable', 'NotStarted', 'Partial', 'Completed', 'OutsideTolerance', 'ClosedWithRemainder', 'AwaitingApproval', 'PendingReapproval'])
    && oneOf(value.invoicing, ownerAxisStates)
    && oneOf(value.invoicingGate, ['NotApproved', 'Open', 'AwaitingReapproval', 'AwaitingCustomerAcceptance'])
    && oneOf(value.financialClosure, ownerAxisStates) && typeof value.readyToClose === 'boolean'
}

function purchasingContent(value: unknown, orderId: string, expectedVersion: string): boolean {
  const quantity = (v: unknown) => typeof v === 'string' && /^(?:0|[1-9][0-9]*)(?:\.[0-9]+)?$/.test(v)
  if (!exact(value, ['orderId', 'version', 'status', 'lineCount', 'lines']) || !uuid(value.orderId) || !same(value.orderId, orderId)
    || value.version !== expectedVersion || !oneOf(value.status, ['Draft', 'Approved', 'Cancelled']) || !Number.isSafeInteger(value.lineCount)
    || (value.lineCount as number) < 1 || !Array.isArray(value.lines) || value.lines.length !== value.lineCount) return false
  const lines = value.lines
  return lines.every(line => exact(line, ['lineId','lineNo','kind','parentLineId','sourceRequestLineId','productId','productVersion','unitId','ordered','technical','committed','accepted','remaining','cancelled','closed'])
    && uuid(line.lineId) && Number.isSafeInteger(line.lineNo) && (line.lineNo as number) > 0 && oneOf(line.kind, ['General','Technical'])
    && (line.kind === 'General' ? line.parentLineId === null : uuid(line.parentLineId))
    && (line.sourceRequestLineId === null || uuid(line.sourceRequestLineId)) && uuid(line.productId) && uuid(line.unitId)
    && typeof line.productVersion === 'string' && line.productVersion.trim() !== ''
    && ['ordered','technical','committed','accepted','remaining','cancelled','closed'].every(key => quantity(line[key])))
    && lines.every(line => line.kind !== 'Technical' || lines.some(parent => parent.lineId === line.parentLineId && parent.kind === 'General'))
}

// Only the existing owner's closed, no-price/no-people/no-free-text surface is accepted. Native row
// version and the released source digest are distinct; neither is computed from the other here.
function boundAnswer(reply: AiAskAnswer, draftId: string, expectedVersion: string, sourceKind: SummaryKind): AiComposedAnswer | 'unavailable' | null {
  const { tool: TOOL, target: TARGET } = SOURCES[sourceKind]
  if (reply.mode !== undefined || reply.outcome !== 'answered' || reply.answer === null || reply.answer.grounded === false
    || !isAiFeedbackAnswerId(reply.answer.answerId) || reply.toolResults.length !== 1) return null
  const result = reply.toolResults[0]!, source = result.source
  if (result.toolId !== TOOL || result.toolVersion !== TOOL_VERSION || result.outcome !== 'succeeded'
    || source === null || source.targetKind !== TARGET || !same(source.targetId, draftId) || source.dataClass !== 'Internal'
    || source.sourceVersion.length !== 71 || !/^sha256:[0-9a-f]{64}$/.test(source.sourceVersion) || result.contentJson === null) return null
  let content: unknown
  try { content = JSON.parse(result.contentJson) } catch { return null }
  // The legitimate legacy six-field summary has no native status evidence. It may not be upgraded
  // with invented defaults or displayed as the current seven-field source contract.
  if (sourceKind === 'sales' && exact(content, ['draftId', 'version', 'revision', 'state', 'approvalState', 'lines'])) return 'unavailable'
  if (sourceKind === 'purchasing') {
    if (!purchasingContent(content, draftId, expectedVersion)) return null
  } else if (!exact(content, ['draftId', 'version', 'revision', 'state', 'approvalState', 'lines', 'statusEvidence'])
    || !uuid(content.draftId) || !same(content.draftId, draftId) || content.version !== expectedVersion
    || typeof content.revision !== 'string' || !content.revision.trim()
    || typeof content.state !== 'string' || !['Draft', 'Cancelled', 'Closed'].includes(content.state)
    || typeof content.approvalState !== 'string' || !['Preparing', 'PendingApproval', 'Approved', 'Rejected', 'Withdrawn'].includes(content.approvalState)
    || !nativeStatusEvidence(content.statusEvidence, content.approvalState)
    || !Array.isArray(content.lines) || !content.lines.every(line => exact(line, ['lineId', 'lineNo', 'productId', 'orderUnitId', 'quantity'])
      && uuid(line.lineId) && Number.isSafeInteger(line.lineNo) && (line.lineNo as number) > 0
      && uuid(line.productId) && uuid(line.orderUnitId) && typeof line.quantity === 'string' && line.quantity === line.quantity.trim()
      && /^(?:0|[1-9][0-9]*)(?:\.[0-9]+)?$/.test(line.quantity) && /[1-9]/.test(line.quantity))) return null
  const lines = (content as Record<string, unknown>).lines as Record<string, unknown>[]
  if (new Set(lines.map(line => String(line.lineId).toLowerCase())).size !== lines.length
    || new Set(lines.map(line => line.lineNo)).size !== lines.length || reply.answer.citations.length === 0
    || !reply.answer.citations.every(citation => citation.toolId === TOOL && citation.toolVersion === TOOL_VERSION
      && citation.targetKind === TARGET && same(citation.targetId, draftId) && citation.sourceVersion === source.sourceVersion
      && citation.asOfUtc === source.asOfUtc && citation.title === source.title)) return null
  return reply.answer
}

interface Props { readonly companyId: string; readonly draftId: string; readonly expectedVersion: string; readonly sourceKind?: SummaryKind }
export function WorkPurchasingSummary({ companyId, orderId, expectedVersion }: { readonly companyId: string; readonly orderId: string; readonly expectedVersion: string }) {
  return <WorkSalesSummary companyId={companyId} draftId={orderId} expectedVersion={expectedVersion} sourceKind="purchasing" />
}

/** Optional B2 read surface. It does not mount a Work route or affect the owner's decision controls. */
export function WorkSalesSummary(props: Props) {
  const source = SOURCES[props.sourceKind ?? 'sales'], T = source.text
  const shell = useShellState(), context = contextKey(shell)
  if (context === null || capabilityFailClosed(shell) || shell.activeContext?.scopeMode !== 'single'
    || !uuid(props.companyId) || !uuid(props.draftId) || !version(props.expectedVersion)
    || !same(shell.activeContext.companyId!, props.companyId) || !hasCapability(shell, AI_PANEL_CAPABILITY)
    || !hasCapability(shell, source.read)) return <p role="status">{T.unavailable}</p>
  const namespace = contextKeyString(context)
  return <Summary key={`${namespace}:${shell.routeEntryGeneration}:${props.sourceKind ?? 'sales'}:${props.draftId}:${props.expectedVersion}`}
    {...props} namespace={namespace} generation={shell.routeEntryGeneration} />
}

type SummaryState = { readonly kind: 'idle' | 'pending' | 'stale' | 'cannot-answer' | 'unavailable' }
  | { readonly kind: 'answered'; readonly answer: AiComposedAnswer }
  | { readonly kind: 'failed'; readonly outcome: ViewOutcome<AiAskAnswer> }

function Summary({ companyId, draftId, expectedVersion, namespace, generation, sourceKind = 'sales' }: Props & { readonly namespace: string; readonly generation: number }) {
  const source = SOURCES[sourceKind], T = source.text, TOOL = source.tool, TARGET = source.target
  const boundary = useAuthBoundary(), inFlight = useRef<AbortController | null>(null)
  const [view, setView] = useState<SummaryState>({ kind: 'idle' })
  const capabilities = useQuery({ queryKey: [namespace, generation, 'work-sales-summary-capabilities', sourceKind, draftId, expectedVersion],
    retry: false, staleTime: 0, gcTime: 0, refetchOnMount: 'always', queryFn: async ({ signal }) => {
      const snapshot = boundary.capture(), result = await fetchAiCapabilities(companyId, signal)
      if (result.type === 'http') boundary.report(result.status, snapshot)
      return result
    } })
  const result = capabilities.isFetchedAfterMount ? capabilities.data : undefined
  const ready = result?.type === 'ok-single' && result.data.availability === AI_AVAILABILITY.ready && result.data.panelAvailable
    && result.data.tools.some(tool => tool.toolId === TOOL && tool.version === TOOL_VERSION && tool.ownerModule === source.owner && tool.dataClass === 'Internal')
  useLayoutEffect(() => () => { inFlight.current?.abort(); inFlight.current = null }, [ready])
  const request = async () => {
    if (!ready || inFlight.current !== null) return
    const controller = new AbortController(), snapshot = boundary.capture()
    inFlight.current = controller; setView({ kind: 'pending' })
    const answer = await askAi({ question: T.question, toolId: null, toolVersion: null, arguments: null,
      openRecordContext: { targetKind: TARGET, targetId: draftId } }, companyId, controller.signal)
    if (controller.signal.aborted || inFlight.current !== controller) return
    inFlight.current = null
    if (answer.type === 'http') boundary.report(answer.status, snapshot)
    if (answer.type !== 'ok-single') { setView({ kind: 'failed', outcome: answer }); return }
    if (answer.data.outcome === 'cannot_answer') { setView({ kind: 'cannot-answer' }); return }
    const matched = boundAnswer(answer.data, draftId, expectedVersion, sourceKind)
    setView(matched === 'unavailable' ? { kind: 'unavailable' } : matched === null ? { kind: 'stale' } : { kind: 'answered', answer: matched })
  }
  return <section aria-label={T.heading}><h3>{T.heading}</h3><p>{T.scope}</p>
    {result === undefined ? <StateBlock state={{ kind: 'initial-loading' }} subject={T.heading} />
      : result.type !== 'ok-single' ? <StateBlock state={classifyOutcome(result)} subject={T.heading} onRetry={() => void capabilities.refetch()} />
      : !ready ? <p role="status">{T.unavailable}</p> : <>
        <Button type="button" disabled={view.kind === 'pending'} onClick={() => void request()}>{view.kind === 'pending' ? T.pending : T.request}</Button>
        {view.kind === 'stale' ? <p role="alert">{T.stale}</p> : null}
        {view.kind === 'unavailable' ? <p role="status">{T.unavailable}</p> : null}
        {view.kind === 'cannot-answer' ? <p role="status">{T.cannotAnswer}</p> : null}
        {view.kind === 'failed' ? <StateBlock state={classifyOutcome(view.outcome)} subject={T.heading} /> : null}
        {view.kind === 'answered' ? <div><p>{view.answer.text}</p><h4>{T.citations}</h4><ul>{view.answer.citations.map((citation, index) =>
          <li key={`${citation.targetId}:${index}`}>{citation.title} · {T.version} {citation.sourceVersion} · <time dateTime={citation.asOfUtc}>{citation.asOfUtc}</time></li>)}</ul>
          <AiFeedbackPanel companyId={companyId} answerId={view.answer.answerId!} />
        </div> : null}
      </>}
  </section>
}
