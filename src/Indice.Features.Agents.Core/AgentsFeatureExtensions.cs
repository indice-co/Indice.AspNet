using System.ClientModel;
using Azure.AI.OpenAI;
using Azure.Messaging;
using Duende.AccessTokenManagement;
using Google.Protobuf;
using Indice.Features.Agents.Core;
using Indice.Features.Agents.Core.Data;
using Indice.Features.Agents.Core.Extensions;
using Indice.Features.Agents.Core.Models;
using Indice.Features.Agents.Core.Services;
using Indice.Features.Agents.Core.Tools;
using Indice.Features.Agents.Core.Workflows;
using Indice.Features.Agents.Core.Workflows.Cards;
using Indice.Features.Agents.Core.Workflows.Demo;
using Indice.Features.Agents.Core.Workflows.Ports;
using Indice.Features.Agents.Core.Workflows.Prompts;
using Indice.Features.Agents.Core.Workflows.Reranking;
using Indice.Features.Agents.Core.Workflows.State;
using Indice.Features.Agents.Core.Workflows.Steps;
using Indice.Features.Agents.Core.Workflows.Steps.Operator;
using Microsoft.Agents.AI.Workflows;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using static Indice.Features.Agents.Core.AgentsOptions;
using Indice.Features.Agents.Core.Services.Validation;
using Indice.Features.Agents.Core.Services.DataResolver;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Extensions to configure the Agents feature.</summary>
public static class AgentsFeatureExtensions
{
    /// <summary>
    /// Registers Dex core services: <see cref="AgentsOptions"/> (bound from the <c>Dex</c> configuration section). Default tools,
    /// such as the <see cref="WeatherTool"/>, are enabled as well unless the configuration they need (an API key, a secret, etc.)
    /// is missing or empty.
    /// </summary>
    public static IServiceCollection AddAgentsCore(this IServiceCollection services, IConfiguration configuration, Action<AgentsOptions>? configureAction = null) {
        var optionsBuilder = services.AddOptions<AgentsOptions>().BindConfiguration("Dex");
        if (configureAction is not null) {
            optionsBuilder.Configure(configureAction);
        }
        services.AddSingleton<IValidateOptions<AgentsOptions>, AgentsOptionsValidator>();
        optionsBuilder.ValidateOnStart();

        services.AddOptions<ModelsOptions>()
            .BindConfiguration("Dex:Models").Configure<IOptions<AgentsOptions>>((models, agents) => {
                agents.Value.ConfigureModelOptions?.Invoke(models);
            });

        services.AddSingleton(sp => {
            var opts = sp.GetRequiredService<IOptions<AgentsOptions>>().Value.AzureOpenAI;
            return new AzureOpenAIClient(new Uri(opts.Endpoint!), new ApiKeyCredential(opts.ApiKey!));
        });
        services.AddKeyedChatClient(nameof(AzureOpenAIDeployments.Reasoning), sp => {
            var opts = sp.GetRequiredService<IOptions<AgentsOptions>>().Value.AzureOpenAI.Deployments;
            var innerClient = sp.GetRequiredService<AzureOpenAIClient>();
            return innerClient.GetChatClient(opts.Reasoning).AsIChatClient();
        });
        services.AddKeyedChatClient(nameof(AzureOpenAIDeployments.Fast), sp => {
            var opts = sp.GetRequiredService<IOptions<AgentsOptions>>().Value.AzureOpenAI.Deployments;
            var innerClient = sp.GetRequiredService<AzureOpenAIClient>();
            return innerClient.GetChatClient(opts.Fast).AsIChatClient();
        });

        services.AddEmbeddingGenerator(sp => {
            var opts = sp.GetRequiredService<IOptions<AgentsOptions>>().Value.AzureOpenAI;
            var innerClient = sp.GetRequiredService<AzureOpenAIClient>();
            return innerClient.GetEmbeddingClient(opts.Deployments.Embedding!).AsIEmbeddingGenerator(opts.EmbeddingDimensions);
        });

        services.AddHttpClient(nameof(AzureOpenAIDeployments.SystemOne));
        services.TryAddTransient<ISystemOneClient>(sp => {
            var agentsOptions = sp.GetRequiredService<IOptions<AgentsOptions>>().Value;
            var opts = agentsOptions.AzureOpenAI;
            var httpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(AzureOpenAIDeployments.SystemOne));
            var endpoint = string.IsNullOrWhiteSpace(opts.SystemOneEndpoint) ? opts.Endpoint! : opts.SystemOneEndpoint;
            var apiKey = string.IsNullOrWhiteSpace(opts.SystemOneApiKey) ? opts.ApiKey! : opts.SystemOneApiKey;
            var enabled = agentsOptions.SystemOne.Enabled && !string.IsNullOrWhiteSpace(opts.Deployments.SystemOne);
            return new FoundrySystemOneClient(httpClient, new Uri(endpoint), apiKey, opts.Deployments.SystemOne ?? string.Empty, enabled);
        });

