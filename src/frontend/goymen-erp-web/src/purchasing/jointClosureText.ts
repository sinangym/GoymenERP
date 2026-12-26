import type { JointClosingLine, JointClosureItem, JointMaterial, JointOpenLine } from './jointClosureContract'

const amount = (value: string, unit: string | null) => `${value.replace('.', ',')}${unit === null ? '' : ` ${unit}`}`
/** ALS-D167: goods that will not come and the work bought for them. */
export const JOINT_CLOSURE_TEXT = {
  heading: 'Gelmeyecek malı ve işçiliğini kapat', subject: 'Birlikte kapatma',
  intro: 'Malın gelmeyen kısmı ile onun için sipariş edilen işçiliğin yapılmayan kısmı birlikte kapanır. Teslim alınan mal yerinde kalır, stok hareketi oluşmaz; yapılmış işçiliğin faturası sonradan da eşleşir.',
  goods: 'Gelmeyecek mal', services: 'Yapılmayacak işçilik', noGoods: 'Mal satırı kapatılmayacak', nothingOpen: 'Kapatılacak açık satır yok.',
  suggested: 'Siparişte açık tek mal ve tek işçilik satırı olduğu için ikisi de seçili geldi.',
  choose: 'Siparişte birden çok açık satır var. Birbirine bağlı olanları siz seçin.',
  limits: 'Bir istekte tek mal satırı kapanır. İki mal satırı aynı işçilik satırına bağlıysa ikisi tek adımda birlikte kapatılamaz. Kapanan satır yeniden açılamaz.',
  waiting: 'Belgesi onay bekliyor; onaylanmadan kapatılamaz.',
  noLinked: 'Bu satıra bağlı açık satır yok; diğer tarafın kalanı beklenmeye devam edecek.',
  invalidLines: 'Kapatılacak satırı seçin.', invalidLink: 'Diğer tarafta açık satır var. Bağlı olanı seçin ya da bağlı satır olmadığını işaretleyin.', invalidReason: 'Gerekçe yazın.',
  preview: 'Kapanacaklar', columns: { line: 'Satır', ordered: 'Sipariş', accepted: 'Gerçekleşen', closing: 'Kapanacak' },
  reason: 'Gerekçe', request: 'Onaya gönder', approvalNeeded: 'Kapatmayı başka bir kişi onaylar. Onaya kadar hiçbir satır kapanmaz.',
  pending: 'Onay bekleyen kapatma', statedNoLink: 'İsteyen kişi, kapanan satıra bağlı açık satır olmadığını belirtti.',
  changed: 'İstekten sonra sipariş revize edildi ya da satırların miktarı değişti; bu istek onaylanamaz. Reddedip siparişin son haliyle yeniden isteyin.',
  otherPerson: 'Bu kapatmayı, isteği kaydeden kişiden başka ve sipariş kapatma yetkisi olan biri onaylar.',
  approve: 'Kapatmayı onayla', refuse: 'Reddet veya geri çek', note: 'Onay notu veya ret gerekçesi',
  history: 'Önceki kapatma istekleri', time: (value: string) => new Date(value).toLocaleString('tr-TR'),
  materialHeading: (document: string) => `${document}: fasoncudan dönmemiş malzeme var. Dönene kadar iki taraf da açık kalır.`,
  materialUnknown: (document: string) => `${document}: fasoncuda malzeme olup olmadığı şu anda öğrenilemiyor. Bilinene kadar iki taraf da açık kalır.`,
  firm: 'Fasoncu', otherFirm: 'siparişin tedarikçisinden farklı bir firma', openFirm: 'Fasoncunun kartını aç',
  sending: 'Kaydediliyor…', unknown: 'İşlemin sonucu kesinleşmedi. Yeni işlem başlatmayın; aynı işlemin sonucunu yeniden doğrulayın.', retry: 'Aynı işlemi doğrula',
  requested: 'Kapatma isteği onaya gönderildi.', approved: 'Satırlar kapatıldı.', refused: 'Kapatma isteği reddedildi.',
  conflict: 'Kayıt değişti. Güncel bilgiyi okuyup yeniden deneyin.', rejected: 'İşlem kabul edilmedi. Seçiminizi, gerekçeyi ve yetkinizi kontrol edin.',
} as const
export const JOINT_CLOSURE_STATE: Readonly<Record<JointClosureItem['state'], string>> = { Requested: 'Onay bekliyor', Approved: 'Onaylandı, satırlar kapandı', Refused: 'Reddedildi' }
export const jointClosureLineText = (line: JointOpenLine | JointClosingLine): string =>
  line.serviceOrderId === null ? `Sipariş satırı ${line.lineNo}` : `${line.documentNumber} — ${line.name}`
export const jointClosureAmount = (value: string, line: JointOpenLine | JointClosingLine): string => amount(value, line.unitCode)
export const jointClosureOpenText = (line: JointOpenLine): string =>
  `${jointClosureLineText(line)}: sipariş ${jointClosureAmount(line.ordered, line)}, gerçekleşen ${jointClosureAmount(line.accepted, line)}, kalan ${jointClosureAmount(line.remaining, line)}`
/** Where the goods are and what has to be done before the lines can close. */
export const JOINT_MATERIAL_PLACE: Readonly<Record<JointMaterial['place'], { readonly where: string; readonly action: string }>> = {
  AtSubcontractor: { where: 'fasoncuda', action: 'İade transferi yapın ya da fasonda tüketildiğini kaydedin.' },
  OnTheWayOut: { where: 'fasoncuya gidiyor', action: 'Fasoncunun teslim aldığını kaydedin.' },
  OnTheWayBack: { where: 'fasoncudan dönüyor', action: 'Dönen malı kabul edin.' },
}
export const jointMaterialText = (item: JointMaterial): string =>
  `${item.labelCode}, ${item.quantityKg === null ? 'kilosu bilinmiyor' : amount(item.quantityKg, 'kg')}, ${JOINT_MATERIAL_PLACE[item.place].where}. ${JOINT_MATERIAL_PLACE[item.place].action}`
  + (item.sharedWithOtherSource === true ? ' Bu etikette başka alıştan mal da var.' : '')
export const JOINT_CLOSURE_PROBLEM: Readonly<Record<string, string>> = {
  purchasing_joint_closure_line_not_open: 'Seçilen satırın kapatılacak kalanı yok ya da belgesi onay bekliyor.',
  purchasing_joint_closure_other_side_open: JOINT_CLOSURE_TEXT.invalidLink, purchasing_joint_closure_nothing_selected: JOINT_CLOSURE_TEXT.invalidLines,
  purchasing_joint_closure_pending: 'Bu siparişte onay bekleyen bir kapatma isteği var. Önce o sonuçlanmalı.',
  purchasing_joint_closure_not_pending: 'Bu kapatma isteği daha önce sonuçlandı.', purchasing_joint_closure_balance_changed: JOINT_CLOSURE_TEXT.changed,
  purchasing_joint_closure_same_person: 'İsteği kaydeden kişi onaylayamaz; başka bir yetkili onaylamalı.',
  purchasing_joint_closure_material_unreturned: 'Fasoncudan dönmemiş malzeme var. Malzeme dönmeden ya da tüketimi kaydedilmeden satırlar kapanmaz.',
  purchasing_line_has_allocations: 'Gelecek mal başka bir işe ayrılmış. Önce ayırmayı kaldırın.',
  purchasing_order_receipt_pending: 'Bu siparişte onay bekleyen mal kabul var. Önce kabulü onaylayın ya da reddedin.',
}
