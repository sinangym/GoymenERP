# 12 — Nihai bütünleşik araştırma ve karar raporu (Prompt1 + Prompt2)

> **Durum: araştırma ve karar önerisi. Uygulama başlamadı ve onay olmadan başlamaz.**
>
> **Güncelleme (9 Aralık 2026, Sinan U-1…U-13; eşleştirme `13`):** Design Lab 16 Ocak 2027'yi **beklemez**; tam
> yalıtım şartıyla başladı (U-4, `13` §3). Aşağıdaki "16 Ocak" ifadeleri Lab dışındaki uygulama işleri için geçerlidir.
> Lab'ın güncel durumu `claude/goymen-design-lab-cicb91` dalındaki `LAB_DEVIR_A2.md`'dedir. Araç değerlendirmesi `15`,
> uzmanlık kataloğu `17`, Data Intelligence planı `18`, AI Lab ve golden set spesifikasyonu `19`'dadır.
> Tarih: 9 Aralık 2026. Hazırlayan: Claude ("Birleşik prompt" oturumu).
>
> Bu rapor şunlara dayanır:
> - GitHub'dan eksiksiz okunan iki araştırma PR'ı: **#1268** (Prompt2, 15 dosya) ve **#1276** (Prompt1, 21 dosya).
> - Bu klasördeki 00–11 dokümanları.
> - Bu oturumda yeniden yapılan repo ve kaynak doğrulamaları.
>
> **Askıya alınan izinler (9 Aralık 2026 kullanıcı talimatı):** prototip geliştirme ve araç kurulumu izinleri
> askıda. Bu raporun hazırlanmasında şunlar yapılmadı:
> - paket kurulumu
> - Skill etkinleştirme
> - Design Lab geliştirmesi
> - gerçek API bağlantısı
> - main'e merge
> - üretim kodu değişikliği
>
> İki araştırmanın dosyalarına dokunulmadı.
>
> **Etiketler:**
> - **[D]** bu oturumda doğrulandı
> - **[DA]** araştırmanın kendi kanıtıyla doğrulanmış, bu oturumda tekrarlanmadı
> - **[Ö]** ölçüldü
> - **[Ç]** çıkarım
> - **[Ön]** öneri
> - **[Y]** yanlış veya düzeltildi

## 0. Yönetici özeti

1. **Kaynaklar sağlam.** İki araştırma PR'ındaki bölünmüş dosyalar, kaynak raporlarıyla birebir aynı
   (`prompt1.md` ve `prompt2.md` yüklenen dosyalarla byte düzeyinde eşit) [D]. Bölünmüş dosyalar yalnız başlık
   ve durum notu ekliyor. Gerçek yeni içerik şunlar:
   - Prompt1'in `research/` altındaki 4 İngilizce kanıt raporu (1.543 satır)
   - Prompt2'nin 26 satırlık CSV matrisi
   - İki dizin dosyası

   Hepsi okundu.
2. **Teknik doğruluk yüksek.** Dört iddia düzeltme istiyor (§2):
   - Evrensel "%72 opaklık" kuralı temaya göre değişiyor.
   - "Cam yalnız navigasyonda" kuralı, kullanıcı talimatına göre ölçümle yeniden tanımlanmalı.
   - Prompt2 Ba/Bs'yi uyarlama alanı sayıyor; Ba/Bs kaldırıldı.
   - Prompt2'nin Azure Speech önerisi kullanıcı tarafından askıya alındı.
3. **Yeni ve belirleyici bulgu [D]: GitHub deposu herkese açık (public).** CodeXR lisansı satın alınan kodun
   public depoya konmasını ve "design system / component library" içinde kullanılmasını yasaklıyor
   (lisans §4). Bu yüzden CodeXR satın almanın bu proje için kod değeri yok. Görsel referans değeri, ücretsiz
   önizlemelerden zaten alınmış durumda. **Öneri: satın alma yok, satıcıyla iletişim gerekmez.**
4. **Mükerrerlik yüksek, gerçek ek iş dar.** Önerilerin çoğu mevcut planlarda var ya da kodda kapalı duruyor
   (EK-26, İP-21, İP-22, AI Tren, DS-01…11, AI-01). Gerçek yeni işler beş tane:
   - ölçülmüş cam kuralları ve görsel yön kararı
   - ortak deterministik KPI servisi
   - AI-D64 kontrolünü tek kurala bağlama ve testleri
   - yönetim finansı kapsam kararları
   - yerel ses mimarisi
5. **Canlıda Anthropic tarafında yalnız Messages API ve tool use kullanılabilir.** Bağlantı mevcut gateway'in arkasından
   kurulur; resmî C# SDK (`Anthropic` 13.19.0, Apache-2.0 [D]) mı mevcut adaptör mü, D-12'de AI-D62 ölçümüyle
   seçilir [Ön]. Bağlantı yalnız AI-D62 kararından sonra yapılır. Agent SDK, MCP, Managed Agents, Skills API ve eklentiler canlıya girmez.
