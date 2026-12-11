using Indice.Features.Cases.Core.Models;

namespace Indice.Features.Cases.Core.Events;

/// <summary>Published after a new attachment is stored on a case, whether attachment scanning is enabled or not.</summary>
public class CaseAttachmentAddedEvent : ICaseEvent
{
    /// <summary>The case identifier.</summary>
    public Guid CaseId { get; set; }
    /// <summary>The attachment identifier.</summary>
    public Guid AttachmentId { get; set; }
    /// <summary>The file name.</summary>
    public string FileName { get; set; } = null!;
    /// <summary>The content type.</summary>
    public string ContentType { get; set; } = null!;
    /// <summary>The size in bytes.</summary>
    public long ContentLength { get; set; }
    /// <summary>The scan status the attachment was stored with. A new attachment is pending, whether attachment scanning is enabled or not.</summary>
    public AttachmentScanStatus ScanStatus { get; set; }
}
