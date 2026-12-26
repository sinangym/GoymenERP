/** URT-D124: Turkish texts of the edge trim and of the measured width of a slit roll. Every figure is the server's. */
export const OUTPUT_WIDTH_TEXT = {
  edgeTrim: 'Kenar dilme',
  width: 'Ölçülen en (mm)',
  widthHelp: 'Ruloyu ölçtüyseniz yazın; ölçülmediyse boş bırakın.',
  widthFormat: 'Ölçülen en sıfırdan büyük bir sayı olmalıdır; en fazla 3 ondalık yazın.',
  widthAmbiguous: 'Ölçülen en iki türlü okunabiliyor; binlik ayırıcı kullanmadan yazın.',
  heading: 'Rulo enleri',
  caption: 'Ana rulonun, planın ve ölçümün en değerleri',
  note: 'Fark yalnız gösterilir; en toleransı uygulanmaz.',
  output: 'Çıktı',
  parent: 'Ana rulo',
  outputClass: 'Sınıf',
  netKg: 'Net kg',
  parentWidth: 'Ana rulo eni (mm)',
  plannedWidth: 'Planlanan en (mm)',
  measuredWidth: 'Ölçülen en (mm)',
  difference: 'Fark (mm)',
  notMeasured: 'Ölçülmedi',
  unknown: 'Bilinmiyor',
} as const

export const OUTPUT_WIDTH_RULE_TEXT: Record<string, string> = {
  manufacturing_output_width_not_applicable:
    'Ölçülen en yalnız dilmeden çıkan ruloda yazılır; hurdada ve başka işlemde alanı boş bırakın.',
}

/** The name of the work: an edge trim is told as itself, everything else by its process. */
export const operationName = (record: { readonly process: string; readonly operation?: 'EdgeTrim' | null }) =>
  record.operation === 'EdgeTrim' ? OUTPUT_WIDTH_TEXT.edgeTrim : record.process
