# Sinan Kararları — 16 Aralık 2026 EK3 (AI Dijital Ekip: planlama çağrısının bütçe kalemi, EK2 yazım notları)

Bu belge önceki karar dosyalarını silmez; `SINAN_KARARLARI_2026-12-14_AI_DIJITAL_EKIP.md` (AI-D78–AI-D91),
`SINAN_KARARLARI_2026-12-15_AI_DIJITAL_EKIP_EK1.md` (AI-D92–AI-D97) ve
`SINAN_KARARLARI_2026-12-16_AI_DIJITAL_EKIP_EK2.md` (AI-D98–AI-D99) yürürlükte kalır. Bu belge AI-D100'ü ekler.
"Yazım açıklamaları" bölümü #1460'ın iki DOCS review'unun (6366777093, 6366778911) bıraktığı P3 notlarını kapatır.

**Kaynak:** Issue #1189 SINAN-CEVAP
[7766053920](https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7766053920) (16 Aralık 2026,
koordinatör oturumunda sorulan kartın cevabı; S29). "(Önerilen)" işareti soranındır; Sinan önerilen seçeneği seçti.

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması |
|---|---|---|---|
| S29 | AI asistanı kullanıcının sorusunu ya da komutunu işlemeden önce dış AI'a kısa bir "plan" çağrısı yapıyor. Bu çağrı AI harcama bütçesine nasıl bağlansın? | "Ayrı 'planlama' kalemi olsun" (Önerilen). Seçilmeyenler: "Cevap bütçesini paylaşsın", "Şimdilik dokunma, sonra karar ver". | Planlama çağrıları ayrı bir kalemde sayılır. Tavanı Ayarlar'dan ayrıca belirlenir; tavan kararı açık (K-9). Kalem tanımlanmazsa planlama çağrısı yapılmaz ve asistan basit yoldan çalışır. |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| AI-D100 | Planlama çağrısının bütçe kalemi (S29) | AI asistanının isteği işlemeden önce dış AI'a yaptığı planlama çağrısı, AI harcama bütçesinde ayrı bir "planlama" kaleminde sayılır. Kalemin tavanı Ayarlar'da ayrıca belirlenir. Tavan değeri bu kararla seçilmez ve açık kalır (`docs/delivery/arastirma/goymen_butunlesik/20_ASAMALI_TESLIMAT_KARAR_PAKETI.md` K-9); değeri girmek insan kapısıdır. Kalem tanımlanmamışsa ya da bütçe kapalıysa planlama çağrısı yapılmaz ve asistan planlamasız basit yoldan çalışır. Uygulama ayrıntısı (geri alınabilir): yeni görev türü `AiTaskKindV1.Plan` eklenir; rota satırı yoksa ya da bütçe kapalıysa dış planlayıcı çağrılmaz (fail-closed). | AI ağ geçidi, AI bütçe defteri, Ayarlar (AI ağ geçidi politikası) |

## Yazım açıklamaları

Bu bölüm karar eklemez; EK2'nin okunuşunu netleştirir. EK2 dosyası yerinde değiştirilmez.

1. AI-D99'daki "parçalar ayrı değer sayılır ve metin maskelenmeden dış AI'a gider" ifadesi şöyle okunur: birimle
   bölünmüş sayının **bu parçaları** maskelenmeden gider. Metnin geri kalanındaki kişisel veri maskesi (AI-D78, AI-D93)
   aynen uygulanır.
2. AI-D99'daki "parçalar ayrı değer sayılır" mekanizması ve ikinci örnek ("532 adet 1.234.567") Sinan'ın S28 kaydından
   değil, `src/backend/GoymenERP.Api/Ai/README.md`'deki tariften gelir. Bunlar uygulama ayrıntısıdır (geri alınabilir);
   Sinan'ın kararı S28'deki kalıntı risk kabulüdür.
3. AI-D98, AI-D97'nin "Belge" anahtarının kapsamını netleştirir: o anahtar müşteri ve tedarikçi sözleşmeleri ile diğer
   şirket belgeleri içindir; ERP'nin kendi karar dizini ve sürüm notları bu kapsama girmez.

## Sınırlar

- K-9'daki planlama tavanı değeri ve hız sınırı eşiği açık kalır; bu dosya bir değer seçmez.
- YOL-D43 (aylık AI bütçesinin sağlayıcı karşılaştırma raporundan sonra belirlenmesi) yürürlüktedir.
- `KARAR_SICILI` değişmez. Bu dosya kod, test, seed, rol–yetki taslağı veya `ACIK_KARARLAR` değiştirmez; OPEN-014 ve
  OPEN-020 kapanmaz.
- İnsan kapıları değişmez: deployment, environment, secret (sağlayıcı anahtarları dahil), Settings etkinleştirme
  (bütçe ve tavan değerleri dahil), grant/rol/Critical, production aktivasyonu (AI bayraklarını canlıda açmak ve AI-D76
  erişim servisinin kurulumu dahil), `OPEN-*` kapatma ve `.claude/settings.json`.
