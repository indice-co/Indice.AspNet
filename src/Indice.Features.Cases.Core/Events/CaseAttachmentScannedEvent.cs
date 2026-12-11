using Indice.Features.Cases.Core.Models;

namespace Indice.Features.Cases.Core.Events;

/// <summary>Published every time a scanner reports the scan status of an attachment, also when the status is the same as before.</summary>
public class CaseAttachmentScannedEvent : ICaseEvent
{
    /// <summary>The case identifier.</summary>
    public Guid CaseId { get; set; }
    /// <summary>The attachment identifier.</summary>
    public Guid AttachmentId { get; set; }
    /// <summary>The previous status.</summary>
    public AttachmentScanStatus PreviousStatus { get; set; }
    /// <summary>The reported status.</summary>
    public AttachmentScanStatus Status { get; set; }
    /// <summary>What the scanner reported with the status, for example the name of the threat or why the scan failed.</summary>
    public string? Description { get; set; }
    /// <summary>The trusted scanner identity.</summary>
    public string ScannerId { get; set; } = null!;
    /// <summary>The time of the report.</summary>
    public DateTimeOffset ScannedAt { get; set; }
}
