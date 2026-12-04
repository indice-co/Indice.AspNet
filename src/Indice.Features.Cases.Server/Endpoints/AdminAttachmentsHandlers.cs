using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using System.Security.Claims;
using Indice.Features.Cases.Core.Services.Abstractions;
using Indice.Features.Cases.Core;
using Indice.Features.Cases.Core.Models;
using Indice.Security;
using Microsoft.Extensions.Options;

namespace Indice.Features.Cases.Server.Endpoints;

/// <summary>Manage attachments for a case.</summary>
internal static class AdminAttachmentsHandler
{
    public static async Task<Results<FileContentHttpResult, NotFound>> DownloadAttachment(
        Guid attachmentId,
        IAdminCaseService adminCaseService,
        ClaimsPrincipal currentUser,
        IOptions<CasesOptions> casesOptions
        ) {
        var attachment = await adminCaseService.GetAttachmentById(attachmentId);
        if (attachment is null) {
            return TypedResults.NotFound();
        }
        var fileName = $"{attachmentId}-{DateTimeOffset.UtcNow.Date:dd-MM-yyyy}.{attachment.FileExtension}";
        //TODO: Make sure the result returns 200
        return TypedResults.File(attachment.Data!, attachment.ContentType, fileName);
    }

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
