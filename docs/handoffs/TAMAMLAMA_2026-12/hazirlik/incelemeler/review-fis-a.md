REVIEW claude/ip15-masraf-fis-okuma 5e45c5a04b1e1938d986001d9a8c61f5f249d668 VERDICT: APPROVE

Bağımsız K3 incelemesi (yazar oturumdan ayrı; yalnız okuma; build/test/SQL/npm koşturulmadı; GitHub'a yazılmadı).

## Kapsam
- Aralık: f198a8b5c6c8..5e45c5a04b1e (13 dosya, +245/−32). İçerik commit'i ec63a787 + iki merge (6b6be202: ec63a787 × 82680dbe; 5e45c5a0: 6b6be202 × f198a8b5).
- Tam okunan: FinanceRecordDocumentOwnerLinkPorts.cs (taban sınıf + FinanceExpenseClaimDocumentOwnerLinkPort), DocumentOwnerLinkContractsV1.cs, DocumentService.cs diff'i ve CheckOwnerAsync'in bütün çağrı yerleri (DocumentService.cs, .GeneratedStore.cs, .RecordEmail.cs), FinanceExpenseClaimServiceV1.Decision.cs GetForDecisionAsync/ApproverAsync/HoldsRuleRole/SecondStepRules, ViewAsync/Present, receipts.CheckAsync çağrı yerleri, ExpenseClaimDecisionLines.tsx, expenseClaimText.ts, DocumentsPanel'in canUpload/canLink kapıları, dört test dosyasının diff'i, finance.txt, guard pin'i, RK notu + release-knowledge JSON.
- Makineyle doğrulanan:
  - Merge doğruluğu: kod/test dosyası olan 9 dosyanın net diff'i (f198a8b5..HEAD) ec63a787'nin kendi diff'iyle satır satır aynı. f198a8b5 HEAD'in atasıdır (= origin/claude/ip15-masraf-onay). Çakışma çözümleri yalnız 4 pin/doküman dosyasında: net etki +1 yorum satırı, +1 fact (finance.txt), RK paragrafı ve iki hash.
  - finance.txt: 603 fact; ordinal sıralı; yinelenen yok. Guard'ın normalizasyonuyla yeniden hesaplanan SHA-256 = ef1f17911031…ce92, pin'le aynı. Hash elle yazılmamış.
  - release-knowledge-v1.json: bütün kaynakların sha256'sı ve source_set_sha256 yeniden hesaplandı, hepsi eşit. RK-FINANS-MASRAF-BEYANI.md'nin hash'i 678154b6… çıktı.
- Okunmayan ya da doğrulanamayan (doğrulanmış sayılmaz): testlerin gerçekten geçmesi (koşturulmadı); recovery inventory / release manifest / OpenAPI pin'leri (GOV-D8/D9 gereği tren başında üretilir, eksikliği bulgu değil); DocumentsPanel'in tüm iç akışı; m_kararlar_1740.md ayrıca açılmadı (bu dilim 15.15 kararını uyguluyor).

## Değişikliğin özü
- IDocumentOwnerLinkPortV1 artık bir yazma sorusu da soruyor: `CheckWritableAsync`. Varsayılan gövdesi `CheckReadableAsync`'e eşit olduğu için diğer sahiplerin davranışı değişmiyor.
- DocumentService her ekleme yolunda yazma sorusunu soruyor:
  - upload ön kapısı, tarama sonrası ölçüm ve store çiti
  - AppendVersion'da her bağlı kayıt (ön kapı, tarama sonrası, çit)
  - Link hedefi (ön kapı, replay, çit)
  - ListLinkCandidates hedefi (ön kapı ve son ölçüm)
  - upload replay'ini cevaplayan AnswerAsync çitleri
  - RequireWritableOwnerStillAsync (GeneratedStore çiti dahil)
- ListAsync'te kayıt okunabiliyor ama yazılamıyorsa canUpload ve canLink false dönüyor.
- Okuma yolları (List, GetContent, GetVersionContent, ListVersions, Link kaynağı, kopya ifşası) okuma sorusunda kalıyor.
- Masraf beyanı portunda okuma ve yazma ayrı:
  - Okuma önce GetAsync'i dener (sahip ya da manage). Yalnız Denied veya NotFound dönerse GetForDecisionAsync'e düşer. Unavailable ise karar görünümü sorulmadan Unavailable döner.
  - Yazma (ReadForWriteAsync) yalnız GetAsync'tir; karar görünümü hiç sorulmaz.
- Onaylayanın okuma izni GetForDecisionAsync'ten geliyor. Bu yol şunları kendisi kontrol ediyor:
  - approve izni, bekleme sonunda yeniden ölçülür
  - beyan yalnız Submitted veya FirstApproved iken
  - ExcludedDecidersAsync: çalışan, hazırlayan, düzelten, gönderen, taslağa döndüren, ikinci adımda ilk onaylayan
  - ikinci adımda yalnız kaydedilmiş matrisin kuraldaki rolü, geç ölçümle yeniden doğrulanır

## Karar uyumu
- 15.15 / RK, "onaylayan fişleri salt okunur açar; bu yoldan belge eklenemez": UYGUN. Okuma = karar görünümü (onay izni, bekleyen beyan, dışlananlara kapalı, ikinci adımda kural rolü). Yazma = yalnız sahip veya manage okuması. Bu, HTTP testi ve port teorisiyle kilitli.
- "Bir modül başka modülün tablosuna yazmaz": UYGUN.
  - Finance, Documents tablosuna yazmıyor. Port Api host'ta, yalnız IFinanceExpenseClaimServiceV1 okumalarını çağırıyor.
  - Documents, Finance persistence'ını okumuyor.
  - Yazma kararı sahip modülün sözleşme portunda, kaydı Documents yazıyor.
- documents.files.read grant'i insan kapısı: UYGUN. Diff'te grant, rol, seed ya da Critical yok. HTTP testi izni yalnız test GrantAsync'iyle veriyor. FE paneli 403/404'te iz bırakmıyor. RK metni "belge okuma izni rolde yoksa verilmesi insan kararıdır" diyor.
- Dışlama kuralları: UYGUN. Hepsi GetForDecisionAsync'ten miras alınıyor; port kendi kuralını yazmıyor. Karar veremeyen kişiye NotFound dönüyor, ifşa yok.
- CompanyId: UYGUN.
  - Taban port IsCurrent, şirket ve aktörü await sonrası yeniden ölçüyor.
  - FinanceContext bağlam şirketiyle kuruluyor; GetForDecisionAsync kendi Same(context) çitini uyguluyor.
  - Not: masraf portu FinanceOwnerReadV1'e kaydın değil bağlamın CompanyId'sini veriyor. Bu f198a8b5'te de böyleydi; şirket filtresi DbContext/servis katmanında.
- Uç metadata'sı ve problem kodları: yeni uç ya da kod yok. Ekleme reddi mevcut sözleşmedeki ifşasız 404 not_found. DocumentListResponse şekli değişmedi, OpenAPI'ye etki yok.
- Idempotency, expected version, audit: Documents komutlarının zarf, replay ve çit akışı korunuyor. Replay cevabı da yazma çitinden geçiyor (upload AnswerAsync, Link replay). Finance tarafında komut değişikliği yok.
- Türkçe metinler kaynak dosyada: UYGUN (expenseClaimText.ts: decisionReceiptNote, decisionReceiptsHeading).
- KAPSAM.csv / RK notu (AI-D86): yeni ekran ya da uç yok, var olan RK notu güncellendi. JSON yeniden üretilmiş ve hash'ler doğru.
- Relational inventory: +1 fact eklenmiş, sıralı ve tam, pin yeniden hesaplanıp doğrulandı.
- Pin'siz kalabilecek guard ihlali: diff'te hedef-tipli `new(` yok (FinanceContext/FinanceOwnerReadV1 açık tipli). Değişen dosyalar reviewed bypass listesinde değil.

## Testler davranışı kilitliyor mu (geri alınınca kırılır mı)
- DocumentLinkServiceTests.A_record_readable_but_not_writable_…: DocumentService'te write:true'lardan biri geri alınırsa ilgili ekleme 404 yerine başarıya döner ve test kırılır. Kapsanan yollar: Upload, AppendVersion, Link, ListLinkCandidates, ListAsync canUpload/canLink. Okuma yolları (List, GetContent, GetVersionContent, ListVersions) da burada pozitif olarak kilitli.
- FinanceExpenseClaimHostPortTests.The_approver_view_opens_reading_…: 6 satırlık tablo okuma ve yazma cevabını ve karar görünümünün çağrı sayısını kilitliyor. ReadForWriteAsync karar görünümüne düşerse "DecisionCalls değişmez" assert'i kırılır.
- HTTP gerçek host testi:
  - Onaylayan için decision-view 200, düz GET 403, belge listesi 200 ve canUpload=false.
  - Sahip için canUpload=true.
  - Onaylayanın upload'ı 404 ve Documents satır sayısı 0.
  - Taslak beyan onaylayana 404.

## Bulgular
P0: yok. P1: yok. P2: yok.

P3-1: Onaylayan bekleyen beyanın fişini başka bir kayda bağlayabiliyor (link-out).
- Yer: DocumentService.cs:526-529, 556-559.
- Durum: Link kaynağı yalnız okuma çiti istiyor (RequireReadableLinkAsync). files.link izni ve yazabildiği başka bir kaydı (ör. bir tahsilat) olan onaylayan, okuyabildiği beyan fişini o kayda bağlayabiliyor.
- Sonuçlar: fiş o kaydın okuyucularına görünür olur. B-26 gereği beyan sahibinin o belgeye yeni sürüm eklemesi için artık o kayıt da yazılabilir olmalıdır.
- Beyana belge eklenmiyor ve fiş tekrar kullanımı (ReceiptReusedAsync) beyanlar arasında hâlâ engelli. Karar metnini ihlal etmiyor ama "salt okunur" niyetinin sınırında.
- Öneri: bilinçli kabul olarak RK/PR'a not düşülmeli, ya da kaynağın da yazılabilir olması istenmeli (B-26 genel kuralını değiştirir; ayrı karar). Karar Sinan'a sorulabilir.

P3-2: GeneratedStore'un ön kapısı hâlâ okuma sorusunu kullanıyor.
- Yer: DocumentService.GeneratedStore.cs:123-124 (ilk sahip kontrolü) ve 166-167 (AnswerGeneratedAsync replay çiti). Store çiti (147) ise artık yazma.
- Sonuç: okunur ama yazılamaz bir kayıtta, nesne deposuna PutAsync yapıldıktan sonra çitte 404 alınır (içerik-adresli, kayıt yok). Bugün finance.expense-claim için üretici yok, etkisi yok.
- Öneri: tutarlılık için ön kapıyı ve replay'i write:true yapın.

P3-3: AppendVersion replay'i okuma çitiyle cevaplanıyor.
- Yer: DocumentService.cs:220.
- Durum: upload ve link replay'leri yazma çitine geçti, sürüm replay'i okuma çitinde kaldı. Aynı aktörün eski denemesi olduğu için ifşa riski yok.
- Öneri: tutarlılık için ya bu replay de yazma çitinden geçirilmeli ya da bilinçli olduğu yorumla belirtilmeli.

P3-4: ExpenseClaimDecisionLines'ın yeni DocumentsPanel'i için Vitest yok.
- Yer: src/frontend/goymen-erp-web/src/finance/ExpenseClaimDecisionLines.tsx:60-69. Bileşenin kendi test dosyası yok.
- Kilitsiz kalanlar:
  - panelin finance.expense-claim / claim.id ile açılması
  - namespace null iken gizlenmesi
  - canUpload=false iken yükleme formunun olmaması
- Sunucu yazmayı zaten reddettiği için güvenlik açığı değil.
- Öneri: canUpload=false listesiyle salt-okur render eden küçük bir Vitest eklenmeli (frontend-screen-states).

P3-5: Not metni panel gizliyken de gösteriliyor.
- Yer: expenseClaimText.ts decisionReceiptNote ("Fişleri aşağıda salt okunur açabilirsiniz").
- Durum: documents.files.read grant'i yokken panel iz bırakmadan gizleniyor, ama bu cümle yine de görünüyor ve kullanıcıyı yanıltabilir.
- Öneri: notu panel görünürlüğüne bağlayın ya da "yetkiniz varsa" ifadesini ekleyin.

P3-6: Onaylayanın her belge çağrısı karar görünümünün tamamını kuruyor.
- Durum: çalışan, matris, masraf kalemi kataloğu ve satır başına masraf merkezi okunuyor. ListAsync'te bu 2 kez, GetContent'te 2 kez oluyor; ayrıca her çağrıda bir de GetAsync var.
- Doğruluk sorunu yok. İleride hafif bir "karar verebilir mi" okuması (ViewAsync/katalog olmadan) düşünülebilir.

P3-7: Belge yolu için dışlanan kişi ve ikinci adım testi yok.
- Durum: dışlanan kişi ve ikinci adım kural rolü belge yolunda ayrıca test edilmemiş. GetForDecisionAsync'in kendi SQL testleri bunları kapsıyor; port birim testi Denied/NotFound eşlemesini kilitliyor.
- Öneri (isteğe bağlı): HTTP testine hazırlayan/gönderen aktörün belge listesinde 404 aldığını gösteren bir assert.

## Merge doğruluğu
- 6b6be202 ve 5e45c5a0, #1503 dalını (82680dbe, sonra f198a8b5) içeri alıyor.
- `git show --remerge-diff` çakışma çözümlerini yalnız 4 dosyada gösteriyor: release-knowledge JSON, RK md (yalnız ilk merge), guard pin'i, finance.txt.
- Net sonuç doğru:
  - f198a8b5'in bütün yorum ve fact satırları korunmuş
  - yalnız bu dilimin satırı eklenmiş
  - pin ve JSON hash'leri yeniden hesaplamayla eşit
- Kod dosyalarında çakışma yok; net diff içerik commit'iyle aynı.

## Hafıza / bağlam notu
Hafızadan hiçbir şey kullanılmadı; bu raporda hafızaya dayanan bir bilgi yok.
