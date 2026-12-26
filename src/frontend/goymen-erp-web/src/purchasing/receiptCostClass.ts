/**
 * URT-D128: what the person receiving our own goods says they are for. The codes are the backend's `PurchaseReceiptCostClassV1`
 * (pinned by `receiptCostClass.test.tsx`); not picked is the ABSENCE of the member — never null, never "" and never a guess.
 */
export const RECEIPT_COST_CLASS_TEXT = {
  Trade: 'Satmak için (ticari mal)',
  Production: 'Üretimde kullanmak için',
} as const
export type ReceiptCostClass = keyof typeof RECEIPT_COST_CLASS_TEXT
export const RECEIPT_COST_CLASSES = Object.keys(RECEIPT_COST_CLASS_TEXT) as readonly ReceiptCostClass[]

export const RECEIPT_COST_CLASS_LABEL = 'Maliyet sınıfı'
export const RECEIPT_COST_CLASS_AT_RECEIPT = 'Kabulde seçilen maliyet sınıfı'
export const RECEIPT_COST_CLASS_NOT_PICKED = 'Maliyet sınıfı seçilmedi'
export const RECEIPT_COST_CLASS_WARNING = 'Maliyet sınıfı seçilmedi. Mal yine kabul edilir; maliyeti, sınıfı seçilene kadar bekler.'
export const RECEIPT_COST_CLASS_CORRECTION = 'Yeni etiket, eski etiketin maliyet sınıfını taşır; burada yeniden seçilmez.'

/** The server's refusal while the stock side cannot store a class yet: nothing was received. */
export const COST_CLASS_UNAVAILABLE = 'purchasing_receipt_cost_class_unavailable'
export const COST_CLASS_UNAVAILABLE_TEXT =
  'Maliyet sınıfı bu kurulumda henüz kaydedilemiyor. Mal kabul edilmedi; sınıfı “seçilmedi” bırakıp yeniden kaydedin.'
/** The same refusal at an approval: the approver cannot pick another class, only the enterer can. */
export const COST_CLASS_UNAVAILABLE_AT_APPROVAL_TEXT =
  'Bu mal kabulde maliyet sınıfı seçilmiş; bu kurulumda henüz kaydedilemiyor. Onay verilmedi, mal stoğa girmedi. Kabulü gerekçeyle reddedin; girişi yapan kişi sınıfı “seçilmedi” bırakıp yeniden göndersin.'

export const isReceiptCostClass = (value: unknown): value is ReceiptCostClass =>
  typeof value === 'string' && (RECEIPT_COST_CLASSES as readonly string[]).includes(value)
/** True when an object leaves the class out or names one of the two; `null`, "" and every other text are refused. */
export const costClassAbsentOrKnown = (value: Readonly<Record<string, unknown>>): boolean =>
  !Object.hasOwn(value, 'costClass') || isReceiptCostClass(value.costClass)
export const receiptCostClassText = (value: ReceiptCostClass | undefined): string =>
  value === undefined ? RECEIPT_COST_CLASS_NOT_PICKED : RECEIPT_COST_CLASS_TEXT[value]
