# Sinan Kararları — 15 Aralık 2026 (Kasa EK3: virman onayı ayrıntıları)

Bu belge önceki karar dosyalarını silmez; FNS-D220, FNS-D221 ve FNS-D222'yi ekler. FNS-D206–FNS-D219
(`SINAN_KARARLARI_2026-12-14_KASA.md`, `SINAN_KARARLARI_2026-12-15_KASA_EK1.md`, `SINAN_KARARLARI_2026-12-15_KASA_EK2.md`)
aynen geçerlidir.

**Kaynak:** Sinan, 15 Aralık 2026, Claude Code oturumu `session_015Usc2qJqNNq6jssQU5j5zM` kart cevapları. Sorular
FNS-D208 virman dört göz diliminin açık noktalarından doğdu. "(Önerilen)" işareti soranındır; seçenekler açıklamalarıyla
aşağıdadır.

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması |
|---|---|---|---|
| K16 | Virman muhasebe kaydı ne zaman oluşsun? (Virman kaydedilince kasa/banka bakiyesi hemen değişiyor, sonra başka biri onaylıyor veya reddediyor.) | **Kayıtta oluşsun, retde ters (Önerilen)** | Muhasebe kaydı virman kaydedilince oluşur; reddedilirse ret gününe ters muhasebe kaydı yazılır. Kasa tahsilatı reddiyle aynı yöntem; bakiye ile muhasebe hep aynı günü gösterir. (Seçilmeyen: "Onayda oluşsun": Muhasebe kaydı ancak onaydan sonra oluşur; reddedilen virman muhasebeye hiç gitmez. Onay bekleyen günlerde kasa bakiyesi ile muhasebe farklı görünür.) |
| K17 | Döviz bozdurma virmanı (farklı para birimli hesaplar arası) da dört göz onayı beklesin mi? | **Evet, o da onay beklesin (Önerilen)** | FNS-D208 'kasa virmanı' diyor; döviz bozdurma da kaydedenden farklı biri tarafından onaylanır, reddedilirse aynı yöntemle ters kayıt yazılır. Biraz daha iş (kur farkı ters kaydı). (Seçilmeyen: "Hayır, yalnız aynı para birimi": Döviz bozdurma bugünkü gibi tek kişiyle kalır; yalnız aynı para birimli virmanlar onay bekler.) |
| K18 | Bu değişiklikten önce kaydedilmiş eski virmanlar ne olsun? | **Onaylı sayılsın (Önerilen)** | Canlıdan önce test/deneme kayıtları olduğu için eski virmanlar onaylı kabul edilir; Onaylarım'a düşmez. Yeni kurallar yalnız yeni virmanlara uygulanır. (Seçilmeyen: "Onay beklesin": Eski virmanların hepsi Onaylarım'a düşer ve tek tek onaylanır veya reddedilir.) |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| FNS-D220 | Virman muhasebe olayının zamanı (K16) | Virmanın muhasebe olayı bugünkü gibi virman kaydedilince yayımlanır. Virman reddedilirse FNS-D213/D215 ret ters kaydıyla birlikte, ret gününe ters muhasebe olayı yayımlanır (kasa tahsilatı reddiyle aynı yöntem). | Virman, muhasebe olayı |
| FNS-D221 | Döviz bozdurma virmanının onayı (K17) | FNS-D208 dört göz kuralı (kaydeden ≠ onaylayan, ret ters kaydı, FNS-D213/D215/D220) farklı para birimli hesaplar arasındaki döviz bozdurma virmanına da uygulanır. Ters kayıt, ilk kayıttaki tutarları ve kuru aynen ters çevirir; yeni kur veya kur farkı hesabı bu kararla seçilmez (`NEEDS-SINAN` gerekirse ayrıca sorulur). | Virman, döviz bozdurma |
| FNS-D222 | Eski virmanlar (K18) | Bu değişiklikten önce kaydedilmiş virmanlar onaylı sayılır ve Onaylarım'a düşmez; dört göz kuralı yalnız yeni virmanlara uygulanır. | Virman, migration |

## Sınırlar

- Banka tarafındaki kanıt/ekstre eşleşmesinin retten sonraki davranışı ve ret ters kaydının belge numarası bu kartta
  sorulmadı (`NEEDS-SINAN`).
- `finance.cash-transfers.approve` izninin rol ataması insan kapısıdır (grant kartında `NEEDS-SINAN`).
- Grant/rol ataması, deployment, environment, secret, Settings etkinleştirme, Critical, production, `OPEN-*` kapatma ve
  `.claude/settings.json` insan kapıları aynen sürer.
