GÖYMENERP — 21 Aralık — E: Satış, sevkiyat ve fatura (Sinan onayı O-3 kademeli, 19 Aralık 2026)

Rolün: bu görevlerin tek sahibi geliştirme oturumusun. Önce AGENTS.md, docs/decisions/KARAR_SICILI.md ve origin/claude/pano-kararlar-20261219 dalındaki docs/handoffs/TAMAMLAMA_2026-12/ (PANO.md, KARARLAR.md, kartlar/) dosyalarını oku.

SIRA: AG-062 → AG-081 → AG-049

İŞ
- AG-062: faturaya hazır adayda grup anahtarı (vade, fatura türü) — SalesDispatchReadService.cs ve SalesInvoiceCandidatesPage.tsx.
- AG-081: faturalanmamış kesin sevkin TAM iptali (dar çekirdek; kısmi ve faturalı düzeltme Ocak). Sevkiyat sorumlusu talep eder, satış müdürü BAĞIMSIZ onaylar (aynı kişi olamaz). Onay anında: fiziksel çıkış durumu, resmî belge (irsaliye/e-irsaliye) durumu, fatura yokluğu, sipariş/tahsis/etiket/bağlantı miktarları yeniden kontrol edilir. Stok ters hareketi tek seferlik; mal fiilen çıktıysa dönüş doğrulanmadan stok yaratılmaz. Müşteri iadesi varsayılan düzeltme değildir. Stok, etiket, tahsis, sipariş ve finans hareketleri mutabık kalır.
- AG-049: Sipariş 360 miktar kovaları — A oturumunun AG-079 çıktısı push edilene kadar BEKLER; T−Ü, Ü−S, T−S ayrı gösterimine (Sinan AG-110 kararı) uyar.

DOSYA SINIRI
- src/backend/Modules/Sales/**/SalesDispatchReadService*.cs, src/frontend/.../sales/SalesInvoiceCandidatesPage.tsx, src/frontend/.../sales/SalesDraftDeliveryProgress.tsx (A'dan ayrıldı)
- src/backend/Modules/Logistics/** içinde kesin sevk (DefiniteShipment) dosyaları — Loading/** HARİÇ; Api'de yeni çapraz modül iptal sunucusu dosyası.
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
