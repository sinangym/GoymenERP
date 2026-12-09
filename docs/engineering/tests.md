# Backend testleri: adlar, gruplar, ilişkisel envanter

Ajan karşılığı: [`.claude/skills/test-naming-and-groups/SKILL.md`](../../.claude/skills/test-naming-and-groups/SKILL.md).

## CI testleri nasıl koşar?

CI `dotnet test`'i serbest koşmaz. `tools/verify_backend_test_groups.py` testleri üç gruba ayırır (`architecture`,
`api`, `modules`); `tools/verify_rcsi_relational_acceptance.py` gerçek SQL Server testlerini A/B/C parçalarına ve
RCSI işine dağıtır. İkisi de her testi keşfeder, commit'e bağlar ve beklenmeyen her şeyde kapalı kalır (fail-closed).
Bu yüzden test adı ve envanter kuralları sıkıdır.

## Kurallar

1. **Sınıf ve metot adları yalnız ASCII.** C# derleyicisi `Ö`, `ş`, `ı` kabul eder ama doğrulayıcı
   `GoymenERP\.[A-Za-z0-9_.+\`]+` ister. Türkçe; `InlineData` argümanlarında, assertion mesajlarında ve yorumlarda kalır.
2. Ad biçimi: davranışı ve kanıtı söyleyen İngilizce snake case cümle, ör.
   `A_request_decision_is_one_save_the_maker_cannot_decide_and_the_checks_hold_the_facts`. Eski dosyalarda
   `Subject_Condition_Result` biçimi; bulunduğunuz dosyaya uyun.
3. Büyük test sınıfları dilim başına `partial` dosyalara bölünür (`PurchasingServiceTests.RequestSource.cs`).
4. Gerçek SQL testleri `tests/GoymenERP.Api.IntegrationTests/` içinde, adı modül adıyla başlayıp
   `SqlServerRelationalAcceptanceTests` ile biten sınıflardadır; önek, envanter dosyasını belirler.

## Yeni ilişkisel (SQL) test

1. FQN'i `tools/relational_inventory/<modül>.txt` dosyasına **sıralı** ekleyin (theory satırı:
   `<ad>  x<n>  # <neden>`). Sıra kontrolü:

   ```bash
   grep -v '^#' tools/relational_inventory/<modül>.txt | grep -v '^$' | sed 's/  x[0-9].*//' | LC_ALL=C sort -c && echo sorted
   ```
2. Envanter dosyasının parmak izini mimari guard'da yenileyin
   ([`generated-files-and-pins.md`](generated-files-and-pins.md)).
3. Envanterde olup keşfedilmeyen (veya tersi) test parçayı kırar; çalışmayan bir test için satır eklemeyin.

## Yeni test projesi

`tools/verify_backend_test_groups.py` içinde `GROUP_PROJECTS`, `TEST_PROJECT_COUNT` ve `SOLUTION_PROJECT_COUNT`
güncellenir, `.slnx`'e eklenir ve doğrulayıcı testleri koşulur. Bu dosya ve testi mimari guard'da parmak iziyle
sabitlendiği için aynı PR'da parmak izleri de yenilenir. Bu bir `tools/` değişikliğidir; kalite kapısının anlamını
değiştiriyorsa K3'tür.

## Yerel komutlar

```bash
python3 -I -S -B -m unittest discover -s tests/backend_test_group_verifier -p "test_*.py"
python3 -I -S -B -m unittest discover -s tests/rcsi_relational_acceptance_verifier -p "test_*.py"
# .NET 10 ve test SQL Server ile; bağlantı yalnız GOYMEN_ERP_TEST_SQLSERVER_CONNECTION değişkeninden okunur:
dotnet test tests/GoymenERP.Api.IntegrationTests/GoymenERP.Api.IntegrationTests.csproj --configuration Release \
  --filter "FullyQualifiedName~PurchasingSqlServerRelationalAcceptanceTests"
```

Hızlı yerel ön kontrol: `python3 tools/pre_push_check.py` (CI kanıtı yerine geçmez).

`tools/ci/local_check.py` (yerel CI profilleri) ve testi `tests/local_ci/` iş akışı dosyalarını okumak için PyYAML
ister; bu yüzden `-S` olmadan koşulur (`python3 -m pip install pyyaml`, sonra
`python3 -m unittest discover -s tests/local_ci -p "test_*.py"`). Bu testler GitHub CI'da koşmaz; `ci.yml` değişince
yerelde güncel tutulmalıdır.
