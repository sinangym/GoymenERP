# Sinan Kararları — 5 Aralık 2026 (hurda ve hizmet kod grupları, cari açılış dosyasının kapsamı, hareketsiz cariler, müşteri grubu, müşteri kredi limitlerinin açılışı, ilk teslimin biçimi, Mikro kodu izninin ve açılış onaylarının rolleri)

Bu belge önceki karar dosyalarını silmez; KIM-D108, KIM-D109, KIM-D110, KIM-D111, YOL-D76, YOL-D77, ROL-D31 ve ROL-D32'yi ekler.
KIM-D108, `SINAN_KARARLARI_2026-12-04_CARI_KIMLIK_EK3.md` Sınırlar'ındaki "hurda ve hizmet kartlarının kod grubu bu kararda
seçilmedi" noktasını cevaplar. ROL-D31, `SINAN_KARARLARI_2026-12-04_CARI_KIMLIK_EK4.md`'deki KIM-D105'in "kime verileceği ayrı
bir Sinan kararıdır" noktasını cevaplar. ROL-D32, `docs/delivery/ROL_YETKI_TASLAGI_v1.md`'de "rol önerisi yok, persona ataması
Sinan kararıdır" denen iki açılış onay iznini cevaplar. KIM-D60, KIM-D67, KIM-D72, KIM-D89, KIM-D92, KIM-D105, KIM-D106,
YOL-D51, YOL-D52, YOL-D54, YOL-D58, YOL-D64, ROL-D3, ROL-D5, ROL-D30, SAT-D57, SAT-D192, FNS-D27, FNS-D30 ve FNS-D56 geçerli
kalır. O dosyalar değiştirilmez.

