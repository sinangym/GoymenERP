/**
 * C-02A form rules (spec §3.1), framework-independent so they can be tested and
 * reused without a DOM. The backend is the authority; this is early feedback that
 * mirrors it field for field and nothing more.
 */

import { checkForeignTaxIdentity, checkTaxIdentity } from './taxIdentity'
import { PARTY_KIND, lacksDirectionRole, type PartyKind } from './contract'
import type { CreateCounterpartyPayload } from './commandApi'
import { CARI_CREATE_TEXT } from './cariCommandText'
import { ALL_ROLE_FLAGS } from './wireGuards'

export const LEGAL_NAME_MAX = 250
export const TRADE_NAME_MAX = 200

export interface CreateFormValues {
  readonly kind: '' | PartyKind
  readonly legalName: string
  readonly tradeName: string
  readonly roles: number
  readonly taxIdentityNumber?: string
  /** KIM-D74: 'foreign' takes country + optional number instead of the VKN/TCKN; the other side is never sent. */
  readonly identityKind?: 'domestic' | 'foreign'
  readonly foreignCountry?: string
  readonly foreignNumber?: string
}

export interface CreateFormErrors {
  readonly kind?: string
  readonly legalName?: string
  readonly tradeName?: string
  readonly roles?: string
  readonly taxIdentityNumber?: string
  readonly foreignCountry?: string
  readonly foreignNumber?: string
}

export type CreateFormValidation =
  | { readonly ok: true; readonly payload: CreateCounterpartyPayload }
  | { readonly ok: false; readonly errors: CreateFormErrors }

export const EMPTY_CREATE_FORM: CreateFormValues = { kind: '', legalName: '', tradeName: '', roles: 0 }

export function isCreateFormPristine(values: CreateFormValues): boolean {
  return (
    values.kind === '' && values.legalName === '' && values.tradeName === '' && values.roles === 0 && !values.taxIdentityNumber?.trim()
    && !values.foreignCountry?.trim() && !values.foreignNumber?.trim()
  )
}

/**
 * Validate and normalize. Trim is applied exactly as the server applies it; blank
 * trade name becomes `null`; roles carry nothing outside the flag range, and Fason
 * comes with Müşteri and/or Tedarikçi (KIM-D104).
 */
export function validateCreateForm(values: CreateFormValues): CreateFormValidation {
  const errors: { -readonly [K in keyof CreateFormErrors]: CreateFormErrors[K] } = {}

  if (values.kind !== PARTY_KIND.LegalEntity && values.kind !== PARTY_KIND.NaturalPerson) {
    errors.kind = CARI_CREATE_TEXT.validation.kind
  }

  const legalName = values.legalName.trim()
  if (legalName.length === 0) errors.legalName = CARI_CREATE_TEXT.validation.legalNameRequired
  else if (legalName.length > LEGAL_NAME_MAX) errors.legalName = CARI_CREATE_TEXT.validation.legalNameTooLong

  const tradeName = values.tradeName.trim()
  if (tradeName.length > TRADE_NAME_MAX) errors.tradeName = CARI_CREATE_TEXT.validation.tradeNameTooLong

  /**
   * No mandatory trade role. The 10 September decision removed the precondition, so
   * an untouched picker — `roles === 0` — is a complete form, not an unfinished one.
   *
   * The range is still enforced: a value outside 0..7, or one carrying an unknown
   * bit, is a payload this client must not send.
   */
  if (values.roles < 0 || values.roles > ALL_ROLE_FLAGS || (values.roles & ~ALL_ROLE_FLAGS) !== 0) {
    errors.roles = CARI_CREATE_TEXT.validation.roles
  } else if (lacksDirectionRole(values.roles)) {
    // KIM-D104: Fason needs Müşteri and/or Tedarikçi beside it; no role at all is still complete.
    errors.roles = CARI_CREATE_TEXT.validation.rolesDirection
  }

  const foreignKind=values.identityKind==='foreign'
  const taxText=foreignKind?'':values.taxIdentityNumber?.trim()??''
  const tax=taxText===''?null:checkTaxIdentity(taxText)
  if(tax!==null && !tax.ok)errors.taxIdentityNumber=tax.message
  const countryText=values.foreignCountry?.trim()??'', foreignNumberText=values.foreignNumber?.trim()??''
  const foreign=foreignKind && (countryText!=='' || foreignNumberText!=='')?checkForeignTaxIdentity(countryText,foreignNumberText):null
  if(foreign!==null && !foreign.ok){ if(foreign.field==='country')errors.foreignCountry=foreign.message; else errors.foreignNumber=foreign.message }

  if (Object.keys(errors).length > 0) return { ok: false, errors }

  return {
    ok: true,
    payload: {
      kind: values.kind as PartyKind,
      legalName,
      tradeName: tradeName.length === 0 ? null : tradeName,
      roles: values.roles,
      ...(tax?.ok?{taxIdentityNumber:tax.value}:{}),
      ...(foreign?.ok?{foreignTaxCountryCode:foreign.countryCode,...(foreign.taxNumber===null?{}:{foreignTaxNumber:foreign.taxNumber})}:{}),
    },
  }
}
