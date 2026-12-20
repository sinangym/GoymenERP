REVIEW claude/ip15-masraf-onay f198a8b5c6c844b750828dd60f2d42462e242fc2 DELTA VERDICT: CHANGES

Bağımsız K3 DELTA review (adversarial). Delta: 4c167ae0b83081428a303ec2bbc492e7836859ca..f198a8b5 (16 dosya, +255/−33).
Worktree /tmp/claude-0/s/957463723222/scratchpad/rv-m3b, HEAD = f198a8b5 doğrulandı. PR #1503 head (REST) = f198a8b5.
Bu review Sinan adına karar veya imza içermez.

## Kapsam ve okumadıklarım
- Okudum: delta'nın tamamı; `FinanceBusinessDay.cs`; `FinanceExpenseClaimServiceV1.cs` (SaveDraft/SaveCore/ChangeState/LinesRefusal);
  `FinanceExpenseClaimServiceV1.Decision.cs` (tamamı); inbox kaynağı (iki partial); `FinanceWorkInboxRead.ListAsync`;
  `FinanceWorkInboxFence`; `WorkDecisionHostV1.SnapshotAsync` ve `.ExpenseClaim.cs`; SQL test harness (`Run`, `RunClock`,
  `Profiles`, `Draft`); `PermissionScope`; PR gövdesi (REST, salt okuma).
- Çalıştırdım (yalnız python/git): `guard_fingerprint.py` (iki pin), envanter sıra/tekillik, `generate_ai_release_knowledge.py --check`
  (exit 0), `check_ai_knowledge_coverage.py` (exit 0), `git diff --check 4c167ae0 f198a8b5` (exit 0).
- Koşmadım: dotnet build/test, SQL, npm/Vitest (brief yasağı). SQL fact'lerinin yeşil olduğu yazarın yerel beyanına dayanır.
- Okumadım: frontend ekran bileşenlerinin delta dışı kısmı, OpenAPI JSON (delta'da değişmedi), migration (delta'da değişmedi).

## Önceki bulguların (4c167ae0 review A/B) durumu
| Önceki bulgu | Durum | Kanıt |
|---|---|---|
| A-P1 guard: Decision.cs'de 10 hedef-tipli `new(` | **Kapandı (gerçekten)** | Decision.cs'de `new(` eşleşmesi 0; dönüşler `DecisionRead(...)` → açık tipli `new FinanceExpenseClaimReadResultV1<…>(…)`. Pin gerekmiyor. |
| A-P2 / B-P2-3 ikinci adım görünümü rol süzmüyor | **Kod ile kapandı** (yalnız reword değil) | `GetForDecisionAsync` FirstApproved'da `SecondStepRules` + `HoldsRuleRole` (başta ve geç ölçümden sonra); inbox `SecondStepOfferedAsync`. SQL fact `A_first_approved_claim_is_viewed_and_offered_only_to_the_rule_role_of_its_recorded_matrix`. RK cümlesi de güncel. Ama bu değişiklik iki yeni P2 getirdi (aşağıda). |
| A-P2 CI kırmızı / gövdeye re-pin notu | Kapandı (gövde) | Gövde "Pin'ler … tren head'inde üretilir" satırını taşıyor. Fresh yeşil CI şartı merge head'i için sürer. |
| A-P3 / B-P2-1 gövde eski | Kapandı | `decision-view`, geçmiş dışlama, fiş kilidi, ret yetkisi, S19 gövdede. |
| A-P3 Work 422 ipucu "taslağa döndüren" | Kapandı | `workExpenseClaimDecisionText.ts` |
| B-P3 başka aktörün anahtarı fact'i yok | Kapandı | `A_decision_key_reused_by_another_actor_is_an_idempotency_conflict_and_stores_nothing` |
| A/B-P3 `MaxExcludedDecidersPerItem` (16) | Açık (bilgi) | Değişmedi. |
| B-P2-2 #1189 SINAN-CEVAP izi | Kısmen | RK/gövde artık "KARARLAR.md eki ~14.02/~14.20/~15.15/~17.40/~17.47 UTC (claude/pano-kararlar-20261219)" diyor. O dalın main'de olup olmadığını doğrulamadım; koordinatör izi #1189'a yazmalı. |
| B-P3 decision-view HTTP host testi yok | Açık (P3) | Değişmedi. |

