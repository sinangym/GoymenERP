# Sinan Kararları — 15 Aralık 2026 AI Dijital Ekip EK1 (Dijital Ekip ofis görünümü, öğrenme setiyle eğitimin zamanı, geliştirmede GPT alt ajanı ve GPT review'u)

Bu belge önceki karar dosyalarını silmez; AI-D90, AI-D91 ve GOV-D26'yı ekler. 14 Aralık AI kararlarının kaydı
`SINAN_KARARLARI_2026-12-14_AI_DIJITAL_EKIP.md`'dir (PR #1382, AI-D78–AI-D89); bu dosya ona dayanır, onun
numaralarını kullanır ve **#1382'den sonra** merge edilir. Değiştirilen önceki hükümler yalnız şunlardır; her biri
ilgili karar satırının Karar sütununda "Bu karar …" diye başlayan etken bir cümleyle de yazılıdır:

- **AI-D82** (Dijital Ekip ekranında ajanların kuyruğu, yaptığı işler ve kabul oranı görünür): AI-D90 ekrana liste
  görünümünün yanında bir **ofis görünümü** ekler.
- **AGENTS.md** ve **v4** süreç belgelerindeki "iki bağımsız exact-head review" şartının reviewer tanımı: GOV-D26,
  GPT modelinin yaptığı review'un iki review'dan **biri** sayılmasına izin verir; iki review sayısı ve diğer kapılar
  değişmez.

Diğer bütün hükümler geçerlidir; özellikle #1382'deki AI-D78–AI-D89, AI-D5 (dış sağlayıcı veriyi saklamaz ve eğitimde
kullanmaz), AI-D12 (model şirket verisiyle eğitilmez), AI-D25, AI-D34, AI-D40, AI-D74/AI-D75 ve AI-D76 ile GOV-D21–GOV-D24 ve
#1380'deki GOV-D25 aynen sürer.

