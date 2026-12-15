/**
 * AI-D82 office view (15 Dec 2026 decision): the "Dijital Ekip" desks are shown a fixed number per page. Pure helper so
 * the clamp rule is tested without the shell: a page past the end (the list shrank after a refetch) falls back to page 1.
 */

/** Desks on one page of the office floor plan. */
export const DIGITAL_TEAM_PAGE_SIZE = 6

export interface DeskPage<T> {
  readonly items: readonly T[]
  /** 1-based page actually shown. */
  readonly page: number
  readonly pageCount: number
}

export function pageOfDesks<T>(items: readonly T[], requestedPage: number, pageSize: number = DIGITAL_TEAM_PAGE_SIZE): DeskPage<T> {
  const pageCount = Math.max(1, Math.ceil(items.length / pageSize))
  const page = Number.isInteger(requestedPage) && requestedPage >= 1 && requestedPage <= pageCount ? requestedPage : 1
  const start = (page - 1) * pageSize
  return { items: items.slice(start, start + pageSize), page, pageCount }
}
