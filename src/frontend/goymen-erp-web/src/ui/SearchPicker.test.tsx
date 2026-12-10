import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { useState } from 'react'
import { Field } from './Field'
import { SearchPicker, type SearchPickerOption } from './SearchPicker'

const TEXT = {
  listLabel: 'SENTETIK kayıtlar',
  empty: 'Eşleşen kayıt yok.',
  loading: 'Okunuyor…',
  count: (count: number) => `${count} kayıt listelendi`,
}
const ALL: readonly SearchPickerOption[] = [
  { key: 'a', label: 'SENTETIK Alfa' },
  { key: 'b', label: 'SENTETIK Beta' },
  { key: 'c', label: 'SENTETIK Gama' },
]

function Harness({ onSearch, onSelect, loading = false }: { onSearch: (term: string) => void; onSelect: (key: string) => void; loading?: boolean }) {
  const [term, setTerm] = useState('')
  const [selected, setSelected] = useState('')
  const options = ALL.filter((option) => term === '' || option.label.includes(term))
  return (
    <Field id="picker" label="Kayıt">
      {(control) => (
        <SearchPicker
          control={control}
          options={options}
          loading={loading}
          selectedKey={selected}
          selectedLabel={ALL.find((option) => option.key === selected)?.label ?? null}
          onSearch={(next) => { onSearch(next); setTerm(next) }}
          onSelect={(key) => { onSelect(key); setSelected(key) }}
          text={TEXT}
        />
      )}
    </Field>
  )
}

afterEach(cleanup)

