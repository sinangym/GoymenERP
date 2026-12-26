using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FNS-D25 persistence shape without a database. SQL constraints and transaction behavior remain real-SQL gates.
/// SENTETIK / NOT_ENV.
/// </summary>
public sealed class ExpensePaymentPersistenceModelTests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");

    [Fact]
    public void Payment_and_command_rows_are_company_filtered_finance_rows()
    {
        using var context = Context();
        foreach (var type in new[] { typeof(ExpensePaymentRow), typeof(ExpensePaymentCommandRow) })
        {
            var entity = context.Model.FindEntityType(type)!;
            Assert.Equal(FinanceDbContext.Schema, entity.GetSchema());
            Assert.Single(entity.GetDeclaredQueryFilters());
            Assert.NotNull(entity.FindProperty("CompanyId"));
        }
    }

    [Fact]
    public void Payment_keeps_money_lossless_the_item_by_identity_and_a_mandatory_description()
    {
        using var context = Context();
        var design = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(ExpensePaymentRow))!;

        Assert.Equal(typeof(string), design.FindProperty(nameof(ExpensePaymentRow.AmountText))!.ClrType);
        Assert.DoesNotContain(design.GetProperties(), property => property.ClrType == typeof(decimal));
        Assert.Equal(typeof(Guid), design.FindProperty(nameof(ExpensePaymentRow.ExpenseItemId))!.ClrType);
        Assert.True(design.FindProperty(nameof(ExpensePaymentRow.Version))!.IsConcurrencyToken);
        // FNS-D208/D213: a decision keeps the version, so its state is the token that refuses a second decider.
        Assert.True(design.FindProperty(nameof(ExpensePaymentRow.RecordApproval))!.IsConcurrencyToken);
        Assert.False(design.FindProperty(nameof(ExpensePaymentRow.Description))!.IsNullable);
        Assert.Equal(1000, design.FindProperty(nameof(ExpensePaymentRow.Description))!.GetMaxLength());

        var text = Assert.Single(design.GetCheckConstraints(), check => check.Name == "CK_ExpensePayments_Text");
        Assert.Contains("LEN(LTRIM(RTRIM([Description]))) > 0", text.Sql, StringComparison.Ordinal);
        var identity = Assert.Single(design.GetCheckConstraints(), check => check.Name == "CK_ExpensePayments_Identity");
        Assert.Contains("[ExpenseItemId] <> '00000000-0000-0000-0000-000000000000'", identity.Sql,
            StringComparison.Ordinal);
        var lifecycle = Assert.Single(design.GetCheckConstraints(), check => check.Name == "CK_ExpensePayments_Status");
        Assert.Equal(FinanceDbContext.ExpensePaymentStatusCheck, lifecycle.Sql);
        Assert.Contains("[ApprovedBy] <> [PreparedBy]", lifecycle.Sql, StringComparison.Ordinal);
        Assert.Contains("[PaymentConfirmed] = 1", lifecycle.Sql, StringComparison.Ordinal);
        Assert.Equal("Latin1_General_100_BIN2",
            design.FindProperty(nameof(ExpensePaymentRow.PreparedBy))!.GetCollation());
        Assert.Equal("Latin1_General_100_BIN2",
            design.FindProperty(nameof(ExpensePaymentRow.ApprovedBy))!.GetCollation());
    }

    [Fact]
    public void Command_keys_are_unique_per_company_and_command_and_point_to_the_payment()
    {
        using var context = Context();
        var commands = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(ExpensePaymentCommandRow))!;

        var unique = Assert.Single(commands.GetIndexes(), index => index.IsUnique);
        Assert.Equal(["CompanyId", "CommandName", "IdempotencyKeyHash"],
            unique.Properties.Select(property => property.Name));
        Assert.Contains(commands.GetForeignKeys(), key =>
            key.PrincipalEntityType.ClrType == typeof(ExpensePaymentRow)
            && key.Properties.Select(property => property.Name)
                .SequenceEqual([nameof(ExpensePaymentCommandRow.CompanyId), nameof(ExpensePaymentCommandRow.PaymentId)]));
    }

    [Fact]
    public void A_command_receipt_is_append_only()
    {
        using var context = Context();
        var row = new ExpensePaymentCommandRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, CommandName = "c", IdempotencyKeyHash = new string('a', 64),
            ActorId = "SENTETIK-maker", PayloadHash = new string('b', 64), ResultJson = "{}", CorrelationId = "corr",
        };
        context.ExpensePaymentCommands.Attach(row);
        row.ResultJson = "{\"changed\":true}";

        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
    }

    [Fact]
    public void The_preparer_cannot_approve_their_own_draft_at_the_save_guard()
    {
        using var context = Context();
        var row = Draft();
        context.ExpensePayments.Attach(row);
        row.Status = 1;
        row.ApprovedBy = row.PreparedBy;
        row.ApprovedAtUtc = DateTimeOffset.UnixEpoch;
        row.Version = 2;

        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
    }

    [Fact]
    public void A_draft_cannot_jump_to_recorded_at_the_save_guard()
    {
        using var context = Context();
        var row = Draft();
        context.ExpensePayments.Attach(row);
        row.Status = 2;
        row.RecordedBy = "SENTETIK-checker";
        row.RecordedAtUtc = DateTimeOffset.UnixEpoch;
        row.PaymentConfirmed = true;
        row.Version = 2;

        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
    }

    [Theory]
    [InlineData(null, ExpensePaymentRecordApprovals.AwaitingRecord)]
    [InlineData(ExpensePaymentRecordApprovals.AwaitingRecord, null)]
    public void A_draft_cannot_switch_between_the_two_orders_at_the_save_guard(int? from, int? to)
    {
        // #1445 review B P2-1: RecordApproval is a concurrency token, yet a draft edit that changes it is still refused.
        using var context = Context();
        var row = Draft();
        row.RecordApproval = from;
        context.ExpensePayments.Attach(row);
        row.RecordApproval = to;
        row.Version = 2;

        // The message pins the save guard: an unreachable test server also throws InvalidOperationException.
        var refused = Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
        Assert.StartsWith("Masraf ödemesi yalnız taslak", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Expense_payment_migration_is_discoverable_and_snapshot_matches_the_model()
    {
        using var context = Context();

        Assert.Contains(context.Database.GetMigrations(), migration =>
            migration.EndsWith("_AddExpensePayments", StringComparison.Ordinal));
        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Fact]
    public void The_expense_payment_migration_is_pure_ddl_up_and_its_rollback_refuses_first_while_rows_exist()
    {
        var migration = new AddExpensePayments();

        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 51296", guard, StringComparison.Ordinal);
        Assert.Contains("[finance].[ExpensePayments]", guard, StringComparison.Ordinal);
        Assert.Contains("[finance].[ExpensePaymentCommands]", guard, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
    }

    /// <summary>FNS-D208: a record-first draft may not be approved before its record, even at the save guard.</summary>
    [Fact]
    public void A_record_first_draft_cannot_be_approved_before_its_record_at_the_save_guard()
    {
        using var context = Context();
        var row = Draft();
        row.RecordApproval = ExpensePaymentRecordApprovals.AwaitingRecord;
        context.ExpensePayments.Attach(row);
        row.Status = 1;
        row.ApprovedBy = "SENTETIK-checker";
        row.ApprovedAtUtc = DateTimeOffset.UnixEpoch;
        row.Version = 2;

        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
    }

    /// <summary>FNS-D208/D213: the recorder never approves a recorded payment, at the save guard as in the database check.</summary>
    [Fact]
    public void The_recorder_cannot_approve_the_recorded_payment_at_the_save_guard()
    {
        using var context = Context();
        var row = Draft();
        row.Status = 2;
        row.RecordApproval = ExpensePaymentRecordApprovals.Pending;
        row.RecordedBy = "SENTETIK-recorder";
        row.RecordedAtUtc = DateTimeOffset.UnixEpoch;
        row.PaymentConfirmed = true;
        context.ExpensePayments.Attach(row);
        row.RecordApproval = ExpensePaymentRecordApprovals.Approved;
        row.ApprovedBy = row.RecordedBy;
        row.ApprovedAtUtc = DateTimeOffset.UnixEpoch;
        // The decision keeps the recorded version (Accounting binds to it); only the recorder as approver is refused here.

        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
        Assert.Contains("[ApprovedBy] <> [RecordedBy]", FinanceDbContext.ExpensePaymentStatusCheck, StringComparison.Ordinal);
    }

    /// <summary>A record-first decision keeps the recorded version Accounting binds to; stepping it is refused at the guard.</summary>
    [Fact]
    public void A_record_first_decision_keeps_the_recorded_version_at_the_save_guard()
    {
        ExpensePaymentRow Pending(FinanceDbContext context)
        {
            var row = Draft();
            row.Status = 2;
            row.RecordApproval = ExpensePaymentRecordApprovals.Pending;
            row.RecordedBy = "SENTETIK-recorder";
            row.RecordedAtUtc = DateTimeOffset.UnixEpoch;
            row.PaymentConfirmed = true;
            context.ExpensePayments.Add(row);
            context.SaveChanges();
            row.RecordApproval = ExpensePaymentRecordApprovals.Approved;
            row.ApprovedBy = "SENTETIK-checker";
            row.ApprovedAtUtc = DateTimeOffset.UnixEpoch;
            return row;
        }

        FinanceDbContext InMemory()
        {
            var company = new CompanyContext();
            company.Set(Company);
            return new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
                .UseInMemoryDatabase($"expense-record-first-version-{Guid.NewGuid():N}").Options, company);
        }

        using (var stepped = InMemory())
        {
            Pending(stepped).Version = 2;
            Assert.Throws<InvalidOperationException>(() => stepped.SaveChanges());
        }

        using var kept = InMemory();
        var row = Pending(kept);
        kept.SaveChanges();
        Assert.Equal((1L, ExpensePaymentRecordApprovals.Approved), (row.Version, row.RecordApproval));
    }

    [Fact]
    public void A_rejection_is_its_own_unique_append_only_record_and_the_recorder_cannot_reject()
    {
        using var context = Context();
        var entity = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(ExpensePaymentRejectionRow))!;

        Assert.Equal((FinanceDbContext.Schema, "ExpensePaymentRejections"), (entity.GetSchema(), entity.GetTableName()));
        Assert.Equal(FinanceDbContext.ExpensePaymentRejectionCheck,
            Assert.Single(entity.GetCheckConstraints(), check => check.Name == "CK_ExpensePaymentRejections_Shape").Sql);
        Assert.Contains("[RejectedBy] COLLATE Latin1_General_100_BIN2 <> [RecordedBy] COLLATE Latin1_General_100_BIN2",
            FinanceDbContext.ExpensePaymentRejectionCheck, StringComparison.Ordinal);
        var unique = Assert.Single(entity.GetIndexes(), index => index.GetDatabaseName() == "UX_ExpensePaymentRejections_Payment");
        Assert.True(unique.IsUnique);
        Assert.Equal(["CompanyId", "PaymentId"], unique.Properties.Select(property => property.Name).ToArray());
        Assert.Equal(typeof(string), entity.FindProperty(nameof(ExpensePaymentRejectionRow.AmountText))!.ClrType);
        Assert.Single(context.Model.FindEntityType(typeof(ExpensePaymentRejectionRow))!.GetDeclaredQueryFilters());

        var stored = new ExpensePaymentRejectionRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, PaymentId = Guid.NewGuid(), TreasuryAccountId = Guid.NewGuid(),
            CurrencyId = Guid.NewGuid(), AmountText = "10", OccurredOn = new DateOnly(2026, 12, 15), Reason = "SENTETIK",
            RecordedBy = "SENTETIK-recorder", RejectedBy = "SENTETIK-checker", RejectedAtUtc = DateTimeOffset.UnixEpoch,
            CorrelationId = "SENTETIK",
        };
        context.ExpensePaymentRejections.Attach(stored);
        stored.Reason = "SENTETIK degisti";
        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
    }

    [Fact]
    public void The_record_approval_migration_is_pure_ddl_up_and_its_rollback_refuses_first_while_record_first_rows_exist()
    {
        using var context = Context();
        Assert.Contains("20261215110653_AddExpensePaymentRecordApproval", context.Database.GetMigrations());
        var migration = new AddExpensePaymentRecordApproval();

        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        var column = Assert.Single(migration.UpOperations.OfType<AddColumnOperation>());
        Assert.Equal(("ExpensePayments", nameof(ExpensePaymentRow.RecordApproval), true), (column.Table, column.Name, column.IsNullable));
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52596", guard, StringComparison.Ordinal);
        Assert.Contains("[finance].[ExpensePaymentRejections]", guard, StringComparison.Ordinal);
        Assert.Contains("THROW 52597", guard, StringComparison.Ordinal);
        Assert.Contains("[RecordApproval] IS NOT NULL", guard, StringComparison.Ordinal);
        Assert.Contains("forward fix", guard, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Fact]
    public void The_advance_cancellation_and_reversal_migration_is_pure_ddl_up_and_its_rollback_refuses_first_while_one_exists()
    {
        // FNS-D252: the model holds the two new checks and nothing is pending (FNS-D284's migration follows it).
        using var context = Context();
        Assert.Equal("20261223170433_AddEmployeeAdvanceCancellationAndReversal", context.Database.GetMigrations().SkipLast(8).Last());
        var migration = new AddEmployeeAdvanceCancellationAndReversal();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        Assert.Equal(["CancelReason", "CancelledAtUtc", "CancelledBy", "ReversalReason", "ReversedAtUtc", "ReversedBy"],
            migration.UpOperations.OfType<AddColumnOperation>().Select(x => x.Name).Order(StringComparer.Ordinal));
        Assert.All(migration.UpOperations.OfType<AddColumnOperation>(), column => Assert.True(column.IsNullable));
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52735", guard, StringComparison.Ordinal);
        Assert.Contains("[finance].[EmployeeAdvances] WITH (UPDLOCK, HOLDLOCK) WHERE [Status] = 3", guard, StringComparison.Ordinal);
        Assert.Contains("[finance].[EmployeeAdvanceMovements] WITH (UPDLOCK, HOLDLOCK) WHERE [Status] = 4", guard, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
        var checks = context.GetService<IDesignTimeModel>().Model.GetEntityTypes().SelectMany(x => x.GetCheckConstraints()).Select(x => x.Name).ToList();
        Assert.Contains("CK_EmployeeAdvances_Cancelled", checks);
        Assert.Contains("CK_EmployeeAdvanceMovements_Reversed", checks);
        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Fact]
    public void The_money_kept_migration_is_pure_ddl_up_and_its_rollback_refuses_first_while_a_kept_payment_exists()
    {
        // FNS-D284: a nullable day and refund reason, the widened decision check, the money-kept and
        // the record-reason checks.
        using var context = Context();
        Assert.Equal("20261224001423_AddEmployeeAdvancePaymentMoneyKept", context.Database.GetMigrations().SkipLast(5).Last());
        var migration = new AddEmployeeAdvancePaymentMoneyKept();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        Assert.Equal(["MoneyKeptOn", "RecordReason"],
            migration.UpOperations.OfType<AddColumnOperation>().Select(x => x.Name).Order(StringComparer.Ordinal));
        Assert.All(migration.UpOperations.OfType<AddColumnOperation>(), column => Assert.True(column.IsNullable));
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52768", guard, StringComparison.Ordinal);
        Assert.Contains("[finance].[EmployeeAdvanceMovements] WITH (UPDLOCK, HOLDLOCK) WHERE [Status] = 5 OR [RecordReason] IS NOT NULL", guard,
            StringComparison.Ordinal);
        Assert.Contains("OR ([Status] = 3 AND [Kind] = 2 AND [ReversalOn] IS NULL)", guard, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
        var checks = context.GetService<IDesignTimeModel>().Model.GetEntityTypes().SelectMany(x => x.GetCheckConstraints())
            .ToDictionary(x => x.Name!, x => x.Sql);
        Assert.Equal("([Status] = 5 AND [MoneyKeptOn] IS NOT NULL AND [MoneyKeptOn] >= [OccurredOn]) OR ([Status] <> 5 AND [MoneyKeptOn] IS NULL)",
            checks["CK_EmployeeAdvanceMovements_MoneyKept"]);
        Assert.Contains("OR ([Status] = 5 AND [Version] = 2 AND [Kind] = 1 AND [DecidedBy] IS NOT NULL ", checks["CK_EmployeeAdvanceMovements_Decision"],
            StringComparison.Ordinal);
        Assert.Equal("[RecordReason] IS NULL OR ([Kind] = 2 AND LEN(LTRIM(RTRIM([RecordReason]))) > 0)",
            checks["CK_EmployeeAdvanceMovements_RecordReason"]);
        Assert.False(context.Database.HasPendingModelChanges());
    }

    private static ExpensePaymentRow Draft() => new()
    {
        Id = Guid.NewGuid(), CompanyId = Company, Version = 1, SourceKind = 1, TreasuryAccountId = Guid.NewGuid(),
        ExpenseItemId = Guid.NewGuid(), CurrencyId = Guid.NewGuid(), AmountText = "10", ProfileId = "p",
        ProfileVersion = "1", OccurredOn = new DateOnly(2026, 11, 10), Description = "SENTETIK gider",
        Status = 0, PreparedBy = "SENTETIK-maker", PreparedAtUtc = DateTimeOffset.UnixEpoch,
    };

    private static FinanceDbContext Context()
    {
        var company = new CompanyContext();
        company.Set(Company);
        var options = new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;")
            .Options;
        return new FinanceDbContext(options, company);
    }
}
