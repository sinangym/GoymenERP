using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Accounting.Application;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SplitAccountingExpenseClaimVatV1(IReadOnlyList<SplitAccountingExpenseClaimVatLineV1>? Lines);

/// <summary>Every claim line is sent, also one without VAT: an empty list says that the accountant decided it is wholly expense.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SplitAccountingExpenseClaimVatLineV1(int LineNo, IReadOnlyList<SplitAccountingExpenseClaimVatPartV1>? Vat);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SplitAccountingExpenseClaimVatPartV1(string? VatRateCode, string? Amount);

/// <summary>
/// What the accountant needs to separate the VAT of one held claim document; amounts are gross TL as Finance sent them.
/// <paramref name="VatWarningTolerance"/> is the smallest amount of the company's money profile: a typed VAT further than that from
/// <see cref="AccountingExpenseClaimVatRateViewV1.FullVat"/> is only warned about.
/// </summary>
public sealed record AccountingExpenseClaimVatViewV1(Guid CompanyId, Guid SourceDocumentId, string DocumentKind, DateOnly DocumentDate,
    string Amount, string VatWarningTolerance, IReadOnlyList<AccountingExpenseClaimVatLineViewV1> Lines);

/// <summary><paramref name="VatRates"/> are the legal rates in force on the day of the receipt; empty while Settings holds none.</summary>
public sealed record AccountingExpenseClaimVatLineViewV1(int LineNo, Guid ExpenseItemId, DateOnly SpentOn, string Amount, bool HasDepartment,
    Guid? ReceiptDocumentId, IReadOnlyList<AccountingExpenseClaimVatRateViewV1> VatRates);

/// <summary><paramref name="FullVat"/> is the VAT inside the whole gross line at this rate.</summary>
public sealed record AccountingExpenseClaimVatRateViewV1(string Code, string Name, string FullVat);

public static class AccountingExpenseVatSplitRulesV1
{
    public const string Command = "accounting.source-voucher.expense-vat-split.v1";

    /// <summary>One record per voucher draft, so the approval knows who separated its VAT, also after an earlier draft was sent back.</summary>
    public const string PreparerCommand = "accounting.source-voucher.expense-vat-preparer.v1";
    public const string AmountUnaccepted = "source_voucher_amount_unaccepted";

    public static string PreparerKey(Guid voucherDraftId) => AccountingApiService.Sha256(voucherDraftId.ToString("D"));

    /// <summary>The VAT a gross amount holds when all of it carries one rate, at the money profile's scale: 4,200 at 20 percent holds 700.</summary>
    public static decimal FullVat(decimal gross, decimal percent, int scale) =>
        decimal.Round(gross * percent / (100m + percent), scale, MidpointRounding.AwayFromZero);

    /// <summary>One unit of the profile's last decimal: 0.01 for two decimals.</summary>
    public static decimal SmallestAmount(int scale) => new(1, 0, 0, false, checked((byte)scale));

    /// <summary>Exactly the claim's lines once each, and on every line positive VAT, one part per rate, that leaves an expense above zero.</summary>
    public static bool Covers(IReadOnlyList<AccountingExpenseClaimLineV1> claim, IReadOnlyList<AccountingExpenseVatLineV1> split)
    {
        if (claim.Count != split.Count || claim.Select(line => line.LineNo).Distinct().Count() != claim.Count
            || split.Select(line => line.LineNo).Distinct().Count() != split.Count)
        {
            return false;
        }

        var gross = claim.ToDictionary(line => line.LineNo, line => line.Amount);
        return split.All(line => gross.TryGetValue(line.LineNo, out var text) && AccountingSourceDocumentAmountsV1.TryParse(text, out var amount)
            && line.Vat.All(part => part.Amount > 0m && !string.IsNullOrWhiteSpace(part.VatRateCode))
            && line.Vat.Select(part => part.VatRateCode).Distinct(StringComparer.Ordinal).Count() == line.Vat.Count
            && line.Vat.Sum(part => part.Amount) < amount);
    }

