# R17 — AI payının yazarı, A'nın migration dosyaları, önceki gönderen, kasa teyidi (20 Aralık 2026)

Tek R17 kaydı. `hazirlik/27` (§12 dahil) tarihsel kesit olarak korunur. Codex (K-02) R17 için kaynak okudu ve ölçtü; oturumlara
talimat göndermedi, depoya yazmadı, test koşmadı. Aşağıdaki yerel sonuçlar ilgili oturumların beyanıdır.

## 0. Zaman ve kesit

| Olay | Zaman |
|---|---|
| Sinan'ın 8–11 yanıtlarını verdiği an | Bilinmiyor |
| R17'nin orkestrasyonda görüldüğü an | En geç 20 Ara 12.16 UTC |
| İç kanal bildirimleri (ilk uygulama) | 12.17 UTC |
| Okunan doküman ucu | `4167cf3e` (sonrasında `14081728` UX kaydı) |
| main / tren-13 (12.16 UTC) | `e0917ca4db55dbd1796c0c48115b00602cb51dc6` / `7040b66cf6d22e2faa124efeea4e60d0d8696d9d` |
| Açık PR | 57, 53 taslak |
| `claude/tren-13-k3-1445-aday` uzakta | Yok |

## 1. Sinan'ın doğrudan yanıtları (değiştirilmeden)

8. Kalıcı adayın AI payı: "Hepsini tamamlamak istiyorum mantıklı olan hangisi ise"
9. A'nın iki migration'ı: "A kendi dalında iki Designer dosyasını ve Sales snapshot'ını doğru sırayla üretsin. Birleşik adayda tekrar doğrulansın."
10. Önceki göndericinin onay hakkı: "Mantıklı olan hangisi ise onaycı herzaman gönderilenler değişse bile onaylayabilir"
11. Kesin kayıtta teyit: "Kasa çıkışı gerçekleşti" teyidi zorunlu olsun. Bankada "Banka sonucu gerçekleşti" kalsın.

8'deki "hepsini tamamlamak" başka maddeler (4–7) için toplu onay sayılmaz.

## 2. Uygulama tercihleri (orkestrasyon; alıntı değil)

- **8 → yazar:** Mevcut #1465 sahibi (AI arka uç oturumu). Gerekçe: #1441 yazarının Finans değişikliğini koruyup ayrı bir
  yazarın AI kayıtlarını denetlemesi ve dosya çakışmasını önlemek. 19 Aralık "Gönderip beklesin" sınırı yalnız dosya 4'teki
  AiAskService ve dosya 5'teki iki AI kaydı için kalkar; teslimden sonra yeniden bekler. #1465 yeniden açılmaz; AI ürün kodu,
  model çağrısı, başka AI işi, yeni oturum yok; K-01, O-7, CC-005 değişmez.
- **9 → sıra:** Snapshot başlangıçta 7040b66c ile aynı (`b509f5bd`) doğrulanır; önce 20261220090000 Designer (dört bağlantı
  tablosu), sonra 20261220100000 Designer (+ üç sevk talebi tablosu) ve son snapshot. Öznitelikler kısmi sınıflarda birer kez;
  Up/Down, 52621/52622 korunur. Test sırası önerisi (TakeLast(14), 12 ad aynen + iki yeni ad) teknik öneridir; A'nın doğrudan
  regresyon testi olarak mevcut yetkisinde değerlendirilir, değilse yalnız bu fark bekler.
- **10 → yorum:** Bağımsız onaycı, değişen ödemenin yeni sürümü açıkça tekrar gönderildikten sonra onaylayabilir; yalnız eski
  sürümü göndermiş olmak kalıcı engel değildir. Hazırlayan, başarılı düzenleyen, son gönderen dışlamaları; yetki, şirket ve sürüm
  denetimi korunur. Eski ekrandan eski sürüm onayı geçmez, eski onay taşınmaz. Bu yorum hazırlayan dışındakine gönderim izni
  vermez: bankada R8 (KARARLAR 98–102) ve ADR-PRT-002 151–156 esas.
