import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { decodeReferenceOptions } from './contract'
import { referenceOptions, FAMILY_FLAT, GROUP_SAC, installFetch, renderProductApp, json,
  productCard, productCore, mutation, references } from './testHarness'
import { PRODUCT_CAPABILITY } from './capabilities'
import { resetPendingAttempts } from './pendingAttempt'
import { CLOSED_UNIT_ROLES, familyFactsOf, TECHNICAL_TEXT, technicalDraft, technicalWrite, withDefaultSalesUnit } from './technicalForm'
import { validateCreateForm, EMPTY_CREATE_FORM } from './createForm'

export const TEMPLATE = '81000000-0000-4000-8000-000000000001'
export const KG = '81000000-0000-4000-8000-000000000002'
export const PIECE = '81000000-0000-4000-8000-000000000003'
export function technicalOptionsWire() {
  const field = { role: null, required: true, dictionary: null, allowsCandidate: false,
    appliesWhenField: null, appliesWhenCode: null, parentField: null }
  return referenceOptions({
    templates: [{ id: TEMPLATE, version: '1', displayName: 'Sentetik sac şablonu', fields: [
      { ...field, key: 'thickness', kind: 'measureMillimetre' },
      { ...field, key: 'coating', kind: 'dictionaryReference', dictionary: 'coatings' },
    ] }],
    familyFacts: [{ id: FAMILY_FLAT, code: 'TEST', displayName: 'Sentetik aile', cins: 'Metal', tur: 'Sac', tip: 'Düz', templateId: TEMPLATE, templateVersion: '1' }],
    dictionaries: [{ name: 'coatings', entries: [
      { code: 'NONE', displayName: 'Kaplamasız', status: 'approved', parentCode: null, isExplicitNone: true, massGm2: null },
      { code: 'NEW', displayName: 'Yeni kaplama', status: 'candidate', parentCode: null, isExplicitNone: false, massGm2: 125.5 },
    ] }],
    units: [{ id: KG, displayName: 'Kilogram', symbol: 'kg', isKilogram: true },
      { id: PIECE, displayName: 'Adet', symbol: 'adet', isKilogram: false }],
  })
}

function firstFamilyFact(raw: unknown): Record<string, unknown> {
  return (raw as { familyFacts: Record<string, unknown>[] }).familyFacts[0]
}

function firstDictionaryEntry(raw: unknown): Record<string, unknown> {
  return (raw as { dictionaries: { entries: Record<string, unknown>[] }[] }).dictionaries[0].entries[0]
}

