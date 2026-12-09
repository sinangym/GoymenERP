---
name: goymen-erp-architecture
description: Use before designing a new feature, module interaction, read port, event, KPI aggregate or AI tool in Göymen ERP, or when unsure where code belongs - a map of the modular monolith (src/backend/Modules/*, GoymenERP.Api, BuildingBlocks), module boundaries, CompanyId isolation, outbox/inbox, the AI gateway flow, and which existing project skill to load next. Summary of AGENTS.md and ADRs; those files win on any difference.
---

# Göymen ERP mimari haritası

> **Durum:** Özet/yönlendirme. Bağlayıcı olan `AGENTS.md` "Mimari değişmezler", `docs/adr/**` ve
> `docs/decisions/**`'dır; fark görürsen onlar geçerlidir ve bu skill düzeltilir.

## Yerleşim

| Yer | İçerik |
|---|---|
| `src/backend/Modules/<Module>/` | Domain + Infrastructure; kendi DbContext ve şeması (Accounting, Finance, Inventory, Purchasing, Sales, Manufacturing, Settings, AiKnowledge, …) |
| `src/backend/GoymenERP.Api/` | Endpoint'ler, AI runtime (`Ai/`), kompozisyon |
| `src/backend/BuildingBlocks/` | Ortak yapı taşları (value object, outbox/inbox, audit) |
| `src/frontend/goymen-erp-web/` | React + TypeScript; `src/ui` tasarım sistemi, `src/shell` |
| `contracts/` | OpenAPI, AI katalog/eval, recovery sözleşmeleri |

## Değişmezler (AGENTS.md'den)

- Modül başka modülün tablosuna yazmaz/okumaz; read port veya event kullanır.
- Her kritik kayıtta `CompanyId`; filtre yalnız UI değildir (ADR-002).
- Kritik komut: yetki, expected version, idempotency, correlation/causation, audit → `k3-command-skeleton`.
- Dış etki transactional outbox; tüketici inbox/dedup. Olay bir kez kaydedilir.
- Silme yok: pasif/iptal/ters kayıt.
- Formül/UI/rapor aynı deterministik backend calculator'ı; KPI'lar da (`goymen-data-intelligence`).
- AI: DB/ham SQL yok; ask → plan (güvenilmez) → araç yetki kontrolü → gateway → grounding (`goymen-ai-integration`).

## Sonraki skill

| İş | Skill |
|---|---|
| Migration | `ef-migration-forward-fix` |
| Endpoint/DTO | `openapi-regenerate` |
| Yeni permission | `permission-capability-registration` |
| Store/DbContext bypass | `architecture-guard-repin` |
| backend dosyası değişti | `recovery-inventory-repin` |
| Test adı/grup | `test-naming-and-groups` |
| Ekran | `frontend-screen-states`, `goymen-ui-quality` |
| Karar dosyası | `decision-docs-validation` |
| Güvenlik | `goymen-security-review` |
