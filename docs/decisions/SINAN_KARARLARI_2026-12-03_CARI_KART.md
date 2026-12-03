# Sinan Kararları — 3 Aralık 2026 (Cari kartında Mikro cari kodu ve yurt dışı vergi kimliği)

Bu belge önceki karar dosyalarını silmez; KIM-D72, KIM-D73 ve KIM-D74'ü ekler. KIM-D60 (Mikro cari kodunun kartta
görünmesi), KIM-D65 (yurt dışı cari kimliği: ülke + numara, yer tutucu yok) ve CARI-DEC-004 (VKN/TCKN değişikliğinde
ikinci kişi onayı) geçerli kalır; bu kararlar onların kartta düzenleme yolunu belirler.

**Kaynak:** Sinan, 3 Aralık 2026, Claude oturumunda soru kartıyla (P2-c2; SINAN-CEVAP Issue #1189 yorum 7376170493).
"(Önerilen)" işaretleri soranındır.

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması |
|---|---|---|---|
| 1 | Cari kartındaki "Muhasebe programı (Mikro) cari kodu"nu (KIM-D60) kim düzenleyebilsin? (Kod Mikro'ya aktarımda fişin hangi cariye düşeceğini belirler; şu an yalnız açılış dosyası yazıyor, kartta yalnız görünüyor.) | Ayrı izin, doğrudan (Önerilen) | Yeni "cari entegrasyon kodu düzenle" izni (muhasebe sorumlusuna verilmek üzere). Onaysız ama audit'li ve şirket içinde tekil; aynı kodu başka cari kullanıyorsa reddeder. İzin yalnız kaydedilir; role verilmesi Sinan'da kalır. Seçilmeyenler: "Cari düzenleme izniyle" (iletişim/adres düzenleyen herkes kodu da değiştirebilir), "Ayrı izin + onay" (biri ister, başka biri onaylar), "Kartta düzenlenmesin" (yalnız açılış/toplu dosya). |
| 2 | Yurt dışı cari için ülke + vergi numarası (KIM-D65) kartta nasıl girilsin ve değiştirilsin? | VKN gibi (Önerilen) | Boşken vergi kimliği güncelleme izniyle doğrudan girilir. Kayıtlı numarayı değiştirmek başka birinin onayını ister (CARI-DEC-004'teki VKN/TCKN kuralının yurt dışı karşılığı). Aynı ülke + numara başka caride varsa uyarır. Seçilmeyenler: "Her zaman doğrudan" (onaysız, audit'li), "Kartta düzenlenmesin". |
| 3 | Elle yeni cari açarken (hızlı oluşturma ve cari oluşturma ekranı) yurt dışı vergi kimliği girilebilsin mi? | Evet, VKN yerine seçilsin (Önerilen) | Oluşturma ekranında "Yurt içi VKN/TCKN" veya "Yurt dışı (ülke + numara)" seçilir; ikisi birden girilemez. Aynı ülke + numara başka caride varsa uyarır. Seçilmeyen: "Hayır, sonra karttan". |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| KIM-D72 | Mikro cari kodunun kartta düzenlenmesi | Seçili şirketin cari hesabındaki Mikro cari kodu kartta doğrudan (ikinci kişi onayı olmadan) girilir, değiştirilir veya silinir; her gerçek değişiklik audit'lenir. Bunun için ayrı izin kaydedilir: `counterparty.accounts.integration-code.update`; temel cari düzenleme izni bunu açmaz. Kod şirket içinde tekildir: aynı kod aynı şirketin başka carisinde varsa kayıt reddedilir (409 `integration_code_taken`). İzin yalnız kaydedilir; bir role, persona veya kullanıcıya verilmesi Sinan kararıdır. Uygulama ayrıntısı (geri alınabilir): değer kırpılır, boş değer silme sayılır, en çok 128 karakter, kontrol karakteri içermez. | Cari kartı (C-03), `PUT /api/v1/counterparties/{partyId}/integration-code`, shell kontrol yeteneği `cari.accounts.integration-code.update`, rol/yetki taslağı (kayıtlı, rol önerisi yok) |
| KIM-D73 | Yurt dışı vergi kimliğinin kartta girilmesi ve değiştirilmesi | VKN/TCKN kuralının yurt dışı karşılığıdır. Carinin yurt dışı vergi kimliği yokken ülke + numara, vergi kimliği güncelleme izni ve cari okuma izniyle kartta doğrudan girilir (audit'li). Kayıtlı yurt dışı kimlik bu yolla değiştirilemez veya silinemez (409 `foreign_tax_identity_change_requires_approval`); değişikliği ikinci bir yetkilinin onayını gerektirir. Aynı ülke + numara seçili şirketin başka cari kartında varsa uyarı gösterilir; kayıt engellenmez. Uygulama ayrıntısı (geri alınabilir): audit kaydında numaranın yalnız son dört karakteri okunur; ülke kodu büyük harfe çevrilir. | Cari kartı vergi/kimlik bölümü, `PUT /api/v1/counterparties/{partyId}/foreign-tax-identity`, `POST /api/v1/counterparties/foreign-tax-identity/duplicates`, okuma `foreignDuplicates` |
| KIM-D74 | Elle oluşturmada yurt dışı kimlik | Hızlı oluşturma ve cari oluşturma ekranında "Yurt içi VKN/TCKN" veya "Yurt dışı (ülke + numara)" seçilir; ikisi birden girilemez. Aynı ülke + numara seçili şirketin başka carisinde varsa uyarı gösterilir. | Cari oluşturma ve hızlı oluşturma ekranları, atomik oluşturma komutu |

## Uygulama sırası

- KIM-D72 ve KIM-D73'ün ilk giriş ve uyarı kısmı P2-c2 PR'ında uygulanır.
- KIM-D73'ün kayıtlı yurt dışı kimliği ikinci kişi onayıyla değiştirme yolu ayrı PR'dadır (P2-c3): yeni değişiklik
  talebi tablosu ve migration gerektirir (K3).
- KIM-D74 ayrı PR'dadır (P2-c2b): atomik oluşturma komutunun makbuz ve parmak izi yoluna dokunur (K3).

## Sınırlar

- Yurt dışı kimlik değişikliğini kimin onaylayacağı CARI-DEC-004'teki VKN/TCKN onay izniyle aynı mı olacak, ayrı bir
  izin mi isteyecek, P2-c3 öncesinde Sinan'a sorulacak (`NEEDS-SINAN`); bu belge bunu seçmez.
- Kartta yurt içi VKN/TCKN ile yurt dışı kimliğin birlikte bulunmasını yasaklayan bir kural bu kararlarda yoktur
  (açılış partisi ikisini birlikte kabul eder); KIM-D74'teki "ikisi birden girilemez" yalnız elle oluşturma ekranının
  kuralıdır.
- `counterparty.accounts.integration-code.update` izninin bir role, persona veya kullanıcıya verilmesi, Critical
  işaretlenmesi; deployment, environment, secret, Settings aktivasyonu, production aktivasyonu, `OPEN-*` kapatma ve
  `.claude/settings.json` insan kapıları değişmedi.
