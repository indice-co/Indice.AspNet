using Indice.Configuration;

namespace Indice.Features.Agents.Core.Models;

/// <summary>
/// Language codes (BCP-47 tags such as <c>el</c> or <c>pt-BR</c>) are matched by their primary language subtag, so that a user who reads
/// <c>el-GR</c> is offered the documents ingested as <c>el</c> and the other way round.
/// </summary>
public static class LanguageCode
{
    /// <summary>The maximum length of a language code, shared by the columns and input validation.</summary>
    public const int MaxLength = TextSizePresets.S16;

    /// <summary>The primary language subtag of <paramref name="language"/> in lower case (<c>el</c> for <c>el-GR</c> or <c>el_GR</c>); <c>null</c> when blank.</summary>
    public static string? GetPrimary(string? language) {
        if (string.IsNullOrWhiteSpace(language)) {
            return null;
        }
        var primary = language.Trim().Split(['-', '_'], 2)[0].Trim();
        return primary.Length == 0 ? null : primary.ToLowerInvariant();
    }
}
