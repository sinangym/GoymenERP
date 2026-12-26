using System.Globalization;
using GoymenERP.BuildingBlocks.Monetary;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Settings.Application;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// MOD-01 / API-06: the read-only customer risk check of an order under <c>sales.drafts.read</c> (DEC-FIN-007 / DEC-FIN-009).
/// Read-only in every module: no attempt, audit or version effect, nothing cached or copied into Sales.
/// <list type="bullet">
/// <item><b>Open receivables, credit limit, collateral</b>: the customer-finance owner's answer through
/// <see cref="ISalesPartyRiskReadPortV1"/> (never its tables; SAT-D51: Finance owns the limit and collateral, Cari only shows
/// them). Open receivables are net of the customer's unallocated payments (SAT-D52). Not composed, failing or malformed → each
/// is "Unavailable".</item>
/// <item><b>Shipped, not invoiced</b> (DEC-FIN-007 second stage, plan S0): per line of every order of the customer that is open
/// and approved or has a posted shipment share (<see cref="ISalesInvoiceableShipmentReadPortV1"/>, the Logistics owner), the
/// delivery owner's definite shipped total (AT-024, the SAME fact the remainder subtracts — plan S0 (c): a definite shipment
/// whose dispatch note is not approved yet is here, exactly once, never in the remainder too) less the shares on a FINALIZED
/// Sales invoice (plan S0 (a): a draft, pending, approved, rejected or cancelled invoice leaves its share here). Priced like the
/// remainder: the payable amount (SAT-D46 / SAT-D183) from API-03's calculator at the order's approved basis, one amount per
/// order. SAT-D311: a finalized invoice Finance has not processed stays in this total and is shown as the
/// <c>InvoicedAwaitingFinance</c> sub-row; whether Finance processed it must come from the same Finance answer as the open
/// receivables (plan S0 (b)). V1 does not carry it; <see cref="ISalesPartyRiskReadPortV2"/> (SAT-S3) does, and the
/// customer-finance owner answers it in the same owner transaction; without that answer a finalized share gets both
/// "Unavailable" (<c>finance_processed_set_unavailable</c>), never a double count or a gap. The share read still asks for the
/// whole account (no <see cref="SalesInvoiceableShipmentQueryV1.OrderIds"/> filter until the Logistics owner applies it,
/// STK-S38). Posted shares beyond the definite shipments of a line, an owner not composed, failing or malformed, or more shares
/// than one read takes are "Unavailable" with their reason.
/// SAT-D352: a definite shipment whose dispatch note is not approved is counted here (from the delivery owner's shipped total),
/// once. SAT-D406 (SINAN-CEVAP 33) replaces SAT-D351: the remainder below is the shipment plan, not approved − definitely shipped.</item>
/// <item><b>Approved, not shipped</b> (SAT-D50: every internally approved order, customer acceptance or not): for every open
/// approved order of the same customer account (the store's <see cref="ISalesOrderDraftStore.ListOpenApprovedOrdersAsync"/>), per
/// line the approved quantity − the delivery owner's shipped total, not below zero. The approved basis is the current lines while
/// the current revision is approved, else the last approved revision's (never unapproved quantities). SAT-D46: the amount of what
/// remains enters as the PAYABLE amount (SAT-D183: VAT included, withheld VAT deducted), from API-03's calculator (<see cref="SalesOrderTotalsCalculator"/>) with each
/// basis line's own tax snapshot (MOD-03 → Sales; an archived revision's lines with the tax they were approved with); a line
/// without a usable tax makes the remainder "Unavailable" (<c>vat_inclusive_amount_unavailable</c>) — the VAT-excluded net is never
/// substituted. One amount per order in its own currency (another currency than the check's is SAT-D47's). Nothing left (or no
/// open approved order) is a recorded zero. An unpriced line, a price in another unit, an unreadable delivery owner or more
/// orders than one read takes are "Unavailable" first, with their own reasons.</item>
/// <item><b>This order</b> (SAT-D48): the order-time check is gross risk + this order. An order whose current revision is
/// approved is already in the remainder (adds nothing); a cancelled or closed order adds nothing; any other order adds its
/// VAT-included total (a revision awaiting re-approval: only its increase over the approved remainder), from API-03's calculator
/// with the lines' own tax — "Unavailable" when a line has no usable tax.</item>
/// <item><b>The decision</b> is <see cref="SalesCustomerRiskCalculator"/>'s alone, in the order's currency at its money scale.</item>
/// <item><b>Amounts</b> are disclosed only with <c>sales.orders.price.read</c>; the states, sources, reasons and result always.</item>
/// <item><b>Fences</b> (the draft read's): before anything is read, after the draft, after the order list, after each owner.</item>
/// </list>
/// </summary>
public sealed partial class SalesDraftService : ISalesOrderRiskOutcomeSource
{
    /// <summary>
    /// The most open approved orders of one customer one risk read takes (a technical response bound, not a business policy):
    /// above it the remainder is "Unavailable" rather than a truncated, smaller sum. The same bound caps the order filter of the
    /// Logistics share read (<see cref="SalesInvoiceableShipmentQueryV1.MaximumOrderIds"/>).
    /// </summary>
    public const int MaximumRiskOrders = SalesInvoiceableShipmentQueryV1.MaximumOrderIds;

    /// <summary>
    /// The most posted shipment shares of one customer account one risk read takes — the Logistics read's own candidate bound (a
    /// technical response bound, not a business policy): above it "shipped, not invoiced" is "Unavailable", never a smaller sum.
    /// </summary>
    public const int MaximumRiskShares = SalesDispatchApiV1.MaximumCandidateShares;

