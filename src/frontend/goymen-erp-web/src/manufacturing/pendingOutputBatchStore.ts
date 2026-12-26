/** The one outstanding list of outputs of an order screen, with the form it was sent from, so a remount shows both again. */
import type { FactUnknown } from './commandApi'
import type { OutputBatchSnapshot } from './contract'
import type { OutputBatchForm } from './outputBatchForm'
import { createPendingAttemptStore } from './pendingAttemptStore'

export interface PendingOutputBatch {
  readonly snapshot: OutputBatchSnapshot
  readonly form: OutputBatchForm
  /** The last unknown outcome; an attempt still in flight when the section unmounted reads as aborted. */
  readonly unknown: FactUnknown
}

const store = createPendingAttemptStore<PendingOutputBatch>()

export const recallPendingOutputBatch = store.recall
export const reservePendingOutputBatch = store.reserve
export const releasePendingOutputBatch = store.release
/** Test isolation only. */
export const clearPendingOutputBatches = store.clear
