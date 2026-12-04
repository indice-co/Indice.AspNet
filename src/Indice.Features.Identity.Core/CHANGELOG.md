# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [8.67.0]
### Added
- Administrators can give a temporary password its own end date, which wins over `TemporaryPasswordLifetime` for that
  password. The users API accepts the new optional `passwordValidUntil` (a `DateTimeOffset`) on
  `PUT /api/users/{userId}/set-password` and `POST /api/users`, and the Admin UI shows a *Valid until* field when the
  password must be changed at the next sign-in. The request is refused with `400` when the date is not in the future,
  is later than the new `IdentityOptions:Password:TemporaryPasswordMaxLifetime` from now (default 30 days,
  `ExtendedUserManager.DefaultTemporaryPasswordMaxLifetime`, `00:00:00` for no limit), when the password is not temporary,
  or, on create user, when no password is given. The limit only applies to a date given this way, not to `TemporaryPasswordLifetime`.
- `ExtendedUserManager.CreateAsync(user, password, validatePassword, temporaryPassword, temporaryPasswordValidUntil)` and
  `ExtendedUserManager.ResetPasswordAsync(user, newPassword, validatePassword, suppressNotification, selfServicePasswordReset, temporaryPassword, temporaryPasswordValidUntil)`.
  The 8.66.0 overloads are unchanged and pass no date. New `IdentityMessageDescriber` messages:
  `TemporaryPasswordValidUntilRequiresTemporaryPassword`, `TemporaryPasswordValidUntilInThePast` and `TemporaryPasswordValidUntilTooLate`.
### Changed
- `IdentityOptions:Password:TemporaryPasswordLifetime` now defaults to one day (`ExtendedUserManager.DefaultTemporaryPasswordLifetime`).
  Before, a host that did not set it gave temporary passwords the password expiration policy date as their cutoff, for example
  a year with `Annually`, and no cutoff at all with `Never` or no policy. Set it to `00:00:00` to keep the previous behaviour.
  Temporary passwords issued before the upgrade keep their stored cutoff.
### Fixed
- A user without a password no longer gets a password expiration date. `User.CalculatePasswordExpirationDate()` returns `null`
  when `PasswordHash` is `null`, so removing the password of a user (`DELETE /api/users/{userId}/password`) now clears
  `User.PasswordExpirationDate`. Before, the date was recalculated from the password expiration policy, so a user who signs in
  only with an external provider or a passwordless method was sent to the password expired page once that date passed.

> [!NOTE]
> **Optional data clean up.** Users whose password was removed before this version can still have a `PasswordExpirationDate`.
> Saving such a user clears it, or you can clear it for every user with the script below. The `PasswordExpired` flag is not
> changed: a user without a password and `PasswordExpired = true` must still set a password at the next sign-in, for example
> users migrated without their password hashes. If you relied on a past expiration date to make migrated users set a password,
> set `PasswordExpired` for them **before** you run the script.

SQL Server:
```tsql
-- Optional: keep forcing users without a password to set one when their expiration date has passed.
-- UPDATE [auth].[User] SET [PasswordExpired] = 1
-- WHERE [PasswordHash] IS NULL AND [PasswordExpirationDate] <= SYSDATETIMEOFFSET();

UPDATE [auth].[User] SET [PasswordExpirationDate] = NULL
WHERE [PasswordHash] IS NULL AND [PasswordExpirationDate] IS NOT NULL;
GO
```

PostgreSQL:
```sql
-- Optional: keep forcing users without a password to set one when their expiration date has passed.
-- UPDATE auth."User" SET "PasswordExpired" = true
-- WHERE "PasswordHash" IS NULL AND "PasswordExpirationDate" <= now();

UPDATE auth."User" SET "PasswordExpirationDate" = NULL
WHERE "PasswordHash" IS NULL AND "PasswordExpirationDate" IS NOT NULL;
```

## [8.66.0]
### Security
- Password reset emails are now limited per user, to stop mass reset emails being sent to one account. Both the forgot
  password API (`POST account/forgot-password`) and the Identity UI page (`/forgot-password`) count requests with
  `IActionRateLimiter` under the new action name `ActionRateLimiterActionNames.ForgotPassword` (`Email:ForgotPassword`).
  The limit uses the existing `IdentityOptions:ActionRateLimiter` settings (default 5 emails per user per 24 hours).
  Requests over the limit get the same response as a sent email, but no email is sent.
