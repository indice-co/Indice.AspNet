using Indice.Events;

namespace Indice.Features.Identity.Core.Events;

/// <summary>Raised after a user claim is added.</summary>
public sealed record UserClaimAddedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after a user claim is updated.</summary>
public sealed record UserClaimUpdatedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after a user claim is deleted.</summary>
public sealed record UserClaimDeletedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after application access is revoked for a user.</summary>
public sealed record UserApplicationAccessRevokedEvent(string ResourceId, string ClientId) : IPlatformEvent;
/// <summary>Raised after all application access is revoked for a user.</summary>
public sealed record UserAllApplicationAccessRevokedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after a user's password is removed.</summary>
public sealed record UserPasswordRemovedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after a role is created.</summary>
public sealed record RoleCreatedEvent(string ResourceId, string? RoleName) : IPlatformEvent;
/// <summary>Raised after a role is updated.</summary>
public sealed record RoleUpdatedEvent(string ResourceId, string? RoleName) : IPlatformEvent;
/// <summary>Raised after a role is deleted.</summary>
public sealed record RoleDeletedEvent(string ResourceId, string? RoleName) : IPlatformEvent;
/// <summary>Raised after a claim type is created.</summary>
public sealed record ClaimTypeCreatedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after a claim type is updated.</summary>
public sealed record ClaimTypeUpdatedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after a claim type is deleted.</summary>
public sealed record ClaimTypeDeletedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after a client credential is added.</summary>
public sealed record ClientSecretAddedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after a client credential is deleted.</summary>
public sealed record ClientSecretDeletedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after a client theme is updated.</summary>
public sealed record ClientThemeUpdatedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after an identity resource is created.</summary>
public sealed record IdentityResourceCreatedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after an identity resource is updated.</summary>
public sealed record IdentityResourceUpdatedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after identity resource claims are added.</summary>
public sealed record IdentityResourceClaimAddedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after an identity resource claim is deleted.</summary>
public sealed record IdentityResourceClaimDeletedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after an identity resource is deleted.</summary>
public sealed record IdentityResourceDeletedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after an API resource is created.</summary>
public sealed record ApiResourceCreatedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after an API resource is updated.</summary>
public sealed record ApiResourceUpdatedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after an API resource is deleted.</summary>
public sealed record ApiResourceDeletedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after API resource claims are added.</summary>
public sealed record ApiResourceClaimAddedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after an API resource claim is deleted.</summary>
public sealed record ApiResourceClaimDeletedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after an API resource credential is added.</summary>
public sealed record ApiResourceSecretAddedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after an API resource credential is deleted.</summary>
public sealed record ApiResourceSecretDeletedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after an API resource scope is added.</summary>
public sealed record ApiResourceScopeAddedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after an API resource scope is updated.</summary>
public sealed record ApiResourceScopeUpdatedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after an API resource scope is deleted.</summary>
public sealed record ApiResourceScopeDeletedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after API resource scope claims are added.</summary>
public sealed record ApiResourceScopeClaimAddedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after an API resource scope claim is deleted.</summary>
public sealed record ApiResourceScopeClaimDeletedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after an API scope is created.</summary>
public sealed record ApiScopeCreatedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after an API scope is updated.</summary>
public sealed record ApiScopeUpdatedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after an API scope is deleted.</summary>
public sealed record ApiScopeDeletedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after API scope claims are added.</summary>
public sealed record ApiScopeClaimAddedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after an API scope claim is deleted.</summary>
public sealed record ApiScopeClaimDeletedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after an application setting is created.</summary>
public sealed record SettingCreatedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after an application setting is updated.</summary>
public sealed record SettingUpdatedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after an application setting is deleted.</summary>
public sealed record SettingDeletedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after application settings are imported.</summary>
public sealed record SettingsImportedEvent(string ResourceId) : IPlatformEvent;
/// <summary>Raised after application settings are replaced.</summary>
public sealed record SettingsReplacedEvent(string ResourceId) : IPlatformEvent;
