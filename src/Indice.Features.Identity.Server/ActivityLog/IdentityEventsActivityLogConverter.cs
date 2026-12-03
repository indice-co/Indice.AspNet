using Indice.Events;
using Indice.Features.ActivityLogs;
using Indice.Features.ActivityLogs.Models;
using Indice.Features.Identity.Core.Events;
using Indice.Features.Identity.Core.Events.Models;

namespace Indice.Features.Identity.Server;

/// <inheritdoc/>
public class IdentityEventsActivityLogConverter : IActivityLogFromEventConverter
{
    /// <inheritdoc/>
    public ActivityLogEntry? Convert(IPlatformEvent @event) => @event switch {
        // User events
        UserCreatedEvent e => CreateUserEntry(e.User, nameof(UserCreatedEvent), ActivityLogCategories.User, "User created"),
        UserDeletedEvent e => CreateUserEntry(e.User, nameof(UserDeletedEvent), ActivityLogCategories.User, "User deleted"),
        UserBlockedEvent e => CreateUserEntry(e.User, nameof(UserBlockedEvent), ActivityLogCategories.User, "User blocked"),
        UserUnBlockedEvent e => CreateUserEntry(e.User, nameof(UserUnBlockedEvent), ActivityLogCategories.User, "User unblocked"),
        UserUpdatedEvent e when e.PreviousUser.Admin != e.User.Admin => null,
        UserUpdatedEvent e => CreateUserEntry(e.User, nameof(UserUpdatedEvent), ActivityLogCategories.User, "User updated"),
        UserRolesChangedEvent e => CreateUserEntry(e.User, nameof(UserRolesChangedEvent), ActivityLogCategories.User,
            e.IsGlobalAdmin ? $"Global administrator access {e.ChangeType.ToString().ToLowerInvariant()}" : $"Role '{e.Role}' {e.ChangeType.ToString().ToLowerInvariant()}"),
        UserNameChangedEvent e => CreateUserEntry(e.User, nameof(UserNameChangedEvent), ActivityLogCategories.User, $"Username changed from '{e.PreviousValue}' to '{e.User.UserName}'"),
        UserEmailChangedEvent e => CreateUserEntry(e.User, nameof(UserEmailChangedEvent), ActivityLogCategories.User, $"Email changed from '{e.PreviousValue}' to '{e.User.Email}'", attributeSubject: true),
        AccountLockedEvent e => CreateUserEntry(e.User, nameof(AccountLockedEvent), ActivityLogCategories.User, "Account locked", attributeSubject: true, severity: ActivityLogSeverity.Medium),
        ResetActionCounterEvent e => CreateUserEntry(e.User, nameof(ResetActionCounterEvent), ActivityLogCategories.User, "Action counter reset"),
        ResetMfaEvent e => CreateUserEntry(e.User, nameof(ResetMfaEvent), ActivityLogCategories.User, "MFA Reset"),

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
        PasswordSetEvent e => CreateUserEntry(e.User, nameof(PasswordSetEvent), ActivityLogCategories.Authentication, "Password set for user", severity: ActivityLogSeverity.Medium),
        PasswordChangedEvent e => CreateUserEntry(e.User, nameof(PasswordChangedEvent), ActivityLogCategories.Authentication, "Password changed"),
        PasswordResetRequestEvent e => CreatePasswordResetRequestEntry(e),
        EmailConfirmedEvent e => CreateUserEntry(e.User, nameof(EmailConfirmedEvent), ActivityLogCategories.Authentication, "Email confirmed", attributeSubject: true),
        PhoneNumberConfirmedEvent e => CreateUserEntry(e.User, nameof(PhoneNumberConfirmedEvent), ActivityLogCategories.Authentication, "Phone number confirmed", attributeSubject: true),
        UserRequestForEmailConfirmationEvent e => CreateUserEntry(e.User, nameof(UserRequestForEmailConfirmationEvent), ActivityLogCategories.Authentication, "Email confirmation requested"),
        
        // Device events
        DeviceCreatedEvent e => CreateDeviceEntry(e.Device, nameof(DeviceCreatedEvent), "Device created", e.User),
        DeviceUpdatedEvent e => CreateDeviceEntry(e.Device, nameof(DeviceUpdatedEvent), "Device updated", e.User),
        DeviceDeletedEvent e => CreateDeviceEntry(e.Device, nameof(DeviceDeletedEvent), "Device deleted"),
        DeviceTrustRequestedEvent e => CreateDeviceEntry(e.Device, nameof(DeviceTrustRequestedEvent), "Device trust requested", e.User),
        
        // Client events
        ClientCreatedEvent e => CreateClientEntry(e.Client, nameof(ClientCreatedEvent), "Client created"),
        ClientUpdatedEvent e => CreateClientEntry(e.Client, nameof(ClientUpdatedEvent), "Client updated"),
        ClientDeletedEvent e => CreateClientEntry(e.Client, nameof(ClientDeletedEvent), "Client deleted"),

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

    private static ActivityLogEntry CreateDeviceEntry(UserDeviceEventContext device, string eventType, string description, UserEventContext? owner = null) => new() {
        EventType = eventType,
        Category = ActivityLogCategories.Device,
        ResourceId = device.DeviceId,
        ResourceType = "Device",
        DeviceId = device.DeviceId,
        Description = $"{description}: {device.Name ?? device.Model ?? device.DeviceId}",
        Succeeded = true,
        SubjectId = owner?.Id,
        SubjectName = owner?.UserName
    };

    private static ActivityLogEntry CreateClientEntry(ClientEventContext client, string eventType, string description) => new() {
        EventType = eventType,
        Category = ActivityLogCategories.Client,
        ResourceId = client.ClientId,
        ResourceType = "Client",
        Description = $"{description}: {client.ClientName ?? client.ClientId}",
        Succeeded = true
    };
}