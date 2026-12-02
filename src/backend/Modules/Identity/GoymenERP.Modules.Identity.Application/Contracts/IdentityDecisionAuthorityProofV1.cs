using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Modules.Identity.Application.Contracts;

/// <summary>Internal module-to-module evidence, valid only while the caller's Serializable
/// transaction retains the Identity read locks. No identity is impersonated and no grant is issued.</summary>
public sealed record IdentityDecisionAuthorityProofV1(Guid CompanyId, Guid DelegatorId, Guid DelegateId,
    AuthorizationSnapshot Delegator, AuthorizationSnapshot Delegate,
    PermissionHolderV1? DelegatorHolder, PermissionHolderV1? DelegateHolder, DateTimeOffset? ExpiresAtUtc);
