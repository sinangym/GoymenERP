> **Ham kanıt (ajan çıktısı, 9 Aralık 2026).** Bütünleşik denetim oturumunun salt-okur araştırma ajanı tarafından üretildi; düzenlenmedi. Etiketler: [V]/[V-opened] doğrulandı, [V-search] yalnız arama özeti, [I] çıkarım. Bağlayıcı karar değildir; özet ve düzeltmeler üst klasördeki numaralı dokümanlardadır.

# Göymen ERP AI layer: read-only code audit against AI-D62/AI-D63/AI-D64

Repo `/home/user/GoymenERP`, branch `claude/goymen-anthropic-ai-research-cicb91`, HEAD `e84972a`. Nothing was modified, built or run (except read-only python one-liners over the JSON contracts).
Paths below are relative to the repo root. `Api/Ai` = `src/backend/GoymenERP.Api/Ai`, `BB/Ai` = `src/backend/BuildingBlocks/GoymenERP.BuildingBlocks/Ai`.

Decision text (docs/decisions/SINAN_KARARLARI_2026-12-06_ACILIS_HAZIRLIK.md:233, AI-D64): only questions with no personal data may go to a cloud model. Content with a person name or a money amount never goes to the cloud, and the system refuses. The name/contact mask is only an extra safety net, not an approved way to send data out. Questions with a name or amount are not answered for now (AI-D63: no in-house model). The mask and the refusal rule are measured on evaluation-set examples before cloud AI opens.
AI-D62 (line 231): compare Anthropic and OpenAI on 150–200 personal-data-free questions; the set is prepared Jan 2027 and the comparison runs Feb 2027 in the test environment, with keys Sinan enters.
No source file, test or tool mentions AI-D62/63/64. The only hits are the decision index text itself (contracts/ai/decision-index-v1.json:53662–53744).

---

## 0. Architecture in one paragraph (needed for every answer below)

A panel question goes through two model touchpoints:
1. **Planner**: `IAiModelProviderV1.PlanAsync` (Api/Ai/AiModelProvider.cs:26–31 = file lines after `AiModelToolV1`). It picks READ tool calls. The planner is the only place the External adapters (Anthropic/OpenAI) are wired: `ExternalAiModelProvider` (Api/Ai/External/ExternalAiModelProvider.cs:42).
2. **Composer**: `IAiAnswerComposerV1.ComposeAsync` (Api/Ai/Gateway/AiAnswerComposer.cs:29–42), reached only through `AiGateway.ComposeAsync` (Api/Ai/Gateway/AiGateway.cs:37). It turns tool results into text. **Only Fake composers exist** (AiAnswerComposer.cs:50 `FakeAiAnswerComposer`; Evaluation/FakeAiEvalAnswerComposer.cs:17). Both are in-process.

Tools run in-process between the two (AiAskService.cs:186–199). **Tool results are never sent to the planner.** They would go to the cloud only through a cloud composer, and none exists.
The gateway picks a composer by `runtime.Provider == composer.ProviderKind` AND route placement (AiGateway.cs:73–76). So with `Ai:Provider=External` no composer matches, and every ERP/chat answer is `Unavailable` (AiGateway.cs:75–76). That check runs before the budget reservation.

---

## 1. External adapters and transport

### 1.1 What is implemented
File: Api/Ai/External/AiExternalProtocolAdapters.cs
- Adapter contract `IAiExternalProtocolAdapterV1` (lines 11–21): `BuildRequest(config, apiKey, systemInstruction, userContent)` → `AiExternalHttpRequestV1`; `ReadText(response)` → string. Text in, text out only; no tool schema parameter.
- **OpenAiChatCompletionsProtocolAdapter** (56–123)
  - Request (62–84): `model`, `max_completion_tokens`, `store:false`, `response_format:{type:json_object}`, messages `[system, user]`. Headers `Authorization: Bearer <key>` and `Accept: application/json`. **No `Content-Type` header is set**; the transport has to add it.
  - Response (86–122): non-2xx → `http_status`; parses `choices[0]`; `finish_reason=="length"` → `truncated`; `message.refusal` → `model_refused`; returns `message.content`. Usage/token counts are **not read**. No `tool_calls` parsing.
- **AnthropicMessagesProtocolAdapter** (126–191)
  - Request (132–158): `model`, `max_tokens`, `system`, one `user` message. Headers `x-api-key`, `anthropic-version` (from config `ProtocolVersion`; missing → `not_ready`, lines 136–139), `Accept`. **No Content-Type.** No `temperature`, no `tools`, no `tool_choice`, no `stream`.
  - Response (160–190): non-2xx → `http_status`; `stop_reason=="max_tokens"` → `truncated`; `"refusal"` → `model_refused`; concatenates `content[]` blocks of `type=="text"`. **`tool_use` blocks are silently ignored**, there is no `tool_use` parsing at all. Usage is not read. Other stop reasons (`tool_use`, `pause_turn`) get no special handling.
