# 02 — Anthropic resmî araç ekosistemi: katalog, lisanslar, yüzey matrisi (9 Aralık 2026)

> Ajan araştırma çıktısıdır; **karar değildir**. Kaynaklar bu oturumda resmî sayfalardan okundu; hiçbir şey kurulmadı,
> clone edilmedi, çalıştırılmadı. **[D]** Doğrulanmış · **[Ç]** Çıkarım.
> **Erişilemedi:** agentskills.io, privacy.claude.com, academy.claude.com (oturum ağ izni yok);
> support.claude.com/en/articles/7996868 (404); api.github.com bazı istekleri (rate limit; github.com HTML kullanıldı).
> **Kural:** Claude Code'a yüklenen bir Skill/Plugin **otomatik olarak canlı GöymenERP özelliğine dönüşmez** (istem §4).

## 1. Adres doğrulaması

| İstemdeki adres | Durum [D] |
|---|---|
| github.com/anthropics/skills | Aktif; `pushed_at` 2026-12-04; kökte SPDX lisans yok, lisans skill başına |
| github.com/anthropics/knowledge-work-plugins | Aktif; HEAD `ac1fedc8` (2026-12-08); Apache-2.0 |
| github.com/anthropics/claude-code | Aktif; **proprietary** (Commercial Terms); `plugins/` artık yalnız README → `claude-plugins-official` |
| github.com/anthropics/anthropic-cookbook | **`anthropics/claude-cookbooks`** olarak yeniden adlandırılmış görünüyor [Ç]; MIT |
| github.com/anthropics/anthropic-quickstarts | **`anthropics/claude-quickstarts`**'a yönleniyor; MIT |
| github.com/anthropics/claude-agent-sdk-python | Aktif; repo LICENSE MIT **ama** README: kullanım Commercial Terms'e tabi; v0.2.190 |
| github.com/anthropics/claude-agent-sdk-typescript | Aktif; **proprietary**; v0.3.340 |
| modelcontextprotocol.io / github.com/modelcontextprotocol | Aktif; spec MIT, en yeni şema 2026-07-28 |
| agentskills.io | Erişilemedi; `github.com/agentskills/agentskills` Apache-2.0 kod + CC-BY-4.0 doküman, "released as an open standard, originally developed by Anthropic" |
| anthropic.com, claude.com, platform.claude.com | Aktif (docs `platform.claude.com/docs`, Claude Code docs `code.claude.com/docs`) |

**Yeni bulunan resmî araçlar:** `anthropics/claude-plugins-official` (Apache-2.0), **resmî C# SDK** `anthropics/anthropic-sdk-csharp`
(NuGet `Anthropic` 13.18.0, 2026-12-07, Apache-2.0, GA, .NET Standard 2.0+, `IChatClient`), `anthropics/financial-services`
(Apache-2.0; GL Reconciler, Month-End Closer, Statement Auditor, KYC Screener…), **MCP C# SDK** `modelcontextprotocol/csharp-sdk`
(NuGet `ModelContextProtocol`, `.AspNetCore`, `.Extensions.Skills`…, 2.4.1 stabil, Apache-2.0, Microsoft ile ortak bakım).

## 2. `anthropics/skills` kataloğu (19 skill) [D]

Kurulum (Claude Code): `/plugin marketplace add anthropics/skills` → `/plugin install document-skills@anthropic-agent-skills`
(xlsx, docx, pptx, pdf) veya `example-skills@anthropic-agent-skills`. README feragati: "provided for demonstration and
educational purposes only".

