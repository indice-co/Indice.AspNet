using System.Security.Claims;
using Duende.IdentityModel;
#if NET9_0_OR_GREATER
using Duende.IdentityServer.Events;
using Duende.IdentityServer.Extensions;
using Duende.IdentityServer.Services;
using Duende.IdentityServer.Stores;
using Duende.IdentityServer.Stores.Serialization;
using Microsoft.AspNetCore.Mvc;
#else
using IdentityServer4.Events;
using IdentityServer4.Extensions;
using IdentityServer4.Services;
using IdentityServer4.Stores;
using IdentityServer4.Stores.Serialization;
#endif
using Indice.Events;
using Indice.Features.Identity.Core;
using Indice.Features.Identity.Core.Data;
using Indice.Features.Identity.Core.Data.Models;
using Indice.Features.Identity.Core.Events;
using Indice.Features.Identity.Core.Events.Models;

using Indice.Features.Identity.Server.ActivityLog;
using Indice.Features.Identity.Server.Devices.Models;
using Indice.Features.Identity.Server.Manager.Models;
using Indice.Features.Identity.Server.Options;
using Indice.Globalization;
using Indice.Types;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using System.Security.Cryptography;
using System.Text;
using Indice.Security;
using Indice.Features.Identity.Core.Guards;
using Indice.Services;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Routing;

namespace Indice.Features.Identity.Server.Manager;

internal static class UserHandlers
{
    internal static async Task<Results<Ok<ResultSet<UserInfo>>, ValidationProblem>> GetUsers(
        ExtendedIdentityDbContext<User, Role> dbContext,
        [AsParameters] ListOptions options,
        [AsParameters] UserListFilter filter,
        string[]? expandClaims
    ) {
        var query = dbContext.Users.AsNoTracking();
        if (filter != null) {
            query = query.Where(x => filter.ClaimType == null || x.Claims.Any(x => x.ClaimType == filter.ClaimType && x.ClaimValue == filter.ClaimValue));
            if (filter.Blocked is bool blocked) {
                query = query.Where(x => x.Blocked == blocked);
            }
            if (filter.LockedOut is bool lockedOut) {
                var now = DateTimeOffset.UtcNow;
                query = lockedOut
                    ? query.Where(x => x.LockoutEnabled && x.LockoutEnd != null && x.LockoutEnd >= now)
                    : query.Where(x => !x.LockoutEnabled || x.LockoutEnd == null || x.LockoutEnd < now);
            }
            if (filter.EmailConfirmed is bool emailConfirmed) {
                query = query.Where(x => x.EmailConfirmed == emailConfirmed);
            }
            if (filter.PhoneNumberConfirmed is bool phoneNumberConfirmed) {
                query = query.Where(x => x.PhoneNumberConfirmed == phoneNumberConfirmed);
            }
            if (filter.TwoFactorEnabled is bool twoFactorEnabled) {
                query = query.Where(x => x.TwoFactorEnabled == twoFactorEnabled);
            }
            if (filter.Admin is bool admin) {
                query = query.Where(x => x.Admin == admin);
            }
            if (filter.PasswordExpired is bool passwordExpired) {
                var now = DateTimeOffset.UtcNow;
                query = passwordExpired
                    ? query.Where(x => x.PasswordExpired || x.PasswordExpirationDate < now)
                    : query.Where(x => !x.PasswordExpired && (x.PasswordExpirationDate == null || x.PasswordExpirationDate >= now));
            }
            if (filter.SignedIn is bool signedIn) {
                query = signedIn
                    ? query.Where(x => x.LastSignInDate != null)
                    : query.Where(x => x.LastSignInDate == null);
            }
        }
        // https://docs.microsoft.com/en-us/ef/core/querying/complex-query-operators
        var usersQuery =
            from user in query
            join fnl in dbContext.UserClaims
                on new { user.Id, ClaimType = JwtClaimTypes.GivenName }
                equals new { Id = fnl.UserId, fnl.ClaimType } into fnLeft
            from fn in fnLeft.DefaultIfEmpty()
            join lnl in dbContext.UserClaims
                on new { user.Id, ClaimType = JwtClaimTypes.FamilyName }
                equals new { Id = lnl.UserId, lnl.ClaimType } into lnLeft
            from ln in lnLeft.DefaultIfEmpty()
            select new UserInfo {
                Id = user.Id,
                FirstName = fn.ClaimValue,
                LastName = ln.ClaimValue,
                Email = user.Email,
                EmailConfirmed = user.EmailConfirmed,
                PhoneNumber = user.PhoneNumber,
                PhoneNumberConfirmed = user.PhoneNumberConfirmed,
                UserName = user.UserName,
                CreateDate = user.CreateDate,
                LockoutEnabled = user.LockoutEnabled,
                LockoutEnd = user.LockoutEnd,
                TwoFactorEnabled = user.TwoFactorEnabled,
                TwoFactorPolicy = user.TwoFactorPolicy,
                Blocked = user.Blocked,
                PasswordExpirationPolicy = user.PasswordExpirationPolicy,
                IsAdmin = user.Admin,
                AccessFailedCount = user.AccessFailedCount,
                LastSignInDate = user.LastSignInDate,
                PasswordExpirationDate = user.PasswordExpirationDate,
                PasswordIsTemporary = user.PasswordIsTemporary,
                PasswordExpired = user.PasswordExpired,
                HasPassword = user.PasswordHash != null,
                LastPasswordChangeDate = user.LastPasswordChangeDate
            };
        if (expandClaims?.Length > 4) {
            return TypedResults.ValidationProblem(ValidationErrors.AddError(nameof(expandClaims), "Cannot expand more than three claim types"));
        }
        foreach (var claimType in expandClaims ?? []) {
            if (string.IsNullOrWhiteSpace(claimType)) {
                continue;
            }
            usersQuery =
                from user in usersQuery
                join ctl in dbContext.UserClaims
                on new { user.Id, ClaimType = claimType }
                equals new { Id = ctl.UserId, ctl.ClaimType } into ctLeft
                from ct in ctLeft.DefaultIfEmpty()
                select new UserInfo {
                    Id = user.Id,
                    FirstName = user.FirstName,
                    LastName = user.LastName,
                    Email = user.Email,
                    EmailConfirmed = user.EmailConfirmed,
                    PhoneNumber = user.PhoneNumber,
                    PhoneNumberConfirmed = user.PhoneNumberConfirmed,
                    UserName = user.UserName,
                    CreateDate = user.CreateDate,
                    LockoutEnabled = user.LockoutEnabled,
                    LockoutEnd = user.LockoutEnd,
                    TwoFactorEnabled = user.TwoFactorEnabled,
                    TwoFactorPolicy = user.TwoFactorPolicy,
                    Blocked = user.Blocked,
                    PasswordExpirationPolicy = user.PasswordExpirationPolicy,
                    IsAdmin = user.IsAdmin,
                    AccessFailedCount = user.AccessFailedCount,
                    LastSignInDate = user.LastSignInDate,
                    PasswordExpirationDate = user.PasswordExpirationDate,
                    PasswordIsTemporary = user.PasswordIsTemporary,
                    PasswordExpired = user.PasswordExpired,
                    HasPassword = user.HasPassword,
                    LastPasswordChangeDate = user.LastPasswordChangeDate,
                    Claims = UserInfo.MergeClaims(user.Claims, claimType, ct.ClaimValue)
                };
        }

        if (options?.Search?.Length > 2) {
            var userSearchFilterExpression = await IdentityDbContextOptions.UserSearchFilter(dbContext, options.Search);
            usersQuery = usersQuery.Where(userSearchFilterExpression);
        }
        if (filter?.UserId?.Any() == true) {
            usersQuery = usersQuery.Where(x => filter.UserId.Contains(x.Id));
        }
        return TypedResults.Ok(await usersQuery.ToResultSetAsync(options!));
    }

