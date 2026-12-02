import type { AccessRoleRequestImpact } from './contract'
import { rolePreparationBoundary, type OwnerAssessment } from './rolePreparationBoundary'
import { ROLE_PREPARATION_BOUNDARY_TEXT as T } from './criticalRoleRequestPreparationText'
export function RolePreparationBoundaryNotice({ impact }: { readonly impact: AccessRoleRequestImpact }) {
  const boundary = rolePreparationBoundary(impact)
  const label = (value: OwnerAssessment, yes: string, no: string) => value.kind === 'not-assessed' ? T.unassessed : value.value ? yes : no
  return <section aria-label={T.title}><h5>{T.title}</h5><dl>
    <dt>{T.sod}</dt><dd>{label(boundary.segregationOfDuties, T.conflict, T.noConflict)}</dd>
    <dt>{T.scope}</dt><dd>{label(boundary.scopeExpansion, T.expands, T.noExpansion)}</dd>
  </dl><p role="note">{T.humanRequired}</p></section>
}
