using System.ComponentModel;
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
        var scope = CategoryPath.Normalize(categoryScope);
        var purposePrompt = includePurposePrompt ? _options.GetPurposePrompt(language) : null;
        var count = _options.MaxSuggestions - (string.IsNullOrWhiteSpace(purposePrompt) ? 0 : 1);
        if (count <= 0) {
            return ComposeSuggestions(purposePrompt, [], _options.GetFallbackPrompts(language), _options.MaxSuggestions);
        }
        var curated = await GetCuratedSuggestionsAsync(scope, language, count, cancellationToken);
        // The questions of the knowledge base fill the slots the curated suggestions leave.
        var questions = curated.Count < count
            ? await GetSampleQuestionsAsync(scope, language, count, cancellationToken)
            : [];
        return ComposeSuggestions(purposePrompt, [.. curated, .. questions], _options.GetFallbackPrompts(language), _options.MaxSuggestions);
    }

    /// <inheritdoc/>
    public Task<KnowledgeOutline> GetOutlineAsync(string? categoryScope, bool includePrivate = false, CancellationToken cancellationToken = default) {
        var scope = CategoryPath.Normalize(categoryScope);
        var maxDocuments = _options.MaxOutlineDocuments;
        var key = CacheKey("outline", scope, language: null, maxDocuments, includePrivate);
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
    /// The curated suggestions for <paramref name="scope"/>: those of the scope or nested under it, then the general ones (of no category);
    /// only the general ones without a scope. In <paramref name="language"/> (or of no language) when there are any, otherwise in any
    /// language.
    /// </summary>
    private async Task<IReadOnlyList<string>> GetCuratedSuggestionsAsync(string? scope, string? language, int count, CancellationToken cancellationToken) {
        var key = CacheKey("curated", scope, language, count, includePrivate: false);
        var starters = await _cache.GetOrCreateAsync(key, async token => {
            if (language is not null) {
                var inLanguage = await QueryCuratedSuggestionsAsync(scope, language, count, token);
                if (inLanguage.Count > 0) {
                    return new Starters(inLanguage);
                }
            }
            return new Starters(await QueryCuratedSuggestionsAsync(scope, language: null, count, token));
        }, cancellationToken);
        return starters.Texts;
    }

    private async Task<IReadOnlyList<string>> QueryCuratedSuggestionsAsync(string? scope, string? language, int count, CancellationToken cancellationToken) {
        var suggestions = _db.Set<DbPromptSuggestion>().AsNoTracking();
        suggestions = scope is null
            ? suggestions.Where(s => s.Category == null)
            : suggestions.WithinCategory(scope).Concat(suggestions.Where(s => s.Category == null));
        if (language is not null) {
            var regional = language + "-";
            suggestions = suggestions.Where(s => s.Language == null || s.Language == language || s.Language.StartsWith(regional));
        }
        var texts = await suggestions
            .OrderBy(s => s.Category == null)
            .ThenBy(s => s.Order)
            .ThenBy(s => s.CreatedAt)
            .ThenBy(s => s.Id)
            .Select(s => s.Text)
            // Headroom for duplicates.
            .Take(count * 2)
            .ToListAsync(cancellationToken);
        return [.. texts.Distinct(StringComparer.OrdinalIgnoreCase).Take(count)];
    }

    /// <summary>
    /// The questions of the FAQ documents within <paramref name="scope"/>: in <paramref name="language"/> (or of no language) when there
    /// are any, otherwise in any language, as they are still answerable.
    /// </summary>
    private async Task<IReadOnlyList<string>> GetSampleQuestionsAsync(string? scope, string? language, int count, CancellationToken cancellationToken) {
        var key = CacheKey("questions", scope, language, count, includePrivate: false);
        var starters = await _cache.GetOrCreateAsync(key, async token => {
            if (language is not null) {
                var inLanguage = await QuerySampleQuestionsAsync(scope, language, count, token);
                if (inLanguage.Count > 0) {
                    return new Starters(inLanguage);
                }
            }
            return new Starters(await QuerySampleQuestionsAsync(scope, language: null, count, token));
        }, cancellationToken);
        return starters.Texts;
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

    /// <summary>
    /// The key of a cached read; the scope goes last and the language is length-prefixed, so that no two reads share a key whatever
    /// characters they hold. The scope is case-folded like the category filter, which follows the case-insensitive database collation
    /// (see <see cref="CategoryPath.WithinCategory(IQueryable{DbDocument}, string?)"/>).
    /// </summary>
    private static string CacheKey(string kind, string? scope, string? language, int count, bool includePrivate) =>
        $"{kind}:{(includePrivate ? "all" : "public")}:{count}:{language?.Length}:{language}:{scope?.ToUpperInvariant()}";

    /// <summary>Cached starters; sealed and immutable, so that the local cache hands out the same instance on every hit.</summary>
    [ImmutableObject(true)]
    private sealed record Starters(IReadOnlyList<string> Texts);

    /// <summary>
    /// The purpose prompt first (when set), then the <paramref name="starters"/> (curated suggestions, then questions of the knowledge base),
    /// or the <paramref name="fallbackPrompts"/> when there are no starters; blanks and duplicates dropped, at most <paramref name="maxSuggestions"/>.
    /// </summary>
    public static IReadOnlyList<string> ComposeSuggestions(string? purposePrompt, IReadOnlyList<string> starters, IReadOnlyList<string> fallbackPrompts, int maxSuggestions) {
        if (maxSuggestions <= 0) {
            return [];
        }
        IEnumerable<string?> candidates = [purposePrompt, .. starters.Count > 0 ? starters : fallbackPrompts];
        return [.. candidates
            .Where(prompt => !string.IsNullOrWhiteSpace(prompt))
            .Select(prompt => prompt!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(maxSuggestions)];
    }
}