## S19 — İstanbul iş günü (odak)
- **Uygulama:** `LinesRefusalAsync` başında `FinanceBusinessDay.TryToday(clock, out today)`; `line.SpentOn > today` → 422
  `finance_expense_claim_spent_on_future`; zone yoksa 503 (`CommandOutcome.Unavailable`, kod `finance_expense_claim_unavailable`).
  `clock` ctor'a enjekte `TimeProvider`; delta'da ve masraf dosyalarında `DateTime.Now/UtcNow/Today` yok.
- **Saat dilimi:** paylaşılan `FinanceBusinessDay` (FNS-D75, 10+ Finance çağıranı) `TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")`.
  Linux: tzdata/ICU; Windows: .NET 6+ ICU ile IANA→Windows dönüşümü. Bulunamazsa `TimeZoneNotFoundException/InvalidTimeZoneException`
  yakalanır → null → TryToday false → 503 fail-closed, UTC'ye düşmez. Türkiye 2016'dan beri sabit UTC+3; `ConvertTime` geçmiş kuralları da
  doğru uygular. (Önceden var olan not: `Lazy` başarısızlığı süreç ömrü boyunca önbelleğe alır; tzdata'sız imajda her kayıt 503 olur —
  operasyonel, bu PR'ın regresyonu değil.)
- **Sınır:** `>` doğru: bugün kabul, yarın ret. Kontrol yalnız taslak kaydında; Submit tekrar bakmıyor — kayıtlı tarih ≤ kayıt günü ≤
  gönderim günü olduğundan gerekli değil. Kontrol replay'den **sonra** (replay `SaveCoreAsync` ilk satırı) ve yetki/çalışan çitinden sonra
  çalışıyor: dünkü bir kaydın replay'i asla reddedilmez, yetkisiz kişiye kural sızmaz. Ret satır/komut yazmıyor (fact sayımları 2/2).
- **Test mutasyon analizi** (`A_spending_date_after_the_istanbul_business_day_is_refused_and_stores_nothing`, `RunClock` ile):
  - Kural kaldırılırsa: so-2 (2 Ocak @ 00:15 İst.) başarılı olur → kırılır.
  - UTC tarihi kullanılırsa: 21:15 UTC'de bugün 31 Aralık olur → so-1 (1 Ocak) reddedilir → kırılır.
  - `>=` (bugün reddi): so-1 reddedilir → kırılır. Bir gün kaydırma (yarına izin): so-2 ve so-3 kabul edilir → kırılır.
  - `TimeProvider.System`/`DateTime.Now` kullanılırsa: gerçek tarih ≤ 1 Ocak 2027 iken so-1, sonrasında so-2 kırar → her tarihte kırılır.
  - Varsayılan `Draft` satır tarihi 2026-12-01 ve diğer fact'ler `Now = null` (sistem saati) → mevcut fact'ler S19'dan etkilenmez.
  - Eksik: 503 (zone yok) yolu test edilmiyor (statik `Lazy`, enjekte edilemez; ev deseni) → P3.
- Frontend: kod sabiti + Türkçe metin kaynak dosyada; Vitest metni kilitliyor. RK güncel.

## İkinci adım rol süzgeci — komut / görünüm / inbox tutarlılığı
| Durum | Komut (`DecideAsync`) | Görünüm (`decision-view`) | Inbox liste | Inbox `ReadDecisionAsync` |
|---|---|---|---|---|
| Dışlanan kişi | 403→Work 422 `decider_excluded` | NotFound | öğe + excluded listesi | snapshot (excluded taşır) |
| Matris okunamaz | 503 | Unavailable | tüm liste Unavailable | throw → 503 |
| Kayıtlı matris değişti/bitti | 422 `second_step_unverifiable` | NotFound | gizli | null → 404 |
| Kuralın rolü yok | `approver_role_mismatch` | NotFound | gizli | null → 404 |
| Geç rol kaybı | yeniden eşleştirme, ret | yeniden eşleştirme, NotFound | — | — |
Karar mantığı aynı (`SecondStepRules` + rol eşleşmesi, `ResolveMatrixAsync` tek okuma). Küçük fark: komut `RoleCodesOf(...)`
`StringComparer.Ordinal`, inbox `PermissionScope.RoleCodes.Contains` (setin kendi comparer'ı) — P3 tutarlılık notu.

## Bulgular

### P0 / P1
Yok.

### P2-1 — Work replay regresyonu: birinci adım onaylayanının yeniden denemesi 404 alır
- Dosya: `src/backend/Modules/Finance/GoymenERP.Modules.Finance.Infrastructure/WorkInbox/FinanceExpenseClaimWorkInboxSourceV1.Decision.cs:22-27`
  ile `src/backend/GoymenERP.Api/WorkRuntime/WorkDecisionHostV1.cs:353,360` (snapshot null → 404, sahibin komutundan **önce**).
- Senaryo: A (approve var, ikinci adım rolü yok) Onaylarım'da 1. adımı onaylar; beyan `FirstApproved` olur; yanıt kaybolur; istemci aynı
  idempotency anahtarıyla yeniden dener. `ReadDecisionAsync` artık `FirstApproved` + "teklif edilmiyor" için null döner → host 404.
  4c167ae0'da gate yoktu: snapshot dönüyor, sahibin `DecideAsync` replay'i `Replayed=true` ile orijinal sonucu veriyordu
  (`DecideExpenseClaimAsync` replay'de `Pending` şartını zaten atlıyor). Matris sonra değişirse herkesin 1. adım replay'i de 404 olur.
- Etki: K3 iskeletinin idempotency replay garantisi Work yolunda kırıldı (çift yazma yok, fail-closed; ama başarılı karar istemciye
  "bulunamadı" olarak görünür ve `pending key` temizlenmez).
- Öneri (biri): `ReadDecisionAsync`'teki gate kaldırılır (snapshot hiçbir zaman rol yetkisi değildi; komut `approver_role_mismatch` ile
  zaten reddeder, Work'te 422 + ipucu) — listeleme ve `decision-view` gate'i kalır; ya da gate `row.FirstApprovedBy` = aktör için atlanır.
  Gerçek SQL/host testi: A'nın aynı anahtarla Work replay'i 200 `Replayed` döner. Bu değişiklikte fact'teki
  `Assert.Null(other.Inbox.ReadDecisionAsync(...))` satırı yeni davranışa göre düzenlenir.

### P2-2 — Inbox liste penceresi: gizlenen satır, işlenmemiş (maxCount+1). satırı listeye sokar → tüm kaynak Unavailable
- Dosya: `src/backend/Modules/Finance/GoymenERP.Modules.Finance.Infrastructure/WorkInbox/FinanceExpenseClaimWorkInboxSourceV1.cs:55-81`
  ile `FinanceWorkInboxRead.cs:52-63`.
- Mekanizma: sorgu `Take(maxCount + 1)` (Work `MaxItemsPerSource` = 50). Döngü yalnız ilk `maxCount` satıra exclusion yazar; gizlenenler
  çıkarılınca dönen listede 51. satır ilk 50'nin içine kayar; onun exclusion girdisi yok → `Item(...)` null → `ListAsync`
  "never a partial list" → **tüm `finance.expense-claim.v1` kaynağı Unavailable**.
- Senaryo: şirkette > 50 bekleyen beyan ve ilk 50'de bu kişiye teklif edilmeyen en az bir `FirstApproved` beyan (ikinci adım rolü
  olmayan her onaylayan için olağan durum). Ayrıca gizlenen satırlar sayfayı kısaltır ve `rows.Count > maxCount` "daha var" bayrağını
  yanlış false yapabilir; teklif edilebilir öğeler sessizce kaybolur.
- Öneri: teklif edilen satırları sayfalı/ek okuma ile `maxCount + 1`'e kadar topla (gizleme kesimden önce), exclusion'ı yalnız dönen ilk
  `maxCount` için hesapla; ya da gizleme kararını sorgu tarafına taşı. Test: 51+ beyanla (bir kısmı gizli) liste Found ve truncation doğru.
  Bu senaryoyu hiçbir fact kapsamıyor.

### P3
- S19 503 yolu (zone çözülemez) testsiz; statik `Lazy` nedeniyle enjekte edilemiyor (ev deseni, FNS-D75 ile ortak).
- Rol karşılaştırma comparer'ı komut (Ordinal) ve inbox (set comparer) arasında açıkça aynı değil; `RoleCodes` üreticisi Ordinal ise
  fark yok. Inbox'ta da `StringComparer.Ordinal` açık yazılabilir.
- Inbox artık değişen matrisli `FirstApproved` beyanı herkesten gizlediği için Work'te `second_step_unverifiable` 422 ipucu pratikte
  erişilmez (snapshot 404 önce gelir); ipucu metni zararsız.
- `decision-view` için HTTP host testi (403/404/503 eşlemesi) hâlâ yok.
- `MaxExcludedDecidersPerItem` (16) aşımında kaynak Unavailable (önceki bilgi notu; değişmedi).

## Guard / pin / envanter
- Yeni guard ihlali yok: Decision.cs `FinanceDbContext` adını geçiriyor ama hedef-tipli `new(` 0; inbox ana dosyası `FinanceDbContext`
  geçiriyor, hedef-tipli `new(` 0; inbox Decision partial'ı tip adını geçirmiyor. `IgnoreQueryFilters`/SqlClient/ham SQL eklenmedi.
- `FinanceExpenseClaimServiceV1.cs` pin `b97d59fd…` = `guard_fingerprint.py` çıktısı (elle değil); hedef-tipli `new(` sayısı 17, değişmedi.
- `finance.txt` pin `3ccb5e9a…` = script çıktısı. Envanter 602 satır (599 + 3), ordinal sıralı, tekil; 3 yeni fact test kodunda tam bir kez.
- DI: inbox kaynağı `AddScoped<IWorkInboxSourceV1, …>` ile çözülüyor; yeni bağımlılıklar (`ISettingsFinanceApprovalPolicyProviderV1`,
  `IErpAuthorityRevalidationService`) mevcut kayıtlar. Tek el yapımı ctor (SQL harness) güncellendi.
- Recovery/release/OpenAPI pin'leri tren head'inde (GOV-D8/D9); bulgu değil. Problem kodu, mevcut kodlar gibi yalnız sabit + frontend
  eşlemesiyle taşınıyor (OpenAPI'de kod listesi yok) — tutarlı.

## Karar uyumu
- S19 = a (bugün ve öncesi, İstanbul iş günü, 503 fail-closed): **uyumlu**.
- İkinci adımda onay/ret yalnız kuraldaki rol; birinci adımda rol yok: **uyumlu** (komut değişmedi; görünüm ve inbox artık hizalı).
- 17.40 "taslağa döndürme: sahip ve yönetici; onaylayan döndüremez": kod `CanAccessAsync` ile uyumlu; RK "onaylayan döndüremez" diyor.
- Onaylayanın salt okunur görünümü: uyumlu; fiş dosyası açma ayrı dal (`documents.files.read` grant'i yok, kodda grant eklenmedi).

## Sonuç
CHANGES. P2-1 (Work idempotent replay'inin 1. adım onaylayanı için 404'e dönmesi) ve P2-2 (50+ bekleyen beyanda tüm masraf kaynağının
Unavailable olması / sessiz truncation) giderilip testle kilitlenirse delta onaylanabilir. S19 uygulaması ve testi doğru ve mutasyonlara
karşı güçlü; önceki P1 (guard) gerçekten kapandı.
