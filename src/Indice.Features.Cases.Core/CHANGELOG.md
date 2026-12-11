# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]
### Added removal of an attachment by the customer
- New endpoint in the My cases API, for the owner of the case and the co-owners with the `Contributor` permission or higher:
  `DELETE /my/cases/{caseId}/attachments/{attachmentId}` answers `204 No Content`, or `404 Not Found` when the case has no such
  attachment.
- It answers `400 Bad Request` when:
  - the case is submitted and the workflow does not wait on an edit for the owner (an `Await Edit` with "Allow Owner"). A draft
    always takes it. This is the rule of the upload, `POST /my/cases/{caseId}/attachments`;
  - the attachment was not uploaded by a customer. The owner and the co-owners remove each other's files; a file that the
    back-office, the integration API or a workflow added stays;
  - the published data of the case (`PublicDataId`) mention the id of the attachment. Only the version that is published now is
    checked: a file that an older version mentions can be removed, and that version then points to a file that is gone.
- The attachment is removed with the comment of its upload, so the entry leaves both timelines, and with its file when a file
  service stores the attachments. A file that could not be deleted is logged and left behind, as when a draft is discarded.
- The data of the case are not changed. A draft that still names the removed file in a field keeps the id until the customer
  saves the form again.
- No event is published.
- New service method `IMyCaseService.DeleteAttachment(caseId, attachmentId)`. It has the last two checks, not the first: the caller
  checks that the case can be edited at this point.
- The `my` OpenAPI document has one new operation, with the `MyCases` tag. Regenerate the client of a customer portal to use it.

### Added owner approval of a case
- A workflow decides when the owner of a case approves or rejects it. The `Await Approval` activity
  (`Indice.Features.Cases.Workflows`) has a new checkbox, "Allow Owner" (`AllowOwner`), off by default.
- New endpoint in the My cases API, for the owner of the case and the co-owners with the `Contributor` permission or higher:
  `POST /my/cases/{caseId}/approve` takes an `ApprovalRequest` (`action`: `Approve` or `Reject`, optional `comment`) and answers
  `204 No Content`. It resumes the `Await Approval` as the back-office approval does: the workflow records the approval and continues
  from the "Approve" or "Reject" outcome. It answers `400 Bad Request` when the workflow does not wait on an approval for the owner,
  or did not accept it.
- The owner and every co-owner that can contribute decide. "Role" and "Block previous approver" of the activity are for the
  back-office and are not used on an approval with "Allow Owner": the one that decided last can decide again.
- The comment of the owner is shown to the customer only when "Send approval comment to customer" of the activity has the action
  ticked, as for a back-office approval.
- After the workflow accepts the approval, the latest data of the case is published (`PublicDataId = DataId`), as after an edit or
  an action of the owner.
- `GET /my/cases/{caseId}/actions` now sets `HasApproval` when the workflow waits on an approval for the owner.
- An approval with "Allow Owner" is for the owner only. The back-office gets `HasApproval` false from
  `GET /manage/cases/{caseId}/actions` and `POST /manage/cases/{caseId}/approve` refuses it, also for an admin. Do not put a second
  `Await Approval` next to it: the workflow cannot tell two approvals of the same case apart.
- Nothing else changes for the back-office on an `Await Approval` without the setting, and a workflow instance that was already
  waiting before the upgrade keeps its approval for the back-office. The setting applies from the next time the activity is reached.
- The workflow host returns the setting with each approval bookmark (`allowOwner`). When the cases server and the workflow host are
  deployed separately, upgrade both: a workflow host of an older version gives the owner no approval.
- The `my` OpenAPI document has one new operation, with the `MyWorkflowInvoker` tag. Regenerate the client of a customer portal to use it.

### Added owner edit of a submitted case
- A workflow decides when the owner of a case can edit it after it is submitted. The `Await Edit` activity
  (`Indice.Features.Cases.Workflows`) has a new checkbox, "Allow Owner" (`AllowOwner`), off by default.
- New endpoint in the My cases API, for the owner of the case and the co-owners with the `Contributor` permission or higher:
  `POST /my/cases/{caseId}/edit` takes an `EditCaseRequest` (`data`) and answers `204 No Content`. It resumes the `Await Edit` as
  the back-office edit does: the workflow saves the data and continues from the "Save" outcome. It answers `400 Bad Request` when the
  workflow does not wait on an edit for the owner, or did not accept it.
- The owner edits the fields of the owner's schema, the `frontend` one when the case type has a schema per side. Of the request only
  the top-level properties that this schema names (in its `properties`) are taken, and one that the request leaves out is removed.
  Every other top-level property of the case stays as it was, whatever the request sends for it: a field of the back-office, or one
  that a workflow added. Declare the owner's fields in the `properties` of the schema: a schema that names none (for example one made
  only of `allOf` or `$ref`) cannot tell the fields apart, and the request then replaces the whole data.
- After the workflow accepts the edit, the latest data of the case is published (`PublicDataId = DataId`), so the owner reads back what
  was saved.
- `GET /my/cases/{caseId}/actions` now sets `HasEdit` when the workflow waits on an edit for the owner.
- An edit with "Allow Owner" is for the owner only. The back-office gets `HasEdit` false from `GET /manage/cases/{caseId}/actions` and
  `POST /manage/cases/{caseId}/edit` refuses it, also for an admin, so the "Role" of the activity is not used. Do not put a second
  `Await Edit` next to it: the workflow cannot tell two edits of the same case apart.
- **Breaking** for a customer portal that changes a submitted case:
  - `PUT /my/cases/{caseId}` is for a draft only. For a submitted case it answers `400 Bad Request`: use the new edit endpoint.
  - `POST /my/cases/{caseId}/attachments` answers `400 Bad Request` for a submitted case, unless the workflow waits on an edit for the
    owner. A customer that sends a file on a submitted case (for example an answer in the timeline) needs an `Await Edit` with
    "Allow Owner" at that point of the workflow. A draft takes files as before.
  - The services are not changed: `IMyCaseService.UpdateData` and `IMyCaseMessageService.Send` have no such check.
- **Fixed** the author of an edit. `Await Edit` saved the new data version, and its comment, under the name of whoever acted on the
  case before the edit. It now saves them under the name of the one who edits. This also changes the back-office edits.
- **Fixed** the author of a triggered action, in the same way. `Await Action` saved its comment ("Action ... executed successfully")
  under the name of whoever acted on the case before. It now saves it under the name of the one who triggers the action. This also
  changes the back-office triggers. A workflow that sets `RunAsSystemUser` keeps the system user as the author, for both.
- Otherwise nothing changes for the back-office on an `Await Edit` without the setting, and a workflow instance that was already waiting before
  the upgrade keeps its edit for the back-office. The setting applies from the next time the activity is reached.
- The workflow host returns the setting with each edit bookmark (`allowOwner`). When the cases server and the workflow host are deployed
  separately, upgrade both: a workflow host of an older version gives the owner no edit. `Integration/WorkflowHttpClient.cs` of the
  server needs to be regenerated; until then a partial in `WorkflowHttpServiceClient.Extensions.cs` stands in for the property.
- The `my` OpenAPI document has one new operation, with the `MyWorkflowInvoker` tag. Regenerate the client of a customer portal to use it.

### Added owner-triggered workflow actions
- A workflow decides which of its custom actions the owner of a case can trigger. The `Await Action` activity
  (`Indice.Features.Cases.Workflows`) has a new checkbox, "Allow Owner" (`AllowOwner`), off by default.
- An action with "Allow Owner" is for the owner only. The back-office does not get it from `GET /manage/cases/{caseId}/actions` and
  `POST /manage/cases/{caseId}/trigger-action` refuses it, also for an admin, so the "Role" of the activity is not used. A case that
  waits only on such an action moves when the customer acts: to let the back-office move it too, put a second `Await Action`, or a
  timer, next to it in the workflow.
