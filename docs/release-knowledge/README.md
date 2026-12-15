# Yayındaki sürümün davranış bilgisi (WP-A4, DALGA_PLANI_v2 A.4 (3))

Bu klasör, yapay zekâ bilgi tabanının **üçüncü kaynağının** girdisidir: yayımlanmış sürüme bağlı kullanım notları.
Her not bir dosyadır (`RK-*.md`). Üretici `tools/generate_ai_release_knowledge.py` notları okur ve
`contracts/ai/release-knowledge-v1.json` paketini yazar; paket API'nin yayın çıktısına girer.

Kurallar:

- Bir not pakete yalnız `durum: yayinda` ise **ve** her `kanit:` satırındaki dosya bu ağaçta varsa ve verilen ifadeyi
  içeriyorsa girer. Henüz uygulanmamış özellik (`durum: uygulanmadi`) ya da kanıtı bulunamayan not pakete metniyle
  girmez; yalnız kimliği ve dışlanma nedeni listelenir. Böylece araç uygulanmamış bir özelliği anlatamaz.
- `yetki:` satırı notun gösterilebilmesi için kullanıcının sahip olması gereken izinleri sayar (`-` = ek izin yok);
  her izin `ErpPermissions` içinde kayıtlı olmalıdır. Araç notu yalnız bu izinlerin hepsine sahip kullanıcıya döndürür.
- Kişi adları ve iletişim/kimlik bilgileri üretimde maskelenir (plan D2, AI-D36); bulut uygunluğu içerik ve veri
  sınıfından türetilir (AI-D34 d).
- Paket, araçta kullanılmadan önce `ai.knowledge.approve` iznine sahip bir kişinin onayını ister (AI-D32 "onaylı
  kaynak"); izin hiçbir role verilmez.

## Yeni ekran ve uç nokta kapısı (AI-D86)

Yeni ekran veya uç nokta ekleyen her PR, `KAPSAM.csv`'ye bir satır yazar. Ekran: `*Page`/`*Pages` `.tsx`/`.jsx` dosyası
(harf büyüklüğü fark etmez) ya da bir rota dosyasının (`*Routes.tsx`/`*Routes.ts`, kabuktaki `router.tsx`) göreli
yolla (`./X`, `../klasör/X`, `./X.tsx`, `./klasör` → `index.tsx`) içe aktardığı, yeniden dışa aktardığı
(`export … from`) ya da tembel yüklediği (`lazy(() => import('./X'))`) `.tsx`/`.jsx` modülü; `import type`/`export type`
sayılmaz. Bir sayfanın içine gömülen panel o ekranın parçasıdır; çağırdığı yeni uç nokta yine satır ister.
Bilinen sınırlar (ASSUMPTION-AID86-1 kapsamında, review tamamlar): rota dosyasının içe aktardığı yardımcı bileşenler de
(ör. `StateBlock`, `CapabilityRoute`) ekran sayılır, bu fazla sayımdır ve satır ister; takma adlı (`@/…`) yollar,
rota dosyası dışından yapılan tembel yüklemeler, araya giren ara modüller (barrel), yorumlu ya da
ters tırnaklı dinamik import (`import(/* … */ './X')`, `` import(`./X`) ``), `.js` uzantılı import, yan etki importu
(`import './X'`) ve tekil `*Route.tsx` dosyaları taranmaz. #1430 review'una göre bugün bu biçimlerle gelen bir ekran
yoktur (mevcut `*Route.tsx` dosyaları sarmalayıcı ya da sabittir). Bu yollarla gelen yeni ekranı review yakalar.
Uç nokta: OpenAPI sözleşmesindeki her işlem (sekiz HTTP metodu; tanınmayan anahtar hata verir). Satır:
`tur,anahtar,not_kimligi,arac`. `tur` `ekran` ya da `uc-nokta`dır; `anahtar` ekran için `src/frontend/goymen-erp-web/src`
altındaki yol, uç nokta için `<METOT> <yol>`dur (`--print-inventory` çıktısındaki biçim). `not_kimligi` bu klasördeki
bir `RK-*.md` notudur; `arac` `contracts/ai/tool-catalog-v1.json` içindeki bir `toolId` ya da bilerek araçsızsa `-`'dir.
`tools/check_ai_knowledge_coverage.py` CI'da çalışır; satırı olmayan yeni öğe ve artık var olmayan öğenin satırı PR'ı
kırmızı yapar. Araç satırın gösterdiği notun var olduğunu denetler; notun yeni öğeyi gerçekten anlatıp anlatmadığını
ve kataloğun güncelliğini PR review'u doğrular (ASSUMPTION-AID86-1, geri alınabilir uygulama ayrıntısı).

CI bağlantısı `ci.yml`'de ayrı bir adım olarak görünmez: "AI knowledge base integrity preflight" adımının koştuğu
`tests/ai_decision_index` içindeki `test_ai_d86_knowledge_gate.py`, `load_tests` ile `tests/ai_release_knowledge` ve
`tests/ai_knowledge_coverage` gruplarını aynı adıma ekler (iş gövdeleri sabitlendiği için `ci.yml` değişmedi). `KAPSAM_TABANI.txt` AI-D86'dan önce var olan öğelerin donmuş listesidir ve özeti araçta sabitlenmiştir;
yeni öğe tabana değil `KAPSAM.csv`'ye yazılır.

Biçim:

```
---
kimlik: RK-<ALAN>-<KONU>
baslik: <Türkçe başlık>
durum: yayinda | uygulanmadi
yetki: - | <izin>[, <izin>...]
kanit: <depo yolu> | <dosyada geçen ifade>
---
<Türkçe kullanım notu; yalnız bu sürümde var olan davranış>
```
