import { cleanup, render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it } from 'vitest'
import { FactInstantText, instant, instantNode, isFactInstant } from './factInstant'
import { salesRiskExceptionHuman } from './salesRiskExceptionDecisionFixture'
import { SALES_RISK_EXCEPTION_WORK_TEXT as T } from './workSalesRiskExceptionText'
import { WorkSalesRiskExceptionFacts } from './WorkSalesRiskExceptionFacts'
import { formatInstant } from './workText'

afterEach(cleanup)

describe('decision fact instants (screen review G7)', () => {
  it('marks an instant explicitly and keeps null as null', () => {
    expect(instant('2026-11-28T09:00:00Z')).toEqual({ instant: '2026-11-28T09:00:00Z' })
    expect(instant(null)).toBeNull()
    expect(isFactInstant(instant('2026-11-28T09:00:00Z'))).toBe(true)
    for (const other of ['2026-11-28T09:00:00Z', 7, true, null, { other: 'x' }]) expect(isFactInstant(other)).toBe(false)
    expect(instantNode(null)).toBeNull()
  })

  it('reads as Onaylarım does and keeps the exact server value in <time dateTime>', () => {
    const raw = '2026-11-28T09:00:00.0000001Z'
    const { container } = render(<FactInstantText value={{ instant: raw }} />)
    const time = container.querySelector('time')
    expect(time?.getAttribute('datetime')).toBe(raw)
    expect(time?.textContent).toBe(formatInstant(raw))
  })

  it('shows a free-text value as written even when it looks like an instant (#1337 review P3)', () => {
    const typed = '2026-11-28T09:00:00Z'
    const human = salesRiskExceptionHuman('aaaaaaaa-0000-4000-8000-000000000001')
    render(<WorkSalesRiskExceptionFacts human={{ ...human, exception: { ...human.exception, reason: typed } }} />)
    const region = screen.getByRole('region', { name: T.title })
    expect(region.textContent).toContain(typed)
    expect([...region.querySelectorAll('time')].map((time) => time.getAttribute('datetime'))).not.toContain(typed)
    // The real instant of the same panel is still marked.
    expect(region.querySelector(`time[datetime="${human.exception.requestedAtUtc}"]`)).not.toBeNull()
  })
})
