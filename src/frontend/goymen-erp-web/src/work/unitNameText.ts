/**
 * Display names of the fixed system units (Settings `SettingsUnitIdentitiesV1`). The Work inbox rule line publishes a piece
 * or metre quantity's unit by its id only; this table names the fixed ones for the screen. (The Onaylarım scrap list carries
 * the server's own `unitCode` and does not use it.) Display only: no quantity is ever
 * converted or computed from it. Any other id is shown as the label's base unit, never as the raw id.
 */
const UNIT_NAMES: Readonly<Record<string, string>> = {
  'c5ef643e-a6e8-51f3-89f2-8e68b00cb983': 'kg',
  '5e0cbe45-61cc-541a-834a-366355de36e5': 'adet',
  '564b68b4-02a8-5e72-af2a-4f5cb9b91702': 'm',
}

export const UNIT_NAME_UNKNOWN = 'temel birim'

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i

export const isUnitId = (unit: string): boolean => GUID.test(unit)

/** The fixed unit's name, or "temel birim" for an id this table does not hold. */
export function unitNameOf(unitId: string): string {
  return UNIT_NAMES[unitId.toLowerCase()] ?? UNIT_NAME_UNKNOWN
}
