/** D-05 "Onaylarım" — the user-facing words, paths and connected sources of the approval inbox. */

import { OFFICIAL_INVOICE_IMPORT_APPROVALS_ROUTE } from '../finance/officialInvoiceImportRoutes'
import {
  INVENTORY_STOCK_COUNT_APPROVE_CAPABILITY,
  INVENTORY_STOCK_POSITIONS_CAPABILITY,
  INVENTORY_STOCK_SCRAP_APPROVE_CAPABILITY,
} from '../inventory/capabilities'
import { inventoryLabelDetailPath } from '../inventory/labelDetailRoute'
import { formatKg } from '../inventory/stockPositionText'
import { SALES_CAPABILITY, salesApprovalPath, salesDetailPath } from '../sales/capabilities'
import { CAPABILITY } from '../shell/capabilities'
import {
  FINANCE_OFFICIAL_INVOICE_IMPORT_KIND,
  INVENTORY_STOCK_COUNT_KIND,
  INVENTORY_STOCK_SCRAP_KIND,
  SALES_ORDER_DRAFT_KIND,
  type ApprovalItem,
  type ApprovalKind,
} from './approvalInboxContract'
import { ACCOUNTING_CAPABILITY } from '../accounting/capabilities'
import { GM_JOURNAL_REVERSAL_KIND, GM_NORMAL_JOURNAL_DRAFT_KIND } from './gmJournalDecisionContract'
import { GM_JOURNAL_TEXT } from './gmJournalText'

export const WORK_ROUTE = {
  approvals: '/onaylarim',
  approvalDetail: '/onaylarim/:kind/:approvalId',
  /** B-25: every connected source's pending approvals in one list, oldest first. */
  queue: '/onaylarim/kuyruk',
} as const

/** The inbox's `?kaynak=` member: which connected source the list shows (kept in the address for Back/Forward). */
export const SOURCE_PARAM = 'kaynak'

export const approvalDetailRoute = (kind: string, approvalId: string) =>
  `${WORK_ROUTE.approvals}/${encodeURIComponent(kind)}/${encodeURIComponent(approvalId)}`

/**
 * A connected native approval source. Each is shown only to an actor the server grants the owner's OWN approve
 * capability; there is no shared inbox permission. Its records open on the owner's own screen, which reads the record
 * afresh and owns every decision.
 */
export interface ApprovalSource {
  readonly kind: ApprovalKind
  /** The owner's native approve capability: the source is listed only with it. */
  readonly capability: string
  /** The capability of the owner's screen the native link opens (that route's own gate). */
  readonly nativeCapability: string
  readonly token: string
  readonly label: string
  readonly kindText: string
  readonly caption: string
  readonly subject: string
  readonly detailHeading: string
  readonly openNative: string
  /** The owner's own screen for this exact record: built only from the verified item the read returned. */
  readonly nativePath: (item: ApprovalItem) => string
  /**
   * The owner module's own approval queue showing this same record (SAT-D243: one record, two views), when the owner
   * has one. Drawn only with that queue route's own capability; built only from the verified item.
   */
  readonly queue?: {
    readonly capability: string
    readonly label: string
    readonly path: (item: ApprovalItem) => string
  }
}

export const FINANCE_SOURCE: ApprovalSource = {
  kind: FINANCE_OFFICIAL_INVOICE_IMPORT_KIND,
  capability: CAPABILITY.financeOfficialInvoiceImportApprove,
  nativeCapability: CAPABILITY.financeOfficialInvoiceImportApprove,
  token: 'finans',
  label: 'Finans',
  kindText: 'Finans · Resmî fatura aktarımı',
  caption: 'Onayınızı bekleyen Finans kayıtları',
  subject: 'bekleyen Finans onayları',
  detailHeading: 'Resmî fatura aktarım onayı',
  openNative: 'Finans onay ekranında aç',
  // #640 reopens Finance's own approval screen on this record from `?approvalId=`.
  nativePath: (item) =>
    `${OFFICIAL_INVOICE_IMPORT_APPROVALS_ROUTE}?${new URLSearchParams({ approvalId: item.approvalId }).toString()}`,
}

