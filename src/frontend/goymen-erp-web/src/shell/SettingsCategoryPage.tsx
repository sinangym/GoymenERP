/**
 * Menü dilimi 6d: an Ayarlar category page. It lists the category's granted screens (`settingsCategoryLeaves`, the
 * rule the sidebar draws the category by); each link still opens behind its own route gate, and the backend authorizes
 * every read again. The route itself is a `CapabilityRoute` over the category's screens, so an actor granted none of
 * them gets the neutral not-found block.
 */
import { Link } from 'react-router'
import { useShellState } from './shellContext'
import { settingsCategoryLeaves } from './navEntries'
import { NAV_TEXT, type SettingsCategory } from './navigation'
import styles from './SettingsCategoryPage.module.css'

export function SettingsCategoryPage({ category }: { readonly category: SettingsCategory }) {
  const shell = useShellState()
  const leaves = settingsCategoryLeaves(category, shell)
  const headingId = `settings-category-${category.id}`
  return (
    <section className={styles.page} aria-labelledby={headingId} data-testid={headingId}>
      <p className={styles.parent}>{NAV_TEXT.settingsCategoryParent}</p>
      <h1 id={headingId}>{category.label}</h1>
      <p className={styles.intro}>{NAV_TEXT.settingsCategoryIntro}</p>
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
