# Göymen ERP Terim Sözlüğü

Bu sözlük, kodu ve belgeleri ilk kez okuyan bir mühendis için iki şeyi açıklar:

1. **İş terimleri:** Türkçe iş adı ile koddaki İngilizce adın eşleşmesi.
2. **Süreç ve karar kimlikleri:** Belgelerde, kod yorumlarında ve PR'larda geçen `SAT-D…`, `K3`, `DELTA-OK`
   gibi kısaltmaların anlamı.

Bu belge yeni kural koymaz. Bir kuralın kendisi için bağlantı verilen kaynak geçerlidir. Kaynak önceliği
[`AGENTS.md`](../AGENTS.md) "Kaynakların önceliği" bölümündedir: tarihli `docs/decisions/SINAN_KARARLARI_*.md`
dosyaları → [`KARAR_SICILI.md`](decisions/KARAR_SICILI.md) → Master Rapor v3 → feature spec ve ADR.

Kod sütunundaki adlar `src/backend` altındaki gerçek tip, dosya veya klasör adlarıdır (9 Aralık 2026 itibarıyla
`git ls-files` ile kontrol edildi). "—" o terim için kodda ayrı bir tip olmadığı anlamına gelir.

## 1. Modül adları

Belgeler bazen eski Türkçe modül adlarını ([`DOMAIN_MODUL_HARITASI.md`](domain/DOMAIN_MODUL_HARITASI.md))
kullanır. Kod modülleri `src/backend/Modules/` altındadır.

| Türkçe ad (belgelerde) | Kod modülü | Not |
|---|---|---|
| Cari | `Counterparty` | Frontend klasörü `cari/` (tek Türkçe klasör adı). |
| Katalog, Ürün | `Product` | Ürün, birim, paket, teknik tanım. |
| Satış | `Sales` | |
| Satın Alma, Alış | `Purchasing` | |
| Stok | `Inventory` | Stok tahsisi (Tahsis) de buradadır; ayrı modül değildir. |
| Tahsis | `Inventory` (`*Allocation*`) | Bkz. §2 "Tahsis". |
| Üretim | `Manufacturing` | |
| Lojistik | `Logistics` | Yükleme, sevkiyat, tartım, transfer. |
| Belge, Belge Kasası | `Documents` | |
| Hazine + Cari Finans | `Finance` | İki eski ad tek kod modülünde birleşir. |
| Muhasebe | `Accounting` | |
| Raporlama | `Reporting` | |
| AI, Yapay zekâ | `AiKnowledge` (+ `GoymenERP.Api/Ai`) | |
| Çalışma Merkezi, Görev/Onay | `Work` | |
| Ayarlar | `Settings` | Menüde Organizasyon, Kullanıcı/Yetki ve Denetim de "Ayarlar" altındadır (KLN-D1); kod modülleri ayrıdır. |
| Organizasyon, Şirket | `Organization` | |
| Kullanıcı ve Yetki, Kimlik | `Identity` | |
| Denetim kaydı | `Audit` | |
| Güvenlik olayları | `SecurityEvents` | |
| (teknik) Tekrar koruması | `Idempotency` | Bkz. §3 "Idempotency". |

## 2. İş terimleri

