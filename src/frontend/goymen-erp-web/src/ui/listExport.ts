/**
 * AG-039 list export transport, one for every list. It is a POST because the server writes an export record and an audit
 * event before the file leaves. The browser sends the list's own filters and saves the bytes under the server's name; it
 * never builds a row, a column or a file itself.
 */
import { API_BASE } from '../settings/discountLimitApi'
import { attachmentFileName, saveOrderPdf } from '../sales/orderPdf'

const DEV_USER = (import.meta.env.VITE_DEV_USER as string | undefined) ?? 'company-a-user'
const DEV_IDENTITY_ENABLED = import.meta.env.DEV || import.meta.env.VITE_BOOTSTRAP_IDENTITY_ENABLED === 'true'
const SPREADSHEET = 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet'

export const LIST_EXPORT_TEXT = {
  action: 'Excel’e aktar',
  busy: 'Dosya hazırlanıyor…',
  saved: (fileName: string) => `Dosya indirildi: ${fileName}`,
  forbidden: 'Bu listeyi dışa aktarma yetkiniz yok.',
  signedOut: 'Oturumunuz kapandı. Yeniden giriş yapın.',
  tooLarge: 'Liste 10.000 satırdan uzun. Süzgeçleri daraltıp yeniden deneyin.',
  failed: 'Dosya alınamadı. Yeniden deneyin.',
} as const

export interface ListExportOutcome {
  /** The server's answer for the security boundary; null when no answer arrived. */
  readonly status: number | null
  readonly message: string
}

/** `path` is below the API base; `filters` is what the list on the screen is showing. */
export async function exportList(
  companyId: string,
  path: string,
  filters: URLSearchParams,
  signal: AbortSignal,
  headers: Readonly<Record<string, string>> = {},
): Promise<ListExportOutcome> {
  const query = new URLSearchParams(filters)
  query.set('format', 'xlsx')
  try {
    const response = await fetch(`${API_BASE}${path}?${query.toString()}`, {
      method: 'POST',
      headers: { ...(DEV_IDENTITY_ENABLED ? { 'X-Development-User': DEV_USER } : {}), 'X-Company-Id': companyId, ...headers },
      signal,
    })
    if (response.status !== 200) return { status: response.status, message: await refusal(response) }
    const type = (response.headers.get('Content-Type') ?? '').split(';')[0].trim().toLowerCase()
    const fileName = attachmentFileName(response.headers.get('Content-Disposition'))
    const blob = await response.blob()
    if (signal.aborted || type !== SPREADSHEET || fileName === null || blob.size === 0) return { status: 200, message: LIST_EXPORT_TEXT.failed }
    saveOrderPdf(blob, fileName)
    return { status: 200, message: LIST_EXPORT_TEXT.saved(fileName) }
  } catch {
    return { status: null, message: LIST_EXPORT_TEXT.failed }
  }
}

async function refusal(response: Response): Promise<string> {
  if (response.status === 401) return LIST_EXPORT_TEXT.signedOut
  if (response.status === 403) return LIST_EXPORT_TEXT.forbidden
  if (response.status !== 422) return LIST_EXPORT_TEXT.failed
  const raw: unknown = await response.json().catch(() => null)
  return typeof raw === 'object' && raw !== null && 'code' in raw && raw.code === 'list_export_too_large'
    ? LIST_EXPORT_TEXT.tooLarge
    : LIST_EXPORT_TEXT.failed
}
