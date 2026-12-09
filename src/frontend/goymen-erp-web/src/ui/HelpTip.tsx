/**
 * GOY-DS-001 HelpTip — a small "?" button that shows a longer explanation in a bubble on demand.
 *
 * Long guidance paragraphs make a form hard to scan; the bubble keeps them one click away. The bubble stays in the DOM
 * with its `id`, so a control that names it in `aria-describedby` still gets the description from assistive technology
 * while it is closed. Click (or Enter/Space on the focused button) toggles it; Escape on the button closes it. Focus
 * stays on the button throughout. Inside a `<legend>`, name the fieldset with `aria-labelledby` on the legend's text so
 * the button's name does not join the group name.
 */

import { useId, useState, type ReactNode } from 'react'
import { HELP_TIP_TEXT as T } from './helpTipText'
import styles from './primitives.module.css'

export function HelpTip({
  subject,
  id,
  children,
  testId,
}: {
  /** What the help is about; the button is named "Yardım: <subject>". */
  readonly subject: string
  /** The bubble's id, for a control's `aria-describedby`; generated when omitted. */
  readonly id?: string
  readonly children: ReactNode
  readonly testId?: string
}) {
  const generated = useId()
  const bubbleId = id ?? `help-${generated}`
  const [open, setOpen] = useState(false)
  return (
    <span className={styles.helpTip}>
      <button
        type="button"
        className={styles.helpTipButton}
        aria-label={T.open(subject)}
        aria-expanded={open}
        aria-controls={bubbleId}
        onClick={() => setOpen((current) => !current)}
        onKeyDown={(event) => {
          if (event.key === 'Escape' && open) {
            event.preventDefault()
            event.stopPropagation()
            setOpen(false)
          }
        }}
        data-testid={testId}
      >
        <span aria-hidden="true">?</span>
      </button>
      <span id={bubbleId} role="note" className={styles.helpTipBubble} hidden={!open}>
        {children}
      </span>
    </span>
  )
}
