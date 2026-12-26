import { readJson, send, noBody, type CommandContext } from './discountLimitApi'
import { ADVANCE_POLICY_PATH, decodeAdvancePolicy, type RecordAdvancePolicyBody } from './employeeAdvancePolicyContract'
export const fetchAdvancePolicy = (company: string, signal?: AbortSignal) => readJson(ADVANCE_POLICY_PATH, company, (raw) => decodeAdvancePolicy(raw, company), signal)
export const recordAdvancePolicy = (context: CommandContext, body: RecordAdvancePolicyBody) => send('POST', `${ADVANCE_POLICY_PATH}/versions`, context, body, 204, noBody)
