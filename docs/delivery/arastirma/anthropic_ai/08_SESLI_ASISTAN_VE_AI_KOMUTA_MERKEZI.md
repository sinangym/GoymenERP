# 08 — ULTRON tarzı Türkçe sesli asistan ve AI Command Center (9 Aralık 2026)

> Ajan araştırma çıktısıdır; **karar değildir**. **Önemli kanıt notu:** bu oturumda dış sitelere sayfa açma büyük ölçüde
> kapalıydı; ses bölümündeki bulguların çoğu arama sonuçları/özetlerinden gelir. "Doğrulanmış (resmi)" = iddia ürünün
> kendi alan adındaki sayfaya dayanır ama sayfa baştan sona okunmadı. Fiyatlar karar öncesi resmî sayfadan teyit
> edilmelidir. Tam kaynak listesi: oturum notu `voice.md` (bu klasöre kopyalanmadı; bulgular aşağıda özetlendi).
> **[D]** Doğrulanmış · **[D3]** Doğrulanmış (üçüncü taraf) · **[Ç]** Çıkarım · **[Ö]** Öneri.

## 1. Video referansları: pazarlama ve gerçek

### 1.1 "ULTRON" iş asistanı (Emergent + ElevenLabs ile ilişkilendirilen)

| İddia | Bulgu |
|---|---|
| Emergent'in "ULTRON" ürünü/şablonu | **Bulunamadı** (5 ayrı arama). "ULTRON" jenerik ad; çok sayıda bağımsız hobi projesi var. [D3] |
| Viral DIY "ULTRON" reel'i | Bir DEV yazısına göre ElevenLabs sesi + Gemini (Google AI Studio) + Google Antigravity editörü + Google API'leri + Vercel; **Emergent yok**. [D3] |
| Emergent ↔ ElevenLabs | Emergent'in ElevenLabs entegrasyon sayfası var. [D] Anthropic small-business eklentisinin `.mcp.json`'ında da **emergent** MCP sunucusu var (bkz. 04 §7). [D] |
| Emergent kod sahipliği | Yardım merkezi (ToS §3.4): üretilen kod kullanıcıya ait; GitHub'a dışa aktarma Standard plan ve üstü. [D] Bir üçüncü taraf inceleme ToS'un Emergent'e süresiz lisans verdiğini ve içeriğin varsayılan olarak model eğitiminde kullanılabileceğini yazıyor — **ToS açılamadı, doğrulanmadı**. |
| Gerçek teknik kabiliyet | Bu tür demolar birkaç araç çağrısı + demo veridir. Yetki, CompanyId, audit, yanlış tanıma yönetimi, onay kapısı gösterilmez. [Ç] |
| ElevenLabs Agents platformu | Araç (webhook) çağrılarını **ElevenLabs sunucuları** yapar → ERP'nin internete açılması ve ERP verisinin ElevenLabs'ten geçmesi gerekir. GöymenERP yalnız VPN'li on-prem (YOL-D65/D90) olduğu için **uygun değil**. [Ç] |

**Sonuç:** Emergent kullanmak zorunlu değildir ve önerilmez (veri üçüncü taraf platformdan geçer; AI-D5 saklamama
kanıtı yok; on-prem uyumsuz). Videodaki deneyim, GöymenERP'nin **mevcut** AI paneli + .NET orkestrasyonu + seçilecek
STT/TTS ile kurulabilir.

### 1.2 "CodeXR AI Sidebar Friday"

codexrui.com'da ücretli bir React + Tailwind bileşeni: cam görünümlü kenar çubuğu, ⌘J ile açılır, cevapları sesli okur;
satıcı "tam kaynak kodu" içerdiğini söylüyor; Topmate'te ₹200. Herkese açık repo, lisans metni veya video **bulunamadı**;
`codexrui.com` **erişilemedi**. [D3] Bu bir **UI bileşenidir, backend değildir**; yalnız görsel ilham. Lisansı
doğrulanmadan kod alınmamalı. [Ö]

### 1.3 Anthropic ses özellikleri

