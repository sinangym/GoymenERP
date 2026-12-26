import { AMBIGUOUS_NUMBER_HINT } from '../ui/numberInputText'
import { decimalFieldInput, decimalInputText } from '../ui/decimalInput'
import type { ProductReferenceWrite } from './api'
import type { ProductReferenceOptions, ProductReferences } from './contract'
import type { TemplateField } from './technicalContract'

export const TECHNICAL_TEXT = {
  heading: 'Teknik özellikler', unavailable: 'Bu aile için yayımlanmış teknik şablon okunamıyor.',
  choose: 'Seçiniz', candidate: 'Aday', stock: 'Stok birimi (kg)', purchase: 'Alış birimi', sales: 'Satış birimi',
  unitUnavailable: 'Birim kataloğu okunamıyor.', invalidMeasure: `Sıfırdan büyük, en fazla üç ondalıklı mm değeri giriniz. ${AMBIGUOUS_NUMBER_HINT}`,
  invalidChoice: 'Yayımlanmış listeden geçerli bir değer seçiniz.', candidateRequired: 'Aday değer zorunlu alanı karşılamaz.',
  kilogram: 'Stok birimi kilogram olmalıdır.',
  familyFacts: 'Ailenin sabit sınıflandırması', cins: 'Cins', tur: 'Tür', tip: 'Tip',
  closedUnitMismatch: 'Sözleşme uyumsuzluğu: bu kartta henüz yazmaya açık olmayan bir birim rolünde kayıtlı değer var. Bu ekran o değeri değiştirmez ve göndermez; sunucu kaydı reddedebilir.',
  closedUnitStored: 'Kayıtlı değer',
  closedUnitUnknown: 'birim kataloğunda bulunamadı', closedUnitNone: 'atanmadı',
} as const

/**
 * PRD-UNIT-1: the write contract opens only these three unit roles. Price, production and
 * package stay closed on the server (`ProductDraftValidator.OpenUnitRoles`), so they are read
 * here but never authored or sent — not even as a copy of the stock unit.
 */
export const OPEN_UNIT_ROLES = ['stock', 'purchase', 'sales'] as const
export const CLOSED_UNIT_ROLES = ['price', 'production', 'package'] as const
export type ClosedUnitRole = (typeof CLOSED_UNIT_ROLES)[number]

export interface TechnicalDraft {
  readonly sourceTemplateId: string | null
  readonly sourceTemplateVersion: string | null
  readonly attributes: Readonly<Record<string, unknown>>
  readonly stock: string
  readonly purchase: string
  readonly sales: string
  readonly attributesChanged: boolean
  readonly stockChanged: boolean
  readonly purchaseChanged: boolean
  readonly salesChanged: boolean
  /** A closed role that already holds a value on the stored card: shown as a mismatch, kept, never written. */
  readonly closedUnits: Readonly<Partial<Record<ClosedUnitRole, string>>>
}
/**
 * A millimetre attribute as its field shows it: a stored number the Turkish way (1.125 → "1,125"), so it reads as written and
 * saved unchanged gives the same value; a typed text as typed.
 */
export function measureFieldText(value: unknown): string {
  if (typeof value === 'number') return decimalInputText(String(value))
  return typeof value === 'string' ? value : ''
}

export function technicalDraft(references?: ProductReferences): TechnicalDraft {
  return { attributes: references?.attributes ?? {}, stock: references?.units.stock ?? '',
    sourceTemplateId: references?.templateId ?? null, sourceTemplateVersion: references?.templateVersion ?? null,
    purchase: references?.units.purchase ?? '', sales: references?.units.sales ?? '',
    attributesChanged: false, stockChanged: false, purchaseChanged: false, salesChanged: false,
    closedUnits: closedUnitsOf(references) }
}
/**
 * KIM-D94: a NEW card's sales unit is prefilled with the kilogram the unit catalogue offers, once its family is chosen; a
 * product sold by the piece gets "adet" by hand. A unit the person already chose or cleared stays, a stored card is never
 * defaulted, and without exactly one readable kilogram unit nothing is prefilled.
 */