describe('SearchPicker', () => {
  it('is one labelled combobox whose list opens with the arrow key and chooses with Enter', async () => {
    const onSelect = vi.fn()
    render(<Harness onSearch={vi.fn()} onSelect={onSelect} />)
    const box = screen.getByRole('combobox', { name: 'Kayıt' })
    expect(box.getAttribute('aria-expanded')).toBe('false')
    await userEvent.click(box)
    await userEvent.keyboard('{ArrowDown}')
    expect(box.getAttribute('aria-expanded')).toBe('true')
    const list = screen.getByRole('listbox', { name: TEXT.listLabel })
    expect(box.getAttribute('aria-controls')).toBe(list.id)
    expect(box.getAttribute('aria-activedescendant')).toBe(screen.getByRole('option', { name: 'SENTETIK Alfa' }).id)
    await userEvent.keyboard('{ArrowDown}{Enter}')
    expect(onSelect).toHaveBeenLastCalledWith('b')
    expect((box as HTMLInputElement).value).toBe('SENTETIK Beta')
    expect(box.getAttribute('aria-expanded')).toBe('false')
  })

  it('sends the typed term to the server after a pause, and lists only what the server answered', async () => {
    const onSearch = vi.fn()
    render(<Harness onSearch={onSearch} onSelect={vi.fn()} />)
    const box = screen.getByRole('combobox', { name: 'Kayıt' })
    await userEvent.type(box, 'Gama')
    await waitFor(() => expect(onSearch).toHaveBeenLastCalledWith('Gama'))
    expect(onSearch).toHaveBeenCalledTimes(1)
    expect(screen.getAllByRole('option').map((option) => option.textContent)).toEqual(['SENTETIK Gama'])
    expect(screen.getByRole('status').textContent).toBe('1 kayıt listelendi')
  })

  it('chooses with a click, and Escape puts the chosen name back without choosing anything', async () => {
    const onSelect = vi.fn()
    render(<Harness onSearch={vi.fn()} onSelect={onSelect} />)
    const box = screen.getByRole('combobox', { name: 'Kayıt' }) as HTMLInputElement
    await userEvent.click(box)
    await userEvent.keyboard('{ArrowDown}')
    await userEvent.click(screen.getByRole('option', { name: 'SENTETIK Gama' }))
    expect(onSelect).toHaveBeenCalledTimes(1)
    expect(box.value).toBe('SENTETIK Gama')
    await userEvent.type(box, 'xyz')
    await userEvent.keyboard('{Escape}')
    expect(box.value).toBe('SENTETIK Gama')
    expect(onSelect).toHaveBeenCalledTimes(1)
  })

  it('opens with a click or tap, without typing (#1294 P2)', async () => {
    render(<Harness onSearch={vi.fn()} onSelect={vi.fn()} />)
    const box = screen.getByRole('combobox', { name: 'Kayıt' })
    await userEvent.click(box)
    expect(box.getAttribute('aria-expanded')).toBe('true')
    expect(screen.getAllByRole('option')).toHaveLength(3)
  })

  it('Escape and leaving the box drop an unsent term: nothing is searched afterwards (#1294 P3)', async () => {
    const onSearch = vi.fn()
    render(<><Harness onSearch={onSearch} onSelect={vi.fn()} /><button type="button">sonraki</button></>)
    const box = screen.getByRole('combobox', { name: 'Kayıt' })
    await userEvent.type(box, 'Al')
    await userEvent.keyboard('{Escape}')
    await userEvent.type(box, 'Be')
    await userEvent.tab()
    await new Promise((resolve) => setTimeout(resolve, 400))
    expect(onSearch).not.toHaveBeenCalled()
  })

  it('Escape alone drops an unsent term (#1294 review)', async () => {
    const onSearch = vi.fn()
    render(<Harness onSearch={onSearch} onSelect={vi.fn()} />)
    await userEvent.type(screen.getByRole('combobox', { name: 'Kayıt' }), 'Al')
    await userEvent.keyboard('{Escape}')
    await new Promise((resolve) => setTimeout(resolve, 400))
    expect(onSearch).not.toHaveBeenCalled()
  })

  it('while the list is read, says so and offers no option to announce or choose (#1294 review N4)', async () => {
    const onSelect = vi.fn()
    render(<Harness onSearch={vi.fn()} onSelect={onSelect} loading />)
    const box = screen.getByRole('combobox', { name: 'Kayıt' })
    await userEvent.click(box)
    await userEvent.keyboard('{ArrowDown}')
    expect(box.getAttribute('aria-expanded')).toBe('true')
    expect(screen.queryAllByRole('option')).toHaveLength(0)
    expect(box.getAttribute('aria-activedescendant')).toBeNull()
    expect(screen.getByRole('status').textContent).toBe(TEXT.loading)
    await userEvent.keyboard('{Enter}')
    expect(onSelect).not.toHaveBeenCalled()
  })

  it('marks the highlighted option as selected and the chosen one apart (APG 1.2)', async () => {
    render(<Harness onSearch={vi.fn()} onSelect={vi.fn()} />)
    const box = screen.getByRole('combobox', { name: 'Kayıt' })
    await userEvent.click(box)
    await userEvent.click(screen.getByRole('option', { name: 'SENTETIK Gama' }))
    await userEvent.click(box)
    await userEvent.keyboard('{ArrowDown}')
    const options = screen.getAllByRole('option')
    expect(options.map((option) => option.getAttribute('aria-selected'))).toEqual(['true', 'false', 'false'])
    expect(options.map((option) => option.getAttribute('data-chosen'))).toEqual([null, null, 'true'])
  })

  it('clears the choice when its name is deleted and the box is left', async () => {
    const onSelect = vi.fn()
    render(<><Harness onSearch={vi.fn()} onSelect={onSelect} /><button type="button">sonraki</button></>)
    const box = screen.getByRole('combobox', { name: 'Kayıt' }) as HTMLInputElement
    await userEvent.click(box)
    await userEvent.click(screen.getByRole('option', { name: 'SENTETIK Beta' }))
    await userEvent.clear(box)
    await userEvent.tab()
    expect(onSelect).toHaveBeenLastCalledWith('')
    expect(box.value).toBe('')
  })

  it('says so when the server answered nothing for the term', async () => {
    render(<Harness onSearch={vi.fn()} onSelect={vi.fn()} />)
    await userEvent.type(screen.getByRole('combobox', { name: 'Kayıt' }), 'yok')
    await waitFor(() => expect(screen.queryAllByRole('option')).toHaveLength(0))
    expect(screen.getByRole('status').textContent).toBe(TEXT.empty)
  })
})
