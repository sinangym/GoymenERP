# Doğrulanmış kaynak referansları — v1

Bu katalog çalışan yeni fonksiyonların kabul listesi değildir. 50 kaynak/test giriş noktasıdır. Her kayıtta gerçek yol, sembol/satır, SHA-256, Git blob, karar ilişkisi, uyarlama sınırı ve yeni kullanım testi bulunur.

**Başlangıç kaynağı:** `claude/tren-2` `c24706af4de4300d4a171eca11459098d87cd14f`; değişen referansların ayrı commit'leri JSON'dadır. 20 kaydın kaynak ve test blobları geçmiş başarılı CI ağacıyla aynıdır; 30 kayıt kaynak/test kanıtına sahiptir. Yerel fark testleri aşağıda belirtilir. Yeni kullanım için SQL, tarayıcı ve işletme kabulü yapılmadı.

Makine kaynağı: [REFERANS_KOD_KATALOGU_v1.json](REFERANS_KOD_KATALOGU_v1.json). Doğrulayıcı: `python3 -I -S -B tools/verify_delivery_reference_catalog.py`. Windows’ta kurulu Python yürütücüsü kullanılabilir.

Öncelik: doğrudan kullan → küçük geriye uyumlu genişlet → mevcut ortak altyapı → domaini ayrı tutarak referans desen → gerçekten yeni davranış. Kopyala/adını değiştir yaklaşımı kullanılmaz.

