import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { SupportDetail } from './SupportDetail'

describe('SupportDetail', () => {
  it('keeps the code folded under "Destek ayrıntısı" until it is opened', async () => {
    render(<SupportDetail detail={503} />)
    const details = screen.getByTestId('support-detail') as HTMLDetailsElement
    expect(details.open).toBe(false)
    await userEvent.click(screen.getByText('Destek ayrıntısı'))
    expect(details.open).toBe(true)
    expect(details.querySelector('code')?.textContent).toBe('503')
  })

  it.each([null, undefined, ''])('draws nothing without a detail (%s)', (detail) => {
    const { container } = render(<SupportDetail detail={detail} />)
    expect(container.innerHTML).toBe('')
  })
})
