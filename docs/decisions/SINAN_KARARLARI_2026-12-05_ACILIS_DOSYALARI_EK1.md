# Sinan Kararları — 5 Aralık 2026 EK1 (müşteri limitinin para birimi, teminatların açılışta girişi, stok açılış maliyetinin kaynağı, açılışta avans ve ters bakiye)

Bu belge önceki karar dosyalarını silmez; YOL-D78, YOL-D79, YOL-D80 ve YOL-D81'i ekler. YOL-D78 ve YOL-D79,
`SINAN_KARARLARI_2026-12-05_ACILIS_DOSYALARI.md` Sınırlar'ındaki "YOL-D76 dosyasının kolonları, limit para birimi ve teminat
bilgisinin dosyada olup olmayacağı bu kararda seçilmedi" noktasının para birimi ve teminat kısmını cevaplar. YOL-D80, KIM-D100'ün
"Mikro kodunun lokasyondaki kg başına maliyeti" dediği değerin kaynağını seçer. YOL-D81, YOL-D52'nin açık fatura bazlı cari
açılışını faturaya bağlanmamış tutarlar için tamamlar. YOL-D51, YOL-D52, YOL-D54, YOL-D62, YOL-D64, YOL-D76, KIM-D90, KIM-D100,
SAT-D256, SAT-D257, SAT-D304, FNS-D27, FNS-D30, FNS-D56, ROL-D11 ve DEC-MIG-002 geçerli kalır. O dosyalar değiştirilmez.