    internal static async Task<Results<Ok<SingleUserInfo>, NotFound>> GetUser(
        ExtendedIdentityDbContext<User, Role> dbContext,
        ExtendedConfigurationDbContext configurationDbContext,
        string userId
    ) {
        var foundUser = await (
            from user in dbContext.Users.AsNoTracking()
            where user.Id == userId
            select new SingleUserInfo {
                Id = userId,
                CreateDate = user.CreateDate,
                Email = user.Email,
                EmailConfirmed = user.EmailConfirmed,
                LockoutEnabled = user.LockoutEnabled,
                LockoutEnd = user.LockoutEnabled ? (user.LockoutEnd > DateTimeOffset.UtcNow ? user.LockoutEnd : null) : null,
                PhoneNumber = user.PhoneNumber,
                PhoneNumberConfirmed = user.PhoneNumberConfirmed,
                TwoFactorEnabled = user.TwoFactorEnabled,
                TwoFactorPolicy = user.TwoFactorPolicy,
                UserName = user.UserName,
                Blocked = user.Blocked,
                PasswordExpirationPolicy = user.PasswordExpirationPolicy,
                IsAdmin = user.Admin,
                AccessFailedCount = user.AccessFailedCount,
                LastSignInDate = user.LastSignInDate,
                PasswordExpirationDate = user.PasswordExpirationDate,
                PasswordIsTemporary = user.PasswordIsTemporary,
                PasswordExpired = user.PasswordExpired,
                HasPassword = user.PasswordHash != null,
                LastPasswordChangeDate = user.LastPasswordChangeDate,
                Claims = user.Claims.Select(claim => new ClaimInfo {
                    Id = claim.Id,
                    Type = claim.ClaimType,
                    Value = claim.ClaimValue
                })
                .ToList(),
                Roles = dbContext.UserRoles.Where(role => role.UserId == userId).Join(
                    dbContext.Roles,
                    userRole => userRole.RoleId,
                    role => role.Id,
                    (userRole, role) => role.Name
                )
                .Cast<string>().ToList()
            }
        )
        .SingleOrDefaultAsync();
        if (foundUser is null) {
            return TypedResults.NotFound();
        }
        var userClaimIds = foundUser.Claims.Select(claim => claim.Type).Cast<string>().ToList();
        if (userClaimIds.Any()) {
            var claimTypes = await configurationDbContext.ClaimTypes.Where(claim => userClaimIds.Contains(claim.Name)).ToListAsync();
            foreach (var claim in foundUser.Claims) {
                var claimType = claimTypes.FirstOrDefault(x => x.Name == claim.Type);
                if (claimType != null) {
                    claim.DisplayName = claimType.DisplayName;
                }
            }
        }
        return TypedResults.Ok(foundUser);
    }

