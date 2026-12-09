/** Menü dilimi 6c: the toolbar's "+ Yeni" menu button (see `newMenu.ts` for what it may offer). */
import { useEffect, useId, useRef, useState, type KeyboardEvent } from 'react'
import { Link } from 'react-router'
import { useShellState } from './shellContext'
import { NAV_TEXT } from './navigation'
import { newMenuItems } from './newMenu'
import styles from './AppShell.module.css'

export function NewMenu() {
  const shell = useShellState()
  const items = newMenuItems(shell)
  const [open, setOpen] = useState(false)
  const menuId = useId()
  const buttonRef = useRef<HTMLButtonElement>(null)
  const menuRef = useRef<HTMLUListElement>(null)

  // An open menu whose items all went away (the snapshot changed) closes, so it never reopens by itself later.
  // Adjusted during render (React's documented pattern for state derived from props), not in an effect.
  const empty = items.length === 0
  if (empty && open) setOpen(false)

  useEffect(() => {
    if (!open) return
    menuRef.current?.querySelector<HTMLElement>('[role="menuitem"]')?.focus()
    const onPointer = (event: PointerEvent) => {
      const target = event.target as Node
      if (!menuRef.current?.contains(target) && !buttonRef.current?.contains(target)) setOpen(false)
    }
    document.addEventListener('pointerdown', onPointer)
    return () => document.removeEventListener('pointerdown', onPointer)
  }, [open])

  if (empty) return null

  const close = (refocus: boolean) => {
    setOpen(false)
    if (refocus) buttonRef.current?.focus()
  }
  const onMenuKey = (event: KeyboardEvent<HTMLUListElement>) => {
    const entries = [...(menuRef.current?.querySelectorAll<HTMLElement>('[role="menuitem"]') ?? [])]
    const at = entries.indexOf(document.activeElement as HTMLElement)
    if (event.key === 'Escape') {
      event.preventDefault()
      close(true)
    } else if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault()
      const step = event.key === 'ArrowDown' ? 1 : -1
      entries[(at + step + entries.length) % entries.length]?.focus()
    } else if (event.key === 'Home' || event.key === 'End') {
      event.preventDefault()
      entries[event.key === 'Home' ? 0 : entries.length - 1]?.focus()
    } else if (event.key === 'Tab') {
      // The items are not tab stops, and the item that holds focus unmounts when the menu closes: Tab (either way)
      // closes the menu and hands focus back to the button, so it is never dropped on the page body. The next Tab
      // moves on from the button.
      event.preventDefault()
      close(true)
    }
  }

  return (
    <div className={styles.newMenu}>
      <button
        type="button"
        ref={buttonRef}
        className={styles.newMenuButton}
        aria-haspopup="menu"
        aria-expanded={open}
        aria-controls={open ? menuId : undefined}
        onClick={() => setOpen((current) => !current)}
        onKeyDown={(event) => {
          if (event.key === 'ArrowDown' && !open) {
            event.preventDefault()
            setOpen(true)
          }
        }}
        data-testid="shell-new-menu"
      >
        {NAV_TEXT.newMenuButton}
      </button>
      {open ? (
        <ul id={menuId} ref={menuRef} role="menu" aria-label={NAV_TEXT.newMenuLabel} className={styles.newMenuList} onKeyDown={onMenuKey}>
          {items.map((item) => (
            <li key={item.capability} role="none">
              <Link role="menuitem" tabIndex={-1} to={item.path} className={styles.newMenuItem} onClick={() => close(false)}>
                {item.label}
              </Link>
            </li>
          ))}
        </ul>
      ) : null}
    </div>
  )
}
