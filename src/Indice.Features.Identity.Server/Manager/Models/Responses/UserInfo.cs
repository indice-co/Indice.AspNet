using Indice.Features.Identity.Core;
using Indice.Features.Identity.Core.Data.Models;

namespace Indice.Features.Identity.Server.Manager.Models;

/// <summary>Models an application user when API provides info for a single user.</summary>
public class SingleUserInfo : BasicUserInfo
{
    /// <summary>Creates a new instance of <see cref="SingleUserInfo"/>.</summary>
    public SingleUserInfo() { }

    /// <summary>The names of the roles that the user belongs to.</summary>
    public List<string> Roles { get; set; } = new List<string>();
    /// <summary>User metadata expressed as claims.</summary>
    public List<ClaimInfo> Claims { get; set; } = new List<ClaimInfo>();

    /// <summary>Creates a new instance of <see cref="SingleUserInfo"/> from a <see cref="User"/> object.</summary>
    /// <param name="user">The user instance.</param>
    public static SingleUserInfo FromUser(User user) => new() {
        Id = user.Id,
        UserName = user.UserName,
        Email = user.Email,
        PhoneNumber = user.PhoneNumber,
        PasswordExpirationPolicy = user.PasswordExpirationPolicy,
        PasswordExpirationDate = user.PasswordExpirationDate,
        PasswordIsTemporary = user.PasswordIsTemporary,
        PasswordExpired = user.PasswordExpired,
        HasPassword = user.PasswordHash != null,
        LastPasswordChangeDate = user.LastPasswordChangeDate,
        IsAdmin = user.Admin,
        TwoFactorEnabled = user.TwoFactorEnabled,
        EmailConfirmed = user.EmailConfirmed,
        PhoneNumberConfirmed = user.PhoneNumberConfirmed,
        Claims = user.Claims?.Select(x => new ClaimInfo {
            Id = x.Id,
            Type = x.ClaimType,
            Value = x.ClaimValue
        })
        .ToList() ?? new ()
    };
}

/// <summary>Models an application user with his basic info.</summary>
public class BasicUserInfo
{
    /// <summary>User's unique identifier.</summary>
    public string? Id { get; set; }
    /// <summary>Indicates whether a user's email is confirmed or not.</summary>
    public bool EmailConfirmed { get; set; }
    /// <summary>Indicates whether lockout feature is enabled for the user.</summary>
    public bool LockoutEnabled { get; set; }
    /// <summary>Indicates whether a user's phone number is confirmed or not.</summary>
    public bool PhoneNumberConfirmed { get; set; }
    /// <summary>Indicates whether two-factor authentication is enabled for the user.</summary>
    public bool TwoFactorEnabled { get; set; }
    /// <summary>Indicates whether the user should enroll for the two factor authentication.</summary>
    /// <remarks>In case this is empty or null then the two factor is optional.</remarks>
    public MfaPolicy? TwoFactorPolicy { get; set; }
    /// <summary>The date-time where the user was created in the system.</summary>
    public DateTimeOffset CreateDate { get; set; }
    /// <summary>The date-time where the lockout period ends.</summary>
    public DateTimeOffset? LockoutEnd { get; set; }
    /// <summary> Indicates that the user is Locked. </summary>
    public bool IsLocked => LockoutEnabled && LockoutEnd.HasValue && LockoutEnd > DateTimeOffset.UtcNow;
    /// <summary>User's email address.</summary>
    public string? Email { get; set; }
    /// <summary>User's phone number.</summary>
    public string? PhoneNumber { get; set; }
    /// <summary>The username.</summary>
    public string? UserName { get; set; }
    /// <summary>Indicates whether the user is forcefully blocked.</summary>
    public bool Blocked { get; set; }
    /// <summary>Represents the password expiration policy the value is measured in days.</summary>
    public PasswordExpirationPolicy? PasswordExpirationPolicy { get; set; }
    /// <summary>Indicates whether the user is a system administrator.</summary>
    public bool IsAdmin { get; set; }
    /// <summary>The number of failed login attempts for the user.</summary>
    public int AccessFailedCount { get; set; }
    /// <summary>Gets or sets the date and time, in UTC, when the user last signed in.</summary>
    public DateTimeOffset? LastSignInDate { get; set; }
    /// <summary>If set, it represents the date when the current password will expire.</summary>
    public DateTimeOffset? PasswordExpirationDate { get; set; }
    /// <summary>
    /// Indicates that the current password was issued by an administrator and must be changed at the next sign-in.
    /// In that case <see cref="PasswordExpirationDate"/> is the date after which the password is no longer accepted.
    /// </summary>
    public bool PasswordIsTemporary { get; set; }
    /// <summary>Indicates that the user is flagged to change the password at the next sign-in, regardless of <see cref="PasswordExpirationDate"/>.</summary>
    public bool PasswordExpired { get; set; }
    /// <summary>Indicates whether the user has a password. Users without one sign in through external providers or passwordless methods.</summary>
    public bool HasPassword { get; set; }
    /// <summary>The date-time, in UTC, when the password was last changed.</summary>
    public DateTimeOffset? LastPasswordChangeDate { get; set; }
    /// <summary>
    /// Indicates whether the user must change (or set) the password at the next sign-in, either because of <see cref="PasswordExpired"/> or because <see cref="PasswordExpirationDate"/> has passed. 
    /// See <see cref="PasswordExpirationReason"/> for the reason.
    /// </summary>
    public bool PasswordChangeRequired => PasswordExpirationReason.HasValue;
    /// <summary>The reason the user must change (or set) the password, or <see langword="null"/> when no change is required.</summary>
    public PasswordExpirationReason? PasswordExpirationReason {
        get {
            var expirationDatePassed = PasswordExpirationDate.HasValue && PasswordExpirationDate <= DateTimeOffset.UtcNow;
            if (!HasPassword) {
                return PasswordExpired || expirationDatePassed ? Models.PasswordExpirationReason.PasswordSetupRequired : null;
            }
            if (PasswordIsTemporary) {
                return expirationDatePassed ? Models.PasswordExpirationReason.TemporaryPasswordExpired : Models.PasswordExpirationReason.TemporaryPassword;
            }
            if (expirationDatePassed) {
                return Models.PasswordExpirationReason.PolicyExpired;
            }
            return PasswordExpired ? Models.PasswordExpirationReason.ChangeRequired : null;
        }
    }
}