describe('released technical fields', () => {
  const options = decodeReferenceOptions(technicalOptionsWire(), GROUP_SAC)!
  it('refuses typed "1.500" (1500 mm or 1,5 mm) but keeps a stored exact number', () => {
    const write = (thickness: unknown) => technicalWrite({ ...technicalDraft(), attributes: { thickness, coating: 'NONE' },
      attributesChanged: true, sourceTemplateId: TEMPLATE, sourceTemplateVersion: '1' }, options, FAMILY_FLAT)
    expect(write('1.500')).toEqual({ ok: false, errors: { 'references.attributes.thickness': TECHNICAL_TEXT.invalidMeasure } })
    expect(write('1,5')).toMatchObject({ ok: true, references: { attributes: { thickness: 1.5 } } })
    expect(write(1.125)).toMatchObject({ ok: true, references: { attributes: { thickness: 1.125 } } })
  })
  it('decodes actual field kinds, explicit none, candidates and Settings unit identities', () => {
    expect(options.technical?.templates[0].fields).toHaveLength(2)
    expect(options.technical?.dictionaries[0].entries[0].isExplicitNone).toBe(true)
    expect(options.technical?.units[0].id).toBe(KG)
  })
  it('rejects unknown field kinds and duplicate unit identities', () => {
    const raw = technicalOptionsWire()
    expect(decodeReferenceOptions({ ...raw, units: [{ id: KG, displayName: 'kg', symbol: 'kg', isKilogram: true },
      { id: KG, displayName: 'kg', symbol: 'kg', isKilogram: true }] }, GROUP_SAC)).toBeNull()
    expect(decodeReferenceOptions({ ...raw, templates: [{ id: TEMPLATE, version: '1', displayName: 'Test', fields: [{ key: 'x', kind: 'unknown' }] }] }, GROUP_SAC)).toBeNull()
  })
  it('rejects missing family labels and missing or malformed nullable decimal mass', () => {
    const missingCode = technicalOptionsWire()
    delete firstFamilyFact(missingCode).code
    expect(decodeReferenceOptions(missingCode, GROUP_SAC)).toBeNull()

    const missingDisplayName = technicalOptionsWire()
    delete firstFamilyFact(missingDisplayName).displayName
    expect(decodeReferenceOptions(missingDisplayName, GROUP_SAC)).toBeNull()

    const missingMass = technicalOptionsWire()
    delete firstDictionaryEntry(missingMass).massGm2
    expect(decodeReferenceOptions(missingMass, GROUP_SAC)).toBeNull()

    for (const malformed of ['01.5', '1e3', '', Number.NaN, Number.POSITIVE_INFINITY]) {
      const raw = technicalOptionsWire()
      firstDictionaryEntry(raw).massGm2 = malformed
      expect(decodeReferenceOptions(raw, GROUP_SAC)).toBeNull()
    }

    const losslessDecimal = technicalOptionsWire()
    firstDictionaryEntry(losslessDecimal).massGm2 = '125.50'
    expect(decodeReferenceOptions(losslessDecimal, GROUP_SAC)).not.toBeNull()
  })
  it('writes explicit none, measured attributes and independently selected units into the POST payload', () => {
    const result = validateCreateForm({ ...EMPTY_CREATE_FORM, name: 'Sentetik ürün', groupId: GROUP_SAC, familyId: FAMILY_FLAT,
      technical: { ...technicalDraft(), attributes: { thickness: '1,250', coating: 'NONE' }, attributesChanged: true,
        stock: KG, stockChanged: true, purchase: PIECE, purchaseChanged: true, sales: PIECE, salesChanged: true } }, [GROUP_SAC], [], [FAMILY_FLAT], options)
    expect(result.ok && result.payload.references).toEqual({ templateId: TEMPLATE, templateVersion: '1',
      attributes: { thickness: 1.25, coating: 'NONE' }, units: { stock: KG, purchase: PIECE, sales: PIECE } })
  })
  it('refuses a candidate in a required field and a non-kg stock unit', () => {
    const result = technicalWrite({ ...technicalDraft(), attributes: { coating: 'NEW' }, attributesChanged: true,
      stock: PIECE, stockChanged: true }, options, FAMILY_FLAT)
    expect(result.ok).toBe(false)
    if (!result.ok) expect(Object.keys(result.errors)).toEqual(['references.attributes.coating', 'references.units.stock'])
  })
  it('preserves untouched references when only a unit is changed', () => {
    const result = technicalWrite({ ...technicalDraft(), attributes: { historicUnknown: 'old' }, sales: PIECE, salesChanged: true }, options, FAMILY_FLAT)
    expect(result).toEqual({ ok: true, references: { units: { sales: PIECE } } })
  })
  it('keeps purchase omission, explicit clearing and non-kg selection independent of stock and sales', () => {
    const loaded = technicalDraft({ ...references(), units: { ...references().units, purchase: PIECE } })
    expect(loaded.purchase).toBe(PIECE)
    expect(technicalWrite(loaded, options, FAMILY_FLAT)).toEqual({ ok: true, references: {} })
    expect(technicalWrite({ ...loaded, purchase: '', purchaseChanged: true }, options, FAMILY_FLAT))
      .toEqual({ ok: true, references: { units: { purchase: null } } })
    expect(technicalWrite({ ...loaded, purchaseChanged: true }, options, FAMILY_FLAT))
      .toEqual({ ok: true, references: { units: { purchase: PIECE } } })
    expect(technicalWrite({ ...loaded, purchase: TEMPLATE, purchaseChanged: true }, options, FAMILY_FLAT).ok).toBe(false)
    expect(technicalWrite({ ...loaded, purchaseChanged: true }, null, FAMILY_FLAT).ok).toBe(false)
  })
  it('reads the fixed Cins/Tür/Tip of the chosen family from the server registry only', () => {
    expect(familyFactsOf(options, FAMILY_FLAT)).toMatchObject({ cins: 'Metal', tur: 'Sac', tip: 'Düz' })
    expect(familyFactsOf(options, '')).toBeUndefined()
    expect(familyFactsOf(options, TEMPLATE)).toBeUndefined()
    expect(familyFactsOf({ ...options, unavailableCatalogs: ['families'] }, FAMILY_FLAT)).toBeUndefined()
    expect(familyFactsOf(null, FAMILY_FLAT)).toBeUndefined()
  })
  it('authors only the three open unit roles; closed roles are never written, defaulted or copied from stock', () => {
    const empty = technicalDraft(references({ units: { ...references().units, stock: KG } }))
    expect(empty.closedUnits).toEqual({})
    const result = technicalWrite({ ...empty, stockChanged: true, purchase: KG, purchaseChanged: true,
      sales: PIECE, salesChanged: true }, options, FAMILY_FLAT)
    expect(result).toEqual({ ok: true, references: { units: { stock: KG, purchase: KG, sales: PIECE } } })
    if (result.ok) for (const role of CLOSED_UNIT_ROLES) expect(result.references.units).not.toHaveProperty(role)
  })
  it('keeps an unexpected stored closed-role value visible and out of every write', () => {
    const legacy = technicalDraft(references({ templateId: TEMPLATE, templateVersion: '1', attributes: { thickness: 1 },
      units: { ...references().units, stock: KG, price: PIECE, package: KG } }))
    expect(legacy.closedUnits).toEqual({ price: PIECE, package: KG })
    expect(technicalWrite(legacy, options, FAMILY_FLAT)).toEqual({ ok: true, references: {} })
    expect(technicalWrite({ ...legacy, sales: PIECE, salesChanged: true }, options, FAMILY_FLAT))
      .toEqual({ ok: true, references: { units: { sales: PIECE } } })
    const attributes = technicalWrite({ ...legacy, attributes: { thickness: '2' }, attributesChanged: true }, options, FAMILY_FLAT)
    expect(attributes.ok && attributes.references.units).toBeUndefined()
  })
  it('prefills kilogram as a new card sales unit only when nothing was chosen and one kilogram unit is readable (KIM-D94)', () => {
    expect(withDefaultSalesUnit(technicalDraft(), options)).toMatchObject({ sales: KG, salesChanged: true })
    for (const chosen of [{ ...technicalDraft(), sales: PIECE, salesChanged: true }, { ...technicalDraft(), sales: '', salesChanged: true }])
      expect(withDefaultSalesUnit(chosen, options)).toBe(chosen)
    const empty = technicalDraft()
    expect(withDefaultSalesUnit(empty, null)).toBe(empty)
    expect(withDefaultSalesUnit(empty, { ...options, unavailableCatalogs: ['units'] })).toBe(empty)
  })
  it('never erases unknown attributes while editing another attribute', () => {
    expect(technicalWrite({ ...technicalDraft(), attributes: { historicUnknown: 'old', thickness: '2' }, attributesChanged: true }, options, FAMILY_FLAT).ok).toBe(false)
  })
  it('refuses unavailable releases and overprecise measures', () => {
    const draft = { ...technicalDraft(), attributes: { thickness: '1.2345' }, attributesChanged: true }
    expect(technicalWrite(draft, options, FAMILY_FLAT).ok).toBe(false)
    expect(technicalWrite(draft, null, FAMILY_FLAT).ok).toBe(false)
    expect(technicalWrite({ ...draft, attributes: { thickness: '1' }, sourceTemplateId: TEMPLATE,
      sourceTemplateVersion: '2' }, options, FAMILY_FLAT).ok).toBe(false)
  })
})

