# GöymenERP — Gereksinim izlenebilirliği v1 (2 Aralık 2026)

**Kaynaklar:**
- "GöymenERP Nihai Sistem ve Uygulama Planı", 26 Kasım 2026, 37 sayfa.
- "Konuşma dökümü", 25 Kasım 2026, 181 sayfa.

Sinan bu iki PDF'i 2 Aralık 2026 Claude oturumunun başında paylaştı; belgeler depoda değildir.

**Kod tabanı:** main `cf2d2989` (#1209 dahil) ve açık PR #1212 (head `25a30a75`).

**Yöntem:** İki belge yedi parçaya bölündü ve her parça depodaki kodla satır satır eşleştirildi. Bu bir salt okuma incelemesidir; testler bu incelemede yeniden koşulmadı.

Her satır şu durumlardan birini taşır:

| Durum | Anlamı |
|---|---|
| VAR | Kaynak kod ve test var |
| KISMI | Bir kısmı var |
| YOK | Kod yok |
| KARAR-GEREKLI | İşletme kararı yok |
| INSAN-KAPISI | Gerçek veri, rol/grant, sağlayıcı veya aktivasyon insanda |
| ERTELENDI | Kararla sonraya bırakıldı |

"VAR", kodun ve otomatik testin bulunduğu anlamına gelir. İşletme kabulü (UAT) hiçbir satır için yapılmadı.

## 1. Sayısal özet

| Kaynak | VAR | KISMI | YOK | KARAR-GEREKLI | INSAN-KAPISI | ERTELENDI | Toplam |
|---|---|---|---|---|---|---|---|
| Plan s.1–9 (mimari, yetki, onay) | 44 | 22 | 2 | 2 | 4 | 2 | 76 |
| Plan s.10–15 (cari, ürün, alış, fatura, stok, satış) | 35 | 28 | 1 | 4 | 6 | 8 | 82 |
| Plan s.16–20 (üretim, fason, lojistik, finans, muhasebe) | 40 | 21 | 3 | 4 | 6 | 5 | 79 |
| Plan s.21–31 (belge, rapor, ekipman, Work, AI) | 24 | 27 | 3 | 7 | 8 | 6 | 75 |
| Plan s.32–37 (uygulama planı, canlıya geçiş, UAT) | 19 | 25 | 8 | 4 | 6 | 1 | 63 |
| Döküm s.1–90 (muhasebe, e-Belge, satınalma) | 10 | 14 | 5 | 2 | 1 | 7 | 39 |
| Döküm s.90–181 (canlıya geçiş, akışlar) | 18 | 6 | 2 | 2 | 5 | 2 | 35 |
| **Toplam** | **190** | **143** | **24** | **25** | **36** | **31** | **449** |

Not: bazı satırlar birden çok maddeyi birlikte sayar (örneğin "P26-1..5"). Oranlar bu yüzden yaklaşıktır.

**Sonuç:**
- Mimari ve çekirdek iş kurallarının büyük kısmı kodda var. Bunlar arasında modüller, şirket ayrımı, onay ayrımı, idempotency, audit, beş üretim motoru, finans, muhasebe ve sınıflandırma, Work ve AI temeli sayılabilir.
- Eksikler üç grupta toplanıyor:
  1. Kodla kapatılabilecek boşluklar (bölüm 2).
  2. İşletme kararı bekleyenler (bölüm 3).
  3. Gerçek veri ve insan kapıları (bölüm 4).
- **En büyük açık işletme kabulü.** Hiçbir paket "kabul edildi" durumunda değil; uçtan uca gerçek rol, SQL ve tarayıcı provası koşulmadı.

## 2. Kodla yapılabilecek işler (öncelik sırasıyla)

### A. Canlıya geçiş ve açılış (birinci provanın ön koşulu)
1. **P2-c cari açılış partisi:**
   - ERP kendi kodunu üretir; entegrasyon kodu ayrı alanda tutulur.
   - Vergi numarası kayıtlı bir cariyle eşleşirse mevcut cari bu şirkete bağlanır.
   - Cari kartına vergi dairesi alanı eklenir; şablona adres satırı eklenir.
   - Kararlar #1189'da: 7354875757 ve 7355053616.
2. **P2-d:** kasa, banka ve kredi açılış partisi.
3. **P2-e:** fatura bazlı açılış; alacak mevcut yoldan, borç yeni yoldan (YOL-D52).
4. **P2-f:** çek/senet portföyü açılışı (YOL-D53).
5. Mizan ile alt defteri karşılaştıran mutabakat aracı ve günlük fark raporu.
6. İşletme kabul kayıt şablonu: U01–U32 ve AT-001…070 eşlemesi; senaryo başına şirket, rol, kaynak kimliği, etki ve tarih.
7. Runbook'a prova-1, eşleme düzeltme, prova-2 ve UAT adımları ile sahiplerinin eklenmesi. Geri dönüşte dış etkileri uzlaştırma prosedürü.
8. Restore sonrası outbox/inbox replay aracı ve tatbikat betiği.
9. İzleme ve alarm (DEC-TEC-009): merkezi metrik/trace, yedek alarmı.
10. Genel, şirket/rol kapsamlı özellik bayrağı. Açıklanamayan fark veya yetki ihlalinde ilgili yazma yolunu durduran mekanizma (eşikleri karar ister).

### B. Kalite kapıları ve kayıtlar
1. Yeni Python testleri CI'da koşmuyor; bağlanmaları `.github` değişikliği ve iki review ister. Testler: opening_reconciliation, production_migration_package, backup_restore_verifier, delivery_reference_catalog.
2. `UYGULAMA_PAKETLERI_2026-11-26.json` ve referans kod kataloğu `cf2d2989`'a göre tazelenmeli. Örnek: T2/RELEASE ve Q-C2 durumları eski.
3. MAL/MKS/VAR/EB numara çakışmaları için eşleme tablosu.

### C. Operasyon ekranları ve akış boşlukları
1. **P5:** Normal satış sevkinde fiilî araç çıkışı ayrı olay olmalı; e-İrsaliye kanıt kapısı da eklenmeli (W3-LOJISTIK/EXIT-EVIDENCE).
2. Fatura içe aktarma panelinde zorunlu "satış/üretim girdisi" seçimi kaldırılmalı ve muhasebenin onaylı varsayılanına bağlanmalı. Bugünkü zorunluluk ROL-D26 ile çelişiyor.
3. Talepten sipariş oluşturma ekranı eksik: ekran `sourceRequestId`'yi hep boş gönderiyor.
4. Karma mal+hizmet siparişinin üyelik ve onay önizlemesi ön yüze bağlanmalı; arka uç hazır.
5. Satınalmada satır kapatma ve yeniden açma ekranı yok; arka uç ve testi var.
6. "Fatura bekleyen kabul" listesi yok.
7. Genel liste dışa aktarımı ve kayıtlı görünüm yalnız rapor merkezinde var; operasyon listelerine taşınmalı (YOL-D1).
8. "İşlerim" tek kutuda dört görünüm olmalı; üçü "yakında" durumunda.
9. Raporlar menü grubu çizilmiyor.
10. Durum eksenleri yalnız satışta var; satınalma, lojistik ve üretime taşınmalı.
11. Küçük işler:
    - Emir maliyeti ekranında "malzeme maliyeti" etiketi.
    - Muhasebe ekranlarında "resmî defter değildir" ibaresi.
    - ERP satış faturası PDF'i.
    - Plan üstü sevk reddi için özel Türkçe metin.
    - Cari 360'ta risk gösteriminin doğrulanması.
12. Satış siparişi iptali üretim tahsisini bırakan bir zincir değil: kullanıcıyı sahip ekrana gönderiyor. Akış tasarlanmalı.

### D. Fason
1. Giden fasonda dış lokasyona gönderim, kısmi dönüş, eksik/hasar ve kalan mal takibi.
2. Gelen fasonda müşteri malının stoğa girişi için ayrı komut.
3. Stok sahibi değişikliği ayrı bir işlem olmalı (tasarım ve karar).

### E. Yetki ve rol ekranı
1. Atama önizlemesi şunları göstermeli: kaldırılan erişim, kendi kaydını onaylama riski, atanmamış zorunlu onaycı ve hassas veri. SoD değerlendirmesi bugün "değerlendirilmedi" dönüyor.
2. Rol şablonları 7 kullanıcı grubunda gösterilmeli; çok şirketli atama ve şablon kopyalama/yayımlama tek işlem olmalı.
3. Persona-negatif görünüm testleri: maliyet, bakiye ve hesap planının dışa aktarımda, AI'da ve doğrudan URL'de görünmemesi.
4. ROL-D23 acil erişim akışı: süreli, gerekçeli ve ikinci onaylı. Ya da genel grant talebiyle eşlendiğinin kanıtlanması.

### F. AI
1. **P3 / AI-D59:** üç Work komutunda talep eden kişinin onayı.
2. **AI-D60** (bu konuşmada verildi): zamanlı model çağrısı kilit dışına alınır; hata olursa "başarısız, tekrar denemek ister misiniz?" diye sorulur.
3. Prompt enjeksiyonu eval maddesi, belge taslağının 90 gün sonra pasifleştirilmesi, yetki etki önizlemesinde kapsam genişlemesi.

### G. e-Belge (sağlayıcıdan bağımsız temel)
1. Sağlayıcı sözleşmesi, ticari/teknik/hukuki durum modeli, ham kod saklama, Fake/Test sağlayıcı ve giden outbox/sorgu hattı. Kodda hiçbiri yok.
2. Zamanlaması YOL-D14'e göre Dalga 2'dir. Gerçek entegratör bağlantısı insan kapısında (OPEN-016).

## 3. Karar gereken konular
1. Yedi strateji kararından beşi sicilde yok: ilk kullanım şirketi, Tren-2/pilot, dijital fabrika, KOSGEB ve aşamalı geçiş.
2. İşletme sarfı/bakım alımlarının onaycısı ve yatırım/bütçe dışı gider limitleri (Q-NOPO-APPROVER).
3. Elektrik/kira gibi rutin gider kuralı. Çalışan harcaması ve avansının nasıl yürüyeceği.
4. Çek ciro ve verilen çek; tahsil sonrası iade.
5. Satış kaynak planının temel birime (adet/metre) genişlemesi; ürün tipi ile üretim/alış eşlemesi.
6. DEC-PRD-007'deki "bütün ürünlerde kg" kuralının gider/sarf/hizmet için dar uzlaştırması.
7. Satınalmacının doğrudan cari aktive edip edemeyeceği.
8. UBL-TR XML dışa aktarımı ayrıntıları (SAT-D278); konsolidasyon kapsamı.
9. Proaktif istisna olayları ve eşikleri (Q-EXCEPTIONS); Dalga 2–6 önceliği.
10. 13 haftalık nakit planı tampon politikası (DEC-FIN-013 kilitli, OPEN-011 açık).
11. Muhasebe personelinin kesin fiş yetkilerinin şirket ve tutar bazında listesi.
12. Mikro sürümü/dosya biçimi ve belge türü başına tek fiş sahibi (Q-MIKRO, OPEN-016).
13. Alışta "önce fatura, sonra mal" akışı (U06).
14. Nakliye/gümrük maliyetinin dağıtım kapsamı (ALS-D80, DEC-PRDCT-009).
15. Cutover: açılış tarihi, kesin RPO/RTO, geçiş saati, destek kişileri, fark toleransı ve durdurma eşikleri (Q-CUTOVER).

## 4. Gerçek veri ve insan kapıları
- Kişi–şirket–rol–yedek listesi ve 17 Critical izin ataması (Q-PEOPLE).
- Üç şirketin kurulum bilgileri (Q-SETUP) ve onaylı ilk kurulum dosyası (YOL-D50).
- Ürün ailesi–birim matrisi ve dönüşüm değerleri (Q-UNITS). Bu gelmeden stok uygunluğu her seçimi 503 ile reddediyor ve gerçek açılış sayımı uygulanamıyor.
- Mikro hesap planı eşlemesi (Q-MAPPING) ve leasing KDV eşlemesi (Q-LEASING).
- Test/UAT ortamı, secret, kimlik sağlayıcı ve MFA (OPEN-013), belge kasası.
- e-Belge entegratörü (OPEN-016), AI sağlayıcısı ve bütçe (OPEN-014/020), aktivasyon bayrakları.

## 5. Önerilen sıra
1. PR #1212'yi kapat. Review düzeltmeleri `25a30a75`'te; iki K3 review ve CI bekleniyor.
2. A grubu (P2-c, P2-d, P2-e, P2-f, mutabakat, UAT şablonu, runbook). Paralelinde C-1 (P5 araç çıkışı) ve C-2 (zorunlu amaç seçimi).
3. B-1 CI bağlantısı ve paket tazelemesi.
4. F (P3 AI) ve kalan C ekranları.
5. D, E ve G.
6. Bölüm 3 kararları ve bölüm 4 verileri geldikçe birinci prova, ardından ikinci prova ve UAT.

---

# Ekler — kaynak bazında satır satır tablolar

## Plan s.1–9 (ajan raporu; mimari, yetki, onay rotaları). Kodda 317 izin / 17 Critical / 302 CompanyWideOnly.
| No | Gereksinim | Durum | Kanıt | Eksik |
|---|---|---|---|---|
| P1-1 | Öneriler onaysız rol/para/stok/vergi/canlı değişikliği yapmaz | INSAN-KAPISI | AGENTS.md insan kapıları; activation_gates | — |
| P1-2 | Açık talepler karar siciline uzlaştırılır | VAR | SINAN_KARARLARI_2026-11-26_UYGULAMA; open_questions | — |
| P2-1 | 19 backend modülü korunur | VAR | src/backend/Modules (19); ModuleDependencyGuardTests | — |
| P2-2 | Tren-2 kapsamıyla biter | KISMI | cf2d2989 (#1209) | Paket JSON durumları eski; işletme kabulü açık |
| P2-3 | Ana sürüm işletme kabulüne hazırlanır | KISMI | BOOTSTRAP, CUTOVER, #1212 | İki prova, restore, gerçek veri |
| P2-4 | Work/AI ayrı ERP değil; komut sahip modülde | VAR | Work README; WorkDecisionHostV1 | — |
| P2-5 | Aynı şemaya eşzamanlı farklı yazar yok | VAR | coordination.leases; guard pinleri | — |
| P2-6 | İleri AI/akıllı fabrika/SaaS/özel entegratörlük kapsam dışı | ERTELENDI | deferred; DEC-GOV-007 | Q-EQUIPMENT |
| P3-1 | main/Tren-2 son durum + tam CI | VAR | cf2d2989 | — |
| P3-2 | Kanıt zinciri karar→API→ekran→test→SQL/tarayıcı→senaryo | KISMI | technical/business_acceptance | SQL/tarayıcı/işletme halkaları çoğunda NOT_RUN; hiçbir paket ACCEPTED değil |
| P4-1 | Tek ERP, her gerçeğin tek sahibi | VAR | modül sahipliği; ModuleDependencyGuardTests | — |
| P4-2 | Mikro/banka adaptörü, e-Belge sağlayıcısı, makine gateway | KISMI | FNS-D130/131 sentetik; MIKRO-EDOC review | Q-MIKRO; sağlayıcı |
| P4-3 | CompanyId her kritik kayıtta, sunucu kontrolü | VAR | CompanyContext; TenantQueryFilterBypassGuard | — |
| P4-4 | Modül başka modül tablosuna yazmaz | VAR | ModuleDependencyGuardTests; WriteOwnershipGuard testleri | — |
| P4-5 | Kritik komut iskeleti | VAR | Idempotency; CorrelationContext; CommandExecutionTests | — |
| P4-6 | Outbox/inbox | VAR | OutboxDispatchContractsV1 | Dispatcher aktivasyonu insanda |
| P4-7 | Ortak hesap = UI sonucu | VAR | ADET_KG/SAT_S12 golden | Satış dışı golden sınırlı |
| P4-8 | Belge sürümleri korunur | VAR | DocumentVersionServiceTests | — |
| P4-9 | Silme yerine ters işlem | KISMI | ters kayıt servisleri; Down THROW | Genel "silme yok" guard testi yok |
| P4-10 | AI ham SQL çalıştırmaz | VAR | Api/Ai allowlist; AiWpA3cReadToolsTests | — |
| P5-1 | Altı durum ekseni, tek Status yok | KISMI | sales/SalesOrderStatusAxes | Satınalma/lojistik/üretimde eksen yok |
| P5-2 | Satınalmacı mali hesabı görmez | KISMI | fiscal-classifications.manage | Rol bazlı negatif görünüm testi yok |
| P5-3 | Operasyon kâr/bakiye/hesap planı görmez | KISMI | sales.orders.margin.read | Bakiye/hesap planı persona-negatif testi yok |
| P5-4 | Muhasebe fiyat/fiziki gerçeği değiştiremez | KISMI | CLASSIFY-MIN | Gerçek SQL uçtan uca kabul |
| P5-5 | Detayda onay/sürüm/kimin işi görünür | KISMI | WorkDecisionPage; ExceptionHome | Listede ortak özet etiketi yok |
| P6-1 | 16 rol şablonu | INSAN-KAPISI | ROL_YETKI_TASLAGI (taslak) | Q-PEOPLE |
| P6-2 | Şablonlar 7 kullanıcı grubunda | YOK | identity ekranında gruplama yok | Grup eşlemesi |
| P6-3 | Kişiye şirket bazında farklı rol | VAR | RoleAssignment(CompanyId); ActiveRoleCodeReaderTests | — |
| P6-4 | SAT birleşik, tek OPM, ayrı MUHM, KAL pasif, KNT ops. | VAR | ROL-D1/D2/D5/D14/D20 | Atama insanda |
| P6-5 | Denetçiye hesap yok, rapor paketi | VAR | reporting.auditor-package.export | — |
| P6-6 | SYS marj görmez; grup dökümü dar izin | VAR | ROL-D21; reporting.intercompany.read | — |
| P6-7 | GM finans kaydı açmaz | INSAN-KAPISI | ROL_YETKI öneri | — |
| P6-8 | SYS kendi kritik grant'ını onaylayamaz | VAR | AccessGrantRequestTests | — |
| P6-9 | SATM fiyat listesi hazırlar/yayımlar | VAR | PriceList.cs; ...RolD18 testi | — |
| P7-1 | Tek akış kullanıcı→şirket→şablon→etki→onay | KISMI | IdentityUserManagementPage; AccessGrantPanel | Çok şirket seçimi yok |
| P7-2 | Şirket başına kopyalanabilir şablon | KISMI | RoleAssignment.CompanyId | Şablon kopyalama komutu yok |
| P7-3 | Varsayılan şirket kapsamı | VAR | AccessScopeType; CompanyWideOnly | — |
| P7-4 | Etkili yetki önizlemesi | KISMI | IdentityAccessRequestImpactV1 | Hassas veri, onay türü yok; SoD "değerlendirilmedi" |
| P7-5 | Önizlemede kaldırılan erişim/kendi kaydı/atanmamış onaycı | YOK | — | Üç alan + negatif test |
| P7-6 | Gelişmiş izin matrisi ayrı sekme | VAR | IdentityRoleDetailPage | — |
| P7-7 | Şablon yayımlama + atama tek işlem | KISMI | RoleDefinition.Version | Rol yayımlama ucu yok |
| P7-8 | 17 Critical şablona otomatik taşınmaz | VAR | ErpPermissions.Critical; KIM-D56 | — |
| P7-9 | İzin katalog/endpoint eşi doğrulanır | VAR | YETKI_KAYNAK_ESLESMESI; verify_delivery_reference_catalog | Eşleme leksik |
| P7-10 | Dev seed SYS cari işlemi; ROL-D6 uzlaştırma | KISMI | identity-seed.json; IdentityInitialReferenceV1 | Onaylı S5 dosyası insanda |
| P7-11 | Canlı bootstrap + ilk admin ayrı akış | VAR | FounderBootstrapService; first-admin | Prova insanda |
| P7-12 | Ayrılan personelin erişimi/oturumu/AI işi biter | KISMI | session stamp; AiScheduledTaskServiceTests | Uçtan uca iptal kabulü |
| P8-1 | HRC/ticari mal: ALM/SAT hazırlar, ALMM onaylar | VAR | purchasing.orders.approve; PurchaseOrderApprovalTests | — |
| P8-2 | Sarf/bakım/depo: OPM/bölüm onayı | KARAR-GEREKLI | Q-NOPO-APPROVER | Departman rotası |
| P8-3 | Yatırım/bütçe dışı gider: GM ve limitler | KARAR-GEREKLI | izin adı yok | Limit kararı |
| P8-4 | Satış istisnası SATM, kendi talebini onaylamaz | VAR | sales.*-exception.approve; YOL-D47 | — |
| P8-5 | Fatura farkı MUHM; siparişi onaylayan onaylamaz | VAR | VarianceDeciderExclusions (ROL-D10) | — |
| P8-6 | Mali sınıflama MUH; düzeltme farklı MUHM | VAR | ROL-D26; AccountingFiscalCorrectionV1 | Q-MAPPING |
| P8-7 | Mal kabul farkı ALMM; sayım/transfer farkı OPM | VAR | approve-variance; WorkDecisionHost | — |
| P8-8 | Üretim planı/kapanış/hurda OPM | VAR | manufacturing.plans.approve | — |
| P8-9 | Tartım farkı OPM; irsaliye OPM/SATM | VAR | logistics.*.approve | — |
| P8-10 | Finans FINM/GM; ROL-D11 tek adım | VAR | ManualBankPayment ApprovalSafety | — |
| P8-11 | Dönem/fiş MUH-MUHM; yeniden açma GM | VAR | accounting.periods.reopen (ROL-D12) | — |
| P8-12 | Rol/kritik politika SYS; insan kapısı | VAR | identity.access.approve | — |
| P8-13 | Kural zinciri tür→izin→kapsam→yedek→süre | VAR | WorkApprovalRulesV1 | — |
| P8-14 | Karma sipariş satırları ilgili yetkiliye | ERTELENDI | ALS-D129 | — |
| P8-15 | Maddi değişiklikte yalnız etkilenen onay düşer | KISMI | revizyon kuralları | 64 akış NOT_VERIFIED |
| P8-16 | Yedek → sahipsiz onay; otomatik onay yok | VAR | WorkApprovalFollowUpMaintenanceV1 | escalate izni ataması |
| P8-17 | Süreli vekil, zincirsiz | VAR | WorkDelegationServiceV1 | YOL-D46 |
| P9-1 | Gizli alan API/dışa aktarım/AI/URL'de de yok | KISMI | marj testleri; CapabilityRoute | Dışa aktarım ve 317 izin ölçeğinde negatif kabul yok |
| P9-2 | Başka şirket ID'si ile sızıntı yok | VAR | şirket testleri | — |
| P9-3 | ALM+ALMM kendi siparişini onaylayamaz | VAR | PurchaseOrderApprovalTests | — |
| P9-4 | Vekâlette tarih/izin/şirket/hazırlayan kontrolü | VAR | WorkDelegationServiceTests | Tarayıcı kabulü yok |
| P9-5 | SYS'e iş kaydı/marj yok; acil erişim süreli | KISMI | AccessGrantRequest ValidUntil | ROL-D23 acil erişim akışı yok |
| P9-6 | MUH yalnız sınıflama alanına müdahale | VAR | ROL-D8 | — |
| P9-7 | Sahipsiz onay kaybolmaz | VAR | WorkApprovalFollowUpTests | — |
| P9-8 | Rol iptalinde oturum/iş/bildirim/indirme/AI kontrolü | KISMI | P7-12 | Bildirim/indirme kanıtı yok |
| P9-9 | Üç şirketin kişi/görev/yedek listesi | INSAN-KAPISI | Q-PEOPLE, Q-SETUP | — |
| P9-10 | ROL-D1–D25 izin karşılıkları koddan kontrol | VAR | registration testleri | — |
| P9-11 | Açık yetkiler tek karar listesinde, tek grant paketi | KISMI | ROL-D26, AI-D59 | Tek grant paketi hazırlanmadı (insan) |
| P9-12 | Test kullanıcılarıyla rota/çift rol/iptal; MFA | KISMI | LocalTwoFactor; recovery komutları | OPEN-013 OIDC/MFA |
| P9-13 | Hazırlayan/onaylayan ayrımı doğru iş kutusunda | VAR | awaiting-my-decision; WorkInbox.test | — |

## Plan s.10–15 (ajan raporu; organizasyon/ayarlar/cari, ürün, satınalma, gelen fatura, stok, satış)
| Kod | Gereksinim | Durum | Kanıt | Eksik |
|---|---|---|---|---|
| P10-01 | Şirket/tesis/lokasyon/iş merkezi/takvim | VAR | Organization.Domain; OrganizationMasterData SQL testleri | — |
| P10-02 | Sürümlü şirket politikası (birim/kur/vergi/tolerans/seri) | VAR | Settings CompanyPolicy, DocumentNumberSeries, ExchangeRateResolver | — |
| P10-03 | 3 şirket ilk kurulumu | INSAN-KAPISI | SetupCommandLine, DatabaseCommandLine (#1212); YOL-D50 | Q-SETUP, Q-PEOPLE |
| P10-04 | Eksik ayarda açık hata, sahte varsayılan yok | VAR | ISettingsPrerequisiteProvider | — |
| P10-05 | Politika sürümü belgeye sabitlenir | VAR | PurchaseOrderPricing, SalesPolicyTimelineV1 | — |
| P10-06 | Masraf merkezi | ERTELENDI | DEC-GOV-007, DEC-PRDCT-009 | CostCenterId genişleme noktası da yok |
| P10-07 | Ölçüm cihazları ayrı ekipman | ERTELENDI | EQUIPMENT-LINK | — |
| P10-08 | Grup görünümü, kur yöntemi | KISMI | intercompany raporu | Konsolidasyon/kur yöntemi yok |
| P10-09 | Ortak taraf + şirket hesabı, e-Belge profili, Cari 360 | VAR | Party, CompanyPartyAccount, Cari360Tabs | — |
| P10-10 | Cari IBAN, grup şirketi bağı | VAR | CounterpartyPartyIbanService; GroupCompanyLink | — |
| P10-11 | Yeni tedarikçide kimlik + benzer ad kontrolü, yabancı kimlik | KISMI | link-candidates; tax-identity/duplicates | Yabancı kimlik yok |
| P10-12 | İşlem ekranında hızlı cari | VAR | CariQuickCreate; CounterpartyCreationNeedV1 | SQL/tarayıcı kabulü |
| P10-13 | Eksik bilgide taslak, tamamlanmadan resmî belge/ödeme yok | KISMI | talep yolu | Party taslak durumu ve tamlık kapısı yok |
| P10-14 | IBAN değişiminde doğrulama, ödeme önerisi yeniden teyit | KISMI | izin + audit + pasifleştirme; CARI-DEC-004 (KABUL) IBAN için talep + onay akışını ister | Kodda tek izin (`counterparty.party-ibans.manage`), CARI-DEC-004 akışı ve yeniden teyit yok (KIM-D64, İP-16) |
| P10-15 | Grup şirketi karşılıklı mutabakat | KISMI | grup bağı + rapor | Mutabakat akışı yok |
| P10-16 | Cari risk çift sayımsız | VAR | FinanceSalesPartyRiskReadPortV1 | Cari 360 gösterimi doğrulanmadı |
| P10-17 | Aktif cari açma MUHM/GM | INSAN-KAPISI | izinler (grant yok) | — |
| P10-18 | Satınalmacıya doğrudan cari aktivasyonu | KARAR-GEREKLI | plan "yeni karar" | — |
| P10-19 | Şirket/kullanıcı veri görünümü | VAR | security boundary SQL testleri | — |
| P11-01 | Ürün kartı, aile, roller, fiyat listesi, profil ağırlık, paket | VAR | Product modülü | — |
| P11-02 | Dönüştürücü her yolu garanti etmez | KISMI | ProductUnitConversionCalculatorV1 | Satış kaynak planı yalnız kg |
| P11-03 | HRC rulo kg/etiket/teorik metre | KISMI | Kilograms, MaterialLabel, HeatNumber | Teorik metre yok |
| P11-04 | Boru/profil kg+adet | VAR | PieceCount; ADET_KG AK-1..8 | — |
| P11-05 | Boya/yağ kg/L/adet, onaylı dönüşüm | KISMI | SettingsUnitConversionPolicies | Q-UNITS |
| P11-06 | Sarf adet; stok veya doğrudan kullanım | KISMI | temel birim stok | Ürün bazında kural yok (Q-UNITS) |
| P11-07 | Hizmet/gider stok dışı, hizmet kabulü | VAR | PurchaseServiceOrder; service-acceptances | — |
| P11-08 | Ürün/hizmet/sabit kıymet ayrı sahip, tek gruplu arama | KISMI | KIM-D49 | Ortak gruplu arama yok |
| P11-09 | Ortak mali kalem kataloğu | KISMI | SettingsReferenceListsV1 | Tek katalogda toplanmamış |
| P11-10 | Eşleme önceliği 1–4, AI yalnız öneri | KISMI | mapping resolver | Dört kademe açık değil; Q-MAPPING |
| P11-11 | Kullanım amacı karta kilitlenmez | KISMI | işlem payı sınıfı | Kart sınıfı (SAT-D419) ile öncelik netleşmeli |
| P11-12 | DEC-PRD-007 kg zorunluluğu gidere genellenmez | KARAR-GEREKLI | DEC-PRD-007 KILITLI | Dar uzlaştırma kararı |
| P11-13 | Satış/alış ekranı mali hesap göstermez | KISMI | — | Koruyan test yok |
| P12-01 | Talep/sipariş/onay/termin/kur/kabul/iade | VAR | PurchasingService.* | — |
| P12-02 | Çok satırlı ekran ve talep bağlantısı | KISMI | PurchaseOrderCreatePage | Talepten sipariş UI yok (sourceRequestId null) |
| P12-03 | Tek belgede karma mal+hizmet | KISMI | backend uçları | Frontend üyelik/önizleme uçlarını çağırmıyor |
| P12-04 | Farklı onaycı için tek istisna işi | ERTELENDI | ALS-D129 | — |
| P12-05 | Onay satır sürümüne bağlı | VAR | PurchaseMixedOrderBindingV1 | Ekranı yok |
| P12-06 | Onaylı satırlar bağımsız ilerler | ERTELENDI | ALS-D129 | — |
| P12-07 | Kısmi teslim/kalan/tolerans görünür | VAR | PurchaseOrderRealization; detay sayfası | — |
| P12-08 | Kalan iptali kabulü geri almaz | KISMI | cancellation | Satır kapatma ekranı yok |
| P12-09 | Kabul düzeltmesi ≠ fiziksel iade | VAR | reversal vs supplier-returns | — |
| P12-10 | Avans gerçek ödeme; proforma | ERTELENDI | ALS-D50 | — |
| P12-11 | İlk kullanım kanıtı (3 satır, 2 kabul…) | INSAN-KAPISI | MixedInvoiceMatching SQL | Gerçek prova |
| P12-12 | Kullanıcı mali sınıf seçmeden ilerler | KISMI | sipariş ekranında yok | InvoiceImportAdmissionPanel amaç zorunlu |
| P13-01 | Sipariş+kabul+fatura eşleşmesi, fark istisnası | VAR | PurchaseIncomingInvoiceWorkflow | — |
| P13-02 | Önce fatura | KISMI | eşleştirme kabul istiyor | Eşleşmemiş fatura akışı doğrulanmadı |
| P13-03 | Önce mal, fatura bekleyen kabul listesi | KISMI | InventoryPendingCostRows | Fatura bekleyen kabul ekranı yok |
| P13-04 | Siparişsiz/acil alım | VAR | ALS-D130/131/133 | Q-NOPO-APPROVER |
| P13-05 | Elektrik/kira rutin kural | KARAR-GEREKLI | Q-NOPO-APPROVER | — |
| P13-06 | Çalışan harcaması/avans | YOK | — | Karar sorusu gerekli |
| P13-07 | Belirsiz kartta bekleyen kabul | KISMI | commercial review | Ayrı bekleme alanı yok |
| P13-08 | UBL import; amaç zorunlu olmamalı | KISMI | PurchaseInvoiceImport | Amaç hâlâ zorunlu |
| P13-09 | Muhasebe sınıflama ekranı | VAR | FiscalClassificationPage | Q-MAPPING |
| P13-10 | Fatura yayımlama rol+runtime | INSAN-KAPISI | activation_gates | — |
| P13-11 | Benzer fatura uyarısı, ETTN tekilliği | VAR | PurchaseInvoiceDuplicateRule | — |
| P13-12 | Çoktan çoğa kabul/fatura dağılımı | VAR | PurchaseInvoiceAcceptanceSelectionV1 | — |
| P13-13 | Fatura kaydı/hukuki kabul/kesinleşme/ödeme ayrı | KISMI | ayrı uçlar | e-Belge hukuki kabul/ret yok |
| P13-14 | Siparişsiz alım V1 dar destek | VAR | ALS-D130 | Q-MIKRO |
| P14-01 | Etiket/lot/transfer/blokaj/bölme/sayım/tahsis | VAR | Inventory modülü | — |
| P14-02 | Adet–kg tutarlılığı | VAR | StockLedger | — |
| P14-03 | Mülkiyet/yer/kullanılabilirlik/tahsis/mali sınıf ayrı | KISMI | — | Lot düzeyi mali sınıf görünümü yok |
| P14-04 | Tahsis değişimi fiş değil | VAR | AllocationChanges; ALS-D134 | — |
| P14-05 | Müşteri malı ayrı | VAR | ownership guard'ları | — |
| P14-06 | Tahsis/bekletme/rezervasyon çift düşmez | KISMI | DemandCap | Yükleme bekletmesi doğrulanmadı |
| P14-07 | 150→153 virmanı | KISMI | FiscalCorrection | Tahsise bağlı tetik yok |
| P14-08 | Sonradan gelen nakliye/fiyat farkı izi | ERTELENDI | ALS-D80 | — |
| P14-09 | Uzlaşma öncesi resmî maliyet iddiası yok | ERTELENDI | ALS-D80 | Mali müşavir |
| P14-10 | Düzeltme dönem sınırını korur | VAR | AccountingPeriod | — |
| P14-11 | Stok işletme kabulü | INSAN-KAPISI | SQL testleri | İşletme provası |
| P14-12 | Eşzamanlı tahsis stoğu aşmaz | VAR | concurrency testleri | — |
| P15-01 | Teklif/sipariş/iskonto/revizyon/kalan iptali | VAR | SalesDraftService.* | — |
| P15-02 | Kapanış eksenleri | KISMI | Status; OwnerAxesHost | Fiziksel zincir kabulü |
| P15-03 | Stoktan kaynak gerçek birimle | KARAR-GEREKLI | SourcePlans NEEDS-SINAN | Temel birimli kaynak planı kararı |
| P15-04 | Gelecek alıştan pay | VAR | FutureAllocation | — |
| P15-05 | Üretimden plan/emir tahsisi | KISMI | PlanAllocation | Ürün tipi→üretim/alış eşlemesi kararsız |
| P15-06 | Fason satış | INSAN-KAPISI | SUBCONTRACT kabulü | — |
| P15-07 | Hurda/ikinci kalite | VAR | LabelClassification | — |
| P15-08 | Demirbaş/masraf yansıtma | ERTELENDI | DEC-GOV-007 | — |
| P15-09 | İkinci sevkte güncel risk | VAR | ShipmentRiskGate | — |
| P15-10 | Eksenler ayrı, zorla kapatma | VAR | SAT-D478/479 | — |
| P15-11 | İade/ret ayrı | VAR | LOJ-D22 | — |
| P15-12 | T2 satış ekleri (imzalı kabul, teklif PDF…) | VAR | ilgili testler | — |

## Plan s.16–20 (ajan raporu; üretim, fason/lojistik, finans, muhasebe, maliyet/açılış/Mikro)
| No | Gereksinim | Durum | Kanıt | Eksik |
|---|---|---|---|---|
| P16-1 | Beş motor; plan=emir, çok gerçekleşme | VAR | Engines/*; ProductionPlan/Order; Engines testleri | FIVE-ENGINES işletme kabulü |
| P16-2 | Dilme: bant, kenar kaybı, artık, soy ağacı | VAR | SlittingEngineV1; ManufacturingLabelLineageV1 | SQL/tarayıcı kabulü |
| P16-3 | Soğuk hadde paso, yeniden işleme | KISMI | ColdRollingEngineV1 | Çok pasolu plan ve yeniden işleme yok |
| P16-4 | ERW kg/adet/boy/paket/kalite | VAR | TubeProfileEngineV1 | — |
| P16-5 | Boyama sarf, kayıp | VAR | PaintingEngineV1; NonKgInputPanel | Renk değişimi v1 dışı |
| P16-6 | Boy kesme | VAR | CutToLengthEngineV1 | — |
| P16-7 | Girdi tüketim/iade adet | VAR | ManufacturingInventoryRealizationPortV1 | — |
| P16-8 | HRC→dilme→ERW→boya zinciri | KISMI | SQL participant testi | Ardışık zincir SQL/tarayıcı kabulü yok |
| P16-9 | İş merkezi takvimi/kapasite/sıra/termin | KISMI | WorkCenterCalendar; ProductionWorkCenterQueueV1 | Duruş kaydı, yük görünümü yok |
| P16-10 | SAT plan hazırlığı; UPL/UOP/OPM rolleri | INSAN-KAPISI | SalesDraftService.SourcePlan | Rol ataması |
| P16-11 | Sipariş iptalinde stok kalır, tahsis bırakılır | KISMI | SalesDraftService.Cancellation; ManufacturingOrderCancellationV1 | Satış iptali üretim tahsisini bırakmıyor; otomatik zincir yok |
| P16-12 | Kalite karantinası yok, 1./2. kalite | VAR | URT-D14; OutputClass | — |
| P16-13 | İşçilik/enerji/boya maliyeti ayrı | ERTELENDI | DEC-PRDCT-009 | — |
| P16-14 | Ölçüm, teorik öneri, formül sürümü saklanır | VAR | PlanParameterSnapshotV1 | OPEN-007 değerleri |
| P17-1 | Gelen fason: hizmet satışı + müşteri malı kabulü | KISMI | SalesDraftService.Subcontract | Müşteri malı giriş komutu yok |
| P17-2 | Müşteri malı işleme; çıktı/fire müşteride | VAR | ManufacturingCustomerOwnedInputGuardV1 | — |
| P17-3 | Teslim + hizmet faturası | VAR | SubcontractDeliveryPages; SalesInvoiceService.SubcontractLifecycle | SUBCONTRACT kabulü |
| P17-4 | Giden fason: hizmet alışı, kendi malımız | KISMI | PurchaseServiceOrder OwnMaterialSubcontract | Transferle gönderimin siparişe bağı yok |
| P17-5 | Dış lokasyon; kısmi dönüş/eksik/hasar | KISMI | StockOwner/StockCustodian | Kısmi dönüş/hasar/kalan takibi yok |
| P17-6 | Hizmet kabulü + fatura + maliyet | KISMI | SubcontractCompletionReadPortV2 | Uçtan uca kabul |
| P17-7 | Stok sahibi değişikliği ayrı işlem | YOK | — | Tasarım + karar |
| P17-8 | İki fason akışı zincir testi | KISMI | SUBCONTRACT ACCEPTANCE_REQUIRED | SQL/tarayıcı |
| P17-9 | Yükleme→etiket→tartım→irsaliye | VAR | LoadingInstruction; DispatchNoteDraft | — |
| P17-10 | Resmî e-İrsaliye no/kanıt | INSAN-KAPISI | DEC-INT-001, OPEN-016 | Sağlayıcı |
| P17-11 | Kesin sevk ≠ kapı çıkışı | KISMI | TransferDepartureContractsV1 (yalnız transfer) | Satış sevkinde araç çıkışı yok (P5) |
| P17-12 | Teorik/kantar/fatura kg ayrı | VAR | DispatchKilogramDocumentContractsV1 | — |
| P17-13 | Plan üstü sevk ve tartım farkı ayrı yetki | VAR | plan-excess.approve; weighing-differences.approve | — |
| P17-14 | Tek stok çıkışı | VAR | LoadingInstruction PhysicalGuard | — |
| P17-15 | İptal/boşaltma, müşteri iadesi | VAR | LOJ-D17/D22 | — |
| P17-16 | Transfer çıkışı Logistics, kabul Inventory | VAR | TransferDeparture; TransferReceipt | — |
| P17-17 | Şirket içi transfer ≠ şirketler arası satış | KISMI | InventoryTransfer tek şirket | Açık kural/test yok |
| P17-18 | Doğrudan sevkte sahte stok yok | ERTELENDI | DALGA_PLANI Dalga 5 | — |
| P17-19 | İlk kullanım provası (e-Belge, kısmi sevk, iade) | INSAN-KAPISI | activation_gates | — |
| P18-1 | Banka/kasa, tahsilat, ödeme, masraf, virman, döviz, ters kayıt | VAR | Finance servisleri | — |
| P18-2 | Banka kaydı kanıttır, emir gönderilmez | VAR | ManualBankPaymentService | — |
| P18-3 | Ekstre içe alma/eşleştirme | VAR | FinanceBankStatementImportServiceV1 | Gerçek banka formatı |
| P18-4 | Fatura borç, ödeme kapatır | VAR | FinanceAllocationService | — |
| P18-5 | Tek tahsilat, çoklu dağıtım, avans | VAR | UnallocatedAmount | — |
| P18-6 | Kredi anapara/faiz | VAR | CreditMovementV1 | — |
| P18-7 | Virman gelir/gider değil | VAR | CashTransferService | — |
| P18-8 | Çek/senet portföy/tahsil/karşılıksız/iade | VAR | CustomerInstrumentV1 | — |
| P18-9 | Çek ciro, verilen çek | KARAR-GEREKLI | CustomerInstrumentV1 NEEDS-BUSINESS | İşletme kararı |
| P18-10 | Teminat; tazmin ayrı | VAR | FNS-D129 | Haircut OPEN-010 |
| P18-11 | Resmî fatura importu tek açık kalem | VAR | FinanceOfficialInvoiceIdentityClaimPolicy | — |
| P18-12 | Doğrudan masraf gider kataloğuna bağlı | VAR | SettingsFinanceExpenseItemCatalog | — |
| P18-13 | Avans/çalışan gideri/kredi/depozito ayrı | KISMI | kredi, avans | Çalışan gideri ve depozito türü yok |
| P18-14 | Kredi grubu kapısı FNS-D124–127 | VAR | ApprovedFieldListsV12 | — |
| P18-15 | Leasing KDV eşleme | INSAN-KAPISI | Q-LEASING | — |
| P18-16 | 13 haftalık nakit planı | ERTELENDI | DEC-FIN-013, OPEN-011 | Runtime yok |
| P18-17 | Temel vade/ödeme görünümü | VAR | OpenItemReadPage | — |
| P19-1 | Hesap planı aynası, fiş, mizan, ters fiş | VAR | AccountPlanMirrorV1; TrialBalanceV1 | — |
| P19-2 | InboxAdmissionEnabled kapalı | VAR | AccountingInvoiceJournalHost | Açılış insanda |
| P19-3 | Resmî defter Mikro'da | KISMI | YOL-D3 | Arayüzde "resmî defter değildir" ibaresi yok |
| P19-4 | Siparişte varsayılan mali amaç | KISMI | KIM-D49 | Başlıkta amaç alanı yok (ROL-D26 ile uyumlu) |
| P19-5 | Fatura öncesi kabul tahmini/değerleme | KISMI | AdmissionWaiting | Tahakkuk yok |
| P19-6 | MUH dar sınıflama izni | VAR | ROL-D26 | — |
| P19-7 | Kesin fiş düzeltmesi MUH/MUHM | VAR | ALS-D134/135 | — |
| P19-8 | Kapalı dönemi yalnız GM açar | VAR | ROL-D12 | — |
| P19-9 | Mikro'ya aktarılmış kaydın düzeltme bağı | KARAR-GEREKLI | Q-MIKRO, OPEN-016 | — |
| P19-10 | Sınıflama onayı ≠ fiş kesinleştirme | VAR | ParityTests | — |
| P19-11 | Masraf merkezi/proje/ekipman boyutları | KISMI | gider kalemi | CostCenter/Project yok |
| P19-12 | Serbest mahsup kontrol hesabına kaçmaz | KISMI | NormalJournalDraftV1 | Kontrol hesabı koruması yok |
| P19-13 | Kaynak olay bir kez | VAR | SourcePostingLedger | — |
| P19-14 | Gerçek Mikro eşlemesi | INSAN-KAPISI | Q-MAPPING | — |
| P19-15 | Vergi/tevkifat kodları tarihli | VAR | SettingsTaxRateListsV1 | — |
| P19-16 | Fiş önizlemesi | VAR | ClassificationPreviewV1 | — |
| P19-17 | Muavin/büyük defter/bilanço/amortisman | ERTELENDI | YOL-D3 | — |
| P20-1 | Hareketli ortalama, üretim kg maliyeti | VAR | CompanyWideAverageCostCalculator | — |
| P20-2 | Ekran "malzeme maliyeti" yazar | KISMI | orderCostText "Emir maliyeti" | Etiket düzeltmesi |
| P20-3 | Enerji/işçilik/amortisman dağıtımı | ERTELENDI | DEC-PRDCT-009 | — |
| P20-4 | Nakliye/gümrük maliyet dağıtımı | YOK | — | Kapsam kararı |
| P20-5 | Geçici/kesin maliyet, fark payı | KISMI | InvoiceLineCogsCorrectionServiceV1 | Onaylı dağıtım anahtarı yok |
| P20-6 | Mikro zinciri paket→fiş→dış no→mutabakat | KARAR-GEREKLI | OPEN-016, Q-MIKRO | — |
| P20-7 | Aktarım durumları | YOK | — | Q-MIKRO sonrası |
| P20-8 | İşlem türü başına tek kayıt sahibi | KARAR-GEREKLI | Q-MIKRO | — |
| P20-9 | Açılış: mizan, açık fatura, etiket, kasa/banka, kredi, çek, avans | KISMI | ACILIS_VERISI_TASARIMI; P2-b; FinanceOpeningBalanceService | P2-c..f yazılmadı |
| P20-10 | Kontrol hesabı açılışı alt defteri ikinci kez üretmez | KISMI | tasarım notu | Kod koruması |
| P20-11 | İki tam prova ve fark mutabakatı | INSAN-KAPISI | reconcile_opening_totals.py | Gerçek veri |
| P20-12 | Dönem devri ikinci para olayı yaratmaz | VAR | FinancePeriodCarryForwardSession | — |

## Plan s.21–31 (ajan raporu; belgeler/e-Belge, raporlama, ekipman/kalite, dijital fabrika, Tren-2, Work, AI)
| No | Gereksinim | Durum | Eksik (özet) |
|---|---|---|---|
| P21-1 | Fatura/irsaliye, ETTN, e-Belge profili, UBL inceleme, belge kasası, iptal kanıtı | VAR | — |
| P21-2 | Satış faturası XLSX dışa aktarımı | VAR | Frontend istemcisi yok |
| P21-3 | UBL-TR XML dışa aktarımı | KARAR-GEREKLI | SAT-D278 ayrıntıları |
| P21-4 | e-Belge durum/kanıt katmanı ve sağlayıcı sözleşmesi | YOK | Dalga 2 (YOL-D14) |
| P21-5 | Dışarıda kesilen resmî belge ERP'ye bağlanır | VAR | Gerçek dış yöntemle kabul |
| P21-6 | Sevk çıkışından önce resmî belge kanıtı | KISMI | EXIT-EVIDENCE (P5) |
| P21-7 | İlk sağlayıcıyla gönderme/sorgu/kabul-ret | INSAN-KAPISI | OPEN-016 |
| P21-8 | Aynı ETTN ikinci kez yok; mutabakat kuyruğu | KISMI | Adapter ile |
| P21-9 | Gönderimle kesinleşme döngüsü | YOK | Adapter sonrası |
| P21-10 | Accounting→Mikro bağlantısı | KISMI | Q-MIKRO/Q-MAPPING |
| P21-11 | Mevzuat paketi mali müşavir onayı | INSAN-KAPISI | — |
| P21-12 | Kendi özel entegratörlük | ERTELENDI | — |
| P22-1 | WP14 raporları (OTIF, yaşlandırma, geri çağırma, grup içi, denetçi) | VAR | — |
| P22-2 | Genel liste dışa aktarımı ve kayıtlı görünüm | KISMI | Yalnız rapor merkezinde (YOL-D1) |
| P22-3 | Gerçek sorgulu ana sayfa sayaçları | KISMI | İstisna bölümü bayrakla kapalı |
| P22-4 | WP14 farkının envanterle kapanması | KISMI | Ekran envanteri (P4) |
| P22-5..7 | Yönetim görünümleri (satış/alış/stok/üretim/finans/GM) | KISMI | Ciro≠tahsilat, nakit riski, bütçe yok |
| P22-8 | Menü önerisi, Raporlar grubu | KISMI | Raporlar menü girişi çizilmiyor |
| P22-9 | Ctrl+K yetkili komutlar | VAR | — |
| P22-10 | AI yan paneli aynı kaydı açar | VAR | — |
| P22-11 | Rapor güvenliği | VAR | — |
| P22-12 | Grup içi döküm ≠ konsolidasyon | KARAR-GEREKLI | — |
| P23-1..3 | Ekipman kartı, bakım, amortisman | ERTELENDI | DEC-GOV-007 |
| P23-4 | Kalite ilk kullanım (1./2. kalite, lot izi) | VAR | — |
| P23-5..6 | Karantina/kalite rolü, Dalga 3 kalite | ERTELENDI | ROL-D20 |
| P23-7 | Geri çağırma raporu | VAR | — |
| P24-1 | Makine/PLC→gateway zinciri | ERTELENDI | DEC-PRDCT-009 |
| P24-2 | Dijital fabrika öncelik ve fayda | KARAR-GEREKLI | Pilot seçimi |
| P24-3 | Ölçüm veri sözleşmesi | YOK | P24-2 sonrası |
| P24-4 | AI makine kontrolü yapmaz | VAR | — |
| P24-5 | KOSGEB fizibilitesi | KARAR-GEREKLI | — |
| P25-1 | Tren-2 kapanışı | VAR | İş kabulü NOT_RUN |
| P25-2 | Aktivasyon insan kapısı | INSAN-KAPISI | — |
| P25-3 | Work çekirdeği | VAR | — |
| P25-4 | Çevre işleri WP11–16 | KISMI | Ekran kanıtı |
| P25-5 | AI temeli | VAR | — |
| P25-6 | AI sağlayıcı/bağlantı/kabul | INSAN-KAPISI | OPEN-020 |
| P25-7 | Belge taslağı | VAR | — |
| P25-8 | OCR/yerel model | INSAN-KAPISI | OPEN-014 |
| P25-9 | Asistan hafızası, güvenlik özeti | VAR | — |
| P25-10 | 64 onay türü | KISMI | Tür bazlı uçtan uca kabul |
| P25-11 | Yaşlanan stok, mükerrer fatura | VAR | — |
| P25-12 | PDF çeşitleri | KISMI | ERP satış faturası PDF'i yok |
| P25-13 | Her ekranda dışa aktarım | KISMI | P22-2 |
| P25-14 | Rol taslağı → gerçek atama | INSAN-KAPISI | — |
| P26-1..5,8,9 | Vekâlet, kutudan karar, yönetim ekranı, istisna ana sayfası, bayat SMM, cari devir replay, 5 izin | VAR | — |
| P26-6 | Kredi grubu; leasing KDV | KISMI | Q-LEASING |
| P26-7 | Plan üstü sevk reddi özel metni | KISMI | Özel ret metni yok |
| P27-1..5 | AI bağlamlı panel, kanıt önce, dar sorgu, genel sohbet, komut defteri | VAR | — |
| P27-6 | C2 ilk komut ailesi | KISMI | AI-D59 kodda yok (P3) |
| P27-7 | C3 yetki etki önizlemesi | KISMI | SoD/kapsam "bilinmiyor" |
| P27-8 | C5 sabah özeti | VAR | Review A P2-1 kilit (P3, AI-D60 kaydı) |
| P27-9..11 | C7 e-posta, C8 dış asistan, C9 geri bildirim | VAR | — |
| P27-12 | Release kapıları | VAR | #1212 için yeniden |
| P27-13 | AI bayrakları kapalı | INSAN-KAPISI | — |
| P28-1..2 | T2 ve Dalga 1 kanıt boşlukları | KISMI | Envanter |
| P28-3..4 | Kararla dışarıda bırakılanlar | ERTELENDI | — |
| P28-5 | PDF'ten gelen yeni ihtiyaçlar | KISMI | Ekipman erteli, e-Belge incelemede |
| P28-6 | Dalga 2–6 önceliklendirme | KARAR-GEREKLI | — |
| P29-1 | İşlerim tek kutu dört görünüm | KISMI | Üç görünüm "yakında" |
| P29-2 | Kartta dört soru, öncelik | KISMI | Öncelik doğrulanmadı |
| P29-3..6 | Owner komutu, süre sınıfı, hatırlatma, özet saatleri | VAR | — |
| P29-7 | Proaktif olay önerileri | KARAR-GEREKLI | Q-EXCEPTIONS |
| P29-8 | Tekilleştirme altyapısı | KISMI | Kaynaklara bağlı değil |
| P30-1..5 | Role göre AI yardımları | KISMI | Bazı araçlar yok (nakit/kâr, mali sınıf taslağı…) |
| P30-6 | Bakım AI | ERTELENDI | — |
| P30-7,9 | Proaktif açılış | KARAR-GEREKLI/KISMI | Q-EXCEPTIONS |
| P30-8,10 | AI kapalıyken sistem çalışır; AI fiş kesinleştirmez | VAR | — |
| P31-1..7,10,12 | AI güvenlik zinciri, kapalı liste, eğitim yok, hafıza sınırı, eval | VAR | — |
| P31-8 | Prompt enjeksiyonu eval'i | KISMI | Eval maddesi yok |
| P31-9 | Gizli veri sınıflandırması | KISMI | Not/karar metni doğrulanmadı |
| P31-11 | Belge taslağı 90 gün pasifleştirme | KISMI | Pasifleştirme işi yok |
| P31-13 | Taslak süre ölçümü | KISMI | — |
| P31-14 | Eşik/bütçe/onay olmadan canlı AI yok | INSAN-KAPISI | — |
| P31-15 | Yeni araçta otomatik kapatma | KISMI | Doğrulanmadı |

## Plan s.32–37 (ajan raporu; tek uygulama planı, canlıya geçiş, işletme kabul senaryoları U01–U32, karar dosyası)
| ID | Gereksinim | Durum | Eksik (özet) |
|---|---|---|---|
| P32-01 | Yeni backlog yok, mevcut kimliklere uzlaştır | VAR | PKG main_commit eski |
| P32-02 | MAL/MKS/VAR/EB numara çakışmalarını tekleştir | YOK | Eşleme tablosu |
| P32-03 | A1 rol/şirket/MFA/izin matrisi | INSAN-KAPISI | Q-PEOPLE, OPEN-013 |
| P32-04 | A2 ürün birimleri, gerçek örnekler | KISMI | Q-UNITS |
| P32-05 | A3 çok satırlı/karma/siparişsiz alış | VAR | Q-NOPO-APPROVER |
| P32-06 | A4 tahsis, mali amaç, adetli girdi | KISMI | Q-MAPPING |
| P32-07 | A5 satış risk/kapanış/iade | VAR | Gerçek rollerle UAT |
| P32-08 | A6 beş motor, iki fason, dış kanıt | KISMI | Uçtan uca zincir |
| P32-09 | A7 para/borç/virman/mali düzeltme | KISMI | Q-MAPPING, Q-LEASING |
| P32-10 | A8 Mikro/e-Belge geçici yol | KARAR-GEREKLI | Q-MIKRO |
| P32-11 | A9 açılış+UAT+recovery | KISMI | P2-c…f, provalar |
| P32-12 | B Tren-2 kapanışı | VAR | PKG güncellenmeli |
| P32-13..14 | C/D ertelenenler | ERTELENDI | — |
| P32-15 | Olay dağıtıcısı ve muhasebe kabul ayarları | INSAN-KAPISI | — |
| P32-16 | Kg/kantar/kur bağımlılıkları | KISMI | OPEN-004/012; TCMB |
| P33-01 | Tek gece toplu geçiş | VAR (karar) | — |
| P33-02 | Hazırlık→iki prova→UAT→delta→geçiş→destek | KISMI | Runbook'ta prova/UAT adımları ve sahipleri yok |
| P33-03 | Açılış verisi türleri, eksik/mükerrer listesi | KISMI | P2-c…f; açık sipariş/tahsis/avans tasarım dışı |
| P33-04 | Gerçek giriş, MFA, izolasyon, belge deposu | INSAN-KAPISI | OPEN-013, S7 |
| P33-05 | Dış süreç olay sahibi, Mikro mutabakatı | KARAR-GEREKLI | OPEN-016 |
| P33-06 | Geçici istisna kayıt defteri | YOK | Sahip ve biçim |
| P33-07 | Yedek, gerçek restore, object store + SQL tutarlılığı | KISMI | Tatbikat NOT_RUN; doğrulayıcı CI'da koşmuyor |
| P33-08 | Outbox/inbox replay kanıtı | KISMI | Restore sonrası replay aracı yok |
| P33-09 | İzleme ve alarmlar | YOK | DEC-TEC-009, S11 |
| P33-10 | Cutover fark/sayım/mizan-alt defter karşılaştırması | KISMI | Mizan↔alt defter aracı yok |
| P33-11 | Geri dönüşte dış etkileri uzlaştırma prosedürü | YOK | Prosedür yazılmalı |
| P33-12 | Test/UAT ortamı canlıdan ayrı | INSAN-KAPISI | — |
| P33-13 | Şirket/rol kapsamlı kapalı bayrak | KISMI | Genel bayrak mekanizması yok |
| P33-14 | Günlük fark raporu, sorumlu | YOK | — |
| P33-15 | Fark/yetki ihlalinde yazma yolu durur | YOK | Durdurma mekanizması |
| P33-16 | RPO/RTO, geçiş saati, destek, eşikler | KARAR-GEREKLI | Q-CUTOVER |
| P34-01 | Senaryo kayıt şablonu | YOK | UAT kayıt şablonu |
| P34-02 | 70 kabul senaryosu korunur | KISMI | Matris "Taslak", kanıt boş |
| U01 | Üç şirket, çift rol, izolasyon | VAR | Gerçek rol UAT |
| U02 | Cari hızlı taslak, kimlik kapısı | KISMI | Kimlik eksik kapı testi yok |
| U03 | Kg/adet ve hizmet birimleri | KISMI | Q-UNITS |
| U04 | Karma alış, kısmi kabul, tek borç | VAR | — |
| U05 | Siparişsiz/acil fatura | VAR | Q-NOPO-APPROVER |
| U06 | Alışta önce fatura sonra mal | YOK | Kanıt veya karar |
| U07 | Önce mal sonra fatura | VAR | — |
| U08 | Fiyat/kantar farkı yolları | VAR | OPEN-004 |
| U09 | Tedarikçi iadesi | VAR | — |
| U10 | 150↔153 amaç | KISMI | Q-MAPPING |
| U11 | Etiket/sayım/transfer | VAR | Genel etiket bölme doğrulanmadı |
| U12 | Kaynaklar ayrı, aşırı tahsis yok | VAR | — |
| U13 | Kısmi sevk/fatura/tahsilat | VAR | — |
| U14 | Müşteri iadesi | VAR | — |
| U15 | Resmî iptal | VAR | Gerçek kanıt sağlayıcısı |
| U16..U20 | Üretim motorları senaryoları | KISMI | FIVE-ENGINES kabulü |
| U21..U22 | Gelen/giden fason | KISMI | SUBCONTRACT kabulü |
| U23 | Araç çıkışı ve resmî irsaliye kanıtı | KISMI | Normal satış çıkışı (P5) |
| U24..U28 | Avans dağıtımı, karşılıksız çek, döviz/virman, fiş/devir, mükerrer fatura | VAR | — |
| U29 | Belirsiz dış gönderim sorgusu | KARAR-GEREKLI | OPEN-016 |
| U30 | Yetki iptali her yerde | VAR | Tarayıcı kanıtı |
| U31 | Restore/replay | KISMI | Gerçek tatbikat |
| U32 | Gerçek iş günü | INSAN-KAPISI | Q-PEOPLE |
| T2-01 | 64 iş kutusu türü | KISMI | Çalışma zamanı kabulü |
| T2-02 | AI güvenlik senaryoları | KISMI | AI kapalı |
| A-01 | Geç maliyet payları | KISMI | ALS-D80 |
| P35-20 | Kritik ihlal/çift hareket kabul edilmez; toleranslar politika | KISMI | Onaylı tolerans değerleri |
| P36-01..12 | Karar dosyası kalemleri | karışık | Q-MAPPING, Q-UNITS, ALS-D80, Q-PEOPLE, OPEN-016, OPEN-014, Q-LEASING açık |
| P37-01 | Kaynaklar depoda | VAR | — |
| P37-02 | Referans kataloğu tazelenir | KISMI | c24706af'a sabit; doğrulayıcı CI'da değil |
| P37-03 | Testler, hukuk/Mikro, canlı ortam yeniden doğrulanır | INSAN-KAPISI | — |
Canlıya geçiş: Hazırlık adımındayız. Birinci provaya geçmek için asgari: P2-c…f, onaylı kurulum/açılış dosyaları, Test/UAT ortamı, rol listesi.
Yeni Python testleri (opening_reconciliation, production_migration_package, backup_restore_verifier, delivery_reference_catalog) CI'da koşmuyor.

## Döküm s.1–90 (ajan raporu; muhasebe, e-Belge, sınıflandırma, stok/satınalma, KOSGEB)
| ID | Talep | Durum | Kanıt | Eksik |
|---|---|---|---|---|
| D3-1 | Muhasebe Mikro düzeyine gelsin | ERTELENDI | YOL-D3; AccountPlanMirror, TrialBalance | Muavin, büyük defter, bilanço yok |
| D3-2 | Masraf/demirbaş/hesap planı kalemleri | KISMI | FNS-D51, KIM-D49; gider kataloğu; eşleme | ALS-D79 NEEDS-SPEC; demirbaş erteli; Q-MAPPING |
| D3-3 | Kayıt ve devir (açılış) fişleri | KISMI | P2-b; FinanceOpeningBalanceService | P2-c yarım; borç ve çek/senet yolu yok |
| D3-4 | Siparişlerden kolay kullanım | KISMI | MIXED-MIN; KIM-D49 | Demirbaş/sabit kıymet yok |
| D3-5 | ERP'nin yönetim analizi | VAR | plan, UYGULAMA_PLANI | JSON güncellenmeli |
| D27-1 | Sağlayıcıdan bağımsız e-Belge mimarisi | YOK | YOL-D14 yön kararı | P0 sağlayıcı sözleşmesi ve yetenek modeli |
| D28-1 | Özel entegratörlük ERP'ye taşınmasın | ERTELENDI | deferred | — |
| D30-1 | Gönderim, durum, gelen, XML, mükellef sorgusu, kabul/ret, iptal | KISMI | PurchaseInvoiceFileReader; SalesOfficialInvoiceCancellationV1; CustomerEDocumentProfile | Sağlayıcı üzerinden gönderim/sorgu yok |
| D30-2 | e-Fatura/e-Arşiv/e-İrsaliye öncelik | KISMI | ApprovedEInvoiceScenarioCatalog | e-İrsaliye ve uygulama yanıtı yok |
| D31-1 | Ortak belge modeli (ETTN, VKN, posta kutusu…) | KISMI | ETTN; DocumentContentHash | Posta kutusu, sağlayıcı ref, ham durum yok |
| D31-2 | UBL-TR üretimi, XSD/Schematron | YOK | satış dışa aktarımı XLSX | Sağlayıcı seçimine bağlı |
| D32-1 | e-Belge yaşam döngüsü durum modeli | YOK | — | P0 durum modeli |
| D33-1 | Mükerrer engeli; outbox, belirsizde sorgu | KISMI | PurchaseInvoiceDuplicateCheck | Giden outbox/retry/mutabakat yok |
| D33-2 | Şirket/belge türü bazlı entegratör ayarı, secret | YOK | OPEN-016 | Ayar şeması; secret insanda |
| D34-1 | Gelen e-Fatura → PO/kabul eşleşmesi → onay | KISMI | PurchaseIncomingInvoiceWorkflow | Sağlayıcı gelen kutusu yok |
| D34-2 | e-Belge ekranları | KISMI | IncomingInvoicePages; cancellation page | Giden durum, XML görünümü, ayar ekranı yok |
| D35-1 | İmzalı XML değişmez arşiv, toplu dışa aktarım | KISMI | DocumentService; backup_restore_verifier | Giden orijinal arşivi yok |
| D35-2 | SaaS/kontör önü açık | ERTELENDI | deferred | — |
| D36-1 | Fake/Test e-Belge sağlayıcısı | YOK | — | P0 ile |
| D36-2 | P0–P3 ayrımı; A–Q raporu | KISMI | MIKRO-EDOC paketi | A–Q raporu yok |
| D38-1 | Gerçek entegratör API (P1) | INSAN-KAPISI | OPEN-016, Q-MIKRO | Sağlayıcı seçimi |
| D53-1 | Muhasebeleştirme kolay, profesyonel | KISMI | AccountingSourceDocumentAdmissionServiceV1; InboxAdmissionEnabled kapalı | Q-MAPPING, aktivasyon |
| D53-2 | AI destekli hızlı/doğru işlem | KISMI | AI araçları | AI sınıflandırma önerisi yok; AI kapalı |
| D53-3 | Ticari mal ile demirbaş/sarf aynı siparişle | KISMI | MIXED-MIN; URN-D27 | Demirbaş satışı erteli |
| D53-4 | Sonradan değiştirilebilir kullanım amacı | VAR | ALS-D132 | Demirbaş/sarf amacı yok |
| D67-1 | Üretimlik ↔ ticari değişebilsin | VAR | ALS-D132/D134 | Q-MAPPING |
| D67-2 | Gider alımı onayı stok/üretim/GM'de | KARAR-GEREKLI | ALS-D3/D53/D129 | Q-NOPO-APPROVER |
| D67-3 | Siparişsiz alım kabulü | VAR | ALS-D130/131/133 | Atama |
| D67-4 | İşlem anında cari açma | VAR | CariQuickCreate | Masraf ödemesinde yok |
| D67-5 | Makine/ekipman QR | ERTELENDI | DEC-GOV-007 | Q-EQUIPMENT |
| D67-6 | Bakım/masraf periyodik listesi | ERTELENDI | DEC-GOV-007 | — |
| D67-7 | Teknik özellik/arıza bilgisi | ERTELENDI | DEC-GOV-007 | — |
| D67-8 | AI ile arıza takibi | ERTELENDI | EQUIPMENT-LINK | — |
| D67-9 | Testli örnek kodlarla hızlı geliştirme | VAR | REFERANS_KOD_KATALOGU; .claude/skills | — |
| D86-1 | Amacı muhasebe onaylar/değiştirir | VAR | ROL-D26; FiscalClassificationPage | Grant insanda |
| D86-2 | Sipariş giren amacı görmez | VAR | PurchaseOrderCreatePage | — |
| D86-3 | Kayıttan sonra düzeltme/virman | VAR | ALS-D134/135 | Mikro mutabakatı |
| D86-4 | Hammadde/ticari mal onayı satınalma müdürü | VAR | ALS-D2/D3/D53 | Q-PEOPLE |
| D86-5 | KOSGEB/AI ekipman fizibilitesi | KARAR-GEREKLI | plan s.23 | Fizibilite kararı |
Planın kapsamadığı (Soru 2 promptu): Fake/Test e-Belge sağlayıcısı, mükellef/posta kutusu sorgusu, bağlantı testi/webhook, kontör sorgusu, belge türü bazlı sağlayıcı seçimi, secret kuralı, e-belge kullanım raporu/toplu dışa aktarım, A–Q raporu, KVKK sorumluluk ayrımı.

## Döküm s.90–181 (ajan raporu, 2 Aralık 2026)
| No | Talep | Durum | Kanıt | Eksik |
|---|---|---|---|---|
| D96-1 | Tüm konuşmaları değerlendir, analiz et | VAR | UYGULAMA_PLANI_2026-11-26.md; 41 paket JSON | Belge çıktısı |
| D96-2 | Mevcut haliyle uzatmadan kullanmaya başla | INSAN-KAPISI | CANLI_ORTAM_KURULUM_REHBERI §1.2 (provalar NOT_RUN); W5-MIGRASYON/CUTOVER=HUMAN_ACTIVATION_REQUIRED | Q-CUTOVER, rol ataması, provalar |
| D96-3 | Geliştirmeleri kullanımda kontrollü devreye al | KISMI | tekil bayraklar (TcmbEnabled, Work:OutboxDispatcher:Enabled, AI bayrakları); T2/RELEASE=DEPENDENCIES_PENDING | Şirket/rol kapsamlı genel yayın/bayrak mekanizması yok |
| D96-4 | Sistemin şimdi/sonra nasıl olacağına karar | KISMI | KARAR_SICILI; SINAN_KARARLARI_2026-11-26_UYGULAMA; 2026-12-02_KURULUM_VE_ACILIS | Döküm §40 uzlaştırma listesi kısmen işlendi |
| D110-1 | Yedi strateji kararı | KARAR-GEREKLI | #2 YOL-D3, #5 ROL-D26 kayıtlı | #1,#3,#4,#6,#7 sicilde yok |
| D99-1 | Hammadde/ticari ürün onayı Satın Alma Müdürü | VAR | ALS-D2/D53; purchasing.orders.approve; PurchasingServiceTests | Atama insanda |
| D112-1 | Modül modül ayrıntılı analiz | VAR | UYGULAMA_PLANI §09–§23 | — |
| D112-2 | Gözden kaçan akış kalmasın | KISMI | Plan §33–34 kabul senaryoları; CI yeşil | Gerçek rollerle uçtan uca işletme kabulü yok |
| D112-3 | Resmî uygulamalara uygun (e-Belge, VUK) | INSAN-KAPISI | DEC-INT-001, YOL-D14, OPEN-016; W2-BELGE/MIKRO-EDOC | Mikro biçimi, entegratör sözleşmesi |
| D112-5 | Aynı mal üretim veya doğrudan satış | VAR | DEC-PRD-001, ALS-D132; AccountingFiscalClassificationSharesV1 | Entegre kabul, Mikro eşleme |
| D112-6 | Muhasebe sınıflaması sonradan düzeltilebilsin | VAR | ROL-D26, ALS-D134/135; FiscalCorrectionPanel | Mikro dış mutabakatı |
| D112-7 | Siparişsiz alım kaydı | VAR | ALS-D130/131/133; PurchaseIncomingInvoice.Unordered | İzin ataması |
| D112-8 | Muhasebe kartı olmayan ekipman bakımı | ERTELENDI | DEC-GOV-007; EQUIPMENT-LINK | İlk paket kararı |
| D113-1 | İlk yıl resmî muhasebe Mikro'da | INSAN-KAPISI | YOL-D3; NormalJournalDraftLifecycleV1 | Mikro biçimi (OPEN-016) |
| D114-1 | Depo/sevk/üretim tek rol: Operasyon Müdürü | INSAN-KAPISI | ROL-D5; ROL_YETKI_TASLAGI; AccessGrantPanel | Rol ataması |
| D115-1 | Tek ürün kartı | VAR | DEC-PRD-001; ProductDraftTests | — |
| D115-2 | Siparişi giren hesap kodu seçmez | VAR | ROL-D26; FiscalClassificationPage | — |
| D115-3 | "Hangi makine için?" bilgisi | YOK | talep/sipariş domaininde alan yok | Ekipman ertelendi; geçici metin alanı da yok |
| D117-1 | Fatura farkını Muhasebe Müdürü onaylar | VAR | ROL-D10; approve-variance; VarianceDeciders testleri | Atama |
| D117-2 | Virman/teminat/çek-senette eşikli ikinci onay yok | VAR | ROL-D11; CashTransferServiceTests | — |
| D119-1 | Kalite karantinası yok, 1./2. kalite | VAR | URT-D14; OutputClass | — |
| D119-2 | Beş üretim motoru | VAR | DEC-PRDCT-001; Engines/* | FIVE-ENGINES işletme kabulü |
| D119-3 | Bir plan = bir emir, çok gerçekleşme | VAR | URT-D1; PlanLifecycleTests | — |
| D120-1 | Fasonda müşteri malı ayrı | VAR | URT-D16; ManufacturingCustomerOwnedInputGuardV1 | SUBCONTRACT işletme kabulü |
| D125-1 | AI onay/ödeme/yetki/dönem kapatma yapmaz | VAR | AI-D25 (AI-D59 dar istisna); AiCommandClosedListV1 | Aktivasyon |
| D126-1 | Son gün tatile denk gelirse kaydır | VAR | YOL-D32; LegalDeadlineCalculatorV1 | Takvim değerleri |
| D132-1 | Dört özgün görseldeki sistem mantığı | KISMI | Plan §03 | Görsellerle birebir eşleme gerekli |
| D152-1 | Lojistik akışı | KISMI | EXIT-EVIDENCE=SOURCE_REVIEW_REQUIRED | Normal satış fiili çıkış |
| D147-1 | Günlük fiyatı kullanıcı belirler, sürşarj yok | VAR | SAT-D446/D450, ROL-D18; PriceLists | — |
| D156-1 | 13 haftalık nakit planı | YOK | DEC-FIN-013 KILITLI; OPEN-011 runtime yok | 41 pakette yok |
| D166-1 | QR kodlu makine parkuru | ERTELENDI | DEC-GOV-007 | — |
| D171-1 | Yönetim ekranı: neden kazandık/kaybettik | KISMI | WP10 istisna ana sayfası; ReportingCatalogV1; ROL-D21 | Gerçek maliyet/kârlılık ertelendi (DEC-PRDCT-009) |
| D175-1 | İki tam migrasyon provası + tek gece geçiş | INSAN-KAPISI | DEC-GOV-005; ACILIS_VERISI_TASARIMI; P2-b | P2-c…P2-f kodu yok |
| D180-1 | Mali sınıflandırmayı muhasebe yönetsin | VAR | ROL-D26; CLASSIFY-MIN | — |
| D180-2 | Muhasebe fiş yetkileri şirket/tutar bazında | KARAR-GEREKLI | ROL-D26, ROL-D8 | Liste Sinan'dan |
Planın kapsamadığı: günlük elle fiyat (kod var), "hangi makine" alanı, 13 haftalık nakit planı (paket yok), yönetim ekranı (paket yok), dört görselin plana karşı kontrolü, tarihli başlama hedefi, yedi strateji kararının 5'i.
