# R18 — Altı doğrudan karar (4–7, 12–13) ve finance.txt "582" ayrımı (20 Aralık 2026)

Tek R18 kaydı. `hazirlik/28` (12.24, 12.25, 12.29 UTC ekleri dahil) korunur. Codex (K-02) R18 için GitHub'da yalnız kaynak ve
durum okudu; oturumlara bildirim göndermedi, kod yazmadı, test çalıştırmadı.

## 0. Zaman ve kesit

| Olay | Zaman |
|---|---|
| Sinan'ın altı yanıtı | Aynı görüşmede; saat görünmüyor (belgeye eklenme/ulaşma saati karar saati değildir) |
| R18'in orkestrasyonda görüldüğü an | En geç 20 Ara 12.40 UTC |
| İç kanal bildirimleri | 12.41 UTC (A, Finans, koordinatör, mutabakat/Mikro, masraf, tren, #1441 yazarı) |
| Okunan doküman ucu | `734984dd` |
| tren-13 / main | `7040b66cf6d22e2faa124efeea4e60d0d8696d9d` / `e0917ca4db55dbd1796c0c48115b00602cb51dc6` |
| `claude/tren-13-k3-1445-aday` uzakta | Yok; aday SHA yok, inceleme 0/2, PR ve koşu yok |
| Açık PR | 58, 54 taslak (#1497–#1503 taslak) |

## 1. Sinan'ın doğrudan kararları (özgün soru ve yanıt; ek serbest metin yok)

4. *Koordinatörün sizden aldığı kart yanıtlarını hangi koşulda teyit sayalım?* — "Özgün soru, seçilen yanıt, ek metin ve zaman doğrulanabiliyorsa kabul edilsin. Ortak hesap yorumu tek başına yetmez."
5. *Onaylı 4.000 kg'lık teslim dilimi tam gelirse 10.000 kg siparişte o teslimin farkı 0, sipariş kalanı 6.000 kg olsun mu? (G'nin iki dosyası ve doğrudan testleri)* — "Evet. Onaylı dilim bağlıysa dilimin kalanı, hiç bağ yoksa açık sipariş satırının kalanı kullanılsın. G yazabilsin."
6. *Mikro fiş numarası aynı şirkette hangi yıla göre tekil olsun? Belge 31 Aralık 2026, muhasebe tarihi 2 Ocak 2027.* — "Muhasebe tarihinin takvim yılı, örnekte 2027."
7. *Üç fişten birinin cari eşlemesi veya Mikro kodu eksikse nasıl ilerleyelim?* — "Eksik fişten kaynağına geçip düzeltelim. Çözülemezse o fiş gerekçesiyle beklesin, hazır ikisini kullanıcı ayrıca seçip aktarabilsin."
12. *İlk bağlantı kaydında ve miktar artışında (20 t → 22 t) sipariş revizyonu ve bağımsız onaylayan bilgisi eksikse veritabanı da kaydı reddetsin mi?* — "Evet. A, henüz uygulanmadığı doğrulanan migration'ı ve doğrudan testlerini kendi dalında düzeltsin. Yeni sütun eklenmesin."
13. *Kasa tediyesini kim onaya gönderebilsin? (Finans'ın yalnız kendi çalışma dalında hazırlaması; #1501 taslak, push/birleştirme yok)* — "Bankadaki gibi yalnız hazırlayan göndersin. Finans iki türü ve doğrudan testlerini yerelde düzeltsin."

## 2. Uygulama karşılıkları (orkestrasyon/Codex; alıntı değil)

- **4:** Kartta özgün soru + seçilen yanıt + ek metin (yoksa "yok") + doğrulanabilir zaman birlikte. Yalnız sorulan kapsam. Ortak hesap
  GitHub yorumu/saat tek başına kanıt değil; çelişki/eksikte yalnız o madde açık; toplu geriye dönük izin yok. #1189/7886712243
  (ikinci masraf onayı) ölçütü sağlarsa "yalnız kuraldaki rol" yalnız o adım için; #1189/7885648616 aynı ölçüt. Koordinatörden kart
  kayıtları istendi.
- **5 (G, AG-177):** PurchaseOrder.cs, PurchaseAcceptanceParticipant.cs ve doğrudan testleri açıldı (22 Aralık; takvim öne çekilmez).
  Beklenen miktar = bu kabule bağlı geçerli onaylı dilimin karşılanmamış kısmı; bağ yoksa açık satır kalanı. 10.000/4.000 → dilim
  farkı 0, satır kalanı 6.000; dilimde önce 1.500 kabul edilmişse 2.500 ile tamamlanır; bağsız 10.000'e 4.000 → eksik 6.000 (%60),
  tek başına otomatik ret değil. 7040b66c'de istek sözleşmelerinde dilim kimliği yok (PurchaseGoodsReceiptContractsV1 9–13,
  BatchContractsV1 18–30, IPurchaseAcceptanceParticipantV1 28–48); LineSchedule 8–15 onaylı siparişte termin değişebiliyor → takvim
  satırı tek başına bağ değil. G önce kalıcı dilim kimliği/sürüm/onay/tüketim bağını gösterir; uydurma yok; geçersiz/tüketilmiş/eski
  bağ ≠ "bağ yok". Ek ortak dosya gerekirse tam dosya + sahip bildirilir. GoodsReceiptBatch 94–102/433–435, Participant 238–240,
  PurchaseOrder 518 çift kontrolü; kg sapması ve fazla teslim ayrı; F/#1451, O-4, ortak sözleşme, yetki, ön yüz açılmaz.
- **6–7 (Mikro, AG-035):** Şirket + muhasebe takvim yılı + numara; #1499 6e0e1487 AccountingMikroExportV1 347 ve migration 34/76/84
  aynı kaynak; ikinci yıl alanı yok. Eksik fiş: "Eksik bilgiyi tamamla" → doğru kaynak; dönüşte sunucuda yeniden değerlendirme;
  kullanıcı hazır ikisini seçer; sessiz dışlama ve otomatik kısmi aktarım yok; Store 203–229 üçünü birlikte reddetmesi uyumlu olabilir.
  Kod eksikliği ≠ geçmiş eşleme eksikliği (589–652 kayıt anı eşlemesi); eşleme ekranı kapalı, yetkili yol kanıtlanacak.
- **12 (A):** Önkoşul: 20261220090000'ün hiçbir veritabanına uygulanmadığının dağıtım/uygulama kayıtlarından doğrulanması (Docker'ın
  çalışmaması kanıt değil). Sonra yalnız CK_ContractAllocationRevisions_Facts onay kanıtı koşulu; iki Designer (451) ve snapshot (448)
  modelle uyumlu; yeni sütun yok; gönderici≠onaylayan ve 22 t kapsamı uygulamada kalır.
