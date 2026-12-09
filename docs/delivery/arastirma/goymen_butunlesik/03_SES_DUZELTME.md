# 03 — Sesli asistan düzeltmesi: yerel STT/TTS

> **Durum: ÖNERİ.** Azure kararı **yoktur**. Prototip yalnız sentetik veriyle yapılır (Lab'daki
> bas-konuş düğmesi mikrofon açmaz). Kanıt: `kanit/voice_onprem.md`. Ağ kısıtı: bu oturumdan
> huggingface.co açılamadı; Hugging Face model kartı iddiaları yalnız arama özetidir [V-search].

## 1. prompt2'deki üç çelişki ve çözümü

| # | Çelişki | Neden AI-D64'e aykırı | Çözüm [Ön] |
|---|---|---|---|
| 1 | STT için mikrofon sesi Azure'a gidiyor | Ses kaydı, söylenen **kişi adı ve tutarı** içerir; metne dönmeden önce yerel denetim yapılamaz | STT **yerelde** (ERP ağında). Bulut STT yalnız yerel kurulu Azure *disconnected container* ise kabul edilebilir |
| 2 | Finansal sonuç TTS için Azure'a gidiyor | Okunacak cevap metni tutar/isim içerir (ör. "vadesi geçen alacak 18,4 milyon") | TTS **yerelde**. Cevap metni deterministik servisle yerelde doldurulur, yerelde seslendirilir |
| 3 | Ana veri (müşteri/ürün adları) "phrase list" olarak dış servise gidiyor | Ana veri adları kişi/tüzel kişi adı içerir; liste toptan dışarı çıkar | Phrase list / bias listesi yalnız **yerel** STT motorunda tutulur. Azure Custom Speech bulutta eğitildiği için kullanılmaz [V-search] |

**İlke:** yerel STT/TTS ile yerel LLM **ayrı** konulardır. AI-D63 "kendi model yok" kararı LLM içindir; konuşma
tanıma/sentez motorunun yerelde çalışması bu kararı değiştirmez — ama bu yorum kullanıcı onayı ister (11 numaralı dosya).

## 2. Uyumlu akış [Ç]

1. Bas-konuş → **yerel STT** → metin.
2. Metin, yazılı soru ile **aynı** AI-D64 yerel denetiminden geçer (02 §3). İsim/tutar varsa bulut rotası reddedilir; yalnız yerel/deterministik cevap (ör. kayıtlı rapor) sunulabilir.
3. Temiz metin bulut LLM'e (AI etkinleştirilirse) → araç planı → araçlar yerelde çalışır.
4. Cevap metnindeki sayılar ve adlar **yerelde** deterministik servisle doldurulur; LLM sayı üretmez.
5. **Yerel TTS** seslendirir.

## 3. Seçenekler (özet; ayrıntı ve kaynaklar kanıt dosyasında)

### STT

| Seçenek | Lisans | Türkçe kalite | Not |
|---|---|---|---|
| faster-whisper + Whisper large-v3 / large-v3-turbo | MIT (kod ve ağırlık) | large-v3 FLEURS ≈ %6,0 WER, Common Voice ≈ %7,7 (tek makale, kendi normalizasyonu) [V-search] | Python; yerel yan servis. turbo int8 ≈ 1,5 GB VRAM, GPU'da RTF ≈ 0,025 [V-opened GitHub #1030]. CPU'da small int8 RTF ≈ 0,13 (i7-12700K, 8 iş parçacığı) [V-opened]. turbo için CPU ölçümü yok |
| whisper.cpp + Whisper.net (NuGet) | MIT | Whisper ile aynı | .NET içinden; CPU/AVX/Vulkan/CUDA/OpenVINO [V-opened] |
| Azure disconnected container | Ticari; başvuru (~10 iş günü) + yıllık taahhüt; fiyat satışla | `tr-tr` STT etiketi var [V-search] | Yerel phrase list desteği **doğrulanmadı** |
| NVIDIA Riva, Speechmatics on-prem, Deepgram self-hosted | Ticari | tr-TR listeleniyor [V-search] | Teklif gerekir |
| Vosk tr small 0.3 | Apache-2.0 | ≈ %30–34 WER [V-search] | ERP için zayıf — elendi |

### TTS

| Seçenek | Lisans | Durum |
|---|---|---|
| Piper (OHF-Voice/piper1-gpl v1.9.0) | Motor **GPL-3.0** [V-opened] | Türkçe hazır seslerin hiçbiri Piper'ın ticari kullanım listesinde değil; dfki = CC BY-NC-SA (ticari değil); fettah = kartta CC0 ama eğitim tabanı bilinmiyor; fahrettin = lisans bulunamadı |
| FreyaTTS-small | Apache-2.0, tek ses, 48 kHz [V-search] | Ticari kullanılabilir aday; düşük gecikme için GPU olası [Ç] |
| Sestek Knovvu | Ticari on-prem, Türkçe sesler [V-search] | Teklif gerekir |
| Azure Neural TTS container | Ticari | `tr-tr-emelneural` etiketi görüldü; disconnected yapıda Türkçe olup olmadığı **doğrulanmadı** |
| Kendi Piper sesimiz | Ses sanatçısı sözleşmesi + CC0 taban (`nl_BE-rdh-medium`) | Uygulanabilir: ≈ 5 saat kayıtla ince ayar, 8–24 GB GPU, ≈ 70 GPU-saat [Ç] |
| XTTS-v2, MMS-TTS-tur, F5-TTS ağırlıkları | Ticari değil | Elendi |

## 4. Donanım (20–30 bas-konuş kullanıcısı) [Ç]

- **Yalnız CPU:** pilot için small/medium int8, ifade başına ≈ 1–3 sn. Zirvede large/turbo CPU'da yavaş.
- **Önerilen:** yerinde bir adet 16–24 GB GPU (L4 / RTX 4000–4500 Ada sınıfı): turbo ile ≈ 0,2–0,5 sn; Piper CPU'da veya FreyaTTS GPU'da.
- Donanım alımı ayrı onaydır.

## 5. Prototip planı (sentetik) [Ön]

1. Test sunucusunda whisper.cpp/faster-whisper ile **sentetik kayıtlar** (senaryolu, gerçek isim/tutar yok); ölçüt: WER, gecikme, CPU/GPU kullanımı.
2. AI-D64 denetimi STT çıktısı üzerinde: 02 §4 ses satırları.
3. TTS: FreyaTTS ve (lisansı netleşirse) Piper sesleri; dinleme testi.
4. Lab ekran 7 (AI Command Center) arayüzü yalnız simülasyon; gerçek mikrofon erişimi Lab'da yok.

## 6. Doğrulanması gerekenler

fettah/fahrettin model kartları (huggingface.co erişimi gerekir); Azure disconnected TTS'te Türkçe ve yerel phrase list; Azure fiyat teklifi; topluluk sherpa-onnx Türkçe model lisansları; turbo'nun hedef sunucuda CPU gecikmesi; Piper sesleri sherpa-onnx altında çalışırken GPL espeak-ng fonemleyicinin dahil olup olmadığı.
