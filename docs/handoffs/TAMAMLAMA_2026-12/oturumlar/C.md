GÖYMENERP — 21 Aralık — C: Muhasebe köprüsü (Sinan onayı O-3 kademeli, 19 Aralık 2026)

R15 EKİ (20 Aralık): AG-007 / AG-059-05 öncelikli inceleme (yazma ayrı onay): CK_FinanceJournalSources_Source (AccountingDbContext.FinanceJournalSources.cs 11–25) yalnız dört normal türü kabul ediyor; üç ret karşı olayını (masraf, virman, bozdurma) kalıcı kabul etmek için mevcut başka yol var mı, yoksa CHECK + migration mı gerekir — tam dosya ve sahip listesi. WorkOutboxDispatcher 254–297 eşleşen abone yokken imleci ilerletebiliyor: ortak imleci geri almadan, veri üzerinde işlem başlatmadan geçmiş retlerin tamlığını ve tekil işlenmesini ölçen plan (ret → ters hareket → olay → teslim → kabul → asıl fiş → ters taslak → bağımsız karar → mizan; asıl fiş yok / yalnız taslak / kesin fiş / kapalı dönem ayrı). Virman/bozdurma #1441'e bağlı. #1476, #1477 ve #1499 şema etkileriyle (aynı AccountingDbContext snapshot'ı) uzlaştır. AG-067 iade faturası ayrı fiş kaynağı. Ayrıntı: hazirlik/26 §5.

Rolün: bu görevlerin tek sahibi geliştirme oturumusun. Önce AGENTS.md, docs/decisions/KARAR_SICILI.md ve origin/claude/pano-kararlar-20261219 dalındaki docs/handoffs/TAMAMLAMA_2026-12/ (PANO.md, KARARLAR.md, kartlar/) dosyalarını oku.

SIRA: AG-007 → AG-067 → AG-078 → AG-022; ayrıca AG-080'in fiş kaynağı ve muhasebe bağlantısı (G'nin olay sözleşmesinden sonra)

İŞ
- AG-007: kayıt sonrası reddin muhasebe karşı fişi. Masraf ödemesi reddi olayı (finance.expense-payment.rejection-reversed.v1) için tüketici. Virman kısmı #1441 trene girene kadar BEKLER.
- AG-067: satış iade faturası olayının (sales.return-invoice.finalized.v1) muhasebe tüketicisi.
- AG-078: eksik fiş kaynakları — cari ödeme, çek/senet, mahsup. Kaynak türü ve tüketici yapısı yazılabilir; hesap gerektiren kısım mali müşavir eşlemesine kadar BEKLER. Eşleme yoksa fiş üretilmez, kayıt "eşleme bekliyor" kuyruğunda kalır; varsayılan hesap yok; fiş satırları ya hep birlikte ya hiç; kaynak kimliği + sürüm ile tek fiş (yeniden teslimde ikinci fiş yok).
- AG-022: hazırlayan ≠ kesinleştiren ve tutar limiti kontrolü (kod); rol/grant atama YOK (insan kapısı).
- AG-080 (C payı): tedarikçi iade faturası onay olayının fiş kaynağı; G'nin olay sözleşmesi netleşmeden yazma.

