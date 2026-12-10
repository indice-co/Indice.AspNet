using Indice.Features.Agents.Core.Models;

namespace Indice.Features.Agents.Core.Data;

/// <summary>
/// A curated conversation starter, offered before the questions derived from the knowledge base. See <see cref="Services.IKnowledgeDiscoveryService"/>.
/// </summary>
public class DbPromptSuggestion
{
    /// <summary>Primary key.</summary>
    public Guid Id { get; set; }

    /// <summary>The prompt the user sends by picking the suggestion.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>
    /// Optional category path (e.g. <c>Acme/Faq</c>): offered in conversations grounded on that path or on one of its ancestors.
    /// A suggestion without a category is general purpose and offered in every conversation. See <see cref="CategoryPath"/>.
    /// </summary>
    public string? Category { get; set; }

    /// <summary>Optional primary language subtag (e.g. <c>en</c>, <c>el</c>); a suggestion without a language suits every language.</summary>
    public string? Language { get; set; }

    /// <summary>The position of the suggestion among the others of its kind (scoped or general), ascending.</summary>
    public int Order { get; set; }

    /// <summary>When the suggestion was added.</summary>
    public DateTimeOffset CreatedAt { get; set; }
}