- Two new endpoints in the My cases API. Both are for the owner of the case and the co-owners with the `Contributor` permission or higher:
  - `GET /my/cases/{caseId}/actions` returns the actions that the workflow is waiting on and allows the owner to trigger. The response
    is a `CaseActions`, the same type that the back-office gets: the actions are in `CustomActions`, which is empty when there is none,
    also for a draft case. `HasAssignment` and `HasUnassignment` are always `false`.
  - `POST /my/cases/{caseId}/trigger-action` takes an `ActionRequest` (`id`, optional `value`) and answers `204 No Content`. It answers
    `400 Bad Request` when the action is not waiting, is not allowed to the owner, or the workflow did not accept it.
- After the workflow accepts an action that the owner triggered, the latest data of the case is published (`PublicDataId = DataId`), so
  the owner reads back what was sent. This also publishes a version that the back-office saved privately, if it is the latest one.
- "Resubmit a returned case" needs no endpoint of its own: add an `Await Action` with "Allow Owner" at the checkpoint where the case
  waits for the customer's corrections. For the corrections themselves the workflow gives the customer an `Await Edit` with
  "Allow Owner" (see above): the customer edits the data (`POST /my/cases/{caseId}/edit`) and triggers the action.
- Nothing changes for the existing workflows, and for the back-office on actions without the setting. A workflow definition without
  the setting, and a workflow instance that was already waiting before the upgrade, give the owner no actions. The setting applies from
  the next time the activity is reached.
- The workflow host returns the setting with each custom action (`allowOwner`). When the cases server and the workflow host are deployed
  separately, upgrade both: a workflow host of an older version gives the owner no actions.
- The `my` OpenAPI document has two new operations. Regenerate the client of a customer portal to use them. The list operation has the
  `MyCases` tag. The trigger operation has a new tag, `MyWorkflowInvoker`, as the back-office one has `AdminWorkflowInvoker`: a client
  that is generated with one class per tag gets a new class for it.

### Added attachment scan status and antivirus gating
- Every case attachment has a scan status, `AttachmentScanStatus`: `Pending`, `Safe`, `Unsafe` or `ScanFailed`. It is stored with the time
  of the scan and a description from the scanner (the name of the threat, why the scan failed).
- The feature is off by default and nothing changes while it is off. Turn it on with `AttachmentScanning`, in `AddCaseServer` or `AddCasesCore`:

  | Option | Default | Effect |
  |---|---|---|
  | `Enabled` | `false` | Only attachments marked `Safe` can be downloaded or inlined. |
  | `RequiredScope` | `cases:scan` | The scope a scanner needs to call the scan status endpoint. |

- A new attachment is always stored as `Pending`, whether scanning is enabled or not, until a scanner sets its status. While scanning is
  disabled the status is recorded but never checked.
- With scanning enabled:
  - Every download of an attachment that is not `Safe` answers `409 Conflict` with problem details, in the My cases API, the Manage cases API
    (the back-office included) and the workflow integration API.
  - The case details never inline the content of an attachment that is not `Safe`. Its metadata and status are still returned.
- Workflows (`Indice.Features.Cases.Workflows`), with scanning enabled:
  - `ICasesManager.GetAttachment` throws an `ApiException` with status code 409 for an attachment that is not `Safe`. An activity that
    does not handle it faults.
  - The `Get Case Details` activity with "Include attachment binary data" returns the attachments that are not `Safe` without their
    content and without an error. Check the `ScanStatus` of each attachment.
  - The files a workflow adds (`ICasesManager.AttachFile`, a message with a file) are scanned like any other upload. They are `Pending`
    until a scanner reports.
- The back-office UI has its own switch, `CasesUIOptions.AttachmentScanningEnabled` in `UseCasesUI`. Set it together with `Enabled`:
  it makes the UI mark the files that are not `Safe` and disable their download buttons.
- The scanner is wired by the host. Nothing scans an attachment by default. A scanner reports the status in either of two ways:
  - Over HTTP: `PUT /attachments/{attachmentId}/scan-status` with `{ "status": "Safe", "description": "..." }`. The caller must be a
    system client with the `cases:scan` scope.
  - From code: `ICaseAttachmentScanService.SetStatus`, for example from a handler of the `CaseAttachmentAddedEvent`.
- New events, handled with `AddCaseEventHandler`:
  - `CaseAttachmentAddedEvent` is published after a new attachment is stored, whether scanning is enabled or not. It carries the ids of
    the case and the attachment, the file name, the content type and the size, not the content.
  - `CaseAttachmentScannedEvent` is published every time a scanner reports the status of an attachment, also when the status is the same
    as before. It carries the previous and reported status, the description and the scanner (the client id of the caller, or the
    scanner id given to `SetStatus`). The report is also logged. The attachment keeps the time and description of the latest report.
- The scan status is returned with the attachments of a case (`scanStatus`), with the attachment of a comment in both timelines (`scanStatus`),
  and with its description in the back-office attachment list (`scanDescription`).
- Before deploying to an existing database, run the matching one-time script below, even when scanning is disabled.
  Replace the `case` schema if necessary. It adds the columns and marks the existing attachments `Safe` (`1`), with a description
  that says they predate scanning.

```sql
-- SQL Server
ALTER TABLE [case].[Attachment] ADD
    [ScanStatus] int NOT NULL CONSTRAINT [DF_Attachment_ScanStatus] DEFAULT 0,
    [ScannedAt] datetimeoffset NULL,
    [ScanDescription] nvarchar(max) NULL;
GO
UPDATE [case].[Attachment] SET [ScanStatus] = 1, [ScanDescription] = N'Uploaded before attachment scanning.';
```

```sql
-- PostgreSQL
ALTER TABLE "case"."Attachment"
    ADD COLUMN "ScanStatus" integer NOT NULL DEFAULT 0,
    ADD COLUMN "ScannedAt" timestamp with time zone NULL,
    ADD COLUMN "ScanDescription" text NULL;
UPDATE "case"."Attachment" SET "ScanStatus" = 1, "ScanDescription" = 'Uploaded before attachment scanning.';
```

- A host that owns its EF migrations does not run the script. It generates a migration (`dotnet ef migrations add`), which adds the three
  columns with the status defaulting to `0` (`Pending`). Add the line of your database at the end of the generated `Up` method, after
  the `AddColumn` calls, so that the existing attachments become `Safe` instead of staying `Pending`. `Down` needs nothing extra.

```csharp
// SQL Server
migrationBuilder.Sql("UPDATE [case].[Attachment] SET [ScanStatus] = 1, [ScanDescription] = N'Uploaded before attachment scanning.'");
// PostgreSQL
migrationBuilder.Sql("UPDATE \"case\".\"Attachment\" SET \"ScanStatus\" = 1, \"ScanDescription\" = 'Uploaded before attachment scanning.'");
```

- When `Enabled` is turned on later, the attachments that were uploaded in the meantime are `Pending` and are refused until they are
  scanned. To accept them as they are, run the update above once more, limited to `WHERE [ScanStatus] = 0`.

### Added the timeline, comments and attachments of a case to the My cases API
- New endpoints. The customer must be the owner or a co-owner of the case; the permission each one needs is in the table of the
  co-owners section below.
  - `GET /my/cases/{caseId}/timeline` returns the public timeline of the case, newest first: the public checkpoints and the public
    comments, each comment with the comment it replies to and its attachment. `filter` limits it to `Comments` or `Checkpoints`.
    A draft has an empty timeline.
  - `POST /my/cases/{caseId}/comments` adds a comment, with `{ "comment": "...", "replyToCommentId": "..." }`. The `replyToCommentId`
    is optional and must be a public comment of the same case. The comment has up to `CustomerCommentMaxLength` characters, 4000 by
    default.
  - `GET /my/cases/{caseId}/attachments` lists the attachments of the case without their content, whatever their scan status.
  - `GET /my/cases/{caseId}/attachments/{attachmentId}` downloads an attachment.
  - `DELETE /my/cases/{caseId}` discards a draft. A submitted case cannot be deleted.
- What a customer adds is always public and is marked as the customer's (`isCustomer`) in both timelines: a comment, and the timeline
  entry of an uploaded attachment. What the back-office adds is as before: a comment is private unless the request says otherwise, and
  the timeline entry of an upload is private.
