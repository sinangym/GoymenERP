/**
 * AG-045: the purchase order detail as six tabs (WAI-ARIA tabs pattern: one tablist, roving tabindex, ←/→/Home/End move
 * and activate, each panel labelled by its tab).
 *
 * Inactive panels stay MOUNTED and hidden, so what was typed into a form, and an in-flight command that keeps its
 * idempotency key, survives a tab switch; nothing is re-sent and nothing is re-read because a tab changed.
 *
 * A tab whose panel holds a form value the user changed and has not saved yet is marked in words, not only by colour. The
 * mark is read from the panel's own form controls: a control counts once the user typed or chose in it, until its value is
 * back to the value it appeared with (a saved form that empties itself, a closed editor, or an undo clears the mark).
 */

import { useEffect, useId, useLayoutEffect, useRef, useState, type KeyboardEvent, type ReactNode } from 'react'
import { PURCHASE_ORDER_TABS, type PurchaseOrderTab } from './purchaseOrderTabs'
import { PURCHASE_ORDER_DETAIL_TEXT as T } from './purchaseOrderDetailText'
import styles from './PurchaseOrderDetailPage.module.css'

type FormControl = HTMLInputElement | HTMLTextAreaElement | HTMLSelectElement
const SKIPPED_INPUT_TYPES = new Set(['hidden', 'button', 'submit', 'reset', 'image'])

function controlsOf(root: HTMLElement): FormControl[] {
  return Array.from(root.querySelectorAll<FormControl>('input, textarea, select'))
    .filter((control) => !(control instanceof HTMLInputElement && SKIPPED_INPUT_TYPES.has(control.type)))
}

function valueOf(control: FormControl): string {
  if (control instanceof HTMLInputElement && (control.type === 'checkbox' || control.type === 'radio')) return String(control.checked)
  if (control instanceof HTMLSelectElement && control.multiple) {
    return Array.from(control.selectedOptions, (option) => option.value).join('\u0000')
  }
  return control.value
}

/** Watches one panel's form controls and reports whether any of them carries an unsaved user change. */
function useUnsavedChanges(panel: HTMLElement | null, revision: unknown, onChange: (unsaved: boolean) => void) {
  const baseline = useRef(new WeakMap<FormControl, string>())
  const touched = useRef(new WeakSet<FormControl>())
  const report = useRef(onChange)
  useLayoutEffect(() => { report.current = onChange })
  const recompute = useRef<() => void>(() => undefined)

  useEffect(() => {
    if (panel === null) return undefined
    const scan = () => {
      let unsaved = false
      for (const control of controlsOf(panel)) {
        const value = valueOf(control)
        const original = baseline.current.get(control)
        if (original === undefined || !touched.current.has(control)) {
          // A control the user has not changed follows what the screen puts into it (a refreshed prefill included).
          baseline.current.set(control, value)
          continue
        }
        if (value === original) touched.current.delete(control)
        else unsaved = true
      }
      report.current(unsaved)
    }
    recompute.current = scan
    const onEdit = (event: Event) => {
      const target = event.target
      if (target instanceof HTMLInputElement || target instanceof HTMLTextAreaElement || target instanceof HTMLSelectElement) {
        if (!baseline.current.has(target)) baseline.current.set(target, '')
        touched.current.add(target)
      }
      scan()
    }
    // Controls the screen adds (an editor opened) take their first value as the baseline before the user can type; a form
    // the screen empties after saving (its value attribute follows) or resets is measured again at once.
    const observer = new MutationObserver(() => scan())
    observer.observe(panel, { childList: true, subtree: true, attributes: true, attributeFilter: ['value', 'checked'] })
    const onReset = () => { queueMicrotask(scan) }
    panel.addEventListener('input', onEdit)
    panel.addEventListener('change', onEdit)
    panel.addEventListener('reset', onReset)
    scan()
    return () => {
      observer.disconnect()
      panel.removeEventListener('input', onEdit)
      panel.removeEventListener('change', onEdit)
      panel.removeEventListener('reset', onReset)
    }
  }, [panel])

  // A re-read of the order (after any save) re-measures: a form that emptied itself after saving is no longer marked.
  useEffect(() => { recompute.current() }, [revision])
}

