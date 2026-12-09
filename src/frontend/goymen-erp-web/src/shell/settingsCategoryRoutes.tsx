/** Menü dilimi 6d/6e: one static route per hub page (Ayarlar categories, work-area hubs), gated on the hub's own screens. */
import type { RouteObject } from 'react-router'
import { CapabilityRoute } from './CapabilityRoute'
import { NAV_HUBS, NAV_PURPOSE_CAPABILITIES } from './navigation'
import { SettingsCategoryPage } from './SettingsCategoryPage'

export const settingsCategoryRoutes: RouteObject[] = NAV_HUBS.map((category) => ({
  path: category.path.slice(1),
  element: (
    <CapabilityRoute capability={category.entries.flatMap((entry) => NAV_PURPOSE_CAPABILITIES[entry] ?? [entry])}>
      <SettingsCategoryPage category={category} />
    </CapabilityRoute>
  ),
}))
