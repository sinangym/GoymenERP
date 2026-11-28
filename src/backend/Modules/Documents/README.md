# Documents (ERP-000G core — document vault; AT-065 first owner: the Cari party)

Source of truth: `KARAR_SICILI.md` DEC-DOC-001…003, DEC-DOC-008/009; ADR register ADR-005 (object store + DB
metadata/hash, Kabul); AGENTS.md "Files: S3-compatible object storage abstraction".

**User decisions 2026-09-30 (binding):** files are stored on the company's **own server** (local disk or NAS path that
the existing backups include) — no cloud; malware scan with **Windows Defender** on the server; **no deletion during the
legal retention period (10 years)** — archive only; maximum file size **20 MB** (20 MiB = 20 971 520 bytes).

Still open: archive and legal-hold mechanics (OPEN-018/021 beyond "no deletion"), a rescan path for NotScanned versions
recorded before KLN-D60 (3), signed-URL policy, cross-company dedup.

## What is here

| Concern | Rule |
|---|---|
| Model (DEC-DOC-001) | `documents.ContentBlobs` (company + SHA-256, size, kind, object key) → `Documents` → `DocumentVersions` (file name, hash, scan state + scanner id) → `DocumentLinks` (owner kind + owner id). `DocumentAttempts` is the ADR-011 attempt (company + command + key hash). Every table is company-first, tenant-filtered and **append-only**: the write guard refuses any update or delete (DEC-DOC-003 no overwrite; OPEN-018/021 no deletion). |
| Object storage | `IDocumentObjectStoreV1`: immutable, content-addressed `companies/{company:N}/sha256/{hash}` objects; put-if-absent; different bytes under a key are refused. **Production:** `ServerDirectoryDocumentObjectStore` — the configured root must exist and be writable (checked at startup), keys resolve strictly inside it, no symlink/junction below the root is followed, a write goes to a temp file with write-through + flush-to-disk, is re-hashed, then renamed into place **without overwrite** and marked read-only; every read is re-hashed against the key (mismatch → 503, never wrong bytes). **Dev/test:** `FileSystemDocumentObjectStore`, registered only in Development/Testing. |
| Physical dedup (DEC-DOC-002) | Within the company only: the same bytes are one blob row and one object per company; a re-upload is a new logical document. Cross-company dedup is closed. |
| Duplicate warning (AT-057) | Warn, never refuse: the upload answer lists the earlier documents of the same company with the same content **whose owner record the actor may read**; the audit event records `sameContentEarlierVersions`. |
| Content rules (DEC-DOC-009) | Standard allowlist PDF / PNG / JPEG; the bytes must carry the kind's signature; a contradicting declared type is refused; the served type is the canonical one. B-26 / FNS-D52 bank-statement import kinds — XLSX (`.xlsx`), SWIFT MT940 (`.sta`, `.mt940`, `.940`, `.txt`; served `text/plain`) and CSV (`.csv`, `text/csv`) — are accepted **only on an owner record whose port opts in** (`IDocumentOwnerLinkPortV1.AcceptedFileKinds`, default `DocumentContentPolicy.StandardKinds`; no existing owner opts in). Their content is proven by structure, never by name: XLSX = an unencrypted OOXML zip with `[Content_Types].xml` and `xl/workbook.xml` and no macro, ActiveX, embedded-object or external-link part (inspected without inflating); MT940 = the `:20:` `:25:` `:28C:` `:60F|M:` … `:62F|M:` tag order (optionally inside the SWIFT `{1:`…`{4:` envelope); CSV = plain UTF-8 text (no NUL/control byte, no UTF-16) with a `;` `,` or tab delimiter on the header row and balanced quotes. An upload, a link and a new version are each refused (422 `TypeNotAllowed` / `LinkNotAccepted`) when a record the document belongs to does not accept its kind; `GET` limits list the record's own kinds. Formula-injection neutralisation of CSV/XLSX cell text belongs to the importer and any re-export, not to the vault. File name: last segment, NFC, control/bidi/forbidden characters → `_`, ≤ 200 chars. Size bound `Documents:MaximumUploadBytes`: 20 MiB by user decision (code default and `appsettings.json`). |
| Malware scan (DEC-DOC-009) | `IDocumentContentScannerV1`. Infected → 422 `document_content_rejected`, nothing stored. KLN-D60 (3): no scanner or no answer → the upload (or new version) is **refused fail-closed** with a code-less 503 and nothing is stored — no object, version or attempt. A `NotScanned` version recorded before that rule stays stored and is **never served** (409 `document_not_scanned`); no new one is written. **Production:** `WindowsDefenderDocumentScanner` (id `windows-defender-mpcmdrun-v1`): the bytes are written to a quarantined temp copy (own folder, not the store) and scanned with `MpCmdRun.exe -Scan -ScanType 3 -File <copy> -DisableRemediation` **before** anything is stored; exit 0 (and the copy unchanged) → Clean; exit 2, or real-time protection blocking the copy → Infected; any other exit code, timeout, start failure, or a changed/vanished copy → no answer (the upload is refused with 503, fail-closed). The copy is removed afterwards; at most `MaximumConcurrentScans` scans run at once. **Dev/test:** `DevelopmentSignatureScanner` (EICAR string only; its id is recorded on every version it clears). No rescan path yet. |
| Access | The vault's own names `documents.files.read` / `documents.files.upload` (company-wide, measured afresh at every fence) **and** the owner record's read through the owner-declared `IDocumentOwnerLinkPortV1` (Cari: `counterparty.parties.read` via the owner's authorized detail read, party must hold an account in the context company). Owner not readable / another company → 404. |
| Several links (KLN-D49, B-26) | A document may be linked to several records of the same company. **Read**: the vault read plus at least one linked record the actor may read. **New version**: every linked record must be readable. **New link** (`POST /api/v1/documents/{id}/links`, `documents.files.link`): one readable existing record plus the readable target. The upload's link is the **primary** link (`IsPrimary`, at most one per document by the filtered unique index `UX_DocumentLinks_Primary`); later links are not. Every link is measured in the context company. |
| Existing documents (KLN-D50) | Only owner kinds whose port sets `AcceptsExistingDocumentLinks` take an existing document (Cari, stock label, purchase order, sales order); other kinds answer 422 `document_link_not_accepted`. `GET /api/v1/documents/link-candidates?ownerKind&ownerId&sha256` (read-only, `documents.files.link`) lists the company's documents with that content under a record the actor may read and not yet on the target, so the panel offers a link instead of a second upload; the list's `canLink` says whether to probe. Granting `documents.files.link` stays a human decision. |
| Download | Backend-streamed, re-authorized per request, hash and length re-verified; attachment, `nosniff`, sandbox CSP, `no-store`, `Repr-Digest`. No public or signed object URL is issued (signed short access, OPEN policy, is not built). |
| Audit | `documents.document.uploaded.v1` in the same save (ADR-009), source channel from the request (Web). Downloads are not audited yet. |
| Generated documents (F-026, PLT-S9) | In-process port `IGeneratedDocumentStorePortV1.StoreAsync(GeneratedDocumentStoreRequestV1)` for a module that rendered a PDF (Sales order PDF, Inventory material label): the same scoped `DocumentService` and the upload fences: **KLN-D59** — the authority re-validated fresh (company-wide) for the context actor is the producing command's own permission (`ProducerPermission`), which must be one the owner kind's port declares in `GeneratedDocumentProducerPermissions` (empty by default → 403 `document_generated_producer_not_declared`); `documents.files.upload` is not checked and no permission is added; request company = context company, owner readable through its port, PDF only with signature and size check, ADR-011 replay under command `documents.store-generated.v1` (producer permission and `ProducerCommand` are part of the request hash), same-save audit `documents.document.generated.v1` in the initiating user's name with `templateCode`/`templateVersion` (DEC-DOC-010), `producerCommand`, `producerPermission`, `systemGenerated`. **KLN-D60** — no malware scan: the version is stored as `SystemGenerated` (scan state 3, no scanner id, SHA-256 kept) and is served by the unchanged short-lived signed access rule; only this server-internal path sets the marker (the store refuses it on uploads and versions; user uploads are still scanned and fail closed without a scanner). Only owner kinds whose port sets `AcceptsGeneratedDocuments` take it (today `sales.order`, `inventory.material-label`; the official sales invoice does not). It writes version 1 and the owner link, which is the document's first and therefore primary link (KLN-D49). Refusals are outcomes (`GeneratedDocumentStoreOutcomeV1`), never exceptions; the producing module decides whether a refusal blocks its own command. No HTTP route. |
| Retention | **Policy: 10-year legal retention, no deletion — archive only** (user decision 2026-09-30). Enforced today by the absence of any delete path: the tables are append-only (write guard), the object stores never delete or overwrite, there is no delete/rename/overwrite route, and the migration `Down` refuses while documents exist. Archive and legal hold are later work; nothing may delete a document object in the meantime. |
| Migration | `20260930120000_InitialDocuments`; `Down` refuses with `THROW 51058` while any document exists. `20261115132357_AddDocumentLinkPrimaryMarker` adds `DocumentLinks.IsPrimary` and backfills each document's earliest link as primary; its `Down` refuses with `THROW 51447` (forward fix) while a primary marker differs from the earliest-link order, so the marker can be dropped only when it carries nothing the order does not. `20261115134058_WidenDocumentContentKinds` widens `CK_ContentBlobs_Kind` to 1–6; its `Down` refuses with `THROW 51517` while any blob of kind 4/5/6 exists (forward fix). `20261115165534_AddSystemGeneratedDocumentScanState` widens `CK_DocumentVersions_Scan` with scan state 3 (`SystemGenerated`, no scanner id; KLN-D60); its `Down` refuses with `THROW 51592` while such a version exists (forward fix). |

Routes: `POST /api/v1/documents` (multipart `ownerKind`, `ownerId`, `file`; `Idempotency-Key`), `GET /api/v1/documents?ownerKind&ownerId`,
`GET /api/v1/documents/{id}/content`. No delete/rename/overwrite route.

## Configuration and registration

| Key | Meaning |
|---|---|
| `Documents:ObjectStore:RootPath` | Production: fully qualified, **existing** folder on the server's disk or a UNC NAS path (`D:\GoymenERP\Belgeler`, `\\nas01\erp\Belgeler`). Dev/test: stand-in store folder (default: temp). |
| `Documents:Scanner:Defender:ExecutablePath` | Full path of `MpCmdRun.exe` (e.g. `C:\Program Files\Windows Defender\MpCmdRun.exe`). |
| `Documents:Scanner:Defender:QuarantinePath` | Local folder for the temporary scan copies (default `%TEMP%\goymen-erp-document-scan` of the service account). |
| `Documents:Scanner:Defender:TimeoutSeconds` | Per-scan timeout, 1…1800 (default 120); longer → no answer, the upload is refused with 503 (KLN-D60 (3)). |
| `Documents:Scanner:Defender:MaximumConcurrentScans` | 1…16 (default 2). |
| `Documents:Scanner:Mode` | Production: empty or `WindowsDefender`. Dev/test: `DevelopmentSignature` (default), `None`, or `WindowsDefender`. |
| `Documents:MaximumUploadBytes` | Default 20 971 520 (20 MiB). |
| `Documents:Branding:AllowedContentTypes` | Optional indexed list narrowing new company-logo/letterhead admission to a nonempty subset of `application/pdf`, `image/png`, `image/jpeg` (KLN-D33). Absent keeps these three existing standard kinds; explicit empty/scalar/duplicate/unknown or malformed values return unavailable. The vault's byte-limit source above still applies. Valid narrowing does not rewrite fixed old publications or recorded upload/version replays; fresh branding/draft/publication commands and new file writes use the current subset. No configuration file or activation is changed by registering this reader. |

As environment variables: `Documents__ObjectStore__RootPath`, `Documents__Scanner__Defender__ExecutablePath`, …

Production (any environment other than Development/Testing):

* **Nothing configured** → no store and no scanner → upload/download **503** (fail-closed; the app still starts).
* **RootPath + Defender ExecutablePath** → server store + Defender scanner.
* **Only one of them**, `Mode=None` beside them, `Mode=DevelopmentSignature`, a missing/relative/unwritable root, a
  missing `MpCmdRun.exe`, an unwritable quarantine folder, a bad number, or a non-Windows host → **startup fails**.

## Operations runbook (server)

1. **Folder.** Create the document root on the server before the first start, on a disk or NAS share that the
   **existing backup already covers** (e.g. `D:\GoymenERP\Belgeler` or `\\nas01\erp\Belgeler`). The app never creates
   the root (a typo must not silently write outside the backups). Layout: `companies\{company}\sha256\{hash}`; files
   are read-only and named by their SHA-256; the database holds names, owners and hashes, so **back up the database and
   this folder together** (same backup window) and restore them together.
2. **Backup inclusion.** Add the root to the backup job; verify one restore of a file and compare its SHA-256 with the
   file name (`Get-FileHash -Algorithm SHA256`). No cleanup, dedup or archiving tool may delete or rewrite files there —
   retention is 10 years, no deletion.
3. **Service account.** Run the API under a dedicated account (a domain account or gMSA for a NAS share;
   `LocalSystem`/`NetworkService` reach a share only as the computer account). Grant it **Modify** on the document root
   (create files/folders, write, rename, read, set attributes — the app deletes only its own unfinished `.partial` temp
   files and write probes) and on the quarantine folder, and the share permission for a NAS. Ordinary users get **no**
   access to either folder: every access goes through the ERP's per-request authorization.
4. **Windows Defender.** Microsoft Defender Antivirus must be **active** on the server with current signatures and
   real-time protection on, and `MpCmdRun.exe` present at the configured path (use the stable
   `C:\Program Files\Windows Defender\MpCmdRun.exe`, not the versioned `ProgramData\...\Platform\<version>` copy).
   Do **not** add the quarantine folder or the document root to Defender exclusions. If another antivirus product puts
   Defender in passive/disabled mode, scans fail and every upload is refused with 503 (nothing stored, KLN-D60 (3)) — fail-closed.
5. **Acceptance check (manual, as the service account; not an automated test):**
   `& "C:\Program Files\Windows Defender\MpCmdRun.exe" -Scan -ScanType 3 -File <a clean PDF> -DisableRemediation`
   must exit 0; the same on a file holding the EICAR test string must exit 2 (real-time protection may already block
   writing it — also a pass). Then upload a PDF in the ERP and download it (Clean), and upload an EICAR file (refused).
6. **Quarantine folder.** Local disk, not the NAS, not backed up; it holds only transient scan copies removed after
   each scan. Leftovers (e.g. after a crash) may be deleted by ops at any time — they are not documents.
7. **Size.** 20 MiB per file; the endpoint's request-body bound follows it. A reverse proxy in front (IIS, nginx) must
   allow request bodies of at least ~21 MB on `POST /api/v1/documents`.

Evidence: `tests/GoymenERP.Documents.UnitTests` (rules, service fences, model, stores, the Defender verdict mapping via an
injected process runner, registration — `DocumentsProductionAdaptersTests`; a real Defender scan is the manual step 5
above, not a test);
`DocumentVaultSqlServerRelationalAcceptanceTests` (real SQL); `src/frontend/.../documents` + `cari/CariDocuments.test.tsx`;
browser `tests/e2e/cari-c02/specs/c02-documents.spec.ts`.
# FIN-S13 — UBL fatura kaynak dosyası

`20261117112418_AddPurchaseInvoiceXmlContentKind`, `dotnet ef` ile üretildi. XML,
yalnız `purchasing.invoice-import` belge sahibinin açık dosya türüdür; genel belge
ve banka ekstresi türleri genişletilmedi. DTD/dış varlık/işleme talimatı reddedilir;
zararlı içerik taraması ve değişmez sürüm/hash kontrolleri korunur. Resmî belge veya
e-imza doğrulaması iddiası yoktur. Down, XML kaynak baytı varken önce `THROW 51995`
ile durur; veri silmez. Kalıcılık modeli ve gerçek SQL guard test kaynakları yazıldı.

STK-S29 source checkpoint: EF-generated `20261117140908_AddDocumentBrandingPublications` adds company branding, module drafts/publications, actor-bound attempts and immutable publication references on generated document versions. Down first refuses with THROW 51936 while any source or attempt evidence exists. Company/filter, maker-checker and rollback fact sources are included. Renderer, producer bindings, permission registration and actual UI remain unfinished; this is PARTIAL, runtime/SQL NOT_RUN.

- `20261128222302_AddRecordEmailContentKind`: same vault passive record-bound email kind (8); generic email/JSON uploads are not enabled. Up only widens the content-kind check. First locked Down guard THROW52379 preserves any email blob before restoring kinds1–7. No migration applied; actual SQL and final train pins/CI/K3 pending.
