namespace Indice.Features.Cases.Core.Models;

/// <summary>What a scanner reports for an attachment.</summary>
public class CaseAttachmentScanResult
{
    /// <summary>The scan status.</summary>
    public AttachmentScanStatus Status { get; set; }
    /// <summary>Optional detail, for example the name of the threat or why the scan failed.</summary>
    public string? Description { get; set; }
}
