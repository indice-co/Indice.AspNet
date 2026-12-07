# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [8.67.0]
### Added
- Activity log severity (`Low = 0`, `Medium = 1`, `High = 2`), independent of the action outcome. The EF Core mapping adds a required integer `Severity` column with default `0` and an `IX_ActivityLog_Severity` index.
- Severity filtering, sorting, and badges in the Admin UI activity logs, including each user's activity tab.

**Existing databases:** apply an EF Core migration for the host's `ActivityLogDbContext`, or run the appropriate script below, before deploying this version. `ActivityStoreSetup()` uses `EnsureCreated()` and does not update existing tables. New databases receive the column and index automatically.

SQL Server (safe to run more than once):
```tsql
IF COL_LENGTH(N'auth.ActivityLog', N'Severity') IS NULL
BEGIN
    ALTER TABLE [auth].[ActivityLog]
        ADD [Severity] int NOT NULL
            CONSTRAINT [DF_ActivityLog_Severity] DEFAULT (0) WITH VALUES;
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE [object_id] = OBJECT_ID(N'[auth].[ActivityLog]')
        AND [name] = N'IX_ActivityLog_Severity'
)
BEGIN
    CREATE INDEX [IX_ActivityLog_Severity]
        ON [auth].[ActivityLog] ([Severity]);
END
GO
```

PostgreSQL (safe to run more than once):
```sql
ALTER TABLE auth."ActivityLog"
    ADD COLUMN IF NOT EXISTS "Severity" integer NOT NULL DEFAULT 0;

CREATE INDEX IF NOT EXISTS "IX_ActivityLog_Severity"
    ON auth."ActivityLog" ("Severity");
```

The scripts use the default `auth` schema; adjust it if `ActivityLogOptions.DatabaseSchema` is configured differently. Existing rows initially become `Low`. Schedule the update off-peak for large tables because adding the column and building the index can block writes.

**Backfill Identity event severities (SQL Server):** after adding the column, run the script below to align historical entries with `IdentityEventsActivityLogConverter`. It updates only mismatches, including manually changed severities for known events, and leaves unknown event types and other columns unchanged. Password-reset request severity is determined by `Succeeded`. Back up the database and schedule the backfill off-peak, as it can block writes on large tables. This backfill is SQL Server-specific; the PostgreSQL script above only updates the schema.

