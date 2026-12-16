# Sinan Kararları — 16 Aralık 2026 EK2 (AI Dijital Ekip: iç notların anahtarı, birimle bölünmüş numara, EK1 yazım notları)

Bu belge önceki karar dosyalarını silmez; `SINAN_KARARLARI_2026-12-14_AI_DIJITAL_EKIP.md` (AI-D78–AI-D91) ve
`SINAN_KARARLARI_2026-12-15_AI_DIJITAL_EKIP_EK1.md` (AI-D92–AI-D97) yürürlükte kalır. Bu belge AI-D98 ve AI-D99'u
ekler. "Yazım açıklamaları" bölümü EK1'in review'larından kalan P3 notlarını kapatır ve EK1'in "Sınırlar" bölümündeki
takip işlerinin durumunu yazar.

**Kaynak:** Issue #1189 SINAN-CEVAP
[7763082413](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7763082413) (16 Aralık 2026,
koordinatör oturumunda sorulan iki kartın cevabı; S27 ve S28). "(Önerilen)" işaretleri soranındır. Sinan iki soruda da
önerilen seçeneği seçti.

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması |
|---|---|---|---|
| S27 | AI, ERP'nin kendi iç karar ve sürüm notlarını dış AI'a gönderebiliyor. Bu metinler şu an serbest metin ve veri türü anahtarlarına bağlı. AI-D97'deki "Belge" (şirket belgesi) anahtarına da bağlansınlar mı? | "Hayır, mevcut anahtarlar yeter" (Önerilen). Seçilmeyenler: "Evet, Belge anahtarına bağlansın", "Ayrı bir anahtar olsun". | İç notlar ERP'nin kendi kullanım bilgisidir, müşteri veya tedarikçi belgesi değildir. Kişisel veri maskelenir; tutar gibi türler kendi anahtarıyla kapatılabilir. Değişiklik yapılmaz. |
| S28 | AI'a giden metinde biri telefon veya TC numarasını bilerek "miktar + birim + tutar" biçiminde yazarsa (ör. "5 adet 321.234.567") numara maskelenmeden gidebiliyor. Bunu kapatmak normal sipariş satırlarını da maskeler. Bu kalan risk kabul edilsin mi? | "Kabul, sipariş satırları gitsin" (Önerilen). Seçilmeyenler: "Kapat, sipariş satırları maskelensin", "Yalnız uyarı kaydetsin". | Bu biçim, giriş yapmış kullanıcının bilinçli gizlemesini gerektirir ve harfle bölmeyle aynı sınıftadır. Gerçek sipariş satırları maskelenmeden gider. README'de kalan risk olarak yazılı kalır. |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| AI-D98 | İç karar ve sürüm notlarının dış AI anahtarı (S27) | ERP'nin kendi karar dizini ve sürüm notları müşteri veya tedarikçi belgesi sayılmaz; AI-D97'deki "Belge" (şirket belgesi) anahtarına bağlanmaz. Bu metinler serbest metin ve veri türü anahtarlarına bağlı kalır; kişisel veri maskesi (AI-D78, AI-D93) ve kapalı türde tanınan değerin maskelenmesi (AI-D94) bu metinlere de uygulanır. Kod değişikliği gerekmez. | AI ağ geçidi, karar dizini ve sürüm bilgisi paketi |
| AI-D99 | Birimle bölünmüş numara (S28) | Bu karar AI-D78'in fail-closed hükmünü "miktar + birim + tutar" biçimi için daraltır. Bir sayı, birim sözcüğü ile ikiye bölünmüş olarak yazıldığında ("5 adet 321.234.567", "532 adet 1.234.567") parçalar ayrı değer sayılır ve metin maskelenmeden dış AI'a gider; gerçek sipariş satırları da böyle gider. Telefon veya TC numarasını bilerek bu biçimde yazmak giriş yapmış kullanıcının bilinçli gizlemesini gerektirir; bu kalıntı risk kabul edilmiştir, harfle bölme ve AI-D96'daki liste riskiyle aynı sınıftadır ve `src/backend/GoymenERP.Api/Ai/README.md`'de yazılı kalır. Normal yazılmış telefon, TCKN, VKN ve IBAN maskesi aynen uygulanır. | AI ağ geçidi, dış çıkış denetimi |

## Yazım açıklamaları

Bu bölüm karar eklemez.

1. EK1'deki AI-D94 satırında kural iki kez yazılmıştır: "kapalı türün değeri yalnız tanınabildiği yerde maskelenir"
   cümlesinden sonra gelen "Bir veri türü Ayarlar'da kapalıyken …" cümlesi aynı kuralın örnekli tekrarıdır; ayrı bir
   kural getirmez. Eski karar dosyası yerinde değiştirilmediği için not burada durur.
2. EK1'in "Sınırlar" bölümündeki takip işlerinin durumu (16 Aralık 2026, `claude/tren-13`):
   - `KARAR_SICILI`'deki DEC-AI-004 ve DEC-AI-009 satırları #1427 ile güncellendi.
   - Rol–yetki taslağındaki "AI canlıda kapalı" notları #1431, #1432 ve #1433 ile güncellendi (taslak v1.4.7).
   - Karar indeksindeki bulut uygunluk etiketi #1428 ve #1459 ile AI-D78'e göre türetilir.
3. AI-D99'daki "birim sözcüğü" AI ağ geçidinin tanıdığı birim ve para birimi sözcükleridir; listenin kendisi kodda ve
   README'dedir, bu dosya listeyi sabitlemez.

## Sınırlar

- `KARAR_SICILI` değişmez: AI-D98 yeni bir kural getirmez, AI-D99 DEC-AI-004'ün AI-D96 ile güncellenen kalıntı risk
  kısmıyla aynı sınıftadır.
- Bu dosya kod, test, seed, rol–yetki taslağı veya `ACIK_KARARLAR` değiştirmez; OPEN-014 ve OPEN-020 kapanmaz.
- İnsan kapıları değişmez: deployment, environment, secret (sağlayıcı anahtarları dahil), Settings etkinleştirme,
  grant/rol/Critical, production aktivasyonu (AI bayraklarını canlıda açmak ve AI-D76 erişim servisinin kurulumu dahil),
  `OPEN-*` kapatma ve `.claude/settings.json`.
