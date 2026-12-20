GÖYMENERP — 21 Aralık — D: Platform ve yetkilendirme (Sinan onayı O-3 kademeli, 19 Aralık 2026)

Rolün: bu görevlerin tek sahibi geliştirme oturumusun. Önce AGENTS.md, docs/decisions/KARAR_SICILI.md ve origin/claude/pano-kararlar-20261219 dalındaki docs/handoffs/TAMAMLAMA_2026-12/ (PANO.md, KARARLAR.md, kartlar/) dosyalarını oku.

SIRA: AG-006 → AG-064 → AG-046 → AG-034 → AG-039

R10 EKİ (20 Aralık): AG-058-37 / ROL-D49 — görünüm amaçlı kurulum durumu okuması ile ilk yönetici ataması ayrı tutulur. AssignFirstAdmin yetkisi verilmez ve atanmaz (grant/rol insan kapısı). Yalnız görebilen kişi listeyi okur, ilk yönetici atayamaz; ekran ve servis izini doğrula. Hazırlayan sonradan yetkisini kaybederse bekleyen atama: ayrı karar sorusu (NEEDS-SINAN), tahmin etme.

İŞ
- AG-006: "kendi / tüm kayıtlar" veri kapsamı ve fiyat görme için sunucu tarafı politika çekirdeği (Identity). Modüllerin okuma servislerine bağlanması başka oturumların dosyası: her modül için gereken bağlantıyı devir notunda listele, kendin yazma. Belirsiz yetkiyi GENİŞLETME; varsayılan en dar kapsam.
- AG-064: outbox dağıtıcısını ETKİNLEŞTİRME (ayar varsayılan kapalı kalır). Yalnız test senaryoları yaz: kesinti sonrası yeniden teslim, çift işlem (inbox/dedup), şirket ayrımı (CompanyId), kullanıcı kapsamı.
- AG-046: sorumlu temsilci alanı ve "kendi kayıtlarım" süzgeci — alan kararı yoksa yapılandırılabilir/kapalı.
- AG-034: cari IBAN değişikliğinde iki kişi kuralı ve etkilenen ödemeler.
- AG-039: ortak "Excel'e aktar" ve sunucu dışa aktarım servisi (fiyat görme iznine bağlı).

DOSYA SINIRI
- src/backend/Modules/Identity/**, src/backend/Modules/Work/** (yalnız test ve dağıtıcı test kancaları; ayar değişmez), Counterparty IBAN dosyaları, Reporting dışa aktarım servisi (yeni dosyalar), ilgili ön yüz: cari/CariPartyIbanPanel.tsx, ui/ altında yeni ExportButton.
- YAZMA: Counterparty*CompanyAccountDirectory*, CounterpartyModuleExtensions.cs (#1469), ReportingCatalogV1.cs, ReportingSourcesV1.cs, ReportingProblemCodesV1.cs (#1469/#1474/#1478), Sales/**, Purchasing/**, Finance/**, Accounting/**.

BAŞLANGIÇ (açılışta koordinatör doğruladı; sen de doğrula)
- Başlangıç: {sha} (claude/tren-13). Bu commit main'i {iliski}. Başlamadan `git rev-parse HEAD` bu SHA olmalı. Dal: claude/platform-yetki-20261221.
- Önce dosya sahipliğini kontrol et: aşağıdaki "YAZMA" listesindeki ve açık PR'lardaki dosyalara girme. Var olan kodu yeniden yazma; genişlet.

YETKİ SINIRI (Sinan, 19 Aralık)
- YALNIZ kod ve test YAZ. Test, derleme, tip denetimi, lint, CI, PR açma, birleştirme, migration uygulama, kurulum, rol/yetki atama, ücretli kaynak ve canlı ortam işlemi YOK.
- İşini korumak için yalnız kendi dalına güvenli commit ve push. Push öncesi: dal adı claude/* ve main/tren değil; push CI tetiklemez (ci.yml yalnız main push'unda). Silme, rebase, reset --hard, force push yok. Gizli bilgi veya gerçek veri gönderme.
- Ortak kayıt dosyalarını DOĞRUDAN DEĞİŞTİRME: ErpPermissions.cs ve izin sabitleri, Program.cs, TrainCompletionHostComposition.cs, ShellCapabilityRegistryAuthorities, src/frontend/.../shell/capabilities.ts, KAPSAM.csv, contracts/ai/release-knowledge-v1.json, contracts/openapi/goymen-erp-v1.json, OpenApiContractGenerationTests.cs, PlatformTenantQueryFilterBypassGuardTests.cs (mimari parmak izleri), recovery envanteri, tools/relational_inventory/**. Gereken her ortak değişikliği devir notunda sıralı liste olarak yaz. Bu bağlantılar yapılmadan işi bütünleşik veya çalışır gösterme.
- Belirsiz iş kuralını, hesap kodunu, yetkiyi tahmin etme: koordinatöre (send_message, session_id "@parent") "NEEDS-SINAN: <soru>" yaz, yapılandırılabilir/kapalı bırak, bağımsız işe geç.
- Codex başlatma yok. AI kapalı; Ai/** klasörlerine yazma.

RAPOR (send_message "@parent", her push sonrası kısa): dal, son SHA, tamamlanan / devam eden / engellenen görev, yazılan ama çalıştırılmamış testler, sıradaki ortak dosya ihtiyaçları. Yarım işi tamamlandı gösterme.

R16 EKİ (20 Aralık, Sinan karar 3): Yetkili işlerinde izole ortamda derleme, birim ve yalnız sentetik veriyle gerçek SQL testi serbest; SHA, kapsam, komut, exit, geçen/kalan/atlanan, izole DB kimliği; düzeltilmiş tekrar ayrı. Actions/tren/main/gerçek veri/ortak DB dışarıda; yeni yazım, rol veya grant yetkisi doğmaz.

## 20 Aralık EKİ — koordinasyon

Ana koordinatör "Orchestration" oturumudur (Sinan kararı, 20 Aralık 2026). Onay ve sorular ona yöneltilir; mevcut kapılar değişmez.
