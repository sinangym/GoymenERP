/**
 * P2-c (YOL-D51): the Cari opening batch routes. The preparer's upload and the stored batch are under
 * `cari.opening-batches.prepare` (`counterparty.parties.create` + `counterparty.parties.read`); the approver's queue is under
 * its own `cari.opening-batches.approve` (`counterparty.opening-batches.approve`, registered and held by nobody until a
 * human grants it). The capability is UI visibility; the API re-checks each permission per request.
 */
export const CARI_OPENING_PREPARE_CAPABILITY = 'cari.opening-batches.prepare' as const
export const CARI_OPENING_APPROVE_CAPABILITY = 'cari.opening-batches.approve' as const

export const CARI_OPENING_ROUTE = {
  home: '/cari/acilis',
  batchStatus: '/cari/acilis/partiler/:batchId',
  approvals: '/cari/acilis/toplu-onaylar',
} as const

export function cariOpeningBatchStatusPath(batchId: string): string {
  return `/cari/acilis/partiler/${encodeURIComponent(batchId)}`
}
