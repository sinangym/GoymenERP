# 09 — Güvenlik, yetki ve onay seviyeleri (9 Aralık 2026)

> Ajan araştırma çıktısıdır; **karar değildir**. Mevcut DEC-AI-002/003/005, ADR-008, AI-D5/D63/D64 kurallarını
> **değiştirmez**; istemdeki Seviye 0–4 modelini mevcut kurallara eşler. **[D]** Doğrulanmış · **[Ç]** Çıkarım · **[Ö]** Öneri.

## 1. Onay seviyeleri ↔ mevcut kurallar

| Seviye | Tanım (istem) | Mevcut karşılık [D] | Örnek | Kim onaylar |
|---|---|---|---|---|
| 0 | Bilgi / açıklama, veri yok | Bilgi tabanı (`decision-index-v1.json`), ekran yardımı | "Bu ekran ne işe yarar?" | — |
| 1 | Yetkili veri okuma + özet | READ araçları (DEC-AI-002), kullanıcı yetkisiyle | "Vadesi geçen alacaklar" | — (yetki kontrolü) |
| 2 | Taslak / öneri, sistemde etkisi yok | Taslak servisleri (`record-emails/preview`, `document-drafts`) | E-posta taslağı, eşleşme önerisi | Kullanıcı kullanır/atar |
| 3 | Kayıt değiştiren işlem önerisi | Preview (15 dk) → approve → (second-approve) → execute, `ai:<previewId>` idempotency (DEC-AI-003) | İş görevi oluşturma (3 Work komutu) | Kullanıcı + gerekirse ikinci kişi; **AI kendi önerisini onaylayamaz** |
| 4 | Kritik / geri dönüşsüz | `AiCommandClosedListV1`: ödeme, onay kararı, dönem kapanışı, rol/yetki, politika | Ödeme, fiyat onayı | **AI'ya kapalı** — yalnız normal ERP ekranından insan |

Kurallar [D]: sesli talimat tek başına onay değildir (Seviye 3 onayı ekranda tıklama + gerekirse parola); AI'ın
hazırladığı önizlemeyi aynı AI oturumu onaylayamaz; önizleme süresi dolarsa yeniden hazırlanır.

## 2. Yetki katmanları

| Katman | Uygulama |
|---|---|
| Kimlik | Sunucu `CompanyContext` + aktör; DTO/prompt'tan kimlik alınmaz (ADR-008) |
| Rol (RBAC) | `ai.panel.use`, araç izinleri; grant/rol **insan kapısı** (izinler kayıtlı, atanmamış) |
| Öznitelik (ABAC) | Saha/lokasyon/iş merkezi kapsamı sahip modül portunda |
| Kayıt | Satır filtresi sahip modülde; AI ayrı sorgu yolu açmaz |
| Alan | Allowlist + veri sınıfı; Confidential/kişisel alanlar buluta gitmez (AI-D64) |
| Araç | Allowlist (`Ai:AllowedTools`, şu an boş), pin (SHA-256), değişince yeniden onay |
| Bütçe | Kullanıcı/şirket bütçe defteri, rezervasyon → kapanış |

## 3. Veri koruma (KVKK) ve saklama

| Konu | Durum / öneri |
|---|---|
| Buluta giden veri | Yalnız soru metni + araç kartları + tutarsız/kişisiz araç sonuçları (AI-D64) [D] |
| Kişisel veri | Kişi adı algılanırsa ret (AI-D64); serbest metin belge/e-posta kapalı (AI-D63) |
| Yurt dışı aktarım | Anthropic `inference_geo` yalnız global/us [D] → KVKK m.9 yurt dışı aktarım değerlendirmesi gerekir (standart sözleşme / bildirim) → `NEEDS-SINAN` + hukuk |
| Sağlayıcı saklama | Commercial Terms: eğitimde kullanılmaz [D]; ZDR anlaşması varsa Messages API ZDR kapsamında; Skills/Files/Batch/MCP connector/Managed Agents ZDR dışı [D] → canlıda kullanılmaz |
| Ses verisi | Ses kaydı saklanmaz (yalnız düzenlenebilir transkript, kullanıcı onayıyla); Azure Speech veri işleme koşulları ayrıca incelenir (bkz. 08) |
| AI audit saklama | Mevcut audit politikası; prompt/yanıt saklama süresi = saklama politikası (`OPEN-*`, tahminle konmaz) |

## 4. Tehdit modeli

| Tehdit | Önlem |
|---|---|
| Prompt injection (dolaylı: kayıt notu, e-posta, belge, web) | Dış metin güvenilmeyen veri; AI-D63 serbest metni buluta kapatır; araç sonuçları "veri" olarak işaretlenir; model çıktısı yeniden doğrulanır; yazma yalnız önizleme + insan onayı |
| Veri sızdırma (exfiltration) | Model ağ/URL aracı yok; çıktıda bağlantı yalnız ERP kayıt bağlantısı (allowlist); egress yalnız Anthropic uç noktası (`NoEgressAiExternalTransport` varsayılan) |
| Araç kötüye kullanımı | Şemalı araç, strict JSON, oran sınırı, bütçe, kapalı liste, pin |
| Yetki yükseltme | AI, kullanıcının yetkisini aşamaz; servis hesabı yok |
| Hatalı sayı (halüsinasyon) | Grounding validator: sayı yalnız araçtan; tutarlar şablondan |
| Tedarik zinciri (plugin/skill/MCP/NuGet) | Üçüncü taraf kod çalıştırmadan önce lisans + güvenlik incelemesi; plugin'ler yalnız geliştirme ortamında; MCP sunucusu ERP'ye bağlanmaz; NuGet ekleme K3 + recovery envanteri |
| Anahtar sızıntısı | API anahtarı secret store'da (insan kapısı); repo'da yok; kullanıcıya hiç gösterilmez |
| MCP / ajan riskleri | Canlıda MCP ve Agent SDK yok; geliştirme ajanları sentetik veriyle |
| Ses sahteciliği | Ses yalnız okuma/taslak tetikler; onay ekranda |

## 5. Geliştirme ortamı güvenliği (Claude Code)

- Plugin/skill kurulumu öncesi kaynak + lisans incelemesi; yalnız resmî `anthropics/*` depoları (Apache-2.0).
- `.claude/settings.json` değişikliği Sinan onayı ister (AGENTS.md).
- Gerçek şirket verisi Claude Code/Cowork oturumuna verilmez; test verisi sentetik.
- Small Business plugin'in 35 MCP sunucusu (QuickBooks, Stripe, emergent…) **etkinleştirilmez**.