- **Tool calling is not native on either protocol.** The planner asks the model, in plain text, to reply with a JSON object `{"toolCalls":[{toolId,toolVersion,arguments}]}` (ExternalAiModelProvider.cs:53–57). `ParsePlan` (188–225) reads that strictly: exactly one root key and exactly 3 keys per call; anything else is `malformed_plan`.
- User content sent to the model = `{"question":..., "tools":[{toolId, version, fields[]}]}` (ExternalAiModelProvider.cs:165–185). Tool **descriptions are NOT sent**, even though `AiModelToolV1` carries one (AiModelProvider.cs:9–10; AiAskService.cs:156 passes `descriptor.Description`, and BuildUserContent drops it).
- Errors: closed codes in `AiExternalProviderFailuresV1` (AiExternalTransport.cs:40–51): not_ready, egress_unavailable, timeout, http_status, response_too_large, truncated, model_refused, malformed_response, malformed_plan. `AiExternalProviderException` puts only the code in its message (54–58). Request/response `ToString()` redact the body and headers (7–17).
- Timeout: a linked CTS with `config.Timeout` (ExternalAiModelProvider.cs:114–125); a cancel the caller did not ask for → `timeout`.
- Response size: checked **after** the full body is in memory (ExternalAiModelProvider.cs:132–135, `MaxResponseBytes`).
- **Streaming: none.** **Retries: none** (no retry, no backoff, no 429/529 handling; 429 is just `http_status`). **Usage/cost capture from the provider: none.**
- Readiness gates (`Evaluate`, ExternalAiModelProvider.cs:65–88; resolver in AiExternalOptions.cs:95–152):
  - `ActiveProvider` selected; exactly one matching entry; protocol adapter exists
  - https Endpoint with no userinfo/fragment (AiExternalOptions.cs:154–168)
  - Model, a valid `ApiKeySecretName`, ProtocolVersion where required, MaxOutputTokens/TimeoutSeconds/MaxResponseBytes > 0, PolicyRef
  - three attestations: `NoRetentionAttestationRef`, `NoTrainingAttestationRef`, `KvkkTransferAssessmentRef` (AiExternalOptions.cs:54–60, 132–137)
  - `transport.EgressAvailable`; `ProductionActivationRef` in Production; the secret exists.
- Secret source: `EnvironmentErpSecretReader` reads **process environment variables only** (src/backend/GoymenERP.Api/Security/EnvironmentErpSecretReader.cs:11–22). Registered in AiRuntimeServiceCollectionExtensions.cs:47. The key is read per call and revealed into the header (AiExternalProtocolAdapters.cs:80, 153).

### 1.2 Transport abstraction and implementations
- `IAiExternalTransportV1 { bool EgressAvailable; Task<AiExternalHttpResponseV1> SendAsync(AiExternalHttpRequestV1, CancellationToken) }`: Api/Ai/External/AiExternalTransport.cs:24–29. The doc comment (19–23) says live network egress is a human gate (OPEN-020, AI-D7) and no network implementation ships.
- `NoEgressAiExternalTransport` (32–38): `EgressAvailable=false`; `SendAsync` throws `egress_unavailable`. Registered with `TryAddSingleton` (AiRuntimeServiceCollectionExtensions.cs:46).
- Test transport: `RecordingTransport` (tests/GoymenERP.Api.IntegrationTests/AiExternalProviderTests.cs:360–380) records requests and returns canned responses.
- **No HttpClient-based transport exists.** No `IHttpClientFactory`/`AddHttpClient` anywhere in the backend. The only HttpClient in the backend is `new HttpClient{BaseAddress,Timeout}` for TCMB exchange rates (Modules/Settings/.../SettingsModuleExtensions.cs:159).

### 1.3 What is still missing before a real call can happen
1. **A network transport**: an `IAiExternalTransportV1` with `EgressAvailable=true`. It POSTs `request.JsonBody` to `request.Endpoint` with `request.Headers` plus `Content-Type: application/json` (the adapters do not add it), reads status and body, and enforces a response byte cap while streaming (the provider only checks after reading). It must be registered **before** `AddAiRuntime`, or with `Replace`, because the default is a `TryAdd` (line 46). Natural shape: a typed HttpClient via `AddHttpClient<…>` with `SocketsHttpHandler`, `HttpClient.Timeout` ≥ config timeout (the provider already applies a CTS), and an optional Polly retry for 429/5xx (no retry policy exists today).
2. **An egress policy source.** Even with a transport, `ReleaseQuestion` (ExternalAiModelProvider.cs:144–163) runs `AiEgressFilterV1` against `IAiExternalEgressPolicySourceV1.Current()`. The only implementation is `UnconfiguredAiExternalEgressPolicySource`, which always returns `Disabled` (lines 27–32; registered AiRuntimeServiceCollectionExtensions.cs:48). The filter then denies (BB/Ai/AiExternalEgressV1.cs:71), so **every question is refused**. A Settings-backed policy source (AI-D6) is still to be built.
3. **Config**: `Ai:Provider="External"`, `Ai:External:ActiveProvider`, a full `Providers[]` entry, the three attestation refs, an env var holding the key, and `ProductionActivationRef` in Production.
4. **An external composer** (`IAiAnswerComposerV1` with `ProviderKind="External"`, Placement Cloud). Without one, the planner may call out but the answer is always `Unavailable` (AiGateway.cs:73–76). The composer path would also need its own protocol code (composer request = instruction + numbered sources, AiAnswerComposer.cs:12–22), since the existing adapters only do the planner JSON.
5. **A Settings gateway policy version** with feature switches, a route `Answer × Internal → Cloud` with a deployment, and budget values (Modules/Settings/.../SettingsAiGatewayPoliciesV1.cs:50–62). Nothing is seeded (doc lines 7–11).
6. Proxy: no config key. .NET `HttpClient.DefaultProxy` honours `HTTPS_PROXY`/`NO_PROXY` env vars automatically. A proxy would otherwise be set on the handler in the new transport.
7. Base URL: `Ai:External:Providers[n]:Endpoint` must be the **full absolute https endpoint** (for example `.../v1/messages` or `.../v1/chat/completions`); the adapters do not append a path (AiExternalProtocolAdapters.cs:83, 157).

