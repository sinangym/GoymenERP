# 02 — CodeXR (CodeXr UI) analizi, paketler ve lisans

> **Güncelleme (9 Aralık 2026, Sinan, U-6):** CodeXR şimdilik satın alınmayacak; ücretli kaynak kopyalanmayacak; V25 ve diğer referanslardan öğrenilen genel prensiplerle özgün Göymen bileşenleri yapılacak. Depo public: satın alınan kod hiçbir koşulda depoya girmez. Önizlemede ölçülen kesin stil değerleri bu public depoda yayımlanmaz.

> **Araştırma belgesi — karar değildir.** Satın alma yapılmadı, hesap açılmadı, ücretli kod indirilmedi; canlı önizlemeler yalnız **görüntülendi** ve tarayıcıda genel stil gözlemi yapıldı (lisans §4 yalnız önizlemeyi görüntülemeye açıkça izin verir; ölçüm ve ölçülen değerlerin tablo olarak yayımlanması açıkça izinli değildir — gri alan: `research/codexr.md` §6.2/§7 tabloları yalnız genel gözlem olarak okunmalı, Göymen değeri olarak kopyalanmamalıdır; önizlemeden kod kopyalamak lisans vermez). Tam İngilizce kanıt raporu ve alıntılar: `research/codexr.md`. 51 ekran görüntüsü yalnız oturum çalışma alanında tutuldu, **depoya konmadı** (üçüncü taraf telif).
>
> Etiketler: **[V]** sayfada/lisansta doğrudan okundu · **[O]** canlı önizlemede gözlendi (nitel; tarayıcının hesapladığı kesin değerler yayımlanmadı) · **[S]** arama özeti, birinci elden doğrulanmadı · **[I]** çıkarım.

## 1. Erişim

| Kaynak | Durum |
|---|---|
| codexrui.com (ana sayfa, `/components`, `/source-code`, `/membership`, `/license`, 8 ürün sayfası) | **Okundu** (kullanıcı ağ izni verdikten sonra). `/pricing` 404. |
| Canlı önizlemeler | Yalnız satıcının "Full preview" gömmesi içinde açılıyor; 13 V25 sayfası + 7 dashboard gezildi. |
| topmate.io (satış mağazası) | Ağ izinli ama Cloudflare bot denetimi (403) — **aşılmadı**. Fiyatlar [S], ~2 aya kadar eski. |
| Instagram code.xr | Erişilemedi (giriş duvarı). Bağlantılı tek mağaza Topmate. Dikkat: başka bir Topmate satıcısı da "Glassy Dashboard V30" adıyla ürün listeliyor. |

## 2. Katalog doğrulaması

| Bileşen | Bulundu | Önizlemede gözlenen | Paket |
|---|---|---|---|
| **Admin Dashboard V25 — Northwind** | ✓ [V] | Fotoğraflı oda arka planı üstünde tek **mekânsal cam pencere**, solda yüzen dikey ray, altta sayfa sekmeleri + "+" eylemi; 13 sayfa (Overview, Pipeline, Contacts, Tasks, Reports, Inbox, Automations, Calendar, Messages, Invoices, Team, Settings, Insights) | Source code 2.0 |
| Admin Dashboard V30 — Cove | ✓ | ‹değer yayımlanmadı› paneller, asimetrik yarıçaplarla kavisli tek pencere, Safari tarzı araç çubuğu, gerçek tablolar | 2.0 |
| Glassy Dashboard V31 — Refract | ✓ | **WebGL2**, iki tam ekran canvas, CSS `backdrop-filter` yok → kırılma shader ile | **Paket dışı** (tekil veya Membership) |
| Dashboard V60 — Claret | ✓ | Bordo buzlu cam, slot makinesi sayaçları, ⌘K paleti | **Paket dışı** |
| Dashboard V63 | ✓ | Açık, sıcak cam; odometre sayaçları, CSV dışa aktarma | 2.0 |
| Dashboard V64 — Spectra | ✓ | Cam **değil**, düz; çalışan koyu mod, renk paleti menüsü | 2.0 |
| Glassy Dashboard V58 | ✓ | Açık sıcak cam, ⌘K, geri al | 2.0 |
| AI Sidebar — Friday | ✓ | ⌘J ile sohbet; "Kaç fatura vadesi geçti?" → "3 invoices are overdue." — dış AI isteği yok, **cevaplar betikli** | 2.0 |
| Glassy V57, V42, V30, V24; Glassy CRM; AI Admin "Sage"; AI Dashboard v5/v2 | ✓ [V/S] | — | V57 ve AI v5 paket dışı |
| Glassy Sidebar (v5/v10/v20), Glassy Navigation Tabs (v5–v20), Glassy Navbar (+v2), Animated Apple Dock, Glassy Menu Navigation, Glassy Buttons | ✓ | — | çoğu 1.0/2.0; Sidebar v20 paket dışı |
| "Glassy Kit UI" | "Liquid Glass Kit" adıyla | — | — |
| "Glassy Login" | Glassy Login v2/v3 | — | — |
| Search / Loading | "Animated Search Bar", "Loading Screen" | — | — |