| Türkçe | Kod / İngilizce | Anlam |
|---|---|---|
| Cari | `Counterparty` | İşletmenin ticari ilişki kurduğu taraf (müşteri, tedarikçi, fasoncu…). Bir cari birden çok rol taşıyabilir. |
| Cari hesap | `Counterparty` hesap kayıtları; finans tarafında `CreditAccount` | Cari ile yapılan işlemlerin izlendiği hesap. |
| Tahsis (stok) | `Allocation` (`Modules/Inventory`) | Bir kaynağın (stok, gelecek arz) bir ihtiyaca (sipariş satırı) bağlanması. |
| Dağıtım / kapama (finans) | `Allocation` (`Modules/Finance`, ör. `FinanceAllocationPolicy`) | Tahsilat veya ödemenin açık kalemlere dağıtılması. Aynı İngilizce kelime, stok tahsisinden farklı bir kavramdır. |
| Rezervasyon | `Reservation` | Sipariş onayında önerilen stok ayırma (KLN-D34). |
| İrsaliye | `DispatchNote` | Malın sevkini belgeleyen evrak. e-İrsaliye: `EDispatch`. |
| Fatura | `Invoice` | e-Fatura: `EInvoice`. |
| Mal kabul | `GoodsReceipt` | Satın alınan malın depoya girişi. |
| Sevkiyat | `Shipment` | Müşteriye çıkış. |
| Yükleme talimatı | `LoadingInstruction` | Araca neyin yükleneceğini tanımlayan talimat. |
| Fiş (muhasebe fişi) | `Voucher` | Muhasebe kaydı belgesi (ör. `SourceVoucherLifecycle`). |
| Mizan | `TrialBalance` | Hesap bazında borç/alacak toplamları raporu (`AccountingTrialBalanceReader`). |
| Dönem | `Period` | Muhasebe dönemi; açma/kapama yaşam döngüsü. |
| Hesap planı | `AccountPlan` | Muhasebe hesaplarının listesi. |
| Teminat | `Collateral` | Cari riskine karşı alınan güvence (teminat mektubu vb.). |
| Çek / Senet | `CustomerInstrument` | Müşteriden alınan kıymetli evrak; risk etkisi `CustomerInstrumentRiskPolicy`. |
| Kredi limiti | `CreditLimit` | Cariye tanınan risk üst sınırı. |
| Banka / Kasa hesabı | `BankAccount`, `CashAccount`, `TreasuryAccount` | Hazine hesapları. |
| Vade | `DueDate` | Ödemenin beklendiği tarih. |
| Kur | `ExchangeRate` | Döviz kuru (TCMB kaynağı kararlarda tanımlıdır). |
| Açılış | `Opening` | Şirketin ERP'ye geçişte açılış bakiyeleri/stokları. |
| Taban fiyat | `PriceFloor` | Altında satış ek onay ister (SAT-D1). |
| Fiyat listesi | `PriceList` | |
| Satış siparişi | `SalesOrder` | |
| Satın alma talebi / siparişi | `PurchaseRequest` / `PurchaseOrder` | |
| Üretim planı / iş emri | `ProductionPlan` / `ProductionOrder` | Tek plan = tek emir (URT-D1). |
| Reçete / formül | — | Kodda ayrı `Recipe` tipi yoktur; üretim tarafında teknik tanım ve hesaplayıcılar kullanılır. Formül sonuçları backend hesaplayıcısından gelir. |
| Kesim / boyuna kesim | `CutToLength`, `Slitting` | Rulo/levhanın boya veya enine bölünmesi. |
| Rulo | `Coil` | |
| Döküm (no) | `Heat` | Çeliğin döküm partisi / sertifika bilgisi. |
| Hurda / artık | `Scrap`, `Remnant` | Kesimden kalan kullanılamaz/kullanılabilir parça. |
| Etiket | `Label` | Fiziksel stok birimini izleyen etiket (ADR-INV-001). |
| Tartım | `Weighing` | Kantarda ölçülen ağırlık kaydı (araç, boşaltma, iade tartımı). |
| Kantar | `Weighbridge` | Araç tartım istasyonu. |
| Fason | `Subcontract` | Başka firmaya yaptırılan işleme. |
| Sayım | `StockCount` | Fiziksel stok sayımı. |
| Mutabakat | `Reconciliation` | İki kaynak arasında tutar/miktar eşleştirmesi. |
| Onay | `Approval` | Hazırlayan ≠ onaylayan kuralına tabi işlem adımı. |
| İş kutusu / görev | `WorkInbox` | Kullanıcının bekleyen görev ve onayları. |
| Vekâlet | `Delegation` | Onay yetkisinin süreli devri. |
| VKN | `Vkn` (ör. `CompanyVknCheckDigit`) | Vergi kimlik numarası. |

## 3. Teknik terimler

