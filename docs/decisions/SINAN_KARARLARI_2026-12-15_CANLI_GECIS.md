# Sinan Kararları — 15 Aralık 2026 (canlı geçiş runbook'u: prova raporu, istisna kaydı, kesim saati ve geçiş günleri, stok sayımı, kart dondurma, geri dönüş, prova-3 ve Şubat planı, prova-2 sonrası erteleme, geç belge, e-Belge ve e-posta uzlaştırması, eski sistem, Mikro aktarımı, stok kg, adet ve etiket mutabakatı)

Bu belge önceki karar dosyalarını silmez; YOL-D145–YOL-D163'ü ekler. Değiştirilen veya ayrıntılandırılan önceki
hükümler yalnız şunlardır; her biri ilgili karar satırının Karar sütununda "Bu karar …" diye başlayan bir cümleyle de
yazılıdır:

- **YOL-D64** ("kg'de kantar politikası"): YOL-D159 açılış stok kg mutabakatında toleransı 0 yapar; sayım esas alınır.
  YOL-D161 bu mutabakatın engelleyen kontrolünü ve Mikro ↔ sayım farklarının kaydını belirler. YOL-D163 aynı kuralı
  açılış stok adet ve etiket mutabakatına uygular; YOL-D64'teki "adette fark 0" hükmünü açılışta imzalı sayım
  tutanağı ↔ ERP açılışı farkı olarak okur.
- **YOL-D58** (geç devir penceresi; varsayılan süre 90 gün uygulama ayrıntısı): YOL-D152 1 Ocak 2027 açılışında
  pencerenin 15 Ocak 2027'de kapanmasını belirler.
- **YOL-D87** ("durdurma koşulu oluşursa Şubat başına kadar Mikro'da devam edilir"): YOL-D158 yeni açılış tarihini
  1 Şubat 2027 ve yeni prova-2 şartını belirler (YOL-D160 aynı kuralı prova-3 başarısızlığına uygular); YOL-D157 geçiş günlerinin saat planını belirler.
- **YOL-D94** (prova-2 başarısızsa erteleme veya prova-3): YOL-D151 prova-3 de başarısız olursa yapılacakları
  belirler; YOL-D162 GM'nin prova-3 yerine ertelemeyi seçmesi halinde yeni açılış tarihini ve prova şartını belirler.

Diğer bütün hükümler geçerlidir; özellikle YOL-D64'teki para ve adette fark toleransı 0 (açılış stok adedinde
YOL-D163'teki okumayla), durdurma koşulları ve RTO, YOL-D66, YOL-D83, YOL-D87'deki 3 Ocak "devam/dur" yetkisi (GM),
YOL-D89, YOL-D90, YOL-D97, YOL-D140 ve YOL-D142 aynen
sürer.