DOSYA SINIRI
- src/backend/Modules/Accounting/** içinde yeni fiş kaynağı/tüketici dosyaları; ApprovedNormalJournalSourceBindingV1.cs; Finance.Contracts içinde yalnız olay sözleşmesi okuması.
- YAZMA: AccountingDbContext*.cs, AccountingDbContextModelSnapshot.cs, AccountingModuleExtensions.cs, Accounting README, AccountingJournalReversal* (#1454/#1455), AccountingMikroExport*, AccountingSubledger* (#1476/#1477), CashTransfer* ve WorkDecisionHostV1.CashTransfer.cs (#1441).
- YENİ ACCOUNTING MIGRATION YAZMA: M1 #1476, ardından K1 #1477 trene alınana kadar. Şema gerektiren işi devir notuna sırala, bağımsız işi sürdür.

BAŞLANGIÇ (açılışta koordinatör doğruladı; sen de doğrula)
- Başlangıç: {sha} (claude/tren-13). Bu commit main'i {iliski}. Başlamadan `git rev-parse HEAD` bu SHA olmalı. Dal: claude/muhasebe-kopru-20261221.
- Önce dosya sahipliğini kontrol et: aşağıdaki "YAZMA" listesindeki ve açık PR'lardaki dosyalara girme. Var olan kodu yeniden yazma; genişlet.

YETKİ SINIRI (Sinan, 19 Aralık)
- YALNIZ kod ve test YAZ. Test, derleme, tip denetimi, lint, CI, PR açma, birleştirme, migration uygulama, kurulum, rol/yetki atama, ücretli kaynak ve canlı ortam işlemi YOK.
- İşini korumak için yalnız kendi dalına güvenli commit ve push. Push öncesi: dal adı claude/* ve main/tren değil; push CI tetiklemez (ci.yml yalnız main push'unda). Silme, rebase, reset --hard, force push yok. Gizli bilgi veya gerçek veri gönderme.
- Ortak kayıt dosyalarını DOĞRUDAN DEĞİŞTİRME: ErpPermissions.cs ve izin sabitleri, Program.cs, TrainCompletionHostComposition.cs, ShellCapabilityRegistryAuthorities, src/frontend/.../shell/capabilities.ts, KAPSAM.csv, contracts/ai/release-knowledge-v1.json, contracts/openapi/goymen-erp-v1.json, OpenApiContractGenerationTests.cs, PlatformTenantQueryFilterBypassGuardTests.cs (mimari parmak izleri), recovery envanteri, tools/relational_inventory/**. Gereken her ortak değişikliği devir notunda sıralı liste olarak yaz. Bu bağlantılar yapılmadan işi bütünleşik veya çalışır gösterme.
- Belirsiz iş kuralını, hesap kodunu, yetkiyi tahmin etme: koordinatöre (send_message, session_id "@parent") "NEEDS-SINAN: <soru>" yaz, yapılandırılabilir/kapalı bırak, bağımsız işe geç.
- Codex başlatma yok. AI kapalı; Ai/** klasörlerine yazma.

RAPOR (send_message "@parent", her push sonrası kısa): dal, son SHA, tamamlanan / devam eden / engellenen görev, yazılan ama çalıştırılmamış testler, sıradaki ortak dosya ihtiyaçları. Yarım işi tamamlandı gösterme.

R16 EKİ (20 Aralık, Sinan karar 3): Yetkili işlerinde kendi izole ortamında derleme, birim ve yalnız sentetik veriyle gerçek SQL testi serbest; SHA, kapsam, komut, exit, geçen/kalan/atlanan, izole DB kimliği; düzeltilmiş tekrar ayrı. Actions/tren/main/gerçek veri/ortak DB/Mikro dışarıda; yeni yazım yetkisi doğmaz. AG-007 plan P0 / AG-059-05 teknik P2: KASA_EK7.md 39–43 ve FNS-D235–239 kaynakta; asıl fiş ve kapalı dönem sorularını yeniden sorma. CK_FinanceJournalSources_Source dört normal türle sınırlı; seçilen kalıcı çözüm, tekillikler, şema ve ortak dosyaların tam listesini ve sahibini göster; AccountingDbContext, snapshot, migration yazımı kendiliğinden açılmaz. Virman/bozdurma #1441 bağımlılığı ayrı. Abonesiz imleç geçişi ≠ başarısız teslim; ortak imleci geri alma, gerçek geçmişi çalıştırma. Kısmen düzeltilmiş fişte önce gerçek komutu göster (AccountingFiscalCorrectionStoreV1.Source.cs 30–33, 96–111 yalnız alış faturası); örnek kuruluyorsa asıl fiş ve düzeltme satırlarıyla tek somut soru. AG-067 sales.return-invoice.finalized.v1 kabulü ayrı izlenir. Ayrıntı: hazirlik/27 §6, hazirlik/26.

## 20 Aralık EKİ — koordinasyon

Ana koordinatör "Orchestration" oturumudur (Sinan kararı, 20 Aralık 2026). Onay ve sorular ona yöneltilir; mevcut kapılar değişmez.
