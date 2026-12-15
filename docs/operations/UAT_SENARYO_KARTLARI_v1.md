# UAT senaryo kartları v1 (İP-11)

- Tarih: 15 Aralık 2026
- İş paketi: `docs/delivery/KAPANIS_PLANI_v1.md` İP-11 (P34-01, P34-02, P3-2); koşan iş paketi İP-25.
- Kayıt şablonu: [`UAT_KAYIT_SABLONU_v1.md`](UAT_KAYIT_SABLONU_v1.md). Runbook: `docs/operations/CANLI_GECIS_RUNBOOK_v1.md`
  §9.1 (PR #1439 ile gelir; bu tabanda henüz yoktur).
- Dayandığı kararlar: YOL-D67, YOL-D88, YOL-D89, YOL-D66, YOL-D68, ROL-D30, ROL-D35, ROL-D39 ve her kartta adı geçen
  kararlar; UAT kararları YOL-D164–YOL-D180 (`docs/decisions/SINAN_KARARLARI_2026-12-15_UAT.md`). Roller:
  `docs/delivery/ROL_YETKI_TASLAGI_v1.md` §1 (16 rol).

Bu belge karar üretmez. Kartlardaki beklenen sonuçlar niteldir: tutar, oran, tolerans veya formül yazılmaz; sayısal
değer gereken yerde "Ayarlar'daki değer" ya da "backend hesabı" denir (AGENTS.md "Formula/UI/report aynı backend
calculator"). Kararlarda olmayan nokta **"Uygulama ayrıntısı (geri alınabilir)"** diye işaretlidir; açık nokta
`NEEDS-SINAN` olarak Issue #1189'a yazılır. İlk taslağın altı `NEEDS-SINAN` maddesi YOL-D164–YOL-D169 ile, review
turu 1'in dört sorusu YOL-D170–YOL-D173 ile, İP-27'nin dört sorusu YOL-D174–YOL-D177 ile, review turu 2'nin üç
sorusu YOL-D178–YOL-D180 ile yanıtlandı (§5). Depo herkese açıktır: örnekler **SENTETIK**'tir, kişiler rol adıyla
yazılır, gerçek kayıt numarası ve tutar yazılmaz.

## 1. Kartın okunuşu

| Alan | Anlamı |
|---|---|
| Kimlik | `UAT-<ALAN>-NN`. Alan kodları §2'deki başlıklardadır. |
| Rol | 16 rolün kodları (GM, SAT, SATM, ALM, ALMM, OPM, DEPO, KNT, UPL, UOP, KAL, FIN, FINM, MUH, MUHM, SYS). KAL pasiftir, kartlarda kullanılmaz (ROL-D20). KNT isteğe bağlıdır; yoksa tartımı DEPO/UOP girer (ROL-D14). |
| U / AT | Kartın kapsadığı işletme kabul (U01–U32) ve kabul (AT-001…AT-070) senaryoları. |
| Karar | Kartın doğruladığı karar kimlikleri. |
| Ekran | Kodda var olan ve normal sunucuda yayında olan rota: frontend rota sabiti (`src/frontend/goymen-erp-web`) ve backend shell kaydında `ImplementationAvailable = true` (15 Aralık 2026 tren-12 tabanı). "(panel)" = ekranın içindeki bölüm. **Henüz yok** = kodda yok; §4 açık listesindedir; kart "Engellendi" yazılır ve YOL-D66 geçici istisna kaydına sahibi ve bitiş tarihiyle girer (YOL-D167). **(yayında değil, İP-27)** = rota kodda var ama backend shell kaydında `ImplementationAvailable = false` (staged); normal sunucuda hiçbir kullanıcıya açılmaz, menüde görünmez. İP-27 açma PR'ları 24 Aralık 2026'ya kadar birleşir ve prova-2'de denenir; 28–30 Aralık yalnız düzeltme ve kanıtı geç kalan ekran içindir (YOL-D172, YOL-D174). Açılmadıkça kart "henüz yok" gibi "Engellendi" yazılır; 30 Aralık'ta hâlâ açılmamışsa geçici istisna kaydına girer (YOL-D167). Liste Ek A'dadır. |
| P2T | **Prova-2 tekrarı.** "Evet" kartlar (para, stok, yetki) prova-2 verisiyle yeniden koşulur (YOL-D88) ve YOL-D67'deki **kritik kümedir**; süreç sahipleri bunları imzalar (YOL-D165). Bir kartın işaretini değiştirmek kritik kümeyi değiştirir; bu belgenin review'lı bir sürümüyle yapılır ve kümeyi daraltan değişiklik Issue #1189'a tek satırla bildirilir (Uygulama ayrıntısı, geri alınabilir). İşaret kartın ana etkisine göre konur: ALS-01, STS-01 ve URT-01 belge akışı kartlarıdır, para/stok hareketi üretmez; taşıdıkları "hazırlayan onaylayamaz" negatifleri kritik kümede YTK-02 ile (sipariş dahil) yeniden koşulur (Uygulama ayrıntısı, geri alınabilir). |
| Beklenen | Stok için kg + adet (+ etiket), cari/finans için açık kalem ve bakiye, muhasebe için kaynak fiş. Audit kartı oynayan tarafından değil, SYS'nin gün sonu toplu kontrolünde doğrulanır (YOL-D173; şablon §3.1). Mikro aktarım satırı İP-17 gelene kadar "Engellendi" yazılır ve geçici istisna kaydına girer; Ocak'ta Mikro'ya elle aktarım yolu kullanılır (YOL-D168). |
| Negatif | Kartın kendi ret/boş durum kontrolleri. Ayrıca §1.1 ortak kontrolleri her kartta uygulanır. |

### 1.1 Ortak negatif kontroller (her kartta)

| No | Kontrol | AT / karar |
|---|---|---|
| N-ORT-1 | Aynı kaydı iki kullanıcı aynı anda değiştirir; ikinci kullanıcı çatışma ve fark görür, sessizce ezilmez. | AT-005 |
| N-ORT-2 | Kaydetme başarısız olursa (ağ kesilir) form verisi kaybolmaz; aynı işlem yeniden gönderilince çift kayıt oluşmaz. | AT-006, AT-020 |
| N-ORT-3 | Liste boşken "kayıt yok", filtre boşken "filtreye uyan kayıt yok" ayrı görünür; yükleniyor ve hata durumları Türkçe. | AGENTS.md PR kapısı |
| N-ORT-4 | Kritik işlem denetim kaydında kullanıcı, rol, önce/sonra ve nedenle görünür. Kartı oynayan bakmaz; SYS rolündeki kişi gün sonunda o günün koşularını `/ayarlar/denetim-kaydi`'nde toplu kontrol eder ve şablon §3.1'e işler; kartı oynayanlara yeni yetki verilmez. Gereken `identity.audit.read` (Critical) test ortamı S-1a paketinde SYS'deki kişiye verilir (YOL-D180; paket onayı Sinan'da, ROL-D30). | AT-003, YOL-D173, YOL-D180 |
| N-ORT-5 | Silme yoktur: iptal/ters kayıt geçmişi korur. | AT-007, AGENTS.md |
| N-ORT-6 | Hazırlayan kendi kaydını onaylayamaz (onay olan her kartta). | ROL-D3, ROL-D28 |

## 2. Kartlar

### 2.1 Satınalma (ALS)

**UAT-ALS-01 — Talep → onay → sipariş → onay** · P2T: Hayır
- Rol: ALM (hazırlar), ALMM (onaylar) · U/AT: — / AT-004, AT-064 · Karar: ALS-D53, ROL-D3, ROL-D37
- Ön koşul: SENTETIK tedarikçi aktif, ürün kartı aktif.
- Ekran/adım: 1) ALM `/satinalma/talepler/yeni` talep açar, gönderir. 2) ALMM `/onaylarim` → talep onayı. 3) ALM
  `/satinalma/siparisler/yeni` sipariş açar, onaycı seçer (ROL-D37; seçim yoksa onay izni olanlara düşer). 4) ALMM onaylar.
  5) `/stok/pozisyonlar`'da sipariş kalanına bakılır.
- Beklenen: talep ve sipariş "onaylı"; sipariş kalanı "Alış siparişi" kaynağıyla görünür, fiziksel ve serbest stok artmaz.
- Negatif: N1 ALM onay düğmesini görmez; N2 ALMM kendi açtığı siparişi onaylayamaz; N3 ALM kendi talebini geri çeker,
  ALMM'nin kutusundan iş düşer. Talepten siparişe tek adımda dönüşüm İP-14'tür (§4).

**UAT-ALS-02 — Gider (sarf/bakım/depo) alımı onay rotası** · P2T: Evet
- Rol: ALM, OPM (bölüm sorumlusu), GM (limit üstü) · Karar: ALS-D136, YOL-D72
- Ekran: **Henüz yok** (onay rotası ve şirket bazlı limit İP-15). Kart "Engellendi" yazılır.
- Beklenen (gelince): bölüm sorumlusu onaylar; Ayarlar'daki limitin üstünde GM de onaylar; limit kodda sabit değildir.

**UAT-ALS-03 — Karma sipariş, kısmi kabul, tek borç** · P2T: Evet
- Rol: ALM, ALMM, DEPO, MUH · U/AT: U04 / AT-024, AT-026 · Karar: ALS-D129, YOL-D72, ALS-D140
- Ekran/adım: 1) Mal + hizmet satırlı sipariş (`/satinalma/siparisler/yeni`), onay. 2) DEPO malın bir kısmını kabul eder
  (`/satinalma/siparisler/:id` mal kabul paneli). 3) Siparişteki hizmet satırının kabulü: ekran yolu
  kodda doğrulanmadı (`/satinalma/hizmet-kabul-kontrolu` yalnız siparişsiz hizmetin kontrolüdür, ALS-D133); adım
  "Engellendi" (G31). 4) MUH faturayı
  `/satinalma/faturalar` (yayında değil, İP-27)'da siparişe eşler; açılana kadar bu adım "Engellendi".
- Beklenen: stok yalnız kabul edilen kg + adet kadar artar, kalan açık kalır; fatura tedarikçide **tek** borç açık kalemi
  üretir. Satır bazında onay YOL-D72'ye göre ilk canlı kullanımdan önce gereklidir (ALS-D140) ve **henüz yok** (İP-15):
  bu kart satır onayını doğrulamaz, siparişin tek onayla yürümesi "geçti" sayılmaz; satır onayı UAT-ALS-09'dadır.
- Negatif: kabul edilmeyen miktar faturaya eşlenince uyarı; aynı kabul iki faturaya bağlanamaz (adım 4 ile birlikte).

**UAT-ALS-04 — Siparişsiz / acil alış** · P2T: Evet
- Rol: DEPO, ALM, ALMM, MUH · U/AT: U05 / AT-027 · Karar: ALS-D136, ALS-D53
- Ekran/adım: 1) DEPO `/satinalma/siparissiz-kabul` fiziksel kabul. 2) Ticari inceleme (`/satinalma/faturalar/:id` paneli
  (yayında değil, İP-27)). 3) MUH fatura eşleşmesi (`/satinalma/faturalar/:id` (yayında değil, İP-27)). Adım 2–3 açılana kadar "Engellendi".
