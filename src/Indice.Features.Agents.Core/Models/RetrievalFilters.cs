namespace Indice.Features.Agents.Core.Models;

/// <summary>Optional filters applied at retrieval time, derived from the classified <see cref="Intent"/>.</summary>
public class RetrievalFilters
{
    /// <summary>Restrict candidates to chunks in this language, or null for no language filter.</summary>
    public string? Language { get; init; }

    /// <summary>
    /// Restrict candidates to documents whose category is this path or is nested under it (<c>Acme</c> matches <c>Acme</c> and
    /// <c>Acme/Faq</c>, not <c>AcmeCorp</c>); documents without a category are excluded. Null for no scope.
    /// Comes from the <see cref="ChatTopic.Category"/> the conversation is grounded on. See <see cref="CategoryPath"/>.
    /// </summary>
    public string? CategoryScope { get; init; }
}
