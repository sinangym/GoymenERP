> **Ham kanıt (ajan çıktısı, 9 Aralık 2026).** Bütünleşik denetim oturumunun salt-okur araştırma ajanı tarafından üretildi; düzenlenmedi. Etiketler: [V]/[V-opened] doğrulandı, [V-search] yalnız arama özeti, [I] çıkarım. Bağlayıcı karar değildir; özet ve düzeltmeler üst klasördeki numaralı dokümanlardadır.

# On-prem Turkish speech (STT/TTS) for the GoymenERP voice assistant: desk research

Date: 2026-12-09. Nothing was installed. Scope: push-to-talk voice assistant. The ERP server is on-prem, has no internet, and is reached over VPN only.
The rule: no person name or money amount may go to an external service. That means:
(1) raw audio stays on site, (2) TTS of financial results stays on site, and (3) customer and supplier names are never uploaded as cloud phrase lists or cloud custom-model training text.
**The LLM is a separate decision.** It may stay a cloud model if it receives only filtered text. Running STT/TTS locally does not mean running the LLM locally.

## Evidence markers
- **[V-opened]**: I opened the page with WebFetch and read the claim there.
- **[V-search]**: the claim comes only from a WebSearch result or summary snippet. I did not open the page.
- **[I]**: my inference or background knowledge. Verify before acting on it.

