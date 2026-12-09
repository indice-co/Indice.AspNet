using Indice.Features.Agents.Core.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace Indice.Features.Agents.Core;

/// <summary>Root options for the Dex RAG template. Bound from the <c>Dex</c> configuration section.</summary>
public class AgentsOptions
{
    /// <summary>Default embedding vector dimensionality used when a deployment-specific value is not configured.</summary>
    public const int EmbeddingDimensionsDefault = 1536;

    /// <summary>Azure OpenAI connection and deployment configuration.</summary>
    public AzureOpenAIOptions AzureOpenAI { get; set; } = new();

    /// <summary>Retrieval-time knobs (NumberOfCandidates, NumberOfResults, query expansion, etc).</summary>
    public RetrievalOptions Retrieval { get; set; } = new();

    /// <summary>Pipeline-level feature flags.</summary>
    public DefaultPipelineOptions Pipeline { get; set; } = new();

    /// <summary>Chat session behavior (history window, title auto-generation).</summary>
    public SessionOptions Session { get; set; } = new();

    /// <summary>Ingestion-time knobs (root path, chunk sizes, embedding batch size).</summary>
    public IngestionOptions Ingestion { get; set; } = new();

    /// <summary>Allowed language values constrained by the host application.</summary>
    public TaxonomyOptions Taxonomy { get; set; } = new();

    /// <summary>What the assistant offers to help the user discover the knowledge base (conversation starters).</summary>
    public DiscoveryOptions Discovery { get; set; } = new();

    /// <summary>Master-router behavior (the default agent an unspecified request maps to).</summary>
    public RoutingOptions Routing { get; set; } = new();

    /// <summary>System-one decision model behavior (confidence threshold).</summary>
    public SystemOneOptions SystemOne { get; set; } = new();

    /// <summary>
    /// When true we enable additional triggers and debug handles for development and testing.
    /// This is not a security boundary; do not rely on it to protect sensitive data. 
    /// </summary>
    public bool DebugMode { get; set; } = false;

    /// <summary>
    /// Optional callback to configure the <see cref="DbContextOptionsBuilder"/> for the <see cref="AgentsDbContext"/>.
    /// </summary>
    public Action<IServiceProvider, DbContextOptionsBuilder>? ConfigureDbContext { get; set; }

    /// <summary>
    /// Optional callback to configure the standalone <see cref="ModelsOptions"/> (per-role <see cref="ChatOptions"/>
    /// and universal tools). Applied after <c>Dex:Models</c> configuration binding when <see cref="ModelsOptions"/>
    /// is resolved. Use it to register tools shared across pipeline steps.
    /// </summary>
    public Action<ModelsOptions>? ConfigureModelOptions { get; set; }

    /// <summary>Azure OpenAI service endpoint, credentials, and per-role deployment names.</summary>
    public class AzureOpenAIOptions
    {
        /// <summary>Azure OpenAI resource endpoint, e.g. <c>https://my-resource.openai.azure.com</c>.</summary>
        public string? Endpoint { get; set; }

        /// <summary>API key. Prefer Managed Identity in production; this template uses keys for simplicity.</summary>
        public string? ApiKey { get; set; }

        /// <summary>Endpoint of the resource hosting the <see cref="AzureOpenAIDeployments.SystemOne"/> deployment. Falls back to <see cref="Endpoint"/>.</summary>
        public string? SystemOneEndpoint { get; set; }

        /// <summary>API key for <see cref="SystemOneEndpoint"/>. Falls back to <see cref="ApiKey"/>.</summary>
        public string? SystemOneApiKey { get; set; }

        /// <summary>Deployment names per role.</summary>
        public AzureOpenAIDeployments Deployments { get; set; } = new();

        /// <summary>Dimensionality of the embedding model in use.</summary>
        public int EmbeddingDimensions { get; set; } = EmbeddingDimensionsDefault;
    }

    /// <summary>Role-bound Azure OpenAI deployment names.</summary>
    public class AzureOpenAIDeployments
    {
        /// <summary>Strong reasoning deployment used for intent classification and final answer composition.</summary>
        public string? Reasoning { get; set; }