    internal static async Task<Results<CreatedAtRoute<SingleUserInfo>, ValidationProblem>> CreateUser(
        ExtendedUserManager<User> userManager,
        ExtendedIdentityDbContext<User, Role> identityDbContext,
        CreateUserRequest request
    ) {
        var user = new User {
            CreateDate = DateTime.UtcNow,
            Email = request.Email,
            EmailConfirmed = request.EmailConfirmed ?? false,
            Id = $"{Guid.NewGuid()}",
            PasswordExpirationPolicy = request.PasswordExpirationPolicy,
            PhoneNumber = request.PhoneNumber,
            PhoneNumberConfirmed = request.PhoneNumberConfirmed ?? false,
            TwoFactorEnabled = request.TwoFactorEnabled ?? false,
            TwoFactorPolicy = request.TwoFactorPolicy,
            UserName = request.UserName,
        };
        IdentityResult? result = null;
        var allRoles = new List<Role>();
        if (request.Roles?.Count > 0) {
            // check role existance.
            allRoles = await identityDbContext.Roles.ToListAsync();
            var unknownRoles = request.Roles.Except(allRoles.Select(x => x.Name), StringComparer.OrdinalIgnoreCase).ToList();
            if (unknownRoles.Count > 0) {
                return TypedResults.ValidationProblem(ValidationErrors.Create().AddError("roles", $"Invalid role(s) names: {string.Join(", ", unknownRoles.Select(x => $"'{x}'"))}"));
            }
            // add roles to user before sending down to user manager.
            // avoid multiple roundtript to db this way.
            allRoles.FindAll(r => request.Roles.Contains(r.NormalizedName, StringComparer.OrdinalIgnoreCase))
                    .ForEach(r => user.Roles.Add(new() { UserId = user.Id, RoleId = r.Id }));
        }

        // handle claims addition
        var claims = request.Claims?.Count > 0 ? request.Claims.Where(x => x.Type != BasicClaimTypes.GivenName &&
                                                                           x.Type != BasicClaimTypes.FamilyName)
                                                               .Select(x => new Claim(x.Type!, x.Value!))
                                                               .ToList() : [];
        if (!string.IsNullOrEmpty(request.FirstName)) {
            claims.Add(new Claim(BasicClaimTypes.GivenName, request.FirstName));
        }
        if (!string.IsNullOrEmpty(request.LastName)) {
            claims.Add(new Claim(BasicClaimTypes.FamilyName, request.LastName));
        }
        if (claims.Any()) {
            claims.ForEach(c => user.Claims.Add(new() { ClaimType = c.Type, ClaimValue = c.Value, UserId = user.Id }));
        }

        var hasPassword = !string.IsNullOrEmpty(request.Password);
        if (!hasPassword && request.PasswordValidUntil.HasValue) {
            return TypedResults.ValidationProblem(ValidationErrors.AddError(nameof(request.PasswordValidUntil), "A valid until date can only be given together with a password."));
        }
        if (!hasPassword) {
            result = await userManager.CreateAsync(user);
        } else {
            var temporaryPassword = request.ChangePasswordAfterFirstSignIn == true || userManager.RequirePasswordChangeAfterAdminSet;
            result = await userManager.CreateAsync(user, request.Password!, validatePassword: !request.BypassPasswordValidation.GetValueOrDefault(), temporaryPassword, request.PasswordValidUntil);
        }
        if (!result.Succeeded) {
            return TypedResults.ValidationProblem(result.Errors.ToDictionary());
        }
        if (!hasPassword && request.ChangePasswordAfterFirstSignIn == true) {
            await userManager.SetPasswordExpiredAsync(user, true);
        }
        var response = user.ToSingleUserInfo();
        if (request.Roles?.Count > 0) {
            response.Roles = allRoles.FindAll(r => request.Roles.Contains(r.NormalizedName, StringComparer.OrdinalIgnoreCase)).Select(x => x.Name!).ToList();
        }
        return TypedResults.CreatedAtRoute(response, nameof(GetUser), new { userId = user.Id });
    }

    internal static async Task<Results<Ok<SingleUserInfo>, NotFound, ValidationProblem>> UpdateUser(
        ExtendedIdentityDbContext<User, Role> dbContext,
        ExtendedUserManager<User> userManager,
        string userId,
        UpdateUserRequest request
    ) {
        var user = await dbContext.Users.Include(x => x.Claims).SingleOrDefaultAsync(x => x.Id == userId);
        if (user == null) {
            return TypedResults.NotFound();
        }
        var previousUser = UserEventContext.InitializeFromUser(user);

        if (userManager.EmailAsUserName && !request.BypassEmailAsUserNamePolicy && request.UserName != request.Email) {
            var errors = ValidationErrors.AddError(nameof(request.UserName), "EmailAsUserName policy is applied to the identity system. Email and UserName properties should have the same value. User is not updated.");
            return TypedResults.ValidationProblem(errors);
        }
        var trimmedPhoneNumber = request.PhoneNumber?.Trim();
        if (!PhoneNumber.TryParse(trimmedPhoneNumber ?? string.Empty, out var phoneNumber) && !string.IsNullOrWhiteSpace(trimmedPhoneNumber)) {
            var errors = ValidationErrors.AddError(nameof(request.PhoneNumber), "The provided phone number is not valid.");
            return TypedResults.ValidationProblem(errors);
        }
        if (string.IsNullOrWhiteSpace(trimmedPhoneNumber) && request.PhoneNumberConfirmed) {
            var errors = ValidationErrors.AddError(nameof(request.PhoneNumberConfirmed), "The phone number cannot be confirmed as it is not a valid phone number.");
            return TypedResults.ValidationProblem(errors);
        }
        user.UserName = request.UserName?.Trim();
        user.Email = request.Email?.Trim();
        user.PhoneNumber = trimmedPhoneNumber switch {
            { Length: > 0 } => phoneNumber.ToString(),
            _ => null
        };
        user.TwoFactorEnabled = request.TwoFactorEnabled;
        user.TwoFactorPolicy = request.TwoFactorPolicy;
        user.PasswordExpirationPolicy = request.PasswordExpirationPolicy;
        user.Admin = request.IsAdmin;
        user.EmailConfirmed = request.EmailConfirmed;
        user.PhoneNumberConfirmed = request.PhoneNumberConfirmed;
        foreach (var requiredClaim in request.Claims ?? Enumerable.Empty<BasicClaimInfo>()) {
            var claim = user.Claims.SingleOrDefault(x => x.ClaimType == requiredClaim.Type);
            if (claim != null) {
                claim.ClaimValue = requiredClaim.Value;
            } else {
                user.Claims.Add(new IdentityUserClaim<string> {
                    UserId = userId,
                    ClaimType = requiredClaim.Type,
                    ClaimValue = requiredClaim.Value
                });
            }
        }

        var userUpdateOptions = new ExtendedUserManager<User>.UserUpdateOptions(user, request.BypassEmailAsUserNamePolicy, previousUser);
        var identityResult = await userManager.UpdateAsync(userUpdateOptions);
        if (!identityResult.Succeeded) {
            return TypedResults.ValidationProblem(identityResult.Errors.ToDictionary());
        }
        var roles = await dbContext.UserRoles.AsNoTracking().Where(x => x.UserId == userId).Join(
            dbContext.Roles,
            userRole => userRole.RoleId,
            role => role.Id,
            (userRole, role) => role.Name
        )
        .ToListAsync();
        return TypedResults.Ok(new SingleUserInfo {
            Id = userId,
            CreateDate = user.CreateDate,
            LastSignInDate = user.LastSignInDate,
            Email = user.Email,
            EmailConfirmed = user.EmailConfirmed,
            LockoutEnabled = user.LockoutEnabled,
            LockoutEnd = user.LockoutEnd,
            PhoneNumber = user.PhoneNumber,
            PhoneNumberConfirmed = user.PhoneNumberConfirmed,
            TwoFactorEnabled = user.TwoFactorEnabled,
            TwoFactorPolicy = user.TwoFactorPolicy,
            AccessFailedCount = user.AccessFailedCount,
            PasswordExpirationDate = user.PasswordExpirationDate,
            PasswordExpirationPolicy = user.PasswordExpirationPolicy,
            PasswordIsTemporary = user.PasswordIsTemporary,
            PasswordExpired = user.PasswordExpired,
            HasPassword = user.PasswordHash != null,
            LastPasswordChangeDate = user.LastPasswordChangeDate,
            UserName = user.UserName,
            Blocked = user.Blocked,
            IsAdmin = user.Admin,
            Claims = user.Claims.Select(x => new ClaimInfo {
                Id = x.Id,
                Type = x.ClaimType,
                Value = x.ClaimValue
            })
            .ToList(),
            Roles = roles.Cast<string>().ToList(),
        });
    }

