using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.WorkInbox;

namespace GoymenERP.Api.IntegrationTests;

// Extend the existing real-provider fixture; no second SQL lifecycle, owner double or Work formatter.
public sealed partial class FinanceCreditAccountSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Noncash_Work_queue_and_selected_owner_read_preserve_full_carrier_and_actual_bank_rules()
    {
        await using var run = await Run.StartAsync(); var (account, bank) = await NonCashActualSetup(run);
        var original = await NonCashActualApprove(run, NonCashActualClaim(account, bank, "work-original"), "work-original");
        var originalId = Assert.IsType<CreditMovementViewV1>(original.Resource).Id;
        var bankOwn = NonCashActualClaim(account, bank, "work-bank-own");
        var direct = NonCashActualClaim(account, bank, "work-direct", CreditNonCashFundingV1.CompanyDirectDebit, "40.000", "48.00");
        var repayment = NonCashActualPayment(account, bank, originalId, "work-repayment", "40.000", "41.00");
        var sources = new[] { bankOwn, direct, repayment };
        var ids = new Guid[sources.Length];
        for (var i = 0; i < sources.Length; i++) ids[i] = await NonCashActualPropose(run, sources[i], "work-source-" + i);
        var commands = await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditMovementCommands");
        await using var scope = new MovementDecisionScope(run);
        var authority = new CreditWorkAuthority();
        var source = new FinanceCreditMovementWorkInboxSourceV1(scope.Db, new(scope.Company, scope.User, authority), scope.Service);
        var context = new WorkInboxSourceContextV1(CompanyA, Checker, run.Correlation, "SENTETIK-work-causation");
        var queue = await source.ListPendingAsync(context, 10, default);
        Assert.Equal(NativeApprovalQueueOutcomeV1.Found, queue.Outcome); Assert.Equal(CompanyA, queue.CompanyId); Assert.False(queue.HasMore);
        var items = Assert.IsAssignableFrom<IReadOnlyList<WorkInboxItemV1>>(queue.Items);
        Assert.Equal(ids.Order(), items.Select(x => x.ItemId).Order());
        var reader = Assert.IsAssignableFrom<IFinanceCreditMovementDecisionReadV1>(scope.Service);
        var callbacks = 0;
        for (var i = 0; i < sources.Length; i++)
        {
            var id = ids[i]; var nativeSource = sources[i]; var item = Assert.Single(items, x => x.ItemId == id);
            var snapshot = await source.ReadDecisionAsync(context, id, default);
            Assert.NotNull(snapshot); Assert.True(snapshot.Pending); Assert.Equal("1", snapshot.SourceVersion);
            var detail = await reader.ReadDecisionAsync(new(CompanyA, Checker, context.CorrelationId, context.CausationId), id,
                ct => { ct.ThrowIfCancellationRequested(); callbacks++; return Task.CompletedTask; }, default);
            Assert.Equal(ReadOutcome.Found, detail.Outcome); var human = Assert.IsType<FinanceCreditMovementDecisionDetailV1>(detail.Resource);
            Assert.Equal(JsonSerializer.Serialize(nativeSource, FinanceJson.CreateOptions()), JsonSerializer.Serialize(human.Movement.Source, FinanceJson.CreateOptions()));
            Assert.Equal(nativeSource.NonCashActual, human.Movement.Source.NonCashActual);
            Assert.Equal(nativeSource.Components.Select(x => (x.Kind, x.Amount, x.FunctionalAmount)),
                human.Movement.Source.Components.Select(x => (x.Kind, x.Amount, x.FunctionalAmount)));
            var proof = Assert.IsType<WorkCreditMovementProofV1>(snapshot.CreditMovementProof);
            Assert.Equal((CompanyA, id, Maker, "Proposed"), (proof.CompanyId, proof.MovementId, proof.ProposedBy, proof.Status));
            Assert.Equal(human.Movement.ProposedAtUtc, proof.ProposedAtUtc);
            Assert.Equal(FinanceCreditMovementServiceV1.SourceFactsDigest(human.Movement, Maker), proof.SourceFactsDigest);
            Assert.Equal(human.SourceFactsDigest, proof.SourceFactsDigest);
            Assert.Equal(FinanceCreditMovementServiceV1.DecisionPreviewDigest(human), proof.PreviewDigest);
            Assert.True(FinanceCreditMovementServiceV1.MatchesDecisionItem(item, human));
            Assert.True(FinanceCreditMovementServiceV1.MatchesDecisionItem(snapshot.Item, human));
            Assert.Equal(JsonSerializer.Serialize(item, FinanceJson.CreateOptions()), JsonSerializer.Serialize(snapshot.Item, FinanceJson.CreateOptions()));
            Assert.Equal(item.Rules, snapshot.Item.Rules); Assert.Equal(item.References, snapshot.Item.References);
            Assert.Equal($"/onaylarim/finance.credit-movement.v1/{id:D}", item.Link);
            Assert.Equal(Maker, item.PreparedBy); Assert.True(item.Excludes(Maker)); Assert.False(item.Excludes(Checker));
            var rule = Assert.Single(item.Rules);
            Assert.Equal(nativeSource.Kind == CreditMovementKindV1.NonCashRepayment
                ? FinanceCreditMovementWorkInboxSourceV1.NonCashRepaymentRule : FinanceCreditMovementWorkInboxSourceV1.NonCashCompensationRule, rule.RuleCode);
            Assert.Null(rule.Threshold); Assert.Null(rule.Deviation); Assert.Null(rule.Unit);
            if (nativeSource.NonCashActual!.Funding == CreditNonCashFundingV1.BankOwnFunds)
            {
                Assert.Null(rule.Actual); Assert.Null(human.BankDisplayName); Assert.Null(human.Movement.Source.BankEffect);
                Assert.DoesNotContain(item.References, x => x.Role is "bank-account" or "compensation-movement");
            }
            else
            {
                Assert.Equal(nativeSource.Kind == CreditMovementKindV1.NonCashRepayment ? "41" : "48", rule.Actual);
                Assert.Equal("SENTETIK actual bank", human.BankDisplayName);
                var bankReference = Assert.Single(item.References, x => x.Role == "bank-account");
                Assert.Equal(bank, bankReference.RecordId); Assert.Equal(human.BankDisplayName, bankReference.Label);
            }
            if (nativeSource.NonCashActual.OriginalDebt is { } debt)
            {
                var debtReference = Assert.Single(item.References, x => x.Role == "compensation-movement");
                Assert.Equal(originalId, debtReference.RecordId); Assert.Equal(originalId, debt.CompensationMovementId);
                Assert.Equal("2", debt.ExpectedCompensationVersion); Assert.Null(nativeSource.NonCashActual.Funding);
            }
            else Assert.DoesNotContain(item.References, x => x.Role == "compensation-movement");
            Assert.DoesNotContain(proof.PreviewDigest, JsonSerializer.Serialize(snapshot, FinanceJson.CreateOptions()), StringComparison.Ordinal);
        }
        Assert.True(callbacks > 0); Assert.NotEmpty(authority.Asked);
        Assert.All(authority.Asked, name => Assert.Equal(ErpPermissions.FinanceCreditsApprove, name));
        scope.AssertClean(); await NonCashActualNoMoneyCopies(run);
        Assert.Equal(commands, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditMovementCommands"));
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditMovements WHERE CreditAccountId=@a AND Status=1", ("@a", account.Id)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditMovements WHERE CreditAccountId=@a AND Status=2", ("@a", account.Id)));
    }

    [SqlServerFact]
    public async Task Noncash_Work_corrupt_carrier_closes_the_whole_queue_and_selected_read_without_exposing_partial_facts()
    {
        await using var run = await Run.StartAsync(); var (account, bank) = await NonCashActualSetup(run);
        var original = await NonCashActualApprove(run, NonCashActualClaim(account, bank, "corrupt-original"), "corrupt-original");
        var originalId = Assert.IsType<CreditMovementViewV1>(original.Resource).Id;
        var valid = await NonCashActualPropose(run, NonCashActualClaim(account, bank, "valid-neighbour"), "valid-neighbour-p");
        var retained = NonCashActualPayment(account, bank, originalId, "corrupt-payment", "40", "41.00");
        var id = await NonCashActualPropose(run, retained, "corrupt-payment-p");
        var retainedJson = JsonSerializer.Serialize(retained, FinanceJson.CreateOptions());
        var commands = await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditMovementCommands");
        await using var scope = new MovementDecisionScope(run); var authority = new CreditWorkAuthority();
        var source = new FinanceCreditMovementWorkInboxSourceV1(scope.Db, new(scope.Company, scope.User, authority), scope.Service);
        var context = new WorkInboxSourceContextV1(CompanyA, Checker, run.Correlation, null);
        foreach (var fault in new[] { "missing-carrier", "foreign-funding", "missing-debt", "empty-debt", "noncanonical-version", "bank-mirror", "wrong-kind" })
        {
            var actual = retained.NonCashActual!;
            var damaged = fault switch
            {
                "missing-carrier" => retained with { NonCashActual = null },
                "foreign-funding" => retained with { NonCashActual = actual with { Funding = CreditNonCashFundingV1.BankOwnFunds } },
                "missing-debt" => retained with { NonCashActual = actual with { OriginalDebt = null } },
                "empty-debt" => retained with { NonCashActual = actual with { OriginalDebt = new(Guid.Empty, "2") } },
                "noncanonical-version" => retained with { NonCashActual = actual with { OriginalDebt = new(originalId, "02") } },
                "bank-mirror" => retained with { BankEffect = retained.BankEffect! with { Amount = "41.01" } },
                "wrong-kind" => retained with { Kind = CreditMovementKindV1.NonCashCompensation },
                _ => throw new InvalidOperationException("Unknown synthetic corruption.")
            };
            // Adversarial valid-JSON storage damage bypasses EF's immutable-row guard; no CK/trigger is disabled.
            // The existing DB source constraint checks ISJSON, while the native reader owns semantic carrier validation.
            await run.ExecuteAsync("UPDATE finance.CreditMovements SET SourceJson=@json WHERE CompanyId=@c AND Id=@id",
                ("@json", JsonSerializer.Serialize(damaged, FinanceJson.CreateOptions())), ("@c", CompanyA), ("@id", id));
            var queue = await source.ListPendingAsync(context, 10, default);
            Assert.Equal(NativeApprovalQueueOutcomeV1.Unavailable, queue.Outcome); Assert.Null(queue.Items);
            Assert.Equal(Guid.Empty, queue.CompanyId); Assert.False(queue.HasMore);
            await Assert.ThrowsAsync<InvalidOperationException>(() => source.ReadDecisionAsync(context, id, default));
            var read = await ((IFinanceCreditMovementDecisionReadV1)scope.Service).ReadDecisionAsync(new(CompanyA, Checker, run.Correlation, null), id,
                ct => { ct.ThrowIfCancellationRequested(); return Task.CompletedTask; }, default);
            Assert.Equal(ReadOutcome.Unavailable, read.Outcome); Assert.Null(read.Resource); scope.AssertClean();
            await run.ExecuteAsync("UPDATE finance.CreditMovements SET SourceJson=@json WHERE CompanyId=@c AND Id=@id",
                ("@json", retainedJson), ("@c", CompanyA), ("@id", id));
            var recovered = await source.ListPendingAsync(context, 10, default);
            Assert.Equal(NativeApprovalQueueOutcomeV1.Found, recovered.Outcome);
            Assert.Equal(new[] { valid, id }.Order(), recovered.Items!.Select(x => x.ItemId).Order());
        }
        Assert.Equal(commands, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditMovementCommands"));
        Assert.Equal(retainedJson, await run.ScalarAsync<string>("SELECT SourceJson FROM finance.CreditMovements WHERE CompanyId=@c AND Id=@id", ("@c", CompanyA), ("@id", id)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE AggregateId IN (@a,@b)", ("@a", valid), ("@b", id)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType=N'Finance.CreditMovement' AND EntityId IN (@a,@b) AND EventType<>N'finance.credit-movement.proposed.v1'", ("@a", valid.ToString("D")), ("@b", id.ToString("D"))));
        scope.AssertClean(); await NonCashActualNoMoneyCopies(run);
    }
}
