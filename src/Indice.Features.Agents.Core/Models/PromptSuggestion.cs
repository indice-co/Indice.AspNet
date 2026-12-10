using Indice.Configuration;

namespace Indice.Features.Agents.Core.Models;

/// <summary>A curated conversation starter, offered before the questions derived from the knowledge base.</summary>
public class PromptSuggestion
{
    /// <summary>The maximum length of <see cref="Text"/>, shared by the column and input validation.</summary>
    public const int TextMaxLength = TextSizePresets.M256;

    /// <summary>The id of the suggestion.</summary>
    public Guid Id { get; set; }

    /// <summary>The prompt the user sends by picking the suggestion.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>
    /// The category path (e.g. <c>Acme/Faq</c>) of the conversations it is offered in: those grounded on that path or on one of its
    /// ancestors (<c>Acme</c>). <c>null</c> for a general purpose suggestion, offered in every conversation after the scoped ones.
    /// </summary>
    public string? Category { get; set; }

    /// <summary>The primary language subtag (e.g. <c>el</c>) of <see cref="Text"/>; <c>null</c> when it suits every language.</summary>
    public string? Language { get; set; }

    /// <summary>The position of the suggestion among the others of its kind (scoped or general), ascending.</summary>
    public int Order { get; set; }

    /// <summary>When the suggestion was added.</summary>
    public DateTimeOffset CreatedAt { get; set; }
}
