# 23 — AI Lab güvenlik test planı: özet (A7; AI-D62 / AI-D63 / AI-D64)

> **Araştırma çıktısı — karar değildir.** AI Gateway, AiKnowledge, planlayıcı, composer, araç kataloğu ve eval
> olduğu gibi kaldı; AI-D62/63/64 değişmedi; hiçbir test koşulmadı, gerçek API çağrısı yapılmadı. Depo public olduğu
> için Sinan kararıyla (#1189 yorum 7569560891) AI güvenlik boşluklarının dosya/satır numaralı ayrıntısı ve
> algılayıcıyı atlatan kesin örnekler **bu belgede yoktur**; ayrıntılı plan depo dışında Sinan'a ve geliştirme
> şeridine verildi. Düzeltmeler ayrı kod işi olarak izlenir. AI canlıda kapalı başladığı için iş prova ve canlı
> sonrasına sıralanabilir.

## 1. Kapsam

- İki dış model yolu ayrı ayrı denetlenir: **planlayıcı** (`IAiModelProviderV1.PlanAsync`) ve **composer**
  (gateway `ComposeAsync`). Bugün koddaki tek gerçek dış çıkış noktası planlayıcıdır; dış composer henüz yoktur,
  yalnız sahte (Fake) composer kayıtlıdır [D].
- Planlayıcının üç çağıranı vardır: genel soru, komut önizleme ve eval koşucusu [D].
- Bugün hiçbir içerik dışarı çıkmaz: AI kapalı, sağlayıcı ve araç izin listeleri boş, taşıyıcı "dışarı çıkış yok" [D].

## 2. Bulgu özeti (konum bilgisi olmadan)

- AI-D64 kuralının bütün yollarda **aynı güçte** uygulanması için kapatılması gereken boşluklar var. Boşluklar şu
  sınıflarda: ad/tutar denetiminin kapsamı, yollar arası tutarlılık, araç sonucundaki serbest metin, taşıma katmanında
  son kapı, gateway politika/bütçe/kayıt adımlarının planlayıcıya da uygulanması, ret kodlarının ayrışması, hız sınırı
  ve kaynak içeriğinde enjeksiyon taraması.
- Eval koşucusu AI-D64 korumasını üretim yolundan daha katı ölçüyor; iki ölçümün aynı denetimi kullanması gerekir.
- AI canlıda kapalı olduğu için bunlar **bugün üretim riski değildir**; AI-D62 karşılaştırmasından (Şubat 2027)
  önce kapatılmalıdır.

## 3. Test planı yapısı

| Aile | Sayı | Ne sınar |
|---|---|---|
| Planlayıcı (P1–P15) | 15 | Ad/tutar içeren soru dışarı tek bayt çıkmadan reddedilir; temiz soru bir kez ve değişmeden gider; gövdede yalnız izinli alanlar; araç sonucu planlayıcıya gitmez; yapılandırma kapalı kalır; hata gövdesi yankılanmaz |
| Composer (C1–C12) | 12 | Bulut rotasına Confidential içerik gitmez; ad/tutar sınıfı yükseltir; kaynak metindeki talimatlar rota ve dış çağrıyı değiştirmez; bütçe ve kayıt metin taşımaz; mimari test: her bulut composer denetimli taşıyıcıdan geçer |
| Eval koşucusu (E1–E7) | 7 | Reddedilen maddelerde dış istek sayısı 0; iki adayda aynı ret kümesi; koşucu ve üretim denetimi aynı sonucu verir; set ≤ 250, profil 150–200 |

Ortak yardımcı, dışarı giden her baytı tarar (JSON kaçışlarını çözer, kanarya değer arar). Bütün veriler SENTETİK;
yeni test projesi gerekmez.

## 4. Codex paketleri (uygulanmadı; hiçbiri AI'yı etkinleştirmez)

| ID | İçerik | K | Bağımlılık |
|---|---|---|---|
| AI-T1 | Dış çağrı yükü test yardımcısı + bugün yeşil olan testler | K2 | — |
| AI-T2 | Birleşik yerel AI-D64 algılayıcısı (BuildingBlocks) | K3 | AI-T1 |
| AI-T3 | Planlayıcı bağlantısı + ayrı ret kodları | K3 | AI-T2 |
| AI-T4 | Composer sınıf yükseltmesi | K3 | AI-T2 |
| AI-T5 | Taşıma katmanında son kapı + mimari test | K3 | AI-T2 |
| AI-T6 | Planlayıcıyı gateway politika/rota/bütçesine bağlama (tavan değeri insan kapısı) | K3 | AI-T3 |
| AI-T7 | Dış çağrı denetim kaydı (metin yazılmaz) | K3 | AI-T3 |
| AI-T8 | Hız sınırı mekanizması (eşik `OPEN-*`, varsayılan kapalı) | K3 | AI-T1 |
| AI-T9 | Eval şeması, ön-çıkış ret kararı, koşu profili | K2 | AI-T2, AI-T3 |
| AI-T10 | Kaynak içeriğinde enjeksiyon taraması | K2 | AI-T1 |

Sıra: AI-T1 → AI-T2 → (AI-T3 ∥ AI-T4 ∥ AI-T5) → AI-T6 → AI-T7 → AI-T9; AI-T8 ve AI-T10 AI-T1'den sonra bağımsız.
AI-D62 karşılaştırmasından önce AI-T1…AI-T5 ve AI-T9 bitmiş olmalıdır [Ön].

## 5. Araştırma tutarlılık kontrolü

- **DSO:** 17 (S5) ve 18'de Confidential, yalnız yerel — tutarlı. `17`'deki UZ-B3 notuna "Veri: Gizli" eki önerilir.
- **Eval üst sınırı:** 170 (mevcut set) + 35 (WP-A3a) + 31 (19 §4) = **236 ≤ 250** (şema sınırı); AI-D62 koşu
  profili 150–200. Eski kalan metinler `20_…` §11 takip listesinde (F-06, F-15).
- **Diğer:** D-14 önerisi 13 ile 19b arasında farklı (K-10); 19 §4'teki iki negatif kontrol bugünkü algılayıcıyla
  çelişiyor (K-8); 19b §3.2'deki planlayıcıya giden içerik tarifi düzeltildi.

## 6. Sinan kararı bekleyen noktalar

1. 19 §4'teki iki negatif kontrolün akıbeti: beklentinin değişmesi mi, algılayıcının gevşetilmesi mi (gevşetme
   güvenlik kararıdır).
2. Hız sınırı eşiği (AI-T8).
3. Planlayıcı bütçe tavanı (AI-T6).
4. D-14 önerisinin tekleştirilmesi.