- Beklenen: siparişsiz kabul stoku artırır ve ticari incelemede bekler; fark kullanıcı onayı olmadan faturaya geçmez.
- Negatif: kabulü kaydeden aynı kaydın ticari onayını veremez.

**UAT-ALS-05 — Önce fatura, sonra mal** · P2T: Evet
- Rol: MUH, DEPO · U/AT: U06 / — · Karar: ALS-D137
- Ekran: **Henüz yok** ("mal bekleyen fatura" kuyruğu İP-14). "Engellendi".
- Beklenen (gelince): fatura siparişe bağlı bekler; stok maliyeti mal kabulünde oluşur; ödeme vadeye göre önerilir.

**UAT-ALS-06 — Gelen fatura fiyat/miktar farkı** · P2T: Evet
- Rol: MUH (eşler), MUHM (fark onayı), ALMM (negatif) · U/AT: U08 / AT-027 · Karar: ROL-D10
- Ekran/adım: 1) MUH `/satinalma/faturalar/:id` (yayında değil, İP-27) siparişten farklı fiyatla fatura eşler. 2) MUHM `/onaylarim`
  gelen fatura farkı onayı (onay kalemi adım 1'in eşlemesiyle doğar; adım 1 açılana kadar kart "Engellendi").
- Beklenen: fark onaylanmadan fatura kesinleşmez; onaydan sonra fark maliyete/cariye backend hesabıyla yansır.
- Negatif: siparişi onaylayan ALMM farkı onaylayamaz; fark toleransı Ayarlar'dadır (`/ayarlar/alis-fatura-fark-toleransi`).

**UAT-ALS-07 — Tedarikçi iadesi** · P2T: Evet
- Rol: ALM (kaydeder), ALMM/GM (maliyet istisnası onayı), DEPO · U/AT: U09 / AT-028 · Karar: ROL-D3
- Ekran/adım: 1) `/satinalma/siparisler/:id` tedarikçi iadesi paneli; kaynak kabul seçilir. 2) Maliyet istisnası varsa
  `/onaylarim`.
- Beklenen: stok kg + adet iade kadar düşer; tedarikçi carisi ters yönde etkilenir; iade kaynak sipariş, kabul ve fatura
  bağını korur (soy paneli).
- Negatif: kabul edilenden fazla iade reddedilir.

**UAT-ALS-08 — Mükerrer fatura uyarısı** · P2T: Evet
- Rol: MUH · U/AT: U28 / AT-057 · Karar: —
- Ekran/adım: `/satinalma/faturalar` (yayında değil, İP-27) içe aktarma; aynı belgeyi ikinci kez yükleme.
- Beklenen: mükerrer uyarısı; ikinci borç kaydı oluşmaz.

**UAT-ALS-09 — Karma siparişte satır onayı** · P2T: Evet
- Rol: ALM (hazırlar), ALMM (stok/hammadde satırı), sarf/bakım/depo satırında talebi açanın bölüm sorumlusu
  (üretim/depo için OPM; limit üstünde GM de onaylar, ALS-D136), GM (yatırım/bütçe dışı satır) ·
  U/AT: U04 / AT-004 · Karar: YOL-D72, ALS-D129, ALS-D140, ALS-D136
- Ekran: **Henüz yok** (İP-15). "Engellendi".
- Beklenen (gelince): her satırı türüne göre ilgili onaycı onaylar; sipariş satırların hepsi karara bağlanınca yürür;
  reddedilen satır siparişten düşer; limitler Ayarlar'dadır. Negatif: hazırlayan kendi satırını onaylayamaz.

**UAT-ALS-10 — Tedarikçi avansı, proforma ve mahsup** · P2T: Evet
- Rol: ALM, FIN (avans ödemesi), FINM (onay), MUH (mahsup onayı) · Karar: YOL-D72, ALS-D50, FNS-D144
- Ekran: **Henüz yok** (İP-15). "Engellendi".
- Beklenen (gelince): proformaya bağlı avans tedarikçi carisinde açık kalem olarak durur; bağlı fatura gelince sistem
  mahsubu önerir, muhasebe onaylar; kısmi mahsup mümkündür; mahsup yeni para hareketi üretmez; mahsup edilmeyen avans
  yaşlandırmada görünür.

**UAT-ALS-11 — Masraf merkezi ve demirbaş kartı** · P2T: Hayır
- Rol: ALM, MUH, MUHM · Karar: YOL-D72, FNS-D145, FNS-D146
- Ekran: **Henüz yok** (İP-15). "Engellendi".
- Beklenen (gelince): gider satırında masraf merkezi (bölüm + hat/tesis) zorunlu, stok alımında boş; proje ayrı ve isteğe
  bağlı alan. Demirbaş kartı FNS-D146'daki alanlarla açılır, alış faturasına bağlanır; amortisman alanı yoktur (YOL-D3).
- Not: P2T = Hayır, çünkü kart boyut ve kart verisi kurar, para/stok hareketi üretmez (Uygulama ayrıntısı, geri alınabilir).

### 2.2 Mal kabul (MKB)

**UAT-MKB-01 — Siparişe bağlı mal kabul (önce mal, sonra fatura)** · P2T: Evet
- Rol: DEPO (kaydeder), KNT/DEPO (tartım) · U/AT: U07, U08 / AT-039, AT-053, AT-064 · Karar: ROL-D14
- Ekran/adım: 1) `/lojistik/operasyon-isleri/satinalma` iş listesi. 2) `/satinalma/siparisler/:id` mal kabul paneli; kg
  ve adet girilir, etiket oluşur. 3) `/stok/pozisyonlar`, `/stok/hareketler`.
- Beklenen: stok kg + adet ve etiket artar; sipariş kalanı düşer; kabul "fatura bekliyor" durumundadır.
- Negatif: DEPO fiyat ve finans bakiyesini görmez; tartımı kaydeden düzeltemez (düzeltme OPM/GM).

**UAT-MKB-02 — Kabul farkı ve fazla teslim onayı** · P2T: Evet
- Rol: DEPO, OPM veya ALMM (onay) · U/AT: U08 / AT-026 · Karar: ROL-D36, ROL-D37
- Ekran/adım: fazla/eksik kabul → `/onaylarim` mal kabul partisi onayı.
- Beklenen: tolerans içindeki fark onaysız geçer, dışındaki onay bekler; tolerans Ayarlar'daki değerdir.
- Negatif: kabulü kaydeden aynı kaydın farkını onaylayamaz.

**UAT-MKB-03 — Kabul düzeltmesi (ters kayıt)** · P2T: Evet
- Rol: DEPO, OPM · U/AT: — / AT-007, AT-052 · Karar: AGENTS.md "silme yok"
- Ekran: `/satinalma/siparisler/:id` kabul düzeltme paneli.
- Beklenen: ilk kabul silinmez; düzeltme ayrı kayıt olarak stok kg + adedi düzeltir.

**UAT-MKB-04 — Fatura bekleyen kabuller listesi (değerlenmiş)** · P2T: Evet
- Rol: MUH, MUHM · Karar: FNS-D137 · Ekran: **Henüz yok** (İP-14). "Engellendi".

### 2.3 Satış: sipariş → sevk → fatura (STS)

**UAT-STS-01 — Talep/teklif → sipariş → onay** · P2T: Hayır
- Rol: SAT (hazırlar), SATM (onaylar) · U/AT: — / AT-023, AT-025 · Karar: SAT-D243, ROL-D3, ROL-D21
- Ekran/adım: 1) `/satis/talepler/yeni` veya `/satis/teklifler/yeni`. 2) `/satis/siparisler/yeni`. 3) SATM `/satis/onaylar`
  ve `/onaylarim?kaynak=satis`.
- Beklenen: aynı onay kalemi iki ekranda aynı durumla görünür; onaydan sonra kritik satır değişikliği onayı düşürür.
- Negatif: SAT sipariş onaylayamaz; SAT marj sütununu görmez (yalnız GM, SATM).

**UAT-STS-02 — Fiyat alt sınırı ve iskonto istisnası** · P2T: Hayır
- Rol: SAT, SATM · U/AT: — / AT-021 · Karar: ROL-D19
- Ekran/adım: alt sınır altında satır → `/onaylarim` fiyat/iskonto istisnası.
- Beklenen: sipariş istisna onayına gider; eşikler Ayarlar'dadır (`/ayarlar/iskonto-limitleri`, `/ayarlar/onay-esikleri`).

**UAT-STS-03 — Tahsis, kaynak ayrımı, aşırı tahsis reddi** · P2T: Evet
- Rol: SAT, DEPO, UPL · U/AT: U12 / AT-032, AT-033, AT-034, AT-036 · Karar: —
- Ekran/adım: `/satis/siparisler/:id` "Tahsis" sekmesi (`?sekme=tahsis`), `/stok/pozisyonlar` satır eylemi (tahsis);
  sipariş satırındaki "gelecek ayırmalar" bağlantısı
  (`/stok/satis-siparisleri/:salesOrderId/satirlar/:salesOrderLineId/gelecek-ayirmalar`).
- Beklenen: tahsis serbest miktarı düşürür, stok hareketi oluşturmaz; serbest bırakılınca kalan geri döner.
- Negatif: aynı etiket izin verilenden fazla tahsis edilemez; yüklemeye tutulan miktar başka siparişe kaynak olamaz.

**UAT-STS-04 — Yükleme talimatı → kantar → irsaliye → kısmi sevk** · P2T: Evet
- Rol: DEPO, KNT, OPM/SATM (irsaliye onayı) · U/AT: U13, U08 / AT-024, AT-053, AT-054 · Karar: ROL-D14, ROL-D5
- Ekran/adım: 1) `/lojistik/yukleme-talimatlari/yeni`. 2) `/lojistik/yukleme-talimatlari/:id` kantar tartımı ve irsaliye
  taslağı. 3) `/onaylarim` irsaliye onayı. 4) `/satis/sevkiyatlar`.
- Beklenen: stok kantar kg'ı ve adetle düşer; sipariş kalanı doğru; tartım farkı OPM onayına düşer.
- Negatif: tartımı giren farkı onaylayamaz; irsaliye onaylanmadan resmî belge çıkmaz.

**UAT-STS-05 — Plan üstü sevk ve fazla teslim** · P2T: Evet
- Rol: DEPO, OPM, SAT/SATM · U/AT: — / AT-024 · Karar: SAT-D30, SAT-D216
- Ekran: plan üstü sevk hazırlığı `/lojistik/yukleme-talimatlari/:id` paneli (yayında değil, İP-27), `/lojistik/plan-ustu-sevk-onay`
  (yayında değil, İP-27), `/onaylarim` fazla teslim talebi. Plan üstü sevk yolları açılana kadar kart "Engellendi".
- Beklenen: onay bandındaki fazla teslim "onay bekliyor" görünür; onaydan sonra "onaylı fazla teslim" işareti.
- Negatif: sevki yapan veya talebi açan kendi fazla teslimini onaylayamaz; blok eşiğinin üstü reddedilir.