        /// <summary>Fast/cheap deployment used for query rewriting and reranking.</summary>
        public string? Fast { get; set; }

        /// <summary>Embedding deployment used for chunk and query vectorization.</summary>
        public string? Embedding { get; set; }

        /// <summary>
        /// Optional system-one decision deployment (e.g. Microsoft-Decision-1) used by the master intent router before it
        /// falls back to the <see cref="Reasoning"/> model. Used only when <see cref="SystemOneOptions.Enabled"/> is <c>true</c>.
        /// </summary>
        public string? SystemOne { get; set; }
    }
    /// <summary>Retrieval-time knobs.</summary>
    public class RetrievalOptions
    {
        /// <summary>Number of candidates retrieved per rewritten query before reranking.</summary>
        public int NumberOfCandidates { get; set; } = 10;

        /// <summary>Number of top candidates returned to the composer after reranking.</summary>
        public int NumberOfResults { get; set; } = 5;

        /// <summary>Number of query rewrites generated by the rewrite step (1 means the original question only).</summary>
        public int QueryExpansion { get; set; } = 2;

        /// <summary>Optional minimum similarity score below which candidates are discarded.</summary>
        public double MinScore { get; set; } = 0.2;

        /// <summary>Maximum characters of each candidate's content included in the rerank prompt — bounds prompt size and cost.</summary>
        public int RerankSnippetLength { get; set; } = 240;
    }

    /// <summary>Pipeline-level feature flags.</summary>
    public class DefaultPipelineOptions
    {
        /// <summary>When false, the reranker step is skipped and embedding-similarity order is preserved.</summary>
        public bool EnableRerank { get; set; } = true;

        /// <summary>When false, the rewrite step is skipped and the original question is used verbatim. Note: rewriting is also what condenses follow-up questions into standalone retrieval queries using the conversation history — disabling it degrades multi-turn retrieval.</summary>
        public bool EnableQueryRewrite { get; set; } = true;

        /// <summary>When true, the composer is instructed to refuse answers that cannot be grounded in retrieved context.</summary>
        public bool StrictGrounding { get; set; } = true;
    }

    /// <summary>Chat session behavior.</summary>
    public class SessionOptions
    {
        /// <summary>Number of recent turns (user + assistant message pairs) loaded into the RAG pipeline and returned on session-detail reads. Each turn maps to two persisted messages.</summary>
        public int HistoryWindow { get; set; } = 5;

        /// <summary>When true, the session title is auto-generated from the first user message.</summary>
        public bool TitleAutoGenerate { get; set; } = true;

        /// <summary>Maximum number of messages allowed in a session. Each turn persists two messages (user + assistant). Zero or negative disables the limit.</summary>
        public int MaxMessagesPerSession { get; set; } = 10;

        /// <summary>Maximum number of sessions allowed per user. Zero or negative disables the limit.</summary>
        public int MaxSessionsPerUser { get; set; } = 20;

        /// <summary>Maximum number of tokens (prompt + completion) allowed per session. Zero or negative disables the limit.</summary>
        public int MaxTokensPerSession { get; set; } = 40000;

        /// <summary>Reply returned in place of an answer when a session hits <see cref="MaxMessagesPerSession"/> or <see cref="MaxTokensPerSession"/>. Not persisted to the transcript.</summary>
        public string LimitReachedMessage { get; set; } = "This conversation has reached its usage limit. Please start a new conversation or contact support.";

        /// <summary>Error detail returned when session creation is blocked by <see cref="MaxSessionsPerUser"/>.</summary>
        public string MaxSessionsReachedMessage { get; set; } = "You have reached the maximum number of conversations. Please delete an existing conversation or contact support.";

        /// <summary>Total questions (turns) allowed per session, derived from <see cref="MaxMessagesPerSession"/> — each question persists two messages. <c>null</c> when the limit is disabled.</summary>
        public int? GetQuestionsTotal() => MaxMessagesPerSession > 0 ? MaxMessagesPerSession / 2 : null;

