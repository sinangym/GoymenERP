import { useLayoutEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { askAi, fetchAiCapabilities } from '../ai/aiApi'
import { AI_PANEL_CAPABILITY } from '../ai/aiCapabilities'
import { AI_AVAILABILITY, type AiAskAnswer, type AiComposedAnswer } from '../ai/aiContract'
import { AiFeedbackPanel } from '../ai/AiFeedbackPanel'
import { isAiFeedbackAnswerId } from '../ai/aiFeedbackContract'
import { isBoundUuid } from '../finance/contract'
import { hasExactKeys } from '../finance/wireShape'
import { useShellState } from '../shell/shellContext'
import { capabilityFailClosed, contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { classifyOutcome, type ViewOutcome } from '../shell/uiState'
import { StateBlock } from '../shell/StateBlock'
import { Button } from '../ui/Button'
import { WORK_APPROVAL_EVIDENCE_TEXT as T } from './workApprovalEvidenceText'

const TOOL = 'work.approval-evidence.v1', TARGET = 'work.approval'
interface Props {
  readonly companyId: string
  readonly kind: string
  readonly itemId: string
  readonly expectedVersion: string
}
const same = (left: string, right: string) => left.toLowerCase() === right.toLowerCase()
const exact = (value: unknown, keys: readonly string[]): value is Record<string, unknown> =>
  typeof value === 'object' && value !== null && !Array.isArray(value) && hasExactKeys(value as Record<string, unknown>, keys)
const codes = (value: unknown): value is string[] => Array.isArray(value)
  && value.every(code => typeof code === 'string' && /^[a-z][a-z0-9.-]*$/.test(code)) && new Set(value).size === value.length
const ownerVersion = (value: string) => /^[A-Za-z0-9_/:.\-]{1,256}$/.test(value)

/** The native owner row version is distinct from the released source digest. No UI calculation or approval. */
export function boundWorkApprovalAnswer(reply: AiAskAnswer, props: Props): AiComposedAnswer | null {
  if (reply.mode !== undefined || reply.outcome !== 'answered' || reply.answer === null || reply.answer.grounded === false
    || !isAiFeedbackAnswerId(reply.answer.answerId) || reply.toolResults.length !== 1) return null
  const result = reply.toolResults[0]!, source = result.source
  if (result.toolId !== TOOL || result.toolVersion !== '1' || result.outcome !== 'succeeded' || source === null
    || source.targetKind !== TARGET || !same(source.targetId, props.itemId) || source.dataClass !== 'Confidential'
    || !/^sha256:[0-9a-f]{64}$/.test(source.sourceVersion) || result.contentJson === null) return null
  let content: unknown
  try { content = JSON.parse(result.contentJson) } catch { return null }
  if (!exact(content, ['owner', 'durationAvailable', 'duration', 'numericRuleEvidenceIncluded', 'freeTextIncluded', 'recommendationEnabled'])
    || content.numericRuleEvidenceIncluded !== false || content.freeTextIncluded !== false || content.recommendationEnabled !== false
    || typeof content.durationAvailable !== 'boolean'
    || !exact(content.owner, ['companyId', 'module', 'kind', 'itemId', 'ownerVersion', 'pending', 'waitingSinceUtc', 'awaitingPermission', 'ruleCodes', 'referenceRoles'])) return null
  const owner = content.owner
  if (typeof owner.companyId !== 'string' || !same(owner.companyId, props.companyId) || owner.kind !== props.kind
    || typeof owner.itemId !== 'string' || !same(owner.itemId, props.itemId) || owner.ownerVersion !== props.expectedVersion
    || typeof owner.module !== 'string' || !/^[a-z][a-z0-9.-]*$/.test(owner.module) || typeof owner.pending !== 'boolean'
    || typeof owner.waitingSinceUtc !== 'string' || !Number.isFinite(Date.parse(owner.waitingSinceUtc))
    || typeof owner.awaitingPermission !== 'string' || owner.awaitingPermission.length > 128
    || !/^[a-z][a-z0-9_-]*(?:\.[a-z0-9_-]+)+$/.test(owner.awaitingPermission)
    || !codes(owner.ruleCodes) || !codes(owner.referenceRoles)) return null
  if (content.durationAvailable) {
    if (!exact(content.duration, ['ruleVersion', 'class', 'state', 'limit', 'dueAtUtc', 'isOverdue', 'policyVersion', 'holidayCalendar'])) return null
    const duration = content.duration
    if (typeof duration.ruleVersion !== 'string' || duration.ruleVersion.length === 0
      || typeof duration.class !== 'string' || !['Hours', 'BusinessDays'].includes(duration.class)
      || typeof duration.state !== 'string' || !['Defined', 'Undefined', 'Unavailable'].includes(duration.state)
      || !(duration.limit === null || Number.isSafeInteger(duration.limit) && (duration.limit as number) > 0)
      || !(duration.dueAtUtc === null || typeof duration.dueAtUtc === 'string' && Number.isFinite(Date.parse(duration.dueAtUtc)))
      || !(duration.isOverdue === null || typeof duration.isOverdue === 'boolean')
      || !(duration.policyVersion === null || typeof duration.policyVersion === 'string')
      || !(duration.holidayCalendar === null || typeof duration.holidayCalendar === 'string')) return null
  } else if (content.duration !== null) return null
  if (reply.answer.citations.length === 0 || !reply.answer.citations.every(citation => citation.toolId === TOOL
    && citation.toolVersion === '1' && citation.targetKind === TARGET && same(citation.targetId, props.itemId)
    && citation.sourceVersion === source.sourceVersion && citation.asOfUtc === source.asOfUtc && citation.title === source.title)) return null
  return reply.answer
}

type State = { kind: 'idle' | 'pending' | 'stale' | 'cannot-answer' }
  | { kind: 'answered'; answer: AiComposedAnswer }
  | { kind: 'failed'; outcome: ViewOutcome<AiAskAnswer> }

export function WorkApprovalEvidenceSummary(props: Props) {
  const shell = useShellState(), context = contextKey(shell)
  const boundary = useAuthBoundary()
  if (context === null || capabilityFailClosed(shell) || shell.activeContext?.scopeMode !== 'single'
    || !isBoundUuid(props.companyId) || !isBoundUuid(props.itemId) || !ownerVersion(props.expectedVersion)
    || !same(shell.activeContext.companyId!, props.companyId) || !hasCapability(shell, AI_PANEL_CAPABILITY))
    return <p role="status">{T.unavailable}</p>
  const namespace = `${contextKeyString(context)}:${JSON.stringify(boundary.capture())}`
  return <Summary key={`${namespace}:${shell.routeEntryGeneration}:${props.kind}:${props.itemId}:${props.expectedVersion}`}
    {...props} namespace={namespace} generation={shell.routeEntryGeneration} />
}

function Summary(props: Props & { readonly namespace: string; readonly generation: number }) {
  const boundary = useAuthBoundary(), inFlight = useRef<AbortController | null>(null)
  const [state, setState] = useState<State>({ kind: 'idle' })
  const capabilities = useQuery({
    queryKey: [props.namespace, props.generation, 'work-approval-evidence', props.kind, props.itemId, props.expectedVersion],
    retry: false, staleTime: 0, gcTime: 0, refetchOnMount: 'always',
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture(), result = await fetchAiCapabilities(props.companyId, signal)
      if (result.type === 'http') boundary.report(result.status, snapshot)
      return result
    },
  })
  const result = capabilities.isFetchedAfterMount ? capabilities.data : undefined
  const ready = result?.type === 'ok-single' && result.data.availability === AI_AVAILABILITY.ready && result.data.panelAvailable
    && result.data.tools.some(tool => tool.toolId === TOOL && tool.version === '1' && tool.ownerModule === 'Work' && tool.dataClass === 'Confidential')
  useLayoutEffect(() => () => { inFlight.current?.abort(); inFlight.current = null }, [ready])
  const request = async () => {
    if (!ready || inFlight.current !== null) return
    const controller = new AbortController(), snapshot = boundary.capture()
    inFlight.current = controller
    setState({ kind: 'pending' })
    const answer = await askAi({ question: T.question, toolId: null, toolVersion: null, arguments: null,
      openRecordContext: { targetKind: TARGET, targetId: props.itemId,
        workApproval: { kind: props.kind, expectedOwnerVersion: props.expectedVersion } } }, props.companyId, controller.signal)
    if (controller.signal.aborted || inFlight.current !== controller) return
    inFlight.current = null
    if (answer.type === 'http') boundary.report(answer.status, snapshot)
    // A malformed 200 cannot establish the receipt/citation binding either. Never display its text or feedback.
    if (answer.type === 'malformed') { setState({ kind: 'stale' }); return }
    if (answer.type !== 'ok-single') { setState({ kind: 'failed', outcome: answer }); return }
    if (answer.data.outcome === 'cannot_answer') { setState({ kind: 'cannot-answer' }); return }
    const bound = boundWorkApprovalAnswer(answer.data, props)
    setState(bound === null ? { kind: 'stale' } : { kind: 'answered', answer: bound })
  }
  return <section aria-label={T.heading}>
    <h3>{T.heading}</h3><p>{T.scope}</p>
    {result === undefined ? <StateBlock state={{ kind: 'initial-loading' }} subject={T.heading} />
      : result.type !== 'ok-single' ? <StateBlock state={classifyOutcome(result)} subject={T.heading} onRetry={() => void capabilities.refetch()} />
      : !ready ? <p role="status">{T.unavailable}</p> : <>
        <Button type="button" disabled={state.kind === 'pending'} onClick={() => void request()}>{state.kind === 'pending' ? T.pending : T.request}</Button>
        {state.kind === 'stale' ? <p role="alert">{T.stale}</p> : null}
        {state.kind === 'cannot-answer' ? <p role="status">{T.cannotAnswer}</p> : null}
        {state.kind === 'failed' ? <StateBlock state={classifyOutcome(state.outcome)} subject={T.heading} /> : null}
        {state.kind === 'answered' ? <div><p>{state.answer.text}</p><h4>{T.citations}</h4><ul>
          {state.answer.citations.map((citation, index) => <li key={`${citation.targetId}:${index}`}>
            {citation.title} · {T.version} {citation.sourceVersion} · <time dateTime={citation.asOfUtc}>{citation.asOfUtc}</time>
          </li>)}
        </ul><AiFeedbackPanel companyId={props.companyId} answerId={state.answer.answerId!} /></div> : null}
      </>}
  </section>
}