| Kimlik | İşlev | Yöntem | Kanıt |
|---|---|---|---|
| REF-CARD-01 | Cari oluşturma, şirket hesabı ve tekrar güvenliği | SMALL_EXTENSION | Kaynak/test var |
| REF-CATALOG-01 | Sürümlü referans liste ve pasifleştirme | DIRECT_REUSE | Eski CI ağacı eşleşiyor |
| REF-POLICY-01 | Şirket politikası ve yürürlük sürümü | REFERENCE_PATTERN | Eski CI ağacı eşleşiyor |
| REF-ORDER-01 | Çok satırlı alış ve belge onayı | SMALL_EXTENSION | Kaynak/test; güncel SQL kabulü bekliyor |
| REF-INVOICE-01 | Alış faturası kaynağı ve kabul eşleştirme testleri | REFERENCE_PATTERN | Güncel kaynak/test; yerel workflow192 geçti, SQL/CI bekler |
| REF-CLOSE-01 | Satış normal kapanış eksenleri | SMALL_EXTENSION | Güncel kaynak/test; yeni owner kompozisyonu hedefli doğrulandı, SQL/CI bekler |
| REF-RISK-01 | Sevkte deterministik risk kapısı | DIRECT_REUSE | Eski CI ağacı eşleşiyor |
| REF-STOCK-01 | Tek stok defteri ve adet/kg tutarlılığı | DIRECT_REUSE | Güncel kaynak/test; eski CI kanıtı yeni sürüme taşınmaz |
| REF-COST-01 | Şirket ortalama maliyet hesabı | DIRECT_REUSE | Eski CI ağacı eşleşiyor |
| REF-MFG-01 | Üretim ve stok atomik sarfı | SMALL_EXTENSION | Kaynak/test ve yeni hedefli yerel kontrol |
| REF-MFG-02 | Üretim iadesi ve çıktı portu | SMALL_EXTENSION | Kaynak/test ve yeni hedefli yerel kontrol |
| REF-SUBCONTRACT-01 | Gelen fason tamamlama kaynağı | DIRECT_REUSE | Eski CI ağacı eşleşiyor |
| REF-LOGISTICS-01 | Yükleme/sevk owner servisi | SMALL_EXTENSION | Kaynak/test var |
| REF-OPENITEM-01 | Faturadan tek açık kalem | SMALL_EXTENSION | Kaynak/test; güncel SQL kabulü bekliyor |
| REF-ALLOCATE-01 | Ödeme dağıtımı ve tek para hareketi | DIRECT_REUSE | Eski CI ağacı eşleşiyor |
| REF-EXPENSE-01 | Masraf ödemesi ve audit/idempotency | SMALL_EXTENSION | Güncel kaynak/test; eski CI kanıtı yeni sürüme taşınmaz |
| REF-CREDIT-01 | Kredi hareketi öneri ve karar | SMALL_EXTENSION | Güncel kaynak/test; eski CI kanıtı yeni sürüme taşınmaz |
| REF-CARRY-01 | Cari bakiye virman kaynağı | REFERENCE_PATTERN | Güncel kaynak/test; replay için 5 hedefli test geçti, SQL/CI bekler |
| REF-BANK-01 | Ekstre import ve tekilleştirme | DIRECT_REUSE | Kaynak/test var |
| REF-JOURNAL-01 | Kaynaklı fiş taslağı ve farklı kişi onayı | REFERENCE_PATTERN | Kaynak/test var |
| REF-JOURNAL-02 | Kesin fişe bağlı ters kayıt | REFERENCE_PATTERN | Güncel kaynak/yerel kanıt; eski CI ayrı |
| REF-WORK-01 | Onay kuralı sürümü ve owner izni | DIRECT_REUSE | Kaynak/test var |
| REF-WORK-02 | Tek bildirim deposu | DIRECT_REUSE | Güncel kaynak/test; eski CI kanıtı yeni sürüme taşınmaz |
| REF-WORK-03 | Kayda bağlı not ve görev | DIRECT_REUSE | Kaynak/test var |
| REF-EVENT-01 | Outbox kiralama, tekrar ve teslim | REFERENCE_PATTERN | Eski CI ağacı eşleşiyor |
| REF-AI-01 | Veri sınıfı ve bütçe kapılı gateway | DIRECT_REUSE | Kaynak/test var |
| REF-AI-02 | Somut önizlemeye bağlı işlem hattı | SMALL_EXTENSION | Kaynak/test var |
| REF-AI-03 | Bilgi paketi sürümü ve onay | DIRECT_REUSE | Kaynak/test var |
| REF-AI-04 | Belgeden alan doğrulamalı taslak | DIRECT_REUSE | Kaynak/test var |
| REF-DOC-01 | Belge sürümü, bağlama ve yetkili indirme | DIRECT_REUSE | Eski CI ağacı eşleşiyor |
| REF-PDF-01 | Sipariş PDF üretimi | REFERENCE_PATTERN | Kaynak/test var |
| REF-REPORT-01 | Rapor, dışa aktarım ve kayıtlı görünüm | DIRECT_REUSE | Kaynak/test var |
| REF-UI-01 | Yetkili sekmeli çalışma alanı | REFERENCE_PATTERN | Eski CI ağacı eşleşiyor |
| REF-UI-02 | Loading/error/empty durum bileşeni | DIRECT_REUSE | Eski CI ağacı eşleşiyor |
| REF-UI-03 | Onaylı erişim talebi paneli | SMALL_EXTENSION | Kaynak/test var |
| REF-MIGRATION-01 | Work migration ve model örüntüsü | REFERENCE_PATTERN | Kaynak/test var |
| REF-MOTOR-01 | Dilme ve sarım golden hesapları | DIRECT_REUSE | Eski CI ağacı eşleşiyor |
| REF-MOTOR-02 | Soğuk hadde motoru | DIRECT_REUSE | Eski CI ağacı eşleşiyor |
| REF-MOTOR-03 | ERW boru/profil motoru | DIRECT_REUSE | Eski CI ağacı eşleşiyor |
| REF-MOTOR-04 | Boyama motoru | DIRECT_REUSE | Eski CI ağacı eşleşiyor |
| REF-MOTOR-05 | Boy kesme motoru | DIRECT_REUSE | Eski CI ağacı eşleşiyor |
| REF-BALANCE-01 | Kütle dengesi | DIRECT_REUSE | Eski CI ağacı eşleşiyor |
| REF-DUEDATE-01 | Üretim termin önerisi | DIRECT_REUSE | Eski CI ağacı eşleşiyor |
| REF-LINEAGE-01 | Üretim soy ağacı maliyet payı | DIRECT_REUSE | Eski CI ağacı eşleşiyor |
| REF-IDEMPOTENCY-01 | Komut tekrar kimliği | REFERENCE_PATTERN | Eski CI ağacı eşleşiyor |
| REF-AUTHORITY-01 | Güncel yetki yeniden kontrol sözleşmesi | DIRECT_REUSE | Güncel kaynak/test; eski CI yalnız geçmiş sürümde |
| REF-FIXTURE-01 | API kabul fabrikası | REFERENCE_PATTERN | Güncel kaynak/test; eski CI kanıtı yeni sürüme taşınmaz |
| REF-RESTORE-01 | Yedek/restore kanıtı doğrulayıcı | REFERENCE_PATTERN | Eski CI ağacı eşleşiyor |
| REF-EDOC-01 | Satış resmi iptal kanıtı sözleşmesi | REFERENCE_PATTERN | Eski CI ağacı eşleşiyor |
| REF-IMPORT-01 | Yapılı alış faturası içe aktarımı | REFERENCE_PATTERN | Güncel kaynak/test; eski CI kanıtı yeni sürüme taşınmaz |

