# 04 — Anthropic Skills/Plugin araçları ve Göymen Skills planı

> **Araştırma belgesi — karar değildir.** `.claude/**` değişikliği AGENTS.md'ye göre governance dosyasıdır (iki bağımsız review; `.claude/settings.json` için Sinan'ın Issue #1189 onayı). Bu belge hiçbir şeyi kurmaz.
> Kaynak: `anthropics/skills`, `anthropics/claude-code`, `anthropics/claude-plugins-official`, `agentskills/agentskills`, `microsoft/playwright-mcp` depoları (`--depth 1`, 4–9 Aralık 2026) ve code.claude.com resmî dokümanları (16 sayfa, HTTP 200). Ayrıntılı İngilizce kanıt raporu: `research/anthropic-tooling.md`.

## 1. Sonuç

| Araç | Lisans | Karar önerisi | Gerekçe |
|---|---|---|---|
| **frontend-design** (skill; plugin sürümüyle bayt bayt aynı, 71 satır) | Apache-2.0 | **Ekle** — `.claude/skills/frontend-design/` altına değiştirilmeden, `LICENSE.txt` ve kaynak commit'i (`c82f95bc9d46`) ile | Kalite tabanı (responsive, görünür odak, azaltılmış hareket, kontrast), "AI şablonu" görünümü uyarıları, CSS özgüllük uyarısı, ekran görüntüsüyle öz-eleştiri. "Brief kazanır" kuralı sayesinde proje skill'ine tabi kılınabilir. |
| **skill-creator** | Apache-2.0 | **Kullan (kopyalama)** — oturumda zaten mevcut | Göymen skill'lerini yazmak ve tetikleme açıklamasını test etmek için. |
| **webapp-testing** | Apache-2.0 | **Sonra / uyarla** | Python Playwright kullanıyor; bulut konteynerinde yok. Node Playwright 1.63 + Chromium (`/opt/pw-browsers`) hazır ve `npx playwright` `.claude/settings.json`'da izinli → aynı "keşif → eylem" kalıbı Node ile `goymen-ui-quality` içinde. |
| Yerleşik `/code-review`, `/security-review`, `/simplify` | Claude Code yerleşik | **Kullan** | Kurulum gerekmez. |
| Playwright MCP | Apache-2.0 (Microsoft) | Sonra (ayrı karar) | README'si "güvenlik sınırı değildir" diyor; CLI + skill yolunu öneriyor. |
| web-artifacts-builder | Apache-2.0 | **Kullanma** | React 18 + Tailwind 3 + shadcn; repo'nun CSS token yaklaşımını bozar. |
| theme-factory | Apache-2.0 | Kullanma | Hazır paletler token sistemiyle yarışır. |
| brand-guidelines | Apache-2.0 | Kullanma (yalnız şablon fikri) | Anthropic'in kendi markası. |
| canvas-design, algorithmic-art | Apache-2.0 | Kullanma (ERP için) | Afiş/sanat çıktısı; Creative Cinematic sunumlarında ayrıca düşünülebilir. |
| mcp-builder | Apache-2.0 | Kullanma | Tasarım dışı; AI'ya ham SQL yasağı (AGENTS.md). |
| doc-coauthoring | **lisans dosyası yok** | Kopyalama | |
| `claude-security` plugin | **Proprietary** | Kopyalama | |

Önemli teknik bulgular:

- **Bulut oturumları:** `.claude/` altına commit edilen skill/rule/agent dosyaları klondan yüklenir. Repo `settings.json`'undaki marketplace'ler bulut oturumunda eklenmez; plugin'ler kullanıcı başına claude.ai'da etkinleştirilir. → **Sıfır kurulumlu tek yol `.claude/` altına dosya commit etmektir.**
- **AGENTS.md uyarısı:** Claude Code `AGENTS.md`'yi yalnız `CLAUDE.md`, `.claude/CLAUDE.md` veya `CLAUDE.local.md` **yoksa** okur. Repo'da `CLAUDE.md` yok; **eklenmemeli** (eklenirse ilk satırı `@AGENTS.md` olmalı). Kullanıcının "mevcut CLAUDE.md dosyalarını koru" isteği bu nedenle "AGENTS.md'yi koru" olarak uygulanır.
- `.claude/rules/*.md` gerçek bir özellik: yalnız `paths` frontmatter alanını okur; eşleşen dosya okunduğunda/düzenlendiğinde yüklenir.
- Skill sıkıştırmadan sonra yalnız **ilk ~5.000 token** korunur → öncelik ve kesin kurallar SKILL.md'nin başında olmalı. SKILL.md < 500 satır.
- İki farklı skill arasında yükleyicinin içerik önceliği yok; öncelik **ifadeyle** kurulur. frontend-design'ın kendi cümlesi: *"Where the brief pins down a visual direction, follow it exactly — the brief's own words always win."*