    internal static async Task<Results<NoContent, NotFound, ValidationProblem>> DeleteUser(
        ExtendedIdentityDbContext<User, Role> dbContext,
        ExtendedUserManager<User> userManager,
        string userId
    ) {
        var user = await dbContext.Users.SingleOrDefaultAsync(x => x.Id == userId);
        if (user == null) {
            return TypedResults.NotFound();
        }
        await userManager.DeleteAsync(user);
        return TypedResults.NoContent();
    }

    internal static async Task<Results<NoContent, NotFound, ValidationProblem>> ResendConfirmationEmail(
        ExtendedIdentityDbContext<User, Role> dbContext,
        ExtendedUserManager<User> userManager,
        HttpContext httpContext,
        LinkGenerator linkGenerator,
        IPlatformEventService eventService,
        IOptions<ExtendedEndpointOptions> endpointOptions,
        IEmailService emailService,
        string userId
    ) {
        var user = await dbContext.Users.Include(x => x.Claims).SingleOrDefaultAsync(x => x.Id == userId);
        if (user == null) {
            return TypedResults.NotFound();
        }
        if (await userManager.IsEmailConfirmedAsync(user)) {
            var errors = ValidationErrors.AddError(string.Empty, "User's email is already confirmed.");
            return TypedResults.ValidationProblem(errors, detail: errors.Detail());
        }
        var token = await userManager.GenerateEmailConfirmationTokenAsync(user);
        await emailService.SendAsync(message => {
            var builder = message
                .To(user.Email!)
                .WithSubject(userManager.MessageDescriber.UpdateEmailMessageSubject);
            if (!string.IsNullOrWhiteSpace(endpointOptions.Value.Email.UpdateEmailTemplate)) {
                var data = new EmailChangeEmailModel {
                    DisplayName = user.UserName,
                    Subject = userManager.MessageDescriber.UpdateEmailMessageSubject,
                    Token = token,
                    Url = linkGenerator.GetUriByPage(httpContext, "/ConfirmEmail", values: new { userId = user.Id, token, email = user.Email}),
                    User = user
                };
                builder.UsingTemplate(endpointOptions.Value.Email.UpdateEmailTemplate)
                       .WithData(data);
            } else {
                builder.WithBody(userManager.MessageDescriber.UpdateEmailMessageBody(user, token, null));
            }
        });
        await eventService.Publish(new UserRequestForEmailConfirmationEvent(UserEventContext.InitializeFromUser(user), token));
        return TypedResults.NoContent();
    }

    internal static async Task<Results<NoContent, NotFound, ValidationProblem>> AddUserRole(
        ExtendedUserManager<User> userManager,
        RoleManager<Role> roleManager,
        ClaimsPrincipal currentUser,
        IPersistedGrantService persistedGrantService,
        string userId,
        string roleId
    ) {
        var user = await userManager.FindByIdAsync(userId);
        if (user == null) {
            return TypedResults.NotFound();
        }
        var role = await roleManager.FindByIdAsync(roleId);
        if (role == null) {
            return TypedResults.NotFound();
        }
        if (await userManager.IsInRoleAsync(user, role.Name!)) {
            var errors = ValidationErrors.AddError(nameof(roleId), $"User {user.Email} is already a member of role {role.Name}.");
            return TypedResults.ValidationProblem(errors, detail: errors.Detail());
        }
        var result = await userManager.AddToRoleAsync(user, role.Name!);
        if (!result.Succeeded) {
            return TypedResults.ValidationProblem(result.Errors.ToDictionary());
        }
        if (role.IsManagementRole()) {
            var clientId = currentUser.FindFirst(BasicClaimTypes.ClientId);
            await persistedGrantService.RemoveAllGrantsAsync(userId, clientId?.Value);
        }
        return TypedResults.NoContent();
    }