| Skill | Ne yapar | Lisans | GöymenERP değerlendirmesi |
|---|---|---|---|
| **xlsx** | Excel/CSV oluşturma, formül, grafik | **Apache-2.0** (2026-11-06'dan beri, commit #2146) | Yönetim/mutabakat Excel'i, satın alma teklif karşılaştırması — geliştirme/analist ortamında hemen; canlıda API Skills ile (ZDR değil — bkz. §4) |
| **docx** | Word oluşturma/düzenleme, tracked changes | **Apache-2.0** | Mutabakat mektubu, teklif, karar dokümanı taslakları |
| **pptx** | PowerPoint oluşturma/düzenleme | **Apache-2.0** | Yönetim sunumu |
| **pdf** | PDF okuma/çıkarma/birleştirme/form | **Apache-2.0** | Geliştirmede faydalı; canlıda belge serbest metni AI-D63 nedeniyle **kapalı** |
| skill-creator | Skill yazma, eval (`evals.json`, with/without karşılaştırma, benchmark) | Apache-2.0 | `goymen-*` iç skill'lerini yazmak ve ölçmek için (P0) |
| mcp-builder | MCP sunucusu tasarım rehberi (Python FastMCP / TS SDK) | Apache-2.0 | Rehber; GöymenERP için uygulama C# MCP SDK ile olur |
| webapp-testing | Python Playwright ile web uygulaması testi | LICENSE.txt okunmadı (Apache [Ç]) | Repo zaten Playwright e2e kullanıyor; düşük ek değer |
| frontend-design | Bilinçli görsel tasarımlı UI | LICENSE.txt okunmadı | Command Center prototipi; tasarım sistemi kurallarıyla sınırlı |
| web-artifacts-builder | claude.ai için React/Tailwind artifact | LICENSE.txt okunmadı | Prototip/demo |
| claude-api | Claude API/SDK referansı | Apache-2.0 | Claude Code ile birlikte gelir; gateway geliştirmede |
| internal-comms | Durum raporu, bülten, olay raporu biçimleri | LICENSE.txt okunmadı | Haftalık yönetim raporu metin şablonu referansı |
| doc-coauthoring | Doküman birlikte yazma | **Lisans belirsiz** (LICENSE.txt yok) | Kullanmadan önce lisans netleşmeli |
| theme-factory, brand-guidelines | Tema / Anthropic marka kimliği | LICENSE.txt okunmadı | brand-guidelines Anthropic markasıdır → **kullanılmaz** |
| algorithmic-art, canvas-design, slack-gif-creator | Yaratıcı | LICENSE.txt okunmadı; `THIRD_PARTY_NOTICES.md` FFmpeg **GPL-3.0** | İlgisiz |
| academy-guide, discernment-nudge | Academy kurs önerisi / doğrulama soruları | Apache-2.0 | Düşük |

## 3. Resmî Claude Code eklentileri (`claude-plugins-official`, Apache-2.0) [D]

Kurulum: `/plugin install <ad>@claude-plugins-official` (resmî marketplace ilk oturumda otomatik eklenir).

| Eklenti | GöymenERP geliştirme değeri |
|---|---|
| **csharp-lsp**, **typescript-lsp** | .NET 10 ve React kod gezinme — yüksek |
| **code-review**, **pr-review-toolkit** | Mevcut "iki bağımsız exact-head review" kapısına **ek** (yerine geçmez) — yüksek |
| **security-guidance**, **claude-security** | AI kodu güvenlik incelemesi; `/security-review` ayrıca **yerleşik komut** |
| **skill-creator**, **plugin-dev**, **mcp-server-dev**, **hookify** | `goymen-*` iç skill'leri, olası GöymenERP MCP sunucusu, kural hook'ları |
| **claude-md-management**, **claude-code-setup** | AGENTS.md/kurallar bakımı (repo CLAUDE.md yerine AGENTS.md kullanıyor) |
| feature-dev, code-simplifier, commit-commands | Opsiyonel; repo kendi süreçlerine sahip |
| **mcp-tunnels** | Özel ağdaki MCP sunucusuna Anthropic tünel — **ZDR değil**, on-prem kuralına aykırı olabilir → kullanılmaz |
| ralph-loop, agent-sdk-dev, playground | Düşük |

Not: Claude Code yerleşik `/security-review`, `/code-review`, `/ultrareview` (bulut sandbox), `/simplify`, `/voice` (dikte)
komutları var. SQL Server için Anthropic yazarlı eklenti **yok** (Microsoft'un `azure-sql-developer` vb. üçüncü taraf).

## 4. Yüzey matrisi (hangi özellik nerede çalışır) [D, aksi belirtilmedikçe]

CC = Claude Code · Cowork · Chat = claude.ai · API = Messages API · SDK = Agent SDK · CMA = Managed Agents · ZDR = sıfır
veri saklama uygunluğu.

| Özellik | CC | Cowork | Chat | API | SDK | CMA | ZDR | GöymenERP canlı için |
|---|---|---|---|---|---|---|---|---|
| Skills | ✔ | ✔ | ✔ | ✔ `container.skills` + code execution; Skills API GA; ≤20/istek | ✔ | ✔ | **Hayır** | Canlıda ancak ZDR'siz kabul edilirse; gerek yok — araçlar yeterli |
| Hazır docx/pptx/xlsx/pdf | ✘ (plugin olarak kurulur) | ✔ [Ç] | ✔ | ✔ `skill_id` | repo ile | [Ç] | Hayır | Rapor dosyası üretimi .NET'te deterministik daha uygun (bkz. 05) |
| Plugins | ✔ | ✔ (LSP/bin hariç) | Kısmi | ✘ | ✔ | ✘ | — | Yalnız geliştirme/analist |
| Subagents | ✔ | ✔ | ✘ | advisor tool | ✔ | ✔ | — | Gerek yok (bkz. 06 §6) |
| Hooks | ✔ | ✔ | ✘ | ✘ | ✔ | permission policies | — | Geliştirme |
| Rules (CLAUDE.md, `.claude/rules`, AGENTS.md) | ✔ | kısmi | ✘ | system prompt | ✔ | system | — | Geliştirme |
| MCP | yerel+uzak | uzak (+yerel masaüstü) | uzak | **MCP connector beta**: yalnız public HTTP, yalnız tools | ✔ | ✔ | **Hayır** | API connector public URL ister → on-prem/VPN ERP'ye **uygun değil** |
| Tool use (custom, strict) | — | — | — | ✔ (Opus/Sonnet 5.5'te forced `tool_choice` 400) | ✔ | ✔ | ✔ | **Ana yol** |
| Structured outputs | — | — | — | ✔ | — | — | ✔ (şema ≤24 saat önbellek) | Plan çıktısı için |
| Prompt caching | iç | iç | iç | ✔ (okuma 0,05×) | iç | ✔ | ✔ | Maliyetin ana kaldıracı |
| Batch API | — | — | — | ✔ %50 | — | ✘ | **Hayır** (29 gün) | Gece raporları ZDR'siz kabul edilirse |
| Files API | — | — | — | ✔ GA | — | ✔ | **Hayır** | Gerek yok |
| Vision/PDF (inline) | ✔ | ✔ | ✔ | ✔ | ✔ | ✔ | ✔ | Belge serbest metni AI-D63 ile kapalı |
| Citations | — | — | — | ✔ (structured outputs ile birlikte 400) | — | — | ✔ | Bilgi tabanı cevaplarında |
| Web search | ✔ | ✔ | ✔ | ✔ $10/1.000; `allowed_callers:["direct"]` ile ZDR | ✔ | ✔ | koşullu | Sistem dışı araştırma (AI-D15) ayrı karar |
| Web fetch | ✔ | ✔ | [Ç] | ✔ ücretsiz | ✔ | ✔ | koşullu | Aynı |
| Code execution | Bash | bulut | ✔ | ✔ 1.550 saat/ay ücretsiz, sonra $0,05/saat | Bash | sandbox | **Hayır** (30 gün) | Kullanılmaz (hesap backend'de) |
| Computer use | — | ✔ | Chrome | ✔ `computer_toolset_20260801` | — | — | ✔ | **Kullanılmaz** (ERP'yi ekran üzerinden sürmek güvenlik ve audit kurallarına aykırı) |
| Streaming | — | — | — | ✔ (C# `IAsyncEnumerable`) | ✔ | SSE | ✔ | Panel/ses |
| Context mgmt (compaction, context editing) | ✔ | — | — | beta | ✔ | ✔ | ✔ (compaction HIPAA hariç) | Uzun sohbet |
| Memory | CLAUDE.md/auto | Projects | ✔ | memory tool (client-side) | ✔ | memory stores | ✔ | Mevcut Work AssistantMemory |
| Agent evaluations | `claude plugin eval`, skill-creator | — | — | eval rehberi | — | Outcomes | — | Mevcut eval runner + AI-D62 seti |
| Managed Agents | — | — | — | ayrı yüzey (beta) | — | ✔ $0,08/session-saat | **Hayır** | Uygun değil (veri Anthropic sandbox'ında; on-prem) |
| Voice | `/voice` dikte | dikte | voice mode | **Yok** | — | — | — | Üçüncü taraf STT/TTS (bkz. 08) |

## 5. Veri saklama, eğitim, yerleşim (AI-D5 için kritik) [D]

- Ticari Şartlar: "Anthropic may not train models on Customer Content from Services." → AI-D5 "eğitimde kullanmama"
  şartını sözleşme düzeyinde karşılar. Sözleşme/DPA ve KVKK değerlendirmesi yine OPEN-020 insan kapısıdır.
- Varsayılan saklama: prompt/çıktı varsayılan saklanmıyor, **istisna**: Covered Models (**Fable/Mythos**) 30 gün zorunlu
  saklama ve Legacy ZDR ile kullanılamaz → GöymenERP için **Opus 5.5 / Sonnet 5.5 / Haiku 5.5** seçilmeli. [Ç]
- Politika ihlali bayraklanan içerik ZDR olsa bile **2 yıla kadar** saklanabilir.
- **ZDR** satış ekibiyle organizasyon bazında açılır; ZDR'li organizasyon **tarayıcıdan API çağıramaz** (zaten GöymenERP
  backend'den çağırır).
- **ZDR kapsamı dışında:** Skills, Files API, Batch, code execution, MCP connector, Managed Agents, message threads,
  dinamik filtreli web araçları. → AI-D5 "saklamama" şartı katı uygulanırsa canlı GöymenERP'de yalnız **Messages API
  + custom tool use + caching + structured outputs + citations** kullanılabilir.
- **Veri yerleşimi:** `inference_geo` yalnız `global` veya `us` (us 1,1× fiyat); **AB/TR seçeneği yok** → KVKK yurt dışı
  aktarım değerlendirmesi gerekir (OPEN-020). Standart ticari saklama gün sayısını veren privacy.claude.com sayfası
  **erişilemedi**.

## 6. Claude for Small Business / Financial Services [D]

- **Claude for Small Business:** Cowork'te çalışan eklenti (`/smb-onboard`), 43 iş akışı, ~37 connector; varsayılanda
  göndermeden/yayınlamadan/ödemeden önce onay bekler; ayrı fiyatı yok, ücretli planlarda (Pro/Team). Analiz: `04_…md`.
- **Claude for Financial Services:** model + uygulama + veri connector'ları (LSEG, FactSet, S&P, Moody's) + uygulama
  desteği paketi, fiyat açıklanmamış; eklenti reposu `anthropics/financial-services` (Apache-2.0). Yatırım bankacılığı
  odaklı; GL Reconciler / Month-End Closer metodoloji referansı olarak `03_…md` ile aynı sınıfta (D).

## 7. Fiyatlar (9 Aralık 2026) [D]

| Kalem | Fiyat |
|---|---|
| Opus 5.5 | $4 / $20 per MTok (cache okuma $0,20) |
| Sonnet 5.5 | $2 / $10 (cache okuma $0,10) |
| Haiku 5.5 | $0,10 / $0,50 (≤100k token istem; cache okuma $0,01) |
| Cache yazma | 5 dk 1,25×, 1 saat 2× |
| Batch | %50 indirim |
| Web search | $10 / 1.000 arama; web fetch ücretsiz |
| Code execution | 1.550 saat/ay ücretsiz, sonra $0,05/saat/konteyner |
| Managed Agents | token + $0,08/session-saat |
| Pro | $20/ay ($17 yıllık) |
| Max / Ultra | $100 / $200 |
| Team | Standard $20 (yıllık) / $25; Premium $100 / $125; en az 2 koltuk |
| Enterprise | $20/koltuk + kullanım API fiyatıyla; en az 20 koltuk |
| **Abonelik API'yi kapsar mı?** | **Genelde hayır** (support 9876003). İstisna: Max/Ultra/Team aylık API kredisi ($100/$200/≤$500); API, Managed Agents ve Agent SDK'da geçer, Claude Code'da geçmez |

## 8. Anthropic yapımı / üçüncü taraf ayrımı

| Anthropic resmî | Üçüncü taraf (bu araştırmada geçen) |
|---|---|
| skills, knowledge-work-plugins (Anthropic klasörleri), claude-plugins-official `/plugins`, claude-code, Agent SDK, C# SDK, claude-cookbooks, claude-quickstarts, financial-services, MCP spec (Anthropic kökenli, topluluk yönetimi) | knowledge-work-plugins'teki 101 partner eklentisi (intuit-quickbooks, netsuite-*, zapier…), claude-plugins-official `/external_plugins`, MCP C# SDK (Microsoft ortak), Emergent, ElevenLabs, CodeXR, Azure/Google/Deepgram ses, LiveKit, Pipecat |