## 2. frontend-design ile Göymen kurallarının birleşimi

| Katman | Sahip olduğu | İçermemesi gereken |
|---|---|---|
| `docs/ui/UI_DESIGN_SYSTEM.md` (+ `tokens.css`) | Bağlayıcı tasarım sistemi: token değerleri ve kurallar (insan + tüm ajanlar için tek bağlayıcı kaynak) | Ajan talimatı |
| `docs/ui/premium-glass/**` | Araştırma, gerekçe, deneysel standart (bağlayıcı değil; U-3) | Ajan talimatı |
| `.claude/skills/goymen-premium-glass/` | Taslak brief (ayrı onaydan sonra; bağlayıcı kaynak `UI_DESIGN_SYSTEM.md`): öncelik, kesin kurallar, cam bütçesi, profil seçimi, kontrol listesine bağlantı | Token tablosu kopyası |
| `.claude/skills/frontend-design/` (değiştirilmemiş) | Genel süreç, kalite tabanı, öz-eleştiri | Projeye özgü değer |
| `.claude/rules/frontend-styles.md` (`paths` ile) | 5–10 mekanik kural (ham hex yok, token'dan oku, cam tabloda yok) | Uzun prosedür |
| `.claude/agents/design-reviewer.md` (isteğe bağlı) | Salt okuma görsel/a11y review; iki skill'i `skills:` ile önceden yükler | Düzenleme aracı |
| Test/lint | "Her zaman" geçerli kurallar (ham hex baseline'ı, kontrast) | — |

frontend-design'ın **"take aesthetic risk"** ilkesi yalnız kullanıcının onayladığı vitrin yüzeylerinde (yönetici ekranı, Creative Cinematic) geçerlidir; standart liste/form/detay ekranlarında Göymen brief'i kazanır. Bu, proje skill'inde açıkça yazılır.

## 3. Planlanan Göymen skill'leri (taslaklar `skills-taslak/` altında; etkin değil)

| Skill | Ne zaman tetiklenir | İçerik | Bağlantı verdiği kaynak |
|---|---|---|---|
| `goymen-premium-glass` | Her UI/CSS/düzen/renk/tipografi/hareket işi | Öncelik bildirimi, 12 kesin kural, profil ve cam seviyesi seçimi, bileşen tarifine yönlendirme | `05_TASARIM_SISTEMI.md`, `06_BILESEN_STANDARTLARI.md`, `src/ui/tokens.css` |
| `goymen-data-intelligence` | KPI, grafik, pano, rapor ekranı | KPI ekleme kontrol listesi (kaynak uç nokta, yetki, birim, `FormulaId`, drill-down, boş/yetkisiz durum), grafik türü seçimi, sahte veri yasağı | `07_DATA_INTELLIGENCE.md`, mevcut `dataviz` yaklaşımı |
| `goymen-ui-quality` | Görsel değişiklik sonrası, PR öncesi | Node Playwright ekran görüntüsü (1440/1024/390), axe taraması, klavye turu, azaltılmış hareket/şeffaflık kontrolü, performans ölçümü, kanıtın PR'a yazılması | `09_DESIGN_LAB_VE_KALITE.md`, mevcut `frontend-screen-states` skill'i |

Mevcut repo skill'leri (`frontend-screen-states` vb.) **korunur**; yeni skill'ler onlara bağlantı verir, tekrar etmez.

## 4. Önerilen dosya yerleşimi (onaydan sonra, ayrı governance PR'ı)

```
AGENTS.md                                    # bu PR'da değişmez; ileride 1 satırlık öneri ayrı governance kararıdır
docs/ui/UI_DESIGN_SYSTEM.md                  # bağlayıcı tasarım sistemi (değişmez; tokens.css ile)
docs/ui/premium-glass/**                     # araştırma + deneysel standart (bağlayıcı değil)
.claude/rules/frontend-styles.md             # paths: src/frontend/goymen-erp-web/src/**/*.{css,ts,tsx}
.claude/skills/goymen-premium-glass/SKILL.md
.claude/skills/goymen-data-intelligence/SKILL.md
.claude/skills/goymen-ui-quality/SKILL.md
.claude/skills/frontend-design/{SKILL.md,LICENSE.txt}   # değiştirilmemiş, upstream commit sabit
.claude/agents/design-reviewer.md            # isteğe bağlı
```

`.claude/settings.json` **değişmez** (plugin/hook etkinleştirmesi gerekmez) → Sinan'ın #1189 onayı gerekmez; yine de iki bağımsız review gerekir.

## 5. Amaç: model eğitimi değil

Skills ve kurallar yalnız oturum bağlamına okunan talimat/başvuru dosyalarıdır; hiçbir veri model eğitimine gönderilmez. Lisanslı üçüncü taraf kod (ör. CodeXR) bu dosyalara **kopyalanmaz** (bkz. `02_CODEXR_ANALIZI_VE_LISANS.md`).
