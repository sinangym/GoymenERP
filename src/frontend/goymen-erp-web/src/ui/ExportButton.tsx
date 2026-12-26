import { useEffect, useRef, useState } from 'react'
import { contextKey, contextKeyString } from '../shell/shellState'
import { useShellState } from '../shell/shellContext'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from './Button'
import { exportList, LIST_EXPORT_TEXT as T } from './listExport'

interface ExportButtonProps {
  readonly companyId: string
  /** The list's export route below the API base, e.g. `/counterparties/export`. */
  readonly path: string
  /** The filters the list on the screen is showing (not the ones still being typed). */
  readonly filters: URLSearchParams
  /** Request headers the list's own reads carry besides the company, if any. */
  readonly headers?: Readonly<Record<string, string>>
  /** The list's own words for the server's "too large" refusal (its own row limit and how to narrow it), if it has them. */
  readonly tooLargeMessage?: string
}

/**
 * AG-039: the same "Excel'e aktar" button for every list. The server decides everything: who may export, which columns (no price
 * without the price permission), how many rows. A change of person, company or list drops the download in flight.
 */
export function ExportButton(props: ExportButtonProps) {
  const context = contextKey(useShellState())
  return <ExportControl key={`${context === null ? 'no-context' : contextKeyString(context)}:${props.companyId}:${props.path}`} {...props} />
}

function ExportControl({ companyId, path, filters, headers, tooLargeMessage }: ExportButtonProps) {
  const boundary = useAuthBoundary()
  const flight = useRef<AbortController | null>(null)
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState<string | null>(null)
  useEffect(() => () => flight.current?.abort(), [])

  async function download() {
    if (flight.current !== null) return
    const controller = new AbortController()
    const snapshot = boundary.capture()
    flight.current = controller
    setBusy(true)
    setMessage(null)
    const outcome = await exportList(companyId, path, filters, controller.signal, headers)
    if (controller.signal.aborted) return
    flight.current = null
    setBusy(false)
    setMessage(outcome.message === T.tooLarge && tooLargeMessage !== undefined ? tooLargeMessage : outcome.message)
    if (outcome.status !== null) boundary.report(outcome.status, snapshot)
  }

  return (
    <span>
      <Button type="button" disabled={busy} onClick={() => void download()}>{busy ? T.busy : T.action}</Button>
      <span role="status">{message === null ? '' : ` ${message}`}</span>
    </span>
  )
}
