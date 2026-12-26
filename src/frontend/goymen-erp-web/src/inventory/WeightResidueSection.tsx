import { useId, useState, type FormEvent } from 'react'
import { Link } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { formatInstant } from '../sales/format'
import { poolNotice, usePoolAttempt } from '../sales/poolAttempt'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { DataTable, type DataTableColumn } from '../ui/DataTable'
import { Field } from '../ui/Field'
import styles from './inventory.module.css'
import { inventoryLabelDetailPath } from './labelDetailRoute'
import { formatKg } from './stockPositionText'
import { approveWeightResidues, fetchWeightResidues, WEIGHT_RESIDUE_APPROVALS_PATH, type WeightResidue, type WeightResidueApproval } from './weightResidueApi'
import { WEIGHT_RESIDUE_TEXT as T } from './weightResidueText'

/** SAT-D532: kilograms left on labels whose last piece was shipped below the book weight, and their approval by a second person. */
export function WeightResidueSection({ companyId, namespace }: { readonly companyId: string; readonly namespace: string }) {
  const boundary = useAuthBoundary()
  const id = useId()
  const [chosen, setChosen] = useState<readonly string[]>([])
  const [reason, setReason] = useState('')
  const query = useQuery({
    queryKey: ['inventory-weight-residues', namespace, companyId],
    retry: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchWeightResidues(companyId, signal)
      if (outcome.type === 'http') boundary.report(outcome.status, snapshot)
      return outcome
    },
  })
  const attempt = usePoolAttempt<WeightResidueApproval, { readonly count: number; readonly isReplay: boolean }>('inventory.weight-residues', async (snapshot) => {
    const security = boundary.capture()
    const outcome = await approveWeightResidues(snapshot.payload, { companyId: snapshot.companyId, idempotencyKey: snapshot.key })
    if (outcome.type === 'http') boundary.report(outcome.status, security)
    return outcome
  }, (next) => {
    if (next.phase === 'completed') setReason('')
    if (next.phase !== 'completed' && !(next.phase === 'failed' && next.failure === 'conflict')) return
    setChosen([])
    void query.refetch()
  }, { values: { reason } })
  const view = query.data?.type === 'ok-single' ? query.data.data : null
  const held = attempt.frozen && attempt.state.phase !== 'idle' ? attempt.state.snapshot.payload : null
  // Only what the list still offers can be sent; a residue that left it takes its mark with it.
  const picked = (view?.items ?? []).filter((item) => chosen.includes(item.labelId))
  const notice = poolNotice(attempt.state, { noun: T.subject, onRecord: true, blockedChange: attempt.blockedChange, completed: (result) => T.saved(result.count) })
  const refusal = attempt.state.phase === 'failed' && attempt.state.unresolvedSince === undefined ? T.refusal(attempt.state.problem?.code) : null

  function toggle(row: WeightResidue) {
    if (chosen.includes(row.labelId)) setChosen(chosen.filter((labelId) => labelId !== row.labelId))
    // One that needs its own approval never shares a request with another.
    else if (!row.approvableTogether) setChosen([row.labelId])
    else setChosen([...picked.filter((item) => item.approvableTogether).map((item) => item.labelId), row.labelId])
  }

  function submit(event: FormEvent) {
    event.preventDefault()
    if (attempt.frozen || picked.length === 0 || reason.trim() === '') return
    if (attempt.state.phase === 'completed' || attempt.state.phase === 'failed') attempt.reset()
    attempt.submit(WEIGHT_RESIDUE_APPROVALS_PATH, {
      labels: picked.map((item) => ({ labelId: item.labelId, expectedLabelVersion: item.labelVersion })), reason: reason.trim(),
    })
  }

  const columns: readonly DataTableColumn<WeightResidue>[] = [
    { key: 'select', header: T.select, cell: (row) => row.readerMayApprove
      ? <input type="checkbox" aria-label={T.selectLabel(row.labelCode)} disabled={attempt.frozen}
        checked={held === null ? chosen.includes(row.labelId) : held.labels.some((label) => label.labelId === row.labelId)} onChange={() => toggle(row)} />
      : null },
    { key: 'label', header: T.label, cell: (row) => <Link to={inventoryLabelDetailPath(row.labelId)}>{row.labelCode}</Link> },
    { key: 'quantity', header: T.quantity, align: 'end', cell: (row) => formatKg(row.quantityKg) },
    { key: 'booked', header: T.booked, align: 'end', cell: (row) => formatKg(row.lastShipmentBookedKg) },
    { key: 'share', header: T.share, align: 'end', cell: (row) => formatKg(row.sharePercent) },
    { key: 'shippedAt', header: T.shippedAt, cell: (row) => formatInstant(row.shippedAtUtc) },
    { key: 'approval', header: T.approval, cell: (row) => !row.readerMayApprove ? T.samePerson
      : row.approvableTogether ? T.together : row.weigherKnown ? T.alone : T.weigherUnknown },
  ]

  return <section aria-labelledby={id}>
    <h2 id={id}>{T.heading}</h2>
    <p>{T.help}</p>
    {view === null
      ? <StateBlock state={query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })}
        subject={T.subject} onRetry={() => void query.refetch()} />
      : view.items.length === 0 ? <p role="status">{T.empty}</p>
        : <>
          <p>{T.rule(formatKg(view.togetherBelowPercent))}</p>
          {view.windowFull ? <p>{T.windowFull}</p> : null}
          <DataTable label={T.table} columns={columns} rows={view.items} rowKey={(row) => row.labelId} />
        </>}
    {held !== null ? <p>{T.held(held.labels.length)}</p> : null}
    {held !== null || (view !== null && view.items.some((item) => item.readerMayApprove))
      ? <form className={styles.form} onSubmit={submit}>
        <Field label={T.reason}>{(control) => <input {...control} type="text" maxLength={1000} value={held?.reason ?? reason} disabled={attempt.frozen}
          onChange={(event) => setReason(event.target.value)} />}</Field>
        <Button type="submit" variant="primary" disabled={attempt.frozen || picked.length === 0 || reason.trim() === ''}>{T.approve(picked.length)}</Button>
      </form>
      : null}
    {refusal !== null ? <p role="alert">{refusal}</p> : notice === null ? null : <p role={notice.role}>{notice.message}</p>}
    {notice?.offerRetry ? <>
      <Button type="button" onClick={attempt.retry}>{T.retry}</Button>
      <Button type="button" onClick={attempt.leave}>{T.leave}</Button>
    </> : null}
  </section>
}