6. **Takvim.** 1 Ocak 2027 canlı planı ve "AI canlıda kapalı başlar" kuralı aynen korunuyor. Bu rapordaki
   uygulama işleri en erken **16 Ocak 2027**'de, destek nöbeti bittikten sonra başlar [Ön].
7. **Kararlar.** Senden **9 öncelikli** ve **11 sonraya bırakılabilir** karar isteniyor (§11). Her kararın
   önerisi ve cevap verilmezse geçerli olacak varsayılanı yazılı.

## 1. PR denetimi (GitHub, 9 Aralık 2026 ~20:45 UTC)

| PR | Dal / head | Kapsam [D] | Kaynağa sadakat [D] | CI [D] | Review [D] |
|---|---|---|---|---|---|
| **#1268** Prompt2 | `claude/charming-davinci-h4531d` / `0132e8c` | 15 dosya, yalnız `docs/delivery/arastirma/anthropic_ai/` | `prompt2.md` yüklenen dosyayla aynı. 00–12 dosyalarında prompt2'de olmayan satırlar yalnız başlık/durum notu. CSV yeni | 7 başarılı, 22 kuyrukta, başarısız yok. Not: `.csv` dosyası CI'ın atladığı `docs/delivery/**/*.md` kalıbına girmediği için **tam CI'ı tetikliyor** (SQL shard'ları dahil). Hata değil, maliyet | 0 |
| **#1276** Prompt1 | `claude/goymen-premium-glass-design-0fnbu7` / `54f537b` | 21 dosya, yalnız `docs/ui/premium-glass/` | `prompt1.md` yüklenen dosyayla aynı. 00–10 dosyalarındaki farklar başlık/durum notu. `research/` 4 dosya yeni. `skills-taslak/` Ek A ile aynı | 7 iş kuyrukta. Prompt1 oturumu `validate_ui_catalog.py` ve 24 testi yerelde geçirdi [DA] | 0 |
| **#1267** bütünleşik | `claude/goymen-anthropic-ai-research-cicb91` / `ca2a243` | 31 dosya: `prototypes/goymen-design-lab/` (Lab L1) ve bu klasör | — | 4 başarılı, 4 koşuyor, başarısız yok | 0 |
| **#1269** skill'ler | `claude/goymen-skills-governance-cicb91` / `70b69d8` | 7 dosya, `.claude/skills/goymen-*` | — | 4 başarılı, 3 koşuyor, başarısız yok | 0. `.claude/**` için iki bağımsız review gerekir |

**PR'larla ilgili notlar:**
- Dört PR da (bu rapor yazıldığında) taslak, çakışmasız ve merge edilmemişti; güncel durum `14` §1.
- **#1269 ve askıya alma:** dal main'e girmediği için skill'ler yalnız o dalda açılan bir oturumda yüklenir. Hiçbir
  oturumda etkin değiller. Öneri: PR taslak kalsın, D-9 kararına kadar push yapılmasın.
- **#1267'deki Lab L1** donduruldu (askıya alma). Mevcut hali kanıt olarak kalır. Artifact yayını değişmedi (özel artifact; bağlantısı public depoya yazılmaz).

## 2. Teknik doğrulama (iki araştırmanın kritik iddiaları)