```tsql
-- Backfill existing Identity activity logs to match IdentityEventsActivityLogConverter.
-- Run against the Identity SQL Server database after applying the EF schema migration
-- that adds Severity. Back up the database before running this script.
-- If ActivityLogOptions.DatabaseSchema is customized, replace [auth] below.
-- Known events are aligned even if their severity was manually changed; unknown events
-- and all other columns are left unchanged. Rerunning the script updates only mismatches.
-- ActivityLogSeverity: Low = 0, Medium = 1, High = 2.

SET NOCOUNT ON;
SET XACT_ABORT ON;

IF OBJECT_ID(N'[auth].[ActivityLog]', N'U') IS NULL
    THROW 50000, 'The [auth].[ActivityLog] table does not exist. Check the database and configured schema.', 1;

IF COL_LENGTH(N'[auth].[ActivityLog]', N'Severity') IS NULL
    THROW 50001, 'Apply the EF schema migration that adds ActivityLog.Severity before running this script.', 1;

DECLARE @EventSeverity TABLE (
    [EventType] nvarchar(256) NOT NULL PRIMARY KEY,
    [Severity] int NOT NULL
);

INSERT INTO @EventSeverity ([EventType], [Severity])
VALUES
    -- User events
    (N'UserCreatedEvent', 1),
    (N'UserDeletedEvent', 2),
    (N'UserBlockedEvent', 2),
    (N'UserUnBlockedEvent', 2),
    (N'UserUpdatedEvent', 1),
    (N'UserRolesChangedEvent', 2),
    (N'UserNameChangedEvent', 1),
    (N'UserEmailChangedEvent', 2),
    (N'AccountLockedEvent', 1),
    (N'ResetActionCounterEvent', 1),
    (N'ResetMfaEvent', 2),

    -- Administrative events
    (N'UserClaimAddedEvent', 2),
    (N'UserClaimUpdatedEvent', 2),
    (N'UserClaimDeletedEvent', 2),
    (N'UserApplicationAccessRevokedEvent', 2),
    (N'UserAllApplicationAccessRevokedEvent', 2),
    (N'UserPasswordRemovedEvent', 2),
    (N'RoleCreatedEvent', 1),
    (N'RoleUpdatedEvent', 0),
    (N'RoleDeletedEvent', 2),
    (N'ClaimTypeCreatedEvent', 0),
    (N'ClaimTypeUpdatedEvent', 0),
    (N'ClaimTypeDeletedEvent', 1),
    (N'ClientSecretAddedEvent', 2),
    (N'ClientSecretDeletedEvent', 2),
    (N'ClientThemeUpdatedEvent', 0),
    (N'IdentityResourceCreatedEvent', 1),
    (N'IdentityResourceUpdatedEvent', 0),
    (N'IdentityResourceClaimAddedEvent', 1),
    (N'IdentityResourceClaimDeletedEvent', 1),
    (N'IdentityResourceDeletedEvent', 1),
    (N'ApiResourceCreatedEvent', 1),
    (N'ApiResourceUpdatedEvent', 0),
    (N'ApiResourceDeletedEvent', 2),
    (N'ApiResourceClaimAddedEvent', 1),
    (N'ApiResourceClaimDeletedEvent', 1),
    (N'ApiResourceSecretAddedEvent', 2),
    (N'ApiResourceSecretDeletedEvent', 2),
    (N'ApiResourceScopeAddedEvent', 1),
    (N'ApiResourceScopeUpdatedEvent', 1),
    (N'ApiResourceScopeDeletedEvent', 1),
    (N'ApiResourceScopeClaimAddedEvent', 1),
    (N'ApiResourceScopeClaimDeletedEvent', 1),
    (N'ApiScopeCreatedEvent', 1),
    (N'ApiScopeUpdatedEvent', 0),
    (N'ApiScopeDeletedEvent', 1),
    (N'ApiScopeClaimAddedEvent', 1),
    (N'ApiScopeClaimDeletedEvent', 1),
    (N'SettingCreatedEvent', 1),
    (N'SettingUpdatedEvent', 1),
    (N'SettingDeletedEvent', 1),
    (N'SettingsImportedEvent', 1),
    (N'SettingsReplacedEvent', 1),

    -- User blacklist events
    (N'PhoneBlacklistedBlockedEvent', 1),
    (N'EmailBlacklistedBlockedEvent', 1),

    -- Authentication events (PasswordResetRequestEvent is handled separately below)
    (N'PasswordSetEvent', 2),
    (N'PasswordChangedEvent', 1),
    (N'TwoFactorPreferenceChangedEvent', 2),
    (N'EmailConfirmedEvent', 0),
    (N'PhoneNumberConfirmedEvent', 0),
    (N'UserRequestForEmailConfirmationEvent', 0),

    -- Device events
    (N'DeviceCreatedEvent', 1),
    (N'DeviceUpdatedEvent', 1),
    (N'DeviceDeletedEvent', 1),
    (N'DeviceTrustRequestedEvent', 2),

    -- Client events
    (N'ClientCreatedEvent', 2),
    (N'ClientUpdatedEvent', 2),
    (N'ClientDeletedEvent', 1);

DECLARE @FixedSeverityRows int;
DECLARE @PasswordResetRows int;

BEGIN TRY
    BEGIN TRANSACTION;

    UPDATE logEntry
    SET [Severity] = mapping.[Severity]
    FROM [auth].[ActivityLog] AS logEntry
    INNER JOIN @EventSeverity AS mapping ON mapping.[EventType] = logEntry.[EventType]
    WHERE logEntry.[Severity] <> mapping.[Severity] OR logEntry.[Severity] IS NULL;

    SET @FixedSeverityRows = @@ROWCOUNT;

    -- The converter assigns Low for successful requests and Medium for failed requests.
    UPDATE [auth].[ActivityLog]
    SET [Severity] = CASE WHEN [Succeeded] = 1 THEN 0 ELSE 1 END
    WHERE [EventType] = N'PasswordResetRequestEvent'
      AND ([Severity] <> CASE WHEN [Succeeded] = 1 THEN 0 ELSE 1 END OR [Severity] IS NULL);

    SET @PasswordResetRows = @@ROWCOUNT;

    COMMIT TRANSACTION;

    SELECT @FixedSeverityRows AS [FixedSeverityRowsUpdated],
           @PasswordResetRows AS [PasswordResetRowsUpdated];
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0
        ROLLBACK TRANSACTION;
    THROW;
END CATCH;
```

## [8.62.0]

### Fixed
- The activity log cleanup (`IActivityLogStore.Cleanup`) now works on PostgreSQL. It used `EF.Functions.DateDiffDay`, which only SQL Server can translate. The query is now chosen by `Database.ProviderName`: SQL Server keeps `DATEDIFF(day, ...)`, and PostgreSQL compares `CreatedAt` with a UTC midnight cutoff. Both delete the same rows.