**UAT-STS-06 — Faturaya hazır → satış faturası → ETTN eşleme** · P2T: Evet
- Rol: MUH (hazırlar/keser), MUHM/GM, FIN (adım 3, ETTN eşleme), SAT (negatif) · U/AT: U13 / AT-055, AT-065 · Karar: SAT-D202, YOL-D142
- Ekran/adım: 1) `/satis/faturaya-hazir`. 2) `/satis/faturalar`, `/onaylarim` fatura onayı. 3) FIN portalda kesilen
  e-Faturanın ETTN'sini `/finans/resmi-satis-faturalari` (yayında değil, İP-27)'nda eşler (rol–yetki taslağında
  `finance.official-sales-invoices.record` yalnız FIN'dedir); açılana kadar bu adım "Engellendi".
- Beklenen: müşteri açık kalemi oluşur; kaynak fiş `/muhasebe/kaynak-fisler` (yayında değil, İP-27)'de görünür (açılana kadar bu
  madde "Engellendi"); fatura sipariş satırının biriminde kesilir.
- Negatif: SAT faturayı görür ama kesemez; aynı sevk iki kez faturalanamaz.

**UAT-STS-07 — Müşteri iadesi** · P2T: Evet
- Rol: SAT (talep; `/satis/iadeler/yeni` `sales.returns.write` + `sales.orders.price.read` ister, DEPO açamaz), DEPO
  (iade tartımı), SATM/OPM (karar), MUH · U/AT: U14 / AT-028 · Karar: ROL-D3
- Ekran: `/satis/iadeler/yeni`, iade tartımı, `/onaylarim` iade kararı, `/raporlar/customer-returns`.
- Beklenen: stok kg + adet iade kadar artar; iade kaynak sipariş, sevk ve fatura bağını korur.

**UAT-STS-08 — Resmî fatura iptali** · P2T: Evet
- Rol: MUH, MUHM · U/AT: U15 / AT-007 · Karar: YOL-D142
- Ekran: `/satis/fatura-resmi-iptal`.
- Beklenen: iptal ters kayıtla yapılır, ilk fatura silinmez; açık kalem kapanır.

**UAT-STS-09 — Satış iptali → planlayıcı işi** · P2T: Evet
- Rol: SATM, UPL · Karar: URT-D113 · Ekran: **Henüz yok** (İP-19). "Engellendi".

**UAT-STS-10 — Fiilî araç çıkışı ve e-İrsaliye kanıtı** · P2T: Evet
- Rol: DEPO, OPM · U/AT: U23 / — · Karar: YOL-D142 · Ekran: **Henüz yok** (İP-13). "Engellendi".

**UAT-STS-11 — Kg / adet / hizmet birimleri** · P2T: Evet
- Rol: SAT, MUH · U/AT: U03 / AT-016, AT-045 · Karar: KIM-D66–KIM-D68, SAT-D480
- Ekran: `/satis/siparisler/yeni` satır birimi; `/satis/faturalar`.
- Beklenen: kg fiyatlı satırda fatura kantar kg'ıyla, adet fiyatlıda sevk adediyle; dönüşüm backend hesabıdır.
- Not: uzun ürünlerde adet/metre satış yolu ve sevkte çift miktar **henüz yok** (İP-18); o kısım "Engellendi".

### 2.4 Tahsilat ve ödeme (TAH)

**UAT-TAH-01 — Banka tahsilatı ve açık kalem kapama** · P2T: Evet
- Rol: FIN, GM (negatif) · U/AT: U13 / AT-058, AT-011 · Karar: ROL-D9, ROL-D11, SAT-D197
- Ekran/adım: 1) `/finans/tahsilatlar/yeni` taslak ve kayıt. 2) `/finans/dagitimlar` açık kaleme dağıtım.
  3) `/finans/acik-kalemler`, `/cari/:id` ekstre.
- Beklenen: banka bakiyesi artar; müşteri açık kalemi kapanır; ödeme ile banka hareketi çift yönlü bağlıdır; dövizli
  bakiye tek sayıya netleşmez.
- Negatif: GM tahsilat oluşturamaz (yalnız onaylar); DEPO tahsilat ekranını görmez.

**UAT-TAH-02 — Tahsilat ters kaydı** · P2T: Evet
- Rol: FIN (önerir), FINM/GM (onaylar) · U/AT: — / AT-007 · Karar: ROL-D3
- Ekran: `/finans/tahsilatlar/:id` ters kayıt önerisi, `/finans/ters-kayit-onaylari`.
- Beklenen: ters kayıt ayrı harekettir; açık kalem yeniden açılır. Negatif: öneren onaylayamaz.

**UAT-TAH-03 — Tedarikçiye banka ödemesi** · P2T: Evet
- Rol: FIN (taslak/kayıt), FINM/GM (onay) · U/AT: — / AT-058 · Karar: SAT-D197, FNS-D11
- Ekran: `/finans/odemeler/yeni`, `/onaylarim` ödeme onayı, `/finans/odemeler/:id`.
- Beklenen: onaydan sonra banka bakiyesi düşer, tedarikçi açık kalemi kapanır.
- Negatif: bakiye eksiye düşecekse (kredili hesap hariç) kayıt reddedilir; hazırlayan onaylayamaz.

**UAT-TAH-04 — Masraf ödemesi** · P2T: Evet
- Rol: FIN, FINM · Karar: ROL-D3 · Ekran: `/finans/masraf-odemeleri`, `/onaylarim` masraf ödemesi onayı.
- Beklenen: banka/kasa bakiyesi düşer; kaynak fiş oluşur.

**UAT-TAH-05 — Müşteri avansı dağıtımı** · P2T: Evet
- Rol: FIN · U/AT: U24 / AT-058 · Karar: FNS-D155
- Ekran: `/finans/dagitimlar`, `/finans/acik-kalemler`.
- Beklenen: avans açık kalem olarak durur ve faturaya dağıtılır; dağıtım yeni para hareketi üretmez.
- Not: tedarikçi avansı mahsup önerisi (FNS-D144) **henüz yok** (İP-15).

**UAT-TAH-06 — Cari bakiye virmanı** · P2T: Evet
- Rol: FIN · Karar: ROL-D11 · Ekran: `/finans/cari-bakiye-devri` (yayında değil, İP-27). "Engellendi" (açılana kadar).
- Beklenen: tek adımda kaydolur, iki cari ters yönde etkilenir, toplam değişmez.

**UAT-TAH-07 — Ödeme önerisi ve IBAN değişikliği uyarısı** · P2T: Evet
- Rol: FIN, FINM · Karar: CARI-DEC-004, KIM-D63 · Ekran: **Henüz yok** (İP-16). "Engellendi".

**UAT-TAH-08 — Çalışan masraf beyanı ve iş avansı** · P2T: Evet
- Rol: FIN, ilgili müdür · Karar: FNS-D142, YOL-D72 · Ekran: **Henüz yok** (İP-15). "Engellendi".

### 2.5 Çek ve senet (CEK)

**UAT-CEK-01 — Müşteri çeki alma** · P2T: Evet
- Rol: FIN · Karar: ROL-D11, ROL-D52 · Ekran: `/finans/musteri-cek-senetleri`.
- Beklenen: çek portföye girer, müşteri açık kalemi kapanır; tek hareket.

**UAT-CEK-02 — Müşteri çekinin tedarikçiye cirosu** · P2T: Evet
- Rol: FIN, FINM · Karar: FNS-D134, ROL-D52 · Ekran: `/finans/musteri-cek-senetleri`.
- Beklenen: çek portföyden çıkar, tedarikçi borcu kapanır. Negatif: portföyde olmayan çek cirolanamaz.

**UAT-CEK-03 — Kendi çekimizi verme ve vadede ödeme** · P2T: Evet
- Rol: FIN, FINM; MUHM/GM (okuma) · Karar: FNS-D134, ROL-D52 · Ekran: `/finans/verilen-cek-senetleri`.
- Beklenen: çek tedarikçi borcunu kapatır; vadede banka bakiyesi düşer. Negatif: SAT/DEPO tutarı görmez.

**UAT-CEK-04 — Karşılıksız / iade çek** · P2T: Evet
- Rol: FIN · U/AT: U25 / AT-007 · Karar: FNS-D134 · Ekran: `/finans/musteri-cek-senetleri` (karşılıksız/iade işaretleme).
- Beklenen: müşteri alacağı ters kayıtla yeniden açılır; ilk tahsil kaydı silinmez.

### 2.6 Kasa ve banka (KSB)

**UAT-KSB-01 — Banka ve kasa hesabı önerisi ve onayı** · P2T: Evet
- Rol: FIN (önerir), FINM (onaylar), GM (negatif) · Karar: ROL-D44, ROL-D47, SAT-D197
- Not: `finance.bank-account.propose` ve `.approve` Critical'dır (taslakta IK); tester izinlerin S-1a paketinde seçildiğini
  kontrol eder, seçilmemişse adım "Engellendi" (ortam/erişim).
- Ekran: `/finans/banka-hesaplari/yeni`, `/finans/kasa-hesaplari`, `/onaylarim` hesap onayı.
- Beklenen: onaydan sonra hesap kullanılabilir. Negatif: öneren onaylayamaz; GM banka hesabı listesini görmez.

**UAT-KSB-02 — Kasa/banka virmanı** · P2T: Evet
- Rol: FIN · U/AT: U26 / — · Karar: ROL-D11, FNS-D11 · Ekran: `/finans/virman`.
- Beklenen: iki hesap ters yönde etkilenir; eksi bakiyeye düşüren virman reddedilir.

**UAT-KSB-03 — Döviz defter değeri** · P2T: Evet
- Rol: MUH veya MUHM (hazırlar; `accounting.normal-journal.draft.create`), MUHM veya GM (onaylar;
  `accounting.normal-journal.draft.approve`, K) · U/AT: U26 / AT-011 · Karar: ROL-D3
- Not (Uygulama ayrıntısı, geri alınabilir): roller rol–yetki taslağının CSV'sine göre yazıldı. Taslağın onay akışları tablosu (akış 46) hazırlayan olarak
  FIN'i gösterir, ama CSV FIN'e `accounting.normal-journal.draft.create` vermez; FIN'in hazırlaması istenirse bu
  "taslakta eksik izin"dir ve YOL-D175'e göre `NEEDS-SINAN` olarak sorulur. FINM bu onay iznini taşımaz.
- Ekran: `/finans/doviz-defter-degeri-hazirla` (yayında değil, İP-27), `/finans/doviz-defter-degeri-onaylari` (yayında değil, İP-27). "Engellendi"
  (açılana kadar).
- Beklenen: kur backend'den gelir (TCMB kaynağı açılması insan kapısıdır, YOL-D114); fark kaynak fişe düşer.

**UAT-KSB-04 — Banka ekstresi içe aktarma ve eşleme** · P2T: Evet
- Rol: FIN, FINM/GM (okuma) · Karar: ROL-D25 · Ekran: `/finans/banka-ekstresi`.
- Beklenen: aynı ekstre ikinci kez yüklenince mükerrer satır oluşmaz; eşlenen satır hareketle bağlanır.

