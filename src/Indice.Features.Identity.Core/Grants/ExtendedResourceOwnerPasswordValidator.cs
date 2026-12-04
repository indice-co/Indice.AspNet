using System.Security.Claims;
using System.Text;
#if NET9_0_OR_GREATER
using Duende.IdentityModel;
#else
using IdentityModel;
#endif
#if NET9_0_OR_GREATER
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Services;
using Duende.IdentityServer.Validation;
#else
using IdentityServer4.Models;
using IdentityServer4.Services;
using IdentityServer4.Validation;
#endif
using Indice.AspNetCore.Extensions;
using Indice.Features.Identity.Core.Data.Models;
using Indice.Features.Identity.Core.DeviceAuthentication.Configuration;
using Indice.Features.Identity.Core.Events;
using Indice.Features.Identity.Core.Extensions;
using Indice.Features.Identity.Core.Guards;
using Indice.Features.Identity.Core.ImpossibleTravel;
using Indice.Features.Identity.Core.Totp;
using Indice.Security;
using Indice.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Indice.Features.Identity.Core.Grants;

/// <summary>An extended implementation of <see cref="IResourceOwnerPasswordValidator"/> where multiple filters can be registered and validated.</summary>
/// <typeparam name="TUser">The type of the user.</typeparam>
/// <remarks>Creates a new instance of <see cref="ExtendedResourceOwnerPasswordValidator{TUser}"/>.</remarks>
/// <param name="filters">List of handlers for validating resource owner password credentials.</param>
/// <param name="userManager">Provides the APIs for managing user in a persistence store.</param>
/// <param name="logger">Represents a type used to perform logging.</param>
/// <param name="eventService">Interface for the event service.</param>
/// <param name="httpContextAccessor">Used to access the <see cref="HttpContext"/> through the <see cref="IHttpContextAccessor"/> interface and its default implementation <see cref="HttpContextAccessor"/>.</param>
/// <param name="actionRateLimiter">Limits the sign in attempts for user names that do not belong to a user. Optional, when not registered no limit is applied.</param>
/// <exception cref="ArgumentNullException"></exception>
public class ExtendedResourceOwnerPasswordValidator<TUser>(
    IEnumerable<IResourceOwnerPasswordValidationFilter<TUser>> filters,
    ExtendedUserManager<TUser> userManager,
    ILogger<ExtendedResourceOwnerPasswordValidator<TUser>> logger,
    IEventService eventService,
    IHttpContextAccessor httpContextAccessor,
    IActionRateLimiter? actionRateLimiter = null) : IResourceOwnerPasswordValidator where TUser : User
{
    private readonly ILogger<ExtendedResourceOwnerPasswordValidator<TUser>> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    private readonly IEventService _eventService = eventService ?? throw new ArgumentNullException(nameof(eventService));
    private readonly IEnumerable<IResourceOwnerPasswordValidationFilter<TUser>> _filters = filters ?? throw new ArgumentNullException(nameof(filters));
    private readonly ExtendedUserManager<TUser> _userManager = userManager ?? throw new ArgumentNullException(nameof(userManager));
    private readonly IHttpContextAccessor _httpContextAccessor = httpContextAccessor ?? throw new ArgumentNullException(nameof(httpContextAccessor));

    private readonly IDictionary<string, string> _errors = new Dictionary<string, string> {
        [ResourceOwnerPasswordErrorCodes.LockedOut] = "User is locked out.",
        [ResourceOwnerPasswordErrorCodes.NotAllowed] = "User is not allowed.",
        [ResourceOwnerPasswordErrorCodes.InvalidCredentials] = "User provided invalid credentials.",
        [ResourceOwnerPasswordErrorCodes.NotFound] = "User was not found.",
        [ResourceOwnerPasswordErrorCodes.Blocked] = "User is blocked.",
        [ResourceOwnerPasswordErrorCodes.Traveler] = "User's login is suspicious",
        [ResourceOwnerPasswordErrorCodes.NotMobileClient] = "Client is not a mobile device",
        [ResourceOwnerPasswordErrorCodes.MissingDeviceId] = "Device id is missing.",
        [ResourceOwnerPasswordErrorCodes.DeviceNotFound] = "Device was not found.",
        [ResourceOwnerPasswordErrorCodes.TemporaryPasswordExpired] = "User's temporary password has expired."
    };

    /// <inheritdoc />
    public async Task ValidateAsync(ResourceOwnerPasswordValidationContext context) {
        var user = await _userManager.FindByNameAsync(context.UserName);
        var extendedContext = new ResourceOwnerPasswordValidationFilterContext<TUser>(context, user);
        if (user is null) {
            // Shares the counter of the login page, so switching between the two does not add attempts.
            var limitReached = false;
            if (actionRateLimiter is not null && !string.IsNullOrWhiteSpace(context.UserName)) {
                limitReached = !await actionRateLimiter.CheckAndAdvanceAsync(null, ActionRateLimiterActionNames.ForIdentifier(ActionRateLimiterActionNames.Login, context.UserName),
                                   _httpContextAccessor.HttpContext?.RequestAborted ?? default);
            }
            context.Result = new GrantValidationResult(TokenRequestErrors.InvalidGrant, limitReached ? ResourceOwnerPasswordErrorCodes.LockedOut : ResourceOwnerPasswordErrorCodes.NotFound);
            LogError(context);
            await _eventService.RaiseAsync(new ExtendedUserLoginFailureEvent(
                context.UserName,
                "Password login failure.",
                clientId: context.Request.ClientId,
                clientName: context.Request.Client?.ClientName));
            return;
        }
        var deviceId = context.Request.Raw[RegistrationRequestParameters.DeviceId];
        if (!string.IsNullOrWhiteSpace(deviceId)) {
            var device = await _userManager.GetDeviceByIdAsync(user, deviceId);
            extendedContext.SetDevice(device!);
        }
        var isError = false;
        foreach (var filter in _filters.OrderBy(x => x.Order)) {
            await filter.ValidateAsync(extendedContext);
            // If any of the filter results in an error, then we should break out of the loop.
            if (extendedContext.Result.IsError) {
                isError = true;
                LogError(extendedContext);
                context.Result = extendedContext.Result;
                break;
            }
        }
        if (!isError) {
            context.Result = extendedContext.Result;
            await _eventService.RaiseAsync(new ExtendedUserLoginSuccessEvent(
                user.UserName!,
                user.Id,
                user.UserName!,
                clientId: context.Request.ClientId,
                clientName: context.Request.Client.ClientName,
                sessionId: await _httpContextAccessor.HttpContext!.GetOrCreateSessionId(SessionIdPrefixes.Password),
                authenticationMethods: [context.Result.Subject.Identity?.AuthenticationType!]
            ));
            await _userManager.SetLastSignInDateAsync(user, DateTimeOffset.UtcNow);
        } else {
            await _eventService.RaiseAsync(new ExtendedUserLoginFailureEvent(
                user.UserName!,
                "Password login failure.",
                clientId: context.Request.ClientId,
                clientName: context.Request.Client?.ClientName,
                subjectId: user.Id
            ));
        }
    }

    private void LogError(ResourceOwnerPasswordValidationContext context) =>
        _logger.LogInformation("Authentication failed for user: '{UserName}', reason: '{ErrorDescription}'",
            context.UserName,
            !string.IsNullOrWhiteSpace(context.Result?.ErrorDescription) && _errors.ContainsKey(context.Result.ErrorDescription)
                ? _errors[context.Result.ErrorDescription]
                : string.Empty
        );
}