- **13 (Finans):** Yerel dalda banka+kasa için yalnız güncel kaydın ilk hazırlayanı gönderir (sunucu Submission.cs 39–62, ekran 537–539,
  testler 33–42 / 355–368); kasa/banka teyit metinleri (445–453, 545). #1501'e push yok.

## 3. Teknik bulgu — "582"in iki anlamı (bellek hesabı; sabit veya talimat değil)

| Kaynak | Finans SQL test adı | Tablo listesi |
|---|---|---|
| 7040b66c tabanı | 577 | 87 |
| Dokuz dosyalık aday hedefi | 582 | 88 |
| #1501 8790547a | 582 | 97 |
| #1500 407b326d | 581 | 91 |
| #1503 51ac1941 | 583 | 91 |

- #1501'in 582'sinden yalnız 577'si adayla ortak; beş RecordFirst testi kaynakta var, listede yok; 97 tabloda ExpensePaymentRejections yok.
- #1503 (#1500'ü içerir): beş RecordFirst listede yok; 91 tabloda ExpensePaymentRejections + üç masraf beyanı tablosu var.
- Varsayımsal birleşimler: aday+#1501 587/98; aday+#1503 588/91; üçü 593/101. Sonraki birleşimde ad/tablo birebir karşılaştırılıp o
  ağacın sabitleri yeniden üretilir. #1497'nin 2.153'ü ve aritmetik toplamlar gelecekteki aday için kabul edilmez.

## 4. PR durumu (GitHub kesiti; yerel beyan, COMMENTED metni ve K3 kabulü ayrı)

- #1499 6e0e1487: yeni baş 0/2 (eski A/B 2bede305'e ait); UI başarılı, CI dahil üç koşu iptal. Karar 6 kodla uyumlu görünüyor; 7'nin
  uçtan uca akışı ve eski P2'lerin yeni incelemesi açık.
