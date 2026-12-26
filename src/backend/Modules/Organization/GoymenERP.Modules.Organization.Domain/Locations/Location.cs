using GoymenERP.Modules.Organization.Domain.Common;

namespace GoymenERP.Modules.Organization.Domain.Locations;

public sealed class Location : TenantEntity
{
    public Location(
        Guid id,
        Guid companyId,
        Guid siteId,
        string code,
        string name,
        bool isExternal)
        : base(id, companyId, code, name)
    {
        SiteId = RequireId(siteId, nameof(siteId));
        IsExternal = isExternal;
    }

    private Location()
    {
    }

    public Guid SiteId { get; private set; }

    public bool IsExternal { get; private set; }

    public Guid? OperatorPartyId { get; private set; }

    /// <summary>Null on an internal location, and on an external one whose kind nobody chose yet.</summary>
    public ExternalWarehouseKind? ExternalKind { get; private set; }

    public bool ChooseExternalKind(ExternalWarehouseKind kind)
    {
        if (!IsExternal)
        {
            throw new InvalidOperationException("Yalnız dış deponun türü seçilir.");
        }

        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        if (ExternalKind == kind)
        {
            return false;
        }

        ExternalKind = kind;
        return true;
    }

    public bool AssignOperator(Guid operatorPartyId)
    {
        if (!IsExternal)
        {
            throw new InvalidOperationException("Yalnız harici lokasyona operatör atanabilir.");
        }

        if (operatorPartyId == Guid.Empty)
        {
            throw new ArgumentException("Operatör cari kimliği boş olamaz.", nameof(operatorPartyId));
        }

        if (OperatorPartyId == operatorPartyId)
        {
            return false;
        }

        OperatorPartyId = operatorPartyId;
        return true;
    }
}
