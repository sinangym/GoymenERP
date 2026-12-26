import { noBody, readJson, send, type CommandContext } from './discountLimitApi'
import {
  FINANCE_OPENING_LATE_TRANSFER_PATH, decodeFinanceOpeningLateTransfer, type RecordFinanceOpeningLateTransferBody,
} from './financeOpeningLateTransferContract'

export const fetchFinanceOpeningLateTransfer = (company: string, signal?: AbortSignal) =>
  readJson(FINANCE_OPENING_LATE_TRANSFER_PATH, company, (raw) => decodeFinanceOpeningLateTransfer(raw, company), signal)

export const recordFinanceOpeningLateTransfer = (context: CommandContext, body: RecordFinanceOpeningLateTransferBody) =>
  send('POST', `${FINANCE_OPENING_LATE_TRANSFER_PATH}/versions`, context, body, 204, noBody)
