import { afterEach, describe, expect, it } from 'vitest'
import { cleanup, render, screen } from '@testing-library/react'
import { DecimalInputNote } from './DecimalInputNote'

afterEach(cleanup)

describe('the ambiguous thousands-dot note', () => {
  it('names the one rule as soon as any field holds "12.000", and is silent otherwise', () => {
    const { rerender } = render(<DecimalInputNote values={['5', '12.000,5', '']} />)
    expect(screen.queryByTestId('decimal-input-ambiguous')).toBeNull()
    rerender(<DecimalInputNote values={['5', '12.000']} />)
    expect(screen.getByRole('status').textContent).toBe('Binlik nokta kullanmayın: 12000 veya 12000,5 yazın.')
  })
})