- #1497 154abd2b: 0/2; "fatura" → açık kalem düzeltmesi bekleniyor; 1.440 TL geç kabul notuyla ikinci kez düşülmez.
- #1502 3aeee44a: aynı Onaylarım boşluğu (A P2, B P1) tek kök; kanıt bekleniyor; karar 13 durdurma gruplarına cevap vermez.
- #1500 407b326d: 0/2; son değişiklik yalnız beş Finans testinin migration sırası beklentisi; döngü/okuyucu/yetki/tekrar çözümü
  görünmüyor. CI 50624623215 başarısız.
- #1503 51ac1941 (ikinci ebeveyn #1500 407b326d): 0/2; yazar beyanı 6 sentetik SQL + 3.332 Finans birim geçti. CI 50625199740 başarısız.
  İki CI'da SQL regresyon A/B/C, recovery, release işleri başarısız; ilk hata logları görülmeden ortak kök yazılmaz; yeniden koşu yok.
  Hedefli: Decision.cs 76–106/190–219 ret matrise girmiyor; kural sürümü değişirse ikinci adım; 209 UTC günü (1 Ocak 00.15 TR = 31 Aralık UTC).

## 5. Değişmeyenler

AG-007, AG-176, A'nın 30 t / 18 t ve AG-058-41, AG-058-54, dört hat takvimi; 21 Ara C/D/E, 22 Ara G/H, 23 Ara Prova-2, 24 Ara AG-182.
O-5 beklemede (R15 bitti; 1.107 / 130 / 62; AG-058-56 aday). 13 oturum sınırı. Yerel sonuç inceleme/CI kanıtı değildir.

## 6. Alındı ve sonraki ekler

### 12.50 UTC — #1500 / #1503 CI ilk hata kanıtı (orkestrasyon log okuması; yeniden koşu yok)

| Koşu / iş | İlk gerçek hata |
|---|---|
| #1500 50624623215 — Prior SQL failure regression A/B/C (ör. 156209692156) | `Broad SQL Server relational discovery must retain the exact 3143-test reviewed inventory`: beklenen 3.143, keşfedilen 3.148; eksik yok, fazla = **beş RecordFirst testi** (finance.txt'te yok) |
| #1503 50625199740 — Prior SQL failure regression A/B/C (ör. 156211507671) | Aynı: 3.145 beklenen, 3.150 keşfedilen; fazla = aynı beş RecordFirst testi |
| #1500 Recovery / Release exact-source proof (156209692384 / …481) | `Reviewed risky C# compilation source surface drifted: expected count=2140 … actual count=2169` → `Accepted recovery inventory could not be reproduced` |
| #1503 Recovery / Release (156211507461 / …741) | Aynı, actual count=2174 |
| İki koşuda Backend build/test, SQL relational acceptance, Frontend lint/test/build | Toplayıcı işler (`BACKEND_TEST_GROUPS: FAIL …every TestSDK worker`, `Every SQL shard … must succeed`); ayrı kök değil |

- **Sonuç:** SQL regresyon kırmızısı tren adayının A payının (finance.txt beş ad) düzelttiği aynı açık; dal kendi kodunda değil, tabandaki eksik
  envanterden. Recovery/release kırmızısı GOV-D8 gereği iş PR'ında pin üretilmemesinden (2.140 tabanı; #1500 +29, #1503 +34 riskli kaynak).
  Bu sayılar o dalların kendi ağaçlarına aittir; tren adayına veya gelecekteki birleşime sabit olarak taşınmaz.

### 12.55 UTC — alındı teyitleri, kart doğrulaması, A ve #1499

**Karar 4 uygulaması — koordinatör kartları.** Koordinatör dört kartın kaydını iletti; orkestrasyon her birini koordinatör oturumunun
olay kaydından (get_event, olay kimliğiyle) ayrıca okudu. Dördünde soru, seçenekler ve açıklamaları, seçilen yanıt, zaman ve kullanıcı
izin kaynağı görünüyor; ek metin yok. Ölçüt sağlandı; her yanıt yalnız sorulan kapsamda geçerli:

