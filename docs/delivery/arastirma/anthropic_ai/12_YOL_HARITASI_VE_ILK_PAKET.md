# 12 — Yol haritası (P0–P6) ve ilk onaylanabilir paket (9 Aralık 2026)

> Ajan araştırma çıktısıdır; **karar değildir**. Canlıya geçiş planı (1 Ocak 2027, YOL-D87) ve AI-D62 takvimi
> (Ocak 2027 soru seti, Şubat 2027 karşılaştırma, AI canlıda kapalı başlar) **değiştirilmez**.

## 1. Öncelik grupları

| Grup | İçerik | Canlıya göre | Bağımlılık |
|---|---|---|---|
| **P0** | Geliştirme araçları: resmî plugin'ler (csharp-lsp, code-review, security-guidance, skill-creator), proje skill'leri (aşağıda), bu araştırma setinin repoya alınması | Canlı öncesi, ERP'ye dokunmaz | Kurulum onayı |
| **P1** | Gerçek Messages API taşıyıcı + iki composer + AI-D64 ön ret + eval koşumu (AI Lab 1–7, 15) | Ocak–Şubat 2027 (AI-D62 ile) | API anahtarı + bütçe (insan kapısı), KVKK değerlendirmesi |
| **P2** | ~10 yeni READ aracı (06 §3), sabah özeti, proaktif kural iskeleti (07 §8) | Canlı sonrası, Şubat–Mart 2027 | P1 ölçümü, rol grant'ları |
| **P3** | PTT ses (Azure tr-TR) + AI Command Center ekranı; rapor anlatısı | Mart–Nisan 2027 | Ses sağlayıcı + KVKK kararı, tasarım kararı |
| **P4** | Taslak genişletme (satın alma talebi, müşteri bilgilendirme), banka eşleşme önerisi | 2027 Q2 | P2 başarı ölçümü |
| **P5** | İç MCP sunucusu (opsiyonel, analist), yönetim rapor paketleri | 2027 Q3 | OPEN-020, AI-D64 kararı |
| **P6** | Muhasebe GöymenERP'ye geçince Finance plugin iş akışlarının TDHP/VUK uyarlaması | Yıl 2 | YOL-D3 değişimi |

## 2. Planlanan proje skill'leri (`.claude/skills/`, geliştirme için) [Ö]

| Skill | İçerik |
|---|---|
| `goymen-ai-integration` | Yeni AI aracı ekleme kontrol listesi (06 §3 standardı), pin, eval, AI-D64 |
| `goymen-finance-ai` | Türkiye uyarlama tablosu (03 §5), finans araçlarında tutar şablonu kuralı |
| `goymen-erp-architecture` | Modül sınırları, AI'ın DB'ye erişmemesi, gateway akışı |
| `goymen-security-review` | 09 tehdit modeli kontrol listesi |

Kaynak: Anthropic `skill-creator` + Finance/SMB plugin'lerinin SKILL.md yapısı (Apache-2.0, atıf ile).

## 3. NEEDS-SINAN listesi

1. AI-D64 altında maskeli yer tutucu (`{{TUTAR_1}}`) ile modele tutar bağlamı verilebilir mi?
2. KVKK yurt dışı aktarım (Anthropic yalnız global/us; Azure bölgesi) — hukuk değerlendirmesi kim, ne zaman?
3. Ses sağlayıcı: Azure Speech (bulut) mı, faster-whisper (yerel GPU) mı?
4. AI Command Center görsel dili: repo'da "glass" tasarım yok ve kaçınılmış; istemdeki "Premium Glass" isteniyor mu?
5. Resmî C# SDK (`Anthropic` NuGet) eklensin mi, yoksa mevcut elle yazılmış adaptör + HttpClient mı?
6. Claude Code plugin'lerinin kurulumu (hangileri, kim için)?
7. İç MCP sunucusu (P5) hiç istenecek mi?
8. Cari mutabakat mektubu özelliği kapsama alınacak mı?
9. Canlıya AI açma eşikleri (doğruluk, gecikme, maliyet tavanı)?
10. Proaktif uyarı eşikleri (vade günü, limit yüzdesi, tolerans) — politika kaydı değerleri.

## 4. İlk onaylanabilir paket (öneri) — "Paket A: Hazırlık, ERP'ye dokunmaz"

| # | İş | Etki | Geri alınabilir |
|---|---|---|---|
| A1 | Bu araştırma setini (`docs/delivery/arastirma/anthropic_ai/`) `claude/charming-davinci-h4531d` dalına commit + draft PR | Yalnız doküman | Evet |
| A2 | Claude Code'a resmî plugin'ler: `csharp-lsp`, `code-review`, `security-guidance`, `skill-creator` (yalnız geliştirme) | Geliştirme ortamı | Evet |
| A3 | 4 proje skill'inin taslağı (`.claude/skills/`) — ayrı PR, governance review'u ile | Geliştirme ortamı | Evet |
| A4 | AI Lab tasarım dokümanı + sentetik golden veri seti spesifikasyonu (ChatGPT şeridiyle) | Doküman | Evet |

Paket A **API anahtarı, satın alma, harici servis bağlantısı, şirket verisi paylaşımı, canlı değişiklik içermez.**
P1 (gerçek API çağrısı) ayrı onay ister: anahtar + bütçe tavanı + KVKK değerlendirmesi.
