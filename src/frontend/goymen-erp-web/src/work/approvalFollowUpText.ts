/** WP2 "Onay takibi" — Turkish user texts (YOL-D17, YOL-D28). */
export const APPROVAL_FOLLOW_UP_TEXT = {
  heading: 'Onay takibi',
  scope: 'Süresi aşılıp size yükseltilen onaylar ve uygun onaylayıcısı olmayan (sahipsiz) onaylar. Karar her zaman kaydın kendi ekranında, onay yetkisiyle verilir.',
  subject: 'onay takibi',
  viewEscalated: 'Yükseltilen',
  viewOrphaned: 'Sahipsiz',
  emptyEscalated: 'Size yükseltilmiş açık onay yok.',
  emptyOrphaned: 'Sahipsiz onay yok.',
  waitingSince: 'Bekliyor:',
  due: 'Süre doldu:',
  awaiting: 'Onay yetkisi:',
  open: 'Kaydı aç',
  hidden: (count: number) => `Görme izniniz olmayan ${count} onay bekliyor.`,
  hiddenKind: (kind: string, count: number) => `${kind}: ${count}`,
  hasMore: 'Daha fazla kayıt var; en eskiler gösteriliyor.',
  homeLink: 'Onay takibi',
} as const
