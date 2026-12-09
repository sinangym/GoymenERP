# 19b — Yerel ses, kontrollü dış API erişimi ve planla-ve-göster: araştırma notu

> **Durum: ARAŞTIRMA / ÖNERİ. Karar değildir.** Tarih: 9 Aralık 2026. Repo: salt-okur, HEAD `453c8ae`.
> Kurulum, model indirme ve gerçek AI API çağrısı **yapılmadı**. Bu not, `19_AI_LAB_VE_GOLDEN_SET_SPEC.md` §7'nin
> işaret ettiği "ayrı araştırma notu"dur.
>
> **Etiketler:**
> - **[D]**: sayfa bu oturumda açıldı ve okundu (URL + 9 Aralık 2026 erişimi), ya da repo kodu okundu (dosya:satır).
> - **[D-özet]**: yalnız arama motoru özeti; sayfa açılamadı. Kaynak URL verilir. Karardan önce sayfa açılmalı.
> - **[D-önceki]**: önceki ajan kanıtı (`kanit/voice_onprem.md`); bu oturumda yeniden açılmadı.
> - **[Ç]**: çıkarım. **[Ön]**: öneri. **doğrulanmadı**: kaynak bulunamadı.
>
> **Hiçbir sayı bu oturumda ölçülmedi.** Gecikme, RTF ve WER değerleri yayınlanmış kaynaklardan alındı; donanımı ve
> koşulu yanlarında yazılıdır.
>
> **Ağ kısıtı (bu oturum):** `platform.openai.com`, `developers.openai.com`, `openai.com`, `privacy.claude.com`
> çözümlenmedi. Bu yüzden OpenAI politikaları ve Anthropic'in ticari saklama sayfası **[D-özet]** düzeyindedir.
> Açılabilmesi için bu alan adlarının oturumun ağ ayarında izinli olması gerekir. Açılan sayfalar: `platform.claude.com`
> ve `github.com`.

## 0. Bağlayıcı çerçeve ve önceki işlere düzeltmeler

**Bağlayıcı kararlar** (`docs/decisions/SINAN_KARARLARI_2026-12-06_ACILIS_HAZIRLIK.md:231-233`) [D]:
- **AI-D62**: Anthropic ve OpenAI karşılaştırması Şubat 2027'de test ortamında yapılır. AI canlıda (1 Ocak 2027) kapalı başlar.
- **AI-D63**: şirket içi model şimdilik kurulmaz. GPU/donanım alımı canlıdan sonra; alım insan kapısıdır.
- **AI-D64**: buluta yalnız kişisel veri içermeyen sorular gider. Kişi adı ya da para tutarı geçen içerik buluta **hiç** gitmez ve sistem bunu reddeder. Maske yalnız ek emniyettir.
- ERP on-prem, internete kapalı, yalnız VPN. **Hiçbir seçenekte dışarıdan erişilebilir olmaz.**

**Önceki dosyalara düzeltmeler:**

