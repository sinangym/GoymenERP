# ADR-PRT-001 — Baskı kuyruğu ve dekont otomatik baskısı: yeni Printing modülü

- Durum: **Öneri (OPEN)** — onaylanmadı; açık noktalar aşağıda `OPEN-PRINT-*` kimlikleriyle işaretli.
- Tarih: 2026-12-20
- Karar sahibi: Sinan Göymen (mimari seçim ve açık noktalar); yazan: Claude Code oturumu (belge-yazdirma şeridi)
- İlgili karar ID'leri: K-05 (19 Aralık 2026, `docs/handoffs/TAMAMLAMA_2026-12/KARARLAR.md`), K-01 (AI kapalı),
  DEC-DOC-001…010, KLN-D49/D59/D60, DEC-LBL-004/005 (yeniden basım deseni), AGENTS.md "Değişmeyen insan kapıları",
  OPEN-014 (dağıtım yönü), AG-111/AG-112/AG-113 kartları.

## Bağlam

K-05: "Yalnız asıl dekont, hazırlayan kontrol edip onaya başarıyla gönderdiğinde, bir kez otomatik yazdırılır. Yapay zekâ
kapalıyken çalışır. Kuyruğa alma ve fiziksel baskı ayrı kaydedilir. Yeniden deneme ikinci finans hareketi veya ikinci
otomatik baskı üretmez. Baskı hatası görünür olur ve onay akışını durdurmaz."

Depoda yazdırma işi, kuyruk, durum veya baskı geçmişi kodu yoktu. Documents kasası (ERP-000G) **salt-ekleme**dir: yazma
koruması her güncellemeyi ve silmeyi reddeder. Baskı işinin durumu ise değişir (kuyrukta → gönderildi → basıldı / hata →
yeniden kuyruk).

## Seçenekler

1. **Documents modülü içinde baskı tabloları.** Salt-ekleme yazma korumasını delmek ya da durumu olay satırlarından
   türetmek gerekir; kasanın tek sorumluluğu (dosya + sürüm + bağ) bulanıklaşır. Reddedildi.
2. **Yeni `Printing` modülü (seçilen öneri).** Kendi şeması (`printing`), kendi DbContext'i, kendi izin adları; belgeyi
   yalnız **adıyla** (DocumentId + kasa sürümü) gösterir, kasaya yazmaz. Finans'ı outbox olayıyla dinler, finans tablosuna
   dokunmaz.
3. **Finance içinde baskı.** Finans komutlarına baskı yan etkisi bağlanır; baskı hatası finans işlemini etkileme riski
   doğar. K-05 ("onay akışını durdurmaz") ile çelişir. Reddedildi.

Fiziksel yazıcıya teslim için (AG-112 kartındaki üç seçenek): (a) tarayıcı baskısı — "bir kez otomatik" ve "basıldı
teyidi" sunucuda izlenemez; (b) **şirket içinde çalışan yerel aracı servis, yalnız dışa doğru bağlantıyla** işleri çeker;
(c) sunucudan ağ yazıcısına doğrudan teslim (IPP/9100) — sunucunun yazıcı ağına erişimi gerekir. **Bu ADR (b)'yi öneri
olarak yazar ama seçmez: OPEN-PRINT-01.**

## Karar (öneri)

- `src/backend/Modules/Printing` (Domain / Application / Infrastructure). Tablolar: `PrintJobs` (tek değişebilen tablo;
  beklenen sürümle durum geçişi, silme yok), `PrintJobEvents` (salt-ekleme baskı geçmişi), `PrintCommands` (ADR-011
  komut kaydı). Her satır `CompanyId` ile başlar; sorgu filtresi + yazma koruması.
- Durumlar ayrı olgulardır: **Kuyrukta** (ERP kaydı), **Gönderildi** (yazıcı adaptörü kabul etti — basıldı değildir),
  **Basıldı** (ayrı teyit; `printing.jobs.confirm`), **Hata** (görünür, kodlu, yeniden denenebilir).
- Bir kez: otomatik iş için `TriggerKey = SHA-256(şirket | tetikleyici | belge)`; `UX_PrintJobs_AutomaticTrigger`
  filtreli benzersiz indeks. Kaynak kayıt ve sürümü anahtara **girmez**: olay yeniden teslimi, taslağın yeniden
  kaydı ya da aynı dosyanın ikinci kayda bağlanması ikinci otomatik iş üretmez.
- Tetikleyici (AG-113): Finance, **seçilecek** "hazırlayan orijinal dekontu kontrol edip onaya başarıyla gönderdi"
  geçişinin kaydıyla aynı işlemde `finance.receipt-document.submitted-for-approval.v1` olayını outbox'a yazar. Olay tutar,
  IBAN veya cari taşımaz; Printing tüketicisi katı çözer ve tek iş üretir. **Bugün hiçbir komut yayımlamaz**: Sinan R6
  analizine göre banka ödemesi, masraf ödemesi ve banka tahsilatının hiçbirinde bu geçiş yok (ayrıntı ve öneriler: devir
  notu `docs/handoffs/BELGE_YAZDIRMA_DEVIR_2026-12-20.md`, "OPEN-PRINT-03 akış analizi"). `Finance:ReceiptAutoPrint:Trigger`
  yalnız `None`; `Enabled` varsayılan kapalı. Taslak kaydı, dosya adı değişikliği, yetkili onayı ve finansal kayıt tek
  başına tetik değildir.
- İçerik: yalnız `PrintContentMode.OriginalOnly`, tek kopya; istek sözleşmesinde kapak/özet/filigran alanı yoktur.
- Gönderim: iş önce beklenen sürümle **sahiplenilir** (claim), sonra `IPrinterDispatchPortV1` bir kez çağrılır, sonuç
  kaydedilir. Yazıcı yanıtı asla istisna olarak fırlatılmaz; finans kaydı etkilenmez.