/// <summary>Class describing the resource owner password validation context.</summary>
/// <typeparam name="TUser">The type of the user.</typeparam>
public class ResourceOwnerPasswordValidationFilterContext<TUser> : ResourceOwnerPasswordValidationContext where TUser : User
{
    private UserDevice? _userDevice;

    internal ResourceOwnerPasswordValidationFilterContext(ResourceOwnerPasswordValidationContext context, TUser? user) {
        Password = context.Password;
        Request = context.Request;
        Result = context.Result;
        User = user;
        UserName = context.UserName;
    }

    /// <summary>The user instance.</summary>
    public TUser? User { get; }
    /// <summary>The user device.</summary>
    public UserDevice? Device => _userDevice;
    internal bool Handled { get; set; }

    /// <summary>Sets the <see cref="Device"/> property.</summary>
    /// <param name="device">The user device.</param>
    internal void SetDevice(UserDevice device) => _userDevice = device;
}

/// <summary>Handles validation of resource owner password credentials.</summary>
/// <typeparam name="TUser">The type of the user.</typeparam>
public interface IResourceOwnerPasswordValidationFilter<TUser> where TUser : User
{
    /// <summary>The order used to run the filter.</summary>
    public int Order { get; }
    /// <summary>Validates the resource owner password credential.</summary>
    /// <param name="context">Class describing the resource owner password validation context.</param>
    Task ValidateAsync(ResourceOwnerPasswordValidationFilterContext<TUser> context);
}

