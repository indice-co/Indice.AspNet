using System.Security.Claims;
using Indice.Features.Cases.Core.Models;
using Indice.Features.Cases.Core.Services.Abstractions;
using Indice.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Indice.Features.Cases.Server.Endpoints;

/// <summary>Report the antivirus scan status of attachments.</summary>
internal static class AttachmentScanningHandlers
{
    /// <summary>Sets the scan status of an attachment, on behalf of the scanner that calls.</summary>
    public static async Task<Results<NoContent, NotFound>> SetAttachmentScanStatus(
        Guid attachmentId,
        CaseAttachmentScanResult request,
        ClaimsPrincipal currentUser,
        ICaseAttachmentScanService scanService
        ) =>
        await scanService.SetStatus(attachmentId, request.Status, currentUser.FindFirstValue(BasicClaimTypes.ClientId)!, request.Description)
            ? TypedResults.NoContent()
            : TypedResults.NotFound();
}