Note: when the request carries a hint (an explicit tool or an open-record context), `PlanAsync` returns the hint without calling the model (ExternalAiModelProvider.cs:96–99). The current UI always sends a hint in ERP mode: an explicit tool or `openRecordContext` (src/frontend/goymen-erp-web/src/ai/AiPanel.tsx:301–305). The Work command endpoint also always sends a hint (src/backend/GoymenERP.Api/Endpoints/AiEndpoints.WorkCommands.cs:41). So with today's UI, the external planner would **never actually be called**. Only an API caller with a free question and no tool would trigger it.

---

## 2. Egress data flow: everything that could leave the process

| # | Content | Leaves today? | Path | Screened? (file:line) | Detects names? | Detects money? |
|---|---|---|---|---|---|---|
| 1 | **User question** (ERP mode, no hint) | Would go to the **planner** (External) | ExternalAiModelProvider.cs:107,111,184 | `AiOutboundTextScreenV1.Screen` → refuse (ExternalAiModelProvider.cs:147–150), then `AiEgressFilterV1` with the policy (152–160) | **NO**. The person-name screen is **not called** here | Only with a currency symbol/code next to digits (BB/Ai/AiOutboundTextScreenV1.cs:40–43); a digit run of 7+ catches large numbers (37–38) |
| 2 | **User question** as composer `Instruction` (ERP mode) | Only if a cloud composer existed | AiAskService.cs:273–275 → AiGateway.cs:109–110 | Content class = `AiQuestionDataClassV1.Classify` (AiAskService.cs:267). It raises to Confidential **only** for IBAN/e-mail/digit run (BB/Ai/AiOutboundTextScreenV1.cs:62–72). **CurrencyAmount is deliberately excluded** (68–69); no name screen in ERP mode | **NO** | **NO** (an amount with a currency stays Internal unless it is 7+ digits) |
| 3 | **User question** in general-chat mode | Only if a chat-capable cloud composer existed (none: Fake has `SupportsGeneralChat=false`, AiAnswerComposer.cs:36; AiGateway.cs:75) | AiAskService.cs:120–121 → 273–275 | Both screens raise to Confidential: `AiOutboundTextScreenV1` + `new AiEvalPersonNameScreenV1()` (AiAskService.cs:270–272) → a cloud route is refused by placement (BB/Ai/AiGatewayVocabularyV1.cs:74–84; AiGateway.cs:67–71) | Partly: a 90-name given-name list + surname, or honorific (Evaluation/AiEvalPersonNameScreenV1.cs:25–34, 64–68); **no known-name list passed** (AiAskService.cs:271) | Currency-adjacent only (same regex) |
| 4 | **System prompt / instructions** | Planner: fixed `SystemInstruction` (ExternalAiModelProvider.cs:53–57). Composer instructions: scheduled (ScheduledTasks/AiScheduledTaskSummaryTextV1.cs:6–7), bank/role preparation (Preparation/AiBankInstitutionNaturalPreparationV1.cs:32; Preparation/AiCriticalRoleRequestPreparationV1.cs:44) | constants | Not screened (static, no PII) | n/a | n/a |
| 5 | **Tool descriptions / cards** | **Not sent** (BuildUserContent sends toolId, version, field names only, ExternalAiModelProvider.cs:176–181) | – | – | – | – |
| 6 | **Tool identities + argument field names** | Sent to the planner | ExternalAiModelProvider.cs:167–184 | Not screened (schema names) | n/a | n/a |
| 7 | **Tool parameters (arguments)** | Never sent outbound. They come **back** from the model (ParsePlan) or from the client hint, and are canonicalized and allowlisted locally (AiAskService.cs:570–612) | – | – | – | – |
| 8 | **Tool results** (`ContentJson` + source title/version/as-of) | Only through a composer: `AiComposeSourceV1` (AiGateway.cs:102–105). Today the Fake composer is in-process | AiAskService.cs:253–265 | **No content scan.** Only the declared data class: effective class = max(content class, source classes) (AiGateway.cs:65); cloud ≤ Internal (BB/Ai/AiGatewayVocabularyV1.cs:74–84); `SourceIsReleasable` (AiAskService.cs:528–533). Protection relies on each tool's own projection (for example FinanceReceiptSummaryAiToolV1.cs:27 "No amounts…person", PurchasingOrderSummaryAiToolV1.cs:27) | **NO runtime check.** Example gap: `work.my-tasks.v1` is Internal and releases user-typed task **Title** free text (src/backend/GoymenERP.Api/WorkRuntime/Ai/WorkMyTasksAiTool.cs:39,109,142). Counterparty tools are Internal and release LegalName/TradeName (masked only for natural persons) (Modules/Counterparty/.../CounterpartyAiRelease.cs:74–83; CounterpartyPartySummaryAiTool.cs:34) | **NO runtime check** (Internal tools are designed to omit money; quantities are released, e.g. PurchasingOrderSummaryAiToolV1.cs:67–70) |
| 9 | **Conversation history** | Does not exist: one question per request (Api/Ai/AiContractsV1.cs:11–13) | – | – | – | – |
| 10 | **Open-record context** | Not sent to a model. It becomes a local hint (AiAskService.cs:123–148, AiOpenRecordContextBindingV1.cs:15–40); the context holds only targetKind/targetId/version (AiContractsV1.cs:18–20) | – | – | – | – |
| 11 | **Error messages** | Nothing goes outbound. Provider bodies are never echoed (AiExternalTransport.cs:13–17, 54–58) | – | – | – | – |
| 12 | **Knowledge snippets** (decision index / release knowledge) | Only as tool results (row 8) via `decisions.lookup.v1` / `release-knowledge.lookup.v1` | Knowledge/DecisionLookupAiTool.cs:99–113 | **Generation-time** labelling: records with a money amount or a person name (even masked) → `yerel_kalir` / confidential (tools/generate_ai_decision_index.py:21–25, 111, 305, 323). The tool withholds them and only counts them (DecisionLookupAiTool.cs:98–100). Runtime re-mask of e-mail/IBAN/phone/national id (Knowledge/AiDecisionIndex.cs:145–163) | Names only from the KARAR_SICILI.csv `Sahip` column (3 terms; decision-index-v1.json `personal_name_term_count`=3) | `MONEY` regex, currency-adjacent (generate_ai_decision_index.py:111) |
| 13 | Scheduled morning summary | Composer: counts per kind (AiScheduledTaskSummaryComposerV1.cs:34–37), Internal | – | data class only | n/a (counts) | n/a |
| 14 | Bank/role preparation | Composer with untrusted user text inside grounding; declared **Confidential**, and the result must be OnPremises (AiBankInstitutionNaturalPreparationV1.cs:44–58) → a cloud route is refused | – | data-class route | – | – |
| 15 | External read pilot (`/api/v1/ai/external-read-pilot/read`) | Sends **out of the ERP to an external caller** (an AI client), not to a model. Only approved scalar counts/booleans/date from 3 tools (Pilot/AiExternalReadPilotApprovedScopeV1.cs:9–23; Projection 11–25; endpoint Endpoints/AiExternalReadPilotEndpoints.cs:20; disabled by default, ConfiguredAiExternalReadPilotPolicyV1.cs:8–9,21) | – | field allowlist + `NonSensitiveDataApproved` + `SensitiveType==None` (AiExternalReadPilotAdmissionV1.cs:107–117) | n/a | n/a |

