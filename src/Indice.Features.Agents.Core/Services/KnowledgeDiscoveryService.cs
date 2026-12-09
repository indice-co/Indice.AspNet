using Indice.Features.Agents.Core.Data;
using Indice.Features.Agents.Core.Models;
using Indice.Features.Agents.Core.Workflows.Ingestion;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Indice.Features.Agents.Core.Services;

/// <inheritdoc/>
public class KnowledgeDiscoveryService : IKnowledgeDiscoveryService
{
    private readonly AgentsDbContext _db;
    private readonly KnowledgeDiscoveryCache _cache;
    private readonly AgentsOptions.DiscoveryOptions _options;

    /// <summary>Creates a new <see cref="KnowledgeDiscoveryService"/>.</summary>
    public KnowledgeDiscoveryService(AgentsDbContext db, KnowledgeDiscoveryCache cache, IOptions<AgentsOptions> options) {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _options = options?.Value.Discovery ?? throw new ArgumentNullException(nameof(options));
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<string>> GetSuggestionsAsync(string? categoryScope, string? language = null, bool includePurposePrompt = true, CancellationToken cancellationToken = default) {
        language = LanguageCode.GetPrimary(language);
        var purposePrompt = includePurposePrompt ? _options.GetPurposePrompt(language) : null;
        var questionCount = _options.MaxSuggestions - (string.IsNullOrWhiteSpace(purposePrompt) ? 0 : 1);
        var questions = questionCount > 0
            ? await GetSampleQuestionsAsync(CategoryPath.Normalize(categoryScope), language, questionCount, cancellationToken)
            : [];
        return ComposeSuggestions(purposePrompt, questions, _options.GetFallbackPrompts(language), _options.MaxSuggestions);
    }

    /// <inheritdoc/>
    public Task<KnowledgeOutline> GetOutlineAsync(string? categoryScope, bool includePrivate = false, CancellationToken cancellationToken = default) {
        var scope = CategoryPath.Normalize(categoryScope);
        var maxDocuments = _options.MaxOutlineDocuments;
        var key = new CacheKey(nameof(GetOutlineAsync), scope?.ToUpperInvariant(), Language: null, maxDocuments, includePrivate);
        return _cache.GetOrCreateAsync(key, async token => {
            var query = _db.Set<DbDocument>().AsNoTracking().WithinCategory(scope);
            if (!includePrivate) {
                query = query.Where(d => !d.IsPrivate);
            }
            var documents = await query
                .OrderBy(d => d.Category)
                .ThenBy(d => d.Title)
                .Select(d => new { d.Category, d.Title })
                // One more than listed tells whether there are more.
                .Take(maxDocuments + 1)
                .ToListAsync(token);
            return new KnowledgeOutline(
                [.. documents.Take(maxDocuments).Select(d => new KnowledgeTopic(CategoryPath.GetRelative(d.Category, scope), d.Title))],
                HasMore: documents.Count > maxDocuments);
        }, cancellationToken);
    }

    /// <summary>
    /// The questions of the FAQ documents within <paramref name="scope"/>: in <paramref name="language"/> (or of no language) when there
    /// are any, otherwise in any language, as they are still answerable.
    /// </summary>
    private Task<IReadOnlyList<string>> GetSampleQuestionsAsync(string? scope, string? language, int count, CancellationToken cancellationToken) {
        var key = new CacheKey(nameof(GetSampleQuestionsAsync), scope?.ToUpperInvariant(), language, count, IncludePrivate: false);
        return _cache.GetOrCreateAsync(key, async token => {
            if (language is not null) {
                var inLanguage = await QuerySampleQuestionsAsync(scope, language, count, token);
                if (inLanguage.Count > 0) {
                    return inLanguage;
                }
            }
            return await QuerySampleQuestionsAsync(scope, language: null, count, token);
        }, cancellationToken);
    }

    /// <summary>
    /// The first question of each document first, newest documents first, so that the starters spread over the documents.
    /// </summary>
    private async Task<IReadOnlyList<string>> QuerySampleQuestionsAsync(string? scope, string? language, int count, CancellationToken cancellationToken) {
        var chunks = _db.Set<DbChunk>()
            .AsNoTracking()
            .WithinCategory(scope)
            .Where(c => !c.Document.IsPrivate && c.Title != null && c.Content.StartsWith(FaqChunker.QuestionPrefix));
        if (language is not null) {
            var regional = language + "-";
            chunks = chunks.Where(c => c.Document.Language == null || c.Document.Language == language || c.Document.Language.StartsWith(regional));
        }
        var questions = await chunks
            .OrderBy(c => c.ChunkIndex)
            .ThenByDescending(c => c.Document.IngestedAt)
            .ThenBy(c => c.Id)
            .Select(c => c.Title!)
            // Headroom for the questions that more than one document asks.
            .Take(count * 4)
            .ToListAsync(cancellationToken);
        return [.. questions.Distinct(StringComparer.OrdinalIgnoreCase).Take(count)];
    }

    private sealed record CacheKey(string Kind, string? Scope, string? Language, int Count, bool IncludePrivate);

    /// <summary>
    /// The purpose prompt first (when set), then the <paramref name="questions"/>, or the <paramref name="fallbackPrompts"/> when there are
    /// no questions; blanks and duplicates dropped, at most <paramref name="maxSuggestions"/>.
    /// </summary>
    public static IReadOnlyList<string> ComposeSuggestions(string? purposePrompt, IReadOnlyList<string> questions, IReadOnlyList<string> fallbackPrompts, int maxSuggestions) {
        if (maxSuggestions <= 0) {
            return [];
        }
        IEnumerable<string?> candidates = [purposePrompt, .. questions.Count > 0 ? questions : fallbackPrompts];
        return [.. candidates
            .Where(prompt => !string.IsNullOrWhiteSpace(prompt))
            .Select(prompt => prompt!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(maxSuggestions)];
    }
}