### Added
- `ActionRateLimiterActionNames` lists every action name used with `IActionRateLimiter`: `ForgotPassword`,
  `SendConfirmationEmail`, `ChangeEmail`, `VerificationEmail`, `ChangePhoneNumber` (Identity UI) and `PhoneNumberChange`
  (my account API). The existing values are unchanged, so current counters keep working.
- Temporary passwords. A password set by an administrator (create user or set password with `changePasswordAfterFirstSignIn`,
  or any admin set when `IdentityOptions:Password:RequirePasswordChangeAfterAdminSet` is `true`) is now marked with the new
  `User.PasswordIsTemporary` column. The user must change it at the next sign-in, and it is refused after
  `User.PasswordExpirationDate`. That date is `IdentityOptions:Password:TemporaryPasswordLifetime` (a `TimeSpan`, for example
  `"1.00:00:00"`) after the password was set, or the date given by the password expiration policy when no lifetime is configured.
  The expiration policy does not move the date of a temporary password. Changing or resetting the password clears both the
  temporary status and the forced change. `ExtendedUserManager.SetPasswordExpiredAsync(user, false)` also turns it into a regular password.
  An expired temporary password is refused with `ExtendedSignInResult.TemporaryPasswordExpired`. The Identity UI shows
  `LoginErrorTemporaryPasswordExpired`, and the resource owner password grant returns `invalid_grant` with `error_description` `110`.
  Before the cutoff, the password grant still issues a token, as it does for any expired password. The client reads `password_expired`
  (userinfo or the token) and runs its change password flow. No new claim is issued. The existing `password_expiration_date` claim carries the cutoff.
- `ExtendedUserManager.MarkPasswordAsTemporaryAsync(user)` marks the current password of a user as temporary.
- `ExtendedUserManager.CreateAsync(user, password, validatePassword, temporaryPassword)` and
  `ExtendedUserManager.ResetPasswordAsync(user, newPassword, validatePassword, suppressNotification, selfServicePasswordReset, temporaryPassword)`
  store a temporary password in the same write as its hash, so the password is never stored or announced (`UserCreatedEvent`,
  `PasswordSetEvent`) as a regular one. The users API uses them for `changePasswordAfterFirstSignIn`.
- `IdentityOptions:Password:RevokeGrantsOnPasswordChange` (default `false`). When `true`, every refresh token, reference token
  and consent of the user is revoked when the password is changed, reset or set by an administrator.
- `POST /api/users/{userId}/send-password-reset` (Admin, `BeUsersWriter`) emails the user the standard password reset link,
  so support can start a recovery for the user without knowing or setting the password. The Admin UI exposes it as a
  user action.
- `PasswordIsTemporary` is exposed in `UserEventContext`, and in the `BasicUserInfo`, `UserInfo` and `SingleUserInfo` responses of the users API.
- `PasswordResetRequestEvent`. Every forgot password request (Identity UI `ForgotPassword` page and `POST account/forgot-password`)
  now publishes this event with the email that was entered and its `Outcome`: `EmailSent`, `UserNotFound` (no account has the
  email, so no email is sent) or `LimitReached` (the account is over its password reset email limit). `User` is set when the
  account exists. `IdentityEventsActivityLogConverter` records it in the activity log as an `Authentication` entry, failed
  unless the email was sent, so attempts to find accounts by email (account enumeration) are audited. An entry for an unknown
  email has no subject id, and its subject name is the email entered, so it can be searched by email. Hosts that turn on
  `EnableSubjectFilter` drop entries without a subject id, so they do not keep the unknown email entries.
  The response does not change: it is the same for every outcome, so the account still cannot be found from it.
  The administrator `send-password-reset` action publishes it too, with `InitiatedByAdmin` set and outcome `EmailSent`. Its
  activity log entry is recorded against the user (`ResourceId`), and the administrator who sent it is the subject.