/// <summary><see cref="IResourceOwnerPasswordValidator"/> that integrates with ASP.NET Identity and is specific to mobile clients.</summary>
/// <typeparam name="TUser">The type of the user.</typeparam>
/// <remarks>Creates a new instance of <see cref="DeviceResourceOwnerPasswordValidator{TUser}"/>.</remarks>
/// <param name="userManager">Provides the APIs for managing user in a persistence store.</param>
/// <exception cref="ArgumentNullException"></exception>
public sealed class DeviceResourceOwnerPasswordValidator<TUser>(ExtendedUserManager<TUser> userManager) : IResourceOwnerPasswordValidationFilter<TUser> where TUser : User
{
    private readonly ExtendedUserManager<TUser> _userManager = userManager ?? throw new ArgumentNullException(nameof(userManager));

    /// <inheritdoc />
    public int Order => 1;

    /// <inheritdoc />
    public async Task ValidateAsync(ResourceOwnerPasswordValidationFilterContext<TUser> context) {
        if (context.Device is null) {
            context.Result = context.Result;
            return;
        }
        if (context.Device.RequiresPassword) {
            await _userManager.SetDeviceRequiresPasswordAsync(context.User, context.Device, requiresPassword: false);
        }
        context.Device.LastSignInDate = DateTimeOffset.UtcNow;
        await _userManager.UpdateDeviceAsync(context.User, context.Device);
        context.Result = context.Result;
    }
}