| Kart (UTC) | Soru (kısa) | Seçilen | Kapsam / not |
|---|---|---|---|
| 09.49.47 | Banka ödemesinde "onaya gönder" için yeni durum canlıdan önce? | "Evet, şimdi yapılsın (Önerilen)" | Yeni durum canlı öncesi. Seçenek açıklamasındaki "eski taslaklar doğrudan onaylanabilir" kısmı R16 karar 2 ile değişti (eski taslaklar da gönderim ister). |
| 09.51.57 | Yazılım oturumlarında yerel derleme/test? | "Yerel test serbest (Önerilen)" | R16 karar 3 daha dar ve sonradır; onun sınırları geçerli. |
| 11.15.18 | Aynı fiş/fatura görüntüsü iki kez kullanılabilsin mi? | "Hayır, engellensin (Önerilen)" | Masraf beyanı: içeriği birebir aynı fiş şirkette yalnız bir beyan satırına bağlanır. #1189/7885648616 bu kapsamda teyitli. |
| 12.29.36 | İkinci masraf onayını kim verebilir? | "Yalnız kuraldaki rol (Önerilen)" | Yalnız ikinci onay adımı; ilk onaylayan ve beyan sahibi veremez. İlk adım, ret, rol ataması, matris için onay değil. #1189/7886712243 bu kapsamda teyitli. |