| # | İddia | Kaynak | Sonuç |
|---|---|---|---|
| T1 | nginx'te CSP başlığı yok | P1 | **[D]** `nginx.conf`'ta `add_header` yok |
| T2 | React 19.2.8 kilitli; `latest` 19.3.1; `<ViewTransition>` 19.3'te | P1 | **[D]** sürümler doğrulandı. Export iddiası [DA] |
| T3 | 79 CSS dosyası; ~1.184 sabit hex | P1 | **[D]** 79 dosya. `tokens.css` hariç 1.159 hex (yöntem farkı; sonuç aynı yönde) |
| T4 | Tek parça 6,13 MB JS, rota bölme yok | P1 | **[D]** kısmen: `lazy(` kullanımı 0, `manualChunks` yok. 6,13 MB sayısı yeniden ölçülmedi [DA] |
| T5 | `DataTable.tsx` sıralama/sanallaştırma yapmaz | P1 | **[D]** dosya başlığı bunu açıkça söylüyor |
| T6 | Üretim CSS'inde `backdrop-filter` yok | P1 | **[D]** 0 |
| T7 | Cam için gereken en düşük opaklık ≥ ~%72 (evrensel) | P1 R11 | **[Y→Ö]** Yöntem doğru, sonuç temaya bağlı. Lab ölçümü gerçek token'larla, en kötü arka planda üçüncül metin için: açık ≈%73, koyu ≈%59, bordo ≈%86. P1'in tablosu da 0,53–0,81 aralığını gösteriyor; "%72" bu aralığın tek bir noktası |
| T8 | Cam yalnız navigasyon/kontrol katmanında (Apple/Fluent R1–R3) | P1 | **[Ç]** Kaynak alıntıları doğru [DA]. Kullanıcı talimatı "cam navigasyonla sınırlı değil, ölçümle doğrula" diyor. Lab ölçümü: cam tablo canlı blur'da ≈23–26 FPS, opak tablo ≈43–60 FPS. Çözüm §3 Ç1 |
| T9 | Liquid Glass (SVG displacement) yalnız Chromium; Safari `@supports` yalan söyler | P1 | **[DA]** MDN BCD 8.1.12 ve WebKit hata kayıtları. Lab'da L4 yalnız deney |
| T10 | CodeXR lisansı: public repo, yeniden dağıtım, "design system" ve AI eğitimi yasak; önizlemeden kopyalama lisans vermez | P1 | **[DA]** lisans metni alıntılı. **[D]** depo public olduğu için satın alınan kod depoya giremez |
| T11 | CodeXR "Tailwind + TS" diyor, kendi tablosunda Tailwind 4/153 | P1 | **[DA]** satıcının kendi sayfasındaki çelişki |
| T12 | Topmate fiyatları (₹1.300 + ₹230 + ₹210) | P1 | **Doğrulanamadı.** Bot duvarı var, yalnız arama özeti. Satın alma önerilmediği için kapatılması gerekmiyor |
| T13 | Araç kataloğunda 33 READ aracı | P2 | **[D]** `contracts/ai/tool-catalog-v1.json` → 33 |
| T14 | 41 AI uç noktası | P2 | **Yeniden üretilemedi.** `Endpoints/*Ai*` dosyalarında 33 `Map*` çağrısı sayıldı; fark sayım yönteminden olabilir. Karar etkisi yok |
| T15 | Muhasebe 1. yıl Mikro'da | P2 | **[D]** DEC-INT-001 |
| T16 | Resmî C# SDK (`Anthropic`, Apache-2.0) ve MCP C# SDK var | P2 | **[D]** NuGet: `Anthropic` 13.19.0, Apache-2.0, net8.0/net9.0/netstandard2.0 (.NET 10'da çalışır [Ç]). `ModelContextProtocol.AspNetCore` 2.4.1 |
| T17 | Finance/SMB eklentileri kod içermez, iş akışı/talimattır | P2 | **[DA]** |
| T18 | Ba/Bs uyarlama alanlarından biri | P2 03 §5 | **[Y]** Ba/Bs, 565 s.n. VUK GT ile Eylül 2024 döneminden itibaren kaldırıldı (resmî site bu ağdan açılmadı; ikincil kaynak; YMM teyidi gerekir). Kodda `SettingsLegalDeadlineCalendarV1.cs:27` `BaBsForms = 4` duruyor **[D]** |
| T19 | Türkçe ses için Azure Speech tr-TR önerisi | P2 08 | **[Y]** Kullanıcı Azure'u askıya aldı. Üç Azure çelişkisi ve yerel STT/TTS çözümü: `03_SES_DUZELTME.md` |
| T20 | Canlıda yalnız Messages API + tool use; Agent SDK/MCP gereksiz | P2 | **[DA]** + ADR-008 ile uyumlu **[D]** |
| T21 | AI-D64 kodda tam uygulanmış | (01 envanteri) | **[Y][D]** Kısmen uygulanmış: planlayıcıda ad kontrolü yok, araç sonuçları taranmıyor (`02_GUVENLIK...`) |
| T22 | Sabit 1 Ocak 2027; UAT ~21–30 Aralık; destek nöbeti 4–15 Ocak | P1 10 | **[D]** `SINAN_KARARLARI_2026-12-06_ACILIS_HAZIRLIK.md` (YOL-D87, S59) |
| T23 | security-guidance yalnız bir "eklenti kurulumu" | P2 | **[Y][DA]** SessionStart'ta `pip install` ile Agent SDK kuruyor; Stop'ta LLM'e diff gönderiyor; hook ekliyor. Proje düzeyinde açmak `.claude/settings.json` değişikliği demek (Sinan #1189) |
| T24 | CLAUDE.md eklenirse AGENTS.md okunmaz | P1, 09 | **[DA]** resmî doküman. **CLAUDE.md eklenmemeli** |

## 3. Çelişkiler ve önerilen çözümler

