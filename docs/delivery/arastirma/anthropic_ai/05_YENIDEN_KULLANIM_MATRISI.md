# 05 — Hazır çözümlerin yeniden kullanım matrisi (9 Aralık 2026)

> Ajan araştırma çıktısıdır; **karar değildir**. Tam alan seti (istem §17'deki 30 alan) makine okunur biçimde:
> [`05_YENIDEN_KULLANIM_MATRISI.csv`](05_YENIDEN_KULLANIM_MATRISI.csv). Bu dosya özet ve gerekçedir.
> Süre/maliyet tahminleri **[Ç]** kaba aralıktır (geliştirici-gün = 1 deneyimli geliştirici × 1 gün); gerçek SQL, CI ve
> iki bağımsız K3 review süreleri dahildir ama ölçülmemiştir.

## Sınıflar

- **A** Doğrudan kullanılabilir · **B** Küçük adapter/yapılandırma · **C** İş mantığı uyarlaması · **D** Yalnız mimari/prompt/iş
  akışı referansı · **E** Kullanılmamalı
- Ortam: **GEL** geliştirme ortamı · **CANLI** canlı ERP · **AISRV** bağımsız AI servisi · **MCP** · **ARKA** arka plan
  otomasyonu · **YÖN** yönetici asistanı · **ÇAL** çalışan asistanı

## Matris (özet)

| # | Çözüm | Geliştirici | Lisans | Sınıf | Ortam | GöymenERP'deki yer / gerekçe | Süre [Ç] |
|---|---|---|---|---|---|---|---|
| 1 | csharp-lsp, typescript-lsp eklentileri | Anthropic | Apache-2.0 | **A** | GEL | Claude Code'da .NET/React gezinme; kurulum geliştirici kararı | 0,5 gün |
| 2 | code-review / pr-review-toolkit eklentileri | Anthropic | Apache-2.0 | **A** | GEL | Mevcut review kapısına ek görüş; K3 iki bağımsız review'un yerine geçmez | 0,5 gün |
| 3 | `/security-review` (yerleşik) + security-guidance | Anthropic | Commercial Terms / Apache-2.0 | **A** | GEL | AI/egress kodunda ek güvenlik taraması | 0 |
| 4 | skill-creator (skill + eval) | Anthropic | Apache-2.0 | **A** | GEL | `goymen-*` iç skill'lerini yazma/ölçme | 0,5 gün |
| 5 | document-skills: xlsx, docx, pptx, pdf | Anthropic | Apache-2.0 (2026-11-06'dan beri) | **A** (GEL) / **C** (CANLI) | GEL, YÖN | GEL: analistin sentetik/izinli veriyle rapor, sunum, mutabakat belgesi üretmesi. CANLI: API Skills ZDR değil + AI-D64 → canlı rapor dosyası .NET'te deterministik üretilmeli (mevcut DocumentGeneration + CSV/XLSX dışa aktarım); Skill yalnız biçim referansı | GEL 0,5 gün; CANLI 5–10 gün (deterministik şablon) |
| 6 | Resmî C# SDK (NuGet `Anthropic` 13.x) | Anthropic | Apache-2.0 | **B** | CANLI, AISRV | Mevcut elle yazılmış `AnthropicMessagesProtocolAdapter` yerine veya altında taşıyıcı; **ancak** repo SDK'sız elle yazılmış adaptör + pin + egress filtresi tasarımını seçmiş; SDK eklemek NuGet/supply-chain ve recovery envanteri etkisi yaratır → karar gerektirir. Alternatif: SDK'sız gerçek `HttpClient` taşıyıcı | 5–8 gün (taşıyıcı + composer + testler) |
| 7 | MCP C# SDK (`ModelContextProtocol.AspNetCore`) | MCP / Microsoft | Apache-2.0 | **B** | MCP, GEL | Canlı için gerekli **değil**; ileride Claude Code/Cowork'te analistlerin salt okunur GöymenERP araçlarını kullanması istenirse iç ağda MCP sunucusu | 8–15 gün (ertelenir) |
| 8 | Finance eklentisi — reconciliation, variance-analysis, close-management | Anthropic | Apache-2.0 | **C** | CANLI (metin), YÖN | Prompt/kontrol listesi kaynağı; formüller backend calculator + golden; eşikler Settings | 3–6 gün (metin uyarlama) + backend özelliği ayrı |
| 9 | Finance — journal-entry, financial-statements, journal-entry-prep | Anthropic | Apache-2.0 | **D** | GEL | Mevcut fiş taslağı + muhasebeci onayı daha güçlü; resmî tablolar Mikro'da | 1–2 gün (bilgi kartı) |
| 10 | Finance — audit-support, sox-testing | Anthropic | Apache-2.0 | **D/E** | GEL | SOX Türkiye'de yasal değil; yalnız iç kontrol rehberi; canlıda **E** | 0 |
| 11 | Finance `~~erp` connector düzeni | Anthropic | Apache-2.0 | **B** | MCP, GEL | #7 yapılırsa Claude Code/Cowork'te bağlanır | #7'ye dahil |
| 12 | SMB `shared/` kuralları (absent-is-not-zero, chain-seams, untrusted-content, tenant-scope, personal-data, currency-and-locale) | Anthropic | Apache-2.0 | **B** | CANLI, ÇAL, YÖN | Asistan sistem talimatına ve eval setine Türkçe uyarlanarak; atıf (Apache §4) | 2–3 gün |
| 13 | SMB business-pulse / monday-brief | Anthropic | Apache-2.0 | **C** | YÖN, ARKA | Work sabah özeti + `work.morning-summary.v1` var; çıktı şablonu ve eşik yapısı referans; içerik deterministik KPI'lardan | 5–10 gün (KPI okuma araçları + şablon) |
| 14 | SMB report-builder / report-pack | Anthropic | Apache-2.0 | **C** | YÖN, ÇAL | Doğal dil → kayıtlı rapor tanımı (AI-16); veri yalnız Reporting araçlarından | 8–12 gün |
| 15 | SMB invoice-chase | Anthropic | Apache-2.0 | **C** | ÇAL | Ton eşleme + Türkçe şablon; kayıt e-postası önizleme/onay (AI-D55) üzerinden; tutar/kişi adı buluta gitmez (AI-D64) → taslak gövdesi deterministik şablon + model yalnız ton/ifade (tutarsız) | 4–6 gün |
| 16 | SMB cash-flow-snapshot | Anthropic | Apache-2.0 | **C** | YÖN | Önce deterministik nakit planı servisi (FNS-D135, canlı sonrası); formül metni spesifikasyon girdisi | 10–20 gün (backend) |
| 17 | SMB inventory-planner / restock | Anthropic | Apache-2.0 | **C** (büyük) | ÇAL | Perakende SKU modeli; çelikte ton/kg, bobin, MRP, fire; yalnız mantık referansı | 15–25 gün (backend) |
| 18 | SMB ap-processor / pay-the-bills | Anthropic | Apache-2.0 | **C** (orta) / ödeme kısmı **E** | ÇAL | Fatura eşleme açıklaması referans; ödeme AI kapalı listesinde | — |
| 19 | SMB month-end-prep / close-month | Anthropic | Apache-2.0 | **C** (büyük) | YÖN | Kapanış kontrol listesi Work görevi olarak; settlement mantığı uymaz | 5–8 gün (kontrol listesi) |
| 20 | SMB build-agent | Anthropic | Apache-2.0 | **D** | ÇAL | AI-D19(b) tarif kütüphanesi tasarım referansı | — |
| 21 | SMB payroll-prep, plan-payroll, tax-prep, tax-season-organizer | Anthropic | Apache-2.0 | **E** | — | ABD bordro/vergi; bordro kapsam dışı | — |
| 22 | SMB lead-*, outreach-composer, crm-autopilot, grow-pipeline, call-list | Anthropic | Apache-2.0 | **D** | GEL | CRM ertelendi; ihracat müşteri araştırması için GEL'de referans; müşteri verisi buluta yapıştırılmaz | — |
| 23 | SMB build-connector | Anthropic | Apache-2.0 | **E** | — | Zapier/"doğrudan API yok" ilkesi şemalı araç yaklaşımıyla çelişir | — |
| 24 | SMB contract-review / legal eklentisi | Anthropic | Apache-2.0 | **D** | GEL | Türk hukuku yok; canlıda belge serbest metni kapalı (AI-D63) | — |
| 25 | `anthropics/financial-services` (GL Reconciler, Month-End Closer…) | Anthropic | Apache-2.0 | **D** | GEL | Yatırım bankacılığı odaklı; metodoloji referansı | — |
| 26 | claude-quickstarts: financial-data-analyst, customer-support-agent | Anthropic | MIT | **D** | GEL | Next.js/Python demo; mimari referans | — |
| 27 | claude-quickstarts: managed-agents/daily-brief, knowledge-wiki | Anthropic | MIT | **D** | — | Managed Agents ZDR değil ve on-prem uyumsuz; sabah özeti/bilgi wikisi tasarım referansı | — |
| 28 | claude-cookbooks (tool_use, evals, cost/latency, skills) | Anthropic | MIT | **D** | GEL | Eval, caching, araç tasarımı tarifleri | — |
| 29 | Claude Agent SDK (Py/TS) | Anthropic | Commercial Terms (TS proprietary) | **D** (canlı) / **A** (GEL zaten Claude Code) | GEL | Canlı ERP'de gereksiz: Claude Code binary'si + dosya/bash araçları getirir; ERP .NET; kendi araç döngüsü zaten var (bkz. 06 §5) | — |
| 30 | Managed Agents | Anthropic | Commercial Terms | **E** (şimdilik) | — | ZDR/HIPAA dışı, veri Anthropic sandbox'ında, ERP public olmalı | — |
| 31 | MCP connector (Messages API) | Anthropic | Commercial Terms | **E** (şimdilik) | — | Yalnız public HTTP; ZDR değil; ERP VPN arkasında | — |
| 32 | mcp-tunnels eklentisi | Anthropic | Apache-2.0 | **E** | — | Research preview, ZDR değil; on-prem sınırını deler | — |
| 33 | Computer use | Anthropic | Commercial Terms | **E** | — | ERP'yi ekran üzerinden sürmek yetki/audit/idempotency kurallarını atlar | — |
| 34 | Azure AI Speech (tr-TR STT/TTS) | Microsoft | Ticari | **B** | CANLI (ses) | Sesli asistan birincil aday; sağlayıcı kararı insan kapısı | 6–10 gün |
| 35 | faster-whisper | SYSTRAN (Whisper: OpenAI) | MIT | **B** | CANLI (ses), yerel | Gizlilik alternatifi; GPU (OPEN-014) | 5–8 gün + donanım |
| 36 | ElevenLabs API (TTS/STT) | ElevenLabs | Ticari | **B** (TTS alternatifi) | CANLI | ZRM/AB yalnız Enterprise | 3–5 gün |
| 37 | ElevenLabs Agents / Emergent | ElevenLabs / Emergent | Ticari | **E** | — | ERP'yi internete açmayı ve veriyi üçüncü taraftan geçirmeyi gerektirir | — |
| 38 | LiveKit Agents / Pipecat | LiveKit / Daily | Apache-2.0 / BSD-2 | **D** | — | Tam çift yönlü ses ileride; MVP'de gerekmez | — |
| 39 | Web Speech API, Piper dfki, XTTS-v2, MMS, Kokoro (Türkçe) | — | çeşitli | **E** | — | KVKK (Google'a gider) / ticari değil / Türkçe yok | — |
| 40 | CodeXR AI Sidebar "Friday" | CodeXR (üçüncü taraf) | Lisans doğrulanamadı | **D** | — | Yalnız görsel ilham; mevcut AiPanel var | — |

## Gerekçe özeti

1. **Gerçek yeniden kullanılabilir kod** (soru 4) çok azdır: Anthropic eklentileri ve knowledge-work skill'leri **kod
   içermez** (Markdown). Kod içeren resmî varlıklar: **C# SDK** (Apache-2.0), **MCP C# SDK** (Apache-2.0), document skill
   script'leri (Python; xlsx/docx/pptx/pdf işleme — Apache-2.0), quickstart/cookbook örnekleri (MIT, demo kalitesi),
   Agent SDK (ticari şartlar).
2. **Canlı GöymenERP'de doğrudan kullanılabilen (A) Anthropic varlığı yoktur** (soru 2): canlıda kullanılabilecek olan
   Anthropic **API'si**dir (Messages + tool use + caching + structured outputs), mevcut gateway üzerinden ve AI-D62
   karşılaştırması + Sinan aktivasyonu sonrası.
3. **Yalnız prompt/iş akışı içerenler** (soru 3): Finance (8 skill), Small Business (44 skill), legal, financial-services,
   build-agent, business-pulse vb. — hepsi.
4. **Sıfırdan geliştirilmesine gerek olmayanlar** (soru 7): AI paneli, gateway, araç kataloğu, önizleme/onay, audit,
   bütçe, geri bildirim, eval runner (zaten var); Claude istemcisi (C# SDK veya mevcut adaptör); MCP sunucu altyapısı (C#
   SDK); belge üretimi skill'leri (geliştirme ortamı); ses STT/TTS (Azure/whisper); asistan davranış kuralları (SMB
   `shared/`); kapanış/mutabakat/varyans metodolojisi (Finance metinleri).
5. **Yalnız connector değişikliği** (soru 8): Claude Code/Cowork bağlamında finance `journal-entry`/`financial-statements`
   veri çekme adımı ve SMB `report-builder`/`report-pack`/`business-pulse` — **ancak** bunun için bir GöymenERP MCP
   sunucusu (#7) ve şirket verisinin Claude.ai/Cowork'e gitmesine dair OPEN-020 + AI-D64 kararı gerekir. Canlı ERP içinde
   "connector değişikliği" kavramı yoktur; araçlar zaten var.
6. **Önemli iş mantığı uyarlaması** (soru 9): cash-flow-snapshot, inventory-planner/restock, month-end-prep/close-month,
   ap-processor, variance-analysis, invoice-chase (AI-D64 nedeniyle), Finance kapanış (Türkiye).
