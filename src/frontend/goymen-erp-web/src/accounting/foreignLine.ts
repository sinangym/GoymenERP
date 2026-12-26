import { isDateOnly } from '../finance/dateOnly'
import { exactKeys } from './exactKeys'

/** The foreign amount and rate behind one TL line, as the server stores it. */
export interface ForeignLineAmount { readonly currencyId: string; readonly amount: string; readonly rate: string; readonly rateDate: string
  readonly rateType: string; readonly rateSource: string }

const GUID = /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i
const positive = (value: unknown): value is string => typeof value === 'string' && /^[0-9]+(?:\.[0-9]+)?$/.test(value) && /[1-9]/.test(value)

// 'manual' is a rate a person approved in Finance. The ledger may store it, but no movement brings one until Finance states its rates; it is never typed here.
export const isForeignLineAmount = (value: unknown): value is ForeignLineAmount => {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return false
  const v = value as Record<string, unknown>
  return exactKeys(v, ['currencyId', 'amount', 'rate', 'rateDate', 'rateType', 'rateSource'])
    && typeof v.currencyId === 'string' && GUID.test(v.currencyId) && !/^0{8}(-0{4}){3}-0{12}$/.test(v.currencyId)
    && positive(v.amount) && positive(v.rate) && typeof v.rateDate === 'string' && isDateOnly(v.rateDate)
    && typeof v.rateType === 'string' && v.rateType.trim() !== '' && ['settings-rate', 'source-document', 'manual'].includes(v.rateSource as string)
}
