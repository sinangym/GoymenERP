# Sinan Kararları — 15 Aralık 2026 (geliştirmede GPT alt ajanı ve GPT review'u)

Bu belge önceki karar dosyalarını silmez; GOV-D26'yı ekler. Açık PR #1380 GOV-D25'i kullandığı için numara GOV-D26'dır;
bu dosya #1380'e veya #1382'ye içerikçe bağlı değildir. Okuma (geri alınabilir): Codex CLI alt ajanı şerit dağılımını
değiştirmez (GOV-D25 dahil); GPT, işi alan şeridin oturumuna yardım eder, kendi şeridi olmaz. Değiştirilen önceki hükümler yalnız şunlardır; her biri ilgili
karar satırının Karar sütununda "Bu karar …" diye başlayan etken bir cümleyle de yazılıdır:

- **SAT-D13** ve onun teyit ettiği **ASSUMPTION-MERGE-1** (`SINAN_KARARLARI_2026-10-25_MERGE_YETKISI.md` M2; "Claude
  şeridi kendi PR'larında bağımsız review'u, yazarın bağlamını taşımayan ayrı bir ajan oturumuyla sağlar"): GOV-D26, iki
  bağımsız review isteyen PR'larda review'lardan birinin GPT modeli tarafından yapılmasına izin verir. "Yazarın
  bağlamını taşımama" şartı GPT review'u için de aynen sürer; review sayıları (K1/K2 bir, K3 ve governance iki) ve
  exact-head şartı değişmez.

Diğer bütün hükümler geçerlidir; özellikle AGENTS.md'nin mimari değişmezleri ve yasakları, GOV-D21–GOV-D24, AI-D75 (AI
güvenlik ayrıntısı depoya yazılmaz) ve insan kapıları aynen sürer.

**Kaynak:** Sinan, 15 Aralık 2026 00:52–02:05 (İstanbul), Claude Code oturumu `session_015Usc2qbzjmmP5fNuYzLgFE`;
kayıt Issue #1189 SINAN-CEVAP https://github.com/sinangym/GoymenERP/issues/1189#issuecomment-7732272685
("Sayfalama ve GPT model optimizasyonu"): AskUserQuestion kartları (S1, S2) ve serbest mesaj (S3). Sinan'ın serbest
cevapları aynen aktarılır; soru metinleri ve seçenek açıklamaları anlamı korunarak kısaltılmıştır. "(Önerilen)"
işaretleri soranındır. Bağlam: Sinan'ın paylaştığı ekran kaydı (Claude Code'un Codex üzerinden GPT'yi alt ajan olarak
çağırması). Aynı oturumun Dijital Ekip ile ilgili cevapları (ofis görünümü, öğrenme setiyle eğitimin zamanı, oranlar,
1 Ocak kapsamı) bu dosyada değildir; #1382'nin sahibi oturuma aktarılmıştır.

## Soru ve cevaplar