- The customer timeline does not name the back-office. Its entries show the `CustomerTimelineStaffDisplayName` (`Case team` by default)
  as their author, without a user id or an email. The entries of a customer keep their author. To translate the display name, add a
  resource with that value as its name to the `CaseSharedResource` resources of the host.
- `GET /my/cases/{caseId}` takes `includeAttachmentData`, `true` by default; `false` leaves out the content of the attachments. It returns
  the `coOwners` of the case with their user id, names and permission only.
- Changes that can affect existing code:
  - `POST /my/cases/{caseId}/attachments` now applies the upload limits of `ConfigureLimitUpload`, like the upload of the back-office.
    A file that it used to accept can be refused.
  - The timeline entry of a customer upload used to be private. It is now public, so the other customers of the case see it.
  - `POST /my/cases` refuses the `Managed` channel, and its legacy name `Agent`, with a validation problem. A customer cannot reach a case
    of that channel.
  - `GET /my/cases/{caseId}/download` answers `404` when there is no such case.
  - `IMyCaseService` has the new members `GetTimeline`, `GetAttachments`, `GetAttachment` and `DeleteDraft`, and a `GetCaseById`
    overload that takes `includeAttachmentData`.

### Added co-owners and contact permissions for cases
- A case can have co-owners: other customers that work on the same case next to its owner. The back-office adds and removes them;
  customers cannot do that themselves.
- Every co-owner has a permission on the case, `ContactPermission`, that decides what the co-owner can do through the My cases API:

  | Permission | Allows |
  |---|---|
  | `Reader` | View the case, its attachments, timeline, PDF and co-owners. |
  | `Contributor` | Everything a reader can, plus comment, edit the data, upload attachments and submit. |
  | `Owner` | Everything a contributor can, plus discard the case while it is a draft. |

  The owner of a case can always do everything and has no permission to set. A co-owner gets `Reader` unless the request says otherwise.
  Only the owner and the co-owners take part in a case. Having created it gives no permission on its own.
- The customer's list of cases (`GET /my/cases`) now includes the cases that the customer co-owns.
- New and changed endpoints in the Manage cases API. The first three need the administrator access level (`CasesAdministrator` role, admin or system client):
  - `POST /manage/cases/{caseId}/co-owners` adds a co-owner. The request carries the contact as `coOwner` and the `permission` next to it.
    A user that already is a co-owner of the case is refused.
  - `PUT /manage/cases/{caseId}/co-owners` changes the permission of a co-owner. The request carries the `userId` of the co-owner and
    the `permission`; the contact details stay as they were when the co-owner was added.
  - `DELETE /manage/cases/{caseId}/co-owners/{userId}` removes a co-owner.
  - `GET /manage/cases/{caseId}/co-owners` lists the co-owners with their contact details, permission and who added them.
  - `GET /manage/cases/{caseId}` now returns the `coOwners` of the case.
- New endpoint in the My cases API: `GET /my/cases/{caseId}/co-owners` lists the co-owners with their names and permission.
- A co-owner cannot be the owner of the case.
- The `CaseCoOwnerAddedEvent` and `CaseCoOwnerRemovedEvent` are published when a co-owner is added and removed, and the
  `CaseCoOwnerPermissionChangedEvent` when the back-office changes the permission of a co-owner. They carry the case id,
  the user id of the customer and who made the change. Handle them with `AddCaseEventHandler`.
- `CasesAccessOwnerHandler` caches whether a customer may call an endpoint of a case, in the registered `IDistributedCache`, for five
  minutes. Using the answer does not extend it. The case server handles the three events above to remove what is cached for that customer,
  so a change of the back-office takes effect on the next request. That holds while the events are handled as part of the request, which
  the default `IPlatformEventService` does, and while the instances of the host share the cache. With the in-memory cache and more than
  one instance, the other instances keep their answer until it expires. Register a shared distributed cache to avoid that. A request that
  is being authorized at the moment of the change can still cache the previous answer, for five minutes at most.
- Changes that can affect existing code:
  - The owner of a case that someone else created can now edit its data and upload attachments. That used to work for the creator only.
  - The user that created a case no longer reaches it through the My cases API unless that user is also its owner or a co-owner.
  - `IAdminCaseService` has the new members `GetCoOwners`, `AddCoOwner`, `UpdateCoOwner` and `RemoveCoOwner`, and `IMyCaseService` has `GetCoOwners`.
- Before deploying to an existing database, run the matching one-time script below. Replace the `case` schema if necessary.

```sql
-- SQL Server
BEGIN TRANSACTION;
CREATE TABLE [case].[CaseCoOwner] (
    [CaseId] uniqueidentifier NOT NULL,
    [UserId] nvarchar(64) NOT NULL,
    [Reference] nvarchar(128) NULL,
    [FirstName] nvarchar(128) NULL,
    [LastName] nvarchar(128) NULL,
    [Tin] nvarchar(32) NULL,
    [Permission] int NOT NULL,
    [AddedById] nvarchar(64) NOT NULL,
    [AddedByName] nvarchar(128) NOT NULL,
    [AddedByEmail] nvarchar(128) NOT NULL,
    [AddedByWhen] datetimeoffset NOT NULL,
    CONSTRAINT [PK_CaseCoOwner] PRIMARY KEY ([UserId], [CaseId]),
    CONSTRAINT [FK_CaseCoOwner_Case_CaseId] FOREIGN KEY ([CaseId]) REFERENCES [case].[Case] ([Id]) ON DELETE CASCADE
);
CREATE INDEX [IX_CaseCoOwner_CaseId] ON [case].[CaseCoOwner] ([CaseId]);
COMMIT;
```

```sql
-- PostgreSQL
BEGIN;
CREATE TABLE "case"."CaseCoOwner" (
    "CaseId" uuid NOT NULL,
    "UserId" character varying(64) NOT NULL,
    "Reference" character varying(128) NULL,
    "FirstName" character varying(128) NULL,
    "LastName" character varying(128) NULL,
    "Tin" character varying(32) NULL,
    "Permission" integer NOT NULL,
    "AddedById" character varying(64) NOT NULL,
    "AddedByName" character varying(128) NOT NULL,
    "AddedByEmail" character varying(128) NOT NULL,
    "AddedByWhen" timestamp with time zone NOT NULL,
    CONSTRAINT "PK_CaseCoOwner" PRIMARY KEY ("UserId", "CaseId"),
    CONSTRAINT "FK_CaseCoOwner_Case_CaseId" FOREIGN KEY ("CaseId") REFERENCES "case"."Case" ("Id") ON DELETE CASCADE
);
CREATE INDEX "IX_CaseCoOwner_CaseId" ON "case"."CaseCoOwner" ("CaseId");
COMMIT;
```

### Changed the access rules of a case to be deleted with the case
- Discarding a draft now deletes its access rules too. Until now the database refused to delete a case that had an access rule, and
  the request failed.
- Before deploying to an existing database, run the matching one-time script below. Replace the `case` schema if necessary. A host that
  owns its EF migrations generates a migration instead.

```sql
-- SQL Server
BEGIN TRANSACTION;
ALTER TABLE [case].[AccessRule] DROP CONSTRAINT [FK_AccessRule_Case_R_CaseId];
ALTER TABLE [case].[AccessRule] ADD CONSTRAINT [FK_AccessRule_Case_R_CaseId]
    FOREIGN KEY ([R_CaseId]) REFERENCES [case].[Case] ([Id]) ON DELETE CASCADE;
COMMIT;
```

```sql
-- PostgreSQL
BEGIN;
ALTER TABLE "case"."AccessRule" DROP CONSTRAINT "FK_AccessRule_Case_R_CaseId";
ALTER TABLE "case"."AccessRule" ADD CONSTRAINT "FK_AccessRule_Case_R_CaseId"
    FOREIGN KEY ("R_CaseId") REFERENCES "case"."Case" ("Id") ON DELETE CASCADE;
COMMIT;
```

## [8.64.0]
### Added Azure Storage / file system support for the case attachments.
- The binary data of the case attachments can now be stored to a file service instead of the database. Only the attachment metadata
  are stored in the `Attachment` table and its `Data` column is left empty (`NULL`).
