/**
 * AG-020: why a line cannot be sold by the piece. The server alone decides which units a product offers; the screen only says, when
 * the standard piece unit is not among them, that it is missing and where a product sold in lengths may lack it. The offered units do
 * not name the kind of the product, so the note names none: a coil has no piece unit at all and nothing is missing on it.
 */

/** `SettingsUnitIdentitiesV1.Piece`: the standard piece unit's identity, the same in every company. */
export const PIECE_UNIT_ID = '5e0cbe45-61cc-541a-834a-366355de36e5'

export const PIECE_UNIT_NOT_OFFERED_TEXT =
  'Bu ürün için ADET sunulmuyor. Boyla satılan bir ürünse ölçü kaydı veya kg/m değeri eksik olabilir.'

/** The Product owner's `unsupported_order_unit` on a line's order unit. */
export const UNSUPPORTED_ORDER_UNIT_CODE = 'unsupported_order_unit'
export const UNSUPPORTED_ORDER_UNIT_TEXT =
  'Ürün bu birimle satılamıyor. ADET seçtiyseniz ürünün kg/m değeri tabloda olmayabilir; kg ile satın ya da tabloya değer girilmesini isteyin.'

/** The note of a chosen product's unit field; null while no product is chosen or the piece unit is offered. */
export function pieceUnitNote(units: readonly { readonly unitId: string }[]): string | null {
  return units.length === 0 || units.some((unit) => unit.unitId === PIECE_UNIT_ID) ? null : PIECE_UNIT_NOT_OFFERED_TEXT
}