/// <summary>Models an application user when retrieving a list.</summary>
public class UserInfo : BasicUserInfo
{
    /// <summary>User's first name.</summary>
    public string? FirstName { get; set; }
    /// <summary>User's last name.</summary>
    public string? LastName { get; set; }
    /// <summary>User metadata expressed as claims.</summary>
    public List<BasicClaimInfo> Claims { get; set; } = new List<BasicClaimInfo>();

    /// <summary>
    /// Merges the specified claims with an additional claim of the given type and value.
    /// </summary>
    /// <param name="claims">The collection of existing claims to merge.</param>
    /// <param name="claimType">The type of the additional claim to add.</param>
    /// <param name="claimValue">The value of the additional claim to add. If <see langword="null"/>, the method returns the original collection
    /// unchanged.</param>
    /// <returns>A new list containing the original claims and the additional claim, if <paramref name="claimValue"/> is not <see
    /// langword="null"/>. If <paramref name="claimValue"/> is <see langword="null"/>, the original collection is
    /// returned as a list.</returns>
    /// <remarks>Used for client side EF evaluation of dynamicly projected claims.</remarks>
    public static List<BasicClaimInfo> MergeClaims(IEnumerable<BasicClaimInfo> claims, string claimType, string? claimValue) {
        if (claimValue == null) {
            return [.. claims];
        }
        return [.. claims, new() { Type = claimType, Value = claimValue }];
    }
}

/// <summary>Extension methods that are used to convert from <see cref="User"/> type to other DTOs.</summary>
public static class UserExtensions
{
    /// <summary>Converts a type of <see cref="User"/> to <see cref="BasicUserInfo"/>.</summary>
    /// <param name="user">The instance to convert.</param>
    /// <returns>A new instance of <see cref="BasicUserInfo"/>.</returns>
    public static BasicUserInfo ToBasicUserInfo(this User user) => new() {
        AccessFailedCount = user.AccessFailedCount,
        Blocked = user.Blocked,
        CreateDate = user.CreateDate,
        Email = user.Email,
        EmailConfirmed = user.EmailConfirmed,
        Id = user.Id,
        IsAdmin = user.Admin,
        LastSignInDate = user.LastSignInDate,
        LockoutEnabled = user.LockoutEnabled,
        LockoutEnd = user.LockoutEnd,
        PasswordExpirationDate = user.PasswordExpirationDate,
        PasswordExpirationPolicy = user.PasswordExpirationPolicy,
        PasswordIsTemporary = user.PasswordIsTemporary,
        PasswordExpired = user.PasswordExpired,
        HasPassword = user.PasswordHash != null,
        LastPasswordChangeDate = user.LastPasswordChangeDate,
        PhoneNumber = user.PhoneNumber,
        PhoneNumberConfirmed = user.PhoneNumberConfirmed,
        TwoFactorEnabled = user.TwoFactorEnabled,
        UserName = user.UserName
    };

    /// <summary>Converts a type of <see cref="User"/> to <see cref="BasicUserInfo"/>.</summary>
    /// <param name="user">The instance to convert.</param>
    /// <returns>A new instance of <see cref="BasicUserInfo"/>.</returns>
    public static SingleUserInfo ToSingleUserInfo(this User user) => new() {
        AccessFailedCount = user.AccessFailedCount,
        Blocked = user.Blocked,
        Claims = user.Claims.Select(x => new ClaimInfo {
            Id = x.Id,
            Type = x.ClaimType,
            Value = x.ClaimValue
        }).ToList(),
        CreateDate = user.CreateDate,
        Email = user.Email,
        EmailConfirmed = user.EmailConfirmed,
        Id = user.Id,
        IsAdmin = user.Admin,
        LastSignInDate = user.LastSignInDate,
        LockoutEnabled = user.LockoutEnabled,
        LockoutEnd = user.LockoutEnd,
        PasswordExpirationDate = user.PasswordExpirationDate,
        PasswordExpirationPolicy = user.PasswordExpirationPolicy,
        PasswordIsTemporary = user.PasswordIsTemporary,
        PasswordExpired = user.PasswordExpired,
        HasPassword = user.PasswordHash != null,
        LastPasswordChangeDate = user.LastPasswordChangeDate,
        PhoneNumber = user.PhoneNumber,
        PhoneNumberConfirmed = user.PhoneNumberConfirmed,
        TwoFactorEnabled = user.TwoFactorEnabled,
        UserName = user.UserName
    };
}
