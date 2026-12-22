import { readJson, send, noBody, type CommandContext } from './discountLimitApi'
import { GOODS_RECEIPT_OVERDELIVERY_POLICY_PATH as path, decodeGoodsReceiptOverdeliveryPolicy, type PublishGoodsReceiptOverdeliveryPolicyBody } from './goodsReceiptOverdeliveryPolicyContract'
export const fetchGoodsReceiptOverdeliveryPolicy = (company: string, signal?: AbortSignal) => readJson(path, company, (raw) => decodeGoodsReceiptOverdeliveryPolicy(raw, company), signal)
export const publishGoodsReceiptOverdeliveryPolicy = (context: CommandContext, body: PublishGoodsReceiptOverdeliveryPolicyBody) => send('POST', `${path}/publish`, context, body, 204, noBody)