### Changed
- The password reset email and page no longer say "Forgot password", because the same email is also sent when an administrator
  starts a reset (`POST /api/users/{userId}/send-password-reset`). The default email subject (`ForgotPasswordMessageSubject`)
  is now "Reset your password", and the title and header of the page that sets the new password
  (`ForgotPasswordConfirmation_PageTitle`, `ForgotPasswordConfirmation_PageHeader`) are now "Reset your password" instead of
  "Forgot Password Confirmation". All shipped translations are updated. The forgot password request page and the login link keep
  their wording. Hosts that override these texts are not affected.
- `changePasswordAfterFirstSignIn` now also gives the password a hard cutoff. If a password expiration policy is set and the
  user does not sign in before the policy date, the password is refused instead of just forcing a change. Set
  `IdentityOptions:Password:TemporaryPasswordLifetime` to choose the cutoff explicitly.
### Fixed
- The default password reset email body (`ForgotPasswordMessageBody`, used when no email template is configured) closed its
  link with `<a>` instead of `</a>` in the English, French, German, Greek and Portuguese texts.
- Resetting the password of a locked out user with a token now publishes `PasswordChangedEvent`, like every other reset.
  Event handlers (password changed notification, grant revocation) now also run in this case.
- When ASP.NET Identity upgrades the stored hash of a temporary password at sign-in, the password stays temporary and keeps its cutoff.
  The upgraded hash and the temporary status are saved in a single write.
- The background platform event dispatcher (`AddBackgroundPlatformEventService`, in `Indice.Common`) now calls handlers that
  handle more than one event type, for example `ClientCacheInvalidationEventHandler` and `UserNameOrPasswordChangedEventHandler`.
  Before, these handlers failed silently. Handler errors are now logged, and errors from handlers that require success are retried.

> [!WARNING]
> **Database update required.** Run the script for your database **before** you deploy this version. Existing users get
> `PasswordIsTemporary = false`, so their behaviour does not change. The column is mapped in `UserMap` with a database default
> of `false`, so hosts that manage the schema with EF Core migrations can run `dotnet ef migrations add` instead of the script.

SQL Server: run this migration script to update the database
```tsql
IF COL_LENGTH(N'[auth].[User]', N'PasswordIsTemporary') IS NULL
BEGIN
    ALTER TABLE [auth].[User] ADD [PasswordIsTemporary] BIT NOT NULL CONSTRAINT [DF_User_PasswordIsTemporary] DEFAULT (0);
END
GO
```

PostgreSQL: run this migration script to update the database
```sql
ALTER TABLE auth."User" ADD COLUMN IF NOT EXISTS "PasswordIsTemporary" boolean NOT NULL DEFAULT false;
```

#### Seed the password claim types
New databases get the `password_expired`, `password_expiration_date` and `password_expiration_policy` claim types from the
initial seed. **Existing databases** can add them with the script below. It only inserts the claim types that do not exist yet.

SQL Server:
```tsql
INSERT INTO [config].[ClaimType] ([Id], [Name], [DisplayName], [Description], [Reserved], [Required], [UserEditable], [AutoGenerated], [ValueType], [Rule])
SELECT CAST(NEWID() AS NVARCHAR(450)), s.[Name], s.[DisplayName], s.[Description], 1, 0, 0, 1, s.[ValueType], NULL
FROM (VALUES
    (N'password_expired', N'Password expired', N'''true'' if the End-User''s password has expired and must be changed; otherwise ''false''.', 0),
    (N'password_expiration_date', N'Password expiration date', N'The date and time when the End-User''s password will expire. In ISO 8601 format.', 1),
    (N'password_expiration_policy', N'Password expiration policy', N'Defines the period in which the End-User''s password expires. One of ''Never'', ''Monthly'', ''Quarterly'', ''Semesterly'', ''Annually'' or ''Biannually''.', 3)
) AS s ([Name], [DisplayName], [Description], [ValueType])
WHERE NOT EXISTS (SELECT 1 FROM [config].[ClaimType] AS c WHERE c.[Name] = s.[Name]);
GO
```

