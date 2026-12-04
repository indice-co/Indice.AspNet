# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [8.67.0]
### Added
- Activity log severity (`Information = 0`, `Warning = 1`, `Error = 2`, `Critical = 3`), independent of the action outcome. The EF Core mapping adds a required integer `Severity` column with default `0` and an `IX_ActivityLog_Severity` index.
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

The scripts use the default `auth` schema; adjust it if `ActivityLogOptions.DatabaseSchema` is configured differently. Existing rows become `Information`; historical severities are not inferred from outcome or event type. Schedule the update off-peak for large tables because adding the column and building the index can block writes.

## [8.62.0]

### Fixed
- The activity log cleanup (`IActivityLogStore.Cleanup`) now works on PostgreSQL. It used `EF.Functions.DateDiffDay`, which only SQL Server can translate. The query is now chosen by `Database.ProviderName`: SQL Server keeps `DATEDIFF(day, ...)`, and PostgreSQL compares `CreatedAt` with a UTC midnight cutoff. Both delete the same rows.
