# Review, merge ve karar dosyaları

Ajan karşılıkları: [`review-signatures`](../../.claude/skills/review-signatures/SKILL.md) ·
[`decision-docs-validation`](../../.claude/skills/decision-docs-validation/SKILL.md) ·
[`gpt-subagent`](../../.claude/skills/gpt-subagent/SKILL.md).
Kaynak kurallar: [`AGENTS.md`](../../AGENTS.md), [`GOYMEN_ERP_HIZLI_TESLIM_v4.md`](../governance/GOYMEN_ERP_HIZLI_TESLIM_v4.md),
`docs/decisions/SINAN_KARARLARI_2026-10-25_MERGE_YETKISI.md`, GOV-D1…D9 karar dosyaları.

## 1. Review imzası

Review, merge edilecek commit'in kendisine (exact head) bağlanır. İlk satır sabit biçimdedir (40 karakter SHA):

```
K3-REVIEW-A APPROVE <sha>
K3-REVIEW-B APPROVE <sha>
K2-REVIEW APPROVE <sha>          # K1 de aynı biçim
DOCS-REVIEW-1 APPROVE <sha>
DOCS-REVIEW-2 APPROVE <sha>
REVIEW-READY <sha>               # yazar: head'i review için dondurur; review gelene kadar push yok
DELTA-OK <sha>                   # reviewer: onaylanan head'den sonraki farkı onaylar
```