## 3. Admin Dashboard V25 — çalışma prensipleri

### 3.1 Gözlenen [O] (tarayıcının hesapladığı stil; kod kopyalanmadı)

| Konu | Gözlem |
|---|---|
| Mekânsal cam pencere | Büyük yarıçaplı tek cam kap; kenardan boşluklu, sahnede "yüzüyor". |
| Buzlu görünümün kaynağı | Asıl buzlanma **arka plan fotoğrafı katmanının kendisine ‹değer yayımlanmadı›** uygulanmasından geliyor (her çerçevede `backdrop-filter` değil). → Fluent Mica'nın "bir kez örnekle" yaklaşımıyla aynı ilke; `05` §3.1 madde 3'te bu yüzden önerildi. |
| Yüzen ray (sidebar) | ‹değer yayımlanmadı› + ‹değer yayımlanmadı› dolgu + çift ince iç vurgu + ‹değer yayımlanmadı› gölge. |
| İç kartlar | `backdrop-filter` **yok**; düşük opaklıklı dolgu, büyük yarıçap (kesin değerler yayımlanmadı). → Göymen R3/R7 (kartlar blur'suz) ile aynı yön. |
| Grafikler | Tamamı SVG; DOM'da grafik kütüphanesi sınıf adı yok. Tek canvas: canlı "reps online" paneli. |
| Sayaçlar | Yüklemede kısa bir sayaç yuvarlanması (kesin süre/değer yayımlanmadı). |
| Sürükle-bırak | İşaretçiyle çalışıyor (Pipeline: Lead/Qualified 3/3 → 2/4). Klavye alternatifi gözlenmedi. |
| Global arama / komut paleti | ⌘K ve Ctrl+K **çalışmıyor**. "Ask Nova" kayıt araması: "Acme" → anlaşma, kişi, görev, fatura, toplantı; soru → "Nothing matches". |
| Tema | 5 renkli vurgu seçici (koyu/açık tema değil). |
| Tablolar | `<table>` değil, `div` ızgaraları (ekran okuyucu tablo semantiği yok). |
| Erişilebilirlik | Klavye odağında görünür beyaz kontur var; `prefers-reduced-motion` kısmen: döngüler duruyor, giriş animasyonları sürüyor. |
| Responsive (390 px) | Ray üstte simge çubuğuna dönüşüyor, kartlar tek kolon. |
| Veri | Tarayıcıda sahte veri; avatarlar `randomuser.me`'den, arka plan demo fotoğrafı. |

### 3.2 Çıkarım [I]

V25 bir **görsel sunum bileşeni**dir: yetki, şirket bağlamı, sunucu durumları, katı decoder, idempotency, audit yok. ERP'ye "takılıp" çalışmaz; değeri **görsel dil, oran, katmanlama ve etkileşim fikirleri**ndedir. Metin taşıyan iç kartlar çok düşük opaklıklı beyaz dolgu kullanıyor — koyu, bulanık fotoğraf üstünde işliyor; ERP'nin değişken içeriği ve WCAG en kötü durum hesabıyla (`03` R11: ≥ ~%72) **aynen alınamaz**.

## 4. Teknoloji yığını

Ana sayfa "her şey TypeScript ve Tailwind" diyor [V]; satıcının kendi bağımlılık tablosu (package.json'lardan sayım) ise React 153, Vite 153, Framer Motion 64, Lucide 43, **Tailwind yalnız 4**, TypeScript listelenmemiş, sürüm yok [V]. V25 önizlemesinde Tailwind değişkeni gözlenmedi [O]. → Büyük olasılıkla **bağımsız Vite + React demo uygulamaları, çoğunlukla düz CSS** [I]. Göymen yığınıyla (React 19 + Vite + CSS) kavramsal uyum yüksek; ama React/Framer Motion sürümleri ve TypeScript durumu satın almadan önce satıcıya sorulmalı.

## 5. Satın alma seçenekleri

| | Source code 1.0 | **Source code 2.0** | Membership | Tekil bileşen |
|---|---|---|---|---|
| İçerik [V] | 75 bileşen | 71 bileşen (glassy dashboard'lar + şablonlar) | "153 bileşenin tamamı + her gün yeni" | Tek bileşen projesi |
| Fiyat | [S] ₹1.030 | [S] ₹1.300 | **Bilinmiyor** | [S] ₹30–230 (V25 ₹200, V31 ₹230, V60 ₹210) |
| Model | Tek seferlik, hesap gerekmez [V] | aynı | Süreli/yinelenen, koşullar bilinmiyor | tek seferlik [I] |
| Geçerlilik | [S] "Package validity: 6 months" | aynı | ? | bir üründe "Lifetime Access" |
| Güncelleme | Lisans §7: güncelleme de lisans kapsamında; teslim taahhüdü yok | aynı | günlük yeni | aynı |
| Destek | Belirtilmemiş; e-posta / Topmate mesajı | aynı | aynı | aynı |
| Koltuk | Şirket alımı: çalışanlar + yükleniciler (§2) | aynı | aynı | aynı |
| Proje sayısı | Sınırsız kendi/müşteri projesi | aynı | aynı | aynı |

**Hedef setin kapsanması [V]:** 2.0 → V25, V30, V58, V63, V64, AI Sidebar Friday. V31 ve V60 paket dışı. En ucuz [S] rota: 2.0 (₹1.300) + V31 (₹230) + V60 (₹210) ≈ **₹1.740** (≈ 20 ABD doları civarı; fiyatlar doğrulanmadı). "6 ay geçerlilik" büyük olasılıkla indirme penceresidir, lisans süresi değil (lisans süresiz) [I] — yazılı teyit gerekir.

## 6. Lisans analizi (https://codexrui.com/license, "Last updated December 7, 2026")

| Konu | Hüküm | Göymen için anlamı |
|---|---|---|
| Kapsam §1 | Tekil, 1.0/2.0 paketleri ve üyelik dahil (Topmate alımları da) [V] | — |
| Ticari / şirket içi §2–3 | Süresiz, münhasır olmayan lisans; şirket alımında çalışan + yükleniciler; sınırsız ticari "end product" (web app dahil) [V] | Şirket içi ERP web uygulaması "end product" tanımına uyar [I] |
| **Tasarım sistemi §4** | Yasak: ürünü "template, theme, starter kit, UI kit, component library, **design system** … whose buyers or users would get its source code or could build with it" içine koymak [V] | **Gri alan:** Göymen'in iç bileşen kütüphanesi (`src/ui`) ve bu tasarım sistemi açıkça adı geçen kategori. Depo public olduğu ve U-6 ile satın alma yapılmadığı için satın alınan kod `src/ui`'ye **hiçbir koşulda** konmaz; yazılı teyit bunu değiştirmez. |
| Herkese açık depo §4 | Yasak [V] | Repo **PUBLIC** — `gh api repos/sinangym/GoymenERP` → `visibility: public` [V, 9 Ara 2026]; `docs/ui/README.md`'deki Ağustos "private" notu eskidir. Satın alınan CodeXR kodu **hiçbir koşulda** bu depoya (Lab dahil) giremez. |
| **AI eğitimi §4** | Yasak: "train, fine-tune or test an AI or machine-learning model, or put it in a dataset" [V] | Claude Code ile kod okumak/düzenlemek eğitim veya model testi değildir [I]; ancak üçüncü taraf AI hizmetine göndermenin "share" sayılıp sayılmadığı belirsiz. §4: "Not sure… Ask us before you do it." → **Yazılı izin şart.** |
| Önizlemeler §4 | Görüntüleme dışında kullanım yasak; önizlemeden kopyalamak lisans vermez [V] | Bu çalışma görüntüledi ve genel stil gözlemi yaptı; ölçüm/ölçülen değerlerin yayımlanması açıkça izinli değildir (gri alan; `research/codexr.md` §6.2/§7 yalnız genel gözlem). |
| Atıf | Arayüzde kredi gerekmez; kaynak dosyalardaki telif bildirimleri silinmez [V] | — |
| Üçüncü taraf §6 | React/Vite/Tailwind vb. kendi lisansıyla; fotoğraflar demo içeriği, değiştirilmeli [V] | — |
| Hukuk §8–10 | İhlalde lisans kendiliğinden biter; "as is"; sorumluluk ödenen bedelle sınırlı; Hindistan hukuku/mahkemeleri [V] | Tek kişilik satıcı riski |

## 7. Cevaplar

**V25'in hangi parçalarını kullanabiliriz?**
Satın almadan: **yalnız tasarım fikirleri** (D sınıfı) — mekânsal tek pencere kompozisyonu, yüzen ray + alt sayfa sekmeleri + "+" eylemi, önceden bulanıklaştırılmış arka plan + blur'suz iç kartlar, büyük yarıçap ve çift iç vurgu çizgisi, gauge/sayaç ile KPI vurgusu, kayıt araması (Ask Nova). Bunlar Göymen token'larıyla **özgün** olarak yeniden çizilir. Kullanılmayacaklar: düşük opaklıklı metin kartları, `div` tablolar, klavyesiz sürükle-bırak, betikli AI, fotoğraf arka plan (ERP'de soyut gradyan).

**Hangi paketi almalı?**
**U-6 (9 Aralık 2026): paket alınmayacak.** Aşağıdaki metin yalnız karar ileride değişirse yeniden değerlendirme için kayıttır.
Amaç **referans incelemesi** ise: **Source code 2.0** (V25, V30, V58, V63, V64, Friday) + isteğe bağlı tekil **V60** (bordo tema referansı). **V31 alınmamalı** (WebGL, ERP'de kullanılmaz). Membership'e gerek yok (fiyat ve koşullar belirsiz). Satın almadan **önce** satıcıdan yazılı cevap: (1) iç ERP bileşen kütüphanesi/tasarım sisteminde kullanım, (2) depo dışı, yalnız ekip içi bir çalışma alanında inceleme (bu depo public olduğu için kod depoya hiçbir koşulda girmez), (3) Claude Code gibi AI kodlama asistanlarının kodu okuması/düzenlemesi, (4) "6 ay geçerlilik"in anlamı, (5) TypeScript/Tailwind/React sürümleri.

**Ücretli paket gerçekten gerekli mi?**
**Hayır, zorunlu değil.** Gözlenen teknikler standart CSS (blur, saturate, yarı saydam dolgu, çok katmanlı gölge/iç vurgu) ve SVG grafiklerdir; açık kaynak yığınla (`08` §4) aynı kalite özgün olarak elde edilebilir. Paketin katkısı: kesin oranlar, mikro etkileşim zamanlamaları ve sayfa kompozisyonlarını kaynak koddan okuyabilmek. U-6 ile satın alma yapılmayacak; satın alınan kod public depoya hiçbir koşulda taşınamaz.

**Yalnız U-6 ileride değişirse değerlendirilecekler (bugün sınıf D, `08` ile aynı):** dock/ray etkileşim zamanlaması, sayaç eğrisi, gauge SVG yapısı, kart katman reçetesi — her biri satın alınan kaynak **kopyalanmadan**, yalnız genel prensipten Göymen token'larına, React Aria erişilebilirliğine ve `src/ui` desenine göre **özgün olarak yeniden yazılarak**; satın alınan kod veya türevi bu public depoya girmez; asla `div` tablo veya betikli AI olarak değil.

> **Güncelleme (9 Aralık 2026, Sinan — bütünleşik oturumda U-6):** CodeXR şimdilik satın alınmayacak; ücretli kaynak kopyalanmayacak; V25 ve diğer referanslardan öğrenilen genel prensiplerle özgün Göymen bileşenleri yapılacak. Bu bölümdeki paket önerileri bu karara göre okunmalıdır.