| Terim | Anlam |
|---|---|
| `CompanyId` / tenant | Her kritik kaydın ait olduğu hukuki şirket. Şirket filtresi veritabanı sorgusunda uygulanır, yalnız UI'da değil (ADR-002). |
| Kritik komut | Para, stok, üretim veya onay yazan komut. Yetki, beklenen sürüm (expected version), idempotency anahtarı, korelasyon ve audit ister. |
| Idempotency | Aynı `Idempotency-Key` ile tekrarlanan isteğin ikinci kez etki üretmemesi; ilk cevap tekrar oynatılır (replay). ADR-011. |
| Expected version | İyimser eşzamanlılık: istemci okuduğu sürümü gönderir; kayıt değiştiyse 409 conflict döner. |
| Outbox / Inbox | Dış etkiler aynı transaction'da outbox tablosuna yazılır; tüketiciler inbox ile tekrarı eler. |
| Read port | Bir modülün başka modüle sunduğu salt-okuma arayüzü (ör. `I…ReadPortV1`). |
| Participant | Başka modülün komutuna aynı host transaction içinde katılan bileşen (ör. `GoymenERP.Api/*Runtime` klasörleri). |
| RCSI | SQL Server `READ_COMMITTED_SNAPSHOT`. Uygulama veritabanında açık olması zorunludur; kapalıysa API başlarken durur. |
| Golden | Formül veya hesaplayıcının beklenen sonucunu sabitleyen örnek set (ör. `docs/decisions/ADET_KG_FORMUL_GOLDEN_V1.md`). |
| Pin / repin | Üretilmiş envanter veya hash'in testte sabitlenmesi / yeniden üretilmesi (recovery envanteri, mimari guard, OpenAPI). |
| `V1` eki | Sürümlü sözleşme tipi (DTO, event, port). İç servislerde de kullanıldığı görülür. |
| StokERP | Eski sistem. Yalnız referans / golden kaynağıdır; kodu kopyalanmaz. |

## 4. Karar kimlikleri

### 4.1 Sicil kimlikleri (`DEC-*`)

[`KARAR_SICILI.md`](decisions/KARAR_SICILI.md) ve `.csv`'deki temel kararlar `DEC-<ALAN>-<NNN>` biçimindedir.
Alanlar: `GOV` yönetişim, `ORG` organizasyon, `CAR` cari, `PRD`/`PRDCT` ürün ve üretim, `SAL` satış, `PUR`
satın alma, `STK` stok, `FIN` finans, `DOC` belge, `AI`, `TEC` teknik, `SET` ayarlar, `LBL` etiket, `MIG`
migrasyon, `TST` test, `PERF` performans, `INT` entegrasyon, `DATA` veri. Tam alan adı her satırın `Alan`
sütunundadır.

Sicil durumları: **KILITLI** (kod uymalı), **GECICI_VARSAYIM** (kapıdan önce doğrulanacak), **ACIK** (karar
sahibi kapatır), **ERTELENDI**. Sicildeki `Oncelik` sütunundaki `K0`/`K1` bir **öncelik** değeridir; aşağıdaki
PR risk sınıfı K1/K2/K3 ile karıştırılmamalıdır.

### 4.2 Tarihli karar kimlikleri (`XXX-Dnn`)

Ürün sahibinin (Sinan) tarihli cevapları `docs/decisions/SINAN_KARARLARI_<tarih>_<konu>.md` dosyalarına yazılır
ve konu önekiyle numaralanır. Bir kimliğin metnini bulmak için:

```bash
grep -rn "SAT-D254" docs/decisions/
```

| Önek | Konu | İlk dosya (örnek) |
|---|---|---|
| `SAT-D` | Satış | `SINAN_KARARLARI_2026-10-25_SATIS.md` |
| `ALS-D` | Alış / satın alma | `SINAN_KARARLARI_2026-11-02_ALIS.md` |
| `URT-D` | Üretim | `SINAN_KARARLARI_2026-11-01_URETIM.md` |
| `FNS-D` | Finans (hazine, cari finans, kredi) | `SINAN_KARARLARI_2026-11-02_ALIS_EK9.md` ve sonraki finans dosyaları |
| `KLN-D` | "Kalan modüller" turu: menü, ayarlar, muhasebe fişi, belge ve diğer modül kararları | `SINAN_KARARLARI_2026-11-03_MENU.md` |
| `KIM-D` | Kimlik, yerel hesap, rol atama, denetim | `SINAN_KARARLARI_2026-11-12_KIMLIK_VE_DENETIM.md` |
| `AI-D` | Yapay zekâ | `SINAN_KARARLARI_2026-11-03_AI.md` |
| `YOL-D` | Yol haritası ve sonraki ek sorular (onay, yaşlandırma vb.) | `SINAN_KARARLARI_2026-11-22_YOL_HARITASI.md` |
| `ROL-D` | Standart roller ve yetki dağılımı | `SINAN_KARARLARI_2026-11-22_ROL_YETKI.md` |
| `URN-D` | Ürün, birim, politika katalogları | `SINAN_KARARLARI_2026-11-12_LOJISTIK_EK3.md` ve sonrası |
| `LOJ-D` | Lojistik | `SINAN_KARARLARI_2026-11-12_LOJISTIK_F012_F020.md` |
| `GOV-D` | Süreç / merge yönetişimi | `SINAN_KARARLARI_2026-11-07_K3_DELTA.md` |
| `CIH-D` | CI hızlandırma | `SINAN_KARARLARI_2026-11-08_CI_HIZLANDIRMA.md` |

