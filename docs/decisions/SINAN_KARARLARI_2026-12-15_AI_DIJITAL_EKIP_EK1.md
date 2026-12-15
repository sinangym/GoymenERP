# Sinan Kararları — 15 Aralık 2026 EK1 (AI Dijital Ekip: iki ilişki kaydı ve yazım açıklamaları)

Bu belge önceki karar dosyalarını silmez; `SINAN_KARARLARI_2026-12-14_AI_DIJITAL_EKIP.md`'deki (AI-D78–AI-D91) kararlara
yeni bir işletme politikası eklemez. #1382'nin iki bağımsız DOCS review'unun (6344493220, 6344509786) bıraktığı iki P2 ve
P3 notlarını kapatır: AI-D92 ve AI-D93, Sinan'ın 14–15 Aralık cevaplarının zaten getirdiği iki değişikliği önceki
kararlara adıyla bağlar; "Yazım açıklamaları" bölümü AI-D78–AI-D91'in okunuşunu netleştirir.

**Kaynak:** Yeni soru sorulmadı. Dayanaklar, ana dosyadaki Issue #1189 SINAN-CEVAP kayıtlarıdır:
[7708715365](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7708715365) (S1–S9),
[7708897736](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7708897736) (S10–S11),
[7709099712](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7709099712) (S12),
[7710428518](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7710428518) (S13–S16) ve
[7716873431](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7716873431) (S17–S22).

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| AI-D92 | AI'ın canlıda açık başlaması, eski "kapalı başlar" hükümleri (S5; #1189 7708715365 serbest mesajı; AI-D81) | AI-D81'deki "AI 1 Ocak 2027'de açık başlar" hükmü, AI-D62 dışında iki eski kararda geçen aynı kuralı da kapsar. Bu karar AI-D8'in (4) maddesindeki "`Ai:Enabled=false` başlar" kuralını ve ROL-D16'nın "yapay zekâ canlıda kapalı başlar" kuralını günceller. Yeni kural AI-D81'dekidir. Açma kapısı insanda kalır: canlıda bayrağı açmak ve `ai.panel.use` grant'ı Sinan'dadır (AI-D6, AI-D81, AI-D87). | AI ayarları, rol–yetki taslağı |
| AI-D93 | Koda çevrilen kişi adı ve takma adlı kişisel veri (S1, S11; AI-D78) | Bu karar AI-D4'ün "takma adlı kişisel veri de KVKK'da kişisel veridir" kuralını, şirket içinde koda çevrilen kişi adı ve şahıs firması unvanı için günceller: ad dış AI'a gitmez, yerine kod gider. Kod ile ad arasındaki eşleme şirket içinde kalır ve dışarı çıkmaz. OPEN-020 bu kararla kapanmaz, çünkü kişisel verinin gönderilmesi açılmaz: ad gitmez, yerine kod gider. OPEN-020'nin diğer kalemleri (yerel model PoC, sağlayıcı sözleşmesi, ayrı aktivasyon onayı, IBAN takma ad yolu için güvenlik/KVKK review'u) açıktır ve `OPEN-*` kapatmak insan kapısıdır. Telefon, e-posta, TCKN, IBAN ve adres bu kararın kapsamı dışındadır; AI-D78'e göre maskelenir ve gönderilmez. Sinan S1'de "avukat şartı doğmaz", S11'de "eski 'kişi adı maskeli olsa da gitmez' kuralı kalkar" seçeneklerini gördü ve seçti. Uygulama ayrıntısı (geri alınabilir): kod istek başına üretilir ve istek bitince atılır, kalıcı bir kişi kimliği olarak kullanılmaz ve kayda yazılmaz. | AI ağ geçidi, dış çıkış denetimi |

## Yazım açıklamaları

Bu bölüm karar eklemez; AI-D78–AI-D91'in okunuşunu netleştirir.

1. AI-D78'in oran hükmünün ve AI-D77 güncellemesinin dayanakları S1 ve S20'dir (S20: "Evet, tutarla aynı sınıf").
2. AI-D90 ana dosyanın giriş listesinde yoktur; AI-D82'deki Dijital Ekip ekranını ofis görünümüyle genişletir.
3. AI-D4 maddesindeki değişiklikler S10 (veri türü anahtarı açık başlar), S12 (marj ve sözleşme fiyatı gider) ve AI-D93'tür.
4. AI-D91, AI-D79'un yalnız eğitim kısmına dokunur. AI-D79'daki "eğitimde insanın onayladığı kayıtlar kullanılır"
   cümlesi AI-D91 ile birlikte okunur: set şimdi yalnız toplanır ve değerlendirmede kullanılır, eğitim ayrıca sorulur.
5. S10'un seçenek açıklamasındaki örnek, #1189 7708897736'daki gibi "(ör. bakiye, marj)"dır.
6. S18'in açıklama sütunundaki "canlıda açma onayı Sinan'da kalır" notu yazarın notudur (#1189 7716873431'deki S18 kaydında seçenek açıklaması yoktur) ve AI-D81 ile aynıdır.
7. S22 `session_015Usc2n2T3yPYuZUxKYrnSV` oturumunda soruldu. Ana dosyanın Sınırlar bölümündeki "bu dosyadaki
   `NEEDS-SINAN` (a)–(e)" ifadesi, bu PR serisinde açılıp S12–S16 ile cevaplanan soruları anlatır.
8. AI-D4'teki "sözleşme" kalemi: sözleşme fiyatları S12 ile gider. Fiyat dışındaki sözleşme metni S1 ("kişisel veri
   çıkar, gerisi gider") ve AI-D78 ile gider. Bu metnin hangi veri türü anahtarıyla kapatılacağını bu dosya seçmez:
   AI-D4 gereği bu sınıflama Sinan'ındır ve #1189'a `NEEDS-SINAN` olarak yazılır.
9. AGENTS.md'deki ham SQL ve doğrudan veritabanı yasağı AI-D78–AI-D93'ten etkilenmez: AI yalnız şemalı backend
   araçlarını kullanır. DEC-AI-009'un "doğrudan SQL yok, onaysız yazma yok" kabul kanıtı da yürürlüktedir.

## Sınırlar

- `KARAR_SICILI`'deki DEC-AI-004 ve DEC-AI-009 satırları eski metni taşır. Tarihli karar öncelikli olduğu için bu
  dosya sicili değiştirmez; sicil güncellemesi, hash yeniden üretimiyle ayrı bir PR'dır.
- Karar indeksindeki bulut uygunluk etiketi (`cloud_eligibility_basis`) hâlâ AI-D49 kuralına dayanır; güncellenmesi
  ayrı bir kod PR'ıdır.
- Bu dosya kod, test, seed, rol–yetki taslağı veya `ACIK_KARARLAR` değiştirmez; OPEN-014 ve OPEN-020 kapanmaz.
- İnsan kapıları değişmez: deployment, environment, secret (sağlayıcı anahtarları dahil), Settings etkinleştirme,
  grant/rol/Critical, production aktivasyonu (AI bayraklarını canlıda açmak ve AI-D76 erişim servisinin kurulumu dahil),
  `OPEN-*` kapatma ve `.claude/settings.json`.
