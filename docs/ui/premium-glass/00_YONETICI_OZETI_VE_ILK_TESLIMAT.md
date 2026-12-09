# 00 — Yönetici özeti ve ilk teslimat

> **Güncelleme (9 Aralık 2026, review sonrası düzeltmeler):** (1) Depo **public**'tir (`gh api` `visibility: public`); satın alınan/lisanslı kod bu depoya hiçbir koşulda girmez. (2) Bağlayıcı tasarım sistemi `docs/ui/UI_DESIGN_SYSTEM.md` + `tokens.css` olarak kalır; bu paketteki cam değerleri deneyseldir (Sinan U-2/U-3). (3) CodeXR satın alınmayacak, ücretli kod kopyalanmayacak (U-6). U-numaraları bütünleşik oturumun eşleştirme etiketidir, karar siciline işlenmemiştir (`docs/delivery/arastirma/goymen_butunlesik/13_KARAR_ESLESTIRMESI_VE_ASAMA_PLANI.md`).

> **9 Aralık 2026 kararlarının bu pakete yansıması (U-4/U-5/U-7/U-8; karar sicilinde değil):** U-4 — Design Lab yalnız tam yalıtılmış, sentetik veriyle ve 8 ekranla başlayabilir; ERP entegrasyonu yok. U-5 — ECharts / visx karşılaştırması yalnız Lab'de yapılır; seçim sonra. U-7 — React 19.3 yükseltmesi canlıdan sonradır, Premium Glass için ön koşul değildir (önce CSS + View Transitions API). U-8 — araç kurulumları ayrı onay paketiyle yapılır; bu paket kurulum yapmaz.


> **Araştırma raporu — karar değildir.** Uygulamaya başlamadan önce Sinan onayı beklenir. Tarih: 9 Aralık 2026.

## Tek paragraf

GöymenERP'nin ön yüzü çalışan, güvenlik ve iş kuralı açısından sağlam ama görsel olarak dağınık bir uygulama. Premium Glass, bunun **üstüne bir görsel katman** olarak kurulabilir; yeniden yazım gerekmez. Dünya standartlarında rehberler (Apple Liquid Glass, Microsoft Fluent, IBM Carbon, SAP Fiori) aynı şeyi söylüyor: **cam gezinme katmanıdır, veri değil.** CodeXR V25'in kendisi de buzlu görünümü büyük ölçüde önceden bulanıklaştırılmış arka planla ve blur'suz kartlarla elde ediyor. Önerilen yol: kabuk, menü, dock, komut paleti ve açılır paneller cam; tablolar ve formlar opak ve hızlı. Verideki gerçeklik (sahte KPI yok) korunuyor. Üretim koduna giriş **1 Ocak 2027 canlı açılışından sonra**; o zamana kadar bağımsız bir Design Lab ve bu belgeler.

## 17. bölümdeki soruların cevapları

### 1. CodeXR Admin Dashboard V25'in hangi parçalarını kullanabiliriz?
**Kod olarak hiçbirini doğrudan; tasarım fikri olarak çoğunu.** Mekânsal tek pencere kompozisyonu, yüzen ray + alt sayfa sekmeleri, önceden bulanıklaştırılmış arka plan + blur'suz iç kartlar, büyük yarıçap ve iç vurgu çizgileri, gauge/sayaç KPI vurgusu, kayıt araması fikri. Kullanılmayacaklar: düşük opaklıklı metin kartları (WCAG'de kalır), `div` tablolar, klavyesiz sürükle-bırak, betikli AI, fotoğraf arka plan. V25 sahte veriyle çalışan bir sunum bileşeni; yetki/şirket/durum katmanı yok. Ayrıntı: `02` §3, §7.