| # | Soru | Cevap | Seçilen seçeneğin açıklaması |
|---|---|---|---|
| S1 | GPT (videodaki "Astra") Claude oturumlarında alt ajan olarak nasıl kullanılsın? | "Chatgpt pro 200 aboneliğim var buna göre sol da kullanabilirsin astra da kullanabilirsin bu görevleri düşinme ve görevleri yazma hızına göre en mantıklı olanı seçebilir ve sürekli bütün oturumlar openai kullanmasına gerek yok görev dağılımı açısından bunları kullandırabilirsin amacım hem hız hem ai lar arası görev dağılımı ve senin kontrolünde hız ve token kullanımı limit yönetimi amaçlı, eğer bir işe yaramayacaksa yapmaya gerek yok, eğer işe yarar görüyorsan yapalım" | Serbest cevap. Seçilmeyenler: "Ucuz model kuralı + GPT review (Önerilen)" — keşif/okuma ucuz Claude modellerine, GPT ikinci bağımsız reviewer; "GPT review + mekanik işler" — test iskeleti, golden kontrolü ve log okuma da GPT'ye; "Sadece ucuz model kuralı" — OpenAI kurulumu yok; "Şimdilik hiçbiri" — açılıştan sonra tekrar bakılır. |
| S2 | Riskli PR'lar (para, stok, yetki, migration, karar dosyaları) iki bağımsız review ister. GPT'nin (Astra) yaptığı review bunlardan biri sayılsın mı? | Evet, biri sayılsın (Önerilen) | Biri Claude alt ajanı, biri GPT olur; farklı model ailesi bağımsız göz sağlar; kayıtta model adı yazılır. Seçilmeyen: "Hayır, yalnız ek görüş" — iki review yine Claude alt ajanlarından gelir. |
| S3 | (Serbest mesaj; soru sorulmadan) | "İlgili oturumlara bu yaptıklarımızı yapacaklarımıza ilet onlar devam etsin planlarına eklesin ve yeni özellik gibi openai modellerini kullabileceklerini bilsin buna göre görevlerini hızlandırmak ve token tüketimi açısından görevlerini farklı oturumlara openai modelleri ile dağıtabilirler, bu istediğim yapılabiliyormu, yapılması için gerekli ayar barsa bunlarıda yap ve bu yöntemi diğer oturumlara öğret, bu openai modellerini şuanda bu claude oturumlarında kullanarak hız ve token tüketimi açısından avantaj sağlayalım yani amaç sadece göymenerp içine kurmak değil, şuanda göymenerp kod yazılım test kontrol süreçlerini hızlandırmak" | Serbest mesaj. |

## Kararlar

| No | Konu | Karar | Etkilenen yer |
|---|---|---|---|
| GOV-D26 | Geliştirmede GPT alt ajanı ve GPT review'u (S1, S2, S3) | (a) Bütün GöymenERP Claude oturumları, Sinan'ın ChatGPT Pro aboneliğiyle Codex CLI üzerinden GPT modellerini **alt ajan** olarak kullanabilir; amaç kod, test ve review süreçlerini şimdi hızlandırmak ve Claude token/limit kullanımını dengelemektir. Hangi işin hangi modele gideceğini oturum hız ve token/limit dengesine göre seçer; her oturum OpenAI kullanmak zorunda değildir; işe yaramayacak işte kullanılmaz. Okuma (S1'deki "senin kontrolünde"): GPT'nin yazdığı kod veya metin Claude doğrulamadan PR'a girmez. (b) İki bağımsız review isteyen PR'larda review'lardan **biri** GPT modelinin review'u olabilir, diğeri Claude reviewer'dır. GPT review'u yazarın bağlamını taşımaz: imzalanacak commit'in ağaç kopyasında, yazarın görüşünü içermeyen standart brief'le yapılır (uygulama ayrıntısı, geri alınabilir: kopyanın çıkarılma yolu, standart brief metni ve `.claude/skills/gpt-subagent` yöntemi); çıktısı model adıyla kaydedilir (S2; uygulama ayrıntısı, geri alınabilir: çıktı değiştirilmeden, düşünme seviyesi, commit ve brief ile, yalnız AI-D75 bulgusu ayrıntısız); yazar GPT çıktısını kendi review'u diye imzalayamaz (okuma: SAT-D13'ün bağımsızlık şartı). Bu karar SAT-D13/ASSUMPTION-MERGE-1'deki "ayrı bir ajan oturumu" tanımını GPT review'unu kapsayacak biçimde genişletir; review sayıları, exact-head şartı, CI, merge ve insan kapıları değişmez. Okuma (geri alınabilir): S2 kartındaki "para, stok, yetki, migration, karar dosyaları" örnek sayılır; kural iki review isteyen bütün PR'lara uygulanır. | Geliştirme süreci, `.claude/skills/gpt-subagent`, review imzaları |

## Uygulama (15 Aralık; ağ ve kurulum Sinan'ın onayıyla, diğer maddeler uygulama ayrıntısı, geri alınabilir)

- goymenerp ortamının ağına `auth.openai.com`, `chatgpt.com`, `api.openai.com` eklendi ve ortama Codex CLI'ı kuran
  kurulum betiği eklendi; ikisi de ortam değişikliği onay ekranından Sinan'ın onayıyla yapıldı.
