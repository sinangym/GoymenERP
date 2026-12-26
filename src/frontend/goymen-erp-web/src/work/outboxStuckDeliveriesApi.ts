/** AG-064 transport: the shared `readJson` for the list and Work's `postWorkCommand` for the requeue (Idempotency-Key per attempt). */

import { readJson, type CommandOutcome } from '../settings/discountLimitApi'
import type { ViewOutcome } from '../shell/uiState'
import { postWorkCommand } from './collaborationApi'
import {
  STUCK_DELIVERIES_PATH, STUCK_DELIVERIES_REQUEUE_PATH, decodeRequeuedDelivery, decodeStuckDeliveryPage,
  type RequeueStuckDelivery, type StuckDelivery, type StuckDeliveryPage,
} from './outboxStuckDeliveriesContract'

export const fetchStuckDeliveries = (companyId: string, skip: number, pageSize: number, signal?: AbortSignal): Promise<ViewOutcome<StuckDeliveryPage>> =>
  readJson(`${STUCK_DELIVERIES_PATH}?skip=${skip}&pageSize=${pageSize}`, companyId, (raw) => decodeStuckDeliveryPage(raw, companyId, skip), signal)

export async function requeueStuckDelivery(companyId: string, body: RequeueStuckDelivery, key: string): Promise<CommandOutcome<StuckDelivery>> {
  const answer = await postWorkCommand(STUCK_DELIVERIES_REQUEUE_PATH, companyId, key, body, 200,
    (raw) => decodeRequeuedDelivery(raw, body))
  return answer.type !== 'refused' ? answer : { ...answer, companyId: null, groupCode: null }
}