**Mutabakat/Mikro:** R18 alındı. Karar 6: #1499 zaten takvim yılı; inceleme kontrol listesi verildi. Karar 7: #1499'a dokunmadan
yeni dilim K1c `claude/ip17-k1c-eksik-fis-ekrani` (#1499 üstüne; uzakta henüz yok) — eksik fiş ekranı, kaynağa geçiş/dönüş, sunucuda
yeniden değerlendirme, kullanıcı seçimi, `rows[i]` ile uygunluk kaybı, sessiz dışlama yok; eşleme ekranı kapalıysa eylem yerine neden.
**#1499 6e0e1487: iki tam K3** 6430232413 (A) ve 6430245302 (B), GitHub COMMENTED; B'nin üç P2'si kapandı (beyan); yıl testleri yeşil;
başka şirkette aynı numara testi eksik (K1c'ye). Trene giriş istendi → orkestrasyon: şimdi yok (dondurma 21.00 UTC; taban #1477
a0bd4214 taslak ve önce girmeli; R10 21.05 değerlendirmesi; grant insan kapısı). Tren de aynı adayı "kayıt için" bildirdi; önerilen sıra
#1477 → #1499 ve #1476 → #1493 → #1498 (→ #1497); her ikinci giren Accounting snapshot'ını modelden yeniden üretir; recovery sabitleri
birleşimde yeniden üretilir.

**A (karar 12) — `ac84098f0623f3a4695d059f0550759aa45f84d4`** (önceki f505e735):
- Önkoşul doğrulandı (beyan + dayanak): migration yalnız bu dalda (ilk commit 0d47a1284, 19 Ara); main ve tren-13 ağaçlarında 0; daldan PR 0,
  Actions koşusu 0, GitHub deployments 0 (Environments API 403 — tek başına kanıt sayılmadı); kod aramasında ad 0; kurulum rehberi E2'ye
  göre şema yalnız açık operatör komutu ve pakete bağlı uygulanır, dal hiçbir pakete girmedi.
- Değişiklik: yalnız ContractAllocationRevisionFactsConstraint onay kolu — pozitif farkta iki alan IS NOT NULL, revizyon ≥ 0, LEN(onaylayan)>0,
  onaylayan ≠ RecordedBy (BIN2); negatif farkta ikisi NULL. Diğer parçalar aynen; yeni sütun yok. Migration gövdeleri değişmedi (sabit
  referansı); iki Designer ve snapshot karar 9'un iki aşamasıyla yeniden üretildi, her birinde yalnız HasCheckConstraint satırı değişti.
- Testler: yeni SalesContractAllocationFactsConstraintTests (4: metin pin'i; migration/model/betik eşliği + HasPendingModelChanges; domain
  zinciri; 100 t/20 t → 22 t senaryosu, tekrar, azaltma). Yeni sentetik SQL betiği Scenarios/R18_ContractAllocationRevisionFacts.sql
  (tempdb; 6 kabul, 11 ret) — **koşulmadı (Docker daemon yok)**; C# relational fact eklenmedi (tools/relational_inventory/** yasak yol).
  S5 testi yazılmadı.
- Koşum (yeni uç; ilk deneme CS0246 derleme hatası, düzeltildi; ara koşum 195/196): derleme exit 0; filtre exit 0 — 196/196; tam Satış
  exit 0 — 3.358/3.358; Api derleme 0/0. İki bağımsız tam K3 incelemesi gerekli (üç değerli mantık, iki aşamalı Designer, betik↔sabit eşliği).

### 12.56 UTC — #1441 yazarı B/C yerel durumu (push yok; karar 3)

- Seri 7040b66c üzerinde: 70de79aa (C1 iki kayıt) → b6823d18 (B: 87 → 88, yalnız ExpensePaymentRejections) → d730abb3 (C2: FinanceDbContext
  defdb5c9, FinanceModuleExtensions 8c810af3, ExpensePaymentService 361fedc5) → da09be6a (C3: guard'daki finance.txt özeti 258c22c9, değer
  trenin A ölçümünden). Uç `da09be6aae65f2bdd7d6334faa3446795548a97b`, ağaç `d09388db0aad2a498daeb7d8a859e2d1d5a2b602`.
- d730abb3'te mimari 421/424, exit 1 — kalan 3 yalnız AI (D payı). İzole sentetik konteynerde gerçek SQL: FinanceBankAccount + FinanceDraft +
  FinanceExpensePayment 110/110, exit 0, 28 dk 26 sn. Tablo listeleri adı adına migration'dan alındı.
- Birleşik ağaç (tren A+E + B/C) henüz ölçülmedi; trenin yayımından sonra. Yerel sonuçlar inceleme/CI kanıtı değildir.
- 12.57 UTC tren aktarımı (aynı ölçüm, ayrıntı): SHA d730abb3, ağaç 6f8233d0; izole SQL Server 2022 kapsayıcısı, yalnız sentetik veri, koşu sonrası
  silindi. Komut `dotnet test tests/GoymenERP.Api.IntegrationTests -m:1 -p:OpenApiGenerateDocumentsOnBuild=false --filter "FinanceBankAccount…|FinanceDraft…|FinanceExpensePayment…SqlServerRelationalAcceptanceTests"`
  → exit 0, 110/0/0 (12.24.56–12.55.47 UTC); 88 tablolu iki liste gerçek şemayla eşleşti. Plan: 21.01 UTC'de tren-13 7040b66c doğrulanır,
  A+E (3b057dd9) aday dala push edilir; PR açılmaz.

### 13.04 UTC — Finans karar 13 teslimi (yalnız yerel; push/PR/CI yok; #1501 8790547a taslak)

- Yerel baş `442ece2d4` (üstü 8790547a4, claude/fns-manual-bank-submit, uzakta değil). 9 dosya: Submission.cs hazırlayan değilse
  `payment_submitter_not_preparer` (422, terminal; durum/sürüm/Onaylarım değişmez; banka ve kasa); Pages.tsx gönder düğmesi yalnız
  hazırlayana + sunucu reddi metni + türe göre teyit metni, kutu boş başlar, sürüm değişince sıfırlanır, belirsiz denemenin gövdesi/anahtarı
  korunur; metin dosyası; Tests.Submission ortak banka/kasa teorisi (A hazırlar, B düzenler; B ve başka yetkili gönderemez; başka şirket
  Denied; A gönderir; A ve B onaylayamaz, C onaylar; önceki-gönderen senaryosu korunur); ManualBankSubmission SQL fact'i (yetkisiz 403,
  başka yetkili 422, satır 0/v1, Onaylarım'da yok); Pages.test; README, RK notu, release-knowledge-v1.json yeniden üretildi. Migration,
  OpenAPI, pin, rol değişmedi.
- Yerel koşu (izole sentetik SQL kapsayıcısı): Finance unit exit 0 — 3.399/3.399. **SQL ilk toplu koşu 104/114** — ilk hata "SQL Server not
  accessible" (kapsayıcı düştü; ortam). **Tekrar** aynı filtre exit 0 — 114/114 (doğrudan onay, Work kararı, delegation lease, kasa HTTP/kayıt,
  onay güvenliği, deadlock). Vitest src/finance + src/work 5.340/5.340; tsc temiz; oxlint hatasız.
- Doğrulanmamış: yeni yarış testi yok; E2E koşulmadı. Submission.cs için guard'da ayrı özet yok (R17'deki "pin" ifadesi düzeltildi); İnceleme
  A P3'ünün önerdiği guard girdisi eklenmedi — kalıcı aday trene girdikten sonra ayrı pin adımı. release-knowledge-v1.json birleşimde yeniden
  üretilir.
- **Açık:** iki bağımsız K3 incelemesi yerel başı göremez; PR'sız ayrı bir inceleme dalına push izni Sinan'a soruldu.
