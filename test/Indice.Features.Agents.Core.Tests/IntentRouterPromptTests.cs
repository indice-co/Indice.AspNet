using Indice.Features.Agents.Core.Workflows.Prompts;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace Indice.Features.Agents.Core.Tests;

public class IntentRouterPromptTests
{
    [Fact]
    public void DefaultPrompt_ListsCapabilitiesDomainsAndTools_AndOmitsEmptyOnes() {
        // Content root without a Prompts folder, so the renderer uses the library default.
        var renderer = new FileSystemPromptTemplateRenderer(new TestHostEnvironment(Path.Join(Path.GetTempPath(), Guid.NewGuid().ToString("N"))));

        var prompt = renderer.Render(nameof(AgentsConstants.PromptDefaults.IntentRouter), new {
            agents = new object[] {
                new {
                    name = "knowledge",
                    description = "Answers questions grounded in the configured knowledge base.",
                    capabilities = new[] { new { name = "Knowledge retrieval", description = "Answers questions based on a knowledge base" } },
                    domains = new List<string>(),
                    tools = new[] { new { name = "get_weather", description = "Current weather of a city" } },
                },
                new {
                    name = "demo",
                    description = "A demo agent. Used only when the user explicitly asks for the demo agent.",
                    capabilities = new[] {
                        new { name = "Demo Agent", description = "Tests new workflow interactions" },
                        new { name = "Second", description = "Another one" },
                    },
                    domains = new List<string> { "sales", "appointments" },
                    tools = Array.Empty<object>(),
                },
            }
        });

        Assert.Contains("- knowledge: Answers questions grounded in the configured knowledge base. Capabilities: Knowledge retrieval (Answers questions based on a knowledge base). It also has tools: get_weather (Current weather of a city).", prompt);
        Assert.Contains("- demo: A demo agent. Used only when the user explicitly asks for the demo agent. Capabilities: Demo Agent (Tests new workflow interactions); Second (Another one). Domains: sales, appointments.\n", prompt.ReplaceLineEndings("\n"));
        Assert.Contains("used only when asked explicitly", prompt);
        Assert.Contains("- AgentName:", prompt);
    }

    private sealed class TestHostEnvironment(string contentRootPath) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Tests";
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