```csharp
builder.AddCaseServer(options => {
    options.UseFileServiceAzure(azure => azure.ConnectionStringName = "StorageConnection"); // container defaults to "{environment}-cases"
    // or
    options.UseFileServiceLocal(local => local.Path = "App_Data");
});
```
- Attachments already stored in the database keep being served from the `Data` column, so no data migration is needed.
- Before deploying this version, make the `Data` column nullable:
```sql
-- SQL Server
ALTER TABLE [case].[Attachment] ALTER COLUMN [Data] VARBINARY(MAX) NULL;
GO
-- PostgreSQL
ALTER TABLE "case"."Attachment" ALTER COLUMN "Data" DROP NOT NULL;
```

### Added PostgreSQL support for the cases db.
- The json functions (`JsonFunctions.JsonValue`, `CastToDate`, `CastToDouble`) used to filter and sort on the json columns (case data, metadata etc.) are now translated according to the configured database engine.
  On PostgreSQL they are translated to `jsonb_extract_path(column::jsonb, ...)` (returning NULL for objects and arrays, like `JSON_VALUE`) and `::timestamptz` / `::double precision` casts, while on SQL Server they keep using `JSON_VALUE` and `CONVERT`.
  Dates are compared in UTC regardless of the session `TimeZone`; json dates and filter values without an offset are treated as UTC.
  The engine is detected from the EF Core provider. Use `ModelBuilder.ApplyJsonFunctions(SqlDialect)` from `Indice.EntityFrameworkCore` to choose it explicitly in other contexts.
- The case `ReferenceNumber` sequence and the duplicate checkpoint type code check now work on PostgreSQL as well.
- To use PostgreSQL configure the db contexts through the existing delegates:
```csharp
builder.Services.AddCasesManagement(options => {
    options.ConfigureDbContext = (sp, db) => db.UseNpgsql(builder.Configuration.GetConnectionString("CasesDb"));
});
builder.AddCasesWorkflow(options => {
    options.ConfigureDbContext = (sp, db) => db.UseNpgsql(builder.Configuration.GetConnectionString("WorkflowDb"));
});
```
- Note that on PostgreSQL the `contains` filter operator is case sensitive, unless a case insensitive collation is used.

## [8.62.0]
### Added the `RelationKey` column to the `Case` table in cases db.
1. Before deploying this version, add the column and its index:
```sql
IF COL_LENGTH('case.Case', 'RelationKey') IS NULL
    ALTER TABLE [case].[Case]
    ADD [RelationKey] NVARCHAR(256) NULL;
GO

IF NOT EXISTS (SELECT 1 FROM [sys].[indexes] WHERE [name] = 'IX_Case_RelationKey' AND [object_id] = OBJECT_ID('[case].[Case]'))
    CREATE NONCLUSTERED INDEX [IX_Case_RelationKey]
        ON [case].[Case]([RelationKey] ASC);
GO
```
2. Once this version is live, fill the column from the `ExternalCorrelationKey` metadata entry of the existing cases. The metadata
   entry stays as is. The script only fills empty columns, so it can be run again, e.g. for the cases an older instance created meanwhile.
```sql
UPDATE c
SET c.[RelationKey] = m.[Value]
FROM [case].[Case] AS c
CROSS APPLY (SELECT CASE WHEN ISJSON(c.[Metadata]) = 1 THEN JSON_VALUE(c.[Metadata], '$.ExternalCorrelationKey') END AS [Value]) AS m
WHERE c.[RelationKey] IS NULL
  AND LTRIM(RTRIM(m.[Value])) <> ''
  AND LEN(m.[Value]) <= 256;
GO
```
3. Cases whose metadata entry is longer than 256 characters are left out; list them with:
```sql
SELECT c.[Id], m.[Value]
FROM [case].[Case] AS c
CROSS APPLY (SELECT CASE WHEN ISJSON(c.[Metadata]) = 1 THEN JSON_VALUE(c.[Metadata], '$.ExternalCorrelationKey') END AS [Value]) AS m
WHERE LEN(m.[Value]) > 256;
```

### Added
- Cases have a `relationKey` (up to 256 characters) that relates them: `GET /manage/cases/{caseId}/related-cases` returns the
  cases with the same key. It used to live only in the case metadata as `ExternalCorrelationKey`, and both ways keep working:
  - `POST /manage/cases` and `POST /my/cases` take it as `relationKey` or as the `ExternalCorrelationKey` metadata entry.
    The two are kept equal: the value lands in both, and `relationKey` wins when a request sends different values.
  - `PATCH /manage/cases/{caseId}/metadata` and `PATCH /manage/workflow-integration/{caseId}/metadata` with an `ExternalCorrelationKey`
    entry set it too (an empty value clears it). A key longer than 256 characters is rejected with a validation problem.
  - `GET /manage/cases` filters it with `relationKeys` (`eq`, `neq`, `contains`). The
    `metadata.ExternalCorrelationKey` filter clauses of `GET /manage/cases` and `GET /my/cases` are answered from the column too.
  - `CasePartial`, `Case` and `MyCasePartial` return it as `relationKey`, next to the unchanged `metadata`.
  - `IAdminCaseService.CreateDraft` and `IMyCaseService.CreateDraft` take an optional `relationKey`.
- `GET /manage/cases/{caseId}/data/versions` returns the stored versions of the case data as a paged `ResultSet`, newest first, with who saved it
  and when, and whether it is the current (`isCurrent`) and the customer-visible (`isPublic`) data. It takes the plain `ListOptions`
  (`page`, `size`, and `search`, which matches the name or email of the user who saved a version). An unknown case returns an empty set.
  Needs read access to the case. `IAdminCaseService.GetDataVersions(caseId, options)` backs it.
- `GET /manage/reports` takes an optional `channel`
  The `Agent*` / `Customer*` report tags remain, as the `Managed` / `External` channel reports.
- Administrators (`CasesAdministrator`, admins and system clients) edit case relations and groups:
  - `PUT /manage/cases/{caseId}/relation-key` (`relationKey`) changes the key of the case only: it joins the cases with the new key
    and leaves the cases of its old key, which stay related to each other. An empty key takes it out of any relation; unlike the
    metadata `PATCH`, it also clears the `ExternalCorrelationKey` entry.
  - `POST /manage/cases/{caseId}/related-cases` (`caseIds`) gives those cases the key of the case; a case that shared another key
    leaves that relation. The case must have a key (business error otherwise).
  - `DELETE /manage/cases/{caseId}/related-cases/{relatedCaseId}` clears the key of a related case.
  - `PUT /manage/cases/{caseId}/group` (`groupId`, up to 128 characters, empty clears it) changes the group of the case.
    The group takes part in the access rules, so this changes who can access the case.
  - `IAdminCaseService.UpdateRelationKey`, `AddRelatedCases`, `RemoveRelatedCase` and `UpdateGroup` back them.
### Changed
- The default case channels are renamed: `Agent` is now `Managed` (cases created through the manage API) and `Customer`
  is now `External` (cases created through the my API). No migration: the old names stay on the cases already stored
  and count as the new ones everywhere a channel is compared (reports, which cases a customer can open, the
  `case-channel` UI schema option). The workflow `Get Channel` activity returns `Managed` / `External` for them too,
  so workflow definitions that compare its output with `Agent` / `Customer` must compare with `Managed` / `External`.
- `POST /manage/cases` creates the case with the request's `channel` (any name, up to 128 characters) instead of always
  `Agent`; it defaults to `Managed`. The request is now validated like the one of `POST /my/cases`.

## [8.59.0] - 2026-10-20
### The following unique index was added to the `case` schema in cases db.
```sql
CREATE UNIQUE NONCLUSTERED INDEX [IX_CheckpointType_CaseTypeId_Code]
    ON [case].[CheckpointType]([CaseTypeId] ASC, [Code] ASC);
GO
```

### Change type of ReferenceNumber column in Case table
```sql
BEGIN
    ALTER TABLE [case].[Case]
    ALTER COLUMN ReferenceNumber NVARCHAR(128);
END;
GO
```

