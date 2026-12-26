using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Requests;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>
/// PUR-4a service without a database or a host: the fences, the replay, the owners in order (Cari supplier
/// account → APPROVED source request (A1-1) → Product purchase eligibility → Settings kg profile), the domain's
/// decision, the terminal refusals (§7, incl. the store's Σ-shares rule) and the mapping. SENTETIK / NOT_ENV.
/// Registered platform names stand in for the Purchasing names until the central catalogue knows them (the
/// Sales / Logistics tests' way).
/// </summary>
public sealed partial class PurchasingServiceTests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Party = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid Account = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid KgUnit = Guid.Parse("77777777-7777-4777-8777-777777777777");
    private static readonly Guid KgProfile = Guid.Parse("88888888-8888-4888-8888-888888888888");
    private static readonly Guid Product = Guid.Parse("99999999-9999-4999-8999-999999999999");
    private static readonly DateOnly Day = new(2026, 9, 19);
    private const string Actor = "synthetic-actor";
    private const string Approver = "synthetic-approver";
    private const string CreatePermission = ErpPermissions.CounterpartyPartiesCreate;
    private const string ReadPermission = ErpPermissions.CounterpartyPartiesRead;
    private const string ApprovePermission = ErpPermissions.CounterpartyAccountsCreate;
    private const string RevisePermission = ErpPermissions.PurchasingOrdersRevise;

    [Fact]
    public async Task A_request_and_an_order_bound_to_it_are_stored_once_with_the_owners_product_version_and_the_fences_measured()
    {
        var world = new World();

        var request = await world.Service().CreateRequestAsync(RequestOf("100"), Metadata("k-req"));
        Assert.False(request.IsReplay);
        Assert.Equal((Company, "Draft", "2", Day, 1), (request.Detail.Request.CompanyId, request.Detail.Request.Status, request.Detail.Request.Version,
            request.Detail.Request.EffectiveOn, request.Detail.Request.LineCount));
        var requestLine = Assert.Single(request.Detail.Lines);
        Assert.Equal((Product, "7", KgUnit, "100"), (requestLine.ProductId, requestLine.ProductVersion, requestLine.UnitId, requestLine.Quantity));

        var submitted = await world.Service().SubmitRequestAsync(request.Detail.Request.Id, new SubmitPurchaseRequestRequest("2"), Metadata("k-submit"));
        Assert.Equal(("Submitted", "3"), (submitted.Detail.Request.Status, submitted.Detail.Request.Version));
        await world.ApproveRequestAsApprover(request.Detail.Request.Id, "3");

        var order = await world.Service().CreateOrderAsync(OrderOf(request.Detail.Request.Id, requestLine.LineId, "60"), Metadata("k-order"));
        Assert.False(order.IsReplay);
        var header = order.Detail.Order;
        Assert.Equal((Company, "Draft", "2", Party, Account, request.Detail.Request.Id, Day, 1),
            (header.CompanyId, header.Status, header.Version, header.SupplierPartyId, header.CompanyAccountId, header.SourceRequestId, header.EffectiveOn, header.LineCount));
        var line = Assert.Single(order.Detail.Lines);
        Assert.Equal(("General", requestLine.LineId, Product, "7", KgUnit, "60", "0", "60", "0", "60"),
            (line.Kind, line.SourceRequestLineId, line.ProductId, line.ProductVersion, line.UnitId, line.Ordered, line.Technical, line.Committed, line.Accepted, line.Remaining));
        var envelope = world.Store.Envelopes.Last();
        Assert.Equal((Actor, CreatePermission, "synthetic-correlation", "k-order"), (envelope.ActorId, envelope.PermissionCode, envelope.CorrelationId, envelope.IdempotencyKey));
        Assert.True(world.Authority.Calls >= 10, $"measured {world.Authority.Calls} times");
        Assert.Equal(4, world.Store.Envelopes.Count);
    }

    [Fact]
    public async Task The_same_key_content_and_actor_replays_before_any_owner_is_asked()
    {
        var world = new World();
        var request = OrderOf(null, null, "5");
        var first = await world.Service().CreateOrderAsync(request, Metadata("k-1"));
        world.ResetOwnerCalls();

        var replay = await world.Service().CreateOrderAsync(request, Metadata("k-1", correlation: "second"));

        Assert.True(replay.IsReplay);
        Assert.Equal((first.Detail.Order.Id, "synthetic-correlation"), (replay.Detail.Order.Id, replay.OriginalCorrelationId));
        Assert.Equal((0, 0, 0), (world.Accounts.Calls, world.Products.Calls, world.Settings.Calls));
    }

    [Theory]
    [InlineData("passive-account", 409, PurchasingProblemCodesV1.AccountState, "passive_company_account")]
    [InlineData("not-supplier", 409, PurchasingProblemCodesV1.AccountState, "not_supplier")]
    [InlineData("not-found", 409, PurchasingProblemCodesV1.AccountState, "invalid_reference")]
    [InlineData("other-company", 409, PurchasingProblemCodesV1.AccountState, "company_mismatch")]
    [InlineData("denied", 403, "forbidden", null)]
    [InlineData("unavailable", 503, PurchasingProblemCodesV1.CounterpartyProviderUnavailable, null)]
    public async Task The_supplier_is_the_Cari_owners_answer_read_before_any_line(string fault, int status, string code, string? fieldCode)
    {
        var world = new World { Accounts = { Fault = fault } };

        var refusal = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().CreateOrderAsync(OrderOf(null, null, "5"), Metadata("k-1")));

        Assert.Equal((status, code, 0, 0), (refusal.Status, refusal.Code, world.Products.Calls, world.Settings.Calls));
        if (fieldCode is not null)
        {
            Assert.Contains(refusal.Errors, error => error.Code == fieldCode);
        }

        Assert.Empty(world.Store.Envelopes);
    }

    [Fact]
    public async Task Without_the_Product_owners_purchase_eligibility_every_create_is_503_fail_closed_and_nothing_is_stored()
    {
        var world = new World { ProductsPublished = false };

        var refusal = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().CreateRequestAsync(RequestOf("1"), Metadata("k-1")));

        Assert.Equal((503, PurchasingProblemCodesV1.ProductEligibilityUnavailable, 0), (refusal.Status, refusal.Code, world.Settings.Calls));
        Assert.Empty(world.Store.Envelopes);
    }

    [Theory]
    [InlineData("not-purchasable", 422, PurchasingProblemCodesV1.UnsupportedProduct, "lines[0].productId", "not_purchasable")]
    [InlineData("denied", 403, "forbidden", null, null)]
    [InlineData("unavailable", 503, PurchasingProblemCodesV1.ProductEligibilityUnavailable, null, null)]
    [InlineData("throws", 503, PurchasingProblemCodesV1.ProductEligibilityUnavailable, null, null)]
    [InlineData("empty-refusal", 503, PurchasingProblemCodesV1.ReferenceProviderInvalid, null, null)]
    [InlineData("blank-version", 503, PurchasingProblemCodesV1.ReferenceProviderInvalid, null, null)]
    public async Task The_product_is_the_Product_owners_answer_with_its_codes_prefixed_by_the_line(string fault, int status, string code, string? field, string? fieldCode)
    {
        var world = new World { Products = { Fault = fault } };

        var refusal = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().CreateRequestAsync(RequestOf("1"), Metadata("k-1")));

        Assert.Equal((status, code), (refusal.Status, refusal.Code));
        if (field is not null)
        {
            Assert.Equal((field, fieldCode), (refusal.Errors[0].Field, refusal.Errors[0].Code));
        }

        Assert.Equal(0, world.Settings.Calls);
        Assert.Empty(world.Store.Envelopes);
    }

    [Fact]
    public async Task A_stale_product_version_is_a_recorded_terminal_refusal_of_the_create_key_and_replays()
    {
        var world = new World { Products = { Fault = "version-conflict" } };
        var request = RequestOf("1");

        var refusal = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().CreateRequestAsync(request, Metadata("k-1")));
        Assert.Equal((409, PurchasingProblemCodesV1.VersionConflict, false, "lines[0].expectedProductVersion", "version_conflict"),
            (refusal.Status, refusal.Code, refusal.IsReplay, refusal.Errors[0].Field, refusal.Errors[0].Code));
        Assert.Equal((PurchasingCommands.RequestCreateV1, 1), (Assert.Single(world.Store.Refusals).Command, world.Store.Refusals.Count));

        world.Products.Fault = "";
        var again = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().CreateRequestAsync(request, Metadata("k-1", correlation: "retry")));
        Assert.Equal((409, PurchasingProblemCodesV1.VersionConflict, true, "synthetic-correlation"), (again.Status, again.Code, again.IsReplay, again.OriginalCorrelationId));
        Assert.Empty(world.Store.Envelopes);
    }

    [Theory]
    [InlineData("draft", "sourceRequestId", "not_approved")]
    [InlineData("submitted", "sourceRequestId", "not_approved")]
    [InlineData("rejected", "sourceRequestId", "not_approved")]
    [InlineData("missing", "sourceRequestId", "invalid_reference")]
    [InlineData("unknown-line", "lines[0].sourceRequestLineId", "invalid_reference")]
    [InlineData("other-product", "lines[0].productId", "source_line_mismatch")]
    [InlineData("other-unit", "lines[0].unitId", "source_line_mismatch")]
    public async Task Only_an_approved_request_of_this_company_is_sourced_and_a_bound_line_keeps_the_request_lines_product_and_unit(string fault, string field, string fieldCode)
    {
        // A1-1 (ALS-D2 / ALS-D16): an order is opened only for an APPROVED request; Draft, Submitted and Rejected are refused.
        var world = new World();
        var created = await world.Service().CreateRequestAsync(RequestOf("100"), Metadata("k-req"));
        var requestId = created.Detail.Request.Id;
        var requestLineId = created.Detail.Lines[0].LineId;
        if (fault != "draft")
        {
            await world.Service().SubmitRequestAsync(requestId, new SubmitPurchaseRequestRequest("2"), Metadata("k-submit"));
        }

        if (fault == "rejected")
        {
            await world.AsApprover(() => world.Service().RejectRequestAsync(requestId, new RejectPurchaseRequestRequest("3", "SENTETIK gerekçe"), Metadata("k-reject")));
        }
        else if (fault is not ("draft" or "submitted"))
        {
            await world.ApproveRequestAsApprover(requestId, "3");
        }

        var order = fault switch
        {
            "missing" => OrderOf(Guid.NewGuid(), requestLineId, "10"),
            "unknown-line" => OrderOf(requestId, Guid.NewGuid(), "10"),
            "other-product" => OrderOf(requestId, requestLineId, "10", productId: Guid.NewGuid()),
            "other-unit" => OrderOf(requestId, requestLineId, "10", unitId: Guid.NewGuid()),
            _ => OrderOf(requestId, requestLineId, "10"),
        };
        world.ResetOwnerCalls();

        var refusal = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().CreateOrderAsync(order, Metadata("k-order")));

        Assert.Equal((409, PurchasingProblemCodesV1.RequestState, field, fieldCode), (refusal.Status, refusal.Code, refusal.Errors[0].Field, refusal.Errors[0].Code));
        // The request is read after the supplier and before any product or unit: nothing of the line owners was asked.
        Assert.Equal((1, 0, 0), (world.Accounts.Calls, world.Products.Calls, world.Settings.Calls));
        Assert.Equal(fault switch { "draft" => 1, "submitted" => 2, _ => 3 }, world.Store.Envelopes.Count);
    }

    [Theory]
    [InlineData("unit-not-found", 422, PurchasingProblemCodesV1.UnsupportedUnit)]
    [InlineData("unit-piece", 422, PurchasingProblemCodesV1.UnsupportedUnit)]
    [InlineData("unit-other-company", 422, PurchasingProblemCodesV1.UnsupportedUnit)]
    [InlineData("unit-access-denied", 403, "forbidden")]
    [InlineData("unit-unavailable", 503, "settings_provider_unavailable")]
    public async Task The_unit_is_the_Settings_kilogram_profile_or_nothing(string fault, int status, string code)
    {
        var world = new World { Settings = { Fault = fault } };

        var refusal = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().CreateOrderAsync(OrderOf(null, null, "5"), Metadata("k-1")));

        Assert.Equal((status, code), (refusal.Status, refusal.Code));
        Assert.Empty(world.Store.Envelopes);
    }

    [Fact]
    public async Task A_quantity_beyond_the_profiles_scale_is_refused_never_rounded()
    {
        var world = new World();

        var refusal = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().CreateOrderAsync(OrderOf(null, null, "1.2345"), Metadata("k-1")));

        Assert.Equal((422, PurchasingProblemCodesV1.UnsupportedUnit, "lines[0].unitId", PurchaseUnitCodes.QuantityScaleExceeded),
            (refusal.Status, refusal.Code, refusal.Errors[0].Field, refusal.Errors[0].Code));
    }

    [Theory]
    [InlineData("2.9999999999999999999999999999999")]
    [InlineData("1.00000000000000000000000000000001")]
    public async Task A_quantity_text_longer_than_a_decimal_holds_is_refused_on_the_text_and_never_rounded(string text)
    {
        // FİNANS #350 P2-1 (the same pattern here): decimal.Parse would round these past 28 digits; the text is refused before any conversion.
        var world = new World();
        var refusal = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().CreateOrderAsync(OrderOf(null, null, text), Metadata("k-long")));
        Assert.Equal((422, PurchasingProblemCodesV1.UnsupportedUnit, "lines[0].unitId", PurchaseUnitCodes.QuantityScaleExceeded),
            (refusal.Status, refusal.Code, refusal.Errors[0].Field, refusal.Errors[0].Code));
        Assert.Empty(world.Store.Envelopes);
    }

    [Fact]
    public async Task A_quantity_with_more_than_fifteen_integer_digits_does_not_fit_the_column_and_is_refused_before_any_owner()
    {
        var world = new World();
        var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().CreateOrderAsync(OrderOf(null, null, "1234567890123456"), Metadata("k-wide")));
        Assert.Equal((422, "validation_failed", "lines[0].quantity", PurchasingStoreCodes.ValueDoesNotFit),
            (refused.Status, refused.Code, refused.Errors[0].Field, refused.Errors[0].Code));
        Assert.Empty(world.Store.Envelopes);
        Assert.Equal("1.25", (await world.Service().CreateOrderAsync(OrderOf(null, null, "000000000000000001.250"), Metadata("k-zeros"))).Detail.Lines[0].Ordered);
    }

    [Fact]
    public async Task A_same_key_race_lost_on_a_terminal_path_answers_the_winners_stored_transition()
    {
        // ADR-011 §8 (FİNANS #350 P3-1, the same pattern here): B loads the order after A approved it under the same key, hits a stale
        // version, and finds the key taken when recording the refusal: A's stored transition is B's answer, as a replay.
        var world = new World();
        var id = (await world.Service().CreateOrderAsync(OrderOf(null, null, "5"), Metadata("k-create"))).Detail.Order.Id;
        await world.AsApprover(() => world.Service().ApproveOrderAsync(id, new ApprovePurchaseOrderRequest("2"), Metadata("k-approve-a")));
        world.Store.BeforeRefusal = (envelope, hash, command) => world.Store.PlantWinner(envelope, hash, command, id, "SENTETIK-winner");

        var answer = await world.Service().ApproveOrderAsync(id, new ApprovePurchaseOrderRequest("2"), Metadata("k-approve-b"));

        Assert.Equal((true, "SENTETIK-winner", "Approved", "3"), (answer.IsReplay, answer.OriginalCorrelationId, answer.Detail.Order.Status, answer.Detail.Order.Version));
        Assert.Empty(world.Store.Refusals);
    }

    [Theory]
    [InlineData("permission")]
    [InlineData("actor")]
    [InlineData("company")]
    public async Task A_terminal_refusal_rechecks_the_original_authority_before_it_is_recorded(string drift)
    {
        var world = new World();
        var service = world.Service();
        var id = (await service.CreateOrderAsync(OrderOf(null, null, "5"), Metadata("k-create-terminal-fence"))).Detail.Order.Id;
        await world.AsApprover(() => service.ApproveOrderAsync(id, new ApprovePurchaseOrderRequest("2"), Metadata("k-winning-transition")));
        world.Store.BeforeMutation = () =>
        {
            switch (drift)
            {
                case "permission":
                    world.Authority.Granted = false;
                    break;
                case "actor":
                    world.User.CurrentActor = "synthetic-other-actor";
                    break;
                case "company":
                    world.Company.CurrentCompanyId = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
                    break;
            }
        };

        var denied = await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            service.ApproveOrderAsync(id, new ApprovePurchaseOrderRequest("2"), Metadata("k-terminal-fence")));

        Assert.Equal((403, "forbidden", false, null),
            (denied.Status, denied.Code, denied.IsReplay, denied.OriginalCorrelationId));
        Assert.Empty(world.Store.Refusals);
        Assert.Single(world.Store.Transitions);
    }

    [Fact]
    public async Task A_terminal_race_winner_is_not_disclosed_after_the_grant_is_revoked()
    {
        var world = new World();
        var service = world.Service();
        var id = (await service.CreateOrderAsync(OrderOf(null, null, "5"), Metadata("k-create-race-fence"))).Detail.Order.Id;
        await world.AsApprover(() => service.ApproveOrderAsync(id, new ApprovePurchaseOrderRequest("2"), Metadata("k-winning-transition")));
        world.Store.BeforeRefusal = (envelope, hash, command) =>
        {
            world.Store.PlantWinner(envelope, hash, command, id, "SENTETIK-protected-winner");
            world.Store.AfterReplay = () => world.Authority.Granted = false;
        };

        var denied = await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            service.ApproveOrderAsync(id, new ApprovePurchaseOrderRequest("2"), Metadata("k-losing-terminal")));

        Assert.Equal((403, "forbidden", false, null),
            (denied.Status, denied.Code, denied.IsReplay, denied.OriginalCorrelationId));
        Assert.Empty(world.Store.Refusals);
        Assert.Single(world.Store.Transitions);
    }

    [Fact]
    public async Task Cancellation_from_the_terminal_winner_read_is_not_translated()
    {
        var world = new World();
        var service = world.Service();
        var id = (await service.CreateOrderAsync(OrderOf(null, null, "5"), Metadata("k-create-cancel"))).Detail.Order.Id;
        await world.AsApprover(() => service.ApproveOrderAsync(id, new ApprovePurchaseOrderRequest("2"), Metadata("k-winning-transition")));
        world.Store.BeforeRefusal = (envelope, hash, command) =>
        {
            world.Store.PlantWinner(envelope, hash, command, id, "SENTETIK-protected-winner");
            world.Store.ReplayFault = new OperationCanceledException("synthetic cancellation");
        };

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            service.ApproveOrderAsync(id, new ApprovePurchaseOrderRequest("2"), Metadata("k-losing-terminal")));

        Assert.Empty(world.Store.Refusals);
        Assert.Single(world.Store.Transitions);
    }

    [Fact]
    public async Task Approval_moves_the_order_one_version_under_the_approve_name_and_a_stale_version_is_a_recorded_terminal_refusal_that_replays()
    {
        var world = new World();
        var created = await world.Service().CreateOrderAsync(OrderOf(null, null, "5"), Metadata("k-create"));
        var id = created.Detail.Order.Id;

        var approved = await world.AsApprover(() => world.Service().ApproveOrderAsync(id, new ApprovePurchaseOrderRequest("2"), Metadata("k-approve")));
        Assert.Equal(("Approved", "3", ApprovePermission), (approved.Detail.Order.Status, approved.Detail.Order.Version, world.Authority.LastPermission));
        Assert.Single(world.Store.Transitions);

        var stale = new ApprovePurchaseOrderRequest("2");
        var refusal = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().ApproveOrderAsync(id, stale, Metadata("k-stale")));
        Assert.Equal((409, PurchasingProblemCodesV1.VersionConflict, false, "expectedVersion"), (refusal.Status, refusal.Code, refusal.IsReplay, refusal.Errors[0].Field));
        var again = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().ApproveOrderAsync(id, stale, Metadata("k-stale", correlation: "retry")));
        Assert.Equal((409, PurchasingProblemCodesV1.VersionConflict, true, "synthetic-correlation"), (again.Status, again.Code, again.IsReplay, again.OriginalCorrelationId));

        // Approving an approved order is a state refusal (terminal, §7); the record stays at version 3.
        var state = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().ApproveOrderAsync(id, new ApprovePurchaseOrderRequest("3"), Metadata("k-again")));
        Assert.Equal((409, PurchasingProblemCodesV1.OrderState, "status"), (state.Status, state.Code, state.Errors[0].Field));
        Assert.Equal("3", (await world.Service().GetOrderDetailAsync(id)).Order.Version);
        Assert.Equal(2, world.Store.Refusals.Count);

        world.Bindings = world.Bindings with { ApprovePermission = null };
        var unbound = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().ApproveOrderAsync(id, new ApprovePurchaseOrderRequest("3"), Metadata("k-unbound")));
        Assert.Equal((503, PurchasingProblemCodesV1.PermissionUnregistered), (unbound.Status, unbound.Code));
    }

    [Fact]
    public async Task The_orders_preparer_cannot_approve_it_a_recorded_terminal_409_that_replays_and_another_actor_still_can()
    {
        // A2a-5a (ALS-D3, Fable F-015): hazırlayan ≠ onaylayan. The preparer is the actor who created the order; the refusal is terminal (§7)
        // under the approve name, replays under its key, and leaves the order at its version for a different actor to approve.
        var world = new World();
        var id = (await world.Service().CreateOrderAsync(OrderOf(null, null, "5"), Metadata("k-create"))).Detail.Order.Id;

        var refusal = await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            world.Service().ApproveOrderAsync(id, new ApprovePurchaseOrderRequest("2"), Metadata("k-self-approve")));
        Assert.Equal((409, PurchasingProblemCodesV1.OrderSameActor, false, "actor", "purchasing_order_same_actor"),
            (refusal.Status, refusal.Code, refusal.IsReplay, refusal.Errors[0].Field, refusal.Errors[0].Code));
        var recorded = Assert.Single(world.Store.Refusals);
        Assert.Equal((PurchasingCommands.OrderApproveV1, PurchasingProblemCodesV1.OrderSameActor), (recorded.Command, recorded.Refusal.Code));
        var again = await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            world.Service().ApproveOrderAsync(id, new ApprovePurchaseOrderRequest("2"), Metadata("k-self-approve", correlation: "retry")));
        Assert.Equal((409, PurchasingProblemCodesV1.OrderSameActor, true), (again.Status, again.Code, again.IsReplay));
        Assert.Equal(("Draft", "2"), ((await world.Service().GetOrderDetailAsync(id)).Order.Status, (await world.Service().GetOrderDetailAsync(id)).Order.Version));
        Assert.Empty(world.Store.Transitions);

        var approved = await world.AsApprover(() => world.Service().ApproveOrderAsync(id, new ApprovePurchaseOrderRequest("2"), Metadata("k-approve")));
        Assert.Equal(("Approved", "3"), (approved.Detail.Order.Status, approved.Detail.Order.Version));
    }

    [Fact]
    public async Task The_stores_sum_of_shares_refusal_at_approval_is_terminal_with_the_stores_field_errors()
    {
        var world = new World();
        var created = await world.Service().CreateOrderAsync(OrderOf(null, null, "5"), Metadata("k-create"));
        var id = created.Detail.Order.Id;
        world.Store.OverSourced = true;

        var refusal = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().ApproveOrderAsync(id, new ApprovePurchaseOrderRequest("2"), Metadata("k-approve")));

        Assert.Equal((409, PurchasingProblemCodesV1.RequestLineOverSourced, false, "lines[0].sourceRequestLineId", "purchasing_request_line_over_sourced"),
            (refusal.Status, refusal.Code, refusal.IsReplay, refusal.Errors[0].Field, refusal.Errors[0].Code));
        var recorded = Assert.Single(world.Store.Refusals);
        Assert.Equal((PurchasingCommands.OrderApproveV1, PurchasingProblemCodesV1.RequestLineOverSourced), (recorded.Command, recorded.Refusal.Code));
        var again = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().ApproveOrderAsync(id, new ApprovePurchaseOrderRequest("2"), Metadata("k-approve", correlation: "retry")));
        Assert.True(again.IsReplay);
        Assert.Equal("2", (await world.Service().GetOrderDetailAsync(id)).Order.Version);
    }

    [Fact]
    public async Task Submitting_a_submitted_request_is_a_terminal_state_refusal()
    {
        var world = new World();
        var created = await world.Service().CreateRequestAsync(RequestOf("1"), Metadata("k-req"));
        var id = created.Detail.Request.Id;
        await world.Service().SubmitRequestAsync(id, new SubmitPurchaseRequestRequest("2"), Metadata("k-submit"));

        var refusal = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().SubmitRequestAsync(id, new SubmitPurchaseRequestRequest("3"), Metadata("k-submit-2")));

        Assert.Equal((409, PurchasingProblemCodesV1.RequestNotDraft, "status"), (refusal.Status, refusal.Code, refusal.Errors[0].Field));
        Assert.Single(world.Store.Refusals);
    }

    [Fact]
    public async Task Authority_is_measured_before_the_replay_and_a_lost_grant_refuses_before_the_store()
    {
        var world = new World { Authority = { Granted = false } };

        var refusal = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().CreateOrderAsync(OrderOf(null, null, "5"), Metadata("k-1")));

        Assert.Equal(403, refusal.Status);
        Assert.Equal((0, 0, 0), (world.Store.Replays, world.Accounts.Calls, world.Store.Envelopes.Count));
    }

    [Fact]
    public async Task Another_companys_record_is_404_and_the_lists_filter_on_an_exact_status_name()
    {
        var world = new World();
        await world.Service().CreateOrderAsync(OrderOf(null, null, "5"), Metadata("k-1"));
        await world.Service().CreateRequestAsync(RequestOf("1"), Metadata("k-2"));

        var missing = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().GetOrderDetailAsync(Guid.NewGuid()));
        Assert.Equal(404, missing.Status);
        Assert.Single((await world.Service().GetOrderListAsync(new PurchaseOrderListQuery(Status: "Draft"))).Items);
        Assert.Empty((await world.Service().GetOrderListAsync(new PurchaseOrderListQuery(Status: "Approved"))).Items);
        Assert.Single((await world.Service().GetOrderListAsync(new PurchaseOrderListQuery(SupplierPartyId: Party))).Items);
        Assert.Empty((await world.Service().GetOrderListAsync(new PurchaseOrderListQuery(SupplierPartyId: Guid.NewGuid()))).Items);
        Assert.Single((await world.Service().GetRequestListAsync(new PurchaseRequestListQuery(Status: "Draft"))).Items);
        Assert.Empty((await world.Service().GetRequestListAsync(new PurchaseRequestListQuery(Status: "Submitted"))).Items);
        var bad = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().GetOrderListAsync(new PurchaseOrderListQuery(Status: "draft")));
        Assert.Equal((400, "validation_failed"), (bad.Status, bad.Code));
        // A1-1: Approved and Rejected are request statuses now; an order-only name is still refused.
        Assert.Empty((await world.Service().GetRequestListAsync(new PurchaseRequestListQuery(Status: "Approved"))).Items);
        Assert.Empty((await world.Service().GetRequestListAsync(new PurchaseRequestListQuery(Status: "Rejected"))).Items);
        var wrongKind = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().GetRequestListAsync(new PurchaseRequestListQuery(Status: "Closed")));
        Assert.Equal(400, wrongKind.Status);
        var emptySupplier = await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            world.Service().GetOrderListAsync(new PurchaseOrderListQuery(SupplierPartyId: Guid.Empty)));
        Assert.Equal((400, "validation_failed"), (emptySupplier.Status, emptySupplier.Code));
        Assert.Equal(ReadPermission, world.Authority.LastPermission);
    }

    [Fact]
    public void The_wire_shapes_are_strict()
    {
        Assert.Throws<System.Text.Json.JsonException>(() => PurchasingJson.ReadCreateOrder("{}"));
        Assert.Throws<System.Text.Json.JsonException>(() => PurchasingJson.ReadApprove("{\"expectedVersion\":\"0\"}"));
        Assert.Throws<System.Text.Json.JsonException>(() => PurchasingJson.ReadSubmit("{\"expectedVersion\":\"1\",\"extra\":1}"));
        // A bound line needs a source request; the same request line binds once per order.
        var line = $"{{\"lineId\":\"{Guid.NewGuid():D}\",\"productId\":\"{Product:D}\",\"expectedProductVersion\":\"7\",\"unitId\":\"{KgUnit:D}\",\"quantity\":\"6\",\"sourceRequestLineId\":\"{Guid.NewGuid():D}\"}}";
        Assert.Throws<System.Text.Json.JsonException>(() => PurchasingJson.ReadCreateOrder(
            $"{{\"supplierPartyId\":\"{Party:D}\",\"companyAccountId\":\"{Account:D}\",\"sourceRequestId\":null,\"effectiveOn\":\"2026-09-19\",\"lines\":[{line}]}}"));
        var order = PurchasingJson.ReadCreateOrder(
            $"{{\"supplierPartyId\":\"{Party:D}\",\"companyAccountId\":\"{Account:D}\",\"sourceRequestId\":\"{Guid.NewGuid():D}\",\"effectiveOn\":\"2026-09-19\",\"lines\":[{line}]}}");
        Assert.Equal("6", order.Lines[0].Quantity);
        Assert.NotEqual(PurchasingRequestHash.Compute(PurchasingCommands.OrderCreateV1, OrderOf(null, null, "1.25")),
            PurchasingRequestHash.Compute(PurchasingCommands.OrderCreateV1, OrderOf(null, null, "1.250")));
    }

    // ---- world ----------------------------------------------------------------------------------

    private static CreatePurchaseRequestRequest RequestOf(string quantity) =>
        new(Day, [new PurchaseRequestLineRequest(Guid.NewGuid(), Product, "7", KgUnit, quantity)]);

    private static CreatePurchaseOrderRequest OrderOf(Guid? sourceRequestId, Guid? sourceRequestLineId, string quantity, Guid? productId = null, Guid? unitId = null) =>
        new(Party, Account, sourceRequestId, Day,
            [new PurchaseOrderLineRequest(Guid.NewGuid(), productId ?? Product, "7", unitId ?? KgUnit, quantity, sourceRequestLineId, PriceLater: true)]);

    private static PurchasingCommandMetadata Metadata(string key, string correlation = "synthetic-correlation") =>
        new(key, correlation, null, DateTimeOffset.UtcNow);

    private sealed class FixedOverdeliveryPolicies(decimal? warning, decimal approval = 0m, long version = 3) : ISettingsGoodsReceiptOverdeliveryPolicyProviderV1
    {
        public int Reads { get; private set; }

        public Task<SettingsGoodsReceiptOverdeliveryPolicyV1?> GetAsync(Guid companyId, CancellationToken cancellationToken = default)
        {
            Reads++;
            return Task.FromResult(warning is { } percent
                ? new SettingsGoodsReceiptOverdeliveryPolicyV1(companyId, Guid.Parse("a6177000-0000-4000-8000-000000000001"), version, percent, approval) : null);
        }
    }

    private sealed class FixedPieceUnits(PurchaseProductPieceUnitAnswerV1 answer) : IPurchaseProductPieceUnitPortV1
    {
        public PurchaseProductPieceUnitAnswerV1 Answer { get; set; } = answer;

        public Task<PurchaseProductPieceUnitAnswerV1> ReadAsync(Guid productId, CancellationToken cancellationToken = default) => Task.FromResult(Answer);
    }

    private sealed class World
    {
        public MutableCompanyContext Company { get; } = new();
        public FixedUser User { get; } = new();
        public FixedAuthority Authority { get; init; } = new();
        public FakeAccounts Accounts { get; init; } = new();
        public FakeProducts Products { get; init; } = new();
        public bool ProductsPublished { get; init; } = true;
        public FakeSettings Settings { get; init; } = new();
        public FakeStore Store { get; init; } = new();
        public FakeMoney Money { get; init; } = new();

        /// <summary>A2a-1b: the money owner the service is composed with instead of <see cref="Money"/> (e.g. the real approved Settings provider).</summary>
        public ISettingsPrerequisiteProvider? MoneyOwner { get; set; }

        /// <summary>A2a-1b: the candidate read the service is composed with instead of <see cref="Money"/>.</summary>
        public ISettingsMoneyCandidateReaderV2? CandidateOwner { get; set; }

        /// <summary>A2a-2: the Settings line tax port the service is composed with (null: not composed).</summary>
        public ISettingsLineTaxResolverV1? LineTaxes { get; set; }

        /// <summary>A4b: the Sales approved-line port the service is composed with (null: not composed, Sales lines stay closed).</summary>
        public IPurchaseRequestSalesSourcePortV1? SalesSources { get; set; }
        /// <summary>F-017 F17-4: the Inventory link participant the service is composed with (null: not composed).</summary>
        public IPurchaseFutureAllocationLinkParticipantV1? AllocationLinks { get; set; }

        /// <summary>AK-3 (SAT-D437): the Product theoretical kg/piece port the service is composed with (null: not composed).</summary>
        public IPurchaseTheoreticalKilogramsPerUnitPortV1? TheoreticalKilograms { get; set; }

        /// <summary>KIM-D128: whether the product card has the ADET unit (null: not composed, a kilogram delivery is 503).</summary>
        public IPurchaseProductPieceUnitPortV1? ProductPieceUnits { get; set; } = new FixedPieceUnits(PurchaseProductPieceUnitAnswerV1.NotOnCard);

        /// <summary>KLN-D45: the Ayarlar receipt policy the service is composed with (null: not composed, every tolerance NotSet).</summary>
        public IPurchaseGoodsReceiptPolicyReadPortV1? ReceiptPolicy { get; set; }

        /// <summary>AG-177 (ALS-D114): the Settings overdelivery thresholds; a kilogram delivery needs them (null: not composed).</summary>
        public ISettingsGoodsReceiptOverdeliveryPolicyProviderV1? OverdeliveryPolicies { get; set; } = new FixedOverdeliveryPolicies(2m, 5m);

        /// <summary>ALC-S16 / AK-3b: the bulk receipt store and transaction host the service is composed with (null: not composed).</summary>
        public IPurchaseGoodsReceiptBatchStore? BatchStore { get; set; }
        public IPurchaseGoodsReceiptBatchTransactionV1? BatchTransactions { get; set; }

        /// <summary>AG-031: the company's line approval setting (null: not composed, the order keeps its one approval).</summary>
        public LineApprovalSetting? LineApprovals { get; set; }

        public PurchasingServiceBindings Bindings { get; set; } = new(CreatePermission, ReadPermission, ApprovePermission, RevisePermission: RevisePermission);

        public PurchasingService Service(IPurchaseGoodsReceiptTransactionV1? receipts = null, IPurchaseGoodsReceiptReadsV1? reads = null,
            IPurchaseReceiptReversalTransactionV1? reversals = null, IPurchaseSupplierReturnStore? returns = null,
            IPurchaseSupplierReturnInvoiceCostReadPortV1? returnCosts = null,
            IPurchaseReceiptReversalBatchTransactionV1? reversalBatches = null,
            IPurchaseSupplierReturnCostSourceReadPortV1? returnSources = null,
            IPurchaseSupplierReturnLineageReadPortV1? returnLineage = null, PurchaseSupplierReturnPolicyV1? returnPolicy = null,
            IPurchaseSupplierReturnTransactionV1? returnExits = null)
        {
            return new PurchasingService(Company, User, Authority, new FixedCorrelation(), Accounts, ProductsPublished ? Products : null,
                new PurchaseUnitVerifier(Settings), Store, Bindings, TimeProvider.System, receipts, reads, MoneyOwner ?? Money, CandidateOwner ?? Money, LineTaxes, SalesSources,
                allocationLinks: AllocationLinks, receiptReversals: reversals, returnStore: returns, returnInvoiceCosts: returnCosts,
                receiptReversalBatches: reversalBatches, returnCostSources: returnSources, theoreticalKilograms: TheoreticalKilograms,
                receiptPolicy: ReceiptPolicy, returnLineage: returnLineage, returnPolicy: returnPolicy, returnTransactions: returnExits,
                batchStore: BatchStore, batchTransactions: BatchTransactions,
                overdeliveryPolicies: OverdeliveryPolicies, productPieceUnits: ProductPieceUnits, lineApprovalPolicies: LineApprovals);
        }

        /// <summary>Runs one call as the synthetic approver (not the request's preparer or submitter) and switches back.</summary>
        public async Task<T> AsApprover<T>(Func<Task<T>> call)
        {
            User.CurrentActor = Approver;
            try
            {
                return await call();
            }
            finally
            {
                User.CurrentActor = Actor;
            }
        }

        public Task<PurchaseRequestResponse> ApproveRequestAsApprover(Guid requestId, string version) =>
            AsApprover(() => Service().ApproveRequestAsync(requestId, new ApprovePurchaseRequestRequest(version), Metadata($"k-approve-request-{requestId:N}")));

        public void ResetOwnerCalls()
        {
            Accounts.Calls = 0;
            Products.Calls = 0;
            Settings.Calls = 0;
        }
    }

    private sealed class FixedUser : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string CurrentActor { get; set; } = Actor;
        public string? UserId => CurrentActor;
        public HashSet<Guid> Allowed { get; } = [Company, Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa")];
        public IReadOnlySet<Guid> AllowedCompanyIds => Allowed;
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }

    private sealed class MutableCompanyContext : ICompanyContext
    {
        public Guid CurrentCompanyId { get; set; } = Company;
        public bool IsResolved => true;
        public Guid CompanyId => CurrentCompanyId;

        public void Set(Guid companyId)
        {
            if (companyId == Guid.Empty)
            {
                throw new ArgumentException("Company id cannot be empty.", nameof(companyId));
            }

            CurrentCompanyId = companyId;
        }
    }

    private sealed class FixedAuthority : IErpAuthorityRevalidationService
    {
        public bool Granted { get; set; } = true;
        public int Calls { get; private set; }
        public string? LastPermission { get; private set; }

        public List<string> Measured { get; } = [];

        /// <summary>A2a-1: names refused even while <see cref="Granted"/> (e.g. the price read, to see the Withheld answer).</summary>
        public HashSet<string> Denied { get; } = new(StringComparer.Ordinal);

        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
        {
            Calls++;
            LastPermission = permission;
            Measured.Add(permission);
            return Task.FromResult(new PermissionScope(Granted && !Denied.Contains(permission), true, new HashSet<string>(["ROLE-A"], StringComparer.Ordinal),
                new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
        }
    }

    private sealed class FixedCorrelation : ICorrelationContext
    {
        public bool IsResolved => true;
        public string CorrelationId => "synthetic-correlation";
        public string? CausationId => null;
        public string SourceChannel => "Web";
        public string? ClientIpAddress => "127.0.0.1";
        public string? UserAgent => "SENTETIK-agent";

        public void Set(string correlationId, string? causationId, string sourceChannel, string? clientIpAddress, string? userAgent)
        {
        }
    }

    private sealed class FakeAccounts : IPurchasingPartyAccountPortV1
    {
        /// <summary>A2a-1b: the company the owner answers for (the synthetic company unless a test composes another one).</summary>
        public Guid OwnerCompany { get; init; } = Company;
        public string Fault { get; set; } = "";
        public int Calls { get; set; }

        public Task<PurchasingPartyAccountAnswerV1> GetAuthorizedAsync(Guid partyId, Guid companyAccountId, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(Fault switch
            {
                "not-found" => new PurchasingPartyAccountAnswerV1(PurchasingPartyAccountOutcomeV1.NotFound, null),
                "denied" => new PurchasingPartyAccountAnswerV1(PurchasingPartyAccountOutcomeV1.Denied, null),
                "unavailable" => new PurchasingPartyAccountAnswerV1(PurchasingPartyAccountOutcomeV1.Unavailable, null),
                _ => new PurchasingPartyAccountAnswerV1(PurchasingPartyAccountOutcomeV1.Found, new PurchasingPartyAccountV1(partyId, companyAccountId,
                    Fault == "other-company" ? Guid.NewGuid() : OwnerCompany, true, Fault != "passive-account", Fault != "not-supplier", "3", "2")),
            });
        }
    }

    private sealed class FakeProducts : IProductPurchaseEligibilityPortV1
    {
        public string Fault { get; set; } = "";
        public int Calls { get; set; }

        /// <summary>AG-031: the one card the owner answers as a service or expense card.</summary>
        public Guid? ServiceProduct { get; set; }

        public Task<ProductPurchaseEligibilityAnswerV1> EvaluateAsync(ProductPurchaseSelectionV1 selection, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Fault switch
            {
                "throws" => Task.FromException<ProductPurchaseEligibilityAnswerV1>(new InvalidOperationException("synthetic outage")),
                "denied" => Task.FromResult(new ProductPurchaseEligibilityAnswerV1(ProductPurchaseEligibilityOutcomeV1.Denied, null, [])),
                "unavailable" => Task.FromResult(new ProductPurchaseEligibilityAnswerV1(ProductPurchaseEligibilityOutcomeV1.Unavailable, null, [])),
                "not-purchasable" => Task.FromResult(new ProductPurchaseEligibilityAnswerV1(ProductPurchaseEligibilityOutcomeV1.Refused, null,
                    [new PurchasingFieldError("productId", "not_purchasable")])),
                "version-conflict" => Task.FromResult(new ProductPurchaseEligibilityAnswerV1(ProductPurchaseEligibilityOutcomeV1.Refused, null,
                    [new PurchasingFieldError("expectedProductVersion", "version_conflict")])),
                "empty-refusal" => Task.FromResult(new ProductPurchaseEligibilityAnswerV1(ProductPurchaseEligibilityOutcomeV1.Refused, null, [])),
                "blank-version" => Task.FromResult(new ProductPurchaseEligibilityAnswerV1(ProductPurchaseEligibilityOutcomeV1.Eligible, " ", [])),
                _ => Task.FromResult(new ProductPurchaseEligibilityAnswerV1(ProductPurchaseEligibilityOutcomeV1.Eligible, selection.ExpectedProductVersion, [],
                    IsService: selection.ProductId == ServiceProduct)),
            };
        }
    }

    private sealed class FakeSettings : ISettingsPrerequisiteProvider
    {
        /// <summary>A2a-1b: the company the owner answers for (the synthetic company unless a test composes another one).</summary>
        public Guid OwnerCompany { get; init; } = Company;
        public string Fault { get; set; } = "";
        public int Calls { get; set; }

        public Task<UnitProfileV1> GetUnitProfileAsync(Guid unitId, DateOnly effectiveOn, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Fault switch
            {
                "unit-not-found" => Task.FromException<UnitProfileV1>(new SettingsPrerequisiteException(SettingsPrerequisiteCodesV1.UnitProfileNotFound)),
                "unit-access-denied" => Task.FromException<UnitProfileV1>(new SettingsPrerequisiteException("settings_access_denied")),
                "unit-unavailable" => Task.FromException<UnitProfileV1>(new SettingsPrerequisiteException("settings_provider_unavailable")),
                // AK-3: the Settings standard piece identity answers the approved piece profile (count, scale 0).
                _ when unitId == SettingsUnitIdentitiesV1.Piece => Task.FromResult(new UnitProfileV1(OwnerCompany, unitId, "adet", "count",
                    false, new ProfileVersionV1(KgProfile, 1), 0, true, new DateOnly(2026, 9, 1), null)),
                _ => Task.FromResult(new UnitProfileV1(Fault == "unit-other-company" ? Guid.NewGuid() : OwnerCompany, unitId,
                    Fault == "unit-piece" ? "adet" : "kg", Fault == "unit-piece" ? "count" : "weight", Fault != "unit-piece",
                    new ProfileVersionV1(KgProfile, 4), 3, true, new DateOnly(2026, 9, 1), null)),
            };
        }

        public Task<MoneyProfileV1> GetMoneyProfileAsync(Guid currencyId, string operation, DateOnly effectiveOn, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<PeriodEligibilityV1> GetPeriodEligibilityAsync(string operation, DateOnly occurredOn, DateOnly? valueOn, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    /// <summary>F-017 F17-4: a transaction token for the fake store's participants; nothing is committed anywhere.</summary>
    private sealed class FakeDbTransaction : System.Data.IDbTransaction
    {
        public System.Data.IDbConnection? Connection => null;
        public System.Data.IsolationLevel IsolationLevel => System.Data.IsolationLevel.ReadCommitted;
        public void Commit() { }
        public void Rollback() { }
        public void Dispose() { }
    }

    /// <summary>An in-memory store of the contract's replay rules; the Σ-shares rule is switched on by <see cref="OverSourced"/> (the real rule is the SQL store's).</summary>
    private sealed partial class FakeStore : IPurchasingStore
    {
        private sealed record Attempt(string Actor, string Hash, StoredPurchaseRequest? Request, StoredPurchaseOrder? Order, PurchasingTerminalRefusal? Refusal, string Correlation);

        private readonly Dictionary<(string Command, string Key), Attempt> _attempts = [];
        private readonly List<StoredPurchaseRequest> _requests = [];
        private readonly List<StoredPurchaseOrder> _orders = [];
        public List<PurchasingWriteEnvelope> Envelopes { get; } = [];
        public List<(string Command, PurchasingTerminalRefusal Refusal)> Refusals { get; } = [];
        public Action? BeforeMutation { get; set; }
        public Action<PurchasingWriteEnvelope, string, string>? BeforeRefusal { get; set; }
        public Action? AfterReplay { get; set; }

        /// <summary>Runs on every replay read, a miss included: the point between a command's first fence and its last one.</summary>
        public Action? OnReplayRead { get; set; }
        public Exception? ReplayFault { get; set; }

        /// <summary>Simulates the same key's winner storing its transition between this caller's replay read and its refusal record (§8).</summary>
        public void PlantWinner(PurchasingWriteEnvelope envelope, string requestHash, string commandName, Guid orderId, string correlation) =>
            _attempts[(commandName, envelope.IdempotencyKey)] =
                new Attempt(envelope.ActorId, requestHash, null, _orders.Single(candidate => candidate.Order.Id == orderId), null, correlation);
        /// <summary>A3 API-30: an order the service cannot create today (e.g. a Piece line, which Settings does not publish yet).</summary>
        public void PlantOrder(StoredPurchaseOrder order) => _orders.Add(order);
        /// <summary>A1-2b: a create attempt recorded earlier (e.g. a Sales-sourced request stored before A1-2b) under the key.</summary>
        public StoredPurchaseRequest PlantRequestAttempt(string key, string actor, string requestHash, PurchaseRequest request, DateOnly effectiveOn,
            IReadOnlyDictionary<Guid, string> productVersionsByLineId, string correlation)
        {
            var stored = new StoredPurchaseRequest(request, effectiveOn, productVersionsByLineId);
            _requests.Add(stored);
            _attempts[(PurchasingCommands.RequestCreateV1, key)] = new Attempt(actor, requestHash, stored, null, null, correlation);
            return stored;
        }

        public List<(string Command, Guid Id, long Before, long After)> Transitions { get; } = [];
        public int Replays { get; private set; }
        public bool OverSourced { get; set; }

        public Task<PurchasingRequestStoreResult> StoreRequestAsync(PurchasingWriteEnvelope envelope, string requestHash, DateOnly effectiveOn,
            Func<PurchaseRequest> build, IReadOnlyDictionary<Guid, string> productVersionsByLineId, CancellationToken cancellationToken = default)
        {
            if (_attempts.TryGetValue((PurchasingCommands.RequestCreateV1, envelope.IdempotencyKey), out var attempt))
            {
                Check(attempt, envelope, requestHash);
                return Task.FromResult(new PurchasingRequestStoreResult(attempt.Request!, PurchasingWriteOutcome.Replayed, attempt.Correlation));
            }

            var stored = new StoredPurchaseRequest(build(), effectiveOn, productVersionsByLineId);
            _requests.Add(stored);
            _attempts[(PurchasingCommands.RequestCreateV1, envelope.IdempotencyKey)] = new Attempt(envelope.ActorId, requestHash, stored, null, null, envelope.CorrelationId);
            Envelopes.Add(envelope);
            return Task.FromResult(new PurchasingRequestStoreResult(stored, PurchasingWriteOutcome.Recorded, envelope.CorrelationId));
        }

        public List<PurchasingMutationAudit> Audits { get; } = [];

        public Action? BeforeRequestDecisionFence { get; set; }

        public async Task<PurchasingRequestStoreResult?> MutateRequestGuardedAsync(PurchasingWriteEnvelope envelope, string requestHash, string commandName,
            Guid requestId, Action<PurchaseRequest, PurchaseRequestBindingFacts, DateTimeOffset> mutate, PurchasingMutationAudit audit,
            Func<CancellationToken, Task> beforeWrite, CancellationToken cancellationToken = default)
        {
            // Synthetic service orchestration only; the actual post-save rollback is a real SQL test.
            BeforeRequestDecisionFence?.Invoke();
            await beforeWrite(cancellationToken);
            return await MutateRequestAsync(envelope, requestHash, commandName, requestId, mutate, audit, cancellationToken);
        }

        public Task<PurchasingRequestStoreResult?> MutateRequestAsync(PurchasingWriteEnvelope envelope, string requestHash, string commandName, Guid requestId,
            Action<PurchaseRequest, PurchaseRequestBindingFacts, DateTimeOffset> mutate, PurchasingMutationAudit audit, CancellationToken cancellationToken = default)
        {
            if (_attempts.TryGetValue((commandName, envelope.IdempotencyKey), out var attempt))
            {
                Check(attempt, envelope, requestHash);
                if (attempt.Request is null) throw new PurchasingStoreException(PurchasingStoreCodes.ConcurrentChange, "synthetic refusal under the key");
                return Task.FromResult<PurchasingRequestStoreResult?>(new PurchasingRequestStoreResult(attempt.Request, PurchasingWriteOutcome.Replayed, attempt.Correlation));
            }

            var stored = _requests.SingleOrDefault(candidate => candidate.Request.Id == requestId);
            if (stored is null) return Task.FromResult<PurchasingRequestStoreResult?>(null);
            BeforeMutation?.Invoke();
            var before = stored.Request.Version;
            // The SQL store measures the bound approved orders inside the same save (No.161 §1).
            var facts = new PurchaseRequestBindingFacts(_orders.Any(order =>
                order.Order.SourceRequestId == requestId && order.Order.Status == PurchaseOrderStatus.Approved));
            mutate(stored.Request, facts, TimeProvider.System.GetUtcNow());
            _attempts[(commandName, envelope.IdempotencyKey)] = new Attempt(envelope.ActorId, requestHash, stored, null, null, envelope.CorrelationId);
            Envelopes.Add(envelope);
            Audits.Add(audit);
            Transitions.Add((commandName, requestId, before, stored.Request.Version));
            return Task.FromResult<PurchasingRequestStoreResult?>(new PurchasingRequestStoreResult(stored, PurchasingWriteOutcome.Recorded, envelope.CorrelationId));
        }

        public Task<StoredPurchaseRequest?> FindRequestAsync(Guid requestId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_requests.SingleOrDefault(candidate => candidate.Request.Id == requestId));

        public Task<PurchasingRequestPage> ListRequestsAsync(int pageSize, string? cursor, RecordVisibilityV1 visibility, PurchaseRequestStatus? status = null, CancellationToken cancellationToken = default)
        {
            LastRequestVisibility = visibility;
            DuringRequestList?.Invoke();
            return Task.FromResult(new PurchasingRequestPage([.. _requests.Where(stored => (status is null || stored.Request.Status == status)
                && visibility.Sees(stored.Request.PreparedBy))], null));
        }

        /// <summary>AG-006: the scope the last request list was read under, and what happens while it is read.</summary>
        public RecordVisibilityV1? LastRequestVisibility { get; private set; }
        public Action? DuringRequestList { get; set; }

        public string? NumberRefusal { get; set; }

        public Task<PurchasingOrderStoreResult> StoreOrderAsync(PurchasingWriteEnvelope envelope, string requestHash, Guid companyAccountId, DateOnly effectiveOn,
            Func<PurchaseOrder> build, IReadOnlyDictionary<Guid, string> productVersionsByLineId, CancellationToken cancellationToken = default)
        {
            if (_attempts.TryGetValue((PurchasingCommands.OrderCreateV1, envelope.IdempotencyKey), out var attempt))
            {
                Check(attempt, envelope, requestHash);
                return Task.FromResult(new PurchasingOrderStoreResult(attempt.Order!, PurchasingWriteOutcome.Replayed, attempt.Correlation));
            }

            if (NumberRefusal is { } refusal) throw new PurchasingStoreException(refusal, "synthetic number refusal");
            var stored = new StoredPurchaseOrder(build(), companyAccountId, effectiveOn, productVersionsByLineId);
            _orders.Add(stored);
            _attempts[(PurchasingCommands.OrderCreateV1, envelope.IdempotencyKey)] = new Attempt(envelope.ActorId, requestHash, null, stored, null, envelope.CorrelationId);
            Envelopes.Add(envelope);
            return Task.FromResult(new PurchasingOrderStoreResult(stored, PurchasingWriteOutcome.Recorded, envelope.CorrelationId));
        }

        public Task<PurchasingOrderStoreResult?> MutateOrderAsync(PurchasingWriteEnvelope envelope, string requestHash, string commandName, Guid orderId,
            Action<PurchaseOrder, DateTimeOffset> mutate, PurchasingMutationAudit audit, CancellationToken cancellationToken = default) =>
            MutateOrderFakeCoreAsync(envelope, requestHash, commandName, orderId, mutate, audit, cancellationToken);

        private async Task<PurchasingOrderStoreResult?> MutateOrderFakeCoreAsync(PurchasingWriteEnvelope envelope, string requestHash, string commandName, Guid orderId,
            Action<PurchaseOrder, DateTimeOffset> mutate, PurchasingMutationAudit audit, CancellationToken cancellationToken,
            Func<CancellationToken, Task>? freshDecisionFence = null)
        {
            if (_attempts.TryGetValue((commandName, envelope.IdempotencyKey), out var attempt))
            {
                Check(attempt, envelope, requestHash);
                if (attempt.Order is null) throw new PurchasingStoreException(PurchasingStoreCodes.ConcurrentChange, "synthetic refusal under the key");
                if (freshDecisionFence is not null) await freshDecisionFence(cancellationToken);
                return new PurchasingOrderStoreResult(attempt.Order, PurchasingWriteOutcome.Replayed, attempt.Correlation);
            }

            var stored = _orders.SingleOrDefault(candidate => candidate.Order.Id == orderId && IsVisible(candidate));
            if (stored is null) return null;
            BeforeMutation?.Invoke();
            if (freshDecisionFence is not null) await freshDecisionFence(cancellationToken);
            var before = stored.Order.Version;
            if (OverSourced && commandName == PurchasingCommands.OrderApproveV1)
            {
                // The SQL store measures the Σ-shares rule inside the save and leaves nothing tracked.
                throw new PurchasingStoreException(PurchasingStoreCodes.RequestLineOverSourced, "synthetic over-sourcing", null,
                    [new PurchasingFieldError("lines[0].sourceRequestLineId", PurchasingStoreCodes.RequestLineOverSourced)]);
            }

            if (commandName == PurchasingCommands.OrderApproveV1 && stored.Order.SourceRequestId is { } source
                && _requests.Single(candidate => candidate.Request.Id == source).Request.Status != PurchaseRequestStatus.Approved)
            {
                // A1-1: the SQL store refuses the approval of an order whose source request is not APPROVED, inside the save.
                throw new PurchasingStoreException(PurchasingStoreCodes.SourceRequestNotApproved, "synthetic source request state", null,
                    [new PurchasingFieldError("sourceRequestId", "not_approved")]);
            }

            var schedulesBefore = stored.Order.Lines.ToDictionary(line => line.Id, line => line.DeliverySchedule);
            var now = TimeProvider.System.GetUtcNow();
            var snapshot = (stored.Order.Status, stored.Order.Version, stored.Order.Approval, stored.Order.ApprovalVersion, stored.Order.UpdatedAtUtc);
            var kilograms = stored.Order.Lines.Select(x => (Line: x, x.TheoreticalKilograms)).ToArray();
            try
            {
                mutate(stored.Order, now);
                if (freshDecisionFence is not null)
                {
                    BeforeOrderStage?.Invoke(); await freshDecisionFence(cancellationToken);
                    AfterOrderSave?.Invoke(); await freshDecisionFence(cancellationToken); // Synthetic boundary; SQL source proves real Save rollback.
                }
            }
            catch
            {
                if (freshDecisionFence is not null)
                {
                    typeof(PurchaseOrder).GetProperty(nameof(PurchaseOrder.Status))!.SetValue(stored.Order, snapshot.Status);
                    // AG-031: assigning the version voids the current line decisions, so an unmoved one is left alone.
                    if (stored.Order.Version != snapshot.Version)
                        typeof(PurchaseOrder).GetProperty(nameof(PurchaseOrder.Version))!.SetValue(stored.Order, snapshot.Version);
                    typeof(PurchaseOrder).GetProperty(nameof(PurchaseOrder.Approval))!.SetValue(stored.Order, snapshot.Approval);
                    typeof(PurchaseOrder).GetProperty(nameof(PurchaseOrder.ApprovalVersion))!.SetValue(stored.Order, snapshot.ApprovalVersion);
                    typeof(PurchaseOrder).GetProperty(nameof(PurchaseOrder.UpdatedAtUtc))!.SetValue(stored.Order, snapshot.UpdatedAtUtc);
                    foreach (var item in kilograms) typeof(PurchaseOrderLine).GetProperty(nameof(PurchaseOrderLine.TheoreticalKilograms))!.SetValue(item.Line, item.TheoreticalKilograms);
                }
                throw;
            }
            foreach (var line in stored.Order.Lines.Where(line => !ReferenceEquals(schedulesBefore[line.Id], line.DeliverySchedule)))
            {
                // F-027: like the SQL store, a schedule command appends the line's whole new set as a revision at the new version.
                ScheduleRevisions.Add((orderId, line.Id, new StoredScheduleRevision(stored.Order.Version, envelope.ActorId, now,
                    [.. line.DeliverySchedule.Select(slice => new StoredScheduleSlice(slice.SliceId, slice.SliceNo, slice.Quantity.Value,
                        slice.DeliveryDate))])));
            }

            _attempts[(commandName, envelope.IdempotencyKey)] = new Attempt(envelope.ActorId, requestHash, null, stored, null, envelope.CorrelationId);
            Envelopes.Add(envelope);
            Audits.Add(audit);
            Transitions.Add((commandName, orderId, before, stored.Order.Version));
            return new PurchasingOrderStoreResult(stored, PurchasingWriteOutcome.Recorded, envelope.CorrelationId);
        }

        /// <summary>F-017 F17-4: the transaction handed to participants (the fake has no database).</summary>
        public System.Data.IDbTransaction Transaction { get; } = new FakeDbTransaction();

        public List<(Guid OrderId, PurchasingMutationAudit Audit, PurchasingLinkAuditSnapshots Snapshots)> LinkDrops { get; } = [];

        public async Task<PurchasingOrderStoreResult?> MutateOrderAsync(PurchasingWriteEnvelope envelope, string requestHash, string commandName,
            Guid orderId, Action<PurchaseOrder, DateTimeOffset> mutate, Func<PurchaseOrder, System.Data.IDbTransaction, CancellationToken, Task> participant,
            PurchasingMutationAudit audit, CancellationToken cancellationToken = default)
        {
            // The fake runs the participant before the in-memory transition (it cannot roll the order back); the replay answers first.
            if (!_attempts.ContainsKey((commandName, envelope.IdempotencyKey))
                && _orders.SingleOrDefault(candidate => candidate.Order.Id == orderId) is { } stored)
            {
                await participant(stored.Order, Transaction, cancellationToken);
            }

            return await MutateOrderAsync(envelope, requestHash, commandName, orderId, mutate, audit, cancellationToken);
        }

        public async Task<PurchasingOrderStoreResult?> ReleaseOrderFutureAllocationAsync(PurchasingWriteEnvelope envelope, string requestHash, Guid orderId,
            Func<PurchaseOrder, System.Data.IDbTransaction, CancellationToken, Task<PurchasingLinkAuditSnapshots>> participant,
            PurchasingMutationAudit audit, CancellationToken cancellationToken = default)
        {
            const string commandName = PurchasingCommands.OrderFutureAllocationReleaseV1;
            if (_attempts.TryGetValue((commandName, envelope.IdempotencyKey), out var attempt))
            {
                Check(attempt, envelope, requestHash);
                if (attempt.Order is null) throw new PurchasingStoreException(PurchasingStoreCodes.ConcurrentChange, "synthetic refusal under the key");
                return new PurchasingOrderStoreResult(attempt.Order, PurchasingWriteOutcome.Replayed, attempt.Correlation);
            }

            var stored = _orders.SingleOrDefault(candidate => candidate.Order.Id == orderId);
            if (stored is null) return null;
            BeforeMutation?.Invoke();
            var snapshots = await participant(stored.Order, Transaction, cancellationToken);
            _attempts[(commandName, envelope.IdempotencyKey)] = new Attempt(envelope.ActorId, requestHash, null, stored, null, envelope.CorrelationId);
            Envelopes.Add(envelope);
            Audits.Add(audit);
            LinkDrops.Add((orderId, audit, snapshots));
            return new PurchasingOrderStoreResult(stored, PurchasingWriteOutcome.Recorded, envelope.CorrelationId);
        }

        public async Task<PurchasingOrderLinkRead<T>?> ReadOrderFutureAllocationsAsync<T>(Guid orderId,
            Func<PurchaseOrder, System.Data.IDbTransaction, CancellationToken, Task<T>> read, CancellationToken cancellationToken = default)
        {
            var stored = _orders.SingleOrDefault(candidate => candidate.Order.Id == orderId);
            return stored is null ? null : new PurchasingOrderLinkRead<T>(stored, await read(stored.Order, Transaction, cancellationToken));
        }

        public Task<StoredPurchaseOrder?> FindOrderAsync(Guid orderId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_orders.SingleOrDefault(candidate => candidate.Order.Id == orderId && IsVisible(candidate)));

        /// <summary>SINAN-CEVAP 7581557712: the invoiced service quantities the cancel-impact read binds (empty by default).</summary>
        public Dictionary<Guid, Quantity> InvoicedServiceQuantities { get; } = [];

        public Task<StoredPurchaseOrder?> FindOrderForCancelImpactAsync(Guid orderId, CancellationToken cancellationToken = default)
        {
            var stored = _orders.SingleOrDefault(candidate => candidate.Order.Id == orderId);
            stored?.Order.BindInvoicedServiceQuantities(InvoicedServiceQuantities
                .Where(pair => stored.Order.Lines.Any(line => line.Id == pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value));
            return Task.FromResult(stored);
        }

        /// <summary>F-027: the recorded schedule revisions per (order, line), in recording order; a test may add or replace entries.</summary>
        public List<(Guid OrderId, Guid LineId, StoredScheduleRevision Revision)> ScheduleRevisions { get; } = [];

        /// <summary>F-027: when set, the history read fails with it (the SQL store's inconsistent-revision refusal).</summary>
        public Exception? ScheduleHistoryFault { get; set; }

        public int ScheduleHistoryReads { get; private set; }

        public Task<IReadOnlyList<StoredScheduleRevision>> ListLineScheduleRevisionsAsync(Guid orderId, Guid lineId,
            CancellationToken cancellationToken = default)
        {
            ScheduleHistoryReads++;
            return ScheduleHistoryFault is not null
                ? Task.FromException<IReadOnlyList<StoredScheduleRevision>>(ScheduleHistoryFault)
                : Task.FromResult<IReadOnlyList<StoredScheduleRevision>>([.. ScheduleRevisions
                    .Where(item => item.OrderId == orderId && item.LineId == lineId)
                    .Select(item => item.Revision)
                    .OrderBy(revision => revision.OrderVersionAfter)]);
        }

        public Task<PurchasingOrderPage> ListOrdersAsync(int pageSize, string? cursor, RecordVisibilityV1 visibility, PurchaseOrderStatus? status = null, Guid? supplierPartyId = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new PurchasingOrderPage([.. _orders.Where(stored =>
                (status is null || stored.Order.Status == status)
                && (supplierPartyId is null || stored.Order.SupplierPartyId == supplierPartyId))], null));

        public Task<PurchasingReplay?> FindReplayAsync(PurchasingWriteEnvelope envelope, string requestHash, string commandName, CancellationToken cancellationToken = default)
        {
            Replays++;
            OnReplayRead?.Invoke();
            if (!_attempts.TryGetValue((commandName, envelope.IdempotencyKey), out var attempt))
            {
                return Task.FromResult<PurchasingReplay?>(null);
            }

            Check(attempt, envelope, requestHash);
            if (ReplayFault is not null)
            {
                return Task.FromException<PurchasingReplay?>(ReplayFault);
            }

            var replay = new PurchasingReplay(attempt.Request, attempt.Order, attempt.Refusal, attempt.Correlation);
            AfterReplay?.Invoke();
            return Task.FromResult<PurchasingReplay?>(replay);
        }

        public Task RecordRefusalAsync(PurchasingWriteEnvelope envelope, string requestHash, string commandName, PurchasingTerminalRefusal refusal,
            CancellationToken cancellationToken = default)
        {
            BeforeRefusal?.Invoke(envelope, requestHash, commandName);
            if (_attempts.ContainsKey((commandName, envelope.IdempotencyKey)))
            {
                throw new PurchasingStoreException(PurchasingStoreCodes.ConcurrentChange, "synthetic");
            }

            _attempts[(commandName, envelope.IdempotencyKey)] = new Attempt(envelope.ActorId, requestHash, null, null, refusal, envelope.CorrelationId);
            Refusals.Add((commandName, refusal));
            return Task.CompletedTask;
        }

        private static void Check(Attempt attempt, PurchasingWriteEnvelope envelope, string requestHash)
        {
            if (attempt.Actor != envelope.ActorId || attempt.Hash != requestHash)
            {
                throw new PurchasingStoreException(PurchasingStoreCodes.SameKeyPayloadMismatch, "synthetic");
            }
        }
    }
}
