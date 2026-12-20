import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { fetchCounterparties } from '../cari/api'
import type { CounterpartyListItem, CounterpartyPage } from '../cari/contract'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { financePartyLabel } from './partyLabel'

/** The texts a screen lends the picker (its own Turkish text file). */
export interface PickerTexts { readonly search: string; readonly choose: string; readonly noAccount: string }

/**
 * DBS-2 / KK-2: a Cari search that answers one active party with its active account in this company, or nothing. The
 * owning command checks the party and account again (fail-closed); this only spares the screen from typing ids.
 */
export function FinancePartyPicker({ company, namespace, label, texts: T, onChoose }: { readonly company: string; readonly namespace: string
  readonly label: string; readonly texts: PickerTexts; readonly onChoose: (party: { partyId: string; accountId: string } | null) => void }) {
  const boundary = useAuthBoundary()
  const [search, setSearch] = useState(''); const [submitted, setSubmitted] = useState<string | null>(null)
  const [chosen, setChosen] = useState('')
  const parties = useQuery({ queryKey: [namespace, 'finance-party-picker', label, submitted], enabled: submitted !== null, queryFn: async ({ signal }) => {
    const stamp = boundary.capture()
    const answer = await fetchCounterparties({ mode: 'single', companyId: company },
      { q: submitted ?? '', partyState: 'active', accountState: 'active', pageSize: 30 }, signal)
    if (answer.type === 'http' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, stamp)
    return answer
  } })
  const state = (parties.isPending ? { kind: 'initial-loading' } : classifyOutcome(parties.data ?? { type: 'malformed' })) as RemoteViewState<CounterpartyPage>
  const account = (party: CounterpartyListItem) => party.companyAccounts.find(entry => entry.companyId.toLowerCase() === company.toLowerCase() && entry.isActive)
  const choose = (id: string) => {
    setChosen(id)
    const party = state.kind === 'ready' ? state.data.items.find(entry => entry.id === id) : undefined
    const found = party === undefined ? undefined : account(party)
    onChoose(party !== undefined && found !== undefined ? { partyId: party.id, accountId: found.id } : null)
  }
  const selected = state.kind === 'ready' ? state.data.items.find(entry => entry.id === chosen) : undefined
  return <fieldset><legend>{label}</legend>
    <label>{T.search}<input value={search} onChange={event => setSearch(event.target.value)} /></label>
    <button type="button" onClick={() => { setSubmitted(search); setChosen(''); onChoose(null) }}>{T.search}</button>
    {submitted === null ? null : state.kind !== 'ready' ? <StateBlock state={state} subject={label} onRetry={() => void parties.refetch()} />
      : <label>{label}<select value={chosen} onChange={event => choose(event.target.value)}><option value="">{T.choose}</option>
        {state.data.items.map(party => <option key={party.id} value={party.id}>{financePartyLabel(party)}</option>)}</select></label>}
    {selected !== undefined && account(selected) === undefined ? <p role="alert">{T.noAccount}</p> : null}
  </fieldset>
}