afterEach(() => { cleanup(); resetPendingAttempts(); vi.unstubAllGlobals(); vi.restoreAllMocks() })

it('renders the released fields on the normal create screen and sends them in POST', async () => {
  const { calls } = installFetch({ capabilities: [PRODUCT_CAPABILITY.productsCreate],
    onOptions: () => json(technicalOptionsWire()) })
  renderProductApp('/urun/yeni')
  await screen.findByRole('heading', { name: 'Yeni ürün' })
  await userEvent.type(screen.getByLabelText(/Ürün adı/), 'Sentetik teknik ürün')
  await screen.findByRole('option', { name: /Sac \(SAC\)/ })
  await userEvent.selectOptions(screen.getByLabelText(/Kod grubu/), GROUP_SAC)
  await screen.findByRole('option', { name: 'Soğuk hadde' })
  await userEvent.selectOptions(screen.getByLabelText('Ürün ailesi', { exact: false }), FAMILY_FLAT)
  await userEvent.type(screen.getByLabelText(/thickness/), '1.25')
  await userEvent.selectOptions(screen.getByLabelText(/coating/), 'NONE')
  expect((screen.getByRole('option', { name: 'Yeni kaplama (Aday)' }) as HTMLOptionElement).disabled).toBe(true)
  await userEvent.selectOptions(screen.getByLabelText('Stok birimi (kg)'), KG)
  expect((screen.getByLabelText('Satış birimi') as HTMLSelectElement).value).toBe(KG)
  await userEvent.selectOptions(screen.getByLabelText('Satış birimi'), PIECE)
  await userEvent.selectOptions(screen.getByLabelText('Alış birimi'), PIECE)
  await userEvent.click(screen.getByRole('button', { name: 'Taslak olarak kaydet' }))
  await screen.findByRole('heading', { name: 'Taslak kaydedildi' })
  const post = calls.find(c => c.method === 'POST')!
  expect(post.idempotencyKey).toBeTruthy()
  expect(JSON.parse(post.body!).references).toEqual({ templateId: TEMPLATE, templateVersion: '1',
    attributes: { thickness: 1.25, coating: 'NONE' }, units: { stock: KG, purchase: PIECE, sales: PIECE } })
})

