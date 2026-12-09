using Indice.Features.Agents.Core.Data;
using Indice.Features.Agents.Core.Models;
using Indice.Features.Agents.Core.Services;
using Indice.Features.Agents.Core.Workflows.Ingestion;
using Indice.Types;
using Microsoft.Data.SqlTypes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Indice.Features.Agents.Core.Tests;

public class PromptSuggestionsTests : IDisposable
{
    private readonly AgentsDbContext _db = new(new DbContextOptionsBuilder<AgentsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly KnowledgeDiscoveryCache _cache;
    private readonly AgentsOptions _options = new() {
        Discovery = new AgentsOptions.DiscoveryOptions {
            MaxSuggestions = 4,
            FallbackPrompts = { ["en"] = ["Fallback"] },
        },
    };
    private readonly PromptSuggestionsService _suggestions;
    private readonly KnowledgeDiscoveryService _discovery;

    public PromptSuggestionsTests() {
        _cache = TestDiscoveryCache.Create(_options);
        _suggestions = new PromptSuggestionsService(_db, _cache);
        _discovery = new KnowledgeDiscoveryService(_db, _cache, Options.Create(_options));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetSuggestions_OffersScopedThenGeneral_EachByOrder() {
        await _suggestions.CreateAsync("General", order: 0, cancellationToken: Token);
        await _suggestions.CreateAsync("Nested second", "Acme/Faq", order: 2, cancellationToken: Token);
        await _suggestions.CreateAsync("Scope first", "Acme", order: 1, cancellationToken: Token);
        await _suggestions.CreateAsync("Other client", "AcmeCorp", cancellationToken: Token);

        var suggestions = await Starters("Acme");

        Assert.Equal(["Scope first", "Nested second", "General"], suggestions);
    }

    [Fact]
    public async Task GetSuggestions_MatchesScopeWithoutCase_RegardlessOfCacheOrder() {
        await _suggestions.CreateAsync("Exact", "Acme", cancellationToken: Token);
        await _suggestions.CreateAsync("Nested", "ACME/Faq", order: 1, cancellationToken: Token);
        await _suggestions.CreateAsync("Other", "AcmeCorp", cancellationToken: Token);

        Assert.Equal(["Exact", "Nested"], await Starters("acme"));
        Assert.Equal(["Exact", "Nested"], await Starters("ACME"));
        Assert.Equal(["Exact", "Nested"], (await _suggestions.ListAsync(new ListOptions(), "aCmE", cancellationToken: Token)).Items.Select(s => s.Text));
    }

    [Fact]
    public async Task GetSuggestions_DoesNotReuseCaseFoldedCacheKeys() {
        await _suggestions.CreateAsync("First", "Acme", cancellationToken: Token);
        Assert.Equal(["First"], await Starters("ACME"));

        _db.Add(new DbPromptSuggestion { Id = Guid.NewGuid(), Text = "Second", Category = "Acme", CreatedAt = DateTimeOffset.UtcNow });
        await _db.SaveChangesAsync(Token);

        Assert.Equal(["First", "Second"], await Starters("acme"));
    }

    [Fact]
    public async Task GetSuggestions_DoesNotOfferTheSuggestionsOfAnAncestor() {
        await _suggestions.CreateAsync("Company wide", "Acme", cancellationToken: Token);
        await _suggestions.CreateAsync("General", cancellationToken: Token);

        Assert.Equal(["General"], await Starters("Acme/Faq"));
    }

    [Fact]
    public async Task GetSuggestions_WithoutScope_OffersTheGeneralOnly() {
        await _suggestions.CreateAsync("Scoped", "Acme", cancellationToken: Token);
        await _suggestions.CreateAsync("General", cancellationToken: Token);

        Assert.Equal(["General"], await Starters(null));
    }

    [Fact]
    public async Task GetSuggestions_PrefersTheLanguageOfTheUser() {
        await _suggestions.CreateAsync("Ελληνικά", "Acme", "el", cancellationToken: Token);
        await _suggestions.CreateAsync("English", "Acme", "en", cancellationToken: Token);
        await _suggestions.CreateAsync("Any language", "Acme", cancellationToken: Token);

        Assert.Equal(["Ελληνικά", "Any language"], await Starters("Acme", "el-GR"));
    }

    [Fact]
    public async Task GetSuggestions_InAnUnmatchedLanguage_OffersEveryLanguage() {
        await _suggestions.CreateAsync("Ελληνικά", "Acme", "el", cancellationToken: Token);
        await _suggestions.CreateAsync("English", "Acme", "en", order: 1, cancellationToken: Token);

        Assert.Equal(["Ελληνικά", "English"], await Starters("Acme", "de"));
    }

    [Fact]
    public async Task GetSuggestions_FillsTheSlotsLeftWithFaqQuestions() {
        await _suggestions.CreateAsync("Curated", "Acme", cancellationToken: Token);
        AddFaqQuestion("Acme/Faq", "How do I pay?");
        await _db.SaveChangesAsync(Token);

        Assert.Equal(["Curated", "How do I pay?"], await Starters("Acme"));
    }

    [Fact]
    public async Task GetSuggestions_WithNeitherSuggestionsNorQuestions_OffersTheFallbackPrompts() {
        await _suggestions.CreateAsync("Scoped", "Acme", cancellationToken: Token);

        Assert.Equal(["Fallback"], await Starters("Other"));
        Assert.Equal(["Scoped"], await Starters("Acme"));
    }

    [Fact]
    public async Task GetSuggestions_SharesTheStartersThroughTheDistributedCache() {
        var distributed = new TestDiscoveryCache.DistributedCache();
        KnowledgeDiscoveryService Instance() => new(_db, TestDiscoveryCache.Create(_options, distributed), Options.Create(_options));
        await _suggestions.CreateAsync("General", cancellationToken: Token);
        AddFaqQuestion("Acme", "How do I pay?");
        await _db.SaveChangesAsync(Token);

        var first = await Instance().GetSuggestionsAsync("Acme", "en", includePurposePrompt: false, Token);
        // Changed behind the cache's back: another instance reads what the first one cached.
        _db.RemoveRange(_db.Set<DbPromptSuggestion>());
        await _db.SaveChangesAsync(Token);
        var second = await Instance().GetSuggestionsAsync("Acme", "en", includePurposePrompt: false, Token);

        Assert.Equal(["General", "How do I pay?"], first);
        Assert.Equal(first, second);
    }

    [Fact]
    public async Task GetSuggestions_PutsThePurposePromptFirst() {
        await _suggestions.CreateAsync("General", cancellationToken: Token);

        var suggestions = await _discovery.GetSuggestionsAsync("Acme", "en", cancellationToken: Token);

        Assert.Equal(["What can you help me with?", "General"], suggestions);
    }

    [Fact]
    public async Task CreateAndDelete_EvictTheCachedSuggestions() {
        Assert.Equal(["Fallback"], await Starters("Acme"));

        var created = await _suggestions.CreateAsync("Added", "Acme", cancellationToken: Token);
        Assert.Equal(["Added"], await Starters("Acme"));

        Assert.True(await _suggestions.DeleteAsync(created.Id, Token));
        Assert.Equal(["Fallback"], await Starters("Acme"));
        Assert.False(await _suggestions.DeleteAsync(created.Id, Token));
    }

    [Fact]
    public async Task Create_NormalizesTheCategoryAndTheLanguage() {
        var created = await _suggestions.CreateAsync("  How do I pay?  ", " /Acme / Faq/ ", "EL-gr", cancellationToken: Token);

        Assert.Equal("How do I pay?", created.Text);
        Assert.Equal("Acme/Faq", created.Category);
        Assert.Equal("el", created.Language);
    }

    [Theory]
    [InlineData(" ")]
    [InlineData(null)]
    public async Task Create_WithoutText_Throws(string? text) {
        var error = await Assert.ThrowsAsync<BusinessException>(() => _suggestions.CreateAsync(text!, cancellationToken: Token));

        Assert.Equal("SUGGESTION_TEXT_REQUIRED", error.Code);
    }

    [Fact]
    public async Task List_FiltersByCategoryPathAndLanguage() {
        await _suggestions.CreateAsync("General", cancellationToken: Token);
        await _suggestions.CreateAsync("Nested", "Acme/Faq", "el", cancellationToken: Token);
        await _suggestions.CreateAsync("Scope", "Acme", "en", cancellationToken: Token);
        await _suggestions.CreateAsync("Other client", "AcmeCorp", "el", cancellationToken: Token);

        var all = await _suggestions.ListAsync(new ListOptions(), cancellationToken: Token);
        var acme = await _suggestions.ListAsync(new ListOptions(), "Acme", cancellationToken: Token);
        var greek = await _suggestions.ListAsync(new ListOptions(), language: "el-GR", cancellationToken: Token);

        Assert.Equal(4, all.Count);
        Assert.Equal(["General", "Scope", "Nested", "Other client"], all.Items.Select(s => s.Text));
        Assert.Equal(["Scope", "Nested"], acme.Items.Select(s => s.Text));
        Assert.Equal(["Nested", "Other client"], greek.Items.Select(s => s.Text));
    }

    private async Task<IReadOnlyList<string>> Starters(string? scope, string? language = "en") =>
        await _discovery.GetSuggestionsAsync(scope, language, includePurposePrompt: false, Token);

    private void AddFaqQuestion(string category, string question) {
        var document = new DbDocument {
            Id = Guid.NewGuid(),
            Title = "FAQ",
            Source = $"local://{Guid.NewGuid()}.md",
            Category = category,
            ContentHash = new string('0', 64),
            EmbeddingModel = "test",
            IngestedAt = DateTimeOffset.UtcNow,
        };
        _db.Add(document);
        _db.Add(new DbChunk {
            Id = Guid.NewGuid(),
            DocumentId = document.Id,
            Document = document,
            Title = question,
            Source = document.Source,
            Content = FaqChunker.QuestionPrefix + question,
            ContentHash = new string('0', 64),
            Embedding = new SqlVector<float>(new float[] { 1, 0, 0 }),
            EmbeddingModel = "test",
            CreatedAt = DateTimeOffset.UtcNow,
        });
    }

    public void Dispose() {
        _db.Dispose();
    }
}