- **11 → metin:** treasuryKind Cash → "Kasa çıkışı gerçekleşti", Bank → "Banka sonucu gerçekleşti"; ikisi de zorunlu, önceden
  işaretsiz, sürüm değişince taşınmaz. Yeni alan, migration, banka referansı şartı veya baskı izni yok. Taslak PR'ı yayıma açmaz.
- **Yerel ortam (teknik yorum):** Kendi izole ortamında SDK, kilit dosyasına göre paket kurulumu ve mevcut Docker ile geçici SQL
  Server karar 3'ün uygulama yöntemi. Ortak sunucu, gerçek veri, ücretli kaynak, ayrıcalık yükseltme, cihaz, Actions, tren,
  main, tarayıcı provası, O-5 dışarıda. Önceki izinsiz koşulara geriye dönük onay yok.

## 3. Teknik bulgular (Codex R17 ölçümü + oturum beyanları)

- **Kalıcı aday:** Yerel A `8fcf3a8c`, E `3b057dd9` (5 dosya, +19/−12); uzakta değil. Üretici ve recovery/release koşularının
  sonucu kayıtta yok — trenden komut/SHA/çıktı/exit istendi. 2 ve 3'teki listeler birebir aynı (87), yalnız
  ExpensePaymentRejections eklenince 88. Altı mimari parmak izinin tam değerleri ve beş finance.txt adı R17 metninde; dosya 4'te
  üç Finans kaydı + AiAskService, dosya 5'te iki AI aracı. Beş `.Find` bellek içi katalog okuması (AiToolCatalog 75–76;
  AiDecisionIndex 53; AiReleaseKnowledge 50). Dosya sayısı: 5 + 3 + 2, ortak dosya 4 bir kez → 9.
- **A:** addbdfaa'da 3.351 geçti / 3 kaldı (tam Satış paketi geçmedi). Ayrı K3 bulgusu: CK_ContractAllocationRevisions_Facts
  (SalesDbContext.ContractCommitments.cs 109–117; AddContractCommitments.cs 97) pozitif artışta iki iz alanı boşsa geçirebiliyor;
  domain (SalesContractCommitment.cs 629–644) bağımsız onay arıyor. 20 t → 22 t örneği; normal akışta yetkisiz artış gözlenmedi.
- **#1501:** İkinci bir düzenleme yetkilisi düzenlemeden gönderebiliyor (Submission.cs 39–62, Pages 537–539, Tests 33–42; İnceleme
  B P3-1) — R8 ile fark. Kasa onay kutusu (Pages 545) türe bakmıyor.
- **#1502:** A 6430025124 (P2) ve B 6430034766 (P1) aynı kök: Onaylarım yolunun grup durdurma kontrolünü atlaması. Tek kök.
  GitHub durumu COMMENTED. Beş V2 işlem kapsamda.
- **#1497 154abd2b:** #1498 birleşimi gerçekleşti (R15 "olduğu gibi birleşirse" uyarısı kapandı); 13→14 ve lateAcceptance kaynakta.
  "Fatura" metni açık. İnceleme 0/2. İptal edilen CI 50620741115 içinde Release manifest exact-source proof (iş 156197587276)
  başarısız; neden logla kesinleşmedi; yeniden koşu yok.
- **#1499:** B'nin üç P2'si ayrı; 9/12 new( farkı tren adayına katılmaz.

## 4. İç kanal bildirimleri (12.17 UTC teslim)

#1465 sahibi (dar görev; erişim teyidi istendi), tren (devir sırası + üretici sonucu), #1441 yazarı (2/3/4-Finans), A (9 sırası,
test önerisi, CK bulgusu), Finans (10/11, R8 farkı, #1501 taslak), mutabakat/Mikro (#1502 öncelikli, #1497, #1499), B (10/11 bilgi,
baskı sınırları). Alındı teyitleri §5'e eklenecek.

## 5. Alındı ve sonraki ekler

### 12.18 UTC — alındı teyitleri ve yanıtlar

- **#1465 sahibi:** alındı, erişilebilir, bekliyor; kapsamı doğru özetledi (yalnız aday dalı, tren devrinden sonra; 4'te AiAskService,
  5'te iki araç; kaynak ve normalizasyon doğrulaması; PR/AI ürün kodu yok; teslim sonrası bekleme).
