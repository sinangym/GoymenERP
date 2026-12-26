import type { CostClass, CostClassKind, CostStatus } from './labelCostClassApi'

const CLASSES: Readonly<Record<CostClass, string>> = {
  Trade: '153 · Satmak için alındı', Production: '150 · Üretimde kullanmak için alındı',
  SemiFinished: '151 · Yarı mamul', FinishedProduced: '152 · Mamul',
}
const STATUSES: Readonly<Record<CostStatus, string>> = {
  Final: 'Kesin (alış faturası işlendi)', Provisional: 'Geçici (sipariş fiyatı kullanıldı, alış faturası bekleniyor)',
  Arriving: 'Alış faturası geldi; mal yolda ya da dışarıda (fason, dış depo), gelince uygulanacak',
  Pending: 'Bekliyor (alış faturası da sipariş fiyatı da yok)',
  DistributionReview: 'Dağıtım incelemesi bekliyor. Bu tutarın dağıtımı kanıtlanamadı. Alış faturasını iptal edip doğru bağla yeniden girin.',
}
const KINDS: Readonly<Record<CostClassKind, string>> = {
  PurposeChange: 'Mal aynı, kullanım amacı değişti', Correction: 'Baştan yanlış seçilmişti',
}
const REFUSALS: Readonly<Record<string, string>> = {
  inventory_cost_class_changed: 'Malın sınıfı bu arada değişti. Sayfayı yenileyip yeniden bakın.',
  inventory_cost_class_not_applicable: 'Bu mal seçilen sınıfta olamaz.',
  inventory_cost_class_not_in_stock: 'Malın tamamı şu an tek bir depoda, elimizde değil.',
  inventory_cost_class_cost_not_ready: 'Malın maliyeti henüz tamamlanmadı. Eksik fatura işlenince yeniden deneyin.',
  inventory_cost_class_not_traceable: 'Mal bu arada üretimde kullanıldı, taşındı ya da iade edildi; maliyeti geriye doğru ayrılamıyor.',
  inventory_cost_class_same_person: 'Sınıfı ilk veren kişi düzeltemez. Başka bir yetkili yapmalı.',
  inventory_output_account_class_already_set: 'Bu çıktının sınıfı zaten verilmiş. Sayfayı yenileyin.',
  inventory_output_account_class_not_an_output: 'Bu etiket kendi üretimimizin çıktısı değil.',
  inventory_output_account_class_same_person: 'Çıktıyı kaydeden kişi sınıfını veremez. Başka bir yetkili yapmalı.',
}

export const LABEL_COST_CLASS_TEXT = {
  costStatus: 'Alış maliyeti',
  costStatusText: STATUSES,
  waitingDays: (days: number) => days < 1 ? 'bugünden beri bekliyor' : `${days} gündür bekliyor`,
  heading: 'Maliyet sınıfı', subject: 'Maliyet sınıfı', current: 'Şu anki sınıf', notChosen: 'Maliyet sınıfı seçilmedi',
  notChosenHelp: 'Mal kullanılabilir ve satılabilir. Kesin maliyeti ve kârı, sınıf seçilince belli olur.',
  notAllowed: 'Sınıfı seçme ya da değiştirme yetkiniz yok.',
  choose: 'Seçin', next: 'Yeni sınıf', kind: 'Neden değişiyor?', reason: 'Gerekçe', save: 'Sınıfı kaydet',
  correctionHelp: 'Aynı girişten kalan bütün mal birlikte düzelir, bu arada yapılan satışların maliyeti de bir kez düzeltilir.',
  saved: 'Maliyet sınıfı kaydedildi.', retry: 'Aynı içerikle yeniden gönder', leave: 'Bu denemeden ayrıl',
  className: (value: CostClass) => CLASSES[value],
  kindName: (value: CostClassKind) => KINDS[value],
  refusal: (code: string | null | undefined) => code == null ? null : REFUSALS[code] ?? null,
} as const
