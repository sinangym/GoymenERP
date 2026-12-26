/**
 * The server reads behind an output form of the order screen: the chosen parent roll's label (with the owner and custodian of
 * this order's own issue of it), the owners of the order's other rolls, and the products and locations the server offers. The
 * single output form and the list of outputs read them the same way.
 */
import { useQueries, useQuery } from '@tanstack/react-query'
import { fetchInventoryLabelDetail } from '../inventory/labelDetailApi'
import type { InventoryLabelDetailWithMovementTimeline } from '../inventory/labelDetailContract'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { fetchManufacturingOutputLocations, fetchManufacturingOutputProducts } from './api'
import type { ProductionOrderView } from './contract'
import { issuedOutputOwnership } from './issuedOwnership'
import { orderRollOwners, rollOwnerOf } from './rollOwner'

export function useParentRollLabel({ companyId, order, parentRollId, readLabel, readOwners }: {
  readonly companyId: string
  readonly order: ProductionOrderView
  /** Empty while no roll is chosen; nothing is read then. */
  readonly parentRollId: string
  readonly readLabel: boolean
  /** Read the owners of every roll too; only an order with several rolls asks for them. */
  readonly readOwners: boolean
}) {
  const boundary = useAuthBoundary()
  const labelRead = (rollId: string, enabled: boolean) => ({
    queryKey: ['manufacturing-parent-label', companyId, rollId],
    enabled,
    queryFn: async ({ signal }: { readonly signal: AbortSignal }) => {
      const security = boundary.capture()
      const outcome = await fetchInventoryLabelDetail(companyId, rollId, signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) {
        boundary.report(outcome.status, security)
      }
      return outcome
    },
  })
  const labelQuery = useQuery(labelRead(parentRollId, readLabel && parentRollId.length > 0))
  // Read once a roll is chosen, together with its own label read, so the chosen roll is asked for once.
  const needsOwners = readOwners && order.rolls.length > 1 && parentRollId.length > 0
  const ownerReads = useQueries({ queries: order.rolls.map((roll) => labelRead(roll.parentRollId, needsOwners)) })
  const owners = needsOwners
    ? ownerReads.map((read) => read.data === undefined ? undefined
      : read.data.type === 'ok-single' ? rollOwnerOf(read.data.data, order.orderId) : null)
    : []
  const labelState = !readLabel || parentRollId.length === 0
    ? null
    : (labelQuery.isPending
        ? { kind: 'initial-loading' }
        : classifyOutcome(labelQuery.data ?? { type: 'malformed' })) as RemoteViewState<InventoryLabelDetailWithMovementTimeline>
  return {
    labelQuery,
    labelState,
    issuedOwnership: labelState?.kind === 'ready' ? issuedOutputOwnership(labelState.data, order.orderId) : null,
    rollOwners: orderRollOwners(owners).kind,
    selectedOwner: owners[order.rolls.findIndex((roll) => roll.parentRollId === parentRollId)] ?? null,
  }
}

export function useOutputReferences({
  namespace, routeEntryGeneration, companyId, effectiveOn, productSearch, locationSearch, enabled,
}: {
  readonly namespace: string
  readonly routeEntryGeneration: number
  readonly companyId: string
  /** The output's day; the products are not asked for before it is known. */
  readonly effectiveOn: string | null
  readonly productSearch: string
  readonly locationSearch: string
  readonly enabled: boolean
}) {
  const boundary = useAuthBoundary()
  const productQuery = useQuery({
    queryKey: [namespace, routeEntryGeneration, 'manufacturing-output-products', effectiveOn, productSearch],
    enabled: enabled && effectiveOn !== null,
    queryFn: async ({ signal }) => {
      const security = boundary.capture()
      const outcome = await fetchManufacturingOutputProducts(companyId, effectiveOn ?? '', productSearch, signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) {
        boundary.report(outcome.status, security)
      }
      return outcome
    },
  })
  const locationQuery = useQuery({
    queryKey: [namespace, routeEntryGeneration, 'manufacturing-output-locations', locationSearch],
    enabled,
    queryFn: async ({ signal }) => {
      const security = boundary.capture()
      const outcome = await fetchManufacturingOutputLocations(companyId, locationSearch, signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) {
        boundary.report(outcome.status, security)
      }
      return outcome
    },
  })
  return {
    productQuery,
    locationQuery,
    products: productQuery.data?.type === 'ok-single' ? productQuery.data.data : null,
    locations: locationQuery.data?.type === 'ok-single' ? locationQuery.data.data : null,
  }
}
