using Indice.Events;
using Indice.Features.Cases.Core.Data;
using Indice.Features.Cases.Core.Events;
using Indice.Features.Cases.Core.Models;
using Indice.Features.Cases.Core.Services.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Indice.Features.Cases.Core.Services;

internal class CaseAttachmentScanService(CasesDbContext db, IPlatformEventService events, ILogger<CaseAttachmentScanService> logger) : ICaseAttachmentScanService
{
    public async Task<bool> SetStatus(Guid attachmentId, AttachmentScanStatus status, string scannerId, string? description = null) {
        if (!Enum.IsDefined(status)) throw new ArgumentOutOfRangeException(nameof(status));
        ArgumentException.ThrowIfNullOrWhiteSpace(scannerId);
        var attachment = await db.Attachments.SingleOrDefaultAsync(x => x.Id == attachmentId);
        if (attachment is null) return false;
        // Every report is recorded, also one that repeats the current status: the time and the description are those of the latest scan.
        var previousStatus = attachment.ScanStatus;
        var scannedAt = DateTimeOffset.UtcNow;
        attachment.ScanStatus = status;
        attachment.ScannedAt = scannedAt;
        attachment.ScanDescription = description;
        await db.SaveChangesAsync();
        logger.LogInformation("Attachment {AttachmentId} scan status set from {PreviousStatus} to {Status} by {ScannerId}: {Description}", attachmentId, previousStatus, status, scannerId, description);
        await events.Publish(new CaseAttachmentScannedEvent {
            CaseId = attachment.CaseId, AttachmentId = attachmentId, PreviousStatus = previousStatus,
            Status = status, Description = description, ScannerId = scannerId, ScannedAt = scannedAt
        });
        return true;
    }
}
