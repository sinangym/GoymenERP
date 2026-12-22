import { readJson, send, noBody, type CommandContext } from './discountLimitApi'
import { WEIGHING_DIFFERENCE_POLICY_PATH as path, decodeWeighingDifferencePolicy, type PublishWeighingDifferencePolicyBody } from './weighingDifferencePolicyContract'
export const fetchWeighingDifferencePolicy = (company: string, signal?: AbortSignal) => readJson(path, company, (raw) => decodeWeighingDifferencePolicy(raw, company), signal)
export const publishWeighingDifferencePolicy = (context: CommandContext, body: PublishWeighingDifferencePolicyBody) => send('POST', `${path}/publish`, context, body, 204, noBody)
