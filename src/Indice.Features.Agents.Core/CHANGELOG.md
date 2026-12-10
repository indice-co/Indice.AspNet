# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [8.68.0]
### Added grounding a conversation to a knowledge base category.
- `ChatTopic` has a new optional `Category` (max 256 characters). When a conversation is created with it, every knowledge (RAG) answer
  is retrieved only from documents whose category is that path or nested under it, using `/` as the separator:
  `Acme` matches `Acme`, `Acme/Faq` and `Acme/Faq/Cards` but not `AcmeCorp`. Documents without a category are excluded.
- Category matching follows the database collation, which is case-insensitive by default (`acme` matches `Acme/Faq`). Categories
  are not supported on a case-sensitive database: the cached outline and starters of `Acme` and `acme` would be shared.
- The category scopes retrieval only; it is not an authorization boundary, since the caller can change or omit it.
- The Dex app picks it up from the `?category=Acme/Faq` deep link (sticky for the browser tab, an empty `?category=` clears it)
  and the widget from `data-category="Acme/Faq"`. The widget always passes its category, so a widget without `data-category` clears
  the one a previous widget left in the tab.
- An embedded chat is resumed only in the category it was created in (compared as a normalized, case-insensitive path); a widget
  of another category starts a new chat.
- A topic with only a category (no `ReferenceId`) does not autostart the conversation nor skip asking for a case reference.
- `CategoryPath` holds the path rules (`Normalize`, `GetRelative`, the `WithinCategory` query filters and `MaxLength`).

### Added conversation starters driven by the knowledge base.
- `GET {prefix}/my/chats/suggestions?category=Acme/Faq` returns the prompts offered on an empty chat
  (`ChatSuggestions.Prompts`): the purpose prompt first, then the curated suggestions (see below), then questions of the public FAQ
  documents within the category in the slots left, or the fallback prompts when there are neither; at most
  `Dex:Discovery:MaxSuggestions` (default 3). It is anonymous when
  `AllowAnonymousChatCreation` is on. The Dex app shows these instead of its hard-coded starters, which are gone.
- Starters are in the language of the request's UI culture (`CultureInfo.CurrentUICulture`), as resolved by the host's request
  localization middleware (`UseRequestLocalization`); without it, in the server's culture. Languages are matched by their primary
  subtag (`el-GR` matches documents ingested as `el`, and the other way round); FAQ questions in that language (or of no language)
  are preferred, questions in any other language are offered when there are none.
- `Dex:Discovery:PurposePrompts` and `Dex:Discovery:FallbackPrompts` are keyed by language code, falling back to
  `Dex:Discovery:DefaultLanguage` (default `en`). The purpose prompt ships in `en`, `el`, `de`, `fr` and `es`; map a language to an
  empty string to leave it out in that language.
- New `IKnowledgeDiscoveryService` (registered by `AddAgents`) behind the endpoint, the purpose answer and the intent classifier,
  and `LanguageCode` with the language matching rules.
- What it reads is cached per category and language for `Dex:Discovery:CacheDuration` (default 5 minutes, `00:00:00` turns it off)
  by the new singleton `KnowledgeDiscoveryCache`, over the host's `HybridCache` (`Microsoft.Extensions.Caching.Hybrid`):
  - `AddAgents` calls `services.AddHybridCache()`, which keeps a `HybridCache` the host registers itself (e.g. to configure
    `HybridCacheOptions`); its L1 is the host's `IMemoryCache`, and an `IDistributedCache` the host registers (Redis, SQL Server)
    becomes its L2, so the instances of a farm share the starters and outlines;
  - lookups of the same key at once read the knowledge base once (stampede protection), and the cached outlines and starters are
    immutable, so local hits hand out the same instance without deserializing;
  - the entries are keyed `dex:discovery:*` and tagged `KnowledgeDiscoveryCache.Tag` (`dex:discovery`); `DocumentsService` evicts
    them (`RemoveByTagAsync`) whenever it ingests or clears documents, locally and in the distributed cache; the local caches of the
    other instances catch up when their entries expire. A custom `IDocumentsService` should call
    `await KnowledgeDiscoveryCache.InvalidateAsync()` after its writes. `DocumentsService` takes the cache as a new constructor argument.
  - As the local cache is the host's `IMemoryCache`, bound it there (`AddMemoryCache(o => o.SizeLimit = ...)`) if requests for many
    categories are a concern; `HybridCacheOptions.MaximumKeyLength` (default 1024) is well above the longest key.

