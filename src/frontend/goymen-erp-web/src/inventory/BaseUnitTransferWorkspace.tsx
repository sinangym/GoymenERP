import { useQuery } from '@tanstack/react-query'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import type { BaseTransfer } from './transferBaseV2Contract'
import { BaseUnitTransferReversePanel } from './BaseUnitTransferReversePanel'
import { BaseUnitTransferReceiptPanel } from './BaseUnitTransferReceiptPanel'
import { BaseUnitTransferDispatchPanel } from './BaseUnitTransferDispatchPanel'
import { fetchBaseTransfer } from './transferBaseV2Api'
import { TRANSFER_PLAN_CAPABILITY } from './transferPlanApi'
import { BASE_TRANSFER_TEXT as T } from './transferBaseV2Text'

export function BaseUnitTransferWorkspace({ transferId, onPlanned }: { readonly transferId: string; readonly onPlanned: (transfer: BaseTransfer) => void }) {
  const shell = useShellState(), boundary = useAuthBoundary(), context = contextKey(shell)
  if (context === null || shell.activeContext?.scopeMode !== 'single' || !shell.activeContext.companyId || !hasCapability(shell, TRANSFER_PLAN_CAPABILITY))
    return <StateBlock subject={T.detail} state={{ kind: 'forbidden' }} />
  const namespace = `${contextKeyString(context)}:${JSON.stringify(boundary.capture())}`
  return <Detail key={`${namespace}:${shell.routeEntryGeneration}:${transferId}`} companyId={shell.activeContext.companyId} namespace={namespace} transferId={transferId} onPlanned={onPlanned} />
}
function Detail({ companyId, namespace, transferId, onPlanned }: { readonly companyId: string; readonly namespace: string; readonly transferId: string; readonly onPlanned: (transfer: BaseTransfer) => void }) {
  const boundary = useAuthBoundary()
  const query = useQuery({ queryKey: [namespace, 'base-transfer', transferId], retry: false, queryFn: async ({ signal }) => {
    const capture = boundary.capture(), result = await fetchBaseTransfer(companyId, transferId, signal)
    if (result.type === 'http') boundary.report(result.status, capture)
    return result
  } })
  const transfer = query.data?.type === 'ok-single' ? query.data.data : null
  return <section aria-label={T.detail}><h2>{T.detail}</h2>
    {query.isFetching ? <StateBlock subject={T.detail} state={{ kind: 'initial-loading' }} /> : transfer === null
      ? <StateBlock subject={T.detail} state={classifyOutcome(query.data ?? { type: 'malformed' })} onRetry={() => void query.refetch()} /> : <>
        <p>{T.sourceVersion}: {transfer.version} · {transfer.status}</p>
        <table><caption>{T.detail}</caption><thead><tr><th scope="col">{T.labels}</th><th scope="col">{T.quantity}</th><th scope="col">{T.accepted}</th><th scope="col">{T.remaining}</th><th scope="col">{T.unit}</th></tr></thead>
          <tbody>{transfer.lines.map(line => <tr key={line.lineId}><td>{line.labelId}</td><td>{line.plannedQuantity}</td>
            <td>{line.acceptedQuantity}</td><td>{line.remainingTransitQuantity ?? '—'}</td><td><details><summary>{T.unit}</summary>{line.unitId} · {line.unitProfileId} · {line.unitProfileVersion}</details>
              {line.buckets ? <ul aria-label={T.buckets}>{line.buckets.map(bucket => <li key={bucket.sequence}>
                {bucket.sequence} · {bucket.block} · {bucket.dispatchedQuantity} / {bucket.acceptedQuantity} / {bucket.remainingTransitQuantity}
              </li>)}</ul> : null}</td></tr>)}</tbody>
        </table>
        {transfer.dispatchedAtUtc !== null && transfer.status !== 'DispatchCancelled' ? <BaseUnitTransferReceiptPanel key={`${namespace}:receipt:${transfer.transferId}`} transfer={transfer} namespace={namespace} onChanged={() => void query.refetch()} /> : null}
        <BaseUnitTransferReversePanel key={`${namespace}:reverse:${transfer.transferId}`} transfer={transfer} namespace={namespace} onPlanned={onPlanned} />
        <BaseUnitTransferDispatchPanel key={`${namespace}:${transfer.transferId}`} transfer={transfer} namespace={namespace} onChanged={() => void query.refetch()} />
      </>}
  </section>
}
