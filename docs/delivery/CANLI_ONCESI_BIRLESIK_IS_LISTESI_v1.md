# Canlı Öncesi Birleşik İş Listesi v1 (14 Aralık 2026)

Bu liste canlıya geçiş (1 Ocak 2027) öncesinde kalan bütün kod işlerini tek yerde toplar. Üç kaynağı birleştirir:

1. `docs/delivery/KAPANIS_PLANI_v1.md` iş paketleri (İP-01 … İP-26);
2. ekran paketleri H-1 … H-13 ve mevcut sistemle ekran karşılaştırmasından çıkan işler (E-01 … E-40);
3. 14 Aralık 2026 karar dosyaları: `SINAN_KARARLARI_2026-12-14_EKRAN_DEGERLENDIRMESI.md` ve açık PR #1380 (EK6).

Liste yeni karar vermez. Kararlar karar dosyalarındadır; burada yalnız iş, sıra, şerit ve risk yazılır. Eski ERP'nin
adı, ekran görüntüsü ve verisi yazılmaz; "mevcut sistem" denir (YOL-D141).

## 1. Takvim ve kurallar

| Tarih | Ne olur |
|---|---|
| 15–18 Aralık | Prova-1 öncesi son kod treni (ana oturumun planı) |
| 19–20 Aralık | Prova-1. Merge yok (GOV-D21). |
| 21–24 Aralık | Provalar arası. **24 Aralık: bütün yeni kod tren dalında yeşil** (YOL-D140). |
| 26–27 Aralık | Prova-2. Merge yok. |
| 28–30 Aralık | Yalnız prova-2 bulgularının düzeltmesi; yeni iş yok. İsteğe bağlı prova-3 28–29 Aralık (YOL-D94). |
| 1 Ocak 2027 | Canlı. Kullanım 4 Ocak'tan itibaren. |

Kurallar:

- İş PR'ları `claude/tren-<n>` dalına review ve yerel hızlı kontrollerle girer; tam CI ve pin üretimi tren
  head'inde yapılır (GOV-D8, GOV-D9). tren-11 kapandı; yeni işler tren-12'ye gider.
- K3 işlerinde (para, stok, yetki, migration, modüller arası sözleşme, `.github`) iki bağımsız exact-head review
  şarttır. Kesim tarihi bir kapıyı atlatma gerekçesi değildir.
- 24 Aralık'a yetişmeyen iş "canlı sonrası" olarak işaretlenir ve Issue #1189'a `NEEDS-SINAN` ile yazılır. Sessizce
  kaydırılmaz, yarım iş açık anahtarla canlıya alınmaz.
- İnsan kapıları değişmez: deployment, environment, secret, Settings etkinleştirme, grant/rol/Critical, production
  aktivasyonu, `OPEN-*` kapatma, `.claude/settings.json`. Yeni izin adları kodda açılır; rollere atanması Sinan'ındır.
