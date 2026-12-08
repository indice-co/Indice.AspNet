using Indice.Features.Cases.Core.Models;
using Indice.Features.Cases.Server;
using Indice.Features.Cases.Server.Endpoints;
using Indice.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Microsoft.AspNetCore.Routing;

/// <summary>Attachment scanning API.</summary>
internal static class AttachmentScanningApi
{
    /// <summary>Maps the endpoints that an antivirus scanner calls to report the scan status of an attachment.</summary>
    public static IEndpointRouteBuilder MapAttachmentScanning(this IEndpointRouteBuilder routes) {
        var options = routes.ServiceProvider.GetRequiredService<IOptions<CaseServerOptions>>().Value;

        // The scanner is a system client with its own scope, not a back-office user, so it does not share the admin attachments group.
        var group = routes.MapGroup($"{options.PathPrefix.Value!.Trim('/')}/manage/attachments");
        group.WithTags("AttachmentScanning");

        group.WithGroupName("cases-workflow");

        var allowedScopes = new[] { options.AttachmentScanning.RequiredScope };
        group.RequireAuthorization(policy => policy
            .RequireAuthenticatedUser()
            .AddAuthenticationSchemes("Bearer")
            .RequireClaim(BasicClaimTypes.Scope, allowedScopes)
            .RequireAssertion(context => context.User.IsSystemClient()));

        group.WithOpenApiSecurityRequirement("oauth2", allowedScopes);
        group.ProducesProblem(StatusCodes.Status500InternalServerError)
             .ProducesProblem(StatusCodes.Status401Unauthorized)
             .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPut("{attachmentId:guid}/scan-status", AttachmentScanningHandlers.SetAttachmentScanStatus)
             .WithName(nameof(AttachmentScanningHandlers.SetAttachmentScanStatus))
             .WithSummary("Sets the antivirus scan status of an attachment. For trusted scanners only.")
             .WithParameterValidation<CaseAttachmentScanResult>();

        return routes;
    }
}