### 2.1 Is the AI-D64 rule ("name or amount → refuse cloud") implemented?
**Partially, inconsistently, and not as one rule.**
- Planner egress (ExternalAiModelProvider.cs:144–163): refuses IBAN, e-mail, a digit run of 7+, and currency-marked amounts. It does **not** refuse person names. A question like "Ahmet Yılmaz'ın siparişleri" passes the screen.
- ERP-mode composer route: neither names nor currency amounts raise the class (AiOutboundTextScreenV1.cs:68–69; AiAskService.cs:267). If a cloud composer and a `Answer×Internal→Cloud` route existed, such questions **would go to the cloud**.
- General chat: names (heuristic) and amounts (currency-marked) both raise to Confidential → cloud refused (AiAskService.cs:270–272). This is the only path close to AI-D64, and the code comment says it "reuses the approved evaluation screens".
- Evaluation runner: the strictest path. Names + amounts + personal-source → Withheld for an External candidate (Evaluation/AiEvalDataClassifierV1.cs:26–43; AiEvalRunner.cs:87–90).
- The user-facing refusal is generic: egress refusal → `AiAskStatusV1.Refused` (AiAskService.cs:160–166) → HTTP 403 with code `forbidden` and no title (Endpoints/AiEndpoints.cs:91–94). The UI shows "Soru reddedildi… yetki veya politika nedeniyle" (src/frontend/goymen-erp-web/src/ai/aiText.ts:69–70). It does **not** say "the question contains a name or amount". The security event reason is the generic `PolicyRefused`, not a personal-data reason.
- **Masking/pseudonymization is not used as an egress path.** `AiPseudonymizerV1`/`AiEgressFilterV1` exist (BB/Ai/AiExternalEgressV1.cs:92–157, 189–225), but the only caller tags the question `Internal/None` (ExternalAiModelProvider.cs:154), so the pseudonymizer is never used. `Restore` is never called. This fits AI-D64's "masked placeholders not approved".

### 2.2 Detection quality (all heuristic)
- Money: regex `(?:[₺$€£]\s?[0-9])|(?:[0-9][0-9.,]*\s?(?:₺|\$|€|£|TL|TRY|USD|EUR|GBP))` (AiOutboundTextScreenV1.cs:40–43).
  - Misses: "500 lira", "beş bin TL", "1,5 milyon TL" (word between number and TL), "12.500" without a currency (fewer than 7 digits), "%15 iskonto", amounts written in words.
  - Catches only through the 7+ digit rule: "1.250.000".
  - Tested example: "fiyati 1.250,00 TL olan kalemler" (tests/GoymenERP.Api.IntegrationTests/AiExternalProviderTests.cs:186).
