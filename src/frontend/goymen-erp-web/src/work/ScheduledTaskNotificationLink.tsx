import { Link } from 'react-router'
import { AI_PANEL_CAPABILITY } from '../ai/aiCapabilities'
import { useShellState } from '../shell/shellContext'
import { hasCapability } from '../shell/shellState'
import { WORK_INBOX_CAPABILITIES } from './workInboxKinds'
import { WORK_APPROVALS_CAPABILITIES, WORK_ROUTE } from './workText'
import { NOTIFICATION_TEXT as T } from './notificationText'

/** Existing queue contains the scheduled-task panel. A notice never grants its route or AI permission. */
export function ScheduledTaskNotificationLink() {
  const shell = useShellState()
  const canOpenQueue = [...WORK_APPROVALS_CAPABILITIES, ...WORK_INBOX_CAPABILITIES].some(capability => hasCapability(shell, capability))
  return hasCapability(shell, AI_PANEL_CAPABILITY) && canOpenQueue
    ? <Link to={WORK_ROUTE.queue}>{T.openScheduledTasks}</Link> : null
}
