// A-PG4: the user menu and its "Görünüm: Cam efekti" switch (off by default; visible to everyone).
import { afterEach, describe, expect, it } from 'vitest'
import { cleanup, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { UserMenu } from './UserMenu'
import { USER_MENU_TEXT as T } from './userMenuText'
import { GLASS_PREFERENCE_KEY } from './glassPreference'

afterEach(() => {
  cleanup()
  window.localStorage.clear()
  document.documentElement.removeAttribute('data-goy-glass')
})

const glassAttribute = () => document.documentElement.getAttribute('data-goy-glass')

describe('A-PG4 user menu', () => {
  it('shows the user name as a closed disclosure button; the switch is off by default', async () => {
    render(<UserMenu displayName="SENTETIK Kullanıcı" />)
    const button = screen.getByRole('button', { name: T.button('SENTETIK Kullanıcı') })
    // The name shows on wide screens; the short label replaces it on the phone bar (CSS), and both live in the name.
    expect(button.textContent).toBe(`SENTETIK Kullanıcı${T.buttonShort}`)
    expect(T.button('SENTETIK Kullanıcı').toLocaleLowerCase('tr-TR')).toContain(T.buttonShort.toLocaleLowerCase('tr-TR'))
    expect(button.getAttribute('aria-expanded')).toBe('false')
    expect(screen.queryByRole('switch')).toBeNull()
    await userEvent.click(button)
    expect(button.getAttribute('aria-expanded')).toBe('true')
    const panel = screen.getByRole('group', { name: T.panelLabel })
    expect(button.getAttribute('aria-controls')).toBe(panel.id)
    const glass = screen.getByRole('switch', { name: T.glassSwitch })
    expect(glass.getAttribute('aria-checked')).toBe('false')
    expect(glass.getAttribute('aria-describedby')).toBe(screen.getByText(T.glassHint).id)
    expect(glassAttribute()).toBeNull()
  })

  it('turns glass on and off: the html attribute and the saved choice follow', async () => {
    render(<UserMenu displayName="SENTETIK Kullanıcı" />)
    await userEvent.click(screen.getByTestId('shell-user-menu'))
    const glass = screen.getByRole('switch', { name: T.glassSwitch })
    await userEvent.click(glass)
    expect(glass.getAttribute('aria-checked')).toBe('true')
    expect(glassAttribute()).toBe('soft')
    expect(window.localStorage.getItem(GLASS_PREFERENCE_KEY)).toBe('soft')
    expect(glass.textContent).toContain(T.glassOn)
    await userEvent.keyboard(' ')
    expect(glass.getAttribute('aria-checked')).toBe('false')
    expect(glassAttribute()).toBeNull()
    expect(window.localStorage.getItem(GLASS_PREFERENCE_KEY)).toBe('off')
    expect(glass.textContent).toContain(T.glassOff)
  })

  it('starts from the saved choice', async () => {
    window.localStorage.setItem(GLASS_PREFERENCE_KEY, 'soft')
    render(<UserMenu displayName="SENTETIK Kullanıcı" />)
    await userEvent.click(screen.getByTestId('shell-user-menu'))
    expect(screen.getByRole('switch', { name: T.glassSwitch }).getAttribute('aria-checked')).toBe('true')
  })

  it('closes with Escape (focus back on the button) and with a click outside', async () => {
    render(<><UserMenu displayName="SENTETIK Kullanıcı" /><p>dışarısı</p></>)
    const button = screen.getByTestId('shell-user-menu')
    await userEvent.click(button)
    screen.getByRole('switch').focus()
    await userEvent.keyboard('{Escape}')
    expect(screen.queryByRole('group')).toBeNull()
    expect(document.activeElement).toBe(button)
    await userEvent.click(button)
    await userEvent.click(screen.getByText('dışarısı'))
    expect(screen.queryByRole('group')).toBeNull()
  })

  it('keeps a real accessible name until the identity answers (#1304 review)', () => {
    render(<UserMenu displayName={null} />)
    expect(screen.getByRole('button', { name: T.buttonPending })).toBe(screen.getByTestId('shell-user-menu'))
  })
})