**Network limitation in this session:** `huggingface.co` and `alphacephei.com` would not resolve (blocked by the session's network allowlist). So **no Hugging Face model card was opened**, including the Piper MODEL_CARDs, MMS-TTS, FreyaTTS and XTTS. Every claim about those is [V-search]. All [V-opened] pages are on github.com.

---

## 1. STT (speech-to-text) comparison

| Engine / model | License (exact) | Commercial use? | Size | Turkish quality evidence | Latency / RTF (hardware named) | RAM / VRAM | .NET path | Maintenance |
|---|---|---|---|---|---|---|---|---|
| **faster-whisper** (CTranslate2) | MIT [V-opened] | Yes. The Whisper weights are MIT too [V-opened, openai/whisper] | Weights are those of the chosen Whisper model (below) | Same as the Whisper model used | **GPU** RTX 3070 Ti 8 GB, 13 min audio, large-v2: fp16 1m03s (about 0.08 RTF), int8 59 s, batch 8 int8 16 s (about 0.02 RTF) [V-opened]. **CPU** i7-12700K, 8 threads, *small*: int8 1m42s for 13 min (about 0.13 RTF), int8 batch 8 51 s (about 0.065 RTF) [V-opened]. large-v3-turbo on an unnamed GPU, 13 min: fp16 19.2 s, int8 19.6 s (about 0.025 RTF) [V-opened, issue #1030]. **No published CPU turbo int8 RTF was found** [V-opened #1030 says CPU rows are missing] | GPU: large-v2 int8 2.9 GB VRAM, fp16 4.5 GB; turbo int8 about 1.5 GB VRAM and 1.5 GB RAM [V-opened]. CPU small int8 1.5 GB RAM [V-opened] | Python only. Run it as a local HTTP/gRPC sidecar and call it from .NET [I] | 1.2.1 on 31 Oct (year not shown; probably 2025) [V-opened releases; year I] |
| **whisper.cpp** | MIT [V-opened] | Yes | tiny 75 MiB / base 142 MiB / small 466 MiB / medium 1.5 GiB / large 2.9 GiB on disk, roughly 0.27 / 0.39 / 0.85 / 2.1 / 3.9 GB RAM [V-opened]. large-v3-turbo q5_0 is 547 MiB [V-search] | Same as the Whisper model used | Backends: AVX/AVX2/AVX512, OpenBLAS, OpenVINO, Vulkan, CUDA, ROCm and others [V-opened]. Encoder-only bench (one 30 s window): Ryzen 9 5950X, 8 threads, AVX2: small 1.4 s, medium 4.4 s, large 8.1 s. Ryzen 9 3900X: small 2.9 s, large 16.9 s. Dual Xeon Silver 4214, 22 threads: large-v3-turbo q5_0 13.9 s [V-opened, issue #89]. CPU-only large models are therefore slow for interactive use unless the audio context is cut down [I] | See size column | **Whisper.net** (MIT) NuGet: CPU, NoAvx, CUDA 12/13, Vulkan (Windows x64 only), OpenVINO, CoreML, plus Parakeet runtimes. Needs Windows 11 / Server 2022+ or Linux glibc 2.31 [V-opened]. Whisper.net version 1.9.1 in its README [V-opened] | v1.9.6 on 23 Nov, marked latest (probably 2026) [V-opened; year I] |
| **OpenAI Whisper large-v3 / turbo** (the models themselves) | MIT for code and weights [V-opened] | Yes | large 1550M params (about 10 GB VRAM in the reference implementation); turbo 809M (about 6 GB VRAM, about 8x faster than large); medium 769M; small 244M [V-opened] | large-v3 zero-shot Turkish: **WER 6.04 % FLEURS test, 7.67 % Common Voice test** (paper's own normalizer) [V-search, arXiv 2611.03605]. CER 2.42 % FLEURS, 5.15 % CV25 [V-search, BuzzASR card]. Turbo zero-shot 13.5 % WER on MediaSpeech-tr (author-measured) [V-search]. Turbo is about 0.4 pp worse than v3 on average across languages and reportedly hallucinates more on very short or noisy clips (secondary blog) [V-search]. The official per-language table is in the Whisper repo/paper but the Turkish row was not extracted [V-opened page mentions table; value not read] | Through faster-whisper or whisper.cpp | — | Through Whisper.net or the sidecar | Turbo has no translation task; irrelevant here [V-opened] |
| **Vosk** Turkish (`vosk-model-small-tr-0.3`) | Apache 2.0 per the Vosk model list [V-search; site blocked] | Yes | 35 MB [V-search] | Official WER "TBD". Third-party: 30.5 % (MediaSpeech paper, version unknown), 34.1 % WER / 10.3 % CER on FLEURS-TR [V-search] | Very light; runs on a Raspberry Pi class device [V-search "for Android and RPi"] | Under 300 MB RAM [I] | Vosk C# NuGet exists [I] | Old model (0.3). **Too inaccurate for ERP use** [I] |
| **sherpa-onnx** (runtime) | Apache-2.0 [V-opened] | Yes for the runtime. Each model has its own license | — | **No official Turkish ASR model from k2-fsa** [V-search]. Community models: `atasoglu/seda-v0.1` streaming Zipformer2, 66M params, int8 ONNX, 11.60 WER (test set not stated); `seda-v0.2-tiny` 4.5M params, claimed better than v0.1; `duxx/turkish-stt-zipformer` 23.6M params; `ufakzeka-kulak` 31.6M (arXiv 2611.03605) [V-search]. **Licenses of these models were not verified** | Streaming transducers are built for low-latency CPU use [V-search] | Small (tens of MB) [I] | C# binding and dotnet-examples exist in the repo [V-opened]. NuGet package name not shown on the page [V-opened]; it is `org.k2fsa.sherpa.onnx` [I] | Active; release date not visible on the page [V-opened] |
| **NVIDIA Parakeet-TDT-0.6B-v3 / Canary-1B-v2** | CC-BY-4.0 [I] | — | 0.6B / 1B | Covers 25 European languages (EU languages plus ru and uk). **Turkish is very probably not included** [V-search + I] | — | — | Whisper.net has a Parakeet runtime [V-opened], useless here without Turkish | — |
| **NVIDIA Riva / ASR NIM** | NVIDIA AI Enterprise subscription needed for production [I] | Paid | — | **tr-TR is listed** in the Riva 2.24 ASR docs and the ASR NIM 26.02 support matrix. Riva 2.19 covered "tr" through a multilingual model [V-search] | GPU only [I] | Needs a data-centre or RTX GPU [I] | gRPC, so a .NET gRPC client is possible [I] | Active (NIM 26.02) [V-search] |
| **Speechmatics on-prem** | Commercial, through sales [V-search secondary] | Paid | — | Turkish is offered in real-time and batch; on-prem deployment advertised [V-search]. Turkish listed in legacy batch container docs [V-search] | CPU and GPU containers; batch diarization needs the GPU container [V-search] | — | REST / WebSocket [I] | Active [V-search] |
| **Deepgram self-hosted** | Commercial | Paid | — | Turkish added to Nova-3 in Oct 2025, improved Turkish models Aug 2026. Self-hosted customers request models from their account rep [V-search] | GPU [I] | — | REST / WebSocket; community .NET SDK [I] | Active [V-search] |
| **Azure Speech containers** (STT, Custom STT) | Microsoft commercial | Paid | — | tr-TR STT image tag `4.9.0-amd64-tr-tr` seen; latest STT container version 5.1.0 [V-search]. Microsoft's tr-TR STT accuracy is not published [I] | CPU container [I] | Several GB RAM per container [I] | Speech SDK for .NET pointed at the container host [I] | Active [V-search] |

### 1a. Azure **disconnected** containers (the only Microsoft route compatible with a closed network)
- **Approval:** you submit a request form and wait for approval. The decision is emailed within about 10 business days [V-search, MS FAQ]. After approval you buy the "Commitment tier disconnected containers" pricing tier. That option only appears once you are approved [V-search].
- **Billing:** commitment plans are annual, on a calendar-year period. Extra quota is bought by raising the unit count [V-search]. **No price could be read:** the dollar amounts were stripped from the search snippets, and Microsoft says to contact sales for a quote [V-search]. Do not budget without a quote.
- **Features in disconnected mode:** Speech to text, Custom Speech to text and Neural Text to speech are listed as disconnected commitment tiers [V-search, FAQ]. No SLA [V-search].
- **tr-TR availability:** STT `...-tr-tr` tag seen [V-search]. Neural TTS container tag `3.11.0-amd64-tr-tr-emelneural` (voice tr-TR-EmelNeural) seen [V-search]. The NTTS container's latest version is 4.1.0 [V-search]. I did not confirm that the *disconnected* NTTS build includes tr-TR [gap]. Cloud tr-TR voices also include AhmetNeural [V-search], but container availability for it was not checked.
- **Custom phrase list locally:** **no source confirmed** whether phrase lists work against the (disconnected) STT container [V-search gap]. Phrase lists are a runtime SDK feature with a limit of 500 to 2,000 phrases [V-search]. **Custom Speech models are trained in the cloud portal** [V-search: "model from the custom speech portal"]. Training one with customer or supplier names would **break the rule** [I]. Only a local runtime phrase list (if supported) or post-STT local fuzzy correction is compliant [I].
- **No retirement notice** was found for the Speech containers [V-search, single query].

---

## 2. TTS (Turkish) comparison

| Engine / voice | License (exact) | Commercial use? | Size / quality | CPU/GPU, latency | .NET path | Maintenance |
|---|---|---|---|---|---|---|
| **Piper engine, `OHF-Voice/piper1-gpl`** | **GPL-3.0** (repo license, COPYING) [V-opened] | Yes, but under GPL terms. Internal use without distribution creates no copyleft obligation; bundling it into a product you ship to others does [I, not legal advice]. It embeds espeak-ng, which is also GPL [V-opened] | — | CPU real time. Measured RTF about 0.15 on an i7-1255U (Persian voice, arXiv Dec 2025, through a secondary site) [V-search] | libpiper C/C++ API [V-opened], so P/Invoke is possible. Or run Piper's HTTP server as a sidecar [I] | **v1.9.0 on 3 Dec** (2026 per sequence), v1.8.0 on 4 Sep [V-opened releases] |
| **Old `rhasspy/piper`** | MIT, **archived 6 Oct 2025** [V-search] | Yes, but frozen and still needs espeak-ng (GPL) for phonemes [V-search] | — | — | — | Archived |
| **Piper voice `tr_TR-dfki-medium`** | Dataset **CC BY-NC-SA 4.0**; fine-tuned from en_US lessac [V-search, MODEL_CARD snippet] | **No.** Non-commercial dataset and a research-only lessac base [V-search + V-opened LICENSING.md on lessac] | 22.05 kHz, 1 speaker, medium [V-search] | CPU | — | — |
| **Piper voice `tr_TR-fettah-medium`** | MODEL_CARD lists dataset "License: CC0", Dataset URL NabuCasa/voice-datasets [V-search]. The NabuCasa repo is CC0 but **shows no Turkish dataset** [V-opened]. Training base not seen | **Unclear, treat as not cleared.** It is **absent from Piper's COMMERCIAL_USE.md list** [V-opened: no tr_TR voice listed]. Voices fine-tuned from lessac are excluded, and many voices were retrained in late 2026 to remove lessac [V-opened] | 22.05 kHz, medium; added 1 Feb 2024 [V-search]. Also packaged for sherpa-onnx as `csukuangfj/vits-piper-tr_TR-fettah-medium` [V-search] | CPU | sherpa-onnx C# | — |
| **Piper voice `tr_TR-fahrettin-medium`** | **Not found.** The MODEL_CARD was not reachable; the repo-level "MIT" tag does not cover individual voices [V-search + V-opened LICENSING.md] | **Unclear.** Not on the COMMERCIAL_USE list [V-opened] | 63.2 MB onnx [V-search] | CPU | — | — |
| **sherpa-onnx TTS** (runtime) | Apache-2.0 [V-opened] | The runtime yes. **Voice licenses still apply.** Piper/VITS voices need espeak-ng phonemization (GPL data/library) [I, verify] | Supports VITS/Piper, Kokoro, Matcha and others [V-opened] | CPU | C# bindings [V-opened] | Active [V-opened] |
| **FreyaTTS-small** (Turkish) | **Apache-2.0** for weights, inference and training code; AudioVAE2 (from VoxCPM2) also Apache-2.0 [V-search, HF card] | **Yes**, per the card [V-search] | 183M params, 48 kHz, single fixed speaker, no cloning. 8.0 % WER / 3.0 % CER on Freya-TR-Eval, ranked 3rd of 7 open sub-1B Turkish TTS [V-search]. Tech report arXiv 2607.09530 | Flow-matching DiT, so a GPU is probably needed for low latency [I] | Python sidecar [I] | 2026 [V-search] |
| **EMA Lightning / ema-tts** (Turkish) | Apache-2.0 per the SSD Nodes comparison [V-search] | Yes, per a secondary source [V-search] | 48 kHz, one voice [V-search] | Not measured [V-search] | Sidecar [I] | — |
| **Trendyol-TTS** | MIT metadata, but private training data [V-search] | Grey area [V-search] | — | — | — | — |
| **Coqui XTTS-v2** | Weights under the **Coqui Public Model License (CPML)**, non-commercial; training commercial models also not allowed [V-search]. Code in the idiap fork is MPL-2.0 [V-opened]; the fork calls the original repo unmaintained [V-opened] | **No** (Coqui the company shut down, so a commercial licence is very likely unobtainable [I]) | 17 languages including **tr**; voice cloning from about 6 s [V-search] | GPU recommended [I] | — | Fork active [V-opened] |
| **Meta MMS-TTS `facebook/mms-tts-tur`** | **CC-BY-NC 4.0** [V-search] | **No** | VITS, 16 kHz [V-search] | CPU OK [I] | — | — |
| **Kokoro-82M** | Apache-2.0 [I] | Yes (base) | **No official Turkish** [V-search]. Community fine-tune `duxx/kikiri-turkish-base` (about 53 h, 3 speakers, espeak-ng phonemes), license not checked [V-search] | CPU OK [I] | sherpa-onnx supports Kokoro [V-opened] | — |
| **MeloTTS** | MIT, "free for commercial and non-commercial use" [V-opened] | Yes | **No Turkish** (EN/ES/FR/ZH/JA/KO) [V-opened] | Claims CPU real time [V-opened] | — | — |
| **F5-TTS** | Code MIT; **pretrained weights CC-BY-NC** (Emilia data) [V-opened] | **No** for the shipped weights | ZH/EN base; no Turkish [V-opened] | GPU | — | v1 base Mar 2025 [V-opened] |
| **Parler-TTS** | Apache-2.0 repo [V-opened] | Yes | English-only checkpoints; multilingual listed as future work [V-opened] | GPU | — | Last news 8 Aug 2024 [V-opened] |
| **eSpeak NG** | **GPL-3.0-or-later** [V-opened] | Yes under GPL | Formant synthesis [V-opened], so a robotic voice. Turkish is supported among 100+ languages [I]. Usable as a fallback only [I] | CPU, trivial | Process call [I] | Active [I] |
| **Azure Neural TTS container** | Microsoft commercial (disconnected needs approval and a commitment tier) | Yes (paid) | `tr-tr-emelneural` container tag seen (3.11.0) [V-search] | CPU container [I] | Speech SDK [I] | Latest NTTS 4.1.0 [V-search] |
| **Sestek (Knovvu TTS)**, Turkish vendor | Commercial, license-managed on-prem [V-search] | Yes (paid) | Turkish voices **Nil** and **Aras**; on-prem release notes; in-house stack [V-search] | — | — (ask the vendor) | Active [V-search] |
| **Voiser**, Turkish vendor | Commercial; on-prem TTS/STT pages exist [V-search] | Paid | — | — | — | — |
| ReadSpeaker / Cartesia / Soniox / Murf | Seen in results with Turkish TTS [V-search] | Paid | On-prem availability **not checked** | — | — | — |

### 2a. Training your own commercially licensed Turkish Piper voice. Assessment: feasible [V-opened + I]
- **Data needed** (Piper TRAINING.md) [V-opened]: a `wav|text` CSV. Fine-tuning works with **under about 5 h** of audio (about 2,000 epochs); 10 to 15 h suggests 650 to 850 epochs; training from scratch needs 15 to 30 h. Only the `medium` quality setting works without other changes.
- **Base checkpoint:** do **not** use lessac (research-only Blizzard corpus) [V-opened]. Piper now recommends **`nl_BE-rdh-medium` (CC0, trained from scratch)** as the default base, or `en_US-hifi_tts_92-medium` (CC BY 4.0, attribution required) for higher-pitched speakers [V-opened LICENSING.md]. TRAINING.md links checkpoints at `rhasspy/piper-checkpoints` but **states no checkpoint license** [V-opened]. Confirm that an rdh `.ckpt` is published and its terms [I].
- **Hardware:** most voices were trained on an A6000 48 GB or a 3090 24 GB; users report 8 GB VRAM works. About 25 s per audio-hour per epoch on a 3090 [V-opened]. That is about 2,000 epochs x 5 h x 25 s ≈ 70 h of GPU time [I, arithmetic].
- **Rights:** commission a voice talent with a written contract that assigns or licenses the recordings for commercial synthetic voice use, and record a Turkish ERP-domain script (numbers, currency, dates, item and unit words) [I]. Ship the MODEL_CARD with the voice [V-opened]. Engine options: GPL piper1, or an Apache sherpa-onnx runtime (the espeak-ng phonemizer is still GPL) [I].

---

## 3. Patterns that satisfy the rule

```
[PTT mic, browser] --audio over VPN--> [on-prem STT service]  (audio never leaves site)
        -> transcript (contains names/amounts)
        -> [on-prem redaction/pseudonymization in ERP backend]
             - ERP master-data match (customers, suppliers, personnel, items) -> placeholders [CARI_1], [KISI_1]
             - money/amount/number regex + spelled-number parser -> [TUTAR_1]
             - NER fallback (BERTurk/spaCy-tr) for unknown person names -> [KISI_x]; fail-closed
        -> filtered text + tool schema -> [cloud LLM]  (sees only placeholders)
           NOTE (9 Dec 2026, AI-D64): sending masked placeholders to the cloud is NOT allowed today;
           AI-D64 refuses before egress and masked placeholders have no general approval (D-13, 19 §7.1).
        <- tool call(s) with placeholders / intent
        -> backend resolves placeholders locally, runs permissioned, CompanyId-scoped command/query
        -> deterministic backend calculator/formatter renders amounts (no LLM-generated numbers)
        -> Turkish response template with real names/amounts filled locally
        -> [on-prem TTS] -> audio to user
```
- Never send raw audio, audio-derived embeddings or the unredacted transcript to the cloud. Cloud LLM output that carries placeholders gets filled **locally** [I].
- **Amount rendering:** the LLM must not generate or paraphrase numbers. A deterministic backend turns `1.250,50 TL` into "bin iki yüz elli Türk lirası elli kuruş" and the TTS speaks it. This matches the AGENTS.md rule that formula/UI/report use one backend calculator [I].
- **Name handling:** match against local master data with Turkish-aware case-folding (İ/i, I/ı) and fuzzy or phonetic matching, so STT misspellings still get redacted. Run NER as a second net. If confidence is low, block the request or ask the user rather than sending [I].
- **Local NER options:** `dbmdz/bert-base-turkish-cased` (BERTurk) is MIT [V-search]. Fine-tunes like `akdeniz27/bert-base-turkish-cased-ner` are tagged MIT [V-search]. `savasy/bert-base-turkish-ner-cased` has no license found [V-search]. The spaCy `turkish-nlp-suite/tr_core_news_trf` pipeline is **CC-BY-SA-4.0**, with NER trained on a Turkish Wiki NER set and spaCy >=3.4.2,<3.5 [V-search]. Check the share-alike implications. Regex covers digits, `TL/₺/USD/EUR`, Turkish thousands and decimal format, and spelled-out numbers [I]. Whisper usually outputs digits for amounts [I].
- **STT vocabulary help without the cloud:** use Whisper `initial_prompt`/hotwords locally with the most frequent customer/item names (faster-whisper supports `initial_prompt`/`hotwords` [I]), or rescore the n-best/fuzzy match against master data in the backend [I]. Never use an Azure *cloud* Custom Speech training set or a cloud phrase list [I].

---

## 4. Hardware sizing for about 20 to 30 push-to-talk users [I unless marked]
Assumptions: utterances of 3 to 8 s; each user speaks occasionally, so peak concurrency is about 3 to 5 simultaneous requests. Target end-to-end STT under 1.5 s. LLM latency is separate.

| Option | Hardware | STT model | Expected STT per 5 s utterance | TTS | Notes |
|---|---|---|---|---|---|
| **A. CPU-only** | 1 server, 16 to 32 modern cores (Xeon Gold/EPYC with AVX-512/AVX2), 64 GB RAM | faster-whisper **small/medium int8**, or a Turkish streaming Zipformer (sherpa-onnx), or whisper.cpp turbo q5 with a reduced audio_ctx | small int8 on 8 threads is about 0.13 RTF on long audio [V-opened, i7-12700K]. Short clips carry the fixed 30 s-window encoder cost, about 1.4 to 2.9 s for small on 8 Ryzen threads [V-opened #89]. Expect roughly 1 to 3 s with small and 4 to 10 s with large/turbo on CPU [I] | Piper/VITS medium on CPU, RTF about 0.15 [V-search] | Feasible for the pilot. Accuracy drops with small/medium. Large-v3/turbo on CPU is too slow at peak [I] |
| **B. One mid GPU (recommended)** | Same server plus one 16 to 24 GB GPU (e.g. NVIDIA L4 24 GB, RTX 4000/4500 Ada, RTX A4500) | faster-whisper **large-v3-turbo int8/fp16** (about 1.5 to 2.5 GB VRAM per instance [V-opened #1030]); 2 to 3 instances or batched | Turbo GPU RTF about 0.025 on 13 min [V-opened #1030]. Expect about 0.2 to 0.5 s per short clip including overhead [I] | Piper on CPU, or FreyaTTS-small / own voice on the GPU | Plenty of headroom for 30 users. Allows large-v3 for hard cases. The GPU must be on-site |
| C. Vendor (Azure disconnected / Riva / Speechmatics / Deepgram / Sestek) | Per vendor | — | — | — | Use only if procurement accepts an annual commitment. Azure needs approval and a quote; Riva needs NVAIE and a GPU |

**Recommendation (my inference):** pilot with **faster-whisper large-v3-turbo on one mid GPU**, with whisper.cpp or Whisper.net as the in-process .NET alternative. Test on 50 to 100 real ERP utterances (names, item codes, amounts) before choosing between turbo and large-v3. For TTS there is **no cleared off-the-shelf Piper Turkish voice**, so either:
- (a) evaluate **FreyaTTS-small (Apache-2.0)** on the GPU, or
- (b) commission a 5 to 10 h Turkish voice and fine-tune Piper from the CC0 rdh base, or
- (c) buy a commercial on-prem engine (Sestek, or Azure disconnected NTTS tr-TR-EmelNeural).

Keep the **cloud LLM decision separate**: it is allowed only for redacted text.

---

## 5. Pages
**Opened (WebFetch, github.com):**
- SYSTRAN/faster-whisper: README, releases, issue #1030
- ggml-org/whisper.cpp: README, releases, issue #89
- openai/whisper
- sandrohanea/whisper.net
- k2-fsa/sherpa-onnx
- OHF-Voice/piper1-gpl: README, releases, docs/LICENSING.md, docs/COMMERCIAL_USE.md, docs/TRAINING.md
- NabuCasa/voice-datasets
- idiap/coqui-ai-TTS
- espeak-ng/espeak-ng
- huggingface/parler-tts
- SWivid/F5-TTS
- myshell-ai/MeloTTS

**Failed (session network blocked):** alphacephei.com/vosk/models, huggingface.co/rhasspy/piper-voices.

**Search-snippet only:**
- Microsoft Learn (disconnected containers, FAQ, commitment tier, STT/NTTS container tags, phrase list, language support), Azure pricing
- HF model cards: Piper tr_TR dfki/fettah/fahrettin, mms-tts-tur, FreyaTTS, XTTS-v2, Kokoro/kikiri, seda, duxx, BuzzASR, selimc turbo-tr, spaCy tr_core_news_trf, BERTurk/NER
- arXiv 2611.03605, 2509.14128, 2607.09530
- NVIDIA Riva/NIM docs and blog
- Speechmatics docs/site, Deepgram changelog/blog
- Sestek datasheet/docs, Voiser
- SSD Nodes Turkish TTS comparison, Piper RTF blogs, whispernotes blog

## 6. Open gaps to verify before deciding
1. The fettah and fahrettin MODEL_CARD Training/base lines (needs huggingface.co access).
2. Whether Azure *disconnected* NTTS includes tr-TR, and whether STT containers accept runtime phrase lists. Also get an Azure disconnected price quote.
3. Licenses of the seda/duxx/ufakzeka Turkish sherpa-onnx models.
4. Real CPU latency of turbo int8 on the target server (no published number). Benchmark on site.
5. Whether a sherpa-onnx Piper deployment pulls in GPL espeak-ng code (license review).
6. The official Whisper Turkish FLEURS/CV15 WER row (repo/paper table not extracted).