**UAT-KSB-05 — Hazine masası** · P2T: Hayır
- Rol: FIN, FINM, GM · U/AT: — / AT-011 · Ekran: `/finans/hazine-masasi`.
- Beklenen: para birimleri ayrı gösterilir. Negatif: SAT/DEPO ekranı görmez.

**UAT-KSB-06 — Kredi hesabı ve kredi hareketi** · P2T: Evet
- Rol: FIN, FINM, GM · Karar: FNS-D124, ROL-D44 · Ekran: `/finans/krediler` (yayında değil, İP-27), `/onaylarim` kredi onayları.
  "Engellendi" (açılana kadar).
- Beklenen: kredi kullandırımı banka bakiyesini ve kredi borcunu artırır. Not: açılış tarihli eski kullandırım runbook §14 A5.
- Not: kredi onayı (`finance.credits.approve`) Critical'dır; rol taslağında GM ve FINM hücreleri `IK`'dır (ROL-D44).
  Tester bu iznin S-1a paket onayında kişiye seçildiğini kontrol eder; seçilmemişse onay adımı "Engellendi" (ortam/erişim).

### 2.7 Stok sayım ve transfer (STK)

**UAT-STK-01 — Sayım ve sayım farkı onayı** · P2T: Evet
- Rol: DEPO (kaydeder), OPM (onaylar) · U/AT: U11 / AT-037 · Karar: ROL-D5, ROL-D28
- Ekran: `/stok/pozisyonlar` satır eylemi (sayım paneli), `/onaylarim` sayım onayı.
- Beklenen: fark neden ve onay olmadan kesinleşmez; onayla stok kg + adet düzelir.
- Negatif: sayımı kaydeden onaylayamaz.

**UAT-STK-02 — Aynı şirkette lokasyonlar arası transfer** · P2T: Evet
- Rol: DEPO, OPM · U/AT: U11 / AT-040 · Karar: KLN-D121
- Ekran: `/stok/transferler/planla`, `/lojistik/transfer-cikislari`, `/stok/transferler`, fazla kabul ve kayıp onayları
  (`/stok/transferler/fazla-kabul-onaylari`, `/stok/transferler/kayip-onaylari`).
- Beklenen: şirket toplam stoku değişmez, lokasyon değişir; kayıp yalnız onayla kesinleşir; tartı Ayarlar'a göre
  (`/ayarlar/depo-transfer-tartisi`).

**UAT-STK-03 — Hurda kaydı** · P2T: Evet
- Rol: DEPO/UOP, OPM · Karar: ROL-D5 · Ekran: `/stok/pozisyonlar` satır eylemi (hurda), `/onaylarim` hurda onayı.
- Beklenen: onayla stok düşer.

**UAT-STK-04 — Etiket bölme/birleştirme ve iz** · P2T: Evet
- Rol: DEPO, UOP · U/AT: U11 / AT-038, AT-039, AT-050 · Karar: —
- Ekran: `/stok/etiket/:id` dönüşüm paneli, `/stok/etiket-izi`.
- Beklenen: soy ağacı korunur; toplam kg + adet dönüşümde değişmez; çıktı etiketi kaynak girdilere geri izlenir.

**UAT-STK-05 — Fiziksel / mülkiyet / serbest miktar** · P2T: Evet
- Rol: OPM, SAT · U/AT: — / AT-029, AT-031, AT-035, AT-040 · Karar: KLN-D122
- Ekran: `/stok/pozisyonlar`, `/stok/hareketler`.
- Beklenen: fiziksel mevcut ile sahip ayrı; serbest miktarın her bileşeni kaynak kayda açılır.

**UAT-STK-06 — Eksi stok denemesi ve eksik uyarıları** · P2T: Evet
- Rol: DEPO, OPM · U/AT: — / AT-042 · Ekran: `/stok/eksi-stok-denemeleri`, `/stok/eksik-uyarilari`.
- Beklenen: eksiye düşüren hareket reddedilir ve deneme listede görünür.

### 2.8 Üretim ve fason (URT)

**UAT-URT-01 — Plan → önizleme → onay → emir** · P2T: Hayır
- Rol: UPL (hazırlar), OPM (onaylar) · U/AT: — / AT-041, AT-061, AT-062, AT-063 · Karar: URT-D2, ROL-D5, ROL-D9
- Ekran: `/uretim/plan/yeni`, `/uretim/plan/:id`, `/onaylarim` plan onayı, `/uretim/emirler`.
- Beklenen: girdi değişince önizleme düğmesiz güncellenir, kayıt oluşmaz; kaynağı hazır olmayan plan hazıra geçmez.
- Negatif: UPL onaylayamaz; eksik girdide eski sonuç güncel gibi kalmaz.

**UAT-URT-02…06 — Beş üretim motoru (boy kesme, dilme, boru/profil, boyama, soğuk hadde)** · P2T: Evet
- Rol: UPL, UOP (fiilî), OPM (kapanış) · U/AT: U16–U20 / AT-042…AT-048 · Karar: ROL-D9, URT-D14
- Ekran: `/uretim/emir/:id` fiilî kaydı, çıktı parçaları, maliyet ve soy panelleri.
- Kartlar: URT-02 boy kesme (AT-043), URT-03 dilme (AT-044), URT-04 boru/profil (AT-045), URT-05 boyama (AT-046,
  1./2. kalite URT-D14), URT-06 soğuk hadde (AT-047, URT-D114).
- Beklenen: girdi = çıktı + kalan + fire dengesi backend hesabıyla sağlanır; tüketim tahsis ve fiziksel mevcudu aşmaz;
  tolerans profili Ayarlar'dadır (`/ayarlar/uretim-tolerans-profilleri`).
- Negatif: tolerans dışı kütle farkı OPM onayı olmadan kapanmaz; UOP emri kapatamaz.

**UAT-URT-07 — Yeniden işleme** · P2T: Evet
- Rol: UPL, UOP · Karar: URT-D114 · Ekran: `/uretim/plan/yeni` (hatalı etiket girdi), `/uretim/emir/:id` soy paneli.
- Beklenen: yeniden işleme yeni emirle yapılır; iz zinciri korunur.

**UAT-URT-08 — Fiilî düzeltme** · P2T: Evet
- Rol: OPM veya UPL (`manufacturing.facts.correct` taslakta yalnız bu iki rolde; UOP düzeltme yapamaz, yalnız
  ilk kaydı girer) · U/AT: — / AT-052 · Ekran: `/uretim/emir/:id` çıktı düzeltme bölümü.
- Beklenen: önceki gerçekleşme silinmez; düzeltme zinciri görünür.

**UAT-URT-09 — Giden fason** · P2T: Evet
- Rol: DEPO, OPM, MUH · U/AT: U22 / AT-031 · Karar: KLN-D123
- Ekran: `/lojistik/fason-teslimler/yeni` (yayında değil, İP-27), `/lojistik/fason-teslimler/:id` (yayında değil, İP-27), `/stok/fason-ayirma-birak`.
  Fason teslim ekranları açılana kadar kart "Engellendi".
- Beklenen: gönderilen mal fasoncı lokasyonunda bizim stok görünür; kısmi dönüşte kalan açık kalır.
- Not: gerekçeli fire kaydının uçtan uca yolu İP-19'da "kısmen"dir; yoksa o adım "Engellendi".

**UAT-URT-10 — Gelen fason (müşteri malı)** · P2T: Evet
- Rol: DEPO, SATM, MUH · U/AT: U21 / AT-030 · Karar: KLN-D122
- Ekran: müşteri malı girişi **henüz yok** (İP-19); fason faturası onayı `/onaylarim` (satış fason faturası) vardır.
- Beklenen (gelince): müşteri malı şirket serbest stoku gibi satılamaz.

**UAT-URT-11 — İş merkezi duruş kaydı ve yük görünümü** · P2T: Hayır
- Rol: UOP, UPL · Ekran: **Henüz yok** (İP-19). "Engellendi".

### 2.9 Muhasebe fişi ve mizan (MUH)

