using System.IO.Compression;
using System.Text;
using System.Text.Json;
using GoymenERP.Api.Shell;
using GoymenERP.BrowserSuiteFixtureTool.Shared;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Infrastructure.Fixtures;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Product.Infrastructure.Fixtures;
using GoymenERP.Modules.Product.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.BrowserSuiteFixtureTool.Suites.Mfg;

/// <summary>
/// The `mfg` suite's seed (ORGANİZASYON, Manufacturing owner): one approved slitting plan and its open
/// order in company GDC, written through the real Manufacturing API as the suite's recorder actor, so
/// authorization (fresh company-wide grant), the company context, the approved kilogram profile,
/// ADR-011 idempotency and the audit envelope apply exactly as in the product. No SQL.
/// <list type="bullet">
/// <item>The work center is read through the real Organization endpoint as the canonical
/// <c>company-a-user</c> (its seeded ORGANIZATION_OPERATOR role reads work centers in GDC) and chosen by
/// its seeded code; no id is invented.</item>
/// <item>The plan, order and parent roll ids are fixed synthetic ids and every step's idempotency key is
/// deterministic, so a re-run of the fixture is a replay, never a second plan or order.</item>
/// <item>The Product card is created, replayed, reopened and activated through Product's public API.
/// The parent roll is then recorded through Inventory's real opening-count command at the work centre's
/// real Organization location. The plan carries the resulting label version; no SQL or invented Inventory
/// reference is used.</item>
/// </list>
/// The browser suite (tests/e2e/manufacturing-mfg) arranges its own orders for the write cases; this
/// seeded order serves the reader case and proves the seed path end to end.
/// </summary>
public sealed class MfgBrowserSeed : IBrowserSuiteFixture
{
    public const string RecorderActor = "mfg-recorder";
    public const string ReaderActor = "mfg-reader";
    /// <summary>MFG-ORD: the close is its own authority — read + close, and no fact permission.</summary>
    public const string CloserActor = "mfg-closer";
    /// <summary>URT-D2 (U2-d): the plan's preparer never approves it; a separate SENTETIK actor holding only the plan
    /// read and approve names (and the reads the plan screen needs) approves the plans the recorder prepares.</summary>
    public const string ApproverActor = "mfg-approver";
    public const string OrganizationActor = "company-a-user";
    public const string CariActor = "group-bootstrap-admin";
    // Seed-only persona holding product.paint-memberships.manage (mfg.override.yml); no browser test signs in as it.
    private const string PaintMembershipActor = "mfg-paint-membership";
    private const int CustomerRole = 1;
    private const int SupplierRole = 2;
    private const string PaintMembershipsPath = "/api/v1/product-paint-memberships";
    public const string WorkCenterCode = "WC-SLIT";

    public static readonly Guid CompanyGdc = Guid.Parse("10000000-0000-0000-0000-000000000001");
    public static readonly Guid PlanId = Guid.Parse("c1000000-0000-4000-8000-000000000001");
    public static readonly Guid OrderId = Guid.Parse("c2000000-0000-4000-8000-000000000001");
    public static readonly Guid ParentRollId = Guid.Parse("c3000000-0000-4000-8000-000000000001");
    public static readonly Guid OpeningCountId = Guid.Parse("c3100000-0000-4000-8000-000000000001");
    public static readonly Guid CaseRollOpeningCountId = Guid.Parse("c3100000-0000-4000-8000-000000000002");
    public static readonly Guid CustomerOpeningCountId = Guid.Parse("c3100000-0000-4000-8000-000000000003");
    public static readonly Guid CustomerPlanId = Guid.Parse("c1000000-0000-4000-8000-000000000002");
    public static readonly Guid CustomerOrderId = Guid.Parse("c2000000-0000-4000-8000-000000000002");
    private static readonly Guid ProductIssuerUserId = Guid.Parse("b2000000-0000-4000-8000-000000000201");
    private static readonly Guid ProductIssuerExternalIdentityId = Guid.Parse("b2100000-0000-4000-8000-000000000201");
    private static readonly Guid ProductActorUserId = Guid.Parse("20000000-0000-0000-0000-000000000003");
    private static readonly Guid SystemAdministratorRoleId = Guid.Parse("30000000-0000-0000-0000-000000000003");
    private static readonly DateTimeOffset ProductAuthorityValidFrom =
        new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    public static readonly Guid OpeningLineId = Guid.Parse("c3200000-0000-4000-8000-000000000001");
    public static readonly Guid ParentRollLotId = Guid.Parse("c3300000-0000-4000-8000-000000000001");
    public const string ParentRollCode = "SYN-MFG-ROLL-1";

    private sealed record ParentRollFixture(Guid LabelId, Guid LineId, Guid LotId, string Code, string CoilNumber);