### 2. Hangi CodeXR paketini almalıyım?
**Karara bağlandı (9 Aralık 2026, U-6): şimdilik satın alma yok.** Aşağıdaki paket analizi yalnız kayıt amaçlıdır.
Referans incelemesi için **Source code 2.0** (V25, V30, V58, V63, V64, AI Sidebar Friday; arama özetine göre ≈ ₹1.300) + isteğe bağlı tekil **V60 Claret** (bordo tema; ≈ ₹210). **V31 alınmamalı** (WebGL; ERP'de kullanılmaz). Membership gerekmez. **Satın almadan önce** satıcıdan yazılı cevap alınmalı: iç tasarım sistemi/bileşen kütüphanesinde kullanım (lisans §4 "design system"i yasaklı kategoride sayıyor), depo dışı ekip içi inceleme (bu depo **public**; satın alınan kod depoya hiçbir koşulda girmez), Claude Code gibi AI asistanlarının kodu işlemesi, "6 ay geçerlilik"in anlamı, kullanılan TypeScript/Tailwind/React sürümleri. Fiyatlar birinci elden doğrulanamadı (Topmate bot denetimi).

### 3. Ücretli paket gerçekten gerekli mi?
**Hayır.** Gözlenen teknikler standart CSS ve SVG; aynı kalite açık kaynak yığınla özgün olarak elde edilir. Paket yalnız kesin oranları ve zamanlamaları okumayı kolaylaştırır. U-6 ile satın alma yapılmayacak; depo public olduğu için yazılı teyit gelse bile satın alınan kod depoya girmez.

### 4. Hangi açık kaynak alternatifler var?
Asgari yığın (`08` §4): **CSS** (cam, tema) · **View Transitions** (rota geçişi; önce CSS/View Transitions API — React `<ViewTransition>` için 19.3 yükseltmesi U-7 gereği canlıdan sonra ve ön koşul değil) · **Motion** (yalnız yay/yerleşim; MIT) · **React Aria Components** (erişilebilir combobox, tarih seçici, menü, dialog; Apache-2.0) · **TanStack Table v9 + Virtual** (yoğun tablolar; MIT) · **Apache ECharts 6** veya **visx** (tek grafik kütüphanesi) · **lucide-react** (ikon; ISC). Tasarım referansı (kod değil): shadcn/ui, Magic UI, Aceternity, React Bits (MIT + Commons Clause), 21st.dev. Kullanılmamalı: Tailwind'e geçiş, GSAP, Lenis, Three.js/R3F, Spline, liquid-glass npm paketleri.

### 5. Anthropic'in hangi hazır Skills araçlarını eklemeliyiz?
- **frontend-design** — değiştirilmeden `.claude/skills/` altına (Apache-2.0), Göymen brief'ine tabi.
- **skill-creator** — oturumda zaten var; Göymen skill'lerini yazıp test etmek için.
- **webapp-testing** — Python yerine kurulu Node Playwright ile `goymen-ui-quality` içine uyarlanarak.
- Yerleşik `/code-review`, `/security-review`.
- Eklenmeyecekler: web-artifacts-builder (Tailwind/shadcn), theme-factory, brand-guidelines, canvas-design, algorithmic-art, mcp-builder.
- Yeni proje skill'leri: `goymen-premium-glass`, `goymen-data-intelligence`, `goymen-ui-quality` (taslaklar `skills-taslak/`).
- Uyarı: repo'ya **`CLAUDE.md` eklenmemeli** — eklenirse Claude Code `AGENTS.md`'yi okumayı bırakır.

### 6. Hangi ekranlar minimum değişiklikle Premium Glass'a geçer?
Token'ı zaten yoğun kullanan modüller: **Satış** (364 token / 34 hex), **Ayarlar** (35 / 0), **Raporlama**, **Finans**, **Stok**, **Çalışma Merkezi**, **Satın Alma** (Georgia/yeşil istisnası düzelince). Kabuk (menü, araç çubuğu, komut paleti, AI paneli, StateBlock) tek seferde değişir ve bütün ekranlara yansır — en yüksek kazanç / en düşük risk.

### 7. Hangi ekranlar önemli yeniden geliştirme gerektirir?
**Ürün** (204 hex, 0 token), **Organizasyon** (193 / 0), **Üretim** (104 / 12), **Cari** (286 hex), ayrıca Muhasebe, Lojistik, Belgeler, AI, Arama, Denetim CSS'i (token kullanmıyor). Yeni geliştirme gerekenler: **Ana sayfa / yönetici ekranı** (bugün kart ve KPI yok), **Data Intelligence panoları** (grafik altyapısı yok), **275 yerel tablo**'nun ortak DataTable'a geçişi, **form kontrolleri** (321 stilsiz `<select>`), **mobil yönetim paneli**, **AI Command Center**.

### 8. Data Intelligence için mevcut ERP verileri yeterli mi?
**Kısmen.** Bugün sunucu hesaplı uç noktayla kurulabilecek 12 kart var: onay/görev istisnaları, sabah özeti, açık sipariş tonajı, müşteri kabulü bekleyen, satış kontrol merkezi, alacak/borç yaşlandırma, stok yaşlandırma, kritik stok, OTIF, kaybedilen teklifler, kayıt istisnaları. **Yok:** ciro/brüt kâr toplamı, nakit akışı, bütçe, kur riski, hat/vardiya performansı, makine duruşu, ölü stok, satış hedefi, ülke/bölge, HRC fiyat trendi. Ayrıca yaşlandırma/OTIF özetleri sayfa bazında; şirket geneli tek rakam için backend toplama portu gerekir (Codex şeridi, K3). EK-26 KPI'larının hiçbiri henüz etkin değil. Ayrıntı: `07`.

### 9. Hangi dosyalar ve bileşenler etkilenir?
- Token/tema: `src/frontend/goymen-erp-web/src/ui/tokens.css`, **yeni** `src/ui/themes/{glass,dark,burgundy}.css`, `src/ui/tokens.test.ts`, `tokenContrast.test.ts`, **yeni** `themes.test.ts`, `src/index.css`.
- Kabuk: `src/shell/AppShell.tsx` + `AppShell.module.css`, `ShellHome.tsx` (KLN-D127), `commandPalette/*`, `StateBlock.module.css`, `SwitchConfirmDialog.module.css`, `src/ai/AiPanel.module.css`.
- Ortak bileşenler: `src/ui/{Button,Field,DataTable,StatusIndicator,HelpTip}.tsx`, `primitives.module.css`, `dataTable.module.css` + yeni `src/ui/*` (Select, Combobox, DateInput, NumberInput, Tabs, Drawer, Toast, PageHeader, FilterBar, EmptyState, KpiCard, Chart).
- Modül CSS'i: 75 `*.module.css` + 4 genel CSS (toplam 79 `*.css`; sabit renk → token).
- Yapı: `src/shell/router.tsx` (rota bazlı `lazy`), `package.json` (onaylı bağımlılıklar; React yükseltmesi U-7 gereği canlıdan sonra, ayrı iş).
- Claude Code: `.claude/skills/*` (yeni), `.claude/rules/frontend-styles.md` (yeni); `AGENTS.md` en fazla 1 satır; `.claude/settings.json` değişmez.
- **Dokunulmayacaklar:** `shellState.ts`, yetki kapıları, decoder'lar, `pendingAttempt`, menü ağacı içeriği, backend, e2e kanıt sözleşmeleri.

### 10. İlk prototip ne olmalı?
**Design Lab L1 (ayrı paket, sentetik veri, ~6–8 iş günü):**
1. **P1 — Enterprise Glass kabuk + 1.000 satırlık stok tablosu** (en büyük riski çözer: cam + yoğun veri + performans).
2. **P2 — Yönetici ana ekranı** (V25 görsel yönünde özgün kompozisyon + 12 gerçek-kaynaklı kartın sentetik hâli).
3. **P3 — Tema ve cam yoğunluğu karşılaştırması** (L0…L4 × Açık/Koyu/Bordo, kontrast ve FPS ölçümüyle).

### 11. Tahmini geliştirme süresi ve maliyeti
Ön yüz toplamı **≈ 90–135 iş günü** (tek geliştirici + Claude; paralel şeritle 3–4 ay) + backend toplama portları **10–20 iş günü** (Codex). Para: önerilen yığın ücretsiz/açık lisanslı; CodeXR satın alınmayacak (U-6); ücretli kaynak ve abonelik yok. Döküm: `10` §3.

### 12. Canlıya geçişi geciktirmeden neler yapılabilir?
- **Şimdi (ERP'ye dokunmadan):** bu paketin onayı; kurumsal renk/logo kaynağını belirlemek; Lab L1'i ayrı pakette kurmak (frontend şeridi canlı işleriyle çakışmıyorsa).
- **Zaten planlı ve aynı yönde:** UX-01…06, DS-04 HelpTip, MN-01, KLN-D124 menü sadeleştirme — sürer.
- **31 Aralık'a kadar yapılmamalı:** kabuk/tema/renk değişikliği (UAT 21–30 Aralık ekranları ve eğitim bugünkü görünümle).
- **18 Ocak sonrası (destek nöbeti bitince):** kod bölme, tema altyapısı (React 19.3 U-7 gereği canlıdan sonra ayrı iş; ön koşul değil), skills'in `.claude/` altına alınması; Şubat'tan itibaren Enterprise Glass kabuk.

## Öne çıkan riskler

1. **Paket boyutu:** tek parça 6,13 MB JS (gzip 1,52 MB). Ağır kütüphane eklemeden önce kod bölme şart.
2. **Uzak masaüstü / ince istemci:** canlı `backdrop-filter` GPU'suz RDP'de kaydırmayı kilitler → üretim/depo rollerinde varsayılan opak (L0), "bir kez örnekle" tekniği.
3. **Lisans:** CodeXR lisansı "design system"i yasaklı kategoride sayıyor; AI asistan kullanımı belirsiz.
4. **Liquid Glass kırılması** yalnız Chromium'da çalışır ve Safari'de özellik testi yanıltır → üretimde yok.
5. **Marka rengi** kesin değil (kod `#2a57e3`, belge `#0B6FE8`).

## Karar bekleyen konular

`10` §5'te 9 madde: araştırmanın onayı ve Lab L1 zamanı · ~~CodeXR satın alma + yazılı teyit~~ (U-6: satın alma yok) · kurumsal renk/logo (`OPEN-UI-BRAND-01` adayı) · asgari yığın (React 19.3: U-7 ile karara bağlandı — canlıdan sonra, ön koşul değil) · grafik kütüphanesi (U-5: yalnız Lab'de ECharts/visx karşılaştırması) · CSP politikası (`OPEN-UI-CSP-01` adayı) · sesli asistan (yeni karar) · skills'in `.claude/` altına alınması · backend toplama portları.

## Erişilemeyen kaynaklar

Topmate (Cloudflare bot denetimi), Instagram code.xr (giriş duvarı), Dribbble/Behance/Mobbin/Refero/Awwwards/Godly/Land-book ve çoğu tasarım sistemi sitesi (oturum ağ izin listesi; içerik arama özetiyle veya resmî GitHub kaynaklarından okundu). "xiaobima", "ShipRadar", "Systems that hold up", "We build systems, not just software" kaynakları belirlenemedi.
