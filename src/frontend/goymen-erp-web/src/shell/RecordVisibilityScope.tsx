import type { ReactNode } from 'react'
import { useQuery } from '@tanstack/react-query'
import { fetchRecordVisibility, type RecordVisibilityModule } from './recordVisibilityApi'
import { RECORD_VISIBILITY_TEXT as T, type RecordSubject } from './recordVisibilityText'
import { useShellState } from './shellContext'
import { contextKey, contextKeyString } from './shellState'
import styles from './RecordVisibilityScope.module.css'

/**
 * AG-006: says above a list that it holds only the reader's own records. It never says whether a hidden record exists or how many, and it
 * reads the same over an empty list. The list behind it is narrowed by the server; this is a sentence, not a control.
 */
export function RecordVisibilityScope({ module, subject, children }: { readonly module: RecordVisibilityModule; readonly subject: RecordSubject
  readonly children: ReactNode }) {
  const shell = useShellState()
  const context = contextKey(shell)
  const namespace = context === null ? null : contextKeyString(context)
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  // Measured again on every route entry, like the capability gate, so a grant that changed is not described from a cache.
  const scope = useQuery({ queryKey: [namespace, shell.routeEntryGeneration, 'record-visibility'], enabled: namespace !== null && companyId !== null,
    retry: false, gcTime: 0, queryFn: ({ signal }) => fetchRecordVisibility(companyId!, signal) })
  const text = scope.isPending ? null : scope.isError || scope.data === null ? T.unknown : scope.data.includes(module) ? T.narrowed(subject) : null
  return <>{text === null ? null : <p role="note" className={styles.note}>{text}</p>}{children}</>
}