    private static readonly ParentRollFixture ReaderRoll =
        new(ParentRollId, OpeningLineId, ParentRollLotId, ParentRollCode, "SYN-MFG-COIL-1");
    private static readonly ParentRollFixture IssueRoll = Roll(2);
    private static readonly ParentRollFixture ReplayRoll = Roll(3);
    private static readonly ParentRollFixture ConflictRoll = Roll(4);
    private static readonly ParentRollFixture ListRoll = Roll(5);
    private static readonly ParentRollFixture CloseRoll = Roll(6);
    private static readonly ParentRollFixture PlanCreateRoll = Roll(7);
    private static readonly ParentRollFixture PlanReplayRoll = Roll(8);
    private static readonly ParentRollFixture PlanRefusalRoll = Roll(9);
    private static readonly ParentRollFixture OutputUiRoll = Roll(10);
    private static readonly ParentRollFixture ProcessSlittingRoll = Roll(11);
    private static readonly ParentRollFixture ProcessColdRollingRoll = Roll(12);
    private static readonly ParentRollFixture ProcessTubeProfileRoll = Roll(13);
    private static readonly ParentRollFixture ProcessPaintRoll = Roll(14);
    private static readonly ParentRollFixture ProcessCutToLengthRoll = Roll(15);
    private static readonly ParentRollFixture CustomerOwnedRoll = Roll(16);
    private static readonly ParentRollFixture SlittingSpecRoll = Roll(17);
    // An approval reserves its roll, so each browser test that approves a plan owns its roll: these two keep the
    // closed-and-reopened and the edited-then-approved plan journeys off the roll the in-list approval reserves.
    private static readonly ParentRollFixture PlanClosedRoll = Roll(18);
    private static readonly ParentRollFixture PlanEditedRoll = Roll(19);
    private static readonly ParentRollFixture[] CaseRolls =
    [
        IssueRoll, ReplayRoll, ConflictRoll, ListRoll, CloseRoll,
        PlanCreateRoll, PlanReplayRoll, PlanRefusalRoll, OutputUiRoll,
        ProcessSlittingRoll, ProcessColdRollingRoll, ProcessTubeProfileRoll, ProcessPaintRoll,
        ProcessCutToLengthRoll, SlittingSpecRoll, PlanClosedRoll, PlanEditedRoll,
    ];

    private const string ManufacturingPath = "/api/v1/manufacturing";
    private const string OpeningCountsPath = "/api/v1/inventory/opening-counts";
    private const string ParentRollCandidatesPath = "/api/v1/inventory/references/parent-rolls";

    public string Suite => "mfg";

