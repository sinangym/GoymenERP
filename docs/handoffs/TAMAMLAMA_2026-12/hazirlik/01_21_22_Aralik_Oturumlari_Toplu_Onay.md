# 21–22 Aralık oturumları — görevler, bağımlılıklar, dosya sınırları ve toplu onay listesi

Başlangıç SHA (hepsi): `claude/tren-13 @ 507943f124` (main `ca8e2c6c` içinde). Oturum açılırken tren ilerlediyse yeni SHA ile yeniden doğrulanır.

Ortak kurallar (A ve B ile aynı): kod ve test yazılır, test çalıştırılmaz; yalnız kendi dalına push; PR, merge, migration uygulama, kurulum, grant, ücretli kaynak yok.
Ortak kayıt dosyalarına hiçbir yeni oturum yazmaz: ErpPermissions.cs, Program.cs, capabilities.ts, KAPSAM.csv, release-knowledge-v1.json, OpenAPI json, recovery/mimari pin'leri, relational_inventory. İhtiyaçlar devir notunda listelenir; koordinatör trende sırayla ekletir.

| # | Oturum | Gün | Görev sırası | Dosya sınırı | Bağımlılık / başlangıç şartı | Çakışma sırası |
|---|---|---|---|---|---|---|
| C | Muhasebe köprüsü | 21 Ara | AG-007 → AG-067 → AG-078 → AG-022 | Accounting: ApprovedNormalJournal* kaynakları ve yeni fiş kaynağı dosyaları; Api/AccountingRuntime fiş kaynak okuyucuları | AG-007 virman kısmı #1441'e bağlı; AG-078 hesap eşleme listesine (mali müşavir) bağlı; AG-022 rol/grant insan kapısı (yalnız kod, grant yok). **Şart:** M1 ve K1 dallarının AccountingDbContext/snapshot sırası netleşmeden yeni Accounting migration'ı yazılmaz. | M1 ve K1'den sonra; AccountingDbContext.cs, snapshot, AccountingModuleExtensions.cs'e yazmaz |
| D | Platform ve yetkilendirme | 21 Ara | AG-006 → AG-064 → AG-046 → AG-034 → AG-039 | Identity, Work (outbox dağıtıcı), Counterparty IBAN, Reporting dışa aktarım; ilgili ön yüz klasörleri | AG-006 ve AG-046 sorumlu temsilci alanı kararına bağlı (yapılandırılabilir bırakılır); AG-064 outbox açılışı canlıda insan kapısı; yeniden teslim (kesinti sonrası) senaryoları kanıt olarak yazılır | Satış/Accounting dosyalarına yazmaz |
| E | Satış, sevkiyat ve fatura | 21 Ara | AG-062 → AG-081 → AG-049 | SalesDispatchReadService*.cs, SalesDraftDeliveryProgress.tsx (A'dan ayrıldı); Logistics kesin sevk (Loading hariç); Api çapraz modül iptal sunucusu | AG-081 dar çekirdek kararı var (faturalanmamış kesin sevkin tam iptali, talep + bağımsız onay); AG-049 A'nın AG-079'una bağlı | Sales/**'ın geri kalanı A'nın; Logistics/**/Loading A'nın |
| F | Kapalı ekranların devralınması | 21 Ara | #1450 → #1451 → #1452 → #1453 → #1454 → #1455 (AG-011, 012, 017, 018, 019) | Yalnız bu altı PR'ın dosyaları | **O-4 onayı gerekir** (bekliyor): eski oturumun "gönderilmemiş iş" işareti açıklanmalı, #1454 eksik inceleme ve #1455 onaylarının güncel head'de olmadığı giderilmeli. Eski oturum korunur. | #1441 ile 11 ortak dosya; #1441 trene girmeden birleşik çözüm yapılmaz |
| G | Satın alma | 22 Ara | AG-010 → AG-033 → AG-044 → AG-045 → AG-031 → (AG-056 plan) | src/frontend/.../purchasing/** ve Purchasing backend; Work onay sözleşmesi okuma | #1451 (alış faturası ekranları) ile aynı ön yüz klasörü → F'nin #1451 adımından sonra; AG-080 seçilirse bu oturuma eklenir | F'den sonra |
| H | Üretim, fason ve stok | 22 Ara | AG-020 → AG-041 → AG-042 | Product, Inventory (yeni emanet kabul komutu), manufacturing ön yüzü | AG-020 aile taslağı onayına, AG-042 emanet kararına bağlı (yapılandırılabilir); #1453 fason kabuk dosyalarına yazmaz | F'nin #1453 adımından sonra Logistics/Subcontract dosyalarına girilmez |

Zaten çalışan ve yeni oturum açılmayan işler: mutabakat (AG-025, M1), Mikro K1 (AG-035), masraf (AG-003/024/028/043), UX raporları (AG-016/032/036/037/038/040/048), FX (AG-029/047), tren (AG-008/026/030).

Kapasite: şu an 6 çalışan + 2 yeni (A, B) oturum var. 6 oturum daha toplam 14 eder. Kullanım limiti bu ortamdan ölçülemiyor. K3 işlerinde her PR iki bağımsız inceleme ister; inceleme kapasitesi 25 Aralık için ana risktir. Ücretli kaynak kullanılmaz.

## Toplu onay listesi (tek cümle)

> "21 Aralık'ta C (muhasebe köprüsü), D (platform ve yetkilendirme), E (satış, sevkiyat ve fatura); 22 Aralık'ta G (satın alma) ve H (üretim, fason ve stok) oturumlarının yukarıdaki görev sırası, dosya sınırı ve başlangıç SHA'sıyla, A ve B ile aynı yetki sınırlarında açılmasını onaylıyorum. F (kapalı ekranlar) O-4 kararıma kadar bekler."

F'yi de açmak isterseniz ayrıca O-4 onayı gerekir.