- Claude API **ses girdisi kabul etmez, STT/TTS sunmaz** (girdi: metin, görsel, PDF/doküman). Python SDK'da ses için açık
  özellik talebi (#1198) var. [D] (yerel claude-api referansı) + [D3]
- Claude uygulamasındaki ses modu API'de **sunulmuyor**; bir rapora göre geleneksel TTS (ElevenLabs) kullanıyor. [D3]
- Claude Code `/voice` yalnız dikte. [D3]
- Anthropic cookbook Claude + ElevenLabs birleşimini örnekler. [D3]
- **Sonuç:** Claude ile tek yol **zincir mimari**: STT → Claude (araç çağrısı) → TTS.

## 2. Türkçe ses teknolojileri karşılaştırması

| Seçenek | Türkçe STT | Türkçe TTS | On-prem | Lisans | Fiyat (yaklaşık) | Saklama/eğitim | Özel kelime |
|---|---|---|---|---|---|---|---|
| **Azure AI Speech** | tr-TR + Custom Speech | Emel/Ahmet Neural, HD | **Container** (bağlantısız mod onaylı, yıllık) | Ticari | STT ~$1/saat; TTS $15–16 / 1M karakter | Gerçek zamanlı seste saklama yok, eğitimde kullanılmıyor [D] | **Phrase list ≤2.000** + Custom Speech |
| ElevenLabs | Scribe v2/v3 (Türkçe WER yayınlanmamış) | Flash v2.5, v3, v4, Multilingual v2 | Hayır | Ticari SaaS | STT $0,22–0,39/saat; TTS $0,04–0,08 / 1k karakter; Agents $0,08/dk + LLM | ZRM ve AB yerleşimi **yalnız Enterprise** | Keyterm (limit kaynaklar arasında çelişkili) |
| Google Cloud | Chirp 3 tr-TR GA (AB lokasyonu) | Chirp 3 HD tr-TR | Hayır | Ticari | STT $0,016–0,02/dk; TTS $30 / 1M karakter | incelenmedi | Adaptation ≤1.000 |
| Deepgram | Nova-3 tr | incelenmedi | Self-hosted (enterprise, doğrulanmadı) | Ticari | $0,0077–0,0092/dk streaming | incelenmedi | Keyterm ~100 |
| **faster-whisper** (Whisper large-v3/turbo) | FLEURS-tr ~%5–6 WER, Common Voice %7,67 (large-v3) | — | **Evet** (GPU) | **MIT** | Yalnız donanım | Tam yerel | `initial_prompt`/hotwords (zayıf) |
| Speechmatics | tr | — | **Evet** | Ticari | incelenmedi | Kendi kurulumunda yerel | Özel sözlük ≤1.000 |
| AssemblyAI | Universal-3.5 Pro Streaming tr | — | Hayır | Ticari | incelenmedi | incelenmedi | incelenmedi |
| NVIDIA Parakeet 1.1B ML | tr-TR | Riva Türkçe doğrulanmadı | Evet | NVIDIA lisansı | GPU + lisans | Yerel | **Word boost yok** |
| Piper | — | tr_TR dfki **CC BY-NC-SA (ticari değil)**; fahrettin/fettah lisansı bulunamadı | Evet | Motor artık **GPL-3.0** (OHF-Voice/piper1-gpl) | 0 | Yerel | — |
| Kokoro | — | **Resmî Türkçe yok** | Evet | — | — | — | — |
| XTTS-v2 / Meta MMS | — | — | — | **Ticari değil** (CPML / CC-BY-NC) | — | — | — |
| Web Speech API | Chrome tr-TR | Cihaza bağlı | Hayır | Tarayıcı | 0 | **Ses Google sunucularına gider**; Firefox'ta yok | Yok |
| LiveKit Agents | (çatı) | (çatı) | Self-host | Apache-2.0; Türkçe turn detector ayrı "LiveKit Model License" (doğrulanmadı) | — | — | Claude eklentisi var |
| Pipecat | (çatı) | (çatı) | Self-host | BSD-2 | — | — | `AnthropicLLMService` var |

**Kullanılmaması gerekenler (E):** Web Speech API (KVKK: ses Google'a gider), Piper dfki sesi, XTTS-v2, MMS (ticari
değil), Emergent/ElevenLabs Agents üzerinden ERP webhook'u (on-prem uyumsuz).

## 3. Önerilen mimari (zincir, push-to-talk) [Ö]

```
Tarayıcı (mevcut AiPanel)                .NET 10 backend (GoymenERP.Api/Ai)                Dış/yerel servisler
───────────────────────                  ─────────────────────────────────                ───────────────────
[Basılı tut-konuş] ──audio(webm/mp4)──▶  VoiceIngress (yetki: ai.voice.use*,              ─▶ STT (Azure tr-TR, phrase list
  seviye ölçer, 30 sn sınır              CompanyId, boyut/süre sınırı, ses saklanmaz)          ERP ana verisinden; veya
                                          │                                                     yerel faster-whisper)
◀── düzenlenebilir transkript ──────────  ├─ Sayı/ölçü/para ayrıştırıcı (deterministik:
  [Gönder] / [Düzelt]                     │   "kırk kırk iki" → 40x40x2 mm; "1,2 milyon")
                                          ├─ Mevcut AiAskService / IAiGatewayV1 hattı ──────▶ Claude (yalnız araç planı;
                                          │   (yetki, araç allowlist+pin, veri sınıfı,          AI-D64 ret kuralı)
                                          │    AI-D64 ret, bütçe, grounding)
                                          ├─ ERP READ araçları (sahip modüller) ────────────▶ (yerel SQL, şirket içinde)
◀── kaynaklı cevap kartı + TTS akışı ───  ├─ Deterministik cevap şablonu (tutarlar burada)
  [Kayda git] [Grafik] [Kaynaklar]        └─ TTS (Azure tr-TR Neural) ──────────────────────▶ TTS
```
\* Yeni izin adı örnektir; izin/rol ataması insan kapısıdır.

İlkeler:
1. **Push-to-talk varsayılan**, sürekli dinleme **kapalı** (istem §12). Tuşun bırakılması tur sonudur → VAD/turn
   detection zorunlu değil, gürültülü fabrikada yanlış tetikleme azalır. Basılı tut + klavye kısayolu + "tıkla-başlat/
   tıkla-bitir" erişilebilirlik alternatifi.
2. **Transkript gönderilmeden önce düzenlenebilir gösterilir** (ölçü, müşteri adı, tutar düzeltilir).
3. **Ses tek başına kritik onay değildir.** Onay normal UI butonu + mevcut yetki kapısı + expected version +
   idempotency; ikinci onay gereken işlemde mevcut parola adımı (`AiLocalAccountStepUpVerifier`).
4. **Ses dosyası saklanmaz**; transkript ve araç çağrıları mevcut AI audit kaydıyla (DEC-AI-005) tutulur; transkript
   saklama süresi mevcut 90 gün kararıyla (No 159) uyumlu olmalı → ayrı karar.
5. **AI-D64 sesli sorguda da geçerli:** kişi adı veya tutar geçen transkript buluta gitmez; kullanıcıya "bu soru şu an
   cevaplanamaz" denir. Yerel STT (faster-whisper) kullanılsa bile LLM bulutta olduğu için kural sürer.
6. **STT sağlayıcısı da dış veri işleyicidir:** ses kişisel veri sayılabilir (KVKK); Azure/ElevenLabs/Google seçimi
   OPEN-020 ile aynı insan kapısına tabidir. Gizlilik en yüksek seçenek: **yerel faster-whisper** (GPU — OPEN-014,
   AI-D63 "şimdilik kurulmaz").
7. Mikrofon için **HTTPS zorunlu** (`getUserMedia` secure context): on-prem'de iç CA ile geçerli TLS sertifikası gerekir.
   iOS Safari: tek capture stream, kullanıcı jesti şartı, `audio/mp4` çıktısı → backend webm/opus ve mp4/aac kabul etmeli.
8. **Gecikme hedefi:** tuş bırakıldıktan sonra ilk sese **1,5–3 sn** (1–3 araç turu ile). "Bakıyorum…" ara geri
   bildirimi ve ekranda durum. [Ç]
9. LiveKit/Pipecat **MVP için gerekmez** (Python/Node ikinci runtime). Tam çift yönlü, kesintili (barge-in) konuşma
   ileride istenirse self-host LiveKit değerlendirilir.

**Türkçe sesli asistan için en uygun çözüm (soru 14) [Ö]:**
- **STT birincil aday:** Azure AI Speech tr-TR (AB bölgesi, logging kapalı, resmî .NET SDK, phrase list ERP ana
  verisinden — ürün aileleri, "ERW", "HRC", "dilme", "fire", müşteri/tedarikçi ticari unvanları; container ile ileride
  on-prem). **Gizlilik alternatifi:** yerel faster-whisper large-v3 (MIT, GPU gerekir).
- **TTS:** Azure tr-TR Neural (varsayılan); daha doğal ses istenirse ElevenLabs (Enterprise ZRM şartıyla).
- **Karar yöntemi:** fabrika gürültüsünde kaydedilmiş **150–300 cümlelik bake-off** (ERW, HRC, dilme, fire, müşteri
  adları, "40x40x2", TL/USD/EUR tutarları); Azure vs faster-whisper vs ElevenLabs Scribe; WER + terim doğruluğu +
  gecikme. Sentetik/izinli kayıtlarla; gerçek müşteri sesi kullanılmaz.

**Maliyet (kullanıcı başı/ay; günde 20 sesli sorgu × 22 gün, ≈1,83 saat STT, ≈125 bin karakter TTS) [Ç]:**

| Seçenek | Ses | + Claude (Sonnet 5.5, sorgu başı ~3 tur) | Toplam |
|---|---|---|---|
| Azure STT + TTS | ~$3,8 | ~$11 | **~$15** |
| Yerel faster-whisper + Azure TTS | ~$2 + GPU payı (~$3 @30 kullanıcı) | ~$11 | **~$16** |
| ElevenLabs API | ~$5,5–10,7 | ~$11 | ~$17–22 |
| ElevenLabs Agents | ~$23,5 | + LLM | $35+ (ve on-prem uyumsuz) |

Haiku 5.5 ile LLM kalemi ~$0,5'e iner; Azure F0 ücretsiz katmanı (ayda 5 saat STT + 0,5M karakter TTS) küçük pilotu
neredeyse bedava taşır. Ayrıntı: `10_MALIYET_ANALIZI.md`.

## 4. ULTRON benzeri asistanı mevcut ERP'ye ekleme (soru 13) [Ö]

ULTRON'un "yeni bir uygulama" olarak kurulmasına gerek yok. Mevcut parçalar:

| ULTRON işlevi | GöymenERP karşılığı | Eksik |
|---|---|---|
| Şirket verisini sorgulama | `POST /api/v1/ai/ask` + 33 READ aracı | Gerçek composer/transport aktivasyonu (Şubat 2027 karşılaştırması sonrası) |
| Finansal analiz, geciken ödemeler | `finance.due-open-items`, `party-aging` | AI-D64: tutarlar buluta gitmez → deterministik şablon |
| Takvim | Work son tarih/hatırlatma | Harici takvim yok (gerek de yok) |
| Grafik oluşturma | — | Frontend'de grafik kütüphanesi yok (bkz. §5) |
| Mesaj hazırlama | Kayıt e-postası önizleme/onay (AI-D55/56) | — |
| Proaktif uyarılar | Work bildirimleri + zamanlı görev | Deterministik kural seti genişletme (bkz. 07 §8) |
| Yönetici karar desteği | Onay kartı özet/risk/öneri (AI-D13) | Yönetim görünümleri İP-21 |
| Sesli komut / gerçek zamanlı konuşma | — | **Yeni**: VoiceIngress + STT/TTS + panelde PTT düğmesi |

Sıra: (1) metin asistanı canlıda açılır (AI-D62 sonrası, Sinan kararı) → (2) PTT sesli giriş yalnız STT (cevap
metin) → (3) TTS ile sesli cevap → (4) mobil. Ses, metin asistanı ölçülmeden açılmamalı.

## 5. AI Command Center

**Tasarım dili tespiti [D]:** Repoda "Göymen Premium Glass & Data Intelligence Design System" adlı bir sistem **yok**.
Bağlayıcı `docs/ui/UI_DESIGN_SYSTEM.md` "sade, kurumsal, kontrollü" yönü ister; lacivert sabit menü, tek ana mavi
(#0B6FE8), 8–12 px köşe; **ağır gölge ve geniş gradyan açıkça kaçınılır**. Admin Dashboard V25 ve "birinci tasarım
çalışması" repoda bulunamadı. Bu nedenle cam (glassmorphism) stil **tasarım sistemi kararı** gerektirir; bu araştırma
onu seçmez → `NEEDS-SINAN` adayı. [Ö] Uzlaşma önerisi: cam efekti yalnız AI katmanı (panel/overlay) için ince bir
`backdrop-filter` + yarı saydam yüzey olarak, kontrast ve erişilebilirlik (WCAG AA) korunarak; veri tabloları ve
formlar mevcut düz yüzeyde.

**Yerleşim (mevcut dashboard tipi: KPI → dikkat isteyenler → günlük iş → risk tablosu) [Ö]:**

| Bölge | İçerik | Veri kaynağı (mevcut) | Not |
|---|---|---|---|
| Üst şerit | Günlük şirket özeti (deterministik), veri tarihi | Work sabah özeti, `exception-home` | AI yorumu ayrı etiketli |
| KPI kartları | Satış (sipariş/ton), tahsilat, ödeme, nakit, üretim (ton), stok, sevkiyat, açık sipariş | Satış control-center, Finans hazine, Üretim plan/emir, Lojistik | Yönetim görünümleri İP-21 ile hizalanmalı; tutarlar yetkiye göre maskeli |
| Onay bekleyenler | 12 onay türü | Work iş kutusu | Karar sahip ekranda (mevcut kural) |
| Riskler / fırsatlar | Kredi limiti aşımı, gecikebilecek sevkiyat, kritik stok, yüksek fire, düşük marj | Deterministik kurallar (07 §8) | Her kartta neden/önem/kayıt/sorumlu/öneri/zaman/durum |
| AI önerileri | Onay kartı önerileri, zamanlı görev çıktıları | AI-D13, AI-D15 | "AI önerisi" rozeti, kaynaklar |
| Takvim / görevler | Son tarihler, görevler | Work deadlines/tasks | — |
| Asistan | Metin + PTT ses, kaynaklı cevap, "Kayda git", grafik | AiPanel | Tam ekran modu |
| Etkileşimli grafikler | Soru → grafik | **Grafik kütüphanesi yok** | Kütüphane seçimi (lisans: MIT/Apache, ör. Recharts/ECharts) ayrı UI kararı; veri her zaman backend aracından |

**Asistan durumları görsel olarak ayrılır [Ö]** (mevcut panel durumlarına eklenir): `dinliyor` (kayıt göstergesi +
seviye) · `yazıya döküyor` · `düşünüyor/plan` · `veri sorguluyor` (hangi araç, hangi modül) · `cevaplıyor` (TTS oynuyor,
durdur düğmesi) · `onay bekliyor` (önizleme kartı, yetkili kullanıcı butonu) · `cevaplanamaz` (AI-D64 reddi/yetki/veri
yok, nedeni Türkçe) · `hata` (ağ/503/bütçe). `frontend-screen-states` skill'indeki RemoteViewState/StateBlock deseni
kullanılır.

**Doğal dil → grafik/rapor/kaynak:** Model yalnız `{araç, parametre, görselleştirme türü}` planlar; veri ERP aracından
gelir, grafik deterministik çizilir; her grafikte veri tarihi, filtreler, hesaplama yöntemi ve kaynak kayıt bağlantısı.
Gerçek ERP verisi ile AI tahmini farklı renk/etiketle ayrılır.

**Komuta Merkezi mevcut planla ilişkisi:** AI-20 (AI Merkezi ekranları AI-01/02/03 — kullanım, denetim, politika, bilgi
tabanı) yönetim tarafıdır; Command Center ise kullanıcı tarafı yönetici panosudur. İkisi ayrı ekran olmalı. İP-21
yönetim görünümleri Command Center'ın deterministik çekirdeğidir; önce o yapılmalı.
