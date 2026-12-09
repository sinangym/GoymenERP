/** Menü dilimi 6d: one static route per Ayarlar category page, gated on the category's own screens. */
import type { RouteObject } from 'react-router'
import { CapabilityRoute } from './CapabilityRoute'
import { NAV_PURPOSE_CAPABILITIES, SETTINGS_CATEGORIES, settingsCategoryPath } from './navigation'
import { SettingsCategoryPage } from './SettingsCategoryPage'

export const settingsCategoryRoutes: RouteObject[] = SETTINGS_CATEGORIES.map((category) => ({
  path: settingsCategoryPath(category.id).slice(1),
  element: (
    <CapabilityRoute capability={category.entries.flatMap((entry) => NAV_PURPOSE_CAPABILITIES[entry] ?? [entry])}>
      <SettingsCategoryPage category={category} />
    </CapabilityRoute>
  ),
}))