**Kaynak:** Sinan, 5 Aralık 2026, Claude oturumunda (`session_015Usc2q8jAFkcFZYEt8FyHS`) iki soru kartına verdiği cevaplar;
Issue #1189 yorum 7441993115'te kayıtlı. Sorular, Sinan'ın aynı gün "Soracağın soruları hazırla ve sor" isteği üzerine,
güncellenen doldurma dosyalarıyla (cari açılış şablonu, ürün kartı hazırlık listesi, sözlükler, ölçü tabloları, kişi–rol
şablonu; oturum teslimi, depoya konmadı) birlikte soruldu. Soru metinleri, seçenek adları ve seçenek açıklamaları kartlardaki
metnin aynısıdır (oturum kaydı). "(Önerilen)" işaretleri soranındır. Soru numaraları dosyalardaki "Sorular" sayfasının
numaralarıdır; birinci kartta 2, 3, 5 ve 7, ikinci kartta 1, 4, 8 ve 6 soruldu. Soru 2'nin cevabı serbest metindir ve aynen
yazılmıştır.

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması |
|---|---|---|---|
| 1 | Soru 1 — Hurda ve hizmet (fason işçilik, nakliye vb.) kartlarının ürün kodu hangi grupla başlasın? 4 Aralık kararı yalnız çelik ürünlerin dört grubunu seçti (SAC, BRP, INS, HAD); hurda ve hizmet açık kaldı. | HRD ve HZM (Önerilen) | Hurda için HRD, hizmet için HZM grubu diğerleri gibi migration'la açılır; yeni izin veya ekran gerekmez. Hurda kg ile, hizmet kendi birimiyle (saat, sefer, adet) tutulur. Seçilmeyenler: **Şimdi yalnız HRD** — Hurda grubu açılır; hizmet kartlarının grubu sonra kararlaştırılır. Fason ve nakliye hizmet kartları o zamana kadar açılamaz. · **Şimdilik açılmasın** — İki grup da ertelenir. Hurda satışı ve hizmet kalemleri için kart açılamaz; ilk kullanımdan önce yeniden sorulur. |
| 2 | Soru 2 — Cari açılış dosyasına Mikro'daki hangi hesap gruplarının carileri girsin? | Serbest metin: "Önerilen ama diğer hesaplar ne zaman eklememiz gerekir, yada carilerde bence 120-320  bence yeterli müşteri tedarikçiler bence burda diğer kodlar ilgili modüllerde mesela personeller personel kartlarında gibi" | Seçeneklerin dışında yazıldı; önerilen seçeneği seçer ve gerekçe ekler. Önerilen seçenek: **Yalnız 120 ve 320 (Önerilen)** — Alıcılar ve satıcılar. ERP cari kartı müşteri ve tedarikçi içindir; Mikro satış kodu 120'li, alış kodu 320'lidir (KIM-D92). 136/336 gibi hesaplar Mikro hesap eşlemesi ve mali müşavir onayı gelince eklenir. Seçilmeyenler: **120, 320 + 136/336** — Diğer çeşitli alacak ve borç hesaplarındaki firmalar da cari kartı olur. Bu hesapların ERP'de nasıl izleneceği henüz kararlı değil; kartlar açılır, hesap eşlemesi sonra yapılır. · **Hepsi** — Personel ve ortak hesapları dahil bütün cari hesaplar. Kişisel veri taşır ve cari listesini kalabalıklaştırır. |
| 3 | Soru 3 — Mikro'da uzun süredir hareketi olmayan cariler açılış dosyasına girsin mi? | Son 2 yıl + bakiyeli (Önerilen) | Son 2 yılda hareketi olan ya da açık bakiyesi olan cariler girer. Diğerleri Mikro'da kalır; gerekince kartı elle açılır ya da geç devir penceresinde eklenir (YOL-D58). Seçilmeyenler: **Hepsi** — Mikro'daki bütün cariler girer. Liste uzar; eski kayıtlardaki eksik ya da yanlış vergi numaraları önizlemede hata olarak çıkar. · **Yalnız bakiyeliler** — Yalnız açık bakiyesi olan cariler girer. En kısa liste; bakiyesi olmayan aktif müşteriler ilk siparişte elle açılır. |
| 4 | Soru 4 — Cari kartında Mikro satış ve alış kodunu değiştirme izni hangi rollere verilsin? İzin kayıtlı, kimseye verilmedi. 3 Aralık cevabınız: 'muhasebe sorumlusuna verilmek üzere'. İzin, ilk atama paketini onayladığınızda verilir. | MUH ve MUHM (Önerilen) | Muhasebe personeli ve Muhasebe Müdürü. Kodu günlük işte muhasebe girer, müdür de düzeltebilir. Değişiklik onaysız ama denetim kayıtlıdır. Seçilmeyenler: **Yalnız MUHM** — Yalnız Muhasebe Müdürü. Daha sıkı; her kod düzeltmesi müdürü bekler. · **MUH, MUHM ve FIN** — Finans personeli de değiştirebilir. Daha esnek; kodu değiştirebilen kişi sayısı artar. · **Kişi bazında yazacağım** — Kişi–rol dosyasındaki (S-1) 'Atanmamış izinler' sayfasına ad yazarak belirtirsiniz. |
| 5 | Soru 5 — Mikro'daki müşteri gruplarını açılış dosyasıyla taşıyalım mı? ERP'de müşteri grubu cari kartındaki fiyat grubudur (toptancı, perakendeci, imalatçı…); açılış şablonunda kolonu yok. | Hayır, kartta atanır (Önerilen) | Önce ERP'de gruplar tanımlanır, sonra kartlarda atanır. Mikro grup adları ERP fiyat gruplarıyla birebir örtüşmeyebilir; yeni geliştirme gerekmez. Seçilmeyen: **Evet, kolon eklensin** — Açılış şablonuna 'müşteri grubu' kolonu ve toplu atama eklenir. Müşteri sayısı çoksa işi kısaltır; ayrı bir geliştirme dilimi ister. |
| 6 | Soru 6 — Doldurduğunuz dosyaları ilk kez (prova-1 için) nasıl vereceksiniz? | Önce küçük örnek (Önerilen) | 20–30 cari ve 20–30 ürünle başlarız; başlık, vergi numarası, rol ve kod hataları küçük örnekte görülür, sonra tam döküm gelir. Seçilmeyenler: **Doğrudan tam döküm** — Bütün cari ve ürün listesi tek seferde gelir. Daha az tur; hata varsa büyük dosyada düzeltme uzun sürer. · **Yalnız cari ve ürün** — Şimdi yalnız cari ve ürün kartlarının tam dökümü; bakiyeler, çek/senet ve stok sayımı açılış gününde verilir. |
| 7 | Soru 7 — Müşteri kredi limitleri açılışta nasıl girilsin? ERP'de geçerli limiti olmayan müşterinin sevki durur ve yetkilinin tek seferlik onayıyla devam eder (FNS-D30). Limit için açılış dosyası bugün yok. | Listeyle toplu (Önerilen) | Müşteri bazında limit dosyası hazırlanır, yetkili toplu onaylar (hazırlayan onaylayamaz). İlk gün sevkler durmaz. Yeni bir açılış dosyası türü geliştirilir. Seçilmeyenler: **Elle, tek tek** — Yetkili her müşterinin limitini cari kartından girer. Geliştirme gerekmez; müşteri sayısı çoksa açılış öncesi uzun sürer. · **Açılışta girilmez** — Limitler sonradan girilir; o zamana kadar her sevk tek seferlik onayla geçer. İlk haftalarda onay yükü yüksek olur. |
| 8 | Soru 8 — Cari açılış dosyasını ve açılış stok sayımı dosyasını kim onaylasın? İki onay izni kayıtlı, kimseye verilmedi. Hazırlayan onaylayamaz (YOL-D51). İzin, ilk atama paketini onayladığınızda verilir. | Genel Müdür (Önerilen) | İkisini de Genel Müdür onaylar. Taslakta cari dosyasını Muhasebe Müdürü, stok sayımını Operasyon Müdürü hazırlar; müdür onaylarının yedeği Genel Müdür'dür (ROL-D3). Seçilmeyenler: **Çapraz müdür onayı** — Cari dosyasını Finans Müdürü, stok sayımını Muhasebe Müdürü onaylar. Açılış gecesi Genel Müdür'ü beklemez; iki müdür birbirinin alanını kontrol eder. · **Kişi bazında yazacağım** — Kişi–rol dosyasındaki (S-1) 'Atanmamış izinler' sayfasına ad yazarak belirtirsiniz. |