function TabPanel({ tab, id, labelledBy, active, revision, onUnsaved, children }: {
  readonly tab: PurchaseOrderTab
  readonly id: string
  readonly labelledBy: string
  readonly active: boolean
  readonly revision: unknown
  readonly onUnsaved: (tab: PurchaseOrderTab, unsaved: boolean) => void
  readonly children: ReactNode
}) {
  const [element, setElement] = useState<HTMLDivElement | null>(null)
  useUnsavedChanges(element, revision, (unsaved) => onUnsaved(tab, unsaved))
  return <div ref={setElement} role="tabpanel" id={id} aria-labelledby={labelledBy} hidden={!active} tabIndex={0}
    className={styles.tabPanel} data-testid={`purchase-order-tabpanel-${tab}`}>
    {children}
  </div>
}

export function PurchaseOrderTabs({ active, onChange, panels, revision }: {
  readonly active: PurchaseOrderTab
  readonly onChange: (tab: PurchaseOrderTab) => void
  readonly panels: Readonly<Record<PurchaseOrderTab, ReactNode>>
  /** Changes whenever the order is re-read; the unsaved marks are re-measured then. */
  readonly revision: unknown
}) {
  const baseId = useId()
  const tabRefs = useRef<Partial<Record<PurchaseOrderTab, HTMLButtonElement | null>>>({})
  const [unsaved, setUnsaved] = useState<Readonly<Partial<Record<PurchaseOrderTab, boolean>>>>({})
  const tabId = (tab: PurchaseOrderTab) => `${baseId}-tab-${tab}`
  const panelId = (tab: PurchaseOrderTab) => `${baseId}-panel-${tab}`
  const markUnsaved = (tab: PurchaseOrderTab, value: boolean) =>
    setUnsaved((current) => (current[tab] ?? false) === value ? current : { ...current, [tab]: value })

  function move(event: KeyboardEvent<HTMLButtonElement>, current: PurchaseOrderTab) {
    const index = PURCHASE_ORDER_TABS.indexOf(current)
    let next: PurchaseOrderTab | null = null
    if (event.key === 'ArrowRight') next = PURCHASE_ORDER_TABS[(index + 1) % PURCHASE_ORDER_TABS.length]
    else if (event.key === 'ArrowLeft') next = PURCHASE_ORDER_TABS[(index - 1 + PURCHASE_ORDER_TABS.length) % PURCHASE_ORDER_TABS.length]
    else if (event.key === 'Home') next = PURCHASE_ORDER_TABS[0]
    else if (event.key === 'End') next = PURCHASE_ORDER_TABS[PURCHASE_ORDER_TABS.length - 1]
    if (next === null) return
    event.preventDefault()
    onChange(next)
    tabRefs.current[next]?.focus()
  }

  return <div className={styles.tabs} data-testid="purchase-order-tabs">
    <div role="tablist" aria-label={T.tabsLabel} className={styles.tabList}>
      {PURCHASE_ORDER_TABS.map((tab) => {
        const selected = tab === active
        const marked = unsaved[tab] === true
        return <button key={tab} ref={(element) => { tabRefs.current[tab] = element }} type="button" role="tab" id={tabId(tab)}
          aria-selected={selected} aria-controls={panelId(tab)} tabIndex={selected ? 0 : -1} className={styles.tab}
          data-testid={`purchase-order-tab-${tab}`} data-unsaved={marked ? 'true' : undefined}
          onClick={() => onChange(tab)} onKeyDown={(event) => move(event, tab)}>
          {T.tab[tab]}
          {marked ? <span className={styles.tabUnsaved} data-testid={`purchase-order-tab-unsaved-${tab}`}>{T.tabUnsaved}</span> : null}
        </button>
      })}
    </div>
    {PURCHASE_ORDER_TABS.map((tab) => <TabPanel key={tab} tab={tab} id={panelId(tab)} labelledBy={tabId(tab)}
      active={tab === active} revision={revision} onUnsaved={markUnsaved}>{panels[tab]}</TabPanel>)}
  </div>
}
