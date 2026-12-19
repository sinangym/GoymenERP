# Printing (AG-112 print queue; AG-113 receipt auto-print)

Source of truth: K-05 (Sinan, 19 December 2026, `docs/handoffs/TAMAMLAMA_2026-12/KARARLAR.md`); ADR draft
`docs/adr/ADR-PRT-001-print-queue-and-receipt-auto-print.md` (**OPEN**, not accepted). Status: code written, **not
compiled, not type-checked, not run, not wired** into the composition root (see the hand-off).

| Concern | Rule |
|---|---|
| Model | `printing.PrintJobs` (the only mutable table: status under an expected version, never deleted), `printing.PrintJobEvents` (append-only history), `printing.PrintCommands` (ADR-011 attempts). Company-first keys, tenant query filter, write guard (no delete; only jobs update; company never changes). |
| States | Queued (ERP record) ≠ Sent (adapter accepted; never "printed") ≠ Printed (separate confirmation, `printing.jobs.confirm`) ≠ Failed (visible code, retryable). Moves: `PrintJobTransitions`. |
| Once | Automatic job key = SHA-256(company, trigger, document); filtered unique index `UX_PrintJobs_AutomaticTrigger`. Source record/version are not in the key. |
| Trigger | Finance event `finance.receipt-document.submitted-for-approval.v1` (source `finance.outbox.v1`), consumer `printing.receipt-auto-print`. Strict decode; only `finance.manual-bank-payment`. Published only when `Finance:ReceiptAutoPrint:Enabled=true` (default off) AND a trigger point exists — today none does: no Finance flow has a verified "preparer checked the original dekont and sent to approval" transition (Sinan R6, OPEN-PRINT-03; analysis in the hand-off). `Finance:ReceiptAutoPrint:Trigger` is `None` only. |
| Sinan R8 | Cancelled (5): a queued, never-claimed automatic job of a superseded submission is stopped (`CancelQueuedForSourceAsync`); claimed/sent/printed/failed keep their trace. `UX_PrintJobs_OpenPerDocument`: at most one open (queued or sent-unconfirmed) job per company and document — reprint, retry and first print refuse with `print_document_pending`; intake answers `DocumentBusy`. "Belgeyi bas" (`ManualFirstPrint`, `printing.documents.print-first`, reason, vault-verified original, only if never printed). |
| Content | `PrintContentMode.OriginalOnly`, one copy; no cover/summary/watermark field exists. |
| Dispatch | Claim (expected version) → `IPrinterDispatchPortV1.SendAsync` once → record. Never throws a printer answer. Production: `UnavailablePrinterDispatchAdapterV1` (fails visibly). Dev/Testing: `RecordingPrinterDispatchAdapterV1`. Real printer/agent: OPEN-PRINT-01, human gate. |
| Commands | Retry (`printing.jobs.retry`; Failed or unanswered Queued), Reprint (`printing.jobs.reprint` + reason 3–500; new `ManualReprint` job), Physical outcome (`printing.jobs.confirm`; Sent → Printed/Failed). Idempotency-Key replay, expected version, audit in the same save. |
| Permissions | `printing.jobs.read/retry/reprint/confirm` — not in the central catalogue yet (unregistered = Denied). Grants are a human gate. |
| Config | `Printing:AutomaticReceiptPrinterKey` (OPEN-PRINT-02: routing not decided). |
| Migration | `20261220090000_InitialPrinting` (hand-written; compare with `dotnet-ef` output). `Down` refuses with `THROW 52701` while any print job exists (forward fix). |

Routes (not mapped yet): `GET /api/v1/printing/jobs?status&cursor`, `GET /api/v1/printing/jobs/{id}`,
`POST /api/v1/printing/jobs/{id}/retry`, `POST …/reprint`, `POST …/physical-outcome` (`Idempotency-Key`).