Soru 2'deki "diğer hesaplar ne zaman eklememiz gerekir" sorusuna oturumda şu cevap verildi (karar değildir, açıklamadır):
120 ve 320 dışındaki bir hesabın cari açılış dosyasına eklenmesi gerekmez; fatura kesilen ya da fatura alınan firma zaten
120/320 ile caridir. 136/336 gibi hesaplar yalnız Mikro hesap eşlemesinin (S-3, mali müşavir onayı) konusudur. ERP'de bugün
personel modülü yoktur; o hesaplar Mikro'da kalır.

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| KIM-D108 | Hurda ve hizmet kartlarının kod grupları (KIM-D89, KIM-D106, KIM-D67) | Hurda kartlarının ürün kodu HRD, hizmet kartlarının (fason işçilik, nakliye vb.) ürün kodu HZM grubuyla başlar. İki grup BRP, INS ve HAD gibi migration'la açılır (KIM-D106); yeni izin veya yönetim ekranı açılmaz. Hurda kg ile, hizmet kendi birimiyle (saat, sefer, adet) tutulur (KIM-D67). | Ürün kod grupları (ürün dilimi, migration, K3), ürün kartı hazırlık Excel'i |
| KIM-D109 | Cari açılış dosyasının kapsamı (YOL-D54, KIM-D92) | Cari açılış dosyasına yalnız Mikro'nun 120 (alıcılar) ve 320 (satıcılar) hesaplarındaki cariler girer: cari kartı müşteri ve tedarikçi içindir. Diğer hesap kodları cari kartına alınmaz; ilgili modülde izlenir (Sinan'ın örneği: personel, personel kartında). | Cari açılış şablonu ve doldurma kılavuzu |
| KIM-D110 | Hareketsiz cariler (KIM-D109, YOL-D52, YOL-D58) | Kapsamdaki carilerden son 2 yılda hareketi olan ya da açık bakiyesi olanlar açılış dosyasına girer. Diğerleri Mikro'da kalır; gerekince kartı elle açılır ya da geç devir penceresinde eklenir (YOL-D58). Uygulama ayrıntısı (geri alınabilir): ERP bu süzmeyi denetlemez; liste Mikro dökümü hazırlanırken süzülür. | Cari açılış doldurma kılavuzu |
| KIM-D111 | Müşteri (fiyat) grubunun açılışı (SAT-D57) | Müşteri grubu cari açılış dosyasıyla taşınmaz; şablona kolon eklenmez. ERP'de gruplar tanımlandıktan sonra cari kartında atanır. | Cari açılış şablonu (değişmez), cari kartı |
| YOL-D76 | Müşteri kredi limitlerinin açılışı (FNS-D27, FNS-D30, FNS-D56, YOL-D51) | Müşteri kredi limitleri açılışta listeyle toplu yüklenir: müşteri bazında limit dosyası hazırlanır, yetkili dosyanın tamamını onaylar; hazırlayan onaylayamaz (YOL-D51). Bunun için yeni bir açılış dosyası türü geliştirilir. | `contracts/migration/opening-templates-v1.json` (yeni tür), Finans kredi limiti (ayrı dilim) |
| YOL-D77 | Doldurma dosyalarının ilk teslimi (YOL-D54, YOL-D64) | Cari ve ürün dosyaları önce küçük bir örnekle (20–30 cari, 20–30 ürün) verilir; önizleme hataları düzeltildikten sonra tam döküm gelir. | Prova-1 hazırlığı, doldurma kılavuzları |
| ROL-D31 | Mikro kodu düzenleme izninin rolleri (KIM-D72, KIM-D105, ROL-D30) | `counterparty.accounts.integration-code.update` izni Muhasebe (MUH) ve Muhasebe Müdürü (MUHM) rollerine verilir. Karar ilk atama paketine (ROL-D30) yazılır; izin Sinan paketi onayladığında uygulanır. | Kişi–rol şablonu (S-1), ilk atama paketi, `docs/delivery/ROL_YETKI_TASLAGI_v1.md` |
| ROL-D32 | Açılış dosyalarının onay rolü (YOL-D51, ROL-D3, ROL-D30) | Cari açılış dosyasının onayı (`counterparty.opening-batches.approve`) ve açılış stok sayımı dosyasının onayı (`inventory.opening-stock.approve`) Genel Müdür (GM) rolüne verilir. Karar ilk atama paketine (ROL-D30) yazılır; izin Sinan paketi onayladığında uygulanır. Hazırlayan onaylayamaz kuralı aynen sürer (YOL-D51). | Kişi–rol şablonu (S-1), ilk atama paketi, `docs/delivery/ROL_YETKI_TASLAGI_v1.md` |

