import { RolePreparationBoundaryNotice } from './RolePreparationBoundaryNotice'
import { readRoleCapabilityImpact, type RoleCapabilityImpact } from './rolePreparationCapabilityImpact'
import { CAPABILITY_NAV_LABEL } from '../shell/capabilities'
import { ROLE_CAPABILITY_IMPACT_TEXT as I } from './criticalRoleRequestPreparationText'
import { useEffect, useLayoutEffect, useRef, useState } from 'react'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { useBoundaryRead } from '../settings/SalesPolicyParts'
import { fetchAiCapabilities } from '../ai/aiApi'
import { AI_AVAILABILITY } from '../ai/aiContract'
import { Button } from '../ui/Button'
import { Field } from '../ui/Field'
import type { AccessRoleSummary } from './contract'
import { IDENTITY_CAPABILITY } from './capabilities'
import { prepareCriticalRoleRequest, previewCriticalRoleRequest, prepareRoleAssignmentForm, previewRoleAssignmentForm, type CriticalRequestHandoff } from './criticalRoleRequestPreparation'
import { CRITICAL_REQUEST_PREPARATION_TEXT, ROLE_ASSIGNMENT_FORM_PREPARATION_TEXT } from './criticalRoleRequestPreparationText'

export function CriticalRoleRequestPreparationPanel(props: { readonly ordinaryForm?: boolean; readonly company: string; readonly userId: string; readonly roles: readonly AccessRoleSummary[]; readonly disabled: boolean; readonly prepared: (value: CriticalRequestHandoff) => void }) {
  const shell = useShellState(), context = contextKey(shell)
  const binding = JSON.stringify([shell.sessionEpoch, context === null ? null : contextKeyString(context), shell.routeEntryGeneration, props.company, props.userId, props.ordinaryForm === true])
  return <PreparationBody key={binding} {...props} binding={binding} />
}
function PreparationBody({ ordinaryForm = false, company, userId, roles, disabled, prepared, binding }: { readonly ordinaryForm?: boolean; readonly company: string; readonly userId: string; readonly roles: readonly AccessRoleSummary[]; readonly disabled: boolean; readonly prepared: (value: CriticalRequestHandoff) => void; readonly binding: string }) {
  const T = ordinaryForm ? ROLE_ASSIGNMENT_FORM_PREPARATION_TEXT : CRITICAL_REQUEST_PREPARATION_TEXT
  const shell = useShellState(), boundary = useAuthBoundary(), actor = shell.activeContext?.userId ?? ''
  const canRead = hasCapability(shell, IDENTITY_CAPABILITY.roleDetail) && shell.activeContext?.scopeMode === 'single' && shell.activeContext.companyId === company
  const runtime = useBoundaryRead([binding, 'critical-request-ai-ready'], canRead, signal => fetchAiCapabilities(company, signal))
  const allowed = canRead && runtime.data?.type === 'ok-single' && runtime.data.data.availability === AI_AVAILABILITY.ready && runtime.data.data.panelAvailable
  const [roleId, setRoleId] = useState(''), [question, setQuestion] = useState(''), [result, setResult] = useState<CriticalRequestHandoff | null>(null)
  const [impact, setImpact] = useState<{ readonly key: string; readonly value: RoleCapabilityImpact | null } | null>(null)
  const [busy, setBusy] = useState(false), [error, setError] = useState(false)
  const key = JSON.stringify([binding, roleId, question, roles]), [preparedKey, setPreparedKey] = useState('')
  const current = useRef({ key, allowed, disabled }), alive = useRef(true), sequence = useRef(0)
  useLayoutEffect(() => { current.current = { key, allowed, disabled } }, [key, allowed, disabled])
  useEffect(() => { alive.current = true; return () => { alive.current = false } }, [])
  async function run(open: boolean) {
    if (!allowed || disabled || busy || !roles.some(x => x.roleId === roleId && x.isActive && x.isCritical !== ordinaryForm) || !question.trim()) return
    const request = ++sequence.current, capturedKey = key, captured = boundary.capture()
    setBusy(true); setError(false); if (!open) setImpact(null)
    const answer = open && result && preparedKey === key ? await (ordinaryForm ? previewRoleAssignmentForm : previewCriticalRoleRequest)(result.proposal, result.source.sourceSha256, company, actor)
      : await (ordinaryForm ? prepareRoleAssignmentForm : prepareCriticalRoleRequest)(question, company, actor, userId, roleId)
    if (!alive.current || sequence.current !== request || current.current.key !== capturedKey || !current.current.allowed || current.current.disabled) return
    setBusy(false)
    if (answer.type === 'http') boundary.report(answer.status, captured)
    if (answer.type !== 'ok-single' || open && (!result || answer.data.source.sourceSha256 !== result.source.sourceSha256)) { setResult(null); setError(true); return }
    if (open) prepared(answer.data)
    else { setResult(answer.data); setPreparedKey(capturedKey) }
  }
  async function readImpact() {
    if (!allowed || disabled || busy || !result || preparedKey !== key) return
    const request = ++sequence.current, capturedKey = key, captured = boundary.capture()
    setBusy(true)
    const answer = await readRoleCapabilityImpact(result, ordinaryForm)
    if (!alive.current || sequence.current !== request || current.current.key !== capturedKey || !current.current.allowed || current.current.disabled) return
    setBusy(false)
    if (answer.type === 'http') boundary.report(answer.status, captured)
    setImpact({ key: capturedKey, value: answer.type === 'ok-single' ? answer.data : null })
  }
  if (!allowed) return null
  return <section aria-label={T.title}><h4>{T.title}</h4><p>{T.intro}</p><p role="note">{T.unknown}</p>
    <fieldset disabled={busy || disabled}><Field label={T.role}>{props => <select {...props} value={roleId} onChange={e => setRoleId(e.target.value)}><option value="">{T.choose}</option>{roles.filter(x => x.isActive && x.isCritical !== ordinaryForm).map(x => <option key={x.roleId} value={x.roleId}>{x.name}</option>)}</select>}</Field>
      <Field label={T.question}>{props => <textarea {...props} value={question} onChange={e => setQuestion(e.target.value)} />}</Field>
      <Button type="button" disabled={!roleId || !question.trim()} onClick={() => void run(false)}>{T.prepare}</Button>
      {result && preparedKey === key && <><p>{result.proposal.reason}</p><p>{result.proposal.validFromUtc ?? '—'} — {result.proposal.validUntilUtc ?? '—'}</p>
        <RolePreparationBoundaryNotice impact={result.source.impact} />
        <p>{T.holders}: {result.source.otherEffectiveRoleHolderCount}</p><p>{T.versions}: {result.source.targetAssignments.map(x => `${x.assignmentId} / ${x.version}`).join(', ')}</p>
        <Button type="button" onClick={() => void readImpact()}>{I.read}</Button>
        {impact?.key === key && <section aria-label={I.title}><h5>{I.title}</h5><p>{I.notice}</p>
          {impact.value === null ? <p role="status">{I.unavailable}</p> : <><p>{impact.value.candidates.length === 0 ? I.none : `${impact.value.candidates.length}`}</p>
            <ul>{impact.value.candidates.map(candidate => <li key={candidate.capabilityId}>{(CAPABILITY_NAV_LABEL as Readonly<Record<string, string>>)[candidate.capabilityId] || candidate.screenId}
              <p>{candidate.missingAfterCodeUnion.length === 0 ? I.noneMissing : `${I.missing}: ${candidate.missingAfterCodeUnion.join(', ')}`}</p>
              <details><summary>{I.detail}</summary><p>{candidate.capabilityId} · {candidate.contextRequirement} · {candidate.scopeRequirement}</p><p>{candidate.requiredPermissionCodes.join(', ')}</p></details>
            </li>)}</ul><details><summary>{I.detail}</summary><p>{impact.value.registryRevision} · {impact.value.projectionSha256}</p></details></>}
        </section>}
        <p>{result.source.sourceSha256}</p><Button type="button" onClick={() => void run(true)}>{T.open}</Button></>}
    </fieldset>{error && <p role="alert">{T.unavailable}</p>}
  </section>
}
