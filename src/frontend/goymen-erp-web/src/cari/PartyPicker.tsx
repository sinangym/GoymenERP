/**
 * The shared Cari account search-and-choose box (screen review C4 over `ui/SearchPicker`): a screen that needs one
 * party account of the active company names it here instead of asking for typed identities.
 *
 * - The list is the Cari owner's authorized account list (`GET /counterparties`, the same read the Cari list uses),
 *   asked for the active company only (`X-Company-Id`), active parties and active accounts, the server's search term
 *   (`q`) and one page. Nothing is filtered or ranked on this side beyond dropping a row that is not an active account
 *   of the asked company (the decoder already refuses a foreign account).
 * - The choice is reported as the party id, its company account id and the server's name; the caller keeps the value
 *   and every policy (which roles, whether the account may carry the record). The server checks the pair again on
 *   every command.
 * - A 401/403 goes to the shared auth boundary; every other failure is a distinct state with a retry.
 * - The query is keyed on the shell context and the route entry, so another company's list is never offered.
 */

import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { fetchCounterparties } from './api'
import type { CounterpartyListItem } from './contract'
import { PARTY_PICKER_TEXT as T, partyPickerLabel } from './partyPickerText'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString } from '../shell/shellState'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Field } from '../ui/Field'
import { SearchPicker, type SearchPickerOption } from '../ui/SearchPicker'

/** How many accounts one search answer shows; beyond it the box asks for a narrower term. */
export const PARTY_PICKER_PAGE_SIZE = 50
/** The longest search term the box sends (the Cari list's own search bound in the other search boxes). */
export const PARTY_SEARCH_MAX_LENGTH = 200

export interface PartyPickerSelection {
  readonly partyId: string
  readonly companyAccountId: string
}

export interface PartyPickerChoice extends PartyPickerSelection {
  /** "code - legal name (trade name)" as the server published it. */
  readonly label: string
}

export interface PartyPickerProps {
  /** The verified single active company; the list is asked for it alone. */
  readonly companyId: string
  readonly value: PartyPickerSelection | null
  /** The chosen account, or null when the user cleared the box. */
  readonly onChange: (choice: PartyPickerChoice | null) => void
  readonly label?: string
  readonly help?: string
  readonly error?: string | null
  readonly disabled?: boolean
  /** The name of a value set from outside (the address, a caller's own read) when the current page does not carry it. */
  readonly knownLabel?: string | null
  readonly id?: string
  readonly testId?: string
}

interface PickerPage {
  readonly options: readonly PartyPickerChoice[]
  readonly hasMore: boolean
}

const keyOf = (value: PartyPickerSelection) => `${value.partyId}|${value.companyAccountId}`

function toPage(items: readonly CounterpartyListItem[], hasMore: boolean, companyId: string): PickerPage {
  const options = items.flatMap((item) => {
    if (!item.isActive || item.companyAccounts.length !== 1) return []
    const account = item.companyAccounts[0]
    if (!account.isActive || account.companyId !== companyId) return []
    return [{ partyId: item.id, companyAccountId: account.id, label: partyPickerLabel(item) }]
  })
  return { options, hasMore }
}

export function PartyPicker({
  companyId,
  value,
  onChange,
  label = T.label,
  help = T.help,
  error,
  disabled = false,
  knownLabel = null,
  id,
  testId,
}: PartyPickerProps) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const context = contextKey(shell)
  const namespace = context === null ? 'no-context' : contextKeyString(context)
  const [term, setTerm] = useState('')
  const [chosen, setChosen] = useState<PartyPickerChoice | null>(null)

  const query = useQuery({
    queryKey: [namespace, shell.routeEntryGeneration, 'cari-party-picker', companyId, term],
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchCounterparties(
        { mode: 'single', companyId },
        {
          ...(term === '' ? {} : { q: term }),
          partyState: 'active',
          accountState: 'active',
          sort: 'legalName',
          direction: 'asc',
          pageSize: PARTY_PICKER_PAGE_SIZE,
        },
        signal,
      )
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) {
        boundary.report(outcome.status, snapshot)
      }
      return outcome
    },
    // The previous term's page stays visible while the new term is read (the box says it is reading).
    placeholderData: (previous) => previous,
  })

  const state = (query.isPending
    ? { kind: 'initial-loading' }
    : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<{
      readonly items: readonly CounterpartyListItem[]
      readonly hasMore: boolean
    }>
  const page = state.kind === 'ready' ? toPage(state.data.items, state.data.hasMore, companyId) : null
  const selectedKey = value === null ? '' : keyOf(value)
  const onPage = page?.options.find((option) => keyOf(option) === selectedKey) ?? null
  const kept = onPage ?? (chosen !== null && keyOf(chosen) === selectedKey ? chosen : null)
  const selectedLabel = value === null ? null : kept?.label ?? knownLabel ?? T.kept
  const options: SearchPickerOption[] | null = page === null
    ? null
    : page.options.map((option) => ({ key: keyOf(option), label: option.label }))

  return (
    <>
      <Field id={id} label={label} help={help} error={error ?? undefined}>
        {(control) => (
          <SearchPicker
            control={control}
            options={options}
            loading={query.isFetching}
            selectedKey={selectedKey}
            selectedLabel={selectedLabel}
            onSearch={setTerm}
            onSelect={(key) => {
              if (key === '') {
                setChosen(null)
                onChange(null)
                return
              }
              const choice = page?.options.find((option) => keyOf(option) === key) ?? null
              if (choice === null) return
              setChosen(choice)
              onChange(choice)
            }}
            text={T.picker}
            maxLength={PARTY_SEARCH_MAX_LENGTH}
            disabled={disabled}
            testId={testId}
          />
        )}
      </Field>
      {page?.hasMore === true ? <p role="status" data-state="party-picker-more">{T.more}</p> : null}
      {state.kind !== 'ready' && state.kind !== 'initial-loading' ? (
        <StateBlock state={state} subject={T.subject} onRetry={() => { void query.refetch() }} />
      ) : null}
    </>
  )
}
