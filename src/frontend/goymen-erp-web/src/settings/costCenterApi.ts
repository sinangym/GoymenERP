/**
 * İP-15 / FNS-D145 client — reads the company's cost centers and adds or versions one through the shared Settings transport
 * (`readJson` / `send`). The writes are 204: reaching the exact status IS the answer, and the screen reads the list again.
 */

import type { ViewOutcome } from '../shell/uiState'
import { noBody, readJson, send, type CommandContext, type CommandOutcome } from './discountLimitApi'
import {
  COST_CENTERS_PATH,
  costCenterVersionsPath,
  decodeCostCenterListView,
  type CostCenterListView,
  type CreateCostCenterBody,
  type RecordCostCenterBody,
} from './costCenterContract'

export function fetchCostCenters(companyId: string, signal?: AbortSignal): Promise<ViewOutcome<CostCenterListView>> {
  return readJson(COST_CENTERS_PATH, companyId, decodeCostCenterListView, signal)
}

export function createCostCenter(
  context: CommandContext,
  body: CreateCostCenterBody,
  signal?: AbortSignal,
): Promise<CommandOutcome<true>> {
  return send<true>('POST', COST_CENTERS_PATH, context, body, 204, noBody, signal)
}

export function recordCostCenterVersion(
  context: CommandContext,
  costCenterId: string,
  body: RecordCostCenterBody,
  signal?: AbortSignal,
): Promise<CommandOutcome<true>> {
  return send<true>('POST', costCenterVersionsPath(costCenterId), context, body, 204, noBody, signal)
}
