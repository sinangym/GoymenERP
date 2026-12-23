import { useQuery } from '@tanstack/react-query'
import { fetchServiceOrders } from '../purchasing/serviceOrderApi'
import { SERVICE_ORDER_CAPABILITY, type ServiceOrder } from '../purchasing/serviceOrderContract'
import { StateBlock } from '../shell/StateBlock'
import { hasCapability, type ShellState } from '../shell/shellState'
import { classifyOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Field } from '../ui/Field'
import { STORAGE_DESTINATION } from './transferDispatchApi'
import { TRANSFER_DISPATCH_TEXT as T } from './transferDispatchText'

const usable = (order: ServiceOrder, partyId: string) => order.kind === 'OwnMaterialSubcontract' && order.status === 'Approved' && order.isOpen
  && order.supplierPartyId.toLowerCase() === partyId.toLowerCase()

export function SubcontractOrderField({ shell, companyId, partyId, inKilograms, value, onChange }: {
  readonly shell: ShellState; readonly companyId: string; readonly partyId: string; readonly inKilograms: boolean; readonly value: string; readonly onChange: (value: string) => void
}) {
  const boundary = useAuthBoundary(); const canList = hasCapability(shell, SERVICE_ORDER_CAPABILITY.list)
  const query = useQuery({ queryKey: ['transfer-subcontract-orders', companyId, partyId, shell.sessionEpoch, shell.routeEntryGeneration], enabled: canList, retry: false,
    queryFn: async ({ signal }) => {
      const security = boundary.capture(); const result = await fetchServiceOrders(companyId, signal)
      if (result.type === 'http') boundary.report(result.status, security)
      return result
    } })
  const choice = (orders: readonly ServiceOrder[]) => <Field label={T.subcontractOrder}>{(control) => <select {...control} value={value} onChange={(event) => onChange(event.currentTarget.value)}>
    <option value="">{T.subcontractChoose}</option>
    {orders.map((order) => <option key={order.orderId} value={order.orderId}>{order.documentNumber} · {order.businessDate}</option>)}
    <option value={STORAGE_DESTINATION}>{T.subcontractStorage}</option>
  </select>}</Field>
  if (!canList) return <><p role="alert">{T.subcontractNoRead}</p>{choice([])}</>
  if (query.isFetching) return <StateBlock subject={T.subcontractSubject} state={{ kind: 'initial-loading' }} />
  if (query.data?.type !== 'ok-single') return <StateBlock subject={T.subcontractSubject} state={classifyOutcome(query.data ?? { type: 'malformed' })}
    onRetry={() => void query.refetch()} />
  const orders = query.data.data.filter((order) => usable(order, partyId))
  const chosen = orders.find((order) => order.orderId === value)
  return <>{orders.length === 0 ? <p role="alert">{T.subcontractNone}</p> : null}{choice(orders)}
    {chosen !== undefined && !inKilograms ? <p role="alert">{T.subcontractNotCompared}</p> : null}
  </>
}
