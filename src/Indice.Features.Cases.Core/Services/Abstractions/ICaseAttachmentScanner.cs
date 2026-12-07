using Indice.Features.Cases.Core.Models;

namespace Indice.Features.Cases.Core.Services.Abstractions;

/// <summary>
/// The in-process antivirus scanner of the host. Optional: none is registered by default, and a new attachment then stays pending
/// until its status is set through <see cref="ICaseAttachmentScanService"/> or the scan status endpoint.
/// </summary>
public interface ICaseAttachmentScanner
{
    /// <summary>
    /// Called after an attachment is stored, when attachment scanning is enabled. Return the result of the scan, or the status
    /// <see cref="AttachmentScanStatus.Pending"/> when the result arrives later through <see cref="ICaseAttachmentScanService"/> or the scan status endpoint.
    /// An exception does not fail the upload: the attachment is marked <see cref="AttachmentScanStatus.ScanFailed"/> with the message of the exception.
    /// </summary>
    /// <param name="request">The attachment to scan.</param>
    Task<CaseAttachmentScanResult> Scan(CaseAttachmentScanRequest request);
}