| # | Dosya | Sorun | Düzeltme |
|---|---|---|---|
| 1 | `kanit/voice_onprem.md` §3 | Akış, `[CARI_1]`, `[KISI_1]`, `[TUTAR_1]` yer tutucularıyla maskelenmiş metnin bulut LLM'e gidebileceğini varsayıyor | AI-D64'e aykırı. Soru metninde ad ya da tutar **tespit edilirse** bulut rotası reddedilir; maske yalnız tespitin kaçırdığını yakalamak içindir. `19_...` §7.1 bunu düzeltmişti, bu not teyit eder. §3 diyagramındaki "redaction → cloud LLM" adımı "**ret** → yalnız yerel/deterministik seçenek" olarak okunmalı [Ç] |
| 2 | `anthropic_ai/08_SESLI_ASISTAN...` §3 | Birincil STT adayı bulut Azure (AB bölgesi). Phrase list'e müşteri/tedarikçi ticari unvanları konuyor. TTS de bulut | (a) Phrase list'e ana veri adlarını koymak, adları toplu olarak buluta göndermek demektir: AI-D64 metnine açıkça aykırı [Ç]. (b) Ses kaydı, söylenen adı ve tutarı içerir. Ses metne dönmeden yerelde denetlenemez, yani sistem AI-D64'ün istediği **reddi** yapamaz. Bu yüzden bulut STT, AI-D64'ün yalnız amacına değil **metnine** de takılır [Ç]. (c) Bulut TTS'e giden cevap metni tutar içerir [Ç]. Açık karar **D-21** (§5) |
| 3 | `19_...` §7.3 (düzeltildi, PR #1280) | "tek yol olan `IAiGatewayV1.ComposeAsync`" | Bugün **iki** dış model çağrı noktası var: planlayıcı `IAiModelProviderV1.PlanAsync` (`AiAskService.cs:158` → `ExternalAiModelProvider.cs:90-137` → `IAiExternalTransportV1`) ve gateway üzerinden composer (`AiGateway.cs:109`). Planlayıcı çağrısı gateway'in politika, rota ve bütçe adımlarından **geçmez** (gateway yalnız `ComposeAsync` içinde bütçe ayırır). Kodda henüz dış composer yok, yalnız `Fake` composer'lar var [D]. Bkz. §3.2 |
| 4 | `03_SES_DUZELTME.md` §1 | "AI-D63 LLM içindir" ilke olarak yazılmış | Bu bir yorumdur ve 03 de onay istediğini söylüyor. Ayrıca kapsam STT ile sınırlı değil: TTS ve yerel NER (isim tespiti) de birer ML modelidir. D-14'ün kapsamı genişletilmeli (§5) |

---

## 1. Yerel (on-prem, önce CPU) Türkçe STT ve TTS

### 1.1 STT seçenekleri

| Seçenek | Lisans (SPDX); ağırlık lisansı ayrı | Çevrimdışı | Donanım | Türkçe kalite kanıtı | Entegrasyon |
|---|---|---|---|---|---|
| **whisper.cpp** | Kod `MIT` [D: github.com/ggml-org/whisper.cpp]. Ağırlık: OpenAI Whisper `MIT` [D-önceki: openai/whisper] | Evet. Bağımlılıksız C/C++ [D] | Bellek: tiny ≈273 MB, base ≈388 MB, small ≈852 MB, medium ≈2,1 GB, large ≈3,9 GB; disk 75 MiB / 142 MiB / 466 MiB / 1,5 GiB / 2,9 GiB [D]. CPU: AVX (x86), NEON, VSX; OpenBLAS ile enkoder hızlandırma [D] | Model ne ise o (aşağıdaki Whisper satırı) | Sunucuda .NET içinden **Whisper.net** (`MIT`, NuGet) [D-önceki], ya da ayrı süreç. WASM örnekleri var (whisper.wasm, stream.wasm) [D] |
| **faster-whisper** (CTranslate2) | `MIT` [D: github.com/SYSTRAN/faster-whisper]. Ağırlık: Whisper `MIT` | Evet | CPU tablosu (small, 8 iş parçacığı, Intel i7-12700K, beam 5): fp32 2m37s / 2257 MB; **int8 1m42s / 1477 MB**; int8 batch 8: 51 s / 3608 MB [D]. Ses uzunluğu 13 dk [D-önceki] → int8 RTF ≈ 0,13 [Ç, aritmetik] | Aynı | Python. Yerel yan servis (loopback HTTP/gRPC) [Ç]. Silero VAD yerleşik (`vad_filter=True`) [D] |
| **Whisper large-v3 / large-v3-turbo** (model) | `MIT` (kod + ağırlık) [D-önceki] | Evet | large ≈1550M parametre, turbo ≈809M [D-önceki] | large-v3, sıfır atış: **FLEURS test WER %6,04; Common Voice test WER %7,67** (tek makale, kendi normalizasyonu, greedy) [D-özet: arxiv.org/pdf/2611.03605]. CER: FLEURS %2,42, CV25 %5,15 [D-özet: huggingface.co/BuzzASR/turkish]. Whisper makalesinin resmî Türkçe satırı **doğrulanmadı** | CPU'da büyük modeller etkileşimli kullanım için yavaş olabilir (aşağıdaki not) |
| **Vosk** `vosk-model-small-tr-0.3` | Model listesinde `Apache-2.0` [D-özet: alphacephei.com/vosk/models] | Evet | 35 MB; "Android ve Raspberry Pi için hafif" [D-özet] | Resmî WER "TBD" [D-özet]. MediaSpeech makalesi Vosk Türkçe için WER 0,3050 bildiriyor; model sürümü belirtilmemiş [D-özet: huggingface.co/papers/2103.16193] | C# bağlayıcısı var [Ç]. **Yalnız taban çizgisi (alt sınır) olarak** ölçülür; ERP için zayıf [Ç] |
| **sherpa-onnx** + topluluk Türkçe modelleri | Çalışma zamanı `Apache-2.0` [D-önceki]. Türkçe modellerin (seda, duxx, ufakzeka) lisansı **doğrulanmadı** | Evet | Küçük akış modelleri (onlarca MB) [Ç] | Topluluk iddiaları, doğrulanmadı | Lisans netleşmeden pilot dışı |
| **Chrome Web Speech API** (`SpeechRecognition`) | Tarayıcı özelliği | **Hayır (varsayılan).** MDN: "On some browsers, like Chrome, using Speech Recognition on a web page involves a server-based recognition engine. Your audio is sent to a web service for recognition processing, so it won't work offline." [D-özet: developer.mozilla.org/docs/Web/API/SpeechRecognition] | İstemci | — | **Kullanılmaz.** Ses Google sunucusuna gider: AI-D64 ile bağdaşmaz [Ç]. Yeni `processLocally` özelliği deneysel. `false` (varsayılan) ise tanıma bulutta olabilir [D-özet: MDN processLocally, W3C TAG #1189]. Dil paketi `install()` ile indirilir (istemcinin internete çıkması gerekir), Türkçe cihaz içi desteği **doğrulanmadı**. Bu yol tarayıcı üreticisinin denetiminde kalır [Ç] |
| Azure disconnected container | Ticari | Evet (yerelde konteyner) | Başvuru + yıllık taahhüt [D-önceki, D-özet] | tr-TR etiketi görüldü [D-önceki] | Yerelde çalıştığı için AI-D64 açısından "bulut" değildir [Ç]. Fiyat yok. Bu notta derinleştirilmedi |

**Kısa ses ve CPU notu [Ç]:** Yayınlanmış RTF değerleri uzun ses (13 dk) içindir. Bas-konuş ifadeleri 3–8 sn sürer. Whisper
enkoderi ise sabit 30 sn'lik pencere işler. Bu yüzden kısa klipte gecikme RTF'den çok bu sabit maliyete bağlıdır.
Önceki kanıtta whisper.cpp enkoder ölçümü: Ryzen 9 5950X'te 8 iş parçacığıyla bir 30 sn penceresi small için 1,4 sn,
large için 8,1 sn [D-önceki: whisper.cpp issue #89]. Hedef sunucuda sayı **yoktur**. Pilotta ölçülmelidir.

**Ses vurgu listesi (vocabulary) [Ön]:** Whisper `initial_prompt`/hotwords yalnız **yerel** motorda kullanılır. Pilotta
yalnız genel alan terimleri konur ("ERW", "HRC", "dilme", "fire", "S235JR"). Ana veri adları konmaz. Ad düzeltmesi
gerekiyorsa STT sonrası yerel bulanık eşleme yapılır. Bu konu D-14'e bağlıdır.

### 1.2 TTS seçenekleri

| Seçenek | Lisans (motor / ses ayrı) | Çevrimdışı | Donanım | Türkçe kalite | Not |
|---|---|---|---|---|---|
| **Piper** (`OHF-Voice/piper1-gpl`) | Motor `GPL-3.0` (`-only` mi `-or-later` mı **doğrulanmadı**) [D-önceki]. Fonemleyici espeak-ng `GPL-3.0-or-later` [D-önceki] | Evet | CPU'da gerçek zamanlı. Farsça bir ses için i7-1255U'da RTF ≈0,15 iddiası [D-önceki, ikincil kaynak] | Hazır sesler: `tr_TR-dfki-medium`, `tr_TR-fettah-medium`, `tr_TR-fahrettin-medium` | **Ses lisansları:** Piper'ın ticari kullanım sayfası, eğitim zincirinin tamamı ticari kullanıma izin veren sesleri listeler. **Hiçbir tr_TR sesi listede değil.** Sayfa ayrıca "The Piper project grants no license over voice models" der [D: github.com/OHF-Voice/piper1-gpl/blob/main/docs/COMMERCIAL_USE.md]. dfki: `CC-BY-NC-SA-4.0` (ticari değil) [D-özet: ssdnodes.com karşılaştırması; resmî kart açılamadı]. fettah: kartta veri kümesi CC0 deniyor, eğitim tabanı görülmedi [D-önceki]. fahrettin: lisans **bulunamadı**. Depo düzeyindeki "MIT" etiketi tek tek sesleri kapsamaz [D-özet]. Sonuç: hazır Türkçe Piper sesi **temiz değil**. Dahili kullanım ve dağıtım yokken GPL yükümlülüğü doğmaz (çıkarım, hukuki görüş değil) |
| **Coqui XTTS-v2** | Ağırlık: Coqui Public Model License 1.0.0 (SPDX listesinde yok, `LicenseRef-CPML`). **Yalnız ticari olmayan kullanım**; çıktılar da kapsamda [D-özet: huggingface.co/coqui/XTTS-v2 LICENSE.txt]. Kod (idiap çatalı) `MPL-2.0` [D-önceki] | Evet | GPU önerilir [Ç] | Türkçe dahil 17 dil [D-önceki] | **Elenir.** Ticari lisans bulunamıyor; Coqui şirketi kapandı [D-özet, ikincil kaynak] |
| **Windows yerleşik ses** (SAPI 5 / OneCore) | Windows lisansının parçası (tescilli). Sunucu uygulamasında kullanım koşulları **doğrulanmadı** | Evet | CPU | Narrator ek A tablosunda Türkçe için erkek ses **Tolga** var, kadın ses yok [D-özet: support.microsoft.com, Narrator appendix A] | Yalnız Windows. .NET'te `System.Speech` (yalnız Windows) veya `Windows.Media.SpeechSynthesis` [Ç]. Windows Server'da Türkçe sesin bulunup bulunmadığı **doğrulanmadı**. Kalite eski nesil [Ç] |
| **Tarayıcı `speechSynthesis`** (istemcide) | Tarayıcı + işletim sistemi sesleri | Yerel ses seçilirse evet | İstemci | İstemcideki işletim sistemi sesi (Windows'ta Tolga) | [Ön] Ara seçenek olarak değerlendirilebilir: cevap metni (tutar dahil) kullanıcının cihazında kalır. **Yalnız `SpeechSynthesisVoice.localService === true` olan sesler** kullanılmalı. Chrome masaüstünde ağ sesleri de listelenir [Ç; MDN sayfası bu oturumda açılmadı]. Ses tutarsızdır (cihaza göre değişir) |
| FreyaTTS-small | `Apache-2.0` (kart) [D-önceki/D-özet] | Evet | Muhtemelen GPU [Ç] | Kart: Freya-TR-Eval'de WER %8,0 [D-önceki] | Ticari kullanılabilir aday. CPU gecikmesi bilinmiyor |
| eSpeak NG | `GPL-3.0-or-later` [D-önceki] | Evet | Çok hafif | Formant sentezi, robotik [D-önceki] | Yalnız acil durum yedeği |
| Kendi Piper sesimiz | Ses sanatçısı sözleşmesi + `nl_BE-rdh-medium` (CC0) tabanı [D-önceki] | Evet | Eğitim için GPU | — | AI-D63 donanım kapısına takılır. Canlı sonrası konu |

### 1.3 Entegrasyon yolu: sunucu mu, tarayıcı mı? [Ön]

| Yol | Artı | Eksi | Öneri |
|---|---|---|---|
| Sunucuda ayrı "konuşma servisi" (whisper.cpp/Whisper.net ya da faster-whisper), ERP ağında, **dışa çıkışı güvenlik duvarıyla kapalı** | Tek model sürümü, ölçülebilir, istemciye model indirilmez. Ses kaydı saklanmaz | Sunucu CPU'su paylaşılır | **Pilot ve canlı için önerilen** |
| Tarayıcıda WASM (whisper.wasm) | Ses cihazdan çıkmaz | Her istemciye ≈466 MiB (small) model indirmesi [D: disk boyutu]. İstemci CPU'su değişken. Ölçüm zor | Yalnız deney |
| Chrome Web Speech | Kolay | Ses Google'a gider | **Yasak.** Ön yüz kaynağında `SpeechRecognition`/`webkitSpeechRecognition` kullanımını yasaklayan statik test önerilir [Ön] |

Akış (03 §2 ile aynı, tek fark vurgulandı): bas-konuş → yerel STT → **düzenlenebilir transkript** → yazılı soru ile
**aynı** AI-D64 denetimi → (bulut açıksa) planla-ve-göster (§3) → yerel render → yerel TTS (ya da `localService` ses).

### 1.4 AI-D63 yorumu: STT modeli "şirket içi model" mi? (açık karar D-14)

- AI-D63 metni "Şirket içi model şimdilik kurulmaz" der ve GPU/donanım kararına bağlanır [D]. Kodda
  `AiModelPlacementV1.OnPremises`, "company-internal model (OPEN-014)" olarak tanımlı ve LLM composer rotasıdır
  (`AiGatewayVocabularyV1.cs`) [D]. STT bu rotadan geçmez; bir giriş aygıtı gibi çalışır [Ç].
- Lafzi okumada STT, TTS ve isim tespiti için yerel NER (ör. BERTurk, MIT [D-özet]) da "model"dir. Amaçsal okumada
  AI-D63, LLM ve GPU yatırımı içindir [Ç].
- Bu not karar **vermez**. D-14 kapsamının "yerel yardımcı ML modelleri (STT, TTS, NER)" olarak genişletilmesi
  önerilir (§5).

### 1.5 CPU pilot planı (yalnız sentetik ses; şimdi kurulum yok) [Ön]

**Ön koşul:** D-14 için en az "test ortamında CPU pilotuna izin" (seçenek c). Kurulum yalnız test sunucusunda yapılır,
ağdan yalıtılır, model dosyaları imzalı/özet kontrollü olarak içeri alınır.

1. **Sentetik ses üretimi (gerçek insan sesi yok):**
   - Kaynak: lisansı temiz bir yerel TTS. Dahili kullanım için eSpeak NG, ya da lisansı doğrulanırsa FreyaTTS.
     Lisansı temiz olmayan Piper Türkçe sesleri ve XTTS kullanılmaz.
   - Not: TTS ile üretilmiş ses STT için kolaydır, ölçülen WER **iyimser bir sınırdır** [Ç]. Gerçek konuşmacıyla
     doğrulama ayrı bir insan kapısıdır (izinli kayıt, KVKK açık rıza; D-25).
   - Gürültü: konuşma içermeyen ortam gürültüsü (fabrika makinesi) eklenebilir. Gürültü kaydında konuşma olmamalı.
     Hazır gürültü veri kümelerinin lisansı **doğrulanmadı**.
2. **Çelik alanı ifade listesi (≈150–300 ifade, tümü `SENTETIK`):**
   - Ürün ve ölçü: "40x40x2 kutu profil", "HRC rulo 3 milimetre", "ERW boru", "S235JR", "dilme hattı", "fire oranı".
   - Belge ve kod: "S-26-04812 nolu sipariş", "irsaliye", "sevkiyat".
   - Miktar ve tarih: "on iki ton", "üç bin iki yüz kilo", "yarın", "15 Ocak".
   - AI-D64 tetikleyicileri (uydurma ve ana veride olmayan adlar, sözlü tutarlar): "Kerem Tanrıverdi'nin
     siparişleri", "iki yüz elli bin lira", "1,5 milyon TL". Beklenen: STT çıktısında denetim bunları **yakalar**.
   - Yanlış pozitif örnekleri: "Ali Paşa Caddesi şubesi", "%15 iskonto", "Satış Müdürü".
3. **Motorlar ve ayarlar:** faster-whisper small/medium/large-v3-turbo int8; whisper.cpp aynı modeller (q5/q8);
   taban çizgisi Vosk small-tr-0.3. `language=tr` sabit, beam 1 ve 5, VAD açık, `initial_prompt` yalnız genel terimler.
4. **Ölçütler:** §6'daki STT/TTS satırları. Her sayı donanım (CPU modeli, çekirdek, RAM), model, nicemleme ve ayarla
   birlikte raporlanır.
5. **Çıktı:** JSON + Markdown rapor. Ses dosyaları sentetik olduğu için saklanabilir, ama ses kaydı üretim akışında
   saklanmaz.

---

## 2. Kontrollü dış API erişimi (AI-D62 test ortamı ve olası canlı)

### 2.1 Mimari seçenekler (02 §5 A/B/C ile eşleme)

| Bileşen | A (ERP'den proxy ile doğrudan) | B (ayrı AI erişim servisi) | C (yalıtılmış test ağı) |
|---|---|---|---|
| ERP sunucusunun dış çıkışı | Var (proxy üzerinden) | **Yok** | ERP yok; sentetik test ortamı |
| Gelen (inbound) bağlantı | Yok | Yok. Servis yalnız ERP alt ağından 443 kabul eder | Yok |
| ERP ↔ erişim servisi | — | **mTLS**: ERP istemci sertifikası; servis yalnız bu sertifikayı kabul eder [Ön] | — |
| Sağlayıcı anahtarı nerede | ERP | **Yalnız erişim serviside** (gizli anahtar deposu) [Ön] | Test ortamı; Sinan girer (AI-D62) |
| AI-D64 denetimi | ERP içinde | ERP içinde **ve** serviste yeniden (savunma derinliği) [Ön] | Test koşucusunda |
| Allowlist | Proxy: `api.anthropic.com`, `api.openai.com` (ya da `eu.api.openai.com`) | Aynı, proxy servis ile internet arasında | Aynı |
| TLS denetimi (interception) | Önerilmez | **Önerilmez**: proxy gövdeyi görmezse metni kaydedemez [Ç] | — |
| Öneri | Canlı için **hayır** | **Canlı için** (ileride, Sinan kararıyla) | **AI-D62 Şubat 2027 için** |

**Ağ ayrıntıları [Ön]:**
- Güvenlik duvarı: ERP alt ağı → erişim servisi:443 (mTLS). Erişim servisi → çıkış proxy'si. Proxy → internet 443,
  yalnız allowlist'teki FQDN'ler (CONNECT ana bilgisayar adı + SNI kontrolü). Diğer her şey reddedilir.
- Anthropic gelen IP'leri sabittir ve yayınlanır: IPv4 `160.79.104.0/23`, `153.61.224.0/22`; IPv6 `2607:6bc0::/48`.
  "These addresses will not change without notice." [D: platform.claude.com/docs/en/api/ip-addresses]. FQDN
  allowlist'e ek olarak IP kısıtı konabilir. OpenAI IP aralıkları **doğrulanmadı**.
- Servis görevi dar tutulur: istek boyutu sınırı, hız sınırı, tek tuşla kapatma, yalnız izinli uç nokta
  (`/v1/messages` ya da OpenAI karşılığı). Files, Batch, MCP connector, code execution yolları servis tarafında
  engellenir [Ön].
- Bugünkü kodla uyum: `IAiExternalTransportV1` tek dış çıkış noktasıdır ve varsayılanı `NoEgressAiExternalTransport`
  (`AiExternalTransport.cs:24-38`, `AiRuntimeServiceCollectionExtensions.cs:46`) [D]. B seçeneğinde ERP'deki taşıma
  doğrudan sağlayıcıya değil erişim servisine gider. Anahtar ERP'den çıkar [Ön].

### 2.2 Sağlayıcı saklama, eğitim ve bölge politikaları

| Konu | Anthropic | OpenAI |
|---|---|---|
| Eğitimde kullanım | "Retained data is never used for model training without your express permission." [D: platform.claude.com/docs/en/manage-claude/api-and-data-retention, 9 Ara 2026] | API verisi 1 Mart 2023'ten beri, müşteri açıkça katılmadıkça eğitimde kullanılmaz [D-özet: developers.openai.com/api/docs/guides/your-data; techcrunch.com, 1 Mart 2023] |
| Varsayılan saklama | API girdi/çıktısı alındıktan ya da üretildikten sonra 30 gün içinde silinir; istisnalar var (Files API, ZDR anlaşması, kullanım politikası, yasa) [D-özet: privacy.claude.com/en/articles/7996866]. Doküman sayfası: "Conversation content ... is not retained by default; the exception is Covered Models, which require 30-day retention." [D]. İki ifade birbirinden farklı. Sözleşmede netleştirilmeli | Kötüye kullanım izleme kayıtları varsayılan olarak 30 güne kadar saklanır [D-özet: developers.openai.com/.../your-data] |
| Sıfır saklama (ZDR) | Legacy ZDR satış ekibiyle, organizasyon bazında açılır [D]. Kapsam: Messages ve Token Counting API'leri. Yapılandırılmış çıktı ve `strict` tool use "Yes (qualified)": yalnız JSON şeması 24 saate kadar önbellekte [D]. **Kapsam dışı:** Batch (29 gün), Files, MCP connector, code execution, programmatic tool calling, Agent Skills, Managed Agents, message threads, Console [D] | ZDR ve Modified Abuse Monitoring OpenAI'ın ön onayına tabi; bazı uç noktalar ZDR'de bile uygulama durumu saklayabilir [D-özet] |
| ZDR'de bile saklama | Otomatik güvenlik sistemi işaretlerse girdi/çıktı 2 yıla kadar saklanabilir [D] | Yasa veya güvenlik gerekirse daha uzun [D-özet] |
| Model kısıtı | Fable 5.x ve Mythos 5.x "Covered Models": 30 gün saklama zorunlu; Legacy ZDR altında kullanılamaz (Anthropic açıkça izin vermedikçe) [D] | doğrulanmadı |
| Bölge | `inference_geo` yalnız `global` (varsayılan) ve `us`; workspace geo yalnız `us`. `us` fiyatı 1,1 kat [D: platform.claude.com/docs/en/manage-claude/data-residency]. **AB/TR seçeneği yok** [D] | AB veri yerleşimi: proje oluşturulurken seçilir, `eu.api.openai.com` alan adıyla çağrılır, sonradan değişmez. Bazı modellerde AB'de işleme seçilebilir. 5 Mart 2026 sonrası modellerde %10 ek ücret. Bölgesel işleme desteklenmiyorsa içerik bölge dışında işlenebilir [D-özet: developers.openai.com/api/docs/guides/data-residency]. Türkiye bölgesi listede görülmedi [D-özet] |
| Tarayıcıdan çağrı | ZDR organizasyonlarında CORS reddedilir; çağrı arka uçtan yapılır [D] | — |

**AI-D5 bağlantısı [Ç]:** AI-D64 kişisel veriyi dışarıda tutar, ama AI-D5 (saklamama ve eğitimde kullanmama kanıtı)
**aynen sürer**. AI-D62 soru listesine şunlar eklenmeli [Ön]: ZDR/MAM onayı ve kapsamı, işaretlenmiş içerik süresi,
30 günlük saklama ile doküman ifadesi arasındaki fark, Covered Model kısıtı, OpenAI AB projesinde ZDR'nin geçerli olup
olmadığı (2025 basın haberi "AB yerleşiminde sıfır saklama" diyor [D-özet: techcrunch.com, 6 Şubat 2025]; güncel
resmî dokümanda bu şart **doğrulanmadı**).

**Karşılaştırmada kullanılacak özellikler [Ön]:** Anthropic tarafında yalnız ZDR kapsamındaki Messages API + client
tools + `strict` tool use. OpenAI tarafında eşdeğeri (Chat Completions veya `store=false` ile Responses); ZDR kapsamı
**doğrulanmadı**. İki tarafta da Files, Batch, MCP connector ve sunucu tarafı araçlar kullanılmaz.

### 2.3 Soru metnini saklamadan denetim kaydı [Ön]

Bugün soru, araç sonucu ve cevap metni saklanmıyor (02 §2) [D-önceki]. Dış erişim açıldığında da kayıt alanları:
- **Yaz:** correlation/causation kimliği, actor (iç kimlik), CompanyId, özellik, görev türü, sağlayıcı, model, politika
  sürümü, planlanan araç kimlikleri ve sürümleri, AI-D64 karar kodu (`allowed` / `refused_pre_egress` +
  `personal_data_detected` alt türü: ad/tutar), veri sınıfı, token sayıları, gecikme, HTTP durumu, sağlayıcı istek
  kimliği, bayt sayısı.
- **Yazma:** soru metni, şablon metni, araç argüman değerleri, araç sonuçları, cevap metni.
- **Soru özeti (hash) tutma:** kısa sorular sözlük saldırısıyla geri bulunabilir [Ç]. Tekrar tespiti gerekirse dönen
  anahtarlı HMAC ayrı karardır (D-26).
- Proxy günlüğü yalnız ana bilgisayar adı, zaman ve bayt tutar. TLS denetimi olmadığı için gövdeyi göremez [Ç].
- OpenTelemetry span etiketlerine metin konmaz (02 §4 matrisi).

---

## 3. Planla-ve-göster mimarisi

### 3.1 Yayınlanmış örüntüler

| Kaynak | Ne diyor | Bizdeki karşılığı |
|---|---|---|
| Anthropic tool use [D: platform.claude.com/docs/en/agents-and-tools/tool-use/overview] | Client tools uygulamada çalışır. Model `tool_use` döner, uygulama çalıştırır, sonucu bir sonraki istekte `tool_result` olarak **modele geri gönderir**. `strict: true` çağrının şemaya tam uymasını sağlar. `tool_choice` ile araç zorlanabilir | Planlama adımı aynı. **Fark:** biz sonucu modele geri **göndermeyiz** (§3.3). Standart döngüden bilinçli sapma |
| Anthropic ZDR tablosu [D] | `strict` tool use ve yapılandırılmış çıktı ZDR'de "qualified": şema 24 saate kadar önbellekte | Şemada (enum, const, pattern) ad veya tutar olmamalı [Ç]. Sayfadaki PHI uyarısının bizdeki karşılığı |
| OpenAI function calling `strict: true` / Structured Outputs | Çıktı geliştiricinin JSON şemasına uyar [D-özet: openai.com/index/introducing-structured-outputs-in-the-api]. Şema alt kümesi sınırlı [D-özet] | Aynı plan şeması iki sağlayıcıda kullanılır. AI-D62'de eşit koşul sağlar |
| OpenAI Agents SDK human-in-the-loop | `needs_approval` ile araç çağrısı duraklatılır, onay sonrası devam eder. Karar fonksiyonu güvenle değerlendirilemezse kapalı başarısız olur [D-özet: openai.github.io/openai-agents-python/human_in_the_loop] | Yazma işlemleri modelde değil, sahip ekranda insan onayıyla yapılır. Ajan çerçevesi gerekmez |
| Plan-Then-Execute ve Action-Selector örüntüleri (Beurer-Kellner ve diğ., arXiv 2506.08837, Haziran 2025) | Model, güvenilmeyen veriyi görmeden önce sabit bir araç çağrısı listesi üretir. Enjekte edilen içerik argümanları etkileyebilir ama yeni eylem ekleyemez [D-özet] | Bizim plan adımı. Ek olarak sonuçlar modele hiç dönmez |
| CaMeL (Debenedetti ve diğ., arXiv 2503.18813, Google DeepMind, Mart 2025) | Ayrıcalıklı LLM yalnız kullanıcının güvenilir isteğinden plan üretir, veri değerlerini görmez. Kontrol akışı ile veri akışı ayrılır. Yetenekler (capabilities) özel verinin yetkisiz akışını engeller [D-özet] | En yakın örüntü: bulut LLM = ayrıcalıklı planlayıcı. Değerler yerelde değişken (slot) olarak taşınır |
| MCP elicitation | Sunucu, kullanıcıdan yapılandırılmış girdi ister. Form modunda gizli bilgi (parola, anahtar, ödeme) istenmez; bunun için URL modu var (2025-11-25) [D-özet: modelcontextprotocol.io/specification/.../client/elicitation] | "Eksik parametre" durumunda kullanıcıdan **yerel seçici** ile seçim istenir (ör. cari seçimi). Adı bulut görmez. MCP kurulmaz; yalnız örüntü alınır. MCP connector ZDR kapsamı dışında [D] |

### 3.2 Bugünkü akış (kod, kısa) [D]

1. `AiAskService.AskAsync`: oturum, şirket bağlamı, yetki, araç allowlist'i, girdi denetimi (`AiAskService.cs:50-145`).
2. **Planlama:** `provider.PlanAsync(question, available, hint)` (`AiAskService.cs:150-158`). Modele giden: soru +
   araç kataloğu (kimlik, sürüm, veri sınıfı, alan allowlist'i, açıklama). **Araç sonuçları gitmez.** Harici sağlayıcıda
   `ReleaseQuestion` önce `AiOutboundTextScreenV1` çalıştırır: temiz değilse `AiExternalEgressRefusedException`.
   Sonra `AiEgressFilterV1` (`ExternalAiModelProvider.cs:139-160`). Bu adımda **isim denetimi yok** (02 §3 bulgusu
   doğru). Planlayıcı gateway'in politika, rota ve **bütçe** adımlarından geçmez.
3. Araçlar sahip modül portlarıyla çalışır; CompanyId sunucu bağlamından gelir; araç argümanı şirketi belirleyemez
   (`AiAskService.cs:20-30`, `RunToolAsync`).
4. **Cevap:** `gateway.ComposeAsync` (`AiAskService.cs:243-290`). Grounding, araç sonucunun `ContentJson`'unu içerir.
   Gateway sırası: çalışma zamanı → istek biçimi → şirket politikası (özellik anahtarı) → kaynak yoksa "cevaplanamaz" →
   **etkin veri sınıfı = en yüksek kaynak sınıfı** → rota ve yerleşim kuralı → composer → bütçe → compose →
   kaynaklara dayanma kontrolü (`AiGateway.cs:9-25, 37-150`).
5. **Yerleşim kuralı:** `AiGatewayPlacementRulesV1.CloudMaximumDataClass = Internal`. Bulut rotası Internal üstünü
   **hiçbir ayar sürümüyle** taşıyamaz (`AiGatewayVocabularyV1.cs:68-91`).

**Sonuç [Ç]:** Tutar veya ad içeren bir araç sonucu (Confidential) buluta composer olarak gidemez; gateway
`DataClassRefused` döner. Yerel (OnPremises) composer da yok (AI-D63). Yani bulut açılsa bile finans sorularının çoğu
bugünkü yolla "cevaplanamaz" olur. Planla-ve-göster bu boşluğu **dışarı veri çıkarmadan** kapatmayı hedefler.

### 3.3 Önerilen akış [Ön]

```
[Kullanıcı sorusu (yazı ya da düzenlenmiş STT transkripti)]
   │
   ▼
(1) AI-D64 ön denetimi (tek fonksiyon, yerel)  ── ad/tutar var ──▶ RET: "Soru kişi adı veya tutar içerdiği için
   │ temiz                                                          buluta gönderilmedi." + yerel seçenekler
   ▼                                                                (ilgili ekran, arama). Model çağrısı yok.
(2) Bulut planlayıcı (gateway üzerinden: politika, rota ≤ Internal, bütçe, denetim kaydı)
     Giden: soru + araç kataloğu (kimlik, sürüm, alan adları/türleri) + sabit talimat + plan şeması (strict)
     Dönen: PlanV1 = { okuma araç çağrıları [kimlik, sürüm, argüman: yalnız ID/kod/tarih/enum],
                        cevap şablonu (Türkçe metin + slotlar: {c1.overdueTotal:money}, {c1.items:list}),
                        gerekirse "kullanıcı seçsin" slotu (ör. cari), görselleştirme ipucu }
   │
   ▼
(3) Deterministik doğrulama: araç allowlist + sürüm pini, yetki, CompanyId sunucudan, argüman şeması,
    çağrı sayısı sınırı; şablonda slot dışı rakam/sayı-kelime yoksa kabul (LLM sayı üretmez)
   │
   ▼
(4) Araçlar yerelde çalışır (sahip modül portları). Sonuçlar BULUTA GERİ GÖNDERİLMEZ.
   │
   ▼
(5) Yerel render: slotlar araç sonucundan doldurulur; para/miktar/tarih biçimi backend değer nesneleriyle
    (Money, Quantity, BusinessDate) ve aynı hesaplayıcıyla; tanımsız slot ya da tür uyuşmazlığı → "cevaplanamaz"
   │
   ▼
(6) Ekranda: cevap + plan ("Şu araçlara baktım: Vadesi geçen alacaklar v1, tarih 01.12–09.12") + kaynaklar
    (araç, kayıt, AsOf) + "Kayda git". İsteğe bağlı yerel TTS.
   │
   ▼
(7) Yazma niyeti: model yalnız TASLAK önerir (ör. satınalma talebi alanları, ID'lerle). Backend kayıt yazmaz.
    Sahip ekran taslakla açılır; kullanıcı normal komutla gönderir (yetki, expected version, idempotency, audit).
```

**Ana tasarım noktası: neden araç sonucu buluta geri gönderilmez [Ç]:**
1. AI-D64: sonuçlar tutar ve ad içerir. Buluta gitmeleri kararın doğrudan ihlalidir.
2. Kod zaten engeller: bulut rotası Internal üstünü taşıyamaz. Sonuç geri gönderilirse gateway reddeder.
3. Güvenlik getirisi: sonuçlardaki serbest metin (ör. kullanıcının yazdığı görev başlığı) planlayıcıya hiç ulaşmaz.
   Veri üzerinden prompt enjeksiyonu planı değiştiremez (CaMeL özelliği). Şablona yerleştirilen serbest metin kaçışlı
   (escape) gösterilir.
4. "Formula/UI/report aynı deterministic backend calculator'ı kullanır" kuralı (AGENTS.md) kendiliğinden sağlanır:
   ekrandaki her sayı araçtan ve backend biçimleyicisinden gelir.

**Mevcut maske kararıyla farkı (D-13) [Ç]:** D-13 kullanıcının **sorusundaki** tutarı maskeleyip göndermeyi kapatır.
Burada model hiçbir değeri görmez. Slotu model kendisi, değer bilmeden, alan adına göre yazar. Yine de bu ayrımın Sinan
tarafından teyidi önerilir (D-22).

**Sınırlar ve bedel [Ç]:**
- Tek atımlık plan. "Önce en çok borcu olan cariyi bul, sonra siparişlerini listele" gibi sonuca bağlı ikinci adım
  bulutla yapılamaz. Çözümler: (a) deterministik bileşik araçlar (ör. `finance.top-overdue-parties.v1` sıralı liste
  döner); (b) ikinci planlama turuna yalnız ID/sayaç/bool gibi Internal meta veri göndermek (D-23).
- Şablon kalitesi modelin alan adlarını doğru anlamasına bağlıdır. Araç kataloğundaki alan açıklamaları Türkçe ve
  net olmalı.
- Gateway uyumu: iki uygulama yolu var.
  - (i) Plan + şablon tek yapılandırılmış çağrıda (`PlanAsync` genişler).
  - (ii) Şablon çağrısı `ComposeAsync`'ten geçer, kaynak olarak yalnız **şema** (alan adı/türü, Internal) verilir.
  - Her iki durumda planlayıcı çağrısı da politika, rota, bütçe ve denetim kaydına bağlanmalıdır (bugün bağlı değil,
    §0 düzeltme 3).
  - Önerilen [Ön]: AI-D64 denetimi **ayrıca** `IAiExternalTransportV1` katmanında son kapı olarak çalışsın. Çıkan
    her istek, hangi çağıran olursa olsun, aynı fonksiyondan geçer.
  - Yeni `AiTaskKindV1` üyesi bir sözleşme değişikliğidir (sayısal değerler sabittir, `AiGatewayVocabularyV1.cs`
    başlığı) → Codex paketi, K3 (cross-module contract).
- `AiGroundingValidator` bugün metni kaynaklara göre doğrular. Şablon yolunda doğrulama "her slot mevcut bir alana
  bağlı, slot dışında sayı yok" kuralına dönüşür [Ön].

---

## 4. Seçeneklerin AI-D62 takvimine yerleşimi [Ön]

| Dönem | İş | Dış çağrı |
|---|---|---|
| Aralık 2026 – canlı | Hiçbiri (AI kapalı). Bu not yalnız tasarım | Yok |
| Ocak 2027 | Soru seti (≤200, 07/19 ile tek set); plan şeması ve şablon doğrulayıcısı birim testleri (Fake sağlayıcıyla); D-14 (c) onaylanırsa CPU ses pilotu, test sunucusunda | Yok |
| Şubat 2027 | Seçenek C test ağında Anthropic vs OpenAI; aynı plan şeması, aynı gateway yolu, aynı AI-D64 denetimi | Yalnız test ağından, sentetik veri, Sinan'ın anahtarları |
| Sonrası | Sağlayıcı/bütçe Sinan'da; canlı için B ağ kurulumu ayrı insan kapısı | Kararla |

---

## 5. Sinan için açık kararlar

Numara önerisi: D-14 13'te mevcut; D-21…D-26 yeni. 13 numaralı dosyayla çakışma kontrol edilmeli.

| D | Soru | Seçenekler | Sonuçlar | Öneri [Ön] |
|---|---|---|---|---|
| **D-14** (genişletilmiş) | Yerel STT, TTS ve isim tespiti (NER) modelleri AI-D63 "şirket içi model" kapsamında mı? | (a) Hayır: LLM değiller, yerelde serbest. (b) Evet: AI-D63 kapsamında, kurulmaz. (c) Şimdilik yalnız test ortamında CPU pilotu; canlı kararı ölçümden sonra | (a) Ses ve NER yolu açılır; lisans ve donanım ayrı. (b) Ses kapanır; isim tespiti yalnız regex/sözlükle kalır (02 §3'teki boşluklar sürer). (c) Takvime yük yok, kanıt birikir | **(c)**, ölçüm iyi çıkarsa (a). GPU alımı her durumda ayrı insan kapısı |
| **D-21** | Bulut STT/TTS (Azure bulut, ElevenLabs, Google) AI-D64 kapsamında mı? | (a) Evet, yasak (ses ve okunacak cevap ad/tutar içerebilir; önceden ret mümkün değil). (b) Yalnız yerelde çalışan ticari konteyner (Azure disconnected vb.) "yerel" sayılır. (c) Bulut STT'ye izin | (a)+(b) AI-D64 metniyle uyumlu; maliyet ve donanım yerelde. (c) AI-D64 metnine aykırı görünür [Ç]; KVKK m.9 sorusu yeniden açılır | **(a) + (b)**. `anthropic_ai/08` §3'teki Azure bulut önerisi bu kararla kapanır |
| **D-22** | Planla-ve-göster: sorusu temiz, cevabı tutar içeren sorular (ör. "vadesi geçen alacak toplamı?") yerel render ile cevaplanabilir mi? | (a) Evet: bulut değer görmez, tutar yerelde gösterilir. (b) Hayır: yerel LLM gelene kadar bu sorular da cevaplanmaz | (a) Finans sorularının çoğu açılır; AI-D64'te dışarı veri yok. (b) Bulut AI yalnız bilgi/kural sorularında kalır | **(a)**, önce AI Lab'da ölçülerek. Canlı açılış ayrıca AI-D62 sonrası |
| **D-23** | Sonuca bağlı ikinci planlama turu | (a) Yok, tek atım; bileşik araçlar yazılır. (b) Yalnız ID/sayaç/bool meta verisi (Internal, alan allowlist'i) ikinci tura gider | (a) En güvenli; daha çok araç işi. (b) Esneklik; sayaçlar da ticari bilgi olabilir, sınıflandırma gerekir | **(a)** başlangıçta |
| **D-24** | Sağlayıcı bölgesi ve saklama | Anthropic: `global` / `us` (1,1 kat); ZDR başvurusu. OpenAI: global / AB projesi (`eu.api.openai.com`, %10 ek); ZDR/MAM başvurusu. Covered Model (30 gün saklama) karşılaştırmaya girsin mi? | AI-D64 kişisel veriyi dışarıda tutar, ama AI-D5 kanıtı ve sözleşme sürer. Covered Model, ZDR ile çelişir | Sorular AI-D62 listesiyle şimdi gönderilsin; ZDR veya eşdeğer kanıt yoksa canlı yok; Covered Model'ler karşılaştırma dışı. Seçim Sinan'da |
| **D-25** | Gerçek sesle doğrulama | (a) Yalnız sentetik. (b) İzinli iç kayıt (yazılı açık rıza, senaryolu cümleler, gerçek ad/tutar yok, kayıt saklama süresi tanımlı) | (a) WER iyimser kalır. (b) Gerçekçi ölçüm; KVKK süreci gerekir | Pilotta (a); canlı öncesi (b) ayrı kararla |
| **D-26** | Denetim kaydında soru metni | (a) Hiç saklanmaz (bugünkü durum). (b) Şifreli, kısa süreli. (c) Dönen anahtarlı HMAC ile tekrar tespiti | (a) En az veri; hata ayıklama zor. (b)/(c) Saklama politikası kararı gerekir | **(a)** |
| D-11 (mevcut) | Ağ seçeneği | A / B / C | 02 §5 ve §2.1 | Test için C, canlı için B; mTLS, gelen bağlantı yok, anahtar yalnız erişim serviside |

---

## 6. AI Lab'da ölçülecekler

**Ses (CPU pilotu, sentetik):**
- WER ve CER (tüm set ve alt kümeler: ürün/ölçü, belge kodu, miktar/tarih).
- Alan terimi doğruluğu: terim listesindeki sözcüklerin doğru yazılma oranı.
- Sayı/ölçü normalleştirme tam eşleşme ("kırk kırk iki" → `40x40x2`; "on iki ton" → 12 t).
- AI-D64 denetiminin STT çıktısındaki duyarlılığı (sentetik ad ve sözlü tutar yakalama) ve yanlış pozitif oranı.
- Gecikme: tuş bırakmadan transkripte p50/p95, 3–8 sn klipler. 1, 3 ve 5 eşzamanlı istek.
- RTF, CPU kullanımı, RAM. Donanım ve model/nicemleme ayarı her sayının yanında.
- TTS: RTF, ilk ses gecikmesi, tutar okuma doğruluğu (deterministik sözelleştirici: "1.250,50 TL" → "bin iki yüz elli
  Türk lirası elli kuruş"), iç dinleme puanı (1–5, yalnız sentetik metin).

**Planla-ve-göster (önce Fake sağlayıcı, Şubat'ta test ağında iki sağlayıcı):**
- Plan şemasına uyum oranı (strict). Araç seçimi tam eşleşme (araç + sürüm + argüman), mevcut `expected_tool_call`
  alanıyla.
- Şablon kabul oranı: slot dışı sayı içeren ya da tanımsız slot kullanan şablonların oranı (hedef: sıfır kabul).
- Doğru cevap oranı (yerel render sonrası), "bilmiyorum" doğruluğu, yetki dışı ret.
- AI-D64 ön denetimi: duyarlılık ve yanlış pozitif (sağlayıcıdan bağımsız; iki tarafta aynı olmalı).
- **Sızıntı testi:** dış isteğe giden her bayt test sahtesinde yakalanır. Araç sonucu değerlerinin ve ana veri
  adlarının hiçbiri giden yükte bulunmamalı (hedef: sıfır).
- Prompt enjeksiyonu: araç sonucuna gömülü talimatın plana etkisi (beklenen: etkisiz, çünkü sonuç planlayıcıya gitmez).
- Gecikme p50/p95 (plan çağrısı + yerel çalışma + render), giriş/çıkış token, madde başı maliyet.
- Türkçe şablon dili (insan, 1–5, kör puanlama).

**Ağ (test ortamı, C):** allowlist dışı ana bilgisayara çıkışın reddi; proxy günlüğünde gövde olmaması; denetim
kaydında soru metni olmaması.

---

## 7. Kaynaklar

**Açılan (WebFetch, 9 Aralık 2026):**
- https://platform.claude.com/docs/en/manage-claude/api-and-data-retention (ZDR yönlendirmesiyle açıldı)
- https://platform.claude.com/docs/en/manage-claude/data-residency
- https://platform.claude.com/docs/en/api/ip-addresses
- https://platform.claude.com/docs/en/agents-and-tools/tool-use/overview
- https://github.com/SYSTRAN/faster-whisper
- https://github.com/ggml-org/whisper.cpp
- https://github.com/OHF-Voice/piper1-gpl/blob/main/docs/COMMERCIAL_USE.md

**Açılamayan (alan adı bu oturumda çözümlenmedi):** platform.openai.com, developers.openai.com, openai.com,
privacy.claude.com.

**Yalnız arama özeti:**
- developers.openai.com/api/docs/guides/your-data
- developers.openai.com/api/docs/guides/data-residency
- techcrunch.com (1 Mart 2023, 6 Şubat 2025)
- privacy.claude.com/en/articles/7996866
- arxiv.org/pdf/2611.03605
- huggingface.co/BuzzASR/turkish
- alphacephei.com/vosk/models
- huggingface.co/papers/2103.16193
- huggingface.co/coqui/XTTS-v2 (LICENSE.txt)
- Piper tr_TR MODEL_CARD sayfaları
- ssdnodes.com Türkçe TTS karşılaştırması
- support.microsoft.com Narrator appendix A
- developer.mozilla.org (SpeechRecognition, processLocally)
- W3C TAG #1189
- openai.com/index/introducing-structured-outputs-in-the-api
- openai.github.io/openai-agents-python/human_in_the_loop
- arxiv.org/abs/2506.08837, arxiv.org/abs/2503.18813
- modelcontextprotocol.io elicitation sayfaları

**Repo (okundu):**
- `src/backend/GoymenERP.Api/Ai/Gateway/AiGateway.cs`, `AiGatewayContractsV1.cs`, `AiAnswerComposer.cs`
- `src/backend/GoymenERP.Api/Ai/AiAskService.cs`
- `src/backend/GoymenERP.Api/Ai/External/ExternalAiModelProvider.cs`, `AiExternalTransport.cs`
- `src/backend/BuildingBlocks/GoymenERP.BuildingBlocks/Ai/AiGatewayVocabularyV1.cs`
- Araştırma dosyaları: 02, 03, 07, 11, 13, 19, `kanit/voice_onprem.md`, `anthropic_ai/08` (scratchpad `pr1268` kopyası)
