using System.Data.Common;
using Indice.Features.Agents.Core;
using Indice.Features.Agents.Core.Data;
using Indice.Features.Agents.Core.Models;
using Indice.Features.Agents.Core.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;

namespace Indice.Features.Agents.Core.Tests;

public class CategoryPathTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("  /  ", null)]
    [InlineData("Acme", "Acme")]
    [InlineData(" /Acme/Faq/ ", "Acme/Faq")]
    [InlineData("Acme / Faq", "Acme/Faq")]
    [InlineData("Acme//Faq", "Acme/Faq")]
    public void Normalize_TrimsSegmentsAndDropsEmptyOnes(string? input, string? expected) {
        Assert.Equal(expected, CategoryPath.Normalize(input));
    }

    [Theory]
    [InlineData("Acme/Faq/Cards", "Acme", "Faq/Cards")]
    [InlineData("Acme/Faq", "acme", "Faq")]
    [InlineData("Acme", "Acme", null)]
    [InlineData(null, "Acme", null)]
    [InlineData("Acme/Faq", null, "Acme/Faq")]
    public void GetRelative_StripsTheScope(string? category, string? scope, string? expected) {
        Assert.Equal(expected, CategoryPath.GetRelative(category, scope));
    }

    [Fact]
    public void WithinCategory_MatchesExactAndNestedPathsIgnoringCase() {
        var documents = new[] {
            new DbDocument { Category = "Acme" },
            new DbDocument { Category = "ACME/Faq" },
            new DbDocument { Category = "AcmeCorp" },
            new DbDocument { Category = null },
        };
        var chunks = documents.Select(document => new DbChunk { Document = document }).AsQueryable();

        Assert.Equal(documents.Take(2), documents.AsQueryable().WithinCategory("acme", useSqlServerCollation: false));
        Assert.Equal(documents.Take(2), chunks.WithinCategory("acme", useSqlServerCollation: false).Select(chunk => chunk.Document));
    }

    [Fact]
    public async Task SearchAsync_WithCategoryScope_FiltersDocumentCategoryByPath() {
        var capture = new CommandCapture();
        await using var db = CreateDbContext(capture);
        var service = new DocumentsService(db, Options.Create(new AgentsOptions()), new NoOpSourceLinkGenerator(), NewCache());

        await Assert.ThrowsAsync<CommandCapturedException>(() => service.SearchAsync(new float[8], new RetrievalFilters { CategoryScope = "/Acme_100%/" },
            topK: 5, minScore: 0.5, TestContext.Current.CancellationToken));

        Assert.Contains("[Document]", capture.Sql);
        AssertScopedByPath(capture, "Acme_100%", @"Acme\_100\%/%");
    }

    [Fact]
    public async Task SearchAsync_WithoutCategoryScope_DoesNotFilterDocumentCategory() {
        var capture = new CommandCapture();
        await using var db = CreateDbContext(capture);
        var service = new DocumentsService(db, Options.Create(new AgentsOptions()), new NoOpSourceLinkGenerator(), NewCache());

        await Assert.ThrowsAsync<CommandCapturedException>(() => service.SearchAsync(new float[8], new RetrievalFilters(),
            topK: 5, minScore: 0.5, TestContext.Current.CancellationToken));

        Assert.DoesNotContain("LIKE", capture.Sql);
    }

    [Fact]
    public async Task GetSuggestionsAsync_QueriesScopedThenGeneralCuratedSuggestionsFirst() {
        var capture = new CommandCapture();
        await using var db = CreateDbContext(capture);
        var service = new KnowledgeDiscoveryService(db, NewCache(), Options.Create(new AgentsOptions()));

        await Assert.ThrowsAsync<CommandCapturedException>(() => service.GetSuggestionsAsync("Acme / Faq", cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("[PromptSuggestion]", capture.Sql);
        Assert.Contains("UNION ALL", capture.Sql);
        Assert.Contains("[Category] IS NULL", capture.Sql);
        AssertScopedByPath(capture, "Acme/Faq", "Acme/Faq/%");
    }

    [Fact]
    public async Task GetSuggestionsAsync_WithoutScope_QueriesGeneralCuratedSuggestionsOnly() {
        var capture = new CommandCapture();
        await using var db = CreateDbContext(capture);
        var service = new KnowledgeDiscoveryService(db, NewCache(), Options.Create(new AgentsOptions()));

        await Assert.ThrowsAsync<CommandCapturedException>(() => service.GetSuggestionsAsync(null, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("[PromptSuggestion]", capture.Sql);
        Assert.Contains("[Category] IS NULL", capture.Sql);
        Assert.DoesNotContain("LIKE", capture.Sql);
    }

    [Fact]
    public async Task GetSuggestionsAsync_QueriesPublicFaqQuestionsWithinTheScope() {
        var capture = new CommandCapture(skipping: "[PromptSuggestion]");
        await using var db = CreateDbContext(capture);
        var service = new KnowledgeDiscoveryService(db, NewCache(), Options.Create(new AgentsOptions()));

        await Assert.ThrowsAsync<CommandCapturedException>(() => service.GetSuggestionsAsync("Acme / Faq", cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("[Chunk]", capture.Sql);
        Assert.Contains("[IsPrivate]", capture.Sql);
        Assert.Contains("LIKE N'Q: %'", capture.Sql);
        Assert.DoesNotContain("[Language]", capture.Sql);
        AssertScopedByPath(capture, "Acme/Faq", "Acme/Faq/%");
    }

    [Fact]
    public async Task GetSuggestionsAsync_WithLanguage_QueriesQuestionsInThatLanguageFirst() {
        var capture = new CommandCapture(skipping: "[PromptSuggestion]");
        await using var db = CreateDbContext(capture);
        var service = new KnowledgeDiscoveryService(db, NewCache(), Options.Create(new AgentsOptions()));

        await Assert.ThrowsAsync<CommandCapturedException>(() => service.GetSuggestionsAsync("Acme", "el-GR", cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("[Language]", capture.Sql);
        Assert.Contains("el", capture.Parameters);
        Assert.Contains("el-%", capture.Parameters);
    }

    [Fact]
    public async Task GetSuggestionsAsync_WithRoomForThePurposePromptOnly_DoesNotQueryTheKnowledgeBase() {
        var capture = new CommandCapture();
        await using var db = CreateDbContext(capture);
        var service = new KnowledgeDiscoveryService(db, NewCache(), Options.Create(new AgentsOptions {
            Discovery = new AgentsOptions.DiscoveryOptions { PurposePrompts = { ["en"] = "What can you do?" }, MaxSuggestions = 1 },
        }));

        var suggestions = await service.GetSuggestionsAsync("Acme", cancellationToken: TestContext.Current.CancellationToken);
        var greek = await service.GetSuggestionsAsync("Acme", "el", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["What can you do?"], suggestions);
        Assert.Equal(["Πώς μπορείς να με βοηθήσεις;"], greek);
        Assert.Null(capture.Sql);
    }

    [Fact]
    public async Task GetOutlineAsync_QueriesPublicDocumentsWithinTheScope() {
        var capture = new CommandCapture();
        await using var db = CreateDbContext(capture);
        var service = new KnowledgeDiscoveryService(db, NewCache(), Options.Create(new AgentsOptions()));

        await Assert.ThrowsAsync<CommandCapturedException>(() => service.GetOutlineAsync("Acme", cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("[Document]", capture.Sql);
        Assert.DoesNotContain("[Chunk]", capture.Sql);
        Assert.Contains("[IsPrivate]", capture.Sql);
        AssertScopedByPath(capture, "Acme", "Acme/%");
    }

    [Fact]
    public async Task GetOutlineAsync_IncludingPrivateDocuments_DoesNotFilterThemOut() {
        var capture = new CommandCapture();
        await using var db = CreateDbContext(capture);
        var service = new KnowledgeDiscoveryService(db, NewCache(), Options.Create(new AgentsOptions()));

        await Assert.ThrowsAsync<CommandCapturedException>(() => service.GetOutlineAsync("Acme", includePrivate: true, TestContext.Current.CancellationToken));

        Assert.DoesNotContain("[IsPrivate]", capture.Sql);
        AssertScopedByPath(capture, "Acme", "Acme/%");
    }

    [Fact]
    public void ComposeSuggestions_PutsThePurposePromptFirstThenTheQuestions() {
        var suggestions = KnowledgeDiscoveryService.ComposeSuggestions("What can you help me with?",
            ["How do I pay?", "how do i pay?", " ", "Where is my card?", "Can I travel?"], ["Fallback"], maxSuggestions: 3);

        Assert.Equal(["What can you help me with?", "How do I pay?", "Where is my card?"], suggestions);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void ComposeSuggestions_WithoutQuestions_OffersTheFallbackPrompts(string? purposePrompt) {
        var suggestions = KnowledgeDiscoveryService.ComposeSuggestions(purposePrompt, [], ["Summarise the onboarding process."], maxSuggestions: 3);

        Assert.Equal(["Summarise the onboarding process."], suggestions);
    }

    [Fact]
    public void ComposeSuggestions_WithNoRoom_OffersNothing() {
        Assert.Empty(KnowledgeDiscoveryService.ComposeSuggestions("What can you help me with?", ["How do I pay?"], [], maxSuggestions: 0));
    }

    /// <summary>The scope itself, and its nested prefix with LIKE wildcards escaped so that they are matched literally.</summary>
    private static void AssertScopedByPath(CommandCapture capture, string scope, string nestedPattern) {
        Assert.Contains("LIKE", capture.Sql);
        Assert.Contains("ESCAPE", capture.Sql);
        Assert.Equal(2, capture.Sql!.Split("COLLATE Latin1_General_100_CI_AS_SC").Length - 1);
        Assert.Contains(scope, capture.Parameters);
        Assert.Contains(nestedPattern, capture.Parameters);
    }

    /// <summary>A discovery cache of its own for each test, with the default options.</summary>
    private static KnowledgeDiscoveryCache NewCache() => TestDiscoveryCache.Create();

    /// <summary>A SQL Server context that needs no server: the connection is never opened and the first command throws <see cref="CommandCapturedException"/>.</summary>
    private static AgentsDbContext CreateDbContext(CommandCapture capture) =>
        new(new DbContextOptionsBuilder<AgentsDbContext>()
            .UseSqlServer("Server=.;Database=x;Trusted_Connection=True;")
            .AddInterceptors(capture)
            .Options);

    private sealed class CommandCapturedException : Exception;

    /// <summary>
    /// Captures the first command, or the first one whose text does not contain <paramref name="skipping"/>: those return no rows.
    /// </summary>
    private sealed class CommandCapture(string? skipping = null) : DbCommandInterceptor, IDbConnectionInterceptor
    {
        /// <summary>The rows of the skipped commands: none. Shared, as its readers only ever read it.</summary>
        private static readonly System.Data.DataTable NoRows = new();

        public string? Sql { get; private set; }
        public List<string?> Parameters { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default) {
            if (skipping is not null && command.CommandText.Contains(skipping)) {
                return ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(NoRows.CreateDataReader()));
            }
            Sql = command.CommandText;
            Parameters.AddRange(command.Parameters.Cast<DbParameter>().Select(parameter => parameter.Value as string));
            throw new CommandCapturedException();
        }

        public ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection, ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(InterceptionResult.Suppress());
    }
}
