import { act, fireEvent, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { useState } from 'react'
import { describe, expect, it } from 'vitest'
import { PurchaseOrderTabs } from './PurchaseOrderTabs'
import { parsePurchaseOrderTab, PURCHASE_ORDER_TAB, PURCHASE_ORDER_TABS, purchaseOrderDecisionPath, type PurchaseOrderTab } from './purchaseOrderTabs'
import { PURCHASE_ORDER_DETAIL_TEXT as T } from './purchaseOrderDetailText'

/** A form that keeps its own value, as the order panels do, and empties itself on save. */
function NoteForm({ label, initial = '' }: { readonly label: string; readonly initial?: string }) {
  const [value, setValue] = useState(initial)
  return <form onSubmit={(event) => { event.preventDefault(); setValue('') }}>
    <label>{label}<input value={value} onChange={(event) => setValue(event.target.value)} /></label>
    <button type="submit">{`${label} kaydet`}</button>
  </form>
}

function Harness({ revision = 0, editorOpen = false, prefill = 'SENTETIK 10' }: {
  readonly revision?: number
  readonly editorOpen?: boolean
  readonly prefill?: string
}) {
  const [active, setActive] = useState<PurchaseOrderTab>(PURCHASE_ORDER_TAB.summary)
  return <PurchaseOrderTabs active={active} onChange={setActive} revision={revision} panels={{
    ozet: <p>SENTETIK özet</p>,
    satirlar: editorOpen ? <NoteForm key={prefill} label="Termin" initial={prefill} /> : <p>SENTETIK satır</p>,
    kabul: <NoteForm label="Kabul notu" />,
    'iade-fatura': <p>SENTETIK iade</p>,
    belgeler: <NoteForm label="Not" />,
    islemler: <label>Gerekçe<textarea defaultValue="" /></label>,
  }} />
}

const tab = (key: PurchaseOrderTab) => screen.getByTestId(`purchase-order-tab-${key}`)

describe('PurchaseOrderTabs (AG-045)', () => {
  it('draws the six tabs in their fixed order, the first one open and every other panel hidden but mounted', () => {
    render(<Harness />)
    expect(screen.getAllByRole('tab').map((element) => element.textContent))
      .toEqual(['Özet', 'Satırlar', 'Kabul', 'İade ve fatura', 'Belgeler ve notlar', 'İşlemler'])
    expect(screen.getByRole('tablist', { name: T.tabsLabel })).toBeTruthy()
    expect(tab('ozet').getAttribute('aria-selected')).toBe('true')
    for (const key of PURCHASE_ORDER_TABS) {
      const panel = screen.getByTestId(`purchase-order-tabpanel-${key}`)
      expect(panel.hidden).toBe(key !== 'ozet')
      expect(panel.getAttribute('aria-labelledby')).toBe(tab(key).id)
      expect(tab(key).getAttribute('aria-controls')).toBe(panel.id)
    }
    // Hidden, not removed: the closed tabs' forms are already in the page.
    expect(screen.getByTestId('purchase-order-tabpanel-kabul').querySelector('input')).not.toBeNull()
  })

  it('keeps what was typed when the user moves to another tab and back', async () => {
    const user = userEvent.setup()
    render(<Harness />)
    await user.click(tab('kabul'))
    await user.type(screen.getByRole('textbox', { name: 'Kabul notu' }), 'SENTETIK eksik koli')
    await user.click(tab('belgeler'))
    expect(screen.queryByRole('textbox', { name: 'Kabul notu' })).toBeNull()
    await user.click(tab('kabul'))
    expect((screen.getByRole('textbox', { name: 'Kabul notu' }) as HTMLInputElement).value).toBe('SENTETIK eksik koli')
  })

  it('marks the tab holding unsaved data in words, and clears the mark when the form is saved or the change undone', async () => {
    const user = userEvent.setup()
    render(<Harness />)
    expect(screen.queryByTestId('purchase-order-tab-unsaved-kabul')).toBeNull()
    await user.click(tab('kabul'))
    await user.type(screen.getByRole('textbox', { name: 'Kabul notu' }), 'SENTETIK')
    await user.click(tab('ozet'))
    expect(tab('kabul').textContent).toBe(`Kabul${T.tabUnsaved}`)
    expect(tab('kabul').getAttribute('data-unsaved')).toBe('true')
    expect(tab('belgeler').getAttribute('data-unsaved')).toBeNull()

    await user.click(tab('kabul'))
    await user.click(screen.getByRole('button', { name: 'Kabul notu kaydet' }))
    expect(tab('kabul').getAttribute('data-unsaved')).toBeNull()

    await user.click(tab('belgeler'))
    await user.type(screen.getByRole('textbox', { name: 'Not' }), 'ab')
    expect(tab('belgeler').getAttribute('data-unsaved')).toBe('true')
    await user.type(screen.getByRole('textbox', { name: 'Not' }), '{Backspace}{Backspace}')
    expect(tab('belgeler').getAttribute('data-unsaved')).toBeNull()
  })

  it('marks an uncontrolled field too, and every tab on its own', async () => {
    const user = userEvent.setup()
    render(<Harness />)
    await user.click(tab('islemler'))
    await user.type(screen.getByRole('textbox', { name: 'Gerekçe' }), 'SENTETIK')
    await user.click(tab('kabul'))
    await user.type(screen.getByRole('textbox', { name: 'Kabul notu' }), 'x')
    expect([tab('islemler').getAttribute('data-unsaved'), tab('kabul').getAttribute('data-unsaved'), tab('ozet').getAttribute('data-unsaved')])
      .toEqual(['true', 'true', null])
  })

  it('does not mark a prefilled editor the screen opens, nor its refreshed prefill; a closed editor leaves no mark', async () => {
    const user = userEvent.setup()
    const view = render(<Harness />)
    view.rerender(<Harness editorOpen />)
    await act(async () => { await Promise.resolve() })
    expect(tab('satirlar').getAttribute('data-unsaved')).toBeNull()
    view.rerender(<Harness editorOpen prefill="SENTETIK 12" revision={1} />)
    await act(async () => { await Promise.resolve() })
    expect(tab('satirlar').getAttribute('data-unsaved')).toBeNull()

    await user.click(tab('satirlar'))
    await user.type(screen.getByRole('textbox', { name: 'Termin' }), '5')
    expect(tab('satirlar').getAttribute('data-unsaved')).toBe('true')
    view.rerender(<Harness revision={2} />)
    await act(async () => { await Promise.resolve() })
    expect(tab('satirlar').getAttribute('data-unsaved')).toBeNull()
  })

  it('moves and opens tabs with the arrow, Home and End keys, keeping one tab in the tab order', () => {
    render(<Harness />)
    fireEvent.keyDown(tab('ozet'), { key: 'ArrowRight' })
    expect(tab('satirlar').getAttribute('aria-selected')).toBe('true')
    expect(document.activeElement).toBe(tab('satirlar'))
    fireEvent.keyDown(tab('satirlar'), { key: 'End' })
    expect(tab('islemler').getAttribute('aria-selected')).toBe('true')
    fireEvent.keyDown(tab('islemler'), { key: 'ArrowRight' })
    expect(tab('ozet').getAttribute('aria-selected')).toBe('true')
    fireEvent.keyDown(tab('ozet'), { key: 'ArrowLeft' })
    expect(tab('islemler').getAttribute('aria-selected')).toBe('true')
    fireEvent.keyDown(tab('islemler'), { key: 'Home' })
    expect(tab('ozet').getAttribute('aria-selected')).toBe('true')
    expect(screen.getAllByRole('tab').map((element) => element.tabIndex)).toEqual([0, -1, -1, -1, -1, -1])
  })
})

describe('purchase order tab address', () => {
  it('reads only an exact tab key and opens the first tab otherwise', () => {
    expect(PURCHASE_ORDER_TABS.map((key) => parsePurchaseOrderTab(key))).toEqual(PURCHASE_ORDER_TABS)
    expect([parsePurchaseOrderTab(null), parsePurchaseOrderTab(''), parsePurchaseOrderTab('Kabul'), parsePurchaseOrderTab('kabul ')])
      .toEqual(['ozet', 'ozet', 'ozet', 'ozet'])
  })

  it('links the order to its own Onaylarım decision', () => {
    expect(purchaseOrderDecisionPath('11111111-1111-4111-8111-111111111111'))
      .toBe('/onaylarim/purchasing.order.v1/11111111-1111-4111-8111-111111111111')
  })
})
