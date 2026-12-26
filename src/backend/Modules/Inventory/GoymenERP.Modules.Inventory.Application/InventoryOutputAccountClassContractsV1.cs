using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Inventory.Application;

/// <summary>The class an output of production is born with, and whether the product card or the person who recorded it said so.</summary>
public sealed record InventoryOutputAccountClassV1(string AccountClass, bool FromProductCard);

/// <summary>Gives an output of production the class nobody gave it when it was recorded. It is given once; it is never changed here.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SetInventoryOutputAccountClassV1(
    [property: JsonRequired] string AccountClass,
    [property: JsonRequired] string Reason);

public sealed record InventoryOutputWithoutAccountClassV1(Guid LabelId, string LabelCode, Guid ProductId, Guid OrderId, Guid MovementId,
    string QuantityKg, DateTimeOffset ProducedAtUtc);

/// <summary>Our own outputs without a class, oldest first. Accounting waits for them.</summary>
public sealed record InventoryOutputsWithoutAccountClassV1(IReadOnlyList<InventoryOutputWithoutAccountClassV1> Items, bool WindowFull);

public sealed record InventoryOutputAccountClassSetV1(Guid LabelId, string AccountClass, string Reason, string SetBy, DateTimeOffset SetAtUtc);

public sealed record InventoryOutputAccountClassResultV1(InventoryOutputAccountClassSetV1 Set, bool IsReplay, string OriginalCorrelationId);

public interface IInventoryOutputAccountClassStoreV1
{
    Task<InventoryOutputAccountClassResultV1> SetOutputAccountClassAsync(Guid labelId, SetInventoryOutputAccountClassV1 request,
        InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default);

    Task<InventoryOutputsWithoutAccountClassV1> ReadOutputsWithoutAccountClassAsync(CancellationToken cancellationToken = default);
}

/// <summary>Identity, company and permission are measured here.</summary>
public interface IInventoryOutputAccountClassServiceV1
{
    Task<InventoryOutputAccountClassResultV1> SetAsync(Guid labelId, SetInventoryOutputAccountClassV1 request, InventoryCommandMetadata transport,
        CancellationToken cancellationToken = default);

    Task<InventoryOutputsWithoutAccountClassV1> ReadOpenAsync(CancellationToken cancellationToken = default);
}

public static class InventoryOutputAccountClassApiV1
{
    public const string ListPath = "/api/v1/inventory/output-account-classes/open";
    public const string SetPath = "/api/v1/inventory/output-account-classes/{labelId:guid}";
    public const string ListOperationId = "ListInventoryOutputsWithoutAccountClassV1";
    public const string SetOperationId = "SetInventoryOutputAccountClassV1";
    public const int OpenWindow = 100;
    public const int MaximumReasonLength = 1000;
}

public static class InventoryOutputAccountClassCodesV1
{
    /// <summary>The label is not our own output of production, or it is scrap.</summary>
    public const string NotAnOutput = "inventory_output_account_class_not_an_output";
    public const string AlreadySet = "inventory_output_account_class_already_set";

    /// <summary>Whoever recorded the output cannot give it the class afterwards.</summary>
    public const string SamePerson = "inventory_output_account_class_same_person";
}
