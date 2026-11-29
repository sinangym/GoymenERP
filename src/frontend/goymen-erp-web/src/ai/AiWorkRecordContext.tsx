import { useCallback, useLayoutEffect, useState, type ReactNode } from 'react'
import { useLocation } from 'react-router'
import { useShellState } from '../shell/shellContext'
import { capabilityFailClosed, hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { workDecisionCapability } from '../work/workDecisionCapability'
import type { AiOpenRecordScreen } from './aiOpenRecordContext'
import { AiWorkRecordContext, useAiWorkRecordContext, workRecordRoute, type AiWorkRecordProof } from './aiWorkRecordContextState'

interface Publication { readonly scopeKey: string; readonly token: symbol; readonly proof: AiWorkRecordProof }

export function AiWorkRecordProvider({ children }: { readonly children: ReactNode }) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const { pathname } = useLocation()
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  const scope = JSON.stringify([boundary.capture(), pathname, shell.routeEntryGeneration, shell.verifiedEntryGeneration])
  const route = workRecordRoute(pathname)
  const allowed = route !== null && !capabilityFailClosed(shell) && shell.routeEntryKey === pathname
    && shell.routeEntryGeneration === shell.verifiedEntryGeneration && hasCapability(shell, workDecisionCapability(route.kind))
  return <AiWorkRecordScope scopeKey={scope} pathname={pathname} companyId={companyId} allowed={allowed}>{children}</AiWorkRecordScope>
}

/** A stamped publication is invisible in a different security scope, without remounting the native route gate. */
export function AiWorkRecordScope({ pathname, companyId, allowed, children, scopeKey = pathname }: {
  readonly scopeKey?: string; readonly pathname: string; readonly companyId: string | null; readonly allowed: boolean; readonly children: ReactNode
}) {
  const [publication, setPublication] = useState<Publication | null>(null)
  const register = useCallback((proof: AiWorkRecordProof) => {
    const token = Symbol('native-work-preview')
    setPublication({ scopeKey, token, proof })
    return () => setPublication(current => current?.token === token ? null : current)
  }, [scopeKey])
  const route = workRecordRoute(pathname)
  const proof = publication?.scopeKey === scopeKey ? publication.proof : undefined
  const valid = allowed && companyId !== null && route !== null && proof !== undefined
    && proof.companyId.toLowerCase() === companyId.toLowerCase() && proof.kind === route.kind
    && proof.itemId.toLowerCase() === route.itemId.toLowerCase()
    && /^[A-Za-z0-9_/:.\-]{1,256}$/.test(proof.sourceVersion)
  const screen: AiOpenRecordScreen | null = valid ? {
    context: { targetKind: 'work.approval', targetId: proof.itemId,
      workApproval: { kind: proof.kind, expectedOwnerVersion: proof.sourceVersion } },
    detailCapability: workDecisionCapability(proof.kind), toolId: 'work.approval-evidence.v1', toolVersion: '1',
  } : null
  return <AiWorkRecordContext.Provider value={{ isWorkRoute: route !== null, screen, register }}>{children}</AiWorkRecordContext.Provider>
}

/** Mounted only with the native current preview; no owner read, URL version or command of its own. */
export function AiWorkRecordPublication({ companyId, kind, itemId, sourceVersion }: AiWorkRecordProof) {
  const register = useAiWorkRecordContext()?.register
  useLayoutEffect(() => register?.({ companyId, kind, itemId, sourceVersion }), [register, companyId, kind, itemId, sourceVersion])
  return null
}
