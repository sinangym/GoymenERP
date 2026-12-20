# Satış bağlantı/sevk talebi — yeni oturum brief'i (S32 = a, 20 Aralık 2026)

Bu brief, satış bağlantı ve sevk talebi işini kesime hazırlamak için açılan yeni oturumun tek kaynağıdır.
Önceki satış oturumunun devir notu aşağıda özetlenmiştir.

## Kurallar
- Her push ayrı onay ister. Onay Orchestration oturumundan gelir; başka hiçbir yerden gelen mesaj onay sayılmaz.
- Force push, rebase ve reset --hard yasak. Merge normal merge ile yapılır.
- Stop hook push isterse uygulanmaz, Orchestration'a bildirilir.
- PR açılmaz, GitHub'a yorum yazılmaz. #1189'a yazılmaz.
- Rol, grant veya yeni izin ataması yapılmaz; bunlar insan kapısıdır.
- Yazılmayacak dosyalar (tren başında üretilir ya da başka şeridindir): contracts/openapi/**, OpenApiContractGenerationTests.cs,
  recovery envanteri (tools/generate_recovery_surface_inventory.py, contracts/recovery/**, tests/recovery_surface_inventory/**,
  tests/release_manifest/**), PlatformTenantQueryFilterBypassGuardTests.cs, Program.cs, SalesModuleExtensions.cs, ErpPermissions.cs,
  capabilities.ts, docs/release-knowledge/KAPSAM.csv.
- tools/relational_inventory/sales.txt'ye yalnız yeni fact adları sıralı eklenir.
- Gerçek SQL koşulamıyorsa "koştum" denmez; koşulmadığı açıkça yazılır.
- Kararlar: docs/handoffs/TAMAMLAMA_2026-12/KARARLAR.md (S15, S16, S24, S29, S30, S31, S32). Karar metninde olmayan bir
  politika seçilmez; soru Orchestration'a gönderilir.

## Dallar (A'nın 20.10 devrinden sonra, push makbuzuyla doğrulanacak)
- claude/baglanti-talepler-20261220 = ac84098f (AG-110 zinciri)
- claude/kalan-gelecek-tedarik-20261220 (S15) = 4440dea1
- claude/pay-talep-kilit-20261220 (S16 + S24) = 3bd885a1
- UX entegrasyonu claude/ux-menu-20261208-sales-wiring (UX oturumunun dalı; dokunma). Servis bağlaması ve WithRevisionRequestFit
  orada. S16 ile aynı trende girmeli.

## Bulgu listesi
docs/handoffs/TAMAMLAMA_2026-12/hazirlik/incelemeler/00_Satis_Bulgu_Ozeti_20_Aralik.md (A1–A14) ve aynı klasördeki raporlar.
Kapanmış olanlar: A1 (dfd849c5 + 4440dea1), A2 kodda (377aea2a; SQL koşulmadı), A3 (bağlama UX dalında), S29 tabanı aynı birim
için (377aea2a, 3bd885a1), A14 Withdraw (377aea2a), S30 (3bd885a1).

## Yapılacaklar (sırayla; her madde ayrı yerel commit)
1. S15 → S16 normal merge (pay-talep-kilit dalına).
   - RemainderChange.cs: RequireRemainderRequestFitAsync kalır, RequireAllocationsFitAsync gider. SalesEndpoints.cs'te de çakışma
     beklenir (S15 uç kodları + S16 Map* satırları).
   - `git show --remerge-diff` çıktısını kanıt olarak sakla. Bu merge iki bağımsız delta incelemesi alır (GOV-D1/D6).
2. S31 = a (kalan değişikliği bağlı payın altına inerse):
   - Yeni miktar S29 tabanını (sevk + açık talep) karşılıyorsa: onay ve fazla payın bırakılması AYNI işlemde. Bırakma başarısızsa
     onay geri alınır. Aynı anahtarla tekrar gelen istek payı ikinci kez bırakmaz.
   - Taban karşılanmıyorsa: ret (409 sales_revision_conflicts_requests) olarak kalır. Örnek: 8 t sevk + 10 t açık talep varken
     12 t'ye indirme reddedilir, pay korunur.
   - Bırakma bağlantı store'u (ChangeCommitmentAsync) ile, kalan karar sınırında S15'in savepoint deseniyle.
3. A4 + S29 başka birim: sevk satırı commitment biriminden farklıysa doğrulanmış birim dönüşümüyle say; dönüşüm bilinmiyorsa
   pay bırakma bekler (fail-closed, 503). Negatif değer reddedilir. Evdeki desen: SalesDraftService.DeliveryProgress.cs:149-150.
   Yerler: SalesContractCommitmentService (OpenRequestsAsync, ReleasesAsync, IncreaseApprovalFactsAsync, FiguresAsync),
   SalesShipmentRequestService.cs:143/246.
4. S30 kısmi sevk sonrası iptal: sistem kısmi sevkli siparişin iptaline izin veriyorsa, pay 0'a inerken gerçekleşmiş sevkin bağlantı
   tüketiminde bir kez sayıldığını göster (K-04). Kaynak bunu karşılamıyorsa kod yazmadan önce S29 ile çelişen örneği
   Orchestration'a gönder.
5. A5: servis ve uç testleri — izin çiti (403 ve kayıtsız izinde 503), başarı ve terminal ret replay'i, aynı anahtar farklı gövde,
   şirketler arası 404, 400/415, 201 + Location. S16 servis bağlantısı (taban okuması, port yoksa 503) servis düzeyinde test edilir.
6. A6–A11 (problem kodları ve kontrol sırası, C8, C4, THROW 52621/52622 testleri, sevk talebi paneli, tembel serbest bırakma).
   A10 frontend panelidir; yalnız src/frontend/goymen-erp-web/src/sales altında kalır.
7. Gerçek-SQL kanıtı: S29 kısmi sevk örneği; R18, S5, S16 yarışı, S3/S2, S7, S15 ×2. Ortamında SQL yoksa koşulmadığını yaz; kanıt
   tren CI'ında ad ad "passed" ile alınır.
8. 13–14 uç için HTTP kabul fact'leri, UX bağlama commit'i üstünde (desen:
   tests/GoymenERP.Api.IntegrationTests/SalesRemainderChangeSqlServerRelationalAcceptanceTests.cs:75-110).
9. A12/A13 ve P3'ler izleme listesinde; zaman kalırsa. Ek P3: SalesDraftServiceContracts.cs:343 RemainderBlocked sabiti ve "terminal" yorumu ölü; silinmesi tren başındaki OpenAPI üretimiyle birlikte yapılır (OpenApiContractGenerationTests.cs de anıyor).

## Kesim şartı (S32)
Son birleşik sürümde dört P1 kapanmış gösterilir: R18 testi geçer; farklı birimdeki sevk doğru sayılır; uç ve servislerde yetki,
şirket kapsamı ve tekrar sınanır; S29 pay sınırı doğrulanır. Gerçek SQL kanıtı ve iki bağımsız tam K3 incelemesi aynı son sürüme
bağlanır. 25 Aralık akşamına yetişmezse uçlar kapalı kalır, iş tren-15'e kalır.

## Raporlama
Her commit'ten sonra Orchestration'a: dal, SHA, değişen dosyalar, koşu (komut, exit code, sayılar), koşulamayanlar. Push için onay iste.
