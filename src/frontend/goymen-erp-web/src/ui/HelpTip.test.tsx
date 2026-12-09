import { afterEach, describe, expect, it } from 'vitest'
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { Field } from './Field'
import { HelpTip } from './HelpTip'

afterEach(cleanup)

describe('HelpTip', () => {
  it('is closed at first, opens on click, closes on a second click', async () => {
    render(<HelpTip subject="Vade">Uzun açıklama</HelpTip>)
    const button = screen.getByRole('button', { name: 'Yardım: Vade' })
    const bubble = screen.getByText('Uzun açıklama')
    expect(button.getAttribute('aria-expanded')).toBe('false')
    expect(bubble.hidden).toBe(true)
    expect(button.getAttribute('aria-controls')).toBe(bubble.id)
    await userEvent.click(button)
    expect(button.getAttribute('aria-expanded')).toBe('true')
    expect(bubble.hidden).toBe(false)
    await userEvent.click(button)
    expect(bubble.hidden).toBe(true)
  })

  it('Escape closes an open bubble', async () => {
    render(<HelpTip subject="Vade">Uzun açıklama</HelpTip>)
    const button = screen.getByRole('button', { name: 'Yardım: Vade' })
    await userEvent.click(button)
    fireEvent.keyDown(button, { key: 'Escape' })
    expect(screen.getByText('Uzun açıklama').hidden).toBe(true)
  })
})

describe('Field with helpTipSubject', () => {
  it('shows the help in a bubble and keeps the control described by it', () => {
    render(
      <Field id="f" label="Cari ara" help="Kod ya da ada göre" helpTipSubject="Cari ara">
        {(control) => <input {...control} />}
      </Field>,
    )
    const input = screen.getByLabelText('Cari ara')
    const help = screen.getByText('Kod ya da ada göre')
    expect(help.tagName).not.toBe('P')
    expect(help.hidden).toBe(true)
    expect(input.getAttribute('aria-describedby')).toBe(help.id)
    expect(screen.getByRole('button', { name: 'Yardım: Cari ara' })).toBeTruthy()
  })

  it('without it, the help stays a paragraph under the control', () => {
    render(
      <Field id="g" label="Ad" help="Kısa not">
        {(control) => <input {...control} />}
      </Field>,
    )
    expect(screen.getByText('Kısa not').tagName).toBe('P')
    expect(screen.queryByRole('button')).toBeNull()
  })
})
