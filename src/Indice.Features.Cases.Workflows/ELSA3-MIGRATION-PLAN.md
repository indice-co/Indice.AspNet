# Cases Workflows: Elsa 2 → Elsa 3 migration plan

Status: **proposal, nothing implemented yet**. Researched on 2026-12-08 against `Indice.Platform@develop` (8.67),
Elsa 2.17.0, Elsa 3.11.0 and the public Elsa 4 preview material.

Context: the engine swap ships with the platform **v10** major, which also drops .NET 8 and .NET 9 and looks at
.NET 11. The 8.x line stays on Elsa 2.

Legend used throughout:

- **[verified]** — read directly in our code, in the Elsa source at tag `3.11.0` / branch `2.x`, or in NuGet package metadata.
- **[to prove]** — a design assumption that no one has run yet. Each one is tied to a spike in [section 8](#8-phases-and-gates).

---

## 1. Summary

1. **The fence held.** Elsa is referenced by exactly one project, `Indice.Features.Cases.Workflows.csproj`.
   `Cases.Core`, `Cases.Server` and `Cases.UI` talk to the workflow engine only over HTTP. The engine swap is
   contained to one project, the workflow database, the designer, and customer assemblies that contain custom activities.
2. **Elsa 2 and Elsa 3 cannot run in the same process.** Both ship an `Elsa` package with an `Elsa.dll`, and they
   need incompatible versions of Jint, Fluid, Quartz and MailKit. "Both engines in one host" is not an available
   design. Side by side means two processes.
3. **There is no official migration tool.** The Elsa team's own guidance is to run v2 and v3 in parallel and let v2
   instances finish. Anything better than that (converting definitions, moving parked instances) is ours to build.
4. **Definitions are convertible. In-flight instances are the hard part.** Converting definition JSON is
   deterministic work. Moving a suspended instance to Elsa 3 means rebuilding it at the activity where it is parked
   ("re-seating"). The hooks exist in Elsa 3, but the mechanism is unproven and is the single biggest risk in this plan.
5. **Elsa 4 is another ground-up rebuild**, in a separate repository, in preview. Elsa's own site says Elsa 3 remains
   the choice for production. Upgrading to Elsa 3 is the right move now, and whatever we build for 2 → 3 should be
   reusable for 3 → 4.

**Recommendation: Option 2**, built so that Option 1 is a strict subset of it, with the **8.x platform line as the
Elsa 2 carrier**: 8.x stays on Elsa 2 and keeps getting fixes for a fixed period, v10 is Elsa 3. That needs no new
package and no extraction, and it is the only thing that gives a customer with un-migratable instances somewhere
to go. Option 1 on its own is only safe if spike S3 (re-seating) succeeds *and* the customer inventory shows no
instances parked in shapes we cannot re-seat.

The first deliverable in both options is not Elsa 3 code. It is a **behavior test kit recorded against Elsa 2**,
because today there are no workflow behavior tests, and "zero change in behavior" is not checkable without them.

---

## 2. Where we are today

### 2.1 Blast radius [verified]

| Fact | Evidence |
| --- | --- |
| Elsa is referenced in one project only | 9 `Elsa.*` 2.17.0 package references in `Indice.Features.Cases.Workflows.csproj`; no other `csproj`/`props` mentions Elsa |
| Cases → workflow goes over HTTP | `Cases.Server/Integration/WorkflowHttpServiceClient.cs` implements `ICasesWorkflowManager` on a generated `WorkflowHttpClient` calling `api/workflow-actions/*` |
| Workflow → Cases goes over HTTP | `Workflows/Integrations/CasesManagerHttp.cs` implements `ICasesManager` on a generated `CasesManagerHttpClient` calling `manage/workflow-integration/*` |
| Both directions use client-credentials tokens, even in one process | `AddClientCredentialsTokenManagement().AddClient("cases" / "workflow")` and `Endpoints:ServerLoopbackUri` |
| Target frameworks | `net8.0;net9.0;net10.0` today (`src/Directory.Build.props`); v10 drops the first two. Elsa 3.11.0 ships `net8.0`/`net9.0`/`net10.0` assets and **no `net11.0` asset**, so a .NET 11 host would bind the .NET 10 ones (**[to prove]**, S1) |
| Workflow database can be SQL Server or PostgreSQL | `ConfigureDbContext` takes a `DbContextOptionsBuilder`; `Cases.Core/CHANGELOG.md` 8.64.0 documents `UseNpgsql` for `WorkflowDb` |
| Customers own the Elsa schema deployment | `UseEntityFrameworkPersistence(..., autoRunMigrations: false)`; the template README tells them to add their own `ElsaContext` migrations |
| There are no workflow behavior tests | `test/Indice.Features.Cases.AspNetCore.Tests` references the Workflows project, but no test in it touches an activity, bookmark, invoker or workflow-actions endpoint |

### 2.2 What the Workflows project contains [verified]

| Area | Files | Elsa 2 API it leans on |
| --- | --- | --- |
| 16 activities and 2 base classes | `Activities/*` | `Activity`, `[Activity]`/`[Trigger]`, `[ActivityInput]`/`[ActivityOutput]`, `Done()`/`Outcome()`/`Suspend()`, `IsFirstPass`, constructor injection |
| 4 blocking activities + 1 HTTP trigger | `AwaitApproval`, `AwaitAssignment`, `AwaitEdit`, `AwaitAction`, `HttpEndpointWithValidation` | `OnResumeAsync`, `HttpEndpoint` base class |
| 4 bookmark types, 5 providers | `Bookmarks/*` | `IBookmark`, `BookmarkProvider<,>`, `[ExcludeFromHash]` |
| 4 invokers | `Services/*` | `IWorkflowLaunchpad.CollectAndExecuteWorkflowsAsync`, `WorkflowsQuery`, `IWorkflowInstanceStore` |
| 7 endpoints | `Endpoints/WorkflowManager*.cs` | `IWorkflowDefinitionStore`, `IStartsWorkflow`, `IBookmarkFinder`, `WorkflowInstance.ActivityData` / `BlockingActivities` / `Variables` |
| Designer page | `Endpoints/WorkflowDesignerIndexApi.cs` | static assets of `Elsa.Designer.Components.Web`, `<elsa-studio-root>` |
| Host wiring | `CasesWorkflowFeatureExtensions.cs`, `CasesWorkflowOptions.cs` | `AddElsa`, Quartz, HTTP, email, user task, retention, `Elsa.Server.Api` MVC controllers, Newtonsoft, AutoMapper, SignalR |
| Data | `Data/*`, `Store/ElsaStores.cs` | `ElsaContext`, `IContentSerializer`, a net8-only bulk-delete workaround |

### 2.3 Elsa types that leak into our public API [verified]

These are the places where a customer's code compiles against Elsa 2 through us. They all break at compile time
when the engine changes, in either option:

- `CasesWorkflowOptions.ConfigureSmtp` (`Elsa.Activities.Email.Options.SmtpOptions`), `ConfigureRetentionServices`
  (`CleanupOptions`), `RetentionSpecificationFilter` (`IRetentionSpecificationFilter`).
- `BaseCaseActivity`, `BaseBlockingActivity` — public base classes deriving from Elsa's `Activity`, with an
  `ICasesManager` constructor parameter and `ActivityExecutionContext` in every signature.
- `ActivityExecutionContextExtensions.TryGetLastActor` / `TrySetLastActor`.
- The bookmark classes (`IBookmark`) and `HttpEndpointWithValidationBookmarkProvider`.
- `CasesDbInitalizerExtesnions` — public extension methods on `ElsaContext`.
- `GetWorkflowAssembly` — loads the customer's own activities, code-first `IWorkflow` classes and bookmark providers.
- Elsa 2's scripting notifications (`EvaluatingJavaScriptExpression`, `EvaluatingLiquidExpression`, on MediatR).
  Customers register their own JavaScript functions and Liquid filters through them (seen in 2.5).

### 2.4 Persisted data that constrains us [verified]

- Schema `[Elsa]`, tables `WorkflowDefinitions`, `WorkflowInstances`, `Bookmarks`, `Triggers`, `WorkflowExecutionLogRecords`.
- `WorkflowInstances.Data` and `WorkflowDefinitions.Data` are Newtonsoft JSON blobs with `$id` / `$type` metadata.
- `Bookmarks.ModelType` and `$type` values inside instance data hold **assembly-qualified type names** such as
  `Indice.Features.Cases.Workflows.Bookmarks.AwaitApprovalBookmark, Indice.Features.Cases.Workflows`.
  `UPGRADING.md` already carries 26 `UPDATE … REPLACE` statements to repair four earlier assembly names. This
  matters for how the Elsa 2 line is carried — see [6.1](#61-where-the-elsa-2-line-lives).
- The case type ↔ workflow binding is the Elsa definition's `Tag` (CSV of case type codes), resolved by
  `WorkflowDefinitionTagCsvSpecification`.

### 2.5 One real customer estate, anonymized [verified]

One production customer's complete workflow folder was reviewed on 2026-12-08. It is not in this repository and
must never be: nothing below names the customer, its domain, its routes or its policies. The numbers are exact.

| Measure | Value |
| --- | --- |
| Definitions | 12, at versions 2 to 36. 10 are bound to case types by tag (up to 6 case type codes in one tag), 1 is a sub-workflow started by name, 1 is a cron-triggered singleton |
| Size | 300 activities, 450 connections, 60 distinct activity types |
| Our activities | 15 of 16 in use, 141 instances (`HttpEndpointWithValidation` is unused) |
| Elsa built-ins | 14 in use, 112 instances: `If`, `Finish`, `SetVariable`, `SendEmail`, `Fork`, `Join`, `Timer`, `HttpEndpoint`, `RunWorkflow`, `StartAt`, `Switch`, `Correlate`, `Cron`, `ForEach` |
| Customer activities | 33 classes, 31 in use, 47 instances. **All synchronous**: no custom blocking activity, bookmark or trigger. 30 derive from `BaseCaseActivity`, 10 of them through the customer's own intermediate base class |
| Places an instance can park | 33 of our blocking activities, 6 `Timer`, 1 `StartAt`, 3 `HttpEndpoint`, 2 blocking `RunWorkflow` |
| Expressions | 426 active: 195 JavaScript, 28 Liquid, 4 JSON, 199 literal |

What it shows:

1. **Loops are drawn as connections, not as loop activities.** 10 of the 12 definitions contain cycles, 48
   back-edges in total: self-loops on *Await Edit* and *Await Assignment*, retry loops through a timer with the
   counters in variables, and loops that re-enter a `Fork` or a branch inside one. The only `ForEach` is in the cron
   workflow and never parks. Good for W4, because such loops carry no hidden engine state. Bad for W2, because
   loop-back inside Fork/Join is exactly the shape of the open Elsa 3 issue #7724 (E11).
2. **All 9 joins are wait-any.** Class D (W4) does not occur here.
3. **Forks race people against each other and against time.** Approval beside Edit is the most common; then two or
   three action buttons; a button beside a `Timer`; and a button beside a `StartAt` set 300 days ahead. Classes B
   and C are both real, and a customer who only drains would need the 8.x host for most of a year.
4. **Plain `HttpEndpoint` is used mid-workflow** as a callback from another system: a per-instance path computed
   from a variable, `Authorize` with a named ASP.NET Core policy, a CLR type name as `TargetType`, and no
   `WriteHttpResponse` after it in any definition.
5. **JavaScript.** 132 of the 195 scripts use a top-level `return`; Elsa 3 parses with
   `AllowReturnOutsideFunction` **[verified]**, so that is safe. `activities.<name>.<Member>()` appears 93 times: 64
   are `Output`, the rest are named outputs, and a few name a member that is not an output of that activity and
   evaluate to nothing today. All 7 timer and deadline expressions use the NodaTime types Elsa 2 exposes to scripts
   (`Duration.FromSeconds(…)`, `currentInstant().Plus(…)`); Elsa 3 exposes none. 5 expressions reach into engine
   objects (`workflowExecutionContext.CurrentScope.Variables…`) to read the current `ForEach` item. 43 calls go to
   JavaScript functions the customer registered itself.
6. **Liquid** is used for email subjects and bodies and relies on `Activities.<name>`, `Variables.<name>`, a
   customer-registered transient-variables accessor and filters, and Elsa 2's built-in `workflow_definition_id` filter.
7. **Definition JSON is messier than the schema suggests.** A property's `syntax` is often null with its value
   stored under a non-literal key, so the effective syntax is the input's default. 83 of 509 stored expression
   values are inactive leftovers of another syntax. Properties from older versions of an activity are still there.
   Outcome names contain spaces and hyphens. `persistenceBehavior` (`WorkflowBurst` 10, `ActivityExecuted` 2),
   `isSingleton`, `contextOptions` (fidelity only, no context type) and per-property storage providers are all set somewhere.
8. **Code.** 16 activities create workflow variables from C# (`context.SetVariable`), so those variables are not
   visible in the definition JSON. 3 use transient variables. 27 distinct services are constructor-injected. 3
   activities override `ExecuteAsync` directly. One activity exists only to throw, so that its message reaches the
   client that submitted the case.
9. **A sub-workflow** is started in blocking mode by name, runs under the parent's correlation id, and reports its
   result through `Finish` outcome names.

---

## 3. What we found outside

| # | Finding | Source |
| --- | --- | --- |
| E1 | Elsa 2's last release is **2.17.0** (2026-06-12). Its dependency floor is old: Jint `3.0.0-beta-2037`, Fluid `2.2.14`, Quartz `3.5.0`, MailKit `3.6.0`, AutoMapper `12.0.0`, mostly `netstandard2.1` | NuGet nuspecs **[verified]** |
| E2 | Elsa 3's current release is **3.11.0** (2026-12-07), targeting `net8.0`/`net9.0`/`net10.0`. Jint `4.17.0`, Fluid `2.31.0`, Quartz `3.15.1`, MailKit `4.16.0` | NuGet nuspecs, GitHub releases **[verified]** |
| E3 | **No automated migration path** from v2 to v3; definitions must be transformed, custom activities rewritten, database schemas are incompatible. Recommended strategy: parallel operation, let v2 complete | [V2 to V3 Migration Guide](https://docs.elsaworkflows.io/guides/migration-v2-to-v3.md) **[verified]** |
| E4 | v2 and v3 cannot share a process: package id `Elsa` and assembly `Elsa.dll` exist in both; `Elsa.Retention` too; plus the version gaps in E1/E2 | NuGet package contents **[verified]** |
| E5 | v3's EF Core default schema is also `Elsa`, with tables `WorkflowDefinitions`, `WorkflowInstances`, `Bookmarks`, `Triggers`, `WorkflowExecutionLogRecords` — a **name collision** with v2 in the same database. `ElsaDbContextOptions.SchemaName` and `MigrationsHistoryTableName` make it configurable | `Elsa.Persistence.EFCore.Common` **[verified]** |
| E6 | v3 persistence packages were renamed: `Elsa.EntityFrameworkCore.*` stops at 3.5.3; current is `Elsa.Persistence.EFCore.*`. v3 runs its own migrations at startup by default (`RunMigrations = true`) | NuGet, `PersistenceFeatureBase` **[verified]** |
| E7 | v3 Studio is a Blazor application (Server or WebAssembly), not the v2 Stencil designer. It ships first-party OIDC modules (`Elsa.Studio.Authentication.OpenIdConnect.BlazorServer` / `.BlazorWasm`) and a hosted-WASM host that supports a non-root base path | `studio/src` at 3.11.0 **[verified]** |
| E8 | v3 API authorization is permission-claim based. 3.9 changed the vocabulary to `{resource}:{verb}`, a breaking change; `*` still grants everything. `EndpointSecurityOptions.DisableSecurity()` is a process-wide static switch | `core/docs/migrations/authorization-model.md`, `Elsa.Api.Common` **[verified]** |
| E9 | The Elsa repository is now a monorepo (`core/`, `studio/`, `extensions/`). Email, Quartz and Retention live under `extensions/` | repository at tag 3.11.0 **[verified]** |
| E10 | **Elsa 4** ("Elsa Foundation") is a foundational rebuild in its own repository (created 2026-05-08), preview only. It splits Design from Runtime and makes a published artifact the boundary between them. "Elsa 3 remains the choice for existing supported production applications." Elsa's roadmap (refreshed 2026-09-30) does not schedule it; open issues track "Elsa 3 versus Elsa 4 runtime adapter boundaries" and consolidating Elsa 4 in its own repo | [elsaworkflows.io/elsa-4](https://www.elsaworkflows.io/elsa-4), elsa-core #8742, #8204, #8243, `ROADMAP.md` **[verified]** |
| E11 | Minor releases of Elsa 3 can break hosts (E8 is one; `Flowchart.UseTokenFlow` exists specifically to keep 3.5.2 behavior). Open issue #7724 reports lost bookmarks after loop-back with Fork/Join | source, GitHub **[verified]** |
| E12 | .NET 8 and .NET 9 reached end of support on 2026-11-10. .NET 10 (LTS) and .NET 11 (STS, released) both end on 2028-11-14 | .NET release metadata **[verified]** |

What E10 means for us: there is no published API to target for Elsa 4 yet, so "prepare for Elsa 4" cannot mean
writing Elsa 4 code. It means keeping engine types out of our public surface and making the migration machinery
engine-neutral. See [section 11](#11-elsa-4-readiness).

---

## 4. What "zero change in behavior" means

This list is the acceptance contract. Every item becomes one or more scenarios in the test kit (W1).

### 4.1 Must not change

| # | Behavior | Where it lives today |
| --- | --- | --- |
| B1 | The seven `api/workflow-actions/*` routes: paths, verbs, request and response JSON, status codes and problem `detail` strings | `WorkflowManagerApi.cs`, `WorkflowManagerHandler.cs` |
| B2 | The `manage/workflow-integration/*` calls each activity makes, with the same payloads in the same order | `ICasesManager`, `CasesManagerHttp.cs` |
| B3 | A submitted case starts the **published** definition whose tag list contains the case type code; `CorrelationId = caseId`; input is the case id; variables `Initiator` and `Current` hold the actor | `StartWorkflow` |
| B4 | A blocking activity that is the first activity runs immediately; anywhere else it suspends | `BaseBlockingActivity` (`IsFirstPass`) |
| B5 | Invoking an action runs the workflow **synchronously** up to the next suspension before the HTTP call returns | `ExecuteWorkflowsAsync` → `CollectAndExecuteWorkflowsAsync` |
| B6 | An invoke with no matching bookmark returns "You cannot … at this point." and has **no later effect** | `InvokeApproval` etc. |
| B7 | Available actions are derived from live bookmarks; `Role`, `BlockPreviousApprover`, `PublicActions` travel in the bookmark but are excluded from its hash | `GetActionsByCaseId`, `[ExcludeFromHash]` |
| B8 | Custom actions expose id, name, label, class, role, default value, description, redirect flag, success message, input flag | `TransformWorkflowActivityData` |
| B9 | Reject reasons come from the workflow variable `RejectReasons` | `CaseRejectReasonsActivity`, `GetRejectReasonsByCaseId` |
| B10 | Activity faults add a private comment to the case and then fault the workflow, unless `HandleActivityError` is off | `BaseCaseActivity.ExecuteAsync` |
| B11 | HTTP activities are served under `/http-activities`, authorized through ASP.NET Core authorization | `ServerHttpActivitiesBasePath`, `AuthenticationBasedHttpEndpointAuthorizationHandler` |
| B12 | Expressions in existing definitions evaluate to the same values: JavaScript (`activities.X.Output()`, `input`, `correlationId`, `getVariable`, `setVariable`, …) and Liquid (`Activities`, `Variables`, `Input`, `CorrelationId`) | Elsa 2 scripting |
| B13 | In Elsa 2 the value an activity returns with `Done(x)` / `Outcome(name, x)` becomes `input` for the next activity | `AwaitApprovalActivity` returns the approval; `AwaitEditActivity` returns the data |
| B14 | The designer is at `/workflow`, behind OIDC with the `cases-ui` client, open to admins, system clients and `CasesAdministrator` | `WorkflowDesignerIndexApi.cs`, `AddCasesWorkflowAuthoriationPolicy` |
| B15 | Completed instances are swept: TTL 30 days, sweep every 4 days, batch 100, overridable | `AddRetentionServices` |
| B16 | `AddCasesWorkflow(...)` / `UseCasesWorkflow()` keep working with the same call shape in `Program.cs` | template `Program.cs` |
| B17 | An `HttpEndpoint` with no response activity after it answers its caller as it does today (**[to prove]**, S2) | Elsa 2 `HttpEndpoint`; pattern seen in 2.5 |

### 4.2 Will change, whatever we do

Stating these up front so nobody discovers them in a pilot:

1. **The designer looks and works differently.** Elsa Studio 3 is a different application. Workflow authors need a walkthrough.
2. **Customer custom activities must be ported.** The Elsa 3 activity API is different (`Input<T>`, `Output<T>`,
   service location instead of constructor injection, bookmarks instead of `Suspend()`). We can shrink this with base
   classes and a guide (W7), not remove it.
3. **The option properties that expose Elsa 2 types** (2.3) change type.
4. **The workflow database gets a second schema.** v2 tables stay; v3 tables are new.
5. **JavaScript runs on Jint 4 instead of a Jint 3 beta.** We test for equivalence; we cannot promise it for every
   expression a customer has written.
6. Possibly one extra redirect URI on the `cases-ui` client, depending on the Studio flavor (D5).

### 4.3 Bug-for-bug items to decide (D6)

Existing quirks that a rewrite would silently fix or silently keep. Default proposal: **keep**, list them as known issues, fix later on purpose.

- An exception after a blocking activity still yields a 200 to Cases (`TODO.md`, first item).
- `NotifyCustomerActivity` tests `BodyEL` twice instead of `BodyEL` and `BodyEN`.
- `SendMessageActivity.RunAsSystemUser` is an input, but `TryGetLastActor` reads a *variable* of that name.
- Role requirements are checked when listing actions, not on every invoke endpoint (`TODO.md`).

---

## 5. Shared foundation

Both options need all of this. The options differ only in what happens to the Elsa 2 code and in how instances
that cannot be re-seated are handled.

### W1 — Freeze the contract and record a golden master

**Why first:** it defines the target for everything else. Under Option 1 it also has to be recorded before Elsa 2
leaves the build. Under Option 2 the 8.x line keeps Elsa 2 runnable, so the transcripts can be re-recorded later.

- Publish the two HTTP contracts as **Cases ↔ Workflow Contract v1**: the `workflow` OpenAPI group
  (`api/workflow-actions/*`) and the `workflow-integration` group. Check the generated documents into the repo and
  fail CI on drift.
- Build an engine-agnostic **compatibility kit** (`test/Indice.Features.Cases.Workflows.Tck`). It drives a workflow
  host only through contract v1, against a recording fake of the Cases integration API. A scenario's result is a
  transcript: the responses of each workflow-actions call, the ordered integration calls with payloads, and the
  available actions after each step.
- Author canonical definitions in Elsa 2 JSON. The archetypes come from 2.5:
  1. Approval beside Edit in a fork, the edit branch looping on itself, a wait-any join.
  2. An assignment gate that loops on failure, with *Block previous approver* sending the case back to it.
  3. Two or three custom action buttons in parallel.
  4. A button racing a timer, and a button racing a far-off deadline.
  5. A retry loop through a backoff timer, with counters in variables that an activity sets from code.
  6. A loop back into a fork, re-arming its branches.
  7. A mid-workflow HTTP callback on a per-instance path, behind a named policy, with no response activity.
  8. A blocking sub-workflow started by name under the parent's correlation id, reporting outcomes.
  9. A cron-triggered singleton that fans out over a list with `ForEach`.
  10. A failure at start whose message has to reach the submitting client.
  11. Emails rendered from Liquid with activity outputs, variables and custom filters.
- **No customer material in the repository.** Scenarios are rebuilt by hand with neutral names. Customer activities
  are replaced by one scripted stub activity that the test kit ships for both engines: the scenario tells it which
  outcome to return and which outputs and variables to set. Real estates only ever go through the dry-run tooling,
  on the customer's side.
- Run them on Elsa 2 and commit the transcripts. Those files are the definition of B1–B13.
- Add **mid-flight scenarios**: run to step *k* and stop. They are the test input for the instance migrator (W4).

### W2 — Elsa 3 engine adapter

Reimplement the project on Elsa 3 behind the same contract. Proposed mapping (Elsa 3 names **[verified]** to exist; the wiring is **[to prove]** in S1/S2):

| Today (Elsa 2) | Elsa 3 |
| --- | --- |
| `[Activity]` / `[Trigger]`, `Outcomes = …` | `[Activity("Indice.Cases", category, description)]`, `[FlowNode("Approve", "Reject")]`, `CompleteActivityWithOutcomesAsync` |
| `[ActivityInput] T Prop` | `[Input] Input<T> Prop` with matching UI hints |
| Constructor-injected `ICasesManager` | `context.GetRequiredService<ICasesManager>()` |
| `IsFirstPass ? run : Suspend()` + `OnResumeAsync` | `Trigger` base class; `context.IsTriggerOfWorkflow() ? run : context.CreateBookmark(args)` with a resume callback |
| `IBookmark` model + `BookmarkProvider` | The same DTO as the bookmark stimulus; `[ExcludeFromHash]` exists in v3 too; `CreateBookmarkArgs.IncludeActivityInstanceId = false` so the hash depends on case id (and action id) only |
| `IWorkflowLaunchpad.CollectAndExecuteWorkflowsAsync(query, input)` | Look the bookmark up with `IBookmarkStore.FindManyAsync(BookmarkFilter { CorrelationId, Name, Hash })`, then `IWorkflowResumer.ResumeAsync(filter, options)` |
| `IStartsWorkflow.StartWorkflowAsync(blueprint, …)` | `IWorkflowClient.CreateAndRunInstanceAsync` with `CorrelationId`, `Input`, `Variables` |
| `IBookmarkFinder.FindBookmarksAsync` | `IBookmarkStore.FindManyAsync`; the payload carries role and action metadata, so `ActivityData` is no longer needed for B8 |
| `instance.Variables.Get("RejectReasons")` | A declared workflow variable, read from the instance's workflow state |
| `WorkflowDefinition.Tag` | No `Tag` in v3. See the binding note below |
| `HttpEndpoint` subclass with JSON-schema validation | `Elsa.Http.HttpEndpoint` plus our validation; `HttpActivityOptions.BasePath = "/http-activities"` (v3 defaults to `/workflows`) |
| `AddQuartzTemporalActivities`, `AddEmailActivities`, `AddRetentionServices` | `Elsa.Scheduling` + `Elsa.Scheduling.Quartz`, `Elsa.Email`, `Elsa.Retention` |
| `Elsa.Server.Api` MVC controllers, Newtonsoft, AutoMapper, API versioning, SignalR | `Elsa.Workflows.Api` (FastEndpoints) under `/elsa/api`. This closes the "Remove Newtonsoft from Cases" item in `TODO.md` |

Three rules that come straight out of reading the Elsa 3 source:

1. **Do not use `IStimulusSender` for invokes.** When no bookmark matches, it queues the stimulus for a bookmark
   that might be created later (`StimulusSender` → `IBookmarkQueue.EnqueueAsync`). A stale approval could then fire
   against a later approval step. That violates B6. Look up, then resume.
2. **Register type aliases for every DTO that ends up in workflow state** (`Actor`, the `Invoke*Request` types,
   `AuditMeta`, `ApprovalOutput`) through `AddTypeAlias<T>(alias)`. That stops assembly-qualified names from being
   baked into persisted state again — the root cause of the `UPGRADING.md` scripts.
3. **Pin the flowchart execution mode** (`Flowchart.UseTokenFlow` / `FlowchartOptions`) explicitly and test
   Fork/Join under it. Do not inherit a default that Elsa may flip.

**Case type binding.** Options, in order of preference: (a) Elsa Labels, if Studio lets an author set them on a
definition as easily as the tag today; (b) `WorkflowDefinition.CustomProperties["Tag"]` plus a small Studio
extension to edit it; (c) an Indice-owned binding stored with the case type. (c) is the only one that survives an
Elsa 4 move untouched, but it changes the Cases admin UI. **[to prove]** in S4; decision D11.

**Public API.** Keep `AddCasesWorkflow` / `UseCasesWorkflow` and every option name. Replace the three Elsa-typed
options with Indice-owned types of the same shape. `ConfigureDbContext` can keep its exact signature: Elsa 3's
`PersistenceFeatureBase.DbContextOptionsBuilder` is the same `Action<IServiceProvider, DbContextOptionsBuilder>`.

### W3 — Definition converter

A pure function: Elsa 2 definition JSON in, Elsa 3 definition JSON out, plus a report.

```
Elsa 2 JSON ──► reader ──► Indice workflow IR ──► Elsa 3 writer ──► Elsa 3 JSON
                               (engine-neutral)        └─► later: Elsa 4 writer
```

- **Structure.** Activities move under a root `Elsa.Flowchart`; connections become `source{activity,port}` /
  `target{activity,port}`; property arrays become named inputs with `{ typeName, expression { type, value } }`;
  `Json` syntax maps to `Object`.
- **Activities.** A descriptor-driven default converter covers any activity whose Elsa 3 version keeps the same
  input names: it reads the target's inputs from Elsa 3's `IActivityRegistry` and maps by name. That handles all 16
  Indice activities and ported customer activities with no per-activity code. Explicit converters cover built-ins
  whose shape changed:

  | Elsa 2 | Elsa 3 | Note |
  | --- | --- | --- |
  | `HttpEndpoint`, `WriteHttpResponse`, `SendHttpRequest` | same names in `Elsa.Http` | property renames |
  | `If`, `Switch`, `Fork`, `Join` | `FlowDecision`, `FlowSwitch`, `FlowFork`, `FlowJoin` | join mode must map exactly |
  | `SetVariable`, `SetName`, `Correlate`, `Finish`, `Fault`, `Break` | same names | |
  | `Timer`, `StartAt`, `Cron` | same names in `Elsa.Scheduling` | |
  | `SendEmail` | `Elsa.Email.SendEmail` | |
  | `SignalReceived`, `SendSignal` | `Event`, `PublishEvent` | |
  | `RunWorkflow` | `ExecuteWorkflow` / `DispatchWorkflow` | by mode |
  | `UserTask` | an Indice compatibility activity, not `Elsa.UserTasks` | v3 User Tasks is a different, durable-task model |
  | `While`, `For`, `ForEach`, `ParallelForEach` | composite activities with an embedded body | **structural rewrite**: the sub-graph behind `Iterate` has to be lifted into a body. Convert when the sub-graph is closed, otherwise report |
  | `State`, `Compensable`, `Confirm`, `Compensate`, `InterruptTrigger`, `SetContextId`, `SetTransientVariable`, `Redirect`, workflow context | no direct equivalent | report; add an explicit converter only if the inventory shows real use |

- **Expressions stay verbatim.** Rewriting customer JavaScript is where a converter does damage. Instead, add a
  **v2 compatibility shim** to the Elsa 3 expression engines, through the `EvaluatingJavaScript` and
  `RenderingLiquidTemplate` notifications. It supplies the v2 globals that v3 lacks: `activities`, `input`,
  `correlationId`, `workflowInstanceId`, `workflowDefinitionId`, `getActivityProperty`, `jsonEncode`, `jsonDecode`,
  `guid`, `currentCulture`; and Liquid `Activities`. (`getVariable`, `setVariable`, `getConfig`, `isNullOrEmpty`,
  `setOutcome` already exist in v3.) The converter flags globals the shim cannot honor, such as `workflowContext`.
- **Activity outputs.** In Elsa 2 an activity's output is persisted with the instance and readable at any later
  step. To keep that durable across suspensions, the converter declares one workflow-stored variable per activity
  output and binds the output to it; `activities.X.Output()` in the shim reads that variable.
- **`input` (B13).** The shim resolves `input` to the previous activity's result, falling back to the workflow input.
- **Variables.** Elsa 3 variables are declared and typed; Elsa 2's are ad hoc. The converter declares every variable
  it can find statically (`SetVariable` activities, `setVariable('…')` in expressions, and our own `RejectReasons`,
  `Initiator`, `Current`, `RunAsSystemUser`) as object variables with workflow storage.
- **Identity.** Keep `DefinitionId`, carry the version forward, and stamp `CustomProperties` with the source
  definition version id and a checksum so imports are idempotent.
- **Rules the real estate adds (2.5).**
  - Pick the expression by the property's `syntax`; when it is null, use the input's default syntax. Ignore the
    other stored values.
  - Drop properties that match no input of the target activity, and list them in the report.
  - Carry outcome names verbatim, including spaces and hyphens.
  - The shim has to supply `Duration`, `currentInstant()` and the Liquid `workflow_definition_id` filter, and
    `activities.<name>.<Member>()` has to return nothing, not throw, when the member is unknown.
  - Variables that only C# code creates cannot be declared from the JSON. Elsa 3 must accept variables created at
    run time (**[to prove]**, S5), or ported activities declare what they set.
  - `Finish` with outcome names, used by sub-workflows to report to the parent, needs an explicit converter.
  - Expressions that reach into `workflowExecutionContext` are reported for manual rewrite.
  - Map `persistenceBehavior` to a commit strategy and `isSingleton` to the singleton activation strategy.
    `contextOptions` without a context type is dropped with a note.
- **Report.** Per definition: converted cleanly / converted with warnings / needs manual work, with reasons.

### W4 — Instance migrator ("re-seating")

For each **active** v2 instance, create an equivalent v3 instance that is waiting at the same place with the same
variables. Finished, cancelled and faulted instances are not migrated; the v2 tables stay as a read-only archive.

- **Reading v2 state without Elsa 2.** The v3 host cannot load Elsa 2 (E4), so the migrator reads
  `[Elsa].[WorkflowInstances].Data` as plain JSON with a tolerant reader for Newtonsoft's `$id`/`$type`. It needs:
  status, correlation id, definition id and version, `Variables`, `ActivityData`, `BlockingActivities`,
  `ScheduledActivities`, `Scopes`. In Option 2 the 8.x line can also export through Elsa 2's own serializer,
  which is the higher-fidelity path.
- **Precondition: the v2 engine is stopped.** Re-seating a running instance is a race. A stopped engine leaves
  instances either suspended or finished.
- **Classification.**

  | Class | Shape | Handling |
  | --- | --- | --- |
  | A | Suspended on one Indice blocking activity; no pending scheduled activities; no open scopes | re-seat automatically |
  | B | Suspended on several blocking activities in parallel branches (typical: several *Await Action* buttons next to an approval) with a wait-any join downstream | re-seat automatically if S3 proves it |
  | C | Suspended on a built-in blocker: timer, `HttpEndpoint`, `SignalReceived`, `UserTask` | re-seat if S3 proves it; timers need the remaining due time |
  | D | Inside a loop scope, or upstream of a wait-all join that already counted some branches | **not automatic** |
  | E | Definition did not convert cleanly, or uses unsupported activities | **not automatic** |

- **Mechanism [to prove — S3].** Elsa 3 has four relevant hooks, all **[verified]** to exist: `TriggerActivityId` on
  the start request (`Flowchart.GetStartActivity` prefers the trigger activity over the normal start);
  `RunWorkflowOptions.ActivityHandle` (schedule a specific activity on an existing state); the Alterations module's
  `ScheduleActivity` (schedule an activity through its parent flowchart) and `ModifyVariable`; and
  `IWorkflowClient.ImportStateAsync`. The leading candidate is to start the instance with `TriggerActivityId` set to
  the parked activity and a re-seat marker in the workflow properties, so the activity creates its bookmark instead
  of completing; then add further parked activities with `ScheduleActivity`. For built-in blockers, an activity
  execution middleware would have to hide the trigger flag for that one execution. **None of this has been run.**
  If S3 fails for a class, that class moves to "not automatic".
- **Definition versions.** An instance is pinned to the definition version it started on, and the reviewed estate
  has definitions at version 36. Convert every version that still has active instances, not only the latest.
- **What the reviewed estate needs (2.5).** Classes A, B and C, with `Timer`, `StartAt` and `HttpEndpoint` among
  the parked activities. No class D. Its loops are plain connections, so a parked position plus the variables is
  the whole state.
- **Bookkeeping.** A ledger table in the v3 schema: v2 instance id, case id, class, status, v3 instance id, error.
  It makes the run idempotent, resumable and auditable, and it is what the probe in 6.3 reads.
- **Scheduling policy (D8).** *Eager*: migrate everything at first start and keep `api/workflow-actions/*`
  answering 503 until done. *Background*: start serving immediately, sweep in the background ordered by timer due
  date, and migrate a case on first touch. Both use the same core.
- **Three front ends over one core service:** a dry-run CLI (the same `--execute` / `--verbose` pattern as the
  script in `UPGRADING.md`), a hosted service for the first deployment, and — your "a workflow that upgrades the
  other workflows" — an Elsa 3 system workflow that dispatches one child run per instance. The workflow front end
  is worth having for visibility and retries in Studio; it should not be the only path, because the dry run has to
  work before Elsa 3 is deployed.
- **Proof.** The mid-flight scenarios from W1: run to step *k* on Elsa 2, migrate, finish on Elsa 3, and compare
  the rest of the transcript with the uninterrupted Elsa 2 run.

### W5 — One host, Studio, Indice IAM

Target shape, unchanged from today from the outside:

```
ASP.NET Core host
├── Cases API          {prefix}/my, /manage, /manage/workflow-integration
├── Cases UI           embedded SPA
├── Workflow actions   api/workflow-actions/*          (contract v1)
├── Elsa 3 server      /elsa/api/*, /http-activities/*
└── Elsa Studio 3      /workflow
```

- **Studio flavor (D5).** *Hosted WebAssembly*: stateless, no sticky sessions, same browser-side code+PKCE model
  the Cases SPA already uses with `cases-ui`; needs one more redirect URI on that client. *Blazor Server*: cookie +
  OIDC exactly like today's designer, same `/signin-oidc` callback, but needs WebSockets and sticky sessions behind
  a load balancer. Proposal: hosted WebAssembly, confirmed by S4.
- **Authorization.** Keep `WorkflowPolicy` as the single rule. A claims transformation grants Elsa's `*` permission
  to principals that satisfy it, so Elsa's endpoints enforce the same rule without Elsa Identity, Elsa users or
  Elsa roles. Do not use `EndpointSecurityOptions.DisableSecurity()`; it is process-wide.
- **Routes.** Keep `/workflow` and `/workflow-signout`. Redirect the old deep links (`/workflow-definitions/**`,
  `/workflow-instances/**`, `/workflow-registry/**`) into Studio.
- **To prove (S1, S4):** FastEndpoints next to our Minimal APIs and OpenAPI document; Studio under a sub-path
  beside the Cases SPA fallback; Studio's backend calls carrying an IAM access token the host accepts.

### W6 — Persistence and retention

- Same `WorkflowDb`, **new schema** (proposed `Elsa3`) with its own migrations history table (E5). One connection
  string, v2 tables untouched, which is also what makes rollback possible.
- SQL Server and PostgreSQL through `Elsa.Persistence.EFCore.SqlServer` / `.PostgreSql`.
- Migrations ownership (D4): today the customer owns the Elsa schema. Either keep that (`RunMigrations = false`,
  customer generates migrations for the Elsa 3 contexts) or let Elsa apply its shipped migrations. The second is
  simpler and changes who needs DDL rights at startup.
- Retention defaults as in B15, expressed as an `Elsa.Retention` policy.
- Carry the index lessons from `CHANGELOG.md` (the `[Elsa].[Bookmarks]` indexes) into a load test of the bookmark lookups.

### W7 — Porting kit for customer code

- `BaseCaseActivity` and `BaseBlockingActivity` on Elsa 3 with the same names, the same `TryExecuteAsync` /
  `OnExecuteInternalAsync` hooks, `CaseId` and `HandleActivityError`, `LogCaseError`, and `TryGetLastActor`.
- A before/after guide per pattern, generated from our own 16 ports.
- An analyzer or codemod for the mechanical parts is optional (D9).
- The converter's descriptor-driven default (W3) means a customer who ports an activity and keeps its input names
  gets definition conversion for free.
- From 2.5: the base classes need `SetVariable`, transient-variable and "last actor" helpers with today's names;
  constructor injection becomes service location in every activity; and customers' JavaScript and Liquid handlers
  move from Elsa 2's MediatR notifications to Elsa 3's `EvaluatingJavaScript` and `RenderingLiquidTemplate`.

### W8 — Templates and docs

- `Indice.DotNet.Templates`: `src/Indice.Cases` (`Program.cs`, `README.md`, package versions) and the copy under
  `Indice.DotNet.Templates.Web/Templates/Cases`. The README's `ElsaContext` migration instructions change with D4.
- `docs/Cases-Product.md` names Elsa 2 in seven places.
- `UPGRADING.md`: the customer-facing upgrade guide, including the dry-run step.

---

## 6. The two options

### Option 1 — In-place upgrade

`Indice.Features.Cases.Workflows` becomes the Elsa 3 implementation. The Elsa 2 code is deleted from the platform.
Each deployment cuts over once.

**First deployment of the new version**

1. *Ahead of time, on the current version:* run the dry run against a copy of production. It reports definition
   conversion results and the instance classes. Classes D and E must be zero, or resolved, before going further.
2. Stop the old host. Every active instance is now suspended.
3. Start the new host. Before the workflow-actions API accepts traffic it: creates the `Elsa3` schema; converts,
   imports and publishes definitions; re-seats instances according to D8; writes the ledger.
4. Go/no-go on the ledger report and a smoke run of the test kit.
5. Open traffic.

**Rollback.** Redeploy the previous build. The v2 tables were never written to, so it resumes where it stopped.
This is only clean **before step 5**: once cases move on Elsa 3, Elsa 2's copy of them is stale. After go-live the
only direction is forward.

| For | Against |
| --- | --- |
| One package, one engine, one process, from day one | No fallback for class D/E instances: the customer must let them finish on the old version or fix them by hand before upgrading |
| Nothing extra to maintain | The whole promise rests on S3. If re-seating is unreliable there is no plan B inside this option |
| Simplest story for new customers | One-way cutover with a short rollback window |
| | The Elsa 2 reference implementation disappears from the build; the golden transcripts are all that is left to test against |

One mitigating fact: the last Elsa 2 build stays on NuGet as `Indice.Features.Cases.Workflows` 8.x. It is frozen
and unpatched, but a customer can stay on it, and tooling can reference it. Option 2 is the decision to keep
patching that line for a fixed period and to build the tooling around it.

### Option 2 — Option 1 plus a maintained Elsa 2 line

Everything above, and Elsa 2 stays available and patched for a fixed period, talking to Cases only through contract v1.

#### 6.1 Where the Elsa 2 line lives

v10 is already a breaking major that drops .NET 8 and 9, so the engine swap rides on it: **8.x is the Elsa 2 line,
10.x is the Elsa 3 line.** That leaves two ways to carry Elsa 2 (decision D2):

| | **2a. Same package, 8.x servicing line** *(proposed)* | **2b. New package id `…Workflows.Elsa2`, same assembly name** |
| --- | --- | --- |
| What it is | `Indice.Features.Cases.Workflows` 8.x keeps shipping fixes from a servicing branch | The Elsa 2 code moves to its own repository and package, compiled against platform 10 |
| New repository, pipeline, history surgery | none | yes |
| Elsa 2 code must keep compiling against each platform 10 release | no | yes |
| Persisted type names (2.4) | unchanged, no SQL scripts | unchanged, no SQL scripts |
| Elsa 2 as a separate process next to a platform 10 host | yes | yes |
| Elsa 2 **inside** a platform 10 host | **no** | yes |

The last row is the only thing 2b buys. `Indice.Features.Cases.Workflows` 8.67.0 declares
`Indice.AspNetCore >= 8.67.0` with no upper bound **[verified]**, so NuGet will restore it into a host that also has
`Cases.Server` 10 and bind it to `Indice.AspNetCore` 10: code compiled against 8.x running on a major that was
allowed to break it. Under 2a that mix is unsupported. A customer who wants platform 10 with Elsa 2 runs the engine
as a second process built from 8.x packages (topology A2). Choose 2b only if a real customer needs both in one process.

Steps for 2a:

1. Cut `release/8.x` from the last 8.x tag before the v10 work (`feature/drop-net-8-9`, the engine swap) lands on
   `develop`. The repository has tags and no release branches today, so this is a new convention.
2. Publish a servicing policy: security and compatibility fixes only, no features. .NET 8 and 9 are already out of
   support (E12), so 8.x effectively runs on .NET 10, whose support ends on 2028-11-14. That is the latest possible
   end of life for the Elsa 2 line (D7).
3. Ship two additions as an 8.x minor: an **export endpoint/CLI** that dumps active instances through Elsa 2's own
   serializer for W4, and a **drain mode** switch that rejects `start-workflow`.
4. Give 8.x's `Indice.AspNetCore` dependency an upper bound below 9.0, so restoring it into a platform 10 host
   produces a NuGet warning or error instead of a silent bind.
5. Tell customers who stay to pin the range (`[8.67.0,9.0.0)`). An unpinned "update everything" crosses to 10.x.
   It fails loudly, because custom activities stop compiling, but the pin avoids the surprise.
6. Freeze contract v1 across both majors (6.3).

#### 6.2 What a customer can do with it

| Topology | Packages | Processes | What happens |
| --- | --- | --- | --- |
| **A1. Stay on 8.x** | all 8.x | 1 | Change nothing. Patched until the Elsa 2 line's end of life. Migrate later |
| **A2. Platform 10, Elsa 2 engine** | host 10.x, engine 8.x | 2 | The main host runs platform 10 without the workflow package. A second host built from 8.x packages runs Elsa 2, the designer and `/http-activities`. For a customer who needs v10 before their workflows can move |
| **B. Drain** | host 10.x, engine 8.x | 2, temporarily | The main host runs Elsa 3 and owns new cases. The 8.x host runs in drain mode on the same `WorkflowDb` and owns the cases that were already running. Remove it when its active count reaches zero |
| **C. Cut over** | all 10.x | 1 | Exactly the Option 1 deployment |

A customer can also combine them: re-seat classes A–C at cutover and leave only D/E on the 8.x host. Drain time
is set by the longest wait in the definitions; in the reviewed estate (2.5) that is a 300-day deadline.

A2 and B rely on the HTTP seam between Cases and the engine working across two processes. The seam is there, but
the code and docs only ever describe it inside one process, so the split deployment is **[to prove]** (P7).

#### 6.3 What the two-process topologies cost

- **Contract v1 has to survive v10.** A platform 10 `Cases.Server` must still call an 8.x engine's
  `api/workflow-actions/*`, and an 8.x engine must still call platform 10's `manage/workflow-integration/*`, with
  the same client-credentials setup. v10 can add to those two APIs; it cannot rename or remove. A CI job that runs
  the test kit with `Cases.Server` 10 against `Workflows` 8.x keeps that honest.
- For B, a router in `Cases.Server`: a composite `ICasesWorkflowManager` over two `WorkflowHttpClient`s.
  `StartWorkflow` always goes to Elsa 3. Everything else goes to whichever engine owns the case — Elsa 3 first, the
  8.x host when Elsa 3 has no instance for that correlation id. That needs one additive contract endpoint to tell
  "no instance" from "no actions".
- Inbound `/http-activities/*` requests for old instances arrive at the main host and must be forwarded to the 8.x host.
- In B the 8.x host's designer is not exposed; Elsa 2 definitions are frozen at cutover.
- A template for the 8.x engine host in `Indice.DotNet.Templates`, and two processes to deploy and monitor.

A2 and B break the "one host" wish, but only for the customers who need them, and B only until their old cases finish.

| For | Against |
| --- | --- |
| Every customer has a path, including ones with un-migratable instances | The whole platform 8.x line needs servicing, not one package: `Workflows` 8.x depends on `Indice.AspNetCore` 8.x |
| No new package, repository or pipeline; nothing to extract (2a) | We keep patching an engine whose dependencies are the reason we are leaving it |
| Elsa 2 code is never recompiled against a newer platform (2a) | v10 loses the freedom to break two APIs (contract v1) |
| Elsa 2 stays runnable as the reference for the test kit | The same package id means a different engine per major; customers who stay must pin |
| Highest-fidelity instance export | Platform 10 with Elsa 2 costs a second process (A2); B adds a router and a proxy |
| A hard end-of-life date comes for free: .NET 10's | Risk that "temporary" legacy use becomes permanent if that date is not published up front |
| Sets the pattern for Elsa 3 → 4: one engine generation per platform major | |

---

## 7. Comparison

| | Option 1 | Option 2 |
| --- | --- | --- |
| Elsa 3 adapter, converter, migrator, Studio hosting | yes | yes, identical |
| Hosting after migration | one host | one host |
| Hosting during migration | one host | one host (A1, C) or two (A2, B) |
| Customer with class D/E instances | must drain on the old version first, or fix by hand | stays (A1, A2) or drains (B) |
| If S3 fails | option is not viable as stated | still viable through B |
| Rollback after go-live | none | none for re-seated cases; old cases on the 8.x host are unaffected |
| Elsa 2 security fixes | none; frozen 8.x package | yes, until end of life |
| Extra ongoing cost | none | servicing the 8.x line until its end of life; contract v1 kept stable in v10 |
| Extra one-time build | none | release branch, export and drain switch on 8.x (small); router, proxy and engine-host template (medium, only for A2/B) |
| Reuse for Elsa 4 | converter and test kit | converter, test kit and the one-engine-per-major pattern |

**Recommendation: Option 2 with carrier 2a**, and the two-process tooling built only if the inventory (P0) or the
S3 result says a real customer needs it. Until then Option 2 costs a servicing branch and a support policy more
than Option 1.

---

## 8. Phases and gates

Sizes are rough relative estimates (S ≈ days, M ≈ 1–2 weeks, L ≈ 3–5 weeks for one developer), not commitments.

| Phase | Content | Size | Exit |
| --- | --- | --- | --- |
| **P0 Baseline** | W1 (contract v1, test kit, golden transcripts on Elsa 2). Inventory tool run at 2–3 customers: definitions, activity types used, expression corpus, active instance shapes. `dotnet list package --vulnerable` on the Elsa 2 graph | L | Transcripts committed; inventory report in hand |
| **P1 Spikes** | S1–S5 below, time-boxed, throwaway code | M | Written result per spike |
| **Gate G1** | Decide D1, D5, D8, D11 on the evidence from P0 and P1 | | |
| **P2 Legacy line** *(Option 2)* | 6.1: `release/8.x`, servicing policy, export and drain switch | S | An 8.x build from the branch passes the test kit |
| **P3 Adapter** | W2, W6, W7 base classes | L | Test kit green on Elsa 3 for definitions authored natively in v3 |
| **P4 Converter** | W3 | L | Test kit green on Elsa 3 for the **converted** canonical definitions; inventory definitions convert with a clean report |
| **P5 Migrator** | W4 | L–XL | Mid-flight scenarios green for classes A–C; dry run against a production copy |
| **P6 Hosting** | W5, W8 | M | Template host runs Cases + Elsa 3 + Studio with IAM login |
| **P7 Two-process tooling** *(Option 2, if needed)* | 6.3, starting with the split-deployment proof | M | Platform 10 host with an 8.x engine host passes the test kit; mixed-engine scenario green |
| **P8 Pilot** | One internal environment, then one customer, from a production copy first | M | Ledger clean; no behavior diffs reported |
| **P9 Release** | Platform v10, upgrade guide, 8.x support policy | S | |

P3, P4 and P6 can overlap. P5 depends on P3 and P4.

**Spikes**

| # | Question | Pass looks like |
| --- | --- | --- |
| S1 | Does Elsa 3 sit inside our v10 host next to Minimal APIs, our OpenAPI document and our auth schemes, on every framework v10 targets? | `/elsa/api` and `/http-activities` served; no route, Swagger or DI conflicts; same result on .NET 11 if v10 targets it |
| S2 | Can our blocking activities match Elsa 2 end to end, inside a fork with loop-backs? | *Await Approval* alone: start by case type, list actions, synchronous resume, outcome routing, fault path, no queued stimulus (B3–B7, B10). Then archetypes 1 and 6 from W1: a self-looping branch and a loop back into a fork, with a wait-any join. Plus B17 |
| S3 | Can a parked instance be re-seated? | Class A, B and C samples continue correctly on Elsa 3, including `Timer`, `StartAt` and `HttpEndpoint` as the parked activity |
| S4 | Does Studio run at `/workflow` in the same host with IAM login, and can an author bind a definition to a case type? | Login with `cases-ui`; policy enforced on Elsa endpoints; binding editable |
| S5 | Does the expression shim reproduce Elsa 2 results on Jint 4? | The reviewed estate's 223 scripts and templates evaluate identically, or the differences are listed; variables created from code work |

**If S3 fails:** Option 1 is off the table. Option 2 with topology B becomes the plan, and W4 shrinks to a report.

---

## 9. Risks

| Risk | Likelihood | Impact | Mitigation |
| --- | --- | --- | --- |
| Re-seating does not work reliably for parallel branches or built-in blockers | medium–high | high | S3 before any commitment; class-by-class fallback; Option 2 topology B |
| Customer expressions behave differently on Jint 4 or with System.Text.Json shapes instead of `JToken` | medium | high | S5 on a real corpus; shim; per-definition replay in the dry run |
| Loops and wait-all joins cannot be converted or re-seated automatically | medium | medium | Report in the dry run; manual conversion guide; drain |
| Loop-backs into and inside Fork/Join branches behave differently on Elsa 3 (#7724). 10 of 12 reviewed definitions contain cycles | high | high | First scenarios in S2; pin the flowchart mode; if it cannot be made to match, ship Indice-owned fork and join activities with Elsa 2's semantics |
| An Elsa 3 minor release breaks the host (E8, E11) | medium | medium | Pin the Elsa version per platform release; upgrade deliberately with the test kit |
| Only one customer estate has been reviewed (2.5), and only its definitions and code, not its live instances | certain | medium | P0 inventory at one or two more customers, including active instance shapes, before G1 |
| Customer custom activities take longer to port than expected | medium | medium | W7; Option 2 topologies A1/A2 remove the deadline |
| Studio under a sub-path or behind our auth needs more work than a spike shows | low–medium | medium | S4; Blazor Server as the fallback flavor |
| The legacy line never dies | medium | medium | End-of-life date published with v10 (D7); .NET 10's end of support is the hard stop |
| v10 clean-up changes contract v1 or the client-credentials setup, which breaks A2 and B | medium | high | Contract documents checked in; cross-major test-kit job (6.3) |
| `Workflows` 8.x gets restored into a platform 10 host | low–medium | medium | Upper bound on its `Indice.AspNetCore` dependency; documented as unsupported; range pin |
| Elsa 4 lands sooner and differently than expected | low | medium | Section 11; nothing here depends on its API |

---

## 10. Decisions needed

| # | Decision | Proposal |
| --- | --- | --- |
| D1 | Option 1 or Option 2 | Option 2; confirm at G1 |
| D2 | Where the Elsa 2 line lives: the 8.x servicing line (2a) or a separate `…Workflows.Elsa2` package (2b) | 2a, unless a customer needs platform 10 and Elsa 2 in one process. Either way the assembly name stays |
| D3 | Version | Settled: platform v10, together with dropping .NET 8 and 9 |
| D4 | Elsa 3 schema: who applies migrations | New `Elsa3` schema in `WorkflowDb`; Elsa-applied by default, opt-out for customers who script DDL |
| D5 | Studio flavor | Hosted WebAssembly, pending S4 |
| D6 | Bug-for-bug list (4.3) | Keep all, document, fix later |
| D7 | Elsa 2 line support window | Publish with v10; no later than 2028-11-14, when .NET 10 support ends |
| D8 | Default migration policy | Background sweep + on-demand, with Eager as a switch, pending S3 |
| D9 | Analyzer/codemod for customer activities | Build it. One estate alone has 33 activities and 27 injected service types to rewrite by the same mechanical rule |
| D10 | Elsa 3 version to start on | Pin 3.11.x; move only with a green test kit |
| D11 | Case type ↔ definition binding | Labels if S4 confirms; otherwise an Indice-owned binding |

---

## 11. Elsa 4 readiness

What is known (E10): a separate codebase, preview quality, a Design/Runtime split with a published artifact between
them, and an explicit statement that Elsa 3 is the production choice. There is no migration tooling from 3 to 4 and
no date.

What we do now, as part of this work rather than in addition to it:

1. **Engine-neutral IR in the converter (W3).** The 2 → 3 converter is reader → IR → writer. A 3 → 4 converter
   reuses the IR and replaces one end.
2. **Engine-agnostic test kit (W1).** It only knows contract v1. It will tell us whether an Elsa 4 adapter behaves
   the same on day one.
3. **Keep engine types out of our public API.** Every item in 2.3 is a place where the next engine change reaches
   customer code. W2 and W7 should end with fewer of them, not the same number with different namespaces.
4. **Own the case type binding** if D11 goes that way. Elsa 4 pins a running execution to its published artifact;
   a binding we own maps cleanly onto that.
5. **One engine generation per platform major.** 8.x is Elsa 2, 10.x is Elsa 3. An Elsa 4 move would be the next
   major, with 10.x as its servicing line, the same test kit and the same two-process tooling.
6. **Watch:** the `elsa-foundation` repository, `v4.elsaworkflows.io`, and elsa-core #8204 / #8243 for the adapter
   boundary the Elsa team itself settles on.

---

## 12. Sources

- Elsa V2 → V3 migration guide: <https://docs.elsaworkflows.io/guides/migration-v2-to-v3.md>
- Elsa roadmap (refreshed 2026-09-30): <https://github.com/elsa-workflows/elsa-core/blob/main/ROADMAP.md>
- Elsa 4 preview: <https://www.elsaworkflows.io/elsa-4>, <https://v4.elsaworkflows.io/>, <https://github.com/elsa-workflows/elsa-foundation>
- Elsa 4 tracking issues: elsa-workflows/elsa-core#8742, elsa-workflows/elsa-core#8204, elsa-workflows/elsa-core#8243
- Fork/Join bookmark issue: elsa-workflows/elsa-core#7724
- Elsa source at tag `3.11.0` (`core/`, `studio/`, `extensions/`) and branch `2.x`
- NuGet package metadata for `Elsa` 2.17.0 and 3.11.0 and their module packages, and for `Indice.Features.Cases.Workflows` 8.67.0
- .NET support dates: <https://builds.dotnet.microsoft.com/dotnet/release-metadata/releases-index.json>
- One customer's workflow folder (12 definitions, 43 source files), reviewed locally and deliberately not included here
