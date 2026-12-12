# 09 — Anthropic geliştirici araçları doğrulaması ve proje skill paketi

> **Durum: doğrulama + ÖNERİ.** Hiçbir eklenti kurulmadı, hiçbir ayar değişmedi. `AGENTS.md` ve mevcut 11 proje
> skill'i korunur. Kanıt: `kanit/claude_tooling.md` (resmî dokümanlar, anthropics depoları, NuGet; 9 Aralık 2026).

## 1. CLAUDE.md gerekli mi? — **Hayır** [D]

- Claude Code `AGENTS.md`'yi doğrudan okur; **ama yalnız çalışma dizininde veya üstünde `CLAUDE.md`, `.claude/CLAUDE.md` ya da `CLAUDE.local.md` yoksa** (memory#agents-md: "By default, Claude reads `AGENTS.md` only when you have no `CLAUDE.md` in your working directory or above it").
- Bu oturum (Claude Code 2.1.340) depodaki `AGENTS.md`'yi proje talimatı olarak yükledi; depoda CLAUDE.md yok.
- **Risk:** biri `@AGENTS.md` içermeyen bir CLAUDE.md (veya kişisel CLAUDE.local.md) eklerse AGENTS.md sessizce yüklenmez.
- **Öneri [Ön]:** CLAUDE.md **eklenmez**. Claude'a özgü not gerekirse tek satırı `@AGENTS.md` olan CLAUDE.md (sembolik bağ değil; Windows klonları) ayrı governance PR'ıyla. Davranışı değiştiren "Project instructions" ayarı depo ayar dosyasından okunmaz (yalnız kullanıcı/managed ayar).

## 2. Onaylı araçlar: mevcut mu, nasıl, etkisi ne?

| Araç | Bu ortamda zaten var mı? [D] | Lisans | Kurulum yolu ve etkisi | Öneri [Ön] |
|---|---|---|---|---|
| frontend-design | Hayır | Apache-2.0 (anthropics/skills) | (a) Kullanıcı düzeyi eklenti: bulut oturumunda yüklenmez. (b) `.claude/skills/frontend-design/` olarak kopya: bulutta da yüklenir; governance PR (2 review) | (b), **ama** `goymen-premium-glass` önceliği yazılı olarak üstte; ayrı PR |
| csharp-lsp | Hayır | Apache-2.0 | Yalnız LSP yapılandırması; `csharp-ls` .NET aracı gerekir. **claude.ai/code bulut oturumlarında dil sunucusu eklentileri başlatılmaz** | Yalnız yerel CLI kullanan geliştiricinin **kullanıcı** düzeyinde; depoya girmez |
| typescript-lsp | Hayır | Apache-2.0 | `typescript-language-server` + `typescript` npm; aynı bulut sınırı | Aynı |
| code-review | **Evet, yerleşik** `/code-review` (efor seviyeleri, `--fix`, `--comment`) | — | Eklenti sürümü CLAUDE.md'yi kontrol eder, AGENTS.md'yi değil | **Kurulmaz** (mükerrer); yerleşik komut kullanılır |
| security-guidance | Hayır | Apache-2.0 | Yalnız hook'lar (oturum başı, istem, düzenleme sonrası, commit/push, stop); `~/.claude/security/`'ye Agent SDK'yı pip ile kurar ve **diff'leri her turda dış modele gönderir**; ortam değişkeniyle kapatılabilir | **Önerilmez** şimdilik: yerleşik `/security-review` (dal diff'i) + `goymen-security-review` skill'i yeterli; hook kurulumu `.claude/settings.json` değişikliği = Sinan #1189 onayı |
| skill-creator | **Evet** (`anthropic-skills:skill-creator`) | Apache-2.0 | Hesap düzeyinde mevcut | Kurulmaz; skill paketini test etmek için kullanılır |
| xlsx / docx / pdf / pptx | **Evet** (`anthropic-skills:*`) | Apache-2.0 (Office skill'leri 6 Kasım 2026'da Apache'ye geçti) | Hesap düzeyinde mevcut | Kurulmaz (iki kez kurma yok) |
| webapp-testing | Hayır | Apache-2.0 | Python Playwright varsayar | Depodaki **Node Playwright**'a uyarlanmış hali `goymen-ui-quality` skill'ine gömülür (Lab'daki `tools/measure.js` aynı deseni kullanır) |
| PR Review Toolkit | Hayır | Apache-2.0 | 1 komut + 6 alt ajan | Mevcut süreçte "bağımsız exact-head review" **karşı ajan** (ör. Codex) ister; aynı modelin alt ajanları bağımsız sayılmaz [Ç]. Yalnız yazar ön-kontrolü olarak yararlı; kurulmaz, yerleşik `/code-review` yeterli |

**Ayar değişikliği:** proje düzeyi eklenti etkinleştirme `.claude/settings.json` → `enabledPlugins` yazar. Bu, AGENTS.md
gereği **Sinan'ın Issue #1189 onayı** ister; bu çalışmada yapılmadı. Bulut oturumlarında proje düzeyi etkin eklentinin
yüklenip yüklenmediği belgelenmemiş [D].

## 3. Proje skill paketi (7) — çakışma analizi

| Skill | Kaynak | Mevcut 11 skill ile ilişki | Çakışmayı önleme |
|---|---|---|---|
| `goymen-premium-glass` | prompt1 Ek A | Yok | Değerleri kopyalamaz; Lab ölçümlerine ve UI kararına işaret eder; **öneri durumunu açıkça yazar** |
| `goymen-data-intelligence` | prompt1 Ek A | `frontend-screen-states` (decoder/durumlar) | Durum/decoder için o skill'e yönlendirir |
| `goymen-ui-quality` | prompt1 Ek A + webapp-testing | `frontend-screen-states` (npm komutları) | Yalnız görsel/a11y/performans kanıtı |
| `goymen-ai-integration` | prompt2 | `permission-capability-registration`, `openapi-regenerate`, `test-naming-and-groups` | Yeni AI aracı kontrol listesi; izin/OpenAPI için o skill'lere yönlendirir |
| `goymen-finance-ai` | prompt2 | `k3-command-skeleton` | Türkiye uyarlaması + "LLM hesap yapmaz"; komut iskeleti için o skill |
| `goymen-erp-architecture` | prompt2 | AGENTS.md, `k3-command-skeleton`, `architecture-guard-repin` | AGENTS.md'yi **tekrar etmez**; yalnız AI/KPI/Lab sınırlarını ve yönlendirmeyi verir |
| `goymen-security-review` | prompt2 | Yerleşik `/security-review` | Göymen'e özgü kontrol listesi (AI-D64, CompanyId, egress); diff taraması yerleşik komutta |

Bağlayıcı olmayan öneriler skill içinde **"ÖNERİ — karar değildir"** diye işaretlenir; skill'ler karar sicilini değiştirmez.
Paket ayrı dalda ve ayrı taslak governance PR'ında; yükleme ve tetikleme testi PR'a yazılır.
