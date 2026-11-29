import { cleanup, render, screen } from '@testing-library/react'
import { afterEach, expect, it } from 'vitest'
import type { AccessRoleRequestImpact } from './contract'
import { rolePreparationBoundary } from './rolePreparationBoundary'
import { RolePreparationBoundaryNotice } from './RolePreparationBoundaryNotice'
import { ROLE_PREPARATION_BOUNDARY_TEXT as T } from './criticalRoleRequestPreparationText'
const impact: AccessRoleRequestImpact = { companyId: '11111111-1111-4111-8111-111111111111', userId: '22222222-2222-4222-8222-222222222222', roleId: '33333333-3333-4333-8333-333333333333',
  currentPermissionCodes: [], requestedRolePermissionCodes: [], addedPermissionCodes: [], alreadyHeldCodes: [], roleHasCriticalPermissions: false,
  hasSegregationOfDutiesConflict: null, expandsScope: null }
afterEach(cleanup)
it.each([null, false, true])('preserves the actual nullable owner assessment %s without producing grant or readiness', value => {
  const result = rolePreparationBoundary({ ...impact, hasSegregationOfDutiesConflict: value, expandsScope: value })
  const expected = value === null ? { kind: 'not-assessed' } : { kind: 'owner-assessed', value }
  expect(result.segregationOfDuties).toEqual(expected); expect(result.scopeExpansion).toEqual(expected)
  expect(result.nativeHumanSubmission).toBe('required'); expect(result.effectiveGrant).toBe('not-evaluated')
  expect(result).not.toHaveProperty('canExecute'); expect(result).not.toHaveProperty('safe')
})
it('shows unknown assessments explicitly at the actual human handoff boundary', () => {
  render(<RolePreparationBoundaryNotice impact={impact} />)
  expect(screen.getAllByText(T.unassessed)).toHaveLength(2)
  expect(screen.getByText(T.humanRequired)).toBeTruthy()
})
