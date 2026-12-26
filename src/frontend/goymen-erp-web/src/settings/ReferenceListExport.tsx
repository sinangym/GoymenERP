import { ExportButton } from '../ui/ExportButton'
import { REFERENCE_LIST, REFERENCE_LISTS_PATH, type ReferenceListId } from './referenceListContract'

/** AG-039: one company reference list as a file; these lists have no filter. */
export function ReferenceListExport({ companyId, list }: { readonly companyId: string; readonly list: ReferenceListId }) {
  return <ExportButton companyId={companyId} path={`${REFERENCE_LISTS_PATH}/${REFERENCE_LIST[list].slug}/export`} filters={new URLSearchParams()} />
}
