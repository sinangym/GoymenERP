# GöymenERP — Sinan'a açık sorular (20 Aralık 2026, ~18.00 UTC)

Hazırlayan: Orchestration (ana koordinatör). Öneriler, soruyu getiren oturumun önerisidir ve karar değildir.

Cevaplarken her sorunun **Cevap** satırına seçenek harfini yaz (ör. `Cevap: a`). Gerekirse kısa bir not ekle. Boş bırakılan soru cevaplanmamış sayılır ve o konuda bugünkü davranış sürer.

## 0. Bağlam (cevaplayan yapay zekâ için)

- **Sistem:** GöymenERP; .NET 10 modüler monolit, React ön yüz, SQL Server.
- **Takvim:** Kod kesimi 25 Aralık akşamı. Prova-2 26–27 Aralık. Kullanım 4 Ocak 2027. Canlıya geçiş ayrı onay ister.
- **Akış:** İş PR'ları bir "tren" dalına (tren-13, sonra tren-14) girer, tam CI ve incelemeler tren başında yapılır, sonra main'e geçer. 20 Aralık kararları:
  - Tren-13 yalnız K3 adayıyla kapanır, kalan PR'lar tren-14'e gider.
  - R10 onayı liste halinde verilir.
- **K3:** Para, formül, yetki, veritabanı, modüller arası sözleşme ve stok işidir. K3 işi iki bağımsız tam inceleme ister.
- **İnsan kapıları:**
  - Rol ve izin atama (grant)
  - Canlı ortam
  - Gizli bilgi ve kurulum
  - OPEN-* kapatma
- **AI kapalı (K-01).** Para, stok, üretim, formül, yetki, güvenlik ve saklama politikası tahminle etkinleştirilmez.
- **Kayıt:** Kararlar `docs/handoffs/TAMAMLAMA_2026-12/KARARLAR.md` dosyasına saatle yazılır (dal: `claude/pano-kararlar-20261219`).

## 1. Tren ve yayın

### S3 — #1428 karar dizini onayı (ai.knowledge.approve)
- **Bugün:** #1428 tren-13'e birleşti ve AI karar dizinini yeniden üretti. Yeni dizin, ai.knowledge.approve onayı olmadan AI yayın bilgisi olarak etkinleşmez. Bu onayı uygulamada Sinan verir. AI zaten kapalı.
- **a) (Önerilen)** Kod ve testler main'e girer, dizin onayı sonra verilir. AI açılırken ayrı kartla sorulur. Bugün hiçbir onay işlemi yapılmaz.
- **b)** Dizin şimdi onaylanır. AI kapalı olduğu için pratik etkisi yoktur. İşlemi Sinan uygulamada kendisi yapar.
- **c)** #1428 tren-13'ten ters commit ile çıkarılır. İş kaybı olur, yeniden inceleme gerekir.
- **Cevap:**

### S4 — #1491 kantar farkı okuma izni
- **Bugün:** #1491 iki incelemeli. logistics.weighing-differences.read iznini tanımlıyor ama hiçbir role vermiyor.
- **Birleşirse ve izin hiçbir role verilmezse:** Kantar farkını kaydeden ve onaylayan kullanıcılar bu işlemleri yapmaya devam eder. Fark ayrıntı panelini ise kimse göremez.
- **a) (Önerilen)** İzin bir role verilmeden birleşir (tren-14, R10 liste onayıyla). Hangi role verileceği §6'daki rol matrisinde sorulur.
- **b)** Rol şimdi belirlenir. Ayrı bir grant PR'ı açılır (K3, iki inceleme); grant'ın uygulanması yine insan kapısıdır.
- **c)** #1491 bekler.
- **Cevap:**

## 2. Mikro aktarımı (#1499 — dayanak kartı bulunamayan üç seçim)

"Sahip" burada bir kişi değil. Fişi Mikro'ya hangi sistemin taşıdığını gösterir: ERP ya da Mikro. Sahiplik, yürürlük tarihli bir ayar olarak tutulur.

