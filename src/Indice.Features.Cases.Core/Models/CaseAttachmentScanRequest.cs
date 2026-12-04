using Indice.Features.Cases.Core.Services.Abstractions;

namespace Indice.Features.Cases.Core.Models;

/// <summary>An uploaded attachment, as handed to the <see cref="ICaseAttachmentScanner"/>.</summary>
public class CaseAttachmentScanRequest
{
    /// <summary>The Id of the case.</summary>
    public Guid CaseId { get; set; }
    /// <summary>The Id of the attachment.</summary>
    public Guid AttachmentId { get; set; }
    /// <summary>The path of the binary in the file service. Null when the binary is stored in the database.</summary>
    public string? Path { get; set; }
    /// <summary>The file name.</summary>
    public string FileName { get; set; } = null!;
    /// <summary>The content type.</summary>
    public string ContentType { get; set; } = null!;
    /// <summary>The size in bytes.</summary>
    public long ContentLength { get; set; }
    /// <summary>Opens the uploaded content.</summary>
    public Func<Stream> Content { get; set; } = null!;
}
