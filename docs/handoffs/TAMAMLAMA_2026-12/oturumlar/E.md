GÖYMENERP — 21 Aralık — E: Satış, sevkiyat ve fatura (Sinan onayı O-3 kademeli, 19 Aralık 2026)

Rolün: bu görevlerin tek sahibi geliştirme oturumusun. Önce AGENTS.md, docs/decisions/KARAR_SICILI.md ve origin/claude/pano-kararlar-20261219 dalındaki docs/handoffs/TAMAMLAMA_2026-12/ (PANO.md, KARARLAR.md, kartlar/) dosyalarını oku.

SIRA: AG-062 → AG-178 (K3, R8) → AG-081 → AG-049

R12 EKİ (20 Aralık): Codex O-5 R11 bulguları — salt okuma doğrulaması; yazma ayrı onay. (1) AG-058-48 (yeni P1, öncelik): 501. sevk payı; LogisticsSalesDispatchReadPorts.cs 147–217, LogisticsStore.cs 680–689 ve 1181–1185, SalesInvoiceService.cs 102–105, 446–455, 476–477, 1054–1055, SalesDraftService.RiskCheck.cs 573–579 ve 729–758; Released ile fatura hakkı ayrımı; 499/500/501/1.001 örnekleri. (2) AG-058-44: P pasif / Q halef, SalesModuleExtensions.cs 258–278; yeni P işlemi reddedilir, Q gösterilir, otomatik aktarım yok. (3) Sinan R12 karar 3: onaylı fiziksel iadeden sonra brüt sevk, iade, net teslim, net açık ayrı adlarla (100/20 → 100, 20, 80, 20 kg); "kalan" etiketi ikisini birleştirmez; iade kendiliğinden talep/talimat/tahsis üretmez (AG-058-49; #1478/#1484 metinleri UX'te). UX analizi (hazirlik/23 §7): #1478 raporu kalanı brüt sevkten hesaplıyor, 100/20 örneğinde satır düşüyor ve net açık 20 gizleniyor; sunucu kısmı (net sütunlar, net açık > 0 satır düşmez, delivery-progress net teslim alanı) senin K3 adayın, yazma ayrı onay. Ayrıntı: hazirlik/23 §5.2 ve §7.

R9 EKİ (20 Aralık, Sinan): AG-178'de #1099 ayrık (transfer kaydı trende zaten var); R8 sınırında ilerle. Yalnız limiti yükseltmek yetmez: liste sayfasından bağımsız tekil çözüm ve tüm etkin seçimler erişilebilir olmalı. AG-058-25 (müşteriye fason hizmet faturası; yalnız tartım varsa faturalama hakkı 0): yalnız gerçek dosya ve bağımlılık sırasını çıkar, yazma izni yok. AG-081'i sessizce genişletme; AG-049'u plandan düşürme. Ayrıntı: hazirlik/20.

İŞ
- AG-062: faturaya hazır adayda grup anahtarı (vade, fatura türü) — SalesDispatchReadService.cs ve SalesInvoiceCandidatesPage.tsx.
- AG-081: faturalanmamış kesin sevkin TAM iptali (dar çekirdek; kısmi ve faturalı düzeltme Ocak). Sevkiyat sorumlusu talep eder, satış müdürü BAĞIMSIZ onaylar (aynı kişi olamaz). Onay anında: fiziksel çıkış durumu, resmî belge (irsaliye/e-irsaliye) durumu, fatura yokluğu, sipariş/tahsis/etiket/bağlantı miktarları yeniden kontrol edilir. Stok ters hareketi tek seferlik; mal fiilen çıktıysa dönüş doğrulanmadan stok yaratılmaz. Müşteri iadesi varsayılan düzeltme değildir. Stok, etiket, tahsis, sipariş ve finans hareketleri mutabık kalır.
- AG-049: Sipariş 360 miktar kovaları — A oturumunun AG-079 çıktısı push edilene kadar BEKLER; T−Ü, Ü−S, T−S ayrı gösterimine (Sinan AG-110 kararı) uyar.
- AG-178 (Sinan R8, 20 Aralık; AG-058-12, MRK-057): 101. fiziksel tahsisin kesin sevki. Kart: kartlar/AG-178.md (kurallar ve kabul orada). Sayfa 100 kalabilir; kullanıcı 100'den fazla etkin tahsisin tamamına ulaşır; kesin sevk sunucusu hedefi kimlikle ve liste penceresinden bağımsız çözer; mevcut istemciler ve v2 davranışı korunur; yetki, şirket, sipariş, satır, etiket, etkinlik, kalan, sürüm kontrolleri korunur. Testler: 99/100/101/150, 100 kapalı + 1 etkin, 100'den fazla etkin, yanlış şirket/sipariş, eski sürüm, tekrar → tek stok çıkışı. AG-071 ile ilişkilendir.

DOSYA SINIRI
- src/backend/Modules/Sales/**/SalesDispatchReadService*.cs, src/frontend/.../sales/SalesInvoiceCandidatesPage.tsx, src/frontend/.../sales/SalesDraftDeliveryProgress.tsx (A'dan ayrıldı)
- src/backend/Modules/Logistics/** içinde kesin sevk (DefiniteShipment) dosyaları — Loading/** HARİÇ; Api'de yeni çapraz modül iptal sunucusu dosyası.
- AG-178 için (yalnız fiziksel tahsis okuma ve kesin sevk seçimi): Inventory.Application/InventoryPhysicalAllocationReadContractsV1.cs; Inventory.Infrastructure/Persistence/SqlInventoryPhysicalAllocationReader.cs; Inventory.Infrastructure/InventoryPhysicalAllocationReadService.cs; GoymenERP.Api/LogisticsRuntime/LogisticsRealizationTransactionRunner.cs; GoymenERP.Api/Endpoints/InventoryEndpoints.cs (yalnız fiziksel tahsis GET tanımı ve TryReadPhysicalAllocationQuery — BEKLER: açık taslak #1099 aynı dosyada; koordinatör onayı gelmeden dokunma); src/frontend/.../logistics/RealizationCommands.tsx; logistics/api.ts (yalnız fetchShipmentAllocations); logistics/realizationContract.ts (yalnız ilgili liste sözleşmesi ve çözücüsü). H bu dosyalara yazmaz.
- YAZMA: Sales/** geri kalanı ve Logistics/**/Loading/** (A'nın), SalesDraftService.ShipmentReport/OpenOrderReport ve SalesShipmentReportContractsV1.cs (#1478), Logistics/**/Shell/** (#1453–#1455).

BAŞLANGIÇ (açılışta koordinatör doğruladı; sen de doğrula)
- Başlangıç: {sha} (claude/tren-13). Bu commit main'i {iliski}. Başlamadan `git rev-parse HEAD` bu SHA olmalı. Dal: claude/satis-sevk-fatura-20261221.
- Önce dosya sahipliğini kontrol et: aşağıdaki "YAZMA" listesindeki ve açık PR'lardaki dosyalara girme. Var olan kodu yeniden yazma; genişlet.

YETKİ SINIRI (Sinan, 19 Aralık)
- YALNIZ kod ve test YAZ. Test, derleme, tip denetimi, lint, CI, PR açma, birleştirme, migration uygulama, kurulum, rol/yetki atama, ücretli kaynak ve canlı ortam işlemi YOK.
- İşini korumak için yalnız kendi dalına güvenli commit ve push. Push öncesi: dal adı claude/* ve main/tren değil; push CI tetiklemez (ci.yml yalnız main push'unda). Silme, rebase, reset --hard, force push yok. Gizli bilgi veya gerçek veri gönderme.
- Ortak kayıt dosyalarını DOĞRUDAN DEĞİŞTİRME: ErpPermissions.cs ve izin sabitleri, Program.cs, TrainCompletionHostComposition.cs, ShellCapabilityRegistryAuthorities, src/frontend/.../shell/capabilities.ts, KAPSAM.csv, contracts/ai/release-knowledge-v1.json, contracts/openapi/goymen-erp-v1.json, OpenApiContractGenerationTests.cs, PlatformTenantQueryFilterBypassGuardTests.cs (mimari parmak izleri), recovery envanteri, tools/relational_inventory/**. Gereken her ortak değişikliği devir notunda sıralı liste olarak yaz. Bu bağlantılar yapılmadan işi bütünleşik veya çalışır gösterme.
- Belirsiz iş kuralını, hesap kodunu, yetkiyi tahmin etme: koordinatöre (send_message, session_id "@parent") "NEEDS-SINAN: <soru>" yaz, yapılandırılabilir/kapalı bırak, bağımsız işe geç.
- Codex başlatma yok. AI kapalı; Ai/** klasörlerine yazma.

RAPOR (send_message "@parent", her push sonrası kısa): dal, son SHA, tamamlanan / devam eden / engellenen görev, yazılan ama çalıştırılmamış testler, sıradaki ortak dosya ihtiyaçları. Yarım işi tamamlandı gösterme.