- AI canlıda kapalı başlar. Bu listede AI işi yoktur; AI işleri ayrı karar dosyalarındadır (AI-D78 … AI-D85, açık
  PR #1382).

## 2. Mimari kurallar (her iş için)

Her PR şu değişmezleri korur (`AGENTS.md`):

- **Hesap backend'de.** Para, KDV, iskonto, vade farkı, kur, kg↔adet↔metre dönüşümü, kalan miktar, toplam ve alt
  toplam ekranda hesaplanmaz. Ekran, backend hesaplayıcısının sonucunu gösterir. Önizleme için salt okunur sunucu
  önizleme uç noktası kullanılır; ayrı hesap yazılmaz.
- **Yetki sunucuda.** Fiyat görme, "kendi / tüm kayıtlar" kapsamı ve dışa aktarım sunucu tarafında süzülür; ekranda
  gizlemek tek güvenlik değildir.
- **Şirket ayrımı.** Her yeni tablo ve okuma `CompanyId` ile süzülür; testlerde başka şirketin kaydı görünmez.
- **Kritik komut iskeleti.** Yetki, expected version, idempotency anahtarı, correlation/causation, audit; dış etkiler
  outbox ile (`k3-command-skeleton`).
- **Silme yok.** Pasife alma, iptal veya ters kayıt. Aynı para veya stok olayı ikinci hareket olarak yazılmaz.
- **Modül sınırı.** Bir modül başka modülün tablosuna yazmaz; görünen ad, stok ve risk okumaları sözleşmeli okuma
  portlarıyla gelir.
- **Migration.** Geri alınabilir ya da forward-fix planlı (`ef-migration-forward-fix`); recovery ve mimari guard
  pin'leri tren head'inde yeniden üretilir.
- **Ekran durumları.** Yükleniyor, boş, filtreli boş, yetkisiz, bulunamadı, çakışma, çevrimdışı, servis yok, bozuk
  yanıt (`frontend-screen-states`). Kullanıcı metinleri Türkçe ve metin dosyasında.

### 2.1 Ortak parçalar (bir kez yapılır)

Ekranlardaki eksiklerin çoğu aynı birkaç parçadan gelir. Önce bunlar yapılır, ekran işleri bunları kullanır.

| Kod | Parça | K | Kullanan işler |
|---|---|---|---|
| O-1 | Aranabilir cari seçici (GUID alanı yerine) | K1 | E-01, E-03, E-28, E-36, ekstre, limit, teminat |
| O-2 | Aranabilir ürün bulucu: ölçü/öznitelik filtresi, kullanılabilir stok | K2 | E-32, E-22, raporlar |
| O-3 | Okunur görünen ad portu (ürün kodu/adı, cari adı, belge no) | K2 | E-19, E-13, E-16, E-26 |
| O-4 | Detay iskeleti: belge no (kopyalanır), durum çipi, yapışkan eylem çubuğu, üstte sekmeler | K1 | E-06, E-08, E-16 |
| O-5 | Satır Giriş Masası + sunucu satır önizlemesi | K2 + K3 | E-32 |
| O-6 | Liste kiti: sunucu filtresi, URL'de filtre, yetkili tutar sütunu, para birimine göre alt toplam, "Excel'e aktar" + denetim kaydı | K2 | E-21, E-44, E-17 |
| O-7 | Sunucu PDF düğmesi | K1/K2 | E-07, E-24 |
| O-8 | Durum sözlüğü: ham kod yerine Türkçe etiket ve renk | K1 | E-02, E-29, transfer |

## 3. Kademeler

- **Z (zorunlu):** canlı olmadan olmaz; açılış, mutabakat, runbook, rol kataloğu, UAT ve "canlıdan önce" diye karara
  bağlanan işler.
- **A (24 Aralık hedefi):** Sinan'ın 1 Ocak öncesi istediği işler. Kapasite riski §7'de.
- **S (canlı sonrası):** kararla canlı sonrasına bırakılanlar veya dış bağımlılığı olanlar.

## 4. Kapanış planı iş paketleri (İP)

Durumlar ana oturumun 14 Aralık özetidir; her merge'de güncellenir.

| İP | Konu (kısa) | Kademe | Durum | Bağımlılık |
|---|---|---|---|---|
| İP-01 | Stok açılış partisi P2-b | Z | MAIN | — |
| İP-02 | Yarım parti, satır çıkarma, ön yüz | Z | MAIN | — |
| İP-03 | Cari açılış partisi P2-c | Z | MAIN | — |
| İP-04 | Kasa, banka, kredi açılışı P2-d | Z | Kısmen (kasa/banka) | — |
| İP-05 | Açık fatura bazlı açılış P2-e | Z | tren-11'de | P2-e3e (#1384) |
| İP-06 | Çek/senet portföy açılışı P2-f | Z | Kısmen (#1377 açık) | — |
| İP-07 | Geç devir penceresi | Z | Bekliyor | İP-02…06 |
| İP-08 | Mizan↔alt defter mutabakatı, durdurma mekanizması | Z | Bekliyor; prova-2 için gerekli | İP-03…06 |
| İP-09 | Restore replay, izleme, yedek alarmı | Z | Bekliyor | Ortam (Sinan) |
| İP-10 | Runbook (prova-1, prova-2, UAT, cutover, destek) | Z | Bekliyor; prova-1 öncesi gerekli | İP-08 |
| İP-11 | UAT kayıt şablonu ve senaryo kartları | Z | Bekliyor | — |
| İP-12 | Kalite kapıları (Python testlerini CI'a bağlama) | A | Bekliyor | `.github` K3 |
| İP-13 | Fiilî araç çıkışı olayı + e-İrsaliye kanıt kapısı | A | Bekliyor | — |
| İP-14 | Satın alma ekranları (talepten sipariş, satır kapatma, kuyruklar) | A | Kısmen (H-12, H-9, #1370) | E-33 ile birleşir |
| İP-15 | Gider ve onay rotaları, masraf, demirbaş | S | Bekliyor | YOL-D72 ayrıntıları (Sinan) |
| İP-16 | Cari taslak, IBAN talep + onay akışı | A | Kısmen (IBAN akışı yok) | — |
| İP-17 | Muhasebe: fiş yetkisi, Mikro aktarım dosyası (FNS-D200) | A | Bekliyor | Mikro örnek dosyası (Sinan) |
| İP-18 | Ürün/birim: çift miktar, satış birimi | A | Kısmen | Aile taslağı onayı (Sinan) |
| İP-19 | Üretim/fason/stok zinciri | A | Kısmen | — |
| İP-20 | Yetki: rol grupları, atama, negatif testler | Z | Kısmen | Q-PEOPLE (Sinan) |
| İP-21 | Raporlama/Work/UI (dışa aktarım, Raporlar menüsü, uyarılar) | A | Kısmen (#1383 açık) | E-31, E-44 ile birleşir |
| İP-22 | AI | S | Bekliyor | AI canlıda kapalı; ayrı kararlar |
| İP-23 | e-Belge temeli | S | Bekliyor | YOL-D142: canlıda portal + ETTN eşleme |
| İP-24 | Sinan teslimleri ve veri toplama | Z | Sürüyor | Sinan |
| İP-25 | UAT yürütme | Z | Bekliyor | İP-11 |
| İP-26 | Kalite takipleri | A | Sürüyor | — |

## 5. Ekran ve özellik işleri

Sütunlar: **K** = review sınıfı · **B** = boyut (S/M/L) · **Kd** = kademe · **Ş** = şerit (§6).

### 5.1 Ekran paketleri H-1 … H-13

| No | İş | K | Kd | Durum / not |
|---|---|---|---|---|
| H-1 | Ortak sayfa iskeleti (O-4, O-6 ile birleşir) | K1/K2 | A | Kademeli |
| H-2 | Hazine masası, kasa listesi, as-of bakiye | K2 | A | E-18, E-35 ile birlikte |
| H-3 | Günlük kasa/banka raporu | K2 | A | FNS-D204 |
| H-4 | Çek listesi sütun/filtre/toplam, giriş-çıkış bordrosu | K2 | A | #1377 açık (FNS-D185, FNS-D186) |
| H-5 | Çek toplu durum işlemi | K3 | A | FNS-D190 |
| H-6 | Cari 360 genişletme | K1/K2 | A | E-28 ile birlikte |
| H-7 | Ekstrede bilgi amaçlı TL karşılığı + alt özet | K3 | Z | FNS-D189, FNS-D205 |
| H-8 | Sipariş gerçekleşme sekmesi + sevkiyat raporu | K2 | A | YOL-D143 |
| H-9 | Sipariş satırı birim sütunları, toplam kutusu | K1 | — | Prova-1 öncesi |
| H-10 | Stok boy filtresi, lokasyon lejantı | K2 | — | Tamam (KLN-D146) |
| H-11 | Kur çipi, ana sayfa kur kartı | K1 | — | Tamam |
| H-12 | Satın alma listesi toplam kg, durum rozetleri | K1/K2 | — | Prova-1 öncesi; tutar sütunu E-21 (KLN-D150) |
| H-13 | Ön sipariş / bağlantı modeli | — | — | Kapandı: talep → teklif → sipariş (KLN-D143); bağlantı E-46 |

### 5.2 Hızlı kazanımlar (yalnız ön yüz, backend hazır)

| No | İş | Alan | K | B | Kd |
|---|---|---|---|---|---|
| E-01 | Cari 360'a "Tahsilat taslağı", "Çek/senet al", "Verilen çek", "Giden ödeme" bağlantıları; tahsilat listesinde cari seçicili "Yeni" | Finans | K1 | S | A |
| E-02 | Giden ödeme listesi: cari, banka, para birimi sütunları, Türkçe durum (O-8), tarih seçici; belge kimliği ve sürüm elle yazılmaz | Finans | K1 | S | A |
| E-03 | Limit, teminat ve ekstrede GUID alanları yerine cari seçici (O-1) | Finans | K1 | M | A |
| E-04 | Satış faturası detayında sunucunun satır, KDV grubu, toplam ve kur verisi | Satış | K1 | S | A |
| E-05 | Eski "fatura kaydı bu sürümde yok" notlarının kaldırılması | Satış | K1 | S | A |
| E-06 | Satış siparişi detayı: sekmeler ve eylem çubuğu üstte, belge no kopyala (O-4) | Satış | K1 | S | A |
| E-07 | Satın alma siparişi detayında "PDF indir" (uç var) | Satın alma | K1 | S | A |
| E-08 | Satın alma siparişi detayında sekmeler | Satın alma | K1 | M | A |
| E-09 | Satırdan "Mal kabul et", form çekmecede; telefona uygun | Satın alma | K1 | M | A |
| E-10 | Stok satır menüsüne "Etiket bas" ve "Transfer planla" | Stok | K1 | S | A |
| E-11 | Ürün kartından "Bu ürünün stoku" ve "Fiyat listeleri" bağlantıları | Ürün | K1 | S | A |
| E-12 | "Siparişi tamamla" gizlenmesin; pasif ve "eksik: …" yazsın | Satış | K1 | S | A |
| E-13 | Siparişten "Yükleme talimatı oluştur"; talimat listesinde cari adı; irsaliye no tıklanır | Satış/Lojistik | K1 | M | A |
| E-14 | Transfer ekranında sevk/iptal paneli görünürlük koşulunun doğrulanması (olası hata; açık PR #1099 ile çakışma kontrolü) | Stok | K1 | S | A |
| E-15 | Toplu mal kabul formu (backend hazır) | Satın alma | K1 | M–L | A |
| E-16 | Üretim emri detayı: sekmeler, yapışkan eylem çubuğu, mobil düzen | Üretim | K1 | M | A |
| E-17 | Satış faturası listesine "Excel'e aktar" (uç var; E-44 kuralıyla) | Satış | K1/K2 | S | A |
| E-18 | Kasa ana kayıt ekranı: liste, öneri/onay, pasife alma (backend hazır) | Finans | K1/K2 | M | Z |

### 5.3 Okuma ve uç nokta işleri (K2)

| No | İş | Alan | K | B | Kd | Karar |
|---|---|---|---|---|---|---|
| E-19 | Okunur görünen ad portu (O-3) | Çapraz | K2 | M | A | — |
| E-20 | Satın alma siparişi toplam kartı (net, KDV, tevkifat, ödenecek) | Satın alma | K2 | M | A | — |
| E-21 | Liste kiti (O-6): sipariş listelerinde yetkili tutar ve para birimine göre alt toplam | Çapraz | K2 | L | A | KLN-D150 |
| E-22 | Stok listesi: sunucu ürün toplamı, adet/metre sütunları | Stok | K2 | M | A | KIM-D146, KLN-D151 |
| E-23 | Hazır stok raporu | Stok/Rapor | K2 | M | Z | YOL-D143, YOL-D144 |
| E-24 | Sunucu PDF'leri: sevkiyat raporu, üretim fişi, cari ekstre, çek bordrosu | Çapraz | K2 | M | A | Şablon ekran incelemesinde |
| E-25 | Banka bakiyesi: hareket bakiyesi + ekstre bakiyesi yan yana, fark uyarısı | Finans | K2 | M | A | FNS-D203 |
| E-26 | Üretim emri listesi: okunur emir no, müşteri, sipariş, termin, filtreler | Üretim | K2 (+K3 seri) | M | A | URT-D120 |
| E-27 | Plan ↔ satış satırı bağlama ekranı + satış satırından "Üretim planı oluştur" | Üretim/Satış | K2/K3 | M | A | URT-D121 |
| E-28 | Cari 360'a "Tahsilatlar ve ödemeler"; cari listesine yetkili bakiye ve şehir | Cari | K2 | M | A | — |
| E-29 | Çek listesi filtreleri (durum, vade, banka) | Finans | K2 | S | A | H-4 ile |
| E-30 | Alış faturasında fatura ↔ kabul ↔ sipariş üç kolon karşılaştırma | Satın alma | K2 | M | A | — |
| E-31 | Raporlar menü grubu + sevkiyat raporu, cari bakiye listesi (para birimi bazında), irsaliye satış/alış/fark raporu | Rapor | K1/K2 | L | Z | YOL-D143, KLN-D140 (#1383) |

### 5.4 Para, stok, yetki, şema veya modüller arası işler (K3)

| No | İş | Alan | K | B | Kd | Karar |
|---|---|---|---|---|---|---|
| E-32 | Satır Giriş Masası (satış ve satın almada ortak): a) sunucu satır önizlemesi, b) tablo ızgarası + yapışkan toplam + klavye, c) ürün bulucu + kullanılabilir stok, d) cari durumu paneli, e) fiyat listesinden otomatik fiyat + sapma rozeti, f) iskonto tutarı ve vade farkı girişte, g) teklif toplamı + teklif PDF'i | Satış/Satın alma | K3 + K2 | L | A | SAT-D520 … SAT-D523 |
| E-33 | Talepten satın alma siparişi; talep satırı birden çok siparişe bölünür, kalan izlenir | Satın alma | K3 | M | A | ALS-D150 |
| E-34 | Satın alma siparişi detayında "Onaylarım'da karar ver" bağlantısı | Satın alma | K1 | S | A | ALS-D151 |
| E-35 | Kasa tahsilat/tediye hareketi, kasa bakiyesi, günlük rapor; dört göz | Finans | K3 | L | Z | FNS-D204 |
| E-36 | Cari mahsup ekranı (backend hazır) | Finans | K3 | M | A | FNS-D157, FNS-D180 |
| E-37 | Bildirim zili, okundu işareti, olay aboneliği | Platform | K3 | M | A | KLN-D153 |
| E-38 | Mal kabulde tedarikçi irsaliye no/tarihi, menşe, kalite | Satın alma/Stok | K3 (şema) | M | A | ALS-D152 |
| E-39 | Satış irsaliyesinde plaka, dorse, nakliye firması, şoför adı ve telefonu (maskeli); TC kimlik no saklama kararına kadar kapalı | Lojistik | K3 (şema) | M | A | LOJ-D31 |
| E-40 | Ürün sözlük/aile değer yönetimi: ürün yöneticisi, sürümlü, ikinci kişi onaylı | Ürün | K3 | M–L | A | KIM-D147, KIM-D148 |
| E-41 | DBS limit/boşluk takibi (müşteri ve tedarikçi yönü) | Finans | K3 | L | Z | FNS-D201, FNS-D3 |
| E-42 | Şirket kredi kartı takibi | Finans | K3 | M–L | Z | FNS-D201 |
| E-43 | Veri kapsamı "kendi / tüm kayıtlar" ve "fiyat görme" izni, sunucu tarafında; yeni izin adları | Platform/Çapraz | K3 | L | Z | ROL-D60 |
| E-44 | Bütün listelerde "Excel'e aktar", sunucuda dosya, denetim kaydı, fiyat izni yoksa fiyat sütunu yok | Platform/Çapraz | K3 | M–L | Z | KLN-D152 |
| E-45 | Cari ekstrede bilgi amaçlı TL karşılığı ve para birimi bazında alt özet (H-7) | Finans | K3 | M | Z | FNS-D189, FNS-D205 |
| E-46 | Bağlantı: satış sözleşmesi, sipariş satırının sözleşmeye bağlanması, kalan düşümü, "bağlantı kalan" raporu | Satış | K3 | L | A | SAT-D524 |
| E-47 | Satırdan taslak ürün kartı (ürün oluşturma yetkisiyle; onaysız satılmaz) | Ürün | K2/K3 | S–M | A | KIM-D145 |
| E-48 | Reddedilen taslak satın alma siparişini hazırlayanın gerekçeli iptali | Satın alma | K3 | M | Z | ALS-D144 |
| E-49 | Reddedilen belgenin onaya dönüşü (düzeltince otomatik + "Yeniden onaya gönder"), 26 onay türü | Çapraz | K3 | L | A | KLN-D142 |
| E-50 | Çek toplu durum işlemi (H-5) | Finans | K3 | M | A | FNS-D190 |
| E-51 | Yeniden deneme uyarı metinleri, bütün modüller | Çapraz | K1 | M | A | KLN-D141 (#1381 açık) |
| E-52 | Karşılıksız çek riski ve sınırı, yaşlandırmada "vadesi bugün" | Finans | K3 | M | A | #1380 EK6 kararları |

## 6. Şeritler

Codex bu projede çalışmıyor; backend ve ön yüz Claude şeritlerindedir (GOV-D25). Her şerit kendi dikey dilimini uçtan
uca (backend, OpenAPI, gerçek SQL, ön yüz, Vitest) yapar. Şeritler arasında dosya çakışması olursa sıra Issue #1189'a
yazılır.

| Şerit | İşler | Not |
|---|---|---|
| Ş1 Satış | E-04, E-05, E-06, E-12, E-13, E-17, E-32, E-46, E-47, H-8, H-9 | E-32 en büyük iş; önce O-5 önizleme uç noktası |
| Ş2 Satın alma | E-07, E-08, E-09, E-15, E-19, E-20, E-30, E-33, E-34, E-38, E-48, İP-14 | E-48 ayrı K3 dilim |
| Ş3 Stok ve ürün | E-10, E-11, E-14, E-22, E-23, E-40, İP-18 | E-14 için #1099 kontrolü |
| Ş4 Finans ve cari | E-01, E-02, E-03, E-18, E-25, E-28, E-29, E-35, E-36, E-41, E-42, E-45, E-50, E-52, H-2, H-3, H-6 | Açılış şeridi (İP-04…08) ve H-4 (#1377) ile dosya paylaşır |
| Ş5 Platform, üretim, lojistik, rapor | E-16, E-21, E-24, E-26, E-27, E-31, E-37, E-39, E-43, E-44, E-49 | E-43 ve E-44 bütün listelere dokunur; önce platform parçası |
| Açılış şeridi | İP-04 … İP-08 | Ayrı oturum |
| UX şeridi | E-51, H-4, Glass takipleri | Ayrı oturum |
| Ana oturum | İP-10, İP-11, İP-20, İP-21 (#1383), İP-24, İP-25, tren yönetimi | — |

Sıra: önce ortak parçalar (O-1, O-4, O-6, O-8, E-43 sunucu süzgeci), sonra ekran işleri. Z kademesi her şeritte
önce gelir.

## 7. Riskler ve dürüst kapasite notu

- **Kapsam büyük.** Bu listede 50'den fazla iş var; 20'den fazlası K3 ve her biri iki bağımsız review ister. 15–24
  Aralık arasında 8 iş günü, 19–20 Aralık'ta merge yok. Hepsinin 24 Aralık'ta yeşil olması paralel şeritlerle bile
  yüksek risklidir.
- **Önce Z.** Kapasite yetmezse Z kademesi (İP açılış zinciri, İP-08, İP-10, İP-20, E-18, E-23, E-31, E-35, E-41,
  E-42, E-43, E-44, E-45, E-48) önce biter. A kademesinden yetişmeyenler 24 Aralık'ta Sinan'a liste olarak yazılır
  (YOL-D140).
- **Provada denenmeyen kod.** 24 Aralık'tan sonra giren kod prova-2'de denenmez; bu yüzden kesim kaydırılmaz.
- **Sinan'a bağlı olanlar.** İP-09 (ortam), İP-17 (Mikro örnek dosyası), İP-18 (aile taslağı), İP-20 (Q-PEOPLE),
  E-43 rol ataması (ROL-D60), E-39 TC kimlik no saklama süresi (LOJ-D31).
- **Çakışma.** E-43 ve E-44 bütün liste uçlarına dokunur; diğer şeritlerin liste işleriyle aynı dosyaları değiştirir.
  Bu yüzden platform parçası önce gelir, ekranlar sonra bağlanır.
- **Açık eski PR'lar.** #1099 (transfer sevki), #1102, #1109 (kasa ana kaydı), #1150, #1155, #1093/#1097 ve #760
  bu listedeki işlerle örtüşebilir. Her şerit işine başlamadan önce ilgili eski PR'a bakar: yeniden kullan, kapat
  veya güncelle.

## 8. Alınmayacaklar

Mevcut sistemdeki şu davranışlar alınmaz (YOL-D145): ürün kartından doğrudan stok düzeltme; elle ürün kodu; belge
kanıtı olmadan transfer ve irsaliyeyi tek kayıtta oluşturma; ekranda birim formülü; örtük durum değişikliği; elle kur
bülteni; elle net tonaj; irsaliye ve fatura akışına paralel serbest fatura; onaysız iki yönlü dış muhasebe aktarımı;
kullanıcı başına tek rol; yalnız ekranda verilen "hepsi" kapsamı; ana sayfada haber ve hava durumu; ikincil kur
modeli (FNS-D202); toplu "satışa hazır" bayrağı (KIM-D148); teklifte stok rezervi (SAT-D525).

## 9. Güncelleme

Bu liste her merge'de ilgili satırın Durum/Kd sütunuyla güncellenir. Yeni iş eklenirse kaynağı (karar veya İP) yazılır.
