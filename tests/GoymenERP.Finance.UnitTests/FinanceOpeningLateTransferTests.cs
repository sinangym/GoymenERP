using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// kural + YOL-D152 + YOL-D264: the late-transfer rule (pure), the completion rule of a late open item line, the unregistered
/// gate default, the unreadable-port fallback and the AddOpeningLateTransfer model and migration. SENTETIK company and values.
/// </summary>
public sealed class FinanceOpeningLateTransferTests
{
    private static readonly Guid Company = Guid.Parse("7f000000-0000-0000-0000-000000000002");
    private static readonly Guid Lira = Guid.Parse("7f000000-0000-0000-0000-0000000000a1");
    private static readonly Guid Euro = Guid.Parse("7f000000-0000-0000-0000-0000000000a2");
    private static readonly DateTimeOffset PostedAt = new(2027, 1, 5, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly LastDay = new(2027, 1, 15);

    private static FinanceOpeningJournalGateAnswerV1 Posted(FinanceOpeningJournalPeriodStateV1 period = FinanceOpeningJournalPeriodStateV1.Open) =>
        new(FinanceOpeningJournalGateStatusV1.Posted, PostedAt, new DateOnly(2026, 12, 31), period, null);

    private static FinanceOpeningLateTransferDeadlineAnswerV1 Found(DateOnly day) =>
        new(FinanceOpeningLateTransferDeadlineStatusV1.Found, day, null);

    [Fact]
    public void An_approval_before_the_opening_journal_is_normal_and_after_it_is_late_up_to_and_including_the_last_day()
    {
        var after = PostedAt.AddDays(1);
        Assert.Equal(FinanceOpeningLateTransferOutcomeV1.NotLate, FinanceOpeningLateTransferRulesV1.Evaluate(
            FinanceOpeningJournalGateAnswerV1.NotPosted, null, after, new DateOnly(2027, 1, 6)));
        Assert.Equal(FinanceOpeningLateTransferOutcomeV1.NotLate, FinanceOpeningLateTransferRulesV1.Evaluate(
            Posted(), null, PostedAt.AddTicks(-1), new DateOnly(2027, 1, 5)));
        Assert.Equal(FinanceOpeningLateTransferOutcomeV1.Late, FinanceOpeningLateTransferRulesV1.Evaluate(
            Posted(), Found(LastDay), after, new DateOnly(2027, 1, 15)));
        Assert.Equal(FinanceOpeningLateTransferOutcomeV1.LateAfterLastDay, FinanceOpeningLateTransferRulesV1.Evaluate(
            Posted(), Found(LastDay), after, new DateOnly(2027, 1, 16)));
        Assert.True(FinanceOpeningLateTransferRulesV1.IsLate(FinanceOpeningLateTransferOutcomeV1.LateAfterLastDay));
        Assert.False(FinanceOpeningLateTransferRulesV1.IsLate(FinanceOpeningLateTransferOutcomeV1.NotLate));
    }

    [Fact]
    public void An_unreadable_gate_or_last_day_closes_the_exception_and_a_closed_period_makes_the_late_batch_wait()
    {
        var after = PostedAt.AddDays(1);
        var day = new DateOnly(2027, 1, 6);
        Assert.Equal(FinanceOpeningLateTransferOutcomeV1.GateUnavailable, FinanceOpeningLateTransferRulesV1.Evaluate(null, Found(LastDay), after, day));
        Assert.Equal(FinanceOpeningLateTransferOutcomeV1.GateUnavailable, FinanceOpeningLateTransferRulesV1.Evaluate(
            FinanceOpeningJournalGateAnswerV1.Unavailable(FinanceOpeningCutoffDateUnavailableCodesV1.NotRegistered), Found(LastDay), after, day));
        Assert.Equal(FinanceOpeningLateTransferOutcomeV1.GateUnavailable, FinanceOpeningLateTransferRulesV1.Evaluate(
            Posted() with { PostedAtUtc = null }, Found(LastDay), after, day));
        Assert.Equal(FinanceOpeningLateTransferOutcomeV1.LateAwaitingPeriodDecision, FinanceOpeningLateTransferRulesV1.Evaluate(
            Posted(FinanceOpeningJournalPeriodStateV1.NotOpen), null, after, day));
        Assert.Equal(FinanceOpeningLateTransferOutcomeV1.LateAwaitingPeriodDecision, FinanceOpeningLateTransferRulesV1.Evaluate(
            Posted(FinanceOpeningJournalPeriodStateV1.Unknown), Found(LastDay), after, day));
        Assert.Equal(FinanceOpeningLateTransferOutcomeV1.LastDayUnavailable, FinanceOpeningLateTransferRulesV1.Evaluate(
            Posted(), new FinanceOpeningLateTransferDeadlineAnswerV1(FinanceOpeningLateTransferDeadlineStatusV1.NotConfigured, null, null),
            after, day));
        Assert.Equal(FinanceOpeningLateTransferOutcomeV1.LastDayUnavailable, FinanceOpeningLateTransferRulesV1.Evaluate(
            Posted(), Found(LastDay), after, null));
    }

    [Fact]
    public void The_line_block_of_a_late_outcome_needs_an_acceptance_only_after_the_last_day()
    {
        Assert.Null(FinanceOpeningLateTransfer.LineBlock(FinanceOpeningLateTransferOutcomeV1.NotLate, false, false));
        Assert.Null(FinanceOpeningLateTransfer.LineBlock(FinanceOpeningLateTransferOutcomeV1.Late, false, true));
        Assert.Equal(FinanceOpeningLateTransferCodesV1.AfterLastDay,
            FinanceOpeningLateTransfer.LineBlock(FinanceOpeningLateTransferOutcomeV1.LateAfterLastDay, false, true));
        Assert.Null(FinanceOpeningLateTransfer.LineBlock(FinanceOpeningLateTransferOutcomeV1.LateAfterLastDay, true, true));
        Assert.Equal(FinanceOpeningLateTransferCodesV1.PeriodDecisionPending,
            FinanceOpeningLateTransfer.LineBlock(FinanceOpeningLateTransferOutcomeV1.LateAwaitingPeriodDecision, true, true));
        Assert.Equal(FinanceOpeningLateTransferCodesV1.Unavailable,
            FinanceOpeningLateTransfer.LineBlock(FinanceOpeningLateTransferOutcomeV1.GateUnavailable, true, true));
        Assert.Equal(FinanceOpeningLateTransferCodesV1.Unavailable,
            FinanceOpeningLateTransfer.LineBlock(FinanceOpeningLateTransferOutcomeV1.LastDayUnavailable, false, true));
    }

    [Theory]
    [InlineData(FinanceOpeningLateTransferOutcomeV1.Late, true)]
    [InlineData(FinanceOpeningLateTransferOutcomeV1.LateAfterLastDay, true)]
    [InlineData(FinanceOpeningLateTransferOutcomeV1.LateAwaitingPeriodDecision, false)]
    public void A_late_batch_without_its_reason_records_nothing_whatever_else_holds(FinanceOpeningLateTransferOutcomeV1 outcome,
        bool accepted)
    {
        // ASSUMPTION-GECDEVIR-6: the approval raced the opening journal; the reason comes later, nothing is recorded first.
        Assert.Equal(FinanceOpeningLateTransferCodesV1.ReasonRequired, FinanceOpeningLateTransfer.LineBlock(outcome, accepted, false));
        Assert.Null(FinanceOpeningLateTransfer.LineBlock(FinanceOpeningLateTransferOutcomeV1.NotLate, accepted, false));
    }

    [Theory]
    [InlineData("1000", "400", "0", "600", "1000", "600")]
    [InlineData("1000", "400", "0", "599.99", "999.99", "600")]
    [InlineData("1000", "400", "100", "500", "900", "600")]
    [InlineData("3000", "0.01", "0.00", "2999.99", "3000.00", "2999.99")]
    public void A_declared_completion_states_every_figure_the_approver_sees(string document, string opened, string paid, string toAdd,
        string resulting, string implied)
    {
        var check = FinanceOpenItemOpeningBatchService.CheckCompletion(Lira, document, opened, false, Lira, document, toAdd, paid,
            "Banka dekontu 2026/12");
        Assert.Null(check.Refusal);
        var figures = Assert.IsType<FinanceOpenItemOpeningBatchService.CompletionFigures>(check.Figures);
        Assert.Equal((document, paid, opened, toAdd, resulting),
            (figures.DocumentAmount, figures.PaidBeforeCutoff, figures.OpeningOpenAmount, figures.AmountToAdd, figures.ResultingTotal));
        Assert.Equal(implied, figures.ImpliedPaidAtOpening);
    }

    [Theory]
    // inceleme: 1000 document, 600 paid before the cutoff, 400 in the opening; a corrected re-export with 500 is not added.
    [InlineData("1000", "400", false, "1000", "500", "600", "Dekont", FinanceOpeningLateTransferCodesV1.CompletionAboveMissing, "outstandingAmount")]
    [InlineData("1000", "400", false, "1000", "0.01", "600", "Dekont", FinanceOpeningLateTransferCodesV1.CompletionAboveMissing, "outstandingAmount")]
    [InlineData("1000", "400", false, "1000", "600.01", "0", "Dekont", FinanceOpeningLateTransferCodesV1.CompletionAboveMissing, "outstandingAmount")]
    [InlineData("1000", "400", false, "1000", "1", "", "Dekont", FinanceOpeningLateTransferCodesV1.CompletionPaidRequired, "kesimOncesiOdenen")]
    [InlineData("1000", "400", false, "1000", "1", "-1", "Dekont", FinanceOpeningLateTransferCodesV1.CompletionPaidInvalid, "kesimOncesiOdenen")]
    [InlineData("1000", "400", false, "1000", "1", "1,5", "Dekont", FinanceOpeningLateTransferCodesV1.CompletionPaidInvalid, "kesimOncesiOdenen")]
    [InlineData("20000", "400", false, "20000", "1", "12.500", "Dekont", FinanceOpenItemOpeningBatchCodesV1.AmountAmbiguous, "kesimOncesiOdenen")]
    [InlineData("1000", "400", false, "1000", "1", "0", "", FinanceOpeningLateTransferCodesV1.CompletionEvidenceRequired, "odemeKaniti")]
    [InlineData("1000", "400", false, "1000", "1", "600.01", "Dekont", FinanceOpeningLateTransferCodesV1.CompletionDeclarationAboveDocument, "kesimOncesiOdenen")]
    [InlineData("1000", "1000", false, "1000", "1", "0", "Dekont", FinanceOpeningLateTransferCodesV1.DocumentAlreadyInOpening, "documentNumber")]
    [InlineData("1000", "400", false, "999.99", "1", "0", "Dekont", FinanceOpeningLateTransferCodesV1.CompletionMismatch, "documentNumber")]
    [InlineData("1000", "400", true, "1000", "1", "0", "Dekont", FinanceOpeningLateTransferCodesV1.DocumentAlreadyCompleted, "documentNumber")]
    public void A_late_line_brings_only_the_declared_missing_part_of_a_document_once(string heldDocument, string heldOpen,
        bool completed, string lineDocument, string toAdd, string paid, string evidence, string expected, string field)
    {
        var check = FinanceOpenItemOpeningBatchService.CheckCompletion(Lira, heldDocument, heldOpen, completed, Lira, lineDocument,
            toAdd, paid, evidence);
        Assert.Equal((expected, field), (check.Refusal, check.Field));
        Assert.Null(check.Figures);
    }

    [Fact]
    public void A_completion_evidence_above_its_length_and_a_line_in_another_currency_are_refused()
    {
        Assert.Equal(FinanceOpenItemOpeningBatchCodesV1.TooLong, FinanceOpenItemOpeningBatchService.CheckCompletion(Lira, "1000",
            "400", false, Lira, "1000", "1", "0", new string('k', FinanceOpenItemOpeningBatchFormatV1.PaidEvidenceMaximumLength + 1)).Refusal);
        Assert.Equal(FinanceOpeningLateTransferCodesV1.CompletionMismatch,
            FinanceOpenItemOpeningBatchService.CheckCompletion(Lira, "1000", "400", false, Euro, "1000", "1", "0", "Dekont").Refusal);
    }

    [Fact]
    public async Task The_unregistered_gate_is_unavailable_not_registered_and_a_throwing_port_is_read_as_unavailable()
    {
        var services = new ServiceCollection();
        services.AddFinanceServices();
        var descriptor = Assert.Single(services, item => item.ServiceType == typeof(IFinanceOpeningJournalGateReadPortV1));
        var port = (IFinanceOpeningJournalGateReadPortV1)Activator.CreateInstance(descriptor.ImplementationType!)!;
        Assert.Equal(FinanceOpeningJournalGateAnswerV1.Unavailable(FinanceOpeningCutoffDateUnavailableCodesV1.NotRegistered),
            await port.ReadAsync(Company));
        await Assert.ThrowsAsync<ArgumentException>(() => port.ReadAsync(Guid.Empty));
        Assert.Single(services, item => item.ServiceType == typeof(IFinanceOpeningLateTransferServiceV1));

        var state = await FinanceOpeningLateTransfer.ReadAsync(new ThrowingPorts(), new ThrowingPorts(), Company, default);
        Assert.Equal((FinanceOpeningJournalGateStatusV1.Unavailable, FinanceOpeningLateTransferDeadlineStatusV1.Unavailable),
            (state.Gate.Status, state.Deadline.Status));
        Assert.Equal(FinanceOpeningLateTransferOutcomeV1.GateUnavailable, state.At(PostedAt));
    }

    [Fact]
    public void The_late_transfer_model_holds_a_completion_once_and_the_migration_refuses_its_rollback_first()
    {
        using var context = Context();
        Assert.False(context.Database.HasPendingModelChanges());
        Assert.Equal("20261224012450_AddOpeningLateTransfer", context.Database.GetMigrations().SkipLast(4).Last());
        var design = context.GetService<IDesignTimeModel>().Model;
        var lines = design.FindEntityType(typeof(FinanceOpenItemOpeningBatchLineRow))!;
        Assert.Equal(FinanceDbContext.OpenItemOpeningLineLateCheck,
            Assert.Single(lines.GetCheckConstraints(), check => check.Name == "CK_OpenItemOpeningBatchLines_Late").Sql);
        var completion = Assert.Single(lines.GetIndexes(), index => index.GetDatabaseName() == "UX_OpenItemOpeningBatchLines_Completion");
        Assert.True(completion.IsUnique);
        Assert.Equal("[CompletesBatchId] IS NOT NULL AND [Released] = 0", completion.GetFilter());
        Assert.Equal(["CompanyId", "CompletesBatchId", "CompletesLineNumber"], completion.Properties.Select(property => property.Name));
        foreach (var name in new[] { "UX_OpenItemOpeningBatchLines_ActiveSource", "UX_OpenItemOpeningBatchLines_ActiveDocument" })
            Assert.Equal("[Released] = 0 AND [CompletesBatchId] IS NULL",
                Assert.Single(lines.GetIndexes(), index => index.GetDatabaseName() == name).GetFilter());
        foreach (var property in new[] { "CompletesBatchId", "CompletesLineNumber", "PaidBeforeCutoffText", "PaidEvidence", "LateAcceptedBy", "LateAcceptedAtUtc", "LateAcceptanceReason" })
            Assert.True(lines.FindProperty(property)!.IsNullable);
        var instrumentLines = design.FindEntityType(typeof(FinanceInstrumentOpeningBatchLineRow))!;
        Assert.Equal(FinanceDbContext.InstrumentOpeningLineLateCheck,
            Assert.Single(instrumentLines.GetCheckConstraints(), check => check.Name == "CK_InstrumentOpeningBatchLines_Late").Sql);
        Assert.Contains("[Status] IN (1, 2, 3, 4)", FinanceDbContext.OpenItemOpeningBatchStateCheck, StringComparison.Ordinal);
        Assert.Contains("[Status] IN (1, 2, 3, 4)", FinanceDbContext.InstrumentOpeningBatchStateCheck, StringComparison.Ordinal);

        var migration = new AddOpeningLateTransfer();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Contains("THROW 52769", guard, StringComparison.Ordinal);
        Assert.Contains("[CompletesBatchId] IS NOT NULL", guard, StringComparison.Ordinal);
        Assert.Contains("[finance].[InstrumentOpeningBatches] WHERE [Status] = 4", guard, StringComparison.Ordinal);
    }

    [Fact]
    public void The_completion_declaration_comes_with_its_own_migration_that_refuses_its_rollback_first()
    {
        using var context = Context();
        Assert.EndsWith("_AddOpeningCompletionDeclaration", context.Database.GetMigrations().Last(), StringComparison.Ordinal);
        var migration = new AddOpeningCompletionDeclaration();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        Assert.Equal(["PaidBeforeCutoffText", "PaidEvidence"], migration.UpOperations.OfType<AddColumnOperation>().Select(column => column.Name).Order());
        Assert.Equal(FinanceDbContext.OpenItemOpeningLineLateCheck,
            Assert.Single(migration.UpOperations.OfType<AddCheckConstraintOperation>()).Sql);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52769", guard, StringComparison.Ordinal);
        Assert.Contains("[PaidBeforeCutoffText] IS NOT NULL", guard, StringComparison.Ordinal);
    }

    private static FinanceDbContext Context()
    {
        var company = new CompanyContext();
        company.Set(Company);
        var options = new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;")
            .Options;
        return new FinanceDbContext(options, company);
    }

    private sealed class ThrowingPorts : IFinanceOpeningJournalGateReadPortV1, IFinanceOpeningLateTransferDeadlineReadPortV1
    {
        Task<FinanceOpeningJournalGateAnswerV1> IFinanceOpeningJournalGateReadPortV1.ReadAsync(Guid companyId,
            CancellationToken cancellationToken) => throw new InvalidOperationException("SENTETIK");

        Task<FinanceOpeningLateTransferDeadlineAnswerV1> IFinanceOpeningLateTransferDeadlineReadPortV1.ReadAsync(Guid companyId,
            CancellationToken cancellationToken) => throw new InvalidOperationException("SENTETIK");
    }
}
