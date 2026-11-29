import { createContext, useContext } from 'react'
import { isBoundUuid } from '../finance/contract'
import { isWorkDecisionKind, type WorkDecisionKind } from '../work/workDecisionApi'
import type { AiOpenRecordScreen } from './aiOpenRecordContext'

export interface AiWorkRecordProof {
  readonly companyId: string
  readonly kind: WorkDecisionKind
  readonly itemId: string
  readonly sourceVersion: string
}
interface WorkContext {
  readonly isWorkRoute: boolean
  readonly screen: AiOpenRecordScreen | null
  readonly register: (proof: AiWorkRecordProof) => () => void
}
export const AiWorkRecordContext = createContext<WorkContext | null>(null)

/** Route recognition is only a closed reference match, never owner proof or authorization. */
export function workRecordRoute(pathname: string): { kind: WorkDecisionKind; itemId: string } | null {
  const match = /^\/onaylarim\/([^/]+)\/([^/]+)$/.exec(pathname)
  return match && isWorkDecisionKind(match[1]!) && isBoundUuid(match[2]!)
    ? { kind: match[1]!, itemId: match[2]! } : null
}

export function useAiWorkRecordContext() { return useContext(AiWorkRecordContext) }