    internal static async Task<Results<NoContent, NotFound, ValidationProblem>> DeleteUserRole(
        ExtendedUserManager<User> userManager,
        RoleManager<Role> roleManager,
        IPersistedGrantService persistedGrantService,
        string userId,
        string roleId
    ) {
        var user = await userManager.FindByIdAsync(userId);
        if (user == null) {
            return TypedResults.NotFound();
        }
        var role = await roleManager.FindByIdAsync(roleId);
        if (role == null) {
            return TypedResults.NotFound();
        }
        if (!await userManager.IsInRoleAsync(user, role.Name!)) {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> {
                { $"{nameof(roleId)}", new[] { $"User {user.Email} is not a member of role {role.Name}." } }
            });
        }
        var result = await userManager.RemoveFromRoleAsync(user, role.Name!);
        if (!result.Succeeded) {
            return TypedResults.ValidationProblem(result.Errors.ToDictionary());
        }
        if (role.IsManagementRole()) {
            await persistedGrantService.RemoveAllGrantsAsync(userId);
        }
        return TypedResults.NoContent();
    }

    internal static async Task<Results<Ok<BasicClaimInfo>, NotFound>> GetUserClaim(
        ExtendedIdentityDbContext<User, Role> dbContext,
        string userId,
        int claimId
    ) {
        var claim = await dbContext.UserClaims.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == userId && x.Id == claimId);
        if (claim == null) {
            return TypedResults.NotFound();
        }
        return TypedResults.Ok(new BasicClaimInfo {
            Type = claim.ClaimType,
            Value = claim.ClaimValue
        });
    }

    internal static async Task<Results<CreatedAtRoute<ClaimInfo>, NotFound>> AddUserClaim(
        ExtendedIdentityDbContext<User, Role> dbContext,
        IPlatformEventService platformEvents,
        string userId,
        CreateClaimRequest request
    ) {
        var user = await dbContext.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == userId);
        if (user == null) {
            return TypedResults.NotFound();
        }
        var claimToAdd = new IdentityUserClaim<string> {
            UserId = userId,
            ClaimType = request.Type,
            ClaimValue = request.Value
        };
        dbContext.UserClaims.Add(claimToAdd);
        await dbContext.SaveChangesAsync();
        await platformEvents.Publish(new UserClaimAddedEvent(userId));
        return TypedResults.CreatedAtRoute(new ClaimInfo {
            Id = claimToAdd.Id,
            Type = claimToAdd.ClaimType,
            Value = claimToAdd.ClaimValue
        }, nameof(GetUserClaim), new { userId, claimId = claimToAdd.Id });
    }

    internal static async Task<Results<Ok<ClaimInfo>, NotFound>> UpdateUserClaim(
        ExtendedIdentityDbContext<User, Role> dbContext,
        IPlatformEventService platformEvents,
        string userId,
        int claimId,
        UpdateUserClaimRequest request
    ) {
        var userClaim = await dbContext.UserClaims.SingleOrDefaultAsync(x => x.UserId == userId && x.Id == claimId);
        if (userClaim == null) {
            return TypedResults.NotFound();
        }
        userClaim.ClaimValue = request.ClaimValue;
        await dbContext.SaveChangesAsync();
        await platformEvents.Publish(new UserClaimUpdatedEvent(userId));
        return TypedResults.Ok(new ClaimInfo {
            Id = userClaim.Id,
            Type = userClaim.ClaimType,
            Value = request.ClaimValue
        });
    }

    internal static async Task<Results<NoContent, NotFound>> DeleteUserClaim(
        ExtendedIdentityDbContext<User, Role> dbContext,
        IPlatformEventService platformEvents,
        int claimId,
        string userId
    ) {
        var userClaim = await dbContext.UserClaims.SingleOrDefaultAsync(x => x.UserId == userId && x.Id == claimId);
        if (userClaim == null) {
            return TypedResults.NotFound();
        }
        dbContext.Remove(userClaim);
        await dbContext.SaveChangesAsync();
        await platformEvents.Publish(new UserClaimDeletedEvent(userId));
        return TypedResults.NoContent();
    }

    internal static async Task<Ok<ResultSet<UserClientInfo>>> GetUserApplications(
        IPersistedGrantService persistedGrantService,
        IPersistedGrantStore grants,
        IPersistentGrantSerializer serializer,
        IClientStore clientStore,
        string userId
    ) {
        var userClients = await grants.GetAllGroupedByClientAsync(serializer, userId);
        foreach (var grantGroup in userClients) {
            var client = await clientStore.FindClientByIdAsync(grantGroup.ClientId!);
            if (client != null) {
                grantGroup.ClientId = client.ClientId;
                grantGroup.ClientName = client.ClientName;
                grantGroup.ClientUri = client.ClientUri;
                grantGroup.Description = client.Description;
                grantGroup.LogoUri = client.LogoUri;
            }
        }
        return TypedResults.Ok(userClients.ToResultSet());
    }

    internal static async Task<Results<NoContent, NotFound>> RevokeUserApplicationAccess(
        ExtendedUserManager<User> userManager,
        IPersistedGrantService grants,
        IEventService events,
        IPlatformEventService platformEvents,
        string userId,
        string clientId) {
        await grants.RemoveAllGrantsAsync(userId, clientId);
        await events.RaiseAsync(new GrantsRevokedEvent(userId, clientId));
        await platformEvents.Publish(new UserApplicationAccessRevokedEvent(userId, clientId));
        return TypedResults.NoContent();
    }

    internal static async Task<Results<NoContent, NotFound>> RevokeAllUserApplicationAccess(
        ExtendedUserManager<User> userManager,
        IPersistedGrantService grants,
        IEventService events,
        IPlatformEventService platformEvents,
        string userId) {
        await grants.RemoveAllGrantsAsync(userId);
        await events.RaiseAsync(new GrantsRevokedEvent(userId, null));
        await platformEvents.Publish(new UserAllApplicationAccessRevokedEvent(userId));
        return TypedResults.NoContent();
    }

    internal static async Task<Ok<ResultSet<DeviceInfo>>> GetUserDevices(
        ExtendedUserManager<User> userManager,
        string userId
    ) {
        var user = await userManager.FindByIdAsync(userId);
        if (user == null) {
            return TypedResults.Ok(new ResultSet<DeviceInfo>());
        }
        var devices = await userManager.GetDevicesAsync(user);
        var response = devices.Select(device => new DeviceInfo {
            ClientType = device.ClientType,
            Data = device.Data,
            DateCreated = device.DateCreated,
            DeviceId = device.DeviceId,
            IsPushNotificationsEnabled = device.IsPushNotificationsEnabled,
            IsTrusted = device.IsTrusted,
            LastSignInDate = device.LastSignInDate,
            Model = device.Model,
            Name = device.Name,
            UserAgentFamily = device.UserAgentFamily,
            OsVersion = device.OsVersion,
            Platform = device.Platform,
            SupportsFingerprintLogin = device.SupportsFingerprintLogin,
            SupportsPinLogin = device.SupportsPinLogin,
            PublicKeyId = device.PublicKeyId
        })
        .ToResultSet();
        return TypedResults.Ok(response);
    }

    internal static async Task<Results<NoContent, NotFound>> DeleteUserDevice(
        ExtendedUserManager<User> userManager,
        string userId,
        string deviceId
    ) {
        var user = await userManager.FindByIdAsync(userId);
        if (user == null) {
            return TypedResults.NotFound();
        }
        var device = await userManager.GetDeviceByIdAsync(user, deviceId);
        if (device == null) {
            return TypedResults.NotFound();
        }
        await userManager.RemoveDeviceAsync(user, device);
        return TypedResults.NoContent();
    }

    internal static async Task<Ok<ResultSet<UserLoginProviderInfo>>> GetUserExternalLogins(
        ExtendedUserManager<User> userManager,
        string userId
    ) {
        var user = await userManager.FindByIdAsync(userId);
        if (user == null) {
            return TypedResults.Ok(new ResultSet<UserLoginProviderInfo>());
        }
        var externalLogins = await userManager.GetLoginsAsync(user);
        var response = externalLogins.Select(x => new UserLoginProviderInfo {
            Key = x.ProviderKey,
            Name = x.LoginProvider,
            DisplayName = !string.IsNullOrWhiteSpace(x.ProviderDisplayName) ? x.ProviderDisplayName : x.LoginProvider
        }).ToResultSet();
        return TypedResults.Ok(response);
    }

    internal static async Task<Results<NoContent, NotFound, ValidationProblem>> DeleteUserExternalLogin(
        ExtendedUserManager<User> userManager,
        string userId,
        string provider,
        string providerKey
    ) {
        var user = await userManager.FindByIdAsync(userId);
        if (user == null) {
            return TypedResults.NotFound();
        }
        var externalLogins = await userManager.GetLoginsAsync(user);
        var externalLogin = externalLogins.SingleOrDefault(x => x.LoginProvider == provider && x.ProviderKey == providerKey);
        if (externalLogin == null) {
            return TypedResults.NotFound();
        }
        var result = await userManager.RemoveLoginAsync(user, externalLogin.LoginProvider, externalLogin.ProviderKey);
        if (!result.Succeeded) {
            return TypedResults.ValidationProblem(result.Errors.ToDictionary());
        }
        return TypedResults.NoContent();
    }

    internal static async Task<Ok<ResultSet<ServerSideSessionInfo>>> GetUserSessions(
#if NET9_0_OR_GREATER
        [FromServices]IServerSideSessionStore? sessionStore,
#endif
        string userId,
        CancellationToken cancellationToken) {
#if !NET9_0_OR_GREATER
        return TypedResults.Ok(new ResultSet<ServerSideSessionInfo>());
#else
        if (string.IsNullOrWhiteSpace(userId) || sessionStore is null) {
            return TypedResults.Ok(new ResultSet<ServerSideSessionInfo>());
        }
        var sessions = await sessionStore.GetSessionsAsync(new SessionFilter { SubjectId = userId }, cancellationToken);
        return TypedResults.Ok(sessions.Select(x => new ServerSideSessionInfo {
            Key = x.Key,
            SessionId = x.SessionId,
            SubjectId = x.SubjectId,
            Scheme = x.Scheme,
            DisplayName = x.DisplayName,
            Created = x.Created,
            Renewed = x.Renewed,
            Expires = x.Expires,
            Ticket = x.Ticket
        }).ToResultSet());
#endif
    }

    internal static async Task<Results<NoContent, NotFound, ValidationProblem>> RemoveUserSession(
#if NET9_0_OR_GREATER
        [FromServices]ISessionManagementService? sessionManagement,
        [FromServices]ExtendedUserManager<User> userManager,
#endif
        string userId,
        string sessionId,
        CancellationToken cancellationToken) {
#if !NET9_0_OR_GREATER
        return TypedResults.ValidationProblem(ValidationErrors.Create(), detail: "Not supported");
#else
        if (sessionManagement is null) {
            return TypedResults.ValidationProblem(ValidationErrors.Create(), detail: "Not supported");
        }
        var user = await userManager.FindByIdAsync(userId);
        if (user == null) {
            return TypedResults.NotFound();
        }
        await sessionManagement.RemoveSessionsAsync(new RemoveSessionsContext {
            SessionId = sessionId,
            SubjectId = userId
        }, cancellationToken);
        return TypedResults.NoContent();
#endif
    }

    internal static async Task<Results<NoContent, NotFound, ValidationProblem>> SetUserBlock(
        ExtendedUserManager<User> userManager,
        IPersistedGrantService persistedGrantService,
        string userId,
        SetUserBlockRequest request
    ) {
        var user = await userManager.FindByIdAsync(userId);
        if (user == null) {
            return TypedResults.NotFound();
        }
        var result = await userManager.SetBlockedAsync(user, request.Blocked);
        if (!result.Succeeded) {
            return TypedResults.ValidationProblem(result.Errors.ToDictionary());
        }
        if (request.Blocked) {
            // When blocking a user we need to make sure we also revoke all of his tokens.
            await persistedGrantService.RemoveAllGrantsAsync(userId);
        }
        return TypedResults.NoContent();
    }

    internal static async Task<Results<NoContent, NotFound, ValidationProblem>> UnlockUser(
        ExtendedUserManager<User> userManager,
        string userId
    ) {
        var user = await userManager.FindByIdAsync(userId);
        if (user == null) {
            return TypedResults.NotFound();
        }
        var result = await userManager.SetLockoutEndDateAsync(user, null);
        if (!result.Succeeded) {
            return TypedResults.ValidationProblem(result.Errors.ToDictionary());
        }
        result = await userManager.ResetAccessFailedCountAsync(user);
        if (!result.Succeeded) {
            return TypedResults.ValidationProblem(result.Errors.ToDictionary());
        }
        return TypedResults.NoContent();
    }

    internal static async Task<Results<NoContent, NotFound, ValidationProblem>> SetPassword(
        ExtendedUserManager<User> userManager,
        string userId,
        SetPasswordRequest request
    ) {
        var user = await userManager.FindByIdAsync(userId);
        if (user == null) {
            return TypedResults.NotFound();
        }
        var temporaryPassword = request.ChangePasswordAfterFirstSignIn == true || userManager.RequirePasswordChangeAfterAdminSet;
        var result = await userManager.ResetPasswordAsync(user, request.Password!, validatePassword: !request.BypassPasswordValidation.GetValueOrDefault(), suppressNotification: request.SuppressNotification.GetValueOrDefault(), selfServicePasswordReset: false, temporaryPassword: temporaryPassword, temporaryPasswordValidUntil: request.PasswordValidUntil);
        if (!result.Succeeded) {
            return TypedResults.ValidationProblem(result.Errors.ToDictionary());
        }
        return TypedResults.NoContent();
    }

    internal static async Task<Results<NoContent, NotFound, ValidationProblem>> SendPasswordResetEmail(
        ExtendedUserManager<User> userManager,
        IOptions<ExtendedEndpointOptions> endpointOptions,
        [Microsoft.AspNetCore.Mvc.FromServices] IEmailService emailService,
        LinkGenerator linkGenerator,
        HttpContext httpContext,
        IPlatformEventService eventService,
        string userId,
        SendPasswordResetEmailRequest? request
    ) {
        var user = await userManager.FindByIdAsync(userId);
        if (user == null) {
            return TypedResults.NotFound();
        }
        if (string.IsNullOrWhiteSpace(user.Email)) {
            return TypedResults.ValidationProblem(ValidationErrors.AddError("email", "The user does not have an email address."));
        }
        await MyAccountHandlers.SendForgotPasswordEmailAsync(userManager, endpointOptions.Value, emailService, linkGenerator, httpContext, user, request?.ReturnUrl);
        await eventService.Publish(new PasswordResetRequestEvent(user.Email, PasswordResetRequestOutcome.EmailSent, UserEventContext.InitializeFromUser(user), initiatedByAdmin: true));
        return TypedResults.NoContent();
    }

    /// <summary>Special characters used by generated passwords: easy to read out and type, no quotes, slashes or spaces.</summary>
    private const string GeneratedPasswordSpecialChars = "!#$%&*+-=?@^_";
    private const int GeneratedPasswordMinLength = 16;
    private const int GeneratedPasswordMaxAttempts = 10;

    internal static async Task<Results<Ok<GeneratedPasswordInfo>, NotFound, ValidationProblem>> GeneratePassword(
        ExtendedUserManager<User> userManager,
        IConfiguration configuration,
        GeneratePasswordRequest? request
    ) {
        User? user = null;
        if (!string.IsNullOrWhiteSpace(request?.UserId)) {
            user = await userManager.FindByIdAsync(request.UserId);
            if (user == null) {
                return TypedResults.NotFound();
            }
        }
        user ??= new User { UserName = request?.UserName };
        var options = userManager.Options.Password;
        // Same setting the AllowedCharactersPasswordValidator reads; when present only its symbols may be used.
        var allowedCharacters = configuration.GetSection($"{nameof(IdentityOptions)}:{nameof(IdentityOptions.Password)}").GetValue<string>("AllowedCharacters") ??
                                configuration.GetSection(nameof(PasswordOptions)).GetValue<string>("AllowedCharacters");
        var specialChars = string.IsNullOrEmpty(allowedCharacters)
            ? GeneratedPasswordSpecialChars
            : new string(allowedCharacters.Where(c => c < 128 && !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c)).Distinct().ToArray());
        var includeSpecial = options.RequireNonAlphanumeric || specialChars.Length > 0;
        var length = Math.Min(256, Math.Max(GeneratedPasswordMinLength, Math.Max(options.RequiredLength, options.RequiredUniqueChars)));
        using var generator = new PasswordGenerator.Password(includeLowercase: true, includeUppercase: true, includeNumeric: true, includeSpecial: false, passwordLength: length);
        generator.ExcludeAmbiguous();
        if (includeSpecial && specialChars.Length > 0) {
            generator.IncludeSpecial(specialChars);
        }
        if (options.RequireLowercase) {
            generator.RequireAtLeast(PasswordGenerator.CharacterClass.Lowercase, 1);
        }
        if (options.RequireUppercase) {
            generator.RequireAtLeast(PasswordGenerator.CharacterClass.Uppercase, 1);
        }
        if (options.RequireDigit) {
            generator.RequireAtLeast(PasswordGenerator.CharacterClass.Numeric, 1);
        }
        if (options.RequireNonAlphanumeric && specialChars.Length > 0) {
            generator.RequireAtLeast(PasswordGenerator.CharacterClass.Special, 1);
        }
        // The generator covers the composition rules; the configured validators (history, common passwords, allowed characters etc.) have the final say.
        IEnumerable<IdentityError> errors = [];
        for (var attempt = 0; attempt < GeneratedPasswordMaxAttempts; attempt++) {
            if (!generator.TryNext(out var password) || string.IsNullOrEmpty(password)) {
                break;
            }
            errors = [];
            foreach (var validator in userManager.PasswordValidators) {
                var result = await validator.ValidateAsync(userManager, user, password);
                if (!result.Succeeded) {
                    errors = errors.Concat(result.Errors);
                }
            }
            if (!errors.Any()) {
                return TypedResults.Ok(new GeneratedPasswordInfo { Password = password });
            }
        }
        return TypedResults.ValidationProblem(errors.Any()
            ? errors.ToDictionary()
            : ValidationErrors.AddError("password", "A password that satisfies the configured password options could not be generated."));
    }

    internal static async Task<Results<NoContent, NotFound, ValidationProblem>> RemovePassword(
        ExtendedUserManager<User> userManager,
        ClaimsPrincipal currentUser,
        string userId,
        IPlatformEventService platformEvents
    ) {
        var currentUserId = currentUser.FindSubjectId();
        if (!string.IsNullOrWhiteSpace(currentUserId) && currentUserId.Equals(userId, StringComparison.OrdinalIgnoreCase)) {
            return TypedResults.ValidationProblem(ValidationErrors.AddError(nameof(userId), "Cannot remove the password for the current logon user"));
        }
        var user = await userManager.FindByIdAsync(userId);
        if (user == null) {
            return TypedResults.NotFound();
        }
        var result = await userManager.RemovePasswordAsync(user);
        if (!result.Succeeded) {
            return TypedResults.ValidationProblem(result.Errors.ToDictionary());
        }
        await platformEvents.Publish(new UserPasswordRemovedEvent(userId));
        return TypedResults.NoContent();
    }
    internal static async Task<Results<NoContent, NotFound, ValidationProblem>> ResetMfa(
        ExtendedUserManager<User> userManager,
        IPlatformEventService platformEvents,
        ClaimsPrincipal currentUser,
        string userId
    ) {
        var user = await userManager.FindByIdAsync(userId);
        if (user == null) {
            return TypedResults.NotFound();
        }
        var result = await userManager.ResetTwoFactorAsync(user);
        if (!result.Succeeded) {
            return TypedResults.ValidationProblem(result.Errors.ToDictionary());
        }
        await platformEvents.Publish(new ResetMfaEvent(UserEventContext.InitializeFromUser(user)));
        return TypedResults.NoContent();
    }

    internal static async Task<Results<Ok<List<JsonWebKey>>, NotFound>> GetUserDeviceSecrets(
        ExtendedUserManager<User> userManager,
        string userId,
        string deviceId,
        CancellationToken cancellationToken
    ) {
        var user = await userManager.FindByIdAsync(userId);
        if (user is null) {
            return TypedResults.NotFound();
        }

        var device = await userManager.GetDeviceByIdAsync(user, deviceId, cancellationToken);
        if (device is null) {
            return TypedResults.NotFound();
        }

        var keys = new List<JsonWebKey>();
        var symmetricKey = JsonWebKeyConverter.ConvertFromSymmetricSecurityKey(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(device.Id.ToString())) {
            KeyId = string.IsNullOrWhiteSpace(device.PublicKeyId)
            ? CryptoRandom.CreateUniqueId(16, CryptoRandom.OutputFormat.Hex).ToLowerInvariant()
            : $"{device.PublicKeyId} symmetric"
        });

        keys.Add(symmetricKey);

        if (device.PublicKey is not null) {
            using var rsa = RSA.Create();
            rsa.ImportFromPem(device.PublicKey.ToCharArray());

            var asymmetricKey = JsonWebKeyConverter.ConvertFromRSASecurityKey(new RsaSecurityKey(rsa) {
                KeyId = string.IsNullOrWhiteSpace(device.PublicKeyId)
                    ? CryptoRandom.CreateUniqueId(16, CryptoRandom.OutputFormat.Hex).ToLowerInvariant()
                    : device.PublicKeyId
            });

            keys.Add(asymmetricKey);
        }

        return TypedResults.Ok(keys);
    }
    internal static async Task<Results<NoContent, NotFound, ValidationProblem>> ResetActionCounter(
        IActionRateLimiter actionRateLimiter, 
        IPlatformEventService platformEvents,
        ExtendedUserManager<User> userManager,
        ClaimsPrincipal currentUser,
        string userId
    ) {
        var user = await userManager.FindByIdAsync(userId);
        if (user == null) {
            return TypedResults.NotFound();
        }
        if(!await actionRateLimiter.ResetActionCounterAsync(userId)) {
            return TypedResults.ValidationProblem(ValidationErrors.AddError(nameof(userId), "Action counter reset failed."));
        }
        await platformEvents.Publish(new ResetActionCounterEvent(UserEventContext.InitializeFromUser(user)));
        return TypedResults.NoContent();
    }
}
