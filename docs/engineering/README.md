# Mühendislik rehberleri

İnsan mühendisler için konu rehberleri. Giriş: [`docs/CONTRIBUTING.md`](../CONTRIBUTING.md). Kurallar yeni değildir;
`AGENTS.md`, karar dosyaları, testler ve `.claude/skills/*/SKILL.md` içindeki mevcut kuralların açıklamasıdır.

| Rehber | Konu | Ajan skill'i |
|---|---|---|
| [`critical-command.md`](critical-command.md) | Para/stok/onay yazan komutun iskeleti, read port, participant | `k3-command-skeleton` |
| [`migrations.md`](migrations.md) | EF Core migration, forward-fix Down, gerçek SQL testi | `ef-migration-forward-fix` |
| [`permissions.md`](permissions.md) | İzin adı ve kabuk yeteneği kaydı; grant insan kapısı | `permission-capability-registration` |
| [`tests.md`](tests.md) | Test adları, CI test grupları, ilişkisel envanter | `test-naming-and-groups` |
| [`generated-files-and-pins.md`](generated-files-and-pins.md) | OpenAPI, mimari guard, recovery envanteri, `main` resync | `openapi-regenerate`, `architecture-guard-repin`, `recovery-inventory-repin`, `main-merge-resync` |
| [`frontend-screens.md`](frontend-screens.md) | Decoder, ekran durumları, komut sonuçları, Vitest | `frontend-screen-states` |
| [`reviews-and-merge.md`](reviews-and-merge.md) | Review imzaları, merge kapısı, karar dosyaları | `review-signatures`, `decision-docs-validation`, `gpt-subagent` |

Bir kural değiştiğinde rehber ve skill aynı PR'da güncellenir.
