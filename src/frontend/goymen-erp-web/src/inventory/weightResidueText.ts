const REFUSALS: Readonly<Record<string, string>> = {
  inventory_weight_residue_not_found: 'Seçilen etiketlerden birinde artık kilo kalmamış. Liste yenilendi, yeniden seçin.',
  inventory_weight_residue_one_by_one: 'Seçilenlerden biri tek başına onaylanmalı. Onu ayrı gönderin.',
  inventory_weight_residue_same_person: 'Seçilenlerden birini siz sevk ettiniz ya da tarttınız. Onu başka bir yetkili onaylamalı.',
  inventory_label_version_conflict: 'Etiketlerden biri bu arada değişmiş. Liste yenilendi, yeniden seçin.',
  inventory_stock_count_allocation_conflict: 'Kalan kilo bir iş için ayrılmış. Önce ayırmayı bırakın.',
  inventory_stock_count_cost_not_calculated: 'Malın maliyeti henüz hesaplanamıyor; artık kilo şimdi kapatılamaz.',
  inventory_concurrent_change: 'Aynı anda başka bir işlem yapıldı. Liste yenilendi, yeniden deneyin.',
}

export const WEIGHT_RESIDUE_TEXT = {
  heading: 'Sevkten kalan artık kilolar', subject: 'Artık kilolar',
  help: 'Son parçası sevk edilmiş, ama tartı kayıtlı kilodan az çıktığı için üstünde kilo kalmış etiketler. Onaylanınca kalan kilo stoktan düşülür.',
  rule: (percent: string) => `Sevkte düşülen kilonun %${percent} altında kalanlar birlikte onaylanabilir. Diğerleri tek tek onaylanır.`,
  empty: 'Onay bekleyen artık kilo yok.',
  windowFull: 'En eski 100 kayıt gösteriliyor. Bunlar kapandıkça sıradakiler gelir.',
  table: 'Artık kilosu olan etiketler', select: 'Seç', selectLabel: (code: string) => `${code} etiketini seç`,
  label: 'Etiket', quantity: 'Kalan kg', booked: 'Son sevkte düşülen kg', share: 'Oran (%)', shippedAt: 'Sevk zamanı', approval: 'Onay',
  together: 'Birlikte onaylanabilir', alone: 'Tek tek', weigherUnknown: 'Tek tek (tartan kişi bilinmiyor)', samePerson: 'Siz sevk ettiniz ya da tarttınız; başka biri onaylamalı',
  reason: 'Gerekçe', approve: (count: number) => count === 0 ? 'Seçilenleri stoktan düş' : `Seçilen ${count} etiketin kalanını stoktan düş`,
  saved: (count: number) => `${count} etiketin kalan kilosu stoktan düşüldü.`,
  held: (count: number) => `Yanıtı beklenen gönderim ${count} etiketi kapsıyor.`,
  retry: 'Aynı içerikle yeniden gönder', leave: 'Bu denemeden ayrıl',
  refusal: (code: string | null | undefined) => code == null ? null : REFUSALS[code] ?? null,
} as const