**Kaynak:** Sinan, 15 Aralık 2026 00:52–01:45 (İstanbul), Claude Code oturumu `session_015Usc2qbzjmmP5fNuYzLgFE`
("Sayfalama ve GPT model optimizasyonu"), AskUserQuestion kartları. Sinan'ın serbest cevapları aynen aktarılır; soru
metinleri ve seçenek açıklamaları anlamı korunarak kısaltılmıştır. "(Önerilen)" işaretleri soranındır. Bağlam: Sinan'ın
paylaştığı ekran kaydı (3B ofiste ajan robotları, iş panosu ve modeller arası çapraz denetimle karne; Claude Code'un
Codex üzerinden GPT'yi alt ajan olarak çağırması).

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması |
|---|---|---|---|
| S1 | ERP'de AI "Dijital Ekip" ajanlarını gösteren sayfa için ne yapılsın? (Öneri: 3B ofis yerine sade sayfa: rol kartları + Sırada/Yapılıyor/Onay bekliyor/Bitti panosu + karne.) | "Sade şekilde ama ofis görünümüde olsun, ve açılışa yetişsin" | Serbest cevap. Seçilmeyenler: "Açılıştan sonra, sade (Önerilen)" — önce açılış işleri, sonra karar, backend ve sade sayfa; sayfalama iş geçmişi ve onay kuyruğunda; "Şimdi tıklanabilir taslak" — kod yok, sahte verili taslak; "3B ofis görünümü" — videodaki gibi; pahalı, telefonda ağır, erişilebilirliği zayıf, önerilmedi; "Gerek yok" — ajanlar yalnız ilgili ekranlarda görünür. |
| S2 | GPT (videodaki "Astra") Claude oturumlarında alt ajan olarak nasıl kullanılsın? | "Chatgpt pro 200 aboneliğim var buna göre sol da kullanabilirsin astra da kullanabilirsin bu görevleri düşinme ve görevleri yazma hızına göre en mantıklı olanı seçebilir ve sürekli bütün oturumlar openai kullanmasına gerek yok görev dağılımı açısından bunları kullandırabilirsin amacım hem hız hem ai lar arası görev dağılımı ve senin kontrolünde hız ve token kullanımı limit yönetimi amaçlı, eğer bir işe yaramayacaksa yapmaya gerek yok, eğer işe yarar görüyorsan yapalım" | Serbest cevap. Seçilmeyenler: "Ucuz model kuralı + GPT review (Önerilen)" — keşif/okuma ucuz Claude modellerine, GPT ikinci bağımsız reviewer; "GPT review + mekanik işler" — test iskeleti, golden kontrolü ve log okuma da GPT'ye; "Sadece ucuz model kuralı" — OpenAI kurulumu yok; "Şimdilik hiçbiri" — açılıştan sonra tekrar bakılır. |
| S3 | 14 Aralık AI cevapları aynen karar dosyasına yazılsın mı? | Evet, aynen yaz (Önerilen) | Karar dosyası yazılır; eski kararların hangi maddesinin değiştiği açıkça yazılır; canlıda açma onayı Sinan'da kalır. Seçilmeyenler: "Yaz ama 1 Ocak'ta kapalı başlasın"; "Henüz yazma". Not: bu cevaplar #1382'de zaten kayıtlıdır; bu dosya yeniden yazmaz, teyit olarak kaydeder. |
| S4 | Dijital Ekip için 1 Ocak açılışına kadar ne yetişsin? | "Önerilerin ve hepsi" | Serbest cevap. Seçenekler: "Sayfa + rol kartı + karne + ofis (Önerilen)" — liste ve 2B ofis görünümü, rol kartları, pano, karne; kendi başına sipariş girme açılıştan sonra; "Hepsi 1 Ocak'a" — kendi başına iş girme dahil, süre dar, riskli; "Önce yalnız ekran taslağı" — sahte verili taslak. Okuma: AI-D85'in (#1382) 1 Ocak hedefi ve bayrak kuralıyla aynıdır; yeni hüküm doğurmaz. |
| S5 | Tutardan türetilen oranlar (brüt marj %, tahsilat gün sayısı gibi) buluta gidebilsin mi? | Evet, tutarla aynı sınıf (Önerilen) | Oranlar da tutar gibi buluta gidebilir; oran tutarlardan hesaplanabildiği için ayrı saklamak koruma sağlamaz. Seçilmeyen: "Hayır, oranlar yerelde kalsın". Not: #1382 AI-D78 aynı hükmü içerir; bu cevap teyittir. |
| S6 | İnsan onaylı AI sonuçlarının toplandığı yerel setle ileride şirket içi model eğitilebilsin mi? (Kartta "AI-D5: model şirket verisiyle eğitilmez" diye soruldu; bu hüküm AI-D12'dedir ve AI-D5'e atıf yapar.) | Şimdi yalnız topla, eğitim sonra (Önerilen) | Set şimdi toplanır ve değerlendirmede kullanılır; eğitim kararı şirket içi model kurulurken ayrıca sorulur; AI-D5 şimdilik sürer (AI-D12'deki eğitim yasağı). Seçilmeyenler: "Evet, yalnız şirket içi model eğitilebilir" — AI-D5 bu set ve yalnız şirket içi model için değişir; "Hayır, hiç eğitilmesin" — set yalnız değerlendirme/test için. |
| S7 | Riskli PR'lar (para, stok, yetki, migration, karar dosyaları) iki bağımsız review ister. GPT'nin (Astra) yaptığı review bunlardan biri sayılsın mı? | Evet, biri sayılsın (Önerilen) | Biri Claude alt ajanı, biri GPT olur; farklı model ailesi bağımsız göz sağlar; kayıtta model adı yazılır. Seçilmeyen: "Hayır, yalnız ek görüş" — iki review yine Claude alt ajanlarından gelir. |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| AI-D90 | Dijital Ekip ofis görünümü (S1, S4) | Dijital Ekip ekranı sade kalır ve bir **ofis görünümü** de olur: ajanlar birimlerine göre odalarda masalarında görünür; her masada durum (boşta / çalışıyor / onay bekliyor / hata) ve iş sayısı vardır; ajana dokununca rol kartı ve kuyruğu açılır. Liste görünümü erişilebilir ana görünüm olarak kalır; ofis görünümü aynı veriyi gösterir, yeni veri veya yetki açmaz. Ekran, AI-D87 gereği yalnız kullanıcıya açılmış ajanları gösterir. 1 Ocak hedefi AI-D85 gibidir: yetişmezse sonradan açılır, canlıya geçiş beklemez. Uygulama ayrıntısı (geri alınabilir): 2B izometrik çizim, yerleşim, animasyon yokluğu. Bu karar AI-D82'deki Dijital Ekip ekranına ofis görünümünü ekler. | Frontend (Dijital Ekip ekranı) |
| AI-D91 | Öğrenme setiyle eğitimin zamanı (S6) | AI-D79'daki (#1382) öğrenme ve deneme seti şimdi yalnız toplanır ve değerlendirmede kullanılır. Şirket içi modelin bu setle eğitilip eğitilmeyeceği, şirket içi model kurulurken Sinan'a ayrıca sorulur; o zamana kadar AI-D12'deki "model şirket verisiyle eğitilmez" hükmü ve AI-D5 aynen sürer. | AI öğrenme ve deneme seti |
| GOV-D26 | Geliştirmede GPT alt ajanı ve GPT review'u (S2, S7) | Claude oturumları, Sinan'ın ChatGPT Pro aboneliğiyle Codex CLI üzerinden GPT modellerini **alt ajan** olarak kullanabilir (ör. GPT-6.2-Sol hızlı işler, GPT-6.3-Astra zor analiz ve review). Hangi işin hangi modele gideceğini Claude, hız ve token/limit dengesine göre seçer; her oturum OpenAI kullanmak zorunda değildir; işe yaramayacak işte kullanılmaz. GPT'nin yazdığı içerik Claude doğrulamadan PR'a girmez. İki bağımsız exact-head review isteyen PR'larda (K3, governance/karar) review'lardan **biri** GPT modelinin review'u olabilir, diğeri Claude reviewer'dır; GPT review'u aynı imza biçimiyle ve model adıyla kaydedilir, PR yazarı GPT çıktısını kendi review'u diye imzalayamaz. Bu karar AGENTS.md/v4'teki bağımsız reviewer tanımını bu ölçüde genişletir; review sayısı, CI, merge ve insan kapıları değişmez. | Geliştirme süreci, `.claude/skills/gpt-subagent` |

## Sınırlar

- Bu dosya #1382'den (AI-D78–AI-D89) ve #1380'den (GOV-D25) sonra merge edilir; onlar değişirse bu dosyadaki
  atıflar yeniden kontrol edilir.
- Sorulmayan ve açık kalan kararlar (`NEEDS-SINAN`): GPT review'unun K1/K2'deki tek review'un yerine geçip
  geçemeyeceği (S7 iki review'lu PR'lar için soruldu).
- GPT alt ajanına gönderilen brief'e secret, `.env`, müşteri verisi ve AI-D75 gereği depo dışında tutulan AI güvenlik
  ayrıntısı konmaz; GPT ortam değişkenlerinden token okumayacak biçimde temizlenmiş ortamla çalıştırılır
  (`.claude/skills/gpt-subagent`).
- Ortam ağına OpenAI adreslerinin (`auth.openai.com`, `chatgpt.com`, `api.openai.com`) eklenmesi, 15 Aralık'ta aynı
  oturumda Sinan'ın kişisel ortamında, ortam değişikliği onay ekranından Sinan'ın onayıyla yapıldı (S2 cevabının
  uygulanması); ChatGPT girişi her yeni oturum makinesinde Sinan'ın cihaz koduyla yapılır.
- Bu dosya kod, test, seed, sözleşme, rol–yetki taslağı, `KARAR_SICILI` veya `ACIK_KARARLAR` değiştirmez; hiçbir
  `OPEN-*` kapatılmaz.
- İnsan kapıları değişmez: deployment, environment, secret, Settings etkinleştirme, grant/rol/Critical, production
  aktivasyonu (AI-D62, AI-D76 ve AI-D81 dahil), `OPEN-*` kapatma ve `.claude/settings.json`.
