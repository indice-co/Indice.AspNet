using System.Net.Mime;
using Indice.Features.Cases.Core.Exceptions;
using Indice.Features.Cases.Core.Models;
using Indice.Features.Cases.Server;
using Indice.Features.Cases.Server.Authorization;
using Indice.Features.Cases.Server.Endpoints;
using Indice.Security;
using Indice.Types;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Microsoft.AspNetCore.Routing;

/// <summary> Admin attachments API. </summary>
internal static class AdminAttachmentsApi
{
    /// <summary>Downloads Admin Attachments</summary>
    public static IEndpointRouteBuilder MapAdminAttachments(this IEndpointRouteBuilder routes) {
        var options = routes.ServiceProvider.GetRequiredService<IOptions<CaseServerOptions>>().Value;

        var group = routes.MapGroup($"{options.PathPrefix.Value!.Trim('/')}/manage/attachments");
        group.WithTags("AdminAttachments");

        group.WithGroupName(options.GroupName);

        var allowedScopes = new[] { options.RequiredScope }.FilterOutNulls().ToArray();
        group.RequireAuthorization(policy => policy
            .RequireAuthenticatedUser()
            .AddAuthenticationSchemes("Bearer")
            .RequireClaim(BasicClaimTypes.Scope, allowedScopes)
            .RequireCasesAccess(CasesAccessLevel.Manage) // equivalent to BeCasesManager
        ).WithHandledException<BusinessException>()
         .WithHandledException<AttachmentNotSafeException>(StatusCodes.Status409Conflict);

        group.WithOpenApiSecurityRequirement("oauth2", allowedScopes);
        group.ProducesProblem(StatusCodes.Status500InternalServerError)
             .ProducesProblem(StatusCodes.Status401Unauthorized)
             .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("{attachmentId}/download", AdminAttachmentsHandler.DownloadAttachment)
             .WithName(nameof(AdminAttachmentsHandler.DownloadAttachment))
             .WithSummary("Download attachment in a PDF format for back-office users.")
             .Produces(StatusCodes.Status200OK, typeof(IFormFile), MediaTypeNames.Application.Octet);

        // The scanner is a system client with its own scope, not a back-office user, so it gets a group of its own.
        var scanScopes = new[] { options.AttachmentScanning.RequiredScope };
        var scanGroup = routes.MapGroup($"{options.PathPrefix.Value!.Trim('/')}/manage/attachments");
        scanGroup.WithTags("AttachmentScanning");
        scanGroup.WithGroupName("cases-workflow");
        scanGroup.RequireAuthorization(policy => policy
            .RequireAuthenticatedUser()
            .AddAuthenticationSchemes("Bearer")
            .RequireClaim(BasicClaimTypes.Scope, scanScopes)
            .RequireAssertion(context => context.User.IsSystemClient()));

        scanGroup.WithOpenApiSecurityRequirement("oauth2", scanScopes);
        scanGroup.ProducesProblem(StatusCodes.Status500InternalServerError)
                 .ProducesProblem(StatusCodes.Status401Unauthorized)
                 .ProducesProblem(StatusCodes.Status403Forbidden);

        scanGroup.MapPut("{attachmentId:guid}/scan-status", AdminAttachmentsHandler.SetAttachmentScanStatus)
                 .WithName(nameof(AdminAttachmentsHandler.SetAttachmentScanStatus))
                 .WithSummary("Sets the antivirus scan status of an attachment. For trusted scanners only.")
                 .WithParameterValidation<CaseAttachmentScanResult>();

        return routes;
    }
}