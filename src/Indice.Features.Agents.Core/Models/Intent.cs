namespace Indice.Features.Agents.Core.Models;

/// <summary>Classified intent of a user question. Drives early-exit on out-of-scope and supplies retrieval filters.</summary>
public class Intent
{
    /// <summary>The <see cref="Type"/> of a question about the assistant itself (who it is, what it can help with); answered with what the knowledge base covers.</summary>
    public const string PurposeType = "purpose";

    /// <summary>Short intent label (e.g. <c>question</c>, <c>greeting</c>, <c>command</c>, <see cref="PurposeType"/>).</summary>
    public string Type { get; init; } = string.Empty;

    /// <summary>Whether this is a question about the assistant itself.</summary>
    public bool IsPurpose => string.Equals(Type, PurposeType, StringComparison.OrdinalIgnoreCase);

    /// <summary>The language the question is written in, from <c>DexOptions.Taxonomy.Languages</c>, or null if no confident match. Picks the language of what is offered to the user; retrieval is not filtered by it.</summary>
    public string? Language { get; init; }

    /// <summary>When false, the pipeline early-exits with <see cref="OutOfScopeReason"/>.</summary>
    public bool IsInScope { get; init; }

    /// <summary>Polite human-readable reason when <see cref="IsInScope"/> is false.</summary>
    public string? OutOfScopeReason { get; init; }

    /// <summary>The name of the agent's tool that answers the question on its own, or null. When set, the pipeline skips retrieval.</summary>
    public string? Tool { get; init; }
}