PostgreSQL:
```sql
INSERT INTO config."ClaimType" ("Id", "Name", "DisplayName", "Description", "Reserved", "Required", "UserEditable", "AutoGenerated", "ValueType", "Rule")
SELECT gen_random_uuid()::text, s."Name", s."DisplayName", s."Description", true, false, false, true, s."ValueType", NULL
FROM (VALUES
    ('password_expired', 'Password expired', '''true'' if the End-User''s password has expired and must be changed; otherwise ''false''.', 0),
    ('password_expiration_date', 'Password expiration date', 'The date and time when the End-User''s password will expire. In ISO 8601 format.', 1),
    ('password_expiration_policy', 'Password expiration policy', 'Defines the period in which the End-User''s password expires. One of ''Never'', ''Monthly'', ''Quarterly'', ''Semesterly'', ''Annually'' or ''Biannually''.', 3)
) AS s ("Name", "DisplayName", "Description", "ValueType")
WHERE NOT EXISTS (SELECT 1 FROM config."ClaimType" AS c WHERE c."Name" = s."Name");
```
> `ValueType` values: `0` = Boolean, `1` = DateTime, `3` = String. `gen_random_uuid()` is built in from PostgreSQL 13.

## [8.62.0]
### Changed
- Improved the performance of the Admin UI dashboard (`/api/dashboard/metrics`). The user counts (blocked, locked out, two factor enabled, email/phone confirmed, password expired) no longer scan the whole `[auth].[User]` table. They now use a narrow covering index, `IX_User_DashboardFlags`.
- The index is part of the EF Core mapping (`UserMap`) for both SQL Server and PostgreSQL, so new databases created by `EnsureCreated()` get it automatically. **Existing databases** need the script below.

SQL Server: run this migration script to update the database
```tsql
-- [auth].[User]: covering index for the dashboard user counts.
-- On large tables, consider adding WITH (ONLINE = ON) (Enterprise, Developer or Azure SQL) to avoid blocking writes.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [name] = N'IX_User_DashboardFlags' AND [object_id] = OBJECT_ID(N'[auth].[User]'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_User_DashboardFlags]
        ON [auth].[User]([Blocked] ASC)
        INCLUDE ([TwoFactorEnabled], [EmailConfirmed], [PhoneNumberConfirmed], [PasswordExpired], [PasswordExpirationDate], [LockoutEnabled], [LockoutEnd]);
END
GO
```

PostgreSQL: run this migration script to update the database
```sql
-- Run outside of a transaction block (CREATE INDEX CONCURRENTLY does not block writes).
CREATE INDEX CONCURRENTLY IF NOT EXISTS "IX_User_DashboardFlags"
    ON auth."User" ("Blocked")
    INCLUDE ("TwoFactorEnabled", "EmailConfirmed", "PhoneNumberConfirmed", "PasswordExpired", "PasswordExpirationDate", "LockoutEnabled", "LockoutEnd");

ANALYZE auth."User";
```
> If a concurrent build fails it leaves an invalid index behind (`SELECT indexrelid::regclass FROM pg_index WHERE NOT indisvalid;`). Drop it with `DROP INDEX CONCURRENTLY` and run the script again, because `IF NOT EXISTS` skips invalid indexes too.
> PostgreSQL can only answer these counts from the index alone (index-only scan) when the table is well vacuumed. `auth."User"` is updated on every sign in, so make sure autovacuum keeps up with it.

## [8.56.0]
- Add UserRateCounter-backed action rate limiter with limits and guard
Run this Migration script to update the database
```sql
CREATE TABLE [auth].[UserRateCounter] (
    [UserId]     NVARCHAR (450)     NOT NULL,
    [ActionName] NVARCHAR (256)     NOT NULL,
    [Count]      INT                NOT NULL,
    [ResetDate]  DATETIMEOFFSET (7) NOT NULL,
    [LastUpdate] DATETIMEOFFSET (7) NOT NULL,
    [RowVersion] ROWVERSION         NULL,
    CONSTRAINT [PK_UserRateCounter] PRIMARY KEY CLUSTERED ([UserId] ASC, [ActionName] ASC),
    CONSTRAINT [FK_UserRateCounter_User_UserId] FOREIGN KEY ([UserId]) REFERENCES [auth].[User] ([Id]) ON DELETE CASCADE
);

GO
CREATE NONCLUSTERED INDEX [IX_UserRateCounter_ResetDate]
    ON [auth].[UserRateCounter]([ResetDate] ASC);
```

To update settings or disable it you need the following configuration in appsettings.json
```json
 "ActionRateLimiter": {
      "MaxAttempts": 5,
      "Window": "01:00:00",
      "Enabled": true
    }
```


