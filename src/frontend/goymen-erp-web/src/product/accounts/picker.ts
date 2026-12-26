import type { AccountPlanAccount } from '../../accounting/accountPlanContract'
import type { AccountRole } from './contract'

/** One posting mark as Accounting returns it; only an APPROVED mark counts. */
export interface PostingMark { readonly accountId: string; readonly isClosed: boolean; readonly status: string }
export interface AccountCandidate { readonly accountId: string; readonly code: string; readonly name: string; readonly verified: boolean }

const separated = (code: string, prefix: string) => code.length > prefix.length && code.startsWith(prefix) && !/[0-9A-Za-z]/.test(code[prefix.length])

/**
 * C's rule (26 Dec), filtered here and decided again by the server (422): the code is the role or the role plus a separator,
 * no other account sits below it (it takes postings), and no APPROVED mark closes it. An account without an approved mark is
 * offered as "not verified", never as open.
 */
export function accountCandidates(accounts: readonly AccountPlanAccount[], marks: readonly PostingMark[], role: AccountRole): AccountCandidate[] {
  const approved = new Map(marks.filter((mark) => mark.status === 'Approved').map((mark) => [mark.accountId, mark.isClosed]))
  return accounts
    .filter((account) => account.code === role || separated(account.code, role))
    .filter((account) => !accounts.some((other) => separated(other.code, account.code)))
    .filter((account) => approved.get(account.accountId) !== true)
    .map((account) => ({ accountId: account.accountId, code: account.code, name: account.name, verified: approved.get(account.accountId) === false }))
    .sort((left, right) => (left.code < right.code ? -1 : left.code > right.code ? 1 : 0))
}

export function decodeMarks(value: unknown): PostingMark[] | null {
  if (typeof value !== 'object' || value === null || !Array.isArray((value as { marks?: unknown }).marks)) return null
  const marks: PostingMark[] = []
  for (const raw of (value as { marks: unknown[] }).marks) {
    if (typeof raw !== 'object' || raw === null) return null
    const mark = raw as Record<string, unknown>
    if (typeof mark.accountId !== 'string' || typeof mark.isClosed !== 'boolean' || typeof mark.status !== 'string') return null
    marks.push({ accountId: mark.accountId, isClosed: mark.isClosed, status: mark.status })
  }
  return marks
}
