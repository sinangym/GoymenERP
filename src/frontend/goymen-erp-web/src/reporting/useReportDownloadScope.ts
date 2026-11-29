import { useLayoutEffect, useRef } from 'react'
import { useAuthBoundary } from '../shell/useAuthBoundary'

/** Reuse the native PDF action's cancellation boundary for report file side effects. */
export function useReportDownloadScope() {
  const { capture } = useAuthBoundary()
  const inFlight = useRef<AbortController | null>(null)
  useLayoutEffect(() => () => {
    inFlight.current?.abort()
    inFlight.current = null
  }, [capture])
  return () => {
    inFlight.current?.abort()
    const controller = new AbortController()
    inFlight.current = controller
    return controller
  }
}
