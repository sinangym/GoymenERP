/**
 * Menü dilimi 6a (Sinan, 8 Aralık 2026, #1189 SINAN-CEVAP 7531741765): Çalışma Merkezi draws "Onaylarım", "Görevlerim"
 * and "Bildirimlerim" as sidebar entries. They are NOT capabilities: each is drawn exactly when the route it opens
 * would open for the actor, by the very capability set that route's gate uses. No capability or grant is new.
 */
import { WORK_MY_TASKS_CAPABILITIES } from './capabilities'
import { MY_TASKS_ROUTE } from './collaborationContract'
import { NOTIFICATIONS_ROUTE } from './notificationContract'
import { WORK_INBOX_CAPABILITIES } from './workInboxKinds'
import { WORK_APPROVALS_CAPABILITIES, WORK_ROUTE } from './workText'

/** The one Work inbox (`/onaylarim/kuyruk`) opens for any connected source's or inbox kind's approve capability. */
export const WORK_QUEUE_CAPABILITIES: readonly string[] = [...new Set([...WORK_APPROVALS_CAPABILITIES, ...WORK_INBOX_CAPABILITIES])]

export const WORK_NAV_PATH = {
  approvals: WORK_ROUTE.queue,
  tasks: MY_TASKS_ROUTE,
  notifications: NOTIFICATIONS_ROUTE,
} as const

export { WORK_MY_TASKS_CAPABILITIES }
