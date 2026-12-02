import { financePolicyShape as S } from '../settings/financePolicyContract'
import { accessGrantVersion, type AssignAccessBody } from './accessGrantContract'
import { decodeRoleRequestImpact, type AccessRoleRequestImpact } from './contract'
import { API_BASE } from '../settings/discountLimitApi'
import type { ViewOutcome } from '../shell/uiState'
export interface CriticalRequestProposal extends AssignAccessBody { readonly reason: string }
export interface CriticalRequestSource { readonly companyId: string; readonly actorId: string; readonly sourceSha256: string; readonly targetAssignments: readonly { readonly assignmentId: string; readonly version: string }[]; readonly otherEffectiveRoleHolderCount: number; readonly impact: AccessRoleRequestImpact }
export interface CriticalRequestHandoff { readonly proposal: CriticalRequestProposal; readonly source: CriticalRequestSource }
export const CRITICAL_PREPARATION_PATH = '/ai/preparations/critical-role-requests'
export function decodeCriticalRequestHandoff(raw: unknown, company: string, actor: string, user: string, role: string, criticalRequest = true): CriticalRequestHandoff | null {
  if (!S.object(raw) || !S.exact(raw, ['proposal', 'source']) || !S.object(raw.proposal) || !S.object(raw.source)) return null
  const p = raw.proposal, s = raw.source
  if (!S.exact(p, ['userId', 'roleId', 'validFromUtc', 'validUntilUtc', 'reason']) || p.userId !== user || p.roleId !== role
    || !(p.validFromUtc === null || S.utc(p.validFromUtc)) || !(p.validUntilUtc === null || S.utc(p.validUntilUtc))
    || p.validUntilUtc !== null && (p.validFromUtc === null || String(p.validUntilUtc) <= String(p.validFromUtc))
    || !S.text(p.reason) || p.reason.length > 500 || Array.from(p.reason).some(character => character.charCodeAt(0) < 32 || character.charCodeAt(0) === 127)
    || !S.exact(s, ['companyId', 'actorId', 'sourceSha256', 'targetAssignments', 'otherEffectiveRoleHolderCount', 'impact']) || s.companyId !== company || s.actorId !== actor
    || typeof s.sourceSha256 !== 'string' || !/^[0-9a-f]{64}$/.test(s.sourceSha256)
    || !Array.isArray(s.targetAssignments) || s.targetAssignments.length === 0 || !s.targetAssignments.every(x => S.object(x) && S.exact(x, ['assignmentId', 'version']) && S.guid(x.assignmentId) && accessGrantVersion(x.version))
    || !S.unique(s.targetAssignments, x => (x as { assignmentId: string }).assignmentId)
    || typeof s.otherEffectiveRoleHolderCount !== 'number' || !Number.isSafeInteger(s.otherEffectiveRoleHolderCount) || s.otherEffectiveRoleHolderCount < 0) return null
  const impact = decodeRoleRequestImpact(s.impact, company, user, role)
  return impact && impact.roleHasCriticalPermissions === criticalRequest ? { proposal: p as unknown as CriticalRequestProposal, source: { ...s, impact } as unknown as CriticalRequestSource } : null
}
async function read(suffix: 'from-text' | 'preview', body: object, company: string, actor: string, user: string, role: string, signal?: AbortSignal, criticalRequest = true): Promise<ViewOutcome<CriticalRequestHandoff>> {
  const dev = import.meta.env.DEV || import.meta.env.VITE_BOOTSTRAP_IDENTITY_ENABLED === 'true'
  let response: Response
  try { response = await fetch(`${API_BASE}${criticalRequest ? CRITICAL_PREPARATION_PATH : '/ai/preparations/role-assignment-forms'}/${suffix}`, { method: 'POST', credentials: 'same-origin', signal,
    headers: { 'Content-Type': 'application/json', 'X-Company-Id': company, ...(dev ? { 'X-Development-User': (import.meta.env.VITE_DEV_USER as string | undefined) ?? 'company-a-user' } : {}) }, body: JSON.stringify(body) }) }
  catch { return signal?.aborted ? { type: 'fence-stale' } : navigator.onLine ? { type: 'network-error' } : { type: 'offline' } }
  if (signal?.aborted) return { type: 'fence-stale' }
  if (response.status !== 200) return { type: 'http', status: response.status }
  try { const data = decodeCriticalRequestHandoff(await response.json(), company, actor, user, role, criticalRequest); return signal?.aborted ? { type: 'fence-stale' } : data ? { type: 'ok-single', data } : { type: 'malformed' } }
  catch { return { type: 'malformed' } }
}
export const prepareCriticalRoleRequest = (question: string, company: string, actor: string, userId: string, roleId: string, signal?: AbortSignal) => read('from-text', { userId, roleId, question }, company, actor, userId, roleId, signal)
export const previewCriticalRoleRequest = (proposal: CriticalRequestProposal, sourceSha256: string, company: string, actor: string, signal?: AbortSignal) => read('preview', { proposal, sourceSha256 }, company, actor, proposal.userId, proposal.roleId, signal)

export const prepareRoleAssignmentForm = (question: string, company: string, actor: string, userId: string, roleId: string, signal?: AbortSignal) => read('from-text', { userId, roleId, question }, company, actor, userId, roleId, signal, false)
export const previewRoleAssignmentForm = (proposal: CriticalRequestProposal, sourceSha256: string, company: string, actor: string, signal?: AbortSignal) => read('preview', { proposal, sourceSha256 }, company, actor, proposal.userId, proposal.roleId, signal, false)
