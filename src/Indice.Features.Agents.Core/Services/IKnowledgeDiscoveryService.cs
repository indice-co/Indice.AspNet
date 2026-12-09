using System.ComponentModel;
using System.Text;

namespace Indice.Features.Agents.Core.Services;

/// <summary>
/// Helps the user discover what the knowledge base a conversation is grounded on covers, without exposing its internal category paths.
/// Only public documents are surfaced to the user. What it reads is cached by <see cref="KnowledgeDiscoveryCache"/>.
/// </summary>
public interface IKnowledgeDiscoveryService
{
    /// <summary>
    /// Conversation starters for the knowledge base within <paramref name="categoryScope"/>, at most
    /// <see cref="AgentsOptions.DiscoveryOptions.MaxSuggestions"/>: the purpose prompt first (when <paramref name="includePurposePrompt"/>),
    /// then the curated suggestions (see <see cref="IPromptSuggestionsService"/>) of the scope or nested under it, then the general ones
    /// (of no category; the only ones without a scope), then questions of its FAQ documents in the slots left, or the configured fallback
    /// prompts when there are neither suggestions nor questions. The suggestions and questions are in <paramref name="language"/> when
    /// there are any in it.
    /// </summary>
    /// <param name="categoryScope">The category path the conversation is grounded on; <c>null</c> for the whole knowledge base.</param>
    /// <param name="language">The language of the user, matched by its primary subtag; <c>null</c> when unknown.</param>
    /// <param name="includePurposePrompt">Whether to offer the prompt that asks the assistant what it can help with.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    Task<IReadOnlyList<string>> GetSuggestionsAsync(string? categoryScope, string? language = null, bool includePurposePrompt = true, CancellationToken cancellationToken = default);

    /// <summary>
    /// The documents within <paramref name="categoryScope"/>, ordered by category then title, with their categories relative to the
    /// scope, at most <see cref="AgentsOptions.DiscoveryOptions.MaxOutlineDocuments"/>. Tells the models what the assistant can answer from.
    /// </summary>
    /// <param name="categoryScope">The category path the conversation is grounded on; <c>null</c> for the whole knowledge base.</param>
    /// <param name="includePrivate">Whether private documents are listed too; only for outlines that are never shown to the user.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    Task<KnowledgeOutline> GetOutlineAsync(string? categoryScope, bool includePrivate = false, CancellationToken cancellationToken = default);
}

/// <summary>A document of the knowledge base outline.</summary>
/// <param name="Category">The category of the document relative to the scope of the outline; <c>null</c> for documents right at the scope.</param>
/// <param name="Title">The title of the document.</param>
public record KnowledgeTopic(string? Category, string Title);

/// <summary>An outline of the knowledge base within a category scope: the documents the assistant answers from.</summary>
/// <param name="Topics">The documents, ordered by category then title.</param>
/// <param name="HasMore">Whether the knowledge base holds more documents than <paramref name="Topics"/> lists.</param>
[ImmutableObject(true)]
public sealed record KnowledgeOutline(IReadOnlyList<KnowledgeTopic> Topics, bool HasMore)
{
    /// <summary>
    /// A user message for a model: a <c>KNOWLEDGE BASE OUTLINE:</c> block with the document titles grouped by their category relative
    /// to the scope (so the scope itself is never revealed), followed by the <paramref name="question"/>.
    /// </summary>
    public string FormatPrompt(string question) {
        var sb = new StringBuilder();
        sb.AppendLine("KNOWLEDGE BASE OUTLINE:");
        if (Topics.Count == 0 && !HasMore) {
            sb.AppendLine("(no documents)");
        }
        foreach (var group in Topics.GroupBy(topic => topic.Category)) {
            sb.Append("- ");
            if (group.Key is not null) {
                sb.Append(group.Key).Append(": ");
            }
            sb.AppendJoin("; ", group.Select(topic => topic.Title)).AppendLine();
        }
        if (HasMore) {
            sb.AppendLine("- (more documents, not listed)");
        }
        sb.AppendLine();
        sb.Append("QUESTION: ").AppendLine(question);
        return sb.ToString();
    }
}