Bir kararın sonraki dosyada daraltılması veya yerine geçmesi o dosyada yazılıdır. Daha yeni tarihli karar
geçerlidir.

### 4.3 Diğer kimlikler

| Kimlik | Anlam |
|---|---|
| `OPEN-nnn` | Açık işletme politikası; [`ACIK_KARARLAR.md`](decisions/ACIK_KARARLAR.md). Kod bu noktayı yapılandırılabilir ve kapalı (fail-closed) bırakır; kapatma insan kararıdır. |
| `ASSUMPTION-*` | Geri alınabilir teknik/UX varsayımı. Para, stok, üretim, formül, yetki, güvenlik, migration ve saklama politikası varsayımla etkinleştirilemez. |
| `DELEGE-*` | Koordinatörün mevcut bir karardan türettiği geçici cevap (GECICI_VARSAYIM); ürün sahibi geri alabilir. |
| `BS-n` | Bekleyen soru maddesi (`SINAN_KARARLARI_2026-11-11_BEKLEYEN_SORULAR.md`). |
| `AT-nnn` | Kabul testi kimliği ([`docs/acceptance/`](acceptance/)). |
| `F-nnn` | Özellik/boşluk maddesi (hazırlık planları ve `docs/features/`). |
| `STK-S…`, `SAT-S…`, `FIN-T…` | Eski plan/backlog kart kimlikleri (handoff ve delivery belgelerinde). |

## 5. Süreç terimleri

Ayrıntı: [`AGENTS.md`](../AGENTS.md) ve [`GOYMEN_ERP_HIZLI_TESLIM_v4.md`](governance/GOYMEN_ERP_HIZLI_TESLIM_v4.md).

| Terim | Anlam |
|---|---|
| K1 / K2 / K3 | PR risk sınıfı. **K3** dar kapsamdır: DB migration/constraint, para/formül/tolerans, permission/rol, modüller arası sözleşme, `.github/**`, production aktivasyonu. K3'te iki bağımsız exact-head review gerekir; diğerleri K1/K2'dir. |
| Exact-head review | Merge edilecek commit SHA'sının kendisi üzerinde yapılan review. |
| `REVIEW-READY <sha>` | Yazarın review'a dondurduğu head. |
| `DELTA-OK <sha>` | K1/K2'de önceki review'dan sonraki küçük farkın bağımsız onayı. |
| `DOCS-REVIEW-n` | Yalnız doküman PR'ında bağımsız review imzası. |
| `NEEDS-SINAN` | Ürün sahibine sorulan, karara bağlanmamış soru. İş durmaz; sıradaki dilime geçilir. |
| `SINAN-CEVAP` | Ürün sahibinin bu sorulara cevabı. |
| START-GO | Bir geliştirme dalgasına başlama onayı. |
| P0 / P1 | Engelleyici / yüksek önem bulgusu. Açık P0/P1 varken merge yapılmaz. |
| Şerit (lane) | Ajanın iş alanı: Codex = backend, Claude = frontend (ve sonradan verilen modüller), ChatGPT = spec/acceptance. |
| Dilim (slice) | Bir özelliğin uçtan uca küçük parçası. |
| Dalga | Birlikte açılan dilim grubu. |
| Tren (`claude/tren-<n>`) | Birden çok iş PR'ının toplandığı entegrasyon dalı; tam CI tren → main head'inde bir kez koşar (GOV-D8). |
| `CODEX-ORCHESTRATOR` | Merge koordinatörü rolü. |
| Faz 0 tazelik kontrolü | Backend/build-control/recovery dosyası değiştiren PR'da merge öncesi `origin/main`'in head'in atası olduğunun kontrolü. |
| İnsan kapısı | Deployment, environment, secret, grant/rol/Critical, production aktivasyonu ve `OPEN-*` kapatma; her zaman somut kullanıcı kararı ister. |
