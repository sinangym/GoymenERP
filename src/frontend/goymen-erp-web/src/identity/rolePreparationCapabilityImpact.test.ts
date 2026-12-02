import { expect, it } from 'vitest'
import { decodeRoleCapabilityImpact } from './rolePreparationCapabilityImpact'
const hash = 'a'.repeat(64)
const raw = () => ({ roleSourceSha256: hash, registryRevision: 'actual-registry-revision', projectionSha256: 'b'.repeat(64), candidates: [{
  capabilityId: 'sales.orders.detail', screenId: 'S-04', contextRequirement: 'SingleCompany', scopeRequirement: 'CompanyWide', implementationAvailable: false,
  requiredPermissionCodes: ['sales.orders.read', 'sales.orders.write'], requestedRolePrerequisiteCodes: ['sales.orders.read'], missingAfterCodeUnion: ['sales.orders.write'],
}] })
it('retains declared implementation and missing-code facts without inventing readiness or grant fields', () => {
  const result = decodeRoleCapabilityImpact(raw(), hash)
  expect(result?.candidates[0].implementationAvailable).toBe(false)
  expect(result?.candidates[0].missingAfterCodeUnion).toEqual(['sales.orders.write'])
  expect(result?.candidates[0]).not.toHaveProperty('isGranted')
})
it.each(['source', 'duplicate', 'grant', 'missing', 'requested'])('rejects malformed %s projection', change => {
  const source = raw()
  const value = change === 'source' ? { ...source, roleSourceSha256: 'c'.repeat(64) }
    : change === 'duplicate' ? { ...source, candidates: [source.candidates[0], source.candidates[0]] }
    : change === 'grant' ? { ...source, isGranted: true }
    : change === 'missing' ? { ...source, candidates: [{ ...source.candidates[0], missingAfterCodeUnion: ['unknown'] }] }
    : { ...source, candidates: [{ ...source.candidates[0], requestedRolePrerequisiteCodes: [] }] }
  expect(decodeRoleCapabilityImpact(value, hash)).toBeNull()
})
