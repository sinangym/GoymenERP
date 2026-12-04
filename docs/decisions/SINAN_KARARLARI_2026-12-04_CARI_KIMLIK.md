# Sinan Kararları — 4 Aralık 2026 (Cari vergi kimliği: ülkeye numara ekleme, tek kimlik türü, onaylı değişim kapsamı, açılış dosyasında yer tutucu)

Bu belge önceki karar dosyalarını silmez; KIM-D78, KIM-D79, KIM-D80 ve KIM-D81'i ekler. KIM-D65, KIM-D73, KIM-D74,
KIM-D76, KIM-D77 ve CARI-DEC-004 geçerli kalır; bu kararlar onların uygulama ayrıntılarını netleştirir.

KIM-D79, `SINAN_KARARLARI_2026-12-03_CARI_KART.md` "Sınırlar" bölümündeki "Kartta yurt içi VKN/TCKN ile yurt dışı
kimliğin birlikte bulunmasını yasaklayan bir kural bu kararlarda yoktur (açılış partisi ikisini birlikte kabul eder)"
notunun yerine geçer. O dosya değiştirilmez.

**Kaynak:** Sinan, 4 Aralık 2026, Claude oturumunda (`session_015Usc2q8jAFkcFZYEt8FyHS`, P2-c2 / PR #1215) düz metin
sorulara numarayla verdiği cevap. Sorular Issue #1189'a da `NEEDS-SINAN` olarak yazılmıştı (yorum 7401642515).
"(önerim)" işaretleri soranındır. Cevap metni aynen:

> 1-A (önerim): Doğrudan ve kayıtlı (audit'li). İlk giriş sayılır, çünkü hiçbir değeri değiştirmez; şu anki davranış bu.
> 2-A (önerim): Hayır, ikisinden biri. Fatura ve mükerrer kontrolü tek kimliğe bakar.
> 3-A (önerim): Değiştir ve kaldır, ikisinde de gerekçe zorunlu. Hazırlayan onaylayamaz.
> 4-A (önerim): Boş say ve uyarı ver. Satır yalnız ülkeyle aktarılır.

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması |
|---|---|---|---|
| 1 | Yurt dışı caride yalnız ülke kayıtlıyken sonradan numara eklemek nasıl olsun? | A (önerim) | Doğrudan ve kayıtlı (audit'li). İlk giriş sayılır, çünkü hiçbir değeri değiştirmez; şu anki davranış bu. Seçilmeyen: "B: İkinci kişi onayıyla." |
| 2 | Bir cari hem Türk VKN/TCKN hem yurt dışı kimlik taşıyabilir mi? | A (önerim) | Hayır, ikisinden biri. Fatura ve mükerrer kontrolü tek kimliğe bakar. Seçilmeyen: "B: İkisi birlikte olabilir. Hangisinin kullanılacağı için ek kural gerekir." |
| 3 | Kayıtlı yurt dışı kimliğin onaylı değişim akışının kapsamı ne olsun? | A (önerim) | Değiştir ve kaldır, ikisinde de gerekçe zorunlu. Hazırlayan onaylayamaz. Seçilmeyenler: "B: Yalnız değiştir, gerekçeyle." · "C: A'ya ek olarak dayanak belge zorunlu. Belge saklama gerekir, dilim büyür." |
| 4 | Cari açılış dosyasında yer tutucu yabancı numara (ör. 1111111111) ne olsun? | A (önerim) | Boş say ve uyarı ver. Satır yalnız ülkeyle aktarılır. Seçilmeyen: "B: Satırı engelle. Şu anki davranış bu." |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| KIM-D78 | Kayıtlı tek başına ülkeye numara eklemek (KIM-D73 ve KIM-D77'yi netleştirir) | Yurt dışı caride yalnız ülke kayıtlıyken aynı ülkeye numara eklemek ilk giriş sayılır: vergi kimliği güncelleme izni ve cari okuma izniyle kartta doğrudan yapılır, audit'lenir, ikinci kişi onayı istemez. Kayıtlı numarayı ya da ülkeyi değiştirmek veya kaldırmak ilk giriş değildir; KIM-D80'deki onaylı akışa gider. | `PUT /api/v1/counterparties/{partyId}/foreign-tax-identity`, cari kartı yurt dışı kimlik formu |
| KIM-D79 | Tek vergi kimliği türü | Bir cari ya yurt içi VKN/TCKN ya da yurt dışı kimlik (ülke + isteğe bağlı numara) taşır; ikisi birlikte bulunamaz. Fatura ve mükerrer kontrolü tek kimliğe bakar. Kural kartta ilk girişte, elle oluşturmada (KIM-D74) ve cari açılış dosyasında uygulanır: VKN/TCKN'si olan cariye yurt dışı kimlik, yurt dışı kimliği olan cariye VKN/TCKN ilk giriş olarak yazılamaz; açılış dosyasında aynı cari için ikisini birlikte veren satır aktarılmaz. Uygulama ayrıntısı (geri alınabilir): ret kodu `409 tax_identity_kind_conflict`, açılış satırı sorunu `tax_identity_kind_conflict`. | Cari aggregate'i, vergi kimliği ve yurt dışı kimlik komutları, cari açılış partisi, cari kartı, elle oluşturma ekranları (P2-c2b) |
| KIM-D80 | Kayıtlı yurt dışı kimliğin onaylı değişim akışının kapsamı (KIM-D73, KIM-D76) | Onaylı akış kayıtlı yurt dışı kimliği değiştirmeyi ve kaldırmayı kapsar; ikisinde de talep eden gerekçe yazmak zorundadır. Talebi hazırlayan onaylayamaz. Onay izni KIM-D76'daki `counterparty.parties.tax-identity.approve` iznidir. Dayanak belge zorunlu değildir. | P2-c3 PR'ı (yurt dışı kimlik değişiklik talebi ve onayı) |
| KIM-D81 | Cari açılış dosyasında yer tutucu yabancı numara (KIM-D65, KIM-D77) | Açılış dosyasında yabancı numara alanındaki yer tutucu (KIM-D65 listesi, ör. 1111111111) boş sayılır: satır engellenmez, uyarı verilir ve cari yalnız ülkeyle aktarılır. Yer tutucu hiçbir carinin numarası olarak saklanmaz; mükerrer kontrolüne girmez. Ülkesi olmayan satırda numara yine ülkesiz numara sorunudur. Uygulama ayrıntısı (geri alınabilir): uyarı kodu `foreign_tax_number_placeholder_ignored`. | Cari açılış partisi önizleme ve uygulama |

## Uygulama sırası

- KIM-D78 ve KIM-D81, P2-c2 PR'ında (#1215) uygulanır. KIM-D78 o PR'ın mevcut davranışıdır.
- KIM-D79'un kart, komut ve açılış dosyası kısmı P2-c2 PR'ında uygulanır; elle oluşturma ekranı kısmı KIM-D74 ile
  birlikte P2-c2b'dedir.
- KIM-D80, P2-c3 PR'ında uygulanır.

## Sınırlar

- Kayıtlı bir vergi kimliğinin türünü değiştirmek (VKN/TCKN'den yurt dışı kimliğe veya tersi) ilk giriş değildir;
  KIM-D79 ve KIM-D80'in mantıksal sonucu olarak onaylı değişim yoluna aittir. Bunun için ayrı bir talep türü veya
  akış bu belgede seçilmedi; P2-c3 tasarımında ihtiyaç çıkarsa Sinan'a sorulacak (`NEEDS-SINAN`).
- KIM-D63'ün yurt dışı caride resmî belge ve ödeme tarafı (ülke yeterli) bu kararlarla değişmedi; uygulaması İP-16'dadır.
- Deployment, environment, secret, Settings aktivasyonu, grant/rol/Critical, production aktivasyonu, `OPEN-*` kapatma
  ve `.claude/settings.json` insan kapıları değişmedi.
