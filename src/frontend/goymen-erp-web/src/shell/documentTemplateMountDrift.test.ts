import type { ReactElement } from 'react'
import { matchRoutes } from 'react-router'
import { describe, expect, it } from 'vitest'
import { CAPABILITY, CAPABILITY_ROUTE } from './capabilities'
import { documentBrandingRoutes } from './documentBrandingRoutes'
import { NAV_CAPABILITIES, NAV_GROUPS, NAV_PURPOSE_CAPABILITIES, placedEntries } from './navigation'

// IP-27 (#1189 7740303026 item 4, "Her iş ayrı sayfa"): each template purpose is its own page, route and entry.
describe('document template prepare and publish pages', () => {
  it.each([
    [CAPABILITY.documentsSalesTemplatePrepare, CAPABILITY.documentsSalesTemplatePublish],
    [CAPABILITY.documentsInventoryTemplatePrepare, CAPABILITY.documentsInventoryTemplatePublish],
    [CAPABILITY.documentsLogisticsTemplatePrepare, CAPABILITY.documentsLogisticsTemplatePublish],
  ] as const)('gives %s and %s separate routes, entries and single-capability gates', (prepare, publish) => {
    expect(CAPABILITY_ROUTE[prepare]).toMatch(/\/hazirla$/)
    expect(CAPABILITY_ROUTE[publish]).toMatch(/\/yayimla$/)
    expect(CAPABILITY_ROUTE[prepare]).not.toBe(CAPABILITY_ROUTE[publish])
    for (const capability of [prepare, publish]) {
      expect(NAV_CAPABILITIES.filter((entry) => entry === capability)).toHaveLength(1)
      expect(NAV_GROUPS.filter((group) => placedEntries(group).includes(capability)).map((group) => group.id)).toEqual(['settings'])
      expect(NAV_PURPOSE_CAPABILITIES[capability]).toBeUndefined()
      const path = CAPABILITY_ROUTE[capability]
      const route = matchRoutes(documentBrandingRoutes, path)?.at(-1)?.route
      expect(route?.path).toBe(path.slice(1))
      const gate = route?.element as ReactElement<{ capability: string }>
      expect(gate.props.capability).toBe(capability)
    }
  })

  it('does not turn branding management into template preparation or publishing', () => {
    const path = CAPABILITY_ROUTE[CAPABILITY.documentsBrandingManage]
    const route = matchRoutes(documentBrandingRoutes, path)?.at(-1)?.route
    const gate = route?.element as ReactElement<{ capability: string }>
    expect(gate.props.capability).toBe(CAPABILITY.documentsBrandingManage)
    expect(NAV_PURPOSE_CAPABILITIES[CAPABILITY.documentsBrandingManage]).toBeUndefined()
    expect(documentBrandingRoutes).toHaveLength(7)
  })
})