### S5 — Sahip değişince önceki fişler
- **Örnek:**
  - Fişin muhasebe tarihi 10 Ocak.
  - 15 Ocak'ta o fiş türünün sahibi ERP'den Mikro'ya geçiyor.
  - Fiş 15 Ocak'ta hâlâ aktarılmamış.
- **a) (Önerilen, bugünkü)** Muhasebe tarihindeki sahip geçerli olur. Bu fişin sahibi ERP'dir, ERP'den Mikro'ya aktarılır. Fiş kaybolmaz, iki kez gitmez. 15 Ocak'tan sonraki fişler "sahibi Mikro" gerekçesiyle ERP'den gitmez.
- **b)** Güncel sahip geçerli olur. 10 Ocak fişi ERP'den hiç gitmez; Mikro'da elle girilmesi gerekir. Eksik fiş riski vardır.
- **c)** Değişim anında bekleyen fişler kullanıcıya listelenir, her biri için ayrıca seçim istenir. Daha çok iş çıkar; 25 Aralık'a yetişmez.
- **Cevap:**

### S6 — Ters fiş, asıl fiş Mikro'ya ulaşana kadar bekler mi?
- **Bugün:** Asıl fiş Mikro'ya ulaşmadan ters fiş "asıl fiş Mikro'da değil" gerekçesiyle kuyrukta bekliyor.
- **a) (Önerilen, bugünkü)** Böyle kalır. Mikro'da asıl fişten önce ters fiş görünmez.
- **b)** Asıl fiş ve tersi aynı pakette, sırasıyla gidebilir. Daha hızlıdır; paket yarım kalırsa Mikro'da tek başına ters fiş oluşabilir.
- **c)** Ters fiş beklemeden gider. Asıl fişi olmayan ters kayıt oluşabilir; oturum önermiyor.
- **Cevap:**

### S7 — Fatura dışı fişte cari nereden alınır?
- **Bugün:** Cari, kaynak belgeden okunur (ör. tahsilatın carisi). Kaynak türü, muhasebenin o anki etkin onaylı eşleme paketinden adlandırılır. Paket değişir ve eski eşleme yeni pakette yoksa fiş "cari çözülemedi" gerekçesiyle bekler. Hesap kodundan tahmin yapılmaz.
- **a) (Önerilen, bugünkü)** Böyle kalır. Yanlış cariye fiş gitmez; paket değişiminde bazı eski fişler bekleyebilir.
- **b)** Tür, fişin kaydedildiği andaki paketten adlandırılır. Eski fişler paket değişiminden etkilenmez; küçük bir K3 işi gerekir.
- **c)** Cari, fiş satırındaki hesap kodundan (120.xx/320.xx) çıkarılır. Hızlıdır, ama yanlış cari riski vardır; oturum önermiyor.
- **Cevap:**

## 3. Mutabakat durdurma

### S8 — Onayı ve reddi tek "Decide" ucunda olan türler
- **Türler:** Sayım, fire, transfer kayıp/fazla, açılış maliyeti, kredi hareketi.
- **Bugün:** Bu türlerin reddi bakiye yazmıyor. Yine de ilgili grup durdurulmuşken ret de duruyor; iki yol tutarlı.
- **a) (Önerilen)** Böyle kalır. Güvenli yöndür, yalnız biraz fazla iş durur.
- **b)** Decide isteğinin gövdesi okunur, ret açılır. Ret işleri sürer; ek bir K3 işi gerekir.
- **Cevap:**

## 4. Finans ve muhasebe

### S9 — ERP muhasebe fiş numarası biçimi (FNS-D239)
- **Bugün:** "ERP kendi numarasını verir" kararı var, ama biçim kararı yok. Bu yüzden muhasebe ret-ters kayıt dilimi numara üretemiyor.
- **a) (Önerilen)** Mevcut Ayarlar belge numara serisiyle şirket + fiş türü + yıl bazlı (ör. MF-2026-000123). Seri boşluksuzdur ve yıl başında sıfırlanır.
- **b)** Tek sürekli seri.
- **c)** Mikro biçimini taklit eden seri.
- **Cevap:**