## [8.40.0]
### Added
- Add the UserAgentFamily column to store the user-agent family (e.g. browser/client name) for a device

Run this Migration script to update the database
```sql
-- 1) Add new column to [auth].[UserDevice]

IF NOT EXISTS (
    SELECT 1
    FROM sys.columns 
    WHERE Name = N'UserAgentFamily' AND Object_ID = Object_ID(N'[auth].[UserDevice]')
)
BEGIN
    ALTER TABLE [auth].[UserDevice]
    ADD [UserAgentFamily] NVARCHAR(256) NULL;
END

GO

UPDATE [auth].[SignInLog]
SET ExtraData = JSON_MODIFY(
    ExtraData,
    '$.device.userAgentFamily',
    CASE
        WHEN PATINDEX('% [0-9]%', JSON_VALUE(ExtraData, '$.device.displayName')) > 0 THEN
            LEFT(
                JSON_VALUE(ExtraData, '$.device.displayName'),
                PATINDEX('% [0-9]%', JSON_VALUE(ExtraData, '$.device.displayName')) - 1
            )
        ELSE JSON_VALUE(ExtraData, '$.device.displayName')
    END
)
GO

UPDATE [auth].UserDevice SET UserAgentFamily = (CASE
        WHEN PATINDEX('% [0-9]%', [Name]) > 0 THEN
            LEFT(
                [Name],
                PATINDEX('% [0-9]%',  [Name]) - 1
            )
        ELSE [Name]
    END)
GO
```

## [8.18.0]
### Added
- Add the PublicKeyId column to store the public key for a client

Run this Migration script to update the database
```sql
-- 1) Add new column to [auth].[UserDevice]

IF NOT EXISTS (
    SELECT 1
    FROM sys.columns 
    WHERE Name = N'PublicKeyId' AND Object_ID = Object_ID(N'[auth].[UserDevice]')
)
BEGIN
    ALTER TABLE [auth].[UserDevice]
    ADD [PublicKeyId] NVARCHAR(32) NULL;
END

GO

-- 2) Add default values to [PublicKeyId]
UPDATE [auth].[UserDevice]
SET [PublicKeyId] = (SELECT LOWER(LEFT(REPLACE(CONVERT(VARCHAR(36), NEWID(), 2), '-', ''), 32)) AS HexString)
WHERE [PublicKey] IS NOT NULL AND [PublicKeyId] IS NULL

GO
```

## [8.1.0] 
### Added 
- This release includes an upgrade to **Duende IdentityServer7**. (_This only applies when running on .NET 9.0 or greater._)