export const SALES_SOURCE: ApprovalSource = {
  kind: SALES_ORDER_DRAFT_KIND,
  capability: SALES_CAPABILITY.ordersApprove,
  nativeCapability: SALES_CAPABILITY.draftsDetail,
  token: 'satis',
  label: 'Satış',
  kindText: 'Satış · Sipariş taslağı iç onayı',
  caption: 'İç onayınızı bekleyen satış sipariş taslakları',
  subject: 'iç onay bekleyen satış taslakları',
  detailHeading: 'Satış sipariş taslağı iç onayı',
  openNative: 'Satış siparişinde aç',
  nativePath: (item) => salesDetailPath(item.approvalId),
  // SAT-D243: the same approval is also shown on S-06 `/satis/onaylar`, gated there by this same approve capability.
  queue: {
    capability: SALES_CAPABILITY.ordersApprove,
    label: 'Satış Onayları\'nda aç',
    path: (item) => salesApprovalPath(item.approvalId),
  },
}

/**
 * Inventory (#667): a count or a scrap is decided on the label's own screen, so the native link is the label —
 * `/stok/etiket/{labelId}`, the route the stock-positions capability already gates — never a Work command. An item of
 * another kind has no label; its link then stays on the inbox itself.
 */
const inventoryLabelPath = (item: ApprovalItem): string =>
  item.kind === INVENTORY_STOCK_COUNT_KIND || item.kind === INVENTORY_STOCK_SCRAP_KIND
    ? inventoryLabelDetailPath(item.labelId)
    : WORK_ROUTE.approvals

export const INVENTORY_STOCK_COUNT_SOURCE: ApprovalSource = {
  kind: INVENTORY_STOCK_COUNT_KIND,
  capability: INVENTORY_STOCK_COUNT_APPROVE_CAPABILITY,
  nativeCapability: INVENTORY_STOCK_POSITIONS_CAPABILITY,
  token: 'stok-sayim',
  label: 'Stok sayım farkı',
  kindText: 'Stok · Sayım farkı onayı',
  caption: 'Onayınızı bekleyen stok sayım farkları',
  subject: 'onay bekleyen stok sayım farkları',
  detailHeading: 'Stok sayım farkı onayı',
  openNative: 'Etiket ekranında aç',
  nativePath: inventoryLabelPath,
}

export const INVENTORY_STOCK_SCRAP_SOURCE: ApprovalSource = {
  kind: INVENTORY_STOCK_SCRAP_KIND,
  capability: INVENTORY_STOCK_SCRAP_APPROVE_CAPABILITY,
  nativeCapability: INVENTORY_STOCK_POSITIONS_CAPABILITY,
  token: 'stok-hurda',
  label: 'Stok hurda çıkışı',
  kindText: 'Stok · Hurda çıkışı onayı',
  caption: 'Onayınızı bekleyen stok hurda çıkışları',
  subject: 'onay bekleyen stok hurda çıkışları',
  detailHeading: 'Stok hurda çıkışı onayı',
  openNative: 'Etiket ekranında aç',
  nativePath: inventoryLabelPath,
}

/** Every connected source, in the order the inbox offers them. */
/**
 * WRK-03 (KLN-D129, KLN-D136): the two General Manager journal kinds, listed with the existing General Manager capability
 * (accounting.journal.gm-approve) and decided on the row. The row link is the item's own verified link: the GM reversal
 * screen (same capability) or the normal draft's detail (its own detail capability).
 */
const gmJournalLink = (item: ApprovalItem): string =>
  item.kind === GM_JOURNAL_REVERSAL_KIND || item.kind === GM_NORMAL_JOURNAL_DRAFT_KIND ? item.link : WORK_ROUTE.approvals

export const GM_JOURNAL_REVERSAL_SOURCE: ApprovalSource = {
  kind: GM_JOURNAL_REVERSAL_KIND,
  capability: ACCOUNTING_CAPABILITY.journalReversalGeneralManager,
  nativeCapability: ACCOUNTING_CAPABILITY.journalReversalGeneralManager,
  token: 'genel-mudur-ters-kayit',
  label: GM_JOURNAL_TEXT.reversalLabel,
  kindText: GM_JOURNAL_TEXT.reversalKindText,
  caption: GM_JOURNAL_TEXT.reversalCaption,
  subject: GM_JOURNAL_TEXT.reversalSubject,
  detailHeading: GM_JOURNAL_TEXT.reversalDetailHeading,
  openNative: GM_JOURNAL_TEXT.openReversals,
  nativePath: gmJournalLink,
}