- GPT, oturumun token'larını okuyamaması için ayrı ve yetkisiz bir kullanıcıyla, temizlenmiş ortam değişkenleriyle ve
  commit ağacının birebir kopyası üzerinde çalışır (`.claude/skills/gpt-subagent/gpt.sh`). ChatGPT girişi her oturum
  makinesinde Sinan'ın cihaz koduyla yapılır.
- `-s read-only` sandbox'ı taşıyıcı kontroldür: GPT'nin komutlarının ağı yoktur. Oturum makinesinin ağ yolu oturumun
  yetkileriyle çalıştığından GPT ağ erişimli kipte (`danger-full-access` vb.) çalıştırılmaz.
- Sandbox Codex'in kendi uzak araçlarını kapsamaz: Sinan'ın ChatGPT girişiyle Codex, ChatGPT bağlayıcılarını (dış
  sistemlere yazabilen uzak araçlar), web, tarayıcı, eklenti ve alt ajan
  araçlarını sunar. `gpt.sh` bağlayıcı, web, tarayıcı ve eklenti araçlarını kapatır; GPT'nin dışarıya dokunan
  aracı kalmaz, komutları sandbox'taki kabukta çalışır (Codex bir alt ajan açarsa onun da araçları aynıdır).
  Kapatma doğrulanamazsa veya Codex sabitlenen sürümde değilse `gpt.sh` hiç çalışmaz; sürüm, araç listesi yeniden
  doğrulanmadan yükseltilmez.
- GPT kendi ChatGPT giriş dosyasını okuyabildiğinden `gpt.sh` çıktıyı ve günlüğü, o dosyadaki bir değeri (bazı
  kodlanmış hâlleri dahil), bilinen bir token biçimini ya da commit'te geçmeyen uzun opak bir diziyi içeriyorsa vermez (exit 3). Hiçbir otomatik kontrol her dönüşümü yakalayamadığından çıktıyı PR'a yazan oturum onu önce okur; şüphede
  yazmaz, `gpt.sh logout` ile GPT'nin girişini kapatır, Sinan'dan ChatGPT tarafında da oturumları kapatmasını ve yeni cihaz koduyla giriş yapmasını ister.
- Aktif 9 GöymenERP oturumuna yöntem ve kurallar, GOV-D26 tren-12 ile main'e girdikten sonra iletilir (kural o zaman
  yürürlüğe girer).

## Sınırlar

- Sorulmayan ve açık kalan kararlar (`NEEDS-SINAN`): GPT review'unun K1/K2'deki tek review'un yerine geçip
  geçemeyeceği (S2 iki review'lu PR'lar için soruldu; K1/K2'de GPT yalnız ek görüştür).
- GPT'ye gönderilen brief'e secret, `.env`, müşteri verisi ve AI-D75 gereği depo dışında tutulan AI güvenlik
  ayrıntısı konmaz. Depo herkese açıktır; brief'le GPT'ye yalnız depo içeriği verilir (GPT ayrıca kendi ChatGPT
  girişini okuyabilir; çıktı bu yüzden gizli bilgi kontrolünden geçer).
- Bu dosya kod, test, seed, sözleşme, rol–yetki taslağı, `KARAR_SICILI` veya `ACIK_KARARLAR` değiştirmez; hiçbir
  `OPEN-*` kapatılmaz.
- GOV-D26, M3'teki (`SINAN_KARARLARI_2026-10-25_MERGE_YETKISI.md`) "gerçek sağlayıcı, bütçe/ücretli servis" kapısını
  yalnız Sinan'ın S1/S3 cevaplarıyla ve yalnız **geliştirme aracı** için (Sinan'ın kendi ChatGPT Pro aboneliği,
  Codex CLI) geçer; ürünün AI sağlayıcılarına, ücretli API anahtarına veya bütçeye genişlemez. Depoya `config.toml`
  eklenmez.
- İnsan kapıları değişmez: deployment, environment, secret, Settings etkinleştirme, grant/rol/Critical, production
  aktivasyonu, gerçek sağlayıcı, bütçe/ücretli servis, `config.toml`, `OPEN-*` kapatma ve `.claude/settings.json`.
