/** H-11 (hubvogal): the read-only rate chip in the top bar and the home rate card. Turkish user text only. */
export const TODAY_RATES_TEXT = {
  chipLabel: 'Bugünün kurları',
  chipTitle: (day: string) => `TCMB döviz satış kuru, ${day} için onaylı kur. Kurlar ekranında ayrıntı.`,
  unavailable: '—',
  cardTitle: 'Günün kurları',
  cardSubject: 'günün kurları',
  cardIntro: (day: string) => `${day} için onaylı TCMB döviz satış kurları. Canlı piyasa kuru değildir.`,
  bulletinOf: (date: string) => `Bülten: ${date}`,
  halfDay: 'Yarım gün kuralı uygulandı (önceki tam iş gününün kuru).',
  noRate: 'Bu gün için onaylı kur yok.',
  rateLabel: (code: string) => `${code}/TRY`,
  openRates: 'Kurlar ekranında aç',
} as const