    /// <summary>The voucher of a claim is approved by neither the person who separated its VAT nor anyone while that person is unknown.</summary>
    public static void RequireOtherApprover(string? preparer, Guid approver)
    {
        if (!Guid.TryParse(preparer, out var person) || person == Guid.Empty || person == approver)
            throw new AccountingStoreException("source_voucher_approval_refused", "Masrafın KDV'sini ayıran kişi fişini onaylayamaz.");
    }
}

/// <summary>
/// AG-078: a claim carries gross receipts. A person with the draft permission reads each receipt, separates its deductible VAT and gets a
/// voucher draft; another person approves it. A line whose VAT may not be deducted stays wholly expense. Nothing is stored unless a draft
/// is: with a missing account the document keeps waiting and the same key can be sent later.
/// </summary>
public sealed class AccountingExpenseVatSplitServiceV1(IAccountingWaitingSourceDocumentReadV1 waiting,
    IAccountingExpenseVatSplitAdmissionV1 admission, IAccountingCommandLog commands, ISettingsTaxRateListReaderV1 taxRates,
    AccountingAmountScaleVerifier scale, IErpAuthorityRevalidationService authority, ICompanyContext company, ICurrentUser user,
    ICorrelationContext correlation)
{
    private const string Permission = NormalJournalPermissionNamesV1.DraftCreate;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<AccountingApiResult<AccountingExpenseClaimVatViewV1>> ReadAsync(Guid sourceDocumentId, CancellationToken cancellationToken = default)
    {
        if (!TryCapture(out var companyId, out var actor) || await GrantAsync(companyId, actor, cancellationToken) is null)
            return Denied<AccountingExpenseClaimVatViewV1>();
        try
        {
            var held = await HeldAsync(companyId, sourceDocumentId, cancellationToken);
            AccountingExpenseClaimVatViewV1? view = null;
            if (held is not null)
            {
                var claim = held.Finance!.Expense!.Lines;
                var rates = await RatesAsync(companyId, claim, cancellationToken);
                var money = await scale.ReadProfileAsync(companyId, held.CurrencyId, held.DocumentDate, cancellationToken);
                view = new(companyId, sourceDocumentId, held.DocumentKind, held.DocumentDate, held.FunctionalTotals.Payable,
                    Text(AccountingExpenseVatSplitRulesV1.SmallestAmount(money.Scale)),
                    [.. claim.OrderBy(line => line.LineNo).Select(line => new AccountingExpenseClaimVatLineViewV1(line.LineNo, line.ExpenseItemId,
                        line.SpentOn, line.Amount!, line.DepartmentId is not null, line.ReceiptDocumentId,
                        [.. rates[line.SpentOn].Select(rate => new AccountingExpenseClaimVatRateViewV1(rate.Code, rate.Name,
                            Text(AccountingExpenseVatSplitRulesV1.FullVat(Gross(line), rate.Percent, money.Scale))))]))]);
            }

            if (await GrantAsync(companyId, actor, cancellationToken) is null) return Denied<AccountingExpenseClaimVatViewV1>();
            return view is null ? new(AccountingApiStatus.NotFound, null, false, null) : new(AccountingApiStatus.Ok, view, false, null);
        }
        catch (AccountingStoreException) { return new(AccountingApiStatus.Unavailable, null, false, null); }
        catch (SettingsPrerequisiteException) { return new(AccountingApiStatus.Unavailable, null, false, null); }
        catch (AccountingAmountScaleException) { return new(AccountingApiStatus.Unavailable, null, false, null); }
    }

    public async Task<AccountingApiResult<AccountingWaitingSourceDocumentRetryResultV1>> SplitAsync(Guid sourceDocumentId,
        SplitAccountingExpenseClaimVatV1 request, string key, CancellationToken cancellationToken = default)
    {
        if (sourceDocumentId == Guid.Empty || string.IsNullOrWhiteSpace(key) || key.Length > 128 || Parse(request) is not { } lines) return Invalid();
        if (!TryCapture(out var companyId, out var actor) || await GrantAsync(companyId, actor, cancellationToken) is not { } roles)
            return Denied<AccountingWaitingSourceDocumentRetryResultV1>();

        var keyHash = AccountingApiService.Sha256(key.Trim());
        // Equal amounts written differently ("20" and "20.00") are the same request.
        var content = JsonSerializer.Serialize(lines.Select(line => new { line.LineNo, Vat = line.Vat.Select(part => new { part.VatRateCode, Amount = Text(part.Amount) }) }), Json);
        var requestHash = AccountingApiService.Sha256(AccountingExpenseVatSplitRulesV1.Command + "|" + sourceDocumentId.ToString("D") + "|" + content);
        try
        {
            var stored = await ReplayAsync();
            var held = stored is { Status: not AccountingApiStatus.Ok } ? null : await HeldAsync(companyId, sourceDocumentId, cancellationToken);
            if (stored is not null)
            {
                // The document waits again although this key made its voucher: that voucher was sent back, so a new separation needs a new key.
                return await AnswerAsync(held is null ? stored : new(AccountingApiStatus.Conflict, null, false, AccountingStoreCodes.ConcurrentChange));
            }

            if (held is null) return await AnswerAsync(new(AccountingApiStatus.NotFound, null, false, null));

            var claim = held.Finance!.Expense!.Lines;
            if (!AccountingExpenseVatSplitRulesV1.Covers(claim, lines)) return await AnswerAsync(Invalid());
            var rates = await RatesAsync(companyId, claim, cancellationToken);
            // Without the day's list nobody can say that a receipt holds no VAT, so it is not booked wholly as expense either.
            if (rates.Values.Any(list => list.Count == 0))
                return await AnswerAsync(new(AccountingApiStatus.Ok, new(sourceDocumentId, AccountingWaitingSourceDocumentRetryResultV1.Waiting,
                    AccountingSourceDocumentAdmissionReasonsV1.ExpenseVatRatesMissing, null), false, null));
            if (lines.Any(line => line.Vat.Count > 0))
            {
                var days = claim.ToDictionary(line => line.LineNo, line => line.SpentOn);
                if (lines.Any(line => line.Vat.Any(part => rates[days[line.LineNo]].All(rate => !string.Equals(rate.Code, part.VatRateCode, StringComparison.Ordinal)))))
                    return await AnswerAsync(Invalid());
                await scale.VerifyAsync(companyId, held.CurrencyId, held.DocumentDate, lines.SelectMany(line => line.Vat).Select(part => part.Amount), cancellationToken);
            }

            var answer = await admission.AdmitSplitAsync(
                held with { CorrelationId = correlation.CorrelationId, CausationId = held.CorrelationId },
                new(lines, Prepare, async token => await GrantAsync(companyId, actor, token) is not null), cancellationToken);
            if (answer.Reason == AccountingSourceDocumentAdmissionReasonsV1.AuthorityDenied) return Denied<AccountingWaitingSourceDocumentRetryResultV1>();
            if (answer.IsReplay)
            {
                // Someone else's draft came first; only an answer stored under this key is this person's own.
                return await AnswerAsync(await ReplayAsync() ?? new(AccountingApiStatus.Conflict, null, false, AccountingStoreCodes.ConcurrentChange));
            }

            return await AnswerAsync(answer switch
            {
                { Outcome: AccountingSourceDocumentAdmissionOutcomeV1.Admitted, VoucherDraftId: { } draft } => Drafted(draft),
                { Outcome: AccountingSourceDocumentAdmissionOutcomeV1.Refused, Retryable: true } => new(AccountingApiStatus.Ok,
                    new(sourceDocumentId, AccountingWaitingSourceDocumentRetryResultV1.Waiting, answer.Reason, null), false, null),
                _ => new(AccountingApiStatus.Unavailable, null, false, null),
            });
        }
        catch (AccountingAmountScaleException exception)
        {
            return await AnswerAsync(exception.Code == AccountingAmountScaleCodes.ScaleExceeded
                ? new(AccountingApiStatus.Unprocessable, null, false, AccountingExpenseVatSplitRulesV1.AmountUnaccepted)
                : new(AccountingApiStatus.Unavailable, null, false, null));
        }
        catch (AccountingStoreException) { return new(AccountingApiStatus.Unavailable, null, false, null); }
        catch (SettingsPrerequisiteException) { return new(AccountingApiStatus.Unavailable, null, false, null); }

        AccountingApiResult<AccountingWaitingSourceDocumentRetryResultV1> Drafted(Guid draft) => new(AccountingApiStatus.Ok,
            new(sourceDocumentId, AccountingWaitingSourceDocumentRetryResultV1.Drafted, AccountingSourceDocumentAdmissionReasonsV1.Admitted, draft), false, null);

        AccountingSourceDocumentPreparationV1 Prepare(Guid draft) => new(
            new(actor, Permission, roles, correlation.CorrelationId, correlation.CausationId, key.Trim(), correlation.SourceChannel,
                correlation.ClientIpAddress, correlation.UserAgent),
            AccountingExpenseVatSplitRulesV1.Command, "SplitExpenseVat", "Masraf belgesinin KDV'si belgeye bakılarak ayrıldı; fişi başka bir yetkili onaylar.",
            content,
            [new(AccountingExpenseVatSplitRulesV1.Command, keyHash, actor, requestHash, JsonSerializer.Serialize(Drafted(draft), Json), correlation.CorrelationId),
                new(AccountingExpenseVatSplitRulesV1.PreparerCommand, AccountingExpenseVatSplitRulesV1.PreparerKey(draft), actor, requestHash,
                    JsonSerializer.Serialize(new { voucherDraftId = draft }, Json), correlation.CorrelationId)]);

        async Task<AccountingApiResult<AccountingWaitingSourceDocumentRetryResultV1>?> ReplayAsync() =>
            await commands.FindCommandAsync(AccountingExpenseVatSplitRulesV1.Command, keyHash, cancellationToken) is not { } previous ? null
                : previous.ActorId != actor || previous.RequestHash != requestHash
                    ? new(AccountingApiStatus.Conflict, null, false, AccountingApiCodes.IdempotencyConflict)
                    : (JsonSerializer.Deserialize<AccountingApiResult<AccountingWaitingSourceDocumentRetryResultV1>>(previous.ResultJson, Json)
                        ?? throw new InvalidOperationException("KDV ayırma komutunun sonucu okunamadı."))
                        with { IsReplay = true, OriginalCorrelationId = previous.OriginalCorrelationId };

        async Task<AccountingApiResult<AccountingWaitingSourceDocumentRetryResultV1>> AnswerAsync(
            AccountingApiResult<AccountingWaitingSourceDocumentRetryResultV1> result) =>
            await GrantAsync(companyId, actor, cancellationToken) is null ? Denied<AccountingWaitingSourceDocumentRetryResultV1>() : result;
    }

    private static AccountingApiResult<AccountingWaitingSourceDocumentRetryResultV1> Invalid() =>
        new(AccountingApiStatus.Invalid, null, false, AccountingApiCodes.RequestInvalid, "lines");

    private static AccountingApiResult<T> Denied<T>() where T : class => new(AccountingApiStatus.Denied, null, false, null);

    private static decimal Gross(AccountingExpenseClaimLineV1 line) =>
        AccountingSourceDocumentAmountsV1.TryParse(line.Amount, out var amount) ? amount : 0m;

    private static string Text(decimal amount) => amount.ToString("0.############################", CultureInfo.InvariantCulture);

    private static AccountingExpenseVatLineV1[]? Parse(SplitAccountingExpenseClaimVatV1? request)
    {
        if (request?.Lines is not { Count: > 0 and <= AccountingSourceDocumentLimitsV1.MaximumLines } lines) return null;
        var parsed = new List<AccountingExpenseVatLineV1>();
        foreach (var line in lines)
        {
            if (line is not { Vat.Count: <= AccountingSourceDocumentLimitsV1.MaximumLines }) return null;
            var parts = new List<AccountingExpenseVatPartV1>();
            foreach (var part in line.Vat)
            {
                if (part is not { VatRateCode.Length: > 0 and <= AccountingPostingAccountMappingLimitsV1.MaximumSelectorLength }
                    || !AccountingSourceDocumentAmountsV1.TryParse(part.Amount, out var amount)) return null;
                parts.Add(new(part.VatRateCode, amount));
            }

            parsed.Add(new(line.LineNo, [.. parts.OrderBy(part => part.VatRateCode, StringComparer.Ordinal)]));
        }

        return [.. parsed.OrderBy(line => line.LineNo)];
    }

    /// <summary>The held claim document; null when it does not wait, is no claim, takes a payment back or has no TL amount.</summary>
    private async Task<AccountingSourceDocumentAdmissionRequestV1?> HeldAsync(Guid companyId, Guid sourceDocumentId, CancellationToken cancellationToken)
    {
        var held = AccountingWaitingSourceDocumentV1.Thaw(await waiting.ReadHeldRequestAsync(sourceDocumentId, cancellationToken), companyId, sourceDocumentId);
        return held is { Finance: { ReversesSourceId: null, Expense.Lines.Count: > 0 } } && AccountingSourceDocumentKindsV1.IsExpenseClaim(held.DocumentKind)
            && AccountingSourceDocumentAmountsV1.TryParse(held.FunctionalTotals.Payable, out _) ? held : null;
    }

    /// <summary>The legal rates per receipt day. While no list is entered for a day the claim cannot be separated.</summary>
    private async Task<IReadOnlyDictionary<DateOnly, IReadOnlyList<TaxRateListEntryViewV1>>> RatesAsync(Guid companyId,
        IReadOnlyList<AccountingExpenseClaimLineV1> claim, CancellationToken cancellationToken)
    {
        var rates = new Dictionary<DateOnly, IReadOnlyList<TaxRateListEntryViewV1>>();
        foreach (var day in claim.Select(line => line.SpentOn).Distinct())
        {
            var list = await taxRates.GetRateListAsync(TaxRateListKindsV1.VatRate, day, cancellationToken);
            if (list.CompanyId != companyId || list.Kind != TaxRateListKindsV1.VatRate || list.On != day)
                throw new AccountingStoreException(AccountingStoreCodes.CompanyContextMismatch, "KDV oranı listesi bu şirketin ve günün listesi değil.");
            rates[day] = list.State == TaxResolutionStatesV1.Resolved
                ? [.. list.Entries.Where(entry => entry is { Percent: > 0m and <= 100m } && !string.IsNullOrWhiteSpace(entry.Code))] : [];
        }

        return rates;
    }

    private bool TryCapture(out Guid companyId, out string actor)
    {
        companyId = company.IsResolved ? company.CompanyId : Guid.Empty;
        actor = user.UserId ?? "";
        return Current(companyId, actor);
    }

    private bool Current(Guid companyId, string actor) => companyId != Guid.Empty && company.IsResolved && company.CompanyId == companyId
        && user.IsAuthenticated && user.UserId == actor && Guid.TryParse(actor, out var id) && id != Guid.Empty
        && user.CanAccessCompany(companyId) && correlation.IsResolved;

    private async Task<IReadOnlyCollection<string>?> GrantAsync(Guid companyId, string actor, CancellationToken cancellationToken)
    {
        if (!Current(companyId, actor)) return null;
        var grant = await authority.RevalidatePermissionScopeAsync(Permission, companyId, cancellationToken);
        return grant is { IsGranted: true, IsCompanyWide: true } && Current(companyId, actor)
            ? [.. grant.RoleCodes.Order(StringComparer.Ordinal)] : null;
    }
}
