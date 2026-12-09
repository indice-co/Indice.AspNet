using Indice.Features.Agents.Core.Data;
using Indice.Features.Agents.Core.Models;
using Indice.Types;
using Microsoft.EntityFrameworkCore;

namespace Indice.Features.Agents.Core.Services;

/// <inheritdoc/>
public class PromptSuggestionsService : IPromptSuggestionsService
{
    private readonly AgentsDbContext _db;
    private readonly KnowledgeDiscoveryCache _discoveryCache;

    /// <summary>Creates a new <see cref="PromptSuggestionsService"/>.</summary>
    public PromptSuggestionsService(AgentsDbContext db, KnowledgeDiscoveryCache discoveryCache) {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _discoveryCache = discoveryCache ?? throw new ArgumentNullException(nameof(discoveryCache));
    }

    /// <inheritdoc/>
    public async Task<ResultSet<PromptSuggestion>> ListAsync(ListOptions options, string? category = null, string? language = null, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(options);
        var query = _db.Set<DbPromptSuggestion>().AsNoTracking().WithinCategory(category, _db.Database.IsSqlServer());
        if (LanguageCode.GetPrimary(language) is { } primary) {
            var regional = primary + "-";
            query = query.Where(s => s.Language != null && (s.Language == primary || s.Language.StartsWith(regional)));
        }
        if (!string.IsNullOrWhiteSpace(options.Search)) {
            var search = options.Search.Trim();
            query = query.Where(s => s.Text.Contains(search));
        }
        return await query
            .OrderBy(s => s.Category)
            .ThenBy(s => s.Order)
            .ThenBy(s => s.CreatedAt)
            .ThenBy(s => s.Id)
            .Select(s => new PromptSuggestion {
                Id = s.Id,
                Text = s.Text,
                Category = s.Category,
                Language = s.Language,
                Order = s.Order,
                CreatedAt = s.CreatedAt,
            })
            .ToResultSetAsync(options, cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<PromptSuggestion> CreateAsync(string text, string? category = null, string? language = null, int order = 0, CancellationToken cancellationToken = default) {
        var trimmedText = text?.Trim();
        if (string.IsNullOrEmpty(trimmedText)) {
            throw new BusinessException("The text of the suggestion is required.", "SUGGESTION_TEXT_REQUIRED");
        }
        if (trimmedText.Length > PromptSuggestion.TextMaxLength) {
            throw new BusinessException($"The text of the suggestion must be at most {PromptSuggestion.TextMaxLength} characters.", "SUGGESTION_TEXT_TOO_LONG");
        }
        var normalizedCategory = CategoryPath.Normalize(category);
        if (normalizedCategory?.Length > CategoryPath.MaxLength) {
            throw new BusinessException($"The category must be at most {CategoryPath.MaxLength} characters.", "CATEGORY_TOO_LONG");
        }
        var primaryLanguage = LanguageCode.GetPrimary(language);
        if (primaryLanguage?.Length > LanguageCode.MaxLength) {
            throw new BusinessException($"The language must be at most {LanguageCode.MaxLength} characters.", "LANGUAGE_TOO_LONG");
        }
        var suggestion = new DbPromptSuggestion {
            Id = Guid.NewGuid(),
            Text = trimmedText,
            Category = normalizedCategory,
            Language = primaryLanguage,
            Order = order,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        _db.Add(suggestion);
        await _db.SaveChangesAsync(cancellationToken);
        await _discoveryCache.InvalidateAsync(CancellationToken.None);
        return new PromptSuggestion {
            Id = suggestion.Id,
            Text = suggestion.Text,
            Category = suggestion.Category,
            Language = suggestion.Language,
            Order = suggestion.Order,
            CreatedAt = suggestion.CreatedAt,
        };
    }

    /// <inheritdoc/>
    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default) {
        var suggestion = await _db.Set<DbPromptSuggestion>().FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (suggestion is null) {
            return false;
        }
        _db.Remove(suggestion);
        await _db.SaveChangesAsync(cancellationToken);
        await _discoveryCache.InvalidateAsync(CancellationToken.None);
        return true;
    }
}