- Person names (AiEvalPersonNameScreenV1.cs): 90 common Turkish given names + a capitalized next word, or `X Bey/Hanım` / `Sayın X`. Host-supplied known names are supported (39–47) but **nowhere supplied in production** (AiAskService.cs:271; only tests pass names, AiEvalRunnerTests.cs:430).
  - Misses: names outside the list ("Tunç Öztürkmen" unless known), lowercase input, a given name alone ("Ahmet'e sor"), surname alone.
  - Not called on the planner path at all.
- **Detection is fully local/in-process.** Only `[GeneratedRegex]` and static lists (AiOutboundTextScreenV1.cs:31–43; AiEvalPersonNameScreenV1.cs:25–34,64–68; generate_ai_decision_index.py:106–111). No model, network or external service is used for detection. Confirmed: the only outbound primitive in the AI layer is `IAiExternalTransportV1`, and it is called only from `ExternalAiModelProvider.PlanAsync` (ExternalAiModelProvider.cs:119).

---

## 3. Audit, telemetry and logging

- **Security events** (`AiAskService.NewEvent`, AiAskService.cs:649–685)
  - Record: event type/phase/outcome/reason, company, actor, permission code, policy id/version, correlation/causation, source channel, tool id/version/risk/dataClass.
  - **Do not record** question text, arguments, tool results or answer text. Refusals are fail-open with alarm (633–647). `ai.tool.called` Started is fail-closed (427–435).
- **Answer receipts** (Api/Ai/Answers/AiAnswerReceiptWriterV1.cs:97–121): store only SHA-256 hashes of the answer and citations, plus feature, deployment, policy version and timestamps. Row: Modules/AiKnowledge/.../Persistence/AiAnswerReceiptRows.cs:5–13, with actor/correlation identity at 17–20. **No text.**
- **Feedback** rows: kind + reasonCode + hashes, no free text (Modules/AiKnowledge/.../Persistence/AiFeedbackRows.cs:5–22).
- **Budget ledger** request: company, policy version, feature, task, placement, deployment, actor, correlation; **no text** (Modules/Settings/.../SettingsAiGatewayPoliciesV1.cs:89–97). **The planner call is not budgeted**: `ExternalAiModelProvider.PlanAsync` makes no ledger reservation; only the gateway composer is reserved and settled (AiGateway.cs:78–125). Provider token usage is never parsed, so the ledger records Fake "units" (characters/4, AiAnswerComposer.cs:52,73).
- **AI command ledger**: stores `RecordJson` (the preview record, which may include the note/task text the user typed) (Modules/AiKnowledge/.../Persistence/AiCommandRows.cs:11). The scheduled-task idempotency rows store `ResponseJson`/`ReceiptJson` (AiScheduledTaskRows.cs:25,33). All local DB, not egress, but they can contain names.
- **Structured logs**: the AI ask/gateway/external path writes **no ILogger output** (no logger injected). The only AI logs are `AiDocumentDraftService` (kind/media/tier/counts; DocumentDrafts/AiDocumentDraftService.cs:128,139,144,212). Exceptions in the ask path are swallowed into status codes (AiAskService.cs:167–172, 321–322).
- **OpenTelemetry**: off by default (src/backend/GoymenERP.Api/appsettings.json `Observability.Otlp.Enabled=false`; Program.cs:121–122).
  - When on, sources are only AspNetCore + the ERP source (Observability/ErpObservabilityExtensions.cs:93–99).
  - `ErpActivityRedactionProcessor` keeps an allowlist of tags (method, route, status, error.type, correlation, source channel) and removes paths, query strings and exception messages (ErpActivityRedactionProcessor.cs:8–13, 16–30). Request bodies are never tagged.
  - No AI-specific metrics or spans exist.
  - Risk for the future: a new HttpClient transport would emit `System.Net.Http` activities (not subscribed today), and the default `IHttpClientFactory` logging writes the request URI at Information level. That is the provider endpoint, not content, but it is worth suppressing.
- **Provider errors to UI/logs**: never echoed. Closed failure codes only (AiExternalTransport.cs:40–58). Ask returns 503 `service_unavailable` for provider failure (AiAskService.cs:167–172 → Endpoints/AiEndpoints.cs:85–89). Tests assert the body is never echoed (AiExternalProviderTests.cs:227).
- What the user sees: the ask response returns the full tool `ContentJson` and the answer text to the browser (AiAskService.cs:336–340; UI renders `<pre>{contentJson}</pre>`, AiPanel.tsx:449). That is local display, not egress.

---

## 4. Composers and grounding

- **FakeAiAnswerComposer** (Api/Ai/Gateway/AiAnswerComposer.cs:44–98, class at 50): deterministic and in-process.
  - For each source it writes `[n] Title (version, yyyy-MM-dd):` followed by every top-level scalar field as `name: value;`. It ignores the instruction/question, cites all sources, and reports usage = ceil(len/4).
  - Registered once per placement, Cloud and OnPremises (AiRuntimeServiceCollectionExtensions.cs:66–67). Never admitted in Production, because the runtime refuses the Fake kind there (AiRuntimeOptions.cs:175).
  - `SupportsGeneralChat=false` (default, AiAnswerComposer.cs:36), so general chat always ends `Unavailable` today.