### For performance reasons, the following index were added to the `case` schema in cases db.
```sql
CREATE NONCLUSTERED INDEX [IX_Case_GroupId]
    ON [case].[Case]([GroupId] ASC);
GO

CREATE NONCLUSTERED INDEX
    [IX_Case_ReferenceNumber_CaseTypeId]
ON [case].[Case]
(
    [ReferenceNumber],
    [CaseTypeId]
)
GO
```

### Added
- `GET {prefix}/manage/dashboard/metrics` (`IAdminDashboardService`): back-office dashboard figures in one call, computed over the cases the
  user can see with the same visibility rules as the case list. Returns case counts per status, open cases assigned to the current user,
  unassigned and stale open cases, cases created this week vs. the previous week and daily intake. Optional query parameters:
  `intakeDays` (1-90, default 14) and `staleAfterDays` (1-365, default 7). Days are server calendar days.


## [8.1.0] - 2025-06-15
### For performance reasons, the following indexes were added to the `case` schema in cases db.
```sql

ALTER TABLE [case].[AccessRule] WITH NOCHECK
    ADD CONSTRAINT [FK_AccessRule_Case_R_CaseId] FOREIGN KEY ([R_CaseId]) REFERENCES [case].[Case] ([Id]);

GO
CREATE NONCLUSTERED INDEX [IX_Attachment_CaseId]
    ON [case].[Attachment]([CaseId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_Case_CaseTypeId]
    ON [case].[Case]([CaseTypeId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_Case_CheckpointId]
    ON [case].[Case]([CheckpointId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_Case_DataId]
    ON [case].[Case]([DataId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_Case_PublicCheckpointId]
    ON [case].[Case]([PublicCheckpointId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_Case_PublicDataId]
    ON [case].[Case]([PublicDataId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_CaseApproval_CaseId]
    ON [case].[CaseApproval]([CaseId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_CaseApproval_CommentId]
    ON [case].[CaseApproval]([CommentId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_CaseData_CaseId]
    ON [case].[CaseData]([CaseId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_CaseType_CategoryId]
    ON [case].[CaseType]([CategoryId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_CaseType_Code]
    ON [case].[CaseType]([Code] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_Checkpoint_CaseId]
    ON [case].[Checkpoint]([CaseId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_Checkpoint_CheckpointTypeId]
    ON [case].[Checkpoint]([CheckpointTypeId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_AccessRule_R_CaseId]
    ON [case].[AccessRule]([R_CaseId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_AccessRule_R_CaseTypeId]
    ON [case].[AccessRule]([R_CaseTypeId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_AccessRule_R_CheckpointTypeId]
    ON [case].[AccessRule]([R_CheckpointTypeId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_CheckpointType_CaseTypeId_Code]
    ON [case].[CheckpointType]([CaseTypeId] ASC, [Code] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_Comment_AttachmentId]
    ON [case].[Comment]([AttachmentId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_Comment_CaseId]
    ON [case].[Comment]([CaseId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_NotificationSubscription_Email]
    ON [case].[NotificationSubscription]([Email] ASC);
GO
```


### For performance reasons, the following indexes were added to the `elsa` schema in workdlow DB.
```sql

-- [Elsa].[Bookmarks]
CREATE NONCLUSTERED INDEX [IX_Bookmark_ActivityId]
    ON [Elsa].[Bookmarks]([ActivityId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_Bookmark_ActivityType]
    ON [Elsa].[Bookmarks]([ActivityType] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_Bookmark_ActivityType_TenantId_Hash]
    ON [Elsa].[Bookmarks]([ActivityType] ASC, [TenantId] ASC, [Hash] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_Bookmark_CorrelationId]
    ON [Elsa].[Bookmarks]([CorrelationId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_Bookmark_Hash]
    ON [Elsa].[Bookmarks]([Hash] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_Bookmark_Hash_CorrelationId_TenantId]
    ON [Elsa].[Bookmarks]([Hash] ASC, [CorrelationId] ASC, [TenantId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_Bookmark_TenantId]
    ON [Elsa].[Bookmarks]([TenantId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_Bookmark_WorkflowInstanceId]
    ON [Elsa].[Bookmarks]([WorkflowInstanceId] ASC);
GO



---[Elsa].[Triggers]
CREATE NONCLUSTERED INDEX [IX_Trigger_ActivityId]
    ON [Elsa].[Triggers]([ActivityId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_Trigger_ActivityType]
    ON [Elsa].[Triggers]([ActivityType] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_Trigger_ActivityType_TenantId_Hash]
    ON [Elsa].[Triggers]([ActivityType] ASC, [TenantId] ASC, [Hash] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_Trigger_Hash]
    ON [Elsa].[Triggers]([Hash] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_Trigger_Hash_TenantId]
    ON [Elsa].[Triggers]([Hash] ASC, [TenantId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_Trigger_TenantId]
    ON [Elsa].[Triggers]([TenantId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_Trigger_WorkflowDefinitionId]
    ON [Elsa].[Triggers]([WorkflowDefinitionId] ASC);
GO


--[Elsa].[WorkflowDefinitions]
CREATE UNIQUE NONCLUSTERED INDEX [IX_WorkflowDefinition_DefinitionId_VersionId]
    ON [Elsa].[WorkflowDefinitions]([DefinitionId] ASC, [Version] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_WorkflowDefinition_IsLatest]
    ON [Elsa].[WorkflowDefinitions]([IsLatest] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_WorkflowDefinition_IsPublished]
    ON [Elsa].[WorkflowDefinitions]([IsPublished] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_WorkflowDefinition_Name]
    ON [Elsa].[WorkflowDefinitions]([Name] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_WorkflowDefinition_Tag]
    ON [Elsa].[WorkflowDefinitions]([Tag] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_WorkflowDefinition_TenantId]
    ON [Elsa].[WorkflowDefinitions]([TenantId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_WorkflowDefinition_Version]
    ON [Elsa].[WorkflowDefinitions]([Version] ASC);
GO

--[Elsa].[WorkflowExecutionLogRecords]

CREATE NONCLUSTERED INDEX [IX_WorkflowExecutionLogRecord_ActivityId]
    ON [Elsa].[WorkflowExecutionLogRecords]([ActivityId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_WorkflowExecutionLogRecord_ActivityType]
    ON [Elsa].[WorkflowExecutionLogRecords]([ActivityType] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_WorkflowExecutionLogRecord_TenantId]
    ON [Elsa].[WorkflowExecutionLogRecords]([TenantId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_WorkflowExecutionLogRecord_Timestamp]
    ON [Elsa].[WorkflowExecutionLogRecords]([Timestamp] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_WorkflowExecutionLogRecord_WorkflowInstanceId]
    ON [Elsa].[WorkflowExecutionLogRecords]([WorkflowInstanceId] ASC);
GO


---[Elsa].[WorkflowInstances]
CREATE NONCLUSTERED INDEX [IX_WorkflowInstance_ContextId]
    ON [Elsa].[WorkflowInstances]([ContextId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_WorkflowInstance_ContextType]
    ON [Elsa].[WorkflowInstances]([ContextType] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_WorkflowInstance_CorrelationId]
    ON [Elsa].[WorkflowInstances]([CorrelationId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_WorkflowInstance_CreatedAt]
    ON [Elsa].[WorkflowInstances]([CreatedAt] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_WorkflowInstance_DefinitionId]
    ON [Elsa].[WorkflowInstances]([DefinitionId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_WorkflowInstance_DefinitionVersionId]
    ON [Elsa].[WorkflowInstances]([DefinitionVersionId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_WorkflowInstance_FaultedAt]
    ON [Elsa].[WorkflowInstances]([FaultedAt] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_WorkflowInstance_FinishedAt]
    ON [Elsa].[WorkflowInstances]([FinishedAt] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_WorkflowInstance_LastExecutedAt]
    ON [Elsa].[WorkflowInstances]([LastExecutedAt] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_WorkflowInstance_Name]
    ON [Elsa].[WorkflowInstances]([Name] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_WorkflowInstance_TenantId]
    ON [Elsa].[WorkflowInstances]([TenantId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_WorkflowInstance_WorkflowStatus]
    ON [Elsa].[WorkflowInstances]([WorkflowStatus] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_WorkflowInstance_WorkflowStatus_DefinitionId]
    ON [Elsa].[WorkflowInstances]([WorkflowStatus] ASC, [DefinitionId] ASC);
GO

CREATE NONCLUSTERED INDEX [IX_WorkflowInstance_WorkflowStatus_DefinitionId_Version]
    ON [Elsa].[WorkflowInstances]([WorkflowStatus] ASC, [DefinitionId] ASC, [Version] ASC);
GO
```