- **#1441 yazarı:** alındı; yalnız kaynak okudu, koşum yok. Üç Finans parmak izinin tek kaynağı #1445 `70b657cb71`: FinanceDbContext'e
  ExpensePaymentRejections (CK_ExpensePaymentRejections_Shape, UX Payment, IX Account, şirket filtresi, FK Restrict, append-only) ve
  ExpensePayment CK RecordApproval dalları + concurrency token; FinanceModuleExtensions'a iki DI kaydı; ExpensePaymentService
  +69/−12, yeni okuma yalnız filtreli AsNoTracking, SqlClient değişmedi, 5→9 new( RecordApprovalView'un dört sonuç nesnesi.
  IgnoreQueryFilters/ExecuteSql/FromSql eklenmemiş (beyan; inceleme kanıtı değil).
- **Finans:** alındı; #1501 taslak. Kabul listesi görev kaydına yazıldı (bankada yalnız hazırlayan gönderir; tarihçe kısıtı yok;
  türe göre iki teyit metni; doğrudan/Work eşliği testleri; Submission.cs pin; AG-058-54 ayrı). Uygulama ayrı yazım izni ve yeni
  başta iki tam K3 incelemesi ister. **Yeni NEEDS-SINAN:** kasa tediyesinde de yalnız hazırlayan mı gönderir? (Finans önerisi:
  bankayla aynı kural, yeni rol yok — öneri, karar değil.)
- **B:** alındı; baskı tarafında kod değişikliği gerekmiyor (orijinal dekontlu kalıcı gönderim başına tek iş, dekontsuz baskı yok,
  tekrar ikinci kopya üretmez, kasa tetiği yok). Finance outbox olayı ve abonelik bağlantısı B'de açık.
