/**
 * H-11 (hubvogal): the home page's quick actions row — new sales quote, new sales order, Onaylarım, Raporlar. Each link
 * is drawn only for an actor the shell already lets through the screen it opens (the same check as that screen's route
 * gate), so no new permission is added; the opened screen and the backend authorize again. With none, the row is not
 * drawn at all.
 *
 * "Raporlar" has no capability of its own (NEEDS-SINAN #1189): it is drawn while the server's report catalogue lists at
 * least one report for this actor — the same read the home charts already use.
 */
import { Link } from 'react-router'
import { useShellState } from './shellContext'
import { capabilityFailClosed, hasCapability } from './shellState'
import { CAPABILITY, CAPABILITY_ROUTE } from './capabilities'
import { QUICK_ACTIONS_TEXT as T } from './quickActionsText'
import { useSalesPoolCapability } from '../sales/poolCapabilities'
import { SALES_POOL_ROUTE } from '../sales/capabilities'
import { APPROVAL_SOURCES, WORK_ROUTE } from '../work/workText'
import { WORK_INBOX_CAPABILITIES } from '../work/workInboxKinds'
import { useReportCatalog } from '../reporting/useReportCatalog'
import { REPORTING_ROUTE } from '../reporting/reportingContract'
import styles from './QuickActions.module.css'

interface QuickAction {
  readonly key: string
  readonly label: string
  readonly path: string
}

export function QuickActions() {
  const shell = useShellState()
  const canCreateQuote = useSalesPoolCapability('quotesCreate')
  const { catalog } = useReportCatalog()
  if (capabilityFailClosed(shell)) return null

  // Onaylarım: the same rule as the home page's own entry — a module approval list, else the Work inbox.
  const approvalSources = APPROVAL_SOURCES.some((source) => hasCapability(shell, source.capability))
  const inbox = WORK_INBOX_CAPABILITIES.some((capability) => hasCapability(shell, capability))

  const actions: QuickAction[] = [
    ...(canCreateQuote ? [{ key: 'quote', label: T.newQuote, path: SALES_POOL_ROUTE.quoteCreate }] : []),
    ...(hasCapability(shell, CAPABILITY.salesDraftsCreate)
      ? [{ key: 'order', label: T.newOrder, path: CAPABILITY_ROUTE[CAPABILITY.salesDraftsCreate] }] : []),
    ...(approvalSources || inbox
      ? [{ key: 'approvals', label: T.approvals, path: approvalSources ? WORK_ROUTE.approvals : WORK_ROUTE.queue }] : []),
    ...((catalog?.reports.length ?? 0) > 0 ? [{ key: 'reports', label: T.reports, path: REPORTING_ROUTE.center }] : []),
  ]
  if (actions.length === 0) return null
  return (
    <nav className={styles.row} aria-label={T.label} data-testid="home-quick-actions">
      <ul>
        {actions.map((action) => (
          <li key={action.key}><Link to={action.path} className={styles.action} data-action={action.key}>{action.label}</Link></li>
        ))}
      </ul>
    </nav>
  )
}
