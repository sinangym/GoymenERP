# Sinan Kararları — 15 Aralık 2026 EK1 (AI Dijital Ekip: ilişki kayıtları, dış çıkış ayrıntıları ve yazım açıklamaları)

Bu belge önceki karar dosyalarını silmez; `SINAN_KARARLARI_2026-12-14_AI_DIJITAL_EKIP.md`'deki (AI-D78–AI-D91) kararlara
dayanır. #1382'nin iki bağımsız DOCS review'unun (6344493220, 6344509786) bıraktığı iki P2 ve
P3 notlarını kapatır: AI-D92 ve AI-D93, Sinan'ın 14–15 Aralık cevaplarının zaten getirdiği iki değişikliği önceki
kararlara adıyla bağlar. AI-D94–AI-D97, Sinan'ın 15 Aralık'ta AI-D78'in dış çıkış ayrıntıları için verdiği dört cevabı
(S23–S26) karar olarak yazar. "Yazım açıklamaları" bölümü AI-D78–AI-D91'in okunuşunu netleştirir.

**Kaynak:** AI-D92 ve AI-D93 için yeni soru sorulmadı; dayanakları ana dosyadaki Issue #1189 SINAN-CEVAP kayıtlarıdır:
[7708715365](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7708715365) (S1–S9),
[7708897736](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7708897736) (S10–S11),
[7709099712](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7709099712) (S12),
[7710428518](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7710428518) (S13–S16) ve
[7716873431](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7716873431) (S17–S22).
AI-D94–AI-D97'nin dayanağı, kod PR'larının review bulguları üzerine Sinan'a kartla sorulan dört sorunun 15 Aralık
cevaplarıdır: [7727087838](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7727087838) (S23, #1388), [7727634489](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7727634489) (S24, #1391), [7731948908](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7731948908) (S25, #1421) ve
[7732615321](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7732615321) (S26, #1424). "(Önerilen)" işaretleri soranındır; S24'te Sinan önerilen seçeneği seçmedi ve serbest
metin yazdı.

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması |
|---|---|---|---|
| S23 | Bir veri türü (ör. marj, sözleşme fiyatı) Ayarlar'da kapalıyken serbest metin dış AI'a nasıl gitsin? | "Tanınanı maskele, gerisi gitsin" (Önerilen). Seçilmeyenler: "Serbest metin hiç gitmesin" (o günkü kod; bir tür kapanınca bütün dış AI fiilen durur), "Anahtar yalnız yapısal alanda". | O türün değerleri yalnız tanınabildiği yerde maskelenir: para birimi işaretli tutar, % işaretli oran, tür sözcüğünün yanındaki sayı. Metnin geri kalanı gider. Nadiren tanınamayan bir değer gidebilir; Sinan bu riski kabul etti. Kişisel veri koruması etkilenmez. |
| S24 | Tutar, bakiye, marj, sözleşme fiyatı, miktar veya ürün türü kapalıyken belge fotoğrafı dış AI'a gitsin mi? | Serbest metin: "Bence her türlü gitsin". Seçilmeyenler: "Fotoğraf gitmesin" (Önerilen), "Yalnız 'Görüntü' anahtarı belirlesin". | Seçenek açıklaması yok (serbest metin). |
| S25 | Birim veya para birimiyle biten fiyat/miktar listesi ('12,50 13,40 14,30 TL', '1.250 2.500 3.750 adet') dış AI'a gitsin mi? | "Liste gitsin, risk kabul" (Önerilen). Seçilmeyen: "Uzun liste maskelensin". | Liste hane sayısına bakılmadan gider. Kasıtlı olarak bu biçimde yazılmış bir numaranın da gidebileceği kalıntı risk kabul edilir ve README'de yazılı kalır. Normal yazılmış telefon, TCKN, VKN ve IBAN maskesi değişmez. |
| S26 | Müşteri ve tedarikçi sözleşmelerinin fiyat dışı metni dış AI'a gitsin mi, hangi anahtarla? | "Gitsin, 'belge' anahtarıyla" (Önerilen). Seçilmeyenler: "Ayrı 'Sözleşme' anahtarı", "Hiç gitmesin". | Metin, diğer şirket belgeleri gibi Ayarlar'daki "Belge" (şirket belgesi) anahtarına tabidir; yönetici bu anahtarı kapatabilir. Kişisel veri maskesi değişmez. Sözleşme fiyatı için S12 geçerlidir. |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| AI-D92 | AI'ın canlıda açık başlaması, eski "kapalı başlar" hükümleri (S5; #1189 7708715365 serbest mesajı; AI-D81) | AI-D81'deki "AI 1 Ocak 2027'de açık başlar" hükmü, AI-D62 dışında iki eski kararda geçen aynı kuralı da kapsar. Bu karar AI-D8'in (4) maddesindeki "`Ai:Enabled=false` başlar" kuralını ve ROL-D16'nın "yapay zekâ canlıda kapalı başlar" kuralını günceller. Yeni kural AI-D81'dekidir. Açma kapısı insanda kalır: canlıda bayrağı açmak ve `ai.panel.use` grant'ı Sinan'dadır (AI-D6, AI-D81, AI-D87). | AI ayarları, rol–yetki taslağı |
| AI-D93 | Koda çevrilen kişi adı ve takma adlı kişisel veri (S1, S11; AI-D78) | Bu karar AI-D4'ün "takma adlı kişisel veri de KVKK'da kişisel veridir" kuralını, şirket içinde koda çevrilen kişi adı ve şahıs firması unvanı için günceller: ad dış AI'a gitmez, yerine kod gider. Kod ile ad arasındaki eşleme şirket içinde kalır ve dışarı çıkmaz. OPEN-020 bu kararla kapanmaz, çünkü kişisel verinin gönderilmesi açılmaz: ad gitmez, yerine kod gider. OPEN-020'nin diğer kalemleri (yerel model PoC, sağlayıcı sözleşmesi, ayrı aktivasyon onayı, IBAN takma ad yolu için güvenlik/KVKK review'u) açıktır ve `OPEN-*` kapatmak insan kapısıdır. Telefon, e-posta, TCKN, IBAN ve adres bu kararın kapsamı dışındadır; AI-D78'e göre maskelenir ve gönderilmez. Liste biçimindeki kalıntı risk AI-D96'dadır. Sinan S1'de "avukat şartı doğmaz", S11'de "eski 'kişi adı maskeli olsa da gitmez' kuralı kalkar" seçeneklerini gördü ve seçti. Uygulama ayrıntısı (geri alınabilir): kod istek başına üretilir ve istek bitince atılır, kalıcı bir kişi kimliği olarak kullanılmaz ve kayda yazılmaz. | AI ağ geçidi, dış çıkış denetimi |
| AI-D94 | Kapalı veri türünde serbest metin (S23) | Bu karar AI-D78'in ve AI-D4'ün veri türü anahtarı hükmünü serbest metin için daraltır: kapalı türün değeri yalnız tanınabildiği yerde maskelenir. Bir veri türü Ayarlar'da kapalıyken serbest metinde o türün değerleri yalnız tanınabildiği yerde maskelenir: para birimi işaretli tutar, % işaretli oran ve tür sözcüğünün yanındaki sayı. Metnin geri kalanı dış AI'a gider; tanınamayan bir değerin gidebilmesi riski kabul edilmiştir. Kişisel veri maskesi ve dış çıkış kapısı aynen uygulanır. | AI ağ geçidi, dış çıkış denetimi |
| AI-D95 | Kapalı türde belge fotoğrafı (S24) | Sinan'ın cevabı serbest metindir: "Bence her türlü gitsin". Bu karar AI-D78'in ve AI-D4'ün veri türü anahtarı hükmünü belge fotoğrafı için daraltır. Okuma (geri alınabilir uygulama ayrıntısı; bu kararın bütünü Sinan'ın serbest metninin okunuşudur): tutar, bakiye, marj, sözleşme fiyatı, miktar veya ürün türü kapalı olsa da belge fotoğrafı dış AI'a gider; Ayarlar'daki "Görüntü" anahtarı yöneticinin ayrı seçimi olarak kalır (S10); fotoğraftaki kişisel veri denetimi AI-D78'deki gibidir ve denetleyici kurulmadan hiçbir fotoğraf gitmez. | AI ağ geçidi, belge okuma |
| AI-D96 | Biçimli fiyat/miktar listesi (S25) | Bu karar AI-D78'in fail-closed hükmünü birim veya para birimiyle biten fiyat/miktar listesi için daraltır. Birim veya para birimiyle biten fiyat/miktar listesi hane sayısına bakılmadan dış AI'a gider. Kasıtlı olarak bu biçimde yazılmış bir numaranın da gidebileceği kalıntı risk kabul edilmiştir ve README'de yazılı kalır. Normal yazılmış telefon, TCKN, VKN ve IBAN maskesi aynen uygulanır. | AI ağ geçidi, dış çıkış denetimi |
| AI-D97 | Müşteri ve tedarikçi sözleşmesinin fiyat dışı metni (S26) | Bu karar AI-D4'ün sözleşme sınıflamasını müşteri ve tedarikçi sözleşmeleri için günceller: bu sözleşmelerin fiyat dışı metni şirket belgesi sayılır ve dış AI'a gider. Diğer sözleşme türleri (ör. personel, kira) AI-D4'teki gibi kalır. Metin Ayarlar'daki "Belge" (şirket belgesi) anahtarına tabidir ve yönetici bu anahtarı kapatabilir. Kişisel veri maskesi aynen uygulanır; sözleşme fiyatı S12 ile gider. | AI ayarları, AI ağ geçidi |

## Yazım açıklamaları

Bu bölüm karar eklemez; AI-D78–AI-D91'in okunuşunu netleştirir.

1. AI-D78'in oran hükmünün ve AI-D77 güncellemesinin dayanakları S1 ve S20'dir (S20: "Evet, tutarla aynı sınıf").
2. AI-D90 ana dosyanın giriş listesinde yoktur; AI-D82'deki Dijital Ekip ekranını ofis görünümüyle genişletir.
3. AI-D4 maddesindeki değişiklikler şunlardır: AI-D78 (S1 ve 7708715365 serbest mesajı: tutar, miktar ve oran takma adsız
   gider), S10 (veri türü anahtarı açık başlar), S12 (marj ve sözleşme fiyatı gider), AI-D93, AI-D94, AI-D95 ve AI-D97.
4. AI-D91, AI-D79'un yalnız eğitim kısmına dokunur. AI-D79'daki "eğitimde insanın onayladığı kayıtlar kullanılır"
   cümlesi AI-D91 ile birlikte okunur: set şimdi yalnız toplanır ve değerlendirmede kullanılır, eğitim ayrıca sorulur.
5. S10'un seçenek açıklamasındaki örnek, #1189 7708897736'daki gibi "(ör. bakiye, marj)"dır.
6. S18'in açıklama sütunundaki "canlıda açma onayı Sinan'da kalır" notu yazarın notudur (#1189 7716873431'deki S18 kaydında seçenek açıklaması yoktur) ve AI-D81 ile aynıdır.
7. S22 `session_015Usc2n2T3yPYuZUxKYrnSV` oturumunda soruldu. Ana dosyanın Sınırlar bölümündeki "bu dosyadaki
   `NEEDS-SINAN` (a)–(e)" ifadesi, bu PR serisinde açılıp S12–S16 ile cevaplanan soruları anlatır.
8. AI-D4'teki "sözleşme" kalemi: sözleşme fiyatları S12 ile, müşteri ve tedarikçi sözleşmelerinin fiyat dışı metni
   AI-D97 ile gider. Diğer sözleşme türleri AI-D4'teki gibi kalır.
9. AGENTS.md'deki ham SQL ve doğrudan veritabanı yasağı AI-D78–AI-D97'den etkilenmez: AI yalnız şemalı backend
   araçlarını kullanır. DEC-AI-009'un "doğrudan SQL yok, onaysız yazma yok" kabul kanıtı da yürürlüktedir.

## Sınırlar

- `KARAR_SICILI`'deki DEC-AI-004 ve DEC-AI-009 satırları eski metni taşır. Tarihli karar öncelikli olduğu için bu
  dosya sicili değiştirmez; sicil güncellemesi, hash yeniden üretimiyle ayrı bir PR'dır (#1427).
- "AI canlıda kapalı başlar" ön kabulü AI-D74'ün gerekçe cümlesinde ve `docs/delivery/ROL_YETKI_TASLAGI_v1.md`'de de
  geçer. AI-D74'ün işleyen hükmü (güvenlik boşlukları aktivasyondan önce kapatılır) AI-D81 (2) ile sürer; rol
  taslağındaki satırın güncellenmesi ayrı bir takip işidir.
- Karar indeksindeki bulut uygunluk etiketi (`cloud_eligibility_basis`) hâlâ AI-D49 kuralına dayanır; güncellenmesi
  ayrı bir kod PR'ıdır.
- Bu dosya kod, test, seed, rol–yetki taslağı veya `ACIK_KARARLAR` değiştirmez; OPEN-014 ve OPEN-020 kapanmaz.
- İnsan kapıları değişmez: deployment, environment, secret (sağlayıcı anahtarları dahil), Settings etkinleştirme,
  grant/rol/Critical, production aktivasyonu (AI bayraklarını canlıda açmak ve AI-D76 erişim servisinin kurulumu dahil),
  `OPEN-*` kapatma ve `.claude/settings.json`.