        /// <summary>Questions already used in a session holding <paramref name="messageCount"/> persisted messages, capped at <see cref="GetQuestionsTotal"/> (covers limits lowered after the fact). A trailing unanswered user message (failed turn) counts as a used question. <c>null</c> when the limit is disabled.</summary>
        public int? GetQuestionsUsed(int messageCount) {
            var total = GetQuestionsTotal();
            return total is null ? null : int.Min((messageCount + 1) / 2, total.Value);
        }
    }

    /// <summary>Ingestion-time knobs.</summary>
    public class IngestionOptions
    {
        /// <summary>Target chunk size in characters.</summary>
        public int ChunkTargetChars { get; set; } = 1024;

        /// <summary>Overlap between adjacent chunks in characters.</summary>
        public int ChunkOverlapChars { get; set; } = 200;

        /// <summary>Maximum inputs per embedding call.</summary>
        public int EmbedBatchSize { get; set; } = 10;

        /// <summary>When false, ingestion is skipped and the database is left as-is.</summary>
        public bool Enabled { get; set; } = true;
    }

    /// <summary>
    /// Allowed language values constrained by the host application (e.g. a user's preferred language). Edit per client; no migration needed.
    /// </summary>
    /// <remarks>Document categories are not configured: they are internal, free-form paths (see <see cref="Models.CategoryPath"/>).</remarks>
    public class TaxonomyOptions
    {
        /// <summary>Allowed ISO-639-1 (or BCP-47) language codes.</summary>
        public IReadOnlyList<string> Languages { get; set; } = ["en", "el", "de", "fr", "es"];
    }

    /// <summary>
    /// Conversation starters offered on a new conversation and after the assistant describes itself: the curated suggestions of the
    /// category the conversation is grounded on (see <see cref="Services.IPromptSuggestionsService"/>), then the questions of its FAQ
    /// documents, which it is sure to answer, in the user's language when there are any in it.
    /// </summary>
    public class DiscoveryOptions
    {
        /// <summary>
        /// The starter that asks the assistant what it can help with, offered first, per language code (matched by its primary subtag).
        /// Map a language to an empty string to leave it out in that language.
        /// </summary>
        public Dictionary<string, string> PurposePrompts { get; set; } = new(StringComparer.OrdinalIgnoreCase) {
            ["en"] = "What can you help me with?",
            ["el"] = "Πώς μπορείς να με βοηθήσεις;",
            ["de"] = "Wobei kannst du mir helfen?",
            ["fr"] = "En quoi peux-tu m'aider ?",
            ["es"] = "¿En qué puedes ayudarme?",
        };

        /// <summary>Starters offered when there are neither curated suggestions nor FAQ questions for the conversation, per language code.</summary>
        public Dictionary<string, List<string>> FallbackPrompts { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The language of <see cref="PurposePrompts"/> and <see cref="FallbackPrompts"/> when the user's is unknown or has none.</summary>
        public string DefaultLanguage { get; set; } = "en";

        /// <summary>The maximum number of starters offered, the purpose prompt included; <c>0</c> offers none.</summary>
        public int MaxSuggestions { get; set; } = 3;

        /// <summary>
        /// The maximum number of documents in the knowledge base outline given to the intent classifier (to judge what is in scope) and to
        /// the purpose responder (to describe what the assistant can help with).
        /// </summary>
        public int MaxOutlineDocuments { get; set; } = 50;

        /// <summary>
        /// How long the starters and outlines are cached per category scope and language; <see cref="TimeSpan.Zero"/> turns the cache off.
        /// Ingesting or clearing documents, and adding or removing suggestions, evicts them at once on the instance that does it.
        /// </summary>
        public TimeSpan CacheDuration { get; set; } = TimeSpan.FromMinutes(5);

        /// <summary>
        /// The maximum number of starters and outlines cached (one per category scope, language and kind); when full, what is read is not
        /// cached until entries expire.
        /// </summary>
        public int MaxCacheEntries { get; set; } = 1000;

        /// <summary>The purpose prompt in <paramref name="language"/>, or in <see cref="DefaultLanguage"/> when there is none in it.</summary>
        public string? GetPurposePrompt(string? language) => Localize(PurposePrompts, language);

        /// <summary>The fallback prompts in <paramref name="language"/>, or in <see cref="DefaultLanguage"/> when there are none in it.</summary>
        public IReadOnlyList<string> GetFallbackPrompts(string? language) => Localize(FallbackPrompts, language) ?? [];

        private T? Localize<T>(IDictionary<string, T> values, string? language) where T : class {
            foreach (var candidate in new[] { Models.LanguageCode.GetPrimary(language), Models.LanguageCode.GetPrimary(DefaultLanguage) }) {
                if (candidate is null) {
                    continue;
                }
                // The keys are compared by their primary subtag, whatever the comparer of a dictionary bound from configuration.
                foreach (var (key, value) in values) {
                    if (Models.LanguageCode.GetPrimary(key) == candidate) {
                        return value;
                    }
                }
            }
            return null;
        }
    }