GPT review'u (GOV-D26): iki review isteyen PR'da review'lardan biri (`K3-REVIEW-B` veya `DOCS-REVIEW-2`) GPT
modelinin `.claude/skills/gpt-subagent` ile (`gpt.sh review`, standart brief) yaptığı review olabilir. İlk satır
yukarıdaki sabit biçimdedir; ikinci satır reviewer'ı yazar: `Reviewer: <model> via Codex, effort <effort>, gpt.sh
review <base> <sha>`. Aynı head'deki her GPT review koşusu (`gpt.sh review`) kayda geçer: exit 0 ve 3 review olarak
yazılır (exit 3 yalnız koduyla), 2/4/5/6 PR gövdesinde yalnız koduyla (metinsiz) anılır; exit 3 veya 6 ile biten koşu head başına toplam bir kez, 2/4/5 ile biten sebebi düzeltildikten sonra yeniden koşulabilir; reviewer'ın
yardımcı `gpt.sh run` çağrıları kendi çalışma notudur ve kendi review'unda anılır. K1/K2'de GPT yalnız ek görüştür (`NEEDS-SINAN`).
AI güvenlik bulgusu (AI-D75) hiçbir review'da ayrıntısıyla yazılmaz (`gpt-subagent` 3. adım).

Açık P0/P1 (veya engelleyici P2) varsa `APPROVE` yerine `REQUEST-CHANGES` / `CHANGES`. Gövde: bağımsızlık beyanı,
kapsam, kontrol edilen kararlar, kontroller (CompanyId, yetki, idempotency, audit, eşzamanlılık, migration, OpenAPI ↔
decoder, UI durumları, testler), P0–P3 bulgular `dosya:satır` ile, kanıt (komutlar, CI koşusu).

Yazar ve reviewer ajanları aynı GitHub hesabını kullandığından review, head'e bağlı **COMMENT** review olarak
gönderilir:

```bash
gh api repos/sinangym/GoymenERP/pulls/<n>/reviews -X POST -f event=COMMENT -f commit_id=<sha> -F body=@review.md
```

## 2. Yeni head geldiğinde

- Eski SHA'ya verilen imza yeni head için geçerli değildir.
- K1/K2: reviewer `git diff <REVIEW-READY sha>..<yeni head>` farkını okuyup `DELTA-OK` verir. Fark, REVIEW-READY
  farkının dışındaki bir dosyaya dokunuyorsa ya da GOV-D6/GOV-D7 anlamında mekanik olmayan bir `origin/main`
  merge'ü içeriyorsa delta yetmez; yeni head tam review alır (v4 §1).
- K3: fark **mekanikse** (çakışmasız main merge'ü, yalnız üreticinin yeniden ürettiği dosyalar, aynı assert'li test
  yeniden adlandırma, yorum/doküman) A/B reviewer'lardan biri `DELTA-OK` verir (GOV-D1); mekanik main merge farkı
  için bir bağımsız `DELTA-OK` yeter (GOV-D6). Bütün GOV-D7 koşullarını sağlayan merge'te ayrı `DELTA-OK` aranmaz;
  makine kanıtı makbuza yazılır. İş mantığı, migration, para, yetki, sözleşme veya `.github/**` değişirse iki yeni
  tam review gerekir.
- Doküman PR'ı: iki DOCS review yeni head'i adlandırmalıdır.

**GOV-D7 koşulları** (`docs/decisions/SINAN_KARARLARI_2026-11-14_TREN_GOV_D7.md`) — hepsi sağlanırsa mekanik main
merge'ü için ayrı `DELTA-OK` aranmaz:

- `<head>^1` imzalı head, `<head>^2` `origin/main` (ya da aynı koşulları sağlayan bir önceki yığın PR head'i; yığında
  ön PR squash edildikten sonra `origin/main^{tree}` önceki yığın head'inin ağacına eşitse sıradaki PR yeni CI koşusu
  olmadan, `git merge -s ours origin/main` ile hizalanarak merge edilir ve iki ağaç hash'i makbuza yazılır);
- `git show --remerge-diff <head>` boş ya da yalnız taze üretici çıktısına eşit üretici dosyalarını gösteriyor;
- üretici ve recovery/release testleri exit 0; üretici dosyaları dışında patch-id eşit; zorunlu CI yeşil.

Yeniden üretilen dosyalar merge commit'inin **içinde** olmalıdır (yeniden üretip henüz push edilmemiş merge commit'ine
`git commit --amend`). Ayrı bir re-pin commit'i `^1` zincirini bozar ve GOV-D1/GOV-D6'ya (`DELTA-OK`) düşer. Elle
çakışma çözümü (`src/**`, `tests/**`, migration) her zaman GOV-D1/GOV-D6'dır.

## 3. Merge kapısı

Merge eden kontrol eder: yazar ≠ reviewer'lar; gereken review'lar **bu** head için var; taze zorunlu CI aynı head'de
yeşil (yalnız doküman PR'ında gerekmez); açık P0/P1 yok; yeni davranış testi var; K3'te yalnız kilitli kararlar
uygulanmış, açık politika seçilmemiş. "Yeşil", o head'deki zorunlu koşunun `success` ile bitmesidir; iptal edilen
koşu yeşil değildir.

**Tren akışı (GOV-D8/GOV-D9):** iş PR'ları `main` yerine bir `claude/tren-<n>` dalına girebilir. O durumda iş PR'ının
kendi GitHub CI koşusu aranmaz; review'lar ve tam zorunlu CI tren → `main` PR'ının head'inde bir kez yapılır (GOV-D9
ile iş PR'ının review kapısı da tren head'ine taşınır). Review seviyesi ve sayısı değişmez; `main`'e yalnız yeşil ve
review'lı ağaç girer. GOV-D8'de iş PR'ı tren dalına kendi review kapısı ve yerel hızlı kontrollerle girer; bu kontroller
(build, ilgili birim/mimari testler, üretici exit 0) komut ve exit kodlarıyla makbuza yazılır.

`src/backend/`, migration, kök build-control dosyası veya recovery envanterine dokunan PR'da merge'ten hemen önce
`main` tazelik kontrolü (Faz 0) yapılır; komutlar ve (a)/(b)/(c) kademeleri `AGENTS.md`'dedir.

Squash merge beklenen head ile yapılır:

```bash
gh api -X PUT repos/sinangym/GoymenERP/pulls/<n>/merge -f merge_method=squash -f sha=<beklenen head>
```

Merge sonrası karar issue'suna (bugün Issue #1189; #66 yorum sınırına ulaştı) tek satır makbuz: PR, merge SHA,
review bağlantıları, CI, gerekiyorsa main SHA ve tazelik sonucu.

## 4. Karar dosyaları

Yeni ürün sahibi kararı `docs/decisions/SINAN_KARARLARI_<YYYY-AA-GG>[_<ALAN>][_EK<n>].md` dosyasına yazılır:
başlık, "önceki dosyaları silmez; şu kimlikleri ekler", kaynak (kim, ne zaman, nerede; serbest cevaplar aynen),
soru-cevap tablosu (seçilmeyen seçenekler dahil), kararlar tablosu, sınırlar (karara bağlanmayanlar `NEEDS-SINAN`;
insan kapıları değişmez). Kimlikler alan serisini sürdürür (`SAT-D…`, `ALS-D…` — bkz. [`GLOSSARY.md`](../GLOSSARY.md)).

- Ürün sahibinin vermediği karar yazılmaz. Eski karar dosyası yerinde düzenlenmez; ona atıf yapan yeni EK yazılır.
- `KARAR_SICILI.md` ve `.csv` satırları aynı sırada aynı olmalıdır; sicil hash'i yalnız
  `tests/delivery_backlog_validator/recompute_delivery_backlog_provenance.py` çıktısından güncellenir.
- `docs/decisions/**`, `docs/backlog/**` veya `.github/**` değiştiren PR'da yerel hafif kontroller koşulur ve
  komut, exit code, kaynak commit PR'a yazılır:

  ```bash
  python3 -I -S -B tools/validate_delivery_backlog.py
  python3 -I -S -B -m unittest discover -s tests/delivery_backlog_validator -p "test_*.py"
  python3 -I -S -B tools/validate_dotnet_bootstrap_integrity.py
  python3 -I -S -B -m unittest discover -s tests/dotnet_bootstrap_integrity -p "test_*.py"
  git diff --check origin/main...HEAD
  ```
