/**
 * YOL-D151 — strict decoders of the opening stock purpose screen (`GET/POST /accounting/opening-stock-purposes`).
 *
 * OpenAPI: AccountingOpeningStockPurposeListV1 / ItemV1 / AccountingOpeningStockUnattributedV1 and
 * AccountingOpeningStockPurposeSetResultV1 / ViewV1. Every key set is exact; a mistyped member is `null` (malformed). A person
 * chooses a PURPOSE per Mikro stock code; the account is the server's (active mapping), never chosen here.
 */

import { exactKeys } from './exactKeys'
import { isReconciliationGuid } from './reconciliationContract'

export type OpeningStockPurposeStatus = 'Assigned' | 'PurposeMissing' | 'AccountUnresolved' | 'NoStock'

export interface OpeningStockPurposeItem {
  readonly mikroCode: string
  readonly amount: string | null
  readonly purpose: string | null
  readonly version: string
  readonly chosenByUserId: string | null
  readonly chosenAtUtc: string | null
  readonly accountId: string | null
  readonly accountCode: string | null
  readonly status: OpeningStockPurposeStatus
}
export interface OpeningStockPurposeList {
  readonly purposes: readonly string[]
  readonly items: readonly OpeningStockPurposeItem[]
  readonly unattributed: readonly { readonly locationId: string; readonly productId: string }[]
}
export interface OpeningStockPurposeView {
  readonly mikroCode: string
  readonly purpose: string
  readonly version: string
  readonly chosenByUserId: string
  readonly chosenAtUtc: string
}

type Json = Record<string, unknown>
const record = (value: unknown): value is Json => typeof value === 'object' && value !== null && !Array.isArray(value)
const text = (value: unknown): value is string => typeof value === 'string' && value.trim() !== '' && value === value.trim()
const VERSION = /^(?:0|[1-9][0-9]*)$/
const AMOUNT = /^-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?$/
const INSTANT = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|[+-]\d{2}:\d{2})$/
const instant = (value: unknown): value is string => typeof value === 'string' && INSTANT.test(value) && Number.isFinite(Date.parse(value))
const STATUSES: readonly string[] = ['Assigned', 'PurposeMissing', 'AccountUnresolved', 'NoStock']

function decodeItem(value: unknown, purposes: readonly string[]): OpeningStockPurposeItem | null {
  if (!record(value) || !exactKeys(value, ['mikroCode', 'amount', 'purpose', 'version', 'chosenByUserId', 'chosenAtUtc', 'accountId',
    'accountCode', 'status']) || !text(value.mikroCode) || !(value.amount === null || (typeof value.amount === 'string' && AMOUNT.test(value.amount)))
    || typeof value.version !== 'string' || !VERSION.test(value.version) || typeof value.status !== 'string' || !STATUSES.includes(value.status)
    || !(value.accountId === null || isReconciliationGuid(value.accountId))
    || !(value.accountCode === null || typeof value.accountCode === 'string')) return null
  // A chosen purpose carries its version, chooser and time; "0" is a code without one.
  const chosen = value.purpose !== null
  if (chosen ? !(typeof value.purpose === 'string' && purposes.includes(value.purpose)) || value.version === '0'
      || !isReconciliationGuid(value.chosenByUserId) || !instant(value.chosenAtUtc)
    : value.version !== '0' || value.chosenByUserId !== null || value.chosenAtUtc !== null) return null
  if ((value.status === 'PurposeMissing') === chosen || (value.status === 'Assigned') !== (value.accountId !== null)) return null
  return value as unknown as OpeningStockPurposeItem
}

export function decodeOpeningStockPurposeList(value: unknown): OpeningStockPurposeList | null {
  if (!record(value) || !exactKeys(value, ['purposes', 'items', 'unattributed']) || !Array.isArray(value.purposes)
    || !value.purposes.every(text) || value.purposes.length === 0 || !Array.isArray(value.items) || !Array.isArray(value.unattributed)) return null
  const purposes = value.purposes as string[]
  const items = value.items.map(item => decodeItem(item, purposes))
  if (items.some(item => item === null) || new Set(items.map(item => item!.mikroCode)).size !== items.length) return null
  if (!value.unattributed.every(position => record(position) && exactKeys(position, ['locationId', 'productId'])
    && isReconciliationGuid(position.locationId) && isReconciliationGuid(position.productId))) return null
  return { purposes, items: items as OpeningStockPurposeItem[], unattributed: value.unattributed as OpeningStockPurposeList['unattributed'] }
}

function decodeView(value: unknown): OpeningStockPurposeView | null {
  if (!record(value) || !exactKeys(value, ['mikroCode', 'purpose', 'version', 'chosenByUserId', 'chosenAtUtc']) || !text(value.mikroCode)
    || !text(value.purpose) || typeof value.version !== 'string' || !VERSION.test(value.version) || value.version === '0'
    || !isReconciliationGuid(value.chosenByUserId) || !instant(value.chosenAtUtc)) return null
  return value as unknown as OpeningStockPurposeView
}

export function decodeOpeningStockPurposeSetResult(value: unknown): readonly OpeningStockPurposeView[] | null {
  if (!record(value) || !exactKeys(value, ['items']) || !Array.isArray(value.items) || value.items.length === 0) return null
  const items = value.items.map(decodeView)
  return items.some(item => item === null) ? null : items as OpeningStockPurposeView[]
}