    /// <summary>Master intent-router behavior.</summary>
    public class RoutingOptions
    {
        /// <summary>
        /// The agent a chat request maps to when it does not specify one. Defaults to <c>auto</c>, which runs the
        /// master intent router; set it to a specific agent name (e.g. <c>knowledge</c>) to bypass routing.
        /// </summary>
        public string DefaultAgent { get; set; } = AgentsConstants.AgentNames.Auto;
    }

    /// <summary>System-one decision model behavior.</summary>
    public class SystemOneOptions
    {
        /// <summary>
        /// Turns the system-one decision model on. Defaults to <c>false</c>: the master intent router uses only the
        /// <see cref="AzureOpenAIDeployments.Reasoning"/> model, even when <see cref="AzureOpenAIDeployments.SystemOne"/> is configured.
        /// </summary>
        /// <remarks>Defaults to <c>false</c>.</remarks>
        public bool Enabled { get; set; }

        /// <summary>
        /// Minimum confidence a decision needs to be acted on; below it the caller falls back to the reasoning model.
        /// A choice's confidence is the probability of the chosen option, a noul's is <c>max(p, 1 - p)</c>.
        /// </summary>
        /// <remarks>Defaults to <c>0.85</c>.</remarks>
        public double MinConfidence { get; set; } = 0.85;
    }
}

/// <summary>
/// Attempt limits for the Cases workflow steps.
/// </summary>
public class CustomerWorkflowOptions
{
    /// <summary>Maximum number of ownership verification attempts allowed before the workflow fails permanently.</summary>
    public int MaxOwnershipValidationAttempts { get; set; } = 3;

    /// <summary>Maximum number of OTP code validation attempts allowed before the workflow fails permanently.</summary>
    public int MaxOtpValidationAttempts { get; set; } = 3;

    /// <summary>The payment methods offered to the user once the case data has been presented.</summary>
    public List<string> PaymentMethods { get; set; } = ["Apple Pay", "Google Pay", "Πιστωτική ή χρεωστική κάρτα"];
}

/// <summary>
/// Per-role model invocation parameters applied by the pipeline steps when calling their chat model.
/// Each role is a <see cref="ChatOptions"/>: <c>Temperature</c> and <c>MaxOutputTokens</c> bind from
/// configuration; <c>Tools</c> and the remaining knobs are set in code. Steps <see cref="ChatOptions.Clone"/>
/// the role options before adding per-step instructions.
/// </summary>
public class ModelsOptions
{
    /// <summary>Options for the reasoning deployment (intent classification, answer composition). Temperature defaults to 0 to keep pipeline outputs as deterministic as the model allows.</summary>
    public ChatOptions BaseReasoningModelOptions { get; set; } = new() { Temperature = 0.0f, ToolMode = AutoChatToolMode.Auto, MaxOutputTokens = 2048, Tools = Array.Empty<AITool>() };

    /// <summary>Options for the fast deployment (query rewriting, reranking). Temperature defaults to 0 to keep pipeline outputs as deterministic as the model allows.</summary>
    public ChatOptions BaseFastModelOptions { get; set; } = new() { Temperature = 0.0f };
}