        services.AddDbContext<AgentsDbContext>((sp, options) => {
            var opts = sp.GetRequiredService<IOptions<AgentsOptions>>().Value;
            var configureDbContext = opts.ConfigureDbContext ?? (
                (sp, dbContextOptions) => {
                    var connectionString = configuration.GetConnectionString("DexDb")
                        ?? throw new InvalidOperationException("Connection string 'DexDb' is not configured.");
                    dbContextOptions.UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", "dex"));
                });
            configureDbContext.Invoke(sp, options);
        });

        services.TryAddTransient<UserClaimsAIContextProvider>();
        services.TryAddSingleton<AgentIdentityAIContextProvider>();
        services.TryAddTransient<IConversationStore, ConversationStore>();
        // Idempotent: a host that configures its own HybridCache (e.g. with a distributed cache as L2) keeps its configuration.
        services.AddHybridCache();
        services.TryAddSingleton<KnowledgeDiscoveryCache>();
        services.TryAddTransient<IKnowledgeDiscoveryService, KnowledgeDiscoveryService>();
        services.TryAddScoped<PersistedCheckpointStore>();
        services.TryAddScoped(sp => CheckpointManager.CreateJson(sp.GetRequiredService<PersistedCheckpointStore>()));
        services.TryAddTransient<IUsageGuardService, UsageGuardService>();
        services.TryAddTransient<ConversationStoreChatHistoryProvider>();
        services.TryAddSingleton<IPromptTemplateRenderer, FileSystemPromptTemplateRenderer>();
        services.TryAddTransient<IDexChatClient, AgentsChatClient>();
        services.TryAddSingleton<AgentsClaimsPrincipalSelector>(sp =>
            () => null
        );
        services.TryAddSingleton<ISourceLinkGenerator, NoOpSourceLinkGenerator>();
        services.TryAddSingleton<AgentInfoRegistry>();
        services.TryAddTransient<IntentRouterService>();
        services.TryAddScoped<AgentMessageLocalizer>();
        services.AddAgentsDefaultPipeline();
        if (!string.IsNullOrWhiteSpace(configuration[$"{WeatherToolOptions.ConfigurationSection}:{nameof(WeatherToolOptions.ApiKey)}"])) {
            services.AddWeatherTool();
        }
        return services;
    }

    /// <summary>
    /// Registers the five default steps, the default <see cref="ILlmReranker"/>, and a scoped
    /// <see cref="Workflow"/> wiring them in order. Call after <c>AddDex(...)</c>.
    /// </summary>
    public static IServiceCollection AddAgentsDefaultPipeline(this IServiceCollection services) {
        services.TryAddTransient<Indice.Features.Agents.Core.Workflows.Steps.IntentClassifier>();
        services.TryAddTransient<QueryRewriter>();
        services.TryAddTransient<Retriever>();
        services.TryAddTransient<Reranker>();
        services.TryAddTransient<AnswerComposer>();
        services.TryAddTransient<OutOfScopeResponder>();
        services.TryAddTransient<PurposeResponder>();
        services.TryAddTransient<ILlmReranker, LlmListwiseReranker>();

        // The meta "auto" router advertises itself for discovery but has no workflow of its own — it runs the
        // IntentRouterService to pick one of the routable agents registered below.
        services.AddSingleton(new AgentInfo(
            Name: AgentsConstants.AgentNames.Auto,
            Description: "Discovers the user's intent and routes the request to the appropriate sub-agent.",
            InputContentTypes: ["text/plain"],
            OutputContentTypes: ["text/markdown", AgentsConstants.MediaTypes.MultipleChoice, AgentsConstants.MediaTypes.Callout,
                                 AgentsConstants.MediaTypes.Image, AgentsConstants.MediaTypes.Confirmation, "image/png"],
            Capabilities: [new AgentCapability("Master intent classification", "Discovers user intent and routes it to the appropriate sub-agent.")],
            Domains: [],
            Tags: ["Intent"],
            Links: [],
            Icon: AgentsConstants.AgentIcons.Sparkles));

        // Register the knowledge workflow together with its metadata. Step failures are not handled here — a
        // throwing executor halts the run and AgentsChatClient reads the resulting error event.
        services.AddRoutableAgent(
            new AgentInfo(
                Name: AgentsConstants.AgentNames.Knowledge,
                Description: "Answers questions grounded in the configured knowledge base.",
                InputContentTypes: ["text/plain"],
                OutputContentTypes: ["text/markdown", AgentsConstants.MediaTypes.MultipleChoice, AgentsConstants.MediaTypes.Callout,
                                     AgentsConstants.MediaTypes.Image, AgentsConstants.MediaTypes.Confirmation, "image/png"],
                Capabilities: [new AgentCapability("Knowledge retrieval", "Answers questions based on a knowledge base.")],
                Domains: [],
                Tags: ["Knowledge", "FAQ"],
                Links: [],
                Icon: AgentsConstants.AgentIcons.Book),
            (sp, key) => {
                var intent = sp.GetRequiredService<Indice.Features.Agents.Core.Workflows.Steps.IntentClassifier>();
                var rewrite = sp.GetRequiredService<QueryRewriter>();
                var retrieve = sp.GetRequiredService<Retriever>();
                var rerank = sp.GetRequiredService<Reranker>();
                var compose = sp.GetRequiredService<AnswerComposer>();
                var outOfScopeReply = sp.GetRequiredService<OutOfScopeResponder>();
                var purposeResponder = sp.GetRequiredService<PurposeResponder>();

                // A question that a tool of the agent answers on its own needs no context: it skips rewrite, retrieval
                // and rerank and reaches the composer with no candidates.
                Func<IntentOutput, RerankOutput> withoutContext = output => new RerankOutput(output.Intent, []);
                var skipRetrieval = withoutContext.BindAsExecutor("SkipRetrieval");

                var builder = new WorkflowBuilder(intent);
                builder.AddSwitch(intent, sw => sw
                    .AddCase<IntentOutput>(env => env!.Intent.IsPurpose, purposeResponder)
                    .AddCase<IntentOutput>(env => env!.Intent.IsInScope && env.Intent.Tool is not null, skipRetrieval)
                    .AddCase<IntentOutput>(env => env!.Intent.IsInScope, rewrite)
                    .WithDefault(outOfScopeReply));
                builder.AddEdge(skipRetrieval, compose);
                builder.AddEdge(rewrite, retrieve);
                builder.AddEdge(retrieve, rerank);
                builder.AddEdge(rerank, compose);
                builder.WithOutputFrom(compose, outOfScopeReply, purposeResponder);
                return builder.Build();
            });

        return services;
    }

    /// <summary>
    /// Registers a demo workflow together with its metadata.
    /// </summary>
    /// <param name="services">The service collection to add the demo workflow to.</param>
    /// <returns>The updated service collection.</returns>
    public static IServiceCollection AddAgentsDemoPipeline(this IServiceCollection services) {
        services.AddRoutableAgent(
            new AgentInfo(
                Name: AgentsConstants.AgentNames.Demo,
                Description: "A demo agent that tests new workflow interactions. Used only when the user explicitly asks for the demo agent.",
                InputContentTypes: ["text/plain"],
                OutputContentTypes: ["text/markdown"],
                Capabilities: [new AgentCapability("Demo Agent", "Tests new workflow interactions. Only used if asked explicitly.")],
                Domains: [],
                Tags: ["Demo", "SCA"],
                Links: [],
                Icon: AgentsConstants.AgentIcons.Gear),
            (sp, key) => {
                return DemoWorkflow.CreateDemoWorkflow(sp);
            });
        return services;
    }

    /// <summary>
    /// Gives the <c>knowledge</c> agent the ready-made <see cref="WeatherTool"/> (<c>get_weather</c>, current weather of a
    /// city from WeatherAPI.com), with <see cref="AgentsConstants.ClientFunctions.ShowWeather"/> as the client function that
    /// draws its result in the chat. The tool makes outbound calls to a public API and needs an API key, read from
    /// <c>Dex:Weather:ApiKey</c> (see <see cref="WeatherToolOptions"/>). <c>AddAgentsCore</c> calls this when that key is
    /// configured, so setting the key (and restarting) turns the tool on without code changes. Call it yourself to change the
    /// settings in code or to supply the key another way; without a key the host fails at startup. Calling it more than once
    /// registers the tool once and applies every <paramref name="configureOptions"/>.
    /// </summary>
    /// <remarks>
    /// A tool reaches an agent through its registration: an <see cref="AITool"/> under the agent's name as service key.
    /// A host adds its own tools the same way; <see cref="AgentsConstants.ToolProperties.ClientFunction"/> in the tool's
    /// additional properties names the client function that shows the result, if any.
    /// </remarks>
    /// <param name="services">The service collection to add the tool to.</param>
    /// <param name="configureOptions">Changes the settings read from configuration.</param>
    /// <returns>The updated service collection.</returns>
    public static IServiceCollection AddWeatherTool(this IServiceCollection services, Action<WeatherToolOptions>? configureOptions = null) {
        var optionsBuilder = services.AddOptions<WeatherToolOptions>();
        // A second registration would give the agent the tool twice, which the model rejects.
        var registered = services.Any(descriptor => descriptor.ServiceType == typeof(WeatherTool));
        if (!registered) {
            optionsBuilder.BindConfiguration(WeatherToolOptions.ConfigurationSection)
                          .Validate(options => !string.IsNullOrWhiteSpace(options.ApiKey), "The weather tool needs a WeatherAPI.com API key: set 'Dex:Weather:ApiKey'.")
                          .ValidateOnStart();
        }
        if (configureOptions is not null) {
            optionsBuilder.Configure(configureOptions);
        }
        if (registered) {
            return services;
        }
        // The answer waits on this call, so it gives up early when the service does not respond.
        services.AddHttpClient(nameof(WeatherTool), (sp, client) => {
            client.BaseAddress = new Uri(sp.GetRequiredService<IOptions<WeatherToolOptions>>().Value.Endpoint.TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(5);
        });
        services.TryAddSingleton<WeatherTool>();
        services.AddKeyedSingleton<AITool>(AgentsConstants.AgentNames.Knowledge, (sp, key) => AIFunctionFactory.Create(
            sp.GetRequiredService<WeatherTool>().GetWeatherAsync,
            new AIFunctionFactoryOptions {
                Name = WeatherTool.Name,
                AdditionalProperties = new Dictionary<string, object?> { [AgentsConstants.ToolProperties.ClientFunction] = AgentsConstants.ClientFunctions.ShowWeather }
            }));
        return services;
    }


    /// <summary>
    /// Registers a routable agent: a keyed <see cref="Workflow"/> resolved by <paramref name="info"/>'s name, plus
    /// its <see cref="AgentInfo"/> metadata. The metadata is collected by <see cref="AgentInfoRegistry"/> (and the
    /// discovery endpoint) through <c>IEnumerable&lt;AgentInfo&gt;</c>. Plain <c>AddSingleton</c> registers the
    /// metadata on purpose: every <see cref="AgentInfo"/> shares one implementation type, so <c>TryAddEnumerable</c>
    /// would dedupe them down to a single entry.
    /// </summary>
    private static IServiceCollection AddRoutableAgent(this IServiceCollection services, AgentInfo info, Func<IServiceProvider, object?, Workflow> workflowFactory) {
        services.AddKeyedScoped(info.Name, workflowFactory);
        services.AddSingleton(info);
        return services;
    }


    /// <summary>
    /// Registers the Cases workflow steps and the composed Cases workflow.
    /// <para>
    /// The OTP verification leg is handled by a single LLM-powered step
    /// that uses the <c>"otp"</c> MCP service tools at runtime, guided by the
    /// <c>CasesOtpAgent</c> prompt template. There are no hardcoded send/validate steps.
    /// </para>
    /// Call after <c>AddAgentsCore(...)</c>.
    /// </summary>
    public static IServiceCollection AddOperatorWorkflow(this IServiceCollection services, IConfiguration configuration, Action<CustomerWorkflowOptions>? configureOptions = null) {
        var optionsBuilder = services.AddOptions<CustomerWorkflowOptions>();
        if (configureOptions is not null) {
            optionsBuilder.Configure(configureOptions);
        }
        // The meta "auto" router advertises itself for discovery but has no workflow of its own — it runs the
        // IntentRouterService to pick one of the routable agents registered below.
        services.AddSingleton(new AgentInfo(
            Name: AgentsConstants.AgentNames.Operator,
            Description: "Retrieves and handles a case by its case or reference ID, using tools and predefined rules.",
            InputContentTypes: ["text/plain"],
             OutputContentTypes: ["text/markdown", "text/html", 
                                  AgentsConstants.MediaTypes.FunctionCallPort.Request],
            Capabilities: [new AgentCapability("Tool invocation", "Run tools and strong customer authentication"),
                           new AgentCapability("Strong customer authentication", "Authenticate customers using strong methods"),
                           new AgentCapability("Data presentation", "Present data to users in the form of html smart cards")],
            Domains: [],
            Tags: ["operator", "workflow"],
            Links: [],
            Icon: AgentsConstants.AgentIcons.Gear));


        services.AddClientCredentialsTokenManagement()
                .AddClient("mcpsecurity", credentials => {
                    // Machine-to-machine authentication (no user present, no redirect/browser).
                    credentials.TokenEndpoint = new Uri(configuration["General:Endpoints:TokenEndpoint"]!);
                    credentials.ClientId = ClientId.Parse(configuration["General:Secrets:ClientId"]!);
                    credentials.ClientSecret = ClientSecret.Parse(configuration["General:Secrets:ClientSecret"]!);
                    credentials.Scope = Scope.Parse(configuration["General:Secrets:Scope"]!);
                });
        services.AddMcpClient("id")
                .WithClientCredentialsHttpTransport(new Uri(configuration["General:Endpoints:IdentityMCP"]!), ClientCredentialsClientName.Parse("mcpsecurity"));
        services.AddMcpClient("cases")
                .WithClientCredentialsHttpTransport(new Uri(configuration["General:Endpoints:CasesMCP"]!), ClientCredentialsClientName.Parse("mcpsecurity"));

        services.TryAddKeyedTransient<ICustomerDataResolver, CaseDataResolver>(CaseDataResolver.ServiceKey);
        services.TryAddTransient<CustomerDataResolverFactory>();
        services.TryAddTransient<ICustomerDataCardRenderer, HandlebarsCustomerDataCardRenderer>();
        services.TryAddTransient<DataRetrieverStep>();
        services.TryAddTransient<AuthenticationChallengeStep>();
        services.TryAddKeyedTransient<IChallengeValidator, DefaultChallengeValidator>(DefaultChallengeValidator.Default);
        services.TryAddTransient<ChallengeValidatorFactory>();
        services.TryAddTransient<AuthenticationStep>();
        services.TryAddTransient<OtpCodeSendStep>();
        services.TryAddTransient<OtpCodeValidatorStep>();
        services.TryAddTransient<DataPresenterStep>();
        services.TryAddTransient<PaymentMethodStep>();
        services.TryAddTransient<PaymentCompletedStep>();

        services.TryAddTransient<OperationSelectionStep>();
        services.TryAddTransient<CaseReferenceResolverStep>();
        services.TryAddTransient<UserInputCollector>();

        services.AddKeyedScoped(AgentsConstants.AgentNames.Operator, (sp, key) => {
            var operationClassifier = sp.GetRequiredService<OperationSelectionStep>();
            var userInputRetriever = sp.GetRequiredService<CaseReferenceResolverStep>();

            var retriever = sp.GetRequiredService<DataRetrieverStep>();
            var ownershipPrompt = sp.GetRequiredService<AuthenticationChallengeStep>();
            var ownershipValidate = sp.GetRequiredService<AuthenticationStep>();
            var otpSend = sp.GetRequiredService<OtpCodeSendStep>();
            var otpValidate = sp.GetRequiredService<OtpCodeValidatorStep>();
            var dataPresenter = sp.GetRequiredService<DataPresenterStep>();
            var paymentMethod = sp.GetRequiredService<PaymentMethodStep>();
            var paymentCompleted = sp.GetRequiredService<PaymentCompletedStep>();

            var ownershipPort = ChallengeRequestPort.Create();
            var otpPort = OtpRequestPort.Create();
            var operationPort = OperationRequestPort.Create();
            var userInputPort = UserInputRequestPort.Create();
            var userInputCollector = sp.GetRequiredService<UserInputCollector>();
            var paymentPort = PaymentRequestPort.Create();

            var builder = new WorkflowBuilder(operationClassifier);
            builder.AddSwitch(operationClassifier, sw => sw
                .AddCase<OperationRequestPort.OperationRequest>(request => request is not null, operationPort)
                .WithDefault(retriever));
            builder.AddEdge(operationPort, userInputRetriever);
            builder.AddSwitch(userInputRetriever, sw => sw
                .AddCase<UserInputRequestPort.UserInputRequest>(request => request is not null, userInputPort)
                .WithDefault(retriever));
            builder.AddEdge(userInputPort, userInputCollector);
            builder.AddEdge(userInputCollector, retriever);
            builder.AddEdge(retriever, ownershipPrompt);
            builder.AddEdge(ownershipPrompt, ownershipPort);
            builder.AddEdge(ownershipPort, ownershipValidate);
            // Important: The switch in MAF is not based on the type of the message, but on the predicate.
            // The predicate is evaluated at runtime to determine which case to execute.
            // The framework passes null to a typed switch predicate when the message type differs.
            // When ported to c# this seems counterintuitive, but the generic argument is necessary to write a meaningful predicate. (MAF original implementation is on python)
            builder.AddSwitch(ownershipValidate, sw => sw
                .AddCase<OperationState>(message => message is not null, otpSend)
                .WithDefault(ownershipPort));

            builder.AddEdge(otpSend, otpPort);
            builder.AddEdge(otpPort, otpValidate);
            builder.AddSwitch(otpValidate, sw => sw
                .AddCase<OperationState>(message => message is not null, dataPresenter)
                .WithDefault(otpPort));

            builder.AddEdge(dataPresenter, paymentMethod);
            builder.AddEdge(paymentMethod, paymentPort);
            builder.AddEdge(paymentPort, paymentCompleted);

            builder.WithOutputFrom(paymentCompleted, ownershipValidate, otpValidate);
            return builder.Build();
        });

        return services;
    }

    /// <summary>Adds an overridden implementation of <see cref="AgentMessageLocalizer"/>.</summary>
    /// <typeparam name="TDescriber">The type of labels describer.</typeparam>
    /// <param name="services">Specifies the contract for a collection of service descriptors.</param>
    public static IServiceCollection AddIAgentMessageLocalizer<TDescriber>(this IServiceCollection services) where TDescriber : AgentMessageLocalizer {
        services.AddScoped<TDescriber>();
        services.AddScoped<AgentMessageLocalizer>(sp => sp.GetRequiredService<TDescriber>());
        return services;
    }
}
