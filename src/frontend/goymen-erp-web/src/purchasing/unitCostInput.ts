import { hasAmbiguousSeparator } from '../sales/wirePrimitives'

/** A typed manual unit cost (TRY per kg) as canonical text: positive, at most four decimals; null when it cannot be read. */
export function unitCostInput(value: string): string | null {
  if (hasAmbiguousSeparator(value)) return null
  const raw = value.trim().replace(',', '.')
  if (!/^[0-9]+(\.[0-9]{1,4})?$/.test(raw)) return null
  const [whole, fraction = ''] = raw.split('.'), integer = whole.replace(/^0+(?=\d)/, ''), decimal = fraction.replace(/0+$/, '')
  const canonical = integer + (decimal === '' ? '' : `.${decimal}`)
  return /^(0|[1-9]\d{0,13})(\.[0-9]{0,3}[1-9])?$/.test(canonical) && canonical !== '0' ? canonical : null
}
