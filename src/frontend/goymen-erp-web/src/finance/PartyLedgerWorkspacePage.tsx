import { useQuery } from '@tanstack/react-query'
import { useNavigate, useSearchParams } from 'react-router'
import { fetchCounterparties } from '../cari/api'
import type { CounterpartyListItem, CounterpartyPage } from '../cari/contract'
import { PartyPicker } from '../cari/PartyPicker'
import type { ViewOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { LEDGER_QUERY, partyLedgerPath } from './capabilities'
import { isBoundUuid } from './contract'
import { OpenPartyAccounts, PartyAccountOpenItems } from './PartyAccounts'
import { PartyLedger, type PartyLedgerRange } from './PartyLedger'
import { RealizedExchangeReport } from './RealizedExchangeReport'
import { WORKSPACE_PICK_HINT, WORKSPACE_PICK_LABEL } from './partyLedgerText'
import styles from './Finance.module.css'

/** Page size asked per read and how many pages the Muhasebe name read follows; beyond that a row shows a reference. */
const NAMES_PAGE_SIZE = 100
const NAMES_MAX_PAGES = 5

interface NamedAccount {
  readonly key: string
  readonly partyId: string
  readonly companyAccountId: string
  readonly label: string
}

interface NameList {
  readonly accounts: readonly NamedAccount[]
  readonly partial: boolean
}

/**
 * B-05 (KLN-D3, FNS-D14): the party ledger and balance summary as a page of its own, opened from Muhasebe > Cari
 * Hesaplar and from Cari > Cari Hesap Takibi. Both are Finance's read of the one open-item sub-ledger; neither is a new
 * master. The chosen party account and the date range live in the address (`LEDGER_QUERY`), so reopening the address
 * shows the same ledger and a row's source can be opened and come back.
 *
 * The account is chosen in Cari's search-and-choose box (`PartyPicker`): the server searches the whole authorized list,
 * so no account is out of reach behind a bounded page.
 *
 * M-03 (`openAccounts`, Muhasebe > Cari Hesaplar only): above the picker, the company's party accounts with open
 * items and their open receivable / open payable per currency; under the chosen ledger, that account's open items.
 * FX-E (`openAccounts` only): at the foot, the company's realized exchange difference report, read when asked. Those
 * tables name their accounts from a bounded read of the Cari list; an account beyond it is shown by reference.
 */
export function PartyLedgerWorkspacePage({
  companyId,
  base,
  title,
  openAccounts = false,
}: {
  readonly companyId: string
  readonly base: string
  readonly title: string
  readonly openAccounts?: boolean
}) {
  const navigate = useNavigate()
  const [search] = useSearchParams()
  const boundary = useAuthBoundary()
  const names = useQuery({
    queryKey: ['finance', companyId, 'party-ledger-workspace-names'],
    enabled: openAccounts,
    queryFn: async ({ signal }): Promise<ViewOutcome<NameList>> => {
      // The bindings are captured before the first read, so a late 401/403 of a departed actor is discarded.
      const snapshot = boundary.capture()
      const outcome = await readNameList(companyId, signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) {
        boundary.report(outcome.status, snapshot)
      }
      return outcome
    },
  })
  const accounts = names.data?.type === 'ok-single' ? names.data.data.accounts : []
  const partyId = single(search, LEDGER_QUERY.party)
  const companyAccountId = single(search, LEDGER_QUERY.account)
  const chosen = isBoundUuid(partyId) && isBoundUuid(companyAccountId)
  const from = single(search, LEDGER_QUERY.from)
  const to = single(search, LEDGER_QUERY.to)
  const range: PartyLedgerRange = from === null && to === null ? defaultRange() : { from: from ?? '', to: to ?? '' }
  const labels = new Map(accounts.map((account) => [account.key, account.label]))

  return (
    <section aria-labelledby="finance-party-ledger-workspace-title">
      <h1 id="finance-party-ledger-workspace-title">{title}</h1>
      <p className={styles.notice}>{WORKSPACE_PICK_HINT}</p>
      {openAccounts ? <OpenPartyAccounts companyId={companyId} base={base} labels={labels} /> : null}
      <PartyPicker id="party-ledger-workspace-party" companyId={companyId} label={WORKSPACE_PICK_LABEL}
        value={chosen ? { partyId, companyAccountId } : null}
        knownLabel={chosen ? labels.get(accountKey(partyId, companyAccountId)) ?? null : null}
        onChange={(choice) => navigate(choice === null
          ? base
          : partyLedgerPath(choice.partyId, choice.companyAccountId, undefined, base))}
        testId="party-ledger-workspace-picker" />
      {chosen ? (
        <PartyLedger partyId={partyId} companyAccountId={companyAccountId} range={range}
          onRange={(next) => navigate(partyLedgerPath(partyId, companyAccountId, next, base))} />
      ) : null}
      {chosen && openAccounts ? (
        <PartyAccountOpenItems companyId={companyId} partyId={partyId} companyAccountId={companyAccountId} />
      ) : null}
      {openAccounts ? <RealizedExchangeReport companyId={companyId} labels={labels} /> : null}
    </section>
  )
}

/**
 * Follows the opaque cursor up to `NAMES_MAX_PAGES`; a page that fails ends the read with that failure, and a list the
 * server says has more beyond the bound is returned as partial rather than silently cut.
 */
async function readNameList(companyId: string, signal: AbortSignal): Promise<ViewOutcome<NameList>> {
  const items: CounterpartyListItem[] = []
  const seen = new Set<string>()
  let cursor: string | undefined
  for (let pageNumber = 0; pageNumber < NAMES_MAX_PAGES; pageNumber += 1) {
    const outcome = await fetchCounterparties(
      { mode: 'single', companyId },
      {
        partyState: 'active', accountState: 'active', sort: 'legalName', direction: 'asc',
        pageSize: NAMES_PAGE_SIZE, cursor,
      },
      signal,
    )
    if (outcome.type !== 'ok-single') return outcome as ViewOutcome<NameList>
    const page: CounterpartyPage = outcome.data
    for (const item of page.items) {
      // A party that repeats across pages means the continuation is broken: fail closed.
      if (seen.has(item.id)) return { type: 'malformed' }
      seen.add(item.id)
      items.push(item)
    }
    if (!page.hasMore) return { type: 'ok-single', data: { accounts: toAccounts(items), partial: false } }
    if (page.nextCursor === null) return { type: 'malformed' }
    cursor = page.nextCursor
  }
  return { type: 'ok-single', data: { accounts: toAccounts(items), partial: true } }
}

function toAccounts(items: readonly CounterpartyListItem[]): NamedAccount[] {
  return items.filter((item) => item.isActive).flatMap((item) => {
    // Single-company mode decodes to exactly one account per party (a second one is a malformed response), so one
    // active account is one option; a party never has an account here that is silently left out.
    return item.companyAccounts.filter((account) => account.isActive).map((account) => ({
      key: accountKey(item.id, account.id),
      partyId: item.id,
      companyAccountId: account.id,
      label: partyLabel(item),
    }))
  })
}

function accountKey(partyId: string, companyAccountId: string): string {
  return `${partyId}:${companyAccountId}`
}

function single(search: URLSearchParams, name: string): string | null {
  return search.getAll(name).length === 1 ? search.get(name) : null
}

function defaultRange(now: Date = new Date()): PartyLedgerRange {
  const pad = (value: number) => String(value).padStart(2, '0')
  const month = `${now.getFullYear()}-${pad(now.getMonth() + 1)}`
  return { from: `${month}-01`, to: `${month}-${pad(now.getDate())}` }
}

function partyLabel(item: CounterpartyListItem): string {
  return item.tradeName === null ? `${item.code} - ${item.legalName}` : `${item.code} - ${item.legalName} (${item.tradeName})`
}
