/** Turkish texts of the list of outputs (several outputs of one order recorded together). */
import type { FactFailure } from './commandApi'
import { failureText } from './manufacturingText'

export const OUTPUT_BATCH_TEXT = {
  heading: 'Toplu üretim girişi',
  open: 'Toplu üretim girişini aç',
  close: 'Listeyi kapat',
  discardQuestion: 'Yazdığınız satırlar kaydedilmedi. Liste silinip kapatılsın mı?',
  discard: 'Evet, listeyi sil',
  keep: 'Vazgeç',
  help:
    'Aynı ana rulodan çıkan ürünleri satır satır yazın ve tek seferde kaydedin. Liste ya tamamıyla kaydedilir ya da hiç ' +
    'kaydedilmez: bir satır reddedilirse öteki satırlar da kaydedilmez.',
  header: 'Bütün satırlar için ortak bilgiler',
  caption: 'Üretim çıktıları (kütle kg, sayım adet)',
  row: 'Satır',
  outputClass: 'Çıktı sınıfı',
  outputLine: 'Plan çıktı satırı',
  product: 'Ürün',
  labelCode: 'Etiket kodu (opsiyonel)',
  coilNumber: 'Rulo no (opsiyonel)',
  kg: 'Kütle (kg)',
  width: 'Ölçülen en (mm, opsiyonel)',
  noWidth: 'Hurdada yazılmaz',
  pieceCount: 'Adet',
  action: 'İşlem',
  cell: (row: number, column: string) => `${row}. satır: ${column}`,
  kgHelp:
    'Kütleyi kg olarak yazın; ondalık için virgül kullanın, binlik ayırıcı yazmayın (12500 ya da 1250,5). Adet yalnız adetle ' +
    'izlenen üründe sorulur ve kg’dan hesaplanmaz. Etiket kodu boş kalırsa numarayı sunucu verir.',
  notCounted: 'Adetle izlenmiyor',
  pieceCountUnreadable:
    'Bir satırdaki ürünün adetle izlenip izlenmediği şu anda okunamadı. Listeyi gönderebilirsiniz; sunucu okuyamazsa listeyi reddeder.',
  addRow: 'Satır ekle',
  removeRow: (row: number) => `${row}. satırı sil`,
  remove: 'Sil',
  rowLimit: (limit: number) => `Bir listede en çok ${limit} satır olur; kalanını ikinci bir listede kaydedin.`,
  save: (count: number) => `${count} satırı birlikte kaydet`,
  sending: 'Gönderiliyor…',
  resend: 'Aynı listeyi yeniden gönder',
  rowError: (row: number, message: string) => `${row}. satır: ${message}`,
  outputLineRequired: 'Plan çıktı satırını seçin.',
  productRequired: 'Ürünü seçin.',
  kgRequired: 'Kütleyi (kg) girin.',
  kgInvalid: 'Kütle yalnız rakam ve tek ondalık ayırıcı içerebilir.',
  kgAmbiguous: 'Nokta binlik mi ondalık mı anlaşılmıyor; 12500 ya da 12,5 biçiminde yazın.',
  kgNotPositive: 'Kütle sıfırdan büyük olmalıdır.',
  pieceCountRequired: 'Bu ürün adetle izleniyor; adedi girin.',
  pieceCountInvalid: 'Adet, sıfırdan büyük bir tam sayı olmalıdır.',
  labelCodeRepeated: (row: number) => `Etiket kodu ${row}. satırda da var; her çıktının kodu ayrı olmalıdır.`,
  appliedTitle: (count: number) => `${count} satır birlikte kaydedildi`,
  appliedDetail: 'Tablodaki değerler emrin yeniden okunmuş hâlidir.',
  replayedTitle: 'Bu liste zaten kayıtlıydı',
  replayedDetail: 'İkinci bir kayıt oluşmadı. Tablo emrin güncel hâlidir.',
  failedTitle: 'Hiçbir satır kaydedilmedi',
  invalidTitle: 'Liste gönderilmedi; önce şunları düzeltin:',
  unknownTitle: 'Listenin sonucu bilinmiyor',
  unknownDetail: 'Sunucunun cevabı alınamadı. Satırların kaydedilip kaydedilmediği bilinmiyor.',
  unknownHelp:
    'Aynı listeyi yeniden gönderin, sayfayı yenilemeyin: kaydedildiyse ikinci bir kayıt oluşmaz. Bu çözülene kadar yeni liste ' +
    'gönderilemez.',
  fieldRefused: (field: string) => `${field} geçersiz ya da bulunamadı.`,
} as const

/** What the server's field names are called on this screen; a name that is not here is not shown to the user. */
export const OUTPUT_BATCH_FIELD_TEXT: Readonly<Record<string, string>> = {
  labelCode: 'Etiket kodu',
  kg: 'Kütle (kg)',
  widthMm: 'Ölçülen en',
  pieceCount: 'Adet',
  productId: 'Ürün',
  expectedProductVersion: 'Ürün',
  outputClass: 'Çıktı sınıfı',
  outputLine: 'Plan çıktı satırı',
  locationId: 'Lokasyon',
  occurredAtUtc: 'Zaman',
  parentRollId: 'Ana rulo etiketi',
  expectedParentLabelVersion: 'Ana rulo etiketi',
  heatNumber: 'Döküm no',
  coilNumber: 'Rulo no',
  requiredDocuments: 'Belge referansları',
  accountClass: 'Muhasebe sınıfı',
  remnantClassification: 'Artık etiket sınıfı',
}

/** `outputs[2].labelCode` is row 3 and its label code; null when the server names no row. */
export function outputBatchRowOf(field: string | null | undefined): { readonly row: number; readonly field: string | null } | null {
  const match = /^outputs\[(\d{1,3})\](?:\.(\w+))?$/.exec(field ?? '')
  return match === null ? null : { row: Number(match[1]) + 1, field: match[2] ?? null }
}

/** Why nothing was recorded, led by the row the server refused when it names one. */
export function outputBatchFailureText(failure: FactFailure, field: string | undefined): string {
  const refused = outputBatchRowOf(failure.kind === 'validation' ? failure.field : field)
  if (refused === null) return failureText(failure)
  const name = refused.field === null ? undefined : OUTPUT_BATCH_FIELD_TEXT[refused.field]
  return OUTPUT_BATCH_TEXT.rowError(refused.row, failure.kind === 'validation' && name !== undefined
    ? OUTPUT_BATCH_TEXT.fieldRefused(name) : failureText(failure))
}
