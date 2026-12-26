namespace GoymenERP.Modules.Inventory.Application;

/// <summary>The shape of a return, judged before any owner is asked.</summary>
public static class InventorySubcontractProcessingRequestV1
{
    public static bool IsWellFormed(RecordInventorySubcontractProcessingV1 request, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.ProcessingId != Guid.Empty && request.SubcontractOrderId != Guid.Empty && request.LocationId != Guid.Empty
            && IsText(request.DocumentNumber, InventorySubcontractProcessingApiV1.MaximumDocumentNumberLength)
            && Settings.Application.Contracts.V1.SettingsManufacturingProcessesV1.IsCanonical(request.Process)
            && request.ReceivedOn > DateOnly.MinValue && request.ReceivedOn <= today
            && request.Inputs is { Count: > 0 and <= InventorySubcontractProcessingApiV1.MaximumInputs }
            && request.Outputs is { Count: > 0 and <= InventorySubcontractProcessingApiV1.MaximumOutputs }
            && request.Inputs.All(input => input is not null && input.LabelId != Guid.Empty && IsText(input.ExpectedLabelVersion, 20)
                && IsText(input.QuantityKg, 32) && input.PieceCount is null or > 0)
            && request.Inputs.Select(input => input.LabelId).Distinct().Count() == request.Inputs.Count
            && request.Outputs.All(output => output is not null && InventorySubcontractProcessingOutputClassesV1.IsDefined(output.OutputClass)
                && output.ProductId != Guid.Empty && IsText(output.ProductVersion, 128) && IsText(output.LabelCode, 64) && IsText(output.QuantityKg, 32)
                && output.PieceCount is null or > 0
                && (output.HeatNumber is null || output.HeatNumber.Length <= 64) && (output.CoilNumber is null || output.CoilNumber.Length <= 64)
                && (output.AccountClass is null || output.OutputClass != InventorySubcontractProcessingOutputClassesV1.Scrap
                    && InventoryAccountClassV1.IsOutputClass(output.AccountClass)))
            && request.Outputs.Select(output => output.LabelCode.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() == request.Outputs.Count
            && IsText(request.LossKg, 32) && (request.LossReason is null || IsReason(request.LossReason));
    }

    public static bool IsReason(string? reason) => IsText(reason, InventorySubcontractProcessingApiV1.MaximumReasonLength);

    private static bool IsText(string? value, int maximum) =>
        value?.Trim() is { Length: > 0 } text && text.Length <= maximum && !text.Any(char.IsControl);
}
