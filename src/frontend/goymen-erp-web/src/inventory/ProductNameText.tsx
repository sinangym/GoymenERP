import { useQuery } from '@tanstack/react-query'
import { fetchProductCard } from '../product/api'
import { PRODUCT_CAPABILITY } from '../product/capabilities'
import { useShellState } from '../shell/shellContext'
import { hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { TRANSFER_DISPATCH_TEXT as T } from './transferDispatchText'

/** A product by its code and name. Without them the user is told so; the internal id is never shown. */
export function ProductNameText({ companyId, productId }: { readonly companyId: string; readonly productId: string }) {
  const shell = useShellState(); const boundary = useAuthBoundary(); const canRead = hasCapability(shell, PRODUCT_CAPABILITY.productsDetail)
  const query = useQuery({ queryKey: ['inventory-product-name', companyId, productId, shell.sessionEpoch, shell.routeEntryGeneration], enabled: canRead, retry: false,
    queryFn: async ({ signal }) => {
      const security = boundary.capture(); const result = await fetchProductCard(productId, { companyId }, signal)
      if (result.type === 'http') boundary.report(result.status, security)
      return result
    } })
  if (!canRead) return <>{T.productNoRead}</>
  if (query.isPending) return <>{T.productLoading}</>
  return query.data?.type === 'ok-single' ? <>{query.data.data.product.code} · {query.data.data.product.name}</> : <>{T.productUnread}</>
}
