/**
 * A-PG4: the top bar's user menu — the signed-in user's name as a disclosure button; its panel holds the
 * "Görünüm: Cam efekti" switch (on by default since #1189 7699096055 md.4; the user can turn it off). A disclosure, not role="menu": the panel holds a switch, not commands.
 * Escape or a click outside closes it; Escape hands focus back to the button.
 */
import { useEffect, useId, useRef, useState } from 'react'
import { readGlassPreference, writeGlassPreference, type GlassPreference } from './glassPreference'
import { USER_MENU_TEXT as T } from './userMenuText'
import styles from './AppShell.module.css'

export function UserMenu({ displayName }: { readonly displayName: string | null }) {
  const [open, setOpen] = useState(false)
  const [glass, setGlass] = useState<GlassPreference>(readGlassPreference)
  const panelId = useId()
  const hintId = useId()
  const rootRef = useRef<HTMLDivElement>(null)
  const buttonRef = useRef<HTMLButtonElement>(null)

  useEffect(() => {
    if (!open) return
    const onPointer = (event: PointerEvent) => {
      if (!rootRef.current?.contains(event.target as Node)) setOpen(false)
    }
    document.addEventListener('pointerdown', onPointer)
    return () => document.removeEventListener('pointerdown', onPointer)
  }, [open])

  const name = displayName ?? '…'
  const toggleGlass = () => {
    const next: GlassPreference = glass === 'soft' ? 'off' : 'soft'
    writeGlassPreference(next)
    setGlass(next)
  }

  return (
    <div
      ref={rootRef}
      className={styles.userMenu}
      onKeyDown={(event) => {
        if (event.key === 'Escape' && open) {
          event.preventDefault()
          setOpen(false)
          buttonRef.current?.focus()
        }
      }}
    >
      <button
        type="button"
        ref={buttonRef}
        className={styles.userMenuButton}
        aria-label={displayName === null ? T.buttonPending : T.button(displayName)}
        aria-expanded={open}
        aria-controls={open ? panelId : undefined}
        onClick={() => setOpen((current) => !current)}
        data-testid="shell-user-menu"
      >
        <span className={styles.userMenuName}>{name}</span>
        <span className={styles.userMenuShort} aria-hidden="true">{T.buttonShort}</span>
      </button>
      {open ? (
        <div id={panelId} role="group" aria-label={T.panelLabel} className={styles.userMenuPanel}>
          <button
            type="button"
            role="switch"
            aria-checked={glass === 'soft'}
            aria-describedby={hintId}
            className={styles.glassSwitch}
            onClick={toggleGlass}
            data-testid="shell-glass-switch"
          >
            <span>{T.glassSwitch}</span>
            <span className={styles.glassSwitchState} aria-hidden="true">{glass === 'soft' ? T.glassOn : T.glassOff}</span>
          </button>
          <p id={hintId} className={styles.userMenuHint}>{T.glassHint}</p>
        </div>
      ) : null}
    </div>
  )
}