export const GM_NORMAL_JOURNAL_DRAFT_SOURCE: ApprovalSource = {
  kind: GM_NORMAL_JOURNAL_DRAFT_KIND,
  capability: ACCOUNTING_CAPABILITY.journalReversalGeneralManager,
  nativeCapability: ACCOUNTING_CAPABILITY.normalDraftDetail,
  token: 'genel-mudur-normal-fis',
  label: GM_JOURNAL_TEXT.draftLabel,
  kindText: GM_JOURNAL_TEXT.draftKindText,
  caption: GM_JOURNAL_TEXT.draftCaption,
  subject: GM_JOURNAL_TEXT.draftSubject,
  detailHeading: GM_JOURNAL_TEXT.draftDetailHeading,
  openNative: GM_JOURNAL_TEXT.openDraft,
  nativePath: gmJournalLink,
}

export const APPROVAL_SOURCES: readonly ApprovalSource[] = [
  FINANCE_SOURCE, SALES_SOURCE, INVENTORY_STOCK_COUNT_SOURCE, INVENTORY_STOCK_SCRAP_SOURCE,
  GM_JOURNAL_REVERSAL_SOURCE, GM_NORMAL_JOURNAL_DRAFT_SOURCE,
]

/** "A", "A ve B", "A, B ve C": the Turkish list the home entry and the scope sentence read. */
export function joinLabels(labels: readonly string[]): string {
  return labels.length <= 1 ? labels.join('') : `${labels.slice(0, -1).join(', ')} ve ${labels[labels.length - 1]}`
}

/** The capabilities any one of which opens the inbox (each the owner's own; none is new). */
export const WORK_APPROVALS_CAPABILITIES: readonly string[] = APPROVAL_SOURCES.map((source) => source.capability)

export const sourceOfKind = (kind: string): ApprovalSource | null =>
  APPROVAL_SOURCES.find((source) => source.kind === kind) ?? null

export const APPROVALS_TEXT = {
  heading: 'Onaylarım',
  /** The inbox's honest scope: exactly the connected sources; nothing else is presented as connected. */
  pilotScope:
    'Bu listeye bağlı kaynaklar: Finans — resmî fatura aktarım onayları; Satış — sipariş taslağı iç onayları; Stok — sayım farkı ve hurda çıkışı onayları; Muhasebe — Genel Müdür fiş onayları. Diğer modüllerin onayları henüz bağlanmadı.',
  /** The approval is never given here. */
  nativeOnly:
    'Onay bu ekrandan verilmez; kaydın kendi modül ekranında, o modülün kendi yetki, kişi ayrılığı ve sürüm kurallarıyla verilir. Tek istisna Genel Müdür fiş onaylarıdır: satırda verilir ve sunucu aynı kuralları yeniden denetler.',
  sources: 'Onay kaynağı',
  kind: 'Onay türü',
  kindFinanceOfficialInvoiceImport: FINANCE_SOURCE.kindText,
  kindSalesOrderDraft: SALES_SOURCE.kindText,
  caption: FINANCE_SOURCE.caption,
  submittedBy: 'Gönderen',
  submittedAt: 'Gönderim',
  itemCount: 'Kalem',
  documentNo: 'Belge no',
  revision: 'Revizyon',
  version: 'Kayıt sürümü',
  ownDraft: 'Not',
  /** `isOwnDraft` is a fact; what it means for approval is the Sales screen's own rule. */
  ownDraftYes: 'Taslağı siz oluşturdunuz',
  record: 'Kayıt',
  openDetail: 'Ayrıntı',
  openNative: FINANCE_SOURCE.openNative,
  openNativeSales: SALES_SOURCE.openNative,
  loadMore: 'Daha fazla göster',
  loadingMore: 'Yükleniyor…',
  end: 'Listenin sonu.',
  /** Only for a failure that is temporary: the rows already shown were verified and stay. */
  nextPageFailed: 'Sonraki sayfa şu anda alınamadı. Gösterilen satırlar geçerli; aynı sayfayı yeniden deneyebilirsiniz.',
  /** Any other next-page answer closes the list: nothing of it is shown as the current result any more. */
  listClosed: 'Sonraki sayfa doğrulanamadı veya bu oturumla okunamadı; liste kapatıldı. Güncel liste için baştan yükleyin.',
  restart: 'Listeyi baştan yükle',
  subject: FINANCE_SOURCE.subject,
  detailSubject: 'onay kaydı',
  backToList: 'Onaylarım',
  detailHeading: FINANCE_SOURCE.detailHeading,
  detailHeadingSales: SALES_SOURCE.detailHeading,
  /** Inventory facts, in the label screen's own words. */
  labelCode: 'Etiket kodu',
  labelVersion: 'Etiket sürümü',
  bookKg: 'Defter (kg)',
  countedKg: 'Sayılan (kg)',
  differenceKg: 'Fark (kg)',
  scrapKg: 'Hurda (kg)',
  remainingKg: 'Kalan (kg)',
  /** A scrap list holds kilogram and piece/metre labels side by side: the headings carry no unit, each value its own. */
  scrapBook: 'Defter',
  scrapQuantity: 'Hurda',
  scrapRemaining: 'Kalan',
  unitKg: 'kg',
  /** One item of the list this screen cannot read: no fact and no decision is drawn for it (the others stay usable). */
  unreadableRow: 'Bu kayıt okunamadı; kaydın kendi ekranından açın.',
  reason: 'Gerekçe',
  block: 'Blokaj',
  blockFree: 'Serbest',
  blockBlocked: 'Bloklu',
  owner: 'Mal sahibi',
  custodian: 'Malı tutan',
  status: 'Durum',
  statusPending: 'Onay bekliyor',
  templateVersion: 'Şablon sürümü',
  batchVersion: 'Aktarım sürümü',
  /** Home entry point. */
  homeHeading: 'Onaylarım',
  homeText: (labels: readonly string[]) => `Onayınızı bekleyen kayıtlar: ${joinLabels(labels)}.`,
  homeLink: 'Bekleyen onaylarımı aç',
  /** W1-A: the home entry's link to the Work inbox's "Benden karar bekleyen" view. */
  homeInboxLink: 'İş kutusunu aç (benden karar bekleyen)',
} as const