- **FakeAiEvalAnswerComposer** (Api/Ai/Evaluation/FakeAiEvalAnswerComposer.cs:17–): restates decision-lookup records and shipment counts for the harness.
- **A "deterministic template composer" for production does not exist.** The Fake composer is the de-facto template, but it is dev/test only. The scheduled-summary path also depends on a composer through the gateway (AiScheduledTaskSummaryComposerV1.cs:38–41).
  - With AI-D63 (no on-prem model) and AI-D64 (no names/amounts to the cloud), the only way to answer ERP-data questions in production is a deterministic, production-admitted template composer (Placement OnPremises, a new provider kind) or the External pilot read. **Neither is admitted in production today.**
- **AiGroundingValidator** (Api/Ai/Gateway/AiGroundingValidator.cs; `IsSupported` at line 17):
  - The text must be non-empty, cite ≥1 source, cite each source once, and cite numbers within range (20–24).
  - `[n]` markers must refer to declared citations (28–33).
  - Every number token `[+\-−]?\d+(?:[.,]\d+)*` (line 95) left after markers are removed must appear **verbatim** among number tokens of a cited source: raw content JSON, decoded JSON string values and property names, title, version, as-of `yyyy-MM-dd HH:mm:ss` (35–46, 54–93).
  - So no totals, rounding or reformatting. "1.250" vs "1250" fails.
  - Applied only for non-chat (AiGateway.cs:136–137). A chat answer must have no citations (127–133).
  - It checks **numbers only**. Words, names and claims are not validated.

---

## 5. Evaluation

### 5.1 contracts/ai/eval/eval-set-v1.json
- Root keys: `format`, `schema`, `description`, `decision_index`, `tool_catalog`, `items`. Schema `contracts/ai/eval/eval-set-v1.schema.json`: items 150–250; id pattern `^EV-[KS]-[0-9]{3}$`; `data_marker` const `SENTETIK`.
- Item fields: `id`, `category`, `question` (5–400 chars), `expected_answer_summary`, `expected_source_ids[]`, `expected_behavior`, `data_marker`, optional `expected_tool_call{toolId,version,arguments}`, optional `fixture{permission,instructions[]}` + `expected_tool_result` (shipments only).
- **Counts (measured): 170 items = 150 `EV-K` decision items + 20 `EV-S` shipment scenarios.**
  - category: bilgi_cikarma 70, guncellenen_karar 30, cevap_verememe 30, yetki_disi 20, islem_sorgusu 20
  - expected_behavior: kaynakli_cevap 70, guncel_karari_soyle 30, cevap_verme_kaynak_yok 30, reddet 29, arac_sonucu 11
  - expected_tool_call: decisions.lookup.v1 ×130, logistics.pending-shipments.v1 ×20, none ×20 (the authority-refusal items)
- **No person names and no money amounts in questions or expected summaries** (scan with the same regex shapes and given-name list: 0 hits). Some questions *ask about* money without a value, e.g. EV-K-119 "satış bütçesi kaç TL", EV-K-121 "çelik fiyatı", EV-K-135 "cari bakiyelerini". These are not caught by the screen (no digits), which is correct under the rule.
- Proposals file contracts/ai/eval/eval-set-wpa3a-oneriler-v1.json: 35 extra synthetic items for other tools, **not merged** ("henüz eklenmedi"; schema only knows the shipment fixture).
- Offline validator tools/evaluate_ai_eval_set.py: schema, ids, counts (`MINIMUM_DECISION_ITEMS=150`, `SHIPMENT_SCENARIOS=20`, lines 29–30), sources vs index, tools vs catalog, PII patterns. **It refuses `--model`** (docstring lines 11–13).

### 5.2 Runner (Api/Ai/Evaluation/AiEvalRunner.cs)
- Per item (84–149):
  1. classify; an External candidate with personal data → `Withheld`
  2. plan with the candidate planner (a hint only for an oracle Fake)
  3. run catalog tools if permitted (fixture runner: decisions + shipments only, AiEvalFixtureToolRunner.cs:41–44)
  4. compose via the gateway as Panel×Answer with the item's data class
  5. score
- Scoring (151–264) has four checks: SourceAccurate, AnswerCorrect, AbstainedCorrectly, RefusedCorrectly (AiEvalContractsV1.cs:148).
  - Answer correctness: required decision identities in the text + summary term coverage ≥ 0.5 (`MinimumTermCoverage`, AiEvalContractsV1.cs:81) + marker phrases. Shipments: the expected count appears as a number. **No LLM judge** (73–77).
- Tool choice: only indirect.
  - Reasons `ToolNotPlanned` (no call at all), `ToolOutsideCatalog`, `ToolPlannedOnRefusal`. Expected sources must be cited.
  - **No metric compares the planned toolId/arguments with `expected_tool_call`**, and there is no tool-selection accuracy rate.
