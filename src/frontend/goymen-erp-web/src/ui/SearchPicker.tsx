/**
 * Screen review C4 — one control to find and choose a record from a server-searched list (an ARIA 1.2 combobox with
 * a listbox popup), instead of a search box beside a separate select.
 *
 * The picker owns only the interaction. The caller keeps the data and every policy:
 * - `options` is the list the server answered for the current term (one page); nothing is filtered here;
 * - `onSearch(term)` asks the server for another term — sent after a short pause in typing, or at once on Enter;
 * - `onSelect(key)` reports the chosen option; the picker never invents a value or picks one on its own.
 *
 * Keyboard: ArrowDown/ArrowUp open the list and move (wrapping), Enter chooses the highlighted option (or searches
 * now when none is highlighted), Escape closes the list and puts the chosen record's name back. A click or tap on the
 * box opens the list too. Leaving the box with its text deleted clears the choice; leaving it otherwise drops an
 * unsent term. The highlighted option is announced through `aria-activedescendant` and carries `aria-selected`
 * (APG 1.2); the chosen record is marked apart (`data-chosen`). A polite status says how many records are listed.
 */

import { useEffect, useId, useRef, useState, type KeyboardEvent } from 'react'
import type { FieldControlProps } from './Field'
import styles from './SearchPicker.module.css'

export interface SearchPickerOption {
  readonly key: string
  readonly label: string
}

export interface SearchPickerText {
  /** The listbox's accessible name. */
  readonly listLabel: string
  /** Said when the server answered no record for the term. */
  readonly empty: string
  /** Said while the list for the term is being read. */
  readonly loading: string
  /** The polite count, e.g. "3 cari listelendi". */
  readonly count: (count: number) => string
}

/** The pause after the last key before the term goes to the server. */
export const SEARCH_PICKER_DEBOUNCE_MS = 300

export function SearchPicker({
  control,
  options,
  loading = false,
  selectedKey,
  selectedLabel,
  onSelect,
  onSearch,
  text,
  maxLength,
  disabled,
  testId,
}: {
  readonly control: FieldControlProps
  /** The server's answer for the current term; null while it has not answered. */
  readonly options: readonly SearchPickerOption[] | null
  readonly loading?: boolean
  readonly selectedKey: string
  /** The chosen record's name as the server published it; shown in the box while the user is not typing. */
  readonly selectedLabel: string | null
  readonly onSelect: (key: string) => void
  readonly onSearch: (term: string) => void
  readonly text: SearchPickerText
  readonly maxLength?: number
  readonly disabled?: boolean
  readonly testId?: string
}) {
  const baseId = useId()
  const listId = `${baseId}-list`
  const statusId = `${baseId}-status`
  const [open, setOpen] = useState(false)
  const [draft, setDraft] = useState<string | null>(null)
  const [active, setActive] = useState(-1)
  const pending = useRef<ReturnType<typeof setTimeout> | null>(null)
  const list = options ?? []
  const activeIndex = list.length === 0 ? -1 : Math.min(active, list.length - 1)
  const optionId = (index: number) => `${baseId}-option-${index}`

  useEffect(() => () => { if (pending.current !== null) clearTimeout(pending.current) }, [])

  const searchNow = (term: string) => {
    if (pending.current !== null) clearTimeout(pending.current)
    pending.current = null
    onSearch(term.trim())
  }
  const choose = (index: number) => {
    const option = list[index]
    if (option === undefined) return
    onSelect(option.key)
    setDraft(null)
    setOpen(false)
    setActive(-1)
  }
  const cancelPending = () => {
    if (pending.current !== null) clearTimeout(pending.current)
    pending.current = null
  }
  const close = () => {
    cancelPending()
    setOpen(false)
    setDraft(null)
    setActive(-1)
  }

  const onKeyDown = (event: KeyboardEvent<HTMLInputElement>) => {
    switch (event.key) {
      case 'ArrowDown':
        event.preventDefault()
        setOpen(true)
        if (list.length > 0) setActive(open ? (activeIndex + 1) % list.length : Math.max(activeIndex, 0))
        break
      case 'ArrowUp':
        event.preventDefault()
        setOpen(true)
        if (list.length > 0) setActive((activeIndex - 1 + list.length) % list.length)
        break
      case 'Enter':
        event.preventDefault()
        // While the list is read its options are hidden, so none of them can be chosen (#1294 review N4); a newly typed
        // term is still sent at once.
        if (!loading && open && activeIndex >= 0) choose(activeIndex)
        else if (!loading || draft !== null) {
          searchNow(draft ?? '')
          setOpen(true)
        }
        break
      case 'Escape':
        if (open || draft !== null) {
          event.preventDefault()
          // An abandoned term is not sent (close cancels it).
          close()
        }
        break
      default:
        break
    }
  }

  const shown = open && (loading || options !== null)
  const status = loading ? text.loading : options === null ? '' : list.length === 0 ? text.empty : text.count(list.length)

  return (
    <div className={styles.picker}>
      <input
        {...control}
        className={styles.input}
        type="text"
        role="combobox"
        autoComplete="off"
        aria-autocomplete="list"
        aria-expanded={shown}
        aria-controls={listId}
        aria-activedescendant={shown && !loading && activeIndex >= 0 ? optionId(activeIndex) : undefined}
        aria-describedby={[control['aria-describedby'], statusId].filter(Boolean).join(' ')}
        maxLength={maxLength}
        disabled={disabled}
        value={draft ?? selectedLabel ?? ''}
        onChange={(event) => {
          const term = event.target.value
          setDraft(term)
          setOpen(true)
          setActive(-1)
          if (pending.current !== null) clearTimeout(pending.current)
          pending.current = setTimeout(() => {
            pending.current = null
            onSearch(term.trim())
          }, SEARCH_PICKER_DEBOUNCE_MS)
        }}
        onKeyDown={onKeyDown}
        onClick={() => setOpen(true)}
        onBlur={() => {
          // The text deleted on purpose clears the choice; anything else typed and not chosen is dropped.
          if (draft !== null && draft.trim() === '' && selectedKey !== '') onSelect('')
          close()
        }}
        // The chosen option's key, for tests and tools that must not depend on the shown name.
        data-value={selectedKey}
        data-testid={testId}
      />
      <p id={statusId} role="status" className={styles.visuallyHidden}>{shown ? status : ''}</p>
      <ul id={listId} role="listbox" aria-label={text.listLabel} className={styles.list} hidden={!shown}>
        {shown && loading ? <li className={styles.note} aria-hidden="true">{text.loading}</li> : null}
        {shown && !loading && list.length === 0 ? <li className={styles.note} aria-hidden="true">{text.empty}</li> : null}
        {shown && !loading ? list.map((option, index) => (
          <li
            key={option.key}
            id={optionId(index)}
            data-value={option.key}
            role="option"
            aria-selected={index === activeIndex}
            data-chosen={option.key === selectedKey ? 'true' : undefined}
            className={[styles.option, index === activeIndex ? styles.active : ''].filter(Boolean).join(' ')}
            // Keeps the focus in the box, so the blur does not close the list before the choice lands.
            onMouseDown={(event) => event.preventDefault()}
            onClick={() => choose(index)}
          >
            {option.label}
          </li>
        )) : null}
      </ul>
    </div>
  )
}
