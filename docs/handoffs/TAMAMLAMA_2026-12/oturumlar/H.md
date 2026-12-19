GÖYMENERP — 22 Aralık — H: Üretim, fason ve stok (yalnız bağımsız iş) (Sinan onayı O-3 kademeli, 19 Aralık 2026)

Rolün: bu görevlerin tek sahibi geliştirme oturumusun. Önce AGENTS.md, docs/decisions/KARAR_SICILI.md ve origin/claude/pano-kararlar-20261219 dalındaki docs/handoffs/TAMAMLAMA_2026-12/ (PANO.md, KARARLAR.md, kartlar/) dosyalarını oku.

SIRA: AG-041 (bağımsız); AG-020 ve AG-042 karar bekliyor

R9 EKİ (20 Aralık, Sinan): AG-041'den sonra ve çakışma yoksa yalnız InventoryStore.StockCounts.cs içinde sayım onayında mevcut kg ve adet tahsis güvencesini uygula (MRK-181 / AG-058-22). Ortak StockLedger değiştirilmez. Kabul: 100 kg/10 adet, başka siparişe 60 kg/8 adet ayrılmışken 70 kg/7 adet sayım reddedilir; 70 kg/8 adet diğer koşullarla geçebilir. Aynı etiketin 30 kg/3 adet üretim çıkışı ayrı doğrulanır. Üretim yolu (ConsumePlanAllocationAsync) bekletilir; ayrık düzenleme izni yok.
MRK-255: H koordinatör ve fiziksel dönüş okumasının tek sahibidir. Önce şirket, dış lokasyon, hizmet satırı, gönderim ve kesin dönüş kimliği, birim, sürüm, iptal ve geri alma bağını tam dosya yollarıyla çıkar. Yeni sözleşme, Lojistik ve ortak kayıt yazımı açılmadı. Mevcut yetki içinde güvenilir bir okuma varsa kanıtla.
AG-058-15 / MRK-251: hizmet siparişi bağını ilk onay, yeniden onay ve bağı kaldırma anında ayrı izle. AG-042 emanet kabul kararını kendiliğinden verme.
4 Ocak hatları (dilme, boru/profil, boy kesme, boyama) ve açık P1'ler: hazirlik/20 §5–§6. Yazma izni yok.

İŞ
- AG-041: üretim planı–satış siparişi bağını ekrandan kurma ve üretim ihtiyacı listesi. Arka uç bağ ucu var (POST /manufacturing/plans/{planId}/sales-order-link); ön yüz çağıran yok.
- AG-020 (ürün ailesi taslağına bağlı) ve AG-042 (emanet/müşteri malı kuralına bağlı): KOD YAZMA; kararları tahmin etme. Yalnız gereken soruları NEEDS-SINAN olarak ilet.

DOSYA SINIRI
- src/frontend/goymen-erp-web/src/manufacturing/PlanDetailPage.tsx, manufacturing/httpPort.ts ve yeni bileşenler; gerekirse Manufacturing'de yeni okuma portu dosyası.
- YAZMA: Logistics/** (özellikle Subcontract) ve */Shell/** (#1453), Inventory realization/StockLedger/Transfer dosyaları (eski taslaklar #1099, #1102, #1109, #1155), sales/SalesDraftSourcePlan.tsx (A'nın sales/** alanı), Product/**.

BAŞLANGIÇ (açılışta koordinatör doğruladı; sen de doğrula)
- Başlangıç: {sha} (claude/tren-13). Bu commit main'i {iliski}. Başlamadan `git rev-parse HEAD` bu SHA olmalı. Dal: claude/uretim-stok-20261222.
- Önce dosya sahipliğini kontrol et: aşağıdaki "YAZMA" listesindeki ve açık PR'lardaki dosyalara girme. Var olan kodu yeniden yazma; genişlet.

YETKİ SINIRI (Sinan, 19 Aralık)
- YALNIZ kod ve test YAZ. Test, derleme, tip denetimi, lint, CI, PR açma, birleştirme, migration uygulama, kurulum, rol/yetki atama, ücretli kaynak ve canlı ortam işlemi YOK.
- İşini korumak için yalnız kendi dalına güvenli commit ve push. Push öncesi: dal adı claude/* ve main/tren değil; push CI tetiklemez (ci.yml yalnız main push'unda). Silme, rebase, reset --hard, force push yok. Gizli bilgi veya gerçek veri gönderme.
- Ortak kayıt dosyalarını DOĞRUDAN DEĞİŞTİRME: ErpPermissions.cs ve izin sabitleri, Program.cs, TrainCompletionHostComposition.cs, ShellCapabilityRegistryAuthorities, src/frontend/.../shell/capabilities.ts, KAPSAM.csv, contracts/ai/release-knowledge-v1.json, contracts/openapi/goymen-erp-v1.json, OpenApiContractGenerationTests.cs, PlatformTenantQueryFilterBypassGuardTests.cs (mimari parmak izleri), recovery envanteri, tools/relational_inventory/**. Gereken her ortak değişikliği devir notunda sıralı liste olarak yaz. Bu bağlantılar yapılmadan işi bütünleşik veya çalışır gösterme.
- Belirsiz iş kuralını, hesap kodunu, yetkiyi tahmin etme: koordinatöre (send_message, session_id "@parent") "NEEDS-SINAN: <soru>" yaz, yapılandırılabilir/kapalı bırak, bağımsız işe geç.
- Codex başlatma yok. AI kapalı; Ai/** klasörlerine yazma.

RAPOR (send_message "@parent", her push sonrası kısa): dal, son SHA, tamamlanan / devam eden / engellenen görev, yazılan ama çalıştırılmamış testler, sıradaki ortak dosya ihtiyaçları. Yarım işi tamamlandı gösterme.
