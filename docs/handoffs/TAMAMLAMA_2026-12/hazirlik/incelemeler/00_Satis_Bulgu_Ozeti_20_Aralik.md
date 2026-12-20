# Satış dalları — sekiz bağımsız K3 incelemesinin birleşik bulgu listesi (20 Aralık 2026, ~20.15)

Kaynak: aynı klasördeki sekiz rapor. Hepsi salt-okur; hiçbiri build, test veya SQL koşturmadı. Sekizi de CHANGES.
İnceleme hedefleri: S15 f5585e3f; S16 2b8bb76b (aralık ac84098f..2b8bb76b); AG-110 zinciri ac84098f (aralık 507943f1..ac84098f).
Not: AG-110 raporlarının "S16 yok" ve "AddSalesContractCommitmentsAndShipmentRequests çağrılmıyor" bulguları
ac84098f head'ine aittir. S16 sonraki commit'lerde eklendi; bağlama ise UX entegrasyon dalında (bdefd3c8). Bunlar
tren adayında birleşik ağaçta yeniden doğrulanacak.

## A. Kod düzeltmesi (karar gerektirmez)
| # | Sınıf | Dal | Bulgu | Kaynak rapor |
|---|---|---|---|---|
| A1 | P2 | S15 | Kalan karar ucu metadata'sında FutureDemandConflictCodes (409), FutureDemandUnprocessableCodes (422) ve 422 idempotency eksik; sales_remainder_blocked artık dönmüyor ama hâlâ listede (SalesEndpoints.cs:617-619, :661-677) | s15-a, s15-b |
| A2 | P1 | S16 | R18 fact'inde Sequence tekrarı → UX_ContractAllocationRevisions_Sequence hata 2601; relational shard kırmızı olur | s16-a |
| A3 | P2 | S16 | WithRevisionRequestFit Program.cs'te bağlı değil; C5 ve kalan kontrolü üretimde etkisiz. 409 sales_revision_conflicts_requests, SalesDraftProblemCodesV1'e alınmalı; onay ve müşteri kabul uçlarında beyan edilmeli; Türkçe metin eklenmeli | s16-a, s16-b, p1-a, p2-a, p2-b |
| A4 | P1 | AG-110 | Başka birimde kaydedilmiş sevk satırları sessizce 0 sayılıyor; negatif değer reddedilmiyor. Evdeki desen (DeliveryProgress.cs:149-150) bu cevabı reddediyor. Yerler: SalesShipmentRequestService.cs:143/246; SalesContractCommitmentService ReleasesAsync / IncreaseApprovalFactsAsync / FiguresAsync | p1-a, p1-b |
| A5 | P1/P2 | AG-110 + S16 | Servis ve uç testleri yok: izin çiti (403/503), replay, terminal ret tekrarı, aynı anahtar farklı gövde, şirketler arası 404, 400/415, 201+Location. S16'nın servis bağlantısı (open[...], release ayarı, port yoksa 503) da test edilmiyor | p2-a, p2-b, p1-a, s16-b |
| A6 | P2 | AG-110 | Beyan edilmemiş 422 kodları: reason_required/too_long, sales_unit_mismatch, TooManyLines, DuplicateLineId. SnapshotCompanyMismatch "quantity" alanında 422 dönüyor (kodsuz 403/503 olmalı). Gövde ayrıştırma RequireAsync'ten önce yapılıyor (yetkisize 400) | p2-a, p2-b |
| A7 | P2 | AG-110 | C8 sapması: ret sonrası değişen satır tutulu kalıyor; yalnız hazırlayanın C9 geri çekmesi açıyor | p1-b |
| A8 | P2 | AG-110 | C4 kısmi: HoldOf başlıktaki teslim adresi, iletişim, satış sorumlusu, alıcı vergi değişikliğini saymıyor | p1-b |
| A9 | P2 | AG-110 | Down THROW 52621/52622 ve yeni append-only satırların yazma koruması testsiz; SQL koruma tetikleyicisi yok | p1-a, p1-b |
| A10 | P2 | AG-110 frontend | Sevk talebi paneli yalnız approved'da açılıyor; bekleyen revizyonda tutma nedenleri hiç görünmüyor (SalesDraftDetailPage.tsx) | p2-b |
| A11 | P2 | AG-110 | İptal/kapama serbest bırakması yalnız sonraki tahsis komutunda; arada GetCommitment, kalan raporu ve artış onayı bayat Ü kullanıyor | p1-a |
| A12 | P3→tren | AG-110 | KAPSAM.csv: 14 uç için devir listesi gerekli (10 satır var); RK notu güncel değil | p2-a, p2-b |
| A13 | P3 | S15 | Deadlock sonrası savepoint geri dönüşü asıl hatayı gizliyor (1205 yeniden denemesi atlanıyor); sevk miktarı kilitten önce okunuyor | s15-a, s15-b |
| A14 | P3 | S16 | Withdraw, OpenRequested'ı target'tan okuyor (sipariş yoksa 0); yarış fact'i zamanlamaya dayalı | s16-a, s16-b |

## B. Sinan kararı gerekir (hazirlik/37)
- S29: Pay azaltma sınırına sevk edilen miktar girer mi? (s16-a P1-2)
- S30: İptal veya kapalı satırda bağlantı payının ne kadarı serbest bırakılır? (s16-b P2-2: kod artık max(eski, min(pay, açık talep)) tutuyor; AG-079'da iptal 0'a, kapalı satır sevk edilene iniyordu)
- S31: Kalan değişikliği satırı bağlı payın altına düşürmek isterse ret mi, otomatik pay bırakma mı? (p1-a; AG-079 ile gerilim)
