using Indice.Features.Agents.Core.Models;
using Microsoft.AspNetCore.Http;

namespace Indice.Features.Agents.Server.Endpoints;

/// <summary>Represents a request to ingest a document into the system.</summary>
public class DocumentIngestRequest
{
    /// <summary>The type of the document.</summary>
    public DocumentType DocumentType { get; set; }
    /// <summary>The category of the document; takes precedence over the first <c>#</c> heading of a FAQ. A path such as <c>Acme/Faq</c> lets conversations grounded on <c>Acme</c> or <c>Acme/Faq</c> find it; path categories need not be listed in the taxonomy.</summary>
    public string Category { get; set; } = string.Empty;
    /// <summary>The two letter ISO language code of the document.</summary>
    public string Language { get; set; } = string.Empty;
    /// <summary>The content to be ingested.</summary>
    public IFormFile MarkdownSourceFile { get; set; } = default!;
    /// <summary>The file to be archived.</summary>
    public IFormFile? ActualSourceFile { get; set; } = default!;
    /// <summary>The source URL of the document. This can be used for provenance and traceability. It can be an external URL and it is mutually exclusive with the SourceFile property.</summary>
    public string? ActualSourceUrl { get; set; }
    /// <summary>Indicates whether the document is private and should not be exposed to unauthorized users.</summary>
    public bool? IsPrivate { get; set; }
}

/// <summary>A request to add a curated conversation starter.</summary>
public class PromptSuggestionCreateRequest
{
    /// <summary>The prompt the user sends by picking the suggestion, at most 256 characters.</summary>
    public string Text { get; set; } = string.Empty;
    /// <summary>
    /// The category path (e.g. <c>Acme/Faq</c>) of the conversations it is offered in: those grounded on that path or on one of its
    /// ancestors. Leave it empty for a general purpose suggestion, offered in every conversation after the scoped ones.
    /// </summary>
    public string? Category { get; set; }
    /// <summary>The language of the text (e.g. <c>el</c>), stored as its primary subtag; leave it empty when it suits every language.</summary>
    public string? Language { get; set; }
    /// <summary>The position among the other suggestions of its kind (scoped or general), ascending; defaults to 0.</summary>
    public int? Order { get; set; }
}