## [8.0.0] - [2024-02-02]
### Added
- Add commentsEnabled option to caseTypeConfig, setting this to false allows for the comment input field to be hidden when an approver approves/rejects a case
- Rename columns in Case table from Customer to Owner and Addition of OwnerTin
```sql
EXEC sp_rename '[case].[Case].[CustomerUserId]', 'OwnerUserId', 'COLUMN';
EXEC sp_rename '[case].[Case].[CustomerCustomerId]', 'OwnerReference', 'COLUMN';
EXEC sp_rename '[case].[Case].[CustomerFirstName]', 'OwnerFirstName', 'COLUMN';
EXEC sp_rename '[case].[Case].[CustomerLastName]', 'OwnerLastName', 'COLUMN';

ALTER TABLE [case].[Case]
ADD  OwnerTin NVARCHAR(32) NULL
```
- Initialise Column OwnerTin with TaxId from Metadata
```sql
--Update OwnerTin where TaxId exists in json
UPDATE [case].[Case]
SET [OwnerTin] = JSON_VALUE(Metadata, '$.TaxId')
WHERE [OwnerTin] IS NULL
AND JSON_VALUE(Metadata, '$.TaxId') IS NOT NULL


--Update OwnerTin where taxId exists in json
UPDATE [case].[Case]
SET [OwnerTin] = JSON_VALUE(Metadata, '$.taxId')
WHERE [OwnerTin] IS NULL
AND JSON_VALUE(Metadata, '$.taxId') IS NOT NULL


--Check records not updated
SELECT cs.ID,[OwnerUserId]
	  ,[OwnerTin]
	  ,Metadata
FROM [case].[Case] as cs
WHERE [OwnerTin] IS NULL
```

## [7.44.0] - [2024-11-26]
### Added
- Add `PatchAdminCaseData` and `JsonPatchAdminCaseData` endpoints that enable merging and patching of case data. See https://indice.visualstudio.com/Platform/_wiki/wikis/Platform.wiki/1613/Patch-Case-Data-API

### Fixed
- `GetCases` endpoint correctly returns `DbCase.Data` instead of the complete `DbCase` when `include_data` filter is specified. This should not affect the UI.

## [7.43.1] - 2024-11-25
### Added
- Cases can now be related to other cases, the relation is based on the assigned `metadata.ExternalRelationKey`
- Now showing table with the related cases in the case details page

### Fixed
- Add CreatedBy Name, Id, Email on `IAdminCaseService.GetCases` method.

## [7.39.1] - 2024-11-08
### Fixed
- Calling `GetAttachmentByField` while a property is filled with an empty string will no longer be problematic. 

## [7.32.1] - 2024-10-22
### Added
 - `hideStatuses` case type configuration to hide timeline statuses. You can set it up by setting the flag to true like this: {"backoffice":{"hideStatuses": true}}

## [7.31.4] - 2024-10-15
### Added
 - Added mb-4 to the every element of the case details
 
### Fixed
 - "Choose file" button now respects readonly option set in layout

## [7.31.3] - 2024-10-15
### Fixed
 - Remove attachment button is now shown only when readonly is not true

## [7.31.2] - 2024-10-11
### Added
- `downloadToDisk` flag on layout file fields. Added proper handling of filenames. Now a file can be either opened in the browser or downloaded to the disk.
- `AddWorkflowAuthoriationPolicy` with a policy name `WorkflowPolicy`, to enforce authorization for elsa api and elsa razor pages.

### Action Required
- You need to add the `AddWorkflowAuthoriationPolicy` to your `AuthorizationConfig` file.

### Fixed
 - You can now edit attachments, regardless if your case is draft or not.
 - You can override an already uploaded attachment. The previous attachement is not removed (yet). 

## [7.31.1] - 2024-10-04
### Added
- Support for filter with user group extractd from claims.

### Changed
- You can now define get all rules for a specific `CaseId`.

### Fixed
- Query issue when both case & checkpoint were specfied but filtered only with one of them.
- Cases Search query & enchancments

## [7.28.5-beta01] - 2024-09-25
### Changed
- AccessRule for cases to enhance the existing member access functionality.
####  More specifically:
- You can now define access to a case based on aof rules that can be based on CaseType or CheckPoint or CaseId or CheckPoint & CaseId 
for a member based on either Role or  GroupId or UserId

### Migrations
Add 3 more columns to `CaseType` table.
```sql
--Optional Step fro back Up
--SELECT * INTO [case].[Member_Backup] FROM [case].[Member]
--Rename table
EXEC sp_rename 'case.Member', 'AccessRule';
--ADD New Columns
ALTER TABLE [case].[AccessRule]
ADD  
	R_CaseId uniqueIdentifier NULL,
	M_GroupId nvarchar(64)  NULL,
	M_UserId nvarchar(64)  NULL,
	AccessLevel INT NOT NULL DEFAULT(0),
	CreatedDate DateTimeOffset(7) NOT NULL
		CONSTRAINT D_caseMember_CreatedOn 
		DEFAULT (GETUTCDATE())--Optional Default-Constraint.
--Alter Existing Columns Names
EXEC sp_rename '[case].[AccessRule].RoleName',  'M_Role', 'COLUMN';
EXEC sp_rename '[case].[AccessRule].[CaseTypeId]',  'R_CaseTypeId', 'COLUMN';
EXEC sp_rename '[case].[AccessRule].[CheckpointTypeId]',  'R_CheckpointTypeId', 'COLUMN';
--Alter Existing Columns allow nulls
ALTER TABLE [case].AccessRule ALTER COLUMN R_CaseTypeId uniqueidentifier NULL
ALTER TABLE [case].AccessRule ALTER COLUMN R_CheckpointTypeId uniqueidentifier NULL
--Initialise Access level and fix data
UPDATE [case].AccessRule SET [R_CaseTypeId] = NULL, [AccessLevel] = 1

```


## [7.28.3] - 2024-08-30
### Added
- Added `GridColumnConfig` property to CaseType, you can change your `lib-list-view` to display custom columns.

#### More specifically:
You can edit a case type from the UI and put a json formatted string like the one below
Where `title` is the property name of the "cases" object in your translation file (for example: el.json)
Where `itemProperty` is the data location relative to the item in your `items` object returned from `GetCases`
Meaning `checkpointType.code` will fetch => `items[i].checkpointType.code`

```json
[
    {
        "title": "checkpointType",
        "itemProperty": "checkpointType.code"
    },
    {
        "title": "TaxId",
        "itemProperty": "metadata.TaxId"
    }
]
```

## [7.28.2] - 2024-08-29
### Added
- Filter AdminCaseTypes to ignore sending case types when `CanCreate` is `null`, preventing the creation of case types that shouldn't be created from admin role in cases-bo.

## [7.28.1] - 2024-08-01
### Added
- `AdminAddComment` to AdminCasesController, so you post comments to a case.

## [7.25.1] - 2024-07-22
### Added
- `PatchCaseMetadata` to AdminCasesController, so you can now update a case's metadata.
- `PatchCaseMetadata` to the IAdminCaseService, so you can now update a case's metadata from your code.

## [7.23.2] - 2024-06-05
### Added
- `IsMenuItem` property to CaseType, you can now have all your cases displayed in a separate category as a menu item based on their case type
- `GridFilterConfig` property to CaseType, you can add a case type specific filter to your searchOptions dropdown.

> For example, you can edit a case type from the UI and put a `SearchOption` json formatted string like so:
```
[
    {
        "field": "RequestId",
        "name": "REQUEST ID",
        "dataType": "string"
    }
]
```