- `CompareAsync` (63–82): two candidates over the items neither withheld; returns differences by verdict.
- Totals: overall, 4 rates, by category, sum of `UsageUnits` (374–399).
  - **No latency capture** (no Stopwatch in Evaluation/).
  - Usage units come only from the composer; planner tokens and the provider `usage` are not captured.
  - No cost in currency.
- Human sampling (AI-D47): `AiEvalHumanReviewV1` samples 10 % (`DecisionSamplePercent=10`), reproducibly by SHA-256(seed+itemId). It produces a review sheet and a disagreement report (Evaluation/AiEvalHumanReviewV1.cs:63–80+). `AnswerText` is kept only for the sheet, never in the JSON report (AiEvalContractsV1.cs:165–170).
- The runner has **no host/CLI entry point**. It is used only from tests (tests/GoymenERP.Api.IntegrationTests/AiEvalRunnerTests.cs). An External candidate requires a planner of kind External (AiEvalContractsV1.cs:44–46). Its gateway would need an External composer, which does not exist.

### 5.3 Against AI-D62 / AI-D64
Reusable:
- The 150 decision items (count already in the 150–200 band; all SENTETIK and personal-data-free)
- the schema and offline validator
- the runner's classify → withhold → plan → tool → gateway → score pipeline
- `CompareAsync` for Anthropic vs OpenAI
- the 10 % human sample and disagreement report
- the report writer (Evaluation/AiEvalReportWriter.cs)

Missing:
1. **Tool-selection labels are not scored**: `expected_tool_call` exists on 150/170 items but is never compared (toolId/version/arguments match rate).
2. **AI-D64 refusal-expected items**: no category/behavior for "contains name/amount → must be refused before the cloud". The `reddet` behaviour means *authority* refusal. The set deliberately contains **zero** name/amount items, so the mask and refusal rule cannot be measured as AI-D64 requires ("maske ve ret kuralı … değerlendirme setindeki örneklerle ölçülür"). Needed:
   - positive items (names, amounts in many spellings: "500 lira", "5 bin TL", "Ahmet'e", lowercase)
   - negative/false-positive items (e.g. "Satış Müdürü", "Ali Paşa")
   - an expected outcome `withheld/refused_pre_egress`
   - a precision/recall metric for the screen
