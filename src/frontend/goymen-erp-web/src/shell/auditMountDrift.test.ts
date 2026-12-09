import { describe, expect, it } from 'vitest'
import { matchRoutes } from 'react-router'
import { AUDIT_CAPABILITY, AUDIT_NAV_LABEL, AUDIT_ROUTE } from '../audit/capabilities'
import { auditRoutes } from '../audit/auditRoutes'
import { NAV_CAPABILITIES } from './AppShell'
import { CAPABILITY, CAPABILITY_NAV_LABEL, CAPABILITY_ROUTE } from './capabilities'
import { NAV_GROUPS, placedEntries, SETTINGS_CATEGORIES } from './navigation'

describe('shell ↔ audit log contract (UI-K02, KLN-D2)', () => {
  it('mirrors the owner id, route and label, with exactly one navigation entry', () => {
    expect(CAPABILITY.identityAuditList).toBe(AUDIT_CAPABILITY.list)
    expect(CAPABILITY_ROUTE[CAPABILITY.identityAuditList]).toBe(AUDIT_ROUTE[AUDIT_CAPABILITY.list])
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.identityAuditList]).toBe(AUDIT_NAV_LABEL[AUDIT_CAPABILITY.list])
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.identityAuditList]).toBe('Denetim kaydı')
    expect(NAV_CAPABILITIES.filter((item) => item === CAPABILITY.identityAuditList)).toHaveLength(1)
  })

  it('is drawn in Ayarlar after the access and user management lists, inside Sistem Yönetimi', () => {
    const owners = NAV_GROUPS.filter((group) => placedEntries(group).includes(CAPABILITY.identityAuditList))
    expect(owners.map((group) => group.id)).toEqual(['settings'])
    // Menü dilimi 6d: KLN-D2's "Sistem Yönetimi" is the Ayarlar category of that name; the audit log follows the
    // access and user management lists in it.
    expect(SETTINGS_CATEGORIES.find((category) => category.id === 'system')).toEqual({
      id: 'system',
      label: 'Sistem yönetimi',
      path: '/ayarlar/kategori/system',
      entries: [CAPABILITY.identityAssignmentsList, CAPABILITY.identityUsersManage, CAPABILITY.identityAuditList,
        CAPABILITY.settingsLoginRateLimit],
    })
  })

  it('mounts exactly one static route for the list', () => {
    expect(auditRoutes).toHaveLength(1)
    expect(matchRoutes(auditRoutes, '/ayarlar/denetim-kaydi')?.at(-1)?.route.path).toBe(
      AUDIT_ROUTE[AUDIT_CAPABILITY.list].slice(1),
    )
  })
})
