/**
 * AG-046 — reads, assigns or clears the responsible person of the Cari card's selected-company account.
 *
 * What is offered comes from the read's `viewer` block; the server re-authorizes every command and decides who may be
 * assigned. Both reads are side reads and never move the card's command-readiness slot.
 */

import { useCallback, useId, useMemo, useState, type FormEvent } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import {
  RESPONSIBLE_TEXT as T,
  assignAccountResponsible,
  fetchAccountResponsible,
  fetchResponsibleCandidates,
  type ResponsiblePerson,
} from './accountResponsible'
import type { ContractContext } from './clientContract'
import { useCustomerGroupCommand } from './useCustomerGroupCommand'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import styles from './CariCustomerGroup.module.css'

interface Props {
  readonly partyId: string
  readonly companyId: string
  readonly namespace: string
  readonly contractContext: ContractContext | null
}

const NONE = ''

function personLabel(person: ResponsiblePerson): string {
  if (person.displayName === null) return T.nameUnavailable
  return person.isActiveInCompany === true ? person.displayName : `${person.displayName}${T.passiveSuffix}`
}

export function CariResponsiblePanel({ partyId, companyId, namespace, contractContext }: Props) {
  const queryClient = useQueryClient()
  const boundary = useAuthBoundary()
  const searchId = useId()
  const selectId = useId()
  const [searchText, setSearchText] = useState('')
  const [search, setSearch] = useState('')
  const [choice, setChoice] = useState<string | null>(null)
  const accountKey = useMemo(
    () => [namespace, 'counterparty-account-responsible', partyId, companyId],
    [namespace, partyId, companyId],
  )

  const account = useQuery({
    queryKey: accountKey,
    queryFn: async ({ signal }) => {
      const security = boundary.capture()
      const outcome = await fetchAccountResponsible(partyId, companyId, signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) {
        boundary.report(outcome.status, security)
      }
      return outcome
    },
  })
  const candidates = useQuery({
    queryKey: [namespace, 'counterparty-responsible-candidates', companyId, search],
    enabled: account.data?.type === 'ok' && account.data.data.viewer.canAssign,
    queryFn: ({ signal }) => fetchResponsibleCandidates(companyId, search, signal),
  })
  // The account version is shared by the card's account panels, so the customer group's read is stale too.
  const refresh = useCallback(() => {
    void queryClient.invalidateQueries({ queryKey: accountKey })
    void queryClient.invalidateQueries({ queryKey: [namespace, 'counterparty-account-customer-group', partyId, companyId] })
  }, [accountKey, companyId, namespace, partyId, queryClient])
  const command = useCustomerGroupCommand(companyId, contractContext, `cari.responsible:${partyId}`, refresh)

  if (account.isPending) {
    return (
      <div className={styles.panel} data-testid="cari-responsible" data-state="loading">
        <h3 className={styles.title}>{T.heading}</h3>
        <p className={styles.muted} role="status">
          {T.loading}
        </p>
      </div>
    )
  }

  const outcome = account.data
  if (outcome === undefined || outcome.type !== 'ok') {
    const forbidden = outcome?.type === 'http' && outcome.status === 403
    return (
      <div className={styles.panel} data-testid="cari-responsible" data-state={forbidden ? 'forbidden' : 'error'}>
        <h3 className={styles.title}>{T.heading}</h3>
        <p className={styles.error} role="alert">
          {forbidden ? T.forbidden : T.error}
        </p>
        {forbidden ? null : (
          <div className={styles.actions}>
            <button type="button" className={styles.button} onClick={() => void account.refetch()}>
              {T.readAgain}
            </button>
          </div>
        )}
      </div>
    )
  }

  const view = outcome.data
  const current = view.responsible
  const list = candidates.data?.type === 'ok' ? candidates.data.data : null
  const others = list === null ? [] : list.items.filter((person) => person.userId !== current?.userId)
  const selected = choice ?? current?.userId ?? NONE
  const changed = selected !== (current?.userId ?? NONE)
  const locked = command.busy || command.unresolved

  const submit = async (event: FormEvent) => {
    event.preventDefault()
    if (!changed || locked) return
    const target = selected === NONE ? null : selected
    const ok = await command.run(
      `assign-responsible:${partyId}`,
      (context) => assignAccountResponsible(context, partyId, view.version, target),
      target === null ? T.cleared : T.assigned,
    )
    if (ok) setChoice(null)
  }
  // A choice that a new search would hide is dropped, so what is saved is always what is shown.
  const runSearch = () => {
    setChoice(null)
    setSearch(searchText.trim())
  }

  return (
    <div className={styles.panel} data-testid="cari-responsible" data-state="ready">
      <h3 className={styles.title}>{T.heading}</h3>
      <p className={styles.muted}>{T.note}</p>
      <p>
        <span className={current === null ? undefined : styles.value} data-responsible={current?.userId ?? 'none'}>
          {current === null ? T.none : personLabel(current)}
        </span>
      </p>

      {view.viewer.canAssign ? (
        <form className={styles.form} onSubmit={(event) => void submit(event)} aria-busy={command.busy}>
          <label htmlFor={searchId}>{T.searchLabel}</label>
          <input
            id={searchId}
            type="search"
            maxLength={100}
            value={searchText}
            disabled={locked}
            onChange={(event) => setSearchText(event.target.value)}
            onKeyDown={(event) => {
              if (event.key !== 'Enter') return
              event.preventDefault()
              runSearch()
            }}
          />
          <div className={styles.actions}>
            <button type="button" className={styles.button} disabled={locked} onClick={runSearch}>
              {T.search}
            </button>
          </div>
          {candidates.isPending ? (
            <p className={styles.muted} role="status">
              {T.candidatesLoading}
            </p>
          ) : list === null ? (
            <div className={styles.actions}>
              <p className={styles.error} role="alert">
                {T.candidatesError}
              </p>
              <button type="button" className={styles.button} onClick={() => void candidates.refetch()}>
                {T.readAgain}
              </button>
            </div>
          ) : (
            <>
              <label htmlFor={selectId}>{T.selectLabel}</label>
              <select id={selectId} value={selected} disabled={locked} onChange={(event) => setChoice(event.target.value)}>
                <option value={NONE}>{T.noneOption}</option>
                {current === null ? null : <option value={current.userId}>{personLabel(current)}</option>}
                {others.map((person) => (
                  <option key={person.userId} value={person.userId}>
                    {person.displayName}
                  </option>
                ))}
              </select>
              {list.items.length === 0 ? <p className={styles.muted}>{T.noCandidates}</p> : null}
              {list.hasMore ? <p className={styles.muted}>{T.hasMore}</p> : null}
            </>
          )}
          <div className={styles.actions}>
            <button type="submit" className={styles.button} disabled={!changed || locked}>
              {command.busy ? T.saving : T.save}
            </button>
          </div>
        </form>
      ) : null}

      <div aria-live="polite">
        {command.notice === null ? null : (
          <p
            className={command.notice.tone === 'ok' ? styles.ok : styles.error}
            role={command.notice.tone === 'ok' ? 'status' : 'alert'}
            data-notice={command.notice.tone}
          >
            {command.notice.text}
          </p>
        )}
      </div>
      {command.unresolved && !command.busy ? (
        <div className={styles.actions}>
          <button type="button" className={styles.button} onClick={() => void command.retry()}>
            {T.retrySame}
          </button>
        </div>
      ) : null}
    </div>
  )
}
