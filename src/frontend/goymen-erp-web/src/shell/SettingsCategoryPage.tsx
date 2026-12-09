/**
 * Menü dilimi 6d/6e: a hub page (an Ayarlar category or a work-area hub). It lists the hub's granted screens
 * (`hubLeaves`, the rule the sidebar draws the hub by); each link still opens behind its own route gate, and the backend authorizes
 * every read again. The route itself is a `CapabilityRoute` over the category's screens, so an actor granted none of
 * them gets the neutral not-found block.
 */
import { Link } from 'react-router'
import { useShellState } from './shellContext'
import { hubLeaves } from './navEntries'
import { NAV_GROUPS, NAV_TEXT, SETTINGS_CATEGORIES, hubEntry, type SettingsCategory } from './navigation'
import styles from './SettingsCategoryPage.module.css'

export function SettingsCategoryPage({ category }: { readonly category: SettingsCategory }) {
  const shell = useShellState()
  const leaves = hubLeaves(category, shell)
  const headingId = `settings-category-${category.id}`
  // Menü dilimi 6e: the page names the work area that draws it (Ayarlar, Muhasebe, Finans & Hazine).
  const parent = NAV_GROUPS.find((group) => group.entries.includes(hubEntry(category.id)))?.label
    ?? NAV_TEXT.settingsCategoryParent
  return (
    <section className={styles.page} aria-labelledby={headingId} data-testid={headingId}>
      <p className={styles.parent}>{parent}</p>
      <h1 id={headingId}>{category.label}</h1>
      <p className={styles.intro}>{SETTINGS_CATEGORIES.some((candidate) => candidate.id === category.id) ? NAV_TEXT.settingsCategoryIntro : NAV_TEXT.hubIntro}</p>
      <ul className={styles.list}>
        {leaves.map((leaf) => (
          <li key={leaf.key}>
            <Link className={styles.link} to={leaf.path}>{leaf.label}</Link>
          </li>
        ))}
      </ul>
    </section>
  )
}