    public async Task<SalesOrderDraftRiskCheckResponse> GetDraftRiskCheckAsync(Guid draftId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var scope = await RequireAsync(bindings.ReadPermission, cancellationToken);
        if (draftId == Guid.Empty)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        SalesOrderDraft? draft;
        try
        {
            draft = await GuardedAsync(scope, bindings.ReadPermission,
                () => FindVisibleDraftAsync(scope, draftId, cancellationToken), cancellationToken);
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }

        if (draft is null)
        {
            // Another company's draft is null under the tenant filter: 404, and no owner is ever asked for it.
            throw new SalesDraftServiceException(404, "not_found");
        }

        var (party, remainder, shippedNotInvoiced, awaitingFinance, thisOrder, local, limitCurrency, evaluation) =
            await EvaluateRiskAsync(scope, bindings.ReadPermission, draft, cancellationToken);
        // Decision 1A: a cash customer's information-only reason (never a change of the result).
        var cashNotice = await CashTermsNoticeAsync(scope, bindings.ReadPermission, draft, cancellationToken);

        // The price read is asked last, after every other fence: the freshest word on whether amounts cross.
        var disclosure = await DiscloseAsync(scope, cancellationToken);
        var visible = disclosure == SalesPriceDisclosure.Visible;
        var scales = new Dictionary<Guid, int> { [draft.Header.CurrencyId] = Math.Min(draft.Money.Scale, Money.MaximumScale) };
        foreach (var known in new[] { local, limitCurrency })
        {
            if (known is not null)
            {
                scales[known.CurrencyId] = known.Scale;
            }
        }

        string Text(decimal amount, Guid currencyId) => AmountText(amount, scales.TryGetValue(currencyId, out var scale) ? scale : null);
        SalesDraftRiskFigureV1 Figure(string kind, string source, SalesRiskInput input, IReadOnlyList<SalesPartyRiskPolicyProofV1>? proofs = null) =>
            new(kind, source, FigureState(input.State), input.State == SalesRiskInputState.Available ? input.TaxBasis?.ToString() : null,
                visible && input.State == SalesRiskInputState.Available
                    ? [.. input.Amounts.Select(amount => new SalesDraftRiskAmountV1(amount.CurrencyId, Text(amount.Amount, amount.CurrencyId)))]
                    : null,
                input.State == SalesRiskInputState.Available ? null : input.ReasonCode,
                visible && input.State == SalesRiskInputState.Available ? proofs : null);
        SalesDraftRiskTotalsV1? Totals(SalesRiskTotals? totals) => totals is null
            ? null
            : new SalesDraftRiskTotalsV1(totals.Currency.CurrencyId,
                visible && totals.GrossRisk is { } gross ? Text(gross.Amount, gross.CurrencyId) : null,
                visible && totals.GrossRiskWithThisOrder is { } total ? Text(total.Amount, total.CurrencyId) : null);

        return new SalesOrderDraftRiskCheckResponse(
            draft.Version.ToString(CultureInfo.InvariantCulture),
            draft.Header.PartyId,
            draft.Header.CompanyAccountId,
            evaluation.Outcome switch
            {
                SalesRiskOutcome.Within => SalesDraftRiskResultsV1.Within,
                SalesRiskOutcome.Over => SalesDraftRiskResultsV1.Over,
                _ => SalesDraftRiskResultsV1.Unavailable,
            },
            [.. evaluation.Reasons.Select(reason => new SalesDraftRiskReasonV1(reason.Component, reason.Code)),
                .. cashNotice is null ? Array.Empty<SalesDraftRiskReasonV1>() : [cashNotice]],
            disclosure,
            Totals(evaluation.InLocalCurrency),
            Totals(evaluation.InLimitCurrency),
            [
                Figure(SalesDraftRiskFigureKindsV1.OpenReceivables, party.OpenReceivablesSource, party.OpenReceivables),
                Figure(SalesDraftRiskFigureKindsV1.ShippedNotInvoiced, SalesDraftRiskSourcesV1.UnbilledShipments, shippedNotInvoiced),
                Figure(SalesDraftRiskFigureKindsV1.ApprovedUnshippedRemainder, SalesDraftRiskSourcesV1.ApprovedOrderRemainders, remainder),
                // SAT-D311: a sub-row of shipped-not-invoiced (already inside it), shown on its own; never added to the totals again.
                Figure(SalesDraftRiskFigureKindsV1.InvoicedAwaitingFinance, SalesDraftRiskSourcesV1.FinalizedInvoices, awaitingFinance),
                // SAT-D492: what the balance component nets off the open receivables (shown on its own; the totals already net it).
                // An owner that does not separate it answers receivables already net: a recorded nothing further to deduct.
                Figure(SalesDraftRiskFigureKindsV1.BalanceDeductions, party.BalanceDeductionsSource ?? party.OpenReceivablesSource,
                    party.BalanceDeductions ?? SalesRiskInput.Available([], null)),
                // SINAN-CEVAP 7545199574 §3: uncollected cheques/notes, out of the balance and added after its floor.
                Figure(SalesDraftRiskFigureKindsV1.DocumentaryRisk, party.DocumentaryRiskSource ?? party.OpenReceivablesSource,
                    party.DocumentaryRisk ?? SalesRiskInput.Available([], null)),
            ],
            Figure(SalesDraftRiskFigureKindsV1.ThisOrder, SalesDraftRiskSourcesV1.ThisOrder, thisOrder),
            Figure(SalesDraftRiskFigureKindsV1.CreditLimit, party.CreditLimitSource, party.CreditLimit),
            Figure(SalesDraftRiskFigureKindsV1.Collateral, party.CollateralSource, party.Collateral, party.CollateralPolicyProofs));
    }

    /// <summary>
    /// EK56 SAT-D284 (<see cref="ISalesOrderRiskOutcomeSource"/>): the same deterministic evaluation as the risk check, read under the
    /// calling command's own permission (the risk exception request's, never <c>sales.drafts.read</c>; SAT-D162). Only the outcome
    /// leaves: no amount is disclosed, and the price read is not asked. A lost authority stays a 401/403; an owner that cannot
    /// answer makes the outcome <c>Unavailable</c>, never <c>Within</c>.
    /// </summary>
    public async Task<SalesRiskOutcome> EvaluateOrderRiskOutcomeAsync(SalesOrderDraft order, string permission,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(order);
        cancellationToken.ThrowIfCancellationRequested();
        var scope = await RequireAsync(permission, cancellationToken);
        if (scope.CompanyId != order.CompanyId)
        {
            throw new SalesDraftServiceException(403, "forbidden");
        }

        var (_, _, _, _, _, _, _, evaluation) = await EvaluateRiskAsync(scope, permission, order, cancellationToken);
        return evaluation.Outcome;
    }

    /// <summary>The inputs and the calculator's evaluation of one order, every owner read fenced on <paramref name="permission"/>.</summary>
    private async Task<(PartyRiskInputs Party, SalesRiskInput Remainder, SalesRiskInput ShippedNotInvoiced, SalesRiskInput AwaitingFinance,
        SalesRiskInput ThisOrder, SalesRiskCurrency? Local, SalesRiskCurrency? LimitCurrency, SalesRiskEvaluation Evaluation)>
        EvaluateRiskAsync(Scope scope, string? permission, SalesOrderDraft draft, CancellationToken cancellationToken)
    {
        // Plan S0 (c): the remainder and the unbilled stage read the delivery owner's definite shipments once per order and share
        // that one answer, so a shipped quantity is subtracted from one stage exactly where it is added to the other.
        var recordedByOrder = new Dictionary<Guid, Dictionary<Guid, (decimal Shipped, decimal Delivered)>>();
        var (remainder, openOrders) = await ApprovedRemainderAsync(scope, permission, draft, recordedByOrder, cancellationToken);
        var (shares, sharesUnread) = await PostedSharesAsync(scope, permission, draft, cancellationToken);
        var invoices = shares is null ? null : await RiskInvoiceScopeAsync(scope, permission, draft, shares, cancellationToken);
        var (party, finance) = await PartyRiskSnapshotAsync(scope, permission, draft, invoices, cancellationToken);
        if (finance is not null && shares is not null && invoices is { Reason: null })
        {
            var fresh = await RiskInvoiceScopeAsync(scope, permission, draft, shares, cancellationToken);
            if (fresh.Reason is not null || fresh.Fingerprint != invoices.Fingerprint)
                invoices = invoices with { Reason = SalesDraftRiskReasonCodesV1.InvoiceRecordUnavailable };
        }
        var (shippedNotInvoiced, awaitingFinance) = await UnbilledShipmentsAsync(scope, permission, draft, openOrders, recordedByOrder,
            shares, sharesUnread, invoices, finance, cancellationToken);
        var thisOrder = await ThisOrderAsync(scope, permission, draft, cancellationToken);

        // SAT-D53: the totals in the company's local currency (TL) and in the credit limit's currency; never the order's.
        var local = await RiskCurrencyAsync(scope, permission, draft, SettingsCurrencyIdentitiesV1.TurkishLira, cancellationToken);
        var limitCurrency = party.CreditLimit is { State: SalesRiskInputState.Available, Amounts: [{ } limitAmount] }
            ? await RiskCurrencyAsync(scope, permission, draft, limitAmount.CurrencyId, cancellationToken)
            : null;
        var rates = await RiskExchangeRatesAsync(scope, permission, limitCurrency,
            [party.OpenReceivables, party.BalanceDeductions ?? SalesRiskInput.Available([], null),
                party.DocumentaryRisk ?? SalesRiskInput.Available([], null), shippedNotInvoiced, remainder, thisOrder], cancellationToken);
        var evaluation = SalesCustomerRiskCalculator.Evaluate(local, limitCurrency, party.OpenReceivables, shippedNotInvoiced,
            remainder, thisOrder, party.CreditLimit, rates, party.BalanceDeductions, party.DocumentaryRisk, party.DocumentaryRiskCovering);
        return (party, remainder, shippedNotInvoiced, awaitingFinance, thisOrder, local, limitCurrency, evaluation);
    }

