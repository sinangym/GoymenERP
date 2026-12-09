# İzin ve ekran yeteneği kaydı

Ajan karşılığı: [`.claude/skills/permission-capability-registration/SKILL.md`](../../.claude/skills/permission-capability-registration/SKILL.md).

## Kayıt ile yetki vermek ayrıdır

Yeni bir izin **adını kaydetmek** geliştiricinin işidir. O izni bir role, seed'e veya gerçek kullanıcıya **vermek**
ya da Critical işaretlemek insan kapısıdır (`AGENTS.md`). Yalnız tek kullanımlık tarayıcı test yığınlarındaki
`SENTETIK` personalar izni taşıyabilir. İzin/rol değişikliği **K3**'tür.

Kodda rol adı kontrol edilmez; izin kontrol edilir. "Yalnız hazırlayan geri çekebilir" gibi kurallar modülün
servis/domain'inde kalır, izin kataloğunda değil.

## Adımlar

1. `src/backend/BuildingBlocks/GoymenERP.BuildingBlocks/Security/ErpPermissions.cs`: `public const string … =
   "<modül>.<nesne>.<fiil>";` komşularla aynı XML yorum biçiminde ("Registered, not granted", "Company-wide only",
   "Not Critical"); `All` kümesine ve şirket genelindeyse `CompanyWideOnly`'ye. Kullanıcı kararı olmadan `Critical`'a
   eklenmez.
2. Modül manifesti `…Application/Contracts/<M>PermissionManifestV1.cs`: sabit + `Names`.
3. Kayıt testleri (`tests/GoymenERP.Identity.UnitTests/<M>PermissionRegistrationTests.cs`).
4. Kabuk sağlayıcısı `…Infrastructure/Shell/<M>ShellCapabilityProvider.cs`: yetenek bildirimi ve
   `OwnerContractVersion` artırımı (artırılmazsa kayıt revizyonu yanlış olur).
5. `src/backend/GoymenERP.Api/Shell/ShellCapabilityRegistryAuthorities.cs`: kabuk kayıt testleri
   `"… authority drifted. Actual: sha256:…"` yazdırır; sabit yerinde bu değerle değiştirilir. Yerelde .NET yoksa
   değer CI günlüğünden alınır.
6. Frontend: `src/frontend/goymen-erp-web/src/<m>/capabilities.ts` ve testi; yeni **rota** eklendiyse
   `src/shell/<m>MountDrift.test.ts`; ekran kapısı `hasCapability(shell, …)`.
7. Tarayıcı paketi gerekiyorsa `infra/browser-suites/<paket>.override.yml` içinde yalnız `SENTETIK` personaya.
8. Modül README izin tablosu. Persona → grant satırı yalnız ürün sahibi kararından yazılır; karar yoksa
   `NEEDS-SINAN` ve izin "yalnız kayıtlı" kalır.
9. Yeniden üretim: recovery envanteri, endpoint kullanıyorsa OpenAPI
   ([`generated-files-and-pins.md`](generated-files-and-pins.md)).
