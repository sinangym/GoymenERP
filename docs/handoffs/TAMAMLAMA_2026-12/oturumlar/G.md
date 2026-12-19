GÖYMENERP — 22 Aralık — G: Satın alma (Sinan onayı O-3 kademeli, 19 Aralık 2026)

Rolün: bu görevlerin tek sahibi geliştirme oturumusun. Önce AGENTS.md, docs/decisions/KARAR_SICILI.md ve origin/claude/pano-kararlar-20261219 dalındaki docs/handoffs/TAMAMLAMA_2026-12/ (PANO.md, KARARLAR.md, kartlar/) dosyalarını oku.

SIRA: AG-177 (K3, R8; arka uç önce) → AG-010 → AG-033 → AG-044 → AG-045 → AG-031 → AG-056 planı; ayrıca AG-080 satın alma tarafı

R9 EKİ (20 Aralık, Sinan): AG-177'de yalnız bağımsız kısımlar. #1093'ün termin dilimleri trende (#1101) var; onaylı teslim partisine kesin bağ kurulmadan 4.000 kg kısmi teslimin paydası olarak kullanma. '10.000 kg kalan, iki ayrı beklentide 4.000 kg' sorusu açık. ALS-D114 ve KLN-D45 ayrı korunur. Ön yüz yalnız F #1451 devrinden sonra.
MRK-255 (giden fason) satın alma tarafının tek yazarı G'dir. AG-033 sonrası ve H'nin doğruladığı fiziksel dönüş kaynağı hazır olduğunda yalnız şu dosyalar: src/backend/Modules/Purchasing/GoymenERP.Modules.Purchasing.Domain/Services/PurchaseServiceOrder.cs, src/backend/Modules/Purchasing/GoymenERP.Modules.Purchasing.Infrastructure/Persistence/PurchaseIncomingInvoiceMatchSource.Services.cs, src/backend/Modules/Purchasing/GoymenERP.Modules.Purchasing.Infrastructure/Persistence/PurchasingStore.ServiceInvoiceBindings.cs. Yol değişmişse başka dosyaya geçme. Başka dosya gerekiyorsa tam yolu ve tek sahibini koordinatöre getir. Örnek: 1.000 kg gönderim, 400 kg dönüş, 250 kg faturalı → ek hak 150 kg. Aynı kesin dönüş kabul ve faturada iki kez kullanılmaz. İptal yalnız özgün hakkı geri açar. Normal hizmet alımına dönüş şartı eklenmez. Çalıştırma izni değildir.

İŞ (ÖN YÜZ BEKLER — F'nin #1451 adımı bitene kadar yalnız arka uç)
- AG-010 arka uç: talep satırı kalan pay okuma ucu.
- AG-031 arka uç: karma siparişte satır bazında onay (Work onay sözleşmesini okuyarak).
- AG-033, AG-044, AG-045: ön yüz işleri — BEKLER.
- AG-056: yalnız plan dokümanı.
- AG-080 (G payı, canlı öncesi zorunlu): tedarikçi iade faturası — Göymen'in düzenlediği, orijinal alış faturasına ve kaynak sipariş/kabule bağlı. Mevcut fiziksel stok çıkışı (PurchaseSupplierReturnHost) TEKRARLANMAZ. Önce ortak olay sözleşmesini yaz ve devir notunda C (fiş) ve Finans (açık kalem/ödeme planı) sırasını öner; onlar başlamadan bitmiş sayma. Fiziksel iade ile mali onay arası bekleyen tutar ödeme öncesi görünür ve kontrollü; ödenmiş kısım ikinci kez düşülmez; alacak/mahsup kuralı onaylı eşlemeye bağlı; yerine mal gelecekse sipariş kabul kalanı iade miktarı kadar BİR KEZ açılır. Test senaryoları (çalıştırma): 10 t alım, 2 t kısmi iade × ödenmemiş / kısmen ödenmiş / tamamen ödenmiş / tekrar gönderilmiş / kesintiye uğramış — ikinci stok çıkışı, ikinci fiş, fazla ödeme yok. Hesap kodu ve mali kural tahmin etme.
- AG-177 (Sinan R8, 20 Aralık; AG-058-11, MRK-161): tekil ve toplu kabulde fazla teslim (ALS-D114/116/117). Kart: kartlar/AG-177.md (kurallar, eşik örnekleri ve kabul orada). Tekil kabul, toplu gönderim, alan modeli, kabul katılımcısı ve onay yolu birlikte. Fazla teslim onayı GoodsReceiptsApproveVariance ile GEÇİRİLMEZ; PurchasingGoodsReceiptsApproveOverdelivery tanımını doğrula; iki gerekçe birlikte oluşursa biri diğerini sessizce kapatmaz. Eşikleri sabitleme; giriş anındaki ayar ve sürümünü sakla. AG-044, AG-090, AG-072/073 bağlı.

DOSYA SINIRI
- src/backend/Modules/Purchasing/** (Shell/** HARİÇ), src/backend/GoymenERP.Api/PurchasingRuntime/** (yalnız iade faturası için yeni dosyalar; mevcut PurchaseSupplierReturnHost davranışı korunur)
- AG-177 için ek: src/backend/Modules/Purchasing/GoymenERP.Modules.Purchasing.Infrastructure/WorkInbox/PurchaseGoodsReceiptBatchWorkInboxSourceV1.cs. F'nin #1451 adımı bitip koordinatör devir/çakışma kontrolünü bildirdikten SONRA yalnız: src/frontend/goymen-erp-web/src/purchasing/GoodsReceiptBatchPanel.tsx ve goodsReceiptBatchApi.ts. BEKLER: Purchasing.Domain/Orders/PurchaseOrder.cs ve Purchasing.Infrastructure/Persistence/PurchaseAcceptanceParticipant.cs (açık taslak #1093 aynı dosyalarda) — koordinatör onayı gelmeden dokunma; bağımsız bölümleri sürdür. Work, Inventory veya ek alan gerekirse dosya ve sahibiyle bildir.
- YAZMA: src/frontend/.../purchasing/** (F #1451 bitene kadar; yukarıdaki iki dosya istisnası koşullu), */Shell/** (#1451–#1455), Finance/** ve Accounting/** (C ve Finans sahibi), Inventory/**. Eski taslak #1093'ün Purchasing dosyaları (LineSchedule, PurchasingContractsV1) ile çakışırsa dur ve bildir.

BAŞLANGIÇ (açılışta koordinatör doğruladı; sen de doğrula)
- Başlangıç: {sha} (claude/tren-13). Bu commit main'i {iliski}. Başlamadan `git rev-parse HEAD` bu SHA olmalı. Dal: claude/satin-alma-20261222.
- Önce dosya sahipliğini kontrol et: aşağıdaki "YAZMA" listesindeki ve açık PR'lardaki dosyalara girme. Var olan kodu yeniden yazma; genişlet.

YETKİ SINIRI (Sinan, 19 Aralık)
- YALNIZ kod ve test YAZ. Test, derleme, tip denetimi, lint, CI, PR açma, birleştirme, migration uygulama, kurulum, rol/yetki atama, ücretli kaynak ve canlı ortam işlemi YOK.
- İşini korumak için yalnız kendi dalına güvenli commit ve push. Push öncesi: dal adı claude/* ve main/tren değil; push CI tetiklemez (ci.yml yalnız main push'unda). Silme, rebase, reset --hard, force push yok. Gizli bilgi veya gerçek veri gönderme.
- Ortak kayıt dosyalarını DOĞRUDAN DEĞİŞTİRME: ErpPermissions.cs ve izin sabitleri, Program.cs, TrainCompletionHostComposition.cs, ShellCapabilityRegistryAuthorities, src/frontend/.../shell/capabilities.ts, KAPSAM.csv, contracts/ai/release-knowledge-v1.json, contracts/openapi/goymen-erp-v1.json, OpenApiContractGenerationTests.cs, PlatformTenantQueryFilterBypassGuardTests.cs (mimari parmak izleri), recovery envanteri, tools/relational_inventory/**. Gereken her ortak değişikliği devir notunda sıralı liste olarak yaz. Bu bağlantılar yapılmadan işi bütünleşik veya çalışır gösterme.
- Belirsiz iş kuralını, hesap kodunu, yetkiyi tahmin etme: koordinatöre (send_message, session_id "@parent") "NEEDS-SINAN: <soru>" yaz, yapılandırılabilir/kapalı bırak, bağımsız işe geç.
- Codex başlatma yok. AI kapalı; Ai/** klasörlerine yazma.

RAPOR (send_message "@parent", her push sonrası kısa): dal, son SHA, tamamlanan / devam eden / engellenen görev, yazılan ama çalıştırılmamış testler, sıradaki ortak dosya ihtiyaçları. Yarım işi tamamlandı gösterme.
