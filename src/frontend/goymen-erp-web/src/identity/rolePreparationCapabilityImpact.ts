import { financePolicyShape as S } from '../settings/financePolicyContract'
import { API_BASE } from '../settings/discountLimitApi'
import type { ViewOutcome } from '../shell/uiState'
import type { CriticalRequestHandoff } from './criticalRoleRequestPreparation'
export interface CapabilityPrerequisite { readonly capabilityId: string; readonly screenId: string; readonly contextRequirement: string; readonly scopeRequirement: string; readonly implementationAvailable: boolean; readonly requiredPermissionCodes: readonly string[]; readonly requestedRolePrerequisiteCodes: readonly string[]; readonly missingAfterCodeUnion: readonly string[] }
export interface RoleCapabilityImpact { readonly roleSourceSha256: string; readonly registryRevision: string; readonly projectionSha256: string; readonly candidates: readonly CapabilityPrerequisite[] }
const codes = (value: unknown): value is readonly string[] => Array.isArray(value) && value.every(S.text) && new Set(value).size === value.length
function candidate(value: unknown): value is CapabilityPrerequisite {
  if (!S.object(value) || !S.exact(value, ['capabilityId', 'screenId', 'contextRequirement', 'scopeRequirement', 'implementationAvailable', 'requiredPermissionCodes', 'requestedRolePrerequisiteCodes', 'missingAfterCodeUnion'])) return false
  const { requiredPermissionCodes: required, requestedRolePrerequisiteCodes: requested, missingAfterCodeUnion: missing } = value
  return S.text(value.capabilityId) && S.text(value.screenId) && S.text(value.contextRequirement) && S.text(value.scopeRequirement) && typeof value.implementationAvailable === 'boolean'
    && codes(required) && codes(requested) && requested.length > 0 && codes(missing)
    && requested.every(code => required.includes(code)) && missing.every(code => required.includes(code) && !requested.includes(code))
}
export function decodeRoleCapabilityImpact(raw: unknown, expectedSource: string): RoleCapabilityImpact | null {
  if (!S.object(raw) || !S.exact(raw, ['roleSourceSha256', 'registryRevision', 'projectionSha256', 'candidates'])
    || raw.roleSourceSha256 !== expectedSource || !S.text(raw.registryRevision) || typeof raw.projectionSha256 !== 'string' || !/^[0-9a-f]{64}$/.test(raw.projectionSha256)
    || !Array.isArray(raw.candidates) || !raw.candidates.every(candidate)
    || !S.unique(raw.candidates, x => (x as { capabilityId: string }).capabilityId)) return null
  return raw as unknown as RoleCapabilityImpact
}
export async function readRoleCapabilityImpact(draft: CriticalRequestHandoff, ordinaryForm: boolean, signal?: AbortSignal): Promise<ViewOutcome<RoleCapabilityImpact>> {
  const dev = import.meta.env.DEV || import.meta.env.VITE_BOOTSTRAP_IDENTITY_ENABLED === 'true'
  try {
    const response = await fetch(`${API_BASE}/ai/preparations/${ordinaryForm ? 'role-assignment-forms' : 'critical-role-requests'}/capability-prerequisites`, {
      method: 'POST', credentials: 'same-origin', cache: 'no-store', signal, headers: { 'Content-Type': 'application/json', 'X-Company-Id': draft.source.companyId,
        ...(dev ? { 'X-Development-User': (import.meta.env.VITE_DEV_USER as string | undefined) ?? 'company-a-user' } : {}) },
      body: JSON.stringify({ proposal: draft.proposal, sourceSha256: draft.source.sourceSha256 }) })
    if (signal?.aborted) return { type: 'fence-stale' }
    if (response.status !== 200) return { type: 'http', status: response.status }
    const data = decodeRoleCapabilityImpact(await response.json(), draft.source.sourceSha256)
    return signal?.aborted ? { type: 'fence-stale' } : data === null ? { type: 'malformed' } : { type: 'ok-single', data }
  } catch { return signal?.aborted ? { type: 'fence-stale' } : navigator.onLine ? { type: 'network-error' } : { type: 'offline' } }
}
