# Üretilmiş dosyalar, pin'ler ve `main` ilerlediğinde

Ajan karşılıkları:
[`openapi-regenerate`](../../.claude/skills/openapi-regenerate/SKILL.md) ·
[`recovery-inventory-repin`](../../.claude/skills/recovery-inventory-repin/SKILL.md) ·
[`architecture-guard-repin`](../../.claude/skills/architecture-guard-repin/SKILL.md) ·
[`main-merge-resync`](../../.claude/skills/main-merge-resync/SKILL.md).

## Neden pin var?

Bazı dosyalar ya bir üreticinin çıktısıdır ya da başka dosyaların parmak izini (hash) taşır. Amaç, veritabanını
atlayan yüzeylerin, HTTP sözleşmesinin ve yedekten dönüş envanterinin **gözden geçirilmeden** değişmemesidir. Bir
backend değişikliği bu yüzden birkaç dosyanın yeniden üretilmesini gerektirebilir. Pin'ler **asla elle
birleştirilmez**; her zaman yeniden hesaplanır.

| CI hatası | Pin dosyası | Ne yapılır |
|---|---|---|
| "OpenAPI contract drift" | `contracts/openapi/goymen-erp-v1.json`, `tests/GoymenERP.Api.IntegrationTests/OpenApiContractGenerationTests.cs` | Belgeyi yeniden üret, byte-aynı kopyala, test beklentilerini güncelle |
| "does not match the exact fingerprint. Expected X, found Y" | `tests/GoymenERP.ArchitectureTests/PlatformTenantQueryFilterBypassGuardTests.cs` | Değişen dosyanın parmak izini yenile |
| "Recovery surface inventory" / "Release manifest" drifted, sayı uyuşmazlığı | `tools/generate_recovery_surface_inventory.py`, `contracts/recovery/…schema.json`, `tests/recovery_surface_inventory/`, `tests/release_manifest/` | Gerçek değerleri yazdır, sabitleri güncelle |
| "… authority drifted. Actual: sha256:…" | `src/backend/GoymenERP.Api/Shell/ShellCapabilityRegistryAuthorities.cs` | [`permissions.md`](permissions.md) adım 5 |

## OpenAPI

Belge derleme sırasında üretilir; depodaki kopya üretilen dosyayla **byte byte** aynı olmalıdır. Elle düzenlenmez.

- Yerel .NET 10 varsa: API projesini derleyin, `artifacts/openapi.json` oluşur; kopyalayıp doğrulayın:

  ```bash
  python3 -I -S -B tools/validate_dotnet_bootstrap_integrity.py
  dotnet restore src/backend/GoymenERP.Api/GoymenERP.Api.csproj -noAutoResponse --configfile NuGet.Config
  dotnet build src/backend/GoymenERP.Api/GoymenERP.Api.csproj -noAutoResponse --configuration Release --no-restore
  cp artifacts/openapi.json contracts/openapi/goymen-erp-v1.json
  python3 -I -S -B tools/validate_openapi_contract.py --baseline contracts/openapi/goymen-erp-v1.json --generated artifacts/openapi.json
  ```
- Yerel .NET yoksa: PR'a `openapi:generate` etiketi veya `openapi-generate.yml` iş akışı; çıktı artifact olarak
  indirilir. PR dalı `origin/main`'i zaten içermelidir (yoksa `OPENAPI_BASE_NOT_MERGED`) ve etiketten sonra head
  ilerlememelidir.
- Her yeni/değişen operasyon için `OpenApiContractGenerationTests.cs` listeleri güncellenir (operasyon, başarı şeması,
  şirket gereksinimi, idempotent operasyonlar, problem kodları, bileşen şemaları). Frontend decoder'ı da aynı
  değişiklikle güncellenir.

## Mimari guard parmak izleri

`PlatformTenantQueryFilterBypassGuardTests.cs`; DbContext'leri, SQL'e doğrudan dokunan store'ları,
`*ModuleExtensions.cs`, `migrationBuilder.Sql` kullanan migration'ları, design-time factory'leri, ilişkisel test
envanterlerini ve bazı CI araçlarını (ör. `tools/verify_backend_test_groups.py`) parmak iziyle sabitler. Parmak izi
yerelde .NET olmadan hesaplanır:

```bash
python3 -I .claude/skills/architecture-guard-repin/scripts/guard_fingerprint.py <dosya> [<dosya> …]
```

Eski değer yeni değerle değiştirilir ve üstüne "neden değişti" yorum satırı eklenir. Bir dosyayı guard'ı geçirmek
için izin listesine eklemek K3 review konusudur (şirket izolasyonu); PR'da nedeni yazılır.

## Recovery envanteri

Üretici, commit edilmiş blob'ları okur; kirli çalışma ağacında çalışmayı reddeder. Bu yüzden önce commit edilir,
sonra değerler yazdırılır:

```bash
python3 -I .claude/skills/recovery-inventory-repin/scripts/print_recovery_actuals.py
python3 -I -S -B tools/generate_recovery_surface_inventory.py > /dev/null   # exit 0 = pin'ler tutuyor
```

Yeni migration: üretici, şema (`const`, `minItems`, `maxItems`), recovery testi ve release-manifest testi +1.
Riskli yüzey değişikliği: üreticideki iki `EXPECTED_RISKY_SOURCE_SURFACE_*` sabiti. Re-pin **son** backend
düzenlemesinden sonra yapılır.

## `main` ilerlediğinde

1. `git fetch origin main && git merge origin/main` — review başladıysa rebase değil merge (reviewer
   `<eski head>..<yeni head>` farkını okur).
2. Kod ve doküman çakışmaları normal çözülür. Pin/üretilmiş dosyalarda `main`'in kopyası alınır, yalnız kendi
   yapısal eklemeleriniz (yeni sözlük girdisi, envanter satırı, test beklentisi) yeniden uygulanır; eski hash
   değerleri asla taşınmaz. İlişkisel envanter: satırların birleşimi, yeniden sıralanmış.
3. Merge commit edilir (üreticiler temiz çalışma ağacı ister), sonra sırayla yeniden üretilir: OpenAPI → mimari
   guard → kabuk yetenek kaydı → recovery envanteri (en son).
4. GOV-D7 için yeniden üretilen dosyalar henüz push edilmemiş merge commit'ine `git commit --amend` ile katılır;
   ebeveynler aynı kalır, `<head>^1` imzalı head olarak kalır. Ayrı bir re-pin commit'i GOV-D1/GOV-D6'ya düşer.
5. Review durumu: `DELTA-OK` kuralları ve GOV-D7 koşulları [`reviews-and-merge.md`](reviews-and-merge.md) §2'de.

Merge öncesi `main` tazelik kontrolü (Faz 0) `src/backend/`, migration, kök build-control dosyaları veya recovery
envanterine dokunan PR'larda zorunludur; komutlar `AGENTS.md`'dedir.
