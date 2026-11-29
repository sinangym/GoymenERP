import type { AccessRoleRequestImpact } from './contract'
/** A display of actual owner evidence, never a second authorization or SoD rule engine. */
export type OwnerAssessment = { readonly kind: 'not-assessed' } | { readonly kind: 'owner-assessed'; readonly value: boolean }
export interface RolePreparationBoundary {
  readonly segregationOfDuties: OwnerAssessment
  readonly scopeExpansion: OwnerAssessment
  readonly nativeHumanSubmission: 'required'
  readonly effectiveGrant: 'not-evaluated'
}
const assessment = (value: boolean | null): OwnerAssessment => value === null ? { kind: 'not-assessed' } : { kind: 'owner-assessed', value }
export function rolePreparationBoundary(impact: AccessRoleRequestImpact): RolePreparationBoundary {
  return { segregationOfDuties: assessment(impact.hasSegregationOfDutiesConflict), scopeExpansion: assessment(impact.expandsScope),
    nativeHumanSubmission: 'required', effectiveGrant: 'not-evaluated' }
}
