# Yönetim durum tespiti: 25 Aralık kesimi, 26–27 Aralık provası ve 4 Ocak kullanımı

Tespit 20 Aralık 2026, 21.40 UTC (21 Aralık 00.40 TSİ) itibarıyla yapıldı ve yalnız kayıtları okuyarak hazırlandı: test koşturulmadı, derleme yapılmadı, oturumlara mesaj gönderilmedi. Oturumlar duraklamada.

**Kaynak etiketleri**

| Etiket | Anlamı |
|---|---|
| [K] | Sinan'ın kararı |
| [B] | Oturumun kendi beyanı, Orchestration doğrulamadı |
| [İ] | Orchestration'ın kodu ve GitHub'ı okuyarak çıkardığı sonuç |
| [Ç] | CI'ın koşu sonucu |
| [Ö] | Orchestration'ın önerisi; karar değildir |

**İncelenen sürümler**

- **main e0917ca4.** Zorunlu CI koşusu 50543386778, 19 Ara 21.42 UTC'de yeşil bitti [Ç].
- **tren-13 7040b66c.** main'de olmayan 150 commit içeriyor. tren-13 için PR yok, CI koşusu yok.
- **Satış dalı:** uzaktaki baş 3bd885a1. A2'nin push edilmemiş yerel commit'i cf7b7f9 okunamadı; o oturumun ortamında duruyor.
- **Okunamayanlar:** #1441 oturumunun push edilmemiş S9a/S25 commit'leri ile Masraf oturumunun yerel avans dalı (89cf176) da okunamadı.

Saatler Türkiye saatidir (UTC+3).

---

## 1. İşletme akışları

"Uçtan uca kanıt" sütununa yalnız main'deki yeşil CI'da koşan gerçek SQL Server testleri yazıldı. Tarayıcı (Playwright) testleri ci.yml'de değil; ayrı bir iş akışında, elle veya etiketle tetikleniyor. e0917ca4 üzerinde tarayıcı kanıtı **doğrulanmadı** [İ]. Bu iş akışının son başarılı koşusu 16 Ekim'de; 16 Aralık koşuları başarısız.

