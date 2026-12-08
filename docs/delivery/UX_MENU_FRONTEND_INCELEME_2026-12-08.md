# Göymen ERP — Menü, Ekran Tasarımı ve Ön Yüz İncelemesi

> **İnceleme raporu — karar değildir; kararlar `docs/decisions` ve Issue #1189'dadır.**
> Tarih: 8 Aralık 2026 · Kaynak commit: `origin/main` @ `b0b173a9` (salt okuma) · Ekran kanıtı: yerel SENTETİK deneme ortamında alınan ekran görüntüleri (depoya konmadı).
> Düzeltme: 9 Aralık 2026 errata (#1233 review bulguları); değişen sayımlar ve yöntemleri Ek B'de.

**Canlı ortam:** yerel SENTETİK deneme ortamı (geliştirme kullanıcısı = Grup Geliştirme Yöneticisi; yetkileri geniş, 120 ürün / 250 cari / 400 etiket yüklü).

**Kime:** Sinan (iş sahibi) ve ön yüz geliştiricileri. Her bölüm önce kısa ve sade bir özetle başlar, ardından geliştiriciye yetecek ayrıntıyı verir.

**Kanıt:** Bu inceleme için yerel SENTETİK deneme ortamında 30 ekran görüntüsü alındı (depoya konmadı), kaynak kodda sayımlar yapıldı (Ek B) ve karar dosyaları okundu. Hiçbir kayıt, ayar ya da form değiştirilmedi.


## 8 Aralık kararlarıyla eşleşme

Sinan bu raporun önerilerini 8 Aralık 2026'da yanıtladı. Kaynak: Issue #1189, `SINAN-CEVAP` yorumları 7531741765 ve
7532135505. Kararlar PR #1232 ile `docs/decisions/` altına kaydediliyor. **Bağlayıcı metin oradadır; bu tablo yalnız
eşleştirme kolaylığı içindir.**

| Rapordaki öneri / soru | 8 Aralık kararı |
|---|---|
| §2.2 önerilen menü ağacı | **Onaylandı.** Üst başlıklar ve sıra KLN-D1'deki gibi kalır; bütün onaylar Çalışma Merkezi › Onaylarım'da toplanır; hazırla eylemleri ekran içi düğme olur; "+ Yeni" ve menü daraltma eklenir. |
| K-6 / MN-05 yer değiştirmeler | **Onaylandı:** Kredi limiti (ve teminat) → Cari; Siparişsiz kabul → Stok & Lojistik; Açılış bakiyeleri → Ayarlar › İlk kurulum. |
| K-1 / MN-07 müşteri iadeleri menüsü | **Ayrı menü yok;** SAT-D8 değişmez. Bugünkü "Müşteri iadeleri" menü girişi SAT-D8'e uydurulmalıdır. |
| K-5 / PM-01 sipariş tarihi | Yeni satış siparişinde sipariş tarihi **bugünle dolu gelir.** |
| K-2 / MN-10 / PM-10 ana sayfa | Ana sayfa **rol bazlı iş kartları** gösterir, **gerçek adetlerle**; **sayılar yetki filtresinden geçer** (D-05/DEC-GOV-007'deki yasak bu yönde güncellenir). |
| K-3 / MN-10 favoriler | Favoriler **kalıcı** saklanır; **"son kullanılanlar" oturumluk kalır (YOL-D24 aynen).** |
| K-4 / PM-08 tahsilat | Tahsilat taslağı **listeden de** ("+ Yeni tahsilat", cari seçerek) başlatılabilir; cari kartından başlatma sürer. |

Aşağıdaki bölümlerde "karar gerekir" diye işaretli maddelerden yukarıdakiler artık kararlıdır. Diğer işaretler
(ör. favori saklama biçiminin teknik ayrıntısı) karar dosyası yayımlanınca ona göre okunmalıdır.

---

## Yönetici özeti (Sinan için, 1 dakikalık)

1. **Menü kalabalık.** Kod 118 menü bağlantısı tanımlıyor. Sizin kullanıcınız bunların **86'sını** görüyor. Yalnız "Ayarlar" altında 36, "Finans & Hazine" altında 16 bağlantı alt alta duruyor. Bağlantıların **14'ü "… onayı / … onayları" ekranı**, 12'si de bunların "hazırla" eşi. Onaylar normalde tek bir "Onaylarım" kutusunda toplanmalı.
2. **Asıl iş kutusu menüde yok.** "Onaylarım", "Görevlerim" ve "Bildirimlerim" sol menüde görünmüyor. Bunlara yalnız ana sayfadaki bağlantılarla ulaşılıyor. "Çalışma Merkezi" başlığının altında tek bir bağlantı var: İngilizce-Türkçe karışık "Work yönetimi".
3. **Ekranlar geliştirici notu gibi konuşuyor.** Ekran metinlerinde karar numaraları geçiyor (en az 45 metinde; örnek: "SAT-D140", "YOL-D18", "KLN-D88"). "Sunucu", "kaynak yok", "sonraki dilimde", "Ortak kabuk hazır", "Sahte gösterge yok" gibi ifadeler kullanıcıya gösteriliyor. 160 karakteri aşan açıklama metni 236 tane.
4. **Bazı listelerde müşteri adı yerine anlamsız kodlar var.** "Kredi Limitleri" ve "Açılış Bakiyeleri" listelerinde cari adı yerine "00e76dec" gibi iç kimlik parçaları görünüyor. Kodda kimlik basan 58 tablo hücresi, ekranda "… kimliği" diye geçen 111 etiket var.
5. **Görsel dil tutarsız.** Satın Alma başlıkları gazete yazısı gibi tırnaklı bir yazı tipiyle (Georgia), yeşil düğme ve krem renkli kutularla çizilmiş. Üretim düğmeleri yeşil, diğer modüller mavi. CSS dosyalarında 200 ayrı renk kodu, 30 ayrı yazı boyutu ve 22 ayrı durum etiketi tasarımı var. Açılır listelerin çoğu stilsiz: kodda 321 `<select>` var, yalnız 36'sının açılış etiketinde stil sınıfı (`className`) var ve ortak bir Select bileşeni yok.
6. **Önceden onaylanmış güzel tasarımlar var, uygulama onlardan uzaklaşmış.** `docs/ui` altında "LOCKED_VISUAL" (kilitli görsel) işaretli ekran resimleri duruyor (ör. Ürünler liste/detay U-01, Satış sipariş detayı S-02); Ana sayfa referansı D-01 ise **aday, kilitli değil** (`DESIGNED_NOT_LOCKED`). Bu resimlerde sekmeler, özet kartları, durum etiketleri, "Favorilerim / Son kullandıklarım" ve "+ Yeni" düğmesi var. Bugünkü ekranların "güzel görünmemesinin" asıl nedeni bu ortak tasarım dilinin koda aktarılmamış olması.
7. **Detay sayfaları tek uzun sayfa.** Cari detayı yaklaşık 5.000 piksel boyunda; 15 bölüm alt alta diziliyor ve düzenleme formları hep açık duruyor. Ürün detayında ise kalınlık, paket ve vergi bölümleri alt alta kutular hâlinde. Oysa sizin kararınız (BS-9) ürün kartında "Ebat/kalınlık" için **sekme** istiyordu.

**Önerinin özü:** Üst menü başlıkları ve sırası sizin 3 Kasım kararınızla (KLN-D1) aynı kalır. Değişen şunlar olur:
- Her başlığın altı 5–8 bağlantıya iner.
- Bütün onaylar "Çalışma Merkezi → Onaylarım"da toplanır.
- Ayarlar tek bir "ayarlar ana sayfası"na (kategoriler ve arama) dönüşür.
- Listeler sadeleşir, detaylar sekmelere taşınır.
- Açıklama paragrafları "?" yardım balonuna, karar numaraları ekrandan kaldırılır.

İş kuralları değişmez. İş kuralına dokunan her madde aşağıda **"karar gerekir"** diye işaretlendi.

---

## 1. Mevcut menü envanteri

### 1.1 Yapı

- **Kaynak:** `src/frontend/goymen-erp-web/src/shell/navigation.ts` (`NAV_GROUPS`, `CAPABILITY_NAV_LABEL`). Rota haritası `shell/capabilities.ts` (`CAPABILITY_ROUTE`).
- **Derinlik:** 2 seviye: grup başlığı ve bağlantı. Yalnız Ayarlar'da küçük harfli 3 ara başlık var: "Ana Veriler", "Sistem Yönetimi", "İlk kurulum ve veri aktarımı".
- **Davranış:** Akordeon. Aynı anda yalnız bir grup açık kalır (`AppShell.tsx:382`, `[id]`). Açık sayfanın grubu otomatik açılır. Bir bağlantı ancak sunucu o yetkiyi verdiyse çizilir (DEC-GOV-007); boş grup çizilmez.
- **Üstte:** "Ana sayfa" bağlantısı. **Araç çubuğunda:** şirket seçici, genel arama (cari, ürün, satış siparişi, etiket), "Komutlar (Ctrl+K)" paleti, "AI asistan".
- **Karar çerçevesi:**
  - **KLN-D1/D2** (Sinan, 3 Kasım 2026, `docs/decisions/SINAN_KARARLARI_2026-11-03_MENU.md`): 13 üst başlık bu sırayla: Ana Sayfa · Çalışma Merkezi · Satış · Satın Alma · Üretim · Stok & Lojistik · Ürün & Hizmet · Cari · Finans & Hazine · Muhasebe · Belgeler · Raporlar · Ayarlar. Belgeler ve Raporlar, yayımlanmış ekranları olmadığı için bugün çizilmiyor.
  - **KLN-D3:** Cari ekstresi iki yerden açılır.
  - **KLN-D4:** Belgeler hem ayrı menüdür hem her kayıtta sekmedir.
  - **K5** (Sinan, 20 Eylül 2026, `docs/delivery/TEKNIK_TUZAKLAR.md` §8): "Yeni …" eylemi ilgili listenin içindedir; menüde ayrı "Yeni" bağlantısı olmaz.
  - **SAT-D8:** Müşteri iadesine ayrı menü açılmaz.

### 1.2 Sayımlar (kodda tanımlı / geliştirme kullanıcısının gördüğü)

| Grup | Kodda bağlantı | Görülen* | İçerik (kısaltılmış) |
|---|---:|---:|---|
| Çalışma Merkezi | 1 | 1 | Work yönetimi |
| Satış | 10 | 10 | Satış talepleri · Satış teklifleri · Satış Siparişleri · Sevkiyat / İrsaliyeler · Faturaya Hazır · Satış faturaları · Resmî fatura iptal kaydı · Müşteri iadeleri · Satış raporları · Fiyat listeleri |
| Satın Alma | 5 | 4 | Satın alma talepleri · Satın alma siparişleri · Siparişsiz kabul · Hizmet ve fason alışları · Alış faturaları |
| Üretim | 1 | 1 | Üretim emirleri ("Üretim planları" ve "Aylık hurda fiyatları" yalnız sayfa içi düğme) |
| Stok & Lojistik | 12 | 10 | Stok / Malzeme Pozisyonu · Kullanılmayan fason ayırmayı bırak · Depo transferi planlama · Transfer fazla kabul onayları · Transfer kayıp talepleri · Transfer kayıp onayları · Operasyon işleri — Satış · Yükleme Talimatları · Fason teslimler · Operasyon işleri — Satın alma · Plan üstü sevk onayı · Transfer çıkışları |
| Ürün & Hizmet | 2 | 2 | Ürünler · Boya ürünleri |
| Cari | 3 | 2 | Cari Kartlar · Cariyi Şirkete Bağla · Cari Hesap Takibi |
| Finans & Hazine | 21 | 16 | Krediler · Cari Bakiye Devri · Banka Ekstresi · Resmî satış faturaları · Resmî satış faturası onayları · Tahsilat Taslakları · Giden Ödemeler · Masraf Ödemeleri · Virman ve Döviz Bozdurma · Döviz defter değeri hazırla · Döviz defter değeri onayları · Banka Hesapları · Kredi Limitleri · Müşteri Teminatları · Açılış Bakiyeleri · Müşteri Çekleri ve Senetleri · Açık kalemler · Finansal Dağıtımlar · Onaylı fatura taksit kaynağı yükle · Resmî fatura aktarım onayları · Ters Kayıt Onayları |
| Muhasebe | 17 | 4 | Muhasebe Fişleri · Dönemleri · Kontrol · Mali sınıflandırma · Kaynak fişler · SMM hesap eşlemeleri · Sevk SMM hazırlama / onayı / ters kayıt önerileri / ters kayıt onayı · Alış maliyeti farkı hazırlama / onayı · Cari Hesaplar · Üretim maliyet farkları / onayları · Fatura satırı muhasebe düzeltmesi / onayı |
| Ayarlar | 46 | 36 | Ana Veriler 38 bağlantı (organizasyon, birimler, kurlar, vergi, satış/alış/üretim/finans politikaları, belge şablonları, YZ…) · Sistem Yönetimi 4 · İlk kurulum 4 |
| **Toplam** | **118** | **86** | + "Ana sayfa" |

\* Ekran görüntülerinden sayıldı. Gerçek rollerde (Satış Temsilcisi, Depo, Finans…) bu sayı çok daha küçük olacak (rol listesi `docs/delivery/ROL_YETKI_TASLAGI_v1.md`). Yöneticide ve Genel Müdürde ise 86'ya yakın kalır.

**Menüde olmayan ama günlük kullanılan sayfalar:**
- `/onaylarim` (Onaylarım), `/onaylarim/kuyruk`, `/gorevlerim`, `/bildirimlerim`: yalnız ana sayfadan açılıyor.
- `/uretim/planlar`, `/uretim/hurda-fiyatlari`: yalnız Üretim emirleri sayfasındaki düğmeyle açılıyor.
- `/cari/musteri-gruplari`: Cari Kartlar başlığının ortasındaki bir bağlantıdan açılıyor.
- `/stok/hareketler`, `/stok/eksik-uyarilari`: Stok sayfasındaki bağlantılardan açılıyor.
- Mizan (`/muhasebe/mizan`): yayım bekliyor.

### 1.3 Sorunlar

| # | Sorun | Kanıt |
|---|---|---|
| M1 | **Fazla bağlantı.** Bir grupta 16–38 bağlantı alt alta. Ayarlar açıldığında menü ekranın 2 katı uzuyor ve tek tek okumak gerekiyor. | ekran görüntüsü |
| M2 | **Onaylar dağınık.** 14 bağlantı "… onayı/onayları", 12 bağlantı bunların hazırlık eşi (toplam 26). Aynı iş "hazırla" ve "onayla" diye iki ayrı bağlantıya bölünmüş: Sevk SMM ×4, Alış maliyeti farkı ×2, Üretim maliyet farkı ×2, Fatura satırı ×2, Döviz defter değeri ×2, Resmî satış faturası ×2, Resmî fatura aktarımı ×2, Transfer fazla kabul / kayıp ×3, Açılış stok ×2, Cari açılış ×2. Öte yandan "Onaylarım" sayfası "Onay bu ekrandan verilmez" diyor ve yalnız 4 kaynağı listeliyor. | `navigation.ts`, ekran görüntüsü |
| M3 | **Çalışma Merkezi boş.** Grupta tek bağlantı var ("Work yönetimi", İngilizce kelimeyle). Onaylarım, Görevlerim ve Bildirimlerim menüde değil. | ekran görüntüsü |
| M4 | **Eylem adları menüye konmuş.** "Kullanılmayan fason ayırmayı bırak", "Döviz defter değeri hazırla", "Onaylı fatura taksit kaynağı yükle", "Depo transferi planlama", "Cariyi Şirkete Bağla". Bunlar ekran içindeki düğme olmalı. | `navigation.ts` |
| M5 | **Yer uyumsuzlukları (KLN-D1 metnine göre).** KLN-D1 "Cari (kartlar, Cari 360, ekstre, **risk**)" diyor; Kredi Limitleri ve Müşteri Teminatları ise Finans'ta duruyor. KLN-D1 "Stok & Lojistik (… **mal kabul**)" diyor; "Siparişsiz kabul" ise Satın Alma'da. "Açılış Bakiyeleri" Finans'ta, ama açılış stok ve cari açılış dosyası Ayarlar › İlk kurulum'da. | `navigation.ts` |
| M6 | **Karar ile çelişki.** SAT-D8 "Müşteri iadesine ayrı menü yok" diyor; menüde "Müşteri iadeleri" bağlantısı var (UI-70b). **karar gerekir** | `SINAN_KARARLARI_2026-10-25_SATIS.md` |
| M7 | **Tekrar ve çift yol.** "Satış teklifleri" bağlantısı ile "Satış talepleri" sayfasındaki "Teklifler" sekmesi aynı yere gidiyor. "Cari Hesap Takibi" (Cari) ile "Cari Hesaplar" (Muhasebe) aynı defteri farklı adlarla açıyor; KLN-D3 iki yeri istiyor ama ad birliği istemiyor değil. | ekran görüntüsü, KLN-D3 |
| M8 | **Ad tutarsızlığı.** Büyük-küçük harf karışık: "Satış Siparişleri" / "Satış talepleri" / "Yükleme Talimatları" / "Fason teslimler". Menü adı ile sayfa başlığı farklı: "Satış Siparişleri" → "Satış siparişi taslakları"; "Kredi Limitleri" → "Cari kredi limitleri". "Stok / Malzeme Pozisyonu" ve "SMM" gibi teknik kısaltmalar açıklamasız. | ekran görüntüsü |
| M9 | **Kişisel kısayol yok.** Favoriler, son kullanılanlar (yalnız Ctrl+K içinde var), menüyü daraltma ve "+ Yeni" düğmesi yok. Ana sayfa aday referansında (`D-01`, kilitli değil: `DESIGNED_NOT_LOCKED`) bunların hepsi var. | `docs/ui/assets/original/dashboard-reference/D-01…png` |
| M10 | **Genel arama dar.** Yalnız cari, ürün, satış siparişi ve etiket aranıyor. İrsaliye, fatura, alış siparişi, üretim emri, plaka aranamıyor. Referans tasarımda "Cari, Sipariş, Ürün, İrsaliye, Fatura, Plaka". | ekran görüntüsü, `paletteText.ts` |

---

## 2. Önerilen menü (bilgi mimarisi)

### 2.1 İlkeler

1. **Üst başlıklar ve sırası KLN-D1'deki gibi kalır** (Sinan kararı). Belgeler ve Raporlar ekranları gelince eklenir. Alt seviye düzeni karar değildir; `navigation.ts` yorumuna göre "yalnız çizim yeri" kodun işidir. Yine de Sinan'a ekran görüntüsüyle gösterilip onay alınması önerilir.
2. **Bir başlık altında en çok 8 bağlantı.** Fazlası için sekme kullanılır: aynı iş ailesi tek bağlantı olur, sayfa içinde "Hazırlık / Onay bekleyen / Ters kayıt" gibi sekmeler açılır. Kodda bunun örneği zaten var: `NAV_PURPOSE_CAPABILITIES` belge şablonlarında iki yetkiyi tek bağlantıda birleştiriyor.
3. **Onaylar tek yerde:** Çalışma Merkezi › Onaylarım. Modül onay ekranları ve rotaları silinmez, yetki kapıları değişmez. Yalnız menü girişi Onaylarım'a taşınır. Tam taşıma için iş kutusunun bütün onay türlerini listelemesi gerekir; bu bir backend bağımlılığıdır (Codex şeridi), iş kararı değildir.
4. **Görünürlük yine yalnız yetkiyle belirlenir.** Rol bir şey açmaz; bir rol yalnız yetkisi olan bağlantıları görür (DEC-GOV-007). Rol bazlı yalnız "varsayılan ana sayfa bileşenleri" ve "önerilen favoriler" olur. Bunlar da yetki vermez.
5. **Oluşturma liste içinde kalır (K5).** Ek olarak araç çubuğuna "+ Yeni" açılır menüsü konur. Bu menü, Ctrl+K'nın bugün sunduğu aynı "Yeni …" ekranlarını gösterir ve aynı yetki kuralına uyar. Menüye "Yeni" bağlantısı eklenmez.

### 2.2 Önerilen ağaç

> Açıklamalar: **[taşı]** başka gruptan gelir · **[birleştir]** birden çok bağlantı tek bağlantıda sekmeli olur · **[eylem]** menüden çıkar, ekran içi düğme olur · **[KLN-D1]** KLN-D1 metninin uygulamasıdır.

```
Ana Sayfa                     (rol bazlı: Bugünkü işlerim · Dikkat gerektirenler · Son kullanılanlar)
Çalışma Merkezi
  ├ Onaylarım                 [taşı] /onaylarim — bütün "… onayları" girişleri burada, türe göre filtre
  ├ Görevlerim                [taşı] /gorevlerim
  ├ Bildirimlerim             [taşı] /bildirimlerim
  ├ Yaklaşan yasal süreler    [taşı] Ayarlar'dan (okuma ekranı, günlük iş)
  └ İş kuralları ve vekâletler  (eski "Work yönetimi"; yalnız yetkiliye)
Satış
  ├ Talepler ve teklifler     [birleştir] Satış talepleri + Satış teklifleri (sekmeler zaten var)
  ├ Siparişler
  ├ Sevkiyat / İrsaliyeler
  ├ Faturalama                [birleştir] Faturaya hazır · Satış faturaları · Resmî iptal kayıtları (sekme)
  ├ Müşteri iadeleri          ← karar gerekir (SAT-D8: ayrı menü yok; ya sipariş/fatura içine sekme ya SAT-D8 güncellenir)
  ├ Fiyat listeleri
  └ Satış raporları           (Raporlar menüsü yayımlanınca oraya)
Satın Alma
  ├ Talepler
  ├ Siparişler                [birleştir] Mal · Hizmet ve fason (sekme)
  └ Alış faturaları
Üretim
  ├ Üretim planları           [taşı] bugün yalnız düğme
  ├ Üretim emirleri
  └ Aylık hurda fiyatları     [taşı] bugün yalnız düğme
Stok & Lojistik
  ├ Stok durumu               (eski "Stok / Malzeme Pozisyonu")
  ├ Stok hareketleri          [taşı] bugün yalnız bağlantı
  ├ Sevk işleri               (Operasyon işleri — Satış) + Yükleme talimatları [birleştir] (sekme)
  ├ Mal kabul                 (Operasyon işleri — Satın alma) + Siparişsiz kabul [taşı][KLN-D1]
  ├ Depo transferleri         [birleştir] Planlama · Çıkışlar · Kayıp talepleri (sekme; onaylar → Onaylarım)
  └ Fason teslimler           ("Kullanılmayan fason ayırmayı bırak" [eylem] → stok/fason ekranında düğme)
Ürün & Hizmet
  ├ Ürünler
  └ Boya ürünleri             (ileride Ürünler içinde filtre/sekme olabilir)
Cari
  ├ Cari kartlar              ("Cariyi şirkete bağla" [eylem] → liste içi düğme; "Müşteri grupları" sekme)
  ├ Cari ekstre               (eski "Cari Hesap Takibi"; KLN-D3)
  └ Risk: limit ve teminat    [taşı][KLN-D1] Kredi limitleri + Müşteri teminatları (sekme; rota Finans'ta kalır)
Finans & Hazine
  ├ Tahsilatlar
  ├ Ödemeler                  [birleştir] Giden ödemeler · Masraf ödemeleri
  ├ Kasa ve banka             [birleştir] Banka hesapları · Banka ekstresi · Virman ve döviz bozdurma
  ├ Çek ve senet
  ├ Banka kredileri           (eski "Krediler")
  ├ Açık kalemler ve eşleştirme [birleştir] Açık kalemler · Finansal dağıtımlar
  ├ Resmî faturalar           [birleştir] Resmî satış faturaları · Onaylı fatura taksit aktarımı
  └ Dönem işlemleri           [birleştir] Döviz defter değeri · Cari bakiye devri
     (Açılış bakiyeleri [taşı] → Ayarlar › İlk kurulum; tüm "… onayları" → Onaylarım)
Muhasebe
  ├ Fişler                    (+ normal fiş taslakları)
  ├ Dönemler
  ├ Kontrol                   [birleştir] Muhasebe kontrol · Kaynak fişler
  ├ Maliyet düzeltmeleri      [birleştir] Sevk SMM · Alış maliyet farkı · Üretim maliyet farkı · Fatura satırı düzeltmesi
  │                            (her birinde Hazırlık / Ters kayıt sekmesi; onaylar → Onaylarım)
  ├ Cari hesaplar (muhasebe görünümü)  (KLN-D3)
  └ Hesap tanımları           [birleştir] Mali sınıflandırma · SMM hesap eşlemeleri
Belgeler                       (KLN-D4; merkezi arşiv yayımlanınca)
Raporlar                       (yayımlanınca; satış raporları, mizan buraya)
Ayarlar                        (menüde yalnız kategoriler; her biri bir "ayar ana sayfası" açar)
  ├ Şirket ve organizasyon    Organizasyon · İş merkezleri (+ kapasite sekmesi) · Şirket vergi no · Logo/antet ·
  │                           Belge şablonları (Satış/Stok/Lojistik sekme) · Belge numara serileri
  ├ Birim, para ve kur        Birim profilleri · Birim çevrim politikası · Para profilleri · Kurlar
  ├ Vergi                     Vergi (KDV/tevkifat) · Satış fason vergi varsayılanı · Alış fason vergi varsayılanı
  ├ Satış kuralları           İskonto limitleri · Sözleşme iskonto sınırı · Teslim toleransı · Onay tutar eşikleri
  ├ Satın alma ve depo        Alış faturası fark toleransı · Depo transfer tartısı · Masraf ve hizmet tipleri
  ├ Üretim                    Parametre profilleri · Tolerans profilleri · Fire maliyete katılımı · Boya rengi ve hurda türü
  ├ Finans                    Finans onay politikaları · Kasa sayım farkı · Banka kurumları · Teminat türleri · Teminat oranları · Finans açılış dönemi
  ├ İş akışı ve yapay zekâ    Onay süreleri · Bildirim etkinlik süresi · Yasal süre takvimi · Yapay zekâ yönetimi
  ├ Sistem yönetimi           Kullanıcılar ve yetkiler · Kullanıcı yönetimi · Denetim kaydı · Giriş deneme sınırı
  └ İlk kurulum ve veri aktarımı  Açılış stokları · Cari açılış dosyası · Açılış bakiyeleri [taşı] · Ürün içe aktarma
```

**Sonuç:** Üst başlık sayısı aynı kalır (bugün 10 çizili). Alt bağlantı sayısı en geniş yetkili kullanıcıda **86'dan yaklaşık 50'ye**, Ayarlar'da **36'dan 10 kategoriye** iner.

### 2.3 Rol bazlı görünüm (yetki kuralı değişmeden)

Her rol yalnız yetkisi olan bağlantıları görür. Aşağıdaki tablo bir hedef örnektir; rol tanımları `ROL_YETKI_TASLAGI_v1.md`'den alındı. Yetki atama insan kapısıdır, bu belge yetki önermez.

| Rol | Ana sayfa bileşenleri (öneri) | Önerilen favoriler |
|---|---|---|
| SAT Satış Temsilcisi | Açık taleplerim, onay bekleyen siparişlerim, termini yaklaşanlar | Yeni sipariş, Siparişler, Cari kartlar, Stok durumu, Fiyat listeleri |
| SATM / ALMM / FINM / MUHM / OPM (müdürler) | Onaylarım (türe göre adet), geciken onaylar | Onaylarım, kendi modül listeleri |
| DEPO / KNT | Bugünkü sevk işleri, beklenen mal kabuller, transferler | Sevk işleri, Mal kabul, Stok durumu |
| UPL / UOP | Bugünkü planlar ve emirler | Üretim planları, Üretim emirleri, Stok durumu |
| FIN | Bugünkü tahsilat ve ödemeler, açık kalemler | Tahsilatlar, Ödemeler, Cari ekstre |
| MUH | Muhasebe kontrol kuyruğu, faturaya hazır | Fişler, Kontrol, Faturalama |
| GM | Bütün onaylarda yedek kuyruk, dikkat gerektirenler | Onaylarım, raporlar |
| SYS | Sistem yönetimi | Ayarlar |

- Ana sayfada **adet ve gösterge** göstermek bugün bilinçli olarak yok (ShellHome D-05 notu: "sayı veya KPI göstermez"; DEC-GOV-007: sahte gösterge yok). Gerçek veriyle adet göstermek **karar gerekir**. Hangi göstergenin kime görüneceği iş kararıdır.
- Favoriler kullanıcıya özel saklanır. Saklama yeri bir karardır: YOL-D24 "son ekranlar sekme kapanınca unutulur" diyor. Favorilerin kalıcı olup olmayacağı **karar gerekir**.

### 2.4 Genel arama ve komutlar

- **Araç çubuğu araması:** Mevcut 4 türe irsaliye, satış/alış faturası, alış siparişi, üretim emri, yükleme talimatı ve plaka eklenir. Yazarken açılan öneri listesi gösterilir; Enter tam sonuç sayfasını açar. Yeni türler backend arama portu ister (M–L).
- **Ctrl+K paleti:** Bugün ekran açıyor ve "Yeni …" sunuyor. Şunlar eklenir:
  - Kayıt numarasıyla doğrudan açma (ör. `SP-2026-1842`, `CAR-000001`, `SAC-1`).
  - Ayarlar içinde arama (36 ayarın adıyla).
  - Kısayol listesi: `g s` Satış siparişleri, `g c` Cari, `n` Yeni.
- **"+ Yeni" düğmesi:** Araç çubuğunda durur ve paletteki 13 "Yeni …" eylemini (`PALETTE_CREATE_LABEL`) yetkiye göre gösterir. UI_DESIGN_SYSTEM §3 zaten "+ Yeni"yi öngörüyor.
- **Menü daraltma ve çoklu açık grup:** Menü simge moduna daraltılabilir. Birden çok grup aynı anda açık kalabilir; açık gruplar oturum boyunca hatırlanır.

---

## 3. Ekran ekran bulgular

### 3.0 Bütün modüllerde görülen kalıplar

| # | Kalıp | Ölçü / kanıt | Öneri |
|---|---|---|---|
| G1 | **Karar numarası ekranda** | 45 kullanıcı metni / 14 dosya (bu raporun betiği; iki bağımsız review 47/13 ve 49/15 ölçtü; aralık yönteme bağlı, bkz. Ek B). En çok `sales/salesText.ts` (23), `settings/aiGatewayText.ts` (6). Ayrıca `work yönetimi` tablosunda "0 · karar varsayılanı (YOL-D18)". Örnekler: "(SAT-D140)", "(SAT-D216)", "(OPEN-010)", "Karar KIM-D37 önerileri", "AI-D42 — …" | Kullanıcı metninden bütün `XXX-D123`, `DEC-…`, `OPEN-…`, `AT-…` kimlikleri kaldırılır. İzlenebilirlik kod yorumunda kalır. `listFormAudit`'e yeni statik kural eklenir: "kullanıcı metninde karar kimliği yok". |
| G2 | **Geliştirici dili** | "eşleştirmeyi sunucu yapar", "Sayılar sunucudan gelir; bu ekran toplama… yapmaz", "kaynak yok", "Birim referansları sunucudan kimlik olarak gelir; birim düzenleme sonraki dilimdedir", "Ortak kabuk hazır", "Sahte gösterge yok", "İstisna ana sayfası kapalı", "Server yetenek bilgisi çözülemedi", "sürüm 0", ekran kodları "P-01", "P-05 · Satınalma Sipariş 360", "ST-04". Teknik kelime geçen metin: 340 | Silinir ya da iş diliyle yazılır: "kaynak yok" → "Tanımlı değil"; "sunucu…" cümleleri tamamen kaldırılır. |
| G3 | **Uzun açıklama kutuları** | 160 karakteri aşan metin: 236 (Satış 66, Ayarlar 36, Üretim 28, Finans 22, Satın Alma 18, Cari 17). 300 karakteri aşan: 21. En uzunu: Açılış bakiyeleri, 617 karakter (6 satır paragraf, ekran görüntüsü). | Kural: başlığın altında **en çok tek satır** açıklama. Kurallar alan yanındaki "?" yardım balonuna ya da sayfa sağındaki "Nasıl çalışır?" çekmecesine taşınır. Uyarı metni yalnız durum gerçekten oluşunca çıkar (ör. pay toplamı ≠ %100). |
| G4 | **İç kimlik gösterimi** | Kredi limitleri: Cari hesap = "00e76dec", Cari = "33998430" (`shortCreditLimitReference = id.slice(0,8)`, `CreditLimitText.ts:153`). Açılış bakiyeleri: "Kayıt / Hedef kimliği / Cari" sütunları kimlik parçası. Kodda `<td>{…Id}</td>` 58 hücre, "… kimliği" etiketi 111. Cari detayda "Halef cari kimliği" serbest metin kutusu. | Her yerde **kod + ad** gösterilir (ör. "CAR-000001 · SENTETIK Yapı…"). Kimlik isteyen kutular aramalı seçiciye (combobox) çevrilir. Bazı okuma modelleri adı döndürmüyor → backend okuma alanı gerekir (Codex şeridi). |
| G5 | **Sayfa başı düzensiz** | "Yeni" düğmesinin yeri her ekranda farklı: sağ üst (Ürünler, Cari, Satış talepleri), başlığın ortası (Satış siparişleri ekran görüntüsü), filtrenin yanı (Satın alma talepleri), düz bağlantı (Banka hesapları "Yeni banka hesabı öner" ekran görüntüsü). Hiç yok (Tahsilat taslakları: "cari hesabın ekranından başlatılır"). Düğme adı da değişiyor: "Yeni", "Yeni taslak", "Yeni talep", "Yeni yükleme talimatı". | Ortak `PageHeader`: solda başlık + tek satır açıklama + (?); sağda ana eylem (her zaman "Yeni <kayıt adı>", birincil mavi); ikincil eylemler "⋯" menüsünde; geri bağlantısı başlığın üstünde (breadcrumb). |
| G6 | **Boş durum** | "Kayıt yok — satın alma talepleri / Bu görünümde henüz kayıt yok." Kart 560 px genişlikte, sol üstte duruyor; eylem yok. | Ortalanmış boş durum + açıklama + ana eylem ("İlk talebi oluştur") + filtre varsa "Filtreleri temizle". |
| G7 | **Tarih biçimi karışık** | Aynı tabloda "2026-11-30" ve "8 Ara 2026 21:04" (ekran görüntüsü). Tarih kutuları tarayıcıya bağlı "gg.aa.yyyy" gösteriyor. | Tek biçim: `08.12.2026` ve `08.12.2026 21:04`. Ortak `DateInput` ve biçimleyici. |
| G8 | **Filtre düzeni** | Ürünlerde 9 filtre alanı her zaman açık (ekran görüntüsü). Satış ve satın almada tek "Durum" seçimi, yeri değişken. Cari ve Stok'ta "Tüm filtreler" düğmesi var (iyi örnek). | Standart `FilterBar`: arama + 1–2 hızlı filtre (çip); gerisi "Tüm filtreler" çekmecesinde; seçili filtreler çip olarak görünür. |
| G9 | **Durum etiketi** | "Aktif" Ürünler'de yeşil çerçeveli hap, Arama'da mor zeminli, Cari'de yeşil nokta. CSS'te 22 ayrı badge/chip/status sınıfı var (20 dosya); ortak `StatusIndicator` yalnız 43 yerde kullanılıyor. | Tek `StatusChip` (nötr/bilgi/başarı/uyarı/tehlike); bütün modüller bunu kullanır. |
| G10 | **Düzenleme formları hep açık** | Cari detayda resmi unvan, ticari unvan, grup şirketi, vergi dairesi, halef, satış/alış kodu, müşteri grubu, e-belge, e-fatura senaryosu, IBAN formları sayfa yüklenince açık (ekran görüntüsü). Ürün detayında da 6 bölüm alt alta (ekran görüntüsü). | Okuma görünümü önce gelir; her bölümün sağında "Düzenle" düğmesi olur ve form o zaman açılır (yerinde veya çekmecede). |

### 3.1 Örnek A — "Yeni satış siparişi taslağı" (`/satis/siparisler/yeni`)

**Bugün** (ekran görüntüsü):
- **Müşteri bölümü:** "Cari ara" kutusu ve ayrı "Ara" düğmesi. Yanında 250 seçenekli düz "Cari ve şirket hesabı" listesi. Altında "eşleştirmeyi sunucu yapar" notu, **stilsiz gri tarayıcı düğmesi** "İşlemden ayrılmadan cari oluştur" (`cari/CariQuickCreate.tsx:63`, sınıfsız `<button>`) ve "Daha fazla cari".
- **Sipariş ve teslimat:** "Para birimi" kapalı, altında 3 satırlık "Para birimleri sipariş tarihine göre listelenir; önce sipariş tarihini girin."
- **Vade kutusu:** 3 paragraf kural + "Vade tanımlı değil. Vade girilmeden sipariş onaylanamaz." + düğme. Metin: `salesText.ts:1901–1905`.
- **Alıcı vergi durumu:** "(SAT-D140)" ve KDV istisna kuralı paragrafı. "Alıcı durumları okunuyor…" yazısı ekranda kalıyor. Seçim kutusu etiketin hemen yanına yapışık, stilsiz ve küçük.
- **Sipariş satırları:** "Fason hizmet siparişi" onay kutusu ve 2 satır açıklama. "Ürün ara" + "Ürünleri getir" + 2 açıklama + sarı uyarı kutusu ("Satışa uygun ürün adayları hazır olana kadar satırlar ve gönderim kapalı").
- **Genel:** Form 1400 px ekranın yaklaşık 960 px'ini kullanıyor; satır tablosu yok. Toplam 9 açıklama paragrafı, 1 karar kimliği, 3 farklı görünüşte seçim kutusu.

**Önerilen düzen** (iş kuralları aynen korunur):

```
[← Siparişler]  Yeni satış siparişi   (Taslak)                         [Vazgeç] [Taslağı kaydet]
┌──────────────────────────────── sol: form (2/3) ───────────────────────────────┬── sağ: özet (1/3, yapışkan) ──┐
│ Sipariş türü:  (●) Normal  ( ) Fason hizmet  (?)                              │ Şirket: GDC                   │
│ ─ Müşteri ve sipariş ────────────────────────────────────────────────────────  │ Müşteri: —                    │
│ Müşteri  [ Kod veya ad yazın…            ▾ ]  (+ Yeni cari, listenin altında)  │ Risk / limit: —               │
│ Sipariş tarihi [08.12.2026]   Para birimi [TRY ▾] (tarih yoksa: "Önce tarih")  │ Satır: 0 · Tutar: —           │
│ ─ Teslimat ─────────────────────────────────────────────────────────────────   │ Vade: Tanımlı değil ⚠         │
│ Adres [▾]   Teslim alacak kişi [▾]   Termin [  ]   Not [        ]              │ Vergi durumu: Normal          │
│ ─ Ödeme ve vergi ───────────────────────────────────────────────────────────   │ ───────────────────────────── │
│ Vade      "Tanımlı değil"  [Vade tanımla]  (?)                                 │ Taslak stok, irsaliye veya    │
│ Alıcı vergi durumu [Normal ▾]  (?)                                             │ fatura oluşturmaz. (küçük not)│
│ ─ Satırlar ─────────────────────────────────────────────────────────────────   │                               │
│ | Ürün [ara ▾] | Miktar | Birim | Birim fiyat | İskonto | Tutar | ⋯ |  [+ Satır] │                               │
└────────────────────────────────────────────────────────────────────────────────┴───────────────────────────────┘
```

- **Müşteri:** Tek bir **aramalı seçici** (yazdıkça sonuç). "Ara", "Daha fazla cari" ve 250 seçenekli liste kalkar. "+ Yeni cari", seçici listesinin altında stilli ikincil düğme olur ve hızlı oluşturma çekmecesini açar (mevcut `CariQuickCreate` mantığı aynen kalır).
- **Para birimi:** Tarih girilmeden kapalı kalır; açıklama yerine kutunun içinde "Önce sipariş tarihini seçin" yazar. Sipariş tarihinin bugünle önceden dolu gelmesi kullanışlıdır. Ancak tarih iş anlamı taşıdığı için (kur ve fiyat geçerliliği) **teyit gerekir**.
- **Vade:**
  - Satırda yalnız durum görünür ("Tanımlı değil" / "%50 nokta 30 gün + %50 sevk 60 gün").
  - "Vade tanımla" çekmece açar; çekmecede taksit tablosu (tip, gün, pay) ve canlı "Pay toplamı: 100 / 100" göstergesi olur.
  - Kurallar (?) balonuna taşınır: "Nokta vade: sipariş tarihi + gün. Sevk vadesi: her sevkin tarihi + gün. Takvim günü sayılır, tatil kaydırılmaz. Tutar kuruşa yuvarlanır, fark son taksite eklenir."
  - "Vade girilmeden sipariş onaylanamaz" bilgisi sağ özet panelinde ⚠ olarak görünür.
- **Alıcı vergi durumu:** Etiketli standart seçim kutusu, varsayılan "Normal". "(SAT-D140)" ve paragraf kalkar. İstisna kodu ve belge alanları **yalnız** "İhraç kayıtlı / istisna belgeli" seçilince açılır. Altlarında tek satır: "Kod veya belge eksikse fatura bekler." "Alıcı durumları okunuyor…" yerine kutunun içinde yükleme göstergesi olur.
- **Fason:** Formun en üstünde "Sipariş türü" seçimi olur (sonradan değişmediği için başta sorulur). Açıklaması (?) balonunda: "Müşterinin malını işleriz, işçilik faturalanır; yalnız Hizmet kalemleri eklenir."
- **Satırlar:** Ürün araması tablonun ilk sütununda yapılır. Sarı uyarı kutusu yerine, ürün listesi gelene kadar "+ Satır" düğmesi kapalı kalır ve üzerinde tek satır neden yazar.
- **Kural değişikliği yok:** Vade zorunluluğu, KDV istisna kuralı, para birimi–tarih bağı ve fason kuralı aynen kalır. Yalnız sunuş değişir.

### 3.2 Örnek B — Ürünler listesi ve ürün detayı

**Bugün** (ekran görüntüsü):
- **Sütunlar:** Kod · Ad · Sınıf/aile · **Roller** · Ana stok birimi · Durum · **Tamlık** · Son değişiklik.
- **Roller sütunu:** Her satırda "Alınabilir, Satılabilir, Üretim girdisi, Üretim çıktısı — değerlendirilmedi" yazıyor ve satırı 2 satıra bölüyor. **Tamlık** her satırda "Değerlendirilmedi". Sentetik veride 120 ürünün hepsinde aynı olduğu için bilgi taşımıyor.
- **Filtreler:** 9 filtre alanı ve rol filtresi açıklaması hep açık.
- **Kod sütunu:** Dar olduğu için "BRP-10" iki satıra bölünüyor.
- **Detay sayfası:** Sekme yok. Kalem tipi, Muhasebe ürün sınıfı, Ebat/kalınlık, Metre ağırlığı tablosu, Paket standardı ve Paket onayı alt alta kutular hâlinde. Her kutuda 2–3 satır kural metni ve "(kaynak yok)" ifadesi var.
- **Düğmeler:** Stilsiz düğmeler ("Kalem tipini değiştir", "Ebat/kalınlığı değiştir", "Yeni tablo içe aktar", "Bu ürünün değerini düzenle") stilli düğmelerle ("Sınıfı değiştir") karışık. Geri dönüşü zor bir eylem olan "Ürünü pasife al" sağ üstte **yeşil birincil düğme**.

**Önerilen liste** (Sinan'ın isteği: sade liste, ayrıntı ürün sayfasında):

| Sütun | Kaynak | Not |
|---|---|---|
| Kod | mevcut | Tek satır, `nowrap`; tıklanınca detay |
| Ad | mevcut | Ölçü/kalite ikinci satırda soluk olabilir (referans U-01 gibi) |
| Grup / Aile | mevcut (`groupId/classId/familyId` adları) | "atanmadı" yerine "—" |
| Birim | ana stok birimi | "kg", "adet" |
| Durum | mevcut | Tek `StatusChip` (Taslak / Aktif / Pasif) |
| Stok (kg) | **yeni**: şirket bazlı stok okuması | Ürün kartı iki şirkette ortak; stok şirkete özel. Liste ürün servisinden geliyor, bu yüzden Stok sütunu stok modülünden okuma portu ister (backend, M). Kural değişmez. |

- **Gizlenebilir sütunlar** ("Sütunlar" menüsü, varsayılan kapalı): Son değişiklik, Roller, Tamlık.
- **Filtreler:** Görünür olarak yalnız arama + Durum + Grup çipleri kalır (U-01'deki "Rulo Sac · Sac & Levha · Profil…"). Roller, tamlık, sıralama ve sayfa boyutu "Tüm filtreler" çekmecesine taşınır.
- **Kapsam notu:** "Ürün kartı iki Göymen şirketi için ortaktır…" cümlesi başlık yanındaki (i) simgesine taşınır.
- **Satır tıklama:** Detayı açar. İsteğe bağlı olarak kilitli U-01 referansındaki gibi sağdan hızlı detay paneli açabilir.

**Önerilen ürün detayı (sekmeli):**
- **Başlık:** Kod, ad, durum etiketi. Sağda [Düzenle] ve ⋯ menüsü; ⋯ içinde "Pasife al" onay penceresiyle sorulur.
- **Özet şeridi:** Birim, paket standardı, kg/m, stok (şirket), aktif liste fiyatı (yetki varsa).
- **Sekmeler:**
  1. **Genel:** kimlik, grup/sınıf/aile, birimler, takip politikası.
  2. **Ebat / Kalınlık:** BS-9 kararı zaten "ayrı sekme" diyor.
  3. **Paket ve metre ağırlığı:** paket standardı, müşteriye özel değerler, içe aktarma geçmişi.
  4. **Roller ve tamlık:** listeden buraya taşınır; eksik alanlar listesi burada.
  5. **Vergi ve muhasebe:** kalem tipi, muhasebe ürün sınıfı.
  6. **Fiyatlar:** şirket fiyat listesi okuması, yetkiye bağlı.
  7. **Stok:** etiketler ve hareketler bağlantısı.
  8. **Belgeler:** KLN-D4.
  9. **Geçmiş:** değişiklik bilgisi.
- **Metin dili:** Her sekmede kural metni (?) balonuna taşınır. "(kaynak yok)" yerine "Tanımlı değil — [İçe aktar]" yazılır.

### 3.3 Modül bazında diğer bulgular

**Ana sayfa** (ekran görüntüsü)
- **Durum:** Başlık "Ortak kabuk hazır"; "Sahte gösterge yok"; "İstisna ana sayfası kapalı"; mavi bağlantı listesi ve en altta ilgisiz "İki aşamalı doğrulama" bağlantısı. Kullanıcıya hiçbir iş göstermiyor.
- **Öneri:** "Günaydın, <ad>" + bugünün tarihi + 3 kart (Onaylarım · Görevlerim · Bildirimlerim) + Son kullanılanlar. Adet göstermek **karar gerekir** (bkz. 2.3). Hesap güvenliği bağlantısı kullanıcı menüsüne taşınır. Kilitli olmayan referans: `D-01`.

**Çalışma Merkezi** (ekran görüntüsü)
- **Work yönetimi:** Başlık İngilizce. Kural tablosunda ham izin adı "work.approvals.escalate", "0 · karar varsayılanı (YOL-D18)" ve 8 sütun var. Öneri: izin adı yerine Türkçe izin etiketi; "Varsayılan (değiştirilmemiş)"; sürüm ve kaydeden bilgisi satır detayına.
- **Onaylarım:** 2 satır açıklama kutusu "Diğer modüllerin onayları henüz bağlanmadı… Onay bu ekrandan verilmez". Öneri: tek kutu, sol tarafta tür filtresi, satır tıklanınca karar ekranı. Kutuya bütün türlerin bağlanması backend işi (L).

**Satış** (ekran görüntüsü)
- **Siparişler:** Başlık "Satış siparişi taslakları" (menü "Satış Siparişleri"). "Yeni taslak" düğmesi başlığın ortasında. "Satış Onayları" bağlantısı sağda tek başına; Onaylarım'a taşınmalı.
- **Talepler:** "Talepler / Teklifler" sekmeleri iyi. Pasif "Seçili taleplerden teklif hazırla" düğmesi boş listede de görünüyor; seçim yapılınca görünmeli.
- **Satış raporları:** 3 satır formül açıklaması ve "bu ekran toplama yapmaz" notu var. Formül açıklaması (?) balonuna; "sunucu" cümlesi kaldırılır.
- **Metin dosyası:** `salesText.ts` karar kimliklerinin yarısını (23) taşıyor. Satır kapatma, plan ve fazla teslim mesajlarındaki "(SAT-D216)" gibi ekler kaldırılır.

**Satın Alma** (ekran görüntüsü)
- **Görsel dil:** `purchasing/purchasing.module.css` diğer ekranlardan tamamen ayrı: başlıkta **Georgia (tırnaklı) yazı**, `#236442` yeşil düğme, `#fffdf5` krem giriş zemini. Başlığın üstünde ekran kodu "P-01". En hızlı ve görünür kazanım bunun ortak tokenlara çekilmesi (S).
- **Satın alma siparişleri:** Düğme yalnız "Yeni". "Bu görünüm fiyat veya stok göstermez; yalnız … sunucuda kayıtlı durumunu gösterir" cümlesi kaldırılır.

**Üretim** (ekran görüntüsü)
- **Görsel:** Birincil düğme yeşil (`manufacturing/*List*.module.css`, `PlanPage.module.css`); ortak mavi olmalı.
- **Erişim:** "Üretim planları" ve "Aylık hurda fiyatları" yalnız sayfa üstü düğme; menüye alınmalı (2.2).

**Stok & Lojistik** (ekran görüntüsü)
- **Stok durumu:** En iyi liste ekranı (DataTable, sütun seçici, "Tüm filtreler", sağa hizalı kg). Diğer listelere örnek olmalı.
  - Hata: başlık altındaki 3 bağlantı aralıksız yapışık ("…açDepolar arası transferleri açEksi stok denemeleri").
  - "Eksi stok denemeleri" adı belirsiz.
  - Her hücredeki huni simgesi gürültü yapıyor.
  - Etiket kodu 3 satıra bölünüyor (`SNT-ETK-` / `000001` / tedarikçi no). Etiket ve lot ayrı satır olmalı.
- **Yükleme talimatları:** "Durum" etiketi ile stilsiz küçük seçim kutusu başlığın ortasında.
- **Menü:** 12 bağlantının 4'ü onay/talep; sekmeli birleştirme önerisi 2.2'de.

**Ürün & Hizmet:** bkz. 3.2. Ayrıca `/urun/yeni` (ekran görüntüsü):
- 3 paragraf giriş metni var ("Ürün kodunu sunucu… üretir").
- "Kod grubu" **stilsiz yerli seçim kutusu**; aynı formdaki diğer seçimlerden farklı yükseklik ve kenarlıkta.
- Roller için 4×3 radyo grubu formu uzatıyor; "Evet / Hayır / Belirtilmedi" üçlü seçimi kompakt satır tablosu olabilir.

**Cari** (ekran görüntüsü)
- **Cari kartlar listesi:** İyi durumda. "Müşteri grupları" bağlantısı başlığın ortasında yüzüyor; sekme ya da ⋯ menüsüne taşınmalı.
- **Yeni Cari:**
  - Giriş kutuları kartın sağ kenarından taşıyor (CSS `box-sizing` hatası).
  - Alan altı ipuçları "1–250", "≤200" şifre gibi; "En fazla 250 karakter" yazılmalı ya da sayaç kullanılmalı.
- **Cari Hesap Takibi:** Tek bir **stilsiz yerli seçim kutusu**, 250 cari, arama yok (`finance/PartyLedgerWorkspacePage.tsx:107`). Aramalı cari seçici gerekir. Açıklamadaki "Finans açık kalem alt defterinden okunur; yeni kayıt açılmaz" teknik; kaldırılır.
- **Cari detay:**
  - Yaklaşık 5.000 px tek sayfa; düzenleme formları hep açık.
  - "Cari 360" sekmeleri (Satış/Alış/Finans) en altta kaybolmuş.
  - IBAN ekleme satırı stilsiz.
  - Kredi limiti bloğu biçimsiz tanım listesi.
  - **Öneri (sekmeler):** Özet · Kimlik ve vergi · Şirket hesabı (Mikro kodları, müşteri grubu) · e-Belge · IBAN · Risk (limit, teminat) · Satış · Alış · Finans (ekstre) · Belgeler · Geçmiş.

**Finans & Hazine** (ekran görüntüsü)
- **Kredi limitleri:** Cari kodu yerine 8 haneli kimlik parçası (G4). Bu en acil düzeltme, çünkü ekran bugün kullanılamaz durumda. İşlem sütunu da "Aç" metni olarak sıkışık.
- **Açılış bakiyeleri:**
  - 14 sütun var. Öneri 8 sütun: Cari/hesap (ad) · Yön · Tutar · Tarih · Durum · Öneren/Onaylayan · İşlem; zamanlar ve red gerekçesi satır detayında.
  - 6 satırlık kural paragrafı (?) balonuna taşınır.
- **Tahsilat taslakları:** Listede "Yeni" yok; taslak yalnız cari hesap ekranından başlatılıyor. Listeye cari seçicili "Yeni tahsilat" eklemek K5 ile uyumlu görünüyor, ancak giriş noktası bir Finans tasarım kararına (FIN-T06) dayanıyor → **karar gerekir / teyit**.
- **Banka hesapları:** Ana eylem düz bağlantı ("Yeni banka hesabı öner"); birincil düğme olmalı.
- **Menü:** 21 bağlantı → 8 (bkz. 2.2).

**Muhasebe** (ekran görüntüsü)
- **Fişler:** Açıklama "Bir fiş ikinci bir para hareketi değildir" kullanıcıya gereksiz.
- **Menü:** 17 bağlantının 10'u hazırla/onay/ters kayıt üçlüsü; "Maliyet düzeltmeleri" altında sekmeli birleştirme önerilir.
- **Mizan:** Yayım bekliyor; menüde Raporlar altında yer ayrılmalı.

**Ayarlar** (ekran görüntüsü)
- **Menü:** 36 bağlantı tek sütunda; "Ana Veriler" ara başlığı altına finans, satış ve YZ politikaları da girmiş. KLN-D2'deki "Ana Veriler: organizasyon, birim, kur, parametre, kalite" sınırı aşılmış.
- **Öneri:** Kategori kartlı Ayarlar ana sayfası + ayar araması (2.2).
- **Kurlar:**
  - "Tarih aralığı" başlığı form kutularıyla aynı satırda ve dev boyutta.
  - Tablo başlığı ("26.11.2026 – 09.12.2026 kurları") iki kez yazılı.
  - "Kur yalnız sunucunun tek kur hesaplayıcısından gelir" teknik.
  - Kaynak kapalı uyarıları yeşil kenarlı; kapalı durum uyarı rengi olmalı.
- **Kullanıcılar ve yetkiler:**
  - Rol kodları ("ORGANIZATION_OPERATOR") Türkçe adın altında; yönetici ekranı olduğu için kabul edilebilir.
  - Roller "SENTETIK yerel deneme - …" adlı; bu veri konusu.
  - "Bekleyen Critical rol talepleri" başlığında İngilizce "Critical" var.

**Arama** (ekran görüntüsü): Düzgün ve anlaşılır. Durum etiketi mor (diğer ekranlarda yeşil). Kapsam dar (M10).

### 3.4 Backend şeridi için: Kredi limitleri ve Açılış bakiyeleri listelerinde cari kodu / unvanı

**Sorun:** İki listede cari adı yerine iç kimliğin ilk 8 karakteri görünüyor. Nedeni ön yüz değil: liste
uçları yalnız kimlik (GUID) döndürüyor. Ön yüz bu yüzden `id.slice(0, 8)` ile kısaltıp basıyor:
- `src/frontend/goymen-erp-web/src/finance/CreditLimitText.ts:153` → `shortCreditLimitReference`
- `src/frontend/goymen-erp-web/src/finance/OpeningBalanceText.ts:195` → `shortOpeningReference`

**1. Kredi limitleri listesi**

| | |
|---|---|
| Uç | `GET /api/v1/finance/credit-limits` (`GetFinancePartyCreditLimitsV1`, `src/backend/GoymenERP.Api/Endpoints/FinanceEndpoints.cs:2752`) |
| Servis | `IFinancePartyCreditLimitMaster.ListAsync` → `src/backend/Modules/Finance/GoymenERP.Modules.Finance.Infrastructure/FinancePartyCreditLimitService.cs:460` |
| Yanıt türü | `PartyCreditLimitListPage(CompanyId, Items)` → `PartyCreditLimitListItem(Account)` → `PartyCreditLimitAccountView` (`src/backend/Modules/Finance/GoymenERP.Modules.Finance.Contracts/PartyCreditLimitV1.cs:74–89`) |
| Bugünkü alanlar | `PartyCreditLimitAccountView`: `CompanyId, PartyId, CompanyAccountId, Effective, Pending, Revision, IsOwnPending`. `PartyCreditLimitRecordView` (aynı dosya, satır 54): `Id, CompanyId, PartyId, CompanyAccountId, Kind, CurrencyId, Amount, Status, IsDirect, Revision, RejectionReason, ProposedAtUtc, DecidedAtUtc, SupersededAtUtc, Version` |
| Eksik | Cari **kodu**, **hukuki unvanı** (ve isteğe bağlı ticari unvanı). Para birimi kodu da yok; ön yüz bunu ayrı `GET …/credit-limits/currency-candidates` okumasından eşliyor, o okuma yoksa kimlik parçası basıyor. |
| Ön yüz sözleşmesi | `src/frontend/goymen-erp-web/src/finance/CreditLimitContract.ts:30–61` (katı `hasExactKeys` çözücü) |

Aynı eksik hesap detayında da var: `GET …/credit-limits/accounts/{companyAccountId}` ve `…/history` aynı görünümü
kullanıyor.

**2. Açılış bakiyeleri listesi**

| | |
|---|---|
| Uç | `GET /api/v1/finance/opening-balances` (`ListFinanceOpeningBalancesV1`, `FinanceEndpoints.cs:3397`) |
| Servis | `IFinanceOpeningBalanceService.ListAsync` → `src/backend/Modules/Finance/GoymenERP.Modules.Finance.Infrastructure/FinanceOpeningBalanceService.cs:510` |
| Yanıt türü | `OpeningBalanceListPage(CompanyId, Items)` → `OpeningBalanceView` (`src/backend/Modules/Finance/GoymenERP.Modules.Finance.Contracts/OpeningBalanceV1.cs:96–115`) |
| Bugünkü alanlar | `Id, CompanyId, TargetKind (CashAccount / BankAccount / PartyAccount), TargetId, PartyId?, CurrencyId, Direction?, Amount, AsOfDate, Status, OpeningPeriodVersion, IsOwnProposal, ProposedAtUtc, DecidedAtUtc, RejectionReason, Version, Reversal` |
| Eksik | `PartyAccount` hedefinde cari **kodu** ve **hukuki unvanı**. `CashAccount` / `BankAccount` hedefinde kasa veya banka hesabının **adı/kodu**. "Kayıt" sütunundaki kayıt kimliği (`Id`) bir iş numarası değil; satır başlığı olarak hedef adı yeter. |
| Ön yüz sözleşmesi | `src/frontend/goymen-erp-web/src/finance/OpeningBalanceContract.ts:48–71` |

**3. Önerilen en küçük backend değişikliği** (Codex şeridi; kural değişikliği yok)

*Port*
- Finance Contracts'a toplu çalışan, salt okuma bir etiket portu eklenir, örneğin
  `IFinancePartyAccountLabelPortV1.ResolveAsync(FinanceContext, IReadOnlyCollection<(Guid PartyId, Guid CompanyAccountId)>, CancellationToken)`.
- Dönüşü mevcut `DraftPartyLabel(PartyId, CompanyAccountId, Code, LegalName, TradeName, PartyVersion, CompanyAccountVersion)`
  türü olabilir (`src/backend/Modules/Finance/GoymenERP.Modules.Finance.Contracts/DraftReadContext.cs:20`).
- Gerçekleme, mevcut iki host adaptörü gibi Api host'unda ve Counterparty sahibinin okuma servisi üzerinden yapılır:
  - `src/backend/GoymenERP.Api/Shell/CounterpartyFinancePartyAccountPortV2.cs`: bugün **tek** hesap için aynı etiketi üretiyor (satır 99).
  - `src/backend/GoymenERP.Api/Endpoints/FinanceOpeningPartyCodePortV1.cs`: kod → hesap yönünde toplu çözüm.
- Sorgu tek seferde yapılır (satır başına çağrı yapılmaz). Modül sınırı korunur: Finance, Cari tablosunu okumaz.

*Sözleşme*
- Liste ögelerine **eklemeli** bir alan konur:
  - `PartyCreditLimitListItem(Account, Party)`, burada `Party` = `{ Code, LegalName, TradeName? }`. Alan `AccountView`'a değil
    ögeye eklenirse komut yanıtları ve detay sözleşmesi değişmez. Detay uçları için ayrıca aynı alan eklenebilir.
  - `OpeningBalanceView` → `TargetLabel` = `{ Code, Name }`, null olabilir. `PartyAccount` için cari kodu ve unvanı; kasa/banka
    için hesap kodu ve adı (mevcut `IFinanceBankAccountReader` ve kasa okuması).
- Sahip okunamazsa alan `null` döner ve liste yine gelir; ön yüz o durumda kısa referansa düşer (bugünkü davranış).

*Sözleşme, OpenAPI ve test yükü*
- V1 yanıtına alan eklemek, katı ön yüz çözücülerini (`hasExactKeys`) bozar.
- Bu yüzden ön yüz çözücü ve fixture'ları aynı trende güncellenir, `contracts/openapi/goymen-erp-v1.json` yeniden üretilir.
- Bu bir cross-module contract değişikliğidir, yani **K3: iki bağımsız review** gerekir.
- Gerçek SQL kabul testi şunu kanıtlamalı: şirket filtresi uygulanıyor ve başka şirketin hesabı etiket döndürmüyor.

*Yetki notu*
- Etiket, ilgili liste yetkisiyle (`finance.credit-limits.*` okuma / açılış bakiyesi okuma) ve şirket kapsamında
  döner.
- Cari unvanı veri sınıfı "İç"tir (AI-D42). Ayrı bir cari okuma izni istenip istenmeyeceği yetki konusudur.
  Mevcut `IFinancePartyAccountPortV2` hangi kapıyı uyguluyorsa aynısı önerilir. Yeni izin açılacaksa insan kapısı gerekir.

*Geçici ön yüz yolu (önerilmez)*
- `GET /api/v1/counterparties` sayfalı listesinden istemcide eşleme yapılabilir.
- Ancak kredi limiti okuyan rolün cari listesi yetkisi olmayabilir. Ayrıca bütün sayfaları çekmek LF-01'e
  ("istemci kısmi sayfayı kendi başına birleştirmez") aykırı düşer.

---

## 4. Görsel tasarım sistemi incelemesi

### 4.1 Var olanlar

| Parça | Dosya | Durum |
|---|---|---|
| Tokenlar (GOY-DS-001) | `src/ui/tokens.css` | 30 civarı `--goy-ds-*` değişkeni: renk, yazı (IBM Plex, 11,5–14 px), 4 px aralık ızgarası, radius, kontrol yüksekliği 28/32 px. Bilinçli olarak **hiçbir öğeye stil vermiyor**: "A token changes nothing until a component reads it." |
| Yazı tipi | `src/ui/fonts.css` | IBM Plex yerel @font-face. İyi. |
| Bileşenler | `src/ui/` | `Button` (4 tür, 2 boy) · `Field` (etiket, yardım, hata bağlar; **kontrolün kendisine stil vermez**) · `DataTable` · `StatusIndicator` · `ConflictDiff` · `ExplainTrace` |
| Standart | `src/ui/listFormStandard.ts`, `listFormAudit.ts`, `listFormAuditBaseline.ts` | Liste/form kontrol listesi ve yalnız küçülebilen statik denetim. İyi bir mekanizma; yeni kurallar için kullanılmalı. |
| Belge | `docs/ui/UI_DESIGN_SYSTEM.md` | Kabuk, sayfa türleri, liste/form standardı. **Token değerleri koddakinden farklı:** belgede `primary #0B6FE8`, `nav-bg #071F3D`; kodda `--goy-ds-color-accent #2a57e3`, kabuk `--shell-navy #0f1f3d`. |
| Referans görseller | `docs/ui/assets/original/**` | `docs/ui/SCREEN_CATALOG.csv`'de `visual_status = LOCKED_VISUAL` olan **30** kayıt. Kilitli örnekler: `product-service-pdf/U-01__Urunler-Liste-Detay.jpg`, `master-v3-docx/S-02__Satış-Sipariş-Detayı-ve-Sipariş-Satırları.png`. `dashboard-reference/D-01…png` **kilitli değildir** (`DESIGNED_NOT_LOCKED`, `SCREEN_CATALOG.md:38`; `SOURCE_RECONCILIATION.md`), yalnız aday yön olarak okunur. Uygulama kilitli referanslardan belirgin biçimde uzak. |

### 4.2 Tutarlılık ölçümleri (kaynak kod, `b0b173a90`)

| Ölçü | Değer | Yorum |
|---|---:|---|
| Yerli `<select>` | 321 (açılış etiketinde `className` olan: **36**, 16 dosya) | Ortak Select bileşeni yok. 79 CSS dosyasından 26'sı `select` seçicisiyle (ör. `.form select`) kendi stilini veriyor; bir kısmı sınıfsız `<select>`'leri de bu yolla biçimliyor. Ekranların çoğunda kontrol yine tarayıcı görünümünde (ekran görüntüleri). Satın Alma 47, Finans 50, Satış 49, Ayarlar 32. |
| Yerli `<button>` | 619 (sınıflı 185) | Ortak `<Button>` 917 yerde kullanılıyor (iyi). Kalan yaklaşık 430 sınıfsız düğme tarayıcı görünümünde (örn. `CariQuickCreate`, ürün detay düğmeleri). Cari 109, Finans 148, Muhasebe 75, Ürün 67 yerli düğme kullanıyor. |
| Yerli `<input>` / `<textarea>` | 718 / 192 | Ortak giriş bileşeni yok. |
| `<table>` / `<DataTable>` | 275 / 21 | Listelerin büyük çoğunluğu ortak tabloyu kullanmıyor (Ayarlar 43/0, Satış 39/13, Stok 32/2, Üretim 30/0). |
| CSS'te farklı hex renk | **200** | Token sayısı yaklaşık 30. En az 4 farklı "birincil mavi" (`#2a57e3`, `#1d4ed8`, `#1f5fd0`, `#0b6fe8`) + yeşil `#236442`. |
| `--goy-ds-*` kullanımı | 1.119 | Muhasebe, Organizasyon, Ürün, Lojistik ve Belgeler CSS'inde **0**. Bu modüller tamamen kendi renkleriyle çiziliyor (Ürün'de 204, Organizasyon'da 193 hex). |
| Eski değişkenler | `--shell-*` (kabuk), `--color-*`, `--space-*`, `--radius-*` | İkinci ve üçüncü token sistemi; GOY-DS ile birleşmeli. |
| Farklı `font-size` | 30 | Tipografi ölçeği 4 boy tanımlıyor; başlıklar (h1/h2) ekrandan ekrana 20–38 px arası değişiyor. |
| Farklı `border-radius` | 15 | Token 3 değer tanımlıyor. |
| Badge/chip/status sınıfı | 22 (20 dosya) | Tek `StatusIndicator` 43 yerde. |
| Tooltip / Popover / Tabs / PageHeader / EmptyState / Combobox / Drawer | **yok** | Açıklama metinlerinin ekrana dökülmesinin teknik nedeni de bu: metni koyacak bir yardım balonu bileşeni yok. |
| Erişilebilirlik denetimi (baseline) | table-name 42 · th-scope 79 · nested-main 34 · local-storage 8 | Mekanizma var, borç küçülmeli. |

### 4.3 Yerleşim ve yoğunluk

- **Sol menü:** 240 px, koyu lacivert. Kabuk düzgün, ancak menüde simge yalnız grup başlığında var ve daraltma yok.
- **İçerik genişliği:** Formlar yaklaşık 560–960 px'te sabit kalıyor (Yeni Cari, Yeni ürün, Satış siparişi). Geniş ekranda sağ taraf boş. Listeler tam genişlik ama boş durum kartı 560 px.
- **Satır yüksekliği:** Ürün listesinde rol metninin kaydırması yüzünden satırlar 55 px; Stok listesinde etiket kodu 3 satır olduğu için 80 px. ERP listeleri için hedef 36–44 px; "Kompakt / Rahat" seçeneği P3 olabilir.
- **Kart içi boşluklar:** Modüllere göre değişiyor (12–24 px). Bölüm başlıkları bazen kalın 14 px, bazen 22 px.

### 4.4 Erişilebilirlik notları

- **Etiketsiz kontroller:** Etiketi kontrolün hemen yanına yapışık ve küçük olanlar var ("Alıcı vergi durumu [Normal▾]", "Durum [Tümü▾]", "Cari hesabı [Seçiniz▾]").
- **Kontrast:** Pasif seçim kutularının gri metni düşük kontrastlı ("— seçilmedi —").
- **Renk tek başına:** Durum bazen yalnız renkle veriliyor (Cari listesindeki yeşil nokta + "Aktif" iyi; Kurlar sayfasındaki yeşil kenarlı "kapalı" uyarısı yanıltıcı).
- **Tablo adları:** Önerilen `PageHeader` ve `DataTable` geçişi, 42 adsız tablo ve 79 `scope`'suz başlık hücresi borcunu da kendiliğinden azaltır.

---

## 5. Önceliklendirilmiş iyileştirme listesi

Efor: **S** ≤ 1 gün · **M** 2–5 gün · **L** > 1 hafta (tek ön yüz geliştiricisi; backend gerektirenler ayrıca işaretli). Hiçbir madde yetki, rol, para, stok veya formül kuralı değiştirmez; değiştirebilecek olanlar **karar gerekir** diye işaretli.

### 5.1 Hızlı kazanımlar

| No | P | Efor | İş | Not |
|---|---|---|---|---|
| UX-01 | P1 | S | Kullanıcı metinlerindeki 45 karar kimliğini kaldırmak + `listFormAudit`'e "metinde karar kimliği yok" kuralı | Örnek A'daki SAT-D140 dahil |
| UX-02 | P1 | S | Geliştirici dilini temizlemek: "sunucu…", "kaynak yok", "sonraki dilim", "Ortak kabuk hazır", "Sahte gösterge yok", ekran kodları (P-01, P-05, ST-04), "Work yönetimi" | |
| UX-03 | P1 | S–M | Yerli `input/select/textarea/button` için tokenlı **temel stil** (tek CSS) | Stilsiz seçim kutusu ve düğmelerin hepsi (Cari Hesap Takibi, Kod grubu, hızlı cari oluştur, ürün detay düğmeleri) tek hamlede düzelir. tokens.css'in "öğeye stil vermez" ilkesi bilinçli bir teknik karardı; DS sahibiyle görüşülmeli (iş kararı değil). |
| UX-04 | P1 | M (+backend) | Kredi limitleri ve Açılış bakiyelerinde kimlik parçası yerine **cari kod + unvan** | Okuma modeli adı döndürmüyor; backend ayrıntısı §3.4 (Codex şeridi, K3) |
| UX-05 | P1 | S | Satın Alma'nın Georgia/yeşil/krem stilini ve Üretim'in yeşil düğmelerini ortak tokenlara çekmek | |
| UX-06 | P1 | S | Görsel hatalar: Stok başlığındaki yapışık bağlantılar, Yeni Cari'de taşan kutular, Kurlar başlık düzeni ve çift tablo başlığı | |
| UX-07 | P2 | S | Menü adlarında büyük-küçük harf birliği ve menü adı = sayfa başlığı ("Satış siparişleri", "Kredi limitleri", "Stok durumu", "İş kuralları ve vekâletler") | Yaprak adları karar değil |
| UX-08 | P2 | S | Boş durumlara eylem düğmesi ve ortalanmış düzen | |
| UX-09 | P2 | S | Tek tarih/saat biçimi (`08.12.2026 21:04`) | |
| UX-10 | P2 | S | "Ürünü pasife al" gibi geri dönüşü zor eylemleri ⋯ menüsüne + onay penceresine almak | |

### 5.2 Menü yeniden yapılanması

| No | P | Efor | İş | Not |
|---|---|---|---|---|
| MN-01 | P1 | S | Çalışma Merkezi'ne Onaylarım, Görevlerim, Bildirimlerim; Üretim'e Planlar ve Hurda fiyatları; Stok'a Stok hareketleri bağlantıları | Rotalar ve yetkiler hazır; `manufacturingNavEntry` ve `navEntryPointInvariant` testleri güncellenir |
| MN-02 | P1 | M | Ayarlar'ı 10 kategoriye bölmek + Ayarlar ana sayfası (kartlar + ayar araması) | Sinan'a ekran görüntüsüyle onaylatılması önerilir (KLN-D2 kapsamı) |
| MN-03 | P1 | M | Hazırla/onay/ters kayıt eşlerini tek bağlantıda sekmeli yapmak (`NAV_PURPOSE_CAPABILITIES` örneği) | Muhasebe 17→6, Finans 21→8, Stok 12→6 |
| MN-04 | P2 | L (+backend) | Bütün onay girişlerini Onaylarım'da toplamak (tür filtresi) | İş kutusu bütün türleri listelemeli (backend). Karar ekranları ve yetkiler aynen kalır. |
| MN-05 | P2 | S | KLN-D1 metnine göre yer değiştirme: Kredi limitleri + Teminatlar → Cari "Risk"; Siparişsiz kabul → Stok & Lojistik "Mal kabul"; Açılış bakiyeleri → Ayarlar › İlk kurulum | KLN-D1/D2 uygulaması. Sahiplik ve rotalar değişmez. Sinan teyidi önerilir. |
| MN-06 | P2 | S | Eylem adlı bağlantıları (fason ayırma bırak, cariyi şirkete bağla, taksit kaynağı yükle) ekran içi düğmeye çevirmek | K5 ruhuyla uyumlu |
| MN-07 | P2 | — | Müşteri iadeleri menü girişi ile SAT-D8 çelişkisi | **karar gerekir** |
| MN-08 | P2 | M | Araç çubuğunda "+ Yeni" menüsü; Ctrl+K'ya kayıt numarasıyla açma ve ayar araması | Paletteki yetki kuralı aynen |
| MN-09 | P2 | S | Menüyü daraltma ve birden çok grubu açık tutma | |
| MN-10 | P3 | M | Favoriler ve rol bazlı varsayılan ana sayfa bileşenleri | Favorilerin kalıcı saklanması (YOL-D24 ile ilişkili) ve ana sayfada adet/KPI gösterimi (D-05, DEC-GOV-007) **karar gerekir** |
| MN-11 | P3 | M–L (+backend) | Genel aramaya irsaliye, fatura, alış siparişi, üretim emri, plaka | |

### 5.3 Modül bazında yeniden tasarım

| No | P | Efor | İş |
|---|---|---|---|
| PM-01 | P1 | M | **Satış siparişi taslağı** formu (3.1): aramalı müşteri seçici, sipariş türü üstte, vade çekmecesi, koşullu vergi alanları, satır tablosu, sağ özet paneli. Sipariş tarihinin bugünle dolu gelmesi **teyit gerekir**. |
| PM-02 | P1 | S | **Ürünler listesi** sütunları (Kod · Ad · Grup/Aile · Birim · Durum) + filtre çekmecesi + sütun seçici |
| PM-03 | P1 | M | **Ürün detayı sekmeleri** (Genel · Ebat/Kalınlık [BS-9] · Paket ve metre ağırlığı · Roller ve tamlık · Vergi ve muhasebe · Fiyatlar · Stok · Belgeler [KLN-D4] · Geçmiş) |
| PM-04 | P2 | M (+backend) | Ürün listesine şirket bazlı **Stok** sütunu (stok okuma portu) |
| PM-05 | P1 | S–M | **Cari Hesap Takibi:** aramalı cari seçici |
| PM-06 | P2 | L | **Cari detay (Cari 360)** sekmeleri; düzenleme formları "Düzenle" arkasına; "Halef cari kimliği" → cari seçici |
| PM-07 | P2 | M | Finans listelerini sadeleştirmek (Açılış bakiyeleri 14→8 sütun, Kredi limitleri işlem sütunu, Banka hesapları ana eylem düğmesi) |
| PM-08 | P2 | — | Tahsilat taslaklarına listeden "Yeni tahsilat" (cari seçerek): **karar gerekir / teyit** (FIN-T06 giriş noktası) |
| PM-09 | P2 | S | Work yönetimi tablosu: izin adı yerine Türkçe etiket; sürüm ve kaydeden bilgisi detaya |
| PM-10 | P2 | M | Ana sayfa: kabuk metni yerine iş kartları (adet olmadan); adet ve göstergeler **karar gerekir** |
| PM-11 | P3 | M–L | Kimlik isteyen bütün girişleri (raporlama "Ürün/Lokasyon/Etiket kimliği", YZ iş komutu "Atanan kişi kimliği" vb.) seçiciye çevirmek |
| PM-12 | P3 | M | Stok durumu: etiket ve lot sütunu düzeni, hücre içi filtre simgelerini sadeleştirmek |

### 5.4 Tasarım sistemi işleri

| No | P | Efor | İş |
|---|---|---|---|
| DS-01 | P1 | M | **Token uzlaştırma:** `tokens.css` ↔ `UI_DESIGN_SYSTEM.md` tek kaynak; `--shell-*`, `--color-*`, `--space-*` emekliye; modül CSS'inde ham hex yasağı (yalnız küçülen baseline, `listFormAudit` gibi) |
| DS-02 | P1 | M–L | **Form kontrolleri:** `TextInput`, `Select`, `Combobox` (aramalı, async), `Textarea`, `Checkbox/Radio`, `DateInput`, `NumberInput` (birimli) |
| DS-03 | P1 | M | **Sayfa iskeleti:** `PageHeader` (başlık, tek satır açıklama, (?), ana eylem, ⋯), `FilterBar` + "Tüm filtreler" çekmecesi, `EmptyState` (eylemli) |
| DS-04 | P1 | S | **Yardım balonu** `HelpTip` / `Popover` ve "Nasıl çalışır?" çekmecesi. UX-01/02 ve G3 için şart. |
| DS-05 | P2 | M | `Tabs`, `Section/Card`, `DescriptionList` (anahtar-değer), `Drawer`; detay sayfaları için |
| DS-06 | P2 | S | Tek `StatusChip` (22 yerel sınıf → 1; `StatusIndicator` genişletilir) |
| DS-07 | P2 | L | Listeleri `DataTable`'a taşımak (275 `<table>` / 21 `DataTable`; önce yaklaşık 25 ana liste) |
| DS-08 | P2 | S–M | Tipografi ölçeği: 30 yazı boyu → 6 (sayfa başlığı, bölüm başlığı, gövde, küçük, tablo, kod) |
| DS-09 | P2 | M | Erişilebilirlik borcu: table-name 42, th-scope 79, nested-main 34 |
| DS-10 | P3 | M | Yalnız **kilitli** referans görsellerle (`LOCKED_VISUAL`; ör. U-01, S-02) ekran görüntüsü karşılaştırma testi (Playwright e2e altyapısı mevcut). D-01 gibi kilitli olmayan görseller regresyon tabanı yapılmaz; kilitlenmeleri ayrı bir UI kararıdır. |
| DS-11 | P3 | S | Yoğunluk seçeneği (Kompakt / Rahat) |

**Önerilen sıra:**
1. **1. hafta:** UX-01…06 + DS-04 + MN-01. Görünür fark en hızlı burada.
2. **2.–3. hafta:** DS-01/02/03 + PM-01/02/03/05 + MN-02/03.
3. **Sonra:** Cari 360, onayların toplanması, genel arama genişletmesi.

### 5.5 Karar gerektiren maddeler (özet)

> 8 Aralık 2026'da K-1…K-6'nın hepsi yanıtlandı; bkz. başta "8 Aralık kararlarıyla eşleşme". Tablo raporun ilk hâlini korur.

| No | Soru | İlgili |
|---|---|---|
| K-1 | Müşteri iadeleri ayrı menü girişi kalsın mı (SAT-D8 "ayrı menü yok")? | MN-07 |
| K-2 | Ana sayfada gerçek adet ve göstergeler (ör. "5 onay bekleyen") gösterilsin mi; kime hangisi? | MN-10, PM-10 (D-05, DEC-GOV-007) |
| K-3 | Favoriler kalıcı saklansın mı (YOL-D24 son ekranlar için "sekme kapanınca unut" dedi)? | MN-10 |
| K-4 | Tahsilat taslağı listeden de (cari seçerek) başlatılabilsin mi? | PM-08 |
| K-5 | Yeni satış siparişinde sipariş tarihi bugünle dolu gelsin mi? | PM-01 |
| K-6 | KLN-D1 metnine göre yer değiştirmeler (Risk → Cari, Siparişsiz kabul → Mal kabul, Açılış bakiyeleri → İlk kurulum) Sinan'ca teyit | MN-05 |

---

## Ek A — Ekran görüntüleri

İncelemede 30 ekran görüntüsü kullanıldı: yerel SENTETİK deneme ortamında alınan ekran görüntüleri (depoya konmadı). Görüntüler Ana sayfa, Satış, Satın Alma, Üretim, Stok & Lojistik, Ürün, Cari, Finans, Muhasebe, Ayarlar, Çalışma Merkezi ve genel arama ekranlarını kapsar. Rapordaki "(ekran görüntüsü)" atıfları bunlara dayanır.

Kilitli tasarım referansları (repo): `docs/ui/assets/original/product-service-pdf/U-01__Urunler-Liste-Detay.jpg`, `docs/ui/assets/original/master-v3-docx/S-02__Satış-Sipariş-Detayı-ve-Sipariş-Satırları.png`. Kilitli olmayan aday referans (`DESIGNED_NOT_LOCKED`): `docs/ui/assets/original/dashboard-reference/D-01__Ana-Sayfa-ve-Global-Kabuk-Referansi.png`.

## Ek B — Sayım yöntemi (yeniden üretilebilir)

- **Kapsam:** `src/frontend/goymen-erp-web/src`, `*.test.*` hariç.
- **Menü:** `shell/navigation.ts` içindeki `NAV_GROUPS.entries` sayıldı.
- **Karar kimliği (kullanıcı metni):** `*.ts/*.tsx` string sabitlerinde (yorumlar çıkarılarak) `XXX-D\d+ | DEC-… | OPEN-… | AT-…` arandı; yalnız Türkçe cümle içeren sabitler sayıldı. Sonuç 45 metin / 14 dosya. Bağımsız review'lar farklı süzgeçlerle 47/13 ve 49/15 buldu; doğru okuma "yaklaşık 45–49 metin"dir. (Tek seferlik betik; depoya konmadı.)
- **Uzun metin:** `*Text.ts` dosyalarında birleştirilmiş string uzunluğu ≥160 ve ≥300 karakter.
- **Yerli kontroller:** `grep -o '<select\b' / '<button\b' / '<input\b' / '<table\b' / '<DataTable\b'`. Renk: CSS'te `#[0-9a-f]{3,6}` benzersiz değerleri.
- **Stil sınıflı `<select>` (errata):** her `<select` açılış etiketi, süslü parantez derinliği 0'daki ilk `>`'ye kadar okundu (çok satırlı JSX dahil) ve içinde `className=` arandı → 36 / 321 (16 dosya). İlk sürümdeki "4" tek satırlık `grep '<select[^>]*'` ile ölçülmüştü ve çok satırlı etiketleri kaçırıyordu. CSS: yorumlar çıkarılarak `\bselect\b` geçen dosya → 26 / 79 (ilk sürümdeki 31, `select` alt dizesini "selected" gibi kelimelerde de sayıyordu).
- **Kilitli görsel sayısı (errata):** `docs/ui/SCREEN_CATALOG.csv` içinde `visual_status == LOCKED_VISUAL` satırları → 30. İlk sürümdeki 62, md ve csv grep sayılarının toplamıydı.
- **Yazım:** metinde "SENTETİK"; tırnak içindeki örnek veri adları veritabanında yazıldığı gibi "SENTETIK" (noktasız).
- **Erişilebilirlik:** `ui/listFormAuditBaseline.ts` toplamları.
