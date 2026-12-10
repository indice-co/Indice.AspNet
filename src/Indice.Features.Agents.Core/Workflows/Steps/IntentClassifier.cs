using Indice.Features.Agents.Core.Extensions;
using Indice.Features.Agents.Core.Models;
using Indice.Features.Agents.Core.Services;
using Indice.Features.Agents.Core.Workflows.Events;
using Indice.Features.Agents.Core.Workflows.Prompts;
using Indice.Features.Agents.Core.Workflows.State;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Indice.Features.Agents.Core.Workflows.Steps;

/// <summary>
/// Classifies the user's question (intent + language) and decides whether it is in scope, judged against an outline of the knowledge
/// base the conversation is grounded on.
/// On out-of-scope the workflow routes to <see cref="OutOfScopeResponder"/> via a conditional edge; otherwise
/// downstream steps receive validated <see cref="Intent"/> and <see cref="RetrievalFilters"/>. When a tool of the
/// agent answers the question on its own (<see cref="Intent.Tool"/>), the workflow skips retrieval.
/// </summary>
public sealed class IntentClassifier : Executor<ChatMessage, IntentOutput>
{
    private readonly AIAgent _agent;
    private readonly AgentsOptions _options;
    private readonly string _model;
    private readonly HashSet<string> _tools;
    private readonly IKnowledgeDiscoveryService _discovery;

    /// <summary>Creates a new <see cref="IntentClassifier"/>.</summary>
    public IntentClassifier(
        [FromKeyedServices(nameof(AgentsOptions.AzureOpenAIDeployments.Reasoning))] IChatClient chatClient,
        IOptions<AgentsOptions> options,
        IOptions<ModelsOptions> models, IPromptTemplateRenderer prompts,
        ConversationStoreChatHistoryProvider historyProvider,
        [FromKeyedServices(AgentsConstants.AgentNames.Knowledge)] IEnumerable<AITool> tools,
        IKnowledgeDiscoveryService discovery) : base("IntentClassifier") {
        _options = options.Value;
        _discovery = discovery;
        _model = _options.AzureOpenAI.Deployments.Reasoning!;
        _tools = [.. tools.Select(tool => tool.Name)];
        var chatOptions = models.Value.BaseReasoningModelOptions.Clone();
        chatOptions.Instructions = prompts.Render("IntentClassifier", new {
            languages = _options.Taxonomy.Languages,
            // What a tool of the knowledge agent covers is in scope, whatever the knowledge base holds.
            tools = tools.Select(tool => new { name = tool.Name, description = tool.Description }).ToList(),
        });
        _agent = chatClient.AsAIAgent(options: new ChatClientAgentOptions() {
                ChatOptions = chatOptions,
                Name = "DexIntentClassifier",
                ChatHistoryProvider = historyProvider,
                // Chat completions is stateless; the echoed request ConversationId must not be treated as server-side history.
                ThrowOnChatHistoryProviderConflict = false,
            });
    }

    /// <inheritdoc/>
    public override async ValueTask<IntentOutput> HandleAsync(
        ChatMessage message,
        IWorkflowContext context,
        CancellationToken cancellationToken = default) {
        
        var question = message.Text;
        var conversationId = message.AdditionalProperties![nameof(ConversationState.ConversationId)]!.ToString()!;
        var conversationState = new ConversationState(message, conversationId);
        await context.SetConversationStateAsync(conversationState, cancellationToken);

        var agentSession = await _agent.CreateSessionAsync(cancellationToken);

        ConversationStoreChatHistoryProvider.SetSessionId(agentSession, Guid.Parse(conversationId));
        // The conversation's grounding category scopes every retrieval, whatever the classifier makes of the question.
        var categoryScope = message.TryGetAdditionalProperty<ChatTopic>(nameof(ChatTopic), out var topic) ? topic.Category : null;
        // Private documents count too: they are answered from, and this outline only steers the classification.
        var outline = await _discovery.GetOutlineAsync(categoryScope, includePrivate: true, cancellationToken);
        var response = await _agent.RunAsync<IntentResult>(outline.FormatPrompt(question), agentSession, cancellationToken: cancellationToken);
        if (response.Usage is not null) {
            await context.AddEventAsync(new AgentResponseUpdateEvent(Id, new AgentResponseUpdate(ChatRole.Assistant, [new UsageContent(response.Usage)])), cancellationToken);
        }
        var result = response.Result;

        // The language the user writes in picks the language of what is offered to them (e.g. the conversation starters).
        var language = _options.Taxonomy.Languages.FirstOrDefault(allowed => string.Equals(allowed, result.Language, StringComparison.OrdinalIgnoreCase));
        // Retrieval is not filtered by language yet: how to use it there depends on business requirements still to come.
        var filters = new RetrievalFilters { Language = null, CategoryScope = categoryScope };
        var intent = new Intent {
            Type = string.IsNullOrWhiteSpace(result.Type) ? "question" : result.Type,
            Language = language,
            IsInScope = result.IsInScope,
            OutOfScopeReason = result.OutOfScopeReason,
            // Only a tool the agent really has counts; anything else the model names is ignored.
            Tool = result.Tool is not null && _tools.Contains(result.Tool) ? result.Tool : null,
        };
        await context.SetIntentStateAsync(new IntentState(intent, filters), cancellationToken);
        return new IntentOutput(intent, filters);
    }

    private sealed class IntentResult
    {
        public string? Type { get; set; }
        public string? Language { get; set; }
        public bool IsInScope { get; set; }
        public string? OutOfScopeReason { get; set; }
        public string? Tool { get; set; }
    }
}
/// <summary>Output payload of <c>IntentClassifier</c>.</summary>
/// <param name="Intent">The classified intent.</param>
/// <param name="Filters">Retrieval filters derived from the intent (category, language).</param>
public record IntentOutput(Intent Intent, RetrievalFilters Filters);