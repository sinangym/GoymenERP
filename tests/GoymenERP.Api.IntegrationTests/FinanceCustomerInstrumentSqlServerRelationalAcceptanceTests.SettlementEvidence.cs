using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D276 against a REAL SQL Server: the verified endorsement settlement stores its document on the
/// settlement step once (CK_CustomerInstrumentMovements_Evidence) and the filtered unique index refuses the same document for
/// a second instrument, also when two settlements race; the revoked settlement re-opens both party sides, keeps the used
/// allocation, and writes the review row in the same save; AddEndorsementSettlementEvidence's Down refuses (52734) while
/// evidence or a review exists. SENTETIK owner ports and permissions.
/// </summary>
public sealed partial class FinanceCustomerInstrumentSqlServerRelationalAcceptanceTests
{
    private static CustomerInstrumentSettlementEvidence SettlementEvidence(string reference, DateOnly documentOn) =>
        new(CustomerInstrumentSettlementEvidenceKind.BankStatementLine, reference, documentOn);

    [SqlServerFact]
    public async Task A_settlement_document_verifies_one_instrument_and_two_racing_settlements_with_it_store_it_once()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var (_, first) = await EndorsedInvoiceAsync(run, owners, "SENTETIK-CEK-EVID-1");
        var (_, second) = await EndorsedInvoiceAsync(run, owners, "SENTETIK-CEK-EVID-2", seedBank: false);
        var (_, third) = await EndorsedInvoiceAsync(run, owners, "SENTETIK-CEK-EVID-3", seedBank: false);

        async Task<CustomerInstrumentCommandResult> SettleAsync(string key, Guid instrumentId, string reference, string? actor = null)
        {
            await using var scope = run.Instruments(CompanyA, owners, actor: actor);
            return await scope.Service.ChangeStatusAsync(scope.Context, Key(key), new CustomerInstrumentStatusChangeRequest(
                instrumentId, "2", CustomerInstrumentTransition.SettleEndorsement, new DateOnly(2026, 10, 15), null, null,
                SettlementEvidence(reference, new DateOnly(2026, 10, 15))), CancellationToken.None);
        }

        Assert.Equal(CommandOutcome.Succeeded, (await SettleAsync("settle-1", first.Id, "SENTETIK-EKSTRE-SQL-1")).Outcome);
        var reused = await SettleAsync("settle-2", second.Id, " sentetik-ekstre-sql-1 ");
        Assert.Equal((CommandOutcome.VersionConflict, CustomerInstrumentSettlementEvidenceRules.Reused),
            (reused.Outcome, reused.Issues.Single().Code));
        Assert.Equal(7, await run.ScalarAsync<int>("SELECT [Status] FROM finance.CustomerInstruments WHERE Id = @i", ("@i", second.Id)));

