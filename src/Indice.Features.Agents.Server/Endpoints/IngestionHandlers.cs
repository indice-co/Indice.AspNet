using System.Globalization;
using Indice.Extensions;
using Indice.Features.Agents.Core.Models;
using Indice.Features.Agents.Core.Services;
using Indice.Features.Agents.Core.Workflows.Ingestion;
using Indice.Types;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Indice.Features.Agents.Server.Endpoints;

/// <summary>Logic-free handlers for the IngestionApi.</summary>
internal static class IngestionHandlers
{
    /// <summary>Ingests an uploaded markdown document and returns an ingestion report.</summary>
    public static async Task<Results<Ok<IngestionReport>, ValidationProblem>> DocumentIngest(IIngestionPipeline pipeline,
        CancellationToken cancellationToken, [FromForm] DocumentIngestRequest request) {
        if (ValidateUpload(request) is { } problem) {
            return problem;
        }

        var filename = request.ActualSourceFile?.FileName ?? request.MarkdownSourceFile.FileName;
        if (!string.IsNullOrWhiteSpace(request.ActualSourceUrl) && Uri.TryCreate(request.ActualSourceUrl, UriKind.Absolute, out var actualSourceUri)) {
            var urlFileName = Path.GetFileName(actualSourceUri.AbsolutePath);
            if (!string.IsNullOrWhiteSpace(urlFileName)) {
                filename = urlFileName;
            }
        }
        var report = await pipeline.IngestAsync(new IngestRequest {
            DocumentType = request.DocumentType,
            OpenMarkdownSourceStream = () => request.MarkdownSourceFile.OpenReadStream(),
            OpenActualSourceStream = request.ActualSourceFile is not null ? () => request.ActualSourceFile.OpenReadStream() : null,
            Source = !string.IsNullOrWhiteSpace(request.ActualSourceUrl) ? request.ActualSourceUrl :
                      $"local://{filename}",
            FileName = filename,
            ContentType = !string.IsNullOrWhiteSpace(request.ActualSourceUrl) ? FileExtensions.GetMimeType(Path.GetExtension(filename)) : request.ActualSourceFile?.ContentType ?? request.MarkdownSourceFile.ContentType,
            ContentLength = !string.IsNullOrWhiteSpace(request.ActualSourceUrl) ? -1 : request.ActualSourceFile?.Length ?? request.MarkdownSourceFile.Length,     
            Category = request.Category,
            Language = request.Language,
            IsPrivate = request.IsPrivate ?? false

        }, cancellationToken);
        return TypedResults.Ok(report);
    }

    private static ValidationProblem? ValidateUpload(DocumentIngestRequest request) {
        var errors = ValidationErrors.Create();
        if (request.MarkdownSourceFile is null || request.MarkdownSourceFile.Length == 0) {
            errors.AddError(nameof(request.MarkdownSourceFile), "Markdown source file is required.");
        }
        if (request.MarkdownSourceFile is not null && !request.MarkdownSourceFile.FileName.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) {
            errors.AddError(nameof(request.MarkdownSourceFile), "Only .md files are supported.");
        }
        if (!string.IsNullOrWhiteSpace(request.ActualSourceUrl) && !Uri.IsWellFormedUriString(request.ActualSourceUrl, UriKind.Absolute)) {
            errors.AddError(nameof(request.ActualSourceUrl), "Invalid URL format.");
        }
        if (request.ActualSourceFile is not null && !string.IsNullOrWhiteSpace(request.ActualSourceUrl)) {
            errors.AddError(nameof(request.ActualSourceFile), "Either provide an actual source file or a source URL, not both.");
        }
        if (request.ActualSourceFile is not null && request.ActualSourceFile.Length == 0) {
            errors.AddError(nameof(request.ActualSourceFile), "The actual source file was provided but is empty.");
        }
        if (CategoryPath.Normalize(request.Category)?.Length > CategoryPath.MaxLength) {
            errors.AddError(nameof(request.Category), $"The category must be at most {CategoryPath.MaxLength} characters.");
        }
        if (!string.IsNullOrWhiteSpace(request.Language) && !IsValidCulture(request.Language)) {
            errors.AddError(nameof(request.Language), "Invalid or unsupported language.");
        }
        return errors.Count > 0 ? TypedResults.ValidationProblem(errors) : null;
    }

    /// <summary>
    /// Checks if the provided culture name is valid.
    /// </summary>
    /// <param name="cultureName">Culture code (e.g., "en-US", "fr-FR").</param>
    /// <returns>True if valid, false otherwise.</returns>
    private static bool IsValidCulture(string cultureName) {
        if (string.IsNullOrWhiteSpace(cultureName))
            return false;

        try {
            // Attempt to get the CultureInfo object
            CultureInfo.GetCultureInfo(cultureName);
            return true;
        } catch (CultureNotFoundException) {
            return false;
        }
    }

    public static async Task<Results<NoContent, ValidationProblem>> Clear(IDocumentsService store, CancellationToken cancellationToken) {
        await store.ClearAsync();
        return TypedResults.NoContent();
    }

    /// <summary>Lists the curated conversation starters, optionally of a category path (and the ones nested under it) or a language.</summary>
    public static async Task<Results<Ok<ResultSet<PromptSuggestion>>, ValidationProblem>> ListSuggestions([AsParameters] ListOptions options, string? category, string? language,
        IPromptSuggestionsService suggestions, CancellationToken cancellationToken) {
        if (CategoryPath.Normalize(category)?.Length > CategoryPath.MaxLength) {
            return TypedResults.ValidationProblem(ValidationErrors.AddError(nameof(category), $"The category must be at most {CategoryPath.MaxLength} characters."));
        }
        return TypedResults.Ok(await suggestions.ListAsync(options, category, language, cancellationToken));
    }

    /// <summary>Adds a curated conversation starter.</summary>
    public static async Task<Results<Ok<PromptSuggestion>, ValidationProblem>> CreateSuggestion([FromBody] PromptSuggestionCreateRequest request,
        IPromptSuggestionsService suggestions, CancellationToken cancellationToken) {
        var errors = ValidationErrors.Create();
        var text = request.Text?.Trim();
        if (string.IsNullOrEmpty(text)) {
            errors.AddError(nameof(request.Text), "The text is required.");
        } else if (text.Length > PromptSuggestion.TextMaxLength) {
            errors.AddError(nameof(request.Text), $"The text must be at most {PromptSuggestion.TextMaxLength} characters.");
        }
        if (CategoryPath.Normalize(request.Category)?.Length > CategoryPath.MaxLength) {
            errors.AddError(nameof(request.Category), $"The category must be at most {CategoryPath.MaxLength} characters.");
        }
        if (!string.IsNullOrWhiteSpace(request.Language) && (request.Language.Trim().Length > LanguageCode.MaxLength || !IsValidCulture(request.Language.Trim()))) {
            errors.AddError(nameof(request.Language), "Invalid or unsupported language.");
        }
        if (errors.Count > 0) {
            return TypedResults.ValidationProblem(errors);
        }
        var suggestion = await suggestions.CreateAsync(text!, request.Category, request.Language, request.Order ?? 0, cancellationToken);
        return TypedResults.Ok(suggestion);
    }

    /// <summary>Removes a curated conversation starter.</summary>
    public static async Task<Results<NoContent, NotFound>> DeleteSuggestion(Guid suggestionId, IPromptSuggestionsService suggestions, CancellationToken cancellationToken)
        => await suggestions.DeleteAsync(suggestionId, cancellationToken) ? TypedResults.NoContent() : TypedResults.NotFound();
}
