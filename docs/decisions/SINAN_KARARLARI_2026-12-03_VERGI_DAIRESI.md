# Sinan Kararları — 3 Aralık 2026 (vergi dairesinin düzeyi, yurt dışı vergi kimliği değişikliğinin onay izni)

Bu belge önceki karar dosyalarını silmez; KIM-D75 ve KIM-D76'yı ekler. KIM-D62
(`SINAN_KARARLARI_2026-12-02_KAPANIS_SORULARI.md`) aynen geçerlidir; KIM-D75 yalnız KIM-D62'nin kaynağındaki seçenek
metni ile karar satırı arasındaki düzey ve izin çelişkisini kapatır. KIM-D65, KIM-D73 ve CARI-DEC-004 aynen geçerlidir.

**Kaynak:** Sinan, 3 Aralık 2026, Claude oturumunda (session_015Usc2q8jAFkcFZYEt8FyHS) soru kartıyla; cevap kaydı
Issue #1189 yorum 7382298609. "(Önerilen)" işaretleri soranındır.

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması / seçilmeyenler |
|---|---|---|---|
| 1 | Cari "vergi dairesi" alanı (KIM-D62) nerede tutulsun? #1189 7355053616'da seçilen seçeneğin açıklaması "şirket hesabı düzeyinde, mevcut cari güncelleme yetkisiyle" diyordu; KIM-D62 satırına "cari kartında, vergi kimliği güncelleme izniyle" yazılmıştı. PR #1214 kart düzeyinde tutuyor; alanı şimdilik yalnız açılış dosyası dolduruyor. | Kart düzeyinde, VKN ile (Önerilen) | Vergi dairesi VKN'ye bağlıdır; bir VKN tek vergi dairesine kayıtlıdır. Grup şirketleri aynı kartı paylaştığı için tek değer tutarlı kalır. Kartta düzenleme "vergi kimliği güncelleme" izniyle, audit'li yapılır. PR'daki kod aynen kalır. Seçilmeyenler: "Kart düzeyinde, temel izinle" (değer kartta tek; düzenleme "cari temel güncelleme" izniyle, iletişim ve adres düzenleyen herkes vergi dairesini de değiştirebilir); "Şirket hesabı düzeyinde" (her grup şirketi kendi vergi dairesini tutar, mevcut cari güncelleme yetkisiyle; göç ve açılış partisi yeniden yazılır, aynı VKN iki şirkette farklı vergi dairesiyle görünebilir). |
| 2 | P2-c3 için: carinin kayıtlı yurt dışı vergi kimliğini (ülke + numara) değiştirme talebini hangi izin onaylasın? (KIM-D73: talep vergi kimliği güncelleme izniyle açılır, ikinci bir yetkilinin onayını ister; talep eden onaylayamaz.) | VKN/TCKN onay izniyle (Önerilen) | Mevcut "vergi kimliği onay" izni kullanılır; yurt içi VKN/TCKN değişikliğini onaylayan kişi yurt dışı kimliği de onaylar. Yeni izin açılmaz, rol ataması değişmez. Seçilmeyen: "Ayrı yeni onay izni" (yalnız yurt dışı kimlik değişikliği için yeni bir onay izni kaydedilir; role verilmesi Sinan'da kalır, atanana kadar kimse onaylayamaz). |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| KIM-D75 | Vergi dairesinin düzeyi ve düzenleme izni (KIM-D62'deki çelişkinin kapanışı) | Vergi dairesi cari kartında (`counterparty.Parties.TaxOffice`) tek değer olarak tutulur; şirket hesabı düzeyinde ayrı değer tutulmaz. Kartta düzenleme vergi kimliği güncelleme izniyle (`counterparty.parties.tax-identity.update`) doğrudan yapılır ve audit'e yazılır; VKN'nin kendisi CARI-DEC-004 talep + onay akışında kalır. Açılış partisinde ERP'deki vergi dairesi boşsa dosyadaki yazılır, doluysa değişmez ve fark uyarı olur (KIM-D62). | PR #1214 (P2-c açılış partisi, `Parties.TaxOffice`); kart düzenleme ekranı ve endpoint'i ayrı dilimde |
| KIM-D76 | Kayıtlı yurt dışı vergi kimliği değişikliğinin onay izni (KIM-D73) | Değişiklik talebini mevcut vergi kimliği onay izni (`counterparty.parties.tax-identity.approve`) onaylar; talep eden onaylayamaz. Yeni izin kaydedilmez. | P2-c3 PR'ı (yurt dışı kimlik değişiklik talebi ve onayı) |

## Sınırlar

- KIM-D75'in kart düzenleme ekranı ve endpoint'i bu karar dosyasıyla açılmaz; ayrı dilimde uygulanır.
- KIM-D76 yalnız hangi iznin onaylayacağını belirler; değişiklik talebinin saklanması, göçü ve ekranı P2-c3 PR'ındadır.
- İnsan kapıları değişmez: deployment, environment, secret, Settings aktivasyonu, grant/rol/Critical, production
  aktivasyonu, `OPEN-*` kapatma ve `.claude/settings.json` her zaman somut kullanıcı kararı ister.
