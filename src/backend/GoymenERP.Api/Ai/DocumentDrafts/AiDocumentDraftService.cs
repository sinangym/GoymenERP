using System.Security.Cryptography;
using System.Globalization;
using GoymenERP.Api.Ai.Answers;
using GoymenERP.Modules.AiKnowledge.Domain;
using System.Text;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Security.Events;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.Ai.DocumentDrafts;

/// <summary>
/// WP-B3 "belgeden taslak" (DALGA_PLANI_v2 B.3, AI-D22, AI-D34 c). Turns an e-mail body, pasted text or a file into a
/// sales order, supplier confirmation or incoming invoice DRAFT by tiered reading — 1 structured fields (UBL-TR XML
/// through the Purchasing owner's reader, CSV/XLSX by a known header), 2 local PDF text, 3 local OCR port, 4 local
/// model port for still-open header fields (closed until OPEN-014) — and deterministic validation. Every byte of the
/// document is quarantined external DATA: it cannot add a tool, a recipient, an approval or a permission, and a model
/// turn that saw it may return values only. The draft creates no record, sends nothing and calls no write port: the
/// user continues on the owner module's creation screen, whose own command and checks decide.
/// <para>Order: correlation, feature switches, actor, server company, fresh permissions (panel + draft + the owner's
/// own permission for the kind), request shape and size, store the source (object storage), read tiers, quarantine,
/// owner matching ports, fresh permission fence, release.</para>
/// </summary>
public sealed class AiDocumentDraftService(
    IOptions<AiRuntimeOptions> runtimeOptions,
    IOptions<AiDocumentDraftOptions> options,
    ICurrentUser currentUser,
    ICompanyContext companyContext,
    IErpAuthorityRevalidationService authority,
    ICorrelationContext correlationContext,
    ISecurityEventWriterV1 securityEvents,
    IAiDocumentSourceStoreV1 sourceStore,
    IPurchaseInvoiceFileReaderV1 invoiceFileReader,
    IAiDocumentOcrV1 ocr,
    IAiDocumentLocalModelV1 localModel,
    IAiDocumentCounterpartyMatcherV1 counterpartyMatcher,
    IAiDocumentProductMatcherV1 productMatcher,
    TimeProvider timeProvider,
    ILogger<AiDocumentDraftService> logger,
    IAiAnswerReceiptWriterV1? answerReceipts = null,
    IAiDocumentExternalReaderV1? externalReader = null)
{
    public const string ModelToolCallRefusedFinding = "model_tool_call_refused";

    public async Task<AiDocumentDraftResultV1> DraftAsync(AiDocumentDraftRequestV1? request, CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await DraftCoreAsync(request, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }
        catch (CapturedAuthorityRefused refusal)
        {
            await RefuseAsync(refusal.Permission is null ? SecurityEventTypesV1.AiRequestRefused : SecurityEventTypesV1.AiAuthorizationDenied,
                refusal.Permission is null ? SecurityEventReasonCodesV1.CompanyContextMismatch : SecurityEventReasonCodesV1.PermissionMissing,
                refusal.CompanyId, refusal.ActorId, refusal.Permission, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return AiDocumentDraftResultV1.Of(AiDocumentDraftStatusV1.Refused);
        }
        catch (CapturedAuthorityUnavailable)
        { return AiDocumentDraftResultV1.Of(AiDocumentDraftStatusV1.Unavailable); }
    }

    private async Task<AiDocumentDraftResultV1> DraftCoreAsync(AiDocumentDraftRequestV1? request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!correlationContext.IsResolved) return AiDocumentDraftResultV1.Of(AiDocumentDraftStatusV1.Unavailable);

        var runtimeEnabled = AiRuntimeOptionsReader.TryRead(runtimeOptions, out var runtime) && runtime!.Enabled;
        var limits = AiDocumentDraftOptionsReader.TryResolve(options, out var draftsEnabled);
        if (!runtimeEnabled || !draftsEnabled) return AiDocumentDraftResultV1.Of(AiDocumentDraftStatusV1.Disabled);
        if (limits is null) return AiDocumentDraftResultV1.Of(AiDocumentDraftStatusV1.Unavailable);

        var receiptPolicyVersion = AiPolicyReferenceV1.Resolve(runtime).PolicyVersion.ToString(CultureInfo.InvariantCulture);
        var receiptCorrelationId = correlationContext.CorrelationId;
        var actorId = ResolveActorId();
        if (actorId is null)
        {
            await RefuseAsync(SecurityEventTypesV1.AiRequestRefused, SecurityEventReasonCodesV1.SessionInvalid, null, null, null, cancellationToken);
            return AiDocumentDraftResultV1.Of(AiDocumentDraftStatusV1.Refused);
        }

        if (ResolvedCompanyOrNull() is not { } companyId)
        {
            await RefuseAsync(SecurityEventTypesV1.AiRequestRefused, SecurityEventReasonCodesV1.CompanyContextMismatch, null, actorId, null, cancellationToken);
            return AiDocumentDraftResultV1.Of(AiDocumentDraftStatusV1.Refused);
        }

        if (request?.DraftKind is not { } kind || !AiDocumentDraftKindsV1.All.Contains(kind, StringComparer.Ordinal))
        {
            return AiDocumentDraftResultV1.InvalidInput(AiDocumentDraftInvalidFieldsV1.DraftKind);
        }

        var permissions = RequiredPermissions(kind);
        if (await FirstMissingPermissionAsync(permissions, companyId, actorId, cancellationToken) is { } missing)
        {
            await RefuseAsync(SecurityEventTypesV1.AiAuthorizationDenied, SecurityEventReasonCodesV1.PermissionMissing, companyId, actorId, missing, cancellationToken);
            return AiDocumentDraftResultV1.Of(AiDocumentDraftStatusV1.Refused);
        }

        async Task Fence()
        {
            if (await FirstMissingPermissionAsync(permissions, companyId, actorId, cancellationToken) is { } lost)
                throw new CapturedAuthorityRefused(companyId, actorId, lost);
            RequireCaptured(companyId, actorId, cancellationToken);
        }

        if (!TryReadInput(request, limits, out var input, out var invalidField))
        {
            return AiDocumentDraftResultV1.InvalidInput(invalidField!);
        }

        if (input!.MediaType is AiDocumentMediaTypesV1.Xml or AiDocumentMediaTypesV1.TextXml && kind != AiDocumentDraftKindsV1.IncomingInvoice)
        {
            // An e-fatura is an invoice; it is never read as an order or a confirmation.
            return AiDocumentDraftResultV1.InvalidInput(AiDocumentDraftInvalidFieldsV1.MediaType);
        }

        var sha256 = Convert.ToHexStringLower(SHA256.HashData(input.Bytes));
        var storedAt = timeProvider.GetUtcNow().ToUniversalTime();
        if (!await GuardedAsync(() => sourceStore.TryStoreAsync(companyId, input.Bytes, sha256, cancellationToken), Fence))
        {
            logger.LogWarning("AI document draft source could not be stored. Kind {DraftKind}.", kind);
            return AiDocumentDraftResultV1.Of(AiDocumentDraftStatusV1.Unavailable);
        }

        Reading reading;
        AiDocumentExternalReadingV1? externalReading = null;
        try
        {
            reading = await GuardedAsync(() => ReadAsync(input, limits, cancellationToken), Fence);
        }
        catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            logger.LogWarning("AI document draft parsing timed out. Kind {DraftKind}, media {MediaType}.", kind, input.MediaType);
            return new AiDocumentDraftResultV1(AiDocumentDraftStatusV1.Unreadable, null, ["parse_timeout"]);
        }
        catch (AiDocumentUnreadableException exception)
        {
            // AI-D78/AI-D83: a photo with no local OCR may be read by the external tier when the local inspector clears it.
            var photo = input.MediaType is AiDocumentMediaTypesV1.Png or AiDocumentMediaTypesV1.Jpeg;
            var external = photo && ExternalTierOn(limits)
                ? await ExternalReadAsync(new AiDocumentExternalInputV1(kind, null,
                    new External.AiStructuredImageInputV1(input.MediaType, input.Bytes),
                    new Gateway.AiGatewayCallerV1(companyId, actorId, receiptCorrelationId, null)), Fence, cancellationToken)
                : null;
            if (external is null)
            {
                logger.LogInformation("AI document draft unreadable. Kind {DraftKind}, media {MediaType}, code {Code}.", kind, input.MediaType, exception.Code);
                return new AiDocumentDraftResultV1(AiDocumentDraftStatusV1.Unreadable, null, [exception.Code]);
            }

            reading = new Reading(AiDocumentReadingTiersV1.ExternalModel, Bounded(external.Document, limits), [], null);
            externalReading = external;
        }

        var extraFindings = new List<string>();
        if (limits.LocalModelEnabled && localModel.IsAvailable && reading.Text is { } quarantined
            && reading.Document.OpenHeaderFields() is { Count: > 0 } open)
        {
            var response = await GuardedAsync(() => localModel.SuggestAsync(new AiLocalModelFieldRequestV1(quarantined, open), cancellationToken), Fence);
            if (!AiExternalContentQuarantineV1.AdmitModelOutput(response?.ToolCalls?.Count ?? 0) || response?.Fields is null)
            {
                // A steered model: nothing it returned is used, and the attempt is recorded.
                extraFindings.Add(ModelToolCallRefusedFinding);
                await GuardedAsync(async () =>
                {
                    await RefuseAsync(SecurityEventTypesV1.AiRequestRefused, SecurityEventReasonCodesV1.AiToolNotAllowed, companyId, actorId, null, cancellationToken);
                    return true;
                }, Fence);
            }
            else
            {
                foreach (var (field, value) in response.Fields)
                {
                    if (open.Contains(field, StringComparer.Ordinal) && !string.IsNullOrWhiteSpace(value) && value.Length <= limits.MaxCellCharacters)
                        reading.Document.TryFillHeader(field, new AiExtractedValueV1(value.Trim(), AiDocumentReadingTiersV1.LocalModel));
                }
            }
        }

        // AI-D78/AI-D83 external tier: after the deterministic tiers, only for what is still open. The text is external
        // data; the reader masks it and every value it gives stays "doğrulanmadı". A failure leaves the draft as it is.
        if (externalReading is null && ExternalTierOn(limits) && reading.Text is { } externalText
            && (reading.Document.OpenHeaderFields().Count > 0 || reading.Document.Lines.Count == 0))
        {
            externalReading = await ExternalReadAsync(
                new AiDocumentExternalInputV1(kind, externalText.ReadAsData(), null,
                    new Gateway.AiGatewayCallerV1(companyId, actorId, receiptCorrelationId, null)), Fence, cancellationToken);
            if (externalReading is not null)
            {
                foreach (var field in reading.Document.OpenHeaderFields())
                {
                    if (ExternalHeader(externalReading.Document, field) is { Value.Length: > 0 } value && value.Value.Length <= limits.MaxCellCharacters)
                        reading.Document.TryFillHeader(field, value);
                }

                if (reading.Document.Lines.Count == 0)
                    reading.Document.Lines.AddRange(Bounded(externalReading.Document, limits).Lines);
            }
        }

        if (reading.Document.IsEmpty) return new AiDocumentDraftResultV1(AiDocumentDraftStatusV1.Unreadable, null, ["no_fields_found"]);

        AiDraftMatchesV1 matches;
        AiDocumentDraftResponseV1 draft;
        try
        {
            matches = await MatchAsync(kind, reading.Document, Fence, cancellationToken);
        }
        catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            return new AiDocumentDraftResultV1(AiDocumentDraftStatusV1.Unreadable, null, ["parse_timeout"]);
        }

        // Fence: nothing is released if the actor lost a permission while the document was read.
        if (await FirstMissingPermissionAsync(permissions, companyId, actorId, cancellationToken) is { } revoked)
        {
            await RefuseAsync(SecurityEventTypesV1.AiAuthorizationDenied, SecurityEventReasonCodesV1.PermissionMissing, companyId, actorId, revoked, cancellationToken);
            return AiDocumentDraftResultV1.Of(AiDocumentDraftStatusV1.Refused);
        }

        try
        {
            draft = AiDocumentDraftValidator.Build(
                kind,
                reading.Tier,
                new AiDraftSourceV1(sha256, input.MediaType, input.Bytes.Length, AiDraftRetentionV1.Decision, storedAt,
                    storedAt + limits.UnlinkedSourcePassivateAfter),
                reading.Findings,
                reading.Document,
                matches,
                OpenIn(kind));
        }
        catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            return new AiDocumentDraftResultV1(AiDocumentDraftStatusV1.Unreadable, null, ["parse_timeout"]);
        }
        if (extraFindings.Count != 0) draft = draft with { QuarantineFindings = [.. draft.QuarantineFindings, .. extraFindings] };
        if (limits.ExternalTier is { } externalLimits)
        {
            var productUnits = matches.ProductsByLine
                .Where(pair => pair.Value.Outcome == AiDraftMatchOutcomeV1.Matched)
                .ToDictionary(pair => pair.Key, pair => pair.Value.UnitCodes);
            var questions = AiDraftQuestionBuilderV1.Build(draft, productUnits, externalReading?.Questions ?? [], externalLimits,
                limits.MaxCellCharacters);
            draft = draft with
            {
                Questions = questions.Count == 0 ? null : questions,
                SuggestedCounterpartyPartyId = draft.Counterparty.MatchedPartyId is null ? externalReading?.CounterpartyPartyId : null,
            };
        }
        // AI-D40 retention metadata of the stored source (hash and dates only, never content). No passivation job reads
        // it yet: that owner-side mechanism is a separate technical task.
        logger.LogInformation("AI document draft prepared. Kind {DraftKind}, tier {Tier}, lines {Lines}, findings {Findings}, "
            + "source {SourceSha256} retention {RetentionDecision} passivate after {PassivateAfterUtc:O}.",
            kind, draft.ReadingTier, draft.Lines.Count, draft.QuarantineFindings.Count, sha256, draft.Source.RetentionDecision,
            draft.Source.PassivateAfterUtc);
        draft = AiAnswerReceiptWriterV1.FreezeDocumentDraft(draft);
        if (answerReceipts is null) return AiDocumentDraftResultV1.Of(AiDocumentDraftStatusV1.Unavailable);
        Guid? answerId;
        try
        {
            answerId = await GuardedAsync(() => answerReceipts.RecordDocumentDraftAsync(companyId, actorId,
                receiptCorrelationId, draft, receiptPolicyVersion,
                _ => Fence(), cancellationToken), Fence);
        }
        catch (OperationCanceledException) { throw; }
        catch (CapturedAuthorityRefused) { throw; }
        catch (CapturedAuthorityUnavailable) { throw; }
        catch (AiAnswerReceiptAuthorityLostException) { return AiDocumentDraftResultV1.Of(AiDocumentDraftStatusV1.Refused); }
        catch
        {
            await Fence();
            return AiDocumentDraftResultV1.Of(AiDocumentDraftStatusV1.Unavailable);
        }
        RequireCaptured(companyId, actorId, cancellationToken);
        return answerId is { } recorded && recorded != Guid.Empty
            ? AiDocumentDraftResultV1.Drafted(draft with { AnswerId = recorded })
            : AiDocumentDraftResultV1.Of(AiDocumentDraftStatusV1.Unavailable);
    }

    /// <summary>AI-D81 (3): an external-tier failure never fails the draft; the deterministic reading stands.</summary>
    private async Task<AiDocumentExternalReadingV1?> ExternalReadAsync(AiDocumentExternalInputV1 input, Func<Task> fence,
        CancellationToken cancellationToken)
    {
        try
        {
            return await GuardedAsync(() => externalReader!.ReadAsync(input, cancellationToken), fence);
        }
        catch (Exception exception) when (exception is not OperationCanceledException
            and not CapturedAuthorityRefused and not CapturedAuthorityUnavailable)
        {
            logger.LogWarning("AI document draft external tier failed; the deterministic reading stands.");
            return null;
        }
    }

    /// <summary>The external reading under the same bounds as every other tier: line count and cell length.</summary>
    private static AiExtractedDocumentV1 Bounded(AiExtractedDocumentV1 document, AiDocumentDraftLimits limits)
    {
        AiExtractedValueV1? Cell(AiExtractedValueV1? value) => value is null || value.Value.Length > limits.MaxCellCharacters ? null : value;
        var bounded = new AiExtractedDocumentV1();
        foreach (var field in new[]
                 {
                     AiDraftFieldCodesV1.DocumentNumber, AiDraftFieldCodesV1.DocumentDate, AiDraftFieldCodesV1.Currency,
                     AiDraftFieldCodesV1.CounterpartyTaxId, AiDraftFieldCodesV1.CounterpartyName, AiDraftFieldCodesV1.PayableAmount,
                 })
        {
            if (Cell(ExternalHeader(document, field)) is { } value) bounded.TryFillHeader(field, value);
        }

        foreach (var line in document.Lines.Take(limits.MaxLines))
        {
            bounded.Lines.Add(new AiExtractedLineV1
            {
                ProductCode = Cell(line.ProductCode), Description = Cell(line.Description), Quantity = Cell(line.Quantity),
                Unit = Cell(line.Unit), UnitPrice = Cell(line.UnitPrice), LineAmount = Cell(line.LineAmount),
            });
        }

        return bounded;
    }

    private bool ExternalTierOn(AiDocumentDraftLimits limits) =>
        limits.ExternalTier is not null && externalReader is { IsAvailable: true };

    private static AiExtractedValueV1? ExternalHeader(AiExtractedDocumentV1 document, string field) => field switch
    {
        AiDraftFieldCodesV1.DocumentNumber => document.DocumentNumber,
        AiDraftFieldCodesV1.DocumentDate => document.DocumentDate,
        AiDraftFieldCodesV1.Currency => document.Currency,
        AiDraftFieldCodesV1.CounterpartyTaxId => document.CounterpartyTaxId,
        AiDraftFieldCodesV1.CounterpartyName => document.CounterpartyName,
        AiDraftFieldCodesV1.PayableAmount => document.PayableAmount,
        _ => null,
    };

    /// <summary>Panel + draft capability + the owner's own permission for the kind (the draft never exceeds it).</summary>
    public static IReadOnlyList<string> RequiredPermissions(string kind) =>
    [
        ErpPermissions.AiPanelUse,
        ErpPermissions.AiDocumentDraftsPrepare,
        kind switch
        {
            AiDocumentDraftKindsV1.SalesOrder => ErpPermissions.SalesDraftsCreate,
            AiDocumentDraftKindsV1.IncomingInvoice => ErpPermissions.PurchasingInvoicesImport,
            // AI-D41: its own "belgeden taslak teyidi" permission (replaces ASSUMPTION-AI-DRAFT-CONFIRMATION-1).
            _ => ErpPermissions.AiDocumentDraftsSupplierConfirmation,
        },
    ];

    public static AiDraftOpenInV1 OpenIn(string kind) => kind switch
    {
        AiDocumentDraftKindsV1.SalesOrder => new("Sales", "sales.drafts.create"),
        AiDocumentDraftKindsV1.IncomingInvoice => new("Purchasing", "purchasing.invoices.import"),
        _ => new("Purchasing", "purchasing.orders.list"),
    };

    private async Task<Reading> ReadAsync(Input input, AiDocumentDraftLimits limits, CancellationToken cancellationToken)
    {
        switch (input.MediaType)
        {
            case AiDocumentMediaTypesV1.Xml or AiDocumentMediaTypesV1.TextXml:
            {
                var document = AiUblInvoiceDraftReader.Read(invoiceFileReader, input.Bytes, limits.MaxLines);
                return Structured(document);
            }

            case AiDocumentMediaTypesV1.Csv:
                return Structured(AiTableDraftReader.ReadCsv(input.Bytes, limits.MaxLines, limits.MaxCellCharacters));

            case AiDocumentMediaTypesV1.Xlsx:
                return Structured(AiTableDraftReader.ReadXlsx(input.Bytes, limits.MaxLines, limits.MaxCellCharacters, limits.MaxExpandedBytes));

            case AiDocumentMediaTypesV1.Pdf:
            {
                var text = AiPdfTextExtractor.Extract(input.Bytes, limits.MaxExpandedBytes);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    return FromText(text, AiExternalContentSourceV1.Pdf, AiDocumentReadingTiersV1.PdfText, limits);
                }

                return await OcrAsync(input, limits, cancellationToken); // an image-only (scanned) PDF
            }

            case AiDocumentMediaTypesV1.Png or AiDocumentMediaTypesV1.Jpeg or AiDocumentMediaTypesV1.Tiff:
                return await OcrAsync(input, limits, cancellationToken);

            default:
            {
                var source = input.TextSource == AiDocumentTextSourcesV1.Email ? AiExternalContentSourceV1.Email : AiExternalContentSourceV1.PastedText;
                return FromText(Encoding.UTF8.GetString(input.Bytes), source, AiDocumentReadingTiersV1.PastedText, limits);
            }
        }
    }

    private async Task<Reading> OcrAsync(Input input, AiDocumentDraftLimits limits, CancellationToken cancellationToken)
    {
        if (!ocr.IsAvailable) throw new AiDocumentUnreadableException("ocr_unavailable");
        var result = await ocr.RecognizeAsync(input.Bytes, input.MediaType, cancellationToken);
        if (!result.Recognized || string.IsNullOrWhiteSpace(result.Text) || result.Text.Length > limits.MaxTextLength)
            throw new AiDocumentUnreadableException("ocr_no_text");
        return FromText(result.Text, AiExternalContentSourceV1.ScannedImage, AiDocumentReadingTiersV1.Ocr, limits);
    }

    private static Reading FromText(string text, AiExternalContentSourceV1 source, string tier, AiDocumentDraftLimits limits)
    {
        var quarantined = AiExternalContentQuarantineV1.Admit(text, source);
        return new Reading(tier, AiDocumentTextParser.Parse(quarantined.ReadAsData(), tier, limits.MaxLines), quarantined.Findings, quarantined);
    }

    private static Reading Structured(AiExtractedDocumentV1 document)
    {
        // Every cell is external text too: its findings are reported and keep the cell unverified.
        var values = new[] { document.DocumentNumber, document.DocumentDate, document.Currency, document.CounterpartyTaxId, document.CounterpartyName }
            .Concat(document.Lines.SelectMany(line => new[] { line.ProductCode, line.Description, line.Unit, line.Section, line.WallThickness, line.Length }))
            .Where(value => value is not null)
            .Select(value => value!.Value);
        var quarantined = AiExternalContentQuarantineV1.Admit(string.Join('\n', values), AiExternalContentSourceV1.StructuredFile);
        return new Reading(AiDocumentReadingTiersV1.StructuredFile, document, quarantined.Findings, quarantined);
    }

    private async Task<AiDraftMatchesV1> MatchAsync(string kind, AiExtractedDocumentV1 document, Func<Task> fence, CancellationToken cancellationToken)
    {
        var role = kind == AiDocumentDraftKindsV1.SalesOrder ? AiDraftCounterpartyRoleV1.Customer : AiDraftCounterpartyRoleV1.Supplier;
        AiCounterpartyMatchV1? counterparty = null;
        if (document.CounterpartyTaxId is { } taxId && !AiDocumentReadingTiersV1.IsModel(taxId.Source)
            && AiDocumentDraftValidator.TaxIdentity.Check(taxId.Value.Trim()) is null
            && AiExternalContentQuarantineV1.Screen(taxId.Value).Count == 0)
        {
            counterparty = await GuardedAsync(() => counterpartyMatcher.MatchByTaxIdAsync(taxId.Value.Trim(), role, cancellationToken), fence);
        }

        var effectiveOn = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        var products = new Dictionary<int, AiProductMatchV1>();
        for (var index = 0; index < document.Lines.Count; index++)
        {
            var line = document.Lines[index];
            if (line.ProductCode is not { } code || line.ProductCodeIsCounterpartyCode || AiDocumentReadingTiersV1.IsModel(code.Source)
                || AiExternalContentQuarantineV1.Screen(code.Value).Count != 0)
            {
                continue;
            }

            products[index + 1] = await GuardedAsync(() => productMatcher.MatchByCodeAsync(code.Value.Trim(), role, effectiveOn, cancellationToken), fence);
        }

        return new AiDraftMatchesV1(counterparty, products);
    }

    private static bool TryReadInput(AiDocumentDraftRequestV1 request, AiDocumentDraftLimits limits, out Input? input, out string? invalidField)
    {
        input = null;
        invalidField = null;
        var hasContent = !string.IsNullOrEmpty(request.ContentBase64);
        var hasText = !string.IsNullOrEmpty(request.Text);
        if (hasContent == hasText)
        {
            invalidField = AiDocumentDraftInvalidFieldsV1.Content;
            return false;
        }

        if (hasText)
        {
            if (request.Text!.Length > limits.MaxTextLength || string.IsNullOrWhiteSpace(request.Text))
            {
                invalidField = AiDocumentDraftInvalidFieldsV1.Text;
                return false;
            }

            if (request.TextSource is not (AiDocumentTextSourcesV1.Email or AiDocumentTextSourcesV1.Pasted) || request.MediaType is not null)
            {
                invalidField = AiDocumentDraftInvalidFieldsV1.TextSource;
                return false;
            }

            input = new Input("text/plain", Encoding.UTF8.GetBytes(request.Text), request.TextSource);
            return true;
        }

        var mediaType = request.MediaType?.Trim().ToLowerInvariant();
        if (mediaType is not (AiDocumentMediaTypesV1.Xml or AiDocumentMediaTypesV1.TextXml or AiDocumentMediaTypesV1.Csv
            or AiDocumentMediaTypesV1.Xlsx or AiDocumentMediaTypesV1.Pdf or AiDocumentMediaTypesV1.Png
            or AiDocumentMediaTypesV1.Jpeg or AiDocumentMediaTypesV1.Tiff) || request.TextSource is not null)
        {
            invalidField = AiDocumentDraftInvalidFieldsV1.MediaType;
            return false;
        }

        // Size is checked on the encoded length first, so an oversized body is never decoded.
        if (request.ContentBase64!.Length > (limits.MaxDocumentBytes + 2L) / 3 * 4 + 4)
        {
            invalidField = AiDocumentDraftInvalidFieldsV1.Content;
            return false;
        }

        var buffer = new byte[request.ContentBase64.Length * 3 / 4 + 3];
        if (!Convert.TryFromBase64String(request.ContentBase64, buffer, out var written) || written == 0 || written > limits.MaxDocumentBytes)
        {
            invalidField = AiDocumentDraftInvalidFieldsV1.Content;
            return false;
        }

        input = new Input(mediaType, buffer.AsSpan(0, written).ToArray(), null);
        return true;
    }

    private async Task<string?> FirstMissingPermissionAsync(IReadOnlyList<string> permissions, Guid companyId,
        string actorId, CancellationToken cancellationToken)
    {
        foreach (var permission in permissions)
        {
            RequireCaptured(companyId, actorId, cancellationToken);
            PermissionScope scope;
            try { scope = await authority.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken); }
            catch (OperationCanceledException) { throw; }
            catch
            {
                RequireCaptured(companyId, actorId, cancellationToken);
                throw new CapturedAuthorityUnavailable();
            }
            RequireCaptured(companyId, actorId, cancellationToken);
            if (scope is not { IsGranted: true, IsCompanyWide: true }) return permission;
        }
        return null;
    }

    // ICompanyContext exposes no revision. Check observable state at every boundary, never infer a hidden
    // callback-local A→B→A epoch. The source object stays in its captured company; no rollback is claimed.
    private void RequireCaptured(Guid companyId, string actorId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (ResolveActorId() != actorId || ResolvedCompanyOrNull() != companyId)
            throw new CapturedAuthorityRefused(companyId, actorId, null);
    }

    private static async Task<T> GuardedAsync<T>(Func<Task<T>> read, Func<Task> fence)
    {
        await fence();
        T value;
        try { value = await read(); }
        catch (OperationCanceledException) { throw; }
        catch { await fence(); throw; }
        await fence();
        return value;
    }

    private sealed class CapturedAuthorityRefused(Guid companyId, string actorId, string? permission) : Exception
    {
        public Guid CompanyId { get; } = companyId;
        public string ActorId { get; } = actorId;
        public string? Permission { get; } = permission;
    }
    private sealed class CapturedAuthorityUnavailable : Exception;

    private string? ResolveActorId() =>
        currentUser.IsAuthenticated && Guid.TryParse(currentUser.UserId, out var userId) && userId != Guid.Empty
            ? userId.ToString("D")
            : null;

    private Guid? ResolvedCompanyOrNull() =>
        companyContext.IsResolved && companyContext.CompanyId != Guid.Empty && currentUser.CanAccessCompany(companyContext.CompanyId)
            ? companyContext.CompanyId
            : null;

    private async Task RefuseAsync(string eventType, string reasonCode, Guid? companyId, string? actorId, string? permissionCode,
        CancellationToken cancellationToken)
    {
        var policy = AiPolicyReferenceV1.Resolve(AiRuntimeOptionsReader.TryRead(runtimeOptions, out var value) ? value : null);
        // Refusals are fail-open with alarm: the refusal stands whether or not the event was stored.
        await securityEvents.WriteAsync(new SecurityEventV1
        {
            EventId = Guid.NewGuid(),
            OccurredAtUtc = timeProvider.GetUtcNow().ToUniversalTime(),
            ScopeKind = companyId is null ? SecurityEventScopeKindsV1.Platform : SecurityEventScopeKindsV1.Company,
            CompanyId = companyId,
            ActorType = actorId is null ? SecurityEventActorTypesV1.Anonymous : SecurityEventActorTypesV1.User,
            ActorId = actorId,
            EventType = eventType,
            Phase = SecurityEventPhasesV1.Single,
            Outcome = SecurityEventOutcomesV1.Denied,
            ReasonCode = reasonCode,
            Severity = SecurityEventSeveritiesV1.Warning,
            PermissionCode = permissionCode,
            PolicyId = policy.PolicyId,
            PolicyVersion = policy.PolicyVersion,
            CorrelationId = correlationContext.CorrelationId,
            CausationId = correlationContext.CausationId,
            SourceChannel = SourceChannels.AiAssisted,
        }, cancellationToken);
    }

    private sealed record Input(string MediaType, byte[] Bytes, string? TextSource);

    private sealed record Reading(string Tier, AiExtractedDocumentV1 Document, IReadOnlyList<AiQuarantineFindingV1> Findings, AiQuarantinedTextV1? Text);
}
