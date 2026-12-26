import { formatDecimalTextTr } from '../finance/decimalText'
import { OUTPUT_ACCOUNT_CLASS_LABEL, OUTPUT_CLASS_LABEL } from '../manufacturing/manufacturingText'
import type { ManufacturingProcess } from '../settings/manufacturingProfileContract'
import { manufacturingProcessLabel } from '../settings/manufacturingProfileText'
import type { ProcessingAccountClass, ProcessingCost, ProcessingDone, ProcessingOutputClass, ProcessingServiceSplit, ProcessingStatus } from './subcontractProcessingApi'

const tr = (wire: string) => formatDecimalTextTr(wire) ?? wire
const PREFIX = 'inventory_subcontract_processing_'
const REFUSALS: Readonly<Record<string, string>> = {
  [`${PREFIX}not_found`]: 'Bu dönüş kaydı bulunamadı. Listeyi yenileyin.',
  [`${PREFIX}kilograms_not_balanced`]: 'Kilolar tutmuyor. İşlenen malzeme; mamul, hurda ve firenin toplamına eşit olmalı. Kayıt yapılmadı.',
  [`${PREFIX}document_already_recorded`]: 'Bu belge numarasıyla bir dönüş zaten kayıtlı. Aynı dönüş ikinci kez kaydedilmedi.',
  [`${PREFIX}material_not_available`]: 'Seçilen etiket bu siparişle fasoncuda değil, başkasına ait ya da başka siparişin malıyla birleşmiş. Listeyi yenileyin.',
  [`${PREFIX}several_subcontractors`]: 'Seçilen etiketler farklı fasoncularda duruyor. Her fasoncunun dönüşünü ayrı kaydedin.',
  [`${PREFIX}material_not_enough`]: 'Fasoncuda bu kadar malzeme yok. Kiloyu veya adedi düzeltin.',
  [`${PREFIX}label_code_taken`]: 'Yazdığınız etiket kodu başka bir malda kullanılıyor. Yeni bir kod yazın.',
  [`${PREFIX}location_not_usable`]: 'Seçilen depo kullanılamıyor. Kendi etkin deponuzu seçin.',
  [`${PREFIX}product_not_usable`]: 'Seçilen ürün bu tarihte stoğa alınamıyor. Ürünü yeniden seçin.',
  [`${PREFIX}piece_count_required`]: 'Bu ürün adetle de izleniyor. Adedi yazın.',
  [`${PREFIX}state_conflict`]: 'Kayıt siz bakarken değişti. Listeyi yenileyin.',
  [`${PREFIX}same_person`]: 'Kaydı yapan kişi fireyi onaylayamaz. Başka bir yetkili onaylamalı.',
  [`${PREFIX}goods_used`]: 'Dönen mal taşınmış, ayrılmış, kullanılmış ya da satılmış. Kayıt geri alınamaz.',
  [`${PREFIX}cost_already_recorded`]: 'Bu dönüşe hizmet faturası bağlanmış.',
  [`${PREFIX}service_invoice_not_available`]: 'Seçilen fatura satırı kullanılamıyor: iptal edilmiş, daha önce işlenmiş ya da birden çok siparişi kapsıyor.',
  [`${PREFIX}material_cost_missing`]: 'Gönderilen malzemenin maliyeti henüz belli değil. Önce malzemenin alış maliyeti işlenmeli.',
  [`${PREFIX}scrap_price_missing`]: 'Dönüş ayının hurda fiyatı girilmemiş. Önce hurda fiyatını girin.',
  [`${PREFIX}cost_not_calculable`]: 'Bu rakamlarla maliyet hesaplanamıyor. Hurda fiyatını ve kiloları kontrol edin.',
  [`${PREFIX}goods_on_the_way`]: 'Dönen malın bir kısmı depolar arasında yolda. Mal varınca yeniden deneyin.',
  inventory_transfer_label_version_conflict: 'Etiket siz bakarken değişti. Listeyi yenileyin.',
  inventory_transfer_concurrent_change: 'Stok aynı anda değişti. Listeyi yenileyip yeniden deneyin.',
}

