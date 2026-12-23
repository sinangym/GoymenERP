/**
 * K04-2 — what an external warehouse is for: a subcontractor's, or plain storage of our own goods. Until somebody chooses,
 * the card says so and nothing leaves for it. Every change is listed with its old and new kind, who made it, when and why.
 */
import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { fetchExternalKindChanges } from './api'
import type { LocationSummary } from './contract'
import { MasterFormLauncher, MasterRecordForm } from './MasterRecordForm'
import { EXTERNAL_KIND_TEXT as T, externalKindLabel, savedNotice } from './organizationText'
import { StateBlock } from '../shell/StateBlock'
import { useShellState } from '../shell/shellContext'
import { classifyOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import styles from './LocationDetailPage.module.css'

export function LocationExternalKindSection({ location, companyId, namespace, canEdit, onRefresh }: {
  readonly location: LocationSummary
  readonly companyId: string
  readonly namespace: string
  readonly canEdit: boolean
  readonly onRefresh: () => Promise<void>
}) {
  const [open, setOpen] = useState(false)
  const [saved, setSaved] = useState<null | { readonly replayed: boolean }>(null)
  const undecided = location.externalKind === undefined
  return (
    <>
      {undecided ? <p role="status">{T.undecidedNote}</p> : null}
      {!canEdit ? null : open ? (
        <MasterRecordForm
          heading={T.choose}
          companyId={companyId}
          dirtyScope="organization.location.external-kind"
          initial={{ code: location.code, name: location.name, choice: location.externalKind ?? '' }}
          fixedRecord
          choice={{ label: T.kind, options: T.options, help: T.help }}
          buildCommand={(values) => ({ kind: 'choose-external-kind', id: location.id, externalKind: values.choice,
            expectedVersion: location.version, reason: values.reason })}
          onUpdated={async (replayed) => {
            await onRefresh()
            setSaved({ replayed })
            setOpen(false)
          }}
          onReload={onRefresh}
          onCancel={() => setOpen(false)}
        />
      ) : (
        <MasterFormLauncher label={T.choose} saved={saved === null ? null : savedNotice(saved.replayed)}
          onOpen={() => { setSaved(null); setOpen(true) }} />
      )}
      <ExternalKindChanges location={location} companyId={companyId} namespace={namespace} />
    </>
  )
}

function ExternalKindChanges({ location, companyId, namespace }: {
  readonly location: LocationSummary; readonly companyId: string; readonly namespace: string
}) {
  const boundary = useAuthBoundary()
  const shell = useShellState()
  // The version is part of the key: a change moves it, so the list behind the card is never the old one.
  const query = useQuery({
    queryKey: [namespace, shell.routeEntryGeneration, 'organization-location-kind-changes', location.id, location.version],
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchExternalKindChanges(companyId, location.id, signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, snapshot)
      return outcome
    },
  })
  if (query.isPending) return <StateBlock state={{ kind: 'initial-loading' }} subject={T.history} />
  if (query.data?.type !== 'ok-single') return <StateBlock state={classifyOutcome(query.data ?? { type: 'malformed' })} subject={T.history}
    onRetry={() => void query.refetch()} />
  const changes = query.data.data
  return (
    <section aria-label={T.history} className={styles.card}>
      <h2>{T.history}</h2>
      {changes.length === 0 ? <p>{T.noChange}</p> : (
        <table>
          <caption>{T.historyCaption}</caption>
          <thead><tr>{T.columns.map((column) => <th key={column} scope="col">{column}</th>)}</tr></thead>
          <tbody>
            {changes.map((change) => (
              <tr key={change.locationVersion}>
                <td>{new Date(change.changedAtUtc).toLocaleString('tr-TR', { timeZone: 'Europe/Istanbul' })}</td>
                <td>{externalKindLabel(change.previousKind ?? undefined)}</td>
                <td>{externalKindLabel(change.kind)}</td>
                <td>{change.changedBy}</td>
                <td>{change.reason}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  )
}
