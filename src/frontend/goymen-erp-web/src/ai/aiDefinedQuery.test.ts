import { expect, it } from 'vitest'
import { buildOtifQueryArguments, EMPTY_OTIF_QUERY, isOtifQueryTool } from './aiDefinedQuery'

const fields = { from: '2026-11-01', to: '2026-11-28', page: '2', pageSize: '50' }

it('uses only the exact existing OTIF version and explicitly entered native arguments', () => {
  expect(isOtifQueryTool({ toolId: 'reporting.otif-page.v1', version: '1', ownerModule: 'Reporting', dataClass: 'Confidential' })).toBe(true)
  expect(isOtifQueryTool({ toolId: 'reporting.otif-page.v1', version: '2', ownerModule: 'Reporting', dataClass: 'Confidential' })).toBe(false)
  expect(isOtifQueryTool(undefined)).toBe(false)
  expect(buildOtifQueryArguments(EMPTY_OTIF_QUERY)).toBe('invalid')
  expect(buildOtifQueryArguments(fields)).toEqual({ from: '2026-11-01', to: '2026-11-28', page: 2, pageSize: 50 })
})

it.each([
  { from: '2026-02-30' }, { from: '0000-01-01' }, { to: '2026-10-31' },
  { from: '2026-11-01T00:00:00Z' }, { page: '0' }, { page: '01' }, { page: '2e1' },
  { page: '2147483648' }, { page: '1.5' }, { pageSize: '501' }, { pageSize: '' },
])('rejects nonnative dates and pagination instead of silently substituting defaults %#', delta => {
  expect(buildOtifQueryArguments({ ...fields, ...delta })).toBe('invalid')
})

it('preserves native boundary values without performing report arithmetic', () => {
  expect(buildOtifQueryArguments({ from: '0001-01-01', to: '9999-12-31', page: '2147483647', pageSize: '500' }))
    .toEqual({ from: '0001-01-01', to: '9999-12-31', page: 2147483647, pageSize: 500 })
})