> Not: Eski S10 ("hiç kesinleşmeyen asıl fiş") soru değildir. **FNS-D236** zaten şunu söyler: karşı olay asıl fiş kesinleşene kadar bekler, asıl taslak iptal edilmez. Oturumun "taslağı iptal et" önerisi geri çekildi. Kararı değiştirmek istersen buraya yaz: ____

### S11 — Günlük kasa/banka raporunda kendi hesaplar arası virman
- **Bugün:** Aynı şirketin kendi kasa ve banka hesapları arasındaki virman raporda iki kez görünüyor: bir giriş, bir çıkış.
- **a)** İki satır kalır, "iç transfer" ayrı alt toplam olarak gösterilir.
- **b) (Önerilen)** Şirket toplamında netlenir; hesap kırılımında iki satır kalır.
- **c)** Hiç gösterilmez.
- **Cevap:**

### S12 — Eski virmanlarda "Onay gerekmiyor" metni
- **Bugün:** FNS-D222, kural öncesi kaydedilmiş virmanları "onaylı sayılır" diye tanımlıyor; ekran hâlâ "Onay gerekmiyor" yazıyor.
- **a) (Önerilen)** Metin "Kural öncesi kayıt — onaylı sayılır" olur. Kural değişmez.
- **b)** Metin aynen kalır.
- **Cevap:**

### S21 — Elle ödeme listesinin başlığı
- **Bugün:** Başlık "Giden banka ödemeleri"; listede kasa satırları da var.
- **a) (Önerilen)** Başlık "Giden banka ve kasa ödemeleri" olur. Tek satırlık bir değişikliktir, fark incelemesi gerekir.
- **b)** Aynen kalır.
- **Cevap:**

### S22 — Dönem devri 600/500 farkı (AG-059-02)
- **Bugün:** Yalnız okuma analizi yapıldı. Olası neden: devir yazıldıktan sonra kapalı döneme geriye tarihli olay girmesi. Kanıtlanmadı.
- **a) (Önerilen)** #1469 bittikten sonra yerel sentetik SQL testiyle kanıtlanır; push yapılmaz. Hata kanıtlanırsa düzeltme ayrıca sorulur.
- **b)** 4 Ocak sonrasına kalır. Canlıda yanlış açılış bakiyesi riski sürer.
- **Cevap:**

### S19 — Masraf beyanında ileri tarihli harcama
- **Bugün:** Harcama tarihi gelecekteki bir gün olabiliyor.
- **a) (Önerilen)** Yalnız bugün ve öncesi kabul edilir. Küçük bir kod değişikliğidir.
- **b)** Serbest kalır.
- **c)** İleri tarih yalnız uyarı verir.
- **Cevap:**

### S20 — Şirket kartı ekstre kuralı
- **Bugün:** Kesim günü, son ödeme günü ve gecikme kuralı sistemde yok; ekstre tarihlerini kullanıcı kendisi giriyor.
- **a) (Önerilen)** Böyle kalır; kart bazlı kurallar canlıdan sonra yapılır.
- **b)** Kart başına sabit kesim ve son ödeme günü tanımlanır, sistem hatırlatır. Ek iş çıkar.
- **Cevap:**

## 5. Satış ve sevkiyat

### S13 — Ürün belirleme artışına ayrı onay (ör. 20 → 22 t)
- **Bugün:** Artış, siparişin yürürlükteki revizyonunun bağımsız onayına dayanıyor. Onaylayan ne artışı yapan ne de revizyonu hazırlayan olabilir; veritabanı kısıtı bunu zorluyor.
- **a) (Önerilen)** Böyle kalır.
- **b)** Ayrı bir sales.contracts.allocation.increase.approve onayı eklenir. Yeni izin, ekran adımı ve K3 gerekir.
- **Cevap:**

### S14 — Plan fazlasında revizyon geri çekme tabanı
- **Bugün:** Yüklenen miktar kümülatif tutuluyor. Plan fazlası varsa hazırlayan kendi bekleyen revizyonunu geri çekemiyor (below_floor).
- **a) (Önerilen)** Lojistiğin "yükleme" tanımı netleşene kadar böyle kalır.
- **b)** Taban, yüklenen yerine sevk edilen miktara göre ölçülür. Bu taban formülünü değiştirir; stok/para politikası kararıdır.
- **Cevap:**