- **Mutabakat/Mikro:** #1502 tek kök: guard uç adına bağlı, Work dağıtıcısını görmüyor; düzeltme yönü: beş V2 işlem, kasa tediyesinde
  gerçek TreasuryKind, sınıflanmamış yazma ucunu kırmızı yapan ters yön koruması, otomatik tetik yalnız asOf = iş günü (GET yan
  etkisini ayrı K3 komutuna taşıma önerisi). Varsayılan kapalı. Düzeltme sonrası iki tam inceleme.
  **#1497 CI 50620741115 / iş 156197587276 nedeni (log):** `Reviewed risky C# compilation source surface drifted: expected
  count=2140 … actual count=2153 …` → `Accepted recovery inventory could not be reproduced`. #1497 zinciri (M1+M1b+M1c+M2) 13
  riskli kaynak ekliyor; GOV-D8 gereği pin tren başında üretilir. **Sonuç:** bu zincir trene girdiğinde kalıcı adayın 2.145'i
  geçerliliğini yitirir; recovery sabitleri o birleşik ağaçta yeniden üretilmelidir (dokuz dosyalık adaya katılmaz).
  "Fatura" → "açık kalem" düzeltmesi geliyor; yeni başta iki tam inceleme.

### 12.24 UTC — A karar 9 sonucu (oturum beyanı; yerel)

- Dal `claude/baglanti-talepler-20261220` @ `f505e735fe312be7b90868e31edf395cf87e7dad` (önceki addbdfaa). Başlangıç snapshot blob'u
  b509f5bd doğrulandı (A'nın klonunda 7040b66c commit'i yok — sığ klon; blob hash ile karşılaştırıldı).
- Araç: EF Core Design 10.0.8 IMigrationsCodeGenerator (dotnet ef yolu), DB yok. Designer 1 ara modelden (sevk talebi tabloları
  scratchpad'de geçici Ignore ile dışarıda; dala girmedi): 4 bağlantı tablosu, ShipmentRequest 0. Designer 2 ve snapshot tam modelden:
  +3 sevk talebi tablosu; snapshot b509f5bd'ye göre +557/−0. [DbContext]/[Migration] öznitelikleri el yazımı ana dosyalardan
  kaldırıldı, yalnız Designer'larda. Up/Down, kimlikler, 52621/52622 aynen.
- Test: SalesPersistenceModelTests 12 ad korundu + iki ad, TakeLast(14), sıra ve HasPendingModelChanges kontrolü aynen.
- Düzeltilmiş tekrar (ayrı): Sales.UnitTests derleme exit 0; filtre exit 0 — 198/198; **tam Sales paketi exit 0 — 3.354/3.354**;
  Api derleme 0 uyarı/0 hata. SQL atlandı (Docker daemon yok). İnceleme ve CI kanıtı değildir; birleşik adayda yeniden doğrulanacak.
- **Ayrı K3 bulgusu (düzeltilmedi):** CK_ContractAllocationRevisions_Facts "(ikisi NULL) VEYA (Delta>0 ve ikisi dolu ve onaylayan ≠
  RecordedBy)" → kanıtsız pozitif artış (20 t → 22 t) ve kanıtsız Bind DB'de geçer; onaylayan ≠ gönderen DB'de doğrulanamaz
  (SubmittedBy saklanmıyor). Bugünkü tüm yollar domain'den geçiyor; açık veri korumasında. Öneri: kısıtı eşdeğerliğe çevirmek
  (Delta>0 ⇒ iki kanıt dolu ve onaylayan ≠ RecordedBy; Delta<0 ⇒ ikisi NULL) — henüz uygulanmamış aynı migration'ın gövdesinde;
  isteğe bağlı CoveredBySubmitter sütunu yeni şema kararı. **Sinan'a soruldu.**

### 12.25 UTC — tren yerel kanıtı (karar 3; çalışılan SHA `3b057dd98fdb089e7dd7bd6ecf1122dd4ef34de7` = 7040b66c + A + E)

1. `python3 -I -S -B tools/generate_recovery_surface_inventory.py --repository-root . --source-commit 3b057dd9…` → exit 0.
2. `print_recovery_actuals.py` → tüm satırlar ok, DRIFT yok: riskli 2.145 / ada5539b, DbContext 21, migration 461 / 6497982c, audit 50.
3. `run_unittest_shards.py --start-dir tests/recovery_surface_inventory --shards 4` → exit 0, 51 test.
4. `run_unittest_shards.py --start-dir tests/release_manifest --shards 4` → exit 0, 16 test.
5. `verify_rcsi_relational_acceptance.py` yüklemesi → BROAD_INVENTORY_ERROR=None, BROAD_DISCOVERY_COUNT=3.131.

- #1441 yazarı B/C'yi aynı tabanda yalnız yerel hazırladı: uç `d730abb3aa95e40625675afe24b1b036668c0a42`, ağaç
  `6f8233d0fe5f61792e4e0d96ecd51e7a4659068b` (70de79aa → b6823d18 → d730abb3). ArchitectureTests 421/424; kalan 3 yalnız AI (D payı).
  Guard'daki finance.txt özeti (:418) 919ab6da → 258c22c9 Finans kısmında güncellenecek.
- Yayım planı: 21.00 UTC sonrası tren A+E'yi `claude/tren-13-k3-1445-aday`'a yayımlar ve uç/ağaç SHA'sını yazar; #1441 yazarı B/C'yi o
  uca cherry-pick edip push eder; sonra #1465 sahibi. Hiçbiri henüz uzakta değil; inceleme 0/2.

### 12.29 UTC — #1500 sahibi (masraf oturumu) R16 alındı

- Sahiplik teyit edildi. Plan (beyan): DI döngüsünü lazy çözümlemeyle kırmak, gerçek host üzerinden Documents + /expense-claims
  regresyonu, gerçek adaptör ve yetki sınırı testleri; #1472 ile ortak rol dosyalarında yalnız kendi adları (manual-receipt.approve
  satırı çıkıyor). Yeni PR/rol yok. Orkestrasyon: ortak rol dosyasında sahip/taban doğrulaması, satır çıkarmanın gerekçesi, yeni
  izin/rol/grant yok, Docker yoksa SQL "atlandı", yeni başta iki tam inceleme hatırlatıldı.
