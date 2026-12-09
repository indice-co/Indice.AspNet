using System.Linq.Expressions;
using Indice.Configuration;
using Indice.Features.Agents.Core.Data;
using Microsoft.EntityFrameworkCore;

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
    /// documents without a category are excluded. Matching is case-insensitive. No filter when the normalized scope is empty.
    /// </summary>
    /// <remarks>SQL Server uses a case-insensitive collation and an escaped <c>LIKE 'prefix%'</c>, so wildcards in the scope are matched literally.</remarks>
    public static IQueryable<DbDocument> WithinCategory(this IQueryable<DbDocument> documents, string? scope) =>
        documents.WithinCategory(scope, useSqlServerCollation: true);

    /// <summary>Keeps documents within the scope using SQL Server or in-memory comparison semantics.</summary>
    public static IQueryable<DbDocument> WithinCategory(this IQueryable<DbDocument> documents, string? scope, bool useSqlServerCollation) =>
        Normalize(scope) is { } path ? documents.Where(IsWithin<DbDocument>(document => document.Category, path, useSqlServerCollation)) : documents;

    /// <summary>Keeps the chunks of the documents within <paramref name="scope"/>; see <see cref="WithinCategory(IQueryable{DbDocument}, string?)"/>.</summary>
    public static IQueryable<DbChunk> WithinCategory(this IQueryable<DbChunk> chunks, string? scope) =>
        chunks.WithinCategory(scope, useSqlServerCollation: true);

    /// <summary>Keeps chunks within the scope using SQL Server or in-memory comparison semantics.</summary>
    public static IQueryable<DbChunk> WithinCategory(this IQueryable<DbChunk> chunks, string? scope, bool useSqlServerCollation) =>
        Normalize(scope) is { } path ? chunks.Where(IsWithin<DbChunk>(chunk => chunk.Document.Category, path, useSqlServerCollation)) : chunks;

    /// <summary>Keeps the prompt suggestions within <paramref name="scope"/>; see <see cref="WithinCategory(IQueryable{DbDocument}, string?)"/>.</summary>
    public static IQueryable<DbPromptSuggestion> WithinCategory(this IQueryable<DbPromptSuggestion> suggestions, string? scope) =>
        suggestions.WithinCategory(scope, useSqlServerCollation: true);

    /// <summary>Keeps suggestions within the scope using SQL Server or in-memory comparison semantics.</summary>
    public static IQueryable<DbPromptSuggestion> WithinCategory(this IQueryable<DbPromptSuggestion> suggestions, string? scope, bool useSqlServerCollation) =>
        Normalize(scope) is { } path ? suggestions.Where(IsWithin<DbPromptSuggestion>(suggestion => suggestion.Category, path, useSqlServerCollation)) : suggestions;

    private static Expression<Func<T, bool>> IsWithin<T>(Expression<Func<T, string?>> category, string path, bool useSqlServerCollation) {
        var nestedPrefix = path + Separator;
        Expression<Func<string?, bool>> isWithin = useSqlServerCollation
            ? value => EF.Functions.Collate(value!, "Latin1_General_100_CI_AS_SC") == path ||
                       EF.Functions.Collate(value!, "Latin1_General_100_CI_AS_SC").StartsWith(nestedPrefix)
            : value => value != null && (value.Equals(path, StringComparison.OrdinalIgnoreCase) ||
                                         value.StartsWith(nestedPrefix, StringComparison.OrdinalIgnoreCase));
        var body = new ReplaceParameterVisitor(isWithin.Parameters[0], category.Body).Visit(isWithin.Body);
        return Expression.Lambda<Func<T, bool>>(body, category.Parameters);
    }

    private sealed class ReplaceParameterVisitor(ParameterExpression parameter, Expression replacement) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == parameter ? replacement : base.VisitParameter(node);
    }
}
