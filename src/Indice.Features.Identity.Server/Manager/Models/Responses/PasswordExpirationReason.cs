namespace Indice.Features.Identity.Server.Manager.Models;

/// <summary>Describes why the current password of a user is considered expired.</summary>
public enum PasswordExpirationReason
{
    /// <summary>
    /// The current password was issued by an administrator as temporary and must be changed at the next sign-in. 
    /// It is accepted until <see cref="BasicUserInfo.PasswordExpirationDate"/>, if set.
    /// </summary>
    TemporaryPassword,
    /// <summary>The current password is temporary and has passed its <see cref="BasicUserInfo.PasswordExpirationDate"/>, so it is refused at sign-in.</summary>
    TemporaryPasswordExpired,
    /// <summary>The current password has passed the <see cref="BasicUserInfo.PasswordExpirationDate"/> calculated from the password expiration policy.</summary>
    PolicyExpired,
    /// <summary>The user is forced to change the password at the next sign-in, i.e. by an administrator or because the password was found to be blacklisted.</summary>
    ChangeRequired,
    /// <summary>
    /// The user has no password but is required to change it, either explicitly or because <see cref="BasicUserInfo.PasswordExpirationDate"/> has passed, so a password must be set at the next sign-in. 
    /// This is typically the state of users migrated without their password hashes.
    /// </summary>
    PasswordSetupRequired
}