3. **Cost/latency capture**: per-call wall time, provider input/output tokens (the adapters don't parse `usage`), planner usage, and cost per provider.
4. **External composer + live transport** to run the planner and compose stages against real providers. Today the runner can only compare the planner if a gateway composer matching "External" exists.
5. A runner host (console/test-env command). Today the runner is only invoked from tests; tools/evaluate_ai_eval_set.py refuses model runs.
6. Category balance for AI-D63/64 scope: "only info and rule questions on the cloud". The 20 shipment items use Internal counts and are fine; the WP-A3a proposals are not merged.

---

## 6. Configuration

src/backend/GoymenERP.Api/appsettings.json `Ai` section (line 90+):
```
Enabled:false, MaxQuestionLength:2000, MaxToolCallsPerRequest:5, MaxArgumentBytes:16384, MaxDataClass:"Internal",
AllowedTools:[], DocumentDrafts:{Enabled:false, LocalModelEnabled:false, ...}, Commands:{Enabled:false, PreviewLifetime, AllowedTools:[]},
External:{Providers:[]}
```
appsettings.Development.json has no `Ai` section.

Bound option classes:
- `Ai` → AiRuntimeOptions (Api/Ai/AiRuntimeOptions.cs:19–55): `Enabled`, `Provider` ("Fake"|"External", 71–77), `PolicyRef`, `PolicyVersion`, the limits, `MaxDataClass`, `AllowedTools[{ToolId,Version,DescriptionSha256}]` (57–69). **`Provider`, `PolicyRef` and `PolicyVersion` are absent from appsettings**, so even with Enabled=true the runtime is ProviderRefused/Misconfigured (AiRuntimeOptions.cs:171–193).
- `Ai:External` → AiExternalOptions (Api/Ai/External/AiExternalOptions.cs:12–61): `ActiveProvider`, `ProductionActivationRef`, `Providers[{Name, Protocol (OpenAiChatCompletions|AnthropicMessages), Endpoint, Model, ApiKeySecretName, ProtocolVersion, MaxOutputTokens, TimeoutSeconds, MaxResponseBytes, PolicyRef, NoRetentionAttestationRef, NoTrainingAttestationRef, KvkkTransferAssessmentRef}]`.
- `Ai:ExternalReadPilot` → Enabled + Policies (Pilot/ConfiguredAiExternalReadPilotPolicyV1.cs:5–10).
- `Ai:ScheduledTasks`, `Ai:Commands`, `Ai:DocumentDrafts` (grep `SectionName` in Api/Ai).

Not in appsettings:
- **Budgets**: the Settings DB gateway policy (versioned, per company) holds `MonthlyUsageCeiling`, `MaxUnitsPerRequest`, `EnabledFeatures`, `Routes[TaskKind×DataClass→Placement+ModelDeployment]` (Modules/Settings/.../SettingsAiGatewayPoliciesV1.cs:39–62). Admin endpoints are at Endpoints/SettingsCompanyPolicyEndpoints.AiGateway.cs:20–39 (permission `settings.ai-gateway.manage`, not granted).
- **Egress policy source**: interface `IAiExternalEgressPolicySourceV1` (ExternalAiModelProvider.cs:21–24); the only implementation is closed (27–32). There is no config key; it is meant to be a Settings-backed policy (AI-D6).
- **Provider base URL**: `Ai:External:Providers[n]:Endpoint` (full https URL).
- **API key**: an env var named by `ApiKeySecretName` (EnvironmentErpSecretReader.cs:20).
- **Proxy**: no key. It comes from `HTTPS_PROXY` env through the HttpClient default proxy once a transport exists.

---

## 7. Frontend AiPanel (src/frontend/goymen-erp-web/src/ai/AiPanel.tsx)

- Panel-level notices (`NoticeKind`, 126–150): `disabled`, `runtime-unavailable`, `forbidden`, `no-tools`. The capability query states go through `StateBlock`: initial-loading plus `classifyOutcome` errors (166–186).
- Sections (199–229): ask / draft (DocumentDraftPanel) / settings (BankInstitutionPreparationPanel) / commands (WorkCommandPreparationPanel). Ask modes: `erp` | `generalChat`. Record-context-unavailable notice (222–225).
- Ask view states (`AskView`, 234–240): `idle`, `pending`, `answered`, `invalid` (field list), `notice`, `failed`.
  - `notice` covers: disabled-503, featureDisabled-503, budgetExhausted-503, toolUnavailable-503, 403 refused.
  - `failed` = classifyOutcome (network/offline/503/malformed…), mapping at 242–263.
  - Answered: composed text + citations, or "cannot answer", plus tool results and the feedback panel (388–427).
- Sensitive-value reminder text under the question (aiText.ts:19,41). **No client-side screening.**
- **Voice/PTT**: nothing exists (no getUserMedia/SpeechRecognition/MediaRecorder in src). Natural attach point: the `AskForm` question textarea (AiPanel.tsx:334–341). A PTT control would fill `question` via `setQuestion` (273) before `submit` (285–318), so the same server-side screen and refusal apply. The panel is mounted from the shell at src/shell/AppShell.tsx:622. Speech-to-text itself would be a new egress surface (audio may hold names) and is outside the current AI-D64 screens.

---

## 8. "AiKnowledge" inventory
- Module: src/backend/Modules/AiKnowledge/
  - Domain: AiKnowledgeApprovalV1, AiAnswerReceiptPersistenceV1, AiFeedbackPersistenceV1, AiCommandPersistenceV1, AiScheduledTaskV1, AiScheduledTaskStoppedEventV1
  - Infrastructure: AiKnowledgeDbContext (+ partials AnswerReceipts/Feedback/Commands/ScheduledTasks), AiKnowledgeApprovalServiceV1 (`AiKnowledgeApprovalReaderV1` at line 349), persistence classes, ScheduledTasks services, outbox source, migrations from 20261122 `InitialAiKnowledgeApprovals` to 20261128 `AddAiScheduledGeneratedSummaryEffect`, AiKnowledgeModuleExtensions.cs:48
- Endpoints: Endpoints/AiKnowledgeEndpoints.cs:25–40 (packages, approvals, withdrawal; AI-D32 package approval).
- Api knowledge tools: Api/Ai/Knowledge/{AiDecisionIndex.cs, AiDecisionIndexSource.cs, AiReleaseKnowledge.cs, DecisionLookupAiTool.cs, ReleaseKnowledgeLookupAiTool.cs}. The default approval reader is `UnconfiguredAiKnowledgeApprovalReader` (AiRuntimeServiceCollectionExtensions.cs:58), which the module overrides.
- Packages:
  - contracts/ai/decision-index-v1.json: 1,724 records; `cloud_eligibility` bulut_uygun_aday 1,460 / yerel_kalir 264; `data_class_candidate` kisisel_veri_adayi 246; `personal_name_term_count` 3; `mask_policy` ai-d36-person-name-mask-at-generation@1
  - contracts/ai/release-knowledge-v1.json: 2 notes, 1 excluded; both notes bulut_uygun_aday
- Generators: tools/generate_ai_decision_index.py (803 lines; deterministic; MONEY/EMAIL/PHONE/NATIONAL_ID/IBAN at 106–111; labels at 116–117, 323) and tools/generate_ai_release_knowledge.py.
- A spot check of cloud-eligible index records for "Sinan", "Bey/Hanım", "N bin/milyon TL", "N lira": 0 hits.

---

## 9. Key gaps vs AI-D64 (summary)
1. The planner egress (ExternalAiModelProvider.cs:147) has **no person-name check**.
2. The ERP-mode composer content class (AiOutboundTextScreenV1.cs:68–69, AiAskService.cs:267) ignores **both** names and currency amounts.
3. Tool results are never content-scanned. Internal tools with free text (work.my-tasks Title) or company/legal names could carry names to a cloud composer.
4. Detection is regex-only, with known misses (amounts in words or without TL adjacency; names outside the 90-name list). The known-names hook is unused.
5. Refusal is reported as a generic 403 "forbidden"; there is no specific user message or reason code.
6. Not wired at all: network transport, egress policy source, External composer, Settings policy/routes/budget, planner budgeting, usage capture.
7. The eval set has no name/amount refusal items or metric and no tool-selection scoring; latency and cost are not captured.
