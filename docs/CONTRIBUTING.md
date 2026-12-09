# Göymen ERP'ye Katkı

Bu rehber, depoya ilk kez katkı veren bir mühendis için yazıldı. Kuralların kaynağı [`AGENTS.md`](../AGENTS.md),
tarihli karar dosyaları ([`docs/decisions/`](decisions/)) ve [`KARAR_SICILI.md`](decisions/KARAR_SICILI.md)'dir. Bu
belge yeni kural koymaz; mevcut kuralları insan okuru için toplar. Çelişkide kaynak belge geçerlidir.

Önce okuyun:

1. [`README.md`](../README.md) — çalıştırma ve test komutları.
2. Kökteki `ARCHITECTURE.md` — modül haritası, katmanlar, şirket izolasyonu, kritik komut (PR #1244 ile eklenir; o
   merge olana kadar [`docs/domain/DOMAIN_MODUL_HARITASI.md`](domain/DOMAIN_MODUL_HARITASI.md) ve [ADR'ler](adr/)).
3. [`docs/GLOSSARY.md`](GLOSSARY.md) — Cari, Tahsis, `SAT-D…`, K3, `DELTA-OK` gibi terimler.

## 1. Değişmeyen sınırlar

`AGENTS.md` "Mimari değişmezler" ve "Yasaklar" bölümleri her değişiklikte geçerlidir. En sık karşılaşılanlar:

- Her kritik kayıtta `CompanyId` vardır; şirket filtresi yalnız UI'da değil, sunucu ve veritabanı sorgusundadır.
- Bir modül başka modülün tablosuna yazmaz (read port, participant veya outbox/inbox kullanılır).
- Para, stok, üretim veya onay yazan komut: yetki, beklenen sürüm, idempotency anahtarı, korelasyon, audit.
- Fiyat, formül ve tolerans ekranda yeniden yazılmaz; aynı backend hesaplayıcısı kullanılır.
- Silme yerine pasif, iptal veya ters kayıt.
- Kodda sabit rol adı, eşik, tolerans veya `CompanyId` olmaz.
- Kod ve teknik adlar İngilizce, kullanıcı metinleri Türkçe ve kaynak dosyasında.
- Secret commit edilmez; `.env.example` yalnız yer tutucu içerir.

**Karara bağlanmamış nokta:** iş politikası (para, stok, üretim, formül, yetki, güvenlik, migration, saklama)
tahminle seçilmez. Soru `NEEDS-SINAN: <soru>` olarak karar issue'suna (bugün Issue #1189) yazılır ve iş sıradaki
dilime geçer. Geri alınabilir teknik/UX ayrıntısı `ASSUMPTION-*` olarak işaretlenebilir.

**İnsan kapıları** her zaman somut ürün sahibi kararı ister: deployment, environment, secret, workflow'ların
Settings → Actions'ta etkinleştirilmesi, grant/rol/Critical, production aktivasyonu ve `OPEN-*` kapatma.

## 2. Dal, commit ve PR

- Dal: kendi şeridinizin önekiyle (`claude/<konu>`, `codex/<konu>` …). `main`'e doğrudan push yapılmaz.
- PR taslak (draft) açılır; `.github/PULL_REQUEST_TEMPLATE.md` kontrol listesi doldurulur.
- PR gövdesi: ilgili karar/spec kimlikleri, CompanyId ve yetki testleri, audit/idempotency/concurrency etkisi,
  UI durumları, migration ve geri alma etkisi, log/metric/trace, testler. Modüller arası bağ varsa
  `Modül bağlantıları:` satırı.
- Yazar kendi PR'ını review etmez.

## 3. Risk sınıfı ve gereken kanıt

| Sınıf | Kapsam | Review | CI |
|---|---|---|---|
| **K3** | DB migration/constraint · para/formül/tolerans · permission/rol · modüller arası sözleşme · `.github/**` · production aktivasyonu | İki bağımsız exact-head review | Merge edilecek head'de taze zorunlu CI yeşil + gerçek SQL/tarayıcı/hata kanıtı. İstisna: `.github/**` kalite kapısı değişikliği CI koşusu olmadan da merge edilebilir; iki review her `runs-on`'un GitHub-hosted olduğunu, self-hosted etiket, secret, environment, cache/Packages veya deploy yüzeyi açılmadığını ve artifact'ın yalnız secret içermeyen ≤ 7 gün CI kanıtı olduğunu doğrular |
| **K1/K2** | Diğer her şey (ekran, bileşen, analiz…) | Bir bağımsız exact-head review | Taze zorunlu CI yeşil |
| **Doküman/governance** | Yalnız `docs/**`, `AGENTS.md`, `.claude/**` | İki bağımsız exact-head review | Gerekmez (`git diff --check` yeter). `docs/decisions/**` veya `docs/backlog/**` değişiyorsa yerel hafif kontroller koşulur ve PR'a yazılır (aynı kontroller `.github/**` adayları için de istenir) |

Ayrıntı ve tren akışı (GOV-D8/GOV-D9): [`engineering/reviews-and-merge.md`](engineering/reviews-and-merge.md).

Kökteki `ARCHITECTURE.md` ve güncel README PR #1244 ile gelir; bu rehberler onlara bağlantı yerine adla atıf yapar.

## 4. Konuya göre rehberler

| Yapacağınız iş | Rehber |
|---|---|
| Para/stok/onay yazan backend komutu, modüller arası port | [`engineering/critical-command.md`](engineering/critical-command.md) |
| EF Core migration | [`engineering/migrations.md`](engineering/migrations.md) |
| Yeni izin veya menü/ekran yeteneği | [`engineering/permissions.md`](engineering/permissions.md) |
| Backend testi, SQL Server kabul testi, test projesi | [`engineering/tests.md`](engineering/tests.md) |
| CI'da "drifted", "fingerprint", OpenAPI farkı; `main` ilerledi | [`engineering/generated-files-and-pins.md`](engineering/generated-files-and-pins.md) |
| React ekranı, decoder, Vitest | [`engineering/frontend-screens.md`](engineering/frontend-screens.md) |
| Karar dosyası, review imzası, merge | [`engineering/reviews-and-merge.md`](engineering/reviews-and-merge.md) |

Bu rehberlerin ajanlar için olan, komut düzeyindeki karşılıkları `.claude/skills/*/SKILL.md` dosyalarıdır. Her
rehber ilgili skill'e, her skill de bu rehbere bağlantı verir; bir kural değişirse ikisi aynı PR'da güncellenir.