| Akış | main'de bugün nereye kadar kullanılabiliyor | Yalnız dalda / yerelde olan kısım | Son başarılı uçtan uca kanıt | İlk açık engel |
|---|---|---|---|---|
| **Satış siparişi → bağlantı → sevk talebi → fiilî sevk** | **Bağlantı ve sevk talebi hariç her adım çalışıyor.** Sipariş taslağı → onay → müşteri kabulü → revizyon / iptal / satır kapama. Ardından Lojistik'te yükleme talimatı → yükleme → tartım → irsaliye onayı → kesin sevk (stok çıkışı) → teslim. Sözleşme oluşturma ve iskonto onayı da main'de. [İ] | **Bağlantı payı ve sevk talebi yalnız dalda:** uzakta 3bd885a1, A2'nin yerelinde cf7b7f9 (14 uç, iki panel). **Dalda bile Lojistik sevk talebini okumuyor.** Talep sevki durdurmuyor ve sevke bağlanmıyor. Servis kaydı da dalda yapılmamış; kayıt UX dalında, o da push edilmedi. [İ][B] | e0917ca4 CI'da koşan SQL testleri [Ç]: Lojistik'te satış sahibinin üst sınırını aşan sevkin reddi; gerçek Satış ve Finans sahipleriyle ikinci sevk; risk limiti içinde tek olaylı sevk. Satış'ta onaylı siparişin gerçek uçlarla iptali ve miktar revizyonu. **Bağlantı ve talep için CI kanıtı yok.** Yalnız yerel SQL koşusu var [B]. | **Bağlantı/talep:** S32'nin dört P1'i ve aynı son sürüme bağlı iki tam K3 incelemesi eksik. Ardından talebin Lojistik'e bağlanması gerekiyor. |
| **Satın alma → mal kabul** | **Mal kabul ve stok girişi çalışıyor.** Talep → sipariş → mal kabul (tekil ve toplu, onay ve ret) → stok girişi → mal kabul iadesi. Ekranları var. [İ] | — | e0917ca4 CI [Ç]: gerçek ürünün satın alma → mal kabul → stok yolculuğu, ayrıca Envanter'in kabul ve geri alma testleri. | Kodda bulunmadı. Kod dışı engeller (rol, veri yükleme) doğrulanmadı. |
| **Üretim → stok** | **Uçtan uca çalışıyor.** Plan → onay → üretim emri → girdi çıkışı → çıktı etiketiyle stok girişi → düzeltme → kapama → maliyet. Ekranları var. [İ] | — | e0917ca4 CI [Ç]: plan onayının girdi tahsisi ve çıkışı; sayılan çıktının etiket açması; düzeltmenin iki sahipte tek kez işlenmesi. | Kodda bulunmadı. Hat bazında kullanıcı kabulü dört hatta da "Yok" (hazırlık/20 §5.5). |
| **Banka/kasa → onay → kesin kayıt** | **Banka tahsilatı kaydı muhasebe fişi taslağına kadar gidiyor**; fişi başka bir kişi onaylıyor. Kasa tahsilatı kaydet → onayla/reddet akışıyla çalışıyor. Banka ve kasa ödemesi taslak → onay → kayıt akışıyla çalışıyor. [İ] **Fiş eşleme kataloğu boş gelir:** eşleme yüklenmeden fiş yolu kapalı kalır. | Virman ve döviz bozdurmanın dört göz onayı ile reddi yalnız #1441 dalında (68cd81f9). [İ] | e0917ca4 CI [Ç]: HTTP ile kasa tahsilatının onayı ve reddi; Finans kaydının tek normal fişe dönüşmesi. | **AG-078:** ödeme, kasa tahsilatı, çek/senet ve tahsilat için muhasebe fiş kaynağı yok. K-06'ya göre bu canlıdan önce bitmeli [K]. |
| **Masraf / avans → mahsup** | **Yalnız eski masraf ödemesi:** taslak → onay → kayıt. Kayıttan sonra ret yok. [İ] | tren-13'te masraf ödemesi önce kaydediliyor, sonra onaylanıyor veya reddediliyor (FNS-D208). Masraf beyanı yalnız ip15 dallarında (#1500, #1503). İş avansı yalnız Masraf oturumunun yerelinde (89cf176, push edilmedi). **Beyan → ödeme → mahsup bağlantısı hiçbir yerde yok.** [İ][B] | e0917ca4 CI'da yalnız eski masraf ödemesi testleri [Ç]. tren-13'teki beş "önce kayıt" SQL testi envantere girmemiş; tren adayı (A) bunları ekliyor, CI'da henüz koşmadı. | Ödeme ve mahsup adımı yok. FNS-D208'in dört göz kuralı main'de yok [K]. |
| **Finans → Muhasebe → ters fiş** | Normal fiş taslağı → onay çalışıyor. Elle ters fiş önerisi → onay da çalışıyor. [İ] | Ret olaylarını yayınlayan taraf tren-13'te (masraf ödemesi) ve #1441'de (virman, döviz). **Muhasebe hiçbirine abone değil**; fiş kaynağı kısıtı da yalnız dört kaydı kabul ediyor. Fiş numarası (FNS-D239, S9n) hiçbir yerde yok. S9a dalı okunamadı. [İ] | e0917ca4 CI [Ç]: elle ters fiş testi. **Ret olayından otomatik ters fiş kanıtı yok.** | **FNS-D227/D229:** ret olaylarını Muhasebe'ye çeviren dilim bitmeden canlıya geçilmez [K]. Ek bulgu [İ]: aboneliği olmayan olay dağıtıcıda geçiliyor, bu yüzden geçmiş ret olaylarının yeniden okunması Finans verisinden yapılmak zorunda. |
| **Mikro aktarımı** | **Kullanılamıyor.** main'de aktarım ucu, dosya yazıcısı ve ekran yok. Yalnız açılış yüklemesinde Mikro karşılaştırması ve elle çalışan toplam mutabakat aracı var; bu aracın testi CI'da koşmuyor. [İ] | K1 #1477, K1b #1499, K1c, K1d ve mutabakat #1502 dallarda. Dalda bile dosya yazıcısı, ekran ve yetki ataması yok (RK notu "uygulanmadı"). [İ] | **Doğrulanmadı.** | Mikro dosya yazıcısı (İP-17) için Sinan'ın sentetik Mikro örnek dosyası bekleniyor. Mali müşavir onaylı hesap eşlemesi henüz teslim edilmedi (PANO). |
| **Dekont baskısı** | **Yok.** main'de baskı modülü yok. Teklif, satın alma siparişi, satış siparişi, irsaliye ve etiket PDF'leri var. [İ] | Baskı modülü ve kuyruk ekranı claude/belge-yazdirma dalında. Test projesi CI'a bağlı değil; devir notunda bir test başarısız. Tetikleyici kapalı. [İ][B] | **Doğrulanmadı.** | Hiçbir Finans komutu "kontrol ettim, onaya gönder" olayını yayınlamıyor. Bekleyenler: OPEN-PRINT-01/02/04/06, beş baskı izninin rol ataması, saklama süresi. KARARLAR:72: fiziksel yazıcı yok, otomatik baskı şimdilik kapalı [K]. |