        // Two settlements of two instruments with one new document at once: one commits, the other is the reuse refusal.
        var results = await Task.WhenAll(
            Task.Run(() => SettleAsync("race-a", second.Id, "SENTETIK-EKSTRE-SQL-RACE", "SENTETIK-a")),
            Task.Run(() => SettleAsync("race-b", third.Id, "SENTETIK-EKSTRE-SQL-RACE", "SENTETIK-b")));
        Assert.Single(results, result => result.Outcome == CommandOutcome.Succeeded);
        var loser = Assert.Single(results, result => result.Outcome != CommandOutcome.Succeeded);
        Assert.Equal((CommandOutcome.VersionConflict, CustomerInstrumentSettlementEvidenceRules.Reused),
            (loser.Outcome, loser.Issues.Single().Code));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CustomerInstrumentMovements WHERE EvidenceReferenceKey = N'2:SENTETIK-EKSTRE-SQL-RACE'"));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerInstruments WHERE [Status] = 8"));

        // The database refuses what the service never writes: the same key on another step, evidence on a non-settlement
        // step, and an incomplete or later-dated document.
        var duplicate = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE finance.CustomerInstrumentMovements SET EvidenceKind = 2, EvidenceReference = N'x', "
            + "EvidenceReferenceKey = N'2:SENTETIK-EKSTRE-SQL-1', EvidenceDocumentOn = OccurredOn "
            + "WHERE InstrumentId = @i AND ToStatus = 7; SELECT 1", ("@i", third.Id)));
        Assert.True(duplicate.Number is 547 or 2601, duplicate.Message);
        var wrongStep = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE finance.CustomerInstrumentMovements SET EvidenceKind = 2, EvidenceReference = N'x', "
            + "EvidenceReferenceKey = N'2:SENTETIK-YENI', EvidenceDocumentOn = OccurredOn "
            + "WHERE InstrumentId = @i AND ToStatus = 7; SELECT 1", ("@i", first.Id)));
        Assert.Contains("CK_CustomerInstrumentMovements_Evidence", wrongStep.Message, StringComparison.Ordinal);
        var later = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE finance.CustomerInstrumentMovements SET EvidenceDocumentOn = DATEADD(day, 1, OccurredOn) "
            + "WHERE InstrumentId = @i AND ToStatus = 8; SELECT 1", ("@i", first.Id)));
        Assert.Contains("CK_CustomerInstrumentMovements_Evidence", later.Message, StringComparison.Ordinal);
        var other = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE finance.CustomerInstrumentMovements SET EvidenceKind = 3, EvidenceDescription = NULL "
            + "WHERE InstrumentId = @i AND ToStatus = 8; SELECT 1", ("@i", first.Id)));
        Assert.Contains("CK_CustomerInstrumentMovements_Evidence", other.Message, StringComparison.Ordinal);
    }

    [SqlServerFact]
    public async Task A_revoked_settlement_keeps_the_used_allocation_reopens_both_sides_and_writes_its_review_in_one_save()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var (invoice, instrument) = await EndorsedInvoiceAsync(run, owners);
        var item = invoice.Installments[0].OpenItemId;
        await using (var scope = run.EndorsementAllocations(CompanyA))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await scope.Service.CreateAsync(scope.Context, Key("allocate"),
                new CreateCustomerInstrumentAllocationRequest(Guid.NewGuid(), instrument.Id, "2", item, "1", "300.00",
                    "SENTETIK ciro dağıtımı", EndorsementAllocatedOn), CancellationToken.None)).Outcome);
        }

        await using (var scope = run.Instruments(CompanyA, owners))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await scope.Service.ChangeStatusAsync(scope.Context, Key("settle"),
                new CustomerInstrumentStatusChangeRequest(instrument.Id, "2", CustomerInstrumentTransition.SettleEndorsement,
                    new DateOnly(2026, 10, 15), null, null, SettlementEvidence("SENTETIK-EKSTRE-SQL-R", new DateOnly(2026, 10, 15))),
                CancellationToken.None)).Outcome);
        }

        // YOL-D259: the revocation is judged by the step's own date, never by its review row. On the cut-off nothing of it is
        // stored; the day after the same key writes the step and its review.
        var company = new GoymenERP.BuildingBlocks.Multitenancy.CompanyContext();
        company.Set(CompanyA);
        var revokedOn = new DateOnly(2026, 10, 20);
        var revocation = new CustomerInstrumentStatusChangeRequest(instrument.Id, "3",
            CustomerInstrumentTransition.RevokeEndorsementSettlement, revokedOn, null, "SENTETIK banka karşılıksız bildirdi");
        await using (var scope = run.Instruments(CompanyA, owners, guard: SyntheticFinanceOpeningCutoffGuard.On(company, revokedOn)))
        {
            var refused = await Assert.ThrowsAsync<GoymenERP.Modules.Finance.Infrastructure.FinanceOpeningCutoffViolationException>(() =>
                scope.Service.ChangeStatusAsync(scope.Context, Key("revoke"), revocation, CancellationToken.None));
            Assert.False(refused.IsUnavailable);
            Assert.NotEqual("CustomerInstrumentSettlementReviewRow", refused.Row);
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerInstrumentSettlementReviews"));
        await using (var scope = run.Instruments(CompanyA, owners,
                         guard: SyntheticFinanceOpeningCutoffGuard.On(company, revokedOn.AddDays(-1))))
        {
            var revoked = await scope.Service.ChangeStatusAsync(scope.Context, Key("revoke"), revocation, CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, CustomerInstrumentStatus.Bounced), (revoked.Outcome, revoked.Resource!.Status));
        }

        // Nothing used is reversed: the allocation is active and the invoice item keeps its reduced outstanding amount.
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CustomerInstrumentAllocations WHERE [Status] = 1 AND AmountText = '300.00'"));
        Assert.Equal("700.00", await run.ScalarAsync<string>(
            "SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id = @i", ("@i", item)));
        // The owner settlement port still reads the invoice (the kept allocation on the revoked instrument is readable).
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Open, (await run.SettlementAsync(invoice.InvoiceId)).Status);
        // One review, written with the step (its version), used 300 / unused 700; both party sides re-opened by the step.
        Assert.Equal(("300", "700", 4L), (
            await run.ScalarAsync<string>("SELECT UsedAmountText FROM finance.CustomerInstrumentSettlementReviews"),
            await run.ScalarAsync<string>("SELECT UnusedAmountText FROM finance.CustomerInstrumentSettlementReviews"),
            await run.ScalarAsync<long>("SELECT InstrumentVersion FROM finance.CustomerInstrumentSettlementReviews")));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CustomerInstrumentMovements WHERE FromStatus = 8 AND ToStatus = 4 AND EndorseePartyId IS NOT NULL "
            + "AND Purpose IS NOT NULL AND Version = 4"));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OutboxMessages WHERE AggregateId = @i AND AggregateVersion = 4", ("@i", instrument.Id)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.customer-instrument.settlement-review.opened.v1'"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));

        // A second review for the instrument, or a second revocation step, is refused by the database.
        var secondReview = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "INSERT INTO finance.CustomerInstrumentSettlementReviews (Id, CompanyId, InstrumentId, InstrumentVersion, CurrencyId, "
            + "UsedAmountText, UnusedAmountText, Reason, RevokedOn, [Status], RecordedBy, RecordedAtUtc, CorrelationId) "
            + "SELECT NEWID(), CompanyId, InstrumentId, 4, CurrencyId, '0', '0', N'x', RevokedOn, 1, N'x', SYSUTCDATETIME(), N'x' "
            + "FROM finance.CustomerInstrumentSettlementReviews; SELECT 1"));
        Assert.Equal(2601, secondReview.Number);
    }

    /// <summary>FNS-D276 forward fix: the rollback never drops a verifying document or an open Finance review.</summary>
    [SqlServerFact]
    public async Task The_settlement_evidence_migrations_Down_passes_with_no_evidence_and_refuses_while_evidence_or_a_review_exists()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var (_, instrument) = await EndorsedInvoiceAsync(run, owners);
        var guard = Assert.IsType<SqlOperation>(new AddEndorsementSettlementEvidence().DownOperations[0]).Sql;
        Assert.Equal(1, await run.ScalarAsync<int>(guard + "; SELECT 1"));

        await using (var scope = run.Instruments(CompanyA, owners))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await scope.Service.ChangeStatusAsync(scope.Context, Key("settle"),
                new CustomerInstrumentStatusChangeRequest(instrument.Id, "2", CustomerInstrumentTransition.SettleEndorsement,
                    new DateOnly(2026, 10, 15), null, null, SettlementEvidence("SENTETIK-EKSTRE-SQL-D", new DateOnly(2026, 10, 15))),
                CancellationToken.None)).Outcome);
        }

        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(guard + "; SELECT 1"));
        Assert.Equal(52734, refused.Number);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CustomerInstrumentMovements WHERE EvidenceReferenceKey IS NOT NULL"));
    }
}
