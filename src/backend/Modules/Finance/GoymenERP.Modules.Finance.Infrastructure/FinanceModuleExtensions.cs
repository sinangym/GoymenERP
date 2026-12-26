using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Ai;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// Finance's persistence and service registration (FIN-T04b). The host calls
/// <see cref="AddFinancePersistence"/> (with Audit's interceptor through its
/// <c>configureDbContext</c>), <see cref="AddFinanceServices"/> and
/// <see cref="InitializeFinancePersistenceAsync"/>; that wiring is the central writer's.
/// </summary>
public static class FinanceModuleExtensions
{
    public static IServiceCollection AddFinancePersistence(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<IServiceProvider, DbContextOptionsBuilder>? configureDbContext = null)
    {
        var provider = configuration["DB_PROVIDER"] ?? "SqlServer";
        if (!string.Equals(provider, "SqlServer", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Desteklenmeyen veritabanı sağlayıcısı: {provider}");
        }

        var connectionString = configuration["DB_CONNECTION_STRING"]
            ?? configuration.GetConnectionString("GoymenErp");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "SQL Server bağlantı dizesi DB_CONNECTION_STRING secret/env değeriyle tanımlanmalıdır.");
        }

        services.AddDbContext<FinanceDbContext>((serviceProvider, options) =>
        {
            options.UseSqlServer(
                connectionString,
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema));
            // YOL-D259: every Finance save is judged against the opening cut-off (FinanceOpeningCutoffGuard).
            options.AddInterceptors(new FinanceOpeningCutoffGuard(serviceProvider));
            configureDbContext?.Invoke(serviceProvider, options);
        });
        services.TryAddSingleton(TimeProvider.System);
        return services;
    }

    /// <summary>
    /// FIN-T04b: the real Finance services behind the HTTP surface, replacing the host's unavailable
    /// permission port and bank reader. Every piece is per request (scoped):
    /// <list type="bullet">
    /// <item><see cref="FinancePermissionPort"/>: fresh #276 measurements of the Finance names;</item>
    /// <item><see cref="FinanceBankAccountService"/>: the persisted bank-account reader and master (FS0;
    /// FIN-UI-1), each write audited with the roles of its own permission;</item>
    /// <item><see cref="ReceiptDraftService"/>: the draft service, bound to the Finance money operation
    /// key, audited with the roles that granted the save.</item>
    /// </list>
    /// Needs <see cref="AddFinancePersistence"/>, Audit's collector, the Settings provider and the
    /// Finance party-account port from the host. Without a Settings candidate reader the currency
    /// answer stays unavailable, never a default.
    /// </summary>
    public static IServiceCollection AddFinanceServices(this IServiceCollection services)
    {
        services.AddScoped<FinancePermissionPort>();
        services.AddScoped<IFinancePermissionPort>(provider => provider.GetRequiredService<FinancePermissionPort>());
        // The services are built by the factories below, so no registration statement of this module names
        // the company context: the host's scoped ICompanyContext is resolved, never registered, here.
        services.AddScoped(CreateBankAccountService);
        services.AddScoped<IFinanceBankAccountReader>(provider => provider.GetRequiredService<FinanceBankAccountService>());
        services.AddScoped<IFinanceBankAccountMaster>(provider => provider.GetRequiredService<FinanceBankAccountService>());
        // API-30: the cash account (kasa) master; a definition only, audited with the roles of its own permission.
        services.AddScoped<IFinanceCashAccountMaster>(CreateCashAccountService);
        // FNS-D102: the real internal ledger, including approved openings, protects passivation in the
        // same serializable transaction. The historical fail-closed fallback types are never preferred.
        services.TryAddScoped<IFinanceCashAccountBalanceReader, TreasuryMovementAwareCashAccountBalanceReader>();
        services.TryAddScoped<IFinanceCashAccountBalanceReader, ExpensePaymentAwareCashAccountBalanceReader>();
        services.TryAddScoped<IFinanceCashAccountBalanceReader, NoCashMovementBalanceReader>();
        // API-85a (F018 §L1; FNS-D27/D27a): the party credit limit master. The Sales risk port below reads its
        // effective record; it moves no money.
        services.AddScoped<IFinancePartyCreditLimitMaster>(CreatePartyCreditLimitService);
        // Peşin müşteri kuralı: the working terms master shares the credit limit master's core (fences,
        // party check, envelopes); the Sales read port answers Finance's own records only.
        services.AddScoped<IFinancePartyWorkingTermsMaster>(CreatePartyCreditLimitCore);
        services.AddScoped<IFinancePartyWorkingTermsReadV1>(provider => new FinancePartyWorkingTermsReadV1(
            provider.GetRequiredService<FinanceDbContext>(), provider.GetRequiredService<ICompanyContext>()));
        // YOL-D76: the customer credit limit opening batch (hash-bound file, preparer ≠ approver).
        services.AddScoped<IFinanceCreditLimitOpeningBatchServiceV1>(provider =>
        {
            var companyContext = provider.GetRequiredService<ICompanyContext>();
            var currentUser = provider.GetRequiredService<ICurrentUser>();
            return new FinanceCreditLimitOpeningBatchService(
                provider.GetRequiredService<FinanceDbContext>(),
                provider.GetRequiredService<IFinanceOpeningPartyCodePortV1>(),
                provider.GetService<ISettingsMoneyCandidateReader>()
                    ?? new UnavailableSettingsPrerequisiteProvider(companyContext, currentUser),
                companyContext,
                currentUser,
                provider.GetRequiredService<IErpAuthorityRevalidationService>(),
                provider.GetRequiredService<IAuditEventCollector>(),
                provider.GetRequiredService<ICorrelationContext>(),
                provider.GetRequiredService<TimeProvider>());
        });
        // P2-e: the open receivables/payables opening batches; the Settings opening period gate is the same reader the
        // single-amount openings use (UnavailableFinanceOpeningPeriodReader until the Settings adapter registers).
        services.AddScoped<IFinanceOpenItemOpeningBatchServiceV1>(provider =>
        {
            var companyContext = provider.GetRequiredService<ICompanyContext>();
            var currentUser = provider.GetRequiredService<ICurrentUser>();
            return new FinanceOpenItemOpeningBatchService(
                provider.GetRequiredService<FinanceDbContext>(),
                provider.GetRequiredService<IFinanceOpeningPartyCodePortV1>(),
                provider.GetService<ISettingsMoneyCandidateReader>()
                    ?? new UnavailableSettingsPrerequisiteProvider(companyContext, currentUser),
                provider.GetRequiredService<IFinanceOpeningPeriodReader>(),
                companyContext,
                currentUser,
                provider.GetRequiredService<IErpAuthorityRevalidationService>(),
                provider.GetRequiredService<IAuditEventCollector>(),
                provider.GetRequiredService<ICorrelationContext>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<IFinanceOpeningJournalGateReadPortV1>(),
                provider.GetRequiredService<IFinanceOpeningLateTransferDeadlineReadPortV1>(),
                provider.GetService<IFinanceOpeningCutoffDateReadPortV1>(),
                provider.GetService<IFinanceOpeningReleaseReadPortV1>(),
                provider.GetService<IFinanceOpeningLedgerPeriodPortV1>());
        });
        // Q-04 B: the cash/bank opening balance batch (hash-bound file, preparer ≠ approver); the same Settings opening period
        // reader and money currency candidates the single-amount openings use.
        services.AddScoped<IFinanceTreasuryOpeningBatchServiceV1>(provider =>
        {
            var companyContext = provider.GetRequiredService<ICompanyContext>();
            var currentUser = provider.GetRequiredService<ICurrentUser>();
            return new FinanceTreasuryOpeningBatchService(
                provider.GetRequiredService<FinanceDbContext>(),
                provider.GetService<ISettingsMoneyCandidateReader>()
                    ?? new UnavailableSettingsPrerequisiteProvider(companyContext, currentUser),
                provider.GetRequiredService<IFinanceOpeningPeriodReader>(),
                companyContext,
                currentUser,
                provider.GetRequiredService<IErpAuthorityRevalidationService>(),
                provider.GetRequiredService<IAuditEventCollector>(),
                provider.GetRequiredService<ICorrelationContext>(),
                provider.GetRequiredService<TimeProvider>());
        });
        // P2-f2: the cheque / note opening batches (the Cek_Senet sheet); the same opening period gate, the Settings money
        // currencies and the Settings money profile of the opening date.
        services.AddScoped<IFinanceInstrumentOpeningBatchServiceV1>(provider =>
        {
            var companyContext = provider.GetRequiredService<ICompanyContext>();
            var currentUser = provider.GetRequiredService<ICurrentUser>();
            return new FinanceInstrumentOpeningBatchService(
                provider.GetRequiredService<FinanceDbContext>(),
                provider.GetRequiredService<IFinanceOpeningPartyCodePortV1>(),
                provider.GetService<ISettingsMoneyCandidateReader>()
                    ?? new UnavailableSettingsPrerequisiteProvider(companyContext, currentUser),
                provider.GetRequiredService<ISettingsPrerequisiteProvider>(),
                provider.GetRequiredService<IFinanceOpeningPeriodReader>(),
                companyContext,
                currentUser,
                provider.GetRequiredService<IErpAuthorityRevalidationService>(),
                provider.GetRequiredService<IAuditEventCollector>(),
                provider.GetRequiredService<ICorrelationContext>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<IFinanceOpeningJournalGateReadPortV1>(),
                provider.GetRequiredService<IFinanceOpeningLateTransferDeadlineReadPortV1>(),
                provider.GetService<IFinanceOpeningCutoffDateReadPortV1>(),
                provider.GetService<IFinanceOpeningReleaseReadPortV1>(),
                provider.GetService<IFinanceOpeningLedgerPeriodPortV1>());
        });
        // FNS-D310: the approved late ledger day of waiting opening lines, and what Accounting's opening voucher reads.
        services.AddScoped<IFinanceOpeningLateLedgerServiceV1>(provider => new FinanceOpeningLateLedgerServiceV1(
            provider.GetRequiredService<FinanceDbContext>(),
            provider.GetRequiredService<ICompanyContext>(),
            provider.GetRequiredService<ICurrentUser>(),
            provider.GetRequiredService<IErpAuthorityRevalidationService>(),
            provider.GetRequiredService<IAuditEventCollector>(),
            provider.GetRequiredService<ICorrelationContext>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetService<IFinanceOpeningCutoffDateReadPortV1>(),
            provider.GetService<IFinanceOpeningReleaseReadPortV1>(),
            provider.GetService<IFinanceOpeningLateTransferDeadlineReadPortV1>(),
            provider.GetService<IFinanceOpeningLedgerPeriodPortV1>()));
        services.AddScoped<IFinanceOpeningVoucherSourceReadPortV1, FinanceOpeningVoucherSourceReadPortV1>();
        // API-85b (F018 §L2; FNS-D57/D31/D58): the customer collateral master, one step. The type and its rate are
        // Settings' (FNS-D31); until a Settings adapter registers its catalog the default answers Unavailable, so a
        // record and the weighted collateral fail closed.
        services.TryAddScoped<IFinanceCollateralTypeCatalogReader>(CreateCollateralTypeCatalogReader);
        services.AddScoped(CreatePartyCollateralService);
        services.AddScoped<IFinancePartyCollateralMaster>(provider => provider.GetRequiredService<FinancePartyCollateralService>());
        services.AddScoped<IFinanceCollateralBankCandidatesV1>(provider => provider.GetRequiredService<FinancePartyCollateralService>());
        // FIN-S9 (FNS-D23): the opening balances, proposed and approved by two people while the Settings opening period
        // is open. Until a Settings adapter registers its reader the default answers Unavailable: every proposal and
        // decision fails closed and the period is never assumed open. Approval records one opening ledger movement.
        services.TryAddScoped<IFinanceOpeningPeriodReader, UnavailableFinanceOpeningPeriodReader>();
        // Q-19 küçük paket (a): the approved opening cutoff date (Accounting's definition, through a host adapter). Until a
        // host registers one the default answers Unavailable (not_registered): no date is assumed.
        services.TryAddScoped<IFinanceOpeningCutoffDateReadPortV1, UnavailableFinanceOpeningCutoffDateReadPort>();
        // YOL-D259: for the opening lane, the admitted invoices a cut-off date would judge (count and document date range).
        services.TryAddScoped<IFinanceOpeningCutoffDependentAcceptanceReadPortV1, FinanceOpeningCutoffDependentAcceptanceReadPort>();
        // kural + YOL-D152: the late-transfer last day comes from Settings through a host adapter (not yet); until then
        // the default answers Unavailable (not_registered) and the exception stays closed.
        services.TryAddScoped<IFinanceOpeningLateTransferDeadlineReadPortV1, UnregisteredFinanceOpeningLateTransferDeadlineReadPortV1>();
        // kural: whether the opening journal is posted (the gate released), from Accounting through a host adapter; until
        // then the default answers Unavailable (not_registered) and no opening batch is submitted or approved. The screens'
        // read of the late-transfer state uses the same two ports.
        services.TryAddScoped<IFinanceOpeningJournalGateReadPortV1, UnregisteredFinanceOpeningJournalGateReadPortV1>();
        services.AddScoped<IFinanceOpeningLateTransferServiceV1, FinanceOpeningLateTransferService>();
        services.AddScoped<IFinanceOpeningBalanceService>(provider => CreateOpeningBalanceService(provider).WithApprovalSafety());
        // FIN-SC47 (FNS-D87/FNS-D88/FNS-D93/FNS-D94): the credit account with its imported plan; no grant.
        services.AddScoped<IFinanceCreditAccountService>(CreateCreditAccountService);
        services.TryAddScoped<IFinanceCreditAccountingPeriodPortV1, UnavailableFinanceCreditAccountingPeriodPortV1>();
        services.AddScoped<IFinanceCreditMovementServiceV1>(provider => CreateCreditMovementService(provider).WithApprovalSafety());
        services.AddScoped<IFinanceCreditLimitServiceV1>(provider => CreateCreditLimitService(provider).WithApprovalSafety());
        // F018 §L3 (FNS-D27 (2), FNS-D31 (4)): the Cari card's Finance panel read — the credit limit, open receivables,
        // collateral, its utilization and the documentary risk from the calculators above. It writes nothing.
        services.AddScoped<IFinancePartyCreditPanelReader>(CreatePartyCreditPanelService);
        services.AddScoped<IManualReceiptService>(CreateReceiptDraftService);
        // E-35 (FNS-D207/D210/D211): approving or rejecting a recorded cash receipt is the receipt owner's own command.
        services.AddScoped<ICashReceiptApprovalService>(CreateReceiptDraftService);
        // FNS-D263: the open advances a receipt may pay back or whose total is confirmed; the receipt form's own read.
        services.AddScoped<IReceiptOpenAdvanceReader>(CreateReceiptDraftService);
        services.TryAddScoped<IManualBankPaymentDocumentValidationPort,
            UnavailableManualBankPaymentDocumentValidationPort>();
        services.AddScoped<IManualBankPaymentService>(CreateManualBankPaymentService);
        // Refund cancel/reject slice (S10 tren): the same core, its own transaction per command (no owned approval wrapper).
        services.AddScoped<IManualBankPaymentClosureServiceV1>(CreateManualBankPaymentCore);
        // KIM-D64 (AG-034): the party's payments not yet recorded, listed beside a pending cari IBAN change. Read only.
        services.AddScoped<IManualBankPaymentPartyPendingReadV1>(CreateManualBankPaymentCore);
        // W1-A (AI-D31, AI-D32): read-only Work inbox sources over Finance's own pending approvals. They decide nothing.
        services.AddScoped<WorkInbox.FinanceWorkInboxFence>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.FinancePartyCreditLimitWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.FinanceManualBankPaymentWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.FinanceOfficialSalesInvoiceWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.FinanceManualBankPaymentReversalWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.FinanceManualReceiptReversalWorkInboxSourceV1>();
        // E-35 (FNS-D207/D210): recorded cash receipts waiting for the second person (finance.manual-receipt.approve).
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.FinanceCashReceiptWorkInboxSourceV1>();
        // FNS-D208/D210: recorded virmans waiting for the second person (finance.cash-transfers.approve).
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.FinanceCashTransferWorkInboxSourceV1>();
        // İP-15 3a-2: the expense claims waiting for their first or second decision (Onaylarım).
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.FinanceExpenseClaimWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.FinanceExpensePaymentWorkInboxSourceV1>();
        // FNS-D208/D210: recorded expense payments waiting for the second person (finance.expense-payment.approve).
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.FinanceRecordedExpensePaymentWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.FinanceBankAccountWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.FinanceBankAccountIbanChangeWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.FinanceCreditAccountWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.FinanceBankCreditLimitWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.FinanceCreditMovementWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.FinanceOpeningBalanceWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.FinanceOpeningBalanceReversalWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.FinanceCashExchangeBookValueWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.FinanceCashAccountWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.FinanceCashAccountPassivationWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.FinanceCashAccountReactivationWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.FinanceSupplierAdvanceOffsetWorkInboxSourceV1>();
        // FNS-D51/KIM-D49: the existing Settings expense-type owner, without a seeded fallback. FNS-D102 uses the internal ledger, protected together with
        // each outgoing record in a serializable Finance transaction; unavailable never means sufficient.
        services.TryAddScoped<IFinanceExpenseItemCatalog, SettingsFinanceExpenseItemCatalog>();
        services.TryAddScoped<IFinanceTreasuryBalanceGuard, InternalLedgerTreasuryBalanceGuard>();
        services.AddScoped<IExpensePaymentService>(provider => CreateExpensePaymentService(provider).WithApprovalSafety());
        // FNS-D208/D210/D213/D215: the decision after a record-first expense payment is the payment owner's own command.
        services.AddScoped<IExpensePaymentRecordApprovalService>(CreateExpensePaymentService);
        // FNS-D24 (API-32/34): the transfer between two treasury accounts, one record for both legs. The currency
        // exchange is fail-closed until its rate rule is decided (NEEDS-SINAN); every commit needs the treasury
        // balance guard above to answer Sufficient (FNS-D11).
        services.TryAddScoped<IFinanceCurrencyExchangeRateRule, UnavailableCurrencyExchangeRateRule>();
        services.AddScoped<ICashTransferService>(CreateCashTransferService);
        // FNS-D208/D210/D213/D215: approving or rejecting a recorded virman is the transfer owner's own command.
        services.AddScoped<ICashTransferApprovalService>(CreateCashTransferApprovalService);
        services.AddScoped<IReversalProposalService>(provider =>
            CreateReversalProposalService(provider).WithApprovalSafety());
        services.AddScoped<IPaymentReversalProposalService>(provider =>
            CreatePaymentReversalProposalService(provider).WithApprovalSafety());
        services.AddScoped<IFinanceAllocationService>(CreateAllocationService);
        services.AddScoped<IFinanceAllocationReadService, FinanceAllocationReadService>();
        // F3a / API-20: a recorded payment applied to payable items, behind the same allocation permissions.
        services.AddScoped<IFinancePaymentAllocationService>(CreatePaymentAllocationService);
        services.AddScoped<IFinanceRealizedExchangeCompletionServiceV1>(CreateRealizedExchangeCompletionService);
        services.AddScoped<IFinancePaymentAllocationReadService, FinancePaymentAllocationReadService>();
        services.AddScoped<IFinanceOpenItemReadServiceV1, FinanceOpenItemReadService>();
        services.AddScoped<IFinanceJournalSourceHoldPortV1, FinanceJournalSourceHoldPortV1>();
        services.AddScoped<IFinanceSalesInvoiceSettlementPortV1, FinanceSalesInvoiceSettlementReaderV1>();
        // MOD-01: the Sales-declared customer risk-input port, answered from Finance's own open items, (API-85a) the
        // effective credit limit record and (API-85b) the held received collaterals weighted by the Settings type rate
        // at read time. It carries no authority; the Sales risk read measures its own.
        services.AddScoped<FinanceSalesPartyRiskReadPortV1>(CreateSalesPartyRiskReadPort);
        services.AddScoped<ISalesPartyRiskReadPortV1>(provider => provider.GetRequiredService<FinanceSalesPartyRiskReadPortV1>());
        // AG-078 (c): the TL equivalent of a published party movement, for a consumer completing a Pending event.
        services.AddScoped<IFinancePartyMovementTlReadPortV1, FinancePartyMovementTlReadPortV1>();
        services.AddScoped<ISalesPartyRiskReadPortV2>(provider => provider.GetRequiredService<FinanceSalesPartyRiskReadPortV1>());
        // Cash cover: the collected money a customer account may still use and its overdue debt in one currency, from the
        // risk port's own helpers (Pending cash receipts left out). No authority, no write; the consumer fences around it.
        services.AddScoped<IFinancePartyCashCoverReadV1>(provider => new FinancePartyCashCoverReadV1(
            provider.GetRequiredService<FinanceDbContext>(), provider.GetRequiredService<ICompanyContext>()));
        // FIN-S6 (F-005 D3): the official sales invoice record read by official number + ETTN over Finance's own store,
        // and the Sales-declared API-35 port answered from it (approved records only). Neither carries authority; the
        // Sales match measures its own.
        services.AddScoped<IFinanceOfficialSalesInvoiceReadPortV1>(CreateOfficialSalesInvoiceReadPort);
        services.AddScoped<ISalesOfficialInvoiceReadPortV1>(provider => new FinanceSalesOfficialInvoiceReadPortV1(
            provider.GetRequiredService<IFinanceOfficialSalesInvoiceReadPortV1>()));
        // DEC-FIN-016 first release: the customer cheque / note portfolio, on the same owners and period rule.
        services.AddScoped<ICustomerInstrumentService>(CreateCustomerInstrumentService);
        // FNS-D276: the revoked endorsement settlement review list (read-only, the portfolio's read permission).
        services.AddScoped<ICustomerInstrumentSettlementReviewService, CustomerInstrumentSettlementReviewService>();
        // P2-f1c (SINAN-CEVAP 7568133617 item 2): the endorsement as an F-03 source, behind the allocation permissions.
        services.AddScoped<ICustomerInstrumentAllocationService>(CreateCustomerInstrumentAllocationService);
        // P2-f1b (FNS-D134): the given (own) cheque / note register; issue closes the supplier's debt, pay is the bank outflow.
        services.AddScoped<IGivenInstrumentService>(CreateGivenInstrumentService);
        // The first-release party ledger (cari hesap ekstresi): a read over the recorded facts above, no writer.
        services.AddScoped<IPartyLedgerService>(CreatePartyLedgerService);
        // B-05 / M-03 (FNS-D14, KLN-D3): the party-account read port (Cari Hesaplar list, one account's summary and open
        // items) over the same sub-ledger and the same two ledger authorities; no writer, no new master.
        services.AddScoped<IPartyLedgerReadServiceV1>(CreatePartyLedgerReadService);
        // YOL-D143: the report centre's party balance list, each account by the same all-time summary rule
        // and each currency's TL figure by the same calculator. It carries no authority; the report centre fences.
        services.AddScoped<IFinancePartyBalanceListReadPortV1>(CreatePartyBalanceListReadPort);
        // İP-08 / M1: the company's party balance through a date, from the party ledger's own boundary
        // read of every party account with a recorded fact; the same two ledger authorities; read-only.
        services.AddScoped<IFinancePartyBalanceAsOfReadV1>(provider => new FinancePartyBalanceAsOfReadService(
            provider.GetRequiredService<FinanceDbContext>(),
            provider.GetRequiredService<ICompanyContext>(),
            provider.GetRequiredService<ICurrentUser>(),
            provider.GetRequiredService<FinancePermissionPort>()));
        services.AddScoped<IFinanceFxValuationServiceV1>(CreateFxValuationService);
        // FX-E (FNS-D162): the realized exchange difference report and invoice candidates over the stored facts; read-only.
        services.AddScoped<IFinanceRealizedExchangeDifferenceReportServiceV1>(provider =>
            new FinanceRealizedExchangeDifferenceReportService(
                provider.GetRequiredService<FinanceDbContext>(),
                provider.GetRequiredService<ICompanyContext>(),
                provider.GetRequiredService<ICurrentUser>(),
                provider.GetRequiredService<FinancePermissionPort>()));
        // FX-F (FNS-D157/D144): the approved party offset (cari mahsup); no money movement, maker-checker.
        services.AddScoped<IFinancePartyOffsetServiceV1>(CreatePartyOffsetService);
        // AG-043 (FNS-D144): supplier advance link and offset decision; the purchase order read is Purchasing's port
        // (absent until the host composes it: a link is then refused as unavailable, nothing is guessed).
        services.AddScoped<IFinanceSupplierAdvanceServiceV1>(CreateSupplierAdvanceService);
        services.AddScoped<IFinanceDbsServiceV1>(CreateDbsService);
        services.AddScoped<IFinanceCompanyCardServiceV1>(CreateCompanyCardService);
        // FIN-T05: the Record's period gate. K1 (#66 5748258299) answered it — occurredOn decides — but the rule
        // that maps the date reads Accounting's period port, which this module cannot see. So the HOST registers
        // OccurredOnFinanceRecordPeriodRule before calling this method and the TryAdd below then does nothing;
        // a composition that registers none still gets the undecided rule, which refuses every Record rather
        // than guessing a period.
        services.TryAddSingleton<IFinanceRecordPeriodRule, UndecidedFinanceRecordPeriodRule>();
        services.AddScoped<IFinanceReversalAllocationGate, FinanceAllocationReversalGate>();
        // WP-A3c: Finance READ tools for the AI catalog. Registration only makes them candidates of the default-deny
        // catalog; Ai:AllowedTools stays empty, and each call still needs ai.panel.use plus the tool's own read grants.
        services.AddScoped<IAiOwnerToolV1>(provider => new FinanceDueOpenItemsAiTool(
            provider.GetRequiredService<IFinanceOpenItemReadServiceV1>(), provider.GetRequiredService<TimeProvider>(),
            provider.GetService<ISettingsMoneyCandidateReader>()));
        services.AddScoped<IAiOwnerToolV1>(provider => new FinanceDueCustomerInstrumentsAiTool(
            provider.GetRequiredService<ICustomerInstrumentService>(), provider.GetRequiredService<TimeProvider>(),
            provider.GetService<ISettingsMoneyCandidateReader>()));
        // AI-D43: the treasury balance comes from the internal Finance ledger through its own authorized read; the
        // latest bank statement (WP12, registered by the host) only adds the difference warning.
        services.AddScoped<IFinanceTreasuryBalanceReadV1, FinanceTreasuryBalanceReadService>();
        services.AddScoped<IAiOwnerToolV1>(provider => new FinanceTreasuryAccountsAiTool(
            provider.GetRequiredService<IFinanceBankAccountReader>(), provider.GetRequiredService<IFinanceCashAccountMaster>(),
            provider.GetRequiredService<IFinanceTreasuryBalanceReadV1>(), provider.GetRequiredService<TimeProvider>(),
            provider.GetService<ISettingsMoneyCandidateReader>(), provider.GetService<IFinanceBankStatementImportServiceV1>()));
        services.TryAddSingleton(TimeProvider.System);
        return services;
    }

    private static FinancePartyCreditPanelService CreatePartyCreditPanelService(IServiceProvider provider) =>
        new FinancePartyCreditPanelService(
            provider.GetRequiredService<FinanceDbContext>(),
            provider.GetRequiredService<ICompanyContext>(),
            provider.GetRequiredService<ICurrentUser>(),
            provider.GetRequiredService<FinancePermissionPort>(),
            provider.GetRequiredService<IFinancePartyAccountPort>(),
            provider.GetRequiredService<IFinanceCollateralTypeCatalogReader>(),
            provider.GetRequiredService<TimeProvider>(), provider.GetService<IFinanceCollateralPolicyReaderV1>());

    private static FinanceSalesPartyRiskReadPortV1 CreateSalesPartyRiskReadPort(IServiceProvider provider) =>
        new FinanceSalesPartyRiskReadPortV1(
            provider.GetRequiredService<FinanceDbContext>(),
            provider.GetRequiredService<ICompanyContext>(),
            provider.GetRequiredService<IFinanceCollateralTypeCatalogReader>(),
            provider.GetRequiredService<TimeProvider>(), provider.GetService<IFinanceCollateralPolicyReaderV1>());

    private static FinanceOfficialSalesInvoiceReadPortV1 CreateOfficialSalesInvoiceReadPort(IServiceProvider provider) =>
        new FinanceOfficialSalesInvoiceReadPortV1(
            provider.GetRequiredService<FinanceDbContext>(),
            provider.GetRequiredService<ICompanyContext>());

    private static FinanceBankAccountService CreateBankAccountService(IServiceProvider provider)
    {
        var companyContext = provider.GetRequiredService<ICompanyContext>();
        var currentUser = provider.GetRequiredService<ICurrentUser>();
        var permissions = provider.GetRequiredService<FinancePermissionPort>();
        return new FinanceBankAccountService(
            provider.GetRequiredService<FinanceDbContext>(),
            companyContext,
            currentUser,
            permissions,
            provider.GetService<ISettingsMoneyCandidateReader>()
                ?? new UnavailableSettingsPrerequisiteProvider(companyContext, currentUser),
            provider.GetRequiredService<IAuditEventCollector>(),
            new FinanceBankAccountEnvelopes(
                Envelope(provider, ErpPermissions.FinanceBankAccountPropose, permissions, FinanceAction.ProposeBankAccount),
                Envelope(provider, ErpPermissions.FinanceBankAccountApprove, permissions, FinanceAction.ApproveBankAccount)),
            provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<IAuditTransactionWriterV1>());
    }

    private static FinanceCashAccountService CreateCashAccountService(IServiceProvider provider)
    {
        var companyContext = provider.GetRequiredService<ICompanyContext>();
        var currentUser = provider.GetRequiredService<ICurrentUser>();
        var permissions = provider.GetRequiredService<FinancePermissionPort>();
        return new FinanceCashAccountService(
            provider.GetRequiredService<FinanceDbContext>(),
            companyContext,
            currentUser,
            permissions,
            provider.GetService<ISettingsMoneyCandidateReader>()
                ?? new UnavailableSettingsPrerequisiteProvider(companyContext, currentUser),
            provider.GetRequiredService<IAuditEventCollector>(),
            new FinanceCashAccountEnvelopes(
                Envelope(provider, ErpPermissions.FinanceCashAccountPropose, permissions, FinanceAction.ProposeCashAccount),
                Envelope(provider, ErpPermissions.FinanceCashAccountApprove, permissions, FinanceAction.ApproveCashAccount),
                Envelope(provider, ErpPermissions.FinanceCashAccountPassivationPropose, permissions,
                    FinanceAction.ProposeCashAccountPassivation),
                Envelope(provider, ErpPermissions.FinanceCashAccountPassivationApprove, permissions,
                    FinanceAction.ApproveCashAccountPassivation),
                Envelope(provider, ErpPermissions.FinanceCashAccountReactivationPropose, permissions,
                    FinanceAction.ProposeCashAccountReactivation),
                Envelope(provider, ErpPermissions.FinanceCashAccountReactivationApprove, permissions,
                    FinanceAction.ApproveCashAccountReactivation)),
            provider.GetRequiredService<IFinanceCashAccountBalanceReader>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<IAuditTransactionWriterV1>());
    }

    private static IFinancePartyCreditLimitMaster CreatePartyCreditLimitService(IServiceProvider provider) =>
        new GuardedFinancePartyCreditLimitService(CreatePartyCreditLimitCore(provider), provider.GetService<IAuditTransactionWriterV1>());

    private static FinancePartyCreditLimitService CreatePartyCreditLimitCore(IServiceProvider provider)
    {
        var companyContext = provider.GetRequiredService<ICompanyContext>();
        var currentUser = provider.GetRequiredService<ICurrentUser>();
        var permissions = provider.GetRequiredService<FinancePermissionPort>();
        var core = new FinancePartyCreditLimitService(
            provider.GetRequiredService<FinanceDbContext>(),
            companyContext,
            currentUser,
            permissions,
            provider.GetService<ISettingsMoneyCandidateReader>()
                ?? new UnavailableSettingsPrerequisiteProvider(companyContext, currentUser),
            provider.GetRequiredService<IFinancePartyAccountPort>(),
            provider.GetRequiredService<IAuditEventCollector>(),
            new FinancePartyCreditLimitEnvelopes(
                Envelope(provider, ErpPermissions.FinanceCreditLimitsPropose, permissions, FinanceAction.ProposeCreditLimit),
                Envelope(provider, ErpPermissions.FinanceCreditLimitsApprove, permissions, FinanceAction.ApproveCreditLimit)),
            provider.GetRequiredService<TimeProvider>());
        return core;
    }

    private static FinancePartyCollateralService CreatePartyCollateralService(IServiceProvider provider)
    {
        var companyContext = provider.GetRequiredService<ICompanyContext>();
        var currentUser = provider.GetRequiredService<ICurrentUser>();
        var permissions = provider.GetRequiredService<FinancePermissionPort>();
        return new FinancePartyCollateralService(
            provider.GetRequiredService<FinanceDbContext>(),
            companyContext,
            currentUser,
            permissions,
            provider.GetService<ISettingsMoneyCandidateReader>()
                ?? new UnavailableSettingsPrerequisiteProvider(companyContext, currentUser),
            provider.GetRequiredService<IFinancePartyAccountPort>(),
            provider.GetRequiredService<IFinanceCollateralTypeCatalogReader>(),
            provider.GetRequiredService<IAuditEventCollector>(),
            new FinancePartyCollateralEnvelopes(
                Envelope(provider, ErpPermissions.FinanceCollateralsRecord, permissions, FinanceAction.RecordCollateral)),
            provider.GetRequiredService<TimeProvider>(), provider.GetService<IFinanceCollateralPolicyReaderV1>(),
            provider.GetService<IAuditTransactionWriterV1>());
    }

    private static FinanceOpeningBalanceService CreateOpeningBalanceService(IServiceProvider provider)
    {
        var companyContext = provider.GetRequiredService<ICompanyContext>();
        var currentUser = provider.GetRequiredService<ICurrentUser>();
        var permissions = provider.GetRequiredService<FinancePermissionPort>();
        return new FinanceOpeningBalanceService(
            provider.GetRequiredService<FinanceDbContext>(),
            companyContext,
            currentUser,
            permissions,
            provider.GetService<ISettingsMoneyCandidateReader>()
                ?? new UnavailableSettingsPrerequisiteProvider(companyContext, currentUser),
            provider.GetRequiredService<IFinancePartyAccountPort>(),
            provider.GetRequiredService<IFinanceOpeningPeriodReader>(),
            provider.GetRequiredService<IAuditEventCollector>(),
            new FinanceOpeningBalanceEnvelopes(
                Envelope(provider, ErpPermissions.FinanceOpeningBalancesPropose, permissions,
                    FinanceAction.ProposeOpeningBalance),
                Envelope(provider, ErpPermissions.FinanceOpeningBalancesApprove, permissions,
                    FinanceAction.ApproveOpeningBalance)),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<IFinanceTreasuryBalanceGuard>(),
            provider.GetRequiredService<IAuditTransactionWriterV1>());
    }

    private static FinanceCreditAccountService CreateCreditAccountService(IServiceProvider provider)
    {
        var companyContext = provider.GetRequiredService<ICompanyContext>();
        var currentUser = provider.GetRequiredService<ICurrentUser>();
        var permissions = provider.GetRequiredService<FinancePermissionPort>();
        return new FinanceCreditAccountService(
            provider.GetRequiredService<FinanceDbContext>(),
            companyContext,
            currentUser,
            permissions,
            provider.GetService<ISettingsMoneyCandidateReaderV2>()
                ?? new UnavailableSettingsPrerequisiteProvider(companyContext, currentUser),
            provider.GetRequiredService<IAuditEventCollector>(),
            new FinanceCreditAccountEnvelopes(
                Envelope(provider, ErpPermissions.FinanceCreditsPropose, permissions, FinanceAction.ProposeCredit),
                Envelope(provider, ErpPermissions.FinanceCreditsApprove, permissions, FinanceAction.ApproveCredit)),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetService<ISettingsPrerequisiteProvider>(),
            provider.GetService<IFinanceCreditLenderPortV1>(),
            provider.GetService<IAuditTransactionWriterV1>());
    }

    private static FinanceCreditMovementServiceV1 CreateCreditMovementService(IServiceProvider provider)
    {
        var permissions = provider.GetRequiredService<FinancePermissionPort>();
        return new FinanceCreditMovementServiceV1(provider.GetRequiredService<FinanceDbContext>(), provider.GetRequiredService<ICompanyContext>(),
            provider.GetRequiredService<ICurrentUser>(), permissions, provider.GetRequiredService<ISettingsPrerequisiteProvider>(),
            provider.GetRequiredService<IFinanceOpeningPeriodReader>(), provider.GetRequiredService<IFinanceCreditAccountingPeriodPortV1>(),
            provider.GetRequiredService<IFinanceTreasuryBalanceGuard>(), provider.GetRequiredService<IAuditEventCollector>(),
            new FinanceCreditAccountEnvelopes(Envelope(provider, ErpPermissions.FinanceCreditsPropose, permissions, FinanceAction.ProposeCredit),
                Envelope(provider, ErpPermissions.FinanceCreditsApprove, permissions, FinanceAction.ApproveCredit)),
            provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<IAuditTransactionWriterV1>(),
            FinanceCreditGroupGateV1.ApprovedFieldListsV12, bankEvidence: provider.GetService<IFinanceBankTransactionEvidenceV1>());
    }

    private static FinanceCreditLimitServiceV1 CreateCreditLimitService(IServiceProvider provider)
    {
        var permissions = provider.GetRequiredService<FinancePermissionPort>();
        return new FinanceCreditLimitServiceV1(provider.GetRequiredService<FinanceDbContext>(), provider.GetRequiredService<ICompanyContext>(),
            provider.GetRequiredService<ICurrentUser>(), permissions, provider.GetRequiredService<IFinanceCreditLenderPortV1>(),
            provider.GetRequiredService<IAuditEventCollector>(),
            new FinanceCreditAccountEnvelopes(Envelope(provider, ErpPermissions.FinanceCreditsPropose, permissions, FinanceAction.ProposeCredit),
                Envelope(provider, ErpPermissions.FinanceCreditsApprove, permissions, FinanceAction.ApproveCredit)),
            provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<IAuditTransactionWriterV1>());
    }

    private static ReceiptDraftService CreateReceiptDraftService(IServiceProvider provider)
    {
        var permissions = provider.GetRequiredService<FinancePermissionPort>();
        return new ReceiptDraftService(
            provider.GetRequiredService<FinanceDbContext>(),
            provider.GetRequiredService<ICompanyContext>(),
            provider.GetRequiredService<ICurrentUser>(),
            permissions,
            provider.GetRequiredService<IFinanceBankAccountReader>(),
            provider.GetRequiredService<IFinancePartyAccountPort>(),
            provider.GetRequiredService<ISettingsPrerequisiteProvider>(),
            provider.GetRequiredService<IAuditEventCollector>(),
            new FinanceReceiptDraftBinding(FinanceMoneyOperations.ManualBankReceiptV1),
            Envelope(provider, FinancePermissionNames.DraftSave, permissions, FinanceAction.SaveDraft),
            provider.GetRequiredService<TimeProvider>(),
            Envelope(provider, FinancePermissionNames.Record, permissions, FinanceAction.Record),
            provider.GetRequiredService<IFinanceRecordPeriodRule>(),
            provider.GetService<IAuditTransactionWriterV1>(),
            new SettingsFinanceDocumentNumberReservationV1(provider.GetRequiredService<FinanceDbContext>(),
                provider.GetService<ISettingsDocumentNumberSeriesV1>()),
            bankEvidence: provider.GetService<IFinanceBankTransactionEvidenceV1>(),
            approvalEnvelope: Envelope(provider, FinancePermissionNames.ReceiptApprove, permissions,
                FinanceAction.ApproveRecordedReceipt),
            balanceGuard: provider.GetService<IFinanceTreasuryBalanceGuard>(),
            allocationGate: provider.GetService<IFinanceReversalAllocationGate>());
    }

    private static ReversalProposalService CreateReversalProposalService(IServiceProvider provider)
    {
        var permissions = provider.GetRequiredService<FinancePermissionPort>();
        return new ReversalProposalService(
            provider.GetRequiredService<FinanceDbContext>(),
            provider.GetRequiredService<ICompanyContext>(),
            provider.GetRequiredService<ICurrentUser>(),
            permissions,
            provider.GetRequiredService<IFinanceRecordPeriodRule>(),
            provider.GetRequiredService<IFinanceReversalAllocationGate>(),
            provider.GetRequiredService<IAuditEventCollector>(),
            new FinanceReversalEnvelopes(
                Envelope(provider, FinancePermissionNames.ReversePropose, permissions,
                    FinanceAction.ProposeReversal),
                Envelope(provider, FinancePermissionNames.ReverseApprove, permissions,
                    FinanceAction.ApproveReversal)),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<IFinanceTreasuryBalanceGuard>(),
            provider.GetRequiredService<IAuditTransactionWriterV1>());
    }

    private static FinanceSupplierAdvanceServiceV1 CreateSupplierAdvanceService(IServiceProvider provider)
    {
        var permissions = provider.GetRequiredService<FinancePermissionPort>();
        return new FinanceSupplierAdvanceServiceV1(
            provider.GetRequiredService<FinanceDbContext>(),
            provider.GetRequiredService<ICompanyContext>(),
            provider.GetRequiredService<ICurrentUser>(),
            permissions,
            provider.GetRequiredService<IAuditEventCollector>(),
            new FinanceSupplierAdvanceEnvelopes(
                Envelope(provider, FinanceSupplierAdvancePermissionsV1.Link, permissions, FinanceAction.LinkSupplierAdvance),
                Envelope(provider, FinanceSupplierAdvancePermissionsV1.ApproveOffset, permissions,
                    FinanceAction.ApproveSupplierAdvanceOffset)),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetService<IFinancePurchaseOrderReadPortV1>(),
            provider.GetService<IAuditTransactionWriterV1>(),
            provider.GetService<IFinanceSupplierReturnPendingPortV1>(),
            // FNS-D277: the orders' verified parts of an invoice; absent, no offset is approved.
            provider.GetService<IFinanceInvoiceOrderSharePortV1>());
    }

    private static FinancePartyOffsetServiceV1 CreatePartyOffsetService(IServiceProvider provider)
    {
        var permissions = provider.GetRequiredService<FinancePermissionPort>();
        return new FinancePartyOffsetServiceV1(
            provider.GetRequiredService<FinanceDbContext>(),
            provider.GetRequiredService<ICompanyContext>(),
            provider.GetRequiredService<ICurrentUser>(),
            permissions,
            provider.GetRequiredService<IFinanceRecordPeriodRule>(),
            TryRateSource(provider),
            provider.GetRequiredService<IAuditEventCollector>(),
            new FinancePartyOffsetEnvelopes(
                Envelope(provider, FinancePartyOffsetPermissionsV1.Propose, permissions, FinanceAction.ProposePartyOffset),
                Envelope(provider, FinancePartyOffsetPermissionsV1.Approve, permissions, FinanceAction.ApprovePartyOffset)),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetService<IAuditTransactionWriterV1>(),
            // AG-080 / Q-06: the pending supplier return cap on the payable leg; absent, nothing is checked.
            provider.GetService<IFinanceSupplierReturnPendingPortV1>(),
            // S10 offset fix: the approval / reversal of an offset takes the customer-account lock a refund takes.
            provider.GetService<IFinanceCustomerCashUsePortV1>());
    }

    private static FinanceCompanyCardServiceV1 CreateCompanyCardService(IServiceProvider provider)
    {
        var permissions = provider.GetRequiredService<FinancePermissionPort>();
        var companyContext = provider.GetRequiredService<ICompanyContext>();
        var currentUser = provider.GetRequiredService<ICurrentUser>();
        return new FinanceCompanyCardServiceV1(
            provider.GetRequiredService<FinanceDbContext>(),
            companyContext,
            currentUser,
            permissions,
            provider.GetService<ISettingsMoneyCandidateReaderV2>()
                ?? new UnavailableSettingsPrerequisiteProvider(companyContext, currentUser),
            provider.GetService<IFinanceCreditLenderPortV1>(),
            provider.GetRequiredService<IFinanceExpenseItemCatalog>(),
            provider.GetRequiredService<IAuditEventCollector>(),
            new FinanceCompanyCardEnvelopes(
                Envelope(provider, FinanceCompanyCardPermissionsV1.Propose, permissions, FinanceAction.ProposeCompanyCard),
                Envelope(provider, FinanceCompanyCardPermissionsV1.Approve, permissions, FinanceAction.ApproveCompanyCard),
                Envelope(provider, FinanceCompanyCardPermissionsV1.Record, permissions, FinanceAction.RecordCompanyCard)),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetService<IAuditTransactionWriterV1>(),
            // KK-1b: a supplier invoice paid by card closes a payable on its day; the host's period rule decides the day.
            provider.GetRequiredService<IFinanceRecordPeriodRule>(),
            // KK-1c: a foreign payable's realized exchange difference uses the same Settings rate source as the offset.
            TryRateSource(provider),
            // AG-080 / Q-06: the pending supplier return cap on a card-paid payable; absent, nothing is checked.
            provider.GetService<IFinanceSupplierReturnPendingPortV1>());
    }

    private static FinanceDbsServiceV1 CreateDbsService(IServiceProvider provider)
    {
        var permissions = provider.GetRequiredService<FinancePermissionPort>();
        var companyContext = provider.GetRequiredService<ICompanyContext>();
        var currentUser = provider.GetRequiredService<ICurrentUser>();
        return new FinanceDbsServiceV1(
            provider.GetRequiredService<FinanceDbContext>(),
            companyContext,
            currentUser,
            permissions,
            provider.GetService<ISettingsMoneyCandidateReaderV2>()
                ?? new UnavailableSettingsPrerequisiteProvider(companyContext, currentUser),
            provider.GetService<IFinanceCreditLenderPortV1>(),
            provider.GetRequiredService<IAuditEventCollector>(),
            new FinanceDbsEnvelopes(
                Envelope(provider, FinanceDbsPermissionsV1.Propose, permissions, FinanceAction.ProposeDbs),
                Envelope(provider, FinanceDbsPermissionsV1.Approve, permissions, FinanceAction.ApproveDbs)),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetService<IAuditTransactionWriterV1>());
    }

    private static PaymentReversalProposalService CreatePaymentReversalProposalService(IServiceProvider provider)
    {
        var permissions = provider.GetRequiredService<FinancePermissionPort>();
        return new PaymentReversalProposalService(
            provider.GetRequiredService<FinanceDbContext>(),
            provider.GetRequiredService<ICompanyContext>(),
            provider.GetRequiredService<ICurrentUser>(),
            permissions,
            provider.GetRequiredService<IFinanceRecordPeriodRule>(),
            provider.GetRequiredService<IAuditEventCollector>(),
            new FinancePaymentReversalEnvelopes(
                Envelope(provider, FinancePermissionNames.PaymentReversePropose, permissions,
                    FinanceAction.ProposePaymentReversal),
                Envelope(provider, FinancePermissionNames.PaymentReverseApprove, permissions,
                    FinanceAction.ApprovePaymentReversal)),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetService<IAuditTransactionWriterV1>());
    }

    private static IManualBankPaymentService CreateManualBankPaymentService(IServiceProvider provider) =>
        new GuardedManualBankPaymentService(CreateManualBankPaymentCore(provider), provider.GetRequiredService<FinanceDbContext>(),
            provider.GetRequiredService<IAuditTransactionWriterV1>());

    private static ManualBankPaymentService CreateManualBankPaymentCore(IServiceProvider provider)
    {
        var permissions = provider.GetRequiredService<FinancePermissionPort>();
        var core = new ManualBankPaymentService(
            provider.GetRequiredService<FinanceDbContext>(),
            provider.GetRequiredService<ICompanyContext>(),
            provider.GetRequiredService<ICurrentUser>(),
            permissions,
            provider.GetRequiredService<IFinancePartyAccountPort>(),
            provider.GetRequiredService<IManualBankPaymentDocumentValidationPort>(),
            provider.GetRequiredService<ISettingsPrerequisiteProvider>(),
            provider.GetRequiredService<IFinanceRecordPeriodRule>(),
            provider.GetRequiredService<IAuditEventCollector>(),
            new ManualBankPaymentBinding(FinanceMoneyOperations.ManualBankPaymentV1),
            new ManualBankPaymentAuditEnvelopes(
                Envelope(provider, FinancePermissionNames.ManualBankPaymentDraftSave, permissions,
                    FinanceAction.SaveManualBankPaymentDraft),
                Envelope(provider, FinancePermissionNames.ManualBankPaymentApprove, permissions,
                    FinanceAction.ApproveManualBankPayment),
                Envelope(provider, FinancePermissionNames.ManualBankPaymentRecord, permissions,
                    FinanceAction.RecordManualBankPayment)),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<IFinanceTreasuryBalanceGuard>(),
            provider.GetRequiredService<IAuditTransactionWriterV1>(),
            new SettingsFinanceDocumentNumberReservationV1(provider.GetRequiredService<FinanceDbContext>(),
                provider.GetService<ISettingsDocumentNumberSeriesV1>()),
            bankEvidence: provider.GetService<IFinanceBankTransactionEvidenceV1>(),
            // AG-080 / Q-06: composed by the host from Purchasing's pending return read; absent, nothing is checked.
            supplierReturns: provider.GetService<IFinanceSupplierReturnPendingPortV1>(),
            // S10: composed by the host from Sales' cash-use read; absent, refunds are not limited.
            // The passive customer refund gate measures with the same owner (FinancePassivePartyGate.RefundMeasure).
            customerCashUses: provider.GetService<IFinanceCustomerCashUsePortV1>(),
            // FNS-D253: a linked order's state; absent, what a supplier with linked advances owes back is unknown.
            purchaseOrders: provider.GetService<IFinancePurchaseOrderReadPortV1>());
        return core;
    }

    private static ExpensePaymentService CreateExpensePaymentService(IServiceProvider provider)
    {
        var permissions = provider.GetRequiredService<FinancePermissionPort>();
        return new ExpensePaymentService(
            provider.GetRequiredService<FinanceDbContext>(),
            provider.GetRequiredService<ICompanyContext>(),
            provider.GetRequiredService<ICurrentUser>(),
            permissions,
            provider.GetRequiredService<IFinanceExpenseItemCatalog>(),
            provider.GetRequiredService<IFinanceTreasuryBalanceGuard>(),
            provider.GetRequiredService<ISettingsPrerequisiteProvider>(),
            provider.GetRequiredService<IFinanceRecordPeriodRule>(),
            provider.GetRequiredService<IAuditEventCollector>(),
            // FNS-D48/FNS-D55: the expense payment's own Settings money row (approved with the manual bank payment's
            // values: TRY, scale 2, per seed company), never the manual bank payment's key.
            new ExpensePaymentBinding(FinanceMoneyOperations.ExpensePaymentV1),
            new ExpensePaymentAuditEnvelopes(
                Envelope(provider, FinancePermissionNames.ExpensePaymentDraftSave, permissions,
                    FinanceAction.SaveExpensePaymentDraft),
                Envelope(provider, FinancePermissionNames.ExpensePaymentApprove, permissions,
                    FinanceAction.ApproveExpensePayment),
                Envelope(provider, FinancePermissionNames.ExpensePaymentRecord, permissions,
                    FinanceAction.RecordExpensePayment)),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<IAuditTransactionWriterV1>(),
            new SettingsFinanceDocumentNumberReservationV1(provider.GetRequiredService<FinanceDbContext>(),
                provider.GetService<ISettingsDocumentNumberSeriesV1>()),
            bankEvidence: provider.GetService<IFinanceBankTransactionEvidenceV1>(),
            // FNS-D249 (2a): the payee's owners (a missing one refuses the payee, unavailable).
            payeeParties: provider.GetService<IFinancePartyAccountPort>(),
            payeeEmployees: provider.GetService<IFinanceExpenseClaimEmployeePortV1>());
    }

    private static CashTransferService CreateCashTransferService(IServiceProvider provider)
    {
        var permissions = provider.GetRequiredService<FinancePermissionPort>();
        return new CashTransferService(
            provider.GetRequiredService<FinanceDbContext>(),
            provider.GetRequiredService<ICompanyContext>(),
            provider.GetRequiredService<ICurrentUser>(),
            permissions,
            provider.GetRequiredService<IFinanceTreasuryBalanceGuard>(),
            provider.GetRequiredService<IFinanceCurrencyExchangeRateRule>(),
            provider.GetRequiredService<ISettingsPrerequisiteProvider>(),
            provider.GetRequiredService<IFinanceRecordPeriodRule>(),
            provider.GetRequiredService<IAuditEventCollector>(),
            // FNS-D62: only the independently published transfer profile governs each leg.
            // A missing profile is unavailable; the manual bank payment profile is never a runtime fallback.
            new CashTransferBinding(FinanceMoneyOperations.CashTransferV1),
            new CashTransferAuditEnvelopes(
                Envelope(provider, FinancePermissionNames.CashTransferCommit, permissions,
                    FinanceAction.CommitCashTransfer)),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<IAuditTransactionWriterV1>(),
            new SettingsFinanceDocumentNumberReservationV1(provider.GetRequiredService<FinanceDbContext>(),
                provider.GetService<ISettingsDocumentNumberSeriesV1>()),
            bankEvidence: provider.GetService<IFinanceBankTransactionEvidenceV1>());
    }

    private static CashTransferApprovalService CreateCashTransferApprovalService(IServiceProvider provider)
    {
        var permissions = provider.GetRequiredService<FinancePermissionPort>();
        return new CashTransferApprovalService(
            provider.GetRequiredService<FinanceDbContext>(),
            provider.GetRequiredService<ICompanyContext>(),
            provider.GetRequiredService<ICurrentUser>(),
            permissions,
            provider.GetRequiredService<IFinanceTreasuryBalanceGuard>(),
            provider.GetRequiredService<IFinanceRecordPeriodRule>(),
            provider.GetRequiredService<IAuditEventCollector>(),
            Envelope(provider, FinancePermissionNames.CashTransferApprove, permissions,
                FinanceAction.ApproveRecordedCashTransfer),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<IAuditTransactionWriterV1>());
    }

    /// <summary>FX-A/FX-C: the Settings TCMB forex selling rate source, or null when the host composes no rate record.</summary>
    private static SettingsFinanceTryRateSourceV1? TryRateSource(IServiceProvider provider) =>
        provider.GetService<ISettingsExchangeRateResolverV1>() is { } rates ? new SettingsFinanceTryRateSourceV1(rates) : null;

    private static FinanceAllocationService CreateAllocationService(IServiceProvider provider)
    {
        var permissions = provider.GetRequiredService<FinancePermissionPort>();
        return new FinanceAllocationService(
            provider.GetRequiredService<FinanceDbContext>(),
            provider.GetRequiredService<ICompanyContext>(),
            provider.GetRequiredService<ICurrentUser>(),
            permissions,
            provider.GetRequiredService<IAuditEventCollector>(),
            Envelope(provider, FinancePermissionNames.AllocationWrite, permissions, FinanceAction.WriteAllocation),
            provider.GetRequiredService<TimeProvider>(),
            TryRateSource(provider));
    }

    private static FinanceRealizedExchangeCompletionService CreateRealizedExchangeCompletionService(IServiceProvider provider)
    {
        var permissions = provider.GetRequiredService<FinancePermissionPort>();
        return new FinanceRealizedExchangeCompletionService(
            provider.GetRequiredService<FinanceDbContext>(),
            provider.GetRequiredService<ICompanyContext>(),
            provider.GetRequiredService<ICurrentUser>(),
            permissions,
            provider.GetRequiredService<IAuditEventCollector>(),
            Envelope(provider, FinancePermissionNames.AllocationWrite, permissions, FinanceAction.WriteAllocation),
            provider.GetRequiredService<TimeProvider>(),
            TryRateSource(provider));
    }

    private static FinancePaymentAllocationService CreatePaymentAllocationService(IServiceProvider provider)
    {
        var permissions = provider.GetRequiredService<FinancePermissionPort>();
        return new FinancePaymentAllocationService(
            provider.GetRequiredService<FinanceDbContext>(),
            provider.GetRequiredService<ICompanyContext>(),
            provider.GetRequiredService<ICurrentUser>(),
            permissions,
            provider.GetRequiredService<IAuditEventCollector>(),
            Envelope(provider, FinancePermissionNames.AllocationWrite, permissions, FinanceAction.WriteAllocation),
            provider.GetRequiredService<TimeProvider>(),
            TryRateSource(provider),
            // AG-080: composed by the host from Purchasing's pending return read; absent, no cap is applied.
            provider.GetService<IFinanceSupplierReturnPendingPortV1>(),
            // FNS-D253: the linked order's state; absent, a linked advance's hand allocation is a temporary refusal.
            provider.GetService<IFinancePurchaseOrderReadPortV1>(),
            provider.GetService<IFinanceInvoiceOrderSharePortV1>());
    }

    private static CustomerInstrumentService CreateCustomerInstrumentService(IServiceProvider provider)
    {
        var permissions = provider.GetRequiredService<FinancePermissionPort>();
        return new CustomerInstrumentService(
            provider.GetRequiredService<FinanceDbContext>(),
            provider.GetRequiredService<ICompanyContext>(),
            provider.GetRequiredService<ICurrentUser>(),
            permissions,
            provider.GetRequiredService<IFinanceBankAccountReader>(),
            provider.GetRequiredService<IFinancePartyAccountPort>(),
            provider.GetRequiredService<ISettingsPrerequisiteProvider>(),
            provider.GetRequiredService<IFinanceRecordPeriodRule>(),
            provider.GetRequiredService<IAuditEventCollector>(),
            // Collection records a manual bank receipt, so the face value is judged by that approved profile.
            new FinanceReceiptDraftBinding(FinanceMoneyOperations.ManualBankReceiptV1),
            new CustomerInstrumentAuditEnvelopes(
                Envelope(provider, FinancePermissionNames.CustomerInstrumentReceive, permissions,
                    FinanceAction.ReceiveCustomerInstrument),
                Envelope(provider, FinancePermissionNames.CustomerInstrumentStatusChange, permissions,
                    FinanceAction.ChangeCustomerInstrumentStatus),
                Envelope(provider, FinancePermissionNames.CustomerInstrumentCollect, permissions,
                    FinanceAction.CollectCustomerInstrument),
                Envelope(provider, FinancePermissionNames.CustomerInstrumentEndorse, permissions,
                    FinanceAction.EndorseCustomerInstrument)),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetService<IAuditTransactionWriterV1>(),
            new SettingsFinanceDocumentNumberReservationV1(provider.GetRequiredService<FinanceDbContext>(),
                provider.GetService<ISettingsDocumentNumberSeriesV1>()),
            bankEvidence: provider.GetService<IFinanceBankTransactionEvidenceV1>(),
            // P2-f1a: the endorsee must carry the Supplier role (the V2 port's roles); without it endorsing is unavailable.
            supplierParties: provider.GetService<IFinancePartyAccountPortV2>(),
            purchaseOrders: provider.GetService<IFinancePurchaseOrderReadPortV1>());
    }

    private static CustomerInstrumentAllocationService CreateCustomerInstrumentAllocationService(IServiceProvider provider)
    {
        var permissions = provider.GetRequiredService<FinancePermissionPort>();
        return new CustomerInstrumentAllocationService(
            provider.GetRequiredService<FinanceDbContext>(),
            provider.GetRequiredService<ICompanyContext>(),
            provider.GetRequiredService<ICurrentUser>(),
            permissions,
            provider.GetRequiredService<IAuditEventCollector>(),
            Envelope(provider, FinancePermissionNames.AllocationWrite, permissions, FinanceAction.WriteAllocation),
            provider.GetRequiredService<TimeProvider>(),
            // P2-f1d (SINAN-CEVAP 7578572430 item 1): the FX-D rate source of a cross-currency endorsement allocation.
            TryRateSource(provider));
    }

    private static GivenInstrumentService CreateGivenInstrumentService(IServiceProvider provider)
    {
        var permissions = provider.GetRequiredService<FinancePermissionPort>();
        return new GivenInstrumentService(
            provider.GetRequiredService<FinanceDbContext>(),
            provider.GetRequiredService<ICompanyContext>(),
            provider.GetRequiredService<ICurrentUser>(),
            permissions,
            provider.GetRequiredService<IFinancePartyAccountPortV2>(),
            provider.GetRequiredService<ISettingsPrerequisiteProvider>(),
            provider.GetRequiredService<IFinanceRecordPeriodRule>(),
            provider.GetRequiredService<IAuditEventCollector>(),
            // The instrument is paid from a bank account, so its face value is judged by the bank payment's profile.
            new GivenInstrumentBinding(FinanceMoneyOperations.ManualBankPaymentV1),
            new GivenInstrumentAuditEnvelopes(
                Envelope(provider, FinancePermissionNames.GivenInstrumentIssue, permissions,
                    FinanceAction.IssueGivenInstrument),
                Envelope(provider, FinancePermissionNames.GivenInstrumentPay, permissions,
                    FinanceAction.PayGivenInstrument),
                Envelope(provider, FinancePermissionNames.GivenInstrumentStatusChange, permissions,
                    FinanceAction.ChangeGivenInstrumentStatus)),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<IFinanceTreasuryBalanceGuard>(),
            provider.GetService<IAuditTransactionWriterV1>(),
            bankEvidence: provider.GetService<IFinanceBankTransactionEvidenceV1>(),
            purchaseOrders: provider.GetService<IFinancePurchaseOrderReadPortV1>());
    }

    private static PartyLedgerService CreatePartyLedgerService(IServiceProvider provider) =>
        new PartyLedgerService(
            provider.GetRequiredService<FinanceDbContext>(),
            provider.GetRequiredService<ICompanyContext>(),
            provider.GetRequiredService<ICurrentUser>(),
            provider.GetRequiredService<FinancePermissionPort>(),
            // AG-029: the statement's informational TL equivalents at the chosen day's TCMB rate.
            TryRateSource(provider),
            provider.GetRequiredService<TimeProvider>());

    private static IFinanceCollateralTypeCatalogReader CreateCollateralTypeCatalogReader(IServiceProvider provider) =>
        provider.GetService<ISettingsCollateralTypeCatalogV1>() is { } catalog
            ? new SettingsFinanceCollateralTypeCatalogReaderV1(provider.GetRequiredService<ICompanyContext>(),
                provider.GetRequiredService<ICurrentUser>(), catalog, provider.GetRequiredService<TimeProvider>())
            : new UnavailableFinanceCollateralTypeCatalogReader();

    private static FinanceFxValuationService CreateFxValuationService(IServiceProvider provider) =>
        new FinanceFxValuationService(
            provider.GetRequiredService<FinanceDbContext>(),
            provider.GetRequiredService<ICompanyContext>(),
            provider.GetRequiredService<ICurrentUser>(),
            provider.GetRequiredService<FinancePermissionPort>(),
            provider.GetService<ISettingsExchangeRateResolverV1>() is { } rates
                ? new SettingsFinanceTryRateSourceV1(rates)
                : null,
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<IFinanceOpenItemReadServiceV1>());

    private static FinancePartyBalanceListReadPortV1 CreatePartyBalanceListReadPort(IServiceProvider provider) =>
        new FinancePartyBalanceListReadPortV1(
            CreatePartyLedgerService(provider),
            provider.GetRequiredService<ICompanyContext>(),
            provider.GetService<ISettingsExchangeRateResolverV1>() is { } rates
                ? new SettingsFinanceTryRateSourceV1(rates)
                : null,
            provider.GetRequiredService<TimeProvider>());

    private static PartyLedgerReadService CreatePartyLedgerReadService(IServiceProvider provider) =>
        new PartyLedgerReadService(
            provider.GetRequiredService<FinanceDbContext>(),
            provider.GetRequiredService<ICompanyContext>(),
            provider.GetRequiredService<ICurrentUser>(),
            provider.GetRequiredService<FinancePermissionPort>(),
            provider.GetRequiredService<IPartyLedgerService>(),
            provider.GetService<ISettingsExchangeRateResolverV1>() is { } rates
                ? new SettingsFinanceTryRateSourceV1(rates)
                : null,
            provider.GetRequiredService<TimeProvider>());

    /// <summary>The ADR-009 envelope of the request: the permission that authorizes the write and its roles.</summary>
    private static FinanceAuditEnvelope Envelope(IServiceProvider provider, string permissionCode,
        FinancePermissionPort permissions, FinanceAction action)
    {
        var correlation = provider.GetRequiredService<ICorrelationContext>();
        return new FinanceAuditEnvelope(permissionCode, permissions.RoleCodesOf(action), correlation.SourceChannel,
            correlation.ClientIpAddress, correlation.UserAgent);
    }

    /// <summary>Applies Finance's migrations. Its foreign keys need Organization's tables first.</summary>
    public static async Task InitializeFinancePersistenceAsync(
        this IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();

        if (dbContext.Database.IsRelational())
        {
            await dbContext.Database.MigrateAsync(cancellationToken);
        }
        else
        {
            await dbContext.Database.EnsureCreatedAsync(cancellationToken);
        }
    }
}
