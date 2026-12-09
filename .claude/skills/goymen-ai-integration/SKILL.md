---
name: goymen-ai-integration
description: Use when adding or changing anything in Göymen ERP's AI layer - a READ AI tool (src/backend/GoymenERP.Api/Ai/Tools), the ask service, planner, gateway, composer, external transport/adapter, AiKnowledge sources, eval set (contracts/ai/eval), tool catalog, or when comparing Anthropic vs OpenAI (AI-D62). Checklist that keeps ADR-008 and the single gateway, AI off by default, AI-D64 (no person name or money amount to the cloud), numbers only from tools, one knowledge base and one eval set, and no real API call without a human gate.
---

# Göymen AI entegrasyonu

> **Durum:** `[KARAR]` işaretli satırlar kilitli karardır. Geri kalanı (ör. 2027 sağlayıcı karşılaştırma yöntemi,
> yeni araç önerileri) **ÖNERİ — karar değildir**.

Okunacaklar: `docs/adr/ADR-008-ai-gateway.md`, `docs/features/ERP-000J_AI_GATEWAY_CONTRACT_v1.md`,
`src/backend/GoymenERP.Api/Ai/README.md`, `contracts/ai/README.md`, AI karar dosyaları
(`docs/decisions/SINAN_KARARLARI_2026-1*_AI*.md`, `..._2026-12-06_ACILIS_HAZIRLIK.md` AI-D62–AI-D64).

## Değişmezler

1. `[KARAR]` Tek yol: `IAiGatewayV1.ComposeAsync`. Composer'ı doğrudan çağırma; ikinci/paralel AI altyapısı kurma.
2. `[KARAR]` Varsayılan kapalı: `Ai:Enabled=false`, Production'da `Fake` sağlayıcı kabul edilmez; sağlayıcı, anahtar,
   bütçe, KVKK ve canlı aktivasyon insan kapısıdır. AI canlıda kapalı başlar.
3. `[KARAR]` AI-D64: kişi adı veya para tutarı geçen içerik buluta hiç gitmez; sistem reddeder. Maske yalnız ek
   emniyettir. Maskeli yer tutucuyla (`{{TUTAR_1}}`) tutar bağlamı verme **onaylı değildir**. AI-D64 denetimi dış
   modele yaptırılmaz; yerel ve deterministik kalır.
4. `[KARAR]` Sayılar yalnız araçlardan: metindeki her sayı alıntılanan kaynakta harfiyen geçmeli; toplam, fark,
   yuvarlama reddedilir. LLM finansal hesap yapmaz.
5. `[KARAR]` AI DB'ye veya ham SQL'e erişmez; yalnız şemalı READ araçları. Komut/yazma ayrı onay yolundadır.
6. `[KARAR]` Kendi model eğitimi yok (AI-D63). AiKnowledge tek bilgi tabanıdır; release-knowledge/decision-index
   hattı ve grup onayı (AI-D46) dışında ikinci bilgi tabanı açılmaz.
7. Tek değerlendirme seti: `contracts/ai/eval/eval-set-v1.json` (+ şeması). Yeni senaryo buraya eklenir;
   paralel "golden set" dosyası açılmaz.

## Yeni READ aracı kontrol listesi

- [ ] Araç `Ai/Tools/<Module><Name>AiToolV1.cs`; kullanıcı metni `AiToolTextV1`/modül text dosyasında, Türkçe.
- [ ] `contracts/ai/tool-catalog-v1.json` + `AiToolCatalog` kaydı; sürüm.
- [ ] Yetki: aracın permission'ı taze ölçülür; owner READ modülün kendi portundan (başka modül tablosu okunmaz).
- [ ] Sunucu tarafı `CompanyId`; argüman kanonikleştirme; veri sınıfı (AI-D34 d) içerikten belirlenir.
- [ ] Dönen sonuçta kişi adı/tutar varsa bulut rotası reddedilir (AI-D64) — sonucu da tara, yalnız soruyu değil.
- [ ] Eval setine olumlu + ret senaryosu; `AiEvalRunner` sahte composer ile yeşil.
- [ ] OpenAPI değiştiyse `openapi-regenerate`; yeni permission için `permission-capability-registration`.
- [ ] Gerçek API çağrısı, anahtar veya dış ağ yok; testler `NoEgressAiExternalTransport` ile.

## Dış taşıyıcı / adapter

- `Ai/External/*` mevcut adapter'dır; resmî SDK'ya geçiş yalnız karşılaştırma notu + ayrı onayla. Bağımlılık
  eklemek ayrı onay ister.
- Sağlayıcı karşılaştırması (AI-D62, Şubat 2027): aynı eval seti, aynı araçlar, sahte veriyle; maliyet, doğruluk,
  ret davranışı ve gecikme kaydedilir. Canlı anahtar ve bütçe insan kapısıdır.
- MCP sunucusu, Agent SDK ve üçüncü taraf eklenti canlıya bağlanmaz.