it('edits the loaded technical value with the read version, then reopens server-resolved names', async () => {
  const original = productCard({ product: productCore({ familyId: FAMILY_FLAT }),
    references: references({ templateId: TEMPLATE, templateVersion: '1', attributes: { thickness: 1.25, coating: 'NONE' } }) })
  const id = String(original.product.id)
  let saved = original
  const { calls } = installFetch({ capabilities: [PRODUCT_CAPABILITY.productsEdit, PRODUCT_CAPABILITY.productsDetail],
    onOptions: () => json(technicalOptionsWire()), onCard: () => json(saved),
    onEdit: (_attempt, body) => {
      const patch = JSON.parse(body!)
      saved = productCard({ product: productCore({ familyId: FAMILY_FLAT, version: '8', labels: {
        group: 'Sac', class: null, family: 'Soğuk hadde', primaryStockUnit: null, template: 'Sentetik sac şablonu',
        familyFacts: { cins: 'Metal', tur: 'Sac', tip: 'Düz' }, attributes: { coating: 'Kaplamasız' },
      } }), references: { ...original.references, ...patch.changes.references } })
      return json(mutation({ card: saved }))
    } })
  const app = renderProductApp(`/urun/${id}/duzenle`)
  const thickness = await screen.findByLabelText(/thickness/)
  await userEvent.clear(thickness)
  await userEvent.type(thickness, '2.5')
  await userEvent.type(screen.getByLabelText('Değişiklik gerekçesi'), 'Teknik ölçü düzeltildi')
  await userEvent.click(screen.getByRole('button', { name: 'Değişiklikleri kaydet' }))
  await waitFor(() => expect(calls.some(c => c.method === 'PATCH')).toBe(true))
  const patch = JSON.parse(calls.find(c => c.method === 'PATCH')!.body!)
  expect(patch.expectedVersion).toBe('7')
  expect(patch.changes.references.attributes).toEqual({ thickness: 2.5, coating: 'NONE' })
  await waitFor(() => expect(screen.queryByText('Değişiklikler kaydedildi')).toBeTruthy())
  await app.router.navigate(`/urun/${id}`)
  await screen.findByText('Kaplamasız')
  expect(screen.getByText('2.5')).toBeTruthy()
  expect(screen.getByText('Metal')).toBeTruthy()
})
