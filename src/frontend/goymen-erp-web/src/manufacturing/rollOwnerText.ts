/** Mixed-order parent roll owner texts: whose material an output or a process loss is recorded from. */
export const ROLL_OWNER_TEXT = {
  region: 'Seçilen rulonun sahibi',
  own: 'BİZİM MALIMIZ',
  customer: (name: string) => `MÜŞTERİ MALI: ${name}`,
  customerNameLoading: 'cari adı okunuyor…',
  customerNameUnavailable: (partyId: string) => `cari adı okunamadı (kayıt no ${partyId})`,
  otherCompany: 'BAŞKA ŞİRKETİN MALI',
  unknown: 'RULONUN SAHİBİ OKUNAMADI',
  mixedHelp: 'Bu emirde hem bizim hem başkasının ya da farklı carilerin ruloları var. Doğru ruloyu seçtiğinizi kontrol edin.',
  loading: 'Ruloların sahipleri okunuyor; tamamlanınca yeniden kaydedin.',
  unreadable: 'Bu emirdeki bazı ruloların sahibi okunamadı; emirde başka birinin malı da olabilir.',
  confirmQuestion: 'Kayıt bu malın üzerine yazılacak. Rulo doğru mu?',
  confirm: 'Evet, kaydet',
  cancel: 'Vazgeç',
} as const