const splitParts = (split: ProcessingServiceSplit) => ([['Hizmetin stoktaki payı', split.inStockTl], ['Hizmetin satılan payı', split.soldTl],
  ['Hizmetin üretime giren payı', split.usedTl], ['Hizmetin hurda ve kayıp payı', split.otherTl]] as const)
  .filter(([, tl]) => /[1-9]/.test(tl)).map(([name, tl]) => `${name}: ${tr(tl)} TL`)

export const SUBCONTRACT_PROCESSING_TEXT = {
  heading: 'Fasondan işlenmiş dönüş',
  help: 'Fasoncuya giden malzeme başka bir mal olarak döndüyse (ör. kaplanmış sac) buradan kaydedin. İşlenmeden dönen mal transferle geri alınır.',
  subject: 'Fason dönüşü', waitingSubject: 'Onay bekleyen fireler', orderSubject: 'Fason siparişleri',
  waitingHeading: 'Fire onayı bekleyen dönüşler', waitingNone: 'Onay bekleyen fire yok.',
  noOrderRead: 'Fason siparişlerini görme yetkiniz yok. Dönüş kaydı için bu yetki gerekir.',
  order: 'Fason siparişi', choose: 'Seçin', noOrders: 'Onaylı fason siparişi yok.',
  otherGoods: 'Bu siparişte buradan işlenemeyen mal da var: müşteriye ait, yolda ya da başka siparişin malıyla birleşmiş.',
  materialHeading: 'İşlenen malzeme', materialCaption: 'Bu siparişle fasoncuda duran malzeme', materialNone: 'Bu siparişle fasoncuda duran malzemeniz yok.',
  label: 'Etiket', product: 'Ürün', there: 'Fasoncuda (kg)', used: 'İşlenen (kg)', pieces: 'Adet', wasUsed: (code: string) => `${code} işlendi`,
  usedOf: (code: string) => `${code} işlenen kg`, piecesOf: (code: string) => `${code} işlenen adet`,
  document: 'Fasoncunun belge no', process: 'Yapılan işlem', receivedOn: 'Dönüş tarihi', location: 'Giriş deposu',
  locationList: 'Depolar', locationEmpty: 'Depo bulunamadı.', listLoading: 'Liste okunuyor…', listFailed: 'Liste okunamadı. Yeniden arayın.',
  locationCount: (count: number) => `${count} depo listelendi`,
  outputs: 'Dönen mal', output: (index: number) => `${index + 1}. dönen mal`, outputClass: 'Tür',
  outputProduct: 'Ürün', productList: 'Ürünler', productEmpty: 'Ürün bulunamadı.', productCount: (count: number) => `${count} ürün listelendi`,
  productNeedsDate: 'Önce dönüş tarihini yazın.', labelCode: 'Yeni etiket kodu', weighedKg: 'Tartılan kg', heat: 'Döküm no', coil: 'Rulo no',
  accountClass: 'Maliyet sınıfı', accountClassNone: 'Sonra seçilecek', addOutput: 'Dönen mal ekle', removeOutput: 'Kaldır',
  loss: 'Fire (kg)', lossHelp: 'Yalnız dayanağı olan fireyi yazın; yoksa 0 yazın. Açıklanamayan eksiği kullanılan kilodan düşün: o malzeme fasoncuda açık kalır, ürünün maliyetine girmez.', lossReason: 'Firenin dayanağı',
  save: 'Dönüşü kaydet',
  headerRequired: 'Belge no, işlem, dönüş tarihi ve giriş deposunu doldurun.',
  materialRequired: 'En az bir malzeme seçip işlenen kiloyu yazın. Kilo ondalığı virgülle yazılır; “12.500” gibi yazım kabul edilmez.',
  outputRequired: (index: number) => `${index + 1}. dönen malda ürün, etiket kodu ve kiloyu kontrol edin. “12.500” gibi yazım kabul edilmez.`,
  piecesInvalid: 'Adet sıfırdan büyük tam sayı olmalı.', lossRequired: 'Fire kilosunu yazın; fire varsa dayanağını da yazın.',
  listCaption: 'Kayıtlı dönüşler', listNone: 'Bu siparişte kayıtlı dönüş yok.', input: 'Giren (kg)', good: 'Mamul (kg)', scrap: 'Hurda (kg)', lossColumn: 'Fire', status: 'Durum',
  cost: 'Maliyet', action: 'İşlem', costHidden: 'Maliyeti görme yetkiniz yok.',
  lossOf: (kg: string, percent: string) => `${tr(kg)} kg (%${tr(percent)})`, tolerance: (percent: string) => `Onaysız sınır: %${tr(percent)}`,
  reason: 'Gerekçe', approve: 'Fireyi onayla', reject: 'Reddet', reverse: 'Kaydı geri al', ownRecord: 'Bu kaydı siz yaptınız. Başka bir yetkili onaylamalı.',
  linkHeading: 'Hizmet faturasını dönüşe bağla',
  linkHelp: 'Tutar, seçilen dönüşlere dönen kiloya göre bölünür ve bir kez bağlanır. Stok maliyetine girmez, yanında ayrı gösterilir.',
  linkNoInvoice: 'Bu siparişin bağlanmamış hizmet faturası yok.', linkNoReturn: 'Hizmet bedeli bekleyen dönüş yok.',
  invoiceLine: (date: string, line: number, net: string) => `${date} tarihli fatura, ${line}. satır: ${tr(net)} TL`,
  invoiceShared: 'birden çok siparişi kapsıyor, işlenemez', returnChoice: (document: string, kg: string) => `${document} (${tr(kg)} kg)`,
  link: 'Dönüşe bağla', retry: 'Aynı kaydı yeniden gönder', leave: 'Bırak',
  about: (name: string) => `İlgili belge: ${name}.`,
  kg: tr,
  processName: (process: ManufacturingProcess) => process === 'Paint' ? 'Boya / kaplama' : manufacturingProcessLabel(process),
  outputClassName: (value: ProcessingOutputClass) => OUTPUT_CLASS_LABEL[value],
  accountClassName: (value: ProcessingAccountClass) => OUTPUT_ACCOUNT_CLASS_LABEL[value],
  statusName: (value: ProcessingStatus) => ({ Pending: 'Fire onayı bekliyor, stoğa girmedi', Recorded: 'Stoğa girdi', Rejected: 'Fire reddedildi', Reversed: 'Geri alındı' })[value],
  costLines: (cost: ProcessingCost): readonly string[] => [
    cost.materialTl === null ? 'Malzeme maliyeti belli değil'
      : `Malzeme: ${tr(cost.materialTl)} TL${cost.materialTlPerKg === null ? '' : ` (${tr(cost.materialTlPerKg)} TL/kg)`}`,
    cost.stockTlPerKg === null ? 'Stok maliyeti bekliyor: malzemenin ya da hurdanın fiyatı eksik' : `Stok maliyeti (yalnız malzeme): ${tr(cost.stockTlPerKg)} TL/kg`,
    ...(cost.service === null ? ['Fason faturası bekleniyor'] : [`Fason hizmeti: ${tr(cost.service.tl)} TL (${tr(cost.service.tlPerKg)} TL/kg)`,
      ...(cost.service.split === null ? ['Hizmetin satılan ve kalan payı okunamadı'] : splitParts(cost.service.split))]),
    ...(cost.tlPerKg === null ? [] : [`Bilinen toplam: ${tr(cost.tlPerKg)} TL/kg`]),
  ],
  done: (result: ProcessingDone) => result.kind === 'link' ? 'Hizmet faturası dönüşe bağlandı. Stok maliyeti değişmedi.'
    : result.status === 'Pending' ? 'Dönüş kaydedildi. Fire sınırı aştığı için başka bir yetkilinin onayını bekliyor; mal henüz stoğa girmedi.'
      : result.status === 'Rejected' ? 'Fire reddedildi. Stok değişmedi.' : result.status === 'Reversed' ? 'Kayıt geri alındı. Malzeme fasoncudaki yerine döndü.'
        : result.kind === 'decide' ? 'Fire onaylandı. Mal stoğa girdi.' : 'Dönüş kaydedildi. Mal stoğa girdi.',
  refusal: (code: string | null | undefined): string | null => (code != null && Object.hasOwn(REFUSALS, code) ? REFUSALS[code]! : null),
} as const