### Migrations
Add 3 more columns to `CaseType` table.
```sql
ALTER TABLE [case].[CaseType]
    ADD IsMenuItem bit NOT NULL DEFAULT 0,
    GridFilterConfig nvarchar(MAX) NULL,
    GridColumnConfig nvarchar(MAX) NULL;
```

## [7.23.0] - 2024-06-03
### Changed
- Allow `SystemClient` users to `GetCaseActions`.

## [7.22.1] - 2024-04-23
### Added
- `Data` & `IncludeData` filter property to `GetCasesListFilter` for `IAdminCaseService.GetCases` method.

## [7.21.1] - 2024-03-14
### Bugfix
- `HttpEndpointWithValidation` : Ignore validation if JSON Schema is null. Null check HTTP Body if there is a Schema to validate it with.

## [7.21.0] - 2024-03-13
### Added
- `HttpEndpointWithValidation` Activity that validates body with the provided json schema.
### Bugfix
- Ηardcoded reference `<PackageReference Include="MediatR" Version="12.2.0" />` to resolve keyed service exceptions in `net8`.

## [7.18.3] - 2024-01-22
### Added
`PermittedAttachmentFileExtensions` config property in `CasesApiOptions` (base, `AdminCasesApiOptions` or `MyCasesApiOptions`) which specifies the permitted file extensions to check when uploading an attachment to an existing case. Can be configured via `appsettings` level.

#### Default values:
```
".pdf", ".jpeg", ".jpg", ".tif", ".tiff"
```

### Changed
- Replaced hardcoded file extension checks in `UploadAdminCaseAttachment` of `AdminCasesController` to use the new `PermittedAttachmentFileExtensions`.
- **Breaking change:** Added file extension checks in `UploadCaseAttachment` of `MyCasesController` to use the new `PermittedAttachmentFileExtensions`.
- If no `PermittedAttachmentFileExtensions` are provided in project level, the default values will be used.
- In case of failure, `400 Bad Request` will be returned.

#### Action required
If you want to set dedicated file extension rules on your project, make sure you have the following example configuration in the options of your preference (`CasesApiOptions`, `AdminCasesApiOptions` or/and `MyCasesApiOptions`)
### AdminCasesApiOptions Example
```json
{
    "AdminCasesApiOptions": {
      "PermittedAttachmentFileExtensions": [ ".pdf", ".txt" ]
    }
}
```

## [7.18.2] - 2024-01-18
### Bugfix
- Fix startup crashing when case management did not have `Elsa:Server:BaseUrl` and `Elsa:Server:BasePath` app settings configured.

## [7.18.1] - 2024-01-11
### Added
- `AuthenticationBasedHttpEndpointAuthorizationHandler` for Elsa HttpActivities, so the Authorization Policies can work.
Configuration sample with new handler
```json
{
    "Elsa":{
        "Server": {
            "BaseUrl": "https://localhost:2000", // the base url of the CaseApi
            "BasePath": "/external-activities" // the path that the http activities will use by-default 
    }
}
```
### Changed
- Default behaviour for Elsa CleanUp options set to `true`. Check version `7.7.0` for more.

#### Action required
If you want the default retention policy to be ignored, make sure you have the following configuration
```json
{
    "Elsa":{
        "CleanUpOptions": {
            "Enabled": false
        }
    }
}
```

## [Unreleased]
### Added
- `GetCasesListFilter.Data` parameter, to filter admin cases by CaseData.

## [7.14.1] - 2023-12-22
### Bugfix
- GetMyCases now properly paginates when there is CaseData filter.

## [7.7.1] - 2023-11-17
### Added
- `IncludeData` to MyCases endpoint to provide the client with case data. 
### Bugfix
- `SystemUser` now correctly gets the scope as initialized from `AdminCaseApiOptions`

## [7.7.0] - 2023-11-01
### Changed
- Elsa update from `2.11.0` to `2.13.0`
### Added
- Add `AddRetentionServices` feature for Elsa Workflows with app settings configuration.
> To override the default specification for workflow retention selection, implement the `IRetentionSpecificationFilter` and pass it as a parameter to `AddWorkflow`.
> More: https://github.com/elsa-workflows/elsa-core/blob/master/src/modules/retention/Elsa.Retention/Options/CleanupOptions.cs

> Configuration example
```json
{
    "Elsa":{
        "CleanUpOptions": {
            "Enabled": true,
            "BatchSize": 100,
            "TimeToLiveInDays": 30,
            "SweepIntervalInHours": 4
        }
    }
}
```

## [7.4.0] - 2023-08-29
### Added
- Add `int? ReferenceNumber` to `Case` as an optional feature with an auto-incremented sequence if enabled. 
### Migrations
Add `ReferenceNumberSequence` sequence and `ReferenceNumber` column to `Case` table using the following script.

Change the database and the schema according to your configuration.
```sql
-- The script will run against the database we want it to.
USE [Cases]

-- If we search for our sequence and it retunrs 0
-- we create our sequence
IF (SELECT COUNT(*) FROM [sys].[sequences] WHERE [name] = 'ReferenceNumberSequence') = 0
    CREATE SEQUENCE [case].[ReferenceNumberSequence] AS int
        START WITH 1 INCREMENT
        BY 1
        NO MINVALUE
        NO MAXVALUE
        NO CYCLE;
GO

-- If the column length returns NULL it means the column does not exist.
-- so we alter the table and add it.
IF COL_LENGTH('case.Case', 'ReferenceNumber') IS NULL
    ALTER TABLE [case].[Case]
    ADD [ReferenceNumber] int NULL;
GO

```

## [7.3.10] - 2023-08-10
### Bugfix
- MyCase list filter now supports `from` and `to` parameters that can return results for same-day filters.

## [7.3.6] - 2023-07-06
### Changed
- Automatically remove `AssignedTo` when the case moves to Completed status.
### Bugfix
- Completely remove obsolete `CasePartial.Status`. It was generating false values to `GetCaseById` operation.

## [7.3.4] - 2023-07-03
### Added
- "not-equals" and "contains" operators to GetCases list filters.
- `CheckpointType.Status` to `CasePartial`.
### Changed
- General refactoring in case filtering based on role/member.
### Removed
- `CaseStatus` from `CasePartial`. 

## [7.3.2] - 2023-06-29
### Added
- `CheckpointType` Translations
### Migrations
- Integrations at `My Endpoint` that uses `CasePartial` with direct access to `string CheckpointTypeCode` will have to use `CheckpointType` instead.

## [7.2.2] - 2023-06-06
### Bugfix
- While sending a Case Message from `SendMessageActivity` the authorization provider is being successfully called.
- Rename `RoleCaseTypeService` to `MemberAuthorizationService`.

## [7.1.7] - 2023-05-23
### Added
- `GetMyCases` now returns case metadata.
### Changed
- Elsa updates to `2.11.1`.
- JsonSchema.Net to `4.1.1`.
- The `CaseApiOptions` are now separated for each endpoint group. Use `MyCasesApiOptions` or `AdminCasesApiOptions` accordingly.
### Bugfix
- `GroupName` and `ApiPrefix` can be configured properly for each endpoint group (admin or my-cases). Resolves #225.
### Migrations
- at `AddCasesApiEndpoints` Replace `CasesApiOptions` with `MyCasesApiOptions`.
- at `AddAdminCasesApiEndpoints` Replace `CasesApiOptions` with `AdminCasesApiOptions`.

## [7.1.6] - 2023-05-09
### Changed
- `IncludeDrafts` option to return draft cases.

## [7.1.1] - 2023-04-19
### Added
- `GroupName` option to configure swagger client.
- `FindSubjectIdOrClientId` logic to handle "my" cases when initialized from proxy apis where subject does not exist.

## [7.0.5] - 2023-03-30
### Added
- `checkpointsThatAllowDownload` as a case type Config option
### Changed
- `CaseDownloadedEvent` signature

## [6.11.3] - 2023-03-17
### Fixed
- The MyGetCases function correctly returns the translated rejection reason instead of the text