Yeni oturum bütün kataloğu bağlama almaz: paketin `references` kimliklerinden ilgili kayıtları seçer, yalnız bunların kaynak ve testlerini açar. `adaptations` ve `limitations` işletme kuralı yerine geçmez. Kaynak değişince doğrulayıcı katalog güncellenene kadar drift verir.

Ölçüm: token sayacı yoksa UNKNOWN; tasarruf yüzdesi vaat edilmez. Değişen kod, süre, tekrar çalışma ve bulgu sayısı ilk teslimatlardan ölçülür.

26 Kasım geliştirmesi: REF-MFG-01/02 kendi yeni kaynak commit’ine bağlandı. Önceki CI eşliği geçmiş baseline olarak saklandı; yeni kod için SQL/CI kabulü iddia edilmedi.

27 Kasım: REF-CLOSE-01 güncel `0577612d4` kaynağına bağlandı. Eski CI eşliği geçmiş baseline olarak tutulur; yeni owner bağlantısının SQL/CI kabulü değildir. Katalog 50 referans olarak korunur.

REF-CARRY-01 test bağlantısı, dönem açılış devri yerine gerçek cari bakiye aktarımı SQL ve birim testlerine düzeltildi (`69ffd6ccb`). Eski makbuzda olmayan correlation kimliği uydurulmaz.

27 Kasım: REF-CLOSE-01 test fixture’ları YOL-D23 ile uyumlu farklı onaycı kullanacak biçimde güncellendi; REF-WORK-02/03 yeni stale bildirim kaynağına bağlandı. Güncel hash/commit kanıtları JSON’dadır; eski CI sonucu yeni kaynaklara aktarılmaz. Sales birim testleri 2440/2440 (0 skip), yeni Work bildirim arayüzü agent kaynağında 62/62 (0 skip); SQL/CI/runtime kabulü bekler.

REF-ORDER-01 güncel native onay korumalarına (`43d4e5063`), REF-UI-03 mevcut rol seçimi ve ilk-rol formuna (`6a8480eff`) bağlandı. İkincisi 35/35 yerel test, tsc/lint kanıtına sahiptir; önceki CI eşliği yalnız geçmiş kaydıdır. Yeni katalog maddesi eklenmedi; 50 referans korunur.

REF-CARD-01, native kimlik kararı güvenlik artımının `cdc4aac0c` kaynağına güncellendi; CreateAsync yeniden kullanılabilir. Katalog 50 kayıttır; kaynak/test kanıtı ve yeni kullanım için SQL/CI kabulü ayrıdır.

27 Kasım `5b07aacf3`: REF-OPENITEM-01 ve REF-LOGISTICS-01 kaynak parmak izleri mevcut küçük genişletmelere göre güncellendi. Kimlik claim/admission ve native onay/audit altyapıları yeniden kullanıldı; eski CI bu yeni kullanımı kabul etmiş sayılmaz. Gerçek SQL ve tren kapanışı bekler.

27 Kasım son artımında mevcut `REF-CARD-01`, atomik ilk vergi kimliği kodu ve SQL kaynak testiyle genişletildi; yeni referans kimliği oluşturulmadı. `REF-UI-03`, aynı rol seçim ekranındaki C3 salt okunur izin farkına güncellendi. İkisi kaynak/test sınıfında kalır; JSON ayrı head yerel kanıtlarını ve normal-host shell-pin engelini belirtir. Toplam50 referans/41paket değişmedi; eski CI yeni kullanıma kabul sayılmaz.

