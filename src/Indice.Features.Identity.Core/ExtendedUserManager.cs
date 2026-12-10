using System.Security.Claims;
#if NET9_0_OR_GREATER
using Duende.IdentityModel;
#else
using IdentityModel;
#endif
using Indice.Events;
using Indice.Features.Identity.Core.Data.Models;
using Indice.Features.Identity.Core.Data.Stores;
using Indice.Features.Identity.Core.Events;
using Indice.Features.Identity.Core.Events.Models;
using Indice.Features.Identity.Core.Models;
using Indice.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Indice.Features.Identity.Core;

/// <summary>Provides the APIs for managing users and their related data in a persistence store.</summary>
/// <typeparam name="TUser"></typeparam>
public partial class ExtendedUserManager<TUser> : UserManager<TUser> where TUser : User
{
    private readonly IPlatformEventService _eventService;

    /// <summary>Creates a new instance of <see cref="ExtendedUserManager{TUser}"/>.</summary>
    /// <param name="userStore">The persistence store the manager will operate over.</param>
    /// <param name="identityMessageDescriber">Provides an extensibility point for altering localized resources used inside the platform.</param>
    /// <param name="optionsAccessor">The accessor used to access the <see cref="IdentityOptions"/>.</param>
    /// <param name="passwordHasher">The password hashing implementation to use when saving passwords.</param>
    /// <param name="userValidators">A collection of <see cref="IUserValidator{TUser}"/> to validate users against.</param>
    /// <param name="passwordValidators">A collection of <see cref="IPasswordValidator{TUser}"/> to validate passwords against.</param>
    /// <param name="keyNormalizer">The <see cref="ILookupNormalizer"/> to use when generating index keys for users.</param>
    /// <param name="errors">The <see cref="IdentityErrorDescriber"/> used to provider error messages.</param>
    /// <param name="serviceProvider">The <see cref="IServiceProvider"/> used to resolve services.</param>
    /// <param name="logger">The logger used to log messages, warnings and errors.</param>
    /// <param name="eventService">Models the event mechanism used to raise events inside the IdentityServer API.</param>
    /// <param name="configuration">Represents a set of key/value application configuration properties.</param>
    public ExtendedUserManager(
        IUserStore<TUser> userStore,
        IOptionsSnapshot<IdentityOptions> optionsAccessor,
        IPasswordHasher<TUser> passwordHasher,
        IEnumerable<IUserValidator<TUser>> userValidators,
        IEnumerable<IPasswordValidator<TUser>> passwordValidators,
        ILookupNormalizer keyNormalizer,
        IdentityErrorDescriber errors,
        IServiceProvider serviceProvider,
        ILogger<ExtendedUserManager<TUser>> logger,
        IdentityMessageDescriber identityMessageDescriber,
        IPlatformEventService eventService,
        IConfiguration configuration
    ) : base(userStore, optionsAccessor, passwordHasher, userValidators, passwordValidators, keyNormalizer, errors, serviceProvider, logger) {
        _eventService = eventService ?? throw new ArgumentNullException(nameof(eventService));
        MessageDescriber = identityMessageDescriber ?? throw new ArgumentNullException(nameof(identityMessageDescriber));
        DefaultAllowedRegisteredDevices = configuration.GetIdentityOption<int?>($"{nameof(IdentityOptions.User)}:Devices", nameof(DefaultAllowedRegisteredDevices));
        MaxAllowedRegisteredDevices = configuration.GetIdentityOption<int?>($"{nameof(IdentityOptions.User)}:Devices", nameof(MaxAllowedRegisteredDevices));
        if (DefaultAllowedRegisteredDevices.HasValue && MaxAllowedRegisteredDevices.HasValue && DefaultAllowedRegisteredDevices.Value > MaxAllowedRegisteredDevices.Value) {
            throw new ApplicationException("Value of setting DefaultAllowedRegisteredDevices cannot exceed the value of MaxAllowedRegisteredDevices.");
        }
        MaxTrustedDevices = configuration.GetIdentityOption<int?>($"{nameof(IdentityOptions.User)}:Devices", nameof(MaxTrustedDevices));
        TrustActivationDelay = configuration.GetIdentityOption<TimeSpan?>($"{nameof(IdentityOptions.User)}:Devices", nameof(TrustActivationDelay));
        EmailAsUserName = configuration.GetIdentityOption<bool?>($"{nameof(IdentityOptions.User)}", nameof(EmailAsUserName)) ?? false;
        RequirePostSignInConfirmedEmail = configuration.GetIdentityOption<bool?>(nameof(IdentityOptions.SignIn), nameof(ExtendedSignInManager<User>.RequirePostSignInConfirmedEmail)) ?? false;
        RequirePostSignInConfirmedPhoneNumber = configuration.GetIdentityOption<bool?>(nameof(IdentityOptions.SignIn), nameof(ExtendedSignInManager<User>.RequirePostSignInConfirmedPhoneNumber)) ?? false;
        var temporaryPasswordLifetime = configuration.GetIdentityOption<TimeSpan?>(nameof(IdentityOptions.Password), nameof(TemporaryPasswordLifetime)) ?? DefaultTemporaryPasswordLifetime;
        TemporaryPasswordLifetime = temporaryPasswordLifetime > TimeSpan.Zero ? temporaryPasswordLifetime : null;
        var temporaryPasswordMaxLifetime = configuration.GetIdentityOption<TimeSpan?>(nameof(IdentityOptions.Password), nameof(TemporaryPasswordMaxLifetime)) ?? DefaultTemporaryPasswordMaxLifetime;
        TemporaryPasswordMaxLifetime = temporaryPasswordMaxLifetime > TimeSpan.Zero ? temporaryPasswordMaxLifetime : null;
        RequirePasswordChangeAfterAdminSet = configuration.GetIdentityOption<bool?>(nameof(IdentityOptions.Password), nameof(RequirePasswordChangeAfterAdminSet)) ?? false;
    }