**Kaynak:** Sinan, 5 Aralık 2026, Claude oturumunda (`session_015Usc2q8jAFkcFZYEt8FyHS`) tek soru kartına verdiği cevaplar;
Issue #1189 yorum 7442330056'da kayıtlı. Sorular ikinci doldurma paketi (açılış verileri hazırlık dosyası) hazırlanırken
soruldu; numaralar aynı günün ilk turundan (1–8) devam eder. "(Önerilen)" işaretleri soranındır. Kartta sorular 9, 10, 11, 12
sırasıyla soruldu.

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması |
|---|---|---|---|
| 9 | Soru 9 — Toplu müşteri limit listesinde limit hangi para birimiyle yazılsın? (ERP'de bir müşterinin limiti tek para birimindedir, risk o para biriminde toplanır.) | Müşteri bazında (Önerilen) | Listede para birimi kolonu olur (TRY, USD, EUR). Dövizle çalışılan müşterinin limiti dövizle yazılır; kur değişince limit kendiliğinden daralıp genişlemez. Para birimi boş bırakılamaz. Seçilmeyen: **Hepsi TL** — Dövizli müşterinin limiti de TL yazılır. Kur değiştikçe limitin elle güncellenmesi gerekir. |
| 10 | Soru 10 — Müşterilerden alınmış teminatlar (teminat mektubu, ipotek, teminat çeki/senedi) açılışta ERP'ye nasıl girilsin? | Kartta tek tek (Önerilen) | Finans, açılış hafta sonunda her teminatı cari kartındaki panelden girer. Bugünkü ekran yeter; yeni araç ve yeni onay adımı gerekmez. Teminat sayısı onlarla ifade ediliyorsa uygundur. Seçilmeyenler: **Listeyle toplu** — Limit listesinin yanında ayrı bir teminat listesi hazırlanır, yetkili onaylar. Yeni dosya türü ve araç yazılır. Teminat sayısı yüzleri buluyorsa uygundur. **Açılışta girilmez** — Teminatlar sonradan gerektikçe girilir. İlk gün teminat bilgisi cari kartında görünmez. |
| 11 | Soru 11 — Stok açılış maliyet dosyasına Mikro kodu ve depo başına yazılacak kg maliyeti hangi değer olsun? (ERP maliyeti depo bazında hareketli ağırlıklı ortalamayla yürütür.) | Mikro ortalama maliyeti (Önerilen) | Açılış tarihinde o kodun Mikro'daki envanter değeri ÷ kg. ERP ortalaması aynı yerden devam eder; toplam stok değeri Mikro stok hesaplarıyla tutar. Mikro depo bazında tutmuyorsa aynı değer her depoya yazılır. Seçilmeyenler: **Son alış fiyatı** — Her kod için son alış faturasındaki kg fiyatı yazılır. Stok değeri Mikro'daki bakiyeden sapar; mutabakat farkı açıklanmak zorunda kalır. **Mali müşavirin değeri** — Mali müşavirin vereceği devir envanter listesindeki değer yazılır. Müşavirin listesi Mikro'dan farklıysa gerekir. |
| 12 | Soru 12 — Açık fatura dosyaları yalnız fatura satırı taşıyor. Açılış tarihinde faturaya bağlanmamış tutarlar (müşteriden alınan avans, tedarikçiye verilen avans, fazla ödeme) nasıl gelsin? | Ayrı satır olarak (Önerilen) | Aynı dosyada "avans" türünde, carisi ve tutarıyla yazılır; ERP'de açık kalır, sonraki faturayla mahsup edilir. Cari bakiyesi Mikro ile birebir tutar. Dosyaya "kalem türü" kolonu eklenir. Seçilmeyenler: **Netleştirilerek** — Avans carinin en eski açık faturalarından düşülür, dosyaya kalan tutar yazılır. Faturası olmayan avans yüklenmez; cari bakiyesi Mikro ile tutmayabilir. **Böyle bakiye olmayacak** — Açılış tarihine kadar bütün avanslar faturaya bağlanıp kapatılır; dosyada avans satırı olmaz. |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| YOL-D78 | Müşteri limitinin para birimi (YOL-D76, FNS-D27) | Toplu limit listesinde limit müşteri bazında kendi para birimiyle yazılır; dövizle çalışılan müşterinin limiti dövizledir. Para birimi her satırda zorunludur; sistem varsayılan seçmez. | YOL-D76 limit açılış dosyası (yeni tür), Finans toplu limit yükleme |
| YOL-D79 | Teminatların açılışta girişi (FNS-D27, ROL-D11, YOL-D62) | Müşteri teminatları açılış hafta sonunda cari kartındaki Finans panelinden tek tek girilir. Toplu teminat dosyası ve yeni onay adımı yazılmaz. | Cari kartı teminat paneli, geçiş runbook'u |
| YOL-D80 | Stok açılış maliyetinin kaynağı (SAT-D304, KIM-D100, SAT-D256, SAT-D257) | Açılış maliyet dosyasına yazılan kg maliyeti, açılış tarihinde o Mikro kodunun Mikro'daki ortalama maliyetidir (envanter değeri ÷ kg). Mikro maliyeti depo bazında tutmuyorsa aynı değer o kodun her depo satırına yazılır. Giren ≠ onaylayan kuralı (SAT-D304) aynen geçerlidir. | Stok açılış maliyet dosyası, stok değeri mutabakatı |
| YOL-D81 | Açılışta avans ve ters bakiye (YOL-D52, YOL-D64) | Açılış tarihinde faturaya bağlanmamış tutarlar (müşteriden alınan avans, tedarikçiye verilen avans, fazla ödeme) açık alacak ve açık borç dosyalarında fatura satırlarından ayrı satır olarak, carisi ve tutarıyla gelir; ERP'de açık kalır ve sonraki faturayla mahsup edilir. Uygulama ayrıntısı (geri alınabilir, YOL-D54): şablona "kalem türü" kolonu eklenir; kolon adı ve değerleri P2-e diliminde kesinleşir. | Açılış şablonları (receivables, payables), Finans açık kalem açılışı (P2-e) |

## Uygulama sırası

- Dört karar açılış verileri hazırlık dosyasına (ikinci doldurma paketi) işlendi (5 Aralık 2026): limit sayfasında para birimi
  zorunlu, alacak ve borç sayfalarında taslak "kalem türü" kolonu, kılavuzda maliyet kaynağı.
- YOL-D78, YOL-D76 dilimiyle birlikte yapılır. YOL-D81, P2-e diliminde şablon sözleşmesi değişikliğiyle yapılır.
- YOL-D79 ve YOL-D80 kod değişikliği istemez; geçiş runbook'una ve BT istek listesine (S-4) yazılır.

## Sınırlar

- YOL-D76 limit dosyasının diğer kolonları, hazırlayanı ve onaylayanı bu kararda seçilmedi. Limit onay izni
  (`finance.credit-limits.approve`) Critical'dır; kime verileceği kişi–rol şablonundaki (S-1) Sinan kararıdır.
- YOL-D80, ERP'nin maliyet yöntemini değiştirmez (SAT-D256, SAT-D257). Mikro'daki ortalama maliyetin hangi rapordan alınacağı
  ve Mikro'nun bu değeri depo bazında tutup tutmadığı BT'nin dökümüyle belli olur.
- YOL-D81'de avansın hangi para birimi ve kurla izleneceği, mahsup kuralı ve avans satırının muhasebe hesabı (159/340) bu
  kararda seçilmedi; P2-e diliminde ve S-3 hesap eşlemesinde sorulur.
- Deployment, environment, secret, Settings aktivasyonu, grant/rol/Critical, production aktivasyonu, `OPEN-*` kapatma ve
  `.claude/settings.json` insan kapıları değişmedi.