---

## 2. Kesim engelleri ile canlı kullanım engelleri

**Önemli teknik gerçek [İ]: depoda genel bir özellik anahtarı (feature flag) yok.**

- Bir özelliği "kapalı tutmanın" üç yolu var:
  - kodu main'e almamak;
  - ucu eşlemeden ve servisi kaydetmeden almak;
  - yetkiyi vermemek.
- Yetki çoğunlukla normal işle ortak olduğu için yetkiyle kapatmak normal işi de durdurur. Örnek: bağlantı, `sales.contracts.write` iznini kullanıyor.
- Ekrandaki yetenek kapısı yalnız ekranı gizler, API'yi kapatmaz.

| Açık iş | Sonuç |
|---|---|
| tren-13 adayı: B/C (#1441) ve D (#1465) eksik, PR ve CI yok | **Kesimi engeller.** tren-13 main'e girmezse 150 commit (Kasa FNS-D208…D239, AI-D78/86/87) kesimde olmaz. |
| #1441 virman dört göz (68cd81f9; CI'da mimari grubu ve derleme kırmızı; güncel tren-13'ü içermiyor) | **Kesimi engeller**, çünkü tren-13'ün B/C payı buradan geliyor. **4 Ocak'ta virman ve döviz bozdurmanın açılmasını engeller** (FNS-D208, FNS-D221 [K]). |
| S29–S32: satış bağlantı payı ve sevk talebi | **Özellik kapalı kalabilir** (S32 [K]). Aşağıda ayrıntılı. |
| S9a / S9b: ret olayından otomatik ters fiş | **4 Ocak'ta canlıya geçişi bütünüyle engeller** (FNS-D227/D229 [K], metin aşağıda). |
| S9n: fiş numarası (FNS-D239) | **4 Ocak'ta numaralı muhasebe fişi kesilmesini engeller.** FNS-D239'un canlı kapısı olduğu yazılı değil [İ]. Provada fiş numarası senaryosunu da engeller. |
| AG-078: ödeme, tahsilat ve çek/senet fiş kaynakları | **4 Ocak'ta bu hareketlerin muhasebeye fişlenmesini engeller.** K-06'ya göre canlıdan önce bitmeli [K]. |
| #1503 masraf onayı: iki P2 | **4 Ocak'ta masraf beyanı onayının açılmasını engeller.** Kesimi engellemez; beyan, ödemeye ve mahsuba bağlı değil. |
| İş avansı (S28, S34) | **4 Ocak'ta avans verilmesini engeller.** Kod yalnız yerelde; limit, para birimi ve süre değerleri girilmeden onay yok (S28.2 [K]). |
| Mikro dosya yazıcısı (İP-17) | **4 Ocak'ta Mikro aktarımını engeller.** K-11: genel elle aktarım istisnası yok [K]. **Provada "sipariş → tahsilat → Mikro → mutabakat" zincirini engeller.** |
| Dekont otomatik baskısı | **Özellik kapalı kalabilir** (KARARLAR:72 [K]). |
| Mikro K1d yerel a6b7f822 (incelenmedi, push edilmedi) | Kesime girmezse yalnız kaynak bağlantısı eksik kalır. Uzaktaki 674958b0 iki K3 incelemesinden geçti. |
| Prova-2 hazırlığı: ortam, uygulayıcı, gerçek döküm, eşleme | **Provayı bütünüyle engeller** (bkz. §4). |
| Rol atamaları (insan kapısı) | **4 Ocak'ta ilgili onayların açılmasını engeller.** En kritiği `accounting.journal.gm-approve`: limit girilene kadar her fiş GM onayı ister (S26.1 [K]). Bu rol verilmezse hiçbir fiş onaylanamaz. |

### 2.1 S29–S32 tren-15'e kalırsa sipariş ve sevkiyat nasıl yürür

Karar dayanağı S32 [K]: "25 Aralık akşamına yetişmezse satış bağlantı ve sevk talebi uçları kapalı kalır ve iş tren-15'e taşınır."

- **Mevcut akış etkilenmez.** Sipariş → onay → yükleme talimatı → tartım → irsaliye → kesin sevk → teslim zinciri main kodunda bağlantıya ve talebe hiç bağlı değil [İ].
- **Bu akışın kanıtı:** e0917ca4'te yeşil CI'da koşan Lojistik ve Satış SQL testleri [Ç].
- **Kaybedilen:** 100 t gibi bağlantıların pay takibi, kalan bağlantı raporu ve talep bazında sevk planlaması.
- **"Kapalı kalır" ne demek [İ]:** satış dalı main'e alınmaz. Ya da ucu eşleyen üç satır ve servis kaydı olmadan alınır. Genel özellik anahtarı yok.
- **Alternatif iş akışı: doğrulanmış bir alternatif yok.**
  - K-04 [K], bağlantının satış sözleşmesinde izlenmesini istiyor. main'de sözleşme oluşturma var, pay takibi yok.
  - Bağlantı payını ERP dışında (ör. elle tablo) izlemek bir işletme kararıdır. Hiçbir sürümde doğrulanmadı.
- **Öneri [Ö]:** tren-15'e kadar bağlantı miktarları sipariş açılırken elle kontrol edilsin; sorumlusu satış müdürü olsun. Bu karar sizindir.

### 2.2 S9a/S9b/S9n yetişmezse FNS-D227/D229 nedeniyle ne açılabilir

**Karar metni [K]:**

- FNS-D227: "bu dilim bitmeden canlıya geçilmez".
- FNS-D229: aynı kapıyı masraf ödemesi reddine genişletiyor.

Metin işlem bazında değil, **canlıya geçişin bütünü** için yazılmış. Bugünkü haliyle S9a/S9b bitmezse 4 Ocak'ta **hiçbir işlem** açılamaz.

**Teknik olarak ret olayı üretmeyen ve bu kapıdan etkilenmeyecek işlemler [İ]:**

- satış, satın alma, mal kabul, üretim ve lojistik;
- banka tahsilatı ve onun ters kayıt önerisi;
- banka ve kasa ödemesi;
- çek/senet ve tahsilat;
- kasa tahsilatı (kendi reddi var ama muhasebe fişi yok).

Ret olayı üretenler:

- masraf ödemesi reddi (tren-13);
- virman reddi ve döviz bozdurma reddi (#1441).

**Kısmi açılış mümkün mü [İ]:** Bunun için sizin FNS-D227/D229'u daraltan yeni bir kararınız gerekir. İşlem bazında açma kapama anahtarı yok. Örnek: masraf ödemesinde ret, onayla aynı izni kullanıyor; onayı açıp reddi kapalı tutmak mümkün değil.

**Kısmi alternatif:** main'deki elle ters fiş önerisi → onay akışı (SQL testi CI'da yeşil [Ç]). Bunu otomatik ters fişin yerine kullanmak da ayrı bir karar ister.

**Ek risk [İ]:** fiş eşleme kataloğu boş geliyor. Ayrıca AG-078 kapsamındaki ödeme, tahsilat ve çek/senet fiş kaynakları yok. Yani kapı daraltılsa bile bu hareketlerin muhasebe fişi oluşmaz.

---

## 3. Kritik kanıtların sürüme bağlanması

| İş | Son baş | Testin koştuğu baş | İncelemenin kapsadığı baş | Açık kalan adım |
|---|---|---|---|---|
| **Tren adayı (A+E)** | 3b057dd9 (ebeveyni 8fcf3a8c, tabanı 7040b66c) [İ] | 3b057dd9'da yerel ölçüm [B]: üretici exit 0, recovery 51, release 16, manifest exit 0. CI yok. d730abb3'teki ölçümler bu başa aktarılmaz. | Yok | **B/C:** #1441 yazarı 70de79aa → b6823d18 → d730abb3 → da09be6a commit'lerini ekleyecek. **D:** #1465 sahibi üç AI kaydını ekleyecek. Sonra son birleşik ağaçta kontrol, iki tam inceleme, tek PR ve ilk CI. Ardından iki ayrı kart: aday → tren-13 ve tren-13 → main. |
| **#1441 virman dört göz** | 68cd81f9 (19 Ara) | 68cd81f9'da CI kırmızı: mimari test grubu, backend/frontend derleme ve denetim [Ç]. Nedenini incelemedim. | GitHub'da iki inceleme yorumu @68cd81f9; içerikleri bu tespitte değerlendirilmedi. | Dal güncel tren-13'ü içermiyor. S25 push'u onaylı ama yapılmadı: hedef dal uzakta yok [İ]. S26a sürüyor. **Duraklama özeti gelmedi.** |
| **A2 / P1-1: R18 testi** | Uzak 3bd885a1, yerel cf7b7f9 | eff4b36 + 9eb42d7 üzerinde yerel SQL'de 5/5 [B]. CI hiç koşmadı. | Birleşmiş sürümü kapsayan inceleme yok. | Merge için iki delta incelemesi; S32'ye göre son birleşik sürümde yeniden gösterilmesi. |
| **A2 / P1-2: farklı birimde sevk (A4)** | Yerel cf7b7f9 | Yalnız birim testleri, cf7b7f9'da 3390/3390 [B]. | Yok | Push, iki tam K3 incelemesi, gerçek SQL kanıtı. |
| **A2 / P1-3: yetki, şirket kapsamı ve tekrar (A5)** | — | **Başlanmadı.** 14 uç için HTTP ve servis testi yok [B][İ]. | Yok | Madde 5 (servis ve uç testleri). |
| **A2 / P1-4: S29 pay sınırı** | 290e823 (S31) ve cf7b7f9 (başka birim), ikisi de yerel | S31 için yerel SQL 2/2 [B]. | Yok | Push, iki tam K3 incelemesi, gerçek SQL kanıtı. |
| **#1503 masraf onayı** | f198a8b5 | CI kırmızı [Ç]; başarısız adımlar recovery, release manifest ve önceki SQL hatası envanteri ile toplayıcılar. Bu, GOV-D9'daki "pin tren başında" düzenine uyuyor [İ]. | Orchestration'ın iki delta incelemesi @f198a8b5: CHANGES (pano kaydı). GitHub'daki son inceleme @4c167ae0. | **İki P2:** iş tekrarında replay yerine 404; 50'den fazla bekleyen kayıtta gelen kutusu "kullanılamıyor" dönüyor. Ayrıca S33 ve S34 uygulanmalı; ardından yeniden inceleme. |
| **#1501 banka ödemesi gönderimi (FNS-D201 zinciri)** | e62f96a6; taban claude/fns-d201-card-fx df739cec | CI'da 8 iş kırmızı, aynı pin düzeni [Ç]. | Oturum beyanı: zincir için iki K3 incelemesi + DELTA-OK [B]. GitHub'daki son incelemeler @cc4df497. e62f96a6'nın kapsandığı **doğrulanmadı**. | Zincir #1470…#1496'nın tren-14'e girmesi; S22 (#1469'un merge'ünü bekliyor). |
| **Mikro K1d** | Uzak 674958b0, yerel a6b7f822 (merge + P3) | Yerel a6b7f822'de [B]: Muhasebe 2027, Mikro SQL 24/24, frontend 53/53. | Uzaktaki 674958b0 iki K3 incelemesinden geçti [B]. **a6b7f822 incelenmedi.** | İki delta incelemesi + push. |
| **UX satış bağlantısı** | Uzak 41b80c4f, yerel bdefd3c8 | Yerel bdefd3c8'de 71/0/0 (gerçek SQL ve host testi) [B]. | 41b80c4f'de iki K3 APPROVE [B]. bdefd3c8 mekanik bir merge. | Push (onaylı, yapılmadı). A'nın 2b8bb76b düzeltmesinin merge'ü ayrı onay ister. |

---

## 4. Üç tarih için kanaat ([Ö]; tarihler tahmindir, saatler TSİ)

### 25 Aralık Cuma akşamı: kod kesimi

- **Mümkün kapsam [Ö]:**
  - main'deki mevcut akışlar;
  - tren-13 (A+E+B/C+D) iki tam inceleme ve yeşil CI ile main'e girerse Kasa dört göz zinciri;
  - incelemesi tamamlanmış tren-14 PR'ları (#1439, #1491, #1501 zinciri, #1500/#1503 düzeltilirse, Mikro K1–K1d).
- **Kesimin dışında kalması büyük olasılık olanlar:**
  - **S29–S32:** dört P1 açık, A5 başlanmadı, sürüme bağlı inceleme yok. Kalan dört günde iki tam K3 incelemesi ve gerçek SQL kanıtıyla kapanması düşük olasılık [İ].
  - **S9a + S9n:** #1441 oturumunun kendi tahmini "ikisi birden kesime sığmaz".
  - **S9b:** riskli.
- **En kritik bağımlılık:** #1441'in B/C payı. Dal güncel değil, CI'ı kırmızı ve oturumun özeti gelmedi.
- **Sorumlu:** Tren ve #1441 oturumları; birleştirme kartları Orchestration'da; tren-13 → main onayı sizde.
- **Son karar zamanı [Ö]:** tren-13 → main kartı için **24 Aralık Perşembe 18.00 TSİ**. Kesime main'den girebilmesi için.

### 26–27 Aralık: Prova-2

- **Mümkün kapsam:** yalnız kesimde main'e girmiş kod. Ek kural: CANLI_ONCESI_BIRLESIK_IS_LISTESI'ne göre 24 Aralık'tan sonra birleşen kod Prova-2'de sınanmaz. K-07'deki "25 Aralık akşamı kesim" ile **çelişki var**; netleşmesi gerekir.
- **Prova senaryoları:** kayıtlarda yalnız UAT zincirleri var (1–7: sipariş→tahsilat→Mikro→mutabakat, satın alma→Mikro, fason, ay sonu mizan, geç virman, geri yükleme/yeniden oynatma, gerçek gün).
  - **Prova-2 kontrol listesi yazılmamış** (AG-050 "Yapılmadı").
  - U01–U32 senaryo kartları bulunamadı.
- **Prova-1:** 21–22 Aralık'ta yapıldığına dair kayıt yok. Prova-1'in eksik kanıtları da açık: izole ortam, uygulayıcı, bağımsız onaylayan, veritabanı ayrımı, yedek/geri yükleme.
- **En kritik bağımlılık:** gerçek dökümlerin **23 Aralık'a kadar** teslimi ve mali müşavir onaylı Mikro hesap eşlemesi. İkisi de teslim edilmedi (PANO).
- **Ayrıca:** Mikro zinciri dosya yazıcısı olmadan sınanamaz.
- **Kayıtlarda tarih tutarsızlığı:** bazı dosyalar "23 Ara Prova-2" diyor. Bunun döküm teslim tarihi olduğu düşünülüyor; doğrulanmadı.
- **Sorumlu:** döküm ve ortam onayı sizde; senaryo listesi Koordinatör ve Orchestration'da.
- **Son karar zamanı [Ö]:** ortam, uygulayıcı ve döküm için **23 Aralık Çarşamba 18.00 TSİ**.

### 4 Ocak Pazartesi: işletme kullanımı

- **Bugünkü kararlarla tam canlı kanıtla desteklenmiyor [İ].** Dayanaklar:
  - FNS-D227/D229 tüm canlıyı ters fiş dilimine bağlıyor; dilim kodu dalda bile tamamlanmadı.
  - K-06/AG-078 fiş kaynakları yok.
  - Mikro dosya yazıcısı yok; K-11 genel elle aktarıma izin vermiyor.
  - R16 §7: iki başarılı prova olmadan hat açılmaz.
  - Üretim hatlarında kullanıcı kabulü yok.
  - GM rolü verilmedi.
- **Mümkün dar kapsam [Ö]:** satış (bağlantısız), satın alma ve mal kabul, üretim, lojistik, banka/kasa tahsilat ve ödemesi. Kanıtları e0917ca4'te. **Bunun için sizin FNS-D227/D229'u, AG-078'i ve K-11'i daraltan açık kararlarınız gerekir.**
- **En kritik bağımlılık:** ters fiş dilimi (S9a/S9b) veya bu kapıyı daraltan kararınız.
- **Sorumlu:** sizsiniz; Finans/#1441 oturumu ile Koordinatör destekler.
- **Son karar zamanı:**
  - K-07'deki dur/devam günü **31 Aralık Perşembe** [K].
  - Daraltılmış kapsamın provada sınanabilmesi için **26 Aralık Cumartesi 09.00 TSİ**'den önce [Ö].

---

## 5. Sizden beklenenler (yalnız sizin verebileceğiniz kararlar, önem sırasıyla)

| # | Konu | Gecikirse hangi iş, ne zaman etkilenir |
|---|---|---|
| 1 | **FNS-D227/D229 kapısı.** S9a/S9b yetişmezse 4 Ocak'ta canlı ertelenir mi, yoksa ret olayı üreten işlemler (masraf ödemesi, virman, döviz reddi) kapalı tutularak dar kapsamla mı açılır? | 26 Ara: prova kapsamı belirlenemez. 31 Ara: dur/devam kararı dayanaksız kalır. 4 Ocak: kararın bugünkü metniyle canlı açılamaz. |
| 2 | **Prova-2 ortamı:** izole ortam, uygulayıcı, bağımsız onaylayan, veritabanı etkisi, geri dönüş planı. Ayrıca **gerçek dökümlerin teslimi.** | 23 Ara'da gelmezse 26–27 Ara Prova-2 yapılamaz; 28–29 Ara prova-3'e kayar (YOL-D94). |
| 3 | **Mali müşavir onaylı Mikro hesap eşlemesi** ve **sentetik Mikro örnek dosyası** | Örnek dosya gelmezse dosya yazıcısı 25 Ara kesimine girmez. Eşleme gelmezse Prova-2'de Mikro zinciri sınanamaz. İkisi de yoksa 4 Ocak'ta Mikro aktarımı açılamaz (K-11). |
| 4 | **tren-13 kartları:** aday → tren-13 ve tren-13 → main (kart gelince) | 24 Ara akşamına kadar onaylanmazsa Kasa dört göz zinciri ve 150 commit kesim dışında kalır. |
| 5 | **Rol atamaları:** `accounting.journal.gm-approve` (en kritik), `logistics.weighing-differences.read` (#1491: rol kime), beş baskı izni, `settings.employee-advance-policy.manage`, `documents.files.read` | GM rolü verilmezse 4 Ocak'ta hiçbir muhasebe fişi onaylanamaz (S26.1). Diğerleri kendi ekranlarını açmaz. Provada sınanabilmeleri için 26 Ara'dan önce. |
| 6 | **AG-078 ve K-11'in daraltılması:** eksik fiş kaynaklarıyla açılış veya sınırlı elle Mikro aktarımı. K-11 ayrı onay, mükerrer önleme, günlük mutabakat, sahip ve bitiş tarihi istiyor. | 31 Ara dur/devam kararı. |
| 7 | **Avans parametreleri:** limit, para birimi, süre (KARARLAR:399, S28.2) | Girilmezse avans taslak kaydedilir ama onaylanamaz. 4 Ocak'ta avans açılmaz. |
| 8 | **S29: doğrulanmış birim dönüşümünün kaynağı** (aşağıda) | Kesimi etkilemez. S29–S32 zaten büyük olasılıkla tren-15'te. |
| 9 | **Bağlantı payı tren-15'e kadar ERP dışında mı izlenecek?** (§2.1) | 4 Ocak'tan itibaren 100 t gibi bağlantıların takibi. |
| 10 | **OPEN-PRINT-01/02/04/06 ve baskı geçmişi saklama süresi** | Baskı kapalı kalabildiği için 4 Ocak'ı engellemez (KARARLAR:72). |
| 11 | **Kart ekstresi kesim ve son ödeme günü kuralı** | Kredi kartı ekstresi dilimi (fns-d201-card-fx) bekler. |
| 12 | **K-07 ile CANLI_ONCESI listesi arasındaki kesim saati çelişkisi** (24 mü, 25 Aralık akşamı mı?) | 24 Ara'da netleşmezse Prova-2'nin hangi kodu sınadığı belirsiz kalır. |

### S29: birim dönüşümü yokken ne durur (somut örnek)

**Sipariş:** 20 t sac, satır birimi ton, bağlantı payı 20 t, 18 t sevk talebi.

1. **Normal sevkiyat durmaz.**
   - main'de Lojistik, sipariş biriminden farklı birimli yükleme satırını 409 `unit_mismatch` ile reddediyor. Bunu main'de kendim okudum: LogisticsInstructionService.cs, ~734. Yani sevk her zaman tonla kaydedilir.
   - Kantar kilogramı ayrı bir tartım kaydı olarak tutulur, sevk miktarı sayılmaz.
   - 8 t sevk edilir, kayıt "8 t" olur.
2. **Yeni sevk talebi de durmaz.** Talep oluşturma sevk miktarını hiç okumuyor (`needsShipped: false`, uzaktaki 3bd885a1'de doğrulandı [İ]).
3. **Bu örnekte pay azaltma ve geri çekme de durmaz.** Sevk tonla kaydedildiği için birim bilinmiyor durumu oluşmaz. Alt sınır 8 + 10 = 18 t hesaplanır. 12 t'ye indirme reddedilir, 18 t'ye indirme geçer.
4. **Fail-closed yalnız şu durumda devreye girer:** sevk satır biriminden farklı bir birimle kayda geçmişse. Örneğin ileride Lojistik kg ile sevke izin verirse ya da veri aktarımı böyle bir kayıt getirirse.
   - O zaman **yalnız** o satırın pay azaltma, geri çekme ve kapanışta pay bırakma işlemleri bekler (503).
   - Talep revizyonu ve kalan geri çekme de bekler.
   - Fiziksel sevk ve yeni talep durmaz.
   - Bu davranış A2'nin yerel cf7b7f9 beyanına dayanıyor [B]; kodu okunamadı.
5. **Öneri [Ö]:** (a) Kesim ve canlı için fail-closed yeterli olsun. Bugünkü Lojistik kuralı başka birimde sevki zaten engelliyor. Product dönüşüm adaptörü tren-15'te ayrıca değerlendirilsin.

### Daha önce verdiğiniz kararlar (dayanaklarıyla)

- **K-01…K-11** (19 Ara, KARARLAR.md):
  - AI kapalı.
  - Codex yalnız doğrulayıcı.
  - İki bağımsız inceleme.
  - Bağlantı ve talep (K-04).
  - Tek otomatik dekont (K-05).
  - 70 zorunlu görev ve AG-078 canlı öncesi (K-06).
  - Takvim (K-07).
  - Mikro Jump ve elle aktarım istisnası yok (K-11).
- **FNS-D208/D221:** virman, masraf ödemesi ve döviz bozdurmada dört göz ile ret ters kaydı canlıdan önce.
- **FNS-D227/D229:** ters fiş dilimi canlı kapısıdır.
- **FNS-D239 / S9 = a:** ERP fiş numarası, şirket–tür–yıl serisi.
- **20 Aralık kararları:**
  - S9–S24 (dosya 34);
  - S25 hazırlayan ≠ onaylayan; S26.1–S26.3 GM limiti; S27 yalnız süreç;
  - S28.1–S28.4 avans;
  - S29–S32 bağlantı ve talep; S32 yetişmezse uçlar kapalı, tren-15;
  - S33 fiş bağlama için üç yetki;
  - S34 avans limiti.
- **20 Aralık ekleri:**
  - 1a: önce aday, sonra main; main için ayrı kart.
  - 1b: kalan PR'lar tren-14'e.
  - 1c: R10 listesi.
  - 2: Finans tek push.
- **Danışman §6:** en fazla 13 aktif oturum; C/D/E 21 Ara 06.00, F/G/H 22 Ara 06.00; O-5 başlamaz.
- **R16–R18 kararları** (aday yayımı, AI payı, 17 SQL örneği tren CI kapsamında).

---

## Sınırlar

- Push edilmemiş yerel commit'lerin içeriği okunamadı. Bunlar A2 cf7b7f9, #1441 S9a/S25, Masraf avans dalı ve UX bdefd3c8; beyanlar [B] olarak verildi.
- #1441 oturumunun duraklama özeti gelmedi.
- Tarayıcı E2E testleri e0917ca4'te koşmadı.
- Tamamlanma yüzdesi verilmedi; dayanağı yok.