### Migrations
1. **Duende Schema**:  To apply the necessary schema changes, run the following SQL script before starting the new version:

   [Duende SQL migration script](https://github.com/indice-co/Indice.Platform/blob/develop/docs/migrate-idsrv-4-to-7.sql)
1. **Config schema** new column for autogenerated claims

    ```sql
    ALTER TABLE [config].[ClaimType]
       ADD AutoGenerated BIT DEFAULT 0 NOT NULL
    GO
    update [config].[ClaimType] set Reserved = 1 where [Name] in (
    'birthdate'
    ,'email'
    ,'email_verified'
    ,'family_name' 
    ,'gender'
    ,'given_name'
    ,'middle_name' 
    ,'name'
    ,'nickname'
    ,'phone_number' 
    ,'phone_number_verified'
    ,'picture'
    ,'preferred_username'
    ,'profile'
    ,'role'
    ,'sub'
    ,'website'
    ,'zoneinfo'
    ,'locale'
    ,'ipaddr' 
    ,'device_id' 
    ,'authorization_details'
    ,'admin'
    ,'communication_preferences'
    ,'consent_commercial'
    ,'consent_commercialDate'
    ,'developer_totp')
    GO
    update [config].[ClaimType] set AutoGenerated = 1 where [Name] in (
    'email'
    ,'email_verified'
    ,'name'
    ,'phone_number' 
    ,'phone_number_verified'
    ,'role'
    ,'sub'
    ,'ipaddr' 
    ,'device_id' 
    ,'authorization_details'
    ,'admin')
    GO
    ```
1. **Identity Schema**:  For aspent core Identity database schema on EFCore 9.0 there are some indexes to apply.
   
   ```sql
   CREATE UNIQUE NONCLUSTERED INDEX [RoleNameIndex]
       ON [auth].[Role]([NormalizedName] ASC) WHERE ([NormalizedName] IS NOT NULL);
   GO
      
   CREATE NONCLUSTERED INDEX [IX_RoleClaim_RoleId]
       ON [auth].[RoleClaim]([RoleId] ASC);
   GO
   
   CREATE NONCLUSTERED INDEX [EmailIndex]
       ON [auth].[User]([NormalizedEmail] ASC);
   GO
   
   CREATE UNIQUE NONCLUSTERED INDEX [UserNameIndex]
       ON [auth].[User]([NormalizedUserName] ASC) WHERE ([NormalizedUserName] IS NOT NULL);
   GO
   
   CREATE NONCLUSTERED INDEX [IX_UserClaim_UserId]
       ON [auth].[UserClaim]([UserId] ASC);
   GO
   
   CREATE NONCLUSTERED INDEX [IX_UserDevice_DeviceId]
       ON [auth].[UserDevice]([DeviceId] ASC);
   GO
   
   CREATE NONCLUSTERED INDEX [IX_UserDevice_UserId]
       ON [auth].[UserDevice]([UserId] ASC);
   GO
   
   CREATE NONCLUSTERED INDEX [IX_UserLogin_UserId]
       ON [auth].[UserLogin]([UserId] ASC);
   GO
   
   CREATE NONCLUSTERED INDEX [IX_UserPassword_UserId]
       ON [auth].[UserPassword]([UserId] ASC);
   GO
   
   CREATE NONCLUSTERED INDEX [IX_UserRole_RoleId]
       ON [auth].[UserRole]([RoleId] ASC);
   GO

   
   ```

## [8.0.0] - 2025-06-01

### Changed Validation Rule codes 

|Old Code|New Code|
|--|---|
|PasswordContainsUserName|PasswordIdenticalToUserName|
|PasswordHistory | PasswordRecentlyUsed|
|PasswordIsBlacklisted | PasswordIsCommon|
|PasswordContainsNonUnicodeCharacters | PasswordHasNonLatinChars|
|PasswordContainsNotAllowedCharacters | PasswordContainsNotAllowedChars|

## [8.0.0-rc26] - 2025-04-22
### Added 
- Support for confugurable per user Two Factor enforcement policy.
- Removed session state dependency from the library. So unless your app requires session then you must remove `app.UseSession()`.

### Migrations
Add new column in user table.

```sql
ALTER TABLE [auth].[User]
ADD TwoFactorPolicy smallint NULL;
GO
```

## [7.35.0] - 2024-10-30
### Added 
- Support for profile image upload
- New configuration key to manage backing store of images `IdentityOptions:User:StorePictureAsClaim` defaults to `false`. 
  By default pictures go to the new database table under the `[auth]` schema. 
  Only set to true if cannot upgrade the database and must make use of the new feature.

### Migrations
Add new table called `[auth].[UserPicture]` as backing store for profile images..
```sql
CREATE TABLE [auth].[UserPicture] (
    [Id]            UNIQUEIDENTIFIER   NOT NULL,
    [UserId]        NVARCHAR (450)     NOT NULL,
    [PictureKey]    NVARCHAR (64)      NOT NULL,
    [ContentType]   NVARCHAR (256)     NOT NULL,
    [ContentLength] INT                NOT NULL,
    [Data]          VARBINARY (MAX)    NOT NULL,
    [CreatedDate]   DATETIMEOFFSET (7) NOT NULL,
    [LoginProvider] NVARCHAR (MAX)     NULL,
    CONSTRAINT [PK_UserPicture] PRIMARY KEY CLUSTERED ([Id] ASC),
    CONSTRAINT [FK_UserPicture_User_UserId] FOREIGN KEY ([UserId]) REFERENCES [auth].[User] ([Id]) ON DELETE CASCADE
);


GO
CREATE NONCLUSTERED INDEX [IX_UserPicture_PictureKey]
    ON [auth].[UserPicture]([PictureKey] ASC);


GO
CREATE NONCLUSTERED INDEX [IX_UserPicture_UserId]
    ON [auth].[UserPicture]([UserId] ASC);

GO
```
 
## [7.4.0] - 2023-09-19
### Added
- Infrastructure that can detect impossible travel logins
