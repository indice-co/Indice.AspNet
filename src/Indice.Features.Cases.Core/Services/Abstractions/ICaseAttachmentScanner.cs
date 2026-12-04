using Indice.Features.Cases.Core.Models;

namespace Indice.Features.Cases.Core.Services.Abstractions;

/// <summary>The antivirus scanner of the host. The default does nothing, so new attachments stay pending until a scanner sets their status.</summary>
public interface ICaseAttachmentScanner
{
    /// <summary>
    /// Called after an attachment is stored, when attachment scanning is enabled. Return the result of the scan, or the status
    /// <see cref="AttachmentScanStatus.Pending"/> when the result arrives later through <see cref="ICaseAttachmentScanService"/> or the scan status endpoint.
    /// Return <see cref="AttachmentScanStatus.ScanFailed"/> instead of throwing: an exception fails the upload after the attachment is stored.
    /// </summary>
    /// <param name="request">The attachment to scan.</param>
    Task<CaseAttachmentScanResult> Scan(CaseAttachmentScanRequest request);
}
