using GoymenERP.Modules.Manufacturing.Domain.Common;
using GoymenERP.Modules.Manufacturing.Domain.Engines;
using GoymenERP.Modules.Manufacturing.Domain.Plans;

namespace GoymenERP.Manufacturing.UnitTests;

/// <summary>
/// AG-180 test shorthand: a cut-to-length plan is approved only when CUT-001…006 computes, so a case that approves one
/// gives its coil dimensions and density. SYNTHETIC: 1 mm × 1000 mm at 7850 kg/m³, 7.850 kg per metre.
/// </summary>
internal static class CutPlanFacts
{
    private static readonly DateOnly Day = new(2026, 11, 2);

    public static PlannedInput Input(Guid company, Guid roll, decimal kg, decimal widthMm = 1000.000m) => new(roll, new Kilograms(kg), 1,
        new PlanTechnicalParameterSnapshotV1(Guid.NewGuid(), "1", Guid.NewGuid(), "SAC", "r1", Guid.NewGuid(), "1", "T",
            "r1", company, Guid.NewGuid(), "kg", Guid.NewGuid(), "1", Day, 1.000m, widthMm), null);

    public static PlanParameterSnapshotV1 Settings(string key = "densityKgPerCubicMetre", decimal value = 7850m,
        ManufacturingProcess process = ManufacturingProcess.CutToLength) => new(
        Guid.Parse("7f400000-0000-4000-8000-000000000001"), "0", PlanParameterSnapshotV1.CatalogSource,
        process, null, new DateOnly(2026, 11, 1), null, Day,
        [new PlanParameterValueV1(key, "SENTETIK", value, null)]);
}
