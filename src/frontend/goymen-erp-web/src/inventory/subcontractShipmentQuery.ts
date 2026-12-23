import { useQuery } from '@tanstack/react-query'
import type { ShellState } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { fetchSubcontractShipment } from './subcontractShipmentApi'

/** What the user states about the excess; `unavoidable` and `separable` start empty, so nothing is stated by default. */
export interface ExcessStatement { readonly unavoidable: boolean; readonly separable: boolean; readonly reason: string }
export const NO_STATEMENT: ExcessStatement = { unavoidable: false, separable: false, reason: '' }

export function useSubcontractShipment(shell: ShellState, companyId: string, transferId: string, transferVersion: string, orderId: string | null) {
  const boundary = useAuthBoundary()
  return useQuery({ queryKey: ['subcontract-shipment', companyId, transferId, transferVersion, orderId, shell.sessionEpoch, shell.routeEntryGeneration],
    enabled: orderId !== null, retry: false, queryFn: async ({ signal }) => {
      const security = boundary.capture(); const result = await fetchSubcontractShipment(companyId, transferId, orderId!, signal)
      if (result.type === 'http') boundary.report(result.status, security)
      return result
    } })
}