| # | Çelişki | Taraflar | Önerilen çözüm [Ön] |
|---|---|---|---|
| Ç1 | Cam nerede kullanılır? | P1: yalnız navigasyon. Kullanıcı: sınırlı değil, ölçümle | **Ölçüme dayalı sınır:** cam serbest: kabuk, menü, palet, popover, çekmece, AI paneli, **KPI kartları**. Yoğun tablo, form ve belge önizleme opak (Lab: cam tabloda FPS yarıya düşüyor). Kart opaklığı tema eşiğinin üstünde |
| Ç2 | %72 tek eşik | P1 ve Ek A skill taslağı vs Lab ölçümü | Tema başına ölçülmüş eşik (açık %73, koyu %59, bordo %86). Tema veya arka plan değişince otomatik testle yeniden hesap (`tokenContrast.test.ts` yanına). #1269'daki skill bu haliyle yazıldı |
| Ç3 | Grafik kütüphanesi | P1: ECharts veya visx. P2: Recharts | Recharts P1'in kendi ölçümünde C sınıfı (130 KB, büyük veride zayıf). Karar grafik türü envanterine göre: yalnız çubuk/çizgi/alan ise **visx** (~25 KB) veya bağımlılıksız SVG; ısı haritası, sankey veya dataZoom gerekiyorsa **ECharts** (~185 KB, tree-shaken). Lab'da yan yana ölçüm (D-5) |
| Ç4 | Ses sağlayıcı | P2: Azure. Kullanıcı: Azure askıda | Yerel STT/TTS; bas-konuş; sürekli dinleme yok; ses onay sayılmaz (`03`). Donanım ve lisans sonra |
| Ç5 | Skill sayısı ve içerik | P1: 3 taslak, P2: 4 plan | #1269'da 7 skill tek pakette, çakışmasız. P1 `skills-taslak/` arşiv olarak kalır (dokunulmadı). #1269 onun yerine geçer |
| Ç6 | "Onaylı araç" listesi kurulum ister mi? | Kullanıcı: frontend-design, LSP'ler, code-review, security-guidance "evet". Araştırma: bazıları zaten var, bazıları ayar/hook ister | §7'deki nihai liste: code-review, skill-creator ve belge skill'leri **zaten mevcut**, kurulum yok. LSP'ler ortamda ikili dosya ister. security-guidance hook, pip ve LLM çağrısı ekliyor → ertele |
| Ç7 | React 19.3 | P1: `<ViewTransition>` için gerekli. Kullanıcı: beklemede | Canlıdan sonra, ayrı bağımlılık kararıyla. O zamana kadar View Transition kullanılmaz |
| Ç8 | CodeXR satın alma | P1: 2.0 paketi + 2 tekil ürün öneriyor. Lisans + public repo | **Satın alma yok** (bkz. §0/3). Görsel dersler `10_...` ve P1 `02`'de belgelendi |
| Ç9 | Ba/Bs | P2: uyarlama alanı. Mevzuat: kaldırıldı | Uyarlama yok. `BaBsForms` kaydının pasifleştirilmesi YMM teyidinden sonra (Codex) |
| Ç10 | AI Sidebar (P1) / Command Center (P2) / AI-01 (master) | Üç ad, tek ekran | Tek ekran: **AI-01 AI Merkezi**. Lab'da görsel yön, üretimde AI-D62 sonrası |
| Ç11 | Paket A (P2: eklenti kurulumu + skill PR + AI Lab tasarımı) | Askıya alma | A1 (araştırma PR'ı) bitti. A2 (eklenti) askıda. A3 (#1269) taslakta. A4 (AI Lab) yalnız tasarım (§9) |
| Ç12 | Yönetim finansı yıl 2'ye mi kalır? | P2: muhasebe Mikro'da, çoğu P6. Kullanıcı: beklemesin | Muhasebe defterine bağlı olmayan görünümler (nakit planı, kârlılık, DSO/DIO/DPO, cari mutabakat) erkene alınabilir; defter işleri yıl 2'de kalır (K-5…K-8 → D-15) |

## 4. Eksik araştırmalar

**Bu oturumda tamamlananlar [D]:**
- depo görünürlüğü (public)
- CSP yokluğu
- React sürümleri
- rota bölme yokluğu
- `DataTable` sınırları
- araç kataloğu sayısı
- muhasebe sistemi (Mikro)
- resmî C# SDK ve MCP SDK sürüm/lisans
- `BaBsForms` kod bulgusu

**Buradan kapatılamayanlar ve nasıl kapanacakları:**

| Eksik | Neden kapanmadı | Kapatma yolu | Kimin kararı |
|---|---|---|---|
| Türk mevzuatının resmî metinleri (Ba/Bs, tevkifat sınırı 2027, denetim eşikleri) | resmigazete.gov.tr, gib.gov.tr ve mevzuat.gov.tr bu ağdan açılmıyor (HTTP 000) | Mali müşavir/YMM teyidi (`05 §2` hazır), ya da ortam ağına bu hostların eklenmesi | Senin (ortam değişikliği) veya YMM |
| Gerçek cihaz ve RDP'de cam performansı | Ekransız tarayıcı yalnız göreli sonuç veriyor | Fabrika/ofis bilgisayarında ve RDP oturumunda Lab'ı açıp FPS sayacını okumak | Senin cihazın |
| KVKK yurt dışı aktarım değerlendirmesi | Hukuk işi | Avukat (AI-D64 kişisel verisiz kullanım için teyit aramıyor; kişisel veri için gerekli) | Hukuk |
| CodeXR "6 ay geçerlilik" ve "AI asistanı kodu okuyabilir mi?" | Satıcı iletişimi onaysız yapılmaz | **Gerek kalmadı** (satın alma önerilmiyor) | — |
| Eşzamanlı kullanıcı sayısı (maliyet) | OPEN-015 açık | Canlıdan sonra ölçüm | Ölçüm |
| Microsoft/Azure, M3, NN/g ve Carbon sayfalarının birinci elden okunması | Ağ kısıtı; P1 aynı içeriği GitHub kaynaklarından okudu | Karar etkisi düşük; gerekirse ağ izni | — |
| Kullanılacak grafik türleri envanteri | Raporlama spec'i grafik türü listelemiyor | ChatGPT spec şeridinden İP-21/EK-26 için liste | Spec |

## 5. Mevcut ERP kararlarıyla uyumluluk

| Öneri | İlgili karar | Durum |
|---|---|---|
| Premium Glass görsel dili | `docs/ui/UI_DESIGN_SYSTEM.md` §1 ("fazla dekoratif değil"), §2 ("ağır gölge, geniş degrade kullanılmaz") | **Çelişiyor.** Yeni UI kararı olmadan üretime giremez (D-2) |
| KPI kartları | KLN-D127, DEC-GOV-007, EK-26 (aktivasyon yok) | Uyumlu, şartla: yalnız sunucunun hesapladığı sayı; Lab'da sentetik ve etiketli |
| Formül/hesap | AGENTS.md: formül, UI ve rapor aynı backend calculator'ını kullanır | Uyumlu: ortak KPI servisi (06); LLM hesap yapmaz |
| AI canlı | AI-D62 (karşılaştırma Şubat 2027, canlı kapalı), AI-D63 (kendi model yok), AI-D64 | Uyumlu. Maskeli yer tutucu **açılmadı** (kullanıcı genel izin vermedi) |
| AI mimarisi | ADR-008, ERP-000J, tek gateway | Uyumlu; ikinci altyapı yok |
| Bilgi tabanı | AI-D46 (grup onaylı karar indeksi), AiKnowledge | Uyumlu; Anthropic uzmanlığı aynı hatta "uzmanlık" türüyle (`04`) |
| Belge/e-posta serbest metni | AI-D24: yalnız şirket içi model | Uyumlu; şirket içi model olmadığı için kapalı |
| Muhasebe uyarlamaları | DEC-INT-001 (Mikro), YOL-D3 | Defter işleri yıl 2. Defter dışı yönetim görünümleri karar ister (D-15) |
| Nakit planı | FNS-D135 (canlı sonrası, flag), OPEN-011 | Öne almak karar ister; OPEN-011 kapatılmaz |
| Kârlılık | DEC-PRDCT-009 (erteleme) | Daraltma karar ister |
| Canlı takvimi | YOL-D87 (1 Ocak 2027), UAT, destek nöbeti | Uyumlu: uygulama 16 Ocak 2027'den sonra |
| Şerit dağılımı | AGENTS.md v3/v4 (Codex backend, Claude frontend, ChatGPT spec) | Uyumlu: §10 şeritlere göre bölündü |
| Governance | `.claude/**` için iki review; `.claude/settings.json` için Sinan #1189 | #1269 bu kurala tabi; settings değişikliği önerilmiyor |
| Ağ | ERP internete kapalı, yalnız VPN | Uyumlu: AI-D62 için yalıtılmış test ağı önerisi; ERP dışarıya açılmaz |

## 6. Mükerrer geliştirmeler (tek sahip kuralı)

`01 §2`'deki eşleme geçerli. Araştırma PR'ları okunduktan sonra eklenenler:

| Mükerrer | Nerede | Tek sahip [Ön] |
|---|---|---|
| KPI kataloğu ×3 | P1 `07_DATA_INTELLIGENCE`, P2 `07_MODUL_AI_YETENEKLERI`, bu klasörde `06` | **06 (ortak KPI servisi)**; P1 07 uç nokta envanteri kaynak tablo olarak kullanılır |
| Yeniden kullanım matrisi ×2 | P1 `08` (UI kütüphaneleri), P2 `05`+CSV (Anthropic/AI) | Alanlar ayrık; tek çakışma Anthropic araçları → §7 nihai liste |
| Design Lab planı ×2 | P1 `09` (plan), #1267 (uygulanmış L1) | #1267 Lab; P1 09 kalite listesi `goymen-ui-quality` skill'ine taşındı |
| AI Lab ×2 | P2 `11` (15 prototip), bu klasörde `07` | **07**; 15 prototip §9'da kapsam içi veya dışı olarak eşlendi |
| Skill taslakları ×2 | P1 `skills-taslak/`, #1269 | **#1269** |
| Yol haritası ×3 | P1 `10`, P2 `12`, bu klasörde `01` | **Bu rapor §10** (01'i günceller) |
| Güvenlik ×2 | P2 `09`, bu klasörde `02` | **02** |
| Ses ×2 | P2 `08`, bu klasörde `03` | **03** |
| Maliyet ve efor ×3 | P1 `10 §3`, P2 `10`, bu klasörde `08` | **08** |

## 7. Hazır Anthropic araçları — nihai seçim listesi

**A. Geliştirme ortamı (canlıya girmez):**

| Araç | Lisans [D/DA] | Durum | Karar önerisi | Gereken kapı |
|---|---|---|---|---|
| `skill-creator` | Apache-2.0 | **Bu oturumda zaten mevcut** | Kullan; kurulum yok | — |
| `xlsx`, `docx`, `pdf`, `pptx` | Apache-2.0 (güncel snapshot) | **Zaten mevcut** | Kullan (analist/rapor işi); kurulum yok | — |
| Yerleşik `/code-review`, `/security-review`, `/simplify`, `run` | Claude Code'un parçası | **Zaten mevcut** | Kullan. code-review **eklentisi** gereksiz | — |
| `frontend-design` | Apache-2.0 | Yok | **Kullan**: değiştirilmeden `.claude/skills/frontend-design/` altına, LICENSE ve sabitlenmiş commit (`c82f95bc9d46`) ile. `goymen-premium-glass`'a bağlı kalır | Governance PR, iki review (D-8) |
| `csharp-lsp`, `typescript-lsp` | Apache-2.0 | Yok; ikili dosya gerekir (`csharp-ls`, `typescript-language-server`) | **Sonra**: ortam kurulum betiğine eklenir; eklenti claude.ai hesabından açılır | Ortam değişikliği onayı |
| `security-guidance` | Apache-2.0 | Yok | **Ertele**: hook ekler, `pip` ile Agent SDK kurar, Stop'ta LLM'e diff gönderir. Yerine yerleşik `/security-review` + `goymen-security-review` | Açılacaksa Sinan #1189 |
| `pr-review-toolkit` | Apache-2.0 | Yok | Sonra (tip/fail-closed review ajanları faydalı) | Ayrı karar |
| Node Playwright | önyüklü | Var | Kullan; Python `webapp-testing` kurulmaz (Node uyarlaması `goymen-ui-quality`'de) | — |
| Playwright MCP, `playground`, `hookify` | Apache-2.0 | Yok | Şimdilik hayır | — |
| `web-artifacts-builder`, `theme-factory`, `brand-guidelines`, `canvas-design`, `algorithmic-art`, `mcp-builder`, `feature-dev`, `claude-md-management` | Apache-2.0 | — | **Kullanma** (farklı yığın, rakip palet veya gereksiz) | — |
| `doc-coauthoring` | **Lisans yok** | — | **Kullanma** | — |
| `claude-security` | **Kapalı lisans** | — | **Kullanma** | — |

**B. Canlı ERP (yalnız AI-D62 sonrası, insan kapılarıyla):**

| Bileşen | Karar önerisi |
|---|---|
| Messages API + tool use (+ prompt caching, structured outputs) | **Tek canlı yüzey.** Mevcut gateway'in arkasında, `IAiExternalTransport` altında |
| Resmî C# SDK `Anthropic` 13.19.0 (Apache-2.0) | Mevcut adaptörde akış/usage/tool_use eksik; SDK karşılaştırması AI-D62 sırasında. Yeni NuGet ayrı onay (D-12) |
| Skills API, Files, Batch, MCP connector, Managed Agents, Claude Agent SDK | **Kullanma** (ZDR dışı ve/veya public internet ister; ADR-008 ile gereksiz) |
| MCP C# SDK | **Ertele** (yalnız ileride iç analist kullanımı; OPEN-020) |
| Finance ve Small Business eklentileri | **Kurulmaz.** İçerikleri AiKnowledge'a "uzmanlık" kaynağı olarak, Apache-2.0 atfıyla ve grup onayıyla girer (D-18) |

## 8. Design Lab — kesinleştirilmiş kapsam önerisi

**Bugünkü durum [D]:** Lab L1 #1267'de duruyor ve donduruldu.
- **Hazır ekranlar:** yönetici özeti, 10.000 satırlık stok tablosu, tema/cam karşılaştırması, betikli AI paneli, izole Liquid Glass deneyi.
- **Ölçüm:** kontrast ve FPS ölçümleri alındı.

**Önerilen nihai kapsam (onaylanırsa) [Ön]:**

| Alan | Kapsam |
|---|---|
| Amaç | D-2 (görsel yön) ve D-3 (cam kuralları) kararlarını **ölçümle** besleyen izole prototip. Üretim kodu değildir, main'e girmez (D-1'e göre yalnız arşiv) |
| Ekranlar (8) | 1 Yönetici özeti ✔ · 2 Yoğun stok tablosu ✔ · 3 Tema karşılaştırması ✔ · 4 Finans/nakit · 5 Üretim panosu (ISA-101: gri taban, renk yalnız alarm) · 6 Sipariş girişi (form yoğunluğu) · 7 AI-01 AI Merkezi (betikli; mikrofon açılmaz) · 8 Mobil yönetim özeti |
| Eksenler | tema (açık/koyu/bordo) × cam L0–L4 × yoğunluk × hareket × performans modu (kalite/ekonomik/RDP) × arka plan × tablo yüzeyi |
| Ölçümler | en kötü arka planda kontrast (her tema/seviye); kaydırma FPS ve long task; DOM boyutu; **gerçek cihaz + RDP** (senin cihazında); axe ve klavye; azaltılmış hareket/saydamlık; forced-colors |
| Grafik ölçümü | ECharts (tree-shaken) ile visx/SVG aynı ekranda. Lab klasörüne **geliştirme bağımlılığı** girer; ERP `package.json`'una dokunmaz. Lisans: ECharts Apache-2.0, visx MIT. Ayrı onay: D-5 |
| Veri | yalnız sentetik ve görünür etiketli; gerçek şirket verisi yok; ERP API'sine bağlanmaz |
| Kapsam dışı | WebGL/Three.js üretim önerisi, CodeXR kodu, React 19.3, üretim token değişikliği, yeni ERP bağımlılığı |
| Çıkış ölçütü | Her ekran için kontrast PASS; RDP'de opak modun ≥ 50 FPS ölçülmesi; senin D-2/D-3 kararın |
| Efor | Kalan 5 ekran ve grafik ölçümü ≈ 6–8 iş günü (`08`) |

## 9. AI Integration Lab — kesinleştirilmiş kapsam önerisi

**Şimdi yalnız tasarım; gerçek API yok.**

| Alan | Kapsam [Ön] |
|---|---|
| Amaç | AI-D62 karşılaştırmasını (Şubat 2027) ve AI-D64 ret kuralını **sahte taşıyıcıyla** önceden kanıtlamak |
| Değerlendirme seti | **Tek set:** `contracts/ai/eval/eval-set-v1.json` (bugün 170 madde). ≈30 yeni madde (≤200 toplam): AI-D64 ret (soru, araç sonucu, planlayıcı), prompt injection (İP-22 ile ortak), araç seçimi puanı, "sayı yalnız araçtan" ihlalleri. Paralel golden set açılmaz |
| AI-D64 testleri | Yerel ve deterministik kontrol (dış modele yaptırılmaz); üç noktada: soru, planlayıcı adımı, araç sonucu. Düzeltme Codex paketi AI-1 (`06`) |
| Planla-ve-göster matrisi | Sentetik senaryolarla: AI önerir, kullanıcı onaylamadan yazma yok (`02`) |
| Sağlayıcı karşılaştırma yöntemi | Aynı set, aynı araçlar, sahte veri. Ölçütler: doğruluk, ret davranışı, gecikme, maliyet. **Yalıtılmış test ağı** (seçenek C); ERP'ye dışarıdan erişim yok |
| P2'nin 15 prototipinin eşlemesi | Kapsam içi: eval koşturucu, AI-D64 ön ret, iki composer iskeleti (sahte), tool use şeması doğrulama, maliyet kaydı. Ertelenen: ses PTT, AI Merkezi ekranı (Lab görsel yönü hariç), sabah özeti genişletme, taslak genişletme, banka eşleşme, iç MCP |
| Kapsam dışı | Gerçek anahtar, bütçe, sağlayıcı sözleşmesi, şirket verisi, canlı aktivasyon (insan kapıları) |
| Efor | Tasarım bitti (`07`). Eval maddeleri ≈2 gün (ChatGPT spec + Claude). AI-1 düzeltmesi ≈2–3 gün (Codex) |

## 10. Ortak geliştirme yol haritası (günceldir; `01 §4`'ün yerine geçer)

| Faz | Zaman | İçerik | Şerit | Ön koşul |
|---|---|---|---|---|
| **F0** | Şimdi – 15 Ocak 2027 | Bu rapor ve kararlar. Araştırma PR'larının iki bağımsız review'u. **Başka uygulama yok** (askıya alma; UAT 21–30 Aralık, geçiş 31 Aralık – 3 Ocak, destek nöbeti 4–15 Ocak) | Claude (doküman), review ajanları | — |
| **F1a** | 16 Ocak – Şubat 2027 | Design Lab L2 (§8); gerçek cihaz/RDP ölçümü; grafik ölçümü | Claude | D-4, D-5 |
| **F1b** | Ocak 2027 (paralel) | AI Lab: eval maddeleri + AI-D64 tek-kural düzeltmesi (sahte taşıyıcı) | ChatGPT spec, Codex (AI-1), Claude (test UI yok) | D-10 |
| **F2a** | Şubat 2027 | AI-D62 Anthropic vs OpenAI karşılaştırması, yalnız test ağında | Codex + Claude | D-11, D-12, sözleşme, anahtar, bütçe |
| **F2b** | Şubat – Mart 2027 | Ortak KPI servisi DI-01…DI-04 + İP-21 yönetim görünümleri (flag arkasında); defter dışı yönetim finansı görünümleri | Codex backend, Claude frontend | D-15, D-17 |
| **F3** | Mart 2027 → | Tema kararı onaylanırsa DS-01 token işine Premium Glass teması; mobil yönetim ekranı; yerel ses pilotu | Claude, Codex | D-2, D-3, D-14, D-19 |
| **Yıl 2** | 2028 | Muhasebe defteri GöymenERP'ye geçince Finance iş akışlarının TDHP/VUK uyarlaması | Tüm şeritler | DEC-INT-001 değişimi |

## 11. Senden istenen kararlar (önerili)

**Öncelikli (uygulamaya geçmeden önce gerekli):**

| # | Karar | Öneri | Cevap verilmezse varsayılan |
|---|---|---|---|
| **D-1** | Araştırma PR'ları (#1268, #1276, #1267 dokümanları) ne olacak? | İki bağımsız review'dan sonra **yalnız doküman olarak** main'e alınsın (arşiv, karar değildir etiketiyle). Lab prototipi (`prototypes/`) ayrı tutulsun | Taslak kalır, merge yok |
| **D-2** | Premium Glass ERP'nin görsel yönü olarak benimsensin mi? (`UI_DESIGN_SYSTEM.md` ile çelişir) | **Şartlı evet:** "kontrollü cam" profili. Kesin karar Lab L2 ve RDP ölçümünden sonra | Mevcut tasarım sistemi geçerli |
| **D-3** | Cam kuralları: tema başına ölçülmüş eşik + üç performans modu + "kabuk/overlay/KPI kartı cam, tablo/form opak" | **Evet** (Ç1, Ç2) | Kural yok, cam üretime girmez |
| **D-4** | Design Lab L2 §8 kapsamıyla 16 Ocak 2027'den sonra yeniden başlasın mı? | **Evet** | Lab donmuş kalır |
| **D-5** | Lab'a grafik ölçümü için ECharts ve visx geliştirme bağımlılığı (yalnız `prototypes/`) | **Evet**, yalnız Lab | Yalnız bağımlılıksız SVG |
| **D-6** | CodeXR satın alma ve satıcı iletişimi | **Hayır:** public repo + lisans §4; görsel referans alındı | Hayır |
| **D-7** | React 19.3 yükseltmesi | Canlıdan sonra, ayrı bağımlılık PR'ıyla | Beklemede |
| **D-8** | Nihai araç listesi (§7 A): frontend-design değiştirilmeden depoya; LSP'ler sonra; security-guidance ertelendi; code-review/skill-creator/belge skill'leri zaten var | **Evet** | Hiçbir şey kurulmaz |
| **D-9** | #1269 (7 skill) ne olacak? | Taslak kalsın. D-2 ve D-3'ten sonra `goymen-premium-glass` güncellenip iki review ile merge | Taslak kalır, etkin değil |

**Sonraya bırakılabilir (ilgili faz başlamadan önce):**

| # | Karar | Öneri |
|---|---|---|
| D-10 | AI Lab §9 kapsamı ve eval setine ≈30 madde | Evet (F1b) |
| D-11 | AI-D62 ağ seçeneği (K-11) | Karşılaştırma için yalıtılmış test ağı (C), canlı için ayrı AI erişim servisi (B) |
| D-12 | Resmî C# SDK mı, mevcut adaptör mü? (K-12) | AI-D62 sırasında karşılaştır; gateway soyutlaması korunur |
| D-13 | Maskeli yer tutucu ile tutar bağlamı | Kapalı kalsın (senin talimatın); AI-D64 değişmez |
| D-14 | Yerel STT/TTS; AI-D63 yorumu; donanım (K-14, K-15) | Konuşma motoru LLM değildir, yerelde çalışabilir. Önce CPU pilotu |
| D-15 | Yönetim finansı (K-5…K-8): 13 haftalık nakit, müşteri/ürün brüt marjı, cari mutabakat, DSO/DIO/DPO | Defter dışı olanlar F2b'de flag arkasında; OPEN-011 açık kalır |
| D-16 | `BaBsForms` ve YMM teyidi (K-9, K-20) | YMM teyidinden sonra katalogdan **pasifleştir** (silme değil); Codex |
| D-17 | EK-26 FormulaId'leri ve KPI aktivasyonu (K-10) | DI-01…DI-05 FormulaId onayı; aktivasyon flag'li |
| D-18 | AiKnowledge "uzmanlık" türü (K-13) | Aynı release-knowledge hattında yeni tür; grup onayı (AI-D46) |
| D-19 | Mobil yönetim ekranı (K-4) | Lab ekran 8'den sonra karar |
| D-20 | Resmî mevzuat sitelerine ortam ağı izni | Gerekmez, YMM teyidi yeterli |

**Kapanan eski sorular:**
- **K-18** (CodeXR iletişimi): D-6 ile gereksiz.
- **K-19** (prompt1 PR'ı): #1276 açıldı.
- **K-16 / K-17**: D-8 içinde.

## 12. Onay sonrası yapılacaklar (onay olmadan yapılmaz)

Her madde ilgili kararla bağlı. Hiçbiri main'e merge, üretim kodu veya canlı aktivasyon içermez.

1. **D-1:** üç doküman PR'ı için bağımsız review talebi. Merge senin ayrı onayınla.
2. **D-8:** frontend-design skill'ini değiştirmeden ayrı governance PR'ı olarak depoya ekleme (iki review).
3. **D-9:** D-2/D-3 sonucuna göre #1269'da `goymen-premium-glass` güncellemesi.
4. **D-4/D-5:** 16 Ocak 2027'den sonra Lab L2; artifact güncellemesi.
5. **D-10:** eval maddelerinin spec'i (ChatGPT şeridine devir) ve Codex AI-1 paketinin tarifi.