### Added curated conversation starters (prompt suggestions).
- Suggestions are stored in the new table `dex.PromptSuggestion` (see the breaking change below), so that demos and clients get
  predictable starters even when their knowledge base has few or unclear FAQ questions. Each has a `Text` (max 256 characters), an
  optional `Category` path, an optional `Language` (stored as its primary subtag) and an `Order`.
- Managed on the documents (ingestion) endpoint group, with its authorization:
  - `GET {prefix}/documents/suggestions?category=&language=&search=&page=&size=` lists them (`category` keeps that path and the ones
    nested under it);
  - `POST {prefix}/documents/suggestions` adds one (`{ "text", "category", "language", "order" }`);
  - `DELETE {prefix}/documents/suggestions/{suggestionId}` removes one.
- Which are offered in a conversation grounded on a category:
  - the suggestions of that category or nested under it first, then the general ones (of no category), each group by `Order`;
    the suggestions of an ancestor category are not offered, as its documents are out of the conversation's reach;
  - without a category, the general ones only;
  - in the user's language or of no language when there are any, otherwise in any language;
  - the questions of the FAQ documents fill the slots left; the fallback prompts are offered only when there are neither.
- They are also offered after the assistant describes itself (the purpose answer).
- New `IPromptSuggestionsService` (`PromptSuggestionsService`, registered by `AddIngestionFeature`). Adding or removing a suggestion
  evicts the `KnowledgeDiscoveryCache`; a custom implementation should call `await KnowledgeDiscoveryCache.InvalidateAsync()` after its writes.
- `KnowledgeDiscoveryService.ComposeSuggestions` takes the curated suggestions and the FAQ questions together as `starters`.

### Changed questions about the assistant itself.
- The intent classifier labels them with `Intent.Type` `"purpose"` (`Intent.PurposeType`, `Intent.IsPurpose`), which routes them to
  the purpose responder. Previously the route depended on a `purpose_of_agent` category that the classifier never returned.
- The purpose responder answers from an outline of the public documents within the conversation's category (titles grouped by
  their category relative to it) and then offers the conversation starters, in the language of the question, as a multiple choice.
- Hosts that override the `IntentClassifier` or `PurposeResponder` prompts should apply the same changes to their copies:
  the `Type` "purpose" rule replaces the `Category` line (the `categories` template argument is gone), and the purpose
  responder is told about the `KNOWLEDGE BASE OUTLINE` of its user message.

### Changed the intent classifier to judge what is in scope against the knowledge base.
- Its user message now holds the `KNOWLEDGE BASE OUTLINE` of the documents within the conversation's category (private ones
  included, at most `Dex:Discovery:MaxOutlineDocuments`, default 50) before the `QUESTION`, so a conversation grounded on a client
  is in scope for that client's subjects only. The default prompt no longer describes a fixed set of subjects.
- `Intent.Language` now holds the language the question is written in (one of `Dex:Taxonomy:Languages`), used for the starters;
  retrieval is still not filtered by language.
- `IntentClassifier` takes `IKnowledgeDiscoveryService` as a new constructor argument.

> **Action required: hosts that override the `IntentClassifier` prompt must update their copy.**
> Replace the description of the subjects with the outline rules of the default prompt (`AgentsConstants.IntentClassifier`):
> - **`IsInScope`** is judged by the subjects of the `KNOWLEDGE BASE OUTLINE`, not by a fixed list of subjects.
> - **`Language`** is the language the `QUESTION` is written in.
>
> An override that keeps a fixed list of subjects ignores the outline: in a conversation grounded on one client, questions about
> the subjects of other clients are still taken as in scope (and answered from that client's documents only), and the starters
> may be offered in the wrong language.

### Changed the master intent router to send requests for information to the knowledge agent.
- The default `IntentRouter` prompt now has routing rules: a request for information (products, services, features, policies,
  procedures, comparisons with other products) goes to the `knowledge` agent even when the router is unsure its knowledge base
  covers it, since that agent judges it against its documents; an agent described as used only when asked explicitly is never
  chosen as a fallback. Previously a question such as "How does IAM compare with Azure Entra?" could go to the `demo` agent.
- The router prompt now lists each agent's capabilities and domains (template arguments `capabilities` and `domains` of each
  of the `agents`), as the system-one router already did, besides its description and tools.
- The `demo` agent's description says it is used only when the user explicitly asks for it.

> **Action required: hosts that override the `IntentRouter` prompt (`Prompts/IntentRouter.txt`) should update their copy.**
> - The field of the agent is **`AgentName`** (the `RouteDecision` property); a copy that asks for another name, such as `Target`,
>   contradicts the response schema.
> - Add the routing rules and the `capabilities`, `domains` and `tools` of each agent from the default prompt
>   (`AgentsConstants.PromptDefaults.IntentRouter`). Without them, the router sees only the descriptions, and a generic agent such
>   as `demo` may be picked for questions the `knowledge` agent should answer.