/// <summary><see cref="IResourceOwnerPasswordValidator"/> that integrates with ASP.NET Identity.</summary>
/// <typeparam name="TUser">The type of the user.</typeparam>
/// <remarks>Creates a new instance of <see cref="IdentityResourceOwnerPasswordValidator{TUser}"/>.</remarks>
/// <param name="userManager">Provides the APIs for managing user in a persistence store.</param>
/// <param name="signInManager">Provides the APIs for user sign in.</param>
/// <param name="totpServiceFactory">Used to generate, send and verify time based one time passwords.</param>
/// <param name="identityMessageDescriber">Provides an extensibility point for altering localizing used inside the package.</param>
/// <param name="signInGuard">Abstracts the process of running various rules that determine whether a login attempt is suspicious or not.</param>
/// <param name="httpContextAccessor">Provides access to the current <see cref="HttpContext"/>, if one is available.</param>
public class IdentityResourceOwnerPasswordValidator<TUser>(
    ExtendedUserManager<TUser> userManager,
    ExtendedSignInManager<TUser> signInManager,
    TotpServiceFactory totpServiceFactory,
    IdentityMessageDescriber identityMessageDescriber,
    ISignInGuard<TUser> signInGuard,
    IHttpContextAccessor httpContextAccessor) : IResourceOwnerPasswordValidationFilter<TUser> where TUser : User
{
    private readonly ExtendedUserManager<TUser> _userManager = userManager ?? throw new ArgumentNullException(nameof(userManager));
    private readonly ExtendedSignInManager<TUser> _signInManager = signInManager ?? throw new ArgumentNullException(nameof(signInManager));
    private readonly TotpServiceFactory _totpServiceFactory = totpServiceFactory ?? throw new ArgumentNullException(nameof(totpServiceFactory));
    private readonly IdentityMessageDescriber _identityMessageDescriber = identityMessageDescriber ?? throw new ArgumentNullException(nameof(identityMessageDescriber));
    private readonly ISignInGuard<TUser> _signInGuard = signInGuard ?? throw new ArgumentNullException(nameof(signInGuard));
    private readonly IHttpContextAccessor _httpContextAccessor = httpContextAccessor;

    /// <inheritdoc />
    public int Order => 0;

    /// <inheritdoc />
    public async Task ValidateAsync(ResourceOwnerPasswordValidationFilterContext<TUser> context) {
        var result = await _signInManager.CheckPasswordSignInAsync(context.User!, context.Password, lockoutOnFailure: true);
        if (context.User!.Blocked) {
            context.Result = new GrantValidationResult(TokenRequestErrors.InvalidGrant, ResourceOwnerPasswordErrorCodes.Blocked);
            return;
        }
        if (result.IsNotAllowed) {
            context.Result = new GrantValidationResult(TokenRequestErrors.InvalidGrant, ResourceOwnerPasswordErrorCodes.NotAllowed);
            return;
        }
        if (result.IsLockedOut) {
            context.Result = new GrantValidationResult(TokenRequestErrors.InvalidGrant, ResourceOwnerPasswordErrorCodes.LockedOut);
            return;
        }
        if (result.IsTemporaryPasswordExpired()) {
            context.Result = new GrantValidationResult(TokenRequestErrors.InvalidGrant, ResourceOwnerPasswordErrorCodes.TemporaryPasswordExpired);
            return;
        }
        // TODO: A user with an expired or (unexpired) temporary password still gets a token with the requested scopes, so existing mobile clients 
        // can read password_expired from userinfo and run their change password flow with that token. APIs are expected to guard their resources.
        // Plan: when PasswordExpired is set, ignore the requested scopes and issue only those needed to change the password (openid + identity),
        // then require a new sign-in after the change. Refusing the grant outright breaks every password grant client without an escape route.
        var signInGuardResult = await _signInGuard.IsSuspiciousLogin(_signInManager.Context, context.User);
        if (signInGuardResult.Warning == SignInWarning.ImpossibleTravel) {
            if (_signInGuard.ImpossibleTravelDetector?.FlowType == ImpossibleTravelFlowType.DenyLogin) {
                context.Result = new GrantValidationResult(TokenRequestErrors.InvalidGrant, ResourceOwnerPasswordErrorCodes.Blocked);
                return;
            }
            // In this case, an otp has been sent, or an error has occurred.
            await SendOrValidateImpossibleTravelOtp(context);
            if (context.Handled) {
                return;
            }
        }
        if (!result.Succeeded) {
            context.Result = new GrantValidationResult(TokenRequestErrors.InvalidGrant, ResourceOwnerPasswordErrorCodes.InvalidCredentials);
            return;
        }
        // For Users with 2FA enabled AccessFailedCounter is only reset after successful sign in with the 2nd Factor.
        // We need to override the default logic for mobile login.
        if (context.User.AccessFailedCount > 0) {
            await _userManager.ResetAccessFailedCountAsync(context.User);
        }
        var subject = await _userManager.GetUserIdAsync(context.User);
        var ip = _httpContextAccessor.HttpContext!.GetClientIpAddress();
        var claims = new List<Claim>();
        if (ip is not null) {
            claims.Add(new Claim(BasicClaimTypes.IPAddress, ip.ToString()));
        }
        if (!string.IsNullOrWhiteSpace(context.Device?.DeviceId)) {
            claims.Add(new Claim(BasicClaimTypes.DeviceId, context.Device.DeviceId));
        }
        context.Result = new GrantValidationResult(subject, OidcConstants.AuthenticationMethods.Password, claims);
    }

    /// <summary></summary>
    /// <param name="context">Class describing the resource owner password validation context.</param>
    public virtual async Task SendOrValidateImpossibleTravelOtp(ResourceOwnerPasswordValidationFilterContext<TUser> context) {
        context.Handled = true;
        var rawRequest = context.Request.Raw;
        var requestId = rawRequest.Get("requestId") ?? Guid.NewGuid().ToString();
        var totpService = _totpServiceFactory.Create<User>();
        if (rawRequest.Get("grant_type") is not { } grantType ||
            rawRequest.Get("username") is not { } username ||
            rawRequest.Get("password") is not { } password ||
            rawRequest.Get("client_id") is not { } clientId ||
            rawRequest.Get("scope") is not { } scope
        ) {
            context.Result = new GrantValidationResult(TokenRequestErrors.InvalidGrant);
            return;
        }
        var purpose = new StringBuilder()
            .Append($"{grantType}:")
            .Append($"{username}:")
            .Append($"{password}:")
            .Append($"{clientId}:")
            .Append($"{rawRequest.Get("deviceId")}:")
            .Append($"{scope}:")
            .Append($"{requestId}");
        var otp = rawRequest.Get("otp");
        if (string.IsNullOrEmpty(otp)) {
            // User tried to log in, and impossible travel has been detected.
            var providedChannel = rawRequest.Get("channel");
            var channel = TotpDeliveryChannel.Sms;
            if (!string.IsNullOrWhiteSpace(providedChannel)) {
                if (Enum.TryParse<TotpDeliveryChannel>(providedChannel, ignoreCase: true, out var parsedChannel)) {
                    channel = parsedChannel;
                } else {
                    context.Result = new GrantValidationResult(TokenRequestErrors.InvalidGrant, "Invalid delivery channel.");
                    return;
                }
            }
            await totpService.SendAsync(totp =>
                totp.ToUser(context.User!)
                    .WithMessage(_identityMessageDescriber.ImpossibleTravelOtpMessage())
                    .UsingDeliveryChannel(channel)
                    .WithSubject(_identityMessageDescriber.ImpossibleTravelOtpSubject)
                    .WithPurpose(purpose.ToString())
            );
            context.Result = new GrantValidationResult(
                error: TokenRequestErrors.InvalidGrant,
                errorDescription: ResourceOwnerPasswordErrorCodes.Traveler,
                customResponse: new Dictionary<string, object> {{ "requestId", requestId }
            });
            return;
        }
        // User will verify the otp to invalidate the impossible travel.
        if (await totpService.VerifyAsync(context.User!, otp, purpose.ToString()) is { Success: false }) {
            context.Result = new GrantValidationResult(TokenRequestErrors.InvalidGrant, "OTP verification code could not be validated.");
            return;
        }
        // Return token to user.
        context.Result = new GrantValidationResult(context.User!.Id, CustomGrantTypes.Mfa);
    }
}

internal class ResourceOwnerPasswordErrorCodes
{
    // User specific error codes.
    public const string LockedOut = "104";
    public const string NotAllowed = "105";
    public const string InvalidCredentials = "106";
    public const string NotFound = "107";
    public const string Blocked = "108";
    public const string Traveler = "109";
    public const string TemporaryPasswordExpired = "110";
    // Client specific error codes.
    public const string NotMobileClient = "204";
    public const string MissingDeviceId = "205";
    public const string DeviceNotFound = "206";
}

/// <summary>Configuration options for resource owner password grant.</summary>
public class ResourceOwnerPasswordValidatorOptions
{
    /// <summary>Determines whether to include an id_token on resource owner password grant response. Defaults to <b>true</b>.</summary>
    public bool IncludeIdToken { get; set; } = true;
}