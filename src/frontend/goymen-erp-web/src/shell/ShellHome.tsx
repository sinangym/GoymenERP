/**
 * Index route for SHELL-PILOT-01. Shows the resolved company context and an
 * honest "no module yet" message — no mock KPI / dashboard / business route
 * (DEC-GOV-007, ERP-000K_SHELL_CONTRACT §11).
 *
 * D-05: the "Onaylarım" entry appears only for an actor the server grants the native Finance approve capability; it
 * shows no count or KPI, only the way to the read-only inbox of the Finance pilot.
 *
 * #1189 7660186861 md.1: below the entries, `HomeCharts` draws three charts from real server reads only (no mock KPI),
 * each for an actor who already holds that read.
 *
 * H-11 (hubvogal): under the intro, the quick actions row (`QuickActions`), each link only for an actor who may open it.
 * H-11 (hubvogal): above them, today's approved USD/EUR rates (`TodayRatesCard`), for an actor who may read rates.
 *
 * AG-064: the stuck-delivery warning (`StuckDeliveriesHomeWarning`), only for a holder of `work.outbox.stuck-deliveries`.
 */

import { capabilityFailClosed } from './shellState'
import { useShellState } from './shellContext'
import { useCompanyDirectory } from './useShellOrchestrator'
import { ExceptionHome } from '../work/ExceptionHome'
import { StuckDeliveriesHomeWarning } from '../work/StuckDeliveriesPage'
import { ApprovalsHomeEntry } from '../work/ApprovalsHomeEntry'
import { NotificationsHomeEntry } from '../work/NotificationsPage'
import { MyTasksHomeEntry } from '../work/MyTasksPage'
import { HomeCharts } from './HomeCharts'
import { QuickActions } from './QuickActions'
import { TodayRatesCard } from './TodayRates'
import { Link } from 'react-router'
import { TWO_FACTOR_TEXT } from '../identity/twoFactorText'
import { SHELL_HOME_TEXT as T } from './shellHomeText'
import styles from './ShellHome.module.css'

export function ShellHome() {
  const state = useShellState()
  const directory = useCompanyDirectory()
  const activeCompany =
    directory.find((company) => company.id === state.activeContext?.companyId) ?? null
  const featuresClosed = capabilityFailClosed(state)

  return (
    <section className={styles.page} aria-labelledby="shell-home-heading">
      <h1 id="shell-home-heading">{T.heading}</h1>
      <p>
        {T.activeCompany}{' '}
        <strong>{activeCompany?.legalName ?? state.activeContext?.companyId ?? '—'}</strong>
      </p>
      <p>
        {featuresClosed ? T.featuresClosed : T.intro}
      </p>
      <QuickActions />
      <StuckDeliveriesHomeWarning />
      <ExceptionHome />
      <ApprovalsHomeEntry />
      <NotificationsHomeEntry />
      <MyTasksHomeEntry />
      <p><Link to="/hesap/iki-asamali-dogrulama">{TWO_FACTOR_TEXT.title}</Link></p>
      <TodayRatesCard />
      <HomeCharts />
    </section>
  )
}