### Changed the language of the answers to the language of the user's message.
- The default `AnswerComposer` and `PurposeResponder` prompts tell the model to answer in the language of the question, whatever
  the language of the documents, the conversation history or the user interface, translating what it uses from the documents.
  Previously no prompt named the answer language, so an English question answered from Greek documents could get a Greek answer.
- The out-of-scope explanations of the intent classifier (`OutOfScopeReason`) and of the master intent router (`Reason`) are in
  the language of the user's message too.
- `Profile.PreferredLanguage` now only settles messages whose language is unclear (a name, a code or a single word); before,
  the answer was always written in it.

> **Action required: hosts that override the `AnswerComposer`, `PurposeResponder`, `IntentClassifier` or `IntentRouter` prompts**
> should add the language rules of the default prompts to their copies; without them, the model tends to answer in the language
> of the documents.

### Changed document ingestion: categories and languages are free-form.
- Categories are internal paths that organize the documents in a tree and are never validated against a list; languages are
  not validated against `Dex:Taxonomy:Languages` either (the ingest endpoint still requires a valid culture name).
- The `category` of the ingest request takes precedence over the first `#` heading of a FAQ document; the heading is the fallback.
- Categories are stored normalized: every segment trimmed, empty segments dropped (` /Acme / Faq/ ` becomes `Acme/Faq`).
- Categories longer than 256 characters are rejected (`CATEGORY_TOO_LONG`, or a validation problem on the ingest endpoint).
- Languages longer than 16 characters are rejected with `LANGUAGE_TOO_LONG` before any embedding is generated (callers of
  `IngestionPipeline` that bypass the ingest endpoint's validation no longer fail on save after paying for the embeddings).

### Changed the weather tool to turn on with its API key.
- `AddAgentsCore` registers the `get_weather` tool of the knowledge agent when `Dex:Weather:ApiKey` is configured, so a host
  turns it on (or off) from configuration and a restart, without code changes or a redeployment.
- `AddWeatherTool` can still be called to change the settings in code; calling it as well, or more than once, registers the tool
  once and applies every configuration action. Hosts that guarded the call on the key themselves can drop that code.
- `WeatherToolOptions.ConfigurationSection` holds the section name (`Dex:Weather`).

### Removed
- `Dex:Taxonomy:Categories` (`TaxonomyOptions.Categories`). The setting is ignored if left in configuration.
- `Intent.Category`, `RetrievalFilters.Category` and `DocumentChunk.Category`: chunks no longer carry a category of their own,
  retrieval filters by the document category only.
- `Profile.PreferredCategories` is kept for future use; it is not validated nor used yet.

### Breaking: the `Category` column of `dex.Document` grew from 128 to 256 characters, and `dex.Chunk` lost its `Category` column.
- Databases created by `EnsureCreated` or migrations of the integrator project must be updated before deploying this version,
  either by adding a migration for `AgentsDbContext` or by altering the tables:
```sql
-- SQL Server
ALTER TABLE [dex].[Document] ALTER COLUMN [Category] NVARCHAR(256) NULL;
GO
-- Optional: the column is no longer mapped, so it can stay until it is convenient to drop it.
ALTER TABLE [dex].[Chunk] DROP COLUMN [Category];
GO
```
- Existing data needs no change. Documents ingested with plain categories (e.g. `faq`) keep them; re-ingest them under a path
  (e.g. `Acme/Faq`) to scope them to a client.

### Breaking: new table `dex.PromptSuggestion`.
> **Action required: create the table before deploying this version.** The conversation starters (`my/chats/suggestions`) and the
> purpose answer read it, so they fail until it exists. `EnsureCreated` does not add tables to an existing database: add a
> migration for `AgentsDbContext` in the integrator project, or create it:
```sql
-- SQL Server
CREATE TABLE [dex].[PromptSuggestion] (
    [Id] UNIQUEIDENTIFIER NOT NULL,
    [Text] NVARCHAR(256) NOT NULL,
    [Category] NVARCHAR(256) NULL,
    [Language] NVARCHAR(16) NULL,
    [Order] INT NOT NULL CONSTRAINT [DF_PromptSuggestion_Order] DEFAULT 0,
    [CreatedAt] DATETIMEOFFSET NOT NULL,
    CONSTRAINT [PK_PromptSuggestion] PRIMARY KEY ([Id])
);
GO
CREATE INDEX [IX_PromptSuggestion_Category_Language] ON [dex].[PromptSuggestion] ([Category], [Language]);
GO
```
