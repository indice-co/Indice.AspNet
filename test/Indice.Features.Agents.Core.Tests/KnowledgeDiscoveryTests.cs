using Indice.Features.Agents.Core.Models;
using Indice.Features.Agents.Core.Services;
using Microsoft.Extensions.Options;

namespace Indice.Features.Agents.Core.Tests;

public class KnowledgeDiscoveryTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData(" ", null)]
    [InlineData("el", "el")]
    [InlineData(" EL-gr ", "el")]
    [InlineData("pt_BR", "pt")]
    public void GetPrimary_KeepsThePrimarySubtagInLowerCase(string? language, string? expected) {
        Assert.Equal(expected, LanguageCode.GetPrimary(language));
    }

    [Theory]
    [InlineData("el-GR", "Πώς μπορείς να με βοηθήσεις;")]
    [InlineData("it", "What can you help me with?")]
    [InlineData(null, "What can you help me with?")]
    public void GetPurposePrompt_FallsBackToTheDefaultLanguage(string? language, string expected) {
        Assert.Equal(expected, new AgentsOptions.DiscoveryOptions().GetPurposePrompt(language));
    }

    [Fact]
    public void GetPurposePrompt_LeftOutInALanguageMappedToEmpty() {
        var options = new AgentsOptions.DiscoveryOptions { PurposePrompts = { ["el"] = "" } };

        Assert.Equal(string.Empty, options.GetPurposePrompt("el"));
        Assert.Empty(KnowledgeDiscoveryService.ComposeSuggestions(options.GetPurposePrompt("el"), [], options.GetFallbackPrompts("el"), maxSuggestions: 3));
    }

    [Fact]
    public void GetFallbackPrompts_MatchesConfiguredKeysByPrimarySubtag() {
        var options = new AgentsOptions.DiscoveryOptions {
            // A dictionary bound from configuration may compare its keys case-sensitively.
            FallbackPrompts = new Dictionary<string, List<string>> { ["EN-us"] = ["Summarise the onboarding process."], ["el"] = ["Πώς πληρώνω;"] },
        };

        Assert.Equal(["Πώς πληρώνω;"], options.GetFallbackPrompts("el-GR"));
        Assert.Equal(["Summarise the onboarding process."], options.GetFallbackPrompts("de"));
    }

    [Fact]
    public void FormatPrompt_GroupsTheTitlesByCategoryBeforeTheQuestion() {
        var outline = new KnowledgeOutline([new(null, "Overview"), new("Cards", "Lost card"), new("Cards", "Limits")], HasMore: true);

        var prompt = outline.FormatPrompt("What can you do?");

        Assert.Equal(string.Join(Environment.NewLine,
            "KNOWLEDGE BASE OUTLINE:",
            "- Overview",
            "- Cards: Lost card; Limits",
            "- (more documents, not listed)",
            "",
            "QUESTION: What can you do?",
            ""), prompt);
    }

    [Fact]
    public void FormatPrompt_OfAnEmptyOutline_SaysThereAreNoDocuments() {
        var prompt = new KnowledgeOutline([], HasMore: false).FormatPrompt("Hi");

        Assert.StartsWith("KNOWLEDGE BASE OUTLINE:" + Environment.NewLine + "(no documents)", prompt);
    }

    [Fact]
    public async Task Cache_ReadsOnceUntilInvalidated() {
        var cache = NewCache(TimeSpan.FromMinutes(5));
        var reads = 0;
        Task<int> Read(CancellationToken _) => Task.FromResult(++reads);

        Assert.Equal(1, await cache.GetOrCreateAsync("key", Read, TestContext.Current.CancellationToken));
        Assert.Equal(1, await cache.GetOrCreateAsync("key", Read, TestContext.Current.CancellationToken));
        Assert.Equal(2, await cache.GetOrCreateAsync("other", Read, TestContext.Current.CancellationToken));

        await cache.InvalidateAsync(TestContext.Current.CancellationToken);

        Assert.Equal(3, await cache.GetOrCreateAsync("key", Read, TestContext.Current.CancellationToken));
        Assert.Equal(3, await cache.GetOrCreateAsync("key", Read, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Cache_DoesNotKeepWhatWasReadWhileInvalidated() {
        var cache = NewCache(TimeSpan.FromMinutes(5));
        var reads = 0;

        await cache.GetOrCreateAsync("key", async token => {
            reads++;
            await cache.InvalidateAsync(token);
            return reads;
        }, TestContext.Current.CancellationToken);

        Assert.Equal(2, await cache.GetOrCreateAsync("key", _ => Task.FromResult(++reads), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Cache_WithZeroDuration_AlwaysReads() {
        var cache = NewCache(TimeSpan.Zero);
        var reads = 0;
        Task<int> Read(CancellationToken _) => Task.FromResult(++reads);

        await cache.GetOrCreateAsync("key", Read, TestContext.Current.CancellationToken);

        Assert.Equal(2, await cache.GetOrCreateAsync("key", Read, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Cache_SharesOutlinesThroughTheDistributedCache() {
        var distributed = new TestDiscoveryCache.DistributedCache();
        var first = TestDiscoveryCache.Create(options: null, distributed);
        var outline = new KnowledgeOutline([new(null, "Overview"), new("Cards", "Lost card")], HasMore: true);

        await first.GetOrCreateAsync("outline", _ => Task.FromResult(outline), TestContext.Current.CancellationToken);
        await distributed.Written.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        var shared = await TestDiscoveryCache.Create(options: null, distributed)
            .GetOrCreateAsync("outline", _ => Task.FromResult(new KnowledgeOutline([], HasMore: false)), TestContext.Current.CancellationToken);

        Assert.Equal(outline.Topics, shared.Topics);
        Assert.True(shared.HasMore);
    }

    [Fact]
    public async Task Cache_InvalidatesTheDistributedCacheToo() {
        var distributed = new TestDiscoveryCache.DistributedCache();
        var first = TestDiscoveryCache.Create(options: null, distributed);
        await first.GetOrCreateAsync("key", _ => Task.FromResult(1), TestContext.Current.CancellationToken);

        await first.InvalidateAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, await TestDiscoveryCache.Create(options: null, distributed)
            .GetOrCreateAsync("key", _ => Task.FromResult(2), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Cache_HandsOutTheSameImmutableOutline() {
        var cache = NewCache(TimeSpan.FromMinutes(5));

        var read = await cache.GetOrCreateAsync("outline", _ => Task.FromResult(new KnowledgeOutline([new(null, "Overview")], HasMore: false)), TestContext.Current.CancellationToken);
        var hit = await cache.GetOrCreateAsync("outline", _ => Task.FromResult(new KnowledgeOutline([], HasMore: false)), TestContext.Current.CancellationToken);

        Assert.Same(read, hit);
    }

    private static KnowledgeDiscoveryCache NewCache(TimeSpan duration) => TestDiscoveryCache.Create(duration);
}