## Uygulama sırası

Bu bölüm karar değildir; kararların hangi dilimde uygulanacağını anlatan plandır (uygulama ayrıntısı, geri alınabilir).

- KIM-D108 ürün kartı hazırlık Excel'inde uygulandı (5 Aralık 2026): HRD ve HZM grupları ile beşer boş satır eklendi. ERP'de
  iki grup KIM-D106 migration'ıyla birlikte açılır (ürün dilimi, K3).
- KIM-D109, KIM-D110, KIM-D111 ve YOL-D77 cari açılış şablonunun kılavuzuna ve "Sorular" sayfasına işlendi (5 Aralık 2026).
  Şablonun kolonları değişmedi.
- YOL-D76 ayrı bir dilimdir: açılış şablonları sözleşmesine yeni tür, Finans'ta toplu limit yükleme ve onay.
- ROL-D31 ve ROL-D32 kişi–rol şablonunun (S-1) "Atanmamış izinler" sayfasına ön dolu yazıldı. Rol taslağı
  (`ROL_YETKI_TASLAGI_v1.md`) bir sonraki sürümünde bu iki kararla güncellenir.

## Sınırlar

- ROL-D31 ve ROL-D32 grant değildir. Hiçbir role, seed'e veya gerçek kullanıcıya izin verilmedi; grant, Sinan'ın ilk atama
  paketini onaylamasıyla uygulanır (ROL-D30, insan kapısı).
- Rol taslağında cari açılış dosyasını hazırlayan izin (`counterparty.parties.create`) Muhasebe Müdürü ve Genel Müdür'dedir;
  Genel Müdür dosyayı kendisi hazırlarsa onaylayamaz (YOL-D51). O durumda onayı kimin vereceği bu kararda seçilmedi.
- `identity.company-setup.first-admin.assign` izninin kimde olacağı bu kararda seçilmedi (KIM-D56); kişi–rol şablonunda sorulur.
- KIM-D109'daki "ilgili modülde izlenir" ifadesi yeni bir modül kararı değildir. ERP'de bugün personel modülü yoktur; personel
  ve ortak hesapları Mikro'da kalır. Böyle bir modül istenirse ayrıca sorulur.
- KIM-D110'daki "son 2 yıl" süresi açılış tarihine göre mi, döküm tarihine göre mi sayılacağı seçilmedi. Uygulama ayrıntısı
  (geri alınabilir): döküm tarihine göre sayılır.
- YOL-D76 dosyasının kolonları, limit para birimi ve teminat bilgisinin dosyada olup olmayacağı bu kararda seçilmedi; dilimde
  sorulur.
- Hangi alım ve satışın 120/320 yerine başka bir hesapta izleneceği ve Mikro hesap eşlemesi bu kararda seçilmedi; S-3 ve mali
  müşavir onayıyla belirlenir (EK3, EK4).
- Deployment, environment, secret, Settings aktivasyonu, grant/rol/Critical, production aktivasyonu, `OPEN-*` kapatma
  ve `.claude/settings.json` insan kapıları değişmedi.