**Kaynak:** Sinan, 15 Aralık 2026, Claude oturumunda kart soruları (yedi tur). Sorular
`docs/operations/CANLI_GECIS_RUNBOOK_v1.md` (PR #1439) §14/§15 için Issue #1189 yorum 7737784337'deki
`NEEDS-SINAN` listesinden ve PR #1439 review'larının bulgularından gelir; "md." o listedeki madde numarasıdır.
Yanıtlar Issue #1189'a SINAN-CEVAP olarak yazıldı:

- yorum 7737898818 (1. tur, 14:14:55 UTC, yorum saati): md. 1 (saat kısmı), 2, 3, 8;
- yorum 7737949198 (2. tur, 14:16:34 UTC, yorum saati): md. 4, 5, 7, 10;
- yorum 7737992822 (3. tur, 14:18:02 UTC, yorum saati): geri dönüşte ERP'de kesilmiş e-Belge (review bulgusundan yeni soru),
  `docs/migration/CUTOVER_RUNBOOK.md` md. 9 (eski sistem), md. 9, 11;
- yorum 7738382321 (4. tur, 14:31:09 UTC, yorum saati): md. 1 (geçiş günleri saat planı), 6, 12;
- yorum 7738791330 (5. tur, 14:44:48 UTC, yorum saati): prova-3 başarısızlığında Şubat planı (4. turdaki md. 6
  sorusu yalnız durdurmayı kapsıyordu);
- yorum 7738925498 (6. tur, 14:49:18 UTC, yorum saati): PR #1439 tur 4 review bulguları — stok kg kapısı
  (YOL-D159 uygulaması) ve prova-2 başarısızlığında GM'nin prova-3 yerine ertelemeyi seçmesi (YOL-D94);
- yorum 7739069018 (7. tur, 14:54:02 UTC, yorum saati): PR #1439 tur 5 review bulgusu — stok adet ve etiket
  mutabakatı (YOL-D64 "adette fark 0").

Seçilen seçeneklerin adları ve açıklamaları SINAN-CEVAP yorumlarındaki gibi aynen aktarılır. Soru metinleri
`NEEDS-SINAN` listesindeki maddelerin kısaltmasıdır; #9, #17, #18 ve #19 review bulgularından, #16 4. tur yanıtının
kapsamından gelir. SINAN-CEVAP yorumları seçilmeyen seçenekleri yalnız adlarıyla kaydetti; açıklamaları kayıtlı
olmadığından burada yalnız adları yazılıdır.

**Kimlik kontrolü:** YOL-D serisinde en yüksek kimlik `origin/main`'de YOL-D128, `origin/claude/tren-12`'de
YOL-D144 (`SINAN_KARARLARI_2026-12-14_EKRAN_DEGERLENDIRMESI.md`); açık PR'ların diff'lerinde `YOL-D1[4-9][0-9]` arandı,
yalnız #1439'da (bu dal) YOL-D142 geçiyor, YOL-D144'ün üstünde kimlik yok. Bu belge YOL-D145'ten başlar.

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması (seçilmeyenler) |
|---|---|---|---|
| 1 | md. 3: Prova raporunu kim imzalar, "tamam" kararını kim verir? | Proje sorumlusu + GM | "Raporu proje sorumlusu hazırlar ve imzalar; "tamam" kararını GM verir. 3 Ocak devam/dur kararıyla aynı kişi olur." (Seçilmeyenler: "Yalnız Sinan"; "Her modül sorumlusu + Sinan".) |
| 2 | md. 8: Geçici istisna kaydı, iş kutusu ekranı hazır olana kadar nerede tutulur? | Paylaşımlı Excel listesi | "Runbook §11'deki kolonlarla tek bir Excel dosyası; proje sorumlusu tutar, ekran hazır olunca içine aktarılır." (Seçilmeyenler: "Repo dışı ortak klasörde belge"; "Ekran hazır olmadan istisna yok".) |
| 3 | md. 1 (saat kısmı): 31 Aralık'ta mevcut sistemde ve Mikro'da kayıt girişi hangi saatte durur? | 31 Aralık 18:00 | "Mesai sonunda giriş durur; döküm akşam alınır, 1–3 Ocak yükleme ve mutabakata kalır." (Seçilmeyenler: "31 Aralık 12:00"; "31 Aralık 23:59".) |
| 4 | md. 2: Açılış stok sayımının günü ve ekibi? | 1 Ocak, depo + muhasebe | "Tatil gününde hareket yokken sayılır; depo ekibi sayar, muhasebeden biri tutanağı imzalar." (Seçilmeyenler: "31 Aralık akşamı kesimden sonra"; "2 Ocak depo ekibi".) |
| 5 | md. 4: Prova-2 dökümünden sonra yeni cari/ürün kartı açma dondurulsun mu? | Dondur, istisnalar listeye | "27 Aralık'tan sonra yeni kart açılmaz; zorunlu olanlar istisna listesine yazılır ve 31 Aralık delta yüklemesinde ERP'ye de açılır." (Seçilmeyenler: "Dondurma, delta ile taşı"; "Yalnız ürün kartını dondur".) |
| 6 | md. 5: 4 Ocak'tan sonra durdurmada geri dönüşün son günü ve ERP dönemindeki kayıtları eski sisteme kim girer? | 15 Ocak, kaydı açan birim | "İki haftalık destek bitimine kadar geri dönülebilir; ERP'de kaydı kim girdiyse eski sisteme de o birim girer, muhasebe mutabakatı yapar." (Seçilmeyenler: "8 Ocak, muhasebe girer"; "4 Ocak'tan sonra geri dönüş yok".) |
| 7 | md. 7: Prova-3 de başarısız olursa ne yapılır? | Canlı Şubat başına ertelenir | "1 Ocak açılışı yapılmaz; Ocak'ta Mikro ve mevcut sistemle devam edilir, Şubat başı için yeni prova planı kurulur." (Seçilmeyenler: "GM kararına bırak"; "Başarısız modülü dışında tut".) |
| 8 | md. 10: 31.12.2026'dan sonra Mikro'ya girilen 2026 tarihli belgeler ERP açılışına nasıl yansır? | Geç devir penceresi, 15 Ocak'a kadar | "YOL-D58'deki geç devir yoluyla: Mikro'ya giren 2026 belgesinin cari/stok etkisi onaylı düzeltme olarak ERP açılışına eklenir; 15 Ocak'ta pencere kapanır." (Seçilmeyenler: "Ocak sonuna kadar pencere"; "ERP'ye 2027 belgesi olarak gir".) |
| 9 | Review bulgusu: Geri dönüşte ERP'de kesilmiş e-Fatura/e-İrsaliye ne olur? | Geri alınmaz, eski sisteme işlenir | "Kesilmiş belge geçerli kalır; ETTN ile Mikro/mevcut sisteme aynı belge olarak girilir. İptal/iade yalnız mevzuatın normal yoluyla yapılır." (Seçilmeyenler: "Mali müşavir karar versin"; "Kapsam dışı (e-Belge Mikro'dan)".) |
| 10 | CUTOVER_RUNBOOK md. 9: Başarılı canlıdan sonra eski mevcut sistem ne olur? | Salt okunur, 2027 sonuna kadar | "Yeni kayıt girilemez, eski kayıtlara bakılabilir; 2027 sonunda arşiv/kapatma ayrıca karar." (Seçilmeyenler: "Salt okunur süresiz"; "15 Ocak'ta kapat, yedeği sakla".) |
| 11 | md. 9: Geri dönüşte gönderilmiş e-postalar için karşı tarafa bildirim yapılır mı? | Yalnız belge gönderilenlere | "Belge/ekstre gönderilmiş carilere satış veya finans birimi kısa bir bildirim yapar; bilgilendirme e-postaları için bildirim yok." (Seçilmeyenler: "Hepsine bildirim"; "Bildirim yok".) |
| 12 | md. 11: Açılış kayıtları Mikro aktarım dosyalarından hariç tutulsun mu? | Hariç tut | "Açılış kayıtları Mikro'ya gönderilmez; Mikro 2027 açılışını kendi devir fişiyle yapar, çift kayıt olmaz." (Seçilmeyen: "Dahil et".) |
| 13 | md. 1: Geçiş günlerinin (31 Aralık akşamı – 3 Ocak) saat planı? | 31 akşam döküm, 1 sayım+yükleme, 2 mutabakat, 3 UAT+karar | "31 Aralık 18:00–22:00 final döküm; 1 Ocak sabah stok sayımı, öğleden sonra kart/bakiye yüklemesi; 2 Ocak mutabakat ve farklar; 3 Ocak kritik senaryo kontrolü, akşam 18:00 GM kararı." (Seçilmeyenler: "1 Ocak tatil, 2–3 Ocak yoğun"; "Proje sorumlusu belirlesin".) |
| 14 | md. 6: ERP durdurulursa (soranın kart sorusundaki açıklaması, 4. tur: "3 Ocak 'dur' veya 15 Ocak'a kadar geri dönüş") yeni açılış tarihi ve prova şartı ne olsun? | 1 Şubat 2027, yeni prova-2 şart | "Açılış 31.01.2027 bakiyeleriyle 1 Şubat'ta; Ocak sonunda gerçek veriyle yeni bir prova-2 başarılı olmadan geçilmez." (Seçilmeyenler: "1 Şubat, prova şartı yok"; "GM tarih belirler".) |
| 15 | md. 12 (YOL-D64): Stok kg mutabakatında "kantar politikası" hangi Ayarlar değeriyle uygulanır? | Fark 0, her fark düzeltilir | "Açılış sayıma dayanır; Mikro ile fark varsa sayım esas alınır, fark gerekçesiyle kayda yazılır ve Ayarlar'da tolerans 0 olur." (Seçilmeyenler: "Satır başı %0,5 tolerans"; "Mevcut kantar ayarı kullanılsın".) |
| 16 | Prova-3 de başarısız olursa (YOL-D151) yeni açılış 1 Şubat 2027 ve Ocak sonunda yeni başarılı prova-2 şartı geçerli olsun mu? | Evet, aynı kural | "Durdurmadaki gibi: açılış 1 Şubat 2027, 31.01.2027 bakiyeleriyle; Ocak sonunda gerçek veriyle yeni prova-2 başarılı olmadan geçilmez." (Seçilmeyenler: "1 Şubat, iki prova şart"; "GM tarih belirler".) |
| 17 | Review bulgusu: Stok kg kapısı (YOL-D159 uygulaması) nasıl ölçülür? | Geçer; ERP=sayım farkı 0 olmalı | "Engelleyen kontrol: imzalı sayım tutanağı ↔ ERP açılışı, fark 0. Mikro ↔ sayım farkları her biri gerekçeli, imzalı listede; gerekçesiz fark aşamayı durdurur." (Seçilmeyenler: "Mikro farkı da aşamayı durdurur"; "Fark GM'ye gider".) |
| 18 | Review bulgusu: Prova-2 başarısız ve GM prova-3 yerine erteleme seçerse (YOL-D94) yeni tarih ne olur? | Aynı kural: 1 Şubat + yeni prova-2 | "Durdurma ve prova-3 başarısızlığındaki gibi: açılış 1 Şubat 2027, 31.01.2027 bakiyeleriyle; Ocak sonunda yeni prova-2 başarılı olmadan geçilmez." (Seçilmeyen: "GM tarih belirler".) |
| 19 | Review bulgusu: Stok adet ve etiket mutabakatı (YOL-D64 'adette fark 0'): kg'deki gibi sayım esas alınsın mı? (Etiketler ERP sayımında oluşuyor, Mikro'da karşılığı yok.) | kg ile aynı kural | "Engelleyen kontrol: imzalı sayım tutanağı ↔ ERP açılışı adet ve etiket farkı 0. Mikro ↔ sayım adet farkları gerekçeli imzalı listede; etiket Mikro ile karşılaştırılmaz." (Seçilmeyen: "Adette Mikro farkı da durdurur".) |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| YOL-D145 | Prova raporu ve "tamam" kararı (#1) | Prova raporunu proje sorumlusu hazırlar ve imzalar; "tamam" kararını GM verir. 3 Ocak "devam/dur" kararını veren kişiyle (YOL-D87) aynı kişidir. Bu karar YOL-D94'teki prova-2 sonrası GM seçimini değiştirmez. | Runbook §2, §6, §8, §13 |
| YOL-D146 | Geçici istisna kaydının yeri (#2) | İş kutusu ekranı hazır olana kadar geçici istisna kaydı runbook §11'deki kolonlarla tek bir paylaşımlı Excel dosyasında tutulur; dosyayı proje sorumlusu tutar; ekran hazır olunca kayıtlar ekrana aktarılır. YOL-D66'nın zorunlu alanları ve "kapanmadan prova/kabul tamam sayılmaz" kuralı aynen sürer. Uygulama ayrıntısı (geri alınabilir): dosya depoya girmez; süre uyarısı gün sonu toplantısında elle yapılır. | Runbook §11, §14 A7 |
| YOL-D147 | Kayıt girişinin durma saati (#3) | 31 Aralık 2026 saat 18:00'de mevcut sistemde ve Mikro'da 2026 kayıt girişi durur; döküm akşam alınır; 1–3 Ocak yükleme ve mutabakata kalır. | Runbook §1, §9.3 |
| YOL-D148 | Açılış stok sayımı (#4) | Açılış stok sayımı 1 Ocak 2027'de, hareket yokken yapılır; depo ekibi sayar, muhasebeden biri sayım tutanağını imzalar. | Runbook §1, §2, §9.3 |
| YOL-D149 | Kart dondurma (#5) | 27 Aralık 2026'dan sonra Mikro'da ve mevcut sistemde yeni cari ve ürün kartı açılmaz; zorunlu olanlar istisna listesine yazılır ve 31 Aralık delta yüklemesinde ERP'ye de açılır. | Runbook §1, §8, §9.2 |
| YOL-D150 | Geri dönüş sınırı ve kayıtların eski sisteme girişi (#6) | Durdurma halinde geri dönüş 15 Ocak 2027'ye (iki haftalık destek bitimi) kadar yapılabilir; ERP'de kaydı hangi birim girdiyse eski sisteme de o birim girer; muhasebe mutabakatı yapar. | Runbook §1, §10 |
| YOL-D151 | Prova-3 başarısızlığı (#7) | Bu karar YOL-D94'ü tamamlar: prova-3 de başarısız olursa 1 Ocak açılışı yapılmaz; Ocak'ta Mikro ve mevcut sistemle devam edilir; Şubat başı için yeni prova planı kurulur. Tarih ve prova şartı YOL-D160. | Runbook §8 |
| YOL-D152 | Geç belge ve geç devir penceresinin kapanışı (#8) | 31.12.2026'dan sonra Mikro'ya giren 2026 tarihli belgenin cari/stok etkisi, YOL-D58'deki geç devir yoluyla onaylı düzeltme olarak ERP açılışına eklenir. Bu karar YOL-D58'deki pencere süresini 1 Ocak 2027 açılışı için belirler: pencere 15 Ocak 2027'de kapanır. | Runbook §1, §4.2, §12, geç devir penceresi (İP-07) |
| YOL-D153 | Geri dönüşte ERP'de kesilmiş e-Belge (#9) | Geri dönüşte ERP döneminde kesilmiş e-Fatura/e-İrsaliye geri alınmaz, geçerli kalır; ETTN ile Mikro'ya/mevcut sisteme aynı belge olarak girilir. İptal/iade yalnız mevzuatın normal yoluyla yapılır. YOL-D142 aynen sürer. | Runbook §10.2 |
| YOL-D154 | Başarılı canlıdan sonra eski mevcut sistem (#10) | Başarılı canlıdan sonra mevcut sistem 2027 sonuna kadar salt okunur kalır: yeni kayıt girilemez, eski kayıtlara bakılabilir. 2027 sonundaki arşiv/kapatma ayrıca karara bağlanır. | Runbook §1, §9.3, §15; CUTOVER_RUNBOOK md. 9 |
| YOL-D155 | Geri dönüşte gönderilmiş e-postalar (#11) | Geri dönüşte yalnız belge veya ekstre gönderilmiş carilere satış veya finans birimi kısa bir bildirim yapar; bilgilendirme e-postaları için bildirim yapılmaz. | Runbook §10.2 |
| YOL-D156 | Açılış kayıtları ve Mikro aktarımı (#12) | Açılış kayıtları Mikro aktarım dosyalarına girmez; Mikro 2027 açılışını kendi devir fişiyle yapar; çift kayıt olmaz. | Runbook §3, §10.2; Mikro aktarım dosyası (İP-17) |
| YOL-D157 | Geçiş günlerinin saat planı (#13) | Bu karar YOL-D87'deki geçiş günlerine saat planı verir: 31 Aralık 18:00–22:00 final döküm; 1 Ocak sabah stok sayımı, öğleden sonra kart/bakiye yüklemesi; 2 Ocak mutabakat ve farklar; 3 Ocak kritik senaryo kontrolü, akşam 18:00 GM "devam/dur" kararı. | Runbook §1, §9.3 |
| YOL-D158 | Durdurma halinde yeni açılış (#14) | Bu karar YOL-D87'deki "Şubat başına kadar Mikro'da devam edilir" hükmünü ayrıntılandırır: durdurma halinde yeni açılış 1 Şubat 2027'de, 31.01.2027 bakiyeleriyle yapılır; Ocak sonunda gerçek veriyle yeni bir prova-2 başarılı olmadan geçilmez. Soru yalnız durdurmayı (3 Ocak 'dur' veya 15 Ocak'a kadar geri dönüş) kapsadı; prova-3 başarısızlığı için YOL-D160. | Runbook §1, §8, §9.3, §10 |
| YOL-D159 | Açılış stok kg mutabakatı (#15) | Bu karar YOL-D64'teki "kg'de kantar politikası" hükmünü açılış stok kg mutabakatı için belirler: tolerans 0'dır. Açılış sayıma dayanır; Mikro ile fark varsa sayım esas alınır, fark gerekçesiyle kayda yazılır ve Ayarlar'da tolerans 0 olur. | Runbook §1, §5, §8; mutabakat aracı; Ayarlar (S-7) |
| YOL-D160 | Prova-3 başarısızlığında yeni açılış (#16) | YOL-D151 halinde de YOL-D158'deki kural uygulanır: yeni açılış 1 Şubat 2027'de, 31.01.2027 bakiyeleriyle yapılır; Ocak sonunda gerçek veriyle yeni bir prova-2 başarılı olmadan geçilmez. | Runbook §8 |
| YOL-D161 | Stok kg kapısı (#17) | Bu karar YOL-D159'u uygular: açılış stok kg mutabakatında engelleyen kontrol imzalı sayım tutanağı ↔ ERP açılışıdır; fark 0 olmalıdır. Mikro ↔ sayım farklarının her biri gerekçeli olarak imzalı bir listeye yazılır; gerekçesiz fark aşamayı durdurur. | Runbook §1, §5, §8, §9.3 |
| YOL-D162 | Prova-2 başarısızlığında erteleme (#18) | Bu karar YOL-D94'ü tamamlar: prova-2 başarısız olur ve GM prova-3 yerine ertelemeyi seçerse YOL-D158 ve YOL-D160'taki kural uygulanır: yeni açılış 1 Şubat 2027'de, 31.01.2027 bakiyeleriyle yapılır; Ocak sonunda yeni bir prova-2 başarılı olmadan geçilmez. | Runbook §1, §8 |
| YOL-D163 | Stok adet ve etiket mutabakatı (#19) | Bu karar YOL-D161'deki kuralı açılış stok adet ve etiket mutabakatına uygular: engelleyen kontrol imzalı sayım tutanağı ↔ ERP açılışıdır; adet ve etiket farkı 0 olmalıdır. Mikro ↔ sayım adet farkları YOL-D161'deki gibi gerekçeli, imzalı listeye yazılır; gerekçesiz fark aşamayı durdurur. Etiket Mikro ile karşılaştırılmaz. Bu karar YOL-D64'teki "adette fark 0" hükmünü açılış stoku için imzalı sayım tutanağı ↔ ERP açılışı farkı olarak okur. | Runbook §1, §5, §8, §9.3 |

## Sınırlar

- Bu dosya yalnız yukarıdaki on dokuz yanıtı kaydeder. Runbook'taki "Uygulama ayrıntısı (geri alınabilir)" işaretli
  adımlar (kim yapar sütunları, gün içi dağılımın bu saatlerin dışındaki kısmı, Excel'in tutuluşu, elle yollar) karar
  değildir.
- Runbook §15'teki `NEEDS-SINAN` maddeleri bu yanıtlarla kapanır. Önceden açık olanlar sürer: TCMB kur kaynağı ve
  elle kur (YOL-D114), outbox dağıtıcısının açılması (S14), `OPEN-013`, `OPEN-014`, `OPEN-016`, `OPEN-017` ve
  mevcut sistemin 2027 sonundaki arşiv/kapatma kararı (YOL-D154).
- YOL-D159 Ayarlar'daki tolerans değerini kararla 0 yapar; değerin Ayarlar'a girilmesi S-7 kurulum işidir ve S-7
  değerleri depoya yazılmaz (YOL-D91). YOL-D159 YOL-D64'teki kantar politikasını açılış mutabakatı dışındaki işlemler
  (ör. kantar tartımı) için değiştirmez; YOL-D163 de YOL-D64'teki "adette fark 0" hükmünü yalnız açılış stok
  mutabakatı için okur. YOL-D161 ve YOL-D163'te sayım tutanağının toplam dosyasını kimin hazırladığı ve
  Mikro ↔ sayım listesini kimin hazırlayıp imzaladığı uygulama ayrıntısıdır (runbook §5).
- YOL-D152'nin geç devir penceresini 15 Ocak 2027'de kapatması, 1 Ocak 2027 açılışında bu pencereyi kullanan
  diğer kararları da bağlar: YOL-D61 (çıkarılan satırın yeniden yüklenmesi), KIM-D110 (hareketsiz cari) ve
  kullandığı ölçüde YOL-D93 (banka kredisi girişi geç devir işaretiyle yapılırsa).
- Geri dönüş (YOL-D150, YOL-D153, YOL-D155) için ERP'de yazmayı durdurma mekanizması kodda yoktur (İP-08); API'nin
  durdurulması ve kullanıcı erişiminin kapatılması insan kapısıdır.
- Bu dosya kod, test, seed, sözleşme, rol–yetki taslağı, `KARAR_SICILI` veya `ACIK_KARARLAR` değiştirmez; hiçbir
  `OPEN-*` kapatılmaz. Kişi–rol eşlemesi depoya girmez (YOL-D87).
- İnsan kapıları değişmez: deployment, environment, secret, Settings etkinleştirme, grant/rol/Critical, production
  aktivasyonu, `OPEN-*` kapatma ve `.claude/settings.json`.
