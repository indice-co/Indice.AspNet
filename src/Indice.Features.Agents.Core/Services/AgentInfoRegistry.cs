using Indice.Features.Agents.Core.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace Indice.Features.Agents.Core.Services;

/// <summary>
/// Registry of the agents available for routing and discovery. It is populated from the
/// <see cref="AgentInfo"/> metadata registered in DI alongside each agent workflow, so a newly registered
/// agent becomes routable and discoverable without this type having to change.
/// </summary>
public class AgentInfoRegistry
{
    private readonly IReadOnlyList<AgentInfo> _agents;
    private readonly Dictionary<string, List<AgentCapability>> _tools = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Creates a new <see cref="AgentInfoRegistry"/>.</summary>
    /// <param name="agents">The agent metadata registered in DI — one <see cref="AgentInfo"/> per registered agent.</param>
    public AgentInfoRegistry(IEnumerable<AgentInfo> agents) {
        ArgumentNullException.ThrowIfNull(agents);
        _agents = agents.ToList();
    }

    /// <summary>
    /// Creates a new <see cref="AgentInfoRegistry"/> that also advertises the tools given to each agent: every
    /// <see cref="AITool"/> registered under an agent's name as its service key is added to that agent's
    /// capabilities, so the router and the discovery endpoint know about it without the agent's metadata changing.
    /// </summary>
    /// <param name="agents">The agent metadata registered in DI — one <see cref="AgentInfo"/> per registered agent.</param>
    /// <param name="serviceProvider">The service provider the keyed tools are resolved from.</param>
    public AgentInfoRegistry(IEnumerable<AgentInfo> agents, IServiceProvider serviceProvider) {
        ArgumentNullException.ThrowIfNull(agents);
        ArgumentNullException.ThrowIfNull(serviceProvider);
        _agents = agents.Select(agent => {
            var tools = serviceProvider.GetKeyedServices<AITool>(agent.Name).Select(tool => new AgentCapability(tool.Name, tool.Description)).ToList();
            if (tools.Count == 0) {
                return agent;
            }
            _tools[agent.Name] = tools;
            return agent with { Capabilities = [.. agent.Capabilities ?? [], .. tools] };
        }).ToList();
    }

    /// <summary>All registered agents, including the meta <c>auto</c> router entry. Used by the discovery endpoint.</summary>
    public IReadOnlyList<AgentInfo> All() => _agents;

    /// <summary>
    /// The agents the master router may hand a request to: every registered agent except the meta
    /// <c>auto</c> router itself, which must never route to itself.
    /// </summary>
    public IReadOnlyList<AgentInfo> RoutableTargets() =>
        _agents.Where(agent => !string.Equals(agent.Name, AgentsConstants.AgentNames.Auto, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>Finds a registered agent by name (case-insensitive), or <c>null</c> when none matches.</summary>
    /// <param name="name">The agent name to look up.</param>
    public AgentInfo? Find(string name) =>
        _agents.FirstOrDefault(agent => string.Equals(agent.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The tools given to an agent (case-insensitive), as name and description; empty when it has none.</summary>
    /// <param name="name">The agent name to look up.</param>
    public IReadOnlyList<AgentCapability> ToolsOf(string name) =>
        _tools.TryGetValue(name, out var tools) ? tools : [];
}