    /// <summary>
    /// SAT-D53: a risk total's currency with its approved money scale — the order's own snapshot when it is the order's currency,
    /// otherwise the Settings money profile of the Sales order operation for the order's business date (active and in effect).
    /// An owner that cannot answer gives null (that total is then not made), never a default scale; a lost authority stays a 403.
    /// </summary>
    private async Task<SalesRiskCurrency?> RiskCurrencyAsync(Scope scope, string? permission, SalesOrderDraft draft, Guid currencyId,
        CancellationToken cancellationToken)
    {
        if (currencyId == draft.Header.CurrencyId)
        {
            return new SalesRiskCurrency(currencyId, Math.Min(draft.Money.Scale, Money.MaximumScale));
        }

        MoneyProfileSnapshot profile;
        try
        {
            profile = await ReadMoneyProfileAsync(scope, permission, currencyId, draft.Header.BusinessDate,
                cancellationToken);
        }
        catch (SalesDraftServiceException exception) when (exception.Status is not (401 or 403))
        {
            return null;
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or SalesDraftServiceException))
        {
            return null;
        }

        var day = draft.Header.BusinessDate;
        return profile.IsActive && profile.EffectiveFrom <= day && (profile.EffectiveThrough is null || profile.EffectiveThrough >= day)
            ? new SalesRiskCurrency(currencyId, Math.Min(profile.Scale, Money.MaximumScale))
            : null;
    }

    /// <summary>
    /// SAT-D47 / SAT-D200 / SAT-D203 (DEC-FIN-010; SAT-D54/D55/D170): the check day's TCMB rate into TL of every foreign currency
    /// the totals need — each foreign amount's currency and a foreign credit limit's currency — from the Settings rate-day port
    /// for the CHECK day (the server's Europe/Istanbul business day), computed on every check and never frozen (SAT-D172).
    /// The calculator derives TL → foreign (÷) and foreign → foreign (via TL) from them. A rate the port cannot resolve ("kur
    /// bulunamadı/belirlenemedi"), an absent port or a failing one leaves it out, so the amounts needing it stay
    /// <c>exchange_rate_unavailable</c> (SAT-D80 "hesaplanamadı"); a lost authority stays a 403.
    /// </summary>
    private async Task<SalesRiskExchangeRates> RiskExchangeRatesAsync(Scope scope, string? permission, SalesRiskCurrency? limitCurrency,
        IEnumerable<SalesRiskInput> inputs, CancellationToken cancellationToken)
    {
        var local = SettingsCurrencyIdentitiesV1.TurkishLira;
        var rates = new Dictionary<Guid, ExchangeRate>();
        if (exchangeRates is null)
        {
            return new SalesRiskExchangeRates(local, rates);
        }

        var currencies = inputs
            .Where(input => input.State == SalesRiskInputState.Available)
            .SelectMany(input => input.Amounts)
            .Where(amount => amount is not null)
            .Select(amount => amount!.CurrencyId)
            .Append(limitCurrency?.CurrencyId ?? Guid.Empty)
            .Where(currency => currency != local && currency != Guid.Empty)
            .Distinct()
            .ToArray();
        if (currencies.Length == 0)
        {
            return new SalesRiskExchangeRates(local, rates);
        }

        var checkDay = ServerBusinessDay();
        foreach (var currency in currencies)
        {
            ExchangeRateResolutionV1 resolution;
            try
            {
                resolution = await GuardedAsync(scope, permission,
                    () => exchangeRates.ResolveAsync(checkDay, currency, local, cancellationToken), cancellationToken);
            }
            catch (SettingsPrerequisiteException exception) when (exception.Code == ExchangeRateProblemCodesV1.AccessDenied)
            {
                throw new SalesDraftServiceException(403, "forbidden");
            }
            catch (Exception exception) when (exception is not (OperationCanceledException or SalesDraftServiceException))
            {
                continue;
            }

            if (resolution.State == ExchangeRateResolutionStatesV1.Resolved && resolution.SourceCurrencyId == currency
                && resolution.TargetCurrencyId == local && resolution.RateDay == checkDay
                && decimal.TryParse(resolution.SellingRate, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
                && value > 0m)
            {
                rates[currency] = ExchangeRate.Of(currency, local, value);
            }
        }

        return new SalesRiskExchangeRates(local, rates);
    }

    // ---- the customer-finance owner ---------------------------------------------------------------------------------------

    private sealed record PartyRiskInputs(
        SalesRiskInput OpenReceivables, string OpenReceivablesSource,
        SalesRiskInput CreditLimit, string CreditLimitSource,
        SalesRiskInput Collateral, string CollateralSource, IReadOnlyList<SalesPartyRiskPolicyProofV1>? CollateralPolicyProofs = null,
        SalesRiskInput? BalanceDeductions = null, string? BalanceDeductionsSource = null,
        SalesRiskInput? DocumentaryRisk = null, string? DocumentaryRiskSource = null,
        SalesRiskInput? DocumentaryRiskCovering = null);

    private static PartyRiskInputs PartyRiskUnavailable(string reasonCode)
    {
        var unavailable = SalesRiskInput.Unavailable(reasonCode);
        const string source = SalesDraftRiskSourcesV1.PartyRiskOwner;
        return new PartyRiskInputs(unavailable, source, unavailable, source, unavailable, source, null, unavailable, source,
            unavailable, source, null);
    }

    private async Task<PartyRiskInputs> PartyRiskAsync(Scope scope, string? permission, SalesOrderDraft draft, CancellationToken cancellationToken)
    {
        if (partyRisk is null)
        {
            // Not composed (the owner registers the port in its own module): every input unavailable, never an assumed zero.
            return PartyRiskUnavailable(SalesDraftRiskReasonCodesV1.PartyRiskProviderUnavailable);
        }

        SalesPartyRiskReadAnswerV1? answer;
        try
        {
            answer = await GuardedAsync(scope, permission,
                () => partyRisk.ReadPartyRiskAsync(draft.Header.PartyId, draft.Header.CompanyAccountId, cancellationToken),
                cancellationToken);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or SalesDraftServiceException))
        {
            return PartyRiskUnavailable(SalesDraftRiskReasonCodesV1.PartyRiskProviderUnavailable);
        }

        return PartyRiskFromAnswer(scope, draft, answer);
    }

    private static PartyRiskInputs PartyRiskFromAnswer(Scope scope, SalesOrderDraft draft, SalesPartyRiskReadAnswerV1? answer)
    {
        if (answer is null || answer.CompanyId != scope.CompanyId || answer.PartyId != draft.Header.PartyId
            || answer.CompanyAccountId != draft.Header.CompanyAccountId
            || !TryInput(answer.OpenReceivables, out var receivables) || !TryInput(answer.CreditLimit, out var limit)
            || !TryInput(answer.Collateral, out var collateral)
            || !ValidPolicyProofs(answer.Collateral, scope.CompanyId)
            || answer.OpenReceivables.PolicyProofs is not null || answer.CreditLimit.PolicyProofs is not null)
        {
            return PartyRiskUnavailable(SalesDraftRiskReasonCodesV1.PartyRiskAnswerInvalid);
        }

        // SAT-D492: the owner's deductions, validated like the other figures (a malformed one invalidates the whole answer).
        SalesRiskInput? deductions = null;
        if (answer.BalanceDeductions is { } figure)
        {
            if (!TryInput(figure, out var read) || figure.PolicyProofs is not null)
            {
                return PartyRiskUnavailable(SalesDraftRiskReasonCodesV1.PartyRiskAnswerInvalid);
            }

            deductions = read;
        }

        SalesRiskInput? documentary = null;
        if (answer.DocumentaryRisk is { } instruments)
        {
            if (!TryInput(instruments, out var read) || instruments.PolicyProofs is not null)
            {
                return PartyRiskUnavailable(SalesDraftRiskReasonCodesV1.PartyRiskAnswerInvalid);
            }

            documentary = read;
        }

        // P2-f3: the covering part of the documentary risk; only meaningful with it, validated like the other figures.
        SalesRiskInput? covering = null;
        if (answer.DocumentaryRiskCovering is { } coveringFigure)
        {
            if (answer.DocumentaryRisk is null || !TryInput(coveringFigure, out var read) || coveringFigure.PolicyProofs is not null)
            {
                return PartyRiskUnavailable(SalesDraftRiskReasonCodesV1.PartyRiskAnswerInvalid);
            }

            covering = read;
        }

        return new PartyRiskInputs(receivables, answer.OpenReceivables.Source, limit, answer.CreditLimit.Source,
            collateral, answer.Collateral.Source, answer.Collateral.PolicyProofs, deductions, answer.BalanceDeductions?.Source,
            documentary, answer.DocumentaryRisk?.Source, covering);
    }

    private static bool ValidPolicyProofs(SalesPartyRiskFigureV1 figure, Guid companyId)
    {
        if (figure.PolicyProofs is null) return true; // legacy answer without new evidence
        if (figure.State != SalesPartyRiskFigureStateV1.Available || figure.PolicyProofs.Count > 4096) return false;
        var seen = new HashSet<Guid>();
        foreach (var proof in figure.PolicyProofs)
        {
            if (proof is null || proof.CompanyId != companyId || proof.CollateralId == Guid.Empty || !seen.Add(proof.CollateralId)
                || proof.CollateralTypeId == Guid.Empty || !long.TryParse(proof.CollateralRevision, NumberStyles.None, CultureInfo.InvariantCulture, out var revision)
                || revision <= 0 || revision.ToString(CultureInfo.InvariantCulture) != proof.CollateralRevision
                || string.IsNullOrWhiteSpace(proof.TypeVersion) || proof.TypeVersion.Length > 64
                || string.IsNullOrWhiteSpace(proof.SourceVersion) || proof.SourceVersion.Length > 256
                || proof.BusinessDate == DateOnly.MinValue || (proof.BankInstitutionId is null) != (proof.BankSourceVersion is null)
                || proof.BankInstitutionId == Guid.Empty || proof.BankSourceVersion is { } bank && (string.IsNullOrWhiteSpace(bank) || bank.Length > 256)
                || proof.Scope is not ("Company" or "Type" or "TypeBank" or "TypeBankRemainingDays")
                || proof.BankInstitutionId is null && proof.Scope is "TypeBank" or "TypeBankRemainingDays"
                || !CollateralTypeRulesV1.TryRate(proof.RatePercent, out var canonical) || canonical != proof.RatePercent) return false;
        }
        return true;
    }

    /// <summary>One owner figure as a calculator input; false for a malformed figure (no source name, no amount list, a null amount).</summary>
    private static bool TryInput(SalesPartyRiskFigureV1? figure, out SalesRiskInput input)
    {
        input = null!;
        if (figure is null || string.IsNullOrWhiteSpace(figure.Source) || figure.Amounts is null || figure.Amounts.Any(amount => amount is null))
        {
            return false;
        }

        input = figure.State switch
        {
            SalesPartyRiskFigureStateV1.Available => SalesRiskInput.Available(
                [.. figure.Amounts.Select(amount => new SalesRiskAmount(amount.CurrencyId, amount.Amount))],
                figure.IncludesTax switch
                {
                    true => SalesRiskTaxBasis.IncludingTax,
                    false => SalesRiskTaxBasis.ExcludingTax,
                    null => null,
                }),
            SalesPartyRiskFigureStateV1.NoSource => SalesRiskInput.NoSource(figure.ReasonCode ?? SalesRiskReasonCodes.NoSource),
            _ => SalesRiskInput.Unavailable(figure.ReasonCode ?? SalesRiskReasonCodes.Unavailable),
        };
        return true;
    }

    // ---- the approved, not yet shipped remainder ------------------------------------------------------------------------

    /// <summary>One line of an order's approved commitment: its identity, unit, approved quantity and commercial fields.</summary>
    /// <param name="KilogramsPerPiece">
    /// SAT-D541 (a) / ASSUMPTION-SATD541-1: a piece line priced per kilogram carries the kg/piece pinned for the revision it is valued
    /// on; its remainder is valued as the remaining pieces × that figure × the kg price ("tahmini"). Null otherwise.
    /// </param>
    private sealed record RiskBasisLine(Guid LineId, Guid OrderUnitId, decimal Quantity, CommercialDraftFields Commercial,
        SalesLineTaxSnapshot? Tax, decimal? KilogramsPerPiece = null);

    /// <summary>SAT-D541 (a): the kg/piece of a kg-priced piece line pinned at or before <paramref name="revision"/>, else null.</summary>
    private static decimal? KilogramsPerPiece(SalesOrderDraft order, Guid lineId, Guid orderUnitId, CommercialDraftFields commercial, int revision)
    {
        var kilogram = GoymenERP.Modules.Settings.Application.Contracts.V1.SettingsUnitIdentitiesV1.Kilogram;
        if (commercial.UnitPrice is null || commercial.PriceUnitId != kilogram || orderUnitId == kilogram) return null;
        return order.KilogramsPerUnitSnapshots.Where(item => item.LineId == lineId && item.UnitId == orderUnitId && item.Revision <= revision)
            .OrderByDescending(item => item.Revision).FirstOrDefault()?.KilogramsPerUnit;
    }

    /// <summary>
    /// The approved, not yet shipped remainder and the customer's open approved orders it was measured on (null when there are more
    /// than one read takes). Every delivery answer read here is kept in <paramref name="recordedByOrder"/> for the unbilled stage.
    /// </summary>
    private async Task<(SalesRiskInput Remainder, IReadOnlyList<SalesOrderDraft>? Orders)> ApprovedRemainderAsync(Scope scope,
        string? permission, SalesOrderDraft draft, Dictionary<Guid, Dictionary<Guid, (decimal Shipped, decimal Delivered)>> recordedByOrder,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<SalesOrderDraft> orders;
        try
        {
            orders = await GuardedAsync(scope, permission,
                () => store.ListOpenApprovedOrdersAsync(draft.Header.PartyId, draft.Header.CompanyAccountId, MaximumRiskOrders + 1,
                    cancellationToken),
                cancellationToken);
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }

        if (orders.Count > MaximumRiskOrders)
        {
            return (SalesRiskInput.Unavailable(SalesDraftRiskReasonCodesV1.OrderReadBoundExceeded), null);
        }

        return (await RemainderOfAsync(scope, permission, draft, orders, recordedByOrder, cancellationToken), orders);
    }

    private async Task<SalesRiskInput> RemainderOfAsync(Scope scope, string? permission, SalesOrderDraft draft,
        IReadOnlyList<SalesOrderDraft> orders, Dictionary<Guid, Dictionary<Guid, (decimal Shipped, decimal Delivered)>> recordedByOrder,
        CancellationToken cancellationToken)
    {
        var bases = new List<(SalesOrderDraft Order, RiskOrderBasis Basis)>(orders.Count);
        foreach (var order in orders)
        {
            if (order.CompanyId != scope.CompanyId || order.Header.PartyId != draft.Header.PartyId
                || order.Header.CompanyAccountId != draft.Header.CompanyAccountId || order.State != SalesDraftState.Draft)
            {
                // The store answers only this customer's open orders of this company; anything else is a broken read.
                return SalesRiskInput.Unavailable(SalesDraftRiskReasonCodesV1.OrderBasisUnreadable);
            }

            if (RiskBasis(order) is not { } basis)
            {
                return SalesRiskInput.Unavailable(SalesDraftRiskReasonCodesV1.OrderBasisUnreadable);
            }

            var (recorded, unread) = await RecordedForRiskAsync(scope, permission, order, cancellationToken);
            if (recorded is null)
            {
                return SalesRiskInput.Unavailable(unread!);
            }

            // The definite shipments are still read: the unbilled stage counts them (plan S0 (c)).
            recordedByOrder[order.Id] = recorded;
            if (order.CashConversion is not null)
            {
                // SAT-D538: a credit order converted to cash — its not yet shipped part does not fill the credit limit (it ships
                // only against cash); what it already shipped stays in the unbilled stage and the receivables.
                continue;
            }

            bases.Add((order, basis));
        }

        var amounts = new List<SalesRiskAmount>();
        if (bases.Count == 0)
        {
            return SalesRiskInput.Available(amounts, SalesRiskTaxBasis.IncludingTax);
        }

        // SAT-D406 (1) / SAT-D367: the remainder is the shipment plan — per line the quantity on issued, not yet shipped loading
        // instructions (draft and cancelled ones do not count), read once for every open approved order; it replaces SAT-D351's
        // approved − definitely shipped. A plan that cannot be read is "Unavailable", never zero.
        var (planned, planUnread) = await PlannedForRiskAsync(scope, permission, orders, cancellationToken);
        if (planned is null)
        {
            return SalesRiskInput.Unavailable(planUnread!);
        }

        foreach (var (order, basis) in bases)
        {
            var orderPlan = planned.GetValueOrDefault(order.Id) ?? new Dictionary<Guid, (Guid UnitId, decimal Quantity)>();
            if (PlannedQuantities(basis, orderPlan) is not { } quantities)
            {
                return SalesRiskInput.Unavailable(basis.Reason!);
            }

            if (PlanRemains(basis, quantities) is not { } remains)
            {
                return SalesRiskInput.Unavailable(basis.Reason!);
            }

            if (!remains)
            {
                continue;
            }

            // SAT-D46 / SAT-D183: what remains enters as the payable amount (VAT included, withheld VAT deducted), from the one
            // totals calculator with the basis lines' own tax snapshots — never the VAT-excluded net; a line without a usable tax
            // makes the remainder unavailable.
            if (QuantityPayable(basis, quantities) is not { } payable)
            {
                return SalesRiskInput.Unavailable(basis.Reason!);
            }

            if (payable.Amount > 0m)
            {
                amounts.Add(payable);
            }
        }

        return SalesRiskInput.Available(amounts, SalesRiskTaxBasis.IncludingTax);
    }

    /// <summary>
    /// DEC-FIN-007 second stage (plan S0, SAT-D311): the shipped, not yet invoiced amount of the customer and its finalized,
    /// not-Finance-processed sub-row. Both answers are the same fail-closed state whenever the stage cannot be made whole.
    /// </summary>
    private async Task<(SalesRiskInput ShippedNotInvoiced, SalesRiskInput AwaitingFinance)> UnbilledShipmentsAsync(Scope scope,
        string? permission, SalesOrderDraft draft, IReadOnlyList<SalesOrderDraft>? openOrders,
        Dictionary<Guid, Dictionary<Guid, (decimal Shipped, decimal Delivered)>> recordedByOrder,
        IReadOnlyList<SalesInvoiceableShipmentV1>? shares, string? sharesUnread, RiskInvoiceScope? invoices,
        SalesPartyRiskReadAnswerV2? finance, CancellationToken cancellationToken)
    {
        static (SalesRiskInput, SalesRiskInput) Both(string reasonCode) =>
            (SalesRiskInput.Unavailable(reasonCode), SalesRiskInput.Unavailable(reasonCode));

        if (shares is null)
        {
            return Both(sharesUnread!);
        }

        if (openOrders is null)
        {
            // The open orders could not all be read: their definite shipments are not known either.
            return Both(SalesDraftRiskReasonCodesV1.OrderReadBoundExceeded);
        }

        if (invoices is null || invoices.Reason is not null)
            return Both(invoices?.Reason ?? SalesDraftRiskReasonCodesV1.InvoiceRecordUnavailable);
        if (invoices.Memberships.Count > 0 && (finance is null
            || finance.ProcessedSalesInvoices.State != SalesPartyRiskProcessedSetStateV2.Available))
            return Both(SalesDraftRiskReasonCodesV1.FinanceProcessedSetUnavailable);
        var processedInvoices = finance?.ProcessedSalesInvoices.ProcessedSalesInvoiceIds.ToHashSet() ?? [];
        var processedShares = invoices.Memberships.Where(row => processedInvoices.Contains(row.InvoiceId))
            .Select(row => row.ShipmentId).ToHashSet();
        var awaitingShares = invoices.Memberships.Where(row => !row.Cancelled && !processedShares.Contains(row.ShipmentId)
                && !processedInvoices.Contains(row.InvoiceId)).Select(row => row.ShipmentId).ToHashSet();

        // Every order with something to count: the open approved ones (their definite shipments, plan S0 (c)) and the order of
        // every posted share (a fully shipped or closed order still waits for its invoice).
        var orders = openOrders.ToDictionary(order => order.Id);
        var extra = shares.Select(share => share.SalesOrderId).Where(id => !orders.ContainsKey(id)).Distinct().ToArray();
        if (orders.Count + extra.Length > MaximumRiskOrders)
        {
            return Both(SalesDraftRiskReasonCodesV1.ShipmentReadBoundExceeded);
        }

        foreach (var orderId in extra)
        {
            SalesOrderDraft? order;
            try
            {
                order = await GuardedAsync(scope, permission, () => store.FindDraftAsync(orderId, cancellationToken), cancellationToken);
            }
            catch (SalesDraftStoreException exception)
            {
                throw Store(exception);
            }

            if (order is null)
            {
                return Both(SalesDraftRiskReasonCodesV1.OrderBasisUnreadable);
            }

            orders[orderId] = order;
        }

        var sharedByLine = shares
            .GroupBy(share => (share.SalesOrderId, share.SalesOrderLineId))
            .ToDictionary(group => group.Key, group => group.ToArray());
        var amounts = new List<SalesRiskAmount>();
        var awaitingAmounts = new List<SalesRiskAmount>();
        foreach (var order in orders.Values)
        {
            if (order.CompanyId != scope.CompanyId || order.Header.PartyId != draft.Header.PartyId
                || order.Header.CompanyAccountId != draft.Header.CompanyAccountId)
            {
                return Both(SalesDraftRiskReasonCodesV1.OrderBasisUnreadable);
            }

            if (!recordedByOrder.TryGetValue(order.Id, out var recorded))
            {
                var (read, unread) = await RecordedForRiskAsync(scope, permission, order, cancellationToken);
                if (read is null)
                {
                    return Both(unread!);
                }

                recorded = read;
                recordedByOrder[order.Id] = recorded;
            }

            var lines = order.Lines.ToDictionary(line => line.Id);
            var unbilled = new Dictionary<Guid, decimal>();
            var awaiting = new Dictionary<Guid, decimal>();
            foreach (var ((orderId, lineId), lineShares) in sharedByLine)
            {
                if (orderId != order.Id)
                {
                    continue;
                }

                if (!lines.TryGetValue(lineId, out var line) || lineShares.Any(share => share.UnitId != line.OrderUnit.UnitId))
                {
                    // A share of a line the order does not have, or in another unit than the line's order unit.
                    return Both(SalesDraftRiskReasonCodesV1.ShipmentAnswerInvalid);
                }

                var shipped = recorded.TryGetValue(lineId, out var entry) ? entry.Shipped : 0m;
                if (lineShares.Sum(share => share.Quantity) > shipped)
                {
                    // More on approved dispatch notes than the delivery owner's definite shipments: the two facts disagree.
                    return Both(SalesDraftRiskReasonCodesV1.ShipmentFactsInconsistent);
                }
            }

            foreach (var (lineId, entry) in recorded)
            {
                var lineShares = sharedByLine.TryGetValue((order.Id, lineId), out var posted) ? posted : [];
                var removed = lineShares.Where(row => processedShares.Contains(row.ShipmentId)).Sum(row => row.Quantity);
                var waiting = lineShares.Where(row => awaitingShares.Contains(row.ShipmentId)).Sum(row => row.Quantity);
                if (removed > entry.Shipped || waiting > entry.Shipped - removed)
                    return Both(SalesDraftRiskReasonCodesV1.ShipmentFactsInconsistent);
                if (entry.Shipped > removed) unbilled[lineId] = entry.Shipped - removed;
                if (waiting > 0m) awaiting[lineId] = waiting;
            }

            if (unbilled.Count == 0)
            {
                continue;
            }

            if (RiskBasis(order) is not { } basis)
            {
                return Both(SalesDraftRiskReasonCodesV1.OrderBasisUnreadable);
            }

            if (QuantityPayable(basis, unbilled) is not { } payable)
            {
                return Both(basis.Reason!);
            }

            if (payable.Amount > 0m) amounts.Add(payable);
            if (awaiting.Count > 0)
            {
                if (QuantityPayable(basis, awaiting) is not { } waitingAmount) return Both(basis.Reason!);
                if (waitingAmount.Amount > 0m) awaitingAmounts.Add(waitingAmount);
            }
        }

        return (SalesRiskInput.Available(amounts, SalesRiskTaxBasis.IncludingTax),
            SalesRiskInput.Available(awaitingAmounts, SalesRiskTaxBasis.IncludingTax));
    }

    /// <summary>
    /// The Logistics owner's posted shipment shares of the order's customer (its company account, this party only); null with
    /// the reason when it cannot say — not composed, failing, malformed or more than one read takes. A refusal is a 403.
    /// </summary>
    private async Task<(IReadOnlyList<SalesInvoiceableShipmentV1>? Shares, string? Reason)> PostedSharesAsync(Scope scope,
        string? permission, SalesOrderDraft draft, CancellationToken cancellationToken)
    {
        if (postedShares is null)
        {
            return (null, SalesDraftRiskReasonCodesV1.ShipmentProviderUnavailable);
        }

        SalesInvoiceableShipmentAnswerV1? answer;
        try
        {
            answer = await GuardedAsync(scope, permission,
                () => postedShares.ReadInvoiceableShipmentsAsync(
                    new SalesInvoiceableShipmentQueryV1(draft.Header.CompanyAccountId, MaximumRiskShares), cancellationToken),
                cancellationToken);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or SalesDraftServiceException))
        {
            return (null, SalesDraftRiskReasonCodesV1.ShipmentProviderUnavailable);
        }

        if (answer?.Outcome == SalesDispatchReadOutcomeV1.Denied)
        {
            throw new SalesDraftServiceException(403, "forbidden");
        }

        if (answer is null || answer.Outcome != SalesDispatchReadOutcomeV1.Found)
        {
            return (null, SalesDraftRiskReasonCodesV1.ShipmentProviderUnavailable);
        }

        if (answer.CompanyId != scope.CompanyId || answer.Shares is null
            || answer.InvoicedState != SalesInvoicedStateSourceV1.NoSource)
        {
            return (null, SalesDraftRiskReasonCodesV1.ShipmentAnswerInvalid);
        }

        if (answer.HasMore || answer.Shares.Count > MaximumRiskShares)
        {
            // More shares than one read takes: never a smaller sum.
            return (null, SalesDraftRiskReasonCodesV1.ShipmentReadBoundExceeded);
        }

        var seen = new HashSet<Guid>();
        var shares = new List<SalesInvoiceableShipmentV1>(answer.Shares.Count);
        foreach (var share in answer.Shares)
        {
            if (share is null || share.CompanyAccountId != draft.Header.CompanyAccountId || share.CustomerPartyId == Guid.Empty
                || share.ShipmentId == Guid.Empty || share.SalesOrderId == Guid.Empty || share.SalesOrderLineId == Guid.Empty
                || share.DispatchNoteId == Guid.Empty || share.UnitId == Guid.Empty || share.Quantity <= 0m
                || string.IsNullOrWhiteSpace(share.SystemNumber) || share.NoteLineNo < 1 || !seen.Add(share.ShipmentId))
            {
                return (null, SalesDraftRiskReasonCodesV1.ShipmentAnswerInvalid);
            }

            // One company account can carry more than one customer: only this customer's shares are its risk.
            if (share.CustomerPartyId == draft.Header.PartyId)
            {
                shares.Add(share);
            }
        }

        return (shares, null);
    }

    /// <summary>
    /// What the delivery owner recorded as shipped / delivered per line of <paramref name="order"/>; null with the reason when it
    /// cannot say (not composed, failing or malformed) — never "nothing shipped".
    /// </summary>
    private async Task<(Dictionary<Guid, (decimal Shipped, decimal Delivered)>? Recorded, string? Reason)> RecordedForRiskAsync(Scope scope,
        string? permission, SalesOrderDraft order, CancellationToken cancellationToken)
    {
        if (deliveries is null)
        {
            return (null, SalesDraftRiskReasonCodesV1.DeliveryProviderUnavailable);
        }

        SalesOrderDeliveryReadAnswerV1? answer;
        try
        {
            answer = await GuardedAsync(scope, permission,
                () => deliveries.ReadOrderDeliveriesAsync(order.Id, cancellationToken), cancellationToken);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or SalesDraftServiceException))
        {
            return (null, SalesDraftRiskReasonCodesV1.DeliveryProviderUnavailable);
        }

        try
        {
            return (RecordedDeliveries(scope, order, answer), null);
        }
        catch (SalesDraftServiceException)
        {
            return (null, SalesDraftRiskReasonCodesV1.DeliveryAnswerInvalid);
        }
    }

    /// <summary>
    /// SAT-D406 / SAT-D367: the shipment plan of every given order — per order and line, the unit and the open (issued, not yet
    /// shipped) instruction quantity — read through the plan owner's port in pages of at most
    /// <see cref="SalesOrderPlannedQuantityContractV1.MaximumOrderIds"/> orders, asking again while an answer leaves orders
    /// unanswered. An answered order without a line has nothing planned. Null with the reason when the owner is not composed,
    /// fails or refuses (<c>plan_provider_unavailable</c>), or answers anything it was not asked, a line twice, another company or
    /// a non-positive quantity, or makes no progress (<c>plan_answer_invalid</c>).
    /// </summary>
    private async Task<(Dictionary<Guid, Dictionary<Guid, (Guid UnitId, decimal Quantity)>>? Planned, string? Reason)> PlannedForRiskAsync(
        Scope scope, string? permission, IReadOnlyList<SalesOrderDraft> orders, CancellationToken cancellationToken)
    {
        if (plannedQuantities is null)
        {
            return (null, SalesDraftRiskReasonCodesV1.PlanProviderUnavailable);
        }

        var planned = new Dictionary<Guid, Dictionary<Guid, (Guid UnitId, decimal Quantity)>>();
        var ids = orders.Select(order => order.Id).Distinct().ToArray();
        foreach (var chunk in ids.Chunk(SalesOrderPlannedQuantityContractV1.MaximumOrderIds))
        {
            var pending = new HashSet<Guid>(chunk);
            while (pending.Count > 0)
            {
                Guid[] asked = [.. pending];
                SalesOrderPlannedQuantityReadV1? answer;
                try
                {
                    answer = await GuardedAsync(scope, permission,
                        () => plannedQuantities.ReadOpenInstructionQuantitiesAsync(scope.CompanyId, asked, cancellationToken),
                        cancellationToken);
                }
                catch (Exception exception) when (exception is not (OperationCanceledException or SalesDraftServiceException))
                {
                    return (null, SalesDraftRiskReasonCodesV1.PlanProviderUnavailable);
                }

                if (answer is null || answer.Outcome != SalesOrderPlannedQuantityOutcomeV1.Found)
                {
                    return (null, SalesDraftRiskReasonCodesV1.PlanProviderUnavailable);
                }

                if (answer.CompanyId != scope.CompanyId || answer.Lines is null || answer.AnsweredOrderIds is null)
                {
                    return (null, SalesDraftRiskReasonCodesV1.PlanAnswerInvalid);
                }

                var answered = new HashSet<Guid>();
                foreach (var orderId in answer.AnsweredOrderIds)
                {
                    if (!pending.Contains(orderId) || !answered.Add(orderId))
                    {
                        return (null, SalesDraftRiskReasonCodesV1.PlanAnswerInvalid);
                    }
                }

                if (answered.Count == 0 || (!answer.HasMore && answered.Count != pending.Count))
                {
                    // No progress, or a final answer that leaves an asked order out: a missing line would read as zero.
                    return (null, SalesDraftRiskReasonCodesV1.PlanAnswerInvalid);
                }

                foreach (var orderId in answered)
                {
                    planned[orderId] = new Dictionary<Guid, (Guid UnitId, decimal Quantity)>();
                }

                foreach (var line in answer.Lines)
                {
                    if (line is null || !answered.Contains(line.OrderId) || line.OpenInstructionQuantity <= 0m
                        || !planned[line.OrderId].TryAdd(line.OrderLineId, (line.UnitId, line.OpenInstructionQuantity)))
                    {
                        return (null, SalesDraftRiskReasonCodesV1.PlanAnswerInvalid);
                    }
                }

                pending.ExceptWith(answered);
            }
        }

        return (planned, null);
    }

    /// <summary>
    /// SAT-D406: the order's planned quantity per basis line, in the line's order unit. A planned line in another unit than its
    /// basis line is <c>plan_answer_invalid</c> (no conversion); a planned line the basis does not have is
    /// <c>order_basis_unreadable</c> (no approved price). Null with the reason set on refusal.
    /// </summary>
    private static Dictionary<Guid, decimal>? PlannedQuantities(RiskOrderBasis basis,
        IReadOnlyDictionary<Guid, (Guid UnitId, decimal Quantity)> plan)
    {
        var lines = basis.Lines.ToDictionary(line => line.LineId);
        var quantities = new Dictionary<Guid, decimal>();
        foreach (var (lineId, (unitId, quantity)) in plan)
        {
            if (!lines.TryGetValue(lineId, out var line))
            {
                basis.Reason = SalesDraftRiskReasonCodesV1.OrderBasisUnreadable;
                return null;
            }

            if (line.OrderUnitId != unitId)
            {
                basis.Reason = SalesDraftRiskReasonCodesV1.PlanAnswerInvalid;
                return null;
            }

            quantities[lineId] = quantity;
        }

        return quantities;
    }

    /// <summary>
    /// Whether anything of the order is planned (a positive planned quantity); a planned line must be priced in its order unit, or the
    /// order's remainder cannot be valued at all. Null with the reason set on refusal.
    /// </summary>
    private static bool? PlanRemains(RiskOrderBasis basis, IReadOnlyDictionary<Guid, decimal> quantities)
    {
        var remains = false;
        foreach (var line in basis.Lines)
        {
            if (!quantities.TryGetValue(line.LineId, out var quantity) || quantity <= 0m)
            {
                continue;
            }

            if (line.Commercial.UnitPrice is null)
            {
                basis.Reason = SalesDraftRiskReasonCodesV1.OrderLineUnpriced;
                return null;
            }

            // SAT-D541 (a): a kg-priced piece line is valued on its pinned kg/piece; without one (or any other unit pair) it is not.
            if (line.Commercial.PriceUnitId != line.OrderUnitId && line.KilogramsPerPiece is null)
            {
                basis.Reason = SalesDraftRiskReasonCodesV1.PriceUnitConversionUnavailable;
                return null;
            }

            remains = true;
        }

        return remains;
    }

    /// <summary>
    /// SAT-D46 / SAT-D183: the PAYABLE amount (VAT included, the withheld VAT deducted — what the customer owes us) of what of
    /// <paramref name="basis"/> is left to ship — each line's approved
    /// quantity − shipped, above zero — from <see cref="SalesOrderTotalsCalculator.CalculateWithLineTax(IReadOnlyList{SalesTotalsLineInput}, Guid, int)"/>
    /// with each basis line's own tax snapshot, in the basis' currency at its money scale. Null with the reason set when it cannot be
    /// computed: an unpriced line, a price in another unit, a line without a usable tax (<c>vat_inclusive_amount_unavailable</c>) or
    /// an amount beyond the exact range.
    /// </summary>
    private static SalesRiskAmount? RemainingPayable(RiskOrderBasis basis, IReadOnlyDictionary<Guid, (decimal Shipped, decimal Delivered)> recorded)
    {
        var quantities = new Dictionary<Guid, decimal>();
        foreach (var line in basis.Lines)
        {
            var shipped = recorded.TryGetValue(line.LineId, out var entry) ? entry.Shipped : 0m;
            if (line.Quantity > shipped)
            {
                quantities[line.LineId] = line.Quantity - shipped;
            }
        }

        return QuantityPayable(basis, quantities);
    }

    /// <summary>
    /// SAT-D46 / SAT-D183: the PAYABLE amount of the given quantity per basis line (in the line's order unit, at the basis' approved
    /// commercial fields and tax snapshot), from the one totals calculator in the basis' currency at its money scale. Null with
    /// the reason set when it cannot be computed — a quantity for a line the basis does not have included (never dropped).
    /// </summary>
    private static SalesRiskAmount? QuantityPayable(RiskOrderBasis basis, IReadOnlyDictionary<Guid, decimal> quantities)
    {
        var inputs = new List<SalesTotalsLineInput>(basis.Lines.Count);
        var taken = 0;
        foreach (var line in basis.Lines)
        {
            if (quantities.TryGetValue(line.LineId, out var quantity))
            {
                taken++;
                if (quantity > 0m)
                {
                    // SAT-D541 (a) / ASSUMPTION-SATD541-1: the remaining pieces of a kg-priced line are valued on their estimated kg.
                    var kilograms = line.Commercial.PriceUnitId != line.OrderUnitId
                        ? SalesKilogramPricedPiece.EstimatedKilograms(quantity, line.KilogramsPerPiece) : null;
                    inputs.Add(new SalesTotalsLineInput(line.LineId, inputs.Count + 1, line.OrderUnitId, quantity, line.Commercial, line.Tax,
                        kilograms, PriceQuantityIsEstimate: kilograms is not null));
                }
            }
        }

        if (taken != quantities.Count)
        {
            // A quantity of a line outside the approved basis has no approved price: no amount, never a smaller one.
            basis.Reason = SalesDraftRiskReasonCodesV1.OrderBasisUnreadable;
            return null;
        }

        if (inputs.Count == 0)
        {
            return new SalesRiskAmount(basis.CurrencyId, 0m);
        }

        SalesOrderTotals totals;
        try
        {
            totals = SalesOrderTotalsCalculator.CalculateWithLineTax(inputs, basis.CurrencyId, Math.Min(basis.MoneyScale, Money.MaximumScale));
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException or OverflowException or SalesRuleException)
        {
            basis.Reason = SalesDraftRiskReasonCodesV1.OrderBasisUnreadable;
            return null;
        }

        var document = totals.Document;
        if (document.State != SalesDocumentTotalState.Computed)
        {
            // An amount beyond the exact decimal range is no amount (never a truncated one): the calculator's amount_invalid.
            basis.Reason = document.UnpricedLineCount > 0 ? SalesDraftRiskReasonCodesV1.OrderLineUnpriced
                : document.PriceUnitNotOrderUnitLineCount > 0 ? SalesDraftRiskReasonCodesV1.PriceUnitConversionUnavailable
                : document.State == SalesDocumentTotalState.AmountOutOfRange || document.AmountOutOfRangeLineCount > 0
                    ? SalesRiskReasonCodes.AmountInvalid
                    : SalesDraftRiskReasonCodesV1.OrderBasisUnreadable;
            return null;
        }

        if (document.TaxState != SalesTaxState.Computed || document.PayableAmount is not { } payable)
        {
            basis.Reason = SalesDraftRiskReasonCodesV1.VatInclusiveAmountUnavailable;
            return null;
        }

        // SAT-D183 (EK26): the amount the customer pays US — VAT included, the withheld VAT deducted (e.g. 100.000 + %20 with 5/10
        // → 110.000); without withholding it is the gross (SAT-D46 unchanged).
        return new SalesRiskAmount(basis.CurrencyId, payable.Amount);
    }

    /// <summary>
    /// SAT-D48: this order as far as it is not already in the approved remainder. Cancelled or closed: nothing. Current revision
    /// approved: already in the remainder. Never approved: its whole VAT-included total (SAT-D46). A revision of an approved order
    /// awaiting re-approval: its new VAT-included remaining amount REPLACES the old approved remainder already counted, so only the
    /// difference is added (DEC-FIN-007, no double count); a revision that lowers the amount adds nothing (the gross risk is never
    /// reduced by an amount not yet approved — fail-safe). Every amount is the one calculator's with the lines' own tax snapshots
    /// (MOD-03 → Sales); a line without a usable tax makes it unavailable (<c>vat_inclusive_amount_unavailable</c>).
    /// </summary>
    private async Task<SalesRiskInput> ThisOrderAsync(Scope scope, string? permission, SalesOrderDraft draft, CancellationToken cancellationToken)
    {
        if (draft.State != SalesDraftState.Draft || draft.ApprovalState == InternalApprovalState.Approved
            // SAT-D538: a converted order's not yet shipped part ships only against cash; a revision of it adds nothing either.
            || draft.CashConversion is not null)
        {
            return SalesRiskInput.Available([], SalesRiskTaxBasis.IncludingTax);
        }

        var current = CurrentBasis(draft);
        if (draft.ArchivedRevisions.Count == 0)
        {
            // Never approved: nothing of it shipped (the line port refused it), so the whole order is what it adds.
            return RemainingPayable(current, new Dictionary<Guid, (decimal Shipped, decimal Delivered)>()) is { } whole
                ? SalesRiskInput.Available(whole.Amount > 0m ? [whole] : [], SalesRiskTaxBasis.IncludingTax)
                : SalesRiskInput.Unavailable(current.Reason!);
        }

        if (RiskBasis(draft) is not { } approved)
        {
            return SalesRiskInput.Unavailable(SalesDraftRiskReasonCodesV1.OrderBasisUnreadable);
        }

        var (recorded, unread) = await RecordedForRiskAsync(scope, permission, draft, cancellationToken);
        if (recorded is null)
        {
            return SalesRiskInput.Unavailable(unread!);
        }

        if (RemainingPayable(current, recorded) is not { } revised)
        {
            return SalesRiskInput.Unavailable(current.Reason!);
        }

        if (RemainingPayable(approved, recorded) is not { } counted)
        {
            return SalesRiskInput.Unavailable(approved.Reason!);
        }

        if (revised.CurrencyId != counted.CurrencyId)
        {
            // A currency revision awaiting approval: the two amounts are not comparable without a rate (SAT-D47).
            return SalesRiskInput.Unavailable(SalesRiskReasonCodes.ExchangeRateUnavailable);
        }

        var added = revised.Amount - counted.Amount;
        return SalesRiskInput.Available(added > 0m ? [new SalesRiskAmount(revised.CurrencyId, added)] : [], SalesRiskTaxBasis.IncludingTax);
    }

    /// <summary>The order's CURRENT lines as a basis (its current currency and money scale).</summary>
    private static RiskOrderBasis CurrentBasis(SalesOrderDraft order) =>
        new([.. order.Lines.Select(line => new RiskBasisLine(line.Id, line.OrderUnit.UnitId, line.Quantity.Value, line.Commercial, line.Tax,
            KilogramsPerPiece(order, line.Id, line.OrderUnit.UnitId, line.Commercial, order.Revision)))],
            order.Header.CurrencyId, order.Money.Scale);

    /// <summary>
    /// The approved commitment's lines with the currency and money scale they are valued in; <see cref="Reason"/> is set by
    /// <see cref="PlannedQuantities"/> / <see cref="PlanRemains"/> / <see cref="QuantityPayable"/> on refusal.
    /// </summary>
    private sealed class RiskOrderBasis(IReadOnlyList<RiskBasisLine> lines, Guid currencyId, int moneyScale)
    {
        public IReadOnlyList<RiskBasisLine> Lines { get; } = lines;
        public Guid CurrencyId { get; } = currencyId;
        public int MoneyScale { get; } = moneyScale;
        public string? Reason { get; set; }
    }

    /// <summary>
    /// SAT-D115 / SAT-D166 (EK23) "kabul edilen son revizyona göre": when the customer rejected the last approved
    /// revision, the revision the customer last ACCEPTED — the commitment that ships and is invoiced; the rejected revision is
    /// no commitment (a revision still awaiting the acceptance is, SAT-D50). Else the current lines while the current revision is
    /// approved; else (a revision awaiting re-approval) the LAST APPROVED revision's lines, never the unapproved ones. Null
    /// (fail-closed) when an archived quantity is not exact text or an archived line that still exists is in another unit now.
    /// </summary>
    private static RiskOrderBasis? RiskBasis(SalesOrderDraft order)
    {
        if (order.CustomerAcceptedFallback is { } accepted)
        {
            // K3-REVIEW-B round 2 P3-2 (fail-closed): an accepted revision under another customer or currency than the header is
            // not this customer's commitment in this currency (the order ships nothing then) — never counted under the header.
            return SalesOrderDraft.HeaderDiffersFrom(order.Header, accepted) ? null : ArchivedBasis(order, accepted);
        }

        if (order.ApprovalState == InternalApprovalState.Approved)
        {
            return CurrentBasis(order);
        }

        return order.ArchivedRevisions.Count == 0 ? null : ArchivedBasis(order, order.ArchivedRevisions[^1]);
    }

    /// <summary>An archived approved revision's lines, with the same exact-text and unit checks for every archived basis.</summary>
    private static RiskOrderBasis? ArchivedBasis(SalesOrderDraft order, ApprovedRevisionSnapshot approved)
    {
        var current = order.Lines.ToDictionary(line => line.Id);
        var lines = new List<RiskBasisLine>(approved.Lines.Count);
        foreach (var line in approved.Lines)
        {
            if (!SalesLinePriceCalculator.TryParseExact(line.QuantityText, out var quantity) || quantity < 0m
                || (current.TryGetValue(line.LineId, out var now) && now.OrderUnit.UnitId != line.OrderUnitId))
            {
                return null;
            }

            // MOD-03 → Sales: the archived line's tax as it was approved (SAT-D115/D166: the accepted revision's own tax).
            lines.Add(new RiskBasisLine(line.LineId, line.OrderUnitId, quantity, line.Commercial, line.Tax,
                KilogramsPerPiece(order, line.LineId, line.OrderUnitId, line.Commercial, approved.Revision)));
        }

        // The archived revision is valued in the currency and money scale it was approved with.
        return new RiskOrderBasis(lines, approved.Header?.CurrencyId ?? order.Header.CurrencyId, approved.MoneyScale);
    }

    // ---- wire helpers -----------------------------------------------------------------------------------------------------

    private static string FigureState(SalesRiskInputState state) => state switch
    {
        SalesRiskInputState.Available => SalesDraftRiskFigureStatesV1.Available,
        SalesRiskInputState.NoSource => SalesDraftRiskFigureStatesV1.NoSource,
        _ => SalesDraftRiskFigureStatesV1.Unavailable,
    };

    /// <summary>
    /// Exact invariant text: padded to the currency's approved money scale ("1250.00") when that scale is known here and the amount
    /// fits it; otherwise the exact value with no trailing zeros (an unknown currency's scale is not this read's to choose).
    /// </summary>
    private static string AmountText(decimal amount, int? scale) =>
        scale is { } known && Money.FitsScale(amount, known)
            ? amount.ToString("F" + known.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)
            : SalesLinePriceCalculator.Format(amount);
}