27 Kasım `a1c45b30f`: REF-JOURNAL-01 güncel native kaynak hash/blob/anchor’una bağlandı; Flow49 native owner/özgün makbuz/insan önizlemesi ve Work arayüzü42/42 kaynağına dahildir. `21d1fecbb` Muhasebe859/Host1262 ve `7c944b060`9UI1144/TSC0/lint20dosya0hata0uyarı ayrı exact-head kanıtlarıdır. Dönem47/48 native güvenlik önkoşulunun a1c45 Muhasebe867/Finans2518/Host1262PASS0skip makbuzları ayrıdır; references=false API yenilemesi tam all-reference build sayılmaz. `c247` previous_source_checkpoint ve `39a` tarihsel kaynak/test yerel kanıtları derin kopyayla ayrı tutuldu; eski CI yeni kaynağa aktarılmadı. GerçekSQL/normalHTTP/tarayıcı/tamCI/pin/K3/işletme kabulü bekler; katalog50/plan41 ve runtime0 korunur.

`59e09117e` REF-JOURNAL-01 mevcut kaynak/test hash/blob/anchor’u canlıdan yeniden doğrulandı; gövdeler değişmedi. Dönem47/48 aynı Accounting owner altyapısının dar yeniden kullanımıdır:44backend/42frontend/2staged; normal fiş dahil önceki42 eşli UI değişmez.224/b432,3d996 ve1fbd derleme/test kanıtları ayrı exact head’lerde korunur;59e Muhasebe949/Host1335PASS0skip (71yeni dönem vakası1335’e dahil); API yenilemesi references=false0/0, yeni tam all-reference build değildir. Bu yerel kanıt işletme kabulü değildir. c247/39a checkpoint’leri aynen, a1c45 yerel kanıtı ayrı derin kopyayla saklandı; eski CI aktarılmadı. SQL/HTTP/tarayıcı/CI/K3/runtime kabulü bekler, katalog50 korunur.

`bc4755a19` yalnız **REF-JOURNAL-02** kaynak/test hash/blob/anchor pointer’larını günceller; Flow50 özgün makbuz ve kaynak eşliğiyle45/45/0 kaynağa dahildir. Ayrı-head yerel kanıtlar harita JSON’undaki `journal_reversal_paired_checkpoint` kaydındadır; ilkfb13 UI1338PASS2FAIL0skip ayrı tutulur, sonbc475 aynı17tam dosya1340/1340PASS0skip ve27dosyalint0hata/0uyarıdır. TSC0 yalnızfb13’teki kanıttır. Eski c247 kaynak/test/CI beş alanı `previous_source_checkpoint` içinde derin kopyayla korunur, eski CI yeni kullanıma aktarılmaz. REF-JOURNAL-01 ve diğer49 referans değişmez; katalog50, gerçekSQL/runtime/CI/K3 kabulü bekler.

`d4ed8f3f8` native katalog activation önkoşulu için kanıt, harita JSON `catalog_activation_native_checkpoint` kaydına bağlandı. Mevcut50 referansta bu Accounting kataloğunun exact karşılığı yoktur; Settings `REF-CATALOG-01` yeniden amaçlandırılmadı ve yeni referans eklenmedi. Tüm50 referans gövdesi/tarihsel CI aynen korunur; native yerel Muhasebe1062/Host1413PASS, Work adapter veya gerçekSQL/runtime/K3 kabulü değildir.

28 Kasım `28637ed95`: katalog/mapping native owner kanıtı harita JSON `catalog_owner_mapping_native_checkpoint` kaydındadır. Mevcut REF-JOURNAL-01/02 kaynak/test blob/SHA256/anchor’ları güncel tree ile aynı; kayıtlı özgün head/CI/yerel kanıtlar taşınmadı. Exact katalog/mapping referansı yoktur; yeni ID eklenmedi,50 referans gövdesi aynen korundu. Work adapter/UI ve gerçekSQL/runtime/K3 kabulü bu native yerel test sonuçlarından çıkarılmaz.

28 Kasım `c3fd261c3` ek kaydı aynı `catalog_owner_mapping_native_checkpoint` altındadır: Flow51 source/DTO ve Flow52 owner kaynakları, f487 Muhasebe1236PASS0skip, ayrı a771 CS0246 hatası ve06e7 SQL kaynak faz düzeltmesi ayrıştırılır. Güncel fullAPI/Host/SQL NOT_RUN; eski head sonuçları taşınmaz. Yeni referans yok;50 referans provenance gövdeleri aynen korunur.

REF-ORDER-01, karma alış atomik onay kaynağı sonrası `1c455df97` sürümüne yenilendi. Aynı sürümde satınalma 1.533/1.533 geçti; admission/revizyon/API/UI, gerçek SQL ve tarayıcı kabulü bekliyor. Önceki referans geçmişi, kaynak/test kanıt sınıfı ve 50 referans korunur.

