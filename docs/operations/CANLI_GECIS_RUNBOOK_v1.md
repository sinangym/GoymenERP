# Canlıya Geçiş Runbook'u v1 (İP-10)

- Tarih: 15 Aralık 2026
- İş paketi: `docs/delivery/KAPANIS_PLANI_v1.md` İP-10 (P33-02, P33-06, P33-11, P2-3)
- Dayandığı kararlar: YOL-D56, YOL-D64, YOL-D66; ayrıca YOL-D58, YOL-D67, YOL-D87, YOL-D88, YOL-D89, YOL-D94,
  YOL-D140, GOV-D21 ve bu belgede adı geçen diğer kararlar.
- İlgili belgeler: `docs/operations/CANLI_ORTAM_KURULUM_REHBERI_v1.md`,
  `docs/operations/YEDEK_GERI_YUKLEME_RUNBOOK_v1.md`, `docs/operations/veri/acilis_sablonlari/README.md`,
  `docs/migration/CUTOVER_RUNBOOK.md`, `docs/delivery/CANLI_ONCESI_BIRLESIK_IS_LISTESI_v1.md` §1.

Bu belge karar üretmez. Karar dosyalarında olmayan her nokta ya "Uygulama ayrıntısı (geri alınabilir)" diye
işaretlidir ya da §14'te `NEEDS-SINAN` olarak yazılıdır. Çelişkide karar dosyası geçerlidir.

Depo herkese açıktır. Bu belgede kişi adı, firma adı, tutar, adres veya parola yoktur. Kişi–rol ve kişi–nöbet
eşlemesi depoya girmez (YOL-D87); depo dışındaki listede tutulur. Eski uygulamaya "mevcut sistem" denir (YOL-D141).

---

## 1. Kapsam ve takvim

İlk canlı kullanım ve provalar yalnız pilot şirketle yapılır. Diğer grup şirketleri, pilot şirketin işletme
kabulü tamamlanınca aynı runbook'la eklenir (YOL-D56).

| Tarih | Aşama | Dayanak |
|---|---|---|
| 19–20 Aralık 2026 | Prova-1 (SENTETIK veri, teknik prova). Merge yok. | YOL-D87, YOL-D89, GOV-D21 |
| 21–24 Aralık 2026 | Eşleme düzeltmesi; 24 Aralık'ta bütün yeni kod tren dalında yeşil | YOL-D140 |
| 21–30 Aralık 2026 | UAT (önce prova-1 verisiyle) | YOL-D88 |
| En geç 23 Aralık 2026 | Gerçek Mikro dökümleri gelir | YOL-D89 |
| 26–27 Aralık 2026 | Prova-2 (gerçek döküm, Mikro mutabakatı). Merge yok. | YOL-D87, YOL-D94, YOL-D140 |
| 28–29 Aralık 2026 | Gerekirse düzeltilmiş prova-3 (GM seçer) | YOL-D94 |
| 28–30 Aralık 2026 | Yalnız prova-2 bulgularının düzeltmesi | YOL-D140 |
| 30 Aralık 2026 | Yedek geçici istisnasının son tarihi | YOL-D90, YOL-D97 |
| 31 Aralık akşamı – 3 Ocak 2027 | Geçiş (cutover); açılış bakiyeleri 31.12.2026 itibarıyla | YOL-D87 |
| 3 Ocak 2027 akşamı | "Devam/dur" kararı: Genel Müdür | YOL-D87 |
| 4 Ocak 2027 | ERP günlük kullanıma girer | YOL-D87 |
| 4–15 Ocak 2027 (iş günleri) | Destek nöbeti | YOL-D64, YOL-D87 |

Değişmeyen hedefler (YOL-D64, YOL-D87, YOL-D97):

- Para ve adette fark toleransı **0**; kg'de kantar politikası geçerlidir.
- RTO 4 saat. RPO sunucu arızasında 15 dakikadır; tesis kaybında en çok bir haftalık veri kaybı kabul edilmiştir.
- Durdurma koşulları: açıklanamayan para farkı, kritik yetki ihlali, geri yükleme (restore) başarısızlığı.
  Durdurma halinde Şubat başına kadar Mikro'da devam edilir.

## 2. Roller ve sahipler

Bu belgede yalnız rol adı kullanılır. Kısaltmalar rol–yetki taslağındaki kodlardır.