    public async Task<IReadOnlyDictionary<string, string>> SeedAsync(
        BrowserSuiteFixtureContext context,
        CancellationToken cancellationToken)
    {
        await EnsureProductAuthorityAsync(context, cancellationToken);
        var product = await EnsureGenuineProductAsync(context, cancellationToken);
        await EnsurePaintSelectionSourcesAsync(context, cancellationToken);

        var workCenters = await context.GetJsonAsync(
            OrganizationActor, CompanyGdc, "/api/v1/organization/work-centers", cancellationToken);
        var slitting = workCenters.EnumerateArray()
            .Where(workCenter => workCenter.GetProperty("code").GetString() == WorkCenterCode)
            .ToArray();
        if (slitting.Length != 1)
        {
            throw new InvalidOperationException($"GDC must have exactly one seeded {WorkCenterCode} work center.");
        }

        var workCenterId = slitting[0].GetProperty("id").GetGuid();
        var locationId = slitting[0].GetProperty("locationId").GetGuid();

        var customer = await CariBrowserSeed.OpenPartyWithAccountAsync(
            context, CariActor, CompanyGdc, "customer-owned-party", "Fason uretim musterisi",
            CustomerRole, cancellationToken);
        JsonElement customerDetail;
        using (var client = context.Api(CariActor, CompanyGdc))
        using (var request = new HttpRequestMessage(
                   HttpMethod.Get, $"{CariBrowserSeed.CounterpartiesPath}/{customer.PartyId:D}"))
        {
            request.Headers.Add(CariBrowserSeed.ClientContractHeader, CariBrowserSeed.ClientContractVersion);
            using var response = await client.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            using var document = await JsonDocument.ParseAsync(
                await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            customerDetail = document.RootElement.Clone();
        }
        var customerAccount = customerDetail.GetProperty("companyAccounts").EnumerateArray()
            .SingleOrDefault(account => account.GetProperty("id").GetGuid() == customer.AccountId);
        var partyVersion = customerDetail.GetProperty("version").GetString();
        var accountVersion = customerAccount.ValueKind == JsonValueKind.Object
            ? customerAccount.GetProperty("version").GetString()
            : null;
        if (customerDetail.GetProperty("id").GetGuid() != customer.PartyId
            || customerAccount.ValueKind != JsonValueKind.Object
            || customerAccount.GetProperty("companyId").GetGuid() != CompanyGdc
            || customerAccount.GetProperty("roles").GetInt32() != CustomerRole
            || customerAccount.GetProperty("isActive").GetBoolean() is false
            || string.IsNullOrWhiteSpace(partyVersion)
            || string.IsNullOrWhiteSpace(accountVersion)
            || !string.Equals(accountVersion, customer.AccountVersion, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The fresh Cari customer/account read differs from the opened customer.");
        }

        var opening = await context.PostJsonAsync(
            RecorderActor,
            CompanyGdc,
            OpeningCountsPath,
            new
            {
                countId = OpeningCountId,
                locationId,
                countedOn = ProductSalesCandidateFixture.EffectiveOn,
                sheetReference = "SYN-MFG-OPENING-1",
                lines = new[]
                {
                    new
                    {
                        lineId = ReaderRoll.LineId,
                        labelId = ReaderRoll.LabelId,
                        labelCode = ReaderRoll.Code,
                        lotId = ReaderRoll.LotId,
                        heatNumber = (string?)null,
                        coilNumber = ReaderRoll.CoilNumber,
                        productId = product.ProductId,
                        productVersion = product.ProductVersion,
                        quantityKg = "1000",
                    },
                },
            },
            "opening-count",
            cancellationToken);
        var openedLine = opening.GetProperty("lines")[0];
        if (openedLine.GetProperty("labelId").GetGuid() != ParentRollId
            || openedLine.GetProperty("labelCode").GetString() != ParentRollCode
            || openedLine.GetProperty("productId").GetGuid() != product.ProductId
            || openedLine.GetProperty("quantityKg").GetString() != "1000")
        {
            throw new InvalidOperationException("Inventory opening count did not answer the exact MFG parent roll.");
        }

        var caseOpening = await context.PostJsonAsync(
            RecorderActor,
            CompanyGdc,
            OpeningCountsPath,
            new
            {
                countId = CaseRollOpeningCountId,
                locationId,
                countedOn = ProductSalesCandidateFixture.EffectiveOn,
                sheetReference = "SYN-MFG-CASE-ROLLS-1",
                lines = CaseRolls.Select(roll => new
                {
                    lineId = roll.LineId,
                    labelId = roll.LabelId,
                    labelCode = roll.Code,
                    lotId = roll.LotId,
                    heatNumber = (string?)null,
                    coilNumber = roll.CoilNumber,
                    productId = product.ProductId,
                    productVersion = product.ProductVersion,
                    quantityKg = "1000",
                }).ToArray(),
            },
            "case-rolls-opening-count",
            cancellationToken);
        var openedLines = caseOpening.GetProperty("lines").EnumerateArray()
            .ToDictionary(line => line.GetProperty("labelId").GetGuid());
        if (openedLines.Count != CaseRolls.Length || CaseRolls.Any(roll =>
                !openedLines.TryGetValue(roll.LabelId, out var line)
                || line.GetProperty("labelCode").GetString() != roll.Code
                || line.GetProperty("productId").GetGuid() != product.ProductId
                || line.GetProperty("quantityKg").GetString() != "1000"))
        {
            throw new InvalidOperationException("Inventory opening count did not answer every isolated MFG case roll.");
        }

        var customerOpening = await context.PostJsonAsync(
            RecorderActor,
            CompanyGdc,
            OpeningCountsPath,
            new
            {
                countId = CustomerOpeningCountId,
                locationId,
                countedOn = ProductSalesCandidateFixture.EffectiveOn,
                sheetReference = "SYN-MFG-CUSTOMER-OWNED-1",
                positionContext = new
                {
                    ownerKind = "Counterparty",
                    ownerId = customer.PartyId,
                    ownerCompanyPartyAccountId = customer.AccountId,
                    custodianKind = "Company",
                    custodianId = CompanyGdc,
                },
                lines = new[]
                {
                    new
                    {
                        lineId = CustomerOwnedRoll.LineId,
                        labelId = CustomerOwnedRoll.LabelId,
                        labelCode = CustomerOwnedRoll.Code,
                        lotId = CustomerOwnedRoll.LotId,
                        heatNumber = (string?)null,
                        coilNumber = CustomerOwnedRoll.CoilNumber,
                        productId = product.ProductId,
                        productVersion = product.ProductVersion,
                        quantityKg = "1000",
                    },
                },
            },
            "customer-owned-opening-count",
            cancellationToken);
        var customerOpenedLine = customerOpening.GetProperty("lines")[0];
        if (customerOpenedLine.GetProperty("labelId").GetGuid() != CustomerOwnedRoll.LabelId
            || customerOpenedLine.GetProperty("quantityKg").GetString() != "1000")
        {
            throw new InvalidOperationException("Inventory did not reopen the exact customer-owned MFG roll.");
        }

        var customerCandidates = await context.GetJsonAsync(
            RecorderActor,
            CompanyGdc,
            $"{ParentRollCandidatesPath}?q={CustomerOwnedRoll.Code}&limit=25",
            cancellationToken);
        var customerRoll = customerCandidates.GetProperty("items").EnumerateArray()
            .SingleOrDefault(candidate => candidate.GetProperty("labelId").GetGuid() == CustomerOwnedRoll.LabelId);
        var customerPositions = customerRoll.ValueKind == JsonValueKind.Object
            ? customerRoll.GetProperty("positions").EnumerateArray().ToArray()
            : [];
        if (customerRoll.ValueKind != JsonValueKind.Object
            || customerRoll.GetProperty("draftSelectable").GetBoolean()
            || customerRoll.GetProperty("draftRefusalCode").GetString()
                != "inventory_parent_roll_context_required"
            || customerPositions.Length != 1
            || customerPositions[0].GetProperty("ownerKind").GetString() != "Counterparty"
            || customerPositions[0].GetProperty("ownerId").GetGuid() != customer.PartyId
            || customerPositions[0].GetProperty("custodianKind").GetString() != "Company"
            || customerPositions[0].GetProperty("custodianId").GetGuid() != CompanyGdc)
        {
            throw new InvalidOperationException("The customer-owned roll did not reopen with its exact Inventory position.");
        }
        var customerRollVersion = customerRoll.GetProperty("labelVersion").GetString();
        if (string.IsNullOrWhiteSpace(customerRollVersion))
        {
            throw new InvalidOperationException("The customer-owned roll did not answer a label version.");
        }

        var customerPlan = await context.PostJsonAsync(
            RecorderActor,
            CompanyGdc,
            $"{ManufacturingPath}/plans",
            new
            {
                planId = CustomerPlanId,
                workCenterId,
                inputs = new[]
                {
                    new
                    {
                        parentRollId = CustomerOwnedRoll.LabelId,
                        plannedKg = "1000",
                        expectedLabelVersion = customerRollVersion,
                        commercialContext = new
                        {
                            partyId = customer.PartyId,
                            companyPartyAccountId = customer.AccountId,
                            partyVersion,
                            accountVersion,
                        },
                    },
                },
                target = (object?)null,
            },
            "customer-owned-plan",
            cancellationToken);
        RequireString(customerPlan, "status", "Draft", "Approved");
        var customerTechnical = customerPlan.GetProperty("inputs")[0].GetProperty("technicalSnapshot");
        var customerFamily = customerTechnical.GetProperty("family");
        var customerTemplate = customerTechnical.GetProperty("template");
        var customerUnit = customerTechnical.GetProperty("unitKg");
        if (customerTechnical.GetProperty("productId").GetGuid() != product.ProductId
            || customerTechnical.GetProperty("productVersion").GetString() != product.ProductVersion
            || customerFamily.GetProperty("familyId").GetGuid()
                != ProductInitialTechnicalDefinitionV1.HotRolledSlitCoilFamilyId
            || customerFamily.GetProperty("sourceRevision").GetString()
                != ProductInitialTechnicalDefinitionV1.SourceRef
            || customerTemplate.GetProperty("templateId").GetGuid()
                != ProductInitialTechnicalDefinitionV1.TemplateId
            || customerTemplate.GetProperty("templateVersion").GetString() != "1"
            || customerTemplate.GetProperty("sourceRevision").GetString()
                != ProductInitialTechnicalDefinitionV1.SourceRef
            || customerUnit.GetProperty("unitId").GetGuid()
                != ApprovedUnitProfileCatalog.GdcKilogramV1.UnitId
            || customerUnit.GetProperty("profileId").GetGuid()
                != ApprovedUnitProfileCatalog.GdcKilogramV1.ProfileId
            || customerUnit.GetProperty("profileVersion").GetString() != "1")
        {
            throw new InvalidOperationException(
                "The customer-owned plan did not capture the exact genuine Product and Settings snapshot.");
        }
        // URT-D66 / URT-D70: a plan is approved only with a termin not before the Istanbul business day; the recorder keeps it.
        await EnterTerminAsync(context, CustomerPlanId, customerPlan, "customer-owned-plan-termin", cancellationToken);
        var approvedCustomerPlan = await context.PostJsonAsync(
            ApproverActor,
            CompanyGdc,
            $"{ManufacturingPath}/plans/{CustomerPlanId:D}/approval",
            new { expectedVersion = 1 },
            "customer-owned-plan-approval",
            cancellationToken);
        RequireString(approvedCustomerPlan, "status", "Approved");
        var customerOrder = await context.PostJsonAsync(
            RecorderActor,
            CompanyGdc,
            $"{ManufacturingPath}/orders",
            new { orderId = CustomerOrderId, planId = CustomerPlanId },
            "customer-owned-order",
            cancellationToken);
        RequireString(customerOrder, "status", "Open");
        var customerOrderRoll = customerOrder.GetProperty("rolls")[0];
        var capturedContext = customerOrderRoll.GetProperty("commercialContext");
        if (customerOrder.GetProperty("orderId").GetGuid() != CustomerOrderId
            || customerOrderRoll.GetProperty("parentRollId").GetGuid() != CustomerOwnedRoll.LabelId
            || capturedContext.GetProperty("partyId").GetGuid() != customer.PartyId
            || capturedContext.GetProperty("companyPartyAccountId").GetGuid() != customer.AccountId
            || capturedContext.GetProperty("partyVersion").GetString() != partyVersion
            || capturedContext.GetProperty("accountVersion").GetString() != accountVersion)
        {
            throw new InvalidOperationException("The order did not capture the exact customer-owned commercial context.");
        }

        // Publish output facts from the real close-case Inventory candidate. The browser must send
        // these facts explicitly; it does not infer position policy from the parent or output class.
        var closeCandidates = await context.GetJsonAsync(
            RecorderActor,
            CompanyGdc,
            $"{ParentRollCandidatesPath}?q={CloseRoll.Code}&limit=25",
            cancellationToken);
        var closeRoll = closeCandidates.GetProperty("items").EnumerateArray()
            .SingleOrDefault(candidate => candidate.GetProperty("labelId").GetGuid() == CloseRoll.LabelId);
        var closePositions = closeRoll.ValueKind == JsonValueKind.Object
            ? closeRoll.GetProperty("positions").EnumerateArray().ToArray()
            : [];
        if (closeRoll.ValueKind != JsonValueKind.Object
            || closeRoll.GetProperty("productId").GetGuid() != product.ProductId
            || closeRoll.GetProperty("physicalKg").GetString() != "1000"
            || !closeRoll.GetProperty("draftSelectable").GetBoolean()
            || closePositions.Length != 1)
        {
            throw new InvalidOperationException("The close-case Inventory roll did not expose one exact output position source.");
        }
        var outputPosition = closePositions[0];
        if (outputPosition.GetProperty("ownerKind").GetString() != "Company"
            || outputPosition.GetProperty("ownerId").GetGuid() != CompanyGdc
            || outputPosition.GetProperty("custodianKind").GetString() != "Company"
            || outputPosition.GetProperty("custodianId").GetGuid() != CompanyGdc
            || outputPosition.GetProperty("locationId").GetGuid() != locationId
            || outputPosition.GetProperty("productId").GetGuid() != product.ProductId
            || outputPosition.GetProperty("block").GetString() != "Free")
        {
            throw new InvalidOperationException("The close-case Inventory roll position differs from the accepted fixture facts.");
        }

        var candidates = await context.GetJsonAsync(
            RecorderActor,
            CompanyGdc,
            $"{ParentRollCandidatesPath}?q={ParentRollCode}&limit=25",
            cancellationToken);
        var parentRoll = candidates.GetProperty("items").EnumerateArray()
            .SingleOrDefault(candidate => candidate.GetProperty("labelId").GetGuid() == ParentRollId);
        if (parentRoll.ValueKind != JsonValueKind.Object
            || parentRoll.GetProperty("labelCode").GetString() != ParentRollCode
            || !parentRoll.GetProperty("draftSelectable").GetBoolean()
            || parentRoll.GetProperty("physicalKg").GetString() != "1000")
        {
            throw new InvalidOperationException("The real Inventory parent-roll candidate is not selectable for MFG.");
        }
        var parentRollVersion = parentRoll.GetProperty("labelVersion").GetString();
        if (string.IsNullOrWhiteSpace(parentRollVersion))
        {
            throw new InvalidOperationException("The real Inventory parent roll did not answer a label version.");
        }

        var plan = await context.PostJsonAsync(
            RecorderActor,
            CompanyGdc,
            $"{ManufacturingPath}/plans",
            new
            {
                planId = PlanId,
                workCenterId,
                inputs = new[]
                {
                    new
                    {
                        parentRollId = ParentRollId,
                        plannedKg = "1000",
                        expectedLabelVersion = parentRollVersion,
                    },
                },
                target = (object?)null,
            },
            "plan",
            cancellationToken);
        RequireString(plan, "status", "Draft", "Approved");

        // URT-D66 / URT-D70: a plan is approved only with a termin not before the Istanbul business day; the recorder keeps it.
        await EnterTerminAsync(context, PlanId, plan, "plan-termin", cancellationToken);
        var approved = await context.PostJsonAsync(
            ApproverActor,
            CompanyGdc,
            $"{ManufacturingPath}/plans/{PlanId:D}/approval",
            new { expectedVersion = 1 },
            "plan-approval",
            cancellationToken);
        RequireString(approved, "status", "Approved");

        var order = await context.PostJsonAsync(
            RecorderActor,
            CompanyGdc,
            $"{ManufacturingPath}/orders",
            new { orderId = OrderId, planId = PlanId },
            "order",
            cancellationToken);
        RequireString(order, "status", "Open");
        if (order.GetProperty("orderId").GetGuid() != OrderId)
        {
            throw new InvalidOperationException("The seeded order answered another id.");
        }

        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["recorderActor"] = RecorderActor,
            ["readerActor"] = ReaderActor,
            ["closerActor"] = CloserActor,
            ["approverActor"] = ApproverActor,
            ["companyId"] = CompanyGdc.ToString("D"),
            ["workCenterId"] = workCenterId.ToString("D"),
            ["orderId"] = OrderId.ToString("D"),
            ["rollId"] = ParentRollId.ToString("D"),
            ["issueRollId"] = IssueRoll.LabelId.ToString("D"),
            ["issueRollCode"] = IssueRoll.Code,
            ["replayRollId"] = ReplayRoll.LabelId.ToString("D"),
            ["replayRollCode"] = ReplayRoll.Code,
            ["conflictRollId"] = ConflictRoll.LabelId.ToString("D"),
            ["conflictRollCode"] = ConflictRoll.Code,
            ["listRollId"] = ListRoll.LabelId.ToString("D"),
            ["listRollCode"] = ListRoll.Code,
            ["closeRollId"] = CloseRoll.LabelId.ToString("D"),
            ["closeRollCode"] = CloseRoll.Code,
            ["planCreateRollId"] = PlanCreateRoll.LabelId.ToString("D"),
            ["planCreateRollCode"] = PlanCreateRoll.Code,
            ["planReplayRollId"] = PlanReplayRoll.LabelId.ToString("D"),
            ["planReplayRollCode"] = PlanReplayRoll.Code,
            ["planRefusalRollId"] = PlanRefusalRoll.LabelId.ToString("D"),
            ["planRefusalRollCode"] = PlanRefusalRoll.Code,
            ["outputUiRollId"] = OutputUiRoll.LabelId.ToString("D"),
            ["outputUiRollCode"] = OutputUiRoll.Code,
            ["outputProductId"] = closeRoll.GetProperty("productId").GetGuid().ToString("D"),
            ["outputProductVersion"] = product.ProductVersion,
            ["outputRequiredDocuments"] = closeRoll.GetProperty("requiredDocuments").GetRawText(),
            ["outputOwnerKind"] = outputPosition.GetProperty("ownerKind").GetString()!,
            ["outputOwnerId"] = outputPosition.GetProperty("ownerId").GetGuid().ToString("D"),
            ["outputCustodianKind"] = outputPosition.GetProperty("custodianKind").GetString()!,
            ["outputCustodianId"] = outputPosition.GetProperty("custodianId").GetGuid().ToString("D"),
            ["outputLocationId"] = outputPosition.GetProperty("locationId").GetGuid().ToString("D"),
            ["outputInitialBlock"] = outputPosition.GetProperty("block").GetString()!,
        };
    }

    private static async Task EnsureProductAuthorityAsync(
        BrowserSuiteFixtureContext context,
        CancellationToken cancellationToken)
    {
        var grants = new[]
        {
            (ProductMasterOperation.Read,
                Guid.Parse("b5000000-0000-4000-8000-00000000f001"),
                Guid.Parse("b5100000-0000-4000-8000-00000000f001")),
            (ProductMasterOperation.DraftCreate,
                Guid.Parse("b5000000-0000-4000-8000-00000000f002"),
                Guid.Parse("b5100000-0000-4000-8000-00000000f002")),
            (ProductMasterOperation.Activate,
                Guid.Parse("b5000000-0000-4000-8000-00000000f003"),
                Guid.Parse("b5100000-0000-4000-8000-00000000f003")),
        };
        await using var scope = context.Services.CreateAsyncScope();
        var assignments = scope.ServiceProvider.GetRequiredService<C01E2eProductMasterAssignmentFixtureWriter>();
        foreach (var (operation, assignmentId, decisionId) in grants)
        {
            await assignments.EnsureAsync(new ProductMasterAssignmentFixtureRow(
                assignmentId,
                ProductActorUserId,
                SystemAdministratorRoleId,
                operation,
                ProductIssuerUserId,
                ProductIssuerExternalIdentityId,
                decisionId,
                context.Label($"MFG genuine Product {operation}"),
                ProductAuthorityValidFrom), cancellationToken);
        }
    }

    private static async Task<GenuineProduct> EnsureGenuineProductAsync(
        BrowserSuiteFixtureContext context,
        CancellationToken cancellationToken)
    {
        var draft = new CreateProductDraftRequest(
            "SENTETIK browser-suite:mfg S235JR 1 mm x 1000 mm kaplamasiz sac",
            ProductInitialCodeGroupV1.SacGroupId,
            FamilyId: ProductInitialTechnicalDefinitionV1.HotRolledSlitCoilFamilyId,
            References: new ProductReferences(
                ProductInitialTechnicalDefinitionV1.TemplateId,
                "1",
                new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                {
                    ["thickness-mm"] = JsonSerializer.SerializeToElement(1m),
                    ["width-mm"] = JsonSerializer.SerializeToElement(1000m),
                    ["steel-grade"] = JsonSerializer.SerializeToElement("S235JR"),
                    ["coating"] = JsonSerializer.SerializeToElement("uncoated"),
                },
                new ProductUnitReferences(
                    Stock: ApprovedUnitProfileCatalog.GdcKilogramV1.UnitId,
                    Sales: ApprovedUnitProfileCatalog.GdcKilogramV1.UnitId)));

        var created = await context.PostJsonAsync(
            CariActor, CompanyGdc, ProductApiV1.BasePath, draft, "genuine-product-create", cancellationToken);
        if (created.GetProperty("isReplay").GetBoolean())
        {
            throw new InvalidOperationException("The first genuine Product create unexpectedly replayed.");
        }

        var createdCard = created.GetProperty("card");
        var createdProduct = createdCard.GetProperty("product");
        var productId = createdProduct.GetProperty("id").GetGuid();
        if (productId == Guid.Empty
            || createdProduct.GetProperty("code").GetString() != "SAC-1"
            || createdProduct.GetProperty("lifecycle").GetString() != "Draft"
            || createdProduct.GetProperty("version").GetString() != "1")
        {
            throw new InvalidOperationException("The genuine Product draft answer is not the exact SAC-1 card.");
        }

        var replay = await context.PostJsonAsync(
            CariActor, CompanyGdc, ProductApiV1.BasePath, draft, "genuine-product-create", cancellationToken);
        if (!replay.GetProperty("isReplay").GetBoolean()
            || replay.GetProperty("card").GetProperty("product").GetProperty("id").GetGuid() != productId)
        {
            throw new InvalidOperationException("The genuine Product create did not replay its exact card.");
        }

        var reopenedDraft = await context.GetJsonAsync(
            CariActor, CompanyGdc, $"{ProductApiV1.BasePath}/{productId:D}", cancellationToken);
        if (reopenedDraft.GetProperty("product").GetProperty("version").GetString() != "1")
        {
            throw new InvalidOperationException("The genuine Product draft did not reopen at version 1.");
        }

        var activated = await context.PostJsonAsync(
            CariActor,
            CompanyGdc,
            $"{ProductApiV1.BasePath}/{productId:D}/activation",
            new ActivateProductRequest("1"),
            "genuine-product-activate",
            cancellationToken);
        var activeProduct = activated.GetProperty("card").GetProperty("product");
        if (activeProduct.GetProperty("id").GetGuid() != productId
            || activeProduct.GetProperty("lifecycle").GetString() != "Active"
            || activeProduct.GetProperty("version").GetString() != "2")
        {
            throw new InvalidOperationException("The genuine Product did not activate at version 2.");
        }

        var reopenedActive = await context.GetJsonAsync(
            CariActor, CompanyGdc, $"{ProductApiV1.BasePath}/{productId:D}", cancellationToken);
        if (reopenedActive.GetProperty("product").GetProperty("lifecycle").GetString() != "Active"
            || reopenedActive.GetProperty("product").GetProperty("version").GetString() != "2"
            || reopenedActive.GetProperty("references").GetProperty("templateId").GetGuid()
                != ProductInitialTechnicalDefinitionV1.TemplateId)
        {
            throw new InvalidOperationException("The genuine active Product did not reopen with its template.");
        }

        return new GenuineProduct(productId, "2");
    }

    private sealed record GenuineProduct(Guid ProductId, string ProductVersion);

    /// <summary>
    /// URT-D25 / BS-10: a paint-line plan names a paint product from Product's explicit company paint membership list
    /// and a supplier from Cari. A fresh company has no list (the catalog answers NoSource and the plan form says the
    /// sources cannot be read), so the seed imports one through the REAL validate-then-apply workbook path and opens one
    /// SENTETIK supplier. Membership is an explicit list with no product-type classification, so the suite's own active
    /// SAC-1 card is its only member.
    /// </summary>
    private static async Task EnsurePaintSelectionSourcesAsync(
        BrowserSuiteFixtureContext context,
        CancellationToken cancellationToken)
    {
        const string fileName = "sentetik-mfg-boya-uyeligi.xlsx";
        var content = Convert.ToBase64String(PaintMembershipWorkbook("SAC-1"));
        var preview = await context.PostJsonAsync(
            PaintMembershipActor,
            CompanyGdc,
            $"{PaintMembershipsPath}/imports/validate",
            new { fileName, contentBase64 = content, productCodeColumn = (string?)null },
            "paint-membership-validate",
            cancellationToken);
        if (preview.GetProperty("errors").GetArrayLength() != 0
            || preview.GetProperty("rows").GetArrayLength() != 1
            || preview.GetProperty("sourceRowCount").GetInt32() != 1)
        {
            throw new InvalidOperationException("The paint membership workbook preview is not the single SAC-1 row.");
        }

        var applied = await context.PostJsonAsync(
            PaintMembershipActor,
            CompanyGdc,
            $"{PaintMembershipsPath}/imports",
            new
            {
                expectedVersion = preview.GetProperty("version").GetString(),
                fileName,
                contentBase64 = content,
                productCodeColumn = preview.GetProperty("productCodeColumn").GetString(),
                fileSha256 = preview.GetProperty("fileSha256").GetString(),
                previewToken = preview.GetProperty("previewToken").GetString(),
                sourceLabel = "SENTETIK browser-suite:mfg boya uyelik listesi",
                reason = "SENTETIK browser-suite:mfg boya secimi kabulu",
            },
            "paint-membership-apply",
            cancellationToken);
        if (applied.GetProperty("changedEntries").GetArrayLength() != 1)
        {
            throw new InvalidOperationException("The paint membership import did not add exactly SAC-1.");
        }

        await CariBrowserSeed.OpenPartyWithAccountAsync(
            context, CariActor, CompanyGdc, "paint-supplier-party", "Boya tedarikcisi", SupplierRole, cancellationToken);
    }

    /// <summary>The smallest workbook Product's reader accepts: one sheet, the default product code header, one code.</summary>
    private static byte[] PaintMembershipWorkbook(string productCode)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Entry(string path, string xml)
            {
                var entry = archive.CreateEntry(path);
                entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                writer.Write(xml);
            }

            Entry("[Content_Types].xml", "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"xml\" ContentType=\"application/xml\"/></Types>");
            Entry("xl/workbook.xml", "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"Boya\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
            Entry("xl/_rels/workbook.xml.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
            Entry("xl/worksheets/sheet1.xml", "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>"
                + "<row r=\"1\"><c r=\"A1\" t=\"inlineStr\"><is><t>" + ProductPaintMembershipLimitsV1.DefaultProductCodeColumn + "</t></is></c></row>"
                + "<row r=\"2\"><c r=\"A2\" t=\"inlineStr\"><is><t>" + System.Security.SecurityElement.Escape(productCode)
                + "</t></is></c></row></sheetData></worksheet>");
        }

        return stream.ToArray();
    }

    private static ParentRollFixture Roll(int suffix) => new(
        Guid.Parse($"c3000000-0000-4000-8000-{suffix:D12}"),
        Guid.Parse($"c3200000-0000-4000-8000-{suffix:D12}"),
        Guid.Parse($"c3300000-0000-4000-8000-{suffix:D12}"),
        $"SYN-MFG-ROLL-{suffix}",
        $"SYN-MFG-COIL-{suffix}");

    private static void RequireString(JsonElement answer, string property, params string[] allowed)
    {
        var value = answer.GetProperty(property).GetString();
        if (value is null || !allowed.Contains(value, StringComparer.Ordinal))
        {
            throw new InvalidOperationException(
                $"The seed expected {property} in [{string.Join(", ", allowed)}], the API answered '{value}'.");
        }
    }

    /// <summary>The fixed SENTETIK termin lead from the Istanbul business day (the browser spec's TERMIN_LEAD_DAYS).</summary>
    private const int TerminLeadDays = 7;

    private static async Task EnterTerminAsync(
        BrowserSuiteFixtureContext context, Guid planId, JsonElement plan, string step, CancellationToken cancellationToken)
    {
        TimeZoneInfo istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
        DateOnly termin = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, istanbul).DateTime)
            .AddDays(TerminLeadDays);
        await context.PostJsonAsync(
            RecorderActor,
            CompanyGdc,
            $"{ManufacturingPath}/plans/{planId:D}/due-date",
            new
            {
                expectedVersion = plan.GetProperty("version").GetInt64(),
                expectedDueDateRevision = plan.GetProperty("dueDateRevision").GetInt64(),
                requestedDueDate = termin.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            },
            step,
            cancellationToken);
    }
}