**UAT-MUH-01 — Normal fiş hazırlama ve kesinleştirme** · P2T: Evet
- Rol: MUH (hazırlar), MUHM (kesinleştirir), GM (limit üstü) · U/AT: U27 / AT-004 · Karar: FNS-D136, ROL-D8, ROL-D26
- Ekran: `/muhasebe/normal-fisler/yeni`, `/muhasebe/normal-fis-onay/:id`, `/onaylarim`, `/muhasebe/fisler`.
- Beklenen: dengesiz fiş kaydedilmez; MUHM onayıyla kesinleşir; Ayarlar'daki limitin üstünde GM onayı da gerekir
  (limit adımının kodda olup olmadığı İP-17'de doğrulanır).
- Negatif: MUH onaylayamaz; MUH dönem ve yevmiyeyi yalnız okur.

**UAT-MUH-02 — Kontrol hesabı koruması ve gerekçeli istisna** · P2T: Evet
- Rol: MUH, MUHM, GM · Karar: FNS-D139 · Ekran: **Henüz yok** (İP-17). "Engellendi".

**UAT-MUH-03 — Fiş ters kaydı** · P2T: Evet
- Rol: MUH (önerir), MUHM/GM (onaylar) · U/AT: — / AT-007 · Karar: YOL-D176
- Ekran: öneri `/muhasebe/fisler/:id` paneli (yayında değil, İP-27); onay `/muhasebe/ters-kayit-onay/:id` (yayında değil, İP-27) (eksik okuma
  servisi yazılır, ekran kendi rotasıyla açılır; YOL-D176). "Engellendi" (açılana kadar).
- Beklenen: ilk fiş silinmez; ters fiş bağlı görünür.

**UAT-MUH-04 — Kaynak fişler ve kayıt kuyruğu** · P2T: Evet
- Rol: MUH, MUHM · U/AT: — / AT-065 · Ekran: `/muhasebe/kaynak-fisler` (yayında değil, İP-27), `/onaylarim` kaynak fiş onayı.
  "Engellendi" (açılana kadar).
- Beklenen: fatura, tahsilat ve stok olayları tek kaynak fişe bağlanır; aynı olay ikinci fiş üretmez.

**UAT-MUH-05 — Dönem açma, kapama, yeniden açma** · P2T: Evet
- Rol: MUHM (önerir/kapatır), GM (onay; yeniden açma yalnız GM) · U/AT: U27 / — · Karar: ROL-D12, ROL-D8
- Ekran: `/muhasebe/donemler`, `/muhasebe/donemler/yeni`.
- Negatif: kapalı döneme kayıt reddedilir; MUHM dönemi yeniden açamaz.

**UAT-MUH-06 — Mizan ↔ alt defter karşılaştırması** · P2T: Evet
- Rol: MUH (mizan, cari hesaplar), MUHM (ayrıca `/muhasebe/kontrol`; rol–yetki taslağında
  `accounting.posting-queues.read` GM ve MUHM'dedir) · Karar: YOL-D67, YOL-D64, FNS-D139 · Ekran: `/muhasebe/mizan`,
  `/muhasebe/cari-hesaplar`, `/muhasebe/kontrol`.
- Beklenen: mizan ile cari/banka/stok alt defterleri arasında fark 0 (çıkış ölçütü).
- Not: otomatik araç ve günlük fark raporu **henüz yok** (İP-08); gelene kadar runbook §5'teki elle karşılaştırma.

**UAT-MUH-07 — Mali sınıflandırma (150 ↔ 153)** · P2T: Evet
- Rol: MUH (hazırlar), MUHM (onaylar) · U/AT: U10 / — · Karar: ROL-D26, ALS-D138, FNS-D140
- Ekran: `/muhasebe/mali-siniflandirma` (yayında değil, İP-27), `/muhasebe/mali-duzeltme-onay`. Düzeltme sınıflandırma ekranında
  hazırlandığından kart açılana kadar "Engellendi".
- Beklenen: kesinleşmiş fişi etkileyen düzeltme farklı MUHM onayıyla uygulanır. Miktarlı mali sınıf virmanı **henüz
  yok** (İP-17).

**UAT-MUH-08 — Satış maliyeti ve maliyet farkları** · P2T: Evet
- Rol: MUH (hazırlar), MUHM (onaylar) · Karar: ROL-D3
- Ekran: `/muhasebe/sevk-smm-hazirla`, `/muhasebe/sevk-smm-onay`, `/muhasebe/fatura-satiri-smm`,
  `/muhasebe/alis-maliyet-farki-hazirla`, `/muhasebe/uretim-maliyet-farklari` ve onay/ters kayıt ekranları; hepsi
  (yayında değil, İP-27). "Engellendi" (açılana kadar).
- Beklenen: maliyet backend hesabından gelir; hazırlayan onaylayamaz; ters kayıt ayrı onaylıdır.

**UAT-MUH-09 — Mikro aktarım dosyası ve fiş no geri yazımı** · P2T: Evet
- Rol: MUH, MUHM · Karar: FNS-D138, FNS-D200, YOL-D168 · Ekran: **Henüz yok** (İP-17). "Engellendi" + geçici istisna
  kaydı; Ocak'ta Mikro'ya elle aktarım yolu kullanılır, İP-17 bitince kart koşulur.

**UAT-MUH-10 — Hesap eşlemeleri** · P2T: Hayır
- Rol: MUH (hazırlar), MUHM/GM (etkinleştirir) · Karar: FNS-D140 · Ekran: `/muhasebe/hesap-eslemeleri` (yayında değil, İP-27),
  `/onaylarim`. "Engellendi" (açılana kadar).

### 2.10 Cari, risk ve limit (RSK)

**UAT-RSK-01 — Taslak cari ve tamamlık kapısı** · P2T: Evet
- Rol: ALM (taslak açar; KIM-D63, YOL-D178), MUHM veya GM (aktive eder) · U/AT: U02 / AT-014 ·
  Karar: KIM-D63, KIM-D65, YOL-D178
- Not: rol–yetki taslağında `counterparty.parties.create` bugün yalnız GM ve MUHM'dedir (SAT-D192). YOL-D178'e göre
  ALM'ye bu izin ayrı bir rol taslağı PR'ıyla eklenir ve S-1a paketine girer; grant Sinan'ın paket onayıyladır
  (ROL-D30). İzni içeren paket test ortamına uygulanana kadar ALM'nin taslak açma adımı "Engellendi" (ortam/erişim)
  yazılır; aktivasyon adımı MUHM/GM ile koşulur. Taslak açmak için başka bir izin daha gerekiyorsa YOL-D175'e göre
  `NEEDS-SINAN` olarak sorulur.
- Ekran: `/cari/yeni`, `/cari/:id`.
- Beklenen: eksik kimlikli cari taslak kalır, sipariş hazırlığında kullanılabilir; fatura, irsaliye ve ödemede durur.
- Not: kimlik eksik kapı testi kodda kısmen (İP-16).

**UAT-RSK-02 — Mükerrer VKN ve çift ticari rol** · P2T: Hayır
- Rol: MUHM · U/AT: — / AT-009, AT-010, AT-013 · Ekran: `/cari/yeni`, `/cari/:id`, `/cari/sirkete-bagla` (yayında değil, İP-27)
  (şirkete bağlama adımı açılana kadar "Engellendi").
- Beklenen: aynı VKN'de kontrollü mükerrer uyarısı; müşteri ve tedarikçi rolü ayrı hesaplarla; pasif cari yeni işleme
  seçilemez.

**UAT-RSK-03 — Kredi limiti öner/onay** · P2T: Evet
- Rol: FIN (önerir), FINM/GM (onaylar; Critical) · Karar: FNS-D27, FNS-D45, FNS-D46, ROL-D44
- Ekran: `/finans/kredi-limitleri`, `/onaylarim` limit onayı, `/cari/:id`.
- Negatif: öneren onaylayamaz; SATM limiti okur ama değiştiremez (ROL-D7).

**UAT-RSK-04 — Risk aşımında sipariş/sevk ve risk istisnası** · P2T: Evet
- Rol: SAT/DEPO (ister), SAT/SATM/GM (onaylar) · U/AT: — / AT-022 · Karar: SAT-D153, SAT-D159, SAT-D352
- Ekran: `/satis/siparisler/:id`, `/lojistik/yukleme-talimatlari/:id`, `/onaylarim` risk istisnası.
- Beklenen: limit aşımı siparişi sessizce serbest bırakmaz; onaysız irsaliyeli sevk riske sayılır.
- Negatif: isteyen kendi talebini onaylayamaz.

**UAT-RSK-05 — Teminat** · P2T: Evet
- Rol: FIN, FINM · Karar: FNS-D57 · Ekran: `/finans/teminatlar`, `/cari/:id`.

**UAT-RSK-06 — Vergi kimliği / unvan değişikliği onayı** · P2T: Evet
- Rol: MUH/MUHM (önerir), GM/MUHM (onaylar; Critical) · Karar: ROL-D44 · Ekran: `/cari/:id`, `/onaylarim`.
- Negatif: öneren onaylayamaz.

**UAT-RSK-07 — Cari IBAN talep + onay akışı** · P2T: Evet
- Rol: FIN, FINM · Karar: CARI-DEC-004 · Ekran: **Henüz yok** (İP-16). "Engellendi".
- Not: talep + onay akışı yoktur; FIN'in doğrudan IBAN ekleme/pasife alma yolu `/cari/:id` IBAN panelinde vardır
  (`counterparty.party-ibans.manage`). Ara yol olarak kullanılabilir; kartı "geçti" yapmaz.

### 2.11 Onaylarım ve Work (WRK)

**UAT-WRK-01 — Onay kutusu, filtre, detay** · P2T: Hayır
- Rol: her onaycı rol · Karar: SAT-D243 · Ekran: `/onaylarim`, `/onaylarim?kaynak=satis`, `/onaylarim/:tur/:id`, `/onaylarim/kuyruk`.
- Beklenen: kalem, kaynak ekranla aynı durumu gösterir; kapanan kalem iki yerde de kapanır.

**UAT-WRK-02 — Onaycı seçimi** · P2T: Evet
- Rol: ALM, DEPO, ALMM, OPM · Karar: ROL-D37, YOL-D62 · Ekran: sipariş ve mal kabul formu.
- Beklenen: listede yalnız onay iznine sahip kişiler; iş seçilenin kutusuna düşer. Negatif: hazırlayan kendini seçemez.
- Not: seçim alanının bütün kayıt türlerinde var olduğu doğrulanmadı; yoksa o tür "Engellendi".

**UAT-WRK-03 — Süre, hatırlatma, yükseltme, sahipsiz onay** · P2T: Evet
- Rol: onaycı, GM · Karar: YOL-D17, ROL-D3 · Ekran: `/onay-takibi`, `/ayarlar/onay-sureleri`.
- Beklenen: süre dolunca hatırlatma, sonra yükseltme; otomatik onay/ret yok; onaycı kalmazsa müdür + GM'ye düşer.

**UAT-WRK-04 — Vekâlet** · P2T: Evet
- Rol: müdür rolleri (kendi vekâletini tanımlar; rol–yetki taslağına göre kendi vekâleti için ayrı izin aranmaz), GM/SYS
  (şirket vekâlet yönetimi, `work.delegations.manage`) · Karar: ROL-D4, ROL-D27 · Ekran: `/calisma-yonetimi`.
- Beklenen: süreli, zincirsiz vekâlet. Negatif: vekil yeni izin kazanmaz; SYS vekil olamaz; vekil hazırlayanın kendi
  kaydına karar yasağını aşamaz.

**UAT-WRK-05 — Görevlerim ve bildirimler** · P2T: Hayır
- Rol: bütün roller · Ekran: `/gorevlerim`, `/bildirimlerim`. "İşlerim dört görünüm" İP-21'de kısmen.

**UAT-WRK-06 — Geçici istisna iş kutusu** · P2T: Hayır
- Rol: proje sorumlusu, GM · Karar: YOL-D66 · Ekran: **Henüz yok** (runbook §14 A7; geçici yol paylaşımlı dosya).

### 2.12 Raporlar (RAP)

**UAT-RAP-01 — Rapor merkezi ve dışa aktarım** · P2T: Evet
- Rol: müdür rolleri + GM (dışa aktarım), DEPO (negatif) · Karar: YOL-D69, ROL-D24
- Ekran: `/raporlar`, `/raporlar/:id` (stok yaşlandırma, cari yaşlandırma, alacak yaşlandırma özeti, müşteri iadeleri).
- Beklenen: sayılar sunucuda hesaplanır; dosyaya yalnız ekranda görülen sütunlar yazılır; her indirme denetim kaydında
  (SYS gün sonu kontrolü, YOL-D173).
- Negatif: yetkisiz rapor listede görünmez; dışa aktarım izni olmayan indirme düğmesini görmez.

**UAT-RAP-02 — Satış raporları ve marj** · P2T: Evet
- Rol: SATM, GM, SAT (negatif) · Karar: ROL-D21 · Ekran: `/satis/raporlar`.
- Negatif: marj SAT ve SYS'de görünmez.

**UAT-RAP-03 — Denetçi paketi** · P2T: Hayır
- Rol: GM, MUHM · Karar: ROL-D13, YOL-D13 · Ekran: `/raporlar/denetci-paketi`.
- Beklenen: salt okuma dışa aktarımı; denetçiye sistem erişimi verilmez.

**UAT-RAP-04 — Yönetim ve ay sonu raporları** · P2T: Evet
- Rol: GM, MUHM · Karar: FNS-D132, FNS-D133, FNS-D137, YOL-D70, YOL-D71
- Ekran: grup mutabakatı, basit konsolidasyon, fatura bekleyen kabuller, proaktif uyarılar, yönetim görünümleri
  **henüz yok** (İP-14, İP-16, İP-21). "Engellendi".

### 2.13 Yetki ve rol ihlali denemeleri (YTK)

**UAT-YTK-01 — Persona-negatif menü ve URL** · P2T: Evet
- Rol: 15 aktif rolün her biri (KAL hariç) · U/AT: U30 / AT-001 · Karar: ROL-D6, ROL-D30
- Adım: her rol menüye bakar, sonra yetkisi olmayan bir ekranın adresini elle yazar (ör. DEPO `/finans/tahsilatlar`,
  SAT `/muhasebe/fisler`, SYS `/satis/raporlar`).
- Beklenen: menüde yalnız yetkili girişler; elle yazılan adres "yetkiniz yok" durumunu verir, veri göstermez.

**UAT-YTK-02 — Hazırlayan kendi kaydını onaylayamaz (modüller arası örnek)** · P2T: Evet
- Rol: ALMM, SATM, OPM, FINM, MUHM, GM · U/AT: — / AT-004 · Karar: ROL-D3, ROL-D28, YOL-D51, SAT-D304
- Adım: aynı kişi bir kaydı hazırlar ve onay kutusunda kendi kalemini açar (sipariş, sayım, ödeme, fiş).
- Beklenen: onay düğmesi kapalı veya komut reddedilir (komut düzeyinde; yalnız UI değil).

**UAT-YTK-03 — Fiyat, maliyet ve bakiye gizliliği** · P2T: Evet
- Rol: DEPO, SAT, SYS · Karar: ROL-D21, ROL-D6, SAT-D197 · Ekran: `/stok/pozisyonlar`, `/satis/siparisler/:id`, `/raporlar`, `/arama`.
- Beklenen: DEPO fiyat/finans bakiyesi görmez; SAT ve SYS marj görmez; aynı alanlar dışa aktarımda ve aramada da yoktur.

**UAT-YTK-04 — Rol atama önizlemesi ve görev ayrılığı uyarısı** · P2T: Evet
- Rol: SYS (kurgular), SYS yedeği (erişim onayı) · Karar: ROL-D28, ROL-D30, ROL-D34, ROL-D38
- Ekran: `/ayarlar/kullanicilar-ve-yetkiler`, `/ayarlar/kullanicilar-ve-yetkiler/roller/:id`.
- Beklenen: riskli birleşim uyarı verir, gerekçe zorunludur. Kaldırılan erişim/onaycısı olmayan iş önizlemesi İP-20'de
  kısmen; yoksa o adım "Engellendi". Test ortamında atama yalnız onaylı paketle yapılır (ROL-D30); canlı grant insan kapısıdır.

**UAT-YTK-05 — Erişim talebi ve onayı** · P2T: Evet
- Rol: herhangi bir rol (ister), SYS yedeği (onaylar) · Karar: ROL-D17, ROL-D34 · Ekran: `/onaylarim` erişim talebi.
- Negatif: talep eden kendi talebini onaylayamaz; GM+SYS kişisi erişim onayı veremez.

**UAT-YTK-06 — Yetki iptali her yerde** · P2T: Evet
- Rol: SYS, hedef rol · U/AT: U30 / AT-001 · Karar: ROL-D30
- Adım: açık oturumdaki kullanıcının rolü kaldırılır.
- Beklenen: menü, elle URL, onay kutusu, dışa aktarım ve AI paneli aynı kullanıcıya kapanır.

**UAT-YTK-07 — Çift rol** · P2T: Evet
- Rol: ROL-D38'deki birleşimler (ör. SAT + DEPO; MUH + DEPO) · U/AT: U01 / AT-004 · Karar: ROL-D38, ROL-D28
- Beklenen: iki rolün işleri görünür; kişi yine kendi kaydını onaylayamaz.

**UAT-YTK-08 — AI yetki sızdırmazlığı** · P2T: Evet
- Rol: DEPO, SAT · U/AT: T2-02 / AT-059, AT-060, AT-068 · Karar: ROL-D16, AI-D81
- Ekran: AI paneli (bayrak açıksa; test ortamında sağlayıcı anahtarı girilince, YOL-D68).
- Beklenen: AI kullanıcının göremediği veriyi cevapta, özette veya kaynakta açmaz; kalıcı değişiklik onaysız uygulanmaz.

**UAT-YTK-09 — Acil erişim** · P2T: Evet
- Rol: SYS, GM/vekil · Karar: ROL-D23, ROL-D29, ROL-D40 · Ekran: **Henüz yok** (İP-20). "Engellendi".

**UAT-YTK-10 — Personel ayrılışı** · P2T: Evet
- Rol: SYS · Ekran: **Henüz yok** (İP-20; oturum/iş/bildirim/indirme/AI kapanışı). "Engellendi".

### 2.14 Şirket ayrımı (SRK)

**UAT-SRK-01 — Şirket izolasyonu ve şirket değişimi** · P2T: Evet
- Rol: iki şirkette ayrı rolü olan kullanıcı · U/AT: U01 / AT-001, AT-002, AT-008 · Karar: YOL-D164, AGENTS.md (CompanyId)
- Adım: kullanıcı şirket A'da form açar, şirket B'ye geçer; listeler, `/arama` ve raporlar karşılaştırılır.
- Beklenen: yalnız yetkili şirket kayıtları; açık form sessizce diğer şirkete taşınmaz; arama yetkisiz kaydı sayı
  olarak da sızdırmaz.
- Not: şirket B, test ortamında açılan SENTETIK ikinci şirkettir; canlıda tek şirket kalır (YOL-D164). Bütün SRK
  kartları yalnız test ortamında koşar.

**UAT-SRK-02 — Şirketler arası transfer engeli** · P2T: Evet
- Rol: DEPO, OPM · Karar: KLN-D121, YOL-D164 · Ekran: `/stok/transferler/planla` (test ortamı, SENTETIK ikinci şirket).
- Beklenen: başka şirketin lokasyonu seçilemez veya komut reddedilir; şirketler arası mal satış + alış belgesiyle geçer.

**UAT-SRK-03 — Şirket bazlı rol** · P2T: Evet
- Rol: bir şirkette FIN olan, SENTETIK ikinci şirkette rolü olmayan kullanıcı · Karar: ROL-D39, YOL-D164
- Beklenen: ikinci şirkette finans ekranları ve onay kalemleri görünmez.

### 2.15 Uçtan uca zincirler (ZNC) — KAPANIS_PLANI §6 hafta 2

| Kart | Zincir | Bileşen kartlar | U | P2T | Not |
|---|---|---|---|---|---|
| UAT-ZNC-01 | Siparişten nakde | STS-01→03→04→06, TAH-01 veya CEK-01, MUH-04, MUH-06 | U13 | Evet | Kısmen: STS-06 adım 3 ve MUH-04 yayında değil (İP-27); Mikro aktarım adımı "Engellendi" + istisna (YOL-D168) |
| UAT-ZNC-02 | Tedarikten ödemeye | ALS-01, MKB-01, ALS-06, MUH-08, TAH-03 | U04, U07 | Evet | Kısmen: ALS-06 ve MUH-08 yayında değil (İP-27) |
| UAT-ZNC-03 | Fason (gelen + giden) | URT-09, URT-10 | U21, U22 | Evet | "Engellendi": URT-09 yayında değil (İP-27), URT-10 müşteri malı girişi henüz yok (İP-19) |
| UAT-ZNC-04 | Ay sonu | MUH-06, RAP-04, MUH-05 | — | Evet | Mizan–alt defter ve stok farkı 0 (YOL-D67) |
| UAT-ZNC-05 | Geç devir penceresi | — | — | Evet | **Henüz yok** (İP-07, YOL-D58) |
| UAT-ZNC-06 | Geri yükleme ve replay | Yedek runbook tatbikatı | U31 | Evet | BT sorumlusu; replay aracı henüz yok (İP-09); RPO/RTO `OPEN-017` |
| UAT-ZNC-07 | Gerçek iş günü | Bütün süreç sahipleri aynı gün kendi kartlarını | U32 | Evet | Takvim proje sahibinde (YOL-D67) |
| UAT-ZNC-08 | Belirsiz dış gönderim sorgusu | — | U29 | Hayır | "Engellendi" + geçici istisna; `OPEN-016` açık kalır, karar ve kod gelince koşulur (YOL-D171) |

## 3. Eşleme ve sayılar

### 3.1 U01–U32 → kart

| U | Kart(lar) | U | Kart(lar) |
|---|---|---|---|
| U01 | SRK-01, YTK-07 | U17 | URT-03 |
| U02 | RSK-01 | U18 | URT-04 |
| U03 | STS-11 | U19 | URT-05 |
| U04 | ALS-03, ALS-09 (henüz yok) | U20 | URT-06 |
| U05 | ALS-04 | U21 | URT-10 |
| U06 | ALS-05 (henüz yok) | U22 | URT-09 (İP-27) |
| U07 | MKB-01 | U23 | STS-10 (henüz yok) |
| U08 | ALS-06 (İP-27), MKB-01, MKB-02, STS-04 | U24 | TAH-05 |
| U09 | ALS-07 | U25 | CEK-04 |
| U10 | MUH-07 (İP-27) | U26 | KSB-02, KSB-03 (İP-27) |
| U11 | STK-01, STK-02, STK-04 | U27 | MUH-01, MUH-05 |
| U12 | STS-03 | U28 | ALS-08 (İP-27) |
| U13 | STS-04, STS-06, TAH-01, ZNC-01 | U29 | ZNC-08 (`OPEN-016`; YOL-D171) |
| U14 | STS-07 | U30 | YTK-01, YTK-06 |
| U15 | STS-08 | U31 | ZNC-06 |
| U16 | URT-02 | U32 | ZNC-07 |

U16–U20'nin motorlara tek tek eşlemesi depodaki belgelerde yazılı değildir; yukarıdaki sıra Uygulama ayrıntısıdır
(geri alınabilir).

### 3.2 AT → kart

Kartlara bağlanan AT'ler: 001–011, 013, 014, 016, 020–048, 050, 052–055, 057–065, 068. Kartı olmayan AT'ler:
012 (cari birleştirme), 015, 017, 018, 019, 049, 051 (kalite karantinası yok, URT-D14), 056 (OCR), 066, 067 (PDF/paylaşım),
069 (performans), 070 (geri yükleme; ZNC-06'da BT tatbikatı). Kritik küme AT listesi değil, P2T = Evet kartlarıdır (YOL-D165); kartı olmayan AT'ler kritik kümede değildir.

### 3.3 Kart sayıları

"Engellendi" sütunu kartın ana beklenen sonucunu koşturmayan engeli sayar: **henüz yok** (kodda yok), **İP-27**
(kodda var, sunucuda yayında değil) ve açık karar. "Kısmen" kartta bir adım veya beklenen madde engellidir, gerisi
koşulur. Sayım 15 Aralık 2026 tren-12 tabanındadır; İP-27 ekranları açıldıkça düşer (Uygulama ayrıntısı, geri alınabilir).

| Alan | Kart | Engellendi | Kısmen | P2T Evet |
|---|---|---|---|---|
| ALS Satınalma | 11 | 7 (ALS-02, ALS-05, ALS-09, ALS-10, ALS-11 henüz yok; ALS-06, ALS-08 İP-27) | 2 (ALS-03 İP-27 + satır onayı; ALS-04 İP-27) | 9 |
| MKB Mal kabul | 4 | 1 (MKB-04) | 0 | 4 |
| STS Satış | 11 | 3 (STS-09, STS-10; STS-05 İP-27) | 2 (STS-06 İP-27; STS-11) | 9 |
| TAH Tahsilat/ödeme | 8 | 3 (TAH-07, TAH-08; TAH-06 İP-27) | 0 | 8 |
| CEK Çek/senet | 4 | 0 | 0 | 4 |
| KSB Kasa/banka | 6 | 2 (KSB-03, KSB-06 İP-27) | 0 | 5 |
| STK Stok | 6 | 0 | 0 | 6 |
| URT Üretim/fason | 11 | 2 (URT-11; URT-09 İP-27) | 1 (URT-10) | 9 |
| MUH Muhasebe | 10 | 7 (MUH-02, MUH-09; MUH-03, MUH-04, MUH-07, MUH-08, MUH-10 İP-27) | 0 | 9 |
| RSK Cari risk/limit | 7 | 1 (RSK-07) | 1 (RSK-02 İP-27) | 6 |
| WRK Onaylarım/Work | 6 | 1 (WRK-06) | 0 | 3 |
| RAP Raporlar | 4 | 1 (RAP-04) | 0 | 3 |
| YTK Yetki | 10 | 2 (YTK-09, YTK-10) | 0 | 10 |
| SRK Şirket ayrımı | 3 | 0 (test ortamında SENTETIK ikinci şirketle, YOL-D164) | 0 | 3 |
| ZNC Zincirler | 8 | 3 (ZNC-05; ZNC-03 İP-27 + İP-19; ZNC-08 `OPEN-016`) | 2 (ZNC-01, ZNC-02 İP-27) | 7 |
| **Toplam** | **109** | **33** (henüz yok 19, İP-27 13, açık karar 1) | **8** | **95** (kritik küme, YOL-D165) |

Kritik kümede (P2T = Evet, 95 kart) engelli olan 28, kısmen olan 7 karttır; ALS-11, URT-11, MUH-10, WRK-06, ZNC-08
(engelli) ve RSK-02 (kısmen) kritik kümede değildir. Önceki sürümün sayımı (106 kart, 17 engelli + 3 kısmen) yalnız frontend rota
sabitine bakıyordu; review turu 1'de backend shell kaydı da denetlendi (YOL-D172).

## 4. Açık listesi (kodda henüz olmayanlar)

Her satır birleşik iş listesindeki bir İP'ye bağlıdır. G22–G27 kodda olup sunucuda yayında olmayan ekranlardır (İP-27;
YOL-D172): açma PR'ları 24 Aralık 2026'ya kadar birleşir ve prova-2'de denenir, 28–30 Aralık yalnız düzeltme ve kanıtı
geç kalan ekran içindir (YOL-D174). 30 Aralık 2026'da hâlâ kodda olmayan veya yayında olmayan satırın kartı
"Engellendi" yazılır ve YOL-D66 geçici istisna kaydına sahibi ve bitiş tarihiyle girer; P0/P1 değilse UAT çıkışını
durdurmaz. Para, stok veya yetki kaybına yol açan eksik P1 sayılır ve çıkışı durdurur (YOL-D167). Mikro aktarım
satırında (G13) Ocak'ta Mikro'ya elle aktarım yolu kullanılır, İP-17 bitince kart koşulur (YOL-D168). Bir eksiğin para,
stok veya yetki kaybına yol açıp açmadığını bulgu açılırken önem derecesiyle birlikte yazmak Uygulama ayrıntısıdır
(geri alınabilir). Kart sessizce "geçti" sayılmaz (YOL-D140).

| # | Eksik ekran / yol | Kart | U | İP |
|---|---|---|---|---|
| G1 | Gider alımı onay rotası ve limit | ALS-02 | — | İP-15 |
| G2 | Mal bekleyen fatura kuyruğu | ALS-05 | U06 | İP-14 |
| G3 | Talepten siparişe dönüşüm | ALS-01 (adım) | — | İP-14 |
| G4 | Fatura bekleyen kabuller (değerlenmiş) raporu | MKB-04, RAP-04 | — | İP-14 |
| G5 | Satış iptalinde planlayıcı işi | STS-09 | — | İP-19 |
| G6 | Fiilî araç çıkışı ve e-İrsaliye kanıt kapısı | STS-10 | U23 | İP-13 |
| G7 | Uzun ürünlerde adet/metre satış yolu, sevkte çift miktar | STS-11 (kısmen) | U03 | İP-18 |
| G8 | Ödeme önerisi ve IBAN uyarısı; cari IBAN talep + onay | TAH-07, RSK-07 | — | İP-16 |
| G9 | Tedarikçi avansı mahsup önerisi; masraf beyanı ve iş avansı | TAH-05 (not), TAH-08 | — | İP-15 |
| G10 | Gelen fasonda müşteri malı girişi; giden fasonda gerekçeli fire | URT-10, URT-09 | U21, U22 | İP-19 |
| G11 | İş merkezi duruş kaydı ve yük görünümü | URT-11 | — | İP-19 |
| G12 | Kontrol hesabı koruması ve istisna fişi | MUH-02 | — | İP-17 |
| G13 | Mikro aktarım dosyası, fiş no geri yazımı, miktarlı mali sınıf virmanı | MUH-09, MUH-07 (not) | U10 | İP-17 |
| G14 | Mizan ↔ alt defter aracı ve günlük fark raporu | MUH-06 (not) | — | İP-08 |
| G15 | Grup mutabakatı, basit konsolidasyon, proaktif uyarılar, yönetim görünümleri | RAP-04 | — | İP-16, İP-21 |
| G16 | Geçici istisna iş kutusu | WRK-06 | — | İP-10 (K2) |
| G17 | Acil erişim; personel ayrılışı; atama önizlemesinin eksik alanları | YTK-09, YTK-10, YTK-04 (kısmen) | — | İP-20 |
| G18 | Geç devir penceresi | ZNC-05 | — | İP-07 |
| G19 | Restore sonrası outbox/inbox replay aracı | ZNC-06 | U31 | İP-09 |
| G20 | Belirsiz dış gönderim sorgusu (**açık karara bağlı**, aşağıdaki not) | ZNC-08 | U29 | `OPEN-016` |
| G21 | Onaycı seçiminin bütün kayıt türlerinde varlığı (doğrulanmadı; ROL-D37) | WRK-02 | — | İP-20 (eşleme Uygulama ayrıntısı) |
| G22 | Satınalma: gelen fatura listesi, içe aktarma, detay, eşleme, fark onayı, kesinleştirme, siparişsiz ticari inceleme | ALS-03 (adım 4), ALS-04 (adım 2–3), ALS-06, ALS-08, ZNC-02 | U04, U05, U08, U28 | İP-27 |
| G23 | Lojistik: plan üstü sevk hazırlığı ve onayı; giden fason teslim ekranları | STS-05, URT-09, ZNC-03 | U22 | İP-27 |
| G24 | Finans: resmî satış faturası kaydı ve onayı (ETTN eşleme), cari bakiye devri, döviz defter değeri, krediler | STS-06 (adım 3), TAH-06, KSB-03, KSB-06, ZNC-01 | U13, U26 | İP-27 |
| G25 | Muhasebe: kaynak fişler, fiş ters kaydı (öneri + onay; okuma servisi YOL-D176), mali sınıflandırma, satış maliyeti ve maliyet farkı ekranları, hesap eşlemeleri, hesap planı | STS-06 (beklenen), MUH-03, MUH-04, MUH-07, MUH-08, MUH-10, ZNC-01, ZNC-02 | U10 | İP-27 |
| G26 | Cari: cariyi şirkete bağlama | RSK-02 (adım) | — | İP-27 |
| G27 | Ayarlar ve üretim: belge şablonları (hazırla/yayımla ayrı sayfa, YOL-D177), belge kimliği, banka kurumları, kasa sayım farkı, teminat oranı ve finans onay politikaları, fason vergi varsayılanları; üretim emrini yeniden açma | — (kartı yok) | — | İP-27 |
| G28 | Karma siparişte satır onayı | ALS-09, ALS-03 (beklenen) | U04 | İP-15 |
| G29 | Tedarikçi avansı ödemesi, proforma ve mahsup | ALS-10 | — | İP-15 |
| G30 | Masraf merkezi (bölüm + hat/tesis) ve demirbaş kartı | ALS-11 | — | İP-15 |
| G31 | Karma siparişte (ALS-D129) siparişli hizmet satırının kabul ekranı | ALS-03 (adım 3) | U04 | İP-14 |

**Açık karara bağlı satır (G20).** ZNC-08'in engeli kod eksiği değil, açık karardır (`OPEN-016`). YOL-D171'e göre
YOL-D167 gibi işlenir: kart "Engellendi" yazılır ve geçici istisna kaydına girer; P0/P1 değilse UAT çıkışını
durdurmaz. `OPEN-016` açık kalır; karar ve kod gelince kart koşulur. Bu belge U29 için bir politika seçmez.

**ZNC-06 (U31).** Engel G19'daki kod eksiğidir (İP-09) ve YOL-D167'ye göre işlenir. RPO/RTO hedefi `OPEN-017`
açıktır; bu belge hedef seçmez.

**İP-27 izinleri.** Test ortamında bu ekranların izinleri S-1a rol paketinden gelir; Sinan paketi test ortamı için bir
kez onaylar (ROL-D30); taslakta eksik izin çıkarsa ayrıca sorulur (YOL-D175). İP-27 hiçbir role izin vermez.

## 5. Yanıtlanan sorular ve kalan açıklar

İlk taslağın altı `NEEDS-SINAN` maddesi (Issue #1189 yorum 7739558480), review turu 1'in dört sorusu (yorum
7739934987), İP-27'nin dört sorusu (yorum 7740303026) ve review turu 2'nin üç sorusu (yorum 7740816424) yanıtlandı ve
`docs/decisions/SINAN_KARARLARI_2026-12-15_UAT.md`'ye yazıldı:

| # | Soru (özet) | Karar | Bu belgeye etkisi |
|---|---|---|---|
| 1 | U01 ve SRK kartları için ikinci şirket | YOL-D164 | SRK kartları test ortamında SENTETIK ikinci şirketle; canlıda tek şirket |
| 2 | "Kritik AT senaryoları" kümesi | YOL-D165 | Kritik küme = P2T = Evet kartları; süreç sahipleri imzalar |
| 3 | 3 Ocak canlı kritik senaryo kontrolü | YOL-D166 | Canlıda yeni kayıt yok; okuma + yükleme kontrolü; yazan senaryolar 4 Ocak'ta gerçek işle izlenir |
| 4 | Kodda olmayan ekranlarda UAT çıkışı | YOL-D167 | "Engellendi" + geçici istisna; P0/P1 değilse çıkışı durdurmaz; para/stok/yetki kaybı P1 |
| 5 | Mikro aktarım satırı | YOL-D168 | MUH-09 "Engellendi" + geçici istisna; Ocak'ta elle aktarım; İP-17 bitince koşulur |
| 6 | UAT-2 kanıtları ve bulgu kaydı | YOL-D169 | Proje sorumlusunun yönettiği şirket içi ortak klasör; 2027 sonuna kadar (YOL-D154) |
| 7 | YOL-D66 ile YOL-D167/D168 | YOL-D170 | İki aşama: UAT çıkışı ve canlı kararı açık istisnayla; kesin kabul bütün istisnalar kapanınca (şablon §7) |
| 8 | ZNC-08 (U29), `OPEN-016` | YOL-D171 | ZNC-08 "Engellendi" + geçici istisna; `OPEN-016` açık kalır (§4 G20 notu) |
| 9 | Kodda olup yayında olmayan ekranlar | YOL-D172 | Yeni İP-27; "(yayında değil, İP-27)" işareti, G22–G27, Ek A, §3.3 yeniden sayım |
| 10 | Kartlardaki audit kontrolü | YOL-D173 | N-ORT-4: kartı oynayan bakmaz; SYS gün sonu toplu kontrol (şablon §3.1) |
| 11 | İP-27 takvimi | YOL-D174 | Açma PR'ları 24 Aralık'a kadar, prova-2'de denenir; 28–30 Aralık yalnız düzeltme ve geç kanıt |
| 12 | İP-27 ekranlarının test ortamı izinleri | YOL-D175 | S-1a rol paketi, Sinan'ın tek onayı (ROL-D30); eksik izin ayrıca sorulur |
| 13 | Ters kayıt onay ekranının okuma servisi | YOL-D176 | MUH-03: servis yazılır, ekran kendi rotasıyla açılır |
| 14 | Belge şablonu ekranlarının ortak üst sayfası | YOL-D177 | Hazırla ve yayımla ayrı sayfa; izin ayrımı değişmez (Ek A) |
| 15 | Taslak cari açma: KIM-D63 ile rol taslağı (SAT-D192) | YOL-D178 | RSK-01: ALM taslak açar, MUHM/GM aktive eder; ALM izni ayrı rol taslağı PR'ıyla eklenip paket uygulanana kadar ALM adımı "Engellendi" |
| 16 | Kesin kabulün imzalayanı | YOL-D179 | Proje sahibi (Sinan); süreç sahipleri kendi alanlarındaki istisnaların kapandığını imzalar (şablon §6, §7.2) |
| 17 | SYS'nin `identity.audit.read` izni test paketinde | YOL-D180 | N-ORT-4: test ortamı S-1a paketinde SYS'deki kişiye verilir; canlı paketi ayrı sorulur |

Bu belgede açık `NEEDS-SINAN` kalmadı. Önceden açık olanlar sürer ve bu belge onları kapatmaz: `OPEN-016` (U29,
ZNC-08), `OPEN-017` (RPO/RTO, ZNC-06). Yeni bir açık çıkarsa (ör. İP-27 ekranlarında rol–yetki taslağında eksik izin,
YOL-D175) Issue #1189'a `NEEDS-SINAN` olarak yazılır.

## 6. Bağlantılar

- Kayıt şablonu: `docs/operations/UAT_KAYIT_SABLONU_v1.md`
- UAT kararları: `docs/decisions/SINAN_KARARLARI_2026-12-15_UAT.md` (YOL-D164–YOL-D180)
- Runbook: `docs/operations/CANLI_GECIS_RUNBOOK_v1.md` §9.1, §11, §14
- UAT planı: `docs/delivery/KAPANIS_PLANI_v1.md` §6; birleşik liste: `docs/delivery/CANLI_ONCESI_BIRLESIK_IS_LISTESI_v1.md`
- U01–U32: `docs/delivery/GEREKSINIM_IZLENEBILIRLIK_v1.md`; AT-001…070: `docs/master/GOYMEN_ERP_MASTER_RAPOR_V3.md` §29
- Roller ve izinler: `docs/delivery/ROL_YETKI_TASLAGI_v1.md` / `.csv`

## Ek A. İP-27 ekran listesi (yayında olmayan ekranlar)

Kaynak: backend shell kaydı (`src/backend/Modules/*/…/Shell/*ShellCapabilityProvider*.cs`), 15 Aralık 2026 tren-12
tabanı. `ImplementationAvailable = false` olan yetenekler normal sunucuda hiçbir kullanıcıya verilmez
(`ShellCapabilityService`); bunları açan profil yalnız tek kullanımlık E2E ortamındadır. Liste, derlenen kayıt
defterinin bütün sağlayıcıları okunarak çıkarıldı (E2E profil sağlayıcıları hariç). "Kontrol" = ekranın içindeki
eylem; rotası üst yeteneğinkidir. Açma sırası para ve stok kartlarının ekranlarıyla başlar (YOL-D172); açma PR'ları 24
Aralık 2026'ya kadar birleşir (YOL-D174). Ekranın yayına alınması kimseye izin vermez; test ortamında izin S-1a
paketinden gelir (YOL-D175).

| Modül | Yetenek (capability id) | Rota | Kartlar |
|---|---|---|---|
| Satınalma | `purchasing.invoices.list`; kontrol `purchasing.invoices.import` | `/satinalma/faturalar` | ALS-03, ALS-08 |
| Satınalma | `purchasing.invoices.detail`; kontroller `purchasing.invoices.match`, `purchasing.invoices.approve-variance`, `purchasing.invoices.finalize`, `purchasing.unordered-commercial-review.decide` | `/satinalma/faturalar/:invoiceId` | ALS-03, ALS-04, ALS-06, ZNC-02 |
| Lojistik | kontrol `logistics.shipments.plan-excess.prepare` | `/lojistik/yukleme-talimatlari/:instructionId` | STS-05 |
| Lojistik | `logistics.shipments.plan-excess.approve` | `/lojistik/plan-ustu-sevk-onay` | STS-05 |
| Lojistik | `logistics.subcontract-deliveries.list` | `/lojistik/fason-teslimler` | URT-09, ZNC-03 |
| Lojistik | `logistics.subcontract-deliveries.create` | `/lojistik/fason-teslimler/yeni` | URT-09, ZNC-03 |
| Lojistik | `logistics.subcontract-deliveries.detail`; kontroller `.load`, `.weigh`, `.weighing-correct`, `.ship`, `.issue` | `/lojistik/fason-teslimler/:instructionId` | URT-09, ZNC-03 |
| Finans | `finance.official-sales-invoices.record`; kontrol `finance.official-sales-invoices.withdraw` | `/finans/resmi-satis-faturalari` | STS-06, ZNC-01 |
| Finans | `finance.official-sales-invoices.approve` | `/finans/resmi-satis-faturasi-onaylari` | STS-06 (dolaylı) |
| Finans | `finance.party-balance-transfers.record` | `/finans/cari-bakiye-devri` | TAH-06 |
| Finans | `finance.cash-exchange-book-values.prepare` | `/finans/doviz-defter-degeri-hazirla` | KSB-03 |
| Finans | `finance.cash-exchange-book-values.approve` | `/finans/doviz-defter-degeri-onaylari` | KSB-03 |
| Finans | `finance.credits.workspace`; kontroller `finance.credits.propose`, `finance.credits.approve` | `/finans/krediler` | KSB-06 |
| Muhasebe | `accounting.source-vouchers.list`; kontrol `accounting.source-vouchers.approve` | `/muhasebe/kaynak-fisler` | MUH-04, STS-06, ZNC-01 |
| Muhasebe | kontrol `accounting.journal-reversals.propose` | `/muhasebe/fisler/:journalId` | MUH-03 |
| Muhasebe | `accounting.journal-reversals.approve` (okuma servisi eksik; YOL-D176) | `/muhasebe/ters-kayit-onay/:proposalId` | MUH-03 |
| Muhasebe | `accounting.fiscal-classifications.manage` | `/muhasebe/mali-siniflandirma` | MUH-07 |
| Muhasebe | `accounting.invoiced-shipment-costs.prepare` / `.approve` | `/muhasebe/sevk-smm-hazirla`, `/muhasebe/sevk-smm-onay` | MUH-08, ZNC-02 |
| Muhasebe | `accounting.invoiced-shipment-costs.reverse` / `.reverse-approve` | `/muhasebe/sevk-smm-ters-kayit`, `/muhasebe/sevk-smm-ters-kayit-onay` | MUH-08 |
| Muhasebe | `accounting.invoice-line-cogs.prepare` / `.approve` | `/muhasebe/fatura-satiri-smm`, `/muhasebe/fatura-satiri-smm-onay` | MUH-08 |
| Muhasebe | `accounting.purchase-cost-differences.prepare` / `.approve` | `/muhasebe/alis-maliyet-farki-hazirla`, `/muhasebe/alis-maliyet-farki-onay` | MUH-08, ZNC-02 |
| Muhasebe | `accounting.manufacturing-cost-differences.prepare` / `.approve` | `/muhasebe/uretim-maliyet-farklari`, `/muhasebe/uretim-maliyet-farki-onay` | MUH-08 |
| Muhasebe | `accounting.posting-mappings.read`; kontroller `.prepare`, `.activate` | `/muhasebe/hesap-eslemeleri` | MUH-10 |
| Muhasebe | `accounting.account-plan` | `/muhasebe/hesap-plani` | — |
| Cari | `cari.accounts.link` | `/cari/sirkete-bagla` | RSK-02 |
| Üretim | kontrol `manufacturing.orders.reopen` | `/uretim/emir/:orderId` | — |
| Ayarlar | `settings.document-templates.stok`; kontroller `documents.templates.inventory.prepare` / `.publish` (ayrı sayfa, YOL-D177) | `/ayarlar/belge-sablonlari/stok` | — |
| Ayarlar | `settings.document-templates.satis`; kontroller `documents.templates.sales.prepare` / `.publish` (ayrı sayfa, YOL-D177) | `/ayarlar/belge-sablonlari/satis` | — |
| Ayarlar | `settings.document-templates.lojistik`; kontroller `documents.templates.logistics.prepare` / `.publish` (ayrı sayfa, YOL-D177) | `/ayarlar/belge-sablonlari/lojistik` | — |
| Ayarlar | `documents.company-branding.manage` | `/ayarlar/belge-kimligi` | — |
| Ayarlar | `settings.bank-institutions.prepare` | `/ayarlar/banka-kurumlari` | — |
| Ayarlar | `settings.cash-count-difference-policies.prepare` | `/ayarlar/kasa-sayim-fark-politikalari` | — |
| Ayarlar | `settings.collateral-rate-policies.prepare` | `/ayarlar/teminat-oran-politikalari` | — |
| Ayarlar | `settings.finance-policies.prepare`; kontroller `.publish`, `.publish-critical` | `/ayarlar/finans-onay-politikalari` | — |
| Ayarlar | `settings.purchasing-subcontract-tax-default.manage` | `/ayarlar/alis-fason-vergi-varsayilani` | — |
| Ayarlar | `settings.sales-subcontract-tax-default.manage` | `/ayarlar/satis-fason-vergi-varsayilani` | — |

Toplam 65 yetenek (36 satır). `/finans/donem-islemleri` frontend'de bir toplama sayfasıdır (`shell/navigation.ts`);
yalnız `finance.cash-exchange-book-values.prepare` ve `finance.party-balance-transfers.record` girişlerini taşır ve
ikisi de yayında olmadığından boş kalır; kendi yeteneği yoktur.