    /// <summary>Returns an <see cref="IQueryable{Device}"/> collection of devices.</summary>
    public IQueryable<UserDevice> UserDevices => GetDeviceStore()?.UserDevices ?? Array.Empty<UserDevice>().AsQueryable();
    /// <summary></summary>
    public int? MaxTrustedDevices { get; }
    /// <summary></summary>
    public TimeSpan? TrustActivationDelay { get; }
    /// <summary>Provides an extensibility point for altering localized resources used inside the platform.</summary>
    public IdentityMessageDescriber MessageDescriber { get; }
    /// <summary>The maximum number of devices a user can register.</summary>
    public int? MaxAllowedRegisteredDevices { get; }
    /// <summary>The default number of devices a user can register.</summary>
    public int? DefaultAllowedRegisteredDevices { get; }
    /// <summary>Gets a flag indicating whether the backing user store supports user name that are the same as emails.</summary>
    public bool EmailAsUserName { get; }
    /// <summary>Whether the user should confirm their email after signing in.</summary>
    public bool RequirePostSignInConfirmedEmail { get; }
    /// <summary>Whether the user should confirm their phone number after signing in.</summary>
    public bool RequirePostSignInConfirmedPhoneNumber { get; }
    /// <summary>The value of <see cref="TemporaryPasswordLifetime"/> when <c>IdentityOptions:Password:TemporaryPasswordLifetime</c> is not configured.</summary>
    public static readonly TimeSpan DefaultTemporaryPasswordLifetime = TimeSpan.FromDays(1);
    /// <summary>
    /// How long a temporary password (set by an administrator and pending a mandatory change) is accepted at sign-in. 
    /// Configured via <c>IdentityOptions:Password:TemporaryPasswordLifetime</c> and defaults to <see cref="DefaultTemporaryPasswordLifetime"/> (one day). 
    /// Set it to zero (<c>00:00:00</c>) to accept a temporary password until the date given by the password expiration policy instead, 
    /// in which case this property is <see langword="null"/>. A temporary password has no cutoff when the policy gives no date either.
    /// </summary>
    public TimeSpan? TemporaryPasswordLifetime { get; }
    /// <summary>The value of <see cref="TemporaryPasswordMaxLifetime"/> when <c>IdentityOptions:Password:TemporaryPasswordMaxLifetime</c> is not configured.</summary>
    public static readonly TimeSpan DefaultTemporaryPasswordMaxLifetime = TimeSpan.FromDays(30);
    /// <summary>
    /// The latest an administrator can set the end date of a temporary password, counted from now. It only limits a date given explicitly when the password is set, 
    /// not <see cref="TemporaryPasswordLifetime"/>. Configured via <c>IdentityOptions:Password:TemporaryPasswordMaxLifetime</c> and defaults to 
    /// <see cref="DefaultTemporaryPasswordMaxLifetime"/> (30 days). Set it to zero (<c>00:00:00</c>) for no limit, in which case this property is <see langword="null"/>.
    /// </summary>
    public TimeSpan? TemporaryPasswordMaxLifetime { get; }
    /// <summary>
    /// When enabled, every password set by an administrator must be changed by the user at the next sign-in, regardless of what the administrator requested.
    /// Configured via <c>IdentityOptions:Password:RequirePasswordChangeAfterAdminSet</c>.
    /// </summary>
    public bool RequirePasswordChangeAfterAdminSet { get; }

    /// <summary>Options for updating a user.</summary>
    /// <param name="user">The user to update.</param>
    /// <param name="bypassEmailAsUserNamePolicy">Bypasses the EmailAsUserName policy, if enabled.</param>
    /// <param name="previousUser">The previous snapshot of user entity.</param>
    public sealed record UserUpdateOptions(TUser user, bool bypassEmailAsUserNamePolicy, UserEventContext? previousUser);

    #region Method Overrides
    /// <inheritdoc />
    public async override Task<IdentityResult> CreateAsync(TUser user) {
        if (EmailAsUserName) {
            user.UserName = user.Email;
        }
        var result = await base.CreateAsync(user);

        if (!result.Succeeded) {
            await PublishBlacklistEvents(user, result);
        }

        if (result.Succeeded) {
            await _eventService.Publish(new UserCreatedEvent(UserEventContext.InitializeFromUser(user)));
        }

        return result;
    }

    /// <inheritdoc />
    public override async Task<IdentityResult> AddToRoleAsync(TUser user, string role) {
        var result = await base.AddToRoleAsync(user, role);
        await PublishRolesChangedEvents(result, user, UserRoleChangeType.Added, [role]);
        return result;
    }

    /// <inheritdoc />
    public override async Task<IdentityResult> AddToRolesAsync(TUser user, IEnumerable<string> roles) {
        ArgumentNullException.ThrowIfNull(roles);
        var roleNames = roles.ToArray();
        var result = await base.AddToRolesAsync(user, roleNames);
        await PublishRolesChangedEvents(result, user, UserRoleChangeType.Added, roleNames);
        return result;
    }

    /// <inheritdoc />
    public override async Task<IdentityResult> RemoveFromRoleAsync(TUser user, string role) {
        var result = await base.RemoveFromRoleAsync(user, role);
        await PublishRolesChangedEvents(result, user, UserRoleChangeType.Removed, [role]);
        return result;
    }

    /// <inheritdoc />
    public override async Task<IdentityResult> RemoveFromRolesAsync(TUser user, IEnumerable<string> roles) {
        ArgumentNullException.ThrowIfNull(roles);
        var roleNames = roles.ToArray();
        var result = await base.RemoveFromRolesAsync(user, roleNames);
        await PublishRolesChangedEvents(result, user, UserRoleChangeType.Removed, roleNames);
        return result;
    }

    private async Task PublishRolesChangedEvents(IdentityResult result, TUser user, UserRoleChangeType changeType, IEnumerable<string> roles) {
        if (!result.Succeeded) {
            return;
        }
        var userContext = UserEventContext.InitializeFromUser(user);
        foreach (var role in roles.Distinct()) {
            await _eventService.Publish(new UserRolesChangedEvent(userContext, changeType, role));
        }
    }

    /// <inheritdoc />
    public override Task<IdentityResult> UpdateAsync(TUser user) => UpdateAsync(new UserUpdateOptions(user: user, bypassEmailAsUserNamePolicy: false, previousUser: null));

    /// <summary>Updates the specified user in the backing store.</summary>
    /// <param name="options">The options for this update operation.</param>
    public async Task<IdentityResult> UpdateAsync(UserUpdateOptions options) {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.user);
        var user = options.user;
        if (EmailAsUserName && !options.bypassEmailAsUserNamePolicy) {
            user.UserName = user.Email;
        }

        var result = await base.UpdateAsync(user);

        if (!result.Succeeded) {
            await PublishBlacklistEvents(user, result);
        }

        if (result.Succeeded && options.previousUser != null) {
            var currentUser = UserEventContext.InitializeFromUser(user);
            await _eventService.Publish(new UserUpdatedEvent(options.previousUser, currentUser));
            if (options.previousUser.Admin != user.Admin) {
                await _eventService.Publish(new UserRolesChangedEvent(currentUser,
                    user.Admin ? UserRoleChangeType.Added : UserRoleChangeType.Removed,
                    UserRolesChangedEvent.GlobalAdminRole, isGlobalAdmin: true));
            }
        }

