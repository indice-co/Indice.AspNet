using Indice.Events;
using Indice.Features.ActivityLogs;
using Indice.Features.ActivityLogs.Models;
using Indice.Features.Identity.Core.Data.Models;
using Indice.Features.Identity.Core.Events;
using Indice.Features.Identity.Core.Events.Models;

namespace Indice.Features.Identity.Server;

/// <inheritdoc/>
public class IdentityEventsActivityLogConverter : IActivityLogFromEventConverter
{
    /// <inheritdoc/>
    public ActivityLogEntry? Convert(IPlatformEvent @event) => @event switch {
        // User events
        UserCreatedEvent e => CreateUserEntry(e.User, nameof(UserCreatedEvent), ActivityLogCategories.User, "User created", severity: ActivityLogSeverity.Medium),
        UserDeletedEvent e => CreateUserEntry(e.User, nameof(UserDeletedEvent), ActivityLogCategories.User, "User deleted", severity: ActivityLogSeverity.High),
        UserBlockedEvent e => CreateUserEntry(e.User, nameof(UserBlockedEvent), ActivityLogCategories.User, "User blocked", severity: ActivityLogSeverity.High),
        UserUnBlockedEvent e => CreateUserEntry(e.User, nameof(UserUnBlockedEvent), ActivityLogCategories.User, "User unblocked", severity: ActivityLogSeverity.High),
        UserUpdatedEvent e when e.PreviousUser.Admin != e.User.Admin => null,
        UserUpdatedEvent e => CreateUserEntry(e.User, nameof(UserUpdatedEvent), ActivityLogCategories.User, "User updated", severity: ActivityLogSeverity.Medium),
        UserRolesChangedEvent e => CreateUserEntry(e.User, nameof(UserRolesChangedEvent), ActivityLogCategories.User,
            e.IsGlobalAdmin ? $"Global administrator access {e.ChangeType.ToString().ToLowerInvariant()}" : $"Role '{e.Role}' {e.ChangeType.ToString().ToLowerInvariant()}", severity: ActivityLogSeverity.High),
        UserNameChangedEvent e => CreateUserEntry(e.User, nameof(UserNameChangedEvent), ActivityLogCategories.User, $"Username changed from '{e.PreviousValue}' to '{e.User.UserName}'", severity: ActivityLogSeverity.Medium),
        UserEmailChangedEvent e => CreateUserEntry(e.User, nameof(UserEmailChangedEvent), ActivityLogCategories.User, $"Email changed from '{e.PreviousValue}' to '{e.User.Email}'", attributeSubject: true, severity: ActivityLogSeverity.High),
        AccountLockedEvent e => CreateUserEntry(e.User, nameof(AccountLockedEvent), ActivityLogCategories.User, "Account locked", attributeSubject: true, severity: ActivityLogSeverity.Medium),
        ResetActionCounterEvent e => CreateUserEntry(e.User, nameof(ResetActionCounterEvent), ActivityLogCategories.User, "Action counter reset", severity: ActivityLogSeverity.Medium),
        ResetMfaEvent e => CreateUserEntry(e.User, nameof(ResetMfaEvent), ActivityLogCategories.User, "MFA Reset", severity: ActivityLogSeverity.High),
        
        // Administrative events
        UserClaimAddedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(UserClaimAddedEvent), "User", "User claim added", ActivityLogSeverity.High),
        UserClaimUpdatedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(UserClaimUpdatedEvent), "User", "User claim updated", ActivityLogSeverity.High),
        UserClaimDeletedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(UserClaimDeletedEvent), "User", "User claim deleted", ActivityLogSeverity.High),
        UserApplicationAccessRevokedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(UserApplicationAccessRevokedEvent), "User", $"Application access revoked: {e.ClientId}", ActivityLogSeverity.High),
        UserAllApplicationAccessRevokedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(UserAllApplicationAccessRevokedEvent), "User", "All application access revoked", ActivityLogSeverity.High),
        UserPasswordRemovedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(UserPasswordRemovedEvent), "User", "Password removed", ActivityLogSeverity.High),
        RoleCreatedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(RoleCreatedEvent), "Role", $"Role created: {e.RoleName}", ActivityLogSeverity.Medium),
        RoleUpdatedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(RoleUpdatedEvent), "Role", $"Role updated: {e.RoleName}", ActivityLogSeverity.Low),
        RoleDeletedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(RoleDeletedEvent), "Role", $"Role deleted: {e.RoleName}", ActivityLogSeverity.High),
        ClaimTypeCreatedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(ClaimTypeCreatedEvent), "ClaimType", "Claim type created", ActivityLogSeverity.Low),
        ClaimTypeUpdatedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(ClaimTypeUpdatedEvent), "ClaimType", "Claim type updated", ActivityLogSeverity.Low),
        ClaimTypeDeletedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(ClaimTypeDeletedEvent), "ClaimType", "Claim type deleted", ActivityLogSeverity.Medium),
        ClientSecretAddedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(ClientSecretAddedEvent), "Client", "Client credential added", ActivityLogSeverity.High),
        ClientSecretDeletedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(ClientSecretDeletedEvent), "Client", "Client credential deleted", ActivityLogSeverity.High),
        ClientThemeUpdatedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(ClientThemeUpdatedEvent), "Client", "Client theme updated", ActivityLogSeverity.Low),
        IdentityResourceCreatedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(IdentityResourceCreatedEvent), "IdentityResource", "Identity resource created", ActivityLogSeverity.Medium),
        IdentityResourceUpdatedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(IdentityResourceUpdatedEvent), "IdentityResource", "Identity resource updated", ActivityLogSeverity.Low),
        IdentityResourceClaimAddedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(IdentityResourceClaimAddedEvent), "IdentityResource", "Identity resource claims added", ActivityLogSeverity.Medium),
        IdentityResourceClaimDeletedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(IdentityResourceClaimDeletedEvent), "IdentityResource", "Identity resource claim deleted", ActivityLogSeverity.Medium),
        IdentityResourceDeletedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(IdentityResourceDeletedEvent), "IdentityResource", "Identity resource deleted", ActivityLogSeverity.Medium),
        ApiResourceCreatedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(ApiResourceCreatedEvent), "ApiResource", "API resource created", ActivityLogSeverity.Medium),
        ApiResourceUpdatedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(ApiResourceUpdatedEvent), "ApiResource", "API resource updated", ActivityLogSeverity.Low),
        ApiResourceDeletedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(ApiResourceDeletedEvent), "ApiResource", "API resource deleted", ActivityLogSeverity.High),
        ApiResourceClaimAddedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(ApiResourceClaimAddedEvent), "ApiResource", "API resource claims added", ActivityLogSeverity.Medium),
        ApiResourceClaimDeletedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(ApiResourceClaimDeletedEvent), "ApiResource", "API resource claim deleted", ActivityLogSeverity.Medium),
        ApiResourceSecretAddedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(ApiResourceSecretAddedEvent), "ApiResource", "API resource credential added", ActivityLogSeverity.High),
        ApiResourceSecretDeletedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(ApiResourceSecretDeletedEvent), "ApiResource", "API resource credential deleted", ActivityLogSeverity.High),
        ApiResourceScopeAddedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(ApiResourceScopeAddedEvent), "ApiResource", "API resource scope added", ActivityLogSeverity.Medium),
        ApiResourceScopeUpdatedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(ApiResourceScopeUpdatedEvent), "ApiResource", "API resource scope updated", ActivityLogSeverity.Medium),
        ApiResourceScopeDeletedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(ApiResourceScopeDeletedEvent), "ApiResource", "API resource scope deleted", ActivityLogSeverity.Medium),
        ApiResourceScopeClaimAddedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(ApiResourceScopeClaimAddedEvent), "ApiResource", "API resource scope claims added", ActivityLogSeverity.Medium),
        ApiResourceScopeClaimDeletedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(ApiResourceScopeClaimDeletedEvent), "ApiResource", "API resource scope claim deleted", ActivityLogSeverity.Medium),
        ApiScopeCreatedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(ApiScopeCreatedEvent), "ApiScope", "API scope created", ActivityLogSeverity.Medium),
        ApiScopeUpdatedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(ApiScopeUpdatedEvent), "ApiScope", "API scope updated", ActivityLogSeverity.Low),
        ApiScopeDeletedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(ApiScopeDeletedEvent), "ApiScope", "API scope deleted", ActivityLogSeverity.Medium),
        ApiScopeClaimAddedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(ApiScopeClaimAddedEvent), "ApiScope", "API scope claims added", ActivityLogSeverity.Medium),
        ApiScopeClaimDeletedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(ApiScopeClaimDeletedEvent), "ApiScope", "API scope claim deleted", ActivityLogSeverity.Medium),
        SettingCreatedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(SettingCreatedEvent), "AppSetting", "Application setting created", ActivityLogSeverity.Medium),
        SettingUpdatedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(SettingUpdatedEvent), "AppSetting", "Application setting updated", ActivityLogSeverity.Medium),
        SettingDeletedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(SettingDeletedEvent), "AppSetting", "Application setting deleted", ActivityLogSeverity.Medium),
        SettingsImportedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(SettingsImportedEvent), "AppSetting", "Application settings imported from appsettings.json", ActivityLogSeverity.Medium),
        SettingsReplacedEvent e => CreateAdministrativeEntry(e.ResourceId, nameof(SettingsReplacedEvent), "AppSetting", "Application settings replaced from appsettings.json", ActivityLogSeverity.Medium),

        // User blacklist events
        PhoneBlacklistedBlockedEvent e => CreateUserEntry(
            e.User,
            nameof(PhoneBlacklistedBlockedEvent),
            ActivityLogCategories.User,
            string.IsNullOrWhiteSpace(e.User.Id)
                ? $"Registration attempt with blacklisted phone number '{e.User.PhoneNumber}' was blocked"
                : $"User attempted to change their phone number to blacklisted phone '{e.User.PhoneNumber}'",
            severity: ActivityLogSeverity.Medium),
        EmailBlacklistedBlockedEvent e => CreateUserEntry(
            e.User,
            nameof(EmailBlacklistedBlockedEvent),
            ActivityLogCategories.User,
            string.IsNullOrWhiteSpace(e.User.Id)
                ? $"Registration attempt with blacklisted email address '{e.User.Email}' was blocked"
                : $"User attempted to change their email address to blacklisted email address '{e.User.Email}'",
            severity: ActivityLogSeverity.Medium),

        // Authentication events
        PasswordSetEvent e => CreateUserEntry(e.User, nameof(PasswordSetEvent), ActivityLogCategories.Authentication, "Password set for user", severity: ActivityLogSeverity.High),
        PasswordChangedEvent e => CreateUserEntry(e.User, nameof(PasswordChangedEvent), ActivityLogCategories.Authentication, "Password changed", severity: ActivityLogSeverity.Medium),
        PasswordResetRequestEvent e => CreatePasswordResetRequestEntry(e),
        TwoFactorPreferenceChangedEvent e => CreateUserEntry(e.User, nameof(TwoFactorPreferenceChangedEvent), ActivityLogCategories.Authentication, "Two-factor preference changed", severity: ActivityLogSeverity.High),
        EmailConfirmedEvent e => CreateUserEntry(e.User, nameof(EmailConfirmedEvent), ActivityLogCategories.Authentication, "Email confirmed", attributeSubject: true),
        PhoneNumberConfirmedEvent e => CreateUserEntry(e.User, nameof(PhoneNumberConfirmedEvent), ActivityLogCategories.Authentication, "Phone number confirmed", attributeSubject: true),
        UserRequestForEmailConfirmationEvent e => CreateUserEntry(e.User, nameof(UserRequestForEmailConfirmationEvent), ActivityLogCategories.Authentication, "Email confirmation requested"),
        
        // Device events
        DeviceCreatedEvent e => CreateDeviceEntry(e.Device, nameof(DeviceCreatedEvent), "Device created", e.User, ActivityLogSeverity.Medium),
        DeviceUpdatedEvent e when e.Device.ClientType == DeviceClientType.Browser && e.Reason is DeviceUpdateReason.SignInRefresh or DeviceUpdateReason.TrustedBrowserRefresh => null,
        DeviceUpdatedEvent e => CreateDeviceEntry(e.Device, nameof(DeviceUpdatedEvent), "Device updated", e.User, ActivityLogSeverity.Medium),
        DeviceDeletedEvent e => CreateDeviceEntry(e.Device, nameof(DeviceDeletedEvent), "Device deleted", null, ActivityLogSeverity.Medium),
        DeviceTrustRequestedEvent e => CreateDeviceEntry(e.Device, nameof(DeviceTrustRequestedEvent), "Device trust requested", e.User, ActivityLogSeverity.High),
        
        // Client events
        ClientCreatedEvent e => CreateClientEntry(e.Client, nameof(ClientCreatedEvent), "Client created", ActivityLogSeverity.High),
        ClientUpdatedEvent e => CreateClientEntry(e.Client, nameof(ClientUpdatedEvent), "Client updated", ActivityLogSeverity.High),
        ClientDeletedEvent e => CreateClientEntry(e.Client, nameof(ClientDeletedEvent), "Client deleted", ActivityLogSeverity.Medium),

        _ => null
    };

    // For events whose actor is always the affected user (always-anonymous or always-self-service),
    // set the subject from the event context. This is safe only because the converter runs before
    // UserInfoEnricher (which uses ??=), so it must NOT be used for admin-capable events.
    private static ActivityLogEntry CreateUserEntry(UserEventContext user, string eventType, string category, string description, bool attributeSubject = false, ActivityLogSeverity severity = ActivityLogSeverity.Low) => new() {
        EventType = eventType,
        Severity = severity,
        Category = category,
        ResourceId = user.Id,
        ResourceType = "User",
        Description = description,
        Succeeded = true,
        SubjectId = attributeSubject ? user.Id : null,
        SubjectName = attributeSubject ? user.UserName : null
    };

    private static ActivityLogEntry CreateAdministrativeEntry(string resourceId, string eventType, string category, string description, ActivityLogSeverity severity) => new() {
        EventType = eventType,
        Category = category,
        Severity = severity,
        ResourceType = category,
        ResourceId = Indice.Extensions.StringExtensions.Truncate(resourceId, 128),
        Description = description,
        Succeeded = true
    };

    // A self-service request is anonymous, so the subject is the account the email belongs to. For an unknown email the subject name is
    // the email that was entered, so repeated attempts (account enumeration) can be found by searching for it.
    // When an administrator sends the email the subject is left empty, so UserInfoEnricher records the administrator as the actor.
    private static ActivityLogEntry CreatePasswordResetRequestEntry(PasswordResetRequestEvent e) => new() {
        EventType = nameof(PasswordResetRequestEvent),
        Category = ActivityLogCategories.Authentication,
        ResourceId = e.User?.Id,
        ResourceType = "User",
        Description = e.Outcome switch {
            PasswordResetRequestOutcome.EmailSent when e.InitiatedByAdmin => "Password reset email sent by an administrator",
            PasswordResetRequestOutcome.EmailSent => "Password reset email sent",
            PasswordResetRequestOutcome.LimitReached => "Password reset email limit reached, no email sent",
            _ => $"Password reset requested for unknown email '{Indice.Extensions.StringExtensions.Truncate(e.Email, 512)}'"
        },
        Succeeded = e.Succeeded,
        Severity = e.Succeeded ? ActivityLogSeverity.Low : ActivityLogSeverity.Medium,
        SubjectId = e.InitiatedByAdmin ? null : e.User?.Id,
        SubjectName = e.InitiatedByAdmin ? null : e.User?.UserName ?? Indice.Extensions.StringExtensions.Truncate(e.Email, 512)
    };

    private static ActivityLogEntry CreateDeviceEntry(UserDeviceEventContext device, string eventType, string description, UserEventContext? owner, ActivityLogSeverity severity) => new() {
        EventType = eventType,
        Severity = severity,
        Category = ActivityLogCategories.Device,
        ResourceId = device.DeviceId,
        ResourceType = "Device",
        DeviceId = device.DeviceId,
        Description = $"{description}: {device.Name ?? device.Model ?? device.DeviceId}",
        Succeeded = true,
        SubjectId = owner?.Id,
        SubjectName = owner?.UserName
    };

    private static ActivityLogEntry CreateClientEntry(ClientEventContext client, string eventType, string description, ActivityLogSeverity severity) => new() {
        EventType = eventType,
        Severity = severity,
        Category = ActivityLogCategories.Client,
        ResourceId = client.ClientId,
        ResourceType = "Client",
        Description = $"{description}: {client.ClientName ?? client.ClientId}",
        Succeeded = true
    };
}