28 Kasım FNS-D129: REF-CREDIT-01 güncel native kaynak blobuna bağlandı; eski kanıt ayrı korunur. Yeni kredi/muhasebe/Work/UI yerel fazları JSON’da exact-head bazında tutulur; SQL/CI/tarayıcı/K3 kabulüne yükseltilmez. Katalog50/plan41 değişmez; çapraz ödeme kanıtı açık.

28 Kasım EXPENSE-CATALOG: REF-EXPENSE-01 mevcut Settings okuyucusuyla genişletildi; kaynak parmak izleri ve yerel kanıt paket JSON'una bağlandı. Geçmiş CI iddiası yükseltilmedi; 50 referansın23'ü eski CI ağacı eşleşmesi,27'si kaynak/test düzeyinde kalır. SQL/tarayıcı/CI/K3 yeni kullanım kabulü bekler.

29 Kasım REF-UI-03 mevcut insan talep formu kaynak/hash/blob/satırları `61001273a` ile eşlendi; eski kanıt ayrı korundu. Rol/kayıt UI145PASS ve TypeScript0 yerel kanıttır; gerçekSQL/tarayıcı/CI/K3 yerine geçmez. Referans sayısı50 değişmedi.

29 Kasım REF-UI-03 normal/Critical insan formu ve gerçek capability önkoşulu artımının 5728a35f2 kaynağına güncellendi. Önceki610 checkpointi ayrı korundu; kaynak/test sınıfı ve runtime NOT_RUN değişmedi. Yeni katalog maddesi yoktur.

29 Kasım REF-UI-03 ve REF-WORK-03 gerçek C3 sınır ve C2 native Work owner genişletmesine kaynak/hash/blob/satırlarıyla yenilendi. Önceki kaynak kanıtları ayrı saklandı;50 referans korunur. Geçmiş CI eşliği21, kaynak/test sınıfı29; yeni kullanımın SQL/tarayıcı/tamCI/K3 kabulü NOT_RUN.

29 Kasım kaynak yenilemesi: `14d441bbe13225320f0873e0605587dd42150c09` sürümünde mevcut 50 referansın 109 kaynak/test öğesi ham SHA-256, Git blob ve tekil tam sembol satırıyla karşılaştırıldı; değişen 9 referans bu sürüme bağlandı, önceki kanıtları JSON geçmişinde korundu. Geçmiş CI eşliği 21, kaynak/test sınıfı 29 olarak kaldı; yeni CI, SQL veya runtime kabulü ileri sürülmedi.

30 Kasım: REF-EDOC-01 ve REF-CARRY-01, ekonomik tarih sözleşmesi ve ilk tam cari devir kanıtının güncel kaynağına bağlandı; önceki CI kanıtı JSON geçmişinde korundu. 50 referansın 18'i geçmiş CI ağacı eşliği, 32'si kaynak/test düzeyindedir. 41 paket/50 referans doğrulayıcısı 0 hata; yeni SQL/CI/runtime kabulü değildir.

30 Kasım kaynak bağı yenilemesi: mevcut REF-BANK-01, REF-AI-02, REF-AI-04, REF-REPORT-01 ve REF-FIXTURE-01, `a024180d6feaa5dc2838d5d0c9018dc63ef62399` kaynak/test SHA-256, Git blob ve gerçek sembol satırlarına bağlandı. Önceki bağlar JSON geçmişinde saklanır; aynı adlı AI testinin kaymış satırı düzeltildi. Beşi kaynak/test düzeyinde ve runtime NOT_RUN kalır; geçmiş CI kanıtı yeni kaynağa taşınmaz. Yeni referans veya paket eklenmedi.

30 Kasım son dar kaynak bağı yenilemesi: yalnız REF-AI-02 ve REF-FIXTURE-01 içindeki mevcut AiCommandPipelineTests bağı, fixture/sözleşme düzeltmelerini içeren `7e1bc206a5fa9b011e3f4f5fd3704ba6f426a8bc` kaynak/hash/blob/satırına güncellendi. Önceki bağlar JSON geçmişinde korunur; kaynak/test sınıfı ve runtime NOT_RUN değişmez. 50 referans/41 paket korunur; yeni kabul kanıtı ileri sürülmez.
