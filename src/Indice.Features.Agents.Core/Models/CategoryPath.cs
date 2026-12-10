using System.Linq.Expressions;
using Indice.Configuration;
using Indice.Features.Agents.Core.Data;

namespace Indice.Features.Agents.Core.Models;

/// <summary>
/// Knowledge base categories are internal, free-form paths (e.g. <c>Acme/Faq/Cards</c>) that organize the documents in a tree.
/// A conversation grounded on a path only sees the documents of that path or nested under it.
/// </summary>
public static class CategoryPath
{
    /// <summary>The separator of the segments of a category path.</summary>
    public const char Separator = '/';

    /// <summary>The maximum length of a category path, shared by the document column and input validation.</summary>
    public const int MaxLength = TextSizePresets.M256;

    /// <summary>Trims every segment and drops the empty ones (<c> /Acme / Faq/ </c> becomes <c>Acme/Faq</c>); <c>null</c> when nothing is left.</summary>
    public static string? Normalize(string? path) {
        if (string.IsNullOrWhiteSpace(path)) {
            return null;
        }
        var segments = path.Split(Separator, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return segments.Length == 0 ? null : string.Join(Separator, segments);
    }

    /// <summary>
    /// The part of <paramref name="category"/> below <paramref name="scope"/> (<c>Acme/Faq</c> under <c>Acme</c> is <c>Faq</c>),
    /// so that a scoped conversation never echoes the scope itself; <c>null</c> for the scope itself or no category.
    /// </summary>
    public static string? GetRelative(string? category, string? scope) {
        if (string.IsNullOrEmpty(category) || string.Equals(category, scope, StringComparison.OrdinalIgnoreCase)) {
            return null;
        }
        return !string.IsNullOrEmpty(scope) && category.StartsWith(scope + Separator, StringComparison.OrdinalIgnoreCase)
            ? category[(scope.Length + 1)..]
            : category;
    }

    /// <summary>
    /// Keeps the documents whose category is <paramref name="scope"/> or nested under it (<c>Acme</c> never matches <c>AcmeCorp</c>);
    /// documents without a category are excluded. No filter when the normalized scope is empty.
    /// </summary>
    /// <remarks>
    /// StartsWith translates to an escaped <c>LIKE 'prefix%'</c>, so wildcards in the scope are matched literally. Matching follows the
    /// collation of the database, which is case-insensitive by default (<c>Acme</c> matches <c>acme/Faq</c>); categories are not
    /// supported on a case-sensitive database, where the cached discovery of differently cased scopes would be shared.
    /// </remarks>
    public static IQueryable<DbDocument> WithinCategory(this IQueryable<DbDocument> documents, string? scope) =>
        Normalize(scope) is { } path ? documents.Where(IsWithin<DbDocument>(document => document.Category, path)) : documents;

    /// <summary>Keeps the chunks of the documents within <paramref name="scope"/>; see <see cref="WithinCategory(IQueryable{DbDocument}, string?)"/>.</summary>
    public static IQueryable<DbChunk> WithinCategory(this IQueryable<DbChunk> chunks, string? scope) =>
        Normalize(scope) is { } path ? chunks.Where(IsWithin<DbChunk>(chunk => chunk.Document.Category, path)) : chunks;

    /// <summary>Keeps the prompt suggestions within <paramref name="scope"/>; see <see cref="WithinCategory(IQueryable{DbDocument}, string?)"/>.</summary>
    public static IQueryable<DbPromptSuggestion> WithinCategory(this IQueryable<DbPromptSuggestion> suggestions, string? scope) =>
        Normalize(scope) is { } path ? suggestions.Where(IsWithin<DbPromptSuggestion>(suggestion => suggestion.Category, path)) : suggestions;

    private static Expression<Func<T, bool>> IsWithin<T>(Expression<Func<T, string?>> category, string path) {
        var nestedPrefix = path + Separator;
        Expression<Func<string?, bool>> isWithin = value => value == path || value!.StartsWith(nestedPrefix);
        var body = new ReplaceParameterVisitor(isWithin.Parameters[0], category.Body).Visit(isWithin.Body);
        return Expression.Lambda<Func<T, bool>>(body, category.Parameters);
    }

    private sealed class ReplaceParameterVisitor(ParameterExpression parameter, Expression replacement) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == parameter ? replacement : base.VisitParameter(node);
    }
}