| Rol | Bu runbook'taki görevi |
|---|---|
| Sinan | Takvim, UAT son kararı, canlı (production) aktivasyonu, rol paketi onayı, `OPEN-*` kapatma (YOL-D67, ROL-D30) |
| Genel Müdür (GM) | Cari ve stok açılış dosyası onayı; prova-2 başarısızsa erteleme/prova-3 seçimi; 3 Ocak "devam/dur"; destek döneminde durdurma (ROL-D32, YOL-D94, YOL-D87) |
| Finans Müdürü (FINM) | Finans açılış onayı; cari ve stok açılış dosyasında GM'nin yedek onaycısı (ROL-D41, ROL-D45) |
| Muhasebe Müdürü (MUHM) | Cari açılış dosyasını hazırlar ve yükler; maliyet dosyasında onaycı (hazırlayan değilse) (ROL-D41) |
| Muhasebe (MUH) | Açılış stok maliyeti dosyasını hazırlar; 150/153 mutabakatı (ROL-D41, YOL-D92) |
| Operasyon Müdürü (OPM) | Açılış stok sayımını kaydeder (ROL-D41) |
| Finans (FIN) | Finans açılış bakiyelerini, çek/senet ve açık kalem dosyalarını önerir/gönderir (ROL-D41) |
| Sistem yöneticisi yedeği (SYS yedeği) | Yükleme desteği; destek döneminde koordinatör (YOL-D87) |
| BT sorumlusu | Sunucu, test ortamı, VPN, yedek, geri yükleme, ortam ayarları (YOL-D90) |
| Süreç sahipleri ve yedekleri | UAT senaryoları, imza, destek nöbeti (YOL-D67, YOL-D87) |
| Mali müşavir | S-3 hesap eşleme şablonunu Muhasebe ile doldurur/onaylar (KAPANIS_PLANI §5 S-3) |
| Claude şeridi | Prova talimatı, mutabakat raporu, senaryo kartları, hata düzeltmeleri (kod kapılarıyla) |

Her dosyada hazırlayan onaylayamaz (YOL-D51, SAT-D304).