### S15 — Kalan değişikliği onayı, gelecek tedarik ayırmasını bırakmıyor (AG-058-41)
- **Örnek:** 100 kg satır, 40 kg sevk edildi, 60 kg gelecek tedarik ayrıldı.
- **Bugün:**
  - 80 kg'a azaltma hiçbir ayırmayı bırakmıyor; beklenen 20 kg'ın bırakılması.
  - Kalan iptalinde 60 kg sahipsiz kalıyor; beklenen 60 kg'ın bırakılması.
  - KLN-D65 toplam sınırı da aşılıyor.
  - Kalan iptalinde fiziksel tahsis varsa dönen ret kodu RemainderBlocked.
- **a) (Önerilen)** Kalan onayı aynı işlemde ayırmayı da bırakır. Fiziksel tahsiste ret kodu PhysicalReleaseUnavailable olur. Yeni K3 işi gerekir: modüller arası ve yeni izin.
- **b)** Kalan yolu kapanır; azaltma yalnız revizyonla yapılır.
- **Cevap:**

### S16 — Bağlı pay azaltılırken açık talep kontrolü
- **Örnek:** 30 t satır, 20 t pay, 18 t açık talep.
- **Bugün:** Pay 10 t'ya düşürülürken açık talebe bakılmıyor; sırayla da yarışla da olabiliyor.
- **a)** Azaltmada "açık talep ≤ yeni pay" kuralı ve karşı defter sürümü koşulu konur.
- **b) (Önerilen)** (a)'ya ek olarak satış satırı kilidi (KLN-D65 deseni). Yeni K3 işi gerekir.
- **c)** Böyle kalır.
- **Cevap:**

### S17 — Adet/metre tahsiste "hazır" bilgisi (sevkiyat raporu, Sipariş 360)
- **Bugün:** "Hazır" yalnız kg tahsisten okunuyor. Adet/metre tahsisi olan siparişte hücre "Okunamadı" gösteriyor.
- **a) (Önerilen)** Tahsisin kendi biriminde gösterilir (ör. "12 adet hazır"); birimler toplanmaz. Küçük bir K3 işidir, kesime sığar.
- **b)** "Okunamadı" kalır.
- **Cevap:**

## 6. Üretim

### S18 — Dilme planında net en revizyonu (AG-179)
- **Bugün:** Net en yalnız plan oluşturulurken giriliyor. Net en girilmeden kaydedilen taslak onayda 422 alıyor; düzeltmek için yeni plan açılması gerekiyor.
- **a) (Önerilen)** 4 Ocak için böyle kalır; operatör eğitimine "gerekirse yeni plan aç" notu eklenir.
- **b)** Revizyona net en girişi eklenir. Ayrı bir K3 işi gerekir ve H'nin önceliklerinin arkasına girer.
- **Cevap:**

## 7. Test ve prova

### S23 — S-1a test rol paketi PR'ı
- **Bugün:** UAT kararları, izinlerin S-1a paket onayından geleceğini söylüyor. Rol taslağı PR'ı EK6'yı (#1380) beklediği için açılmadı.
- **a) (Önerilen)** PR 21–22 Aralık'ta EK6 beklenmeden açılır, EK6 gelince fark olarak eklenir. Test paketini prova-2'den önce Sinan tek seferde onaylar. Bu yalnız test ortamı içindir.
- **b)** EK6 beklenir. İlgili UAT kartları prova-2'de "Engellendi" görünür.
- **Cevap:**

### S24 — Satış/sevkiyat gerçek SQL kanıtı
- **Bugün:** Satış oturumunun ortamında Docker yok; R18 SQL betiği ve S5 senaryosu koşulamıyor.
- **a) (Önerilen)** Kanıt, tren başındaki CI'da alınır.
- **b)** Docker ve SQL Server'ı olan ayrı, yalıtılmış bir ortam açılır. Kurulum insan kapısıdır.
- **Cevap:**

## 8. Rol matrisi (grant — insan kapısı)