/** B-25 Work queue — the words of the one-list view (`WORK_ROUTE.queue`). */
export const WORK_QUEUE_TEXT = {
  heading: 'Onay kuyruğu',
  /** The queue's honest scope: it lists, the owner decides. */
  scope:
    'Onayınızı bekleyen kayıtlar, bağlı bütün kaynaklardan tek listede, en eskisi önce gösterilir. Her kaynak yalnız kendi yetkinizle okunur.',
  nativeOnly: APPROVALS_TEXT.nativeOnly,
  caption: 'Onayınızı bekleyen kayıtlar (en eskisi önce)',
  subject: 'bekleyen onaylar',
  kind: 'Onay türü',
  module: 'Modül',
  createdAt: 'Gönderim',
  open: 'Aç',
  openLabel: (kindText: string) => `${kindText} kaydını aç`,
  /** A source that answered nothing usable: its records are not shown, the others are. */
  unavailable: (labels: readonly string[]) =>
    `Şu kaynaklar şu anda okunamadı, kayıtları listede yok: ${joinLabels(labels)}.`,
  /** A source holds more than the queue shows; its own list has them all. */
  hasMore: (labels: readonly string[]) =>
    `Şu kaynaklarda listede gösterilenden fazla bekleyen kayıt var; tamamı kaynağın kendi listesinde: ${joinLabels(labels)}.`,
  /** No item, but a source could not be read: not "nothing is pending". */
  emptyReadable: 'Okunabilen kaynaklarda bekleyen kayıt yok.',
  backToInbox: 'Onaylarım',
  /** The inbox's and the home entry's link to the queue. */
  openQueue: 'Tüm bekleyenleri tek listede gör',
} as const

/** The module names the queue shows; any other module is shown by its own technical name. */
export const WORK_QUEUE_MODULE_TEXT: Readonly<Record<string, string>> = {
  finance: 'Finans',
  sales: 'Satış',
  inventory: 'Stok',
  purchasing: 'Satın alma',
  manufacturing: 'Üretim',
  logistics: 'Lojistik',
  accounting: 'Muhasebe',
}

export const APPROVAL_KIND_TEXT: Readonly<Record<string, string>> = Object.fromEntries(
  APPROVAL_SOURCES.map((source) => [source.kind, source.kindText]),
)

/** The same reading as the other modules' instants: Turkish medium date, short time. */
export function formatInstant(value: string): string {
  const parsed = new Date(value)
  return Number.isNaN(parsed.getTime())
    ? value
    : parsed.toLocaleString('tr-TR', { dateStyle: 'medium', timeStyle: 'short' })
}

/**
 * A stock-count difference as the label screen says it: the producer's exact signed kilograms in Turkish digits, with
 * the sign kept visible both ways (a shortage "-3", a surplus "+3"). Nothing is rounded or recomputed.
 */
export function formatSignedKg(value: string): string {
  return value.startsWith('-') ? `-${formatKg(value.slice(1))}` : `+${formatKg(value)}`
}
