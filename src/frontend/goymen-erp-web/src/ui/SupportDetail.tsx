/**
 * Personel kullanımı (Paket 1 e): a user message says what happened and what to do, in words; the HTTP status or the server's
 * code stays out of that sentence and is kept here, folded, for a support call. Nothing is drawn without a detail.
 */
import { SUPPORT_DETAIL_TEXT as T } from './supportDetailText'

export function SupportDetail({ detail }: { readonly detail: string | number | null | undefined }) {
  if (detail === null || detail === undefined || detail === '') return null
  return <details data-testid="support-detail">
    <summary>{T.summary}</summary>
    <code>{String(detail)}</code>
  </details>
}
