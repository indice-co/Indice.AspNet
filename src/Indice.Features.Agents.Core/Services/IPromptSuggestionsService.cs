using Indice.Features.Agents.Core.Models;
using Indice.Types;

namespace Indice.Features.Agents.Core.Services;

/// <summary>
/// Manages the curated conversation starters that <see cref="IKnowledgeDiscoveryService"/> offers before the questions derived from the
/// knowledge base. Every change evicts the <see cref="KnowledgeDiscoveryCache"/>.
/// </summary>
public interface IPromptSuggestionsService
{
    /// <summary>
    /// The suggestions, ordered by category (general ones first), then <see cref="PromptSuggestion.Order"/>, then when they were added.
    /// </summary>
    /// <param name="options">Paging, and a <see cref="ListOptions.Search"/> term matched against the text.</param>
    /// <param name="category">Keeps the suggestions of this category path or nested under it; all of them when <c>null</c>.</param>
    /// <param name="language">Keeps the suggestions in this language, matched by its primary subtag; all of them when <c>null</c>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    Task<ResultSet<PromptSuggestion>> ListAsync(ListOptions options, string? category = null, string? language = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds a suggestion. The category is normalized (see <see cref="CategoryPath.Normalize"/>) and the language is reduced to its
    /// primary subtag (<c>el-GR</c> is stored as <c>el</c>).
    /// </summary>
    /// <param name="text">The prompt the user sends by picking the suggestion, at most <see cref="PromptSuggestion.TextMaxLength"/> characters.</param>
    /// <param name="category">The category path of the conversations it is offered in; <c>null</c> for a general purpose suggestion.</param>
    /// <param name="language">The language of <paramref name="text"/>; <c>null</c> when it suits every language.</param>
    /// <param name="order">The position among the other suggestions of its kind (scoped or general), ascending.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="BusinessException">The text is blank, or the text, category or language is too long.</exception>
    Task<PromptSuggestion> CreateAsync(string text, string? category = null, string? language = null, int order = 0, CancellationToken cancellationToken = default);

    /// <summary>Removes a suggestion; <c>false</c> when there is none with <paramref name="id"/>.</summary>
    /// <param name="id">The id of the suggestion.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}