## [6.11.2] - 2023-03-15
### Changed
- Entity `CaseType.Config` now has `MAX` length 

### Migrations
```sql
ALTER TABLE [case].[Casetype] 
    ALTER COLUMN [Config] NVARCHAR(MAX) NULL;
 ```
##  [6.10.6] - 2023-03-17
### Fixed
- The GetCases function correctly returns the translated rejection reason instead of the text.

##  [6.10.5] - 2023-03-02
### Fixed
- Admin Report service bug.

##  [6.10.4] - 2023-03-02
### Changed
- Case type form for create/update is simplified. Only case type entity is being edited.

## [6.10.3] - 2023-03-01
### Added
- `PdfOptions` as a case type Config option

## [6.10.1] - 2023-02-15
### Added
- Reports controller to handle UI dashboard stats

## [6.9.1] - 2023-02-07
### Changed
- Notification Subscriptions are now per case type
### Fixed
- Case Type Translation bug for admin users
### Migrations
```sql
ALTER TABLE [case].[NotificationSubscription]
    ADD [CaseTypeId] UNIQUEIDENTIFIER NOT NULL;
```
Every existing record in [case].[NotificationSubscription] should be replaced with x new ones, where x is the number of case types that the record's subscriber can see!

## [6.7.1] - 2023-02-03
### Changed
- Entity `CaseType.Description` now has a `256` length 

### Migrations
```sql
ALTER TABLE [case].[Casetype] 
    ALTER COLUMN [Description] NVARCHAR(256) NULL;
 ```

## [6.6.1] - 2023-01-31
### Changed
- `CaseDetailsActivity` returns data as object instead of json string. You need to change all activities where case data is json parsed, for example
  ```js
  // Change from this
  var caseData = JSON.parse(activities.GetCaseDetails.Output().Data);
  // to this
  var caseData = activities.GetCaseDetails.Output().Data;
  ```

## [6.6.0] - 2023-01-30
- Jumped to 6.6.0 to match other Indice Packages

## [6.5.0] - 2023-01-24
Major refactor - a lot of breaking changes!
### Added
- `Checkpoint` logic for BO users. This is a performance optimization
- `DataId` and `PublicDataId` logic for admin and my-case cases.
- New workflow activity `AssignCaseToUserActivity`
- Typed predefined workflow outcome names (eg `"Failed"`)
- Two properties at `CasePartial` model, `CreatedByEmail` and `CreatedByName`
### Changed
- All `string` caseData request are now `dynamic` and removed the need for json parse/stringify to the clients
- Entity `RoleCaseType` to `Member`
- Entity `CaseTypeCategory` to `Category`
- Entity `CaseTypeNotificationSubscription` to `NotificationSubscription`
- Naming for DbModels & Dtos (eg `CaseDetails` -> `Case`) 
- Signature for `IAdminCaseService.AssignCase`
### Removed
- Support for net3.1

### Migrations 
Update checkpoint fk with the most recent checkpoint id
```sql
UPDATE c
SET CheckpointId = B.Id
FROM [case].[Case] c
INNER JOIN (
    SELECT *
    FROM (
        SELECT Id, CaseId, ROW_NUMBER() OVER (PARTITION BY [CaseId] ORDER BY CreatedByWhen DESC) AS Rn
        FROM [case].[Checkpoint]
    ) A
    WHERE A.Rn = 1 
) AS B 
    ON c.Id = B.CaseId
```

Rename table / IX / PK / FK
```sql
-- RoleCaseType to Member
exec sp_rename N'[case].RoleCaseType', N'Member'
exec sp_rename N'[case].[Member].IX_RoleCaseType_CaseTypeId', N'IX_Member_CaseTypeId', N'INDEX';  
exec sp_rename N'[case].[Member].IX_RoleCaseType_CheckpointTypeId', N'IX_Member_CheckpointTypeId', N'INDEX';
exec sp_rename N'[case].[Member].PK_RoleCaseType', N'PK_Member', N'INDEX';
exec sp_rename N'[case].FK_RoleCaseType_CaseType_CaseTypeId', N'FK_Member_CaseType_CaseTypeId'
exec sp_rename N'[case].FK_RoleCaseType_CheckpointType_CheckpointTypeId', N'FK_Member_CheckpointType_CheckpointTypeId';

-- CaseTypeCategory to Category
exec sp_rename N'[case].CaseTypeCategory', N'Category'
exec sp_rename N'[case].[Category].PK_CaseTypeCategory', N'PK_Category', N'INDEX';  

-- CaseTypeNotificationSubscription to NotificationSubscription
exec sp_rename N'[case].CaseTypeNotificationSubscription', N'NotificationSubscription'
exec sp_rename N'[case].[NotificationSubscription].IX_CaseTypeNotificationSubscription_Email', N'IX_NotificationSubscription_Email', N'INDEX';  
exec sp_rename N'[case].[NotificationSubscription].PK_CaseTypeNotificationSubscription', N'PK_NotificationSubscription', N'INDEX';  
```

Update dataId and publicDataId FK with most recent versions, for each case
```sql
UPDATE c
SET DataId = [Data].Id, -- most recent data version
    PublicDataId =  [PublicData].Id -- most recet customer data version
FROM [case].[Case] c
LEFT JOIN (
    SELECT *
    FROM (
        SELECT Id, CaseId, ROW_NUMBER() OVER (PARTITION BY [CaseId] ORDER BY CreatedByWhen DESC) AS Rn
        FROM [case].[CaseData]
    ) A
    WHERE A.Rn = 1 
) AS [Data] 
    ON c.Id = [Data].CaseId
LEFT JOIN (
    SELECT *
    FROM (
        SELECT Id, CaseId, CreatedbyId, ROW_NUMBER() OVER (PARTITION BY [CaseId], [CreatedById] ORDER BY CreatedByWhen DESC) AS Rn
        FROM [case].[CaseData]		
    ) A	
) AS [PublicData] 
    ON c.Id = [PublicData].CaseId 
        AND [PublicData].CreatedById = c.CustomerUserId 
        AND [PublicData].Rn = 1
```

Elsa migrations
```sql
UPDATE [Elsa].[WorkflowInstances]
SET [data] = REPLACE([data], N'Indice.Features.Cases.Models.Responses.CaseDetails', N'Indice.Features.Cases.Models.Responses.Case')
WHERE PATINDEX(N'%Indice.Features.Cases.Models.Responses.CaseDetails%', [data]) > 0
```

## [6.4.1] - 2023-01-10
### Fixed
- Properly throw exceptions at `StartWorkflowHandler`
### Changed 
- The GetLookup action method: searchValues parameter is now options

## [6.4.0] - 2022-12-22
Jumped to 6.4.0 to match other Indice Packages
### Added
- Support for net7

## [6.2.0] - 2022-12-13
### Changed 
- `CasePublicStatus` changed to `CaseStatus`. We are not using the word `Public` anymore. The checkpoint types have the flag `Public` for this reason.
### Removed 
- `Rejected` option from public status. The correct way for `Rejected` is a checkpoint type with `Status = Completed` and `Code = Rejected`.
- The logic for checkpoint type code `caseTypeCode:Name` (eg "LoanApplication:Rejected). Now we're using just the "Rejected".
### Migrations
```sql
UPDATE [case].[CheckpointType]
SET Code = RIGHT(Code, LEN(Code) - CHARINDEX(':', Code))
```
```sql
sp_rename 'case.CheckpointType.PublicStatus', 'Status', 'column'
```

## [6.1.0] - 2022-12-09
### Added
- New entity `DbCaseTypeCategory`
- New navigation property `CaseType.Category`
- Property `Order` to `CaseType`
### Migration
```sql
CREATE TABLE [case].[Category](
    [Id] [uniqueidentifier] NOT NULL,
    [Name] [nvarchar](128) NULL,
    [Description] [nvarchar](512) NULL,
    [Order] [int] NULL,
    [Translations] [nvarchar](max) NULL,
 CONSTRAINT [PK_Category] PRIMARY KEY CLUSTERED 
(
    [Id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
```

### Removed 
- Property `Category` from `CaseType` entity