**İnsan kapıları (bu runbook hiçbirini açmaz):** sunucu ve ortam kurulumu (deployment, environment), gizli
anahtarlar (secret), GitHub Settings etkinleştirmeleri, rol/izin/Critical ataması (grant), production
aktivasyonu, `OPEN-*` kapatma, TCMB kur kaynağını açma (YOL-D114), e-Belge entegratörü ve dış servis
aktivasyonu (YOL-D142), outbox dağıtıcısını açma (yedek runbook'u §7 adım 8, S14), AI bayrakları (AI-D81).
Bu adımlar her zaman Sinan'ın somut kararını ister.

## 3. Her aşamada ortak kurallar

1. Prova ve UAT test ortamında yapılır. Test ortamı canlıdan ayrıdır ve VPN arkasındadır (YOL-D90).
2. Test ortamında dış etkiler test sağlayıcısına, Mikro aktarımı ayrı klasöre, e-posta test kutusuna gider
   (YOL-D67, KAPANIS_PLANI §6).
3. **Canlıya SENTETIK veri asla girmez** (YOL-D89).
4. Açılış dosyalarında tarih hücresi boş bırakılır; her provada o provanın kesim tarihiyle doldurulur; canlıda
   31.12.2026 kesimi kullanılır (YOL-D83).
5. Dosyalar yalnız CSV (UTF-8, virgül ayraçlı) yüklenir. Türkçe Excel'in `;` ayraçlı çıktısı reddedilir.
   Dönüştürme `xlsx_to_csv.py` ile yapılır (şablon README'si).
6. Onaylanan dosya değişmez. Hatalı satır gerekçeyle çıkarılır ve düzeltilmiş dosyayla yeniden yüklenir
   (YOL-D55, YOL-D61). Yanlış yüklenen evrakı yükleyen dışında bir yetkili ters kaydeder; silme yoktur
   (YOL-D117).
7. Prova günlerinde merge yoktur (GOV-D21, YOL-D140). Kesim tarihi bir kod kapısını atlatma gerekçesi değildir.
8. Canlıdan önce zorunlu bir iş yetişmezse sessizce kaydırılmaz; YOL-D94 durdurma kuralı ve `NEEDS-SINAN`
   uygulanır (YOL-D140).
9. Mutabakat raporu provada teknik araçla çıkarılır ve Sinan'a depo dışında verilir (YOL-D125).

## 4. Açılış verisi yükleme sırası

Sabit sıralar karardır: kasa/banka hesapları bakiye dosyasından önce tanımlanır (YOL-D83); çek/senet dosyası
açık alacak dosyasından önce yüklenir (YOL-D126). Diğer sıra bağımlılıktan çıkar ve
**Uygulama ayrıntısı (geri alınabilir)**'dır.

| # | Veri | Yol | Hazırlar → Onaylar | Not |
|---|---|---|---|---|
| 0 | Şirket kurulumu (S-1b), Ayarlar limit/eşik (S-7), rol paketi (S-1a) | Kurulum, Ayarlar | BT / Sinan | Rol paketi insan kapısı (ROL-D30); S-7 değerleri depoya yazılmaz (YOL-D91) |
| 1 | Mikro hesap eşleme (S-3) | Ayarlar | MUH + mali müşavir | KLN-D7: Ayarlar'dan değiştirilebilir |
| 2 | Ürün kartları (S-2) | Ürün kartı | Süreç sahibi / Sinan | Sayım dosyası ERP ürün koduyla yazılır (KIM-D90) |
| 3 | Kasa ve banka hesapları | Tek tek, öner + onayla | FIN → yetkili onaycı | Kısa hesap kodu verilir (YOL-D83, YOL-D127) |
| 4 | Cari (`counterparties`) | Dosya | MUHM → GM (yedek FINM) | Son 2 yıl hareketli veya bakiyeli cariler (KIM-D110) |
| 5 | Stok sayımı (`Sayim`) | Dosya | OPM → GM (yedek FINM) | Etiket bazında; emanet/fason ayrı satır (YOL-D82); yalnız çelik stoku (YOL-D104) |
| 6 | Stok açılış maliyeti | Tek tek, onaylı (toplu yol P2-b) | MUH → GM veya MUHM | Mikro kodu bazında kg maliyeti (YOL-D80, KIM-D100, YOL-D92) |
| 7 | Çek/senet (`Cek_Senet`) | Dosya | FIN → başka yetkili | Prova-1'e girmez, prova-2'de denenir (YOL-D108, YOL-D86) |
| 8 | Açık alacak (`Acik_Alacak`) | Dosya | FIN → FINM | Çek/senetten **sonra** (YOL-D126); avans ayrı satır (YOL-D81) |
| 9 | Açık borç (`Acik_Borc`) | Dosya | FIN → FINM | Dövizli kalemde fatura kuru zorunlu (YOL-D103, YOL-D105) |
| 10 | Kasa/banka bakiyesi | Tek tek, onaylı | FIN → FINM | Cari için tek tutarlı bakiye girilmez (YOL-D113) |
| 11 | Müşteri kredi limiti (`Limitler`) | Dosya | Hazırlayan → yetkili onaycı | `creditLimit = 0` limit tanımsız demektir (YOL-D76, YOL-D85) |
| 12 | Muhasebe açılış fişi (150/153) | Fiş | MUH → MUHM | Stok değeriyle karşılaştırılır (YOL-D92) |
| 13 | Teminatlar | Cari kartı Finans paneli, tek tek | FIN | Geçiş hafta sonu, Pazar (YOL-D79) |
| 14 | Banka kredileri | Tek tek, açılış tarihli | FIN → FINM | Canlının ilk haftası (YOL-D93) |

Dış depo stoku (`Dis_Depo`) sistem kabul edene kadar yüklenmez (şablon README'si). Toplu geçişte girilemeyen
kayıtlar geç devir penceresinden açılış tarihiyle ve "geç devir" işaretiyle girer; hazırlayan dışında biri onaylar
(YOL-D58; varsayılan 90 gün, uygulama ayrıntısı).

## 5. Mutabakat kontrolleri

Her prova ve geçişte aşağıdaki kontroller yapılır. Araç `tools/migration/reconcile_opening_totals.py`'dir.
Mizan ↔ alt defter aracı ve günlük fark raporu İP-08'dir; birleşik listede "Bekliyor; prova-2 için gerekli"
durumundadır. Prova-2'ye yetişmezse YOL-D140'taki kural uygulanır.
Çıkış kodları: `0` fark yok, `1` fark var, `2` geçersiz girdi. Eşleşmeyen `KarsiliksizEvrak` satırları
`--exceptions` ile raporda listelenir (YOL-D123, YOL-D125).

| Kontrol | Karşılaştırma | Kabul | Dayanak |
|---|---|---|---|
| Mizan ↔ alt defter | Muhasebe kontrol hesapları ↔ cari, banka, stok alt defterleri | Fark 0 | YOL-D67, İP-08 |
| Stok kg | Mikro kodu bazında toplam kg ↔ ERP sayım toplamı | Kantar politikasına göre | YOL-D64, KIM-D90 |
| Stok adet | Mikro kodu bazında adet ↔ ERP | Fark 0 | YOL-D64 |
| Stok değeri | Açılış stok değeri ↔ 150/153 açılış fişi | Tolerans ayarı 0; her fark onayı durdurur | YOL-D92, KIM-D100 |
| Cari bakiyeleri | Cari × para birimi bazında açık alacak/borç ↔ Mikro bakiyesi | Fark 0 | YOL-D52, YOL-D107, YOL-D110 |
| Dövizli kalem TL karşılığı | ERP'nin hesapladığı TL ↔ dosyadaki Mikro TL | Fark uyarı verir; incelenir | YOL-D105, FNS-D164 |
| Çek portföyü | Durum × para birimi bazında adet ve tutar ↔ Mikro portföyü | Fark 0 | YOL-D53, YOL-D107 |
| Kasa/banka | Hesap bazında bakiye ↔ Mikro mizanı | Fark 0 | YOL-D64 |
| Kredi limiti | Satır sayısı ↔ dosya | Fark 0 | YOL-D76 |

**Fark çıkarsa:**

1. Mutabakatı yapan rol farkı satır düzeyinde listeler (kaynak, anahtar, tutar). Sorumlu: Claude şeridi + ilgili
   dosya sahibi.
2. Dosya sahibi farkın nedenini bulur: kaynak döküm, eşleme, dönüştürme veya ERP hatası.
3. Kaynak veya eşleme hatasıysa: hatalı satır gerekçeyle çıkarılır (YOL-D55) ya da ters kaydedilir (YOL-D117);
   düzeltilmiş dosya yeniden yüklenir ve yeniden onaylanır.
4. Stok değeri farkında açılış onayı durur; Muhasebe Müdürü inceler; maliyet ya da sayım düzeltilir (YOL-D92).
5. ERP hatasıysa hata kaydı açılır; P0/P1 aynı gün düzeltilir (KAPANIS_PLANI §6).
6. Mutabakat yeniden çalıştırılır. Çıkış kodu 0 olana kadar aşama tamam sayılmaz.
7. Geçişte açıklanamayan para farkı durdurma koşuludur (YOL-D64): GM'ye bildirilir, §10 uygulanır.

## 6. Prova-1 (19–20 Aralık 2026)

**Amaç:** SENTETIK veriyle teknik prova: yükleme, onay, kontrol ve geri yükleme (YOL-D89). Prova-1 "yükleme ve
akış provası" sayılır; Mikro mutabakatlı başarılı prova sayılmaz (YOL-D94).

**Giriş şartları:**

- Test ortamı kurulu, VPN arkasında; S-1a rol paketi test ortamında Sinan'ın paket onayıyla uygulanmış
  (YOL-D89, ROL-D30).
- SENTETIK dosyalar hazır (`docs/operations/veri/acilis_sablonlari/SENTETIK_*`).
- Kasa ve banka hesapları sistemde önerilmiş ve onaylanmış (YOL-D83).
- Prova öncesi kod tren dalında; prova günlerinde merge yok (GOV-D21).

**Adımlar:**

1. BT sorumlusu: test veritabanının prova öncesi tam yedeğini alır; yedek adını prova kaydına yazar.
2. Claude şeridi: prova talimatını ve kesim tarihini (prova-1 tarihi) dosya sahiplerine verir (YOL-D83).
3. MUHM: cari CSV'sini yükler. GM (yedek FINM): önizler ve onaylar.
4. OPM: stok sayım CSV'sini yükler. GM (yedek FINM): onaylar.
5. MUH: stok maliyetini girer; MUHM veya GM onaylar. Toplu yol yetişmezse prova-1 maliyetsiz yapılır
   (YOL-D92, uygulama ayrıntısı).
6. FIN: açık alacak ve açık borç dosyalarını gönderir; FINM onaylar. Çek/senet prova-1'e girmez (YOL-D108).
7. FIN: kasa/banka bakiyelerini tek tek önerir; FINM onaylar.
8. Yetkili hazırlayan: kredi limiti dosyasını yükler; başka bir yetkili onaylar.
9. Claude şeridi: §5 mutabakatını SENTETIK kaynak toplamlarıyla çalıştırır.
10. Hatalı dosya testi: `SENTETIK_Acilis_cari_HATALI_test.xlsx` yüklenir; ret ve satır çıkarma denenir.
11. BT sorumlusu: test ortamına geri yükleme denemesi yapar; süreyi RTO ile karşılaştırır
    (yedek runbook'u §6).
12. Claude şeridi: prova raporunu yazar (süreler, hatalar, mutabakat sonucu, açık bulgular).

**Çıkış kriterleri:** bütün dosyalar onaydan geçti; mutabakat aracı çıkış kodu 0; geri yükleme başarılı; bulgular
hata listesinde sahibiyle.

**Kanıt/kayıt:** prova raporu, mutabakat raporu (depo dışında), geri yükleme süresi, hata listesi.

**Dur/devam:** Prova-1 başarısızlığı takvimi tek başına durdurmaz; bulgular 21–24 Aralık'ta düzeltilir. Prova-1'i
kimin "tamam" sayacağı karar dosyalarında yoktur (`NEEDS-SINAN` 3).

## 7. Eşleme düzeltmesi (21–24 Aralık 2026)

**Amaç:** Prova-1 bulgularını ve gerçek dökümlerin ilk kontrolünü düzeltmek; prova-2'yi sabit kodla koşturmak.

**Giriş şartları:** prova-1 raporu ve hata listesi hazır.

**Adımlar:**

1. MUH + mali müşavir: S-3 hesap eşlemesindeki hataları düzeltir; değişiklik Ayarlar'dan yapılır (KLN-D7).
2. Süreç sahibi + OPM: ürün kartı ↔ Mikro stok kodu eşlemesini düzeltir; bir Mikro kodu birden çok ERP kartına
   düşebilir (KIM-D90).
3. MUHM: cari kodlarını kontrol eder; Mikro satış ve alış kodu ayrı alanlardır (KIM-D92).
4. FIN: banka hesap kısa kodlarını kontrol eder (YOL-D127).
5. BT sorumlusu: gerçek Mikro dökümlerini en geç 23 Aralık'ta teslim eder (YOL-D89).
6. Dosya sahipleri: gerçek dökümleri şablonlara doldurur; önizleme hatalarını düzeltir.
7. Claude şeridi: kod düzeltmeleri 24 Aralık'a kadar tren dalında yeşil olur (YOL-D140). 24 Aralık'a yetişmeyen
   zorunlu iş Sinan'a `NEEDS-SINAN` olarak yazılır.

**Çıkış kriterleri:** prova-1 P0/P1 bulgusu açık değil; gerçek dosyalar önizlemeden kırmızı satırsız geçiyor;
tren dalı yeşil.

**Kanıt/kayıt:** düzeltme listesi; tren head'i ve CI kaydı.

**Dur/devam:** Gerçek döküm 23 Aralık'ta gelmezse prova-2 Mikro mutabakatlı yapılamaz; bu durum YOL-D94 durdurma
sorusudur ve GM'ye prova raporuyla gider.

## 8. Prova-2 (26–27 Aralık 2026) ve gerekirse prova-3 (28–29 Aralık 2026)

**Amaç:** Gerçek Mikro dökümüyle, Mikro mutabakatlı başarılı prova. 1 Ocak açılışı için şarttır (YOL-D94).

**Giriş şartları:**

- Kod 24 Aralık head'inde sabit; prova günlerinde merge yok (YOL-D140).
- Gerçek dökümler şablonlara doldurulmuş; test ortamına gerçek döküm yüklenecek (YOL-D89).
- AI da prova-2'de denenir (AI-D81).

**Adımlar:**

1. BT sorumlusu: test veritabanının prova öncesi tam yedeğini alır.
2. Dosya sahipleri: §4 sırasıyla yükler; onaycılar onaylar. Çek/senet bu provada denenir (YOL-D108); önce
   çek/senet, sonra açık alacak (YOL-D126).
3. MUH: stok maliyetini ve 150/153 açılış fişini girer; MUHM veya GM onaylar.
4. Claude şeridi: §5 kontrollerinin hepsini Mikro toplamlarına karşı çalıştırır.
5. Dosya sahipleri: farkları §5'teki sırayla kapatır.
6. BT sorumlusu: geri yükleme denemesi yapar (yedek istisnasının kapanması için de gereklidir; YOL-D90, YOL-D97).
7. Süreç sahipleri: kritik UAT senaryolarını (para, stok, yetki) prova-2 verisiyle yeniden koşar (YOL-D88).
8. Claude şeridi: prova-2 raporunu yazar ve GM'ye verir.

**Çıkış kriterleri:** para ve adette fark 0; kg kantar politikasına uygun; stok değeri ↔ 150/153 farkı 0; geri
yükleme başarılı; açık P0/P1 yok.

**Kanıt/kayıt:** prova-2 raporu, mutabakat raporu (Sinan'a depo dışında), geri yükleme kaydı.

**Dur/devam (GM):** Prova-2 başarısızsa YOL-D64 durdurma kuralları uygulanır. GM prova raporuna bakarak seçer:
ya 1 Ocak açılışı ertelenir ya da 28–29 Aralık'ta düzeltilmiş prova-3 yapılır (YOL-D94). Prova-3 aynı adımları ve
aynı çıkış kriterlerini kullanır. Prova-3 de başarısızsa ne olacağı yazılı değildir (`NEEDS-SINAN` 7).

## 9. İşletme kabulü (UAT), delta ve geçiş

### 9.1 UAT (21–30 Aralık 2026)

**Amaç:** Gerçek rollerle uçtan uca kabul (YOL-D67, YOL-D88; ayrıntı KAPANIS_PLANI §6, İP-25).

**Giriş şartları:** test ortamı; prova-1 verisi; her rolde süreç sahibi + yedeği kendi kullanıcısıyla; senaryo
kartları (İP-11).

**Adımlar:**

1. Sinan: UAT takvimini verir (YOL-D67).
2. Süreç sahipleri: 21–25 Aralık'ta tekil senaryoları SENTETIK veriyle koşar (YOL-D89).
3. Süreç sahipleri: prova-2'den sonra para, stok ve yetki senaryolarını prova-2 verisiyle yeniden koşar (YOL-D88).
4. Claude şeridi: P0/P1'i aynı gün düzeltir; P2'yi geçici istisna kaydına yazar (§11); P3'ü dalga planına alır.
5. Her gün 15 dakikalık durum toplantısı (KAPANIS_PLANI §6).
6. Süreç sahipleri: senaryo kartlarını imzalar.

**Çıkış kriterleri (YOL-D67):** U01–U32 ve kritik AT senaryoları geçti; açık P0/P1 yok; P2'ler geçici istisna
kaydında; mizan–alt defter ve stok mutabakat farkı 0; süreç sahipleri imzaladı.

**Dur/devam:** Son karar Sinan'dadır (YOL-D67). Geçici istisna kaydı kapanmadan kabul tamam sayılmaz (YOL-D66).

### 9.2 Delta (28–31 Aralık 2026)

**Amaç:** Prova-2 dökümünden sonra değişen veriyi canlı dosyalarına almak. Açılış verisi tek kesimle geçer
(DEC-GOV-005, YOL-D58).

**Adımlar (Uygulama ayrıntısı, geri alınabilir):**

1. Dosya sahipleri: prova-2 dökümünden sonra Mikro'da ve mevcut sistemde açılan yeni cari ve ürün kartlarını
   listeler.
2. MUH + mali müşavir: prova-2'de düzeltilen eşlemeleri canlı Ayarlar listesine işler.
3. BT sorumlusu: 31.12.2026 kesimli final dökümlerin alınma saatini ve sorumlusunu kayda yazar.
4. Claude şeridi: prova-2 bulgularının düzeltmelerini 28–30 Aralık'ta bitirir (YOL-D140).

Kart açmanın kesimden önce dondurulup dondurulmayacağı `NEEDS-SINAN` 4'tür.

### 9.3 Geçiş / cutover (31 Aralık 2026 akşamı – 3 Ocak 2027)

**Amaç:** 31.12.2026 bakiyeleriyle canlı açılış. 2026 yılı Mikro'da kapanır (YOL-D87, YOL-D3).

**Giriş şartları:**

- Prova-2 (veya prova-3) başarılı (YOL-D94).
- Canlı ortam kurulumu tamam ve `CANLI_ORTAM_KURULUM_REHBERI_v1.md` §7 kontrol listesi işaretli (insan kapısı).
- Yedek geçici istisnası kapandı ya da durdurma kuralı değerlendirildi (YOL-D90, YOL-D97).
- Canlı veritabanında SENTETIK ve geliştirme verisi yok (YOL-D89).
- Canlı rol paketi Sinan tarafından ayrıca onaylandı (YOL-D89, ROL-D30).

Geçiş hafta sonunda dosya sahibi roller (MUHM, OPM, FIN, MUH, FINM), SYS yedeği, GM ve BT çalışır (YOL-D87).

**Adımlar** (gün dağılımı Uygulama ayrıntısıdır, geri alınabilir; saatler `NEEDS-SINAN` 1):

1. BT sorumlusu (31 Aralık akşamı): mevcut sistemde ve Mikro'da 2026 kayıt girişinin durduğunu teyit eder; canlı
   veritabanının boş kurulum yedeğini alır.
2. BT sorumlusu: 31.12.2026 kesimli Mikro ve mevcut sistem dökümlerini dosya sahiplerine verir.
3. OPM: açılış stok sayımını etiket bazında tamamlar (sayım günü `NEEDS-SINAN` 2).
4. Dosya sahipleri: §4 sırasıyla canlıya yükler; onaycılar onaylar. Her dosyada tarih 31.12.2026'dır (YOL-D83).
5. Claude şeridi + dosya sahipleri: §5 mutabakatını çalıştırır; farkları kapatır.
6. FIN (Pazar): teminatları cari kartından tek tek girer (YOL-D79).
7. BT sorumlusu: yüklemeden sonra tam yedek alır; yedeğin okunabildiğini doğrular.
8. Süreç sahipleri: duman testi yapar (giriş, şirket ayrımı, yetki, sipariş, stok, finans; CUTOVER_RUNBOOK md. 6).
9. Sinan: canlı aktivasyonu, TCMB kur kaynağı, bayraklar ve outbox dağıtıcısı için insan kapısı kararlarını verir.
10. GM (3 Ocak akşamı): "devam/dur" kararını verir ve kayda yazdırır (YOL-D87).

**Çıkış kriterleri:** §5'teki bütün kontrollerde para ve adette fark 0; kritik yetki ihlali yok; geri yükleme
yolu çalışıyor; açılış onayları tamam; kalan eksikler geçici istisna kaydında.

**Kanıt/kayıt:** geçiş kaydı (kim, ne zaman, hangi dosya, hangi batch kimliği), mutabakat raporu, yedek adları,
GM kararı ve saati.

**Dur/devam (GM):** Durdurma koşulu varsa ERP açılmaz ve Şubat başına kadar Mikro'da devam edilir (YOL-D87); §10
uygulanır. Devam kararında ERP 4 Ocak'ta kullanıma girer.

## 10. Geri dönüş ve dış etkilerin uzlaştırılması

Durdurma kararı GM'dedir (YOL-D87). Durdurma halinde Mikro'da devam edilir (YOL-D64). Aşağıdaki prosedür P33-11
satırını karşılar. Karar dosyalarında ayrı bir geri dönüş prosedürü yoktur; adımlar
**Uygulama ayrıntısı (geri alınabilir)**'dır ve mevcut kararlara dayanır.

### 10.1 Geri dönüş adımları

1. GM: durdurma kararını, nedenini ve saatini yazar.
2. BT sorumlusu: ERP'de yeni yazmayı durdurur; kullanıcı erişimini kapatma kararı insan kapısıdır.
3. BT sorumlusu: outbox dağıtıcısının kapalı olduğunu teyit eder; bekleyen dış etkiler incelenmeden açılmaz
   (yedek runbook'u §7 adım 8, S14).
4. BT sorumlusu: o anın tam yedeğini alır. ERP verisi silinmez; kanıt olarak saklanır.
5. Claude şeridi + MUHM: §10.2 dış etki listesini çıkarır.
6. Dosya sahipleri: her dış etkiyi §10.2'deki kurala göre uzlaştırır ve işaretler.
7. GM: uzlaştırma listesi kapandığında Mikro'da devamı teyit eder.
8. Sinan: yeni açılış tarihini ve yeniden prova şartını belirler (`NEEDS-SINAN` 6).

### 10.2 Dış etki uzlaştırma tablosu

Temel kural: fiziksel, ticari veya finansal olay bir kez kaydedilir. Mikro'ya ya da mevcut sisteme aynı olay
ikinci kez yazılmaz; kopya hareket üretilmez (AGENTS.md mimari değişmezler, ALS-D135).

| Dış etki | Durum | Uzlaştırma | Sahip |
|---|---|---|---|
| e-Fatura / e-İrsaliye | Canlıda entegratör portalından kesilir; ETTN ERP belgesiyle eşlenir (YOL-D142, YOL-D96) | Kesilmiş belge geri alınmaz ve yeniden kesilmez. ETTN listesi çıkarılır; her belgenin Mikro'da kaydı var mı bakılır; eksikse bir kez girilir | MUHM |
| Mikro aktarımı | ERP dosya üretir; Mikro fiş no ERP'ye geri yazılır (FNS-D138) | Fiş no'su geri yazılmış dosyalar Mikro'da var sayılır. Geri yazılmamış dosyalar tek tek kontrol edilir; Mikro'da yoksa ya aktarılır ya da elle girilir, ikisi birden yapılmaz | MUH → MUHM |
| E-posta | Giden e-posta geri alınamaz | Gönderilmiş e-postalar audit/outbox kaydından listelenir; karşı tarafa bildirim gerekip gerekmediği `NEEDS-SINAN` 9 | Süreç sahibi |
| Banka | Ekstre eşleşmesi elle yapılır (YOL-D119) | ERP'de kaydedilen tahsilat ve ödemeler banka ekstresiyle karşılaştırılır; Mikro'da yoksa bir kez girilir | FIN → FINM |
| Stok hareketleri | Fiziksel olay gerçekleşmiştir | Sevk, kabul, transfer ve üretim kayıtları listelenir; mevcut sisteme ve Mikro'ya bir kez girilir | OPM |
| Çek/senet | Durum geçişleri ERP'de | Ciro, tahsil, iade listesi çıkarılır; Mikro portföyüne bir kez işlenir | FIN |

Geçiş sırasında (4 Ocak'tan önce) durdurulursa ERP kullanıma girmediği için bu tablonun çoğu boş çıkmalıdır; boş
olduğu yine de kontrol edilir ve kayda yazılır. 4 Ocak'tan sonra geri dönüşün yapılıp yapılamayacağı ve son günü
yazılı değildir (`NEEDS-SINAN` 5).

### 10.3 Geri yükleme (restore) gerekirse

Gerçek geri yükleme `YEDEK_GERI_YUKLEME_RUNBOOK_v1.md` §7'ye göre yapılır. Başlatma kararı ve geri yüklenen
veritabanını kullanıcılara açma insan kapısıdır. Geri yükleme başarısızlığı durdurma koşuludur (YOL-D64).

## 11. Geçici istisna kaydı (YOL-D66)

Canlıya geçişte bilerek kabul edilen her istisna ERP iş kutusunda "geçici istisna" olarak tutulur. Süresi dolan
kayıt GM'ye uyarı olur. Kayıt kapanmadan ilgili prova veya kabul tamam sayılmaz (YOL-D66). UAT'deki P2 hataları
bu kayda girer (KAPANIS_PLANI §6).

**Zorunlu alanlar (YOL-D66):** sahibi, son tarihi, etkilediği kayıt, onaylayan.
**Ek alanlar (Uygulama ayrıntısı, geri alınabilir):** kimlik, açılış tarihi, gerekçe, dayanak karar, durum
(Açık / Kapandı / Süresi doldu), kapanış kanıtı.

| Alan | SENTETIK örnek |
|---|---|
| Kimlik | GI-0001 |
| Başlık | Yedek geçici olarak aynı sunucuda (ayrı disk) |
| Gerekçe | Harici diskler geçiş döneminde devreye girmedi |
| Dayanak | YOL-D90, YOL-D97 |
| Etkilediği kayıt | Canlı veritabanı yedek kopyası |
| Sahibi | BT sorumlusu |
| Onaylayan | Genel Müdür |
| Açılış tarihi | Uygulama ayrıntısı |
| Son tarih | 30.12.2026 |
| Kapanış şartı | Harici diskler devrede ve test ortamına başarılı geri yükleme (YOL-D97) |
| Durum | Açık |

Bu kaydın iş kutusu ekranı İP-10'un K2 parçasıdır ve kodda henüz yoktur. Ekran gelene kadar kaydın nerede
tutulacağı `NEEDS-SINAN` 8'dir.

## 12. İlk iki hafta destek (4–15 Ocak 2027, iş günleri)

**Amaç:** İlk kullanım günlerinde sorunu aynı gün çözmek ve durdurma koşullarını izlemek (YOL-D64, YOL-D87).

**Düzen (YOL-D87):** SYS yedeği iki hafta destek koordinatörüdür (kullanıcı ve yetki sorunları). Her gün bir süreç
sahibi nöbetçidir; sıra satış/alış → operasyon → finans → muhasebe. Durdurma kararı GM'dedir. Gün sonunda kısa
durum toplantısı yapılır. Kişi–nöbet eşlemesi depo dışındadır.

**Günlük adımlar:**

1. SYS yedeği: sabah açılış kontrolü (giriş, sağlık ucu, gece yedeği).
2. MUHM: günlük fark raporuna bakar; açıklanamayan para farkı varsa hemen GM'ye bildirir (İP-08, FNS-D139).
3. Nöbetçi süreç sahibi: kullanıcı sorularını ve hataları kaydeder; P0/P1'i koordinatöre iletir.
4. Claude şeridi: P0/P1 düzeltmesini kod kapılarıyla hazırlar (K3'te iki bağımsız review sürer).
5. BT sorumlusu: yedek ve disk değişimini izler (YOL-D97).
6. Gün sonu toplantısı: açık hatalar, geçici istisnalar, durdurma koşulu var mı.

**İlk hafta yapılacak açılış işleri:** banka kredileri tek tek girilir (YOL-D93); çek/senet dosyası yüklenemediyse
vadesi ilk haftaya düşenlerden başlayarak tek tek girilir (YOL-D86); avans mahsubu ayrı dilim olarak gelir
(FNS-D155); geç devir kayıtları pencereden girer (YOL-D58).

**Çıkış kriterleri:** 15 Ocak'ta açık P0/P1 yok; geçici istisnaların hepsi sahipli ve tarihli; günlük fark 0.

**Dur/devam:** Durdurma koşulu çıkarsa GM karar verir; §10 uygulanır.

## 13. İletişim ve yükseltme

| Konu | İlk muhatap | Yükseltme | Son karar |
|---|---|---|---|
| Giriş, kullanıcı, yetki | SYS yedeği (koordinatör) | BT sorumlusu | Sinan (grant insan kapısı) |
| Sunucu, ağ, VPN, yedek | BT sorumlusu | GM | Sinan |
| Açılış dosyası hatası | Dosya sahibi rolü | Onaycı rol | GM |
| Mutabakat farkı | MUHM | FINM | GM (durdurma) |
| Stok/sayım farkı | OPM | MUHM (değer) | GM |
| Kod hatası | Nöbetçi süreç sahibi | Claude şeridi | Sinan (kapsam) |
| Takvim, kabul | Claude şeridi | Sinan | Sinan |
| Devam/dur | Koordinatör | GM | GM |

Kişi adları ve telefonlar bu tabloya yazılmaz; depo dışındaki nöbet listesinde tutulur (YOL-D87).

## 14. Açık noktalar

Aşağıdakiler karar dosyalarında yoktur. Issue #1189'a `NEEDS-SINAN` olarak yazılır; yanıta kadar bu runbook
tahminle doldurmaz.

1. `NEEDS-SINAN`: 31 Aralık'ta mevcut sistemde ve Mikro'da kayıt girişinin duracağı saat ve geçiş günlerinin saat
   planı.
2. `NEEDS-SINAN`: Açılış stok sayımının günü, saati ve sayım ekibi.
3. `NEEDS-SINAN`: Prova-1 ve prova-2 raporunu kimin imzalayacağı; prova-1'in "tamam" sayılmasına kimin karar
   vereceği (prova-2 başarısızlığında seçim GM'dedir, YOL-D94).
4. `NEEDS-SINAN`: Prova-2 dökümünden sonra Mikro'da ve mevcut sistemde yeni cari/ürün kartı açmanın dondurulup
   dondurulmayacağı ve tarihi.
5. `NEEDS-SINAN`: 4 Ocak'tan sonra durdurma halinde geri dönüşün son günü ("geri dönüş zaman sınırı",
   CUTOVER_RUNBOOK md. 8) ve ERP döneminde oluşan kayıtları Mikro'ya/mevcut sisteme kimin gireceği.
6. `NEEDS-SINAN`: Durdurma halinde Şubat başındaki yeni açılış tarihi ve yeniden prova şartı.
7. `NEEDS-SINAN`: Prova-3 de başarısız olursa ne yapılacağı.
8. `NEEDS-SINAN`: Geçici istisna kaydının iş kutusu ekranı hazır olana kadar kaydın nerede tutulacağı.
9. `NEEDS-SINAN`: Geri dönüşte gönderilmiş e-postalar için karşı tarafa bildirim yapılıp yapılmayacağı.
10. `NEEDS-SINAN`: 31.12.2026'dan sonra Mikro'ya 2026 tarihli girilen belgelerin ERP açılışına nasıl yansıyacağı
    (geç devir penceresi mi, YOL-D58).
11. `NEEDS-SINAN`: Açılış kayıtlarının Mikro aktarım dosyalarından hariç tutulup tutulmayacağı (2026 Mikro'da
    kapanır, YOL-D87).
12. `NEEDS-SINAN`: Stok kg mutabakatında "kantar politikası"nın hangi Ayarlar değeriyle uygulanacağı (YOL-D64).

Önceden açık olanlar (bu belge kapatmaz): TCMB kur kaynağı ve elle kur (YOL-D114); outbox dağıtıcısının açılması
(S14); yedek saklama ve tesis dışı hedef (`OPEN-017`, `OPEN-014`); kimlik sağlayıcı ve dış erişim (`OPEN-013`);
e-Belge entegratör seçimi (`OPEN-016`, YOL-D95).
