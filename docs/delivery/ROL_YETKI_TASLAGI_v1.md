# Rol–Yetki Taslağı v1.4.8 (bütün modüller)

- **Durum:** TASLAK v1.4.8 (v1.4.8: İP-15 kayıtlı izinleri, öneri yok) (v1.4.7: AI-D81/AI-D92 açılış notları, rol hücreleri değişmez) (v1.4.6: Issue #1189 SINAN-CEVAP 7657376509 md.8 ve 7657448424 md.1 yansıtıldı) (v1.4.5: ROL-D41, ROL-D43–ROL-D47 yansıtıldı) (v1.4.4: ROL-D31–ROL-D38 ve FNS-D151 yansıtıldı; ROL-D40–ROL-D42 anıldı, rol içeriğini değiştirmez) (v1.4.3: WP3, ROL-D27 yönetim izni önerisi eklendi) (v1.4.1: ROL-D25 banka ekstresi izinleri, §2.4; v1.4: ROL-D24 izin → rol önerileri eklendi, §2.4; v1.3: yeni kayıtlı 5 izin öneri olarak eklendi, plan D12 / WP16). Sinan'ın S-01–S-20 cevaplarıyla (ROL-D1–ROL-D20,
  `docs/decisions/SINAN_KARARLARI_2026-11-22_ROL_YETKI.md`) ve Y-01–Y-05 cevaplarıyla (ROL-D21–ROL-D23, AI-D36,
  `docs/decisions/SINAN_KARARLARI_2026-11-22_EK_SORULAR.md`) güncellendi. Bu belge **karar değildir**; yeni karar kimliği
  üretmez, `KARAR_SICILI.md`'yi, `docs/decisions/**`'ı, seed'i, manifesti veya kodu değiştirmez.
- **Dayanak:** YOL-D2, YOL-D20, ROL-D1–ROL-D25 ve AI-D36. Dalga 1, dilim W1-D.
- **İnsan kapısı:** Hiçbir rol, izin veya grant bu belgeyle etkinleşmez. Rol tanımı, rol seed'i, grant, Critical sınıfı
  ve gerçek kişi ataması AGENTS.md "Değişmeyen insan kapıları" gereği Sinan'ın somut kararını ister. Taslak atama öncesi
  kişi listesiyle Sinan'a yeniden sunulur (ROL kararları "Sınırlar").
- **Makine-okunur eş:** [`ROL_YETKI_TASLAGI_v1.csv`](ROL_YETKI_TASLAGI_v1.csv) — her izin için bir satır; §2.3 matrisi o
  dosyadan üretilmiştir. Çelişki olursa CSV'deki hücre esas alınır ve belge yeniden üretilir.

## v1.4.8 değişiklik özeti (20 Aralık 2026)

- İP-15'in kayıtlı yedi izni (`settings.cost-centers.manage`, `settings.fixed-asset-classes.manage`,
  `organization.fixed-assets.manage`, `organization.employees.manage`, `finance.expense-claims.submit-own`,
  `finance.expense-claims.manage`, `finance.expense-claims.approve`) CSV'ye, §2.2'ye ve §2.3'e eklendi; hiçbir role öneri yazılmadı (durum `YOK`). Rol ataması
  ve grant insan kapısıdır.