Aşağıdaki izinlerin hiçbiri bugün bir role verilmedi. "—", oturumun öneri yapmadığı anlamına gelir. Her biri için rolü yaz ya da "şimdilik yok" de. Grant'ın uygulanması ayrıca insan kapısıdır.

| İzin | Oturumun önerisi | Rol (cevap) |
|---|---|---|
| settings.transition-stop.manage (otomatik durdurmayı açar/kapatır) | — | |
| accounting.mikro-export.read / manage / owners.manage | — | |
| accounting.subledger-reconciliation.manage | — | |
| settings.cost-centers.manage, settings.fixed-asset-classes.manage | — | |
| organization.fixed-assets.manage | — | |
| organization.employees.manage | — | |
| finance.expense-claims.* (beyan, onay, ödeme) | — | |
| finance.dbs.*, finance.company-cards.* | — | |
| finance.manual-receipt.approve, finance.cash-transfers.approve | Finans Müdürü | |
| sales.contracts.commitment.increase.approve (bağlantı tavanı artışı) | Satış Müdürü | |
| logistics.weighing-differences.read | Kaydeden ve onaylayan roller | |
| printing.jobs.read / confirm | Muhasebe | |
| printing.jobs.retry / reprint, printing.documents.print-first | Muhasebe Sorumlusu | |
| Belge kasası okuma (masraf fişini açmak için) | — (masraf onaylayan rollerin ihtiyacı) | |

## 9. Girilecek değerler (insan kapısı)

Değeri yaz ya da "boş kalsın" de. Boş bırakılırsa sağdaki davranış uygulanır.

| Değer | Boş kalırsa | Cevap |
|---|---|---|
| Kontrol hesabı → alt defter eşlemesi (hesap kodları mali müşavirden) | Mutabakat raporu eşleşmez | |
| FNS-D136 fiş tutar limiti ve GM ikinci onay limiti | Limit uygulanmaz | |
| Para profili: demirbaş alışı | Profil yok | |
| Para profili: masraf beyanı | Profil yok | |
| Masraf ikinci onay eşiği ve rolü | Tek adım onay | |
| İş avansı limiti ve süresi | Sınır yok | |

## 10. Belgeler ve dış kaynaklar

| Konu | Not | Cevap |
|---|---|---|
| Mikro örnek dosyası (sentetik) | Gelmezse Mikro dosya yazıcısı kesime yetişmez | |
| AI sağlayıcı sözleşmeleri ve anahtarları | Son gün 23 Aralık; AI kapalı (K-01), yalnız hazırlık | |
| AG-020 ürün ailesi taslağı (çift miktar, satış birimi) | Aile taslağı onayın bekleniyor | |
| AG-042 emanet (müşteri malı) günlük kabulü | Belge ve tartım şartı ne olsun? | |

## 11. Baskı (ADR-PRT-001)

Otomatik baskı kapalı; bu sorular işi durdurmuyor. Otomatik baskıyı açmadan önce gerekli.

| Konu | Seçenekler | Öneri | Cevap |
|---|---|---|---|
| Yazıcıya gönderim | a) şirket içi aracı servis; b) sunucudan ağ yazıcısına; c) tarayıcıdan | a | |
| Hedef yazıcı | a) şirket başına tek muhasebe yazıcısı; b) izinli yazıcı listesi | a | |
| "Basıldı" teyidi | a) yazıcı başında elle; b) aracı veya yazıcı geri bildirimi | a | |
| Aracının dekont dosyasına erişimi | a) iş başına kısa ömürlü tek kullanımlık erişim; b) aracıya özel servis kimliği | a | |
| Baskı geçmişi saklama süresi | 10 yıl (Documents ile aynı) | 10 yıl | |

## 12. Senin yapacağın işlemler (karar değil)

- **#1189:** 7885362903 ve 7885736810'un kapanış satırları ile 20 Aralık kararlarının SINAN-CEVAP satırları yalnız senin tarafından yazılabilir. İstersen yaz.
- **#1439:** 21 Aralık ~06.00 UTC'de main'e tek işlem onayı kartı gelecek.
- **Tren-13 → main:** Aday tren-13'e girip CI yeşil olunca kontrol çıktısıyla tek işlem kartı gelecek.
