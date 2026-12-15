import { describe, expect, it } from 'vitest'
import { DIGITAL_TEAM_PAGE_SIZE, pageOfDesks } from './digitalTeamPaging'

const items = (count: number) => Array.from({ length: count }, (_, index) => index + 1)

describe('AI-D82 office view paging', () => {
  it('uses a fixed page size', () => {
    expect(DIGITAL_TEAM_PAGE_SIZE).toBe(6)
  })

  it('an empty or short list is one page', () => {
    expect(pageOfDesks([], 1)).toEqual({ items: [], page: 1, pageCount: 1 })
    expect(pageOfDesks(items(DIGITAL_TEAM_PAGE_SIZE), 1)).toEqual({ items: items(DIGITAL_TEAM_PAGE_SIZE), page: 1, pageCount: 1 })
  })

  it('slices the requested page', () => {
    expect(pageOfDesks(items(14), 3)).toEqual({ items: [13, 14], page: 3, pageCount: 3 })
    expect(pageOfDesks(items(14), 2).items).toEqual([7, 8, 9, 10, 11, 12])
  })

  it('falls back to page 1 when the list shrank under the current page', () => {
    expect(pageOfDesks(items(4), 3)).toEqual({ items: items(4), page: 1, pageCount: 1 })
    expect(pageOfDesks(items(14), 0).page).toBe(1)
  })
})