- `finance.manual-receipt.approve` (E-35) satırı #1472 ile gelir; kanonik metin oradadır.
- **Sayılar** (CSV'den sayıldı; kod `All` kümesi 335, CSV 334 + #1472): IK 16 · KARARLI 111 · KISMEN 13 · YOK 10 · ÖNERİ 184.

## v1.4.7 değişiklik özeti (15 Aralık 2026)

Dayanak: AI-D81 (`SINAN_KARARLARI_2026-12-14_AI_DIJITAL_EKIP.md`) ve AI-D92 (`…_2026-12-15_AI_DIJITAL_EKIP_EK1.md`).
AI-D92, ROL-D16'daki "yapay zekâ canlıda kapalı başlar" kuralını günceller; AI, AI-D81'in dört koruma şartıyla (ör.
ajan başına bayrak: güvenlik testini geçmeyen ajan 1 Ocak'ta açılmaz) 1 Ocak 2027'de açık başlar.

- Yalnız not ve gerekçe metinleri değişti: `ai.decisions.read` ve `settings.ai-gateway.manage` satırları (§2.3 ve CSV),
  v1.3 özet tablosundaki `ai.decisions.read` satırı ve §4'teki `ai.panel.use` maddesi (#1431 ile).
- Rol hücreleri, durum, Critical sınıfı, seed ve grant değişmez. Canlıda AI bayrağını açmak ve grant vermek insan
  kapısıdır (AI-D6, AI-D81, AI-D87). Sayılar v1.4.6 ile aynıdır.

## v1.4.6 değişiklik özeti (12 Aralık 2026)

Dayanak: Issue #1189 SINAN-CEVAP 7657376509 md.8 ve 7657448424 md.1 (karar dosyası EK5 olarak ayrıca hazırlanır).
Hücreler yine **rol taslağı**dır; hiçbir rol, seed veya grant değişmez. Grant insan kapısıdır ve Sinan'ın ilk atama
paketine ayrıca açık onayını ister (ROL-D30).

- **ROL-D51 — 7657376509 md.8** (FX-F1/FX-F3 cari mahsup ve ters kaydı): `finance.party-offsets.propose` FIN = `+`;
  `finance.party-offsets.approve` FINM = `K`, GM = `K` (GM onaylarda üst yedektir, ROL-D35). Hazırlayan ile onaylayan
  aynı kişi olamaz; bunu servis zorlar (kod değişmedi).
- **ROL-D52 — 7657448424 md.1** (mevcut müşteri çeki düzeni): `finance.customer-instrument.endorse` ile
  `finance.given-instrument.issue`, `.pay`, `.status.change` FIN ve FINM = `+`; `finance.given-instrument.read` ve
  `.amount.read` FIN, FINM, GM ve MUHM = `+`.
- Sekiz satırın durumu `YOK` → `KARARLI`; §2.2'deki tren-8 envanter satırı kaldırıldı (liste 28 → 20). Critical
  sınıfı değişmedi (bu sekiz izin Critical değildir).
- **Sayılar** (CSV'den sayıldı): IK 16 · KARARLI 111 · KISMEN 13 · YOK 3 · ÖNERİ 184; GM 205 / 48 `K`, FIN 68,
  FINM 58 / 10 `K`, MUHM 100.

## v1.4.5 değişiklik özeti (6 Aralık 2026)

Dayanak: `docs/decisions/SINAN_KARARLARI_2026-12-06_ACILIS_HAZIRLIK.md` (ROL-D43–ROL-D47) ve
`docs/decisions/SINAN_KARARLARI_2026-12-06_ROL_ATAMA_EK1.md` (ROL-D41). Hücreler yine **öneri**dir; hiçbir rol, seed veya
grant değişmez, atama insan kapısıdır (ROL-D30).

- **ROL-D44** (Critical adaylar, Issue #1189 SINAN-CEVAP 7464636117): GM, FIN, FINM ve MUHM sütunlarındaki 14 `IK`
  hücresi rol paketine girer. Critical satırlarda `+`/`K` kullanılmaz (Critical = insan kapısı); bu yüzden hücreler
  `IK` ve durumları `IK` kalır, 11 satırın gerekçesine "ROL-D44 … rol paketine girer" yazıldı. Kişiye atama ve
  Critical grant ayrı insan kapısıdır.
- **ROL-D45:** `counterparty.opening-batches.approve` ve `inventory.opening-stock.approve` satırlarında FINM = `K`
  (GM'nin yanında yedek onaycı; hazırlayan onaylayamaz). Durum `KARARLI` kalır.
- **ROL-D47:** `finance.bank-account.read` satırında FINM = `+` (GM almaz, SAT-D197). Durum `KARARLI` kalır.
- **ROL-D41** (tutarlılık): `inventory.opening-cost.submit/approve` ve `finance.opening-balances.propose/approve`
  satırlarında hücreler değişmedi; persona kümeleri ROL-D41'de yazılı olduğu için durum `ÖNERİ` → `KARARLI`. §3.1 akış 23
  ve 44 notu `KARARLI (ROL-D41)` oldu.
- **ROL-D43:** ilk kurulum dosyasında SYS sütunu iki rolün tabanıdır: **Sistem Yöneticisi** = SYS sütunu −
  `identity.access.approve` (39 izin); **Sistem Yöneticisi Yedeği** = SYS sütunu − `identity.roles.manage` (39 izin;
  `identity.access.approve` yedekte). CSV'ye yeni sütun açılmadı. `identity.access.approve` ve `identity.roles.manage`
  satırlarının gerekçesi buna göre yazıldı; §1 SYS satırına not eklendi.
- **ROL-D46:** ürün kartı açma, düzenleme, aktifleştirme, pasifleştirme ve SMM sınıfı (ProductMasterAssignment işlemleri)
  Sistem Yöneticisi ve yedeğindedir. Bunlar `ErpPermissions` izni değildir, CSV satırı yoktur. Açık uygulama noktası:
  kod bu işlemleri `SYSTEM_ADMINISTRATOR` rol koduna bağlar; ayrı yedek rolü için ana geliştirme oturumunun ele alması
  gerekir.
- **Düzeltmeler:** §2.3 başlığı v1.4.5; modül başlık sayıları CSV'ye göre (Satınalma 22, Muhasebe 18, Work 6; toplam
  319); `accounting.fiscal-classifications.manage` gerekçesi CSV ile aynı yapıldı.
- **Sayılar** (CSV'den sayıldı): IK 16 · KARARLI 103 · KISMEN 13 · YOK 3 · ÖNERİ 184; FINM 51 (+6 `IK` adayı) / 9 `K`.

## v1.4.4 değişiklik özeti (6 Aralık 2026)

Dayanak: `docs/decisions/SINAN_KARARLARI_2026-12-06_ROL_ATAMA.md` (ROL-D33–ROL-D39) ve
`docs/decisions/SINAN_KARARLARI_2026-12-06_ROL_ATAMA_EK1.md` (ROL-D40–ROL-D42). Hücreler yine **öneri**dir; hiçbir rol,
seed veya grant değişmez, atama insan kapısıdır (ROL-D30).

- **ROL-D36:** `purchasing.goods-receipts.approve-variance` ve `purchasing.goods-receipts.approve-overdelivery`
  satırlarında Operasyon Müdürü (OPM) sütununa `K` eklendi (GM ve Satınalma Müdürü önerisi sürer); kabulü kaydeden
  onaylayamaz. İki satırın durumu `ÖNERİ` → `KARARLI` (persona kümesi ROL-D36'da yazılı). §3.1 akış 15'te OPM
  önerilen onaylayanlara eklendi.
- **§3.2:** SoD-01'e ROL-D33/ROL-D34 notu (GM + SYS birleşimi kabul edildi; erişim onayı SYS yedeğinde); SoD-15'e
  ROL-D38 notu (Satınalma + Depo ve Satış/Satınalma Müdürü + Finans Müdürü birleşimi bilerek kabul edildi).
- **§1:** GM ve SYS satırlarına ROL-D33/ROL-D35 (GM) ve ROL-D33/ROL-D34 (SYS) kısa referansı.
- **Sayılar:** §0 özet sayıları ve §2.1 rol özeti CSV'den yeniden sayıldı (319 izin; GM 202/47, OPM 72/18, MUH 66,
  MUHM 98).
  §2.2 başlığı ve listesi CSV'ye göre düzeltildi (20 izin; `ai.email.send` ve
  `purchasing.unordered-service-control.decide` listeye eklendi).
- **ROL-D32** (`docs/decisions/SINAN_KARARLARI_2026-12-05_ACILIS_DOSYALARI.md`): `counterparty.opening-batches.approve`
  ve `inventory.opening-stock.approve` satırlarında GM = `K` (hazırlayan onaylayamaz, YOL-D51); durum `YOK` → `KARARLI`.
- **ROL-D31** (aynı dosya): `counterparty.accounts.integration-code.update` satırında MUH ve MUHM = `+`; durum
  `YOK` → `KARARLI`.
- ROL-D40–ROL-D42 rol içeriğini değiştirmez: ROL-D41'deki açılış dosyası hazırlayıcı/onaycıları mevcut önerilerle
  karşılanır; ROL-D40 acil erişim akışı, ROL-D42 giriş politikasıdır.
- **FNS-D151** (`docs/decisions/SINAN_KARARLARI_2026-12-06_ACILIS_HAZIRLIK.md`): hesap eşleme tablosunu Muhasebe
  (MUH) hazırlar, Muhasebe Müdürü (MUHM) etkinleştirir. Hücreler değişmedi; `accounting.posting-mappings.activate`
  durumu `ÖNERİ` → `KARARLI` (MUHM, GM yedek ROL-D3), `accounting.posting-mappings.prepare` durumu `ÖNERİ` → `KISMEN`
  (MUH kararlı, MUHM öneri uzantısı). §3.1 akış 52 notu `KARARLI (FNS-D151)` oldu. Durum dağılımı yeniden sayıldı.
  Grant yoktur (ROL-D30).

## 29 Kasım 2026 hizmet kabul kontrolü eki

Kayıtlı izin sayısı 319, Critical sayısı 17'dir. ALS-D133 kapsamında `purchasing.unordered-service-control.decide` yalnız şirket kapsamındaki bağımsız ihtiyaç/teslim kontrolüdür. İlgili bölümün gerçek yetkilisi insan tarafından atanır; hiçbir rol veya kişiye otomatik öneri/grant verilmez. Kabulü kaydeden kendi kontrolünü yapamaz; kontrol kısmi faturalar için tekrar istenmez.

## 29 Kasım 2026 C7 eki

Kayıtlı izin sayısı 315, Critical sayısı 17 oldu. AI-D55/D56 kapsamında `ai.email.send` yalnız kayda bağlı somut gönderimin insan onayı için tanımlandı; hiçbir role öneri hücresi veya etkin grant verilmedi. Kaynak saklama politikası ve gerçek hesap doğrulanmadan gönderim açılmaz.

## v1.4.3 WP3 eki — 26 Kasım 2026

Kayıtlı izin sayısı 314 oldu: önceki 311 adına `work.delegations.manage`, ROL-D26/ALS-D132 kapsamında `accounting.fiscal-classifications.manage` ve ALS-D130 siparişsiz ticari kontrol için `purchasing.unordered-commercial-review.decide` eklendi. Critical sayısı 17 kalır. Vekâlet yönetimi GM ve Sistem Yöneticisi, dar mali sınıflandırma MUH/MUHM için yalnız öneridir; ticari onay, yeni grant veya canlı aktivasyon değildir.

## v1.4.2 başlangıç kaynak eşliği — 26 Kasım 2026

Tren-2 `c24706af4de4300d4a171eca11459098d87cd14f` kaynak `All` kümesi **311**, Critical kümesi **17** izin.
v1.4.1'in beş eksik-kayıt notu eskimiştir: adlar kodda vardır, CSV'de eksiktir. ROL-D24'te zaten
verilmiş rol önerileri CSV ve aşağıdaki güncel tablolara eklendi. Hiçbir role/seed/kullanıcıya grant yok.
Eski sürüm değişiklik özetlerindeki sayılar tarihseldir. ROL-D26 yeni mali sınıflama davranışıdır;
henüz olmayan izin adı uydurularak matrise eklenmedi. Kaynak/kullanım haritası:
`YETKI_KAYNAK_ESLESMESI_v1.json`; 311 satırın tamamı leksik olarak tarandı, erişim güvenliği kabulü değildir.

## v1.4.1 değişiklik özeti (ROL-D25)

ROL-D25 (E-94) §5.3 Z-01'i cevapladı: `finance.bank-statements.import` → FIN; `finance.bank-statements.read` → FIN, FINM,
GM. İki satır `YOK`'tan `KARARLI`ya geçti; öneri, atama insan kapısı. Kayıtlı 15 adın hepsi artık öneri taşır.

Ayrıca v1.4.1'de CSV eşi eşitlendi: 15 satır `ROL_YETKI_TASLAGI_v1.csv`'ye eklendi (306 satır = tren-2 `All`), §2.3 modül
tablolarına aynı satırlar işlendi (yeni **Raporlama** bölümü dahil) ve §2.1 rol özetleri ile "Özet sayılar" CSV'den yeniden
sayıldı. §2.3'ün her satırı CSV satırından aynı biçimle üretilmiştir (306/306 eşleşme denetlendi).

## v1.4 değişiklik özeti (ROL-D24)

ROL-D24 (`docs/decisions/SINAN_KARARLARI_2026-11-22_EK_SORULAR.md`, E-83..E-86) yeni izinlerin rol önerisini verdi.
Hücreler **öneri; atama insan kapısı**: hiçbir rol, seed veya grant bu sürümle değişmez. Ayrıntılı hücreler §2.4'tedir.

- Tren-2'deki `ErpPermissions.cs` (`origin/claude/tren-2`) ile ad ad doğrulandı: `All` kümesi **306** izin, **17 Critical**
  (v1.3'te 291). Yeni 15 kayıtlı adın 12'si ROL-D24'ten, 1'i ROL-D12'den (`accounting.periods.reopen`) öneri alır; 2'si
  (`finance.bank-statements.import`, `finance.bank-statements.read`) v1.4'te `YOK` idi, v1.4.1'de ROL-D25 ile öneri aldı.
- ROL-D24'teki 5 ad tren-2'de **kayıtlı değildir**: `work.approvals.escalate`, `finance.treasury-balance.read`,
  `counterparty.party-ibans.read`, `counterparty.party-ibans.manage`, `counterparty.parties.group-company-link.update`.
  v1.2'deki AI-D36 örneği gibi matrise satır olarak girmez; öneri §2.4.2'de yazılıdır, ad kaydedildiğinde matrise taşınır.
- v1.4'te §2.1/§2.3 ve CSV v1.3 tabanında kalmıştı; v1.4.1'de CSV'ye işlendi ve tablolar CSV'den yeniden sayıldı (yukarı).

## v1.3 değişiklik özeti (plan D12, WP16)

Tren-2'de kayıtlı izin sayısı 286'dan 291'e çıktı. Beş yeni izin matrise **öneri** olarak eklendi; hiçbiri bir role
atanmaz, seed değişmez. ROL-D21–ROL-D23 v1.2'de yansıtılmıştı; v1.3'te değişmedi.

| İzin | Öneri | Dayanak |
|---|---|---|
| `ai.decisions.read` | Bütün kullanıcı rolleri (16) | AI-D36 (KARARLI); ROL-D16 ile tutarlı, AI-D34 maskeleme, AI-D81 koşullarıyla AI 1 Ocak 2027'de açık başlar (AI-D92); canlıda açma insan kapısı (AI-D6). |
| `work.notes.write` | Sistem Yöneticisi dışında bütün roller | AI-D23, YOL-D19, YOL-D26; ROL-D6 (SYS iş kaydı taşımaz). ÖNERİ. |
| `work.tasks.assign` | GM + modül müdürleri (SATM, ALMM, OPM, FINM, MUHM) | AI-D23. Persona kümesi kararda yok; ÖNERİ. |
| `work.tasks.complete` | Sistem Yöneticisi dışında bütün roller | AI-D23 (yalnız kendisine atanan görev); ROL-D6. ÖNERİ. |
| `settings.work-approval-duration.manage` | GM + Sistem Yöneticisi | YOL-D18 (değer Ayarlar parametresi); ROL-D19 eşik dağılımına benzetme. ÖNERİ. |

## v1.2 değişiklik özeti

| Karar | Taslağa etkisi |
|---|---|
| ROL-D21 | `sales.orders.margin.read` = GM + Satış Müdürü (SAT-D250/SAT-D276 (2) "GM + Admin" yerine); Sistem Yöneticisi görmez. |
| ROL-D22 | `settings.policies.publish-critical` = Sistem Yöneticisi. |
| ROL-D23 | Sistem Yöneticisi acil erişimi: süreli, gerekçeli, başka yetkilinin onayladığı, denetim kayıtlı, süre bitince kalkan erişim ataması; kalıcı iş izni değil. |
| Y-02 (ROL-D19 sonucu) | `settings.sales-discount-limits.manage` = GM + Sistem Yöneticisi. |
| Y-05 (ROL-D14 sonucu) | Kantar isteğe bağlı rol olarak kalır. |
| AI-D36 | `ai.decisions.read` bütün kullanıcı rollerine önerilir. İzin bugün `ErpPermissions`'ta **kayıtlı değildir**; matrise satır olarak girmez, kaydedildiğinde `ai.panel.use` ile aynı sütunlara eklenir (§4). |

## v1.1 değişiklik özeti

| Karar | Taslağa etkisi |
|---|---|
| ROL-D1 | Muhasebe Müdürü (MUHM) standart rol. |
| ROL-D2 | Satış Destek, Satış Temsilcisi (SAT) rolüne katıldı. |
| ROL-D3 | Uygun onaycı kalmazsa onay **ilgili modül müdürü ve Genel Müdür**'e düşer; yoksa sahipsiz onay (YOL-D17). Küçük kadro istisnası yok. |
| ROL-D4 | GM vekili, ilgili izne sahip modül müdürü; Sistem Yöneticisi vekil olamaz. |
| ROL-D5 | **Yeni rol: Operasyon Müdürü (OPM)** — sevk, depo ve üretim müdürlüğü tek rolde. Sayım, hurda, transfer, irsaliye, plan üstü sevk, tartım farkı ve üretim planı onayları OPM'ye geçti; GM yedek. SAT-D191 ara dönem kayıt hücreleri (açılış stoğu, üretim fiilîsi, yükleme talimatı, yükleme) GM'den OPM'ye geçti. |
| ROL-D6 | Sistem Yöneticisi (SYS) iş onaylarını ve iş kayıtlarını **taşımaz**; 27 izne indi (v1.2'de ROL-D22 ile 28; v1.3'te `ai.decisions.read` ve onay süresi ayarıyla 30) (temel okumalar, kurulum ana verisi, sistem ayarları, kullanıcı yönetimi, AI paneli). Bu, SAT-D187'nin Admin satırlarının yerine geçer. |
| ROL-D7 | Satış Müdürü kredi limitini ve cari ekstreyi (tutarlar dahil) okur. |
| ROL-D8 | Muhasebe dönem ve yevmiyeyi salt okur. |
| ROL-D9 | Üretim emri kapatma OPM; tahsilat kaydı Finans. |
| ROL-D10 | Gelen fatura farkını Muhasebe Müdürü onaylar; Satınalma Müdürü onaylamaz. |
| ROL-D11 | Tek adımlı finans kayıtları (virman, cari bakiye virmanı, teminat, çek/senet) tek adımda kalır; risk kabul edildi. |
| ROL-D12 | Dönem yeniden açma ayrı izin, yalnız GM (izin adı henüz kayıtlı değil; Accounting sahibinin teknik işi). |
| ROL-D13 | **Salt Okunur Denetçi rolü kaldırıldı**: denetçiye sistem erişimi yok; rapor paketi dışa aktarılır (YOL-D13). |
| ROL-D14 | Tartımı sevk/üretimi hazırlayan girer (Kantar rolü isteğe bağlı); tartım farkı onayı OPM; irsaliye onayı OPM **veya** Satış Müdürü. Maker ≠ checker sürer. |
| ROL-D15 | Grup içi döküm/konsolide görünüm: GM + SYS + MUHM (izin adı yok; insan kapısı). |
| ROL-D16 | `ai.panel.use` bütün kullanıcı rollerine önerilir (AI-D8 başlangıcının yerine). |
| ROL-D17 | Şimdilik Sistem Yöneticisi hem rol kurgular hem erişim onaylar (geçici istisna; risk kabul edildi). |
| ROL-D18 | Satış Müdürü fiyat listesini hem hazırlar hem yayımlar (risk kabul edildi). |
| ROL-D19 | Satış onay eşikleri ve sözleşme iskonto limiti GM + SYS; teslim toleransı Satış Müdürü (SAT-D189). |
| ROL-D20 | Kalite rolü pasif; kalite modülüyle (Dalga 3) açılır. |

## 0. Kaynaklar ve sayılar

| Kaynak | Ne alındı |
|---|---|
| `src/backend/BuildingBlocks/GoymenERP.BuildingBlocks/Security/ErpPermissions.cs` | Bütün izin sabitleri: **335** (`All` kümesi 335; **17 Critical**; 320 yalnız şirket geneli — CSV sütunu; v1.4.8'de İP-15 satırlarıyla CSV'den yeniden sayıldı; `finance.manual-receipt.approve` satırı #1472'den gelir) |
| `src/backend/GoymenERP.Api/Seed/identity-seed.json` | Mevcut 5 sistem rolü (§6) |
| `docs/security/PERSONA_GRANT_MATRISI_KARTI_v0.md` | Kararlı persona eşlemeleri (SAT-D141…D205, SAT-D187…D197, ALS-D53…D73, K4) |
| `docs/delivery/SATIS_ROL_YETKI_ONERISI_v1.md` | Satış önerisi (SAT-D230 ile onaylı satırlar) |
| `docs/decisions/SINAN_KARARLARI_2026-11-22_ROL_YETKI.md` | ROL-D1–ROL-D20 (bu sürümün dayanağı) |
| `docs/security/GOREV_AYRILIGI_ONAY.md`, Settings F-024 (KIM-D39) | Görev ayrılığı ilkeleri |
| `docs/delivery/arastirma/work_ai/2026-11-22_ic_envanter_work_ai.md` §4 | 64 onay/karar akışı ve izinleri |
| Karar dosyaları | P6, SAT-D216/D222, KLN-D17, YOL-D6, YOL-D13, YOL-D17, YOL-D18, AI-D1, AI-D6, AI-D81, AI-D92 |

**Okuma anahtarı:** `+` = önerilir · `K` = koşullu (kayıt düzeyinde hazırlayan/talep eden kendi kaydını onaylayamaz ya
da gerekçedeki ek koşul) · `IK` = Critical; taslak vermez, bu rol yalnız insan kapısında aday · `·` = önerilmez.

**Durum:** **KARARLI** = persona kümesi bir Sinan kararında (SAT/ALS/ROL-D…) veya kartta açıkça yazılı. **KISMEN** =
kararlı çekirdek + öneri uzantısı. **ÖNERİ** = kararlarda persona kümesi yok. **IK** = Critical, insan kapısı. **YOK** =
hiçbir role önerilmez.

**Özet sayılar (CSV'den sayıldı; İP-15 satırları dahil, `finance.manual-receipt.approve` #1472'den gelir):** 334 satırdan **307**'si en az bir role önerildi (`+` veya `K`); **27**'si hiçbir role önerilmedi (16'sı yalnız `IK` adayı taşır). Durum dağılımı: IK 16 · KARARLI 111 · KISMEN 13 · YOK 10 · ÖNERİ 184. Atama yapılmadı.

## 1. Standart roller

Rol bir **yetki paketidir, kişi değildir**: bir kişiye birden çok rol verilebilir (SAT-D187); kayıt düzeyindeki
"hazırlayan kendi kaydını onaylayamaz" kuralı gevşemez ve küçük kadro istisnası yoktur (ROL-D3). Bütün roller **şirket
bazında** atanır (§4).

| Kod | Rol | Kararlardaki karşılığı | İş tanımı | Durum |
|---|---|---|---|---|
| GM | Genel Müdür | SAT-D187/D188/D190, ROL-D3/D4, ROL-D33/D35 | Bütün modüllerde müdür onaylarının **yedek ve yükseltme** onaycısıdır (ROL-D3); kendi alanı olmayan organizasyon ve sistem dışı politika onaylarını verir. Finansta yalnız onaylar (SAT-D197). Kullanıcı/rol/sistem ayarı yönetmez (SAT-D190). Vekili ilgili izne sahip modül müdürüdür (ROL-D4). GDC ilk paketinde GM kişisi SYS rolünü de taşır; SAT-D190 bu kişiye uygulanmaz (ROL-D33). GM bütün müdür rollerinin yalnız onaylarda üst yedeğidir; müdür rolü ayrıca verilmez (ROL-D35). | KARARLI |
| SAT | Satış Temsilcisi | Satış Uzmanı (SAT-D141) + Satış Destek (ROL-D2) | Teklif, talep ve sipariş taslağı hazırlar, fiyat ve başlık yazar, kaynak planı girer, alış talebi/siparişi açabilir. Sipariş onaylamaz; kendi talebi dışındaki risk istisnasını ve kendi sevki dışındaki fazla teslimi onaylayabilir (SAT-D153/D216). Fatura kesmez (SAT-D202). | KARARLI |
| SATM | Satış Müdürü | SAT-D187/D188, ROL-D7/D14/D18/D21 | Satış siparişini, fiyat/iskonto istisnalarını, iptal ve zorla kapatmayı onaylar; fiyat listesini hazırlar ve yayımlar (ROL-D18); irsaliyeyi onaylayabilir (ROL-D14); kredi limiti ve cari ekstreyi okur (ROL-D7); satış marjını görür (ROL-D21); teklif politikası ve teslim toleransını yönetir. Onay eşiklerini belirlemez (ROL-D19). | KARARLI |
| ALM | Satınalma | Satın Alma Uzmanı (ALS-D53) | Alış talebi ve siparişini hazırlar, revize eder, kendi talebini geri çeker, tedarikçi iadesini hazırlar. Onaylamaz. | KARARLI |
| ALMM | Satınalma Müdürü | Satın Alma Müdürü (ALS-D53), ROL-D10 | Alış talebi ve siparişini onaylar, kalanı iptal eder, mal kabul farkı ve fazla teslimi onaylar. Gelen fatura farkını onaylamaz (ROL-D10). | KARARLI |
| OPM | **Operasyon Müdürü** *(yeni)* | ROL-D5, ROL-D9, ROL-D14 | Sevk, depo ve üretimin tek müdürüdür: sayım, hurda, transfer, irsaliye, plan üstü sevk, tartım farkı, üretim planı ve tolerans dışı kapanış onayları; üretim emri kapatma (ROL-D9); açılış stoğu, üretim fiilîsi, yükleme talimatı ve yüklemenin müdür hücreleri. | KARARLI |
| DEPO | Depo / Sevk | Sevkiyatçı (kart §4), ROL-D14 | Yükleme talimatı, yükleme, sevk, irsaliye taslağı, mal kabul, sayım, transfer ve hurda kaydı; sevk sürecinde tartımı girer (ROL-D14). Fiyat ve finans bakiyesi görmez. Kendi kaydını onaylamaz. | KISMEN |
| KNT | Kantar *(isteğe bağlı)* | ROL-D14 | Ayrı kantar personeli varsa tartım ve tartım farkını kaydeder; yoksa bu işi sevk/üretimi hazırlayan yapar. Düzeltme ve onay yapmaz. | ÖNERİ |
| UPL | Üretim Planlama | URT-D2 planlayıcı | Üretim planı ve emrini hazırlar, takvim/kapasite ve üretim profillerini hazırlar. Planı onaylamaz, emri kapatmaz (ROL-D9). | ÖNERİ |
| UOP | Üretim Operatörü | ROL-D14 | Üretim fiilîsini, etiket dönüşümünü, hurdayı ve üretim tartımını sahada kaydeder; 1./2. kalite ayrımını etiketler (URT-D14). | ÖNERİ |
| KAL | Kalite *(pasif)* | ROL-D20 | Kalite modülü (Dalga 3) gelene kadar pasif; o zamana kadar atanmaz. Hücreleri yalnız hazırlık içindir. | ÖNERİ |
| FIN | Finans | Finans Uzmanı (SAT-D196), ROL-D9/D11 | Tahsilat (ROL-D9), ödeme, masraf, virman, çek/senet, teminat ve kredi işlemlerini oluşturur; tek adımlı kayıtlar onaysızdır (ROL-D11). Onaylamaz. | KARARLI |
| FINM | Finans Müdürü | SAT-D196 | Finans işlemlerini onaylar; banka CSV eşlemesi, teminat türleri, finans açılış dönemi, finans politika taslağı. Oluşturmaz. | KARARLI |
| MUH | Muhasebe | SAT-D142, ROL-D8 | Satışta her şeyi görür; faturayı hazırlar, keser, eşleştirir, kesinleştirir; vergi ayarı önerir; cari e-belge; fiş taslağı ve ters kayıt önerir; dönem ve yevmiyeyi salt okur (ROL-D8). | KARARLI |
| MUHM | Muhasebe Müdürü | SAT-D187/D188/D192, ROL-D1/D10 | Dönem, fiş, hesap eşleme/katalog etkinleştirme; gelen fatura farkı onayı (ROL-D10); vergi ana verisi, kalem tipi, kur düzeltmesi; cari kart yönetimi (SAT-D192). | KARARLI |
| SYS | Sistem Yöneticisi | ROL-D6, ROL-D17, ROL-D22, ROL-D23, ROL-D33/D34 | Yalnız sistem yönetimi ve acil durum: kullanıcı yönetimi, kurulum ana verisi (organizasyon), sistem ayarları (giriş sınırı, görev ayrılığı, saklama, birim/para profili, numara serileri, referans listeleri), satış eşik/limit ayarı (ROL-D19), kritik politika yayımı (ROL-D22). Acil durum yetkisi kalıcı izin değil, süreli/gerekçeli/başka yetkilinin onayladığı ve süresi bitince kalkan atamadır (ROL-D23). Şimdilik rol kurgulama + erişim onayı adayıdır (ROL-D17, Critical, insan kapısı). GDC ilk paketinde SYS sahibi GM kişisidir; erişim onayı (`identity.access.approve`) bu kişiye değil SYS yedeğine önerilir (ROL-D33/D34). İlk kurulumda SYS sütunu iki rolün tabanıdır (ROL-D43): **Sistem Yöneticisi** = sütun − `identity.access.approve` (39 izin), **Sistem Yöneticisi Yedeği** = sütun − `identity.roles.manage` (39 izin); ayrı CSV sütunu yok. Ürün kartı işlemleri (açma, düzenleme, aktifleştirme, pasifleştirme, SMM sınıfı) bu iki kişidedir (ROL-D46; izin değil, rol kodu bağlı). İş onayı/kaydı yok. | KARARLI |

**Kaldırılan:** Salt Okunur Denetçi (v1'de DEN) — ROL-D13 gereği sisteme erişim verilmez; denetçi paketi dışa aktarılır.

## 2. Rol × izin matrisi

### 2.1 Rol başına özet

| Rol | Önerilen izin | Bunların koşullu (`K`) olanı |
|---|---|---|
| GM | 205 (+3 `IK` adayı) | 48 |
| SAT | 55 | 3 |
| SATM | 77 | 10 |
| ALM | 28 | 0 |
| ALMM | 40 | 4 |
| OPM | 72 | 18 |
| DEPO | 52 | 0 |
| KNT | 23 | 0 |
| UPL | 42 | 0 |
| UOP | 27 | 0 |
| KAL | 17 | 0 |
| FIN | 68 (+4 `IK` adayı) | 0 |
| FINM | 58 (+6 `IK` adayı) | 10 |
| MUH | 66 | 1 |
| MUHM | 100 (+1 `IK` adayı) | 9 |
| SYS | 35 (+5 `IK` adayı) | 0 |

GM'nin sayısı yüksek kalır, çünkü ROL-D3 gereği her müdür onayının yedek onaycısıdır ve müdürlerin okumalarını taşır.

### 2.2 Hiçbir role önerilmeyen izinler (27)

| İzin | Neden / insan kapısı adayı |
|---|---|
| `organization.companies.open` | Critical; şirket açma grup düzeyinde insan kararıdır (KIM-D21/KIM-D56). Aday yok. |
| `identity.company-setup.first-admin.assign` | KIM-D56: ilk Admin seçimi açık ve insan sahipli; rol paketine konmaz. |
| `identity.access.approve`, `identity.roles.manage` | Critical. Aday: Sistem Yöneticisi ailesi. ROL-D34 + ROL-D43: `identity.roles.manage` Sistem Yöneticisi rolünde, `identity.access.approve` Sistem Yöneticisi Yedeği rolünde (iki ayrı rol; ROL-D17 geçici istisnası bu paket için daraldı). |
| `identity.audit.read`, `identity.assignments.read`, `platform.security-events.read` | Critical. Aday: Sistem Yöneticisi. Denetçiye erişim yok (ROL-D13). |
| `finance.bank-account.propose` / `.approve` | Critical. Finans önerir, Finans Müdürü onaylar; öneren ödeme onaylamamalı (SoD-08). ROL-D44: rol paketine girer. |
| `finance.cash-account.*` (6 ad: öner/onayla, pasifleştir, yeniden etkinleştir) | Critical. Finans önerir, Finans Müdürü onaylar. ROL-D44: rol paketine girer. |
| `finance.credit-limits.approve`, `finance.credits.approve` | Critical. Finans Müdürü, yedeği GM (SAT-D197). ROL-D44: rol paketine girer. |
| `counterparty.parties.tax-identity.approve` | Critical. Muhasebe Müdürü, yedeği GM; hazırlayandan farklı kişi. ROL-D44: rol paketine girer. |
| `ai.email.send` | AI-D55/D56: kayda bağlı somut gönderimin insan onayı; hiçbir role öneri yok (29 Kasım C7 eki). |
| `purchasing.unordered-service-control.decide` | ALS-D133: gerçek yetkili insan tarafından atanır; otomatik öneri yok (29 Kasım hizmet kabul eki). |
| `settings.cost-centers.manage`, `settings.fixed-asset-classes.manage`, `organization.fixed-assets.manage`, `organization.employees.manage`, `finance.expense-claims.submit-own`, `finance.expense-claims.manage`, `finance.expense-claims.approve` | İP-15: kayıtlı, hiçbir role öneri yok; hangi role verileceği insan kararıdır (NEEDS-SINAN). |

Kayıtta Critical olmayıp yalnız Sistem Yöneticisi'ne önerilen 5 ad: `settings.policies.publish-critical` (ROL-D22),
`settings.login-rate-limit.manage`, `settings.segregation-of-duties.manage`, `settings.notification-retention.manage`,
`identity.users.manage`.

### 2.3 Matrisin tamamı (v1.4.8, CSV eşliği)

Yalnız öneri: izin ataması veya seed değişikliği değildir. `IK` insan kapısında adaydır.

### Organizasyon (12 izin)

| İzin | GM | SAT | SATM | ALM | ALMM | OPM | DEPO | KNT | UPL | UOP | KAL | FIN | FINM | MUH | MUHM | SYS | Durum | Gerekçe |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| `organization.companies.open` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | YOK | Critical; şirket açma grup düzeyinde insan kararıdır (KIM-D21/KIM-D56). Hiçbir role önerilmez. |
| `organization.context.read` | + | + | + | + | + | + | + | + | + | + | + | + | + | + | + | + | KARARLI | SAT-D191 temel izin (bütün personalar). |
| `organization.sites.read` | + | + | + | + | + | + | + | + | + | + | + | + | + | + | + | + | KARARLI | SAT-D191 temel izin. |
| `organization.locations.read` | + | + | + | + | + | + | + | + | + | + | + | + | + | + | + | + | KARARLI | SAT-D191 temel izin. |
| `organization.work-centers.read` | + | · | · | · | · | + | + | · | + | + | + | · | · | · | · | · | KISMEN | Kart: Sevkiyatçı ve GM +; Operasyon Müdürü (ROL-D5), üretim ve kalite ÖNERİ. |
| `organization.locations.status.update` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | · | + | ÖNERİ | Organizasyonun müdürü yok (SAT-D191): GM; Sistem Yöneticisi kurulum ana verisi olarak (ROL-D6 yorumu). |
| `organization.sites.write` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | · | + | ÖNERİ | Organizasyon ana verisi; müdürü olmayan modül kuralı (SAT-D191) yorumu. |
| `organization.locations.write` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | · | + | ÖNERİ | Organizasyon ana verisi; SAT-D191 yorumu. |
| `organization.work-centers.write` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | · | + | ÖNERİ | Organizasyon ana verisi; SAT-D191 yorumu. |
| `organization.work-centers.calendar.write` | + | · | · | · | · | + | · | · | + | · | · | · | · | · | · | · | ÖNERİ | URT-D11; Operasyon Müdürü ve planlama. |
| `organization.company.tax-id.request` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | + | · | ÖNERİ | Şirket VKN değişikliği talebi muhasebe tarafından hazırlanır. |
| `organization.company.tax-id.approve` | K | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Hazırlayan ≠ onaylayan; ROL-D6 sonrası Sistem Yöneticisi iş onayı almaz. |

### Kimlik (8 izin)

| İzin | GM | SAT | SATM | ALM | ALMM | OPM | DEPO | KNT | UPL | UOP | KAL | FIN | FINM | MUH | MUHM | SYS | Durum | Gerekçe |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| `identity.company-setup.first-admin.assign` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | YOK | KIM-D56: ilk Admin seçimi açık ve insan sahipli; yalnız kayıtlı, rol paketi olamaz. |
| `identity.profile.read` | + | + | + | + | + | + | + | + | + | + | + | + | + | + | + | + | KARARLI | SAT-D191 temel. |
| `identity.access.request` | + | + | + | + | + | + | + | + | + | + | + | + | + | + | + | + | KARARLI | SAT-D191 temel (kendi erişim talebi). |
| `identity.access.approve` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | IK | IK | Critical. ROL-D34 + ROL-D43: ilk kurulumda Sistem Yöneticisi rolü taşımaz, Sistem Yöneticisi Yedeği rolü taşır (SYS sütunu iki rolün tabanıdır; CSV'de ayrı sütun yok). ROL-D17 geçici istisnası bu paket için daraldı; grant insan kapısı. |
| `identity.roles.manage` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | IK | IK | Critical. ROL-D34 + ROL-D43: Sistem Yöneticisi rolü taşır, Sistem Yöneticisi Yedeği rolü taşımaz; grant insan kapısı. |
| `identity.audit.read` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | IK | IK | Critical. Aday: Sistem Yöneticisi. Denetçiye erişim yok (ROL-D13). |
| `identity.assignments.read` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | IK | IK | Critical. Aday: Sistem Yöneticisi. |
| `identity.users.manage` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | + | ÖNERİ | Kullanıcı yönetimi sistem yönetimidir (SAT-D190: GM almaz). Kayıtta Critical değil. |

### Cari (18 izin)

| İzin | GM | SAT | SATM | ALM | ALMM | OPM | DEPO | KNT | UPL | UOP | KAL | FIN | FINM | MUH | MUHM | SYS | Durum | Gerekçe |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| `counterparty.parties.read` | + | + | + | + | + | + | + | + | + | + | + | + | + | + | + | + | KARARLI | SAT-D191 temel izin. |
| `counterparty.parties.create` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | + | · | KARARLI | SAT-D192: cari yönetimi Muhasebe Müdürü (+ GM). Admin hücresi ROL-D6 ile kalktı. |
| `counterparty.parties.update.basic` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | + | · | KARARLI | SAT-D192; ROL-D6. |
| `counterparty.accounts.create` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | + | · | KARARLI | SAT-D192; ROL-D6. |
| `counterparty.accounts.status.update` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | + | · | KARARLI | SAT-D192; ROL-D6. |
| `counterparty.parties.tax-identity.update` | · | · | · | · | · | · | · | · | · | · | · | · | · | + | + | · | ÖNERİ | Vergi kimliği değişikliğini muhasebe hazırlar; onayı Critical ayrı izindir. |
| `counterparty.parties.tax-identity.approve` | IK | · | · | · | · | · | · | · | · | · | · | · | · | · | IK | · | IK | Critical. ROL-D44 (Sinan 6 Aralık 2026, S115; Issue #1189 SINAN-CEVAP 7464636117): `IK` hücreleri rol paketine girer; kişiye atama ve Critical grant ayrı insan kapısı (ROL-D30). GM ve MUHM; hazırlayandan farklı kişi. |
| `counterparty.customer-groups.manage` | + | · | + | · | · | · | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Müşteri grubu satış politikasıdır. |
| `counterparty.accounts.customer-group.assign` | + | · | + | · | · | · | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Müşteri grubu ataması satış politikasıdır. |
| `counterparty.accounts.e-document.update` | · | · | · | · | · | · | · | · | · | · | · | · | · | + | · | · | KARARLI | SAT-D155: Muhasebe; GM ve müdürler almaz. |
| `counterparty.parties.merge.approve` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | + | · | ÖNERİ | Cari birleştirme geri dönüşü zor; müdür seviyesi. |
| `counterparty.parties.succession.record` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | + | · | ÖNERİ | Halef/selef kaydı cari yönetimidir (SAT-D192 yorumu). |
| `counterparty.parties.group-deactivate` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | + | · | ÖNERİ | Grup genelinde etkili; müdür seviyesi. |
| `counterparty.party-ibans.read` | · | · | · | · | · | · | · | · | · | · | · | + | + | + | + | · | ÖNERİ | ROL-D24: yalnız rol taslağı önerisi; hiçbir role/seed veya kişiye atanmaz. |
| `counterparty.party-ibans.manage` | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | · | ÖNERİ | ROL-D24: yalnız rol taslağı önerisi; hiçbir role/seed veya kişiye atanmaz. |
| `counterparty.parties.group-company-link.update` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | + | · | ÖNERİ | ROL-D24: yalnız rol taslağı önerisi; hiçbir role/seed veya kişiye atanmaz. |
| `counterparty.opening-batches.approve` | K | · | · | · | · | · | · | · | · | · | · | · | K | · | · | · | KARARLI | ROL-D32 + ROL-D45: cari açılış dosyasını GM onaylar, Finans Müdürü yedek onaycı; hazırlayan (MUHM, ROL-D41) onaylayamaz (YOL-D51). |
| `counterparty.accounts.integration-code.update` | · | · | · | · | · | · | · | · | · | · | · | · | · | + | + | · | KARARLI | ROL-D31: Mikro cari kodunu Muhasebe ve Muhasebe Müdürü düzenler (KIM-D72). |

### counterparties (2 izin)

| İzin | GM | SAT | SATM | ALM | ALMM | OPM | DEPO | KNT | UPL | UOP | KAL | FIN | FINM | MUH | MUHM | SYS | Durum | Gerekçe |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| `counterparties.legal_name.propose` | · | · | · | · | · | · | · | · | · | · | · | · | · | + | + | · | ÖNERİ | Unvan değişikliğini muhasebe önerir. |
| `counterparties.legal_name.approve` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | K | · | ÖNERİ | Hazırlayan ≠ onaylayan; öneren kendi önerisini onaylayamaz. |

### Ürün (11 izin)

| İzin | GM | SAT | SATM | ALM | ALMM | OPM | DEPO | KNT | UPL | UOP | KAL | FIN | FINM | MUH | MUHM | SYS | Durum | Gerekçe |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| `product.operational-selection.read` | + | + | + | + | + | + | + | + | + | + | + | + | + | + | + | + | KARARLI | SAT-D191 temel izin. |
| `product.price-lists.read` | + | + | + | · | · | · | · | · | · | · | · | · | · | + | + | · | ÖNERİ | Fiyat listesi satış ve muhasebe okumasıdır; Depo/Sevk fiyat görmez (kart §4). |
| `product.price-lists.write` | + | · | + | · | · | · | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Fiyat listesi hazırlığı satış müdürlüğündedir. |
| `product.price-lists.publish` | + | · | + | · | · | · | · | · | · | · | · | · | · | · | · | · | KARARLI | ROL-D18: Satış Müdürü hem hazırlar hem yayımlar (kabul edilen risk, SoD-07). |
| `product.item-type.manage` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | + | · | KARARLI | SAT-D145/D149, SAT-D188. |
| `product.dimension.manage` | + | · | · | · | + | · | · | · | + | · | · | · | · | · | · | · | ÖNERİ | URN-D10 ortak ebat; üretim ve satınalma ana verisi. |
| `product.profile-weights.import` | + | · | · | · | · | · | · | · | + | · | · | · | · | · | · | · | ÖNERİ | Profil ağırlıkları üretim ana verisidir. |
| `product.package-standards.manage` | · | · | · | · | · | · | · | · | + | · | · | · | · | · | · | · | ÖNERİ | Paket standardını üretim planlama hazırlar. |
| `product.paint-memberships.manage` | + | · | · | · | · | · | · | · | + | · | · | · | · | · | · | · | ÖNERİ | Boya üyeliği üretim ana verisidir. |
| `product.cogs-classifications.manage` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | + | · | ÖNERİ | SMM sınıflaması muhasebe politikasıdır. |
| `product.package-standards.approve` | K | · | · | · | · | K | · | · | · | · | · | · | · | · | · | · | KISMEN | ROL-D5: üretim müdürlüğü Operasyon Müdürü'nde; GM yedek (ROL-D3). Hazırlayan onaylayamaz. |

### Stok (21 izin)

| İzin | GM | SAT | SATM | ALM | ALMM | OPM | DEPO | KNT | UPL | UOP | KAL | FIN | FINM | MUH | MUHM | SYS | Durum | Gerekçe |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| `inventory.labels.read` | + | + | + | + | + | + | + | + | + | + | + | · | · | + | + | · | KISMEN | Kart: Sevkiyatçı + GM +; diğerleri ÖNERİ. |
| `inventory.balances.read` | + | + | + | + | + | + | + | + | + | + | + | · | · | + | + | · | KISMEN | Kart: Sevkiyatçı + GM +; diğerleri ÖNERİ. |
| `inventory.opening-stock.record` | · | · | · | · | · | + | · | · | · | · | · | · | · | · | · | · | KARARLI | SAT-D191 ara dönem hücresi, modül müdürü tanımlandığı için Operasyon Müdürü'ne geçer (ROL-D5). |
| `inventory.physical-allocation.write` | · | + | + | · | · | · | + | · | + | · | · | · | · | · | · | · | ÖNERİ | K4.4: satış tarafına tahsis/rezervasyon; depo ve planlama fiziksel ayırır. |
| `inventory.future-allocation.read` | + | + | + | + | + | + | + | · | + | · | · | · | · | · | · | · | ÖNERİ | F017 görünümü. |
| `inventory.future-allocation.write` | · | + | + | + | + | · | · | · | · | · | · | · | · | · | · | · | ÖNERİ | F017: satış ve satınalma ayırma yapar. |
| `inventory.label-transformation.record` | · | · | · | · | · | · | + | · | · | + | · | · | · | · | · | · | ÖNERİ | Etiket dönüşümü depo/üretim sahasında kaydedilir. |
| `inventory.label-classification.write` | · | · | · | · | · | · | + | · | · | + | + | · | · | · | · | · | ÖNERİ | URT-D14: yalnız 1./2. kalite ayrımı; Kalite rolü ileride. |
| `inventory.stock-count.record` | · | · | · | · | · | · | + | · | · | · | · | · | · | · | · | · | ÖNERİ | Sayımı depo girer. |
| `inventory.stock-count.approve` | K | · | · | · | · | K | · | · | · | · | · | · | · | · | · | · | KARARLI | ROL-D5 sayım onayı Operasyon Müdürü; GM yedek (ROL-D3). Sayımı giren onaylayamaz. |
| `inventory.stock-scrap.record` | · | · | · | · | · | · | + | · | · | + | · | · | · | · | · | · | ÖNERİ | Hurdayı saha kaydeder. |
| `inventory.stock-scrap.approve` | K | · | · | · | · | K | · | · | · | · | · | · | · | · | · | · | KARARLI | ROL-D5 hurda onayı; Kalite pasif (ROL-D20). |
| `inventory.stock-transfer.write` | · | · | · | · | · | · | + | · | · | · | · | · | · | · | · | · | ÖNERİ | Transferi depo yazar. |
| `inventory.stock-transfer.cancel` | + | · | · | · | · | + | + | · | · | · | · | · | · | · | · | · | ÖNERİ | İptal depo veya Operasyon Müdürü. |
| `inventory.stock-transfer.overage-approve` | K | · | · | · | · | K | · | · | · | · | · | · | · | · | · | · | KARARLI | ROL-D5 transfer onayları. |
| `inventory.stock-transfer.loss-record` | · | · | · | · | · | · | + | · | · | · | · | · | · | · | · | · | ÖNERİ | Kaybı depo kaydeder. |
| `inventory.stock-transfer.loss-approve` | K | · | · | · | · | K | · | · | · | · | · | · | · | · | · | · | KARARLI | ROL-D5 transfer onayları. |
| `inventory.opening-cost.submit` | · | · | · | · | · | · | · | · | · | · | · | · | · | + | · | · | KARARLI | ROL-D41 (c): açılış maliyeti dosyasını Muhasebe (MUH) hazırlar. |
| `inventory.opening-cost.approve` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | K | · | KARARLI | ROL-D41 (c): GM (+) veya hazırlayan değilse Muhasebe Müdürü (K) onaylar; gönderen ≠ onaylayan. |
| `inventory.opening-stock.approve` | K | · | · | · | · | · | · | · | · | · | · | · | K | · | · | · | KARARLI | ROL-D32 + ROL-D45: açılış stok sayımı dosyasını GM onaylar, Finans Müdürü yedek onaycı; hazırlayan (OPM, ROL-D41) onaylayamaz (YOL-D51). |
| `inventory.average-cost.read` | + | · | + | · | · | · | · | · | · | · | · | · | · | · | + | · | ÖNERİ | ROL-D24; satış marjı izni ayrı kalır (`sales.orders.margin.read`, ROL-D21). |

### Finans (60 izin)

| İzin | GM | SAT | SATM | ALM | ALMM | OPM | DEPO | KNT | UPL | UOP | KAL | FIN | FINM | MUH | MUHM | SYS | Durum | Gerekçe |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| `finance.bank-account.read` | · | · | · | · | · | · | · | · | · | · | · | + | + | · | · | · | KARARLI | SAT-D196 (Finans Uzmanı) + ROL-D47: Finans Müdürü de okur (banka hesabı onayı listeden açılır); GM almaz (SAT-D197). |
| `finance.bank-account.propose` | · | · | · | · | · | · | · | · | · | · | · | IK | · | · | · | · | IK | Critical. ROL-D44 (Sinan 6 Aralık 2026, S115; Issue #1189 SINAN-CEVAP 7464636117): `IK` hücreleri rol paketine girer; kişiye atama ve Critical grant ayrı insan kapısı (ROL-D30). FIN; öneren, ödeme onaylayan kişi olmamalı (SoD-08). |
| `finance.bank-account.approve` | · | · | · | · | · | · | · | · | · | · | · | · | IK | · | · | · | IK | Critical. ROL-D44 (Sinan 6 Aralık 2026, S115; Issue #1189 SINAN-CEVAP 7464636117): `IK` hücreleri rol paketine girer; kişiye atama ve Critical grant ayrı insan kapısı (ROL-D30). FINM; öneren ≠ onaylayan. |
| `finance.cash-account.read` | · | · | · | · | · | · | · | · | · | · | · | + | + | · | · | · | ÖNERİ | Kasa hesabı oluşturma ve onayın gerektirdiği okuma. |
| `finance.cash-account.propose` | · | · | · | · | · | · | · | · | · | · | · | IK | · | · | · | · | IK | Critical. ROL-D44 (Sinan 6 Aralık 2026, S115; Issue #1189 SINAN-CEVAP 7464636117): `IK` hücreleri rol paketine girer; kişiye atama ve Critical grant ayrı insan kapısı (ROL-D30). FIN. |
| `finance.cash-account.approve` | · | · | · | · | · | · | · | · | · | · | · | · | IK | · | · | · | IK | Critical. ROL-D44 (Sinan 6 Aralık 2026, S115; Issue #1189 SINAN-CEVAP 7464636117): `IK` hücreleri rol paketine girer; kişiye atama ve Critical grant ayrı insan kapısı (ROL-D30). FINM; öneren ≠ onaylayan. |
| `finance.cash-account.passivation.propose` | · | · | · | · | · | · | · | · | · | · | · | IK | · | · | · | · | IK | Critical. ROL-D44 (Sinan 6 Aralık 2026, S115; Issue #1189 SINAN-CEVAP 7464636117): `IK` hücreleri rol paketine girer; kişiye atama ve Critical grant ayrı insan kapısı (ROL-D30). FIN. |
| `finance.cash-account.passivation.approve` | · | · | · | · | · | · | · | · | · | · | · | · | IK | · | · | · | IK | Critical. ROL-D44 (Sinan 6 Aralık 2026, S115; Issue #1189 SINAN-CEVAP 7464636117): `IK` hücreleri rol paketine girer; kişiye atama ve Critical grant ayrı insan kapısı (ROL-D30). FINM; öneren ≠ onaylayan. |
| `finance.cash-account.reactivation.propose` | · | · | · | · | · | · | · | · | · | · | · | IK | · | · | · | · | IK | Critical. ROL-D44 (Sinan 6 Aralık 2026, S115; Issue #1189 SINAN-CEVAP 7464636117): `IK` hücreleri rol paketine girer; kişiye atama ve Critical grant ayrı insan kapısı (ROL-D30). FIN. |
| `finance.cash-account.reactivation.approve` | · | · | · | · | · | · | · | · | · | · | · | · | IK | · | · | · | IK | Critical. ROL-D44 (Sinan 6 Aralık 2026, S115; Issue #1189 SINAN-CEVAP 7464636117): `IK` hücreleri rol paketine girer; kişiye atama ve Critical grant ayrı insan kapısı (ROL-D30). FINM; öneren ≠ onaylayan. |
| `finance.credit-limits.read` | + | · | + | · | · | · | · | · | · | · | · | + | + | · | · | · | KARARLI | ROL-D7: Satış Müdürü kredi limitini okur; finans çekirdeği SAT-D196 deseni. |
| `finance.credit-limits.propose` | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | · | ÖNERİ | SAT-D196: Finans oluşturur. |
| `finance.credit-limits.approve` | IK | · | · | · | · | · | · | · | · | · | · | · | IK | · | · | · | IK | Critical. ROL-D44 (Sinan 6 Aralık 2026, S115; Issue #1189 SINAN-CEVAP 7464636117): `IK` hücreleri rol paketine girer; kişiye atama ve Critical grant ayrı insan kapısı (ROL-D30). FINM, yedeği GM (SAT-D197). |
| `finance.collaterals.read` | + | · | · | · | · | · | · | · | · | · | · | + | + | · | · | · | ÖNERİ | Teminat finans okumasıdır. |
| `finance.collaterals.record` | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | · | KARARLI | ROL-D11: tek adımda kalır. |
| `finance.opening-balances.read` | + | · | · | · | · | · | · | · | · | · | · | + | + | · | + | · | ÖNERİ | Açılış bakiyesi finans + muhasebe müdürü okuması. |
| `finance.opening-balances.propose` | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | · | KARARLI | ROL-D41 (b), SAT-D196: açılış bakiyelerini Finans (FIN) önerir. |
| `finance.opening-balances.approve` | K | · | · | · | · | · | · | · | · | · | · | · | K | · | · | · | KARARLI | ROL-D41 (b), SAT-D196/D197: Finans Müdürü, yoksa GM onaylar; öneren onaylayamaz. |
| `finance.credits.read` | + | · | · | · | · | · | · | · | · | · | · | + | + | · | · | · | ÖNERİ | Kredi hesabı finans okumasıdır. |
| `finance.credits.propose` | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | · | ÖNERİ | SAT-D196. |
| `finance.credits.approve` | IK | · | · | · | · | · | · | · | · | · | · | · | IK | · | · | · | IK | Critical. ROL-D44 (Sinan 6 Aralık 2026, S115; Issue #1189 SINAN-CEVAP 7464636117): `IK` hücreleri rol paketine girer; kişiye atama ve Critical grant ayrı insan kapısı (ROL-D30). FINM, yedeği GM. |
| `finance.official-invoice-import.upload` | · | · | · | · | · | · | · | · | · | · | · | + | · | + | · | · | ÖNERİ | Resmî fatura listesi finans veya muhasebe yükler (soru). |
| `finance.official-invoice-import.approve` | K | · | · | · | · | · | · | · | · | · | · | · | K | · | · | · | ÖNERİ | Yükleyen onaylayamaz. |
| `finance.official-sales-invoices.record` | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | · | ÖNERİ | Resmî satış faturası kaydı finans tarafıdır. |
| `finance.official-sales-invoices.approve` | K | · | · | · | · | · | · | · | · | · | · | · | K | · | · | · | ÖNERİ | SAT-D196/D197. |
| `finance.official-sales-invoices.withdraw` | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | · | ÖNERİ | Hazırlayanın geri çekmesi. |
| `finance.manual-receipt.draft.save` | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | · | KARARLI | SAT-D196 (kart Finans personaları tablosu). |
| `finance.manual-receipt.draft.read` | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | · | KARARLI | SAT-D196. |
| `finance.manual-receipt.amount.read` | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | · | KARARLI | SAT-D196. |
| `finance.manual-receipt.record` | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | · | KARARLI | ROL-D9: tahsilat kaydı Finans rolünde. Onay adımı yok (ROL-D11 kabul). |
| `finance.manual-receipt.reverse.propose` | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | · | ÖNERİ | SAT-D196. |
| `finance.manual-receipt.reverse.approve` | K | · | · | · | · | · | · | · | · | · | · | · | K | · | · | · | ÖNERİ | SAT-D196/D197; öneren onaylayamaz. |
| `finance.manual-bank-payment.draft.save` | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | · | ÖNERİ | SAT-D196 (oluşturma). |
| `finance.manual-bank-payment.draft.read` | + | · | · | · | · | · | · | · | · | · | · | + | + | · | · | · | ÖNERİ | Oluşturma + onayın gerektirdiği okuma (SAT-D197). |
| `finance.manual-bank-payment.approve` | K | · | · | · | · | · | · | · | · | · | · | · | K | · | · | · | ÖNERİ | SAT-D196/D197; hazırlayan onaylayamaz. Banka hesabı öneren kişi bu onayı almamalı. |
| `finance.manual-bank-payment.record` | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | · | ÖNERİ | Onaylı ödemenin kaydı; 'record' adları NEEDS-SINAN (kart). |
| `finance.manual-bank-payment.reverse.propose` | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | · | ÖNERİ | SAT-D196. |
| `finance.manual-bank-payment.reverse.approve` | K | · | · | · | · | · | · | · | · | · | · | · | K | · | · | · | ÖNERİ | SAT-D196/D197. |
| `finance.expense-payment.draft.save` | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | · | ÖNERİ | SAT-D196. |
| `finance.expense-payment.draft.read` | + | · | · | · | · | · | · | · | · | · | · | + | + | · | · | · | ÖNERİ | Oluşturma + onay okuması. |
| `finance.expense-payment.approve` | K | · | · | · | · | · | · | · | · | · | · | · | K | · | · | · | ÖNERİ | SAT-D196/D197. |
| `finance.expense-payment.record` | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | · | ÖNERİ | Onaylı masrafın kaydı; NEEDS-SINAN (kart 'record' kuralı). |
| `finance.cash-transfers.read` | + | · | · | · | · | · | · | · | · | · | · | + | + | · | · | · | ÖNERİ | Virman okuması. |
| `finance.cash-transfers.commit` | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | · | KARARLI | ROL-D11: tek adımda kalır (kabul edilen risk, SoD-12). |
| `finance.customer-instrument.read` | + | · | · | · | · | · | · | · | · | · | · | + | + | · | · | · | ÖNERİ | Çek/senet okuması. |
| `finance.customer-instrument.amount.read` | + | · | · | · | · | · | · | · | · | · | · | + | + | · | · | · | ÖNERİ | Çek/senet tutarı. |
| `finance.customer-instrument.receive` | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | · | KARARLI | ROL-D11: çek/senet kayıtları tek adımda kalır. |
| `finance.customer-instrument.status.change` | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | · | KARARLI | ROL-D11: çek/senet kayıtları tek adımda kalır. |
| `finance.customer-instrument.collect` | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | · | KARARLI | ROL-D11: çek/senet kayıtları tek adımda kalır. |
| `finance.party-ledger.read` | + | · | + | · | · | · | · | · | · | · | · | + | + | + | + | · | KISMEN | ROL-D7: Satış Müdürü cari ekstreyi okur; diğerleri ÖNERİ. |
| `finance.party-ledger.amount.read` | + | · | + | · | · | · | · | · | · | · | · | + | + | + | + | · | KISMEN | ROL-D7: tutarlar dahil. |
| `finance.party-balance-transfers.record` | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | · | KARARLI | ROL-D11: tek adımda kalır. |
| `finance.open-items.read` | + | · | · | · | · | · | · | · | · | · | · | + | + | + | + | · | ÖNERİ | Açık kalem okuması. |
| `finance.open-items.amount.read` | + | · | · | · | · | · | · | · | · | · | · | + | + | + | + | · | ÖNERİ | Açık kalem tutarı. |
| `finance.allocation.write` | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | · | ÖNERİ | Kapama/eşleştirme finans işlemidir. |
| `finance.allocation.read` | + | · | · | · | · | · | · | · | · | · | · | + | + | + | + | · | ÖNERİ | Kapama okuması. |
| `finance.bank-statements.match` | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | · | ÖNERİ | ROL-D24; FNS-D113: ekstre satırını kayıtlı harekete kesin eşler, ters kayıtla geri alır. |
| `finance.bank-statements.import` | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | · | KARARLI | ROL-D25 (E-94): ekstre içe alma FIN. Öneri; atama insan kapısı. |
| `finance.bank-statements.read` | + | · | · | · | · | · | · | · | · | · | · | + | + | · | · | · | KARARLI | ROL-D25 (E-94): ekstre görme FIN + FINM + GM. Öneri; atama insan kapısı. |
| `finance.treasury-balance.read` | + | · | · | · | · | · | · | · | · | · | · | + | + | · | · | · | ÖNERİ | ROL-D24: yalnız rol taslağı önerisi; hiçbir role/seed veya kişiye atanmaz. |

### Üretim (17 izin)

| İzin | GM | SAT | SATM | ALM | ALMM | OPM | DEPO | KNT | UPL | UOP | KAL | FIN | FINM | MUH | MUHM | SYS | Durum | Gerekçe |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| `manufacturing.plans.write` | + | · | · | · | · | + | · | · | + | · | · | · | · | · | · | · | KISMEN | Planlama hazırlar; Operasyon Müdürü (ROL-D5). |
| `manufacturing.plans.approve` | K | · | · | · | · | K | · | · | · | · | · | · | · | · | · | · | KARARLI | URT-D2 + ROL-D5: Operasyon Müdürü; GM yedek (ROL-D3). Planı yazan onaylayamaz. |
| `manufacturing.orders.create` | + | · | · | · | · | + | · | · | + | · | · | · | · | · | · | · | KISMEN | Planlama + Operasyon Müdürü. |
| `manufacturing.facts.record` | · | · | · | · | · | + | · | · | + | + | · | · | · | · | · | · | KISMEN | SAT-D191 ara dönem hücresi Operasyon Müdürü'ne geçer; Operatör/Planlama ÖNERİ. |
| `manufacturing.orders.read` | + | · | + | · | · | + | + | · | + | + | + | · | · | · | + | · | KISMEN | Kart: Sevkiyatçı + GM +; diğerleri ÖNERİ. |
| `manufacturing.facts.correct` | · | · | · | · | · | + | · | · | + | · | · | · | · | · | · | · | ÖNERİ | Fiilî düzeltme; kaydı giren kendi kaydını düzeltmemeli (SoD-14). |
| `manufacturing.orders.close` | · | · | · | · | · | + | · | · | · | · | · | · | · | · | · | · | KARARLI | ROL-D9: üretim emri kapatma Operasyon Müdürü'nde. |
| `manufacturing.orders.close-exception.approve` | K | · | · | · | · | K | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Fiilî miktarı giren onaylayamaz; ROL-D5 + ROL-D3. |
| `manufacturing.orders.write` | + | · | · | · | · | + | · | · | + | · | · | · | · | · | · | · | ÖNERİ | Emir düzeltme. |
| `manufacturing.orders.cancel` | + | · | · | · | · | + | · | · | + | · | · | · | · | · | · | · | ÖNERİ | Emir iptali. |
| `manufacturing.orders.reopen` | + | · | · | · | · | + | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Kapanmış emri yeniden açma müdür seviyesi. |
| `manufacturing.plans.cancel` | + | · | · | · | · | + | · | · | + | · | · | · | · | · | · | · | ÖNERİ | Plan iptali. |
| `manufacturing.plans.reorder` | + | · | · | · | · | + | · | · | + | · | · | · | · | · | · | · | ÖNERİ | Plan sıralaması. |
| `manufacturing.scrap-prices.read` | + | · | · | · | · | + | · | · | + | · | · | · | · | + | + | · | ÖNERİ | Hurda fiyatı maliyet okuması. |
| `manufacturing.scrap-prices.write` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | + | · | ÖNERİ | Hurda fiyatı maliyet politikasıdır. |
| `manufacturing.reports.read` | + | · | · | · | · | + | · | · | + | · | · | · | · | · | + | · | ÖNERİ | Üretim raporu. |
| `manufacturing.plans.read` | + | + | + | · | · | + | + | · | + | + | · | · | · | · | · | · | ÖNERİ | Plan görünümü. |

### Satış (40 izin)

| İzin | GM | SAT | SATM | ALM | ALMM | OPM | DEPO | KNT | UPL | UOP | KAL | FIN | FINM | MUH | MUHM | SYS | Durum | Gerekçe |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| `sales.drafts.create` | + | + | + | · | · | · | · | · | · | · | · | · | · | · | · | · | KARARLI | SAT-D141, SAT-D194. |
| `sales.drafts.read` | + | + | + | · | · | · | · | · | · | · | · | · | · | + | + | · | KARARLI | Kart. Depo/Sevk engelli (kart). |
| `sales.orders.approve` | K | · | K | · | · | · | · | · | · | · | · | · | · | · | · | · | KARARLI | SAT-D6, SAT-D188; P6 hazırlayan ≠ onaylayan. |
| `sales.orders.price.write` | + | + | + | · | · | · | · | · | · | · | · | · | · | · | · | · | KARARLI | SAT-D151, SAT-D188. |
| `sales.orders.price.read` | + | + | + | · | · | · | · | · | · | · | · | · | · | + | + | · | KARARLI | SAT-D150; Depo/Sevk görmez. |
| `sales.orders.margin.read` | + | · | + | · | · | · | · | · | · | · | · | · | · | · | · | · | KARARLI | ROL-D21: GM + Satış Müdürü (SAT-D250/SAT-D276 (2) yerine); Sistem Yöneticisi görmez. |
| `sales.orders.price-floor-exception.approve` | K | · | K | · | · | · | · | · | · | · | · | · | · | · | · | · | KARARLI | SAT-D1, SAT-D188. |
| `sales.orders.discount-exception.approve` | K | · | K | · | · | · | · | · | · | · | · | · | · | · | · | · | KARARLI | SAT-D37/D67: Satış Müdürü'nün kendi limitini aşanı başkası onaylar. |
| `sales.orders.delivery-schedule.write` | + | + | + | · | · | · | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Teslim planı sipariş düzenlemesidir. |
| `sales.orders.cancel` | + | · | + | · | · | · | · | · | · | · | · | · | · | · | · | · | KARARLI | SAT-D4; Satış Temsilcisi hücresi ÖNERİ: verme. |
| `sales.orders.force-close` | + | · | + | · | · | · | · | · | · | · | · | · | · | · | · | · | ÖNERİ | SATIS_ROL_YETKI_ONERISI_v1 öneri 5. |
| `sales.orders.close` | + | + | + | · | · | · | · | · | · | · | · | · | · | · | · | · | KARARLI | SAT-D168, SAT-D230. |
| `sales.orders.over-delivery.approve` | K | K | K | · | · | · | · | · | · | · | · | · | · | · | · | · | KARARLI | SAT-D168; SAT-D216 kendi sevki/talebi için onay yok; SAT-D222. |
| `sales.orders.risk-exception.request` | + | + | + | · | · | · | + | · | · | · | · | · | · | · | · | · | KARARLI | SAT-D159 (Sevkiyatçı dahil, kart). |
| `sales.orders.risk-exception.approve` | K | K | K | · | · | · | · | · | · | · | · | · | · | · | · | · | KARARLI | SAT-D153: kendi talebini onaylayamaz. |
| `sales.orders.lines.close` | + | K | + | · | · | · | · | · | · | · | · | · | · | · | · | · | KARARLI | SAT-D168; SAT-D216. |
| `sales.orders.source-plan.write` | + | + | + | · | · | · | · | · | · | · | · | · | · | · | · | · | KARARLI | SAT-D179. |
| `sales.requests.write` | + | + | + | · | · | · | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Satış talebi satış personelindedir. |
| `sales.requests.read` | + | + | + | · | · | · | · | · | · | · | · | · | · | + | + | · | ÖNERİ | Satış okuması (SAT-D142 'her şeyi görür'). |
| `sales.requests.approve` | K | · | K | · | · | · | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Talep onayı müdür seviyesi; açan onaylayamaz. |
| `sales.quotes.write` | + | + | + | · | · | · | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Teklif hazırlama. |
| `sales.quotes.read` | + | + | + | · | · | · | · | · | · | · | · | · | · | + | + | · | ÖNERİ | Satış okuması. |
| `sales.quotes.expired-conversion.approve` | + | · | + | · | · | · | · | · | · | · | · | · | · | · | · | · | KARARLI | SAT-D24/D44 ('yönetici'); SAT-D44 istisnası: hazırlayan da onaylayabilir. |
| `sales.invoices.read` | + | + | + | · | · | · | · | · | · | · | · | · | · | + | + | · | KARARLI | SAT-D110. |
| `sales.invoices.write` | + | · | · | · | · | · | · | · | · | · | · | · | · | + | + | · | KARARLI | SAT-D202: faturayı Muhasebe keser; Satış görür ama kesemez. |
| `sales.invoices.approve` | K | · | · | · | · | · | · | · | · | · | · | · | · | K | K | · | KARARLI | SAT-D88, SAT-D204: hazırlayan onaylayamaz. |
| `sales.invoices.match` | + | · | · | · | · | · | · | · | · | · | · | · | · | + | + | · | ÖNERİ | SAT-D142 yorumu (SATIS_ROL öneri 7). |
| `sales.invoices.finalize` | + | · | · | · | · | · | · | · | · | · | · | · | · | + | + | · | KARARLI | SAT-D230; SAT-D235 (2) kesinleştirmede SoD yok; KLN-D17. |
| `sales.invoices.export` | + | · | · | · | · | · | · | · | · | · | · | · | · | + | + | · | KARARLI | SAT-D276 (1). |
| `sales.reports.read` | + | + | + | · | · | · | + | · | · | · | · | · | · | + | + | · | KARARLI | SAT-D143 (kart Sevkiyatçı +). |
| `sales.returns.read` | + | + | + | · | · | · | + | · | · | · | · | · | · | + | + | · | ÖNERİ | İade okuması. |
| `sales.returns.write` | + | + | + | · | · | · | · | · | · | · | · | · | · | · | · | · | ÖNERİ | İadeyi satış hazırlar. |
| `sales.returns.approve` | K | · | K | · | · | · | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Hazırlayan ≠ onaylayan. |
| `sales.returns.finalize` | + | · | · | · | · | · | · | · | · | · | · | · | · | + | + | · | ÖNERİ | Kesinleştirme belge/muhasebe tarafı (fatura emsali SAT-D202). |
| `sales.contracts.read` | + | + | + | · | · | · | · | · | · | · | · | · | · | + | + | · | ÖNERİ | Sözleşme okuması. |
| `sales.contracts.write` | + | + | + | · | · | · | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Sözleşmeyi satış hazırlar. |
| `sales.contracts.discount.approve` | K | · | K | · | · | · | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Hazırlayan ≠ onaylayan. |
| `sales.orders.quantity.write` | + | + | + | · | · | · | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Miktar revizyonu (SAT-D3 yeniden onay ister). |
| `sales.orders.header.write` | + | + | + | · | · | · | · | · | · | · | · | · | · | · | · | · | KARARLI | SAT-D144, SAT-D185. |
| `sales.orders.customer-acceptance.record` | + | + | + | · | · | · | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Müşteri kabulünü satış kaydeder. |

### Lojistik / Sevk / Kantar (22 izin)

| İzin | GM | SAT | SATM | ALM | ALMM | OPM | DEPO | KNT | UPL | UOP | KAL | FIN | FINM | MUH | MUHM | SYS | Durum | Gerekçe |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| `logistics.loading-instructions.create` | · | · | · | · | · | + | + | · | · | · | · | · | · | · | · | · | KARARLI | Kart: Sevkiyatçı +; ara dönem hücresi Operasyon Müdürü'ne geçer (ROL-D5). |
| `logistics.loading-instructions.read` | + | + | + | · | · | + | + | + | · | · | · | · | · | · | · | · | KISMEN | Kart: Sevkiyatçı + GM +; diğerleri ÖNERİ. |
| `logistics.loads.record` | · | · | · | · | · | + | + | · | · | · | · | · | · | · | · | · | KARARLI | Kart: Sevkiyatçı +; ara dönem hücresi Operasyon Müdürü'ne geçer (ROL-D5). |
| `logistics.shipments.record` | · | · | · | · | · | · | + | · | · | · | · | · | · | · | · | · | ÖNERİ | Sevk kaydı depo/sevk işidir. |
| `logistics.shipments.plan-excess.approve` | K | · | · | · | · | K | · | · | · | · | · | · | · | · | · | · | KARARLI | ROL-D5 plan üstü sevk; YOL-D18 4 saat. Sevki yapan onaylayamaz. |
| `logistics.deliveries.record` | · | · | · | · | · | · | + | · | · | · | · | · | · | · | · | · | ÖNERİ | Teslim kaydı. |
| `logistics.weighings.record` | · | · | · | · | · | · | + | + | · | + | · | · | · | · | · | · | KARARLI | ROL-D14: tartımı sevk/üretim sürecini hazırlayan girer; ayrı kantar rolü zorunlu değil. |
| `logistics.weighings.correct` | K | · | · | · | · | K | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Tartımı giren kendi tartımını düzeltmemeli; ROL-D14 onay Operasyon Müdürü. |
| `logistics.dispatch-notes.create` | · | · | · | · | · | · | + | · | · | · | · | · | · | · | · | · | ÖNERİ | İrsaliye taslağını sevk hazırlar. |
| `logistics.dispatch-notes.approve` | K | · | K | · | · | K | · | · | · | · | · | · | · | · | · | · | KARARLI | ROL-D14: irsaliye onayı Operasyon Müdürü'ne ve Satış Müdürü'ne düşebilir (biri onaylar); YOL-D18 4 saat; hazırlayan onaylayamaz. |
| `logistics.dispatch-notes.cancel` | + | · | · | · | · | + | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Onaylı irsaliye iptali müdür seviyesi. |
| `logistics.transfer-outgoing-documents.read` | + | · | · | · | · | + | + | + | · | · | · | · | · | · | · | · | ÖNERİ | Transfer çıkış belgeleri. |
| `logistics.transfer-departures.record` | · | · | · | · | · | · | + | · | · | · | · | · | · | · | · | · | ÖNERİ | Transfer çıkışı. |
| `logistics.loading-instructions.cancel` | + | · | · | · | · | + | + | · | · | · | · | · | · | · | · | · | ÖNERİ | Talimatı açan veya müdür iptal eder. |
| `logistics.customer-returns.read` | + | + | + | · | · | + | + | · | · | · | · | · | · | + | · | · | ÖNERİ | Müşteri iadesi okuması. |
| `logistics.customer-returns.request` | · | + | + | · | · | · | + | · | · | · | · | · | · | · | · | · | ÖNERİ | İade kabul talebi. |
| `logistics.customer-returns.decision` | K | · | K | · | · | K | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Talep açan karar veremez. |
| `logistics.weighing-differences.record` | · | · | · | · | · | · | + | + | · | + | · | · | · | · | · | · | KARARLI | ROL-D14: hazırlayan girer. |
| `logistics.weighing-differences.approve` | K | · | · | · | · | K | · | · | · | · | · | · | · | · | · | · | KARARLI | ROL-D14: tartım farkı onayı Operasyon Müdürü; YOL-D18 4 saat; kaydeden onaylayamaz. |
| `logistics.weighing-differences.read` | + | · | + | · | + | + | + | + | · | · | · | · | · | · | · | · | ÖNERİ | Tartım farkı okuması. |
| `logistics.operations-work.sales.read` | + | + | + | · | · | + | + | + | · | · | · | · | · | · | · | · | ÖNERİ | Operasyon iş listesi (satış). |
| `logistics.operations-work.purchase.read` | + | · | · | + | + | + | + | + | · | · | · | · | · | · | · | · | ÖNERİ | Operasyon iş listesi (alış). |

### Satınalma (22 izin)

| İzin | GM | SAT | SATM | ALM | ALMM | OPM | DEPO | KNT | UPL | UOP | KAL | FIN | FINM | MUH | MUHM | SYS | Durum | Gerekçe |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| `purchasing.orders.create` | + | + | · | + | + | · | · | · | · | · | · | · | · | · | · | · | KARARLI | ALS-D53, kart §4 (Satış Destek/Uzmanı alış siparişi girer), SAT-D188. |
| `purchasing.orders.read` | + | + | · | + | + | + | + | · | · | · | · | · | · | + | + | · | KARARLI | Kart + ALS-D73; Operasyon Müdürü ÖNERİ (mal kabul). Depo fiyat görmez (PRS-02). |
| `purchasing.orders.approve` | K | · | · | · | K | · | · | · | · | · | · | · | · | · | · | · | KARARLI | ALS-D3, ALS-D53; hazırlayan onaylayamaz. |
| `purchasing.goods-receipts.record` | · | · | · | · | · | · | + | · | · | · | · | · | · | · | · | · | ÖNERİ | Kart: deny-first, sorulmadı. Öneri: mal kabulü depo yapar. |
| `purchasing.requests.approve` | K | · | · | · | K | · | · | · | · | · | · | · | · | · | · | · | KARARLI | ALS-D2, ALS-D53. |
| `purchasing.requests.withdraw` | · | + | · | + | + | · | · | · | · | · | · | · | · | · | · | · | KARARLI | ALS-D54, ALS-D47 (talebi açan geri çeker). |
| `purchasing.orders.cancel` | + | · | · | · | + | · | · | · | · | · | · | · | · | · | · | · | KARARLI | ALS-D66. |
| `purchasing.orders.price.read` | + | + | · | + | + | · | · | · | · | · | · | · | · | + | + | · | KARARLI | ALS-D70; Depo/Sevk görmez; Satış Müdürü verilmez (EK11 yorumu). |
| `purchasing.orders.revise` | · | · | · | + | + | · | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Revizyonu hazırlayan; yeniden onay ister. |
| `purchasing.orders.close` | + | · | · | · | + | · | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Kapatma onaycılarda (ALS-D66 benzetmesi). |
| `purchasing.goods-receipts.approve-variance` | K | · | · | · | K | K | · | · | · | · | · | · | · | · | · | · | KARARLI | Mal kabul farkı. ROL-D36: OPM de onaylar; kabulü kaydeden onaylayamaz. |
| `purchasing.goods-receipts.approve-overdelivery` | K | · | · | · | K | K | · | · | · | · | · | · | · | · | · | · | KARARLI | Fazla teslim. ROL-D36: OPM de onaylar; kabulü kaydeden onaylayamaz. |
| `purchasing.future-allocation.release` | + | · | · | · | + | · | · | · | · | · | · | · | · | · | · | · | ÖNERİ | F017 ayırma bırakma. |
| `purchasing.supplier-returns.record` | · | · | · | + | + | · | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Tedarikçi iadesini satınalma hazırlar. |
| `purchasing.invoices.read` | + | · | · | + | + | · | · | · | · | · | · | · | · | + | + | · | ÖNERİ | Alış faturası okuması. |
| `purchasing.invoices.import` | · | · | · | · | · | · | · | · | · | · | · | · | · | + | · | · | ÖNERİ | Gelen faturayı muhasebe alır. |
| `purchasing.invoices.match` | · | · | · | · | · | · | · | · | · | · | · | · | · | + | + | · | ÖNERİ | Eşleştirme muhasebe işidir (satış emsali). |
| `purchasing.invoices.approve-variance` | K | · | · | · | · | · | · | · | · | · | · | · | · | · | K | · | KARARLI | ROL-D10: Muhasebe Müdürü onaylar; siparişi onaylayan Satınalma Müdürü onaylamaz. |
| `purchasing.invoices.finalize` | + | · | · | · | · | · | · | · | · | · | · | · | · | + | + | · | ÖNERİ | Kesinleştirme (SAT-D230 emsali). |
| `purchasing.unordered-commercial-review.decide` | · | · | · | · | + | · | · | · | · | · | · | · | · | · | · | · | ÖNERİ | ALS-D130: gerçek siparişsiz hammadde/ticari mal faturası ticari kontrolü; fiziksel kabul ödeme veya muhasebe onayı değildir. |
| `purchasing.unordered-service-control.decide` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | YOK | ALS-D133: ilgili bölümün bağımsız hizmet kabul kontrolü; gerçek kişi/şirket ataması insan kapısıdır. Otomatik rol önerisi veya grant yok. |
| `ai.email.send` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | ÖNERİ | AI-D55: yalnız kayda bağlı somut e-posta gönderiminin insan onayı; alıcı/konu/içerik/ekler bağlıdır. Critical değil; hiçbir role atanmaz. Gerçek hesap ve otomatik gönderim kapalı. |

### Muhasebe (18 izin)

| İzin | GM | SAT | SATM | ALM | ALMM | OPM | DEPO | KNT | UPL | UOP | KAL | FIN | FINM | MUH | MUHM | SYS | Durum | Gerekçe |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| `accounting.periods.read` | + | · | · | · | · | · | + | · | · | · | · | · | · | + | + | · | KARARLI | K4.5 (Sevkiyatçı +), SAT-D191, ROL-D8 (Muhasebe salt okur). |
| `accounting.periods.propose` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | + | · | KARARLI | SAT-D191; P6. |
| `accounting.periods.approve` | K | · | · | · | · | · | · | · | · | · | · | · | · | · | K | · | KARARLI | SAT-D191; P6. Yeniden açma ROL-D12 ile ayrı izin olacak (ad henüz kayıtlı değil), yalnız GM. |
| `accounting.periods.close` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | + | · | KARARLI | SAT-D191. Kapatan ile kilidi kaldıran ayrı yetki (GOREV_AYRILIGI_ONAY). |
| `accounting.journals.read` | + | · | · | · | · | · | · | · | · | · | · | · | · | + | + | · | KARARLI | SAT-D191, ROL-D8 (Muhasebe salt okur). |
| `accounting.posting-queues.read` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | + | · | KARARLI | SAT-D191; K4.5. |
| `accounting.normal-journal.draft.create` | · | · | · | · | · | · | · | · | · | · | · | · | · | + | + | · | ÖNERİ | Fiş taslağı; Muhasebe accounting yazması kartta '?' (soru). |
| `accounting.normal-journal.draft.approve` | K | · | · | · | · | · | · | · | · | · | · | · | · | · | K | · | ÖNERİ | Hazırlayan ≠ onaylayan; KLN-D17. |
| `accounting.journal.reverse.propose` | · | · | · | · | · | · | · | · | · | · | · | · | · | + | + | · | ÖNERİ | Ters kayıt önerisi. |
| `accounting.journal.reverse.approve` | K | · | · | · | · | · | · | · | · | · | · | · | · | · | K | · | ÖNERİ | Öneren onaylayamaz. |
| `accounting.approved-source-catalog.prepare` | · | · | · | · | · | · | · | · | · | · | · | · | · | + | + | · | ÖNERİ | Kaynak kataloğu hazırlığı. |
| `accounting.approved-source-catalog.activate` | K | · | · | · | · | · | · | · | · | · | · | · | · | · | K | · | ÖNERİ | Hazırlayan ≠ etkinleştiren. |
| `accounting.posting-mappings.read` | + | · | · | · | · | · | · | · | · | · | · | · | · | + | + | · | ÖNERİ | Hesap eşleme okuması. |
| `accounting.posting-mappings.prepare` | · | · | · | · | · | · | · | · | · | · | · | · | · | + | + | · | KISMEN | FNS-D151: eşleme tablosunu Muhasebe (MUH) hazırlar; MUHM hücresi öneri uzantısı. Hazırlayan etkinleştiremez. |
| `accounting.fiscal-classifications.manage` | · | · | · | · | · | · | · | · | · | · | · | · | · | + | + | · | ÖNERİ | ROL-D26/ALS-D132: kesinleşmemiş mali kullanım miktar payları; fiş onayı ve eşleme yayımı vermez. |
| `accounting.posting-mappings.activate` | K | · | · | · | · | · | · | · | · | · | · | · | · | · | K | · | KARARLI | FNS-D151: Muhasebe Müdürü (MUHM) etkinleştirir, GM yedek (ROL-D3); hazırlayan etkinleştiremez. |
| `accounting.account-plan.read` | + | · | · | · | · | · | · | · | · | · | · | + | + | + | + | · | ÖNERİ | Hesap planı okuması. |
| `accounting.periods.reopen` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | KARARLI | ROL-D12: dönem yeniden açma ayrı izin, yalnız GM (§3.1 akış 48'in kayıtlı adı). ROL-D24 kapsamında değil; tren-2'de kayıtlı bulunduğu için v1.4'te eklendi. |

### Ayarlar (43 izin)

| İzin | GM | SAT | SATM | ALM | ALMM | OPM | DEPO | KNT | UPL | UOP | KAL | FIN | FINM | MUH | MUHM | SYS | Durum | Gerekçe |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| `settings.sales-discount-limits.manage` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | · | + | KARARLI | ROL-D19 sonucu (Y-02): GM + Sistem Yöneticisi; Satış Müdürü almaz (SAT-D65). |
| `settings.tax-master.manage` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | + | · | KARARLI | SAT-D145, SAT-D188. |
| `settings.sales-delivery-tolerances.manage` | + | · | + | · | · | · | · | · | · | · | · | · | · | · | · | · | KARARLI | SAT-D189 (teslim toleransı). |
| `settings.sales-approval-thresholds.manage` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | · | + | KARARLI | ROL-D19: GM + Sistem Yöneticisi. |
| `settings.sales-quote-policies.manage` | + | · | + | · | · | · | · | · | · | · | · | · | · | · | · | · | KARARLI | SAT-D189 (teklif geçerlilik, kayıp nedenleri). |
| `settings.purchase-invoice-variance-policies.manage` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | + | · | ÖNERİ | Alış fatura farkı politikası. |
| `settings.warehouse-transfer-scale.manage` | + | · | · | · | · | + | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Depo transfer kantar ayarı Operasyon Müdürü. |
| `settings.einvoice-scenarios.manage` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | + | · | ÖNERİ | e-Fatura senaryoları muhasebe ayarıdır. |
| `settings.unit-conversion-policies.manage` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | · | + | ÖNERİ | Birim çevrim politikası (formül etkisi; dikkat). |
| `settings.unit-profiles.manage` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | · | + | ÖNERİ | Birim profilleri. |
| `settings.money-profiles.manage` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | + | + | ÖNERİ | Para profili muhasebe ayarıdır. |
| `settings.login-rate-limit.manage` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | + | ÖNERİ | Sistem yönetimi (SAT-D190: GM almaz). |
| `settings.work-center-capacities.manage` | + | · | · | · | · | + | · | · | + | · | · | · | · | · | · | · | ÖNERİ | Kapasite planlama ayarı. |
| `settings.bank-csv-mappings.manage` | · | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | ÖNERİ | Banka ekstresi eşlemesi finans ayarıdır. |
| `settings.segregation-of-duties.manage` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | + | ÖNERİ | Sistem yönetimi; KIM-D39 gevşetme yalnız tek kullanıcıda. |
| `settings.sales-contract-discount-limit.manage` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | · | + | KARARLI | ROL-D19: GM + Sistem Yöneticisi. |
| `settings.collateral-types.manage` | · | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | ÖNERİ | Teminat türleri finans ayarıdır. |
| `settings.finance-opening-period.manage` | · | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | ÖNERİ | Finans açılış dönemi. |
| `settings.manufacturing-scrap-cost.manage` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | + | · | ÖNERİ | Hurda maliyeti muhasebe politikasıdır. |
| `settings.notification-retention.manage` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | + | ÖNERİ | Saklama ayarı sistem yönetimidir. |
| `settings.document-number-series.manage` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | + | + | ÖNERİ | Belge numara serileri. |
| `settings.reference-lists.manage` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | · | + | ÖNERİ | Genel referans listeleri. |
| `settings.production-reference-lists.manage` | · | · | · | · | · | · | · | · | + | · | · | · | · | · | · | + | ÖNERİ | Üretim referans listeleri. |
| `settings.exchange-rates.read` | + | + | + | + | + | · | · | · | · | · | · | + | + | + | + | · | KISMEN | SAT-D199 sekiz persona; Satınalma ve |
| `settings.exchange-rates.correct` | + | · | · | · | · | · | · | · | · | · | · | · | · | + | + | · | KARARLI | SAT-D169, SAT-D188. |
| `settings.exchange-rates.import` | + | · | · | · | · | · | · | · | · | · | · | · | · | + | + | · | KARARLI | SAT-D205. |
| `settings.exchange-rates.half-day.mark` | + | · | · | · | · | · | · | · | · | · | · | · | · | + | + | · | KARARLI | SAT-D198. |
| `settings.manufacturing-parameter-profiles.read` | + | · | · | · | · | + | · | · | + | + | · | · | · | · | · | · | ÖNERİ | Üretim profili okuması. |
| `settings.policies.prepare` | · | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | ÖNERİ | Finans onay matrisleri vb. politika taslağı. |
| `settings.policies.approve` | K | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Hazırlayan ≠ onaylayan. |
| `settings.policies.publish` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Onaylı politikayı yayımlama. |
| `settings.policies.publish-critical` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | + | KARARLI | ROL-D22: Sistem Yöneticisi. |
| `settings.manufacturing-parameter-profiles.prepare` | · | · | · | · | · | · | · | · | + | · | · | · | · | · | · | · | ÖNERİ | Profili planlama hazırlar. |
| `settings.manufacturing-parameter-profiles.approve` | K | · | · | · | · | K | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Hazırlayan ≠ onaylayan; ROL-D5. |
| `settings.manufacturing-parameter-profiles.publish` | + | · | · | · | · | + | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Onaylı profili yayımlama. |
| `settings.manufacturing-tolerance-profiles.read` | + | · | · | · | · | + | · | · | + | + | · | · | · | · | · | · | ÖNERİ | Üretim profili okuması. |
| `settings.manufacturing-tolerance-profiles.prepare` | · | · | · | · | · | · | · | · | + | · | · | · | · | · | · | · | ÖNERİ | Profili planlama hazırlar. |
| `settings.manufacturing-tolerance-profiles.approve` | K | · | · | · | · | K | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Hazırlayan ≠ onaylayan; ROL-D5. |
| `settings.manufacturing-tolerance-profiles.publish` | + | · | · | · | · | + | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Onaylı profili yayımlama. |
| `settings.work-approval-duration.manage` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | · | + | ÖNERİ | YOL-D18 onay süre değerleri Ayarlar parametresidir; ROL-D19 onay eşiklerindeki dağılımla aynı öneri: GM + Sistem Yöneticisi. İş onayı değil, sistem ayarıdır. |
| `settings.ai-gateway.manage` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | + | ÖNERİ | ROL-D24; AI-D24/AI-D30 ağ geçidi politikası. Bütçe değeri ayrı insan kararı (YOL-D43); AI-D81 koşullarıyla AI 1 Ocak 2027'de açık başlar (AI-D92); canlıda açma insan kapısı (AI-D6). |
| `settings.legal-deadline-calendar.manage` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | + | · | ÖNERİ | ROL-D24; YOL-D4 (c) yasal süre takvimi sürümleri. |
| `settings.legal-deadlines.read` | + | · | · | · | · | · | · | · | · | · | · | · | + | + | + | · | ÖNERİ | ROL-D24; Work görünümündeki yasal süre sayaçları. |

### Belgeler (10 izin)

| İzin | GM | SAT | SATM | ALM | ALMM | OPM | DEPO | KNT | UPL | UOP | KAL | FIN | FINM | MUH | MUHM | SYS | Durum | Gerekçe |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| `documents.files.read` | + | + | + | + | + | + | + | + | + | + | + | + | + | + | + | + | ÖNERİ | Kayda bağlı dosya okuması; kayıt yetkisiyle birlikte geçerli. |
| `documents.files.upload` | · | + | + | + | + | + | + | + | + | + | · | + | + | + | + | · | ÖNERİ | İş kaydına belge ekleme. |
| `documents.files.link` | · | + | + | + | + | + | + | + | + | + | · | + | + | + | + | · | ÖNERİ | Belgeyi kayda bağlama. |
| `documents.company-branding.manage` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | · | + | ÖNERİ | Şirket logo/antet (OPEN-019). |
| `documents.templates.sales.prepare` | · | · | + | · | · | · | · | · | · | · | · | · | · | · | · | · | ÖNERİ | Satış şablonu hazırlığı. |
| `documents.templates.sales.publish` | K | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | ÖNERİ | OPEN-019 onay rolü açık; hazırlayan ≠ yayımlayan. |
| `documents.templates.inventory.prepare` | · | · | · | · | · | · | + | · | · | · | · | · | · | · | · | · | ÖNERİ | Stok şablonu. |
| `documents.templates.inventory.publish` | K | · | · | · | · | K | · | · | · | · | · | · | · | · | · | · | ÖNERİ | OPEN-019; hazırlayan ≠ yayımlayan. |
| `documents.templates.logistics.prepare` | · | · | · | · | · | · | + | · | · | · | · | · | · | · | · | · | ÖNERİ | Lojistik şablonu. |
| `documents.templates.logistics.publish` | K | · | · | · | · | K | · | · | · | · | · | · | · | · | · | · | ÖNERİ | OPEN-019; hazırlayan ≠ yayımlayan. |

### Platform (1 izin)

| İzin | GM | SAT | SATM | ALM | ALMM | OPM | DEPO | KNT | UPL | UOP | KAL | FIN | FINM | MUH | MUHM | SYS | Durum | Gerekçe |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| `platform.security-events.read` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | IK | IK | Critical. Aday: Sistem Yöneticisi. |

### Work (6 izin)

| İzin | GM | SAT | SATM | ALM | ALMM | OPM | DEPO | KNT | UPL | UOP | KAL | FIN | FINM | MUH | MUHM | SYS | Durum | Gerekçe |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| `work.notes.write` | + | + | + | + | + | + | + | + | + | + | + | + | + | + | + | · | ÖNERİ | AI-D23/YOL-D19/YOL-D26: kayda bağlı not; okuma kontrolü kaydın sahip modülündedir, not yetki genişletmez. Sistem Yöneticisi iş kaydı taşımaz (ROL-D6). Kalite pasif (ROL-D20). |
| `work.tasks.assign` | + | · | + | · | + | + | · | · | · | · | · | · | + | · | + | · | ÖNERİ | AI-D23: görev atama; öneri yalnız müdürler + GM (görev bir başkasının iş listesini belirler). Kişi listesi bu izin veya work.notes.write ister (plan D7). |
| `work.tasks.complete` | + | + | + | + | + | + | + | + | + | + | + | + | + | + | + | · | ÖNERİ | AI-D23: yalnız kendisine atanan görevi tamamlar (kural Work alanında). Sistem Yöneticisi iş kaydı taşımadığı için önerilmez (ROL-D6); Kalite pasif (ROL-D20). |
| `work.assistant-memory.oversee` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | + | ÖNERİ | ROL-D24; AI-D30/AI-D39: hafıza ve zamanlı görev gözetimi; her görüntüleme ve kapatma denetime yazılır, kullanıcıya bildirilmez. Hafıza AI-D50 metni onaylanana kadar kapalı. |
| `work.approvals.escalate` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | ÖNERİ | ROL-D24: yalnız rol taslağı önerisi; hiçbir role/seed veya kişiye atanmaz. |
| `work.delegations.manage` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | · | + | ÖNERİ | ROL-D27: şirket vekâlet yönetimi için GM ve Sistem Yöneticisi önerisi; onay yetkisi vermez, hiçbir role/seed veya kişiye atanmaz. Kendi vekâleti için ayrıca bu izin aranmaz. |

### AI (5 izin)

| İzin | GM | SAT | SATM | ALM | ALMM | OPM | DEPO | KNT | UPL | UOP | KAL | FIN | FINM | MUH | MUHM | SYS | Durum | Gerekçe |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| `ai.panel.use` | + | + | + | + | + | + | + | + | + | + | + | + | + | + | + | + | KARARLI | ROL-D16: başlangıçta bütün kullanıcı rollerine önerilir (AI-D8'in yerine); AI-D1/AI-D6 sürer, grant insan kapısı. |
| `ai.decisions.read` | + | + | + | + | + | + | + | + | + | + | + | + | + | + | + | + | KARARLI | AI-D36: bütün kullanıcı rollerine (ROL-D16 ile tutarlı); kişi adları dizinde maskelenir (AI-D34); AI-D81 koşullarıyla AI 1 Ocak 2027'de açık başlar (AI-D92); canlıda açma insan kapısı (AI-D6); grant insan kapısı. |
| `ai.knowledge.approve` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | + | ÖNERİ | ROL-D24; bilgi paketi sürüm onayı. Kayıtta Critical değil; Critical işareti insan kapısı. |
| `ai.document-drafts.prepare` | · | + | · | + | · | · | · | · | · | · | · | · | · | + | · | · | ÖNERİ | ROL-D24; `ai.panel.use` ve belge türünün sahip modül izni ayrıca gerekir; taslak kayıt yaratmaz. |
| `ai.document-drafts.supplier-confirmation` | · | · | · | · | + | · | · | · | · | · | · | · | · | · | · | · | ÖNERİ | ROL-D24; `ai.panel.use` + `ai.document-drafts.prepare` ayrıca gerekir; taslak kayıt yaratmaz. |

### Raporlama (3 izin)

| İzin | GM | SAT | SATM | ALM | ALMM | OPM | DEPO | KNT | UPL | UOP | KAL | FIN | FINM | MUH | MUHM | SYS | Durum | Gerekçe |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| `reporting.export` | + | · | + | · | + | + | · | · | · | · | · | · | + | · | + | · | ÖNERİ | ROL-D24 ("bütün müdür rolleri + GM"); raporun kendi okuma izni ayrıca gerekir; her dışa aktarma kayıt ve denetim üretir. |
| `reporting.auditor-package.export` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | + | · | ÖNERİ | ROL-D24; YOL-D13/ROL-D13: denetçiye sistem erişimi yok, paket dışa aktarılır. |
| `reporting.intercompany.read` | + | · | · | · | · | · | · | · | · | · | · | · | · | · | + | + | KARARLI | ROL-D15, ROL-D24: grup içi döküm GM + SYS + MUHM. |

### Finans — tren-8 envanter kayıtları (8 izin)

Kayıtlı izinlerin eşlik tablosuna eklenmesidir. v1.4.6'da sekiz satırın rol taslağı Sinan'ın kararından işlendi (Issue #1189 SINAN-CEVAP 7657376509 md.8 ve 7657448424 md.1); bu grant değildir, grant insan kapısıdır. Kayıtlı izin sayısı 327, Critical 17 değişmez.

| İzin | GM | SAT | SATM | ALM | ALMM | OPM | DEPO | KNT | UPL | UOP | KAL | FIN | FINM | MUH | MUHM | SYS | Durum | Gerekçe |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| `finance.customer-instrument.endorse` | · | · | · | · | · | · | · | · | · | · | · | + | + | · | · | · | KARARLI | ROL-D52 (SINAN-CEVAP 7657448424 md.1 (Issue #1189, 12 Aralık 2026; mevcut müşteri çeki düzeni): Finans ve Finans Müdürü. Rol taslağı kararıdır; grant insan kapısıdır ve Sinan'ın ilk atama paketine ayrıca açık onayını ister.) |
| `finance.given-instrument.read` | + | · | · | · | · | · | · | · | · | · | · | + | + | · | + | · | KARARLI | ROL-D52 (SINAN-CEVAP 7657448424 md.1 (Issue #1189, 12 Aralık 2026; mevcut müşteri çeki düzeni): Finans ve Finans Müdürü; görme yetkisi GM ve Muhasebe Müdürüne de verilir. Rol taslağı kararıdır; grant insan kapısıdır ve Sinan'ın ilk atama paketine ayrıca açık onayını ister.) |
| `finance.given-instrument.amount.read` | + | · | · | · | · | · | · | · | · | · | · | + | + | · | + | · | KARARLI | ROL-D52 (SINAN-CEVAP 7657448424 md.1 (Issue #1189, 12 Aralık 2026; mevcut müşteri çeki düzeni): Finans ve Finans Müdürü; tutar görme yetkisi GM ve Muhasebe Müdürüne de verilir. Rol taslağı kararıdır; grant insan kapısıdır ve Sinan'ın ilk atama paketine ayrıca açık onayını ister.) |
| `finance.given-instrument.issue` | · | · | · | · | · | · | · | · | · | · | · | + | + | · | · | · | KARARLI | ROL-D52 (SINAN-CEVAP 7657448424 md.1 (Issue #1189, 12 Aralık 2026; mevcut müşteri çeki düzeni): Finans ve Finans Müdürü. Rol taslağı kararıdır; grant insan kapısıdır ve Sinan'ın ilk atama paketine ayrıca açık onayını ister.) |
| `finance.given-instrument.pay` | · | · | · | · | · | · | · | · | · | · | · | + | + | · | · | · | KARARLI | ROL-D52 (SINAN-CEVAP 7657448424 md.1 (Issue #1189, 12 Aralık 2026; mevcut müşteri çeki düzeni): Finans ve Finans Müdürü. Rol taslağı kararıdır; grant insan kapısıdır ve Sinan'ın ilk atama paketine ayrıca açık onayını ister.) |
| `finance.given-instrument.status.change` | · | · | · | · | · | · | · | · | · | · | · | + | + | · | · | · | KARARLI | ROL-D52 (SINAN-CEVAP 7657448424 md.1 (Issue #1189, 12 Aralık 2026; mevcut müşteri çeki düzeni): Finans ve Finans Müdürü. Rol taslağı kararıdır; grant insan kapısıdır ve Sinan'ın ilk atama paketine ayrıca açık onayını ister.) |
| `finance.party-offsets.propose` | · | · | · | · | · | · | · | · | · | · | · | + | · | · | · | · | KARARLI | ROL-D51 (SINAN-CEVAP 7657376509 md.8 (Issue #1189, 12 Aralık 2026; FX-F1/FX-F3): Finans personeli önerir; hazırlayan ile onaylayan aynı kişi olamaz (servis zorlar). Rol taslağı kararıdır; grant insan kapısıdır ve Sinan'ın ilk atama paketine ayrıca açık onayını ister.) |
| `finance.party-offsets.approve` | K | · | · | · | · | · | · | · | · | · | · | · | K | · | · | · | KARARLI | ROL-D51 (SINAN-CEVAP 7657376509 md.8 (Issue #1189, 12 Aralık 2026; FX-F1/FX-F3): Finans Müdürü onaylar, GM onaylarda üst yedektir (ROL-D35); hazırlayan onaylayamaz (servis zorlar). Rol taslağı kararıdır; grant insan kapısıdır ve Sinan'ın ilk atama paketine ayrıca açık onayını ister.) |

### İP-15 envanter kayıtları (7 izin)

İP-15 (#1471–#1500) kayıtlı izinlerinin eşlik tablosuna eklenmesidir (#1472 dersi). Hiçbir role öneri yazılmadı: hangi
role verileceği insan kararıdır ve grant insan kapısıdır. `finance.manual-receipt.approve` satırı #1472'den gelir (kanonik
metin orada). Kayıtlı izin sayısı 335, Critical 17.

| İzin | GM | SAT | SATM | ALM | ALMM | OPM | DEPO | KNT | UPL | UOP | KAL | FIN | FINM | MUH | MUHM | SYS | Durum | Gerekçe |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| `finance.expense-claims.manage` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | YOK | İP-15 / FNS-D142 (Sinan #1189 7874130749, Finans çalışan adına girer; ASSUMPTION-IP15-EC-1 adı). Kayıtlıdır, kimseye grant edilmez; hangi role önerileceği insan kararıdır (NEEDS-SINAN). |
| `finance.expense-claims.submit-own` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | YOK | İP-15 / FNS-D142: kendi masraf beyanını girme (ASSUMPTION-IP15-EC-1 adı). Kayıtlıdır, kimseye grant edilmez; hangi role önerileceği insan kararıdır (NEEDS-SINAN). |
| `organization.employees.manage` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | YOK | İP-15 / FNS-D142 (Sinan #1189 7874130749): sade çalışan listesi. Kayıtlıdır, kimseye grant edilmez; hangi role önerileceği insan kararıdır (NEEDS-SINAN). |
| `organization.fixed-assets.manage` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | YOK | İP-15 / FNS-D146: basit demirbaş kartı. Kayıtlıdır, kimseye grant edilmez; hangi role önerileceği insan kararıdır (NEEDS-SINAN). |
| `settings.cost-centers.manage` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | YOK | İP-15 / FNS-D145: masraf merkezi (bölüm ve hat). Kayıtlıdır, kimseye grant edilmez; hangi role önerileceği insan kararıdır (NEEDS-SINAN). |
| `settings.fixed-asset-classes.manage` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | YOK | İP-15 / FNS-D146: demirbaş sınıfı listesi (kod = Mikro grup kodu). Kayıtlıdır, kimseye grant edilmez; hangi role önerileceği insan kararıdır (NEEDS-SINAN). |
| `finance.expense-claims.approve` | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | · | YOK | İP-15 / FNS-D142 (Sinan #1189 7874130749, ad karardaki gibi): masraf beyanı onayı; ikinci adım ve adım rolleri Ayarlar onay matrisinden. Kayıtlıdır, kimseye grant edilmez; hangi role önerileceği insan kararıdır (NEEDS-SINAN). |

### 2.4 v1.4 eklemeleri (ROL-D24, ROL-D25; öneri, atama insan kapısı)

Bu hücreler **öneri; atama insan kapısı**dır: hiçbir role, seed'e veya kişiye atanmaz, Critical sınıfı değiştirilmez.
Adlar tren-2 `ErpPermissions.cs` ile doğrulandı; hepsi kayıtta şirket geneli ve Critical değildir.

#### 2.4.1 Kayıtlı izinler (15)

v1.4.1'de bu 15 satır CSV'ye ve §2.3'teki modül tablolarına işlendi (Ayarlar 3, AI 3, Work 1, Finans 3, Stok 1, Muhasebe 1,
yeni Raporlama bölümü 3); hücreler ve gerekçeler orada. Adlar: `settings.ai-gateway.manage`, `ai.knowledge.approve`,
`work.assistant-memory.oversee`, `finance.bank-statements.match`, `finance.bank-statements.import`,
`finance.bank-statements.read`, `reporting.export`, `reporting.auditor-package.export`, `reporting.intercompany.read`,
`inventory.average-cost.read`, `settings.legal-deadline-calendar.manage`, `settings.legal-deadlines.read`,
`ai.document-drafts.prepare`, `ai.document-drafts.supplier-confirmation`, `accounting.periods.reopen`.

v1.4 farkı rol başına (eklenen `+` sayısı): GM 7 · SAT 1 · SATM 2 · ALM 1 · ALMM 2 · OPM 1 · FIN 3 · FINM 3 · MUH 2 · MUHM 6 · SYS 4; DEPO, KNT, UPL, UOP, KAL 0.

#### 2.4.2 Beş adın kaynak/CSV eşliği düzeltildi

`work.approvals.escalate`, `finance.treasury-balance.read`, `counterparty.party-ibans.read`,
`counterparty.party-ibans.manage`, `counterparty.parties.group-company-link.update` kaynakta zaten kayıtlıdır.
ROL-D24 önerileri §2.3 ve CSV'ye işlendi; yeni permission, Critical veya grant üretilmedi.

## 3. Onay izinleri

### 3.1 64 onay akışı — önerilen onaylayan

Akış numaraları ve izinler iç envanter §4'tendir. "Doğrulanmadı" = uç bloğunda izin sabiti görülmedi. **Sistem
Yöneticisi hiçbir iş onayı vermez (ROL-D6).** Önerilen onaycı yoksa ya da hazırlayanla aynı kişiyse onay ilgili modül
müdürüne ve GM'ye düşer; ikisi de yoksa sahipsiz onay olarak yükselir (ROL-D3, YOL-D17). Süre sınıfı YOL-D18: 4 saat =
irsaliye, plan üstü sevk, tartım farkı, üretim planı; diğerleri 2 iş günü. Vekil aynı izne sahip modül müdürüdür,
zincirleme devredilmez, Sistem Yöneticisi vekil olamaz (YOL-D17, ROL-D4).

🔴 = açık görev ayrılığı riski veya doğrulanmamış hazırlayan ≠ onaylayan kuralı; 🟡 = **kabul edildi (ROL-Dx)** (§3.2).

| # | Akış | Onay izni | Hazırlayan | Önerilen onaylayan | Süre | Not |
|---|---|---|---|---|---|---|
| 1 | Sipariş taslağı iç onayı | `sales.orders.approve` | SAT, SATM, GM | SATM, GM | 2 iş günü | KARARLI (SAT-D6). P6 kayıtta. |
| 2 | Taban fiyat altı istisnası | `sales.orders.price-floor-exception.approve` | SAT | SATM, GM | 2 iş günü | KARARLI (SAT-D1). 🔴 SATM'nin kendi açtığı taslakta kayıt kuralı doğrulanmadı. |
| 3 | İskonto istisnası | `sales.orders.discount-exception.approve` | SAT | SATM; kendi limitini aşanı GM | 2 iş günü | KARARLI (SAT-D37/D67). |
| 4 | Fazla teslim | `sales.orders.over-delivery.approve` | DEPO (sevk) | SAT (K), SATM, GM | 2 iş günü | KARARLI (SAT-D168). SAT-D216 kendi sevki/talebi yasak, SAT-D222. |
| 5 | Risk istisnası | `sales.orders.risk-exception.approve` | SAT, SATM, DEPO | SAT (K), SATM, GM | 2 iş günü | KARARLI (SAT-D153). 🟡 kabul edildi (SAT-D153): aynı rol talep eder ve onaylar, ayrım kayıt kuralıyla. |
| 6 | Kalan miktar değişikliği | doğrulanmadı | SAT | ÖNERİ: SATM, GM | 2 iş günü | İzin adı teknik doğrulama ister. |
| 7 | Satış talebi | `sales.requests.approve` | SAT | SATM, GM | 2 iş günü | ÖNERİ. |
| 8 | Süresi dolmuş tekliften sipariş | `sales.quotes.expired-conversion.approve` | SAT | SATM, GM | 2 iş günü | KARARLI (SAT-D24/D44). 🔴 SAT-D44 bilinçli istisna: hazırlayan da onaylayabilir. |
| 9 | Satış faturası | `sales.invoices.approve` | MUH | MUH (başka kişi), MUHM, GM | 2 iş günü | KARARLI (SAT-D88/D204; `CK_Invoices_MakerChecker`). |
| 10 | Müşteri iadesi (satış) | `sales.returns.approve` | SAT | SATM, GM | 2 iş günü | ÖNERİ. |
| 11 | Sözleşme iskontosu | `sales.contracts.discount.approve` | SAT, SATM | SATM, GM | 2 iş günü | ÖNERİ; hazırlayan onaylayamaz (doğrulanmadı 🔴). |
| 12 | Fason hizmet faturası | doğrulanmadı (servis `sales.invoices.write/read` kullanıyor) | MUH | ÖNERİ: MUHM, GM | 2 iş günü | 🔴 ayrı onay izni görülmedi. |
| 13 | Alış talebi | `purchasing.requests.approve` | ALM, SAT | ALMM, GM | 2 iş günü | KARARLI (ALS-D2). |
| 14 | Alış siparişi | `purchasing.orders.approve` | ALM, SAT | ALMM, GM | 2 iş günü | KARARLI (ALS-D3). |
| 15 | Mal kabul partisi | `purchasing.goods-receipts.approve-variance` / `-overdelivery` (eşleme doğrulanmadı) | DEPO | ALMM, OPM, GM | 2 iş günü | KARARLI (ROL-D36: OPM de onaylar). Kabulü kaydeden onaylayamaz. |
| 16 | Gelen fatura farkı | `purchasing.invoices.approve-variance` | MUH | MUHM, GM | 2 iş günü | KARARLI (ROL-D10); Satınalma Müdürü onaylamaz. |
| 17 | Tedarikçi iadesi maliyet istisnası | doğrulanmadı | ALM | ÖNERİ: MUHM, GM | 2 iş günü | SAT-D454 "farklı kişi onayı". |
| 18 | Hizmet siparişi | doğrulanmadı (servis `purchasing.orders.approve` kullanıyor) | ALM | ALMM, GM | 2 iş günü | ÖNERİ. |
| 19 | Sayım farkı | `inventory.stock-count.approve` | DEPO | OPM, GM | 2 iş günü | KARARLI (ROL-D5). Sayımı giren onaylayamaz. |
| 20 | Hurda | `inventory.stock-scrap.approve` | DEPO, UOP | OPM, GM | 2 iş günü | KARARLI (ROL-D5); Kalite pasif (ROL-D20). |
| 21 | Transfer fazlası | `inventory.stock-transfer.overage-approve` | DEPO | OPM, GM | 2 iş günü | KARARLI (ROL-D5). |
| 22 | Transfer kaybı | `inventory.stock-transfer.loss-approve` | DEPO | OPM, GM | 2 iş günü | KARARLI (ROL-D5). |
| 23 | Açılış maliyeti | `inventory.opening-cost.approve` | MUH | MUHM, GM | 2 iş günü | KARARLI (ROL-D41). |
| 24 | İrsaliye onayı | `logistics.dispatch-notes.approve` | DEPO | OPM veya SATM; GM yedek | **4 saat** | KARARLI (ROL-D14). 🔴 Hazırlayan ≠ onaylayan kodda doğrulanmadı; Satış Müdürü kendi siparişinin irsaliyesini onaylayabilir (SoD-18). |
| 25 | Plan üstü sevk | `logistics.shipments.plan-excess.approve` | DEPO | OPM, GM | **4 saat** | KARARLI (ROL-D5). |
| 26 | Tartım farkı | `logistics.weighing-differences.approve` | DEPO, UOP, KNT (hazırlayan) | OPM, GM | **4 saat** | KARARLI (ROL-D14). 🟡 kabul edildi (ROL-D14): tartımı hazırlayan girer; onay OPM. |
| 27 | Müşteri iadesi kabul kararı | `logistics.customer-returns.decision` | SAT, DEPO | SATM, OPM, GM | 2 iş günü | ÖNERİ. |
| 28 | Üretim planı | `manufacturing.plans.approve` | UPL | OPM, GM | **4 saat** | KARARLI (URT-D2, ROL-D5). |
| 29 | Resmî fatura içe aktarma partisi | `finance.official-invoice-import.approve` | FIN, MUH | FINM, GM | 2 iş günü | ÖNERİ. |
| 30 | Resmî satış faturası | `finance.official-sales-invoices.approve` | FIN | FINM, GM | 2 iş günü | ÖNERİ (SAT-D196/D197 deseni). |
| 31 | Elle banka ödemesi | `finance.manual-bank-payment.approve` | FIN | FINM, GM | 2 iş günü | ÖNERİ. 🔴 Banka hesabı/IBAN öneren kişi ödeme onaylamamalı (SoD-08). |
| 32 | Banka ödemesi ters kaydı | `finance.manual-bank-payment.reverse.approve` | FIN | FINM, GM | 2 iş günü | ÖNERİ. |
| 33 | Tahsilat ters kaydı | `finance.manual-receipt.reverse.approve` | FIN | FINM, GM | 2 iş günü | ÖNERİ. |
| 34 | Masraf ödemesi | `finance.expense-payment.approve` | FIN | FINM, GM | 2 iş günü | ÖNERİ. |
| 35 | Banka hesabı | `finance.bank-account.approve` **(Critical)** | FIN (Critical aday) | FINM (Critical aday) | 2 iş günü | IK; ROL-D44: rol paketine girer. |
| 36 | IBAN değişikliği | doğrulanmadı (servis `finance.bank-account.propose/approve` kullanıyor; Critical) | FIN | FINM (IK) | 2 iş günü | 🔴 SoD-08. |
| 37 | Kasa hesabı | `finance.cash-account.approve` **(Critical)** | FIN | FINM (IK) | 2 iş günü | IK. |
| 38 | Kasa pasifleştirme | `finance.cash-account.passivation.approve` **(Critical)** | FIN | FINM (IK) | 2 iş günü | IK. |
| 39 | Kasa yeniden etkinleştirme | `finance.cash-account.reactivation.approve` **(Critical)** | FIN | FINM (IK) | 2 iş günü | IK. |
| 40 | Cari kredi limiti | `finance.credit-limits.approve` **(Critical)** | FIN | FINM veya GM (IK) | 2 iş günü | IK. |
| 41 | Kredi hesabı | `finance.credits.approve` **(Critical)** | FIN | FINM veya GM (IK) | 2 iş günü | IK. |
| 42 | Banka kredi limiti | doğrulanmadı | FIN | ÖNERİ: FINM, GM | 2 iş günü | İzin adı teknik doğrulama ister. |
| 43 | Kredi hareketi | doğrulanmadı (servis `finance.credits.propose/approve` kullanıyor; Critical) | FIN | FINM veya GM (IK) | 2 iş günü | — |
| 44 | Açılış bakiyesi | `finance.opening-balances.approve` | FIN | FINM, GM | 2 iş günü | KARARLI (ROL-D41). |
| 45 | Açılış bakiyesi ters kaydı | doğrulanmadı (servisteki dizge kayıtlı izin listesinde yok) | FIN | ÖNERİ: FINM, GM | 2 iş günü | 🔴 teknik doğrulama. |
| 46 | Döviz bozdurma defter değeri | doğrulanmadı (servis `accounting.normal-journal.draft.approve` kullanıyor) | FIN | ÖNERİ: MUHM, GM | 2 iş günü | — |
| 47 | Muhasebe dönem onayı | `accounting.periods.approve` | MUHM | MUHM (başka kişi), GM | 2 iş günü | KARARLI (SAT-D191; P6). Tek Muhasebe Müdürü varsa onaycı GM (ROL-D3). |
| 48 | Dönem yeniden açma | `accounting.periods.reopen` (ROL-D12; kaynakta kayıtlı; gerçek komut kontrolü ayrıca doğrulanır) | MUHM | yalnız GM | 2 iş günü | KARARLI (ROL-D12). İzin adı kaynakta kayıtlıdır; SoD-09 uygulama/kabul kontrolü ayrı kalır. |
| 49 | Normal fiş taslağı | `accounting.normal-journal.draft.approve` | MUH | MUHM, GM | 2 iş günü | ÖNERİ; KLN-D17. |
| 50 | Fiş ters kaydı | `accounting.journal.reverse.approve` | MUH | MUHM, GM | 2 iş günü | ÖNERİ. |
| 51 | Onaylı kaynak kataloğu | `accounting.approved-source-catalog.activate` | MUH | MUHM, GM | 2 iş günü | ÖNERİ. |
| 52 | Hesap eşleme etkinleştirme | `accounting.posting-mappings.activate` | MUH | MUHM, GM | 2 iş günü | KARARLI (FNS-D151). Mali müşavir onayı sistem dışındadır. |
| 53 | Üretim maliyet farkı | doğrulanmadı | sistem | ÖNERİ: MUHM, GM | 2 iş günü | — |
| 54 | Fatura satırı SMM düzeltmesi | doğrulanmadı | MUH | ÖNERİ: MUHM, GM | 2 iş günü | — |
| 55 | Stok maliyet teklifleri | doğrulanmadı | sistem, MUH | ÖNERİ: MUHM, GM | 2 iş günü | — |
| 56 | Maliyet bileşeni iptali | `accounting.journal.reverse.approve` | MUH | ÖNERİ: MUHM, GM | 2 iş günü | — |
| 57 | Kaynak fiş | `accounting.normal-journal.draft.approve` | sistem, MUH | ÖNERİ: MUHM, GM | 2 iş günü | KLN-D17: kaynağı kesinleştiren kendi fişini onaylayamaz. |
| 58 | Kritik rol erişim talebi | `identity.access.approve` **(Critical)** | herkes (`identity.access.request`); kurgulayan Sistem Yöneticisi | Sistem Yöneticisi (IK) | 2 iş günü | 🟡 kabul edildi (ROL-D17): şimdilik aynı kişi kurgular ve onaylar; geçici istisna. |
| 59 | Şirket VKN değişikliği | `organization.company.tax-id.approve` | MUHM | GM | 2 iş günü | ÖNERİ. |
| 60 | Cari vergi kimliği değişikliği | `counterparty.parties.tax-identity.approve` **(Critical)** | MUH, MUHM | MUHM veya GM (IK) | 2 iş günü | IK. |
| 61 | Cari unvan değişikliği | `counterparties.legal_name.approve` | MUH, MUHM | MUHM, GM | 2 iş günü | ÖNERİ. |
| 62 | Cari birleştirme | `counterparty.parties.merge.approve` | ayrı hazırlama izni yok | MUHM, GM | 2 iş günü | 🔴 Hazırlayan izni olmadığı için tek kişilik işlem olabilir (SoD-16). |
| 63 | Paket standardı sürümü | `product.package-standards.approve` | UPL | OPM, GM | 2 iş günü | KISMEN (ROL-D5). |
| 64 | Fiyat listesi yayımı | `product.price-lists.publish` | SATM (`write`) | SATM (aynı kişi olabilir), GM | 2 iş günü | KARARLI (ROL-D18). 🟡 kabul edildi (ROL-D18). |

Ayarlar politikalarında YOL-D38 gereği yayım izni olan müdür hazırlayıp yayımlayabilir; tüm yayım denetimlidir. Belgeler ve diğer onaylar kendi owner kurallarına tabidir; genel maker ≠ checker kuralı bu istisnayı ezmez.
Sistem Yöneticisi bu iş politikalarını hazırlamaz ve onaylamaz (ROL-D6).

### 3.2 Görev ayrılığı (SoD) çakışmaları

Kayıt düzeyindeki P6 kuralı aynı **kaydı** korur; aşağıdakiler rol birleşimiyle ya da kayıt kuralının eksik /
doğrulanmamış olduğu yerde doğan risklerdir. Durum: 🔴 **açık** · 🟡 **kabul edildi (ROL-Dx)** — Sinan'ın bilinçli kabul
ettiği risk; denetim kaydı ve raporla izlenir · ✅ **giderildi**.

| Kimlik | Çakışma | Durum | İzleme / öneri |
|---|---|---|---|
| SoD-01 | Sistem Yöneticisi rol kurgular + erişim onaylar + denetim kaydını okur (seed `SYSTEM_ADMINISTRATOR`); GDC ilk paketinde GM ve SYS aynı kişide | 🟡 kabul edildi (ROL-D17; ROL-D33/ROL-D34) — GM + SYS birleşimi kabul edildi | Erişim onayı (`identity.access.approve`) GM+SYS kişisinde değil SYS yedeğinde; rol yönetimi GM+SYS kişisinde (ROL-D34). Kişi sayısı artınca Yetki Yöneticisi / Yetki Onaylayıcısı ayrılır; her grant denetim kaydında |
| SoD-02 | Admin müdürlerin yaptığı her şeyi yapıyordu (SAT-D187) | ✅ giderildi (ROL-D6) | Sistem Yöneticisi iş onayı/kaydı taşımaz |
| SoD-03 | GM'nin ara dönem kayıt + onay hücreleri (üretim fiilîsi + tolerans dışı kapanış, açılış stoğu) | ✅ giderildi (ROL-D5) | Kayıt hücreleri OPM'ye geçti; GM yalnız yedek onaycı |
| SoD-04 | Satış Temsilcisi risk istisnasını talep eder ve onaylar; fazla teslimi onaylar | 🟡 kabul edildi (SAT-D153/D168) | Kendi talebi/sevki komutta reddedilir (SAT-D216); karşılıklı onay raporla izlenir |
| SoD-05 | Onay eşiğini/limitini belirleyen = eşiğe tabi onaycı | ✅ giderildi (ROL-D19) | Eşik/limit GM + SYS; teslim toleransı SAT-D189 ile Satış Müdürü'nde (kararlı) |
| SoD-06 | Muhasebe faturayı hazırlar, başka kişi olarak onaylar, eşleştirir, kesinleştirir | 🟡 kabul edildi (SAT-D235 (2)) | KLN-D17: kesinleştiren kendi 120 fişini onaylatamaz |
| SoD-07 | Satış Müdürü fiyat listesini hazırlar ve yayımlar | 🟡 kabul edildi (ROL-D18) | Yayım denetim kaydı ve fiyat değişiklik raporu |
| SoD-08 | Banka hesabı/IBAN öneren (Finans) ↔ ödeme onaylayan (Finans Müdürü) aynı kişide | 🔴 açık | FIN ve FINM aynı kişiye atanmasın; mecbursa ödeme onayı GM (ROL-D3) |
| SoD-09 | Dönem yeniden açma, dönem onayıyla aynı izinde | 🔴 açık (teknik) — karar ROL-D12 | Ayrı izin adı Accounting sahibince kaydedilmeli; yalnız GM |
| SoD-10 | Tartımı sevk/üretimi hazırlayan girer; ayrı kantarcı zorunlu değil | 🟡 kabul edildi (ROL-D14) | Tartım farkı onayı OPM; hazırlayan onaylayamaz |
| SoD-11 | Depo sayım/hurda/transfer kaydı ↔ OPM onayı | 🔴 açık (atama) | Depo/Sevk ile Operasyon Müdürü aynı kişiye atanmasın; mecbursa onay GM |
| SoD-12 | Tek adımlı finans kayıtları (tahsilat kaydı, virman, cari bakiye virmanı, teminat, çek/senet) | 🟡 kabul edildi (ROL-D11) | Günlük finans hareket raporu ile izlenir |
| SoD-13 | Siparişi onaylayan Satınalma Müdürü gelen fatura farkını da onaylıyordu | ✅ giderildi (ROL-D10) | Fatura farkı onayı Muhasebe Müdürü |
| SoD-14 | Üretim fiilîsini giren düzeltmeyi de yapabilir (`manufacturing.facts.record` + `.correct` UPL/OPM'de) | 🔴 açık | Düzeltme, kaydı girenden farklı kişi; kayıt kuralı teknik doğrulama |
| SoD-15 | Küçük kadro birleşimleri: Satış + Muhasebe, Satınalma + Depo, Satınalma + Muhasebe, Finans + Finans Müdürü, Depo + Operasyon Müdürü | 🔴 açık (atama) — istisna yok (ROL-D3); ROL-D38: Satınalma + Depo ve Satış/Satınalma Müdürü + Finans Müdürü birleşimi bilerek kabul edildi | Atama ekranında uyarı + gerekçe (ROL-D28); kaçınılmazsa onay modül müdürü + GM'ye düşer; kayıt düzeyinde hazırlayan kendi kaydını onaylayamaz |
| SoD-16 | Cari birleştirme ve unvan değişikliğinde ayrı hazırlama izni yok / kayıt kuralı doğrulanmadı | 🔴 açık (teknik) | Teknik doğrulama; ayrı öneri izni |
| SoD-17 | Ayar politikaları ve belge şablonlarında hazırla + onayla + yayımla | 🔴 açık (teknik) — Admin kısmı giderildi (ROL-D6) | Hazırlayan ≠ onaylayan kayıt kuralı zorunlu |
| SoD-18 | İrsaliye onayı OPM **veya** Satış Müdürü: Satış Müdürü kendi siparişinin irsaliyesini onaylayabilir | 🟡 kabul edildi (ROL-D14) | Hazırlayan ≠ onaylayan sürer; kodda doğrulanmadı (🔴 teknik) |
| SoD-19 | Operasyon Müdürü tek rolde sevk + depo + üretim: açılış stoğu, üretim fiilîsi, yükleme kaydı ile bunların onayları aynı rolde | 🟡 kabul edildi (ROL-D5) | Kayıt düzeyinde kendi kaydını onaylayamaz; aynı kişide kayıt+onay raporla izlenir |

### 3.3 Critical izinler ve ikinci onay gerektirenler

- **Critical (17):** `organization.companies.open`, `identity.access.approve`, `identity.roles.manage`,
  `identity.audit.read`, `identity.assignments.read`, `platform.security-events.read`, `finance.bank-account.propose`,
  `finance.bank-account.approve`, `finance.cash-account.propose`, `finance.cash-account.approve`,
  `finance.cash-account.passivation.propose`, `finance.cash-account.passivation.approve`,
  `finance.cash-account.reactivation.propose`, `finance.cash-account.reactivation.approve`,
  `finance.credit-limits.approve`, `finance.credits.approve`, `counterparty.parties.tax-identity.approve`.
  Grant'ları kritik rol erişim talebi akışından geçer (akış #58; ROL-D17 gereği şimdilik Sistem Yöneticisi). Taslak aday
  rol yazar (`IK`), hiçbirini vermez. ROL-D43 (SYS ve SYS Yedeği) ve ROL-D44 (GM, FIN, FINM, MUHM) ile `IK` hücreleri
  rol paketlerine girer; `organization.companies.open` hiçbir role girmez. Kişiye atama ve Critical grant insan
  kapısıdır.
- **Kayıtta Critical olmayan ama dikkat isteyenler:** `settings.policies.publish-critical` (Sistem Yöneticisi, ROL-D22),
  `settings.segregation-of-duties.manage`, `identity.users.manage`, `accounting.periods.close` ve yeniden açma (ROL-D12),
  `sales.invoices.finalize` (SAT-D249: normal yetki).
- **İki kademeli onay:** SAT-D67 — Satış Müdürü'nün kendi limitini aşan iskontosu GM'ye gider. Tek adımlı finans
  kayıtlarına ikinci onay eklenmez (ROL-D11). Finans onay matrislerinin tutar eşikleri politika kararıdır.

## 4. Şirketler arası görünüm (GDC / GSP / GIN), grup içi rapor ve AI paneli

- **Model:** atama şirket bazındadır (`Assignments[].CompanyId` + kapsam `Company`/`Site`); izinlerin 271'i yalnız şirket
  geneli verilebilir. İki şirkette çalışan kişi iki ayrı atama alır.
- **GDC ve GSP:** §1 rolleri şirket başına atanır.
- **GIN:** gerçek unvan/VKN gelene kadar placeholder ve resmî belgeye kapalıdır (DEC-ORG-005, OPEN-001-GIN); o sürede
  yalnız GM, Muhasebe Müdürü ve Sistem Yöneticisi ataması önerilir (ÖNERİ).
- **Bağımsız denetçi:** sisteme erişim yok; denetlenen şirketin rapor paketi (mizan, cari, stok, maliyet, belge izleri)
  dışa aktarılarak verilir (ROL-D13, YOL-D13).
- **Grup içi işlem dökümü ve konsolide görünüm:** GM + Sistem Yöneticisi + Muhasebe Müdürü (ROL-D15). Kayıtlı izin adı
  **yoktur**; adı rapor sahibinin teknik işidir. Şirket sınırını aşan tek okuma olduğu için ayrı insan kapısında açılır
  (YOL-D6).
- **`ai.panel.use`:** başlangıçta **bütün kullanıcı rollerine** önerilir (ROL-D16; AI-D8 başlangıcının yerine geçer). İzin,
  kullanıcının göremediği veriyi açmaz (AI-D1); AI 1 Ocak 2027'de açık başlar (AI-D81; AI-D92 ROL-D16'daki "canlıda
  kapalı başlar" kuralını günceller); canlıda bayrağı açmak ve grant insan kapısıdır (AI-D6, AI-D81, AI-D87). Pasif
  Kalite rolü atanmadığı sürece izni fiilen kullanılmaz.
- **`ai.decisions.read` (AI-D36):** bütün kullanıcı rollerine önerilir (ROL-D16 ile tutarlı); kişi adları dizinde
  maskelenir (AI-D34); grant insan kapısıdır. İzin Y-A1 ile kaydedildi; v1.3'te CSV'ye `ai.panel.use` ile aynı
  sütunlarla eklendi.
- **Sistem Yöneticisi acil erişimi (ROL-D23):** süreli ve gerekçeli erişim ataması; başka bir yetkili onaylar, denetim
  kaydına yazılır, süre bitince kalkar. Kalıcı iş izni olarak matriste yer almaz.

## 5. Sinan'a sorular

### 5.1 v1 soruları — cevaplandı (22 Kasım 2026)

| No | Soru | Durum |
|---|---|---|
| S-01 | Muhasebe Müdürü ayrı rol mü? | Cevaplandı — ROL-D1: evet. |
| S-02 | Satış Destek ayrı mı, birleşsin mi? | Cevaplandı — ROL-D2: birleşir. |
| S-03 | Küçük kadroda SoD istisnası? | Cevaplandı — ROL-D3: istisna yok; onay modül müdürü + GM'ye düşer. |
| S-04 | GM vekâleti? | Cevaplandı — ROL-D4: ilgili izne sahip modül müdürü; Sistem Yöneticisi değil. |
| S-05 | Depo/Sevk ve Üretim Müdürü? | Cevaplandı — ROL-D5: tek rol, Operasyon Müdürü. |
| S-06 | Admin "her şey" kalsın mı? | Cevaplandı — ROL-D6: hayır; sistem yönetimi + acil durum. |
| S-07 | Satış Müdürü ekstre/kredi limiti? | Cevaplandı — ROL-D7: ikisi de evet (öneriden farklı). |
| S-08 | Muhasebe dönem/yevmiye okuması? | Cevaplandı — ROL-D8: salt okuma. |
| S-09 | Emir kapatma ve tahsilat? | Cevaplandı — ROL-D9: emir kapatma OPM; tahsilat Finans (öneriden farklı). |
| S-10 | Gelen fatura farkı? | Cevaplandı — ROL-D10: Muhasebe Müdürü. |
| S-11 | Tek adımlı finans kayıtlarına ikinci onay? | Cevaplandı — ROL-D11: hayır (öneriden farklı; SoD-12 kabul). |
| S-12 | Dönem yeniden açma ayrı izin? | Cevaplandı — ROL-D12: evet, yalnız GM. |
| S-13 | Denetçi erişimi? | Cevaplandı — ROL-D13: erişim yok (öneriden farklı; Denetçi rolü kaldırıldı). |
| S-14 | Kantar ayrı kişi mi? | Cevaplandı — ROL-D14: hazırlayan girer; onay OPM; irsaliye OPM veya Satış Müdürü (öneriden farklı). |
| S-15 | Grup içi görünüm? | Cevaplandı — ROL-D15: GM + SYS + MUHM. |
| S-16 | `ai.panel.use` genişlemesi? | Cevaplandı — ROL-D16: baştan bütün rollere (öneriden farklı). |
| S-17 | Yetki Yöneticisi / Onaylayıcısı ayrı mı? | Cevaplandı — ROL-D17: şimdilik Sistem Yöneticisi ikisini de yapar (geçici istisna; öneriden farklı). |
| S-18 | Fiyat listesi yayımı? | Cevaplandı — ROL-D18: Satış Müdürü hazırlar ve yayımlar (öneriden farklı). |
| S-19 | Satış eşik/limit? | Cevaplandı — ROL-D19: GM + SYS; tolerans Satış Müdürü. |
| S-20 | Kalite rolü? | Cevaplandı — ROL-D20: pasif. |

### 5.2 v1.1 soruları — cevaplandı (22 Kasım 2026)

| No | Soru | Durum |
|---|---|---|
| Y-01 | Marjı kim görsün? | Cevaplandı — ROL-D21: GM + Satış Müdürü (öneriden farklı); Sistem Yöneticisi görmez. |
| Y-02 | İskonto limiti ayarına GM eklensin mi? | Cevaplandı — ROL-D19 sonucu: GM + Sistem Yöneticisi. |
| Y-03 | Kritik politika yayımı kimde? | Cevaplandı — ROL-D22: Sistem Yöneticisi (öneriden farklı). |
| Y-04 | Acil durum erişimi nasıl modellensin? | Cevaplandı — ROL-D23: süreli, gerekçeli, başka yetkili onaylı, denetim kayıtlı, süresi bitince kalkan atama. |
| Y-05 | Ayrı Kantar rolü kalsın mı? | Cevaplandı — ROL-D14 sonucu: isteğe bağlı rol olarak kalır. |

v1.1 sorularından açık soru kalmadı.

### 5.3 v1.4 soruları — cevaplandı (23 Kasım 2026)

| No | Soru | Durum |
|---|---|---|
| Z-01 | `finance.bank-statements.import` ve `finance.bank-statements.read` hangi rollerde olsun? | Cevaplandı — ROL-D25: içe alma FIN; görme FIN + FINM + GM (öneriyle aynı). |

Atama öncesi taslak kişi listesiyle Sinan'a yeniden sunulur.

## 6. Mevcut seed rolleriyle ilişki

`identity-seed.json` bugün 5 sistem rolü taşır: `ORGANIZATION_READER`, `ORGANIZATION_OPERATOR`, `SYSTEM_ADMINISTRATOR`,
`SECURITY_ADMINISTRATOR`, `SECURITY_APPROVER`. Bunlar geliştirme/bootstrap rolleridir; taslak onları değiştirmez.
`SYSTEM_ADMINISTRATOR`'ın rol kurgulama ile erişim onayını birlikte taşıması ROL-D17 ile şimdilik korunur.

## 7. Yöntem ve sınırlar

- İzin listesi `ErpPermissions.cs` sabitlerinden alındı; CSV satır sayısı `All` kümesiyle (v1.4.1: 306, tren-2) birebir eşit; Critical
  işareti `Critical`, "yalnız şirket geneli" sütunu `CompanyWideOnly` kümesindendir. v1.1 için kaynak dal birleştirildi;
  `ErpPermissions.cs` değişmedi.
- KARARLI hücreler persona kartı, satış önerisi ve ROL-D kararlarından aktarıldı; çelişkide karar dosyası geçerlidir.
- 64 akıştan 16'sında onay izni uç bloğunda görülmedi ("doğrulanmadı"); hazırlayan ≠ onaylayan kuralının her akışta
  kodda uygulandığı tek tek doğrulanmadı. 🔴 teknik satırlar doğrulama listesidir.
- Kayıtlı olmayan izin adları (grup raporu, `quality.*`, dönem yeniden açma) icat edilmedi.
- v1.4: §2.4 adları tren-2 `ErpPermissions.cs` (`All` 306, Critical 17) ile karşılaştırıldı; kayıtlı olmayan 5 ROL-D24
  adı matrise satır olarak eklenmedi, icat edilmedi (§2.4.2).

Siparişsiz hammadde/ticari mal için `purchasing.unordered-commercial-review.decide` yalnız Satınalma Müdürü (ALMM) taslağına önerildi. Gerçek fatura fiyatı ve kabul kaynağının tek ticari kontrolüdür; sahte sipariş tolerans sonucu ödeme veya muhasebe yetkisi üretmez. Critical 17 kalır; hiçbir rol veya kullanıcıya atanmadı.
