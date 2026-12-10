using System.Text;
using Indice.Features.Agents.Core.Models;
using Indice.Features.Agents.Core.Services;
using Indice.Features.Agents.Core.Workflows.Ingestion;
using Microsoft.Extensions.AI;

namespace Indice.Features.Agents.Core.Tests;

public class MarkdownIngestionPipelineTests
{
    [Fact]
    public async Task IngestingMarkdownTypeRoutesThroughStructuralChunker() {
        var body = """
            Intro prose before any heading.

            # Guide

            ## Install

            Install steps.
            """;
        var store = new CapturingDocumentsService();
        var pipeline = new IngestionPipeline(store, DefaultOptions(), new StubEmbeddingGenerator());

        var report = await pipeline.IngestAsync(Request(body, DocumentType.Markdown), CancellationToken.None);

        Assert.False(report.Skipped);
        Assert.Equal(store.Captured.Count, report.ChunksCreated);
        // Structural chunker ran: intro prose above the first heading is captured (the FAQ parser discards it),
        // a nested heading breadcrumb is produced, and content is NOT in the FAQ "Q:/A:" format.
        Assert.Contains(store.Captured, c => c.Chunk.Content.Contains("Intro prose before any heading."));
        Assert.Contains(store.Captured, c => c.Chunk.HeadingPath == "Guide > Install");
        Assert.All(store.Captured, c => Assert.DoesNotContain("Q: ", c.Chunk.Content));
    }

    [Theory]
    [InlineData("general", "general")]
    [InlineData(null, "Acme/Payments")]
    public async Task IngestingFaqPrefersRequestCategoryOverFirstHeading(string? requestCategory, string expectedCategory) {
        var body = """
            # Acme / Payments

            ## How do I pay?

            By card.
            """;
        var store = new CapturingDocumentsService();
        var pipeline = new IngestionPipeline(store, DefaultOptions(), new StubEmbeddingGenerator());

        await pipeline.IngestAsync(Request(body, DocumentType.MarkdownFaq, requestCategory), CancellationToken.None);

        Assert.Equal(expectedCategory, store.Document?.Category);
    }

    [Theory]
    [InlineData("AwsomeCompany/Faq", "AwsomeCompany/Faq")]
    [InlineData(" /AwsomeCompany / Faq/ ", "AwsomeCompany/Faq")]
    [InlineData("AwsomeCompany", "AwsomeCompany")]
    public async Task IngestingAnyCategoryIsAcceptedAndNormalized(string requestCategory, string expectedCategory) {
        var store = new CapturingDocumentsService();
        var pipeline = new IngestionPipeline(store, DefaultOptions(), new StubEmbeddingGenerator());

        await pipeline.IngestAsync(Request("# Guide\n\nSome text.", DocumentType.Markdown, requestCategory), CancellationToken.None);

        Assert.Equal(expectedCategory, store.Document?.Category);
    }

    [Fact]
    public async Task IngestingAnyLanguageIsAccepted() {
        var store = new CapturingDocumentsService();
        var pipeline = new IngestionPipeline(store, DefaultOptions(), new StubEmbeddingGenerator());

        await pipeline.IngestAsync(Request("# Guide\n\nSome text.", DocumentType.Markdown, language: " pt-BR "), CancellationToken.None);

        Assert.Equal("pt-BR", store.Document?.Language);
    }

    [Theory]
    [InlineData(DocumentType.Markdown, "# Guide\n\nSome text.", true)]
    [InlineData(DocumentType.MarkdownFaq, "# {0}\n\n## Question?\n\nAnswer.", false)]
    public async Task IngestingOverlongCategoryIsRejected(DocumentType type, string bodyFormat, bool viaRequest) {
        var tooLong = "Acme/" + new string('a', CategoryPath.MaxLength);
        var pipeline = new IngestionPipeline(new CapturingDocumentsService(), DefaultOptions(), new StubEmbeddingGenerator());

        var error = await Assert.ThrowsAsync<Indice.Types.BusinessException>(() =>
            pipeline.IngestAsync(Request(string.Format(bodyFormat, tooLong), type, viaRequest ? tooLong : null), CancellationToken.None));

        Assert.Equal("CATEGORY_TOO_LONG", error.Code);
    }

    [Fact]
    public async Task IngestingOverlongLanguageIsRejectedBeforeEmbedding() {
        var store = new CapturingDocumentsService();
        var generator = new StubEmbeddingGenerator();
        var pipeline = new IngestionPipeline(store, DefaultOptions(), generator);

        var error = await Assert.ThrowsAsync<Indice.Types.BusinessException>(() =>
            pipeline.IngestAsync(Request("# Guide\n\nSome text.", DocumentType.Markdown, language: new string('x', LanguageCode.MaxLength + 1)), CancellationToken.None));

        Assert.Equal("LANGUAGE_TOO_LONG", error.Code);
        Assert.Equal(0, generator.Calls);
    }

    private static Microsoft.Extensions.Options.IOptions<AgentsOptions> DefaultOptions() =>
        Microsoft.Extensions.Options.Options.Create(new AgentsOptions());

    private static IngestRequest Request(string body, DocumentType type, string? category = "general", string? language = "en") => new() {
        DocumentType = type,
        OpenMarkdownSourceStream = () => new MemoryStream(Encoding.UTF8.GetBytes(body)),
        Source = "local://test.md",
        FileName = "test.md",
        ContentType = "text/markdown",
        ContentLength = body.Length,
        Category = category,
        Language = language,
        IsPrivate = false,
    };

    private sealed class CapturingDocumentsService : IDocumentsService
    {
        public List<EmbeddedChunk> Captured { get; } = [];
        public IngestedDocument? Document { get; private set; }

        public Task<SourceDocument?> FindBySourceAsync(string source, bool includeData, CancellationToken cancellationToken) =>
            Task.FromResult<SourceDocument?>(null);

        public Task<Guid> ReplaceAsync(Guid? existingDocumentId, IngestedDocument document, IReadOnlyList<EmbeddedChunk> chunks, CancellationToken cancellationToken) {
            Captured.AddRange(chunks);
            Document = document;
            return Task.FromResult(new Guid("11111111-1111-1111-1111-111111111111"));
        }

        public Task<IReadOnlyList<RetrievedChunk>> SearchAsync(ReadOnlyMemory<float> queryVector, RetrievalFilters filters, int topK, double minScore, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task ClearAsync() => throw new NotSupportedException();
    }

    private sealed class StubEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
    {
        public int Calls { get; private set; }

        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default) {
            Calls++;
            var embeddings = values.Select(_ => new Embedding<float>(new float[] { 0f, 0f, 0f })).ToList();
            return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(embeddings));
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }
}