export function withDefaultSalesUnit(draft: TechnicalDraft, options: ProductReferenceOptions | null): TechnicalDraft {
  if (draft.salesChanged || draft.sales !== '' || options === null || options.unavailableCatalogs.includes('units')) return draft
  const kilograms = options.technical?.units.filter(unit => unit.isKilogram) ?? []
  return kilograms.length === 1 ? { ...draft, sales: kilograms[0].id, salesChanged: true } : draft
}
function closedUnitsOf(references?: ProductReferences): Partial<Record<ClosedUnitRole, string>> {
  const stored: Partial<Record<ClosedUnitRole, string>> = {}
  for (const role of CLOSED_UNIT_ROLES) {
    const id = references?.units[role]
    if (id !== null && id !== undefined) stored[role] = id
  }
  return stored
}
/** The released family's fixed Cins/Tür/Tip, exactly as the server registry resolves them. */
export function familyFactsOf(options: ProductReferenceOptions | null, familyId: string) {
  if (familyId === '' || options?.unavailableCatalogs.includes('families')) return undefined
  return options?.technical?.familyFacts.find(f => f.id === familyId)
}
export const technicalDirty = (draft: TechnicalDraft) => draft.attributesChanged || draft.stockChanged || draft.purchaseChanged || draft.salesChanged
export function familyTemplate(options: ProductReferenceOptions | null, familyId: string) {
  if (options?.unavailableCatalogs.includes('templates') || options?.unavailableCatalogs.includes('families')) return undefined
  const family = options?.technical?.familyFacts.find(f => f.id === familyId)
  return options?.technical?.templates.find(t => t.id === family?.templateId && t.version === family?.templateVersion)
}
export function fieldApplies(field: TemplateField, attributes: Readonly<Record<string, unknown>>) {
  return field.appliesWhenField === null || attributes[field.appliesWhenField] === field.appliesWhenCode
}
export function editableTemplate(options: ProductReferenceOptions | null, familyId: string, draft: TechnicalDraft) {
  const template = familyTemplate(options, familyId)
  return draft.sourceTemplateId !== null && (template?.id !== draft.sourceTemplateId || template?.version !== draft.sourceTemplateVersion)
    ? undefined : template
}

/** Mirrors released field constraints. Draft omission stays omission, never an invented default. */
export function technicalWrite(draft: TechnicalDraft, options: ProductReferenceOptions | null, familyId: string):
  { readonly ok: true; readonly references: ProductReferenceWrite } | { readonly ok: false; readonly errors: Readonly<Record<string, string>> } {
  const errors: Record<string, string> = {}
  const references: { templateId?: string | null; templateVersion?: string | null;
    attributes?: Record<string, unknown>; units?: { stock?: string | null; purchase?: string | null; sales?: string | null } } = {}
  if (draft.attributesChanged) {
    const template = editableTemplate(options, familyId, draft)
    if (familyId === '' && Object.keys(draft.attributes).length === 0) {
      references.templateId = null
      references.templateVersion = null
      references.attributes = {}
    } else if (!template) errors['references.attributes'] = TECHNICAL_TEXT.unavailable
    else {
      references.templateId = template.id
      references.templateVersion = template.version
      references.attributes = {}
      if (Object.keys(draft.attributes).some(key => !template.fields.some(f => f.key === key)))
        errors['references.attributes'] = TECHNICAL_TEXT.unavailable
      for (const field of template.fields) {
        if (!fieldApplies(field, draft.attributes)) continue
        const raw = draft.attributes[field.key]
        if (raw === undefined || raw === '') continue
        const path = `references.attributes.${field.key}`
        if (field.kind === 'measureMillimetre') {
          // The shared reader: an ambiguous "1.250" mm is refused, never read as 1,25 mm; "0,125" is a measure below one. A
          // stored number left as it is is read as its Turkish field text, so it keeps its value.
          const value = decimalFieldInput(measureFieldText(raw), { maxIntegerDigits: 15, maxFractionDigits: 3, allowZero: false }) ?? ''
          if (value === '' || !Number.isFinite(Number(value)) || Number(value) <= 0
            || !Number.isSafeInteger(Math.round(Number(value) * 1000))) errors[path] = TECHNICAL_TEXT.invalidMeasure
          else references.attributes[field.key] = Number(value)
        } else {
          const entry = options?.technical?.dictionaries.find(d => d.name === field.dictionary)?.entries.find(e => e.code === raw)
          if (!entry || (field.parentField !== null && entry.parentCode !== null && entry.parentCode !== draft.attributes[field.parentField])
            || (entry.status === 'candidate' && !field.allowsCandidate)) errors[path] = TECHNICAL_TEXT.invalidChoice
          else if (field.required && entry.status === 'candidate') errors[path] = TECHNICAL_TEXT.candidateRequired
          else references.attributes[field.key] = raw
        }
      }
    }
  }
  for (const role of OPEN_UNIT_ROLES) {
    if (!draft[`${role}Changed`]) continue
    const value = draft[role]
    const unit = options?.technical?.units.find(u => u.id === value)
    if (value !== '' && (!unit || options?.unavailableCatalogs.includes('units')))
      errors[`references.units.${role}`] = TECHNICAL_TEXT.invalidChoice
    else if (role === 'stock' && unit && !unit.isKilogram) errors['references.units.stock'] = TECHNICAL_TEXT.kilogram
    else references.units = { ...references.units, [role]: value === '' ? null : value }
  }
  return Object.keys(errors).length ? { ok: false, errors } : { ok: true, references }
}
