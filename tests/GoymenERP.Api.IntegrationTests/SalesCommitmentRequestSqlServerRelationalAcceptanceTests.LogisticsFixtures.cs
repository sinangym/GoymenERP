using GoymenERP.Modules.Logistics.Application.Contracts;
using LogisticsQuantity = GoymenERP.BuildingBlocks.Quantities.Quantity<GoymenERP.Modules.Logistics.Domain.Quantities.LogisticsQuantityRefusals>;
using LogisticsQuantityUnit = GoymenERP.BuildingBlocks.Quantities.QuantityUnit;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>The SENTETIK Logistics store envelope, audits and kilogram quantity the chain and race facts share.</summary>
public sealed partial class SalesCommitmentRequestSqlServerRelationalAcceptanceTests
{
    private static readonly LogisticsMutationAudit A11RaceIssued = new("logistics.loading-instruction.issued.v1", "Issue", "SENTETIK yayımlandı");
    private static readonly LogisticsMutationAudit A11RaceLoaded = new("logistics.loading-instruction.load-recorded.v1", "RecordLoad", "SENTETIK yüklendi");
    private static readonly LogisticsMutationAudit A11RaceShipped = new("logistics.loading-instruction.shipment-recorded.v1", "RecordShipment", "SENTETIK sevk edildi");

    private static LogisticsWriteEnvelope LogisticsEnvelope(string key) =>
        new("SENTETIK-a11-shipper", "SENTETIK-logistics-permission", ["SENTETIK-LOGISTICS"], "a11-race-correlation", null, key, "Web",
            "127.0.0.1", "SENTETIK-agent");

    private static LogisticsQuantity Kg(decimal value) => LogisticsQuantity.Of(value, LogisticsQuantityUnit.Kilogram);
}