        return result;
    }

    /// <inheritdoc />
    public override async Task<IdentityResult> DeleteAsync(TUser user) {
        var result = await base.DeleteAsync(user);
        if (result.Succeeded) {
            await _eventService.Publish(new UserDeletedEvent(UserEventContext.InitializeFromUser(user)));
        }
        return result;
    }

    /// <inheritdoc />
    public async override Task<IdentityResult> ChangePasswordAsync(TUser user, string currentPassword, string newPassword) {
        var result = await base.ChangePasswordAsync(user, currentPassword, newPassword);
        if (result.Succeeded) {
            if (user.HasExpiredPassword()) {
                await SetPasswordExpiredAsync(user, expired: false);
                await base.UpdateAsync(user);
            }
            await _eventService.Publish(new PasswordChangedEvent(UserEventContext.InitializeFromUser(user)));
        }
        return result;
    }

    /// <inheritdoc />
    public override async Task<IdentityResult> ResetPasswordAsync(TUser user, string token, string newPassword) {
        var result = await base.ResetPasswordAsync(user, token, newPassword);
        if (!result.Succeeded) {
            return result;
        }
        if (await IsLockedOutAsync(user)) {
            result = await SetLockoutEndDateAsync(user, null);
        }
        await _eventService.Publish(new PasswordChangedEvent(UserEventContext.InitializeFromUser(user)));
        return result;
    }

    /// <inheritdoc />
    /// <remarks>
    /// When the stored hash needs an upgrade, ASP.NET Identity rehashes the password through <see cref="IUserPasswordStore{TUser}.SetPasswordHashAsync"/>, 
    /// which the store treats as a password change. The password itself is the same, so a temporary password keeps its status and cutoff, 
    /// saved in the same write as the upgraded hash.
    /// </remarks>
    public override async Task<bool> CheckPasswordAsync(TUser user, string password) {
        if (user?.PasswordIsTemporary != true) {
            return await base.CheckPasswordAsync(user!, password);
        }
        ThrowIfDisposed();
        var passwordStore = Store as IUserPasswordStore<TUser> ?? throw new NotSupportedException("Store does not implement IUserPasswordStore<TUser>.");
        var result = await VerifyPasswordAsync(passwordStore, user, password);
        if (result == PasswordVerificationResult.SuccessRehashNeeded) {
            var (passwordExpired, passwordExpirationDate) = (user.PasswordExpired, user.PasswordExpirationDate);
            await UpdatePasswordHash(user, password, validatePassword: false);
            user.PasswordIsTemporary = true;
            user.PasswordExpired = passwordExpired;
            user.PasswordExpirationDate = passwordExpirationDate;
            var updateResult = await UpdateUserAsync(user);
            if (!updateResult.Succeeded) {
                Logger.LogWarning("Failed to store the upgraded password hash of user '{UserId}'.", user.Id);
            }
        }
        if (result == PasswordVerificationResult.Failed) {
            Logger.LogDebug("Invalid password for user.");
            return false;
        }
        return true;
    }

    /// <inheritdoc />
    public override async Task<IdentityResult> AccessFailedAsync(TUser user) {
        var result = await base.AccessFailedAsync(user);
        if (await IsLockedOutAsync(user)) {
            await _eventService.Publish(new AccountLockedEvent(UserEventContext.InitializeFromUser(user)));
        }
        return result;
    }

    /// <inheritdoc />
    public async override Task<IdentityResult> SetUserNameAsync(TUser user, string? userName) {
        var previousValue = user.UserName;
        var result = await base.SetUserNameAsync(user, userName);
        if (result.Succeeded) {
            await _eventService.Publish(new UserNameChangedEvent(UserEventContext.InitializeFromUser(user), previousValue!));
        }
        return result;
    }

    /// <inheritdoc />
    public override async Task<IdentityResult> SetEmailAsync(TUser user, string? email) {
        if (EmailAsUserName) {
            var result = await SetUserNameAsync(user, email);
            if (!result.Succeeded) {
                return result;
            }
        }
        var previousValue = user.Email;
        var emailResult = await base.SetEmailAsync(user, email);
        if (emailResult.Succeeded) {
            await _eventService.Publish(new UserEmailChangedEvent(UserEventContext.InitializeFromUser(user), previousValue!));
        }
        if (!emailResult.Succeeded) {
            await PublishBlacklistEvents(user, emailResult);
        }
        return emailResult;
    }

    /// <inheritdoc />
    public override async Task<IdentityResult> ChangePhoneNumberAsync(TUser user, string phoneNumber, string token) {
        var result = await base.ChangePhoneNumberAsync(user, phoneNumber, token);
        if (result.Succeeded) {
            await _eventService.Publish(new PhoneNumberConfirmedEvent(UserEventContext.InitializeFromUser(user)));
        }
        if (!result.Succeeded) {
            await PublishBlacklistEvents(user, result);
        }
        return result;
    }

    /// <inheritdoc />
    public async override Task<IdentityResult> ConfirmEmailAsync(TUser user, string token) {
        var result = await base.ConfirmEmailAsync(user, token);
        if (result.Succeeded) {
            await _eventService.Publish(new EmailConfirmedEvent(UserEventContext.InitializeFromUser(user)));
        }
        return result;
    }

    /// <inheritdoc />
    public override async Task<IdentityResult> SetTwoFactorEnabledAsync(TUser user, bool enabled) {
        var result = await base.SetTwoFactorEnabledAsync(user, enabled);
        return result;
    }

    /// <inheritdoc/>
    public override async Task<IdentityResult> ChangeEmailAsync(TUser user, string newEmail, string token) {
        ArgumentNullException.ThrowIfNull(user);
        var previousValue = user.Email;
        // do the default behavior that will update the email verify the new email and create a new security stamp.
        var result = await base.ChangeEmailAsync(user, newEmail, token);
        if (result.Succeeded) {
            // publish the event that the email has changed.
            await _eventService.Publish(new UserEmailChangedEvent(UserEventContext.InitializeFromUser(user), previousValue!));
            if (EmailAsUserName) {
                // change the username first if possible to match the new email so that unique constraints are enforced on the userstore before going forward.
                result = await SetUserNameAsync(user, newEmail);
                if (!result.Succeeded) {
                    return result;
                }
            }
        }
        if (!result.Succeeded) {
            await PublishBlacklistEvents(user, result);
        }
        return result;
    }

    #endregion

    #region Custom Methods
    /// <summary>Sets the password expiration policy for the specified user.</summary>
    /// <param name="user">The user whose password expiration policy to set.</param>
    /// <param name="policy">The password expiration policy to set.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/> used to propagate notifications that the operation should be canceled.</param>
    /// <returns>The <see cref="Task{IdentityResult}"/> that represents the asynchronous operation.</returns>
    public async Task SetPasswordExpirationPolicyAsync(TUser user, PasswordExpirationPolicy? policy, CancellationToken cancellationToken = default) {
        cancellationToken.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(user);
        var userStore = GetUserStore();
        await userStore!.SetPasswordExpirationPolicyAsync(user, policy, cancellationToken);
        await UpdateAsync(user);
    }

    /// <summary>Sets the <see cref="User.PasswordExpired"/> property of the user.</summary>
    /// <param name="user">The user instance.</param>
    /// <param name="expired">The value to use.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/> used to propagate notifications that the operation should be canceled.</param>
    public async Task SetPasswordExpiredAsync(TUser user, bool expired, CancellationToken cancellationToken = default) {
        cancellationToken.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(user);
        var userStore = GetUserStore();
        await userStore!.SetPasswordExpiredAsync(user, expired, cancellationToken);
        await UpdateAsync(user);
    }

    /// <summary>
    /// Marks the current password of the user as temporary. The user is forced to change it at the next sign-in and the password is 
    /// refused once <see cref="User.PasswordExpirationDate"/> passes. That date is <see cref="TemporaryPasswordLifetime"/> (one day by default) after the password was set, 
    /// or the date given by the password expiration policy when the lifetime is set to zero.
    /// </summary>
    /// <param name="user">The user instance.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/> used to propagate notifications that the operation should be canceled.</param>
    /// <remarks>The temporary status is cleared automatically whenever the password of the user changes.</remarks>
    public async Task<IdentityResult> MarkPasswordAsTemporaryAsync(TUser user, CancellationToken cancellationToken = default) {
        cancellationToken.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(user);
        SetPasswordAsTemporary(user);
        return await UpdateAsync(user);
    }

    private void SetPasswordAsTemporary(TUser user, DateTimeOffset? validUntil = null) {
        user.PasswordIsTemporary = false;
        var expirationDate = validUntil ?? (TemporaryPasswordLifetime.HasValue
            ? (user.LastPasswordChangeDate ?? DateTimeOffset.UtcNow).Add(TemporaryPasswordLifetime.Value)
            : user.CalculatePasswordExpirationDate());
        user.PasswordIsTemporary = true;
        user.PasswordExpired = true;
        user.PasswordExpirationDate = expirationDate;
    }

    /// <summary>Sets the <see cref="User.LastSignInDate"/> property of the user.</summary>
    /// <param name="user">The user instance.</param>
    /// <param name="timestamp">The <see cref="DateTimeOffset"/> value that the user signed in. Defaults to <see cref="DateTimeOffset.UtcNow"/>.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/> used to propagate notifications that the operation should be canceled.</param>
    /// <exception cref="ArgumentNullException">Thrown when user is null.</exception>
    /// <returns>The <see cref="Task{IdentityResult}"/> that represents the asynchronous operation.</returns>
    public async Task SetLastSignInDateAsync(TUser user, DateTimeOffset? timestamp = null, CancellationToken cancellationToken = default) {
        cancellationToken.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(user);
        var userStore = GetUserStore();
        await userStore!.SetLastSignInDateAsync(user, timestamp, cancellationToken);
        await UpdateAsync(user);
    }

    /// <summary>Creates the specified <paramref name="user"/> in the backing store with given password, as an asynchronous operation.</summary>
    /// <param name="user">The user to create.</param>
    /// <param name="password">The password for the user to hash and store.</param>
    /// <param name="validatePassword">Whether to validate the password.</param>
    /// <returns>The <see cref="Task"/> that represents the asynchronous operation, containing the <see cref="IdentityResult"/> of the operation.</returns>
    /// <remarks>This overload is used for administrator reset password. Bypasses token requirement of default <see cref="UserManager{TUser}.ResetPasswordAsync(TUser, string, string)"/></remarks>
    public Task<IdentityResult> CreateAsync(TUser user, string password, bool validatePassword) => CreateAsync(user, password, validatePassword, temporaryPassword: false);

    /// <summary>Creates the specified <paramref name="user"/> in the backing store with given password, as an asynchronous operation.</summary>
    /// <param name="user">The user to create.</param>
    /// <param name="password">The password for the user to hash and store.</param>
    /// <param name="validatePassword">Whether to validate the password.</param>
    /// <param name="temporaryPassword">Whether the password is temporary (see <see cref="MarkPasswordAsTemporaryAsync"/>). The temporary status is stored together with the user.</param>
    /// <returns>The <see cref="Task"/> that represents the asynchronous operation, containing the <see cref="IdentityResult"/> of the operation.</returns>
    public Task<IdentityResult> CreateAsync(TUser user, string password, bool validatePassword, bool temporaryPassword) =>
        CreateAsync(user, password, validatePassword, temporaryPassword, temporaryPasswordValidUntil: null);

    /// <summary>Creates the specified <paramref name="user"/> in the backing store with given password, as an asynchronous operation.</summary>
    /// <param name="user">The user to create.</param>
    /// <param name="password">The password for the user to hash and store.</param>
    /// <param name="validatePassword">Whether to validate the password.</param>
    /// <param name="temporaryPassword">Whether the password is temporary (see <see cref="MarkPasswordAsTemporaryAsync"/>). The temporary status is stored together with the user.</param>
    /// <param name="temporaryPasswordValidUntil">
    /// The date after which the temporary password is refused, instead of the one given by <see cref="TemporaryPasswordLifetime"/>. 
    /// Requires <paramref name="temporaryPassword"/>, must be in the future and no later than <see cref="TemporaryPasswordMaxLifetime"/> from now.
    /// </param>
    /// <returns>The <see cref="Task"/> that represents the asynchronous operation, containing the <see cref="IdentityResult"/> of the operation.</returns>
    public async Task<IdentityResult> CreateAsync(TUser user, string password, bool validatePassword, bool temporaryPassword, DateTimeOffset? temporaryPasswordValidUntil) {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(password);
        var result = ValidateTemporaryPasswordValidUntil(temporaryPassword, temporaryPasswordValidUntil);
        if (!result.Succeeded) {
            return result;
        }
        result = await UpdatePasswordHash(user, password, validatePassword);
        if (!result.Succeeded) {
            return result;
        }
        if (temporaryPassword) {
            // The store assigns the default policy on create. Assign it here, so the cutoff can fall back to the policy date.
            user.PasswordExpirationPolicy ??= GetUserStore(throwOnFail: false)?.PasswordExpirationPolicy;
            SetPasswordAsTemporary(user, temporaryPasswordValidUntil);
        }
        return await CreateAsync(user);
    }

    private IdentityResult ValidateTemporaryPasswordValidUntil(bool temporaryPassword, DateTimeOffset? validUntil) {
        if (!validUntil.HasValue) {
            return IdentityResult.Success;
        }
        if (!temporaryPassword) {
            return IdentityResult.Failed(new IdentityError {
                Code = nameof(IdentityMessageDescriber.TemporaryPasswordValidUntilRequiresTemporaryPassword),
                Description = MessageDescriber.TemporaryPasswordValidUntilRequiresTemporaryPassword
            });
        }
        var now = DateTimeOffset.UtcNow;
        if (validUntil.Value <= now) {
            return IdentityResult.Failed(new IdentityError {
                Code = nameof(IdentityMessageDescriber.TemporaryPasswordValidUntilInThePast),
                Description = MessageDescriber.TemporaryPasswordValidUntilInThePast
            });
        }
        if (TemporaryPasswordMaxLifetime.HasValue && validUntil.Value > now.Add(TemporaryPasswordMaxLifetime.Value)) {
            return IdentityResult.Failed(new IdentityError {
                Code = nameof(IdentityMessageDescriber.TemporaryPasswordValidUntilTooLate),
                Description = MessageDescriber.TemporaryPasswordValidUntilTooLate(TemporaryPasswordMaxLifetime.Value)
            });
        }
        return IdentityResult.Success;
    }

    /// <summary>Reset's a user's password.</summary>
    /// <param name="user">The user.</param>
    /// <param name="newPassword">The new password.</param>
    /// <param name="validatePassword">Whether to validate the password.</param>
    /// <param name="suppressNotification">Whether to suppress the security notification triggered after an administrator password reset.</param>
    /// <param name="selfServicePasswordReset"> Whether the reset was executed by the user themselves</param>
    /// <returns>Whether the password was successfully updated.</returns>
    /// <remarks>This overload is used for administrator reset password. Bypasses token requirement of default <see cref="UserManager{TUser}.ResetPasswordAsync(TUser, string, string)"/></remarks>
    public Task<IdentityResult> ResetPasswordAsync(TUser user, string newPassword, bool validatePassword = true, bool suppressNotification = false, bool selfServicePasswordReset = true) =>
        ResetPasswordAsync(user, newPassword, validatePassword, suppressNotification, selfServicePasswordReset, temporaryPassword: false);

    /// <summary>Reset's a user's password.</summary>
    /// <param name="user">The user.</param>
    /// <param name="newPassword">The new password.</param>
    /// <param name="validatePassword">Whether to validate the password.</param>
    /// <param name="suppressNotification">Whether to suppress the security notification triggered after an administrator password reset.</param>
    /// <param name="selfServicePasswordReset"> Whether the reset was executed by the user themselves</param>
    /// <param name="temporaryPassword">Whether the new password is temporary (see <see cref="MarkPasswordAsTemporaryAsync"/>). The temporary status is stored together with the new password.</param>
    /// <returns>Whether the password was successfully updated.</returns>
    /// <remarks>This overload is used for administrator reset password. Bypasses token requirement of default <see cref="UserManager{TUser}.ResetPasswordAsync(TUser, string, string)"/></remarks>
    public Task<IdentityResult> ResetPasswordAsync(TUser user, string newPassword, bool validatePassword, bool suppressNotification, bool selfServicePasswordReset, bool temporaryPassword) =>
        ResetPasswordAsync(user, newPassword, validatePassword, suppressNotification, selfServicePasswordReset, temporaryPassword, temporaryPasswordValidUntil: null);

    /// <summary>Reset's a user's password.</summary>
    /// <param name="user">The user.</param>
    /// <param name="newPassword">The new password.</param>
    /// <param name="validatePassword">Whether to validate the password.</param>
    /// <param name="suppressNotification">Whether to suppress the security notification triggered after an administrator password reset.</param>
    /// <param name="selfServicePasswordReset"> Whether the reset was executed by the user themselves</param>
    /// <param name="temporaryPassword">Whether the new password is temporary (see <see cref="MarkPasswordAsTemporaryAsync"/>). The temporary status is stored together with the new password.</param>
    /// <param name="temporaryPasswordValidUntil">
    /// The date after which the temporary password is refused, instead of the one given by <see cref="TemporaryPasswordLifetime"/>. 
    /// Requires <paramref name="temporaryPassword"/>, must be in the future and no later than <see cref="TemporaryPasswordMaxLifetime"/> from now.
    /// </param>
    /// <returns>Whether the password was successfully updated.</returns>
    /// <remarks>This overload is used for administrator reset password. Bypasses token requirement of default <see cref="UserManager{TUser}.ResetPasswordAsync(TUser, string, string)"/></remarks>
    public async Task<IdentityResult> ResetPasswordAsync(TUser user, string newPassword, bool validatePassword, bool suppressNotification, bool selfServicePasswordReset, bool temporaryPassword, DateTimeOffset? temporaryPasswordValidUntil) {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(user);
        var result = ValidateTemporaryPasswordValidUntil(temporaryPassword, temporaryPasswordValidUntil);
        if (!result.Succeeded) {
            return result;
        }
        result = await base.UpdatePasswordHash(user, newPassword, validatePassword);
        if (!result.Succeeded) {
            return result;
        }
        if (temporaryPassword) {
            SetPasswordAsTemporary(user, temporaryPasswordValidUntil);
        }
        result = await UpdateAsync(user);
        if (!result.Succeeded) {
            return result;
        }
        if (await IsLockedOutAsync(user)) {
            result = await SetLockoutEndDateAsync(user, null);
        }
        if (selfServicePasswordReset) {
            await _eventService.Publish(new PasswordChangedEvent(UserEventContext.InitializeFromUser(user)));
        } else {
            await _eventService.Publish(new PasswordSetEvent(UserEventContext.InitializeFromUser(user), suppressNotification));
        }
        return result;
    }

    /// <summary>Adds the <see cref="BasicClaimTypes.DeveloperTotp"/> claim to the provided user and provides a random 6-digit code. If the user is not a member of the 'Developer' role, it is also added automatically.</summary>
    /// <param name="user">The user.</param>
    public async Task<IdentityResult> SetDeveloperTotpAsync(TUser user) {
        var isDeveloper = await IsInRoleAsync(user, BasicRoleNames.Developer);
        if (!isDeveloper) {
            await AddToRoleAsync(user, BasicRoleNames.Developer);
        }
        user.AddDeveloperTotp();
        return await UpdateUserAsync(user);
    }

    /// <summary>Replaces any claims with the same claim type on the specified user with the newClaim.</summary>
    /// <param name="user">The user to replace the claim on.</param>
    /// <param name="claimType">The claim type to replace.</param>
    /// <param name="claimValue">The claim value.</param>
    /// <returns>The <see cref="Task"/> that represents the asynchronous operation, containing the <see cref="IdentityResult"/> of the operation.</returns>
    /// <remarks>This overload will purge any other instances of the claim type so that the added claim is has a single instance in the claims list. For example the 'given_name' claim that is commonly used as the FirstName</remarks>
    public async Task<IdentityResult> ReplaceClaimAsync(TUser user, string claimType, string claimValue) {
        IdentityResult result;
        var allClaims = await base.GetClaimsAsync(user);
        var toReplace = allClaims.Where(x => x.Type == claimType).ToList();
        var newClaim = new Claim(claimType, claimValue);
        if (string.IsNullOrWhiteSpace(claimValue)) {
            return await base.RemoveClaimsAsync(user, toReplace);
        }
        if (toReplace.Any()) {
            if (toReplace.Count == 1) {
                result = await base.ReplaceClaimAsync(user, toReplace.First(), newClaim);
            } else {
                result = await base.RemoveClaimsAsync(user, toReplace);
                if (!result.Succeeded) {
                    return result;
                }
                result = await base.AddClaimAsync(user, newClaim);
            }
        } else {
            result = await base.AddClaimAsync(user, newClaim);
        }
        return result;
    }

    /// <summary>Blocks the user.</summary>
    /// <param name="user">The user instance.</param>
    /// <param name="blocked">The value that indicated if user should be blocked.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/> used to propagate notifications that the operation should be canceled.</param>
    /// <exception cref="ArgumentNullException"></exception>
    public async Task<IdentityResult> SetBlockedAsync(TUser user, bool blocked, CancellationToken cancellationToken = default) {
        cancellationToken.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(user);
        user.Blocked = blocked;
        var result = await UpdateAsync(user);
        if (result.Succeeded && blocked) {
            // When blocking a user we need to make sure we also revoke all of his tokens.
            await _eventService.Publish(new UserBlockedEvent(UserEventContext.InitializeFromUser(user)));
        }
        if (result.Succeeded && !blocked) {
            // When un-blocking a notify whomever is interested.
            await _eventService.Publish(new UserUnBlockedEvent(UserEventContext.InitializeFromUser(user)));
        }
        return result;
    }
    #endregion

    /// <summary>Adds a new device to the specified user.</summary>
    /// <param name="user">The user instance.</param>
    /// <param name="device">The device to create.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/> used to propagate notifications that the operation should be canceled.</param>
    /// <returns>The <see cref="Task"/> that represents the asynchronous operation, containing the <see cref="IdentityResult"/> of the creation operation.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="user"/> or <paramref name="device"/> parameters are null.</exception>
    public async Task<IdentityResult> CreateDeviceAsync(TUser user, UserDevice device, CancellationToken cancellationToken = default) {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(device);
        var deviceStore = GetDeviceStore();
        if (device.ClientType.HasValue && device.ClientType == DeviceClientType.Native) {
            var userClaims = await GetClaimsAsync(user);
            var maxDevicesCountClaim = userClaims.FirstOrDefault(x => x.Type == BasicClaimTypes.MaxDevicesCount)?.Value;
            int? userMaxDevicesCount = null;
            if (int.TryParse(maxDevicesCountClaim, out var parsedUserMaxDevicesClaim)) {
                userMaxDevicesCount = parsedUserMaxDevicesClaim;
            }
            var maxDevicesCount = userMaxDevicesCount ?? DefaultAllowedRegisteredDevices ?? int.MaxValue;
            var numberOfUserDevices = await deviceStore!.GetDevicesCountAsync(user, UserDeviceListFilter.NativeDevices(), cancellationToken);
            if (numberOfUserDevices >= maxDevicesCount) {
                return IdentityResult.Failed(new IdentityError {
                    Code = nameof(MessageDescriber.MaxNumberOfDevices),
                    Description = MessageDescriber.MaxNumberOfDevices()
                });
            }
        }
        device.UserId = user.Id;

        if (!string.IsNullOrEmpty(device.PublicKey) && string.IsNullOrEmpty(device.PublicKeyId)) {
            device.PublicKeyId = CryptoRandom.CreateUniqueId(16, CryptoRandom.OutputFormat.Hex);
        }

        var result = await deviceStore!.CreateDeviceAsync(user, device, cancellationToken);
        if (result.Succeeded) {
            await _eventService.Publish(new DeviceCreatedEvent(UserDeviceEventContext.InitializeFromUserDevice(device), UserEventContext.InitializeFromUser(user)));
        }
        return result;
    }

    /// <summary>Updates the given device. If the device does not exists, it is automatically created.</summary>
    /// <param name="user">The user instance.</param>
    /// <param name="device">The device to update (or create).</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/> used to propagate notifications that the operation should be canceled.</param>
    /// <returns>The <see cref="Task"/> that represents the asynchronous operation, containing the <see cref="IdentityResult"/> of the creation operation.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="user"/> or <paramref name="device"/> parameters are null.</exception>
    public Task<IdentityResult> UpdateDeviceAsync(TUser? user, UserDevice? device, CancellationToken cancellationToken = default) =>
        UpdateDeviceAsync(user, device, DeviceUpdateReason.ExplicitUpdate, cancellationToken);

    internal async Task<IdentityResult> UpdateDeviceAsync(TUser? user, UserDevice? device, DeviceUpdateReason reason, CancellationToken cancellationToken = default) {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(device);
        var deviceStore = GetDeviceStore();
        var result = await deviceStore!.UpdateDeviceAsync(user, device, cancellationToken);
        if (result.Succeeded) {
            await _eventService.Publish(new DeviceUpdatedEvent(UserDeviceEventContext.InitializeFromUserDevice(device), UserEventContext.InitializeFromUser(user)) { Reason = reason });
        }
        return result;
    }

    /// <summary>Get the devices registered by the specified user.</summary>
    /// <param name="user">The user instance.</param>
    /// <param name="filter">Contains filter when querying for user device list.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/> used to propagate notifications that the operation should be canceled.</param>
    /// <returns>The <see cref="Task"/> that represents the asynchronous operation, containing the user devices.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="user"/> parameter is null.</exception>
    public Task<IList<UserDevice>> GetDevicesAsync(TUser user, UserDeviceListFilter? filter = null, CancellationToken cancellationToken = default) {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(user);
        var deviceStore = GetDeviceStore();
        return deviceStore!.GetDevicesAsync(user, filter, cancellationToken);
    }

    /// <summary>Get the number of trusted devices registered by the specified user.</summary>
    /// <param name="user">The user instance.</param>
    /// <param name="filter">Contains filter when querying for user device list.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/> used to propagate notifications that the operation should be canceled.</param>
    /// <returns>The <see cref="Task"/> that represents the asynchronous operation, containing the user devices.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="user"/> parameter is null.</exception>
    public Task<int> GetDevicesCountAsync(TUser user, UserDeviceListFilter? filter = null, CancellationToken cancellationToken = default) {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(user);
        var deviceStore = GetDeviceStore();
        return deviceStore!.GetDevicesCountAsync(user, filter, cancellationToken);
    }

    /// <summary>Sets the maximum number of devices a user can register.</summary>
    /// <param name="user">The user instance.</param>
    /// <param name="maxDevicesCount">The number of devices.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/> used to propagate notifications that the operation should be canceled.</param>
    /// <returns>The <see cref="Task"/> that represents the asynchronous operation, containing the <see cref="IdentityResult"/> of the operation.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="user"/> parameter is null.</exception>
    public async Task<IdentityResult> SetMaxDevicesCountAsync(TUser user, int maxDevicesCount, CancellationToken cancellationToken = default) {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(user);
        if (maxDevicesCount < 0) {
            return IdentityResult.Failed(new IdentityError {
                Code = nameof(MessageDescriber.InsufficientNumberOfDevices),
                Description = MessageDescriber.InsufficientNumberOfDevices()
            });
        }
        // Check if user tries to set the number of allowed devices to a value greater than the allowed one. 
        if (MaxAllowedRegisteredDevices.HasValue && maxDevicesCount > MaxAllowedRegisteredDevices.Value) {
            return IdentityResult.Failed(new IdentityError {
                Code = nameof(MessageDescriber.LargeNumberOfDevices),
                Description = MessageDescriber.LargeNumberOfDevices(maxDevicesCount, MaxAllowedRegisteredDevices.Value)
            });
        }
        var deviceStore = GetDeviceStore();
        var numberOfUserDevices = await deviceStore!.GetDevicesCountAsync(user, UserDeviceListFilter.NativeDevices(), cancellationToken);
        // User tries to set the number of allowed devices to a value lower than the current number.
        if (numberOfUserDevices > maxDevicesCount) {
            return IdentityResult.Failed(new IdentityError {
                Code = nameof(MessageDescriber.LargeNumberOfUserDevices),
                Description = MessageDescriber.LargeNumberOfUserDevices(numberOfUserDevices, maxDevicesCount)
            });
        }
        return await ReplaceClaimAsync(user, BasicClaimTypes.MaxDevicesCount, maxDevicesCount.ToString());
    }

    /// <summary>Get a device registered by the specified user using the specified deviceId.</summary>
    /// <param name="user">The user instance.</param>
    /// <param name="deviceId">The id of the device to look for.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/> used to propagate notifications that the operation should be canceled.</param>
    /// <returns>The <see cref="Task"/> that represents the asynchronous operation, containing the user device, if any.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="user"/> or <paramref name="deviceId"/> parameters are null.</exception>
    public Task<UserDevice?> GetDeviceByIdAsync(TUser user, string deviceId, CancellationToken cancellationToken = default) {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(user);
        if (string.IsNullOrWhiteSpace(deviceId)) {
            throw new ArgumentNullException(nameof(deviceId));
        }
        ArgumentNullException.ThrowIfNull(user);
        var deviceStore = GetDeviceStore();
        return deviceStore!.GetDeviceByIdAsync(user, deviceId, cancellationToken);
    }

    /// <summary>Permanently deletes the specified device from the user.</summary>
    /// <param name="user">The user instance.</param>
    /// <param name="device">The device to delete.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/> used to propagate notifications that the operation should be canceled.</param>
    /// <returns>The <see cref="Task"/> that represents the asynchronous operation.</returns>
    /// <exception cref="ArgumentNullException"></exception>
    public async Task RemoveDeviceAsync(TUser user, UserDevice device, CancellationToken cancellationToken = default) {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(device);
        var deviceStore = GetDeviceStore();
        await deviceStore!.RemoveDeviceAsync(user, device, cancellationToken);
        await _eventService.Publish(new DeviceDeletedEvent(UserDeviceEventContext.InitializeFromUserDevice(device), UserEventContext.InitializeFromUser(user)));
    }

    /// <summary>Sets the device state to require username/password in the next login.</summary>
    /// <param name="user">The user instance.</param>
    /// <param name="device">The device to update.</param>
    /// <param name="requiresPassword">Boolean value for <see cref="UserDevice.RequiresPassword"/> field.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/> used to propagate notifications that the operation should be canceled.</param>
    /// <returns>The <see cref="Task"/> that represents the asynchronous operation.</returns>
    /// <exception cref="ArgumentNullException"></exception>
    public async Task<IdentityResult> SetDeviceRequiresPasswordAsync(TUser? user, UserDevice? device, bool requiresPassword, CancellationToken cancellationToken = default) {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(device);
        device.RequiresPassword = requiresPassword;
        return await UpdateDeviceAsync(user, device, cancellationToken);
    }

    /// <summary>Sets all user devices state to require username/password in the next login.</summary>
    /// <param name="user">The user instance.</param>
    /// <param name="requiresPassword">Boolean value for <see cref="UserDevice.RequiresPassword"/> field.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/> used to propagate notifications that the operation should be canceled.</param>
    /// <exception cref="ArgumentNullException"></exception>
    public Task<IdentityResult> SetNativeDevicesRequirePasswordAsync(TUser user, bool requiresPassword, CancellationToken cancellationToken = default) {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(user);
        var deviceStore = GetDeviceStore();
        return deviceStore!.SetNativeDevicesRequirePasswordAsync(user, requiresPassword, cancellationToken);
    }

    /// <summary>Begins the process of trusting a user device.</summary>
    /// <param name="user">The user instance.</param>
    /// <param name="device">The device to mark as trusted.</param>
    /// <param name="swapDeviceId">The id of the device to remove before trusting the defined device.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/> used to propagate notifications that the operation should be canceled.</param>
    /// <exception cref="ArgumentNullException"></exception>
    public async Task<IdentityResult> SetTrustedDeviceAsync(TUser user, UserDevice device, string? swapDeviceId = null, CancellationToken cancellationToken = default) {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(device);
        // 1. Device is already trusted.
        if (device.IsTrusted) {
            return IdentityResult.Failed(new IdentityError {
                Code = nameof(MessageDescriber.DeviceAlreadyTrusted),
                Description = MessageDescriber.DeviceAlreadyTrusted()
            });
        }
        // 2. We need to check if device is pending trust activation. If so, trust activation date was set during a call prior to this.
        if (device.IsPendingTrustActivation) {
            return IdentityResult.Failed(new IdentityError {
                Code = nameof(MessageDescriber.DevicePendingTrustActivation),
                Description = MessageDescriber.DevicePendingTrustActivation()
            });
        }
        // 3. Check if a swap device id is specified. If this is the case, then we have to check if the specified device id for swap:
        // i)  belongs to the current user
        // ii) is already trusted
        var deviceStore = GetDeviceStore();
        if (!string.IsNullOrWhiteSpace(swapDeviceId)) {
            var swapDevice = await GetDeviceByIdAsync(user, swapDeviceId, cancellationToken);
            if (swapDevice is null || !swapDevice.IsTrusted) {
                return IdentityResult.Failed(new IdentityError {
                    Code = nameof(UserDevice),
                    Description = "Device specified for swap is not valid."
                });
            }
            var result = await SetUntrustedDeviceAsync(user, swapDevice, cancellationToken);
            if (!result.Succeeded) {
                return result;
            }
        }
        // 4. At this point there are two cases:
        // a. The user wants to request device trust activation. If no delay is specified, we immediately trust the device, going to case b.
        var isDeviceActivationRequest = !device.TrustActivationDate.HasValue;
        if (isDeviceActivationRequest) {
            if (MaxTrustedDevices is > 0) {
                var trustedOrPendingDevices = await deviceStore!.GetDevicesCountAsync(user, UserDeviceListFilter.TrustedOrPendingNativeDevices(), cancellationToken);
                if (trustedOrPendingDevices >= MaxTrustedDevices.Value) {
                    return IdentityResult.Failed(new IdentityError {
                        Code = nameof(MessageDescriber.TrustedDevicesLimitReached),
                        Description = MessageDescriber.TrustedDevicesLimitReached()
                    });
                }
            }
            device.TrustActivationDate = DateTimeOffset.UtcNow.Add(TrustActivationDelay ?? TimeSpan.Zero);
            await _eventService.Publish(new DeviceTrustRequestedEvent(UserDeviceEventContext.InitializeFromUserDevice(device), UserEventContext.InitializeFromUser(user)));
        }
        // b. The user waited for the required delay to pass and now wants to activate device trust.
        var isDeviceTrustRequest = device.TrustActivationDate.HasValue && !device.IsPendingTrustActivation;
        if (isDeviceTrustRequest) {
            device.IsTrusted = true;
        }
        // 5. Commit changes to the database.
        return await UpdateDeviceAsync(user, device, cancellationToken);
    }

    /// <summary>Sets a device as untrusted.</summary>
    /// <param name="user">The user instance.</param>
    /// <param name="device">The device to mark as trusted.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/> used to propagate notifications that the operation should be canceled.</param>
    public async Task<IdentityResult> SetUntrustedDeviceAsync(TUser user, UserDevice device, CancellationToken cancellationToken = default) {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(device);
        if (device.IsPendingTrustActivation) {
            return IdentityResult.Failed(new IdentityError {
                Code = nameof(UserDevice.TrustActivationDate),
                Description = MessageDescriber.DevicePendingTrustActivation()
            });
        }
        device.TrustActivationDate = null;
        device.IsTrusted = false;
        return await UpdateDeviceAsync(user, device, cancellationToken);
    }

    /// <summary>Sets user profile picture</summary>
    /// <param name="user">The user instance</param>
    /// <param name="inputStream">The picture stream</param>
    /// <param name="scale">used to crop the source <paramref name="inputStream"/></param>
    /// <param name="translateX">used to crop the source <paramref name="inputStream"/></param>
    /// <param name="translateY">used to crop the source <paramref name="inputStream"/></param>
    /// <param name="viewPortSize">The side size of the viewport square used to crop the image source. 
    /// This is used as a reference for converting the <paramref name="translateX"/> and <paramref name="translateY"/> to the internal crop sqare the will be used with <paramref name="sideSize"/>. Defaults to 256 (same as the <paramref name="sideSize"/>)</param>
    /// <param name="sideSize">Image side size to store in pixels</param>
    /// <returns>An <see cref="IdentityResult"/></returns>
    public async Task<IdentityResult> SetUserPictureAsync(TUser user, Stream inputStream, int sideSize = 256, double scale = 1, int translateX = 0, int translateY = 0, int viewPortSize = 256) {
        var pictureStore = GetPictureStore();
        return await pictureStore!.SetUserPictureAsync(user, inputStream, sideSize, scale, translateX, translateY, viewPortSize);
    }

    /// <summary>Clear user profile picture</summary>
    /// <param name="user">The user instance</param>
    /// <returns>An <see cref="IdentityResult"/></returns>
    public async Task<IdentityResult> ClearUserPictureAsync(TUser user) {
        var pictureStore = GetPictureStore();
        return await pictureStore!.ClearUserPictureAsync(user);
    }

    /// <summary>Return user picture stream and content type</summary>
    /// <param name="user">The user instance</param>
    /// <param name="contentType">Content type of file to be returned</param>
    /// <param name="size">Image size to be returned</param>
    /// <returns>A tupple of <see cref="Stream"/> and Content Type </returns>
    public async Task<(Stream? Stream, string ContentType)> GetUserPictureAsync(TUser user, string? contentType = null, int? size = null) {
        var pictureStore = GetPictureStore();
        return await pictureStore!.GetUserPictureAsync(user, contentType, size);
    }

    /// <summary>Return user picture stream and content type</summary>
    /// <param name="pictureKey">The key assiciated with this picture. Can be the Sha256 of the userid or email, or the userid itself</param>
    /// <param name="contentType">Content type of file to be returned</param>
    /// <param name="size">Image size to be returned</param>
    /// <returns>A tupple of <see cref="Stream"/> and Content Type.</returns>
    public async Task<(Stream? Stream, string ContentType, bool Exists)> FindPictureByKeyAsync(string pictureKey, string? contentType = null, int? size = null) {
        var pictureStore = GetPictureStore();
        return await pictureStore!.FindUserPictureByKeyAsync(pictureKey, contentType, size);
    }

    /// <summary>
    /// Resets the two-factor authentication for the specified user by disabling it, clearing any two-factor preferences, and resetting the authenticator key.
    /// </summary>
    /// <param name="user">The user instance</param>
    /// <param name="cancellationToken">The cancellation token</param>
    /// <returns>An <see cref="IdentityResult"/></returns>
    public async Task<IdentityResult> ResetTwoFactorAsync(TUser user, CancellationToken cancellationToken = default) {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(user);
        cancellationToken.ThrowIfCancellationRequested();
        var result = await SetTwoFactorEnabledAsync(user, false);
        if (!result.Succeeded) {
            return result;
        }
        var extendedStore = GetUserStore();
        cancellationToken.ThrowIfCancellationRequested();
        await extendedStore!.SetTwoFactorPreferenceAsync(user, null).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        result = await RemoveAuthenticatorKeyAsync(user);
        if (!result.Succeeded) {
            return result;
        }
        return result;
    }



    /// <summary>
    /// Resets the authenticator key for the user.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="cancellationToken">The cancellation token</param>
    /// <returns>Whether the user was successfully updated.</returns>
    public virtual async Task<IdentityResult> RemoveAuthenticatorKeyAsync(TUser user, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(user);
        var extendedStore = GetUserStore();
        await extendedStore!.RemoveAuthenticatorKeyAsync(user, cancellationToken).ConfigureAwait(false);
        return await this.UpdateSecurityStampAsync(user).ConfigureAwait(false);
    }


    /// <summary>
    /// Resets the two-factor authentication for the specified user by disabling it, clearing any two-factor preferences, and resetting the authenticator key.
    /// </summary>
    /// <param name="user">The user instance</param>
    /// <param name="authenticationMethodCode">The authentication method code</param>
    /// <param name="cancellationToken">The cancellation token</param>
    /// <returns>An <see cref="IdentityResult"/></returns>
    public async Task<IdentityResult> SetTwoFactorAsync(TUser user, string authenticationMethodCode, CancellationToken cancellationToken = default) {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(user);
        ArgumentException.ThrowIfNullOrWhiteSpace(authenticationMethodCode);
        var result = await SetTwoFactorEnabledAsync(user, true);
        if (!result.Succeeded) {
            return result;
        }
        cancellationToken.ThrowIfCancellationRequested();
        var extendedStore = GetUserStore();
        cancellationToken.ThrowIfCancellationRequested();
        await extendedStore!.SetTwoFactorPreferenceAsync(user, authenticationMethodCode).ConfigureAwait(false);
        await _eventService.Publish(new TwoFactorPreferenceChangedEvent(UserEventContext.InitializeFromUser(user), authenticationMethodCode));
        return result;
    }


    /// <summary>
    /// The <see cref="IdentityErrorDescriber"/> used to generate error messages.
    /// </summary>
    public new ExtendedIdentityErrorDescriber ErrorDescriber {
        get => (ExtendedIdentityErrorDescriber)base.ErrorDescriber;
        set => base.ErrorDescriber = value;
    }

    /// <summary>
    /// Publishes events for email and phone number blacklist validation failures.
    /// </summary>
    /// <param name="user">The user whose operation was blocked.</param>
    /// <param name="result">The identity validation result containing the validation errors.</param>
    private async Task PublishBlacklistEvents(TUser user, IdentityResult result) {
        if (result.Errors.Any(x => x.Code == nameof(ExtendedIdentityErrorDescriber.EmailBlacklisted))) {
            await _eventService.Publish(
                new EmailBlacklistedBlockedEvent(UserEventContext.InitializeFromUser(user)));
        }

        if (result.Errors.Any(x => x.Code == nameof(ExtendedIdentityErrorDescriber.PhoneNumberBlacklisted))) {
            await _eventService.Publish(
                new PhoneBlacklistedBlockedEvent(UserEventContext.InitializeFromUser(user)));
        }
    }

    #region Helper Methods
    private IExtendedUserStore<TUser>? GetUserStore(bool throwOnFail = true) {
        var cast = Store as IExtendedUserStore<TUser>;
        if (throwOnFail && cast is null) {
            throw new NotSupportedException($"Store does not implement {nameof(IExtendedUserStore<TUser>)}.");
        }
        return cast;
    }

    private IUserDeviceStore<TUser>? GetDeviceStore(bool throwOnFail = true) {
        var cast = Store as IUserDeviceStore<TUser>;
        if (throwOnFail && cast is null) {
            throw new NotSupportedException($"Store does not implement {nameof(IUserDeviceStore<TUser>)}.");
        }
        return cast;
    }
    private IUserPictureStore<TUser>? GetPictureStore(bool throwOnFail = true) {
        var cast = Store as IUserPictureStore<TUser>;
        if (throwOnFail && cast is null) {
            throw new NotSupportedException($"Store does not implement {nameof(IUserPictureStore<TUser>)}.");
        }
        return cast;
    }
    #endregion
}