- Yeniden deneme (`printing.jobs.retry`): yalnız Hata ya da gönderimi yanıtsız kalmış Kuyrukta iş; aynı işi yeniden
  kuyruğa alır, ikinci iş açmaz. Tekrar baskı (`printing.jobs.reprint`): ayrı yetki + 3–500 karakter gerekçe; yeni iş
  (`ManualReprint`, tetikleyici anahtarı yok), audit'te gerekçe.
- Üretim varsayılanı: `UnavailablePrinterDispatchAdapterV1` — her iş görünür biçimde "yazıcıya ulaşılamadı" hatasına
  düşer; gerçek adaptör onaylanınca kaydedilir. Geliştirme/test: bellekte kaydeden sahte adaptör.
- AG-111 (AI kapalı kısım): banka ödemesinin dekont doğrulama portu bugüne kadar yalnız "Unavailable" yanıt veriyordu;
  host adaptörü `DocumentVaultManualBankPaymentDocumentValidationPortV1`, kullanıcının **kendi** kasa okumasıyla
  (KLN-D49) güncel, temiz, indirilebilir PDF/PNG/JPEG sürümünü doğrular. AI okuma/ayrıştırma bu ADR'nin dışındadır.

## Açık noktalar (OPEN — tahminle etkinleştirilmez)

- **OPEN-PRINT-01** Fiziksel teslim yolu: yerel aracı (öneri), doğrudan ağ yazıcısı veya başka. Aracının nerede çalıştığı,
  sunucuya nasıl bağlandığı (yalnız dışa doğru), kimlik doğrulaması, çevrim dışı davranışı. **İnsan kapısı:** kurulum,
  sürücü, ağ, kimlik bilgisi/secret.
- **OPEN-PRINT-02** Yazıcı yönlendirme: bugün tek ayar anahtarı `Printing:AutomaticReceiptPrinterKey` ("muhasebe" gibi);
  şirket/şube/kullanıcı bazlı izinli yazıcı listesi ve sürümlü kural sonraki iş. Hedef yoksa iş görünür hataya düşer.
- **OPEN-PRINT-03** Gönderme geçişi (Sinan R6): üç akışta da doğrulanmış geçiş yok → baskı kapalı. Öneriler: banka
  ödemesine hazırlayan gönderim komutu (yeni kademe değil; onay/iş kutusunun yalnız gönderilmişi görmesi kararı gerekir);
  masraf ödemesine dekont referansı + önce-kayıt `RecordAsync` isteğinde hazırlayan teyidi; banka tahsilatı kapsam dışı
  (onay adımı yok, yeni kademe açılmaz).
- **OPEN-PRINT-04** "Basıldı" teyidinin kanıtı: yazıcı kabulü ≠ kâğıt çıktısı. Bugün teyit yazıcı başındaki kişinin
  `printing.jobs.confirm` ile girdiği kayıttır; aracı/yazıcı geri bildirimi kabul edilecek mi?
- **OPEN-PRINT-05** Otomatik yeniden deneme: Sinan R6 — yazıcı sonucu belirsizse otomatik yeniden basma yok. Bugün yalnız
  yetkili elle yeniden deneme var; bu kural korunur.
- **OPEN-PRINT-06** Belge içeriğinin aracıya ulaşması: aracı belgeyi hangi yetkiyle çeker (kısa ömürlü imzalı erişim
  politikası DEC-DOC-009'da açık).
- Saklama: baskı geçmişi silinmez; migration Down iş varken reddeder (THROW 52701). Saklama süresi açık politikadır.

## Sonuçlar ve riskler

- Yeni şema ve migration (K3: iki bağımsız inceleme + gerçek SQL kanıtı gerekir). Migration ortamda `dotnet-ef`
  olmadığı için elle yazıldı; trende üretilmiş olanla karşılaştırılmalı.
- Gönderim sonrası (yazıcı kabul etti ama yanıt kayboldu) elle yeniden deneme ikinci kâğıt çıktısı doğurabilir; istek
  `JobId + Attempt` taşır, aracı bunu kendi tekilleştirme anahtarı olarak kullanmalıdır (OPEN-PRINT-01 ile birlikte).
- Yeni izinler grant edilmeden her uç 403; Finance anahtarı kapalıyken hiç otomatik iş oluşmaz.

## Geri alma/yeniden değerlendirme koşulu

- `Finance:ReceiptAutoPrint:Enabled=false` → yeni olay yok, yeni otomatik iş yok; kayıtlar silinmez.
- Host bağlantısı (`AddPrintingHost`, `MapPrintingEndpoints`) kaldırılırsa modül devre dışı kalır.
- OPEN-PRINT-01 başka bir teslim yolu seçerse yalnız `IPrinterDispatchPortV1` uygulaması değişir.

## Test ve kanıt

Yazıldı; **derlenmedi, tip denetimi yapılmadı, çalıştırılmadı** (19 Aralık yetki sınırı):
`tests/GoymenERP.Printing.UnitTests` (alan kuralları, servis davranışı, tüketici çözümü + Finance sözleşme eşliği,
kalıcılık modeli ve Down guard), `tests/GoymenERP.Finance.UnitTests/FinanceReceiptDocumentOutboxV1Tests.cs`,
`src/frontend/goymen-erp-web/src/print/*.test.ts(x)`. Gerçek SQL kanıtları (filtreli benzersiz indeks, eşzamanlı iki
teslim → tek iş, şirket izolasyonu, Down guard) devir notunda listelidir